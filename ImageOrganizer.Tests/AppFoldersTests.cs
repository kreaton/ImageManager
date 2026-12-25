using ImageOrganizer.Core;
using Xunit;

namespace ImageOrganizer.Tests;

public class AppFoldersTests
{
    [Fact]
    public void MovesTheAppsDataButLeavesTheInstall()
    {
        using var t = new TestFolder();
        var old = Path.Combine(t.Folder, "ImageOrganizer");
        var data = Path.Combine(t.Folder, "ImageOrganizer.Data");
        t.Write(@"..\ImageOrganizer\GeoData\cities1000.zip", "zip");
        t.Write(@"..\ImageOrganizer\index.bin", "index");
        t.Write(@"..\ImageOrganizer\WebView2\cache", "cache");
        t.Write(@"..\ImageOrganizer\current\ImageOrganizer.exe", "app");
        t.Write(@"..\ImageOrganizer\Update.exe", "update");

        AppFolders.MoveLegacyData(old, data);

        Assert.Equal("zip", File.ReadAllText(Path.Combine(data, "GeoData", "cities1000.zip")));
        Assert.Equal("index", File.ReadAllText(Path.Combine(data, "index.bin")));
        Assert.True(File.Exists(Path.Combine(data, "WebView2", "cache")));
        Assert.False(Directory.Exists(Path.Combine(old, "GeoData")));
        Assert.False(File.Exists(Path.Combine(old, "index.bin")));
        Assert.True(File.Exists(Path.Combine(old, "current", "ImageOrganizer.exe")));
        Assert.True(File.Exists(Path.Combine(old, "Update.exe")));
        Assert.False(Directory.Exists(Path.Combine(data, "current")));
    }

    [Fact]
    public void KeepsWhatIsAlreadyInTheNewFolder()
    {
        using var t = new TestFolder();
        var old = Path.Combine(t.Folder, "old");
        var data = Path.Combine(t.Folder, "new");
        t.Write(@"..\old\index.bin", "stale");
        t.Write(@"..\new\index.bin", "current");

        AppFolders.MoveLegacyData(old, data);

        Assert.Equal("current", File.ReadAllText(Path.Combine(data, "index.bin")));
        Assert.Equal("stale", File.ReadAllText(Path.Combine(old, "index.bin")));
    }

    [Fact]
    public void NoOldFolderIsFine() =>
        AppFolders.MoveLegacyData(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));

    [Fact]
    public void RelocatesPathsInTheOldDataFolderOnly()
    {
        foreach (var legacy in AppFolders.LegacyFolders)
        {
            Assert.Equal(Path.Combine(AppFolders.Data, "GeoData", "DK.zip"), AppFolders.Relocate(Path.Combine(legacy, "GeoData", "DK.zip")));
            var install = Path.Combine(legacy, "current", "x.txt");
            Assert.Equal(install, AppFolders.Relocate(install));
        }
        Assert.Equal(@"D:\Geo\DK.zip", AppFolders.Relocate(@"D:\Geo\DK.zip"));
        Assert.Equal(Path.Combine(AppFolders.Data, "index.bin"), AppFolders.Relocate(Path.Combine(AppFolders.Data, "index.bin")));
        Assert.Equal(GeoDataDefault(), Path.Combine(AppFolders.Data, "GeoData"));
    }

    private static string GeoDataDefault() => Core.Geo.GeoData.DefaultFolder;
}

public class DateDiffersTests
{
    private static FileRow Row(string? best, DateTime modifiedLocal) => new()
    {
        Path = "x", Directory = "d", Name = "x", Extension = "", Kind = "Image",
        BestDate = best, ModifiedUtc = Schema.Utc(modifiedLocal),
    };

    [Fact]
    public void BlankWhenTheBestDateIsTheFileDate()
    {
        var modified = new DateTime(2018, 2, 8, 17, 7, 28, DateTimeKind.Local);
        Assert.Null(Row("2018-02-08 17:07:28", modified).DateDiffers);
        Assert.Null(Row("2018-02-08 17:07:29", modified).DateDiffers); // rounded file time
        Assert.Null(Row(null, modified).DateDiffers);
    }

    [Fact]
    public void NotedWhenItIsNot() =>
        Assert.Equal("differs", Row("2018-02-08 17:07:28", new DateTime(2024, 5, 1, 9, 0, 0, DateTimeKind.Local)).DateDiffers);
}
