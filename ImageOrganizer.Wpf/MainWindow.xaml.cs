using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageOrganizer.Core;
using ImageOrganizer.Core.Geo;
using ImageOrganizer.Wpf.Ui;
using Microsoft.Win32;

namespace ImageOrganizer.Wpf;

/// <summary>
/// The window: a tab per job with the name of the database beside the tab headers, and one progress line at the bottom that every long
/// operation reports to. Each pane is a control in Panes that sees the window as an <see cref="IWorkspace"/>; the window
/// has what they share: the open database, the running operation, and what is done with files from any list.
/// </summary>
public partial class MainWindow : Window
{
    private const string AppTitle = "Image Organizer";

    private readonly Settings _settings = Settings.Load();
    private readonly PlaceIndex _places = new();
    private CancellationTokenSource? _busy;
    private bool _closeWhenDone;
    private string _loadedDatabase = "";
    /// <summary>The database the lists were filled from.</summary>
    private string _listedDatabase = "";
    /// <summary>The scanned folders in the open database.</summary>
    private IReadOnlyList<RootInfo> _roots = [];

    public MainWindow()
    {
        InitializeComponent();
        BuildTabStrip();

        ScanPane.Attach(this);
        LogPane.Attach(this);
        DuplicatesPane.Attach(this);
        FixPane.Attach(this);
        Export.Attach(this);
        PlacesPane.Attach(this);
        StatisticsPane.Attach(this);
        SqlPane.Attach(this);
        FilesPane.Attach(this);

        Loaded += async (_, _) =>
        {
            ScanPane.OpenDatabase();
            // Nothing scanned yet: start where the scanning is.
            if (_roots.Count == 0)
                Tabs.SelectedItem = ScanTab;
            if (_settings.LoadGeoIndexAtStart)
                await _places.LoadAsync();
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

    private void OnDatabaseButton(object sender, RoutedEventArgs e)
    {
        Tabs.SelectedItem = ScanTab;
        // The tab's content is only there after a layout.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, ScanPane.FocusDatabase);
    }

    /// <summary>The database's name on the title bar.</summary>
    private void ShowDatabaseName()
    {
        // Most are called ImageOrganizer.db, so the folder is what tells them apart.
        DatabaseName.Text = !HasDatabase ? "No database"
            : Path.Combine(Path.GetFileName(Path.GetDirectoryName(_loadedDatabase)) ?? "", Path.GetFileName(_loadedDatabase));
        DatabaseButton.ToolTip = (HasDatabase ? _loadedDatabase + "\n" : "") + "Click to change the database on the Scan tab";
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

    private bool HasDatabase => _loadedDatabase.Length > 0 && File.Exists(_loadedDatabase);

    /// <summary>
    /// Opens a database, instead of the one that was open, and refreshes every view of it. One that isn't there yet is only
    /// made when <paramref name="create"/> is set, by a scan, so choosing a folder leaves nothing behind in it.
    /// </summary>
    private void OpenDatabase(string path, bool create)
    {
        DatabaseLocation.TidyUp(_loadedDatabase);
        _loadedDatabase = "";
        if (path.Length > 0 && (create || File.Exists(path)))
        {
            try
            {
                var moved = DatabaseLocation.FollowMove(path);
                _loadedDatabase = Path.GetFullPath(path);
                _settings.DatabasePath = _loadedDatabase;
                RememberMoves(moved, "Folders moved together with their database");
                _settings.Save();
                Status($"Database {path}" + (moved.Count > 0 ? $" · moved since the last time, now at {string.Join(", ", moved.Select(m => m.To))}" : ""));
                if (moved.Count > 0)
                    _listedDatabase = ""; // the lists have the old paths
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or IOException
                                           or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Status("The database can't be opened: " + ex.Message);
            }
        }
        else
            Status("");
        if (!DatabaseLocation.IsSame(_listedDatabase, _loadedDatabase))
            ClearLists();
        _listedDatabase = _loadedDatabase;
        DatabaseChanged();
    }

    private void FoldersMoved(IReadOnlyList<FolderMove> moves)
    {
        RememberMoves(moves, "Folders at another place");
        _settings.Save();
        ClearLists();
        DatabaseChanged();
    }

    private void RememberMoves(IReadOnlyList<FolderMove> moves, string heading)
    {
        if (moves.Count == 0)
            return;
        foreach (var move in moves)
            _settings.FollowMove(move, _loadedDatabase);
        LogPane.Add(moves.Select(m => $"{m.From} → {m.To}"), heading);
        ScanPane.FollowMoves(moves);
    }

    /// <summary>Empties the lists filled from another database: their rows' ids mean other files in this one.</summary>
    private void ClearLists()
    {
        FilesPane.Clear();
        DuplicatesPane.Clear();
        FixPane.Clear();
        Export.Clear();
        StatisticsPane.Clear();
        SqlPane.Clear();
    }

    /// <summary>Call after anything changed the database: views reload when next shown.</summary>
    private void DatabaseChanged()
    {
        Export.ForgetPlan();
        LoadRoots();
        ShowDatabaseName();
        FilesPane.LoadValues();
        StatisticsPane.Reset();
        PlacesPane.ShowState();
    }

    /// <summary>Reads which folders are in the database, for the panes that list them.</summary>
    private void LoadRoots()
    {
        _roots = [];
        if (HasDatabase)
        {
            try
            {
                using var statistics = new Statistics(_loadedDatabase);
                _roots = statistics.Roots().ToList();
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
            {
                Status("Can't read the database: " + ex.Message);
            }
        }
        ScanPane.ShowRoots(_roots);
        FilesPane.ShowRoots(_roots);
        StatisticsPane.ShowRoots(_roots);
    }

    private void OnAbout(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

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
            // Later: when closing is what cancelled it, the window is still busy refusing to close.
            if (_closeWhenDone)
                _ = Dispatcher.BeginInvoke(Close);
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
        // First the text: an operation that only waits ends, and says so, within Cancel.
        CancelButton.IsEnabled = false;
        Status("Cancelling: what is done so far is kept...");
        _busy?.Cancel();
    }

    /// <summary>A progress reporter for operations that count files.</summary>
    private Progress<OperationProgress> FileProgress(string verb) => new(p =>
        ShowProgress(p.Total == 0 ? null : 100.0 * p.Done / p.Total, $"{verb} {p.Done:N0} of {p.Total:N0}...", p.Current));

    private void ShowProgress(double? percent, string text, string? current)
    {
        Progress.IsIndeterminate = percent is null;
        Progress.Value = percent ?? 0;
        StatusText.Text = text;
        CurrentText.Text = current ?? "";
    }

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
        ScanPane.KeepSettings();
        PlacesPane.KeepSettings();
        Export.KeepSettings();
        FilesPane.PrepareToClose();
        DuplicatesPane.PrepareToClose();
        _settings.Save();
        DatabaseLocation.TidyUp(_loadedDatabase);
    }

    private void LogResult(string heading, OperationResult result, string verb)
    {
        LogPane.Add(result.Log.Concat(result.Failed.Select(f => $"failed    {f.Path}: {f.Error}")), $"{heading}: {result.Summary(verb)}");
        Status($"{heading}: {result.Summary(verb)}" + (result.Failed.Count > 0 ? " (see the Log tab)" : ""));
    }

    // ---------------------------------------------------------------- file lists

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
        SaveText(dialog.FileName, sb.ToString());
    }

    /// <summary>Saves a text as UTF-8, with a mark that tells Excel so. It may fail: a CSV open in Excel can't be replaced.</summary>
    private void SaveText(string path, string text)
    {
        try
        {
            File.WriteAllText(path, text, Encoding.UTF8);
            Status($"Saved {path}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status($"Couldn't save {path}");
            MessageBox.Show(this, ex.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
        }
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

    /// <summary>Asks where (or what names), shows the plan, and carries it out.</summary>
    private async Task TransferRows(IReadOnlyList<FileRow> rows, PlanMode mode)
    {
        if (rows.Count == 0 || !HasDatabase)
            return;
        var window = new PlanWindow(mode, rows, _settings) { Owner = this };
        if (window.ShowDialog() != true || window.Plan is not { } chosen)
            return;
        _settings.Save();
        var plan = chosen.Files;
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
            DatabaseChanged();
        }
        // Also after an error: some may be moved by then.
        if (mode != PlanMode.Copy)
            FilesMoved(plan.Select(p => p.File).ToList());
    }

    /// <summary>Gives every list the new paths of files that were moved or renamed: each has its own copy of a file's row.</summary>
    private void FilesMoved(IReadOnlyCollection<FileRow> moved)
    {
        FilesPane.FollowMoves(moved);
        DuplicatesPane.FollowMoves(moved);
        FixPane.FollowMoves(moved);
    }

    /// <summary>Takes rows that are no longer there out of the lists that show them.</summary>
    private void RemoveFromLists(IReadOnlyList<FileRow> gone)
    {
        var ids = gone.Select(r => r.Id).ToHashSet();
        FilesPane.RemoveFiles(ids);
        DuplicatesPane.RemoveFiles(ids);
        FixPane.RemoveFiles(ids);
    }
}
