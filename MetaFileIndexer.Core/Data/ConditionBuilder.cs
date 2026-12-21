using System.Globalization;
using Microsoft.Data.Sqlite;

namespace MetaFileIndexer.Core;

public enum ColumnType { Text, Number, Date }

/// <summary>One column of <c>file_view</c>, as the condition builder offers it.</summary>
public sealed record ViewColumn(string Name, ColumnType Type, string Group, string Description, bool SuggestValues = false);

/// <summary>A comparison the builder offers for a type of column.</summary>
public sealed record ConditionOperator(string Label, bool NeedsValue = true)
{
    public override string ToString() => Label;
}

/// <summary>One condition: a column, how it is compared, and to what.</summary>
public sealed record Condition(ViewColumn Column, ConditionOperator Operator, string? Value);

/// <summary>
/// Builds the SQL condition of the Files tab's SQL filter, the part after WHERE in
/// <c>SELECT … FROM file_view WHERE …</c>, from columns, comparisons and values.
/// </summary>
public static class ConditionBuilder
{
    public static readonly IReadOnlyList<ViewColumn> Columns =
    [
        new("name", ColumnType.Text, "File", "The file name with its extension, such as IMG_0412.HEIC"),
        new("extension", ColumnType.Text, "File", "Lower case, without the dot: jpg, heic, mov...", SuggestValues: true),
        new("kind", ColumnType.Text, "File", "image, video, audio, document, executable, archive, code, text or other", SuggestValues: true),
        new("size", ColumnType.Number, "File", "In bytes: 1 MB is 1048576"),
        new("directory", ColumnType.Text, "File", "The folder the file is in"),
        new("path", ColumnType.Text, "File", "Folder and name"),
        new("content_type", ColumnType.Text, "File", "What the first bytes say the file is: jpeg, heif, png, mp4...", SuggestValues: true),
        new("problem", ColumnType.Text, "File", "Why a photo or video is invalid: empty file, not an image or video, cut off...", SuggestValues: true),
        new("sha256", ColumnType.Text, "File", "The content hash, when duplicates were hashed"),

        new("best_date", ColumnType.Date, "Dates", "When a photo or video was taken, otherwise the earliest file date. Local time, yyyy-MM-dd HH:mm:ss"),
        new("best_date_source", ColumnType.Text, "Dates", "Where the best date came from, such as exif_date_time_original", SuggestValues: true),
        new("created_utc", ColumnType.Date, "Dates", "The file's created date, UTC, yyyy-MM-ddTHH:mm:ss"),
        new("modified_utc", ColumnType.Date, "Dates", "The file's modified date (Explorer's Date modified), UTC, yyyy-MM-ddTHH:mm:ss"),

        new("make", ColumnType.Text, "Camera and picture", "Camera maker, such as Apple or Canon", SuggestValues: true),
        new("model", ColumnType.Text, "Camera and picture", "Camera model, such as iPhone 12", SuggestValues: true),
        new("width", ColumnType.Number, "Camera and picture", "Pixels across, photos and videos"),
        new("height", ColumnType.Number, "Camera and picture", "Pixels down, photos and videos"),
        new("duration", ColumnType.Number, "Camera and picture", "Seconds, videos and audio"),

        new("country", ColumnType.Text, "Place", "From the GeoNames index", SuggestValues: true),
        new("region", ColumnType.Text, "Place", "From the GeoNames index", SuggestValues: true),
        new("place", ColumnType.Text, "Place", "The nearest place in the GeoNames index", SuggestValues: true),
        new("latitude", ColumnType.Number, "Place", "Degrees, negative is south"),
        new("longitude", ColumnType.Number, "Place", "Degrees, negative is west"),
        new("distance_km", ColumnType.Number, "Place", "From the GPS position to the place"),

        new("quality", ColumnType.Text, "Quality",
            "The problems the quality check found, such as dark, blurry; empty when none or not checked", SuggestValues: true),
        new("sharpness", ColumnType.Number, "Quality",
            $"Edge strength: under {QualityReport.BlurryBelow:0} blurry, under {QualityReport.SoftBelow:0} slightly soft"),
        new("brightness", ColumnType.Number, "Quality",
            $"0 to 255: under {QualityReport.DarkBelow:0} very dark, over {QualityReport.BrightAbove:0} very bright"),
        new("contrast", ColumnType.Number, "Quality",
            $"Spread of tones: under {QualityReport.LowContrastBelow:0} flat, under {QualityReport.BlankContrastBelow:0} nearly one tone"),
        new("quality_error", ColumnType.Text, "Quality", "Why the photo couldn't be measured"),
    ];

    public static readonly ConditionOperator Contains = new("contains"), Is = new("is"), IsNot = new("is not"),
        StartsWith = new("starts with"), EndsWith = new("ends with"), IsEmpty = new("is empty", false), IsNotEmpty = new("is not empty", false),
        Equal = new("="), NotEqual = new("≠"), Less = new("<"), LessOrEqual = new("≤"), Greater = new(">"), GreaterOrEqual = new("≥"),
        In = new("is in"), Before = new("before"), OnOrAfter = new("on or after");

