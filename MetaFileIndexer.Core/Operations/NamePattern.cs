using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MetaFileIndexer.Core;

/// <summary>Which date the date tokens of a pattern take.</summary>
public enum PatternDate
{
    /// <summary>The best date: when a photo or video was taken, otherwise the earliest file date.</summary>
    Best,

    /// <summary>The file's own modified date (Explorer's Date modified).</summary>
    File,
}

/// <summary>
/// Builds names from a pattern with tokens in braces, filled from the database:
/// <c>{name}</c> (without extension), <c>{ext}</c>, <c>{date}</c> or <c>{date:yyyy-MM-dd HH.mm.ss}</c> (the best date),
/// <c>{n}</c> or <c>{n:000}</c> (a counter), <c>{place}</c>, <c>{region}</c>, <c>{country}</c>, <c>{camera}</c>,
/// <c>{folder}</c> (the parent folder's name), <c>{kind}</c>, <c>{contents}</c> (what the first bytes say the file is),
/// <c>{location}</c> (place, region, country), <c>{width}</c> and <c>{height}</c>, and the date parts <c>{yyyy}</c>,
/// <c>{yy}</c>, <c>{mm}</c>, <c>{dd}</c> and <c>{yyyymmdd}</c>. The date is the best date, or the file's own modified
/// date with <see cref="PatternDate.File"/>.
/// Characters a file name can't hold are replaced by _. In a folder pattern \ separates folders.
/// </summary>
public static partial class NamePattern
{
    public const string Help =
        "{name} {ext} {date} {date:yyyy-MM-dd} {yyyy} {mm} {dd} {yyyymmdd} {n} {n:000} {place} {region} {country} {location} " +
        "{camera} {folder} {kind} {contents} {width} {height}";

    /// <summary>Fills the pattern for one file. <paramref name="counter"/> is the file's number in the run, from 1.</summary>
    public static string Expand(string pattern, FileRow file, int counter, bool allowFolders = false, PatternDate dates = PatternDate.Best)
    {
        var dateValue = dates == PatternDate.File ? file.FileDateValue : file.BestDateValue;
        string Date(string format) => dateValue is { } date ? date.ToString(format, CultureInfo.InvariantCulture) : "nodate";
        var expanded = Token().Replace(pattern, match =>
        {
            var token = match.Groups[1].Value.ToLowerInvariant();
            var format = match.Groups[2].Success ? match.Groups[2].Value : null;
            var value = token switch
            {
                "name" => System.IO.Path.GetFileNameWithoutExtension(file.Name),
                "ext" => file.Extension,
                "date" => Date(format ?? "yyyyMMdd_HHmmss"),
                "yyyy" => Date("yyyy"),
                "yy" => Date("yy"),
                "mm" => Date("MM"),
                "dd" => Date("dd"),
                "yyyymmdd" => Date("yyyyMMdd"),
                "n" => counter.ToString(format ?? "0", CultureInfo.InvariantCulture),
                "place" => file.Place ?? "noplace",
                "region" => file.Region ?? "noregion",
                "country" => file.Country ?? "nocountry",
                "camera" => file.Camera ?? "nocamera",
                "folder" => System.IO.Path.GetFileName(file.Directory),
                "kind" => file.Kind,
                "contents" => file.ContentType ?? "unknown",
                "location" => file.Location ?? "nolocation",
                "width" => file.Width?.ToString(CultureInfo.InvariantCulture) ?? "",
                "height" => file.Height?.ToString(CultureInfo.InvariantCulture) ?? "",
                _ => match.Value,
            };
            return Clean(value, allowFolders: false);
        });
        return Clean(expanded, allowFolders).Trim(' ', '.');
    }

    /// <summary>The name of a file renamed by the pattern; without {ext} the file keeps its extension.</summary>
    public static string NewName(string pattern, FileRow file, int counter, PatternDate dates = PatternDate.Best)
    {
        var name = Expand(pattern, file, counter, dates: dates);
        if (!pattern.Contains("{ext", StringComparison.OrdinalIgnoreCase) && file.Extension.Length > 0)
            name += "." + file.Extension;
        return name;
    }

    private static string Clean(string text, bool allowFolders)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            sb.Append(allowFolders && c is '\\' or '/' ? '\\' : invalid.Contains(c) ? '_' : c);
        var result = sb.ToString();
        if (allowFolders)
            result = string.Join('\\', result.Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim(' ', '.')).Where(p => p.Length > 0 && p != ".."));
        return result;
    }

    [GeneratedRegex(@"\{(\w+)(?::([^}]+))?\}")]
    private static partial Regex Token();
}
