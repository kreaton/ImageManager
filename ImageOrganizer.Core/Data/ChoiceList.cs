using System.Text.RegularExpressions;

namespace ImageOrganizer.Core;

/// <summary>
/// Several values to filter by, as text a person can type: "jpg jpeg heic" for any of them, "not jpg jpeg heic" for
/// everything else. Commas and semicolons separate too, and a value with one of those or a space in it goes in quotes.
/// </summary>
public sealed partial record ChoiceList(bool Except, IReadOnlyList<string> Values)
{
    /// <summary>Stands for the empty value, such as files without an extension.</summary>
    public const string None = "(none)";

    private const string Not = "not";

    /// <summary>The values in lower case and without a leading "." or "*.", each once.</summary>
    public static ChoiceList Parse(string? text)
    {
        var except = false;
        var values = new List<string>();
        foreach (Match match in Parts().Matches(text ?? ""))
        {
            if (!except && values.Count == 0 && match.Value.Equals(Not, StringComparison.OrdinalIgnoreCase))
            {
                except = true;
                continue;
            }
            var value = match.Value.Trim('"').TrimStart('.', '*').ToLowerInvariant();
            if (value.Length > 0 && !values.Contains(value))
                values.Add(value);
        }
        return new ChoiceList(except, values);
    }

    /// <summary>The text that <see cref="Parse"/> reads back as the same.</summary>
    public override string ToString() => string.Join(" ", (Except ? [Not] : Array.Empty<string>()).Concat(Values.Select(Quoted)));

    /// <summary>The same with a value added or taken out.</summary>
    public ChoiceList With(string value, bool chosen) =>
        this with { Values = chosen ? Values.Contains(value) ? Values : [.. Values, value] : Values.Where(v => v != value).ToList() };

    private static string Quoted(string value) => value == Not || value.AsSpan().IndexOfAny(" ,;") >= 0 ? $"\"{value}\"" : value;

    [GeneratedRegex("""
        "[^"]*"|[^\s,;"]+
        """)]
    private static partial Regex Parts();
}
