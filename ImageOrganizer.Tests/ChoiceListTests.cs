using ImageOrganizer.Core;

namespace ImageOrganizer.Tests;

public sealed class ChoiceListTests : IDisposable
{
    private readonly TestFolder _test = new();

    public void Dispose() => _test.Dispose();

    [Theory]
    [InlineData(null, "")]
    [InlineData("  ", "")]
    [InlineData("jpg", "jpg")]
    [InlineData(".JPG, *.jpeg;heic jpg", "jpg jpeg heic")]
    [InlineData("NOT jpg heic", "not jpg heic")]
    [InlineData("jpg not", "jpg \"not\"")]
    [InlineData("\"not\" jpg", "\"not\" jpg")]
    [InlineData("\"old copy\" (none)", "\"old copy\" (none)")]
    public void Reads_what_is_typed_and_writes_it_back(string? typed, string written)
    {
        Assert.Equal(written, ChoiceList.Parse(typed).ToString());
        Assert.Equal(written, ChoiceList.Parse(written).ToString());
    }

    [Fact]
    public void Ticking_and_unticking_changes_only_that_value()
    {
        var choices = ChoiceList.Parse("not jpg").With("heic", true).With("heic", true);
        Assert.Equal("not jpg heic", choices.ToString());
        Assert.Equal("not heic", choices.With("jpg", false).ToString());
    }

    [Theory]
    [InlineData("jpg jpeg", null, "a.jpg b.jpeg")]
    [InlineData("not jpg jpeg", null, "c.txt d e.mp3")]
    [InlineData("txt (none)", null, "c.txt d")]
    [InlineData("not (none)", null, "a.jpg b.jpeg c.txt e.mp3")]
    [InlineData("not", null, "a.jpg b.jpeg c.txt d e.mp3")]
    [InlineData(null, "image audio", "a.jpg b.jpeg e.mp3")]
    [InlineData(null, "not image audio", "c.txt d")]
    [InlineData("not jpg", "image", "b.jpeg")]
    public async Task Finds_files_with_any_of_the_values_or_none(string? extensions, string? kinds, string found)
    {
        foreach (var name in new[] { "a.jpg", "b.jpeg", "c.txt", "d", "e.mp3" })
            _test.Write(name, name);
        await Scanner.RunAsync(new ScanOptions(_test.Source, _test.Database));
        Assert.Equal(found.Split(' '), _test.Rows(new FileFilter { Extensions = extensions, Kinds = kinds }).Select(r => r.Name).Order());
    }
}
