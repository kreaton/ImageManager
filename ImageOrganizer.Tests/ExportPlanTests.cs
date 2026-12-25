using ImageOrganizer.Core;

namespace ImageOrganizer.Tests;

public sealed class ExportPlanTests : IDisposable
{
    private readonly TestFolder _test = new();
    private string Output => Path.Combine(_test.Folder, "out");

    public void Dispose() => _test.Dispose();

    private ExportRequest Request(ExportFiles files) => new(_test.Database, Output) { Files = files };

    private static string[] Names(ExportPlan plan) => plan.Files.Select(f => f.File.Name).Order(StringComparer.Ordinal).ToArray();

    [Theory]
    [InlineData(ExportFiles.Images, "a.jpg", "b.jpg")]
    [InlineData(ExportFiles.Videos, "c.mp4")]
    [InlineData(ExportFiles.ImagesAndVideos, "a.jpg", "b.jpg", "c.mp4")]
    [InlineData(ExportFiles.Matching, "b.jpg", "d.txt")]
    [InlineData(ExportFiles.All, "a.jpg", "b.jpg", "c.mp4", "d.txt")]
    public async Task The_choice_of_files_decides_what_is_exported(ExportFiles files, params string[] expected)
    {
        _test.Write("a.jpg", new TestJpeg { Content = 1 }.ToBytes());
        _test.Write(@"sub\b.jpg", new TestJpeg { Content = 2 }.ToBytes());
        _test.Write("c.mp4", TestFolder.Mp4);
        _test.Write(@"sub\d.txt", "text");
        await _test.Scan();

        // Only Matching looks at the criteria.
        var plan = ExportPlan.Make(Request(files) with { Filter = new FileFilter { Folder = "sub" } });
        Assert.Equal(expected, Names(plan));
        Assert.Equal(expected.Length, plan.Count);
        Assert.Equal(plan.Files.Sum(f => f.File.Size), plan.Size);
    }

    [Fact]
    public async Task Skipped_files_are_listed_but_not_counted()
    {
        _test.Write("a.txt", "first");
        _test.Write("b.txt", "the same");
        _test.Write("c.txt", "the same");
        await _test.Scan();
        Directory.CreateDirectory(Output);
        File.WriteAllText(Path.Combine(Output, "a.txt"), "first");

        var plan = ExportPlan.Make(Request(ExportFiles.All) with { SkipExisting = true, SkipDuplicates = true });
        Assert.Equal(3, plan.Files.Count);
        Assert.Equal((1, 8L, 1, 1), (plan.Count, plan.Size, plan.AlreadyThere, plan.Duplicates));
    }

    [Fact]
    public async Task Files_already_in_the_output_folder_stay_where_they_are()
    {
        _test.Write(@"sorted\a.txt", "a");
        _test.Write(@"sorted too\b.txt", "b");
        await _test.Scan();
        var plan = ExportPlan.Make(new ExportRequest(_test.Database, Path.Combine(_test.Source, "sorted")) { Files = ExportFiles.All });
        Assert.Equal(["b.txt"], Names(plan));
    }

    [Fact]
    public async Task Online_only_files_are_left_out_when_asked()
    {
        var path = _test.Write("cloud.txt", "x");
        _test.Write("local.txt", "y");
        File.SetAttributes(path, FileAttributes.Offline);
        await _test.Scan();

        var plan = ExportPlan.Make(Request(ExportFiles.All) with { SkipCloudFiles = true });
        Assert.Equal(["local.txt"], Names(plan));
        Assert.Equal(1, plan.CloudFiles);
        Assert.Equal(2, ExportPlan.Make(Request(ExportFiles.All)).Count);
    }

    [Fact]
    public void Requests_are_equal_when_nothing_in_them_differs()
    {
        var request = Request(ExportFiles.Matching) with { Filter = new FileFilter { Folder = "x" } };
        Assert.Equal(request, Request(ExportFiles.Matching) with { Filter = new FileFilter { Folder = "x" } });
        Assert.NotEqual(request, request with { Filter = new FileFilter { Folder = "y" } });
        Assert.NotEqual(request, request with { Move = true });
    }
}
