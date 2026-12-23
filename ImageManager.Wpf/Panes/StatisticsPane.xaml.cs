using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageManager.Core;
using ImageManager.Wpf.Ui;

namespace ImageManager.Wpf.Panes;

/// <summary>
/// The Statistics pane: what is in the database, in sections that are each read when first shown. Every query has a
/// connection of its own, so nothing has to wait for a slow one.
/// </summary>
public partial class StatisticsPane : UserControl
{
    /// <summary>Null until <see cref="Attach"/>: the controls raise events while they are being made.</summary>
    private IWorkspace? _workspace;

    /// <summary>The sections that show the database as it is.</summary>
    private readonly HashSet<TabItem> _loaded = [];

    /// <summary>Counts the resets, so an answer from before one isn't shown.</summary>
    private int _generation;

    public StatisticsPane() => InitializeComponent();

    /// <summary>Connects the pane to its window.</summary>
    public void Attach(IWorkspace workspace)
    {
        _workspace = workspace;
        IsVisibleChanged += (_, _) => LoadSection();
    }

    /// <summary>Empties the lists, which are from another database.</summary>
    public void Clear()
    {
        foreach (var list in new ItemsControl[] { OverviewList, KindsGrid, ExtensionsGrid, ContentsGrid, ExtensionContentsGrid, YearsGrid,
                     MonthsGrid, DateSourcesGrid, PlacesGrid, CamerasGrid, LargestFilesGrid, FoldersGrid, ProblemsGrid, ErrorsGrid })
            list.ItemsSource = null;
        RootBox.SelectedItem = null;
    }

    /// <summary>The scanned folders to choose from; the one chosen stays chosen when it is still there.</summary>
    public void ShowRoots(IReadOnlyList<RootInfo> roots)
    {
        var selected = (RootBox.SelectedItem as RootInfo)?.Id;
        RootBox.SelectionChanged -= OnRootChanged;
        RootBox.Items.Clear();
        RootBox.Items.Add(new RootInfo(0, $"All folders ({roots.Count})", null, 0, 0));
        foreach (var root in roots)
            RootBox.Items.Add(root);
        RootBox.SelectedItem = RootBox.Items.Cast<RootInfo>().FirstOrDefault(r => r.Id == selected) ?? RootBox.Items[0];
        RootBox.SelectionChanged += OnRootChanged;
    }

    private long? Root => RootBox.SelectedItem is RootInfo { Id: > 0 } root ? root.Id : null;

    private string PlaceLevel => (PlaceLevelBox.SelectedItem as ComboBoxItem)?.Content as string ?? "place";

    /// <summary>Forgets what the sections show, so each is read again when it is next shown.</summary>
    public void Reset()
    {
        _loaded.Clear();
        _generation++;
        LoadSection();
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Reset();

    private void OnRootChanged(object sender, SelectionChangedEventArgs e) => Reset();

    private void OnSectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source == Sections)
            LoadSection();
    }

    private void OnPlaceLevelChanged(object sender, SelectionChangedEventArgs e)
    {
        _loaded.RemoveWhere(t => (string)t.Header == "Places");
        LoadSection();
    }

    /// <summary>Each section is queried when first shown, in the background.</summary>
    private async void LoadSection()
    {
        if (_workspace is not { HasDatabase: true } workspace || !IsVisible || Sections.SelectedItem is not TabItem tab || !_loaded.Add(tab))
            return;
        var database = workspace.Database;
        var root = Root;
        var generation = _generation;
        bool Current() => generation == _generation;
        Task<T> Read<T>(Func<Statistics, T> query) => Task.Run(() =>
        {
            using var statistics = new Statistics(database);
            return query(statistics);
        });

        Cursor = Cursors.AppStarting;
        try
        {
            switch ((string)tab.Header)
            {
                case "Overview":
                    var (overview, kinds) = await Read(s => (s.Overview(root), s.Kinds(root)));
                    if (!Current()) break;
                    OverviewList.ItemsSource = OverviewRows(overview, root, database);
                    KindsGrid.ItemsSource = kinds;
                    break;
                case "Extensions":
                    var extensions = await Read(s => s.Extensions(root));
                    if (Current()) ExtensionsGrid.ItemsSource = extensions;
                    break;
                case "Contents":
                    var (contents, byExtension) = await Read(s => (s.ContentTypes(root), s.ExtensionContents(root)));
                    if (!Current()) break;
                    ContentsGrid.ItemsSource = contents;
                    ExtensionContentsGrid.ItemsSource = byExtension;
                    break;
                case "By year":
                    var years = await Read(s => s.Years(root));
                    if (Current()) YearsGrid.ItemsSource = years;
                    break;
                case "By month":
                    var months = await Read(s => s.Months(root));
                    if (Current()) MonthsGrid.ItemsSource = months;
                    break;
                case "Date sources":
                    var sources = await Read(s => s.DateSources(root));
                    if (Current()) DateSourcesGrid.ItemsSource = sources;
                    break;
                case "Places":
                    var level = PlaceLevel;
                    var places = await Read(s => s.Places(root, level));
                    if (Current() && level == PlaceLevel) PlacesGrid.ItemsSource = places;
                    break;
                case "Cameras":
                    var cameras = await Read(s => s.Cameras(root));
                    if (Current()) CamerasGrid.ItemsSource = cameras;
                    break;
                case "Largest files":
                    var files = await Read(s => s.LargestFiles(root));
                    if (Current()) LargestFilesGrid.ItemsSource = files;
                    break;
                case "Largest folders":
                    var folders = await Read(s => s.LargestFolders(root));
                    if (Current()) FoldersGrid.ItemsSource = folders;
                    break;
                case "Problems":
                    var (problems, errors) = await Read(s => (s.Problems(root), s.Errors(root)));
                    if (!Current()) break;
                    ProblemsGrid.ItemsSource = problems;
                    ErrorsGrid.ItemsSource = errors;
                    break;
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            if (!Current())
                return;
            _loaded.Remove(tab);
            workspace.Status("Couldn't read statistics: " + ex.Message);
        }
        finally
        {
            Cursor = null;
        }
    }

    private static List<KeyValuePair<string, string>> OverviewRows(Overview o, long? root, string database)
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
        rows.Add(Row("Database", database));
        return rows;
    }

    private void OnPathDoubleClick(object sender, MouseButtonEventArgs e)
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

    /// <summary>Lists the files of a country, region or place on the Files pane.</summary>
    private void OnPlaceDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlacesGrid.SelectedItem is PlaceStat place)
            _workspace?.ShowFilesOf(place);
    }
}