    public static IReadOnlyList<ConditionOperator> OperatorsFor(ColumnType type) => type switch
    {
        ColumnType.Number => [Less, LessOrEqual, Greater, GreaterOrEqual, Equal, NotEqual, IsEmpty, IsNotEmpty],
        ColumnType.Date => [In, Before, OnOrAfter, IsEmpty, IsNotEmpty],
        _ => [Contains, Is, IsNot, StartsWith, EndsWith, IsEmpty, IsNotEmpty],
    };

    /// <summary>The SQL for one condition, or null with the reason when the value doesn't fit.</summary>
    public static string? ToSql(Condition condition, out string? error)
    {
        error = null;
        var column = condition.Column.Name;
        var op = condition.Operator;
        var value = condition.Value?.Trim() ?? "";
        if (op == IsEmpty)
            return condition.Column.Type == ColumnType.Text ? $"({column} IS NULL OR {column} = '')" : $"{column} IS NULL";
        if (op == IsNotEmpty)
            return condition.Column.Type == ColumnType.Text ? $"({column} IS NOT NULL AND {column} <> '')" : $"{column} IS NOT NULL";
        if (value.Length == 0)
        {
            error = $"{column}: give a value";
            return null;
        }

        if (condition.Column.Type == ColumnType.Number)
        {
            if (!double.TryParse(value.Replace(" ", ""), NumberStyles.Float, CultureInfo.CurrentCulture, out var number) &&
                !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            {
                error = $"{column}: \"{value}\" is not a number";
                return null;
            }
            var text = number.ToString(CultureInfo.InvariantCulture);
            var symbol = op == Less ? "<" : op == LessOrEqual ? "<=" : op == Greater ? ">" : op == GreaterOrEqual ? ">=" : op == NotEqual ? "<>" : "=";
            return $"{column} {symbol} {text}";
        }

        if (condition.Column.Type == ColumnType.Date)
        {
            // Dates are text that sorts as dates: 2021, 2021-03 or 2021-03-14 all work as prefixes.
            var date = Quote(value);
            return op == Before ? $"{column} < {date}"
                : op == OnOrAfter ? $"{column} >= {date}"
                : $"{column} LIKE {Quote(Escape(value) + "%")} ESCAPE '\\'";
        }

        return op == Is ? $"{column} = {Quote(value)} COLLATE NOCASE"
            : op == IsNot ? $"({column} IS NULL OR {column} <> {Quote(value)} COLLATE NOCASE)"
            : op == StartsWith ? $"{column} LIKE {Quote(Escape(value) + "%")} ESCAPE '\\'"
            : op == EndsWith ? $"{column} LIKE {Quote("%" + Escape(value))} ESCAPE '\\'"
            : $"{column} LIKE {Quote("%" + Escape(value) + "%")} ESCAPE '\\'";
    }

    /// <summary>
    /// Joins conditions with AND (all must hold) or OR (any may). <paramref name="extra"/> is SQL written by hand,
    /// kept as it is. Returns the condition and the problems with values that were left out.
    /// </summary>
    public static (string Sql, List<string> Errors) Combine(IEnumerable<Condition> conditions, bool all, string? extra = null)
    {
        var errors = new List<string>();
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(extra))
            parts.Add($"({extra.Trim()})");
        foreach (var condition in conditions)
        {
            if (ToSql(condition, out var error) is { } sql)
                parts.Add(sql);
            else if (error is not null)
                errors.Add(error);
        }
        if (parts.Count == 1 && extra is not null && parts[0] == $"({extra.Trim()})")
            return (extra.Trim(), errors);
        return (string.Join(all ? " AND " : " OR ", parts), errors);
    }

    /// <summary>How many files match a condition; throws SqliteException when it isn't valid SQL.</summary>
    public static long Count(string databasePath, string where)
    {
        using var connection = Schema.OpenReadOnly(databasePath);
        return Convert.ToInt64(Schema.Scalar(connection,
            $"SELECT COUNT(*) FROM file_view {(string.IsNullOrWhiteSpace(where) ? "" : "WHERE " + where)}"), CultureInfo.InvariantCulture);
    }

    /// <summary>The most common values of a text column, to pick from.</summary>
    public static List<string> CommonValues(string databasePath, ViewColumn column, int limit = 60)
    {
        if (Columns.All(c => c.Name != column.Name))
            throw new ArgumentException($"Unknown column {column.Name}", nameof(column));
        using var connection = Schema.OpenReadOnly(databasePath);
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {column.Name}, COUNT(*) FROM file_view WHERE {column.Name} IS NOT NULL AND {column.Name} <> ''
            GROUP BY {column.Name} ORDER BY COUNT(*) DESC LIMIT {limit}
            """;
        var list = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            list.Add(Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? "");
        return list;
    }

    private static string Quote(string text) => "'" + text.Replace("'", "''") + "'";

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
