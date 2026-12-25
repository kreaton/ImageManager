using System.Security.AccessControl;
using System.Security.Principal;
using ImageOrganizer.Core;
using Microsoft.Data.Sqlite;

namespace ImageOrganizer.Tests;

/// <summary>What a scan and hashing do when folders can't be read or the database can't be written to.</summary>
public sealed class RobustnessTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private readonly TestFolder _test = new();

    public void Dispose() => _test.Dispose();

    /// <summary>Makes every write of the given kind to the files table fail, as a full disk would.</summary>
    private void FailOn(string write)
    {
        using var connection = Schema.Open(_test.Database);
        Schema.Execute(connection, $"CREATE TRIGGER fail BEFORE {write} ON files BEGIN SELECT RAISE(ABORT, 'no room'); END");
    }

    [Fact]
    public async Task Files_in_a_folder_that_cannot_be_read_stay_in_the_database()
    {
        _test.Write("a.txt", "a");
        _test.Write("gone.txt", "gone");
        _test.Write(@"locked\b.txt", "b");
        _test.Write(@"locked\deeper\c.txt", "c");
        _test.Write(@"locked too\d.txt", "d"); // starts with the same name, but can be read
        await _test.Scan();
        File.Delete(Path.Combine(_test.Source, "gone.txt"));
        File.Delete(Path.Combine(_test.Source, "locked too", "d.txt"));

        var locked = new DirectoryInfo(Path.Combine(_test.Source, "locked"));
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var security = locked.GetAccessControl();
        security.AddAccessRule(rule);
        locked.SetAccessControl(security);
        try
        {
            var result = await _test.Scan();
            Assert.Equal((2L, 1), (result.Removed, result.UnreadFolders));
            Assert.Equal(["a.txt", "b.txt", "c.txt"], _test.Rows().Select(r => r.Name).Order());
        }
        finally
        {
            security.RemoveAccessRule(rule);
            locked.SetAccessControl(security);
        }

        // Readable again: what is gone goes.
        Directory.Delete(locked.FullName, recursive: true);
        Assert.Equal(2, (await _test.Scan()).Removed);
    }

    [Fact]
    public async Task A_scan_ends_with_the_error_when_the_files_cannot_be_stored()
    {
        for (var i = 0; i < 200; i++)
            _test.Write($"{i}.txt", "x");
        FailOn("INSERT");
        var options = new ScanOptions(_test.Source, _test.Database) { Parallelism = 2, QueueSize = 10 };
        await Assert.ThrowsAsync<SqliteException>(() => Task.Run(() => Scanner.RunAsync(options)).WaitAsync(Patience));
    }

    [Fact]
    public async Task A_running_query_stops_when_cancelled()
    {
        await _test.Scan();
        using var connection = Schema.OpenReadOnly(_test.Database);
        using var cancel = new CancellationTokenSource(200);
        const string endless = "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n) SELECT COUNT(*) FROM n";
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            Task.Run(() => Schema.Interruptible(connection, cancel.Token, () => Schema.Scalar(connection, endless))).WaitAsync(Patience));
    }

    [Fact]
    public async Task Cancelled_searches_and_removals_change_nothing()
    {
        _test.Write("a.txt", "x");
        await _test.Scan();
        var cancelled = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => Duplicates.Find(_test.Database, DuplicateKeys.Size, cancellationToken: cancelled));
        Assert.Throws<OperationCanceledException>(() => Fixes.FindInvalid(_test.Database, cancellationToken: cancelled));
        Assert.Throws<OperationCanceledException>(() => Scanner.RemoveRoot(_test.Database, _test.Source, cancelled));
        Assert.Single(_test.Rows());
    }

    [Fact]
    public async Task Hashing_ends_with_the_error_when_the_hashes_cannot_be_stored()
    {
        for (var i = 0; i < 1100; i++) // more than wait in line for the writer
            _test.Write($"{i}.txt", $"{i:0000}");
        await _test.Scan();
        FailOn("UPDATE OF sha256");
        await Assert.ThrowsAsync<SqliteException>(() =>
            Task.Run(() => Duplicates.HashCandidatesAsync(_test.Database, DuplicateKeys.Size)).WaitAsync(Patience));
    }
}
