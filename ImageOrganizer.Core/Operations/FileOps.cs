using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace ImageOrganizer.Core;

public sealed record OperationProgress(int Done, int Total, string? Current);

/// <summary>How a file operation went. <see cref="Log"/> has a line per file changed, for the record.</summary>
public sealed record OperationResult(int Done, int Skipped, List<(string Path, string Error)> Failed, List<string> Log, bool Cancelled)
{
    public string Summary(string verb) =>
        $"{Done:N0} {verb}" + (Skipped > 0 ? $", {Skipped:N0} skipped" : "") + (Failed.Count > 0 ? $", {Failed.Count:N0} failed" : "") +
        (Cancelled ? " (cancelled)" : "");
}

/// <summary>Why a planned file is left out.</summary>
public enum PlanSkip
{
    None,
    /// <summary>The target folder had it before the run: a file of the same name and size.</summary>
    AlreadyThere,
    /// <summary>Another file in the same run has identical contents.</summary>
    Duplicate,
}

/// <summary>A planned change: a file and where it goes, or for a file left out, where its contents already are or will be.</summary>
public sealed record PlannedMove(FileRow File, string Target, PlanSkip Skip = PlanSkip.None)
{
    public string TargetName => Path.GetFileName(Target);
}

/// <summary>
/// Deleting, copying, moving and renaming files chosen from the database, keeping the database in step:
/// a moved or renamed file keeps its row with the new path (its metadata needn't be read again), a deleted file
/// loses its row, and a copy into a scanned folder gets a row of its own.
/// </summary>
public static class FileOps
{
    // ---------------------------------------------------------------- delete

    /// <summary>Sends the files to the Recycle Bin and removes the rows of those that are gone.</summary>
    public static OperationResult Delete(string databasePath, IReadOnlyList<FileRow> files,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var failed = new List<(string, string)>();
        var log = new List<string>();
        var done = 0;
        using var connection = Schema.Open(databasePath);
        foreach (var chunk in files.Chunk(100))
        {
            if (cancellationToken.IsCancellationRequested)
                return new OperationResult(done, 0, failed, log, true);
            var present = chunk.Where(f => File.Exists(f.Path)).ToList();
            var (deleted, notDeleted) = RecycleBin.Send(present.Select(f => f.Path).ToList());
            failed.AddRange(notDeleted);
            var gone = new HashSet<string>(deleted, StringComparer.OrdinalIgnoreCase);
            using var transaction = connection.BeginTransaction();
            foreach (var file in chunk)
            {
                // A file that was already gone loses its row too, unless it only has another name or folder by now.
                if (gone.Contains(file.Path) || !File.Exists(file.Path))
                {
                    var path = Schema.Scalar(connection, "SELECT path FROM files WHERE id = @id", transaction, ("@id", file.Id)) as string;
                    if (path is null || path.Equals(file.Path, StringComparison.OrdinalIgnoreCase))
                        DeleteRow(connection, transaction, file.Id);
                    else if (gone.Contains(file.Path))
                        Schema.Execute(connection, "DELETE FROM files WHERE path = @path", transaction, ("@path", file.Path));
                    else
                    {
                        failed.Add((file.Path, $"it is now {path}; search again"));
                        continue;
                    }
                    log.Add($"deleted   {file.Path}");
                    done++;
                }
            }
            transaction.Commit();
            progress?.Report(new OperationProgress(done + failed.Count, files.Count, chunk[^1].Path));
        }
        return new OperationResult(done, 0, failed, log, false);
    }

    // ---------------------------------------------------------------- rename

