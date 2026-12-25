using Microsoft.Data.Sqlite;

namespace ImageOrganizer.Core;

/// <summary>A file whose created or modified date isn't its best date.</summary>
public sealed record DateFix(FileRow File, DateTime Created, DateTime Modified, DateTime Best)
{
    public string Change => $"{Created:yyyy-MM-dd HH:mm:ss} / {Modified:yyyy-MM-dd HH:mm:ss} → {Best:yyyy-MM-dd HH:mm:ss}";
}

/// <summary>A file whose contents call for another extension, such as a PNG named .jpg.</summary>
public sealed record ExtensionFix(FileRow File, string NewExtension)
{
    public string NewName => System.IO.Path.ChangeExtension(File.Name, NewExtension);
}

/// <summary>
/// The source tools of ImageArchiver, worked from the database instead of a fresh walk of the folders: setting
/// files' dates to their best date, giving misnamed files the extension that fits their contents, and finding
/// files that can't be photos or videos (which <see cref="FileOps.Delete"/> then removes).
/// </summary>
public static class Fixes
{
    /// <summary>A difference this small can be the file system's own rounding (FAT/exFAT).</summary>
    private static readonly TimeSpan DateTolerance = TimeSpan.FromSeconds(2);

    // ---------------------------------------------------------------- dates

    /// <summary>
    /// Files whose created or modified date differs from their best date. By default only files whose best date
    /// comes from their metadata: for the others the best date is just the earlier of their own two dates.
    /// </summary>
    public static List<DateFix> FindDateFixes(string databasePath, FileFilter? filter = null, bool includeFileDated = false,
        CancellationToken cancellationToken = default)
    {
        var where = includeFileDated ? "" : $"best_date_source NOT IN ('{PhotoDate.FileCreatedSource}', '{PhotoDate.FileModifiedSource}')";
        var (rows, _) = FileQuery.Find(databasePath, (filter ?? new FileFilter()) with { Where = Combine(filter?.Where, where) }, int.MaxValue,
            cancellationToken: cancellationToken);
        var list = new List<DateFix>();
        foreach (var row in rows)
        {
            if (row.BestDateValue is not { } best || Schema.ParseUtc(row.CreatedUtc) is not { } created || Schema.ParseUtc(row.ModifiedUtc) is not { } modified)
                continue;
            var createdLocal = created.ToLocalTime();
            var modifiedLocal = modified.ToLocalTime();
            if ((createdLocal - best).Duration() >= DateTolerance || (modifiedLocal - best).Duration() >= DateTolerance)
                list.Add(new DateFix(row, createdLocal, modifiedLocal, best));
        }
        return list;
    }

    /// <summary>
    /// Sets each file's created and modified dates to its best date, and the database's copy of them, so a
    /// rescan still finds the file unchanged. The contents aren't touched, but the earlier dates are gone
    /// afterwards except in the returned log.
    /// </summary>
    public static OperationResult ApplyDateFixes(string databasePath, IReadOnlyList<DateFix> fixes,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var failed = new List<(string, string)>();
        var log = new List<string>();
        var done = 0;
        using var connection = Schema.Open(databasePath);
        var transaction = connection.BeginTransaction();
        try
        {
            for (var i = 0; i < fixes.Count; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                    return new OperationResult(done, 0, failed, log, true);
                var fix = fixes[i];
                try
                {
                    File.SetCreationTime(fix.File.Path, fix.Best);
                    File.SetLastWriteTime(fix.File.Path, fix.Best);
                    var info = new FileInfo(fix.File.Path);
                    Schema.Execute(connection, "UPDATE files SET created_utc = @created, modified_utc = @modified WHERE id = @id", transaction,
                        ("@created", Schema.Utc(info.CreationTimeUtc)), ("@modified", Schema.Utc(info.LastWriteTimeUtc)), ("@id", fix.File.Id));
                    log.Add($"dated     {fix.File.Path}: {fix.Change} ({fix.File.BestDateSource})");
                    done++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed.Add((fix.File.Path, ex.Message));
                }
                if (i % 200 == 199)
                {
                    transaction.Commit();
                    transaction.Dispose();
                    transaction = connection.BeginTransaction();
                }
                progress?.Report(new OperationProgress(i + 1, fixes.Count, fix.File.Path));
            }
        }
        finally
        {
            transaction.Commit();
            transaction.Dispose();
        }
        return new OperationResult(done, 0, failed, log, false);
    }

    // ---------------------------------------------------------------- extensions

