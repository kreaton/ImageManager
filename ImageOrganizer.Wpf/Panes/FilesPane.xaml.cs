using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageOrganizer.Core;
using ImageOrganizer.Wpf.Ui;

namespace ImageOrganizer.Wpf.Panes;

/// <summary>
/// The Files pane: the criteria, the files that fit them, and what can be done with those. The criteria also limit what
/// Duplicates, Fix and Export take. Its map and preview are in FilesPane.Preview.cs.
/// </summary>
public partial class FilesPane : UserControl
{
    private const int MaxListed = 100_000;

    /// <summary>The first choice of the Camera box: files from every camera, and those without one.</summary>
    private const string AnyCamera = "Any";

    /// <summary>Null until <see cref="Attach"/>.</summary>
    private IWorkspace? _workspace;

    public FilesPane()
    {
        InitializeComponent();
        FileGrid.AddColumns(RowsGrid, withQuality: true);
        FilterCamera.Items.Add(AnyCamera);
        FilterCamera.SelectedIndex = 0;
        FilterKinds.SetChoices([FileKinds.Image, FileKinds.Video, FileKinds.Audio, FileKinds.Document, FileKinds.Executable,
            FileKinds.Archive, FileKinds.Code, FileKinds.Text, FileKinds.Other]);
    }

    /// <summary>The window. Only code that runs after <see cref="Attach"/> may use it.</summary>
    private IWorkspace Workspace => _workspace ?? throw new InvalidOperationException("The pane isn't attached to a window.");
    private Settings Settings => Workspace.Settings;

    /// <summary>Connects the pane to its window and shows the map and preview as they were left.</summary>
    public void Attach(IWorkspace workspace)
    {
        _workspace = workspace;
        InitPanel();
    }

    /// <summary>
    /// Call when the main window is about to close: puts the size and place of the map and preview in the settings, without
    /// saving them to disk. A preview in its own window then closes along, and opens again next time.
    /// </summary>
    public void PrepareToClose()
    {
        KeepPanel();
        _closingPanelWindow = true;
    }

    /// <summary>Empties the list, whose files are from another database.</summary>
    public void Clear()
    {
        RowsGrid.ItemsSource = null;
        StatusText.Text = "";
        ShowOnMap(fit: false);
        ShowPreview(null);
        FilterRoot.SelectedItem = null;
    }

    /// <summary>Takes files that are gone out of the list.</summary>
    public void RemoveFiles(HashSet<long> ids)
    {
        if (RowsGrid.ItemsSource is List<FileRow> rows && rows.RemoveAll(r => ids.Contains(r.Id)) > 0)
            RowsGrid.Items.Refresh();
        ShowOnMap(fit: false);
    }

    /// <summary>Shows the new paths of files that were moved or renamed.</summary>
    public void FollowMoves(IReadOnlyCollection<FileRow> moved)
    {
        FileOps.FollowMoves(ListedRows(), moved);
        RowsGrid.Items.Refresh();
        ShowOnMap(fit: false);
    }

    /// <summary>The scanned folders to choose from; the one chosen stays chosen when it is still there.</summary>
    public void ShowRoots(IReadOnlyList<RootInfo> roots)
    {
        var selected = (FilterRoot.SelectedItem as RootInfo)?.Id;
        FilterRoot.Items.Clear();
        FilterRoot.Items.Add(new RootInfo(0, "All folders", null, 0, 0));
        foreach (var root in roots)
            FilterRoot.Items.Add(root);
        FilterRoot.SelectedItem = FilterRoot.Items.Cast<RootInfo>().FirstOrDefault(r => r.Id == selected) ?? FilterRoot.Items[0];
    }

    /// <summary>Lists the files of a country, region or place, whatever the criteria were.</summary>
    public void ShowPlace(PlaceStat place)
    {
        ClearFilter();
        FilterCountry.Text = place.Country == "(not located)" ? "(none)" : place.Country;
        FilterRegion.Text = place.Region;
        FilterPlace.Text = place.Place;
        if (place.Country == "(not located)")
            FilterGps.SelectedIndex = 1;
        _ = Search();
    }

    /// <summary>Fills the drop-downs with the values in the database.</summary>
    public void LoadValues()
    {
        if (!Workspace.HasDatabase)
            return;
        try
        {
            void FillCameras()
            {
                var cameras = FileQuery.Values(Workspace.Database, "camera");
                var chosen = FilterCamera.SelectedItem;
                FilterCamera.Items.Clear();
                foreach (var camera in cameras.Prepend(AnyCamera).Append(ChoiceList.None))
                    FilterCamera.Items.Add(camera);
                FilterCamera.SelectedItem = chosen;
                if (FilterCamera.SelectedIndex < 0)
                    FilterCamera.SelectedIndex = 0; // not in this database
            }
            void Fill(ComboBox box, string column)
            {
                var text = box.Text;
                box.Items.Clear();
                box.Items.Add("");
                foreach (var value in FileQuery.Values(Workspace.Database, column))
                    box.Items.Add(value);
                box.Text = text;
            }
            FilterExtensions.SetChoices(FileQuery.Values(Workspace.Database, "extension").Select(e => e.Length == 0 ? ChoiceList.None : e));
            FillCameras();
            Fill(FilterCountry, "country");
            Fill(FilterRegion, "region");
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
        }
    }

