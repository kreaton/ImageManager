using System.Data;
using Microsoft.Data.Sqlite;

namespace MetaFileIndexer.Core;

public sealed record RootInfo(long Id, string Path, string? LastScan, long Files, long Bytes)
{
    public override string ToString() => Path;
}

public sealed record Overview(long Files, long Bytes, long Folders, long Roots, long Extensions, long WithErrors,
    string? LastScan, long ImageCount, long MediaCount, long DocumentCount, long ExecutableCount, long TagCount,
    long HashedFiles, long DatabaseBytes, long WithGps, long Located, long Problems, long Dated);

public sealed record KindStat(string Kind, long Files, long Bytes, double Percent);
public sealed record ExtensionStat(string Extension, string Kind, long Files, long Bytes, long AverageBytes, long LargestBytes, double Percent);
public sealed record FileStat(string Path, string Name, string Extension, long Size, string? Modified);
public sealed record FolderStat(string Path, long Files, long Bytes, long DirectFiles, long DirectBytes);
public sealed record YearStat(int Year, long Files, long Bytes, long Photos, long Videos);
public sealed record MonthStat(string Month, long Files, long Bytes, long Photos, long Videos);
public sealed record PlaceStat(string Country, string Region, string Place, long Files, string? First, string? Last);
public sealed record CountStat(string Name, long Files, long Bytes, double Percent);
public sealed record ContentStat(string Extension, string ContentType, long Files, bool Fits);
public sealed record CameraStat(string Camera, long Photos, string? First, string? Last);
public sealed record ErrorStat(string Path, string Error);

/// <summary>Read-only statistics over a database. A null root means all roots.</summary>
public sealed class Statistics(string databasePath) : IDisposable
{
    private readonly SqliteConnection _connection = Schema.OpenReadOnly(databasePath);

    public string DatabasePath { get; } = databasePath;

    public IReadOnlyList<RootInfo> Roots() => Query("""
        SELECT r.id, r.path, r.last_scan, COUNT(f.id), COALESCE(SUM(f.size), 0)
        FROM roots r LEFT JOIN files f ON f.root_id = r.id
        GROUP BY r.id ORDER BY r.path
        """, null, r => new RootInfo(r.GetInt64(0), r.GetString(1), Str(r, 2), r.GetInt64(3), r.GetInt64(4)));

    public Overview Overview(long? root)
    {
        var where = root is null ? "" : "WHERE f.root_id = @root";
        var join = root is null ? "" : "JOIN files f ON f.id = m.file_id AND f.root_id = @root";
        long Count(string sql) => Query(sql, root, r => r.GetInt64(0))[0];

        var totals = Query($"""
            SELECT COUNT(*), COALESCE(SUM(size), 0), COUNT(DISTINCT directory), COUNT(DISTINCT extension),
                   COUNT(error), COUNT(sha256)
            FROM files f {where}
            """, root, r => (Files: r.GetInt64(0), Bytes: r.GetInt64(1), Folders: r.GetInt64(2), Extensions: r.GetInt64(3),
                Errors: r.GetInt64(4), Hashed: r.GetInt64(5)))[0];
        var lastScan = Query(root is null ? "SELECT MAX(last_scan) FROM roots" : "SELECT last_scan FROM roots WHERE id = @root",
            root, r => Str(r, 0)).FirstOrDefault();

        return new Overview(
            totals.Files, totals.Bytes, totals.Folders,
            Count(root is null ? "SELECT COUNT(*) FROM roots" : "SELECT 1"),
            totals.Extensions, totals.Errors, lastScan,
            Count($"SELECT COUNT(*) FROM image_meta m {join}"),
            Count($"SELECT COUNT(*) FROM media_meta m {join}"),
            Count($"SELECT COUNT(*) FROM document_meta m {join}"),
            Count($"SELECT COUNT(*) FROM executable_meta m {join}"),
            Count($"SELECT COUNT(*) FROM metadata_tags m {join}"),
            totals.Hashed,
            File.Exists(DatabasePath) ? new FileInfo(DatabasePath).Length : 0,
            Count($"SELECT COUNT(*) FROM locations m {join}"),
            Count($"SELECT COUNT(*) FROM locations m {join} WHERE m.place IS NOT NULL"),
            Count($"SELECT COUNT(*) FROM files f WHERE problem IS NOT NULL {(root is null ? "" : "AND f.root_id = @root")}"),
            Count($"SELECT COUNT(*) FROM files f WHERE best_date_source NOT IN ('file_created', 'file_modified') {(root is null ? "" : "AND f.root_id = @root")}"));
    }

