using Microsoft.Data.Sqlite;

namespace ImageOrganizer.Core;

/// <summary>
/// Where a folder's database is: by default in the folder itself, so it is found again when the folder is chosen and
/// comes along when the folder is moved. The paths in a database are absolute, so each scanned folder at or below the
/// database's own folder also has its path relative to that (<c>roots.relative_path</c>), and <see cref="FollowMove"/>
/// points the rows at the new place after a move.
/// </summary>
public static class DatabaseLocation
{
    public const string FileName = "ImageOrganizer.db";

    /// <summary>What it was called under the app's earlier names, newest first: Image Manager (2.x) and Meta File Indexer.</summary>
    public static IReadOnlyList<string> LegacyFileNames { get; } = ["ImageManager.db", "MetaFileIndexer.db"];

    private const int SampleSize = 50;

    /// <summary>The database in a folder, or where a new one goes: ImageOrganizer.db, unless only one by an old name is there.</summary>
    public static string For(string folder)
    {
        var path = Path.Combine(folder, FileName);
        return File.Exists(path) ? path : LegacyFileNames.Select(n => Path.Combine(folder, n)).FirstOrDefault(File.Exists) ?? path;
    }

    /// <summary>Whether two paths are the same file or folder; an empty or impossible path is the same as nothing.</summary>
    public static bool IsSame(string a, string b)
    {
        try
        {
            return a.Length > 0 && b.Length > 0 && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>A database by its default name, or one of SQLite's files next to it. Scans leave them out.</summary>
    public static bool IsDatabaseFile(string fileName)
    {
        foreach (var suffix in (ReadOnlySpan<string>)["-wal", "-shm", "-journal"])
            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                fileName = fileName[..^suffix.Length];
                break;
            }
        return fileName.Equals(FileName, StringComparison.OrdinalIgnoreCase) ||
               LegacyFileNames.Contains(fileName, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Updates the paths of scanned folders that were moved, renamed or copied together with the database, or whose drive
    /// got another letter. A folder counts as moved when at least half of a sample of its files is at the new place, so
    /// moving only the database changes nothing. Returns the new paths of the folders that moved.
    /// </summary>
    public static IReadOnlyList<string> FollowMove(string databasePath)
    {
        using var connection = Schema.Open(databasePath);
        return FollowMove(connection, databasePath);
    }

    internal static IReadOnlyList<string> FollowMove(SqliteConnection connection, string databasePath)
    {
        var home = HomeOf(databasePath);
        var roots = new List<(long Id, string Path, string? Relative)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, path, relative_path FROM roots";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                roots.Add((reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
        }

        var moved = new List<string>();
        foreach (var (id, path, stored) in roots)
        {
            if (stored is null)
            {
                // Scanned by a version that didn't keep it: the folder is where the database says, so take it from there.
                if (RelativeTo(home, path) is { } relative)
                    Schema.Execute(connection, "UPDATE roots SET relative_path = @relative WHERE id = @id", null,
                        ("@relative", relative), ("@id", id));
                continue;
            }
            var target = Scanner.NormalizeRoot(Path.Combine(home, stored));
            if (string.Equals(target, path, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(target) ||
                roots.Any(r => string.Equals(r.Path, target, StringComparison.OrdinalIgnoreCase)) ||
                !IsAt(connection, id, path, target))
                continue;
            MoveRoot(connection, id, path, target);
            moved.Add(target);
        }
        return moved;
    }

    /// <summary>
    /// Removes the -wal and -shm files that reading leaves next to a database, once nothing uses it: only a connection
    /// that can write puts them away when it is the last to close.
    /// </summary>
    public static void TidyUp(string databasePath)
    {
        if (!File.Exists(databasePath))
            return;
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 1,
            }.ToString());
            connection.Open();
            Schema.Scalar(connection, "SELECT COUNT(*) FROM roots");
        }
        catch (SqliteException)
        {
            // In use or read-only: the files are harmless.
        }
    }

    /// <summary>A scanned folder's path relative to the database's folder ("." when they are the same), or null when it isn't in it.</summary>
    internal static string? RelativeToDatabase(string databasePath, string root) => RelativeTo(HomeOf(databasePath), root);

    private static string HomeOf(string databasePath) => Path.GetDirectoryName(Path.GetFullPath(databasePath))!;

    private static string? RelativeTo(string home, string root)
    {
        var relative = Path.GetRelativePath(home, root);
        return Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(@"..\", StringComparison.Ordinal) ? null : relative;
    }

    private static bool IsAt(SqliteConnection connection, long rootId, string from, string to)
    {
        int sampled = 0, found = 0;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT path FROM files WHERE root_id = @root ORDER BY random() LIMIT @limit";
        command.Parameters.AddWithValue("@root", rootId);
        command.Parameters.AddWithValue("@limit", SampleSize);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            sampled++;
            if (File.Exists(Path.Combine(to, Path.GetRelativePath(from, reader.GetString(0)))))
                found++;
        }
        return sampled == 0 ? !Directory.Exists(from) : found * 2 >= sampled;
    }

    private static void MoveRoot(SqliteConnection connection, long rootId, string from, string to)
    {
        // Without the trailing \ of a drive root, so what follows the prefix always starts with \ (or is empty).
        var oldPrefix = Path.TrimEndingDirectorySeparator(from).TrimEnd('\\');
        var newPrefix = Path.TrimEndingDirectorySeparator(to).TrimEnd('\\');
        using var transaction = connection.BeginTransaction();
        // By way of a prefix no path has: D:\P moved to D:\P\P would otherwise meet its own rows that aren't moved yet.
        Schema.Execute(connection, """
            UPDATE files SET path = '|' || substr(path, length(@old) + 1),
                directory = CASE WHEN substr(directory, length(@old) + 1) IN ('', '\') THEN @to
                                 ELSE @new || substr(directory, length(@old) + 1) END
            WHERE root_id = @root AND substr(path, 1, length(@old) + 1) = @old || '\' COLLATE NOCASE;
            UPDATE OR REPLACE files SET path = @new || substr(path, 2) WHERE root_id = @root AND substr(path, 1, 1) = '|';
            UPDATE roots SET path = @to WHERE id = @root;
            """, transaction, ("@old", oldPrefix), ("@new", newPrefix), ("@to", to), ("@root", rootId));
        transaction.Commit();
    }
}
