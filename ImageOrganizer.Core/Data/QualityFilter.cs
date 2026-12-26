namespace ImageOrganizer.Core;

/// <summary>What the quality check can say of a photo: the labels of <see cref="QualityReport.Labels"/>, good, or not read.</summary>
[Flags]
public enum QualityLabels
{
    None = 0,
    Good = 1,
    Soft = 2,
    Blurry = 4,
    Dark = 8,
    Bright = 16,
    LowContrast = 32,
    Blank = 64,
    Damaged = 128,
    NotRead = 256,

    /// <summary>Every label but good.</summary>
    AnyProblem = Soft | Blurry | Dark | Bright | LowContrast | Blank | Damaged | NotRead,
}

/// <summary>
/// Which photos to find by their quality check: those with any of the labels, whose measurements are also within the
/// limits, both ends included. What isn't set doesn't limit; photos without a measurement never fit a limit on it.
/// </summary>
public sealed record QualityFilter
{
    /// <summary>The labels with the text the lists and the database have for them, in the order to show them.</summary>
    public static IReadOnlyList<(QualityLabels Label, string Text)> Names { get; } =
    [
        (QualityLabels.Good, "good"),
        (QualityLabels.Soft, "soft"),
        (QualityLabels.Blurry, "blurry"),
        (QualityLabels.Dark, "dark"),
        (QualityLabels.Bright, "bright"),
        (QualityLabels.LowContrast, "low contrast"),
        (QualityLabels.Blank, "blank"),
        (QualityLabels.Damaged, "damaged"),
        (QualityLabels.NotRead, "not read"),
    ];

    public QualityLabels Labels { get; init; }
    public double? MinSharpness { get; init; }
    public double? MaxSharpness { get; init; }
    public double? MinBrightness { get; init; }
    public double? MaxBrightness { get; init; }
    public double? MinContrast { get; init; }
    public double? MaxContrast { get; init; }

    /// <summary>Whether every file fits, also those without a quality check.</summary>
    public bool IsEmpty => this == new QualityFilter();

    /// <summary>In a few words, such as "blurry, dark · sharpness ≤ 150"; "Any" when every file fits.</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        if (Labels == QualityLabels.AnyProblem)
            parts.Add("any problem");
        else if (Labels != QualityLabels.None)
            parts.Add(string.Join(", ", Names.Where(n => Labels.HasFlag(n.Label)).Select(n => n.Text)));
        void Add(string name, double? min, double? max)
        {
            if (min is not null && max is not null)
                parts.Add($"{name} {min:0.##}–{max:0.##}");
            else if (min is not null)
                parts.Add($"{name} ≥ {min:0.##}");
            else if (max is not null)
                parts.Add($"{name} ≤ {max:0.##}");
        }
        Add("sharpness", MinSharpness, MaxSharpness);
        Add("brightness", MinBrightness, MaxBrightness);
        Add("contrast", MinContrast, MaxContrast);
        return parts.Count == 0 ? "Any" : string.Join(" · ", parts);
    }

    /// <summary>The condition on image_quality; not for an empty filter. <paramref name="param"/> makes a value a parameter.</summary>
    internal string ToSql(Func<object, string> param)
    {
        var parts = new List<string>();
        if (Labels != QualityLabels.None)
            parts.Add("(" + string.Join(" OR ", Names.Where(n => Labels.HasFlag(n.Label)).Select(n => n.Label switch
            {
                QualityLabels.Good => "(problems IS NULL AND error IS NULL AND sharpness IS NOT NULL)",
                QualityLabels.NotRead => "error IS NOT NULL",
                _ => $"', ' || problems || ', ' LIKE {param($"%, {n.Text}, %")}",
            })) + ")");
        void Add(string column, double? min, double? max)
        {
            if (min is { } from)
                parts.Add($"{column} >= {param(from)}");
            if (max is { } to)
                parts.Add($"{column} <= {param(to)}");
        }
        Add("sharpness", MinSharpness, MaxSharpness);
        Add("brightness", MinBrightness, MaxBrightness);
        Add("contrast", MinContrast, MaxContrast);
        return string.Join(" AND ", parts);
    }
}
