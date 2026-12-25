using ImageMagick;
using ImageOrganizer.Core;
using Microsoft.Data.Sqlite;

namespace ImageOrganizer.Tests;

public sealed class LookAlikeTests : IDisposable
{
    private readonly TestFolder _test = new();

    public void Dispose() => _test.Dispose();

    /// <summary>A JPEG of gray blocks whose levels come from the seed, so different seeds give different pictures.</summary>
    private static byte[] Blocks(int seed, int width = 640, int height = 480, int quality = 92)
    {
        var random = new Random(seed);
        var levels = Enumerable.Range(0, 16 * 12).Select(_ => (byte)random.Next(20, 235)).ToArray();
        var pixels = new byte[width * height * 3];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var v = levels[(y * 12 / height) * 16 + x * 16 / width];
                var i = (y * width + x) * 3;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = v;
            }
        using var image = new MagickImage();
        image.ReadPixels(pixels, new PixelReadSettings((uint)width, (uint)height, StorageType.Char, PixelMapping.RGB));
        image.Format = MagickFormat.Jpeg;
        image.Quality = (uint)quality;
        return image.ToByteArray();
    }

    private Task<ScanResult> Scan() =>
        Scanner.RunAsync(new ScanOptions(_test.Source, _test.Database) { CheckQuality = true, Parallelism = 2 });

    [Fact]
    public void DifferenceHash_compares_each_cell_with_its_right_neighbour()
    {
        const int w = 90, h = 80;
        byte[] Gradient(bool darkerToTheRight) => Enumerable.Range(0, w * h)
            .Select(i => (byte)(darkerToTheRight ? 250 - (i % w) * 2 : (i % w) * 2)).ToArray();
        Assert.Equal(ulong.MaxValue, ImageQuality.DifferenceHash(Gradient(darkerToTheRight: true), w, h));
        Assert.Equal(0UL, ImageQuality.DifferenceHash(Gradient(darkerToTheRight: false), w, h));
    }

    [Fact]
    public async Task Only_the_files_that_fit_the_filter_are_compared()
    {
        _test.Write(@"chosen\one.jpg", Blocks(1));
        _test.Write(@"chosen\two.jpg", Blocks(1, 320, 240));
        _test.Write(@"other\three.jpg", Blocks(1, 480, 360));
        await Scanner.RunAsync(new ScanOptions(_test.Source, _test.Database) { CheckQuality = false }); // so without fingerprints
        var chosen = new FileFilter { Folder = "chosen", HasGps = false, Where = "size > 0 OR size = 0" };
        Assert.Equal(3, Duplicates.CountWithoutDHash(_test.Database));
        Assert.Equal(2, Duplicates.CountWithoutDHash(_test.Database, chosen));
        await Scan();
        Assert.Equal(0, Duplicates.CountWithoutDHash(_test.Database));
        Assert.Equal(3, Assert.Single(Duplicates.FindLookAlikes(_test.Database, 4)).Files.Count);
        Assert.Equal(["one.jpg", "two.jpg"], Assert.Single(Duplicates.FindLookAlikes(_test.Database, 4, chosen)).Files.Select(f => f.Name));
        Assert.Empty(Duplicates.FindLookAlikes(_test.Database, 4, chosen with { Camera = "none" }));
        Assert.Empty(Duplicates.Find(_test.Database, DuplicateKeys.Size, chosen));
    }

    [Fact]
    public void A_filter_is_empty_until_something_is_chosen()
    {
        Assert.True(new FileFilter().IsEmpty);
        Assert.False(new FileFilter { HasGps = false }.IsEmpty);
        Assert.True((new FileFilter { Name = "a" } with { Name = null }).IsEmpty);
    }

    [Fact]
    public async Task Resized_and_resaved_copies_are_grouped_around_the_largest()
    {
        _test.Write("original.jpg", Blocks(1));
        _test.Write("small copy.jpg", Blocks(1, 320, 240, quality: 60));
        _test.Write("other.jpg", Blocks(2));
        _test.Write("third.jpg", Blocks(3));
        await Scan();

        var groups = Duplicates.FindLookAlikes(_test.Database, maxDistance: 4);
        var group = Assert.Single(groups);
        Assert.Equal(["original.jpg", "small copy.jpg"], group.Files.Select(f => f.Name));
        Assert.True(group.Files[0].Keep);
        Assert.Equal(0, group.Files[0].Distance);
        Assert.InRange(group.Files[1].Distance!.Value, 0, 4);
        Assert.Equal(0, Duplicates.CountWithoutDHash(_test.Database));

        // At 64 bits everything looks alike.
        Assert.Equal(4, Assert.Single(Duplicates.FindLookAlikes(_test.Database, maxDistance: 64)).Files.Count);
    }

    [Fact]
    public async Task Photos_scanned_before_the_fingerprint_existed_are_read_again()
    {
        _test.Write("photo.jpg", Blocks(1));
        await Scan();
        // A database from before the look-alike search: image_quality has no dhash column.
        using (var connection = new SqliteConnection($"Data Source={_test.Database};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP VIEW file_view; ALTER TABLE image_quality DROP COLUMN dhash;";
            command.ExecuteNonQuery();
        }

        var again = await Scan();
        Assert.Equal(1, again.Updated);
        Assert.Equal(0, Duplicates.CountWithoutDHash(_test.Database));
        Assert.Equal(1, _test.Count("SELECT COUNT(*) FROM image_quality WHERE dhash IS NOT NULL"));
        Assert.Equal(1, (await Scan()).Unchanged);
    }
}