    public IReadOnlyList<KindStat> Kinds(long? root) => Query($"""
        SELECT kind, COUNT(*), SUM(size), 100.0 * SUM(size) / MAX(1, (SELECT SUM(size) FROM files f {RootWhere(root)}))
        FROM files f {RootWhere(root)}
        GROUP BY kind ORDER BY SUM(size) DESC
        """, root, r => new KindStat(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetDouble(3)));

    public IReadOnlyList<ExtensionStat> Extensions(long? root) => Query($"""
        SELECT extension, MIN(kind), COUNT(*), SUM(size), CAST(AVG(size) AS INTEGER), MAX(size),
               100.0 * SUM(size) / MAX(1, (SELECT SUM(size) FROM files f {RootWhere(root)}))
        FROM files f {RootWhere(root)}
        GROUP BY extension ORDER BY SUM(size) DESC
        """, root, r => new ExtensionStat(r.GetString(0) is "" ? "(none)" : r.GetString(0), r.GetString(1),
            r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), r.GetInt64(5), r.GetDouble(6)));

    public IReadOnlyList<FileStat> LargestFiles(long? root, int count = 500) => Query($"""
        SELECT path, name, extension, size, modified_utc FROM files f {RootWhere(root)}
        ORDER BY size DESC LIMIT {count}
        """, root, r => new FileStat(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), Str(r, 4)));

    /// <summary>Folder sizes including everything below them, within the scanned roots.</summary>
    public IReadOnlyList<FolderStat> LargestFolders(long? root, int count = 500)
    {
        var roots = Roots().Where(r => root is null || r.Id == root).Select(r => r.Path).ToList();
        var direct = Query($"""
            SELECT directory, COUNT(*), SUM(size) FROM files f {RootWhere(root)} GROUP BY directory
            """, root, r => (Path: r.GetString(0), Files: r.GetInt64(1), Bytes: r.GetInt64(2)));

        var totals = new Dictionary<string, (long Files, long Bytes, long DirectFiles, long DirectBytes)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, files, bytes) in direct)
        {
            var top = roots.Where(r => IsUnder(path, r)).MaxBy(r => r.Length);
            for (var folder = path; folder is not null; folder = Path.GetDirectoryName(folder))
            {
                var t = totals.GetValueOrDefault(folder);
                totals[folder] = folder.Equals(path, StringComparison.OrdinalIgnoreCase)
                    ? (t.Files + files, t.Bytes + bytes, t.DirectFiles + files, t.DirectBytes + bytes)
                    : (t.Files + files, t.Bytes + bytes, t.DirectFiles, t.DirectBytes);
                if (top is null || folder.Equals(top, StringComparison.OrdinalIgnoreCase))
                    break;
            }
        }
        return totals.OrderByDescending(t => t.Value.Bytes).Take(count)
            .Select(t => new FolderStat(t.Key, t.Value.Files, t.Value.Bytes, t.Value.DirectFiles, t.Value.DirectBytes))
            .ToList();
    }

    private static bool IsUnder(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Files by the year of their best date (for photos and videos, mostly when they were taken).</summary>
    public IReadOnlyList<YearStat> Years(long? root) => Query($"""
        SELECT CAST(substr(best_date, 1, 4) AS INTEGER) AS year, COUNT(*), SUM(size),
               SUM(kind = 'image'), SUM(kind = 'video')
        FROM files f WHERE best_date IS NOT NULL {(root is null ? "" : "AND f.root_id = @root")}
        GROUP BY year ORDER BY year DESC
        """, root, r => new YearStat(r.GetInt32(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4)));

    public IReadOnlyList<MonthStat> Months(long? root) => Query($"""
        SELECT substr(best_date, 1, 7) AS month, COUNT(*), SUM(size), SUM(kind = 'image'), SUM(kind = 'video')
        FROM files f WHERE best_date IS NOT NULL {(root is null ? "" : "AND f.root_id = @root")}
        GROUP BY month ORDER BY month DESC
        """, root, r => new MonthStat(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4)));

    /// <summary>Where the best dates come from: EXIF, GPS, QuickTime… or only the file system.</summary>
    public IReadOnlyList<CountStat> DateSources(long? root) => Counts("COALESCE(best_date_source, '(none)')", root);

    /// <summary>Photos and videos per kind of content, as told by their first bytes.</summary>
    public IReadOnlyList<CountStat> ContentTypes(long? root) => Counts("COALESCE(content_type, '(not read)')", root, "kind IN ('image', 'video')");

    public IReadOnlyList<CountStat> Problems(long? root) => Counts("problem", root, "problem IS NOT NULL");

    /// <summary>Each extension with what the files under it really are, and whether that fits.</summary>
    public IReadOnlyList<ContentStat> ExtensionContents(long? root) => Query($"""
        SELECT extension, content_type, COUNT(*) FROM files f
        WHERE content_type IS NOT NULL {(root is null ? "" : "AND f.root_id = @root")}
        GROUP BY extension, content_type ORDER BY extension, COUNT(*) DESC
        """, root, r => new ContentStat(r.GetString(0), r.GetString(1), r.GetInt64(2),
            r.GetString(1) is not ("unknown" or "empty") &&
            (!FileContent.CheckedExtensions.Contains(r.GetString(0)) || FileContent.Fits(r.GetString(0), FileContent.ParseTypeName(r.GetString(1))))));

    private IReadOnlyList<CountStat> Counts(string expression, long? root, string? condition = null)
    {
        var where = string.Join(" AND ", new[] { condition, root is null ? null : "f.root_id = @root" }.Where(c => c is not null));
        where = where.Length == 0 ? "" : "WHERE " + where;
        return Query($"""
            SELECT {expression} AS name, COUNT(*), SUM(size), 100.0 * COUNT(*) / MAX(1, (SELECT COUNT(*) FROM files f {where}))
            FROM files f {where} GROUP BY 1 ORDER BY COUNT(*) DESC
            """, root, r => new CountStat(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetDouble(3)));
    }

    /// <summary>Photos and videos per country, region or place, with the first and last date there.</summary>
    public IReadOnlyList<PlaceStat> Places(long? root, string level = "place") => Query($"""
        SELECT COALESCE(l.country, '(not located)'), {(level is "region" or "place" ? "COALESCE(l.region, '')" : "''")},
               {(level == "place" ? "COALESCE(l.place, '')" : "''")}, COUNT(*), MIN(f.best_date), MAX(f.best_date)
        FROM locations l JOIN files f ON f.id = l.file_id
        {(root is null ? "" : "WHERE f.root_id = @root")}
        GROUP BY 1, 2, 3 ORDER BY COUNT(*) DESC
        """, root, r => new PlaceStat(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), Str(r, 4), Str(r, 5)));

    public IReadOnlyList<CameraStat> Cameras(long? root) => Query($"""
        -- "Canon" + "Canon PowerShot A460" shows as "Canon PowerShot A460".
        SELECT CASE WHEN i.model LIKE TRIM(i.make) || '%' THEN TRIM(i.model)
                    ELSE TRIM(COALESCE(i.make, '') || ' ' || COALESCE(i.model, '')) END AS camera, COUNT(*),
               MIN(f.best_date), MAX(f.best_date)
        FROM (SELECT file_id, make, model FROM image_meta UNION ALL SELECT file_id, make, model FROM media_meta) i
        JOIN files f ON f.id = i.file_id
        WHERE (i.make IS NOT NULL OR i.model IS NOT NULL) {(root is null ? "" : "AND f.root_id = @root")}
        GROUP BY camera ORDER BY COUNT(*) DESC
        """, root, r => new CameraStat(r.GetString(0), r.GetInt64(1), Str(r, 2), Str(r, 3)));

    public IReadOnlyList<ErrorStat> Errors(long? root, int count = 2000) => Query($"""
        SELECT path, error FROM files f WHERE error IS NOT NULL {(root is null ? "" : "AND f.root_id = @root")}
        ORDER BY path LIMIT {count}
        """, root, r => new ErrorStat(r.GetString(0), r.GetString(1)));

    /// <summary>Runs any query (the connection is read-only) and returns at most <paramref name="maxRows"/> rows.</summary>
    public DataTable RunSql(string sql, int maxRows = 10_000)
    {
        lock (_connection)
            return RunSqlLocked(sql, maxRows);
    }

    private DataTable RunSqlLocked(string sql, int maxRows)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var table = new DataTable();
        for (var i = 0; i < reader.FieldCount; i++)
        {
            var name = reader.GetName(i);
            var unique = name;
            for (var n = 2; table.Columns.Contains(unique); n++)
                unique = $"{name}_{n}";
            table.Columns.Add(unique, typeof(object));
        }
        var values = new object[reader.FieldCount];
        while (table.Rows.Count < maxRows && reader.Read())
        {
            reader.GetValues(values);
            table.Rows.Add(values);
        }
        return table;
    }

    private static string RootWhere(long? root) => root is null ? "" : "WHERE f.root_id = @root";

    private static string? Str(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    /// <summary>One connection serves queries started from several background tasks, one at a time.</summary>
    private List<T> Query<T>(string sql, long? root, Func<SqliteDataReader, T> map)
    {
        lock (_connection)
            return QueryLocked(sql, root, map);
    }

    private List<T> QueryLocked<T>(string sql, long? root, Func<SqliteDataReader, T> map)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        if (root is not null)
            command.Parameters.AddWithValue("@root", root);
        using var reader = command.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
            list.Add(map(reader));
        return list;
    }

    public void Dispose()
    {
        lock (_connection)
            _connection.Dispose();
    }
}