    /// <summary>The criteria as they are now, searched for or not.</summary>
    public FileFilter CurrentFilter()
    {
        static string? Text(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        static long? Megabytes(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var mb) ? (long)(mb * 1024 * 1024) : null;
        return new FileFilter
        {
            RootId = FilterRoot.SelectedItem is RootInfo { Id: > 0 } root ? root.Id : null,
            Name = Text(FilterName.Text),
            Folder = Text(FilterFolder.Text),
            Extensions = FilterExtensions.Choices,
            Kinds = FilterKinds.Choices,
            MinSize = Megabytes(FilterMinSize.Text),
            MaxSize = Megabytes(FilterMaxSize.Text),
            From = FilterDates.From,
            To = FilterDates.To,
            Country = Text(FilterCountry.Text),
            Region = Text(FilterRegion.Text),
            Place = Text(FilterPlace.Text),
            Camera = FilterCamera.SelectedIndex > 0 ? (string)FilterCamera.SelectedItem : null,
            HasGps = FilterGps.SelectedIndex switch { 1 => true, 2 => false, _ => null },
            Quality = FilterQuality.Filter,
            Where = Text(FilterWhere.Text),
        };
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = Search();
        }
    }

    private void OnSearch(object sender, RoutedEventArgs e) => _ = Search();

    private void OnQualitySearchWanted(object? sender, EventArgs e) => _ = Search();

    private int _qualityCount;

    /// <summary>
    /// Says in the Quality list how many files fit all the criteria. Waits a moment first, so dragging a slider counts
    /// once and not for every step.
    /// </summary>
    private async void OnQualityCountWanted(object? sender, EventArgs e)
    {
        var request = ++_qualityCount;
        await Task.Delay(200);
        if (request != _qualityCount || !FilterQuality.IsOpen || _workspace is not { HasDatabase: true } workspace)
            return;
        var filter = CurrentFilter();
        var database = workspace.Database;
        string text;
        try
        {
            var count = await Task.Run(() => FileQuery.Count(database, filter));
            text = $"{count:N0} files fit all the criteria";
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            text = "Can't count: " + ex.Message; // such as a mistake in the SQL box
        }
        if (request == _qualityCount)
            FilterQuality.ShowCount(text);
    }

    /// <summary>Opens the condition builder on the SQL box's condition, and searches with what it builds.</summary>
    private void OnBuildCondition(object sender, RoutedEventArgs e)
    {
        if (!Workspace.HasDatabase)
            return;
        var builder = new QueryBuilderWindow(Workspace.Database, FilterWhere.Text) { Owner = Workspace.Window };
        if (builder.ShowDialog() != true)
            return;
        FilterWhere.Text = builder.Condition;
        _ = Search();
    }

    private void OnClearFilter(object sender, RoutedEventArgs e) => ClearFilter();

    private void ClearFilter()
    {
        foreach (var box in new[] { FilterName, FilterFolder, FilterMinSize, FilterMaxSize, FilterPlace, FilterWhere })
            box.Clear();
        FilterExtensions.Text = FilterKinds.Text = FilterCountry.Text = FilterRegion.Text = "";
        FilterGps.SelectedIndex = 0;
        FilterCamera.SelectedIndex = 0;
        FilterRoot.SelectedIndex = 0;
        FilterDates.SetDates();
        FilterQuality.Filter = null;
    }

    private async Task Search()
    {
        if (!Workspace.HasDatabase)
            return;
        var filter = CurrentFilter();
        var database = Workspace.Database;
        StatusText.Text = "Searching...";
        try
        {
            var (rows, total) = await Task.Run(() => FileQuery.Find(database, filter, MaxListed));
            if (database != Workspace.Database)
                return; // another one was opened meanwhile
            RowsGrid.ItemsSource = rows;
            ShowOnMap(fit: true);
            ShowPreview(null);
            StatusText.Text = $"{total:N0} files, {Format.Bytes(rows.Sum(r => r.Size))}" +
                               (total > rows.Count ? $" (the first {rows.Count:N0} are listed; actions take only those)" : "");
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            RowsGrid.ItemsSource = null;
            StatusText.Text = "Can't search: " + ex.Message;
        }
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (RowsGrid.SelectedItem is FileRow row)
            Shell.Open(row.Path);
    }

