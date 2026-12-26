using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace ImageOrganizer.Core;

/// <summary>One file as the lists show it.</summary>
public sealed class FileRow
{
    public long Id { get; init; }
    public long RootId { get; init; }
    public required string Path { get; set; }
    public required string Directory { get; set; }
    public required string Name { get; set; }
    public required string Extension { get; set; }
    public required string Kind { get; init; }
    public long Size { get; init; }
    public string? CreatedUtc { get; set; }
    public string? ModifiedUtc { get; set; }
    public string? BestDate { get; init; }
    public string? BestDateSource { get; init; }
    public string? ContentType { get; init; }
    public string? Problem { get; init; }
    public string? Sha256 { get; init; }
    public string? Camera { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public double? Duration { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public string? Place { get; init; }
    public string? Region { get; init; }
    public string? Country { get; init; }
    public int Attributes { get; init; }

    /// <summary>The quality check (see <see cref="QualityReport"/>); null for files it wasn't made on.</summary>
    public double? Sharpness { get; init; }
    public double? Brightness { get; init; }
    public double? Contrast { get; init; }

    /// <summary>Short labels such as "dark, blurry"; null when none were found or the check wasn't made.</summary>
    public string? QualityProblems { get; init; }

    /// <summary>Why the picture couldn't be measured.</summary>
    public string? QualityError { get; init; }

    /// <summary>The problems found, "good" when none, "not read" when the picture couldn't be decoded, empty when not checked.</summary>
    public string? Quality =>
        QualityError is not null ? "not read" : QualityProblems ?? (Sharpness is null ? null : "good");

    public DateTime? BestDateValue => Schema.ParseLocal(BestDate);

    /// <summary>The file's own modified date, in local time.</summary>
    public DateTime? FileDateValue => Schema.ParseUtc(ModifiedUtc)?.ToLocalTime();

    /// <summary>
    /// "differs" when the best date isn't the file's own date (Explorer's Date modified, to within 2 seconds for
    /// file systems that round it), so a date taken from the metadata stands out; empty otherwise.
    /// </summary>
    public string? DateDiffers =>
        BestDateValue is { } best && (Schema.ParseUtc(ModifiedUtc)?.ToLocalTime() is not { } file || Math.Abs((best - file).TotalSeconds) > 2)
            ? "differs" : null;
    public string? Dimensions => Width is > 0 && Height is > 0 ? $"{Width} × {Height}" : null;
    public string? Location => Place is null ? null : string.Join(", ", new[] { Place, Region, Country }.Where(p => !string.IsNullOrEmpty(p)));
    public string? Coordinates => Latitude is { } lat && Longitude is { } lon
        ? string.Create(CultureInfo.InvariantCulture, $"{lat:0.00000}, {lon:0.00000}") : null;
    public bool IsCloudFile => Extractor.IsCloudFile((FileAttributes)Attributes);

    /// <summary>Set by the duplicates view: the group a row belongs to and whether it is the copy to keep.</summary>
    public int Group { get; set; }
    public bool Keep { get; set; }

    /// <summary>Set by the look-alike search: how many of the 64 dHash bits differ from the group's first photo.</summary>
    public int? Distance { get; set; }
}

/// <summary>What to list. Empty properties don't filter.</summary>
public sealed record FileFilter
{
    public long? RootId { get; init; }

    /// <summary>Part of the name, or a pattern with * and ? such as IMG_*.jpg.</summary>
    public string? Name { get; init; }

    /// <summary>Part of the folder path.</summary>
    public string? Folder { get; init; }

    /// <summary>Extensions, with or without the dot, any of which fits: a <see cref="ChoiceList"/> such as "jpg heic" or "not jpg heic".</summary>
    public string? Extensions { get; init; }

    /// <summary>Kinds (see <see cref="FileKinds"/>), any of which fits: a <see cref="ChoiceList"/> too.</summary>
    public string? Kinds { get; init; }

    public long? MinSize { get; init; }
    public long? MaxSize { get; init; }

    /// <summary>The best date, from and to, both days included.</summary>
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }

    public string? Country { get; init; }
    public string? Region { get; init; }

    /// <summary>Part of the place name.</summary>
    public string? Place { get; init; }

    /// <summary>The camera as <see cref="FileRow.Camera"/> has it, or "(none)" for files without one.</summary>
    public string? Camera { get; init; }

    public bool? HasGps { get; init; }
    public bool ProblemsOnly { get; init; }

    /// <summary>What the quality check found and measured; null when it doesn't matter.</summary>
    public QualityFilter? Quality { get; init; }

    /// <summary>A condition in SQL on file_view (columns such as size, best_date, make, country), for anything else.</summary>
    public string? Where { get; init; }

    /// <summary>Whether every file fits.</summary>
    public bool IsEmpty => this == new FileFilter();
}

/// <summary>Reads lists of files and the values to filter by.</summary>
public static class FileQuery
{
    /// <summary>The files with the tables that <see cref="BuildWhere"/> uses.</summary>
    internal const string From = """
        FROM files f
        LEFT JOIN image_meta i ON i.file_id = f.id
        LEFT JOIN media_meta m ON m.file_id = f.id
        LEFT JOIN locations l ON l.file_id = f.id
        """;

