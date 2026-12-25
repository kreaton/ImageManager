using ImageOrganizer.Core;

namespace ImageOrganizer.Tests;

public sealed class DatabaseLocationTests : IDisposable
{
    private readonly TestFolder _test = new();

    public void Dispose() => _test.Dispose();

    private string Moved => Path.Combine(_test.Folder, "moved");

    private static Task<ScanResult> Scan(string folder, string database) => Scanner.RunAsync(new ScanOptions(folder, database));

    private static List<FileRow> Rows(string database) => FileQuery.Find(database, new FileFilter()).Rows;

    [Fact]
    public void The_database_is_in_the_folder_and_one_by_the_old_name_is_found()
    {
        var path = Path.Combine(_test.Source, "ImageOrganizer.db");
        Assert.Equal(path, DatabaseLocation.For(_test.Source));
        foreach (var name in new[] { "MetaFileIndexer.db", "ImageManager.db" }) // the newer name wins
        {
            var legacy = _test.Write(name, "");
            Assert.Equal(legacy, DatabaseLocation.For(_test.Source));
            Assert.True(DatabaseLocation.IsDatabaseFile(name + "-wal"));
        }
        _test.Write("ImageOrganizer.db", "");
        Assert.Equal(path, DatabaseLocation.For(_test.Source));
    }

    [Theory]
    [InlineData(@"C:\Photos\a.db", @"c:\photos\A.DB", true)]
    [InlineData(@"C:\Photos\a.db", @"C:\Photos\x\..\a.db", true)]
    [InlineData(@"C:\Photos\a.db", @"C:\Photos\b.db", false)]
    [InlineData("", "", false)]
    [InlineData("a\0b", "a\0b", false)]
    public void Paths_are_the_same_however_they_are_written(string a, string b, bool same) => Assert.Equal(same, DatabaseLocation.IsSame(a, b));

    [Fact]
    public async Task A_moved_folder_keeps_its_rows()
    {
        _test.Write("a.txt", "one");
        _test.Write(@"sub\b.txt", "two");
        await Scan(_test.Source, DatabaseLocation.For(_test.Source));

        Directory.Move(_test.Source, Moved);
        var database = DatabaseLocation.For(Moved);
        Assert.Equal([new FolderMove(_test.Source, Moved)], DatabaseLocation.FollowMove(database));
        Assert.Equal([Path.Combine(Moved, "a.txt"), Path.Combine(Moved, "sub", "b.txt")], Rows(database).Select(r => r.Path).Order());
        Assert.Equal([Moved, Path.Combine(Moved, "sub")], Rows(database).Select(r => r.Directory).Order());
        Assert.Empty(DatabaseLocation.FollowMove(database));

        var rescan = await Scan(Moved, database);
        Assert.Equal((2L, 0L, 2L, 0L), (rescan.Seen, rescan.Added, rescan.Unchanged, rescan.Removed));
    }

    [Fact]
    public async Task Folders_below_the_database_move_too_also_into_a_folder_of_the_same_name()
    {
        // source\x -> source\x\x, with the row x\x\a.txt in the way of the new path of x\a.txt.
        var x = Path.Combine(_test.Source, "x");
        _test.Write(@"x\p\a.txt", "one");
        _test.Write(@"x\p\x\p\a.txt", "two");
        var database = Path.Combine(x, "ImageOrganizer.db");
        await Scan(Path.Combine(x, "p"), database);

        Directory.Move(x, Moved);
        Directory.CreateDirectory(Path.Combine(x, "p"));
        Directory.Move(Moved, Path.Combine(x, "p", "x"));
        database = Path.Combine(x, "p", "x", "ImageOrganizer.db");
        var root = Path.Combine(x, "p", "x", "p");
        Assert.Equal([root], DatabaseLocation.FollowMove(database).Select(m => m.To));
        Assert.Equal([Path.Combine(root, "a.txt"), Path.Combine(root, "x", "p", "a.txt")], Rows(database).Select(r => r.Path).Order());
        Assert.All(Rows(database), r => Assert.True(File.Exists(r.Path)));
    }

    [Fact]
    public async Task Moving_only_the_database_changes_nothing()
    {
        _test.Write("a.txt", "one");
        var database = DatabaseLocation.For(_test.Source);
        await Scan(_test.Source, database);

        Directory.CreateDirectory(Moved);
        File.Move(database, Path.Combine(Moved, "ImageOrganizer.db"));
        Assert.Empty(DatabaseLocation.FollowMove(Path.Combine(Moved, "ImageOrganizer.db")));
        Assert.Equal(Path.Combine(_test.Source, "a.txt"), Assert.Single(Rows(Path.Combine(Moved, "ImageOrganizer.db"))).Path);
    }