    private void OnShowInExplorer(object sender, RoutedEventArgs e)
    {
        if (RowsGrid.SelectedItem is FileRow row)
            Shell.ShowInExplorer(row.Path);
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e) => OnOpen(sender, e);

    /// <summary>On the preview event, since the grid takes these keys for itself on KeyDown.</summary>
    private void OnRowKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F11:
                e.Handled = true;
                OpenViewer();
                break;
            case Key.C when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true; // before the grid copies the cell text itself
                CopySelectedPaths();
                break;
            case Key.Delete:
                e.Handled = true;
                // Only what is selected: a key is too easily pressed to take the whole list.
                if (RowsGrid.SelectedItems.Count > 0)
                    _ = Workspace.DeleteFiles(SelectedOrAll());
                break;
            case Key.Enter when RowsGrid.SelectedItem is FileRow row:
                e.Handled = true;
                Shell.Open(row.Path);
                break;
        }
    }

    /// <summary>The selected files, or every file listed when none is selected.</summary>
    private List<FileRow> SelectedOrAll()
    {
        var selected = RowsGrid.SelectedItems.OfType<FileRow>().ToList();
        return selected.Count > 0 ? selected : ListedRows().ToList();
    }

    /// <summary>The selected rows' full paths, in the order shown.</summary>
    private List<string> SelectedPaths()
    {
        var selected = RowsGrid.SelectedItems.OfType<FileRow>().ToHashSet();
        return RowsGrid.Items.OfType<FileRow>().Where(selected.Contains).Select(r => r.Path).ToList();
    }

    /// <summary>Ctrl+C: the selected files' paths as text, one per line.</summary>
    private void CopySelectedPaths()
    {
        var paths = SelectedPaths();
        if (paths.Count == 0)
            return;
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, paths));
            StatusText.Text = paths.Count == 1 ? "Copied the path." : $"Copied {paths.Count:N0} paths.";
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            StatusText.Text = "Can't copy: " + ex.Message; // the clipboard is held by another app
        }
    }

    private Point? _dragStart;
    private bool _reselectOnUp;

    /// <summary>
    /// A press on a row that is already selected keeps the selection, so several files can be dragged out together;
    /// letting go without dragging then selects just that row, as a plain click would.
    /// </summary>
    private void OnRowMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = null;
        _reselectOnUp = false;
        if (e.ClickCount != 1 || ItemsControl.ContainerFromElement(RowsGrid, (DependencyObject)e.OriginalSource) is not DataGridRow row)
            return;
        _dragStart = e.GetPosition(RowsGrid);
        if (row.IsSelected && RowsGrid.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _reselectOnUp = true;
            RowsGrid.Focus();
        }
    }

    private void OnRowMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_reselectOnUp && ItemsControl.ContainerFromElement(RowsGrid, (DependencyObject)e.OriginalSource) is DataGridRow row)
        {
            RowsGrid.SelectedItem = row.Item;
            RowsGrid.CurrentCell = new DataGridCellInfo(row.Item, RowsGrid.CurrentCell.Column ?? RowsGrid.Columns.FirstOrDefault());
        }
        _dragStart = null;
        _reselectOnUp = false;
    }

    /// <summary>Dragging selected rows out hands the files to the other app, as Explorer does.</summary>
    private void OnRowMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed)
            return;
        var delta = e.GetPosition(RowsGrid) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        _dragStart = null;
        _reselectOnUp = false;
        var paths = SelectedPaths().Where(System.IO.File.Exists).ToArray();
        if (paths.Length == 0)
            return;
        var data = new DataObject();
        var files = new System.Collections.Specialized.StringCollection();
        files.AddRange(paths);
        data.SetFileDropList(files);
        data.SetText(string.Join(Environment.NewLine, paths));
        DragDrop.DoDragDrop(RowsGrid, data, DragDropEffects.Copy | DragDropEffects.Link);
    }

    private void OnSelectAll(object sender, RoutedEventArgs e)
    {
        RowsGrid.SelectAll();
        RowsGrid.Focus(); // so the rows show as selected, and Ctrl-click can take some out again
    }

    private void OnExportCsv(object sender, RoutedEventArgs e) => Workspace.ExportCsv(SelectedOrAll(), "Files");

    private void OnDelete(object sender, RoutedEventArgs e) => _ = Workspace.DeleteFiles(SelectedOrAll());

    private void OnCopy(object sender, RoutedEventArgs e) => _ = Workspace.TransferFiles(SelectedOrAll(), PlanMode.Copy);

    private void OnMove(object sender, RoutedEventArgs e) => _ = Workspace.TransferFiles(SelectedOrAll(), PlanMode.Move);

    private void OnRename(object sender, RoutedEventArgs e) => _ = Workspace.TransferFiles(SelectedOrAll(), PlanMode.Rename);


}
