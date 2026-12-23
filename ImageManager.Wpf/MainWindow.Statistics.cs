using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageManager.Core;
using ImageManager.Wpf.Ui;

namespace ImageManager.Wpf;

public partial class MainWindow
{
    private Statistics? _statistics;
    private readonly HashSet<TabItem> _loadedStatsTabs = [];
    private int _statsGeneration;

    private long? StatsRoot => StatsRootBox.SelectedItem is RootInfo { Id: > 0 } root ? root.Id : null;

    private void CloseStatistics()
    {
        _statistics?.Dispose();
        _statistics = null;
    }

    /// <summary>Forgets what the statistics tabs show, so each is read again when it is next shown.</summary>
    private void ResetStatistics()
    {
        CloseStatistics();
        _loadedStatsTabs.Clear();
        _statsGeneration++;
        if (Tabs.SelectedItem is TabItem { Header: "Statistics" })
            LoadStatisticsTab();
    }

    private void OnRefreshStatistics(object sender, RoutedEventArgs e) => ResetStatistics();

    private void OnStatsRootChanged(object sender, SelectionChangedEventArgs e) => ResetStatistics();

    private void OnStatsTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source == StatsTabs)
            LoadStatisticsTab();
    }

    private void OnPlaceLevelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
            return;
        _loadedStatsTabs.RemoveWhere(t => (string)t.Header == "Places");
        LoadStatisticsTab();
    }

    /// <summary>Each statistics tab is queried when first shown, in the background.</summary>
    private async void LoadStatisticsTab()
    {
        if (!HasDatabase || StatsTabs.SelectedItem is not TabItem tab || !_loadedStatsTabs.Add(tab))
            return;
        try
        {
            _statistics ??= new Statistics(_loadedDatabase);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            Status("Can't read statistics: " + ex.Message);
            return;
        }
        var s = _statistics;
        var root = StatsRoot;
        var generation = _statsGeneration;
        var level = (PlaceLevelBox.SelectedItem as ComboBoxItem)?.Content as string ?? "place";
        bool Current() => generation == _statsGeneration;

        Cursor = Cursors.AppStarting;
        try
        {
            switch ((string)tab.Header)
            {
                case "Overview":
                    var (overview, kinds) = await Task.Run(() => (s.Overview(root), s.Kinds(root)));
                    if (!Current()) break;
                    OverviewList.ItemsSource = OverviewRows(overview, root);
                    KindsGrid.ItemsSource = kinds;
                    break;
                case "Extensions":
                    var extensions = await Task.Run(() => s.Extensions(root));
                    if (Current()) ExtensionsGrid.ItemsSource = extensions;
                    break;
                case "Contents":
                    var (contents, byExtension) = await Task.Run(() => (s.ContentTypes(root), s.ExtensionContents(root)));
                    if (!Current()) break;
                    ContentsGrid.ItemsSource = contents;
                    ExtensionContentsGrid.ItemsSource = byExtension;
                    break;
                case "By year":
                    var years = await Task.Run(() => s.Years(root));
                    if (Current()) YearsGrid.ItemsSource = years;
                    break;
                case "By month":
                    var months = await Task.Run(() => s.Months(root));
                    if (Current()) MonthsGrid.ItemsSource = months;
                    break;
                case "Date sources":
                    var sources = await Task.Run(() => s.DateSources(root));
                    if (Current()) DateSourcesGrid.ItemsSource = sources;
                    break;
                case "Places":
                    var places = await Task.Run(() => s.Places(root, level));
                    if (Current()) PlacesGrid.ItemsSource = places;
                    break;
                case "Cameras":
                    var cameras = await Task.Run(() => s.Cameras(root));
                    if (Current()) CamerasGrid.ItemsSource = cameras;
                    break;
                case "Largest files":
                    var files = await Task.Run(() => s.LargestFiles(root));
                    if (Current()) LargestFilesGrid.ItemsSource = files;
                    break;
                case "Largest folders":
                    var folders = await Task.Run(() => s.LargestFolders(root));
                    if (Current()) FoldersGrid.ItemsSource = folders;
                    break;
                case "Problems":
                    var (problems, errors) = await Task.Run(() => (s.Problems(root), s.Errors(root)));
                    if (!Current()) break;
                    ProblemsGrid.ItemsSource = problems;
                    ErrorsGrid.ItemsSource = errors;
                    break;
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or ObjectDisposedException)
        {
            _loadedStatsTabs.Remove(tab);
            Status("Couldn't read statistics: " + ex.Message);
        }
        finally
        {
            Cursor = null;
        }
    }

    private List<KeyValuePair<string, string>> OverviewRows(Overview o, long? root)
    {
        static KeyValuePair<string, string> Row(string key, string value) => new(key, value);
        var rows = new List<KeyValuePair<string, string>>
        {
            Row("Files", o.Files.ToString("N0")),
            Row("Total size", Format.Bytes(o.Bytes)),
            Row("Folders with files", o.Folders.ToString("N0")),
            Row("Extensions", o.Extensions.ToString("N0")),
        };
        if (root is null)
            rows.Add(Row("Scanned folders", o.Roots.ToString("N0")));
        rows.Add(Row("Last scan", Schema.ParseUtc(o.LastScan) is { } last ? last.ToLocalTime().ToString("g") : "–"));
        rows.Add(Row("Images with metadata", o.ImageCount.ToString("N0")));
        rows.Add(Row("Audio and video", o.MediaCount.ToString("N0")));
        rows.Add(Row("Documents", o.DocumentCount.ToString("N0")));
        rows.Add(Row("Executables", o.ExecutableCount.ToString("N0")));
        rows.Add(Row("Dated by metadata", o.Dated.ToString("N0")));
        rows.Add(Row("With GPS position", o.WithGps.ToString("N0")));
        rows.Add(Row("With a place", o.Located.ToString("N0")));
        rows.Add(Row("Hashed files", o.HashedFiles.ToString("N0")));
        rows.Add(Row("Invalid files", o.Problems.ToString("N0")));
        rows.Add(Row("Read errors", o.WithErrors.ToString("N0")));
        rows.Add(Row("Raw tags", o.TagCount.ToString("N0")));
        rows.Add(Row("Database size", Format.Bytes(o.DatabaseBytes)));
        rows.Add(Row("Database", _loadedDatabase));
        return rows;
    }

    private void OnStatsDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var path = (sender as DataGrid)?.SelectedItem switch
        {
            FileStat f => f.Path,
            FolderStat f => f.Path,
            ErrorStat f => f.Path,
            _ => null,
        };
        if (path is not null)
            Shell.ShowInExplorer(path);
    }

    /// <summary>Lists the files of a country, region or place on the Files tab.</summary>
    private void OnPlaceDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlacesGrid.SelectedItem is not PlaceStat place)
            return;
        OnClearFilter(sender, e);
        FilterCountry.Text = place.Country == "(not located)" ? "(none)" : place.Country;
        FilterRegion.Text = place.Region;
        FilterPlace.Text = place.Place;
        if (place.Country == "(not located)")
            FilterGps.SelectedIndex = 1;
        SelectTab("Files");
        _ = Search();
    }

    // ---------------------------------------------------------------- SQL

    private static readonly (string Name, string Sql)[] Examples =
    [
        ("Photos per place and year", """
            SELECT country, region, place, substr(best_date, 1, 4) AS year, COUNT(*) AS files
            FROM file_view WHERE place IS NOT NULL GROUP BY 1, 2, 3, 4 ORDER BY year, files DESC
            """),
        ("Photos per camera and year", """
            SELECT make, model, substr(best_date, 1, 4) AS year, COUNT(*) AS files
            FROM file_view WHERE model IS NOT NULL GROUP BY make, model, year ORDER BY year, files DESC
            """),
        ("Furthest from a known place", """
            SELECT path, latitude, longitude, place, country, distance_km FROM file_view
            WHERE distance_km IS NOT NULL ORDER BY distance_km DESC LIMIT 200
            """),
        ("Every date found in a file", """
            SELECT f.path, d.source, d.value FROM file_dates d JOIN files f ON f.id = d.file_id
            WHERE f.id = (SELECT id FROM files WHERE kind = 'image' LIMIT 1)
            """),
        ("Photos whose file dates differ from when they were taken", """
            SELECT path, best_date, best_date_source, created_utc, modified_utc FROM file_view
            WHERE best_date_source NOT IN ('file_created', 'file_modified')
              AND abs(julianday(best_date, 'utc') - julianday(modified_utc)) > 1 LIMIT 1000
            """),
        ("Longest videos", """
            SELECT path, duration, width, height, size FROM file_view WHERE kind = 'video' ORDER BY duration DESC LIMIT 100
            """),
        ("Music by artist", """
            SELECT artist, COUNT(*) AS tracks, COUNT(DISTINCT album) AS albums, ROUND(SUM(duration) / 3600, 1) AS hours
            FROM media_meta WHERE artist IS NOT NULL GROUP BY artist ORDER BY tracks DESC
            """),
        ("Same name in several folders", """
            SELECT name, COUNT(*) AS copies, group_concat(directory, ' | ') AS folders FROM files
            GROUP BY lower(name) HAVING COUNT(*) > 1 ORDER BY copies DESC LIMIT 500
            """),
        ("Files not modified for 5 years", """
            SELECT path, size, modified_utc FROM files WHERE modified_utc < date('now', '-5 years') ORDER BY size DESC LIMIT 500
            """),
        ("Scan history", "SELECT s.*, r.path FROM scans s JOIN roots r ON r.id = s.root_id ORDER BY s.id DESC"),
    ];

    private void InitSql()
    {
        foreach (var (name, _) in Examples)
            ExamplesBox.Items.Add(name);
        SqlGrid.AutoGeneratingColumn += OnSqlColumn;
    }

    private void OnExampleChosen(object sender, SelectionChangedEventArgs e)
    {
        if (ExamplesBox.SelectedIndex < 0)
            return;
        SqlBox.Text = Examples[ExamplesBox.SelectedIndex].Sql;
        RunSql();
    }

    private void OnSqlKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            RunSql();
        }
    }

    private void OnRunSql(object sender, RoutedEventArgs e) => RunSql();

    private async void RunSql()
    {
        if (!HasDatabase)
            return;
        var sql = SqlBox.Text;
        SqlStatus.Text = "Running...";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            _statistics ??= new Statistics(_loadedDatabase);
            var s = _statistics;
            var table = await Task.Run(() => s.RunSql(sql));
            SqlGrid.ItemsSource = table.DefaultView;
            SqlStatus.Text = $"{table.Rows.Count:N0} rows{(table.Rows.Count >= 10_000 ? " (the first 10,000)" : "")} in {clock.ElapsedMilliseconds:N0} ms";
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            SqlGrid.ItemsSource = null;
            SqlStatus.Text = ex.Message;
        }
    }

    /// <summary>
    /// Column names such as "COUNT(*)" or "file_id" don't work as binding paths or headers (an underscore is an access key),
    /// so columns bind by index and show their name as plain text.
    /// </summary>
    private void OnSqlColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (SqlGrid.ItemsSource is not System.Data.DataView view)
            return;
        var index = view.Table!.Columns.IndexOf(e.PropertyName);
        e.Column = new DataGridTextColumn
        {
            Header = new TextBlock { Text = e.PropertyName },
            Binding = new System.Windows.Data.Binding($"[{index}]"),
            SortMemberPath = e.PropertyName,
            MaxWidth = 600,
        };
    }
}
