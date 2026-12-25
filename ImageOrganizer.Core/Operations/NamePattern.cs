using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ImageOrganizer.Core;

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
/// A part in square brackets, such as <c>[{location} - ]{name}</c>, is left out when a token in it has no value; brackets
/// without a token in them are ordinary characters.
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
        // The values are filled in and never looked at again, so a name with brackets or braces in it is safe.
        var expanded = OptionalOrToken().Replace(pattern, match =>
        {
            if (!match.Groups["optional"].Success)
                return Fill(match, out _);
            var missing = false;
            var part = Token().Replace(match.Groups["optional"].Value, token =>
            {
                var value = Fill(token, out var none);
                missing |= none;
                return value;
            });
            return missing ? "" : part;
        });
        return Clean(expanded, allowFolders).Trim(' ', '.');

        // A token's value, or the word that stands for a missing one.
        string Fill(Match match, out bool missing)
        {
            var none = false;
            string Or(string? value, string word)
            {
                none = string.IsNullOrEmpty(value);
                return none ? word : value!;
            }
            string Date(string format) => Or(dateValue?.ToString(format, CultureInfo.InvariantCulture), "nodate");
            var token = match.Groups["token"].Value.ToLowerInvariant();
            var format = match.Groups["format"].Success ? match.Groups["format"].Value : null;
            var value = token switch
            {
                "name" => System.IO.Path.GetFileNameWithoutExtension(file.Name),
                "ext" => Or(file.Extension, ""),
                "date" => Date(format ?? "yyyyMMdd_HHmmss"),
                "yyyy" => Date("yyyy"),
                "yy" => Date("yy"),
                "mm" => Date("MM"),
                "dd" => Date("dd"),
                "yyyymmdd" => Date("yyyyMMdd"),
                "n" => counter.ToString(format ?? "0", CultureInfo.InvariantCulture),
                "place" => Or(file.Place, "noplace"),
                "region" => Or(file.Region, "noregion"),
                "country" => Or(file.Country, "nocountry"),
                "camera" => Or(file.Camera, "nocamera"),
                "folder" => System.IO.Path.GetFileName(file.Directory),
                "kind" => file.Kind,
                "contents" => Or(file.ContentType, "unknown"),
                "location" => Or(file.Location, "nolocation"),
                "width" => Or(file.Width?.ToString(CultureInfo.InvariantCulture), ""),
                "height" => Or(file.Height?.ToString(CultureInfo.InvariantCulture), ""),
                _ => match.Value,
            };
            missing = none;
            return Clean(value, allowFolders: false);
        }
    }

    /// <summary>Whether a pattern numbers files with {n}, which gives a file another name when the list changes.</summary>
    public static bool HasCounter(string pattern) =>
        Token().Matches(pattern).Any(m => m.Groups["token"].Value.Equals("n", StringComparison.OrdinalIgnoreCase));

    /// <summary>The name of a file renamed by the pattern; without {ext} the file keeps its extension.</summary>
    public static string NewName(string pattern, FileRow file, int counter, PatternDate dates = PatternDate.Best)
    {
        var name = Expand(pattern, file, counter, dates: dates);
        if (name.Length == 0) // every part was optional and left out
            return file.Name;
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

    private const string TokenRegex = @"\{(?<token>\w+)(?::(?<format>[^}]+))?\}";

    [GeneratedRegex(TokenRegex)]
    private static partial Regex Token();

    [GeneratedRegex(@"\[(?<optional>[^\[\]]*\{\w+(?::[^}]+)?\}[^\[\]]*)\]|" + TokenRegex)]
    private static partial Regex OptionalOrToken();
}
