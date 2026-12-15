using MetaFileIndexer.Core;
using Xunit;

namespace MetaFileIndexer.Tests;

public class AppFoldersTests
{
    [Fact]
    public void MovesTheAppsDataButLeavesTheInstall()
    {
        using var t = new TestFolder();
        var old = Path.Combine(t.Folder, "MetaFileIndexer");
        var data = Path.Combine(t.Folder, "MetaFileIndexer.Data");
        t.Write(@"..\MetaFileIndexer\GeoData\cities1000.zip", "zip");
        t.Write(@"..\MetaFileIndexer\index.bin", "index");
        t.Write(@"..\MetaFileIndexer\WebView2\cache", "cache");
        t.Write(@"..\MetaFileIndexer\current\MetaFileIndexer.exe", "app");
        t.Write(@"..\MetaFileIndexer\Update.exe", "update");

        AppFolders.MoveLegacyData(old, data);

        Assert.Equal("zip", File.ReadAllText(Path.Combine(data, "GeoData", "cities1000.zip")));
        Assert.Equal("index", File.ReadAllText(Path.Combine(data, "index.bin")));
        Assert.True(File.Exists(Path.Combine(data, "WebView2", "cache")));
        Assert.False(Directory.Exists(Path.Combine(old, "GeoData")));
        Assert.False(File.Exists(Path.Combine(old, "index.bin")));
        Assert.True(File.Exists(Path.Combine(old, "current", "MetaFileIndexer.exe")));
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
        Assert.Equal(Path.Combine(AppFolders.Data, "GeoData", "DK.zip"), AppFolders.Relocate(Path.Combine(AppFolders.LegacyData, "GeoData", "DK.zip")));
        Assert.Equal(@"D:\Geo\DK.zip", AppFolders.Relocate(@"D:\Geo\DK.zip"));
        var install = Path.Combine(AppFolders.LegacyData, "current", "x.txt");
        Assert.Equal(install, AppFolders.Relocate(install));
        Assert.Equal(GeoDataDefault(), Path.Combine(AppFolders.Data, "GeoData"));
    }

    private static string GeoDataDefault() => Core.Geo.GeoData.DefaultFolder;
}
