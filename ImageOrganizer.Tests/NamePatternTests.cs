using ImageOrganizer.Core;

namespace ImageOrganizer.Tests;

public class NamePatternTests
{
    private static FileRow File(string name = "IMG_0001.JPG", string? date = "2021-03-04 05:06:07", string? place = null) => new()
    {
        Path = @"C:\photos\Holiday\" + name,
        Directory = @"C:\photos\Holiday",
        Name = name,
        Extension = FileKinds.ExtensionOf(name),
        Kind = "image",
        BestDate = date,
        Place = place,
        Country = place is null ? null : "Denmark",
        Camera = "Apple iPhone 6",
        ContentType = "jpeg",
        ModifiedUtc = "2019-12-31T23:30:00.000Z",
    };

    [Theory]
    [InlineData("{date:yyyy-MM-dd HH.mm.ss}", "2021-03-04 05.06.07")]
    [InlineData("{date}", "20210304_050607")]
    [InlineData("{folder} {n:000}", "Holiday 007")]
    [InlineData("{name}_{camera}", "IMG_0001_Apple iPhone 6")]
    [InlineData("{place}, {country}", "noplace, nocountry")]
    [InlineData("{unknown} {name}", "{unknown} IMG_0001")]
    [InlineData("a/b:c", "a_b_c")]
    public void Expands_tokens(string pattern, string expected) =>
        Assert.Equal(expected, NamePattern.Expand(pattern, File(), 7));

    [Theory]
    [InlineData("[{location} - ]{name}", "IMG_0001", "Aarhus, Denmark - IMG_0001")]
    [InlineData("{name}[ ({place}, {camera})]", "IMG_0001", "IMG_0001 (Aarhus, Apple iPhone 6)")]
    [InlineData("[{date:yyyy-MM-dd} ][{place} ]{name}", "2021-03-04 IMG_0001", "2021-03-04 Aarhus IMG_0001")]
    [InlineData("[x] {name}", "[x] IMG_0001", "[x] IMG_0001")] // no token: just brackets
    [InlineData("[[{place}]] {name}", "[] IMG_0001", "[Aarhus] IMG_0001")]
    public void Parts_in_brackets_are_left_out_without_a_value(string pattern, string without, string with)
    {
        Assert.Equal(without, NamePattern.Expand(pattern, File(), 1));
        Assert.Equal(with, NamePattern.Expand(pattern, File(place: "Aarhus"), 1));
    }

    [Fact]
    public void Brackets_and_braces_in_a_name_are_not_a_pattern() =>
        Assert.Equal("a [{place}] b.jpg", NamePattern.NewName("[{country} ]{name}", File("a [{place}] b.jpg"), 1));

    [Fact]
    public void Optional_folders_and_whole_names_can_be_missing()
    {
        Assert.Equal("2021", NamePattern.Expand(@"{yyyy}\[{location}]", File(), 1, allowFolders: true));
        Assert.Equal("IMG_0001.JPG", NamePattern.NewName("[{location}]", File(), 1));
    }

    [Theory]
    [InlineData("{name} {n}", true)]
    [InlineData("[{N:000} ]{name}", true)]
    [InlineData("{name}", false)]
    public void Finds_the_counter(string pattern, bool expected) => Assert.Equal(expected, NamePattern.HasCounter(pattern));

    [Fact]
    public void Missing_dates_and_places_have_a_word_of_their_own() =>
        Assert.Equal("nodate Aarhus Denmark", NamePattern.Expand("{date} {place} {country}", File(date: null, place: "Aarhus"), 1));

    [Fact]
    public void The_extension_is_kept_unless_the_pattern_has_one()
    {
        Assert.Equal("x.jpg", NamePattern.NewName("x", File(), 1)); // extensions are stored in lower case
        Assert.Equal("x.jpg", NamePattern.NewName("x.{ext}", File(), 1));
    }

    [Fact]
    public void Folder_patterns_keep_their_separators() =>
        Assert.Equal(@"2021\03", NamePattern.Expand(@"{date:yyyy}\{date:MM}", File(), 1, allowFolders: true));

    [Fact]
    public void Date_parts_take_the_best_date_or_the_file_date()
    {
        var file = File(place: "Aarhus");
        var modified = new DateTime(2019, 12, 31, 23, 30, 0, DateTimeKind.Utc).ToLocalTime();
        Assert.Equal(@"image\2021\03\Aarhus, Denmark", NamePattern.Expand(@"{kind}\{yyyy}\{mm}\{location}", file, 1, allowFolders: true));
        Assert.Equal($@"Apple iPhone 6\jpeg\{modified:yyyy}\{modified:MM}\{modified:yyyyMMdd}",
            NamePattern.Expand(@"{camera}\{contents}\{yyyy}\{mm}\{yyyymmdd}", file, 1, allowFolders: true, PatternDate.File));
    }

    [Fact]
    public void A_missing_location_has_a_word_of_its_own() =>
        Assert.Equal("nolocation", NamePattern.Expand("{location}", File(), 1));
}
