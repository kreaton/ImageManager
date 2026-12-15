using System.Security.Cryptography;
using System.Threading.Channels;

namespace MetaFileIndexer.Core;

/// <summary>What files must share to count as duplicates of each other.</summary>
[Flags]
public enum DuplicateKeys
{
    None = 0,

    /// <summary>The same name, case ignored.</summary>
    Name = 1,

    /// <summary>The same name without its extension, so IMG_0412.HEIC goes with IMG_0412.jpg.</summary>
    NameWithoutExtension = 2,

    Size = 4,

    /// <summary>The same date taken from the metadata (dates taken only from the file system don't count).</summary>
    DateTaken = 8,

    Camera = 16,

    /// <summary>The same SHA-256 hash: certainly the same contents. Only files that have been hashed take part.</summary>
    Content = 32,
}

public sealed record DuplicateGroup(int Number, IReadOnlyList<FileRow> Files)
{
    public long Wasted => Files.Skip(1).Sum(f => f.Size);
}

/// <summary>
/// Finds groups of probable duplicates straight from the database, by any mix of name, size, date taken, camera
/// and hash, and hashes the members of such groups so that they can be confirmed. Hashing only the probable
/// matches reads a fraction of what hashing every file would.
/// </summary>
public static class Duplicates
{
    private static readonly HashSet<string> FileDateSources = [PhotoDate.FileCreatedSource, PhotoDate.FileModifiedSource];

    /// <summary>The groups, largest waste first. In each group the first file is the one suggested to keep.</summary>
    public static List<DuplicateGroup> Find(string databasePath, DuplicateKeys keys, FileFilter? filter = null, int maxFiles = 200_000)
    {
        if (keys == DuplicateKeys.None)
            throw new ArgumentException("Choose at least one thing duplicates must share.", nameof(keys));

        using var connection = Schema.OpenReadOnly(databasePath);
        using var command = connection.CreateCommand();
        var where = FileQuery.BuildWhere(filter ?? new FileFilter(), command);
        var (key, condition) = KeyExpression(keys);
        command.CommandText = $"""
            WITH k AS (
                SELECT f.id, {key} AS gk
                FROM files f
                LEFT JOIN image_meta i ON i.file_id = f.id
                LEFT JOIN media_meta m ON m.file_id = f.id
                LEFT JOIN locations l ON l.file_id = f.id
                {(where.Length == 0 ? "WHERE" : where + " AND")} f.size > 0 AND {condition}
            )
            SELECT id, gk FROM k
            WHERE gk IN (SELECT gk FROM k GROUP BY gk HAVING COUNT(*) > 1)
            ORDER BY gk
            LIMIT {maxFiles}
            """;
        var ids = new List<long>();
        var keyOf = new Dictionary<long, string>();
        using (var r = command.ExecuteReader())
            while (r.Read())
            {
                ids.Add(r.GetInt64(0));
                keyOf[r.GetInt64(0)] = r.GetString(1);
            }

        var rows = FileQuery.ByIds(connection, ids);
        var groups = rows.GroupBy(row => keyOf[row.Id])
            .Where(g => g.Count() > 1)
            .Select(g => Order(g.ToList()))
            .OrderByDescending(g => g.Skip(1).Sum(f => f.Size))
            .ThenBy(g => g[0].Path, StringComparer.OrdinalIgnoreCase)
            .Select((g, i) => new DuplicateGroup(i + 1, g))
            .ToList();
        foreach (var group in groups)
            for (var i = 0; i < group.Files.Count; i++)
            {
                group.Files[i].Group = group.Number;
                group.Files[i].Keep = i == 0;
            }
        return groups;
    }

