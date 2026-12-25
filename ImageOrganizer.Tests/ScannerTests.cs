using ImageOrganizer.Core;
using ImageOrganizer.Core.Geo;

namespace ImageOrganizer.Tests;

public sealed class ScannerTests : IDisposable
{
    private readonly TestFolder _test = new();

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Rescan_reads_only_changed_files_and_removes_missing_ones()
    {
        _test.Write("a.txt", "one");
        _test.Write(@"sub\b.TXT", "two");
        _test.Write(@"sub\c", "three");

        var first = await _test.Scan();
        Assert.Equal((3L, 3L, 0L, 0L), (first.Seen, first.Added, first.Updated, first.Unchanged));
        Assert.Equal(1, _test.Count("SELECT COUNT(*) FROM files WHERE extension = 'txt' AND name = 'b.TXT'"));

        _test.Write("a.txt", "changed", DateTime.UtcNow.AddMinutes(5));
        File.Delete(Path.Combine(_test.Source, "sub", "c"));
        _test.Write("d.md", "new");

        var second = await _test.Scan();
        Assert.Equal((3L, 1L, 1L, 1L, 1L), (second.Seen, second.Added, second.Updated, second.Unchanged, second.Removed));
        Assert.Equal(3, _test.Count("SELECT COUNT(*) FROM files"));
    }

    [Fact]
    public async Task The_best_date_is_the_earliest_plausible_one_and_all_dates_are_kept()
    {
        _test.Write("photo.jpg", new TestJpeg
        {
            DateTimeOriginal = "2010:05:01 10:00:00",
            DateTime = "2011:01:01 10:00:00",
            XmpDateCreated = "2010-05-03",
        }.ToBytes());
        await _test.Scan();

        var row = _test.Row("photo.jpg");
        Assert.Equal("2010-05-01 10:00:00", row.BestDate);
        Assert.Equal("exif_date_time_original", row.BestDateSource);
        Assert.Equal("jpeg", row.ContentType);
        Assert.Null(row.Problem);
        Assert.Equal(3, _test.Count($"SELECT COUNT(*) FROM file_dates WHERE file_id = {row.Id}")); // the file's own dates are in files
    }

    [Fact]
    public async Task Gps_positions_are_stored_and_located_with_the_index()
    {
        using var geo = new TestData();
        geo.Admin1();
        geo.CountryInfo();
        geo.WriteZip("DK.zip", ("DK.txt", TestData.DanishRows));
        var index = await GeoIndex.LoadOrBuildAsync(GeoSources.Resolve([geo.Folder]), null);

        _test.Write("aarhus.jpg", new TestJpeg { Gps = (56.1567, 10.2108), Make = "Canon", Model = "EOS 5D" }.ToBytes());
        _test.Write("nowhere.jpg", new TestJpeg { Content = 0x55 }.ToBytes());
        var result = await _test.Scan(new PlaceLocator(index));

        Assert.Equal(1, result.Located);
        var row = _test.Row("aarhus.jpg");
        Assert.Equal(56.1567, row.Latitude!.Value, 3);
        Assert.Equal(10.2108, row.Longitude!.Value, 3);
        Assert.Equal(("Aarhus", "Central Jutland", "Denmark (test)"), (row.Place, row.Region, row.Country));
        Assert.Contains("Canon", row.Camera);
        Assert.Null(_test.Row("nowhere.jpg").Latitude);
    }

    [Fact]
    public async Task Places_can_be_added_later_and_count_as_done_for_that_index()
    {
        using var geo = new TestData();
        geo.WriteZip("DK.zip", ("DK.txt", TestData.DanishRows));
        var index = await GeoIndex.LoadOrBuildAsync(GeoSources.Resolve([geo.Folder]), null);
        var locator = new PlaceLocator(index);

        _test.Write("odense.jpg", new TestJpeg { Gps = (55.396, 10.388) }.ToBytes());
        await _test.Scan();
        Assert.Equal((1L, 1L), Locations.Count(_test.Database, locator.Stamp));

        Assert.Equal(1, Locations.Locate(_test.Database, locator));
        Assert.Equal((1L, 0L), Locations.Count(_test.Database, locator.Stamp));
        Assert.Equal("Odense", _test.Row("odense.jpg").Place);
    }

