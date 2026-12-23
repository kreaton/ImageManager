using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Navigation;
using ImageManager.Core;
using Microsoft.Win32;

namespace ImageManager.Wpf;

/// <summary>
/// The window: a tab per job with the name of the database beside the tab headers, and one progress line at the bottom that every long
/// operation reports to. Each tab's code is in its own MainWindow.*.cs file.
/// </summary>
public partial class MainWindow : Window
{
    private const string AppTitle = "Image Manager";

    private readonly Settings _settings = Settings.Load();
    private CancellationTokenSource? _busy;
    private bool _closeWhenDone;
    private string _loadedDatabase = "";
    /// <summary>The database the lists were filled from.</summary>
    private string _listedDatabase = "";

    /// <summary>The database in Documents, where it was by default before it went into the scanned folder; empty when there is none.</summary>
    private static string DefaultDatabase()
    {
        var path = DatabaseLocation.For(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        return File.Exists(path) ? path : "";
    }

    public MainWindow()
    {
        InitializeComponent();
        BuildTabStrip();
        DatabaseBox.Text = _settings.DatabasePath ?? DefaultDatabase();

        InitScan();
        InitFiles();
        InitDuplicates();
        InitFix();
        InitExport();
        InitPlaces();
        InitSql();
        InitFilesPanel();

        Loaded += async (_, _) =>
        {
            LoadDatabase(create: false);
            // Nothing scanned yet: start where the scanning is.
            if (RootsGrid.ItemsSource is System.Collections.ICollection { Count: 0 })
                SelectTab("Scan");
            if (_settings.LoadGeoIndexAtStart)
                await LoadGeoIndexAsync(force: false, quiet: true);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F1)
                OnAbout(this, e);
        };
    }

    // ---------------------------------------------------------------- the title bar