    /// <summary>The same with the quality check. Apart, because counting takes longer with a table that isn't needed.</summary>
    internal const string FromWithQuality = From + "\nLEFT JOIN image_quality q ON q.file_id = f.id";

    /// <summary>The camera of a file as the lists show it: make and model, the make once; NULL when neither is known.</summary>
    private const string CameraName = """
        NULLIF(CASE WHEN COALESCE(i.model, m.model) LIKE TRIM(COALESCE(i.make, m.make)) || '%' THEN TRIM(COALESCE(i.model, m.model))
                    ELSE TRIM(COALESCE(i.make, m.make, '') || ' ' || COALESCE(i.model, m.model, '')) END, '')
        """;

    internal const string Select = $"""
        SELECT f.id, f.root_id, f.path, f.directory, f.name, f.extension, f.kind, f.size, f.created_utc, f.modified_utc,
               f.best_date, f.best_date_source, f.content_type, f.problem, f.sha256,
               {CameraName} AS camera,
               COALESCE(i.width, m.width), COALESCE(i.height, m.height), m.duration,
               l.latitude, l.longitude, l.place, l.region, l.country, f.attributes,
               q.sharpness, q.brightness, q.contrast, q.problems, q.error
        """ + "\n" + FromWithQuality;

    /// <summary>The files matching the filter, at most <paramref name="limit"/>, and how many match in all.</summary>
    public static (List<FileRow> Rows, long Total) Find(string databasePath, FileFilter filter, int limit = 100_000,
        string orderBy = "f.path", CancellationToken cancellationToken = default)
    {
        using var connection = Schema.OpenReadOnly(databasePath);
        using var command = connection.CreateCommand();
        var where = BuildWhere(filter, command);
        command.CommandText = $"SELECT COUNT(*) {From} {where}";
        var found = Schema.Interruptible(connection, cancellationToken, () =>
        {
            var total = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            command.CommandText = $"{Select} {where} ORDER BY {orderBy} LIMIT {limit}";
            return (Read(command), total);
        });
        cancellationToken.ThrowIfCancellationRequested();
        return found;
    }

    /// <summary>How many files match the filter.</summary>
    public static long Count(string databasePath, FileFilter filter)
    {
        using var connection = Schema.OpenReadOnly(databasePath);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) {From} {BuildWhere(filter, command)}";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>The files with these ids, in the order given.</summary>
    public static List<FileRow> ByIds(SqliteConnection connection, IReadOnlyList<long> ids, SqliteTransaction? transaction = null)
    {
        var rows = new Dictionary<long, FileRow>();
        foreach (var chunk in ids.Chunk(500))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"{Select} WHERE f.id IN ({string.Join(",", chunk)})";
            foreach (var row in Read(command))
                rows[row.Id] = row;
        }
        return ids.Where(rows.ContainsKey).Select(id => rows[id]).ToList();
    }

    internal static List<FileRow> Read(SqliteCommand command)
    {
        var list = new List<FileRow>();
        using var r = command.ExecuteReader();
        while (r.Read())
            list.Add(new FileRow
            {
                Id = r.GetInt64(0),
                RootId = r.GetInt64(1),
                Path = r.GetString(2),
                Directory = r.GetString(3),
                Name = r.GetString(4),
                Extension = r.GetString(5),
                Kind = r.GetString(6),
                Size = r.GetInt64(7),
                CreatedUtc = Str(r, 8),
                ModifiedUtc = Str(r, 9),
                BestDate = Str(r, 10),
                BestDateSource = Str(r, 11),
                ContentType = Str(r, 12),
                Problem = Str(r, 13),
                Sha256 = Str(r, 14),
                Camera = Str(r, 15),
                Width = r.IsDBNull(16) ? null : r.GetInt32(16),
                Height = r.IsDBNull(17) ? null : r.GetInt32(17),
                Duration = r.IsDBNull(18) ? null : r.GetDouble(18),
                Latitude = r.IsDBNull(19) ? null : r.GetDouble(19),
                Longitude = r.IsDBNull(20) ? null : r.GetDouble(20),
                Place = Str(r, 21),
                Region = Str(r, 22),
                Country = Str(r, 23),
                Attributes = r.GetInt32(24),
                Sharpness = r.IsDBNull(25) ? null : r.GetDouble(25),
                Brightness = r.IsDBNull(26) ? null : r.GetDouble(26),
                Contrast = r.IsDBNull(27) ? null : r.GetDouble(27),
                QualityProblems = Str(r, 28),
                QualityError = Str(r, 29),
            });
        return list;
    }

