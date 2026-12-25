using System.Text;
using ImageOrganizer.Core;

namespace ImageOrganizer.Tests;

public sealed class JsonFileTests : IDisposable
{
    public sealed class Choices
    {
        public string Name { get; set; } = "default";
        public List<string> Folders { get; set; } = [];
    }

    private readonly TestFolder _test = new();

    public void Dispose() => _test.Dispose();

    private string FilePath => Path.Combine(_test.Folder, "app", "settings.json");

    private JsonFile<Choices> Settings => new(FilePath);

    private string[] Files() => Directory.GetFiles(Path.GetDirectoryName(FilePath)!).Select(f => Path.GetFileName(f)).Order().ToArray();

    [Fact]
    public void What_is_saved_is_loaded_and_nothing_else_is_left()
    {
        Assert.Equal("default", Settings.Load().Name);
        Assert.True(Settings.Save(new Choices { Name = "Århus", Folders = [@"C:\Photos"] }));
        Assert.True(Settings.Save(new Choices { Name = "Skagen", Folders = [@"D:\Photos"] }));
        var loaded = Settings.Load();
        Assert.Equal("Skagen", loaded.Name);
        Assert.Equal([@"D:\Photos"], loaded.Folders);
        Assert.Equal(["settings.json"], Files());
    }

    [Fact]
    public void A_save_that_was_cut_off_leaves_the_earlier_file()
    {
        Settings.Save(new Choices { Name = "whole" });
        File.WriteAllText(FilePath + ".tmp", "{ \"Name\": \"ha");
        Assert.Equal("whole", Settings.Load().Name);
        Assert.True(Settings.Save(new Choices { Name = "next" }));
        Assert.Equal("next", Settings.Load().Name);
        Assert.Equal(["settings.json"], Files());
    }

    [Theory]
    [InlineData("{ \"Name\": \"ha")]
    [InlineData("")]
    [InlineData("\0\0\0\0")]
    public void A_damaged_file_is_kept_beside_the_new_one(string text)
    {
        Settings.Save(new Choices());
        File.WriteAllText(FilePath, text);
        var file = Settings;
        Assert.Equal("default", file.Load().Name);
        Assert.True(file.Save(new Choices { Name = "new" }));
        Assert.Equal(text, File.ReadAllText(file.DamagedPath));
        Assert.Equal("new", Settings.Load().Name);
    }

    [Fact]
    public void A_file_that_could_not_be_opened_is_not_replaced()
    {
        Settings.Save(new Choices { Name = "mine" });
        var file = Settings;
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal("default", file.Load().Name);
        Assert.False(file.Save(new Choices()));
        Assert.Equal("mine", Settings.Load().Name);
    }

    [Fact]
    public async Task A_file_that_is_held_for_a_moment_is_waited_for()
    {
        Settings.Save(new Choices { Name = "mine" });
        var held = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None);
        var loading = Task.Run(() => Settings.Load());
        await Task.Delay(150);
        held.Dispose();
        Assert.Equal("mine", (await loading).Name);
    }

    [Fact]
    public void A_save_that_fails_leaves_the_file_as_it_was()
    {
        Settings.Save(new Choices { Name = "mine" });
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(Settings.Save(new Choices { Name = "other" }));
        Assert.Equal("mine", Settings.Load().Name);
    }

    [Fact]
    public void The_file_of_an_earlier_version_is_read_until_there_is_a_new_one()
    {
        var legacy = _test.Write("old.json", Encoding.UTF8.GetBytes("{ \"Name\": \"old\" }"));
        Assert.Equal("old", Settings.Load(legacy).Name);
        Settings.Save(new Choices { Name = "new" });
        Assert.Equal("new", Settings.Load(legacy).Name);
    }
}