    /// <summary>Files whose first bytes say they are something their extension doesn't fit, as recorded by the scan.</summary>
    public static List<ExtensionFix> FindExtensionFixes(string databasePath, FileFilter? filter = null, CancellationToken cancellationToken = default)
    {
        var checkedList = string.Join(", ", FileContent.CheckedExtensions.Select(e => $"'{e}'"));
        var (rows, _) = FileQuery.Find(databasePath, (filter ?? new FileFilter()) with
        {
            Where = Combine(filter?.Where, $"content_type IS NOT NULL AND content_type NOT IN ('unknown', 'empty') AND extension IN ({checkedList})"),
        }, int.MaxValue, cancellationToken: cancellationToken);
        return rows
            .Select(r => FileContent.BetterExtension(r.Extension, FileContent.ParseTypeName(r.ContentType)) is { } better ? new ExtensionFix(r, better) : null)
            .OfType<ExtensionFix>()
            .ToList();
    }

    /// <summary>
    /// Renames the files to their right extension, along with an XMP sidecar. A name that is taken gets _1, _2 and
    /// so on. Each file's contents are checked again first, since they may have changed since the scan.
    /// </summary>
    public static OperationResult ApplyExtensionFixes(string databasePath, IReadOnlyList<ExtensionFix> fixes,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var plan = new List<PlannedMove>();
        var failed = new List<(string, string)>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fix in fixes)
        {
            try
            {
                if (FileContent.TypeName(FileContent.Detect(fix.File.Path)) != fix.File.ContentType)
                    throw new IOException("its contents changed since the scan; rescan first");
                var target = FileOps.FreeName(System.IO.Path.ChangeExtension(fix.File.Path, "." + fix.NewExtension), taken);
                taken.Add(target);
                plan.Add(new PlannedMove(fix.File, target));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add((fix.File.Path, ex.Message));
            }
        }
        var result = FileOps.Rename(databasePath, plan, progress, cancellationToken);
        return result with { Failed = [.. failed, .. result.Failed] };
    }

    // ---------------------------------------------------------------- invalid files

    /// <summary>Files the scan found can't be photos or videos: empty, not any known image or video, or a JPEG cut off.</summary>
    public static List<FileRow> FindInvalid(string databasePath, FileFilter? filter = null, CancellationToken cancellationToken = default) =>
        FileQuery.Find(databasePath, (filter ?? new FileFilter()) with { ProblemsOnly = true }, int.MaxValue,
            cancellationToken: cancellationToken).Rows;

    /// <summary>How many JPEGs haven't been read to the end yet.</summary>
    public static long UncheckedJpegs(string databasePath)
    {
        using var connection = Schema.OpenReadOnly(databasePath);
        return Convert.ToInt64(Schema.Scalar(connection, "SELECT COUNT(*) FROM files WHERE content_type = 'jpeg' AND full_check = 0"));
    }

    /// <summary>
    /// Reads the JPEGs that haven't been read to the end, and records the ones cut off before the end of their image
    /// data. Cloud placeholders are left out unless asked for: reading one downloads it. Returns the number found incomplete.
    /// </summary>
    public static async Task<int> CheckJpegsAsync(string databasePath, bool readCloudFiles = false, int parallelism = 4,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var files = new List<(long Id, string Path, string? Modified)>();
        using (var connection = Schema.OpenReadOnly(databasePath))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = $"""
                SELECT id, path, modified_utc FROM files WHERE content_type = 'jpeg' AND full_check = 0
                {(readCloudFiles ? "" : "AND (attributes & 0x441400) = 0")} ORDER BY path
                """;
            using var r = command.ExecuteReader();
            while (r.Read())
                files.Add((r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        }

        var results = new System.Collections.Concurrent.ConcurrentQueue<(long Id, string? Problem, string? Modified)>();
        var done = 0;
        try
        {
            await Parallel.ForEachAsync(files,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism), CancellationToken = cancellationToken },
                (file, _) =>
                {
                    try
                    {
                        using var stream = Extractor.OpenRead(file.Path);
                        results.Enqueue((file.Id, Extractor.JpegCheck(stream), file.Modified));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                    progress?.Report(new OperationProgress(Interlocked.Increment(ref done), files.Count, file.Path));
                    return ValueTask.CompletedTask;
                });
        }
        catch (OperationCanceledException)
        {
            // What has been read is kept.
        }

        using var write = Schema.Open(databasePath);
        using var transaction = write.BeginTransaction();
        var incomplete = 0;
        foreach (var (id, problem, modified) in results)
        {
            Schema.Execute(write, "UPDATE files SET full_check = 1, problem = @problem WHERE id = @id AND modified_utc IS @modified", transaction,
                ("@problem", problem), ("@id", id), ("@modified", modified));
            if (problem is not null)
                incomplete++;
        }
        transaction.Commit();
        cancellationToken.ThrowIfCancellationRequested();
        return incomplete;
    }

    private static string? Combine(string? a, string? b) =>
        string.IsNullOrWhiteSpace(a) ? (string.IsNullOrWhiteSpace(b) ? null : b)
        : string.IsNullOrWhiteSpace(b) ? a : $"({a}) AND ({b})";
}
