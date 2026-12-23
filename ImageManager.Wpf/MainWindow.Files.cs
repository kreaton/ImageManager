using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageManager.Core;
using ImageManager.Wpf.Ui;

namespace ImageManager.Wpf;

public partial class MainWindow
{
    private const int MaxListed = 100_000;

    private void InitFiles()
    {
        FileGrid.AddColumns(FilesGrid, withQuality: true);
        FilterKind.Items.Add("");
        foreach (var kind in new[] { FileKinds.Image, FileKinds.Video, FileKinds.Audio, FileKinds.Document, FileKinds.Executable,
                     FileKinds.Archive, FileKinds.Code, FileKinds.Text, FileKinds.Other })
            FilterKind.Items.Add(kind);
    }

    /// <summary>Fills the drop-downs with the values in the database.</summary>
    private void LoadFilterValues()
    {
        if (!HasDatabase)
            return;
        try
        {
            void Fill(ComboBox box, string column)
            {
                var text = box.Text;
                box.Items.Clear();
                box.Items.Add("");
                foreach (var value in FileQuery.Values(_loadedDatabase, column))
                    box.Items.Add(value.Length == 0 && column == "extension" ? "(none)" : value);
                box.Text = text;
            }
            Fill(FilterExtensions, "extension");
            Fill(FilterCountry, "country");
            Fill(FilterRegion, "region");
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
        }
    }

