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
using MetaFileIndexer.Core;
using Microsoft.Win32;

namespace MetaFileIndexer.Wpf;

/// <summary>
/// The window: a tab per job with the database bar beside the tab headers, and one progress line at the bottom that every long
/// operation reports to. Each tab's code is in its own MainWindow.*.cs file.
/// </summary>
public partial class MainWindow : Window
{
    private const string AppTitle = "Meta File Indexer";

    private readonly Settings _settings = Settings.Load();
    private CancellationTokenSource? _busy;
    private bool _closeWhenDone;
    private string _loadedDatabase = "";

    public MainWindow()
    {
        InitializeComponent();
        DatabaseBox.Text = _settings.DatabasePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MetaFileIndexer.db");

        InitScan();
        InitFiles();
        InitDuplicates();
        InitFix();
        InitPlaces();
        InitSql();
        InitFilesPanel();

        Loaded += async (_, _) =>
        {
            PlaceDatabaseBar();
            LoadDatabase();
            if (_settings.LoadGeoIndexAtStart)
                await LoadGeoIndexAsync(force: false, quiet: true);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F1)
                OnAbout(this, e);
        };
    }

    /// <summary>Puts the database bar on the line of the tab headers, just right of them, and keeps it there.</summary>
    private void PlaceDatabaseBar()
    {
        if (FindChild<System.Windows.Controls.Primitives.TabPanel>(Tabs) is not { } headers)
            return;
        void Place()
        {
            // The panel may stretch across the window, so go by where the last header ends.
            var end = Tabs.Items.OfType<TabItem>().Where(t => t.IsVisible)
                .Select(t => t.TranslatePoint(new Point(t.ActualWidth, 0), (UIElement)DatabaseBar.Parent).X)
                .DefaultIfEmpty(0).Max();
            DatabaseBar.Margin = new Thickness(end + 24, 0, 0, 0);
            DatabaseBar.Height = Math.Max(headers.ActualHeight, 32);
        }
        headers.SizeChanged += (_, _) => Place();
        Place();
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if ((child as T ?? FindChild<T>(child)) is { } found)
                return found;
        }
        return null;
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
        LoadDatabase();
    }

    private void OnDatabaseChanged(object sender, RoutedEventArgs e)
    {
        if (!string.Equals(_loadedDatabase, DatabasePath, StringComparison.OrdinalIgnoreCase))
            LoadDatabase();
    }

    private void OnDatabaseKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            LoadDatabase();
    }

    private void OnShowDatabase(object sender, RoutedEventArgs e) => ShowInExplorer(DatabasePath);

    /// <summary>Opens (creating if needed) the database in the box and refreshes every view of it.</summary>
    private void LoadDatabase()
    {
        CloseStatistics();
        _loadedDatabase = "";
        var path = DatabasePath;
        if (path.Length == 0)
            return;
        try
        {
            using (Schema.Open(path)) { }
            _loadedDatabase = Path.GetFullPath(path);
            _settings.DatabasePath = path;
            _settings.Save();
            Status($"Database {path}");
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Status("The database can't be opened: " + ex.Message);
        }
        DatabaseChanged();
    }

    /// <summary>Call after anything changed the database: views reload when next shown.</summary>
    private void DatabaseChanged()
    {
        LoadRoots();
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
            MessageBox.Show(this, "Choose a database first.", AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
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
        DatabaseBox.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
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
        SaveFilesPanel();
        _closingPanelWindow = true; // the panel's window closes with this one, and opens again next time
        _settings.Save();
        CloseStatistics();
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
            FileName = $"MetaFileIndexer log {DateTime.Now:yyyy-MM-dd HHmm}.txt",
        };
        if (dialog.ShowDialog(this) == true)
            File.WriteAllText(dialog.FileName, LogBox.Text, Encoding.UTF8);
    }

    private void OnClearLog(object sender, RoutedEventArgs e) => LogBox.Clear();

    // ---------------------------------------------------------------- file lists

    /// <summary>The columns every list of files shows, after any of its own.</summary>
    private static void AddFileColumns(DataGrid grid, bool withFolder = true)
    {
        var bytes = (IValueConverter)Application.Current.Resources["Bytes"];
        var right = (Style)Application.Current.Resources["RightCell"];
        void Text(string header, string path, double width = double.NaN, IValueConverter? converter = null, string? sort = null, Style? style = null)
        {
            var column = new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path) { Converter = converter },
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
        Text("From", nameof(FileRow.BestDateSource), 120);
        Text("Kind", nameof(FileRow.Kind), 70);
        Text("Contents", nameof(FileRow.ContentType), 75);
        Text("Camera", nameof(FileRow.Camera), 140);
        Text("Pixels", nameof(FileRow.Dimensions), 95, sort: nameof(FileRow.Width));
        Text("Place", nameof(FileRow.Location), 220);
        Text("Problem", nameof(FileRow.Problem), 140);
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
        _ => null,
    };

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid grid && RowOf(grid.SelectedItem) is { } row)
            OpenFile(row.Path);
    }

    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not DataGrid grid)
            return;
        if (e.Key == Key.Delete)
        {
            e.Handled = true;
            var rows = grid.SelectedItems.OfType<FileRow>().ToList();
            if (rows.Count > 0)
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
            "width", "height", "latitude", "longitude", "place", "region", "country", "problem", "sha256", "group"));
        foreach (var r in rows)
            sb.AppendLine(string.Join(separator, new object?[]
            {
                r.Path, r.Name, r.Size, r.BestDate, r.BestDateSource, r.Kind, r.ContentType, r.Camera, r.Width, r.Height,
                r.Latitude, r.Longitude, r.Place, r.Region, r.Country, r.Problem, r.Sha256, r.Group == 0 ? null : r.Group,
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
        ShowFilesOnMap(fit: false);
        if (FixGrid.ItemsSource is System.Collections.IList fixes)
        {
            foreach (var item in fixes.Cast<object>().Where(i => RowOf(i) is { } row && ids.Contains(row.Id)).ToList())
                fixes.Remove(item);
            FixGrid.Items.Refresh();
        }
    }
}