    /// <summary>The new names a pattern gives, made unique within the folder and the run. Files whose name doesn't change are left out.</summary>
    public static List<PlannedMove> PlanRename(IReadOnlyList<FileRow> files, string pattern)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plan = new List<PlannedMove>();
        var counter = 0;
        foreach (var file in files)
        {
            counter++;
            var name = NamePattern.NewName(pattern, file, counter);
            if (name.Length == 0)
                continue;
            var target = Path.Combine(file.Directory, name);
            if (target.Equals(file.Path, StringComparison.Ordinal))
                continue;
            // A change of case only is a rename of the same file.
            if (!target.Equals(file.Path, StringComparison.OrdinalIgnoreCase))
                target = FreeName(target, taken);
            taken.Add(target);
            plan.Add(new PlannedMove(file, target));
        }
        return plan;
    }

    // ---------------------------------------------------------------- copy and move

    /// <summary>
    /// Where each file goes in <paramref name="targetFolder"/>, below an optional folder pattern such as
    /// <c>{date:yyyy}\{date:MM}</c>. A name that is taken gets _1, _2 and so on.
    /// </summary>
    /// <param name="skipExisting">Leave out files that the target folder has already (same name and size), so a run can be repeated.</param>
    /// <param name="skipDuplicates">Of files with identical contents, keep only the first, whatever their names. Reads files of equal size.</param>
    public static List<PlannedMove> PlanTransfer(IReadOnlyList<FileRow> files, string targetFolder, string? folderPattern,
        string? namePattern = null, PatternDate dates = PatternDate.Best, bool skipExisting = true, bool skipDuplicates = false)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plan = new List<PlannedMove>();
        var root = Path.GetFullPath(targetFolder);
        var counter = 0;
        foreach (var file in files)
        {
            counter++;
            var folder = string.IsNullOrWhiteSpace(folderPattern) ? root
                : Path.Combine(root, NamePattern.Expand(folderPattern, file, counter, allowFolders: true, dates));
            var name = string.IsNullOrWhiteSpace(namePattern) ? file.Name : NamePattern.NewName(namePattern, file, counter, dates);
            var target = Path.Combine(folder, name);
            if (target.Equals(file.Path, StringComparison.OrdinalIgnoreCase))
                continue;
            plan.Add(new PlannedMove(file, target));
        }
        // Names are settled after planning so identical names in one run get numbered in order.
        var duplicateOf = skipDuplicates ? FindDuplicates(plan) : [];
        var settled = new List<PlannedMove>(plan.Count);
        for (var i = 0; i < plan.Count; i++)
            // A duplicate points at the target of the copy that is kept, which always comes before it.
            settled.Add(duplicateOf.TryGetValue(i, out var first)
                ? plan[i] with { Target = settled[first].Target, Skip = PlanSkip.Duplicate }
                : Settle(plan[i], taken, skipExisting));
        return settled;
    }

    /// <summary>
    /// The first of name.ext, name_1.ext, name_2.ext... that is free, or that holds this file from an earlier run.
    /// The numbered names are looked at too, or a repeated run would copy a file saved as name_1 again as name_2.
    /// </summary>
    private static PlannedMove Settle(PlannedMove move, HashSet<string> taken, bool skipExisting)
    {
        for (var n = 0; ; n++)
        {
            var candidate = move with { Target = Numbered(move.Target, n) };
            if (taken.Contains(candidate.Target))
                continue;
            if (skipExisting && SameFileThere(candidate))
                candidate = candidate with { Skip = PlanSkip.AlreadyThere };
            else if (File.Exists(candidate.Target) || Directory.Exists(candidate.Target))
                continue;
            taken.Add(candidate.Target);
            return candidate;
        }
    }

    /// <summary>
    /// The files whose contents are identical to an earlier one's, as index to index of the first. Only files of equal
    /// size are read. Online-only files without a known hash are never read (that would download them), and empty files
    /// and files that can't be read don't count as duplicates.
    /// </summary>
    private static Dictionary<int, int> FindDuplicates(List<PlannedMove> plan)
    {
        var hashed = plan.Select((p, index) => (p.File, Index: index))
            .Where(x => x.File.Size > 0)
            .GroupBy(x => x.File.Size)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g)
            .AsParallel().WithDegreeOfParallelism(4)
            .Select(x => (x.Index, Hash: ContentHash(x.File)))
            .ToList();
        var duplicates = new Dictionary<int, int>();
        foreach (var group in hashed.Where(x => x.Hash is not null).GroupBy(x => x.Hash))
        {
            var indexes = group.Select(x => x.Index).Order().ToList();
            foreach (var index in indexes.Skip(1))
                duplicates[index] = indexes[0];
        }
        return duplicates;
    }

    /// <summary>The SHA-256 from the database when the file is unchanged since the scan, otherwise of the file itself.</summary>
    private static string? ContentHash(FileRow file)
    {
        try
        {
            var info = new FileInfo(file.Path);
            if (!info.Exists)
                return null;
            if (file.Sha256 is not null && info.Length == file.Size && Schema.Utc(info.LastWriteTimeUtc) == file.ModifiedUtc)
                return file.Sha256;
            if (file.IsCloudFile || Extractor.IsCloudFile(info.Attributes))
                return null;
            using var stream = Extractor.OpenRead(file.Path);
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A file of the same name and size already at the target: most likely the same file, copied before.</summary>
    private static bool SameFileThere(PlannedMove move) =>
        File.Exists(move.Target) && new FileInfo(move.Target).Length == move.File.Size;

    /// <param name="move">Move rather than copy.</param>
    /// <param name="skipExisting">Leave files out when a file of the same name and size is already at the target, so a run can be repeated.</param>
    /// <param name="setDatesToBest">Give the copies the best date as their created and modified dates, as ImageArchiver does.</param>
    public static OperationResult Transfer(string databasePath, IReadOnlyList<PlannedMove> plan, bool move, bool skipExisting = true,
        bool setDatesToBest = false, IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var failed = new List<(string, string)>();
        var log = new List<string>();
        int done = 0, skipped = 0, i = 0;
        using var connection = Schema.Open(databasePath);
        var roots = LoadRoots(connection);
        foreach (var item in plan)
        {
            if (cancellationToken.IsCancellationRequested)
                return new OperationResult(done, skipped, failed, log, true);
            progress?.Report(new OperationProgress(i++, plan.Count, item.File.Path));
            if (item.Skip == PlanSkip.Duplicate)
            {
                skipped++;
                log.Add($"skipped   {item.File.Path}: duplicate of the file for {item.Target}");
                continue;
            }
            try
            {
                if (!File.Exists(item.File.Path))
                    throw new IOException("the file is gone; rescan to update the database");
                var caseOnly = item.Target.Equals(item.File.Path, StringComparison.OrdinalIgnoreCase);
                if (!caseOnly && File.Exists(item.Target))
                {
                    if (skipExisting && SameFileThere(item))
                    {
                        skipped++;
                        log.Add($"skipped   {item.File.Path}: {item.Target} is already there");
                        continue;
                    }
                    throw new IOException($"{item.Target} is taken");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(item.Target)!);
                if (move && caseOnly)
                {
                    // Windows names are case-insensitive, so a change of case only goes by way of another name.
                    var temporary = FreeName(item.File.Path + ".renaming");
                    File.Move(item.File.Path, temporary);
                    File.Move(temporary, item.Target);
                }
                else if (move)
                    File.Move(item.File.Path, item.Target);
                else
                    File.Copy(item.File.Path, item.Target);
                if (setDatesToBest && item.File.BestDateValue is { } best)
                {
                    File.SetCreationTime(item.Target, best);
                    File.SetLastWriteTime(item.Target, best);
                }

                // MoveRow updates the row's path, so keep where the file came from.
                var from = item.File.Path;
                using var transaction = connection.BeginTransaction();
                if (move)
                    MoveRow(connection, transaction, item.File, item.Target, roots);
                else
                    CopyRow(connection, transaction, item.File, item.Target, roots);
                MoveSidecar(connection, transaction, from, item.Target, move, roots);
                transaction.Commit();
                log.Add($"{(move ? "moved " : "copied")}    {from} -> {item.Target}");
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
            {
                failed.Add((item.File.Path, ex.Message));
            }
        }
        progress?.Report(new OperationProgress(plan.Count, plan.Count, null));
        return new OperationResult(done, skipped, failed, log, false);
    }

    /// <summary>Renames (or moves) files as planned, updating their rows.</summary>
    public static OperationResult Rename(string databasePath, IReadOnlyList<PlannedMove> plan,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default) =>
        Transfer(databasePath, plan, move: true, skipExisting: false, setDatesToBest: false, progress, cancellationToken);

    /// <summary>An XMP sidecar (photo.jpg.xmp or photo.xmp) goes along with its file, and so does its row.</summary>
    private static void MoveSidecar(SqliteConnection connection, SqliteTransaction transaction, string from, string to, bool move,
        List<Root> roots)
    {
        foreach (var (source, target) in new[]
                 {
                     (from + ".xmp", to + ".xmp"),
                     (Path.ChangeExtension(from, ".xmp"), Path.ChangeExtension(to, ".xmp")),
                 })
        {
            try
            {
                if (File.Exists(source) && !File.Exists(target))
                {
                    if (move) File.Move(source, target);
                    else File.Copy(source, target);
                    var id = Schema.Scalar(connection, "SELECT id FROM files WHERE path = @path", transaction, ("@path", source));
                    if (id is not null && FileQuery.ByIds(connection, [Convert.ToInt64(id)], transaction) is [var row])
                    {
                        if (move) MoveRow(connection, transaction, row, target, roots);
                        else CopyRow(connection, transaction, row, target, roots);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The sidecar isn't worth failing the file over.
            }
        }
    }

    // ---------------------------------------------------------------- the database side

    internal sealed record Root(long Id, string Path);

    internal static List<Root> LoadRoots(SqliteConnection connection)
    {
        var roots = new List<Root>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, path FROM roots";
        using var r = command.ExecuteReader();
        while (r.Read())
            roots.Add(new Root(r.GetInt64(0), r.GetString(1)));
        return roots;
    }

    /// <summary>The scanned folder a path is in (the deepest, when they nest), or null.</summary>
    internal static Root? RootOf(string path, List<Root> roots) =>
        roots.Where(r => path.StartsWith(Path.TrimEndingDirectorySeparator(r.Path) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .MaxBy(r => r.Path.Length);

    internal static void DeleteRow(SqliteConnection connection, SqliteTransaction? transaction, long id) =>
        Schema.Execute(connection, "DELETE FROM files WHERE id = @id", transaction, ("@id", id));

    /// <summary>Points a row at the file's new path. A file moved out of every scanned folder leaves the database.</summary>
    internal static void MoveRow(SqliteConnection connection, SqliteTransaction transaction, FileRow file, string target, List<Root> roots)
    {
        if (RootOf(target, roots) is not { } root)
        {
            DeleteRow(connection, transaction, file.Id);
            return;
        }
        Schema.Execute(connection, "DELETE FROM files WHERE path = @path AND id <> @id", transaction, ("@path", target), ("@id", file.Id));
        var name = Path.GetFileName(target);
        var extension = FileKinds.ExtensionOf(name);
        Schema.Execute(connection, """
            UPDATE files SET path = @path, directory = @directory, name = @name, extension = @extension, kind = @kind, root_id = @root
            WHERE id = @id
            """, transaction, ("@path", target), ("@directory", Path.GetDirectoryName(target)), ("@name", name),
            ("@extension", extension), ("@kind", FileKinds.Of(extension)), ("@root", root.Id), ("@id", file.Id));
        file.Path = target;
        file.Directory = Path.GetDirectoryName(target)!;
        file.Name = name;
        file.Extension = extension;
    }

    /// <summary>Gives rows of another list the paths that the same files have after a move or rename.</summary>
    public static void FollowMoves(IEnumerable<FileRow> listed, IEnumerable<FileRow> moved)
    {
        var byId = moved.ToDictionary(f => f.Id);
        foreach (var row in listed)
            if (byId.TryGetValue(row.Id, out var file))
                (row.Path, row.Directory, row.Name, row.Extension) = (file.Path, file.Directory, file.Name, file.Extension);
    }

    /// <summary>A copy into a scanned folder gets a copy of the row, with all its metadata.</summary>
    private static void CopyRow(SqliteConnection connection, SqliteTransaction transaction, FileRow file, string target, List<Root> roots)
    {
        if (RootOf(target, roots) is not { } root)
            return;
        Schema.Execute(connection, "DELETE FROM files WHERE path = @path", transaction, ("@path", target));
        var info = new FileInfo(target);
        var name = info.Name;
        var extension = FileKinds.ExtensionOf(name);
        var columns = Columns(connection, transaction, "files").Where(c => c != "id").ToList();
        var values = columns.Select(c => c switch
        {
            "path" => "@path",
            "directory" => "@directory",
            "name" => "@name",
            "extension" => "@extension",
            "kind" => "@kind",
            "root_id" => "@root",
            "created_utc" => "@created",
            "modified_utc" => "@modified",
            "accessed_utc" => "@modified",
            _ => c,
        });
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"INSERT INTO files({string.Join(", ", columns)}) SELECT {string.Join(", ", values)} FROM files WHERE id = @id RETURNING id";
        command.Parameters.AddWithValue("@path", target);
        command.Parameters.AddWithValue("@directory", info.DirectoryName);
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@extension", extension);
        command.Parameters.AddWithValue("@kind", FileKinds.Of(extension));
        command.Parameters.AddWithValue("@root", root.Id);
        command.Parameters.AddWithValue("@created", Schema.Utc(info.CreationTimeUtc));
        command.Parameters.AddWithValue("@modified", Schema.Utc(info.LastWriteTimeUtc));
        command.Parameters.AddWithValue("@id", file.Id);
        var newId = (long)command.ExecuteScalar()!;

        foreach (var table in new[] { "image_meta", "media_meta", "document_meta", "executable_meta", "locations", "file_dates", "metadata_tags", "image_quality" })
        {
            var rest = Columns(connection, transaction, table).Where(c => c != "file_id").ToList();
            Schema.Execute(connection,
                $"INSERT INTO {table}(file_id, {string.Join(", ", rest)}) SELECT @new, {string.Join(", ", rest)} FROM {table} WHERE file_id = @old",
                transaction, ("@new", newId), ("@old", file.Id));
        }
    }

    private static List<string> Columns(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
        var list = new List<string>();
        using var r = command.ExecuteReader();
        while (r.Read())
            list.Add(r.GetString(0));
        return list;
    }

    /// <summary>The path itself if it's free (on disk and in <paramref name="taken"/>), otherwise name_1.ext, name_2.ext and so on.</summary>
    internal static string FreeName(string path, ISet<string>? taken = null)
    {
        bool Free(string p) => !File.Exists(p) && !Directory.Exists(p) && taken?.Contains(p) != true;
        for (var n = 0; ; n++)
        {
            var candidate = Numbered(path, n);
            if (Free(candidate))
                return candidate;
        }
    }

    /// <summary>name.ext for 0, name_1.ext for 1 and so on.</summary>
    private static string Numbered(string path, int n) => n == 0 ? path
        : Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}_{n}{Path.GetExtension(path)}");
}
