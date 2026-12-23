using System.Diagnostics;
using System.IO.Enumeration;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;

namespace ImageManager.Core;

/// <summary>
/// Scans a folder tree into the database. The work runs as a pipeline:
/// one thread walks the folders (cheap: the directory listing already has size, dates and attributes),
/// <see cref="ScanOptions.Parallelism"/> workers read metadata, and one writer puts the results in the
/// database in batched transactions (SQLite has a single writer anyway).
/// A rescan of the same folder only reads files whose size or modified date changed, and removes the
/// rows of files that are gone. When <see cref="ScanOptions.Locator"/> is set, every GPS position read gets its
/// place while the file is stored. Nothing here depends on the UI, so a future folder watcher or service can call
/// <see cref="RunAsync"/> the same way to keep a database up to date.
/// </summary>
public static class Scanner
{
    private const int BatchSize = 500;
    private static readonly TimeSpan BatchInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(200);

    public static async Task<ScanResult> RunAsync(ScanOptions options, IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var root = NormalizeRoot(options.Root);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"The folder {root} doesn't exist.");

        var drive = DriveProbe.Describe(root);
        var parallelism = options.Parallelism > 0 ? options.Parallelism : drive.RecommendedParallelism;
        var databasePath = Path.GetFullPath(options.DatabasePath);
        var counters = new Counters();
        var clock = Stopwatch.StartNew();

