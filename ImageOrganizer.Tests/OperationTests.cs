using ImageOrganizer.Core;

namespace ImageOrganizer.Tests;

public sealed class OperationTests : IDisposable
{
    private readonly TestFolder _test = new();

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Choosing_every_file_of_a_group_leaves_no_copy()
    {
        foreach (var name in new[] { "a1", "a2", "b1", "b2" })
            _test.Write(name + ".txt", name[0] == 'a' ? "one" : "three");
        await _test.Scan();
        var files = Duplicates.Find(_test.Database, DuplicateKeys.Size).SelectMany(g => g.Files).ToList();
        Assert.Equal(4, files.Count);

        Assert.False(Duplicates.LeavesNoCopy(files, files.Where(f => !f.Keep)));
        Assert.True(Duplicates.LeavesNoCopy(files, files.Where(f => !f.Keep || f.Group == 2)));
        Assert.False(Duplicates.LeavesNoCopy(files, []));
    }

    [Fact]
    public async Task Duplicates_by_size_are_narrowed_by_hashing_only_the_candidates()
    {
        _test.Write("a.txt", "same content");
        _test.Write(@"sub\a.txt", "same content");
        _test.Write("c.txt", "diff content"); // same size, different bytes
        _test.Write("d.txt", "unique size, never hashed");
        await _test.Scan();

        var bySize = Assert.Single(Duplicates.Find(_test.Database, DuplicateKeys.Size));
        Assert.Equal(3, bySize.Files.Count);

        var hashed = await Duplicates.HashCandidatesAsync(_test.Database, DuplicateKeys.Size | DuplicateKeys.Content);
        Assert.Equal(3, hashed);
        Assert.Equal(0, _test.Count("SELECT COUNT(*) FROM files WHERE name = 'd.txt' AND sha256 IS NOT NULL"));

        var group = Assert.Single(Duplicates.Find(_test.Database, DuplicateKeys.Size | DuplicateKeys.Content));
        Assert.Equal(2, group.Files.Count);
        Assert.Equal(12, group.Wasted);
        Assert.Equal(Path.Combine(_test.Source, "a.txt"), group.Files[0].Path); // shortest path is kept

        var byName = Assert.Single(Duplicates.Find(_test.Database, DuplicateKeys.Name | DuplicateKeys.Size));
        Assert.All(byName.Files, f => Assert.Equal("a.txt", f.Name));
    }

