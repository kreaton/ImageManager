using ImageMagick;
using ImageOrganizer.Core;

namespace ImageOrganizer.Tests;

public sealed class ImageQualityTests : IDisposable
{
    private readonly TestFolder _test = new();

    public void Dispose() => _test.Dispose();

    /// <summary>A real, decodable JPEG: a checkerboard of cells of the given size, optionally blurred, at a gray level.</summary>
    private static byte[] Jpeg(int cell = 4, double blur = 0, int width = 600, int height = 400, byte dark = 40, byte light = 215)
    {
        var pixels = new byte[width * height * 3];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var v = ((x / cell) + (y / cell)) % 2 == 0 ? dark : light;
                var i = (y * width + x) * 3;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = v;
            }
        using var image = new MagickImage();
        image.ReadPixels(pixels, new PixelReadSettings((uint)width, (uint)height, StorageType.Char, PixelMapping.RGB));
        if (blur > 0)
            image.GaussianBlur(0, blur);
        image.Format = MagickFormat.Jpeg;
        image.Quality = 92;
        return image.ToByteArray();
    }

    private Task<ScanResult> Scan(bool checkQuality = true) =>
        Scanner.RunAsync(new ScanOptions(_test.Source, _test.Database) { CheckQuality = checkQuality, Parallelism = 2 });

    [Fact]
    public void Analyze_flags_flat_dark_and_blurry_pictures()
    {
        const int w = 100, h = 100;
        var flat = Enumerable.Repeat((byte)128, w * h).ToArray();
        Assert.Contains("blank", ImageQuality.Analyze(flat, w, h, []).Labels);

        var sharp = new byte[w * h];
        for (int i = 0; i < sharp.Length; i++)
            sharp[i] = ((i % w) + (i / w)) % 2 == 0 ? (byte)30 : (byte)220;
        var report = ImageQuality.Analyze(sharp, w, h, []);
        Assert.Empty(report.Labels);
        Assert.True(report.Sharpness > QualityReport.SoftBelow);

        var dark = sharp.Select(v => (byte)(v / 6)).ToArray();
        Assert.Contains("dark", ImageQuality.Analyze(dark, w, h, []).Labels);

        Assert.Contains("damaged", ImageQuality.Analyze(sharp, w, h, ["Premature end of JPEG file"]).Labels);
    }

    [Fact]
    public async Task A_scan_measures_photos_and_flags_blurry_ones()
    {
        _test.Write("sharp.jpg", Jpeg());
        _test.Write("blurry.jpg", Jpeg(cell: 60, blur: 8));
        _test.Write("notes.txt", "not a photo");
        await Scan();

        var sharp = _test.Row("sharp.jpg");
        Assert.Equal("good", sharp.Quality);
        Assert.True(sharp.Sharpness > QualityReport.SoftBelow);
        Assert.InRange(sharp.Brightness!.Value, 100, 160);

        var blurry = _test.Row("blurry.jpg");
        Assert.Contains("blurry", blurry.Quality);
        Assert.True(blurry.Sharpness < QualityReport.BlurryBelow);

        Assert.Null(_test.Row("notes.txt").Quality);
        Assert.Equal(["blurry.jpg"], _test.Rows(new FileFilter { Quality = new() { Labels = QualityLabels.AnyProblem } }).Select(r => r.Name));
        Assert.Equal(1, _test.Count("SELECT COUNT(*) FROM file_view WHERE quality LIKE '%blurry%'"));
    }

    [Fact]
    public async Task Photos_are_found_by_label_and_by_limits()
    {
        _test.Write("sharp.jpg", Jpeg());
        _test.Write("blurry.jpg", Jpeg(cell: 60, blur: 8));
        _test.Write("broken.jpg", new TestJpeg().ToBytes());
        _test.Write("notes.txt", "not a photo");
        await Scan();
        string[] Found(QualityFilter quality)
        {
            var filter = new FileFilter { Quality = quality };
            var names = _test.Rows(filter).Select(r => r.Name).Order().ToArray();
            Assert.Equal(names.Length, FileQuery.Count(_test.Database, filter));
            return names;
        }

        Assert.Equal(["sharp.jpg"], Found(new() { Labels = QualityLabels.Good }));
        Assert.Equal(["blurry.jpg", "broken.jpg"], Found(new() { Labels = QualityLabels.AnyProblem }));
        Assert.Equal(["broken.jpg"], Found(new() { Labels = QualityLabels.NotRead }));
        Assert.Equal(["blurry.jpg", "sharp.jpg"], Found(new() { Labels = QualityLabels.Good | QualityLabels.Blurry }));
        Assert.Equal(["sharp.jpg"], Found(new() { MinSharpness = QualityReport.SoftBelow }));
        Assert.Equal(["blurry.jpg"], Found(new() { MaxSharpness = QualityReport.BlurryBelow }));
        Assert.Empty(Found(new() { Labels = QualityLabels.Good, MaxSharpness = QualityReport.BlurryBelow }));
        Assert.Equal(["blurry.jpg", "sharp.jpg"], Found(new() { MinBrightness = 0, MaxBrightness = 255, MinContrast = 0 }));
        Assert.Equal(4, Found(new()).Length);
    }

    [Fact]
    public void Every_label_the_check_gives_can_be_filtered_by()
    {
        QualityReport[] reports =
        [
            new(100, 30, 20, 0, 0, ["warning"]), // damaged, dark, low contrast, blurry
            new(300, 220, 50, 0, 0, []),         // bright, soft
            new(300, 220, 2, 0, 0, []),          // blank
        ];
        var given = reports.SelectMany(r => r.Labels).Distinct().Order();
        Assert.Equal(QualityFilter.Names.Select(n => n.Text).Except(["good", "not read"]).Order(), given);
    }

    [Fact]
    public void A_quality_filter_says_what_it_finds()
    {
        Assert.Equal("Any", new QualityFilter().ToString());
        Assert.Equal("any problem", new QualityFilter { Labels = QualityLabels.AnyProblem }.ToString());
        Assert.Equal("blurry, dark · sharpness ≤ 150 · contrast 10–40",
            new QualityFilter { Labels = QualityLabels.Dark | QualityLabels.Blurry, MaxSharpness = 150, MinContrast = 10, MaxContrast = 40 }.ToString());
        Assert.Equal(new FileFilter { Quality = new() { MinSharpness = 5 } }, new FileFilter { Quality = new() { MinSharpness = 5 } });
    }

    [Fact]
    public async Task Undecodable_photos_get_the_reason_and_are_not_read_again()
    {
        _test.Write("broken.jpg", new TestJpeg().ToBytes()); // headers only, no picture
        await Scan();
        var row = _test.Row("broken.jpg");
        Assert.Equal("not read", row.Quality);
        Assert.NotNull(row.QualityError);

        var again = await Scan();
        Assert.Equal(1, again.Unchanged);
    }

    [Fact]
    public async Task Turning_the_check_on_reads_unchanged_photos_that_have_no_quality_yet()
    {
        _test.Write("photo.jpg", Jpeg());
        _test.Write("notes.txt", "text");
        await Scan(checkQuality: false);
        Assert.Null(_test.Row("photo.jpg").Quality);

        var second = await Scan();
        Assert.Equal((1L, 1L), (second.Updated, second.Unchanged));
        Assert.Equal("good", _test.Row("photo.jpg").Quality);

        var third = await Scan();
        Assert.Equal(2, third.Unchanged);
    }
}