    /// <summary>
    /// The copy to keep first: one in a file format that fits its contents and isn't invalid, then the one with
    /// the earliest date, then the one in the shortest path (most likely the original place), then by name.
    /// </summary>
    private static List<FileRow> Order(List<FileRow> files) => files
        .OrderBy(f => f.Problem is null ? 0 : 1)
        .ThenBy(f => f.BestDate ?? "9999")
        .ThenBy(f => f.Path.Length)
        .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private static (string Key, string Condition) KeyExpression(DuplicateKeys keys)
    {
        var parts = new List<string>();
        var conditions = new List<string>();
        if (keys.HasFlag(DuplicateKeys.Name))
            parts.Add("lower(f.name)");
        else if (keys.HasFlag(DuplicateKeys.NameWithoutExtension))
            parts.Add("lower(CASE WHEN instr(f.name, '.') > 1 THEN substr(f.name, 1, length(f.name) - length(f.extension) - 1) ELSE f.name END)");
        if (keys.HasFlag(DuplicateKeys.Size))
            parts.Add("f.size");
        if (keys.HasFlag(DuplicateKeys.DateTaken))
        {
            parts.Add("f.best_date");
            conditions.Add($"f.best_date IS NOT NULL AND f.best_date_source NOT IN ({string.Join(", ", FileDateSources.Select(s => $"'{s}'"))})");
        }
        if (keys.HasFlag(DuplicateKeys.Camera))
        {
            parts.Add("lower(COALESCE(i.make, m.make, '') || ' ' || COALESCE(i.model, m.model, ''))");
            conditions.Add("COALESCE(i.model, m.model) IS NOT NULL");
        }
        if (keys.HasFlag(DuplicateKeys.Content))
        {
            parts.Add("f.sha256");
            conditions.Add("f.sha256 IS NOT NULL");
        }
        var key = string.Join(" || '|' || ", parts.Select(p => $"COALESCE(CAST({p} AS TEXT), '')"));
        return (key, conditions.Count == 0 ? "1" : string.Join(" AND ", conditions));
    }

    /// <summary>
    /// Hashes (SHA-256) the files in groups found by <paramref name="keys"/> (without <see cref="DuplicateKeys.Content"/>)
    /// that have no hash yet, and stores the hashes. Cloud placeholders are left out unless asked for: hashing one
    /// downloads it. Returns how many were hashed.
    /// </summary>
    public static async Task<int> HashCandidatesAsync(string databasePath, DuplicateKeys keys, FileFilter? filter = null,
        bool readCloudFiles = false, int parallelism = 4, IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        keys &= ~DuplicateKeys.Content;
        if (keys == DuplicateKeys.None)
            keys = DuplicateKeys.Size;
        var toHash = Find(databasePath, keys, filter, maxFiles: int.MaxValue)
            .SelectMany(g => g.Files)
            .Where(f => f.Sha256 is null && (readCloudFiles || !f.IsCloudFile))
            .ToList();
        if (toHash.Count == 0)
            return 0;

        using var connection = Schema.Open(databasePath);
        var hashes = Channel.CreateBounded<(long Id, string Hash, string Modified)>(1000);
        var hashed = 0;
        var done = 0;
        var writer = Task.Run(async () =>
        {
            var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            // Only when the file is unchanged since the scan, or the hash would describe other contents.
            command.CommandText = "UPDATE files SET sha256 = @hash WHERE id = @id AND modified_utc = @modified";
            var hash = command.Parameters.Add("@hash", Microsoft.Data.Sqlite.SqliteType.Text);
            var id = command.Parameters.Add("@id", Microsoft.Data.Sqlite.SqliteType.Integer);
            var modified = command.Parameters.Add("@modified", Microsoft.Data.Sqlite.SqliteType.Text);
            var pending = 0;
            try
            {
                await foreach (var item in hashes.Reader.ReadAllAsync())
                {
                    command.Transaction = transaction;
                    hash.Value = item.Hash;
                    id.Value = item.Id;
                    modified.Value = item.Modified;
                    hashed += command.ExecuteNonQuery();
                    if (++pending >= 200)
                    {
                        transaction.Commit();
                        transaction.Dispose();
                        transaction = connection.BeginTransaction();
                        pending = 0;
                    }
                }
            }
            finally
            {
                transaction.Commit();
                transaction.Dispose();
            }
        });

        try
        {
            await Parallel.ForEachAsync(toHash,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism), CancellationToken = cancellationToken },
                async (file, token) =>
                {
                    try
                    {
                        await using var stream = Extractor.OpenRead(file.Path);
                        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token));
                        await hashes.Writer.WriteAsync((file.Id, hash, file.ModifiedUtc ?? ""), token);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Gone or locked: it simply stays unhashed.
                    }
                    progress?.Report(new OperationProgress(Interlocked.Increment(ref done), toHash.Count, file.Path));
                });
        }
        finally
        {
            hashes.Writer.Complete();
            await writer;
        }
        return hashed;
    }
}