    [Fact]
    public async Task Photos_with_the_same_date_and_camera_are_duplicates_whatever_their_names()
    {
        var jpeg = new TestJpeg { DateTimeOriginal = "2015:08:01 12:00:00", Make = "Apple", Model = "iPhone 6" };
        _test.Write("IMG_0001.jpg", jpeg.ToBytes());
        _test.Write(@"copy\holiday.jpg", (jpeg with { Content = 0x40 }).ToBytes());
        _test.Write("other.jpg", (jpeg with { DateTimeOriginal = "2015:08:01 12:00:01" }).ToBytes());
        await _test.Scan();

        var group = Assert.Single(Duplicates.Find(_test.Database, DuplicateKeys.DateTaken | DuplicateKeys.Camera));
        Assert.Equal(["IMG_0001.jpg", "holiday.jpg"], group.Files.Select(f => f.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Dates_are_set_to_the_best_date_and_the_database_follows()
    {
        var path = _test.Write("photo.jpg", new TestJpeg { DateTimeOriginal = "2010:05:01 10:00:00" }.ToBytes());
        _test.Write("plain.txt", "only file dates");
        await _test.Scan();

        var fix = Assert.Single(Fixes.FindDateFixes(_test.Database));
        Assert.Equal("photo.jpg", fix.File.Name);
        var result = Fixes.ApplyDateFixes(_test.Database, [fix]);
        Assert.Equal(1, result.Done);

        var expected = new DateTime(2010, 5, 1, 10, 0, 0, DateTimeKind.Local);
        Assert.Equal(expected, File.GetLastWriteTime(path));
        Assert.Equal(expected, File.GetCreationTime(path));
        Assert.Empty(Fixes.FindDateFixes(_test.Database));
        Assert.Equal(0, (await _test.Scan()).Updated); // the stored times match the file again
    }

    [Fact]
    public async Task Wrong_extensions_are_fixed_with_their_sidecars()
    {
        _test.Write(@"a\shot.jpg", TestFolder.Png);
        _test.Write(@"a\shot.jpg.xmp", "<x/>");
        _test.Write(@"a\shot.png", TestFolder.Png); // takes the first choice of name
        _test.Write(@"b\clip.jpeg", TestFolder.Mp4);
        _test.Write(@"b\real.jpg", new TestJpeg().ToBytes());
        await _test.Scan();

        var fixes = Fixes.FindExtensionFixes(_test.Database);
        Assert.Equal(["clip.jpeg", "shot.jpg"], fixes.Select(f => f.File.Name).Order());

        var result = Fixes.ApplyExtensionFixes(_test.Database, fixes);
        Assert.Equal(2, result.Done);
        Assert.True(File.Exists(Path.Combine(_test.Source, @"a\shot_1.png")));
        Assert.True(File.Exists(Path.Combine(_test.Source, @"a\shot_1.png.xmp")));
        Assert.True(File.Exists(Path.Combine(_test.Source, @"b\clip.mp4")));
        Assert.Empty(Fixes.FindExtensionFixes(_test.Database));
        Assert.Equal("png", _test.Row("shot_1.png").Extension);

        var rescan = await _test.Scan();
        Assert.Equal((0L, 0L), (rescan.Added, rescan.Removed)); // the database already knew
    }

    [Fact]
    public async Task Bulk_rename_by_date_numbers_clashes_and_keeps_the_rows()
    {
        var jpeg = new TestJpeg { DateTimeOriginal = "2020:01:02 03:04:05" };
        _test.Write("IMG_1.jpg", jpeg.ToBytes());
        _test.Write("IMG_2.JPG", (jpeg with { Content = 9 }).ToBytes());
        await _test.Scan();
        var ids = _test.Rows().Select(r => r.Id).Order().ToList();

        var plan = FileOps.PlanRename(_test.Rows(), "{date:yyyy-MM-dd HH.mm.ss}");
        Assert.Equal(["2020-01-02 03.04.05.jpg", "2020-01-02 03.04.05_1.jpg"], plan.Select(p => Path.GetFileName(p.Target)).Order(StringComparer.Ordinal));
        var result = FileOps.Rename(_test.Database, plan);

        Assert.Equal(2, result.Done);
        Assert.Equal(ids, _test.Rows().Select(r => r.Id).Order());
        Assert.All(_test.Rows(), r => Assert.True(File.Exists(r.Path)));
        Assert.Equal(0, (await _test.Scan()).Added);
    }

    [Fact]
    public async Task Deleting_by_an_old_path_keeps_the_entry_of_a_renamed_file()
    {
        _test.Write("a.txt", "a");
        await _test.Scan();
        var stale = _test.Row("a.txt"); // as another list still shows it
        FileOps.Rename(_test.Database, FilePlan.Rename(_test.Rows(), "b").Files);

        var result = FileOps.Delete(_test.Database, [stale]);
        Assert.Equal((0, 1), (result.Done, result.Failed.Count));
        var renamed = Assert.Single(_test.Rows());
        Assert.Equal("b.txt", renamed.Name);

        FileOps.FollowMoves([stale], [renamed]);
        Assert.Equal((renamed.Path, "b.txt"), (stale.Path, stale.Name));
        Assert.True(File.Exists(Path.Combine(_test.Source, "b.txt")));
    }

    [Fact]
    public async Task A_rename_can_change_only_upper_and_lower_case()
    {
        _test.Write("IMG_1.JPG", new TestJpeg().ToBytes());
        _test.Write("img_2.jpg", new TestJpeg { Content = 2 }.ToBytes());
        await _test.Scan();

        var plan = FilePlan.Rename(_test.Rows(), "img_{n}");
        Assert.Equal((1, 1), (plan.Count, plan.Unchanged));
        Assert.Equal((0, 2), (FilePlan.Rename(_test.Rows(), null).Count, FilePlan.Rename(_test.Rows(), " ").Unchanged));
        Assert.Equal(1, FileOps.Rename(_test.Database, plan.Files).Done);
        Assert.Equal(["img_1.jpg", "img_2.jpg"], Directory.GetFiles(_test.Source).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Copying_into_folders_by_date_skips_files_already_there()
    {
        _test.Write("a.jpg", new TestJpeg { DateTimeOriginal = "2019:07:01 10:00:00" }.ToBytes());
        _test.Write("b.jpg", new TestJpeg { DateTimeOriginal = "2021:12:24 18:00:00", Content = 3 }.ToBytes());
        await _test.Scan();
        var target = Path.Combine(_test.Folder, "archive");

        var plan = FileOps.PlanTransfer(_test.Rows(), target, @"{date:yyyy}\{date:MM}");
        var result = FileOps.Transfer(_test.Database, plan, move: false, setDatesToBest: true);
        Assert.Equal(2, result.Done);
        var copy = Path.Combine(target, "2019", "07", "a.jpg");
        Assert.True(File.Exists(copy));
        Assert.Equal(new DateTime(2019, 7, 1, 10, 0, 0), File.GetLastWriteTime(copy));
        Assert.True(File.Exists(Path.Combine(_test.Source, "a.jpg")));

        var again = FileOps.Transfer(_test.Database, FileOps.PlanTransfer(_test.Rows(), target, @"{date:yyyy}\{date:MM}"), move: false);
        Assert.Equal((0, 2), (again.Done, again.Skipped));
        Assert.Equal(2, _test.Count("SELECT COUNT(*) FROM files")); // the archive is not a scanned folder
    }

    private OperationResult Export(string target, bool skipExisting, bool skipDuplicates, bool move = false) =>
        FileOps.Transfer(_test.Database, FileOps.PlanTransfer(_test.Rows(), target, null,
            skipExisting: skipExisting, skipDuplicates: skipDuplicates), move, skipExisting);

    private static string[] Names(string folder) =>
        Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray();

    [Theory]
    [InlineData(false, false, 4, 4)]
    [InlineData(true, false, 4, 0)]
    [InlineData(false, true, 3, 3)]
    [InlineData(true, true, 3, 0)]
    public async Task Skipping_exported_files_and_skipping_duplicates_are_independent(bool existing, bool duplicates, int first, int second)
    {
        _test.Write(@"one\a.txt", "same content");
        _test.Write(@"two\a.txt", "same content");
        _test.Write(@"two\b.txt", "diff content"); // same size, different bytes
        _test.Write(@"two\c.txt", "something else altogether");
        await _test.Scan();
        var target = Path.Combine(_test.Folder, "archive");

        var result = Export(target, existing, duplicates);
        Assert.Empty(result.Failed);
        Assert.Equal((first, 4 - first), (result.Done, result.Skipped));
        var again = Export(target, existing, duplicates);
        Assert.Empty(again.Failed);
        Assert.Equal((second, 4 - second), (again.Done, again.Skipped));
        Assert.Equal(first + second, Names(target).Length);
    }

    [Fact]
    public async Task Different_files_of_the_same_name_are_both_exported_once_however_often_it_runs()
    {
        _test.Write(@"one\a.txt", "one photo");
        _test.Write(@"two\a.txt", "quite another photo");
        await _test.Scan();
        var target = Path.Combine(_test.Folder, "archive");

        Assert.Equal(2, Export(target, true, true).Done);
        Assert.Equal((0, 2), (Export(target, true, true) is var again ? (again.Done, again.Skipped) : default));
        Assert.Equal(["a.txt", "a_1.txt"], Names(target));
    }

    [Fact]
    public async Task Identical_files_of_different_names_are_duplicates_and_a_move_leaves_them_in_place()
    {
        var a = _test.Write("a.txt", "same content");
        var b = _test.Write("b.txt", "same content");
        await _test.Scan();
        var target = Path.Combine(_test.Folder, "archive");

        var result = Export(target, true, true, move: true);
        Assert.Equal((1, 1), (result.Done, result.Skipped));
        Assert.Single(Names(target));
        Assert.Single(new[] { a, b }, File.Exists);
    }

    [Fact]
    public async Task A_file_edited_since_it_was_hashed_is_not_a_duplicate()
    {
        _test.Write("a.txt", "same content");
        var b = _test.Write("b.txt", "same content");
        await _test.Scan();
        await Duplicates.HashCandidatesAsync(_test.Database, DuplicateKeys.Size);
        File.WriteAllText(b, "diff content");
        File.SetLastWriteTimeUtc(b, DateTime.UtcNow.AddMinutes(5));

        Assert.Equal(2, Export(Path.Combine(_test.Folder, "archive"), true, true).Done);
    }

    [Fact]
    public async Task Moving_within_the_scanned_folder_keeps_the_row_and_its_metadata()
    {
        _test.Write("a.jpg", new TestJpeg { DateTimeOriginal = "2019:07:01 10:00:00", Gps = (55.0, 10.0) }.ToBytes());
        await _test.Scan();
        var before = _test.Row("a.jpg");

        var plan = FileOps.PlanTransfer([before], Path.Combine(_test.Source, "sorted"), "{date:yyyy}");
        Assert.Equal(1, FileOps.Transfer(_test.Database, plan, move: true).Done);

        var after = _test.Row("a.jpg");
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(Path.Combine(_test.Source, "sorted", "2019", "a.jpg"), after.Path);
        Assert.Equal(before.Latitude, after.Latitude);
        Assert.Equal(0, (await _test.Scan()).Added);
    }
}
