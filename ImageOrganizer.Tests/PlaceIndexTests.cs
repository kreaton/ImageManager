using ImageOrganizer.Core.Geo;

namespace ImageOrganizer.Tests;

public class PlaceIndexTests
{
    private static GeoData Data(TestData data, params string[] sources) =>
        new(sources.Length > 0 ? sources : [data.Folder], data.Folder, Path.Combine(data.Folder, "cache", "index.bin"));

    private static TestData Danish()
    {
        var data = new TestData();
        data.Admin1();
        data.CountryInfo();
        data.WriteZip("DK.zip", ("DK.txt", TestData.DanishRows));
        return data;
    }

    [Fact]
    public async Task Whoever_asks_during_a_load_gets_the_same_index()
    {
        using var data = Danish();
        var places = new PlaceIndex { Data = Data(data) };
        var first = places.LoadAsync();
        var second = places.LoadAsync();
        await second;
        var index = places.Index;
        await first;
        Assert.NotNull(index);
        Assert.Same(index, places.Index);
        Assert.False(places.IsLoading);
    }

    [Fact]
    public async Task A_failed_load_fails_nobody_who_waits_and_can_be_tried_again()
    {
        using var data = Danish();
        var places = new PlaceIndex { Data = Data(data) };
        using (new FileStream(Path.Combine(data.Folder, "countryInfo.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            await Task.WhenAll(places.LoadAsync(), places.LoadAsync());
        Assert.Null(places.Index);
        Assert.Null(places.Locator);
        Assert.NotNull(places.Error);

        await places.LoadAsync();
        Assert.NotNull(places.Index);
        Assert.Null(places.Error);
    }

    [Fact]
    public async Task Files_chosen_during_a_load_are_loaded_after_it()
    {
        using var data = Danish();
        var other = data.WriteText("other.txt", [TestData.Row(1, "Elsewhere", 10, 10, "DK", "18")]);
        var places = new PlaceIndex { Data = Data(data, Path.Combine(data.Folder, "DK.zip")) };
        var first = places.LoadAsync();
        places.Data = Data(data, other);
        await places.LoadAsync();
        await first;
        Assert.Equal("Elsewhere", Assert.Single(places.Index!.Places).Name);
    }

    [Fact]
    public async Task The_locator_follows_the_choice_of_populated_places()
    {
        using var data = Danish();
        var places = new PlaceIndex { Data = Data(data) };
        await places.LoadAsync();
        var populated = places.Locator!;
        Assert.Same(populated, places.Locator);
        Assert.NotEqual("Store Bakke", populated.Locate(56, 10)!.Place);
        places.PopulatedOnly = false;
        Assert.Equal("Store Bakke", places.Locator!.Locate(56, 10)!.Place);
        Assert.NotEqual(populated.Stamp, places.Locator.Stamp);
    }

    [Fact]
    public async Task Without_place_files_nothing_is_loaded()
    {
        using var data = new TestData();
        var places = new PlaceIndex { Data = Data(data) };
        await places.LoadAsync();
        Assert.Null(places.Index);
        Assert.Null(places.Error);
        Assert.False(places.IsLoading);
    }
}
