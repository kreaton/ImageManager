using ImageMagick;

namespace MetaFileIndexer.Core;

/// <summary>
/// Simple, local, non-AI checks for blur, exposure and damaged files, from ImageDescriber.
/// Measured on the picture shrunk to at most <see cref="ImageQuality.MaxSide"/> pixels, which the thresholds are set for.
/// </summary>
public sealed record QualityReport(
    double Sharpness,
    double MeanBrightness,
    double Contrast,
    double DarkFraction,
    double BrightFraction,
    IReadOnlyList<string> DecoderWarnings)
{
    // Set strict on purpose: it is better to flag a photo you then judge fine than to miss a bad one.
    // Tweak these if they feel too strict or too lenient for your photos.
    public const double BlurryBelow = 200;
    public const double SoftBelow = 400;
    public const double DarkBelow = 60;       // mean brightness, 0-255
    public const double BrightAbove = 195;
    public const double LowContrastBelow = 25;
    public const double BlankContrastBelow = 8;

    /// <summary>The problems found, as full sentences.</summary>
    public IReadOnlyList<string> Problems => Find(full: true);

    /// <summary>The problems found, as short labels for a list column ("dark", "blurry"...); empty when none.</summary>
    public IReadOnlyList<string> Labels => Find(full: false);

    private List<string> Find(bool full)
    {
        var list = new List<string>();

        if (DecoderWarnings.Count > 0)
            list.Add(full ? "File may be damaged or truncated (" + string.Join("; ", DecoderWarnings.Distinct().Take(2)) + ")" : "damaged");

        if (Contrast < BlankContrastBelow || DarkFraction > 0.97 || BrightFraction > 0.97)
            list.Add(full ? "Almost blank: nearly a single flat tone, possibly a failed capture or corrupted file" : "blank");
        else
        {
            if (MeanBrightness < DarkBelow) list.Add(full ? "Very dark (underexposed)" : "dark");
            else if (MeanBrightness > BrightAbove) list.Add(full ? "Very bright (overexposed)" : "bright");

            if (Contrast < LowContrastBelow) list.Add(full ? "Low contrast (flat, hazy or washed out)" : "low contrast");

            if (Sharpness < BlurryBelow) list.Add(full ? "Looks blurry" : "blurry");
            else if (Sharpness < SoftBelow) list.Add(full ? "Slightly soft" : "soft");
        }

        return list;
    }

    /// <summary>
    /// The difference hash (dHash) of the picture, for finding photos that look alike: 64 bits saying whether each
    /// cell of a 9 × 8 gray miniature is brighter than its right neighbour. Photos that look the same differ in few bits.
    /// </summary>
    public ulong DHash { get; init; }

    public string Measurements =>
        $"(sharpness {Sharpness:0}, brightness {MeanBrightness:0}/255, contrast {Contrast:0})";
}

public static class ImageQuality
{
    /// <summary>The longest side the picture is shrunk to before it is measured; the thresholds are set for it.</summary>
    public const int MaxSide = 896;

