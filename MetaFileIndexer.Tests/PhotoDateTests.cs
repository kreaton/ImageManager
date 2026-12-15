using MetaFileIndexer.Core;

namespace MetaFileIndexer.Tests;

public class PhotoDateTests
{
    private static readonly DateTime Now = new(2026, 11, 6, 12, 0, 0);
    private static readonly DateTime FileCreated = new(2026, 1, 2);
    private static readonly DateTime FileModified = new(2025, 3, 4);

    private static ResolvedDate Resolve(params DateCandidate[] candidates) =>
        PhotoDate.Resolve(candidates, FileCreated, FileModified, Now);

    [Fact]
    public void Oldest_metadata_date_wins()
    {
        var result = Resolve(
            new("exif_date_time_original", new DateTime(2010, 5, 1)),
            new("exif_date_time", new DateTime(2008, 2, 1)),
            new("xmp_modify_date", new DateTime(2020, 1, 1)));

        Assert.Equal(new DateTime(2008, 2, 1), result.Value);
        Assert.Equal("exif_date_time", result.Source);
    }

    [Fact]
    public void Tie_goes_to_the_first_listed_source()
    {
        var date = new DateTime(2010, 5, 1);
        Assert.Equal("exif_date_time_original", Resolve(new("exif_date_time_original", date), new("exif_date_time", date)).Source);
    }

    [Fact]
    public void Smallest_date_wins_even_by_a_second()
    {
        var result = Resolve(
            new("exif_date_time_original", new DateTime(2024, 6, 1, 0, 30, 5)),
            new("gps_date_time_local", new DateTime(2024, 6, 1, 0, 30, 0)));

        Assert.Equal("gps_date_time_local", result.Source);
    }

    [Fact]
    public void File_date_older_than_the_metadata_wins()
    {
        var result = PhotoDate.Resolve(
            [new DateCandidate("exif_date_time_original", new DateTime(2020, 1, 1))],
            new DateTime(2026, 1, 1), new DateTime(2019, 3, 4), Now);

        Assert.Equal(PhotoDate.FileModifiedSource, result.Source);
        Assert.Equal(new DateTime(2019, 3, 4), result.Value);
    }

    [Fact]
    public void Metadata_wins_a_tie_with_a_file_date()
    {
        var date = new DateTime(2020, 1, 1);
        var result = PhotoDate.Resolve([new DateCandidate("exif_date_time", date)], date, date, Now);

        Assert.Equal("exif_date_time", result.Source);
    }

    [Fact]
    public void Implausible_file_date_is_passed_over()
    {
        var result = PhotoDate.Resolve(
            [new DateCandidate("exif_date_time", new DateTime(2020, 1, 1))],
            new DateTime(2026, 1, 1), new DateTime(1980, 1, 1), Now);

        Assert.Equal("exif_date_time", result.Source);
    }

    [Fact]
    public void Utc_converts_with_the_daylight_saving_of_that_date()
    {
        var zone = TimeZoneInfo.Local;
        var winter = new DateTime(2024, 1, 15, 12, 0, 0);
        var summer = new DateTime(2024, 7, 15, 12, 0, 0);

        Assert.Equal(winter + zone.GetUtcOffset(DateTime.SpecifyKind(winter, DateTimeKind.Utc)), PhotoDate.ToLocal(winter));
        Assert.Equal(summer + zone.GetUtcOffset(DateTime.SpecifyKind(summer, DateTimeKind.Utc)), PhotoDate.ToLocal(summer));
    }

    [Theory]
    [InlineData(1970, 1, 1)]
    [InlineData(1980, 1, 1)]
    [InlineData(1904, 1, 1)]
    [InlineData(1601, 1, 1)]
    [InlineData(1799, 6, 1)]
    [InlineData(2030, 1, 1)]
    public void Implausible_dates_are_ignored_and_reported(int year, int month, int day)
    {
        var result = Resolve(
            new("exif_date_time", new DateTime(year, month, day)),
            new("exif_date_time_original", new DateTime(2010, 5, 1)));

        Assert.Equal(new DateTime(2010, 5, 1), result.Value);
        Assert.Equal("exif_date_time", Assert.Single(result.Ignored).Source);
    }

    [Fact]
    public void Old_scans_keep_their_historic_date()
    {
        Assert.Equal(1936, Resolve(new DateCandidate("xmp_date_created", new DateTime(1936, 1, 1))).Value.Year);
    }

    [Fact]
    public void Older_file_date_is_used_without_metadata()
    {
        var result = Resolve();
        Assert.Equal(FileModified, result.Value);
        Assert.Equal(PhotoDate.FileModifiedSource, result.Source);

        var created = PhotoDate.Resolve([], new DateTime(2001, 1, 2), FileModified, Now);
        Assert.Equal(PhotoDate.FileCreatedSource, created.Source);
    }

    [Theory]
    [InlineData("2004:09:25 11:28:37", 2004, 9, 25, 11, 28, 37, false)]
    [InlineData("2004-09-25T11:28:37+02:00", 2004, 9, 25, 11, 28, 37, false)]
    [InlineData("2004-09-25T11:28:37.25Z", 2004, 9, 25, 11, 28, 37, true)]
    [InlineData("2004-09-25T11:28", 2004, 9, 25, 11, 28, 0, false)]
    [InlineData("20040925", 2004, 9, 25, 0, 0, 0, false)]
    [InlineData("20040925 112837+0200", 2004, 9, 25, 11, 28, 37, false)]
    [InlineData("2004-09", 2004, 9, 1, 0, 0, 0, false)]
    [InlineData("1936", 1936, 1, 1, 0, 0, 0, false)]
    [InlineData("2004:09:25 11:28:37\0 ", 2004, 9, 25, 11, 28, 37, false)]
    public void Parses_metadata_date_forms(string text, int y, int mo, int d, int h, int mi, int s, bool utc)
    {
        Assert.True(PhotoDate.TryParse(text, out var value, out var isUtc));
        Assert.Equal(new DateTime(y, mo, d, h, mi, s), value);
        Assert.Equal(utc, isUtc);
    }

    [Theory]
    [InlineData("0000:00:00 00:00:00")]
    [InlineData("    :  :     :  :  ")]
    [InlineData("2004:13:01 00:00:00")]
    [InlineData("2004:02:30 00:00:00")]
    [InlineData("2004:09:25 24:00:00")]
    [InlineData("not a date")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_invalid_dates(string? text)
    {
        Assert.False(PhotoDate.TryParse(text, out _, out _));
    }
}
