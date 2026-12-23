using System.Security.Cryptography;
using System.Threading.Channels;

namespace ImageManager.Core;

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
    public static List<DuplicateGroup> Find(string databasePath, DuplicateKeys keys, FileFilter? filter = null, int maxFiles = 200_000,
        CancellationToken cancellationToken = default)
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
        var rows = Schema.Interruptible(connection, cancellationToken, () =>
        {
            using (var r = command.ExecuteReader())
                while (r.Read())
                {
                    ids.Add(r.GetInt64(0));
                    keyOf[r.GetInt64(0)] = r.GetString(1);
                }
            return FileQuery.ByIds(connection, ids);
        });
        cancellationToken.ThrowIfCancellationRequested();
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
    /// Groups photos that look alike: their dHashes (stored by the quality check while scanning) differ in at most
    /// <paramref name="maxDistance"/> of the 64 bits. As in PhotoSearch, each group is gathered around its largest photo
    /// (most pixels, then most bytes), which comes first and is the one suggested to keep, so photos that only resemble
    /// a neighbour can't be chained into one long group. Groups with most photos first.
    /// </summary>
    public static List<DuplicateGroup> FindLookAlikes(string databasePath, int maxDistance, FileFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        using var connection = Schema.OpenReadOnly(databasePath);
        var photos = new List<(long Id, ulong Hash, long Pixels, long Size)>();
        using (var command = connection.CreateCommand())
        {
            var where = FileQuery.BuildWhere(filter ?? new FileFilter(), command);
            // A hash of all zeros or all ones is a picture with no detail at all (one flat tone): not worth matching.
            command.CommandText = $"""
                SELECT f.id, q.dhash, COALESCE(i.width * i.height, 0), f.size
                FROM files f
                JOIN image_quality q ON q.file_id = f.id
                LEFT JOIN image_meta i ON i.file_id = f.id
                LEFT JOIN media_meta m ON m.file_id = f.id
                LEFT JOIN locations l ON l.file_id = f.id
                {(where.Length == 0 ? "WHERE" : where + " AND")} q.dhash IS NOT NULL AND q.dhash NOT IN (0, -1)
                """;
            using var r = command.ExecuteReader();
            while (r.Read())
                photos.Add((r.GetInt64(0), unchecked((ulong)r.GetInt64(1)), r.GetInt64(2), r.GetInt64(3)));
        }

        var order = photos.OrderByDescending(p => p.Pixels).ThenByDescending(p => p.Size).ThenBy(p => p.Id).ToArray();
        var hashes = order.Select(p => p.Hash).ToArray();
        var taken = new bool[order.Length];
        var found = new List<List<(long Id, int Distance)>>();
        for (int i = 0; i < order.Length; i++)
        {
            if (taken[i])
                continue;
            if ((i & 1023) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            List<(long, int)>? group = null;
            var hash = hashes[i];
            for (int j = i + 1; j < order.Length; j++)
            {
                if (taken[j])
                    continue;
                var distance = System.Numerics.BitOperations.PopCount(hash ^ hashes[j]);
                if (distance > maxDistance)
                    continue;
                taken[j] = true;
                (group ??= [(order[i].Id, 0)]).Add((order[j].Id, distance));
            }
            if (group is not null)
                found.Add(group);
        }

        var rows = FileQuery.ByIds(connection, found.SelectMany(g => g.Select(m => m.Id)).ToList()).ToDictionary(r => r.Id);
        var groups = found
            .Select(g => g.Where(m => rows.ContainsKey(m.Id)).ToList())
            .Where(g => g.Count > 1)
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.Sum(m => m.Distance))
            .Select((g, n) =>
            {
                var files = g.Select(m => rows[m.Id]).ToList();
                for (var k = 0; k < files.Count; k++)
                {
                    files[k].Group = n + 1;
                    files[k].Keep = k == 0;
                    files[k].Distance = g[k].Distance;
                }
                return new DuplicateGroup(n + 1, files);
            })
            .ToList();
        return groups;
    }

    /// <summary>
    /// How many photos the look-alike search can't take part in yet because they have no dHash: scanned before the
    /// look-alike search existed or with Image quality off. Online-only placeholders aren't counted.
    /// </summary>
    public static long CountWithoutDHash(string databasePath, FileFilter? filter = null)
    {
        using var connection = Schema.OpenReadOnly(databasePath);
        using var command = connection.CreateCommand();
        var where = FileQuery.BuildWhere(filter ?? new FileFilter(), command);
        var extensions = string.Join(", ", ImageQuality.Extensions.Select(e => $"'{e}'"));
        command.CommandText = $"""
            SELECT COUNT(*)
            FROM files f
            LEFT JOIN image_quality q ON q.file_id = f.id
            LEFT JOIN image_meta i ON i.file_id = f.id
            LEFT JOIN media_meta m ON m.file_id = f.id
            LEFT JOIN locations l ON l.file_id = f.id
            {(where.Length == 0 ? "WHERE" : where + " AND")} f.size > 0 AND lower(f.extension) IN ({extensions})
                AND q.dhash IS NULL AND q.error IS NULL
            """;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    /// <summary>Whether removing the chosen files would leave some group in the list without any file.</summary>
    public static bool LeavesNoCopy(IEnumerable<FileRow> listed, IEnumerable<FileRow> chosen)
    {
        var ids = chosen.Select(f => f.Id).ToHashSet();
        return listed.GroupBy(f => f.Group).Any(g => g.All(f => ids.Contains(f.Id)));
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
        var toHash = Find(databasePath, keys, filter, maxFiles: int.MaxValue, cancellationToken)
            .SelectMany(g => g.Files)
            .Where(f => f.Sha256 is null && (readCloudFiles || !f.IsCloudFile))
            .ToList();
        if (toHash.Count == 0)
            return 0;

        using var connection = Schema.Open(databasePath);
        // Also stops the hashing when the hashes can't be stored, or it would wait for the writer forever.
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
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
            catch
            {
                stopping.Cancel();
                throw;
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
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism), CancellationToken = stopping.Token },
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