    [Fact]
    public async Task A_database_from_before_moves_are_followed_learns_its_folders_when_opened()
    {
        _test.Write("a.txt", "one");
        var database = DatabaseLocation.For(_test.Source);
        await Scan(_test.Source, database);
        using (var connection = Schema.Open(database))
            Schema.Execute(connection, "ALTER TABLE roots DROP COLUMN relative_path");

        Assert.Empty(DatabaseLocation.FollowMove(database));
        Directory.Move(_test.Source, Moved);
        Assert.Equal([Moved], DatabaseLocation.FollowMove(DatabaseLocation.For(Moved)).Select(m => m.To));
    }

    private static long RootId(string database, string path)
    {
        using var statistics = new Statistics(database);
        return statistics.Roots().Single(r => r.Path == path).Id;
    }

    [Fact]
    public async Task A_folder_with_its_database_elsewhere_is_moved_without_a_scan()
    {
        _test.Write("a.txt", "one");
        _test.Write(@"sub\b.txt", "two");
        await _test.Scan();
        var ids = _test.Rows().Select(r => r.Id).Order().ToList();
        Directory.Move(_test.Source, Moved);
        Assert.Empty(DatabaseLocation.FollowMove(_test.Database)); // it can't know: that folder is relative to the database, and gone

        var moves = DatabaseLocation.MoveFolder(_test.Database, RootId(_test.Database, _test.Source), Moved + @"\");
        Assert.Equal([new FolderMove(_test.Source, Moved)], moves);
        Assert.Equal(ids, _test.Rows().Select(r => r.Id).Order());
        Assert.All(_test.Rows(), r => Assert.True(File.Exists(r.Path)));
        Assert.Equal([Moved, Path.Combine(Moved, "sub")], _test.Rows().Select(r => r.Directory).Order());
        Assert.Empty(DatabaseLocation.FollowMove(_test.Database));
        var rescan = await Scan(Moved, _test.Database);
        Assert.Equal((2L, 0L, 2L, 0L), (rescan.Seen, rescan.Added, rescan.Unchanged, rescan.Removed));
    }

    [Fact]
    public async Task Scanned_folders_next_to_the_moved_one_go_along_unless_they_stayed()
    {
        foreach (var name in new[] { "2020", "2021", "stays" })
        {
            _test.Write($@"top\{name}\a.txt", name);
            await Scan(Path.Combine(_test.Source, "top", name), _test.Database);
        }
        string Old(string name) => Path.Combine(_test.Source, "top", name);
        string New(string name) => Path.Combine(_test.Source, "renamed", name);
        Directory.CreateDirectory(Path.Combine(_test.Source, "renamed"));
        Directory.Move(Old("2020"), New("2020"));
        Directory.Move(Old("2021"), New("2021"));

        var moves = DatabaseLocation.MoveFolder(_test.Database, RootId(_test.Database, Old("2020")), New("2020"));
        Assert.Equal([new FolderMove(Old("2020"), New("2020")), new FolderMove(Old("2021"), New("2021"))], moves);
        Assert.Equal(new[] { New("2020"), New("2021"), Old("stays") }.Order(), _test.Rows().Select(r => r.Directory).Order());
    }

    [Fact]
    public async Task A_wrong_or_taken_place_changes_nothing()
    {
        _test.Write(@"x\a.txt", "one");
        _test.Write(@"y\b.txt", "two");
        string x = Path.Combine(_test.Source, "x"), y = Path.Combine(_test.Source, "y");
        await Scan(x, _test.Database);
        var before = _test.Rows().Select(r => r.Path).ToList();
        var id = RootId(_test.Database, x);
        Assert.Throws<InvalidOperationException>(() => DatabaseLocation.MoveFolder(_test.Database, id, y)); // other files
        Assert.Throws<InvalidOperationException>(() => DatabaseLocation.MoveFolder(_test.Database, id, x)); // where it is
        Assert.Throws<DirectoryNotFoundException>(() => DatabaseLocation.MoveFolder(_test.Database, id, Moved));
        await Scan(y, _test.Database);
        Assert.Throws<InvalidOperationException>(() => DatabaseLocation.MoveFolder(_test.Database, id, y)); // in the database itself
        Assert.Equal([.. before, Path.Combine(y, "b.txt")], _test.Rows().Select(r => r.Path));
    }

    [Fact]
    public async Task Tidying_up_leaves_only_the_database()
    {
        _test.Write("a.txt", "one");
        await _test.Scan();
        Assert.Single(_test.Rows());
        DatabaseLocation.TidyUp(_test.Database);
        Assert.Equal([_test.Database], Directory.GetFiles(_test.Folder));
        Assert.Single(_test.Rows());
    }

    [Fact]
    public async Task Databases_in_subfolders_are_not_listed()
    {
        _test.Write("a.txt", "one");
        _test.Write(@"sub\ImageOrganizer.db", "x");
        _test.Write(@"sub\ImageOrganizer.db-wal", "x");
        Assert.Equal(1, (await _test.Scan()).Seen);
    }
}