    private static string? Str(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    /// <summary>
    /// The WHERE for a filter, on the tables of <see cref="From"/>, with its values as parameters of the command; empty
    /// when every file fits. <paramref name="also"/> is a condition that always applies.
    /// </summary>
    internal static string BuildWhere(FileFilter filter, SqliteCommand command, string? also = null)
    {
        var parts = new List<string>();
        var n = 0;
        string Param(object value)
        {
            var name = "@p" + n++;
            command.Parameters.AddWithValue(name, value);
            return name;
        }

        void AddChoices(string column, string? text)
        {
            var choices = ChoiceList.Parse(text);
            if (choices.Values.Count > 0)
                parts.Add($"{column} {(choices.Except ? "NOT IN" : "IN")} ({string.Join(", ", choices.Values.Select(v => Param(v is ChoiceList.None ? "" : v)))})");
        }

        if (filter.RootId is { } root)
            parts.Add($"f.root_id = {Param(root)}");
        if (Clean(filter.Name) is { } name)
            parts.Add(name.Contains('*') || name.Contains('?')
                ? $"f.name LIKE {Param(Like(name))} ESCAPE '\\'"
                : $"f.name LIKE {Param("%" + Escape(name) + "%")} ESCAPE '\\'");
        if (Clean(filter.Folder) is { } folder)
            parts.Add($"f.directory LIKE {Param("%" + Escape(folder) + "%")} ESCAPE '\\'");
        AddChoices("f.extension", filter.Extensions);
        AddChoices("f.kind", filter.Kinds);
        if (filter.MinSize is { } min)
            parts.Add($"f.size >= {Param(min)}");
        if (filter.MaxSize is { } max)
            parts.Add($"f.size <= {Param(max)}");
        if (filter.From is { } from)
            parts.Add($"f.best_date >= {Param(Schema.Local(from.Date))}");
        if (filter.To is { } to)
            parts.Add($"f.best_date < {Param(Schema.Local(to.Date.AddDays(1)))}");
        if (Clean(filter.Country) is { } country)
            parts.Add(country == "(none)" ? "l.country IS NULL" : $"l.country = {Param(country)}");
        if (Clean(filter.Region) is { } region)
            parts.Add($"l.region = {Param(region)}");
        if (Clean(filter.Place) is { } place)
            parts.Add($"l.place LIKE {Param("%" + Escape(place) + "%")} ESCAPE '\\'");
        if (Clean(filter.Camera) is { } camera)
            parts.Add(camera == ChoiceList.None ? $"{CameraName} IS NULL" : $"{CameraName} = {Param(camera)}");
        if (filter.HasGps is { } gps)
            parts.Add(gps ? "l.file_id IS NOT NULL" : "l.file_id IS NULL");
        if (filter.ProblemsOnly)
            parts.Add("f.problem IS NOT NULL");
        if (filter.Quality is { IsEmpty: false } quality)
            parts.Add($"f.id IN (SELECT file_id FROM image_quality WHERE {quality.ToSql(Param)})");
        if (Clean(filter.Where) is { } where)
            parts.Add($"f.id IN (SELECT id FROM file_view WHERE {where})");
        if (also is not null)
            parts.Add(also);
        return parts.Count == 0 ? "" : "WHERE " + string.Join(" AND ", parts);
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    /// <summary>IMG_*.jpg → IMG\_%.jpg</summary>
    private static string Like(string pattern)
    {
        var sb = new StringBuilder();
        foreach (var c in pattern)
            sb.Append(c switch { '*' => "%", '?' => "_", '%' => "\\%", '_' => "\\_", '\\' => "\\\\", _ => c.ToString() });
        return sb.ToString();
    }

    /// <summary>The values a filter box can offer: distinct values of a column, most common first.</summary>
    public static List<string> Values(string databasePath, string column, long? rootId = null)
    {
        var (table, expression) = column switch
        {
            "extension" => ("files f", "f.extension"),
            "kind" => ("files f", "f.kind"),
            "country" => ("locations l JOIN files f ON f.id = l.file_id", "l.country"),
            "region" => ("locations l JOIN files f ON f.id = l.file_id", "l.region"),
            "camera" => ("files f LEFT JOIN image_meta i ON i.file_id = f.id LEFT JOIN media_meta m ON m.file_id = f.id", CameraName),
            _ => throw new ArgumentException($"Unknown column {column}", nameof(column)),
        };
        using var connection = Schema.OpenReadOnly(databasePath);
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {expression}, COUNT(*) FROM {table}
            WHERE {expression} IS NOT NULL {(rootId is null ? "" : "AND f.root_id = @root")}
            GROUP BY {expression} ORDER BY COUNT(*) DESC LIMIT 500
            """;
        if (rootId is not null)
            command.Parameters.AddWithValue("@root", rootId);
        var list = new List<string>();
        using var r = command.ExecuteReader();
        while (r.Read())
            list.Add(r.GetString(0));
        return list;
    }
}
