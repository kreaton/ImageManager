using Microsoft.Data.Sqlite;

namespace ImageOrganizer.Core;

/// <summary>A scanned folder that is at another place now.</summary>
public sealed record FolderMove(string From, string To);

/// <summary>
/// Where a folder's database is: by default in the folder itself, so it is found again when the folder is chosen and
/// comes along when the folder is moved. The paths in a database are absolute, so each scanned folder at or below the
/// database's own folder also has its path relative to that (<c>roots.relative_path</c>), and <see cref="FollowMove"/>
/// points the rows at the new place after a move. For a database kept elsewhere <see cref="MoveFolder"/> does that, once
/// told where the folder is now. Neither reads a file: only the paths in the database change.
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
    /// moving only the database changes nothing. Returns the folders that moved.
    /// </summary>
    public static IReadOnlyList<FolderMove> FollowMove(string databasePath)
    {
        using var connection = Schema.Open(databasePath);
        return FollowMove(connection, databasePath);
    }

    internal static IReadOnlyList<FolderMove> FollowMove(SqliteConnection connection, string databasePath)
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

        var moved = new List<FolderMove>();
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
            using var transaction = connection.BeginTransaction();
            MoveRoot(connection, transaction, home, id, path, target);
            transaction.Commit();
            moved.Add(new FolderMove(path, target));
        }
        return moved;
    }

    /// <summary>
    /// Points a scanned folder at the place it was moved or renamed to. Other scanned folders that went along are taken
    /// too: after D:\Photos\2020 became E:\Pictures\2020, D:\Photos\2021 is looked for in E:\Pictures. Changes nothing and
    /// throws when the folder isn't there, is in the database already, or doesn't have at least half of a sample of the files.
    /// </summary>
    public static IReadOnlyList<FolderMove> MoveFolder(string databasePath, long rootId, string newPath, CancellationToken cancellationToken = default)
    {
        var target = Scanner.NormalizeRoot(newPath);
        if (!Directory.Exists(target))
            throw new DirectoryNotFoundException($"The folder {target} doesn't exist.");
        using var connection = Schema.Open(databasePath);
        var home = HomeOf(databasePath);
        var roots = new List<(long Id, string Path)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, path FROM roots";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                roots.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        bool IsTaken(string path) => roots.Any(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));

        var root = roots.Find(r => r.Id == rootId).Path ?? throw new InvalidOperationException("The folder is no longer in the database.");
        if (string.Equals(root, target, StringComparison.Ordinal))
            throw new InvalidOperationException($"The database already has the folder at {target}.");
        if (!string.Equals(root, target, StringComparison.OrdinalIgnoreCase) && IsTaken(target))
            throw new InvalidOperationException($"{target} is in the database as a folder of its own. Remove one of the two from the database first.");
        if (!IsAt(connection, rootId, root, target))
            throw new InvalidOperationException(
                $"Most of the files of {root} aren't in {target}, so nothing was changed.\n\nChoose the folder that has the same files and subfolders as before. If they were reorganised as well, scan the new folder instead.");

        var moves = new List<(long Id, FolderMove Move)> { (rootId, new FolderMove(root, target)) };
        var (from, to) = ChangedPart(root, target);
        foreach (var (id, path) in roots.Where(r => r.Id != rootId))
            if (RelativeTo(from, path) is { } relative && !Directory.Exists(path) &&
                Scanner.NormalizeRoot(Path.Combine(to, relative)) is var place && Directory.Exists(place) && !IsTaken(place) &&
                IsAt(connection, id, path, place))
                moves.Add((id, new FolderMove(path, place)));

        // All or none, also when it is cancelled.
        return Schema.Interruptible(connection, cancellationToken, () =>
        {
            using var transaction = connection.BeginTransaction();
            foreach (var (id, move) in moves)
                MoveRoot(connection, transaction, home, id, move.From, move.To);
            transaction.Commit();
            return moves.Select(m => m.Move).ToList();
        });
    }

    /// <summary>The folders that differ once the same names at the end are left off: D:\Photos\2020 and E:\Pictures\2020 give D:\Photos and E:\Pictures.</summary>
    private static (string From, string To) ChangedPart(string from, string to)
    {
        while (string.Equals(Path.GetFileName(from), Path.GetFileName(to), StringComparison.OrdinalIgnoreCase) &&
               Path.GetDirectoryName(from) is { } fromParent && Path.GetDirectoryName(to) is { } toParent)
            (from, to) = (fromParent, toParent);
        return (from, to);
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

    private static void MoveRoot(SqliteConnection connection, SqliteTransaction transaction, string home, long rootId, string from, string to)
    {
        // Without the trailing \ of a drive root, so what follows the prefix always starts with \ (or is empty).
        var oldPrefix = Path.TrimEndingDirectorySeparator(from).TrimEnd('\\');
        var newPrefix = Path.TrimEndingDirectorySeparator(to).TrimEnd('\\');
        // By way of a prefix no path has: D:\P moved to D:\P\P would otherwise meet its own rows that aren't moved yet.
        Schema.Execute(connection, """
            UPDATE files SET path = '|' || substr(path, length(@old) + 1),
                directory = CASE WHEN substr(directory, length(@old) + 1) IN ('', '\') THEN @to
                                 ELSE @new || substr(directory, length(@old) + 1) END
            WHERE root_id = @root AND substr(path, 1, length(@old) + 1) = @old || '\' COLLATE NOCASE;
            UPDATE OR REPLACE files SET path = @new || substr(path, 2) WHERE root_id = @root AND substr(path, 1, 1) = '|';
            UPDATE roots SET path = @to, relative_path = @relative WHERE id = @root;
            """, transaction, ("@old", oldPrefix), ("@new", newPrefix), ("@to", to), ("@root", rootId),
            ("@relative", RelativeTo(home, to)));
    }
}