    private FileFilter CurrentFilter()
    {
        static string? Text(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        static long? Megabytes(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var mb) ? (long)(mb * 1024 * 1024) : null;
        return new FileFilter
        {
            RootId = FilterRoot.SelectedItem is RootInfo { Id: > 0 } root ? root.Id : null,
            Name = Text(FilterName.Text),
            Folder = Text(FilterFolder.Text),
            Extensions = Text(FilterExtensions.Text),
            Kind = Text(FilterKind.SelectedItem as string ?? ""),
            MinSize = Megabytes(FilterMinSize.Text),
            MaxSize = Megabytes(FilterMaxSize.Text),
            From = FilterFrom.SelectedDate,
            To = FilterTo.SelectedDate,
            Country = Text(FilterCountry.Text),
            Region = Text(FilterRegion.Text),
            Place = Text(FilterPlace.Text),
            Camera = Text(FilterCamera.Text),
            HasGps = FilterGps.SelectedIndex switch { 1 => true, 2 => false, _ => null },
            ProblemsOnly = FilterProblems.IsChecked == true,
            QualityProblemsOnly = FilterQuality.IsChecked == true,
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

    /// <summary>Opens the condition builder on the SQL box's condition, and searches with what it builds.</summary>
    private void OnBuildCondition(object sender, RoutedEventArgs e)
    {
        if (!HasDatabase)
            return;
        var builder = new QueryBuilderWindow(_loadedDatabase, FilterWhere.Text) { Owner = this };
        if (builder.ShowDialog() != true)
            return;
        FilterWhere.Text = builder.Condition;
        _ = Search();
    }

    private void OnClearFilter(object sender, RoutedEventArgs e)
    {
        foreach (var box in new[] { FilterName, FilterFolder, FilterMinSize, FilterMaxSize, FilterCamera, FilterPlace, FilterWhere })
            box.Clear();
        FilterExtensions.Text = FilterCountry.Text = FilterRegion.Text = "";
        FilterKind.SelectedIndex = 0;
        FilterGps.SelectedIndex = 0;
        FilterRoot.SelectedIndex = 0;
        FilterFrom.SelectedDate = FilterTo.SelectedDate = null;
        FilterProblems.IsChecked = FilterQuality.IsChecked = false;
    }

    private async Task Search()
    {
        if (!HasDatabase)
            return;
        var filter = CurrentFilter();
        var database = _loadedDatabase;
        FilesStatus.Text = "Searching...";
        try
        {
            var (rows, total) = await Task.Run(() => FileQuery.Find(database, filter, MaxListed));
            if (database != _loadedDatabase)
                return; // another one was opened meanwhile
            FilesGrid.ItemsSource = rows;
            ShowFilesOnMap(fit: true);
            ShowPreview(null);
            FilesStatus.Text = $"{total:N0} files, {Format.Bytes(rows.Sum(r => r.Size))}" +
                               (total > rows.Count ? $" (the first {rows.Count:N0} are listed; actions take only those)" : "");
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            FilesGrid.ItemsSource = null;
            FilesStatus.Text = "Can't search: " + ex.Message;
        }
    }

    private void OnOpenFile(object sender, RoutedEventArgs e)
    {
        if (FilesGrid.SelectedItem is FileRow row)
            Shell.Open(row.Path);
    }

    /// <summary>The selected rows' full paths, in the order shown.</summary>
    private List<string> SelectedPaths()
    {
        var selected = FilesGrid.SelectedItems.OfType<FileRow>().ToHashSet();
        return FilesGrid.Items.OfType<FileRow>().Where(selected.Contains).Select(r => r.Path).ToList();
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
            FilesStatus.Text = paths.Count == 1 ? "Copied the path." : $"Copied {paths.Count:N0} paths.";
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            FilesStatus.Text = "Can't copy: " + ex.Message; // the clipboard is held by another app
        }
    }

    private Point? _dragStart;
    private bool _reselectOnUp;

    /// <summary>
    /// A press on a row that is already selected keeps the selection, so several files can be dragged out together;
    /// letting go without dragging then selects just that row, as a plain click would.
    /// </summary>
    private void OnFilesMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = null;
        _reselectOnUp = false;
        if (e.ClickCount != 1 || ItemsControl.ContainerFromElement(FilesGrid, (DependencyObject)e.OriginalSource) is not DataGridRow row)
            return;
        _dragStart = e.GetPosition(FilesGrid);
        if (row.IsSelected && FilesGrid.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _reselectOnUp = true;
            FilesGrid.Focus();
        }
    }

    private void OnFilesMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_reselectOnUp && ItemsControl.ContainerFromElement(FilesGrid, (DependencyObject)e.OriginalSource) is DataGridRow row)
        {
            FilesGrid.SelectedItem = row.Item;
            FilesGrid.CurrentCell = new DataGridCellInfo(row.Item, FilesGrid.CurrentCell.Column ?? FilesGrid.Columns.FirstOrDefault());
        }
        _dragStart = null;
        _reselectOnUp = false;
    }

    /// <summary>Dragging selected rows out hands the files to the other app, as Explorer does.</summary>
    private void OnFilesMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed)
            return;
        var delta = e.GetPosition(FilesGrid) - start;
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
        DragDrop.DoDragDrop(FilesGrid, data, DragDropEffects.Copy | DragDropEffects.Link);
    }

    private void OnExportFiles(object sender, RoutedEventArgs e) => ExportCsv(SelectedOrAll(FilesGrid), "Files");

    private void OnDeleteFiles(object sender, RoutedEventArgs e) => _ = DeleteRows(SelectedOrAll(FilesGrid));

    private void OnCopyFiles(object sender, RoutedEventArgs e) => _ = TransferRows(SelectedOrAll(FilesGrid), PlanMode.Copy);

    private void OnMoveFiles(object sender, RoutedEventArgs e) => _ = TransferRows(SelectedOrAll(FilesGrid), PlanMode.Move);

    private void OnRenameFiles(object sender, RoutedEventArgs e) => _ = TransferRows(SelectedOrAll(FilesGrid), PlanMode.Rename);

    /// <summary>Asks where (or what names), shows the plan, and carries it out.</summary>
    private async Task TransferRows(IReadOnlyList<FileRow> rows, PlanMode mode)
    {
        if (rows.Count == 0 || !HasDatabase)
            return;
        var window = new PlanWindow(mode, rows, _settings) { Owner = this };
        if (window.ShowDialog() != true || window.Plan.Count == 0)
            return;
        _settings.Save();
        var plan = window.Plan;
        var database = _loadedDatabase;
        OperationResult? result = null;
        var verb = mode switch { PlanMode.Copy => "copied", PlanMode.Move => "moved", _ => "renamed" };
        var progress = FileProgress(mode switch { PlanMode.Copy => "Copying", PlanMode.Move => "Moving", _ => "Renaming" });
        var skip = window.SkipExisting;
        var setDates = window.SetDates;
        if (await RunBusy("Working...", async token => result = await Task.Run(() => mode switch
            {
                PlanMode.Copy => FileOps.Transfer(database, plan, move: false, skip, setDates, progress, token),
                PlanMode.Move => FileOps.Transfer(database, plan, move: true, skip, false, progress, token),
                _ => FileOps.Rename(database, plan, progress, token),
            })))
        {
            LogResult(mode.ToString(), result!, verb);
            FilesGrid.Items.Refresh();
            DuplicatesPane.RefreshRows();
            ShowFilesOnMap(fit: false);
            DatabaseChanged();
        }
    }
}