    /// <summary>A word on the title bar for each tab, kept in step with the selected tab.</summary>
    private void BuildTabStrip()
    {
        var style = (Style)FindResource("TitleTab");
        foreach (var tab in Tabs.Items.OfType<TabItem>())
        {
            var word = new RadioButton { Content = tab.Header, Style = style, GroupName = "Tabs", Tag = tab, IsChecked = Tabs.SelectedItem == tab };
            word.Checked += (_, _) => Tabs.SelectedItem = tab;
            TabStrip.Children.Add(word);
        }
        Tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == Tabs)
                foreach (var word in TabStrip.Children.OfType<RadioButton>())
                    word.IsChecked = word.Tag == Tabs.SelectedItem;
        };
    }

    private void SelectTab(string header) => Tabs.SelectedItem = Tabs.Items.OfType<TabItem>().First(t => (string)t.Header == header);

    private void OnDatabaseButton(object sender, RoutedEventArgs e)
    {
        SelectTab("Scan");
        // The tab's content is only there after a layout.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
        {
            DatabaseBox.Focus();
            DatabaseBox.SelectAll();
        });
    }

    private void OnDatabaseTextChanged(object sender, TextChangedEventArgs e) => ShowDatabaseState();

    /// <summary>The database's name on the title bar, and under its box on Scan whether it is there yet.</summary>
    private void ShowDatabaseState()
    {
        var path = DatabasePath;
        // Most are called ImageManager.db, so the folder is what tells them apart.
        DatabaseName.Text = !HasDatabase ? "No database"
            : Path.Combine(Path.GetFileName(Path.GetDirectoryName(_loadedDatabase)) ?? "", Path.GetFileName(_loadedDatabase));
        DatabaseButton.ToolTip = (HasDatabase ? _loadedDatabase + "\n" : "") + "Click to change the database on the Scan tab";

        var roots = RootsGrid.ItemsSource as IReadOnlyList<RootInfo> ?? [];
        DatabaseHint.Text = path.Length == 0 ? "Choose a folder: its database goes in the folder itself, unless you choose another place."
            : HasDatabase && SamePath(path, _loadedDatabase)
                ? $"Open: {roots.Sum(r => r.Files):N0} files in {roots.Count:N0} scanned folder{(roots.Count == 1 ? "" : "s")}."
            : File.Exists(path) ? "Press Enter to open this database."
            : "New: made when you click Scan.";
    }

    private static bool SamePath(string a, string b)
    {
        try
        {
            return a.Length > 0 && b.Length > 0 && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseWindow(object sender, RoutedEventArgs e) => Close();

    /// <summary>A maximized window reaches past the screen by its resize border; pull the content back inside.</summary>
    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        var maximized = WindowState == WindowState.Maximized;
        var border = SystemParameters.WindowResizeBorderThickness;
        WindowRoot.Margin = maximized
            ? new Thickness(border.Left + 4, border.Top + 4, border.Right + 4, border.Bottom + 4)
            : new Thickness(0);
        MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized ? "Restore" : "Maximize";
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
    }

    // ---------------------------------------------------------------- the database

    private string DatabasePath => DatabaseBox.Text.Trim().Trim('"');

    private bool HasDatabase => _loadedDatabase.Length > 0 && File.Exists(_loadedDatabase);

    private void OnBrowseDatabase(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Database to create or open",
            Filter = "SQLite database (*.db)|*.db|All files (*.*)|*.*",
            OverwritePrompt = false,
            FileName = Path.GetFileName(DatabasePath),
        };
        var folder = Path.GetDirectoryName(DatabasePath);
        if (Directory.Exists(folder))
            dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(this) != true)
            return;
        DatabaseBox.Text = dialog.FileName;
        LoadDatabase(create: false);
    }

    private void OnDatabaseChanged(object sender, RoutedEventArgs e)
    {
        if (!SamePath(_loadedDatabase, DatabasePath))
            LoadDatabase(create: false);
    }

    private void OnDatabaseKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            LoadDatabase(create: false);
    }

    /// <summary>
    /// Opens the database in the box and refreshes every view of it. One that isn't there yet is only made when
    /// <paramref name="create"/> is set, by a scan, so choosing a folder leaves nothing behind in it.
    /// </summary>
    private void LoadDatabase(bool create)
    {
        CloseStatistics();
        DatabaseLocation.TidyUp(_loadedDatabase);
        _loadedDatabase = "";
        var path = DatabasePath;
        // A folder typed as the database means the one in it.
        if (Directory.Exists(path))
            DatabaseBox.Text = path = DatabaseLocation.For(path);
        if (path.Length > 0 && (create || File.Exists(path)))
        {
            try
            {
                var moved = DatabaseLocation.FollowMove(path);
                _loadedDatabase = Path.GetFullPath(path);
                _settings.DatabasePath = _loadedDatabase;
                _settings.Save();
                Status($"Database {path}" + (moved.Count > 0 ? $" · moved since the last time, now at {string.Join(", ", moved)}" : ""));
                if (moved.Count > 0)
                {
                    Log(moved, "Folders moved together with their database");
                    _listedDatabase = ""; // the lists have the old paths
                }
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or IOException
                                           or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Status("The database can't be opened: " + ex.Message);
            }
        }
        else
            Status("");
        if (!SamePath(_listedDatabase, _loadedDatabase))
            ClearLists();
        _listedDatabase = _loadedDatabase;
        DatabaseChanged();
    }

    /// <summary>Empties the lists filled from another database: their rows' ids mean other files in this one.</summary>
    private void ClearLists()
    {
        FilesGrid.ItemsSource = null;
        FilesStatus.Text = "";
        ShowFilesOnMap(fit: false);
        ShowPreview(null);
        DuplicatesGrid.ItemsSource = null;
        DuplicateGroups.ItemsSource = _duplicateGroups = [];
        DuplicatesStatus.Text = "";
        FixGrid.ItemsSource = null;
        FixStatus.Text = "";
        _exportPlan = [];
        _exportPlanFor = null;
        ExportGrid.ItemsSource = null;
        ExportStatus.Text = "";
        SqlGrid.ItemsSource = null;
        foreach (var list in new ItemsControl[] { OverviewList, KindsGrid, ExtensionsGrid, ContentsGrid, ExtensionContentsGrid, YearsGrid,
                     MonthsGrid, DateSourcesGrid, PlacesGrid, CamerasGrid, LargestFilesGrid, FoldersGrid, ProblemsGrid, ErrorsGrid })
            list.ItemsSource = null;
        FilterRoot.SelectedItem = null;
        StatsRootBox.SelectedItem = null;
    }

    /// <summary>Call after anything changed the database: views reload when next shown.</summary>
    private void DatabaseChanged()
    {
        _exportPlanFor = null;
        LoadRoots();
        ShowDatabaseState();
        LoadFilterValues();
        ResetStatistics();
        UpdateGeoStatus();
    }

    private void OnAbout(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    private void OnLink(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Tabs)
            return;
        if (Tabs.SelectedItem is TabItem { Header: "Statistics" })
            LoadStatisticsTab();
        if (Tabs.SelectedItem is TabItem { Header: "Duplicates" })
            RefreshDuplicates();
        if (Tabs.SelectedItem is TabItem { Header: "Export" })
            ShowExportChanged();
        if (Tabs.SelectedItem is TabItem { Header: "Places" })
            UpdateGeoStatus();
        if (Tabs.SelectedItem is TabItem { Header: "Files" })
            StartDockedMap();
    }

    // ---------------------------------------------------------------- long operations

    /// <summary>
    /// Runs one long operation at a time, with the progress line and Cancel at the bottom. The tabs are disabled
    /// meanwhile so nothing else changes the database under it.
    /// </summary>
    private async Task<bool> RunBusy(string starting, Func<CancellationToken, Task> work)
    {
        if (_busy is not null)
        {
            MessageBox.Show(this, "Wait for the running operation to finish, or cancel it.", AppTitle, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        if (!HasDatabase)
        {
            MessageBox.Show(this, "There is no database open. Choose a folder on the Scan tab and scan it first.", AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        _busy = new CancellationTokenSource();
        SetBusy(true, starting);
        try
        {
            await work(_busy.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            Status("Cancelled.");
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException or Microsoft.Data.Sqlite.SqliteException or System.Net.Http.HttpRequestException)
        {
            Status("Failed: " + ex.Message);
            MessageBox.Show(this, ex.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally
        {
            _busy.Dispose();
            _busy = null;
            SetBusy(false, null);
            if (_closeWhenDone)
                Close();
        }
    }

    private void SetBusy(bool busy, string? text)
    {
        Tabs.IsEnabled = !busy;
        DatabaseButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Progress.IsIndeterminate = true;
        CurrentText.Text = "";
        if (text is not null)
            StatusText.Text = text;
        Cursor = busy ? Cursors.AppStarting : null;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        _busy?.Cancel();
        CancelButton.IsEnabled = false;
        Status("Cancelling: what is done so far is kept...");
    }

    /// <summary>A progress reporter for operations that count files.</summary>
    private Progress<OperationProgress> FileProgress(string verb) => new(p =>
    {
        Progress.IsIndeterminate = p.Total == 0;
        Progress.Value = p.Total == 0 ? 0 : 100.0 * p.Done / p.Total;
        StatusText.Text = $"{verb} {p.Done:N0} of {p.Total:N0}...";
        CurrentText.Text = p.Current ?? "";
    });

    private void Status(string text)
    {
        StatusText.Text = text;
        CurrentText.Text = "";
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_busy is not null)
        {
            // Let the operation keep what it has done, then close.
            e.Cancel = true;
            _closeWhenDone = true;
            _busy.Cancel();
            return;
        }
        SaveScanSettings();
        SaveExportSettings();
        SaveFilesPanel();
        _closingPanelWindow = true; // the panel's window closes with this one, and opens again next time
        _settings.Save();
        CloseStatistics();
        DatabaseLocation.TidyUp(_loadedDatabase);
    }

    // ---------------------------------------------------------------- the log

    private void Log(IEnumerable<string> lines, string? heading = null)
    {
        var sb = new StringBuilder();
        if (heading is not null)
            sb.AppendLine($"--- {DateTime.Now:yyyy-MM-dd HH:mm:ss} {heading}");
        foreach (var line in lines)
            sb.AppendLine(line);
        LogBox.AppendText(sb.ToString());
        LogBox.ScrollToEnd();
    }

    private void LogResult(string heading, OperationResult result, string verb)
    {
        Log(result.Log.Concat(result.Failed.Select(f => $"failed    {f.Path}: {f.Error}")), $"{heading}: {result.Summary(verb)}");
        Status($"{heading}: {result.Summary(verb)}" + (result.Failed.Count > 0 ? " (see the Log tab)" : ""));
    }

    private void OnSaveLog(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save the log",
            Filter = "Text (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = $"ImageManager log {DateTime.Now:yyyy-MM-dd HHmm}.txt",
        };
        if (dialog.ShowDialog(this) == true)
            File.WriteAllText(dialog.FileName, LogBox.Text, Encoding.UTF8);
    }

    private void OnClearLog(object sender, RoutedEventArgs e) => LogBox.Clear();

    // ---------------------------------------------------------------- file lists

    /// <summary>The columns every list of files shows, after any of its own.</summary>
    private static void AddFileColumns(DataGrid grid, bool withFolder = true, bool withQuality = false)
    {
        var bytes = (IValueConverter)Application.Current.Resources["Bytes"];
        var right = (Style)Application.Current.Resources["RightCell"];
        void Text(object header, string path, double width = double.NaN, IValueConverter? converter = null, string? sort = null,
            Style? style = null, string? format = null)
        {
            var column = new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path) { Converter = converter, StringFormat = format },
                SortMemberPath = sort ?? path,
                ElementStyle = style,
            };
            if (!double.IsNaN(width))
                column.Width = width;
            grid.Columns.Add(column);
        }
        Text("Name", nameof(FileRow.Name), 230);
        Text("Size", nameof(FileRow.Size), 90, bytes, style: right);
        Text("Best date", nameof(FileRow.BestDate), 140);
        Text("File date", nameof(FileRow.DateDiffers), 80);
        Text("Kind", nameof(FileRow.Kind), 70);
        Text("Contents", nameof(FileRow.ContentType), 75);
        Text("Camera", nameof(FileRow.Camera), 140);
        Text("Pixels", nameof(FileRow.Dimensions), 95, sort: nameof(FileRow.Width));
        Text("Location", nameof(FileRow.Location), 220);
        Text("Problem", nameof(FileRow.Problem), 140);
        if (withQuality)
        {
            static TextBlock Header(string text, string tip) => new() { Text = text, ToolTip = tip };
            var why = new Style(typeof(TextBlock));
            why.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(nameof(FileRow.QualityError))));
            Text(Header("Quality", "The image quality check, made while scanning with \"Image quality\" on: blurry, soft, dark, bright, " +
                     "low contrast, blank (nearly one flat tone) or damaged (decoder warnings), \"good\" when none, \"not read\" when the " +
                     "photo couldn't be decoded (hover for why). The limits are strict on purpose and measured on a copy shrunk to " +
                     $"{ImageQuality.MaxSide} px: fog, night shots and soft backgrounds can be flagged without being faulty."),
                nameof(FileRow.Quality), 120, style: why);
            Text(Header("Sharpness", $"Edge strength (variance of the Laplacian): under {QualityReport.BlurryBelow:0} blurry, " +
                     $"{QualityReport.BlurryBelow:0} to {QualityReport.SoftBelow:0} slightly soft, above {QualityReport.SoftBelow:0} sharp"),
                nameof(FileRow.Sharpness), 85, style: right, format: "N0");
            Text(Header("Brightness", $"Mean gray level, 0 to 255: {QualityReport.DarkBelow:0} to {QualityReport.BrightAbove:0} is normal, " +
                     $"under {QualityReport.DarkBelow:0} very dark, over {QualityReport.BrightAbove:0} very bright"),
                nameof(FileRow.Brightness), 85, style: right, format: "0");
            Text(Header("Contrast", $"Spread of the tones (standard deviation): under {QualityReport.LowContrastBelow:0} low contrast " +
                     $"(flat, hazy), under {QualityReport.BlankContrastBelow:0} almost one flat tone"),
                nameof(FileRow.Contrast), 75, style: right, format: "0");
        }
        if (withFolder)
            Text("Folder", nameof(FileRow.Directory), 400);
    }

    /// <summary>The selected rows of a grid, or all of them when none is selected.</summary>
    private static List<FileRow> SelectedOrAll(DataGrid grid)
    {
        var selected = grid.SelectedItems.OfType<FileRow>().ToList();
        if (selected.Count > 0)
            return selected;
        return grid.ItemsSource is System.Collections.IEnumerable all ? all.OfType<FileRow>().ToList() : [];
    }

    private static FileRow? RowOf(object? item) => item switch
    {
        FileRow row => row,
        DateFix fix => fix.File,
        ExtensionFix fix => fix.File,
        PlanWindow.PreviewRow preview => preview.File,
        _ => null,
    };

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid grid && RowOf(grid.SelectedItem) is { } row)
            OpenFile(row.Path);
    }

    /// <summary>Del deletes and Enter opens. On the preview event, since the grid takes both keys for itself on KeyDown.</summary>
    private void OnGridPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not DataGrid grid)
            return;
        if (e.Key == Key.Delete)
        {
            e.Handled = true;
            var rows = grid.SelectedItems.OfType<FileRow>().ToList();
            if (grid == DuplicatesGrid)
                DeleteSelectedDuplicates(); // warns when no copy would be left
            else if (rows.Count > 0)
                _ = DeleteRows(rows);
        }
        else if (e.Key == Key.Enter && RowOf(grid.SelectedItem) is { } row)
        {
            e.Handled = true;
            OpenFile(row.Path);
        }
    }

    /// <summary>The grid of the tab in front, for the buttons several tabs share.</summary>
    private DataGrid? CurrentGrid => (Tabs.SelectedItem as TabItem)?.Header switch
    {
        "Files" => FilesGrid,
        "Duplicates" => DuplicatesGrid,
        "Fix" => FixGrid,
        "Export" => ExportGrid,
        _ => null,
    };

    private void OnShowFile(object sender, RoutedEventArgs e)
    {
        if (CurrentGrid is { } grid && RowOf(grid.SelectedItem) is { } row)
            ShowInExplorer(row.Path);
    }

    private static void OpenFile(string path)
    {
        if (!File.Exists(path))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            ShowInExplorer(path);
        }
    }

    private static void ShowInExplorer(string path)
    {
        if (File.Exists(path))
            Process.Start("explorer.exe", $"/select,\"{path}\"");
        else if (Directory.Exists(path))
            Process.Start("explorer.exe", $"\"{path}\"");
    }

    /// <summary>Saves rows as CSV in the region's format (Excel opens it as it is), with a header row.</summary>
    private void ExportCsv(IEnumerable<FileRow> rows, string name)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export the list",
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"{name} {DateTime.Now:yyyy-MM-dd}.csv",
        };
        if (dialog.ShowDialog(this) != true)
            return;
        var separator = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
        string Field(object? value)
        {
            var text = value switch
            {
                null => "",
                double d => d.ToString(CultureInfo.CurrentCulture),
                IFormattable f => f.ToString(null, CultureInfo.CurrentCulture),
                _ => value.ToString() ?? "",
            };
            return text.Contains(separator) || text.Contains('"') || text.Contains('\n') ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
        }
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(separator, "path", "name", "size", "best_date", "best_date_source", "kind", "content", "camera",
            "width", "height", "latitude", "longitude", "place", "region", "country", "problem", "sha256", "group",
            "quality", "sharpness", "brightness", "contrast"));
        foreach (var r in rows)
            sb.AppendLine(string.Join(separator, new object?[]
            {
                r.Path, r.Name, r.Size, r.BestDate, r.BestDateSource, r.Kind, r.ContentType, r.Camera, r.Width, r.Height,
                r.Latitude, r.Longitude, r.Place, r.Region, r.Country, r.Problem, r.Sha256, r.Group == 0 ? null : r.Group,
                r.Quality, r.Sharpness is { } s ? Math.Round(s) : null, r.Brightness is { } b ? Math.Round(b) : null,
                r.Contrast is { } c ? Math.Round(c) : null,
            }.Select(Field)));
        File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Status($"Saved {dialog.FileName}");
    }

    private bool Confirm(string text, MessageBoxImage image = MessageBoxImage.Question) =>
        MessageBox.Show(this, text, AppTitle, MessageBoxButton.OKCancel, image, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    /// <summary>Deletes rows to the Recycle Bin after asking, from whichever list they are in.</summary>
    private async Task DeleteRows(IReadOnlyList<FileRow> rows)
    {
        if (rows.Count == 0)
            return;
        var size = rows.Sum(r => r.Size);
        if (!Confirm($"Move {rows.Count:N0} file{(rows.Count == 1 ? "" : "s")} ({Format.Bytes(size)}) to the Recycle Bin?\n\n" +
                     string.Join("\n", rows.Take(8).Select(r => r.Path)) + (rows.Count > 8 ? "\n..." : ""), MessageBoxImage.Warning))
            return;
        OperationResult? result = null;
        var database = _loadedDatabase;
        var progress = FileProgress("Deleting");
        if (await RunBusy("Deleting...", async token => result = await Task.Run(() => FileOps.Delete(database, rows, progress, token))))
        {
            LogResult("Delete", result!, "moved to the Recycle Bin");
            RemoveFromLists(rows.Where(r => !File.Exists(r.Path)).ToList());
            DatabaseChanged();
        }
    }

    /// <summary>Takes rows that are no longer there out of the lists that show them.</summary>
    private void RemoveFromLists(IReadOnlyList<FileRow> gone)
    {
        var ids = gone.Select(r => r.Id).ToHashSet();
        foreach (var grid in new[] { FilesGrid, DuplicatesGrid })
            if (grid.ItemsSource is List<FileRow> list && list.RemoveAll(r => ids.Contains(r.Id)) > 0)
                grid.Items.Refresh();
        RemoveFromDuplicateGroups(ids);
        ShowFilesOnMap(fit: false);
        if (FixGrid.ItemsSource is System.Collections.IList fixes)
        {
            foreach (var item in fixes.Cast<object>().Where(i => RowOf(i) is { } row && ids.Contains(row.Id)).ToList())
                fixes.Remove(item);
            FixGrid.Items.Refresh();
        }
    }
}
