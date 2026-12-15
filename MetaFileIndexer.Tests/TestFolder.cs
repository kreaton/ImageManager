using MetaFileIndexer.Core;
using MetaFileIndexer.Core.Geo;
using Microsoft.Data.Sqlite;

namespace MetaFileIndexer.Tests;

/// <summary>A temporary folder to scan, with its database next to it (not inside it).</summary>
internal sealed class TestFolder : IDisposable
{
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8];
    public static readonly byte[] Mp4 = [0, 0, 0, 0x18, .. "ftypmp42"u8, 0, 0, 0, 0, .. "isom"u8];

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "MetaFileIndexerTests", Guid.NewGuid().ToString("N"));
    public string Source => Path.Combine(Folder, "source");
    public string Database => Path.Combine(Folder, "files.db");

    public TestFolder() => Directory.CreateDirectory(Source);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { }
    }

    public string Write(string relative, byte[] data, DateTime? modifiedUtc = null)
    {
        var path = Path.Combine(Source, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
        if (modifiedUtc is not null)
            File.SetLastWriteTimeUtc(path, modifiedUtc.Value);
        return path;
    }

    public string Write(string relative, string text, DateTime? modifiedUtc = null) =>
        Write(relative, System.Text.Encoding.UTF8.GetBytes(text), modifiedUtc);

    public Task<ScanResult> Scan(IPlaceLocator? locator = null, bool verifyJpegs = false) =>
        Scanner.RunAsync(new ScanOptions(Source, Database) { Locator = locator, VerifyJpegs = verifyJpegs, Parallelism = 2 });

    public object? Scalar(string sql)
    {
        using var connection = Schema.OpenReadOnly(Database);
        return Schema.Scalar(connection, sql);
    }

    public long Count(string sql) => Convert.ToInt64(Scalar(sql));

    public List<FileRow> Rows(FileFilter? filter = null) => FileQuery.Find(Database, filter ?? new FileFilter()).Rows;

    public FileRow Row(string name) => Rows().Single(r => r.Name == name);
}