    [Fact]
    public async Task Content_problems_are_found_while_scanning()
    {
        _test.Write("empty.jpg", []);
        _test.Write("junk.jpg", "not a photo at all");
        _test.Write("cut.jpg", new TestJpeg().ToBytes()[..^2]);
        _test.Write("good.jpg", new TestJpeg { Content = 0x77 }.ToBytes());
        _test.Write("misnamed.jpg", TestFolder.Png);
        await _test.Scan(verifyJpegs: true);

        Assert.Equal(["cut.jpg", "empty.jpg", "junk.jpg"], Fixes.FindInvalid(_test.Database).Select(r => r.Name).Order());
        Assert.Equal("png", _test.Row("misnamed.jpg").ContentType);
        Assert.Equal(0, Fixes.UncheckedJpegs(_test.Database));
    }

    [Fact]
    public async Task The_database_inside_the_scanned_folder_is_not_listed()
    {
        _test.Write("a.txt", "x");
        var result = await Scanner.RunAsync(new ScanOptions(_test.Source, Path.Combine(_test.Source, "self.db")));
        Assert.Equal(1, result.Seen);
    }

    [Fact]
    public async Task Cameras_are_offered_as_listed_and_find_their_own_files()
    {
        _test.Write("a.jpg", new TestJpeg { Make = "Apple", Model = "iPhone 6", Content = 1 }.ToBytes());
        _test.Write("b.jpg", new TestJpeg { Make = "Apple", Model = "iPhone 6", Content = 2 }.ToBytes());
        _test.Write("c.jpg", new TestJpeg { Make = "Apple", Model = "iPhone 6s", Content = 3 }.ToBytes());
        _test.Write("d.jpg", new TestJpeg { Make = "Canon", Model = "Canon EOS 5D", Content = 4 }.ToBytes());
        _test.Write("e.jpg", new TestJpeg { Content = 5 }.ToBytes());
        _test.Write("notes.txt", "hello");
        await _test.Scan();

        var cameras = FileQuery.Values(_test.Database, "camera");
        Assert.Equal("Apple iPhone 6", cameras[0]);
        Assert.Equal(["Apple iPhone 6", "Apple iPhone 6s", "Canon EOS 5D"], cameras.Order());
        IEnumerable<string> Names(string? camera) => _test.Rows(new FileFilter { Camera = camera }).Select(r => r.Name).Order();
        Assert.Equal(["a.jpg", "b.jpg"], Names("Apple iPhone 6"));
        Assert.Equal(["d.jpg"], Names("Canon EOS 5D"));
        Assert.Equal(["e.jpg", "notes.txt"], Names("(none)"));
        Assert.Equal(6, Names(null).Count());
    }

    [Fact]
    public async Task Filters_combine_and_statistics_count_by_year()
    {
        _test.Write(@"2010\a.jpg", new TestJpeg { DateTimeOriginal = "2010:05:01 10:00:00", Content = 1 }.ToBytes());
        _test.Write(@"2012\b.jpg", new TestJpeg { DateTimeOriginal = "2012:05:01 10:00:00", Content = 2 }.ToBytes());
        _test.Write(@"2012\notes.txt", "hello");
        await _test.Scan();

        Assert.Equal(["a.jpg", "b.jpg"], _test.Rows(new FileFilter { Extensions = "jpg" }).Select(r => r.Name).Order());
        Assert.Equal(["b.jpg"], _test.Rows(new FileFilter { Extensions = "jpg", From = new DateTime(2011, 1, 1) }).Select(r => r.Name));
        Assert.Equal(["notes.txt"], _test.Rows(new FileFilter { Name = "*.txt" }).Select(r => r.Name));
        Assert.Equal(["a.jpg"], _test.Rows(new FileFilter { Folder = "2010" }).Select(r => r.Name));

        using var statistics = new Statistics(_test.Database);
        Assert.Equal(3, statistics.Overview(null).Files);
    }

    [Theory]
    [InlineData(FileAttributes.Archive, false)]
    [InlineData(FileAttributes.Archive | FileAttributes.ReparsePoint, true)] // iCloud placeholder: 0x420
    [InlineData(FileAttributes.Offline, true)]
    [InlineData((FileAttributes)0x00400000, true)] // RECALL_ON_DATA_ACCESS (OneDrive online-only)
    public void Cloud_placeholders_are_recognised(FileAttributes attributes, bool cloud) =>
        Assert.Equal(cloud, Extractor.IsCloudFile(attributes));
}