    /// <summary>The photo formats the check is made for. Screenshots and graphics (PNG, GIF) would mostly be flagged wrongly.</summary>
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jpe", "jfif", "heic", "heif", "avif", "webp", "tif", "tiff",
    };

    public static bool Supports(string extension) => Extensions.Contains(extension);

    /// <summary>
    /// Decodes a photo (JPEG, HEIC... through Magick.NET, so no Windows codec is needed), turns it upright, shrinks it to
    /// at most <see cref="MaxSide"/> pixels and measures it. Decoder warnings, such as a premature end of a JPEG, are kept.
    /// </summary>
    public static QualityReport Check(Stream stream)
    {
        var warnings = new List<string>();
        var settings = new MagickReadSettings();
        // libjpeg can decode a JPEG at 1/2, 1/4 or 1/8 of its size directly, which is far faster than full size.
        settings.SetDefine(MagickFormat.Jpeg, "size", $"{MaxSide * 2}x{MaxSide * 2}");

        using var image = new MagickImage();
        image.Warning += (_, e) => warnings.Add(e.Message);
        image.Read(stream, settings);
        image.AutoOrient();
        if (image.Width > MaxSide || image.Height > MaxSide)
            image.Resize(new MagickGeometry(MaxSide, MaxSide)); // keeps the aspect ratio, fits inside the box
        image.Grayscale(PixelIntensityMethod.Rec601Luma);

        var width = (int)image.Width;
        var height = (int)image.Height;
        using var pixels = image.GetPixelsUnsafe();
        var gray = pixels.ToByteArray(0, 0, image.Width, image.Height, "R")
            ?? throw new InvalidOperationException("No pixels were decoded.");
        return Analyze(gray, width, height, warnings) with { DHash = DifferenceHash(gray, width, height) };
    }

    /// <summary>
    /// dHash as PhotoSearch computes it: the picture is averaged into 9 × 8 cells, and each bit says whether a cell is
    /// brighter than the one to its right, row by row from the top left.
    /// </summary>
    /// <param name="px">The picture in gray, one byte per pixel, row by row.</param>
    public static ulong DifferenceHash(byte[] px, int width, int height)
    {
        Span<double> cells = stackalloc double[72];
        for (int i = 0; i < cells.Length; i++)
        {
            int cx = i % 9, cy = i / 9;
            int x0 = cx * width / 9, x1 = Math.Max(x0 + 1, (cx + 1) * width / 9);
            int y0 = cy * height / 8, y1 = Math.Max(y0 + 1, (cy + 1) * height / 8);
            long sum = 0;
            for (int y = y0; y < Math.Min(y1, height); y++)
                for (int x = x0; x < Math.Min(x1, width); x++)
                    sum += px[y * width + x];
            cells[i] = (double)sum / ((x1 - x0) * (y1 - y0));
        }

        ulong hash = 0;
        for (int i = 0; i < cells.Length; i++)
            if (i % 9 != 8)
                hash = (hash << 1) | (cells[i] > cells[i + 1] ? 1UL : 0);
        return hash;
    }

    /// <summary>
    /// A small upright JPEG of a photo, at most <paramref name="maxSide"/> pixels, for thumbnails. Decodes HEIC too.
    /// </summary>
    public static byte[] Thumbnail(string path, int maxSide)
    {
        var settings = new MagickReadSettings();
        settings.SetDefine(MagickFormat.Jpeg, "size", $"{maxSide * 2}x{maxSide * 2}");
        using var stream = Extractor.OpenRead(path);
        using var image = new MagickImage(stream, settings);
        image.AutoOrient();
        image.Thumbnail(new MagickGeometry((uint)maxSide, (uint)maxSide));
        image.Format = MagickFormat.Jpeg;
        image.Quality = 85;
        return image.ToByteArray();
    }

    /// <param name="px">The picture in gray, one byte per pixel, row by row.</param>
    public static QualityReport Analyze(byte[] px, int w, int h, IReadOnlyList<string> decoderWarnings)
    {
        // Brightness statistics.
        double sum = 0, sumSq = 0;
        long dark = 0, bright = 0;
        foreach (byte v in px)
        {
            sum += v;
            sumSq += (double)v * v;
            if (v < 16) dark++;
            else if (v > 240) bright++;
        }
        double n = Math.Max(1, px.Length);
        double mean = sum / n;
        double contrast = Math.Sqrt(Math.Max(0, sumSq / n - mean * mean));

        // Sharpness = variance of the Laplacian (edges). Blurry images have weak edges, so low variance.
        double lapSum = 0, lapSumSq = 0;
        long count = 0;
        for (int y = 1; y < h - 1; y++)
        {
            int row = y * w;
            for (int x = 1; x < w - 1; x++)
            {
                int i = row + x;
                double lap = 4.0 * px[i] - px[i - 1] - px[i + 1] - px[i - w] - px[i + w];
                lapSum += lap;
                lapSumSq += lap * lap;
                count++;
            }
        }
        double lapMean = count > 0 ? lapSum / count : 0;
        double sharpness = count > 0 ? lapSumSq / count - lapMean * lapMean : 0;

        return new QualityReport(sharpness, mean, contrast, dark / n, bright / n, decoderWarnings);
    }
}