        using var connection = Schema.Open(databasePath);
        var startedAt = Schema.Utc(DateTime.UtcNow);
        DatabaseLocation.FollowMove(connection, databasePath);
        var rootId = GetRootId(connection, root, DatabaseLocation.RelativeToDatabase(databasePath, root), startedAt);
        var scanId = InsertScan(connection, rootId, startedAt, parallelism, drive.Description);
        var existing = LoadExisting(connection, rootId);
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            databasePath, databasePath + "-wal", databasePath + "-shm", databasePath + "-journal",
        };

        using var reporting = new CancellationTokenSource();
        var phase = ScanPhase.Scanning;
        ScanProgress Snapshot() => new(phase, counters.Found, counters.Processed, counters.Unchanged, counters.Errors,
            counters.Bytes, counters.Located, counters.Current, clock.Elapsed);
        var reporter = progress is null ? Task.CompletedTask : Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(ProgressInterval);
            try
            {
                while (await timer.WaitForNextTickAsync(reporting.Token))
                    progress.Report(Snapshot());
            }
            catch (OperationCanceledException)
            {
            }
        });

        var work = Channel.CreateBounded<FoundFile>(new BoundedChannelOptions(4000) { SingleWriter = true });
        var results = Channel.CreateBounded<ProcessedFile>(new BoundedChannelOptions(4000) { SingleReader = true });

        var writer = Task.Run(() => WriteResults(connection, rootId, results.Reader, counters));

        var cancelled = false;
        var enumerator = Task.Run(async () =>
        {
            try
            {
                foreach (var file in Enumerate(root, options.IncludeHidden, counters))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (skip.Contains(file.Path) || DatabaseLocation.IsDatabaseFile(file.Name))
                        continue;
                    counters.AddFound(file.Size);

                    long? existingId = null;
                    if (existing.Remove(file.Path, out var known))
                    {
                        existingId = known.Id;
                        if (!options.FullRescan && known.Size == file.Size && known.Extractor == Schema.ExtractorVersion &&
                            known.Modified == Schema.Utc(file.ModifiedUtc) && !NeedsQuality(options, file, known))
                        {
                            counters.AddUnchanged();
                            continue;
                        }
                    }
                    await work.Writer.WriteAsync(file with { ExistingId = existingId }, cancellationToken);
                }
            }
            finally
            {
                work.Writer.Complete();
            }
        }, cancellationToken);

        var workers = Parallel.ForEachAsync(work.Reader.ReadAllAsync(cancellationToken),
            new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellationToken },
            async (file, token) =>
            {
                counters.Current = file.Path;
                var processed = Extractor.Process(file, options.StoreAllTags, options.ReadCloudFiles, options.VerifyJpegs,
                    options.CheckQuality);
                if (processed.Gps is { } gps && options.Locator is { } locator)
                {
                    processed.Place = locator.Locate(gps.Latitude, gps.Longitude);
                    processed.LocatedWith = locator.Stamp;
                    if (processed.Place is not null)
                        counters.AddLocated();
                }
                await results.Writer.WriteAsync(processed, token);
            });

        try
        {
            await Task.WhenAll(enumerator, workers);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        finally
        {
            results.Writer.TryComplete();
        }
        // The writer is never cancelled: what has been read is kept.
        await writer;

        long removed = 0;
        if (!cancelled)
        {
            phase = ScanPhase.Finishing;
            removed = RemoveMissing(connection, existing.Values.Select(v => v.Id));
        }

        phase = ScanPhase.Finishing;
        var result = new ScanResult(scanId, counters.Found, counters.Added, counters.Updated, counters.Unchanged, removed,
            counters.Located, counters.Errors, counters.Bytes, parallelism, drive.Description, cancelled, clock.Elapsed);
        FinishScan(connection, scanId, rootId, result);

        phase = ScanPhase.Done;
        reporting.Cancel();
        await reporter;
        progress?.Report(Snapshot());
        return result;
    }

    /// <summary>"D:\Photos\" → "D:\Photos"; a drive root keeps its backslash.</summary>
    public static string NormalizeRoot(string folder)
    {
        var full = Path.GetFullPath(folder);
        var trimmed = Path.TrimEndingDirectorySeparator(full);
        return Path.GetPathRoot(full) == full ? full : trimmed;
    }

    /// <summary>Forgets a scanned folder: its files' rows go, the files themselves stay where they are.</summary>
    public static long RemoveRoot(string databasePath, string root)
    {
        using var connection = Schema.Open(databasePath);
        var files = Convert.ToInt64(Schema.Scalar(connection,
            "SELECT COUNT(*) FROM files WHERE root_id = (SELECT id FROM roots WHERE path = @path)", ("@path", NormalizeRoot(root))));
        Schema.Execute(connection, "DELETE FROM roots WHERE path = @path", null, ("@path", NormalizeRoot(root)));
        return files;
    }

    // ---------------------------------------------------------------- walking the folders

    private static IEnumerable<FoundFile> Enumerate(string root, bool includeHidden, Counters counters)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip = includeHidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
        };
        // A drive root's own "System Volume Information" and similar are hidden+system; with
        // IncludeHidden they are tried and counted as inaccessible when access is denied.
        return new FileEnumerator(root, options, counters);
    }

    private sealed class FileEnumerator(string root, EnumerationOptions options, Counters counters)
        : FileSystemEnumerator<FoundFile>(root, options), IEnumerable<FoundFile>
    {
        protected override bool ShouldIncludeEntry(ref FileSystemEntry entry) => !entry.IsDirectory;

        // Junctions and symbolic links to folders could loop or leave the tree, so they aren't followed.
        protected override bool ShouldRecurseIntoEntry(ref FileSystemEntry entry) =>
            (entry.Attributes & FileAttributes.ReparsePoint) == 0;

        protected override FoundFile TransformEntry(ref FileSystemEntry entry) => new(
            entry.ToFullPath(),
            entry.Directory.ToString(),
            entry.FileName.ToString(),
            entry.Length,
            entry.CreationTimeUtc.UtcDateTime,
            entry.LastWriteTimeUtc.UtcDateTime,
            entry.LastAccessTimeUtc.UtcDateTime,
            entry.Attributes,
            null);

        /// <summary>Folders that can't be listed (access denied, gone) are counted and skipped.</summary>
        protected override bool ContinueOnError(int error)
        {
            counters.AddError();
            return true;
        }

        public IEnumerator<FoundFile> GetEnumerator() => this;
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => this;
    }

    // ---------------------------------------------------------------- database

    private sealed record Existing(long Id, long Size, string? Modified, int Extractor, bool HasQuality);

    /// <summary>
    /// An unchanged photo is read again when the quality check is on and it has none yet, or no dHash (scanned before
    /// the check or the look-alike search existed, or with it off), unless it is a cloud placeholder that won't be opened.
    /// </summary>
    private static bool NeedsQuality(ScanOptions options, FoundFile file, Existing known) =>
        options.CheckQuality && !known.HasQuality && file.Size > 0 &&
        ImageQuality.Supports(FileKinds.ExtensionOf(file.Name)) &&
        (options.ReadCloudFiles || !Extractor.IsCloudFile(file.Attributes));

    private static long GetRootId(SqliteConnection connection, string root, string? relative, string now)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO roots(path, first_scan, last_scan, relative_path) VALUES (@path, @now, @now, @relative)
            ON CONFLICT(path) DO UPDATE SET last_scan = excluded.last_scan, relative_path = excluded.relative_path
            RETURNING id
            """;
        command.Parameters.AddWithValue("@path", root);
        command.Parameters.AddWithValue("@relative", (object?)relative ?? DBNull.Value);
        command.Parameters.AddWithValue("@now", now);
        return (long)command.ExecuteScalar()!;
    }

    private static long InsertScan(SqliteConnection connection, long rootId, string startedAt, int parallelism, string drive)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO scans(root_id, started_at, parallelism, drive) VALUES (@root, @started, @parallelism, @drive)
            RETURNING id
            """;
        command.Parameters.AddWithValue("@root", rootId);
        command.Parameters.AddWithValue("@started", startedAt);
        command.Parameters.AddWithValue("@parallelism", parallelism);
        command.Parameters.AddWithValue("@drive", drive);
        return (long)command.ExecuteScalar()!;
    }

    private static void FinishScan(SqliteConnection connection, long scanId, long rootId, ScanResult result)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE scans SET finished_at = @finished, files_seen = @seen, files_added = @added, files_updated = @updated,
                files_unchanged = @unchanged, files_removed = @removed, files_located = @located, errors = @errors,
                bytes_total = @bytes, cancelled = @cancelled
            WHERE id = @id;
            UPDATE roots SET last_scan = @finished WHERE id = @root;
            """;
        command.Parameters.AddWithValue("@finished", Schema.Utc(DateTime.UtcNow));
        command.Parameters.AddWithValue("@seen", result.Seen);
        command.Parameters.AddWithValue("@added", result.Added);
        command.Parameters.AddWithValue("@updated", result.Updated);
        command.Parameters.AddWithValue("@unchanged", result.Unchanged);
        command.Parameters.AddWithValue("@removed", result.Removed);
        command.Parameters.AddWithValue("@located", result.Located);
        command.Parameters.AddWithValue("@errors", result.Errors);
        command.Parameters.AddWithValue("@bytes", result.BytesTotal);
        command.Parameters.AddWithValue("@cancelled", result.Cancelled ? 1 : 0);
        command.Parameters.AddWithValue("@id", scanId);
        command.Parameters.AddWithValue("@root", rootId);
        command.ExecuteNonQuery();
    }

    private static Dictionary<string, Existing> LoadExisting(SqliteConnection connection, long rootId)
    {
        var existing = new Dictionary<string, Existing>(StringComparer.OrdinalIgnoreCase);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT f.id, f.path, f.size, f.modified_utc, f.extractor,
                   q.file_id IS NOT NULL AND (q.dhash IS NOT NULL OR q.error IS NOT NULL)
            FROM files f LEFT JOIN image_quality q ON q.file_id = f.id
            WHERE f.root_id = @root
            """;
        command.Parameters.AddWithValue("@root", rootId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            existing[reader.GetString(1)] = new(reader.GetInt64(0), reader.GetInt64(2),
                reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetInt32(4), reader.GetInt64(5) != 0);
        return existing;
    }

    private static async Task WriteResults(SqliteConnection connection, long rootId, ChannelReader<ProcessedFile> results, Counters counters)
    {
        using var writer = new DatabaseWriter(connection, rootId);
        var sinceCommit = Stopwatch.StartNew();
        var pending = 0;
        writer.Begin();
        try
        {
            await foreach (var file in results.ReadAllAsync())
            {
                writer.Write(file);
                if (file.File.ExistingId is null) counters.AddAdded(); else counters.AddUpdated();
                if (file.Error is not null) counters.AddError();
                counters.AddProcessed();
                if (++pending >= BatchSize || sinceCommit.Elapsed >= BatchInterval)
                {
                    writer.Commit();
                    writer.Begin();
                    pending = 0;
                    sinceCommit.Restart();
                }
            }
        }
        finally
        {
            writer.Commit();
        }
    }

    private static long RemoveMissing(SqliteConnection connection, IEnumerable<long> ids)
    {
        long removed = 0;
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM files WHERE id = @id";
        var id = command.Parameters.Add("@id", SqliteType.Integer);
        foreach (var value in ids)
        {
            id.Value = value;
            removed += command.ExecuteNonQuery();
        }
        transaction.Commit();
        return removed;
    }

    // ---------------------------------------------------------------- counters

    internal sealed class Counters
    {
        private long _found, _processed, _unchanged, _errors, _bytes, _added, _updated, _located;
        public long Found => Interlocked.Read(ref _found);
        public long Processed => Interlocked.Read(ref _processed) + Unchanged;
        public long Unchanged => Interlocked.Read(ref _unchanged);
        public long Errors => Interlocked.Read(ref _errors);
        public long Bytes => Interlocked.Read(ref _bytes);
        public long Added => Interlocked.Read(ref _added);
        public long Updated => Interlocked.Read(ref _updated);
        public long Located => Interlocked.Read(ref _located);
        public volatile string? Current;

        public void AddFound(long size)
        {
            Interlocked.Increment(ref _found);
            Interlocked.Add(ref _bytes, size);
        }
        public void AddProcessed() => Interlocked.Increment(ref _processed);
        public void AddUnchanged() => Interlocked.Increment(ref _unchanged);
        public void AddError() => Interlocked.Increment(ref _errors);
        public void AddAdded() => Interlocked.Increment(ref _added);
        public void AddUpdated() => Interlocked.Increment(ref _updated);
        public void AddLocated() => Interlocked.Increment(ref _located);
    }
}
