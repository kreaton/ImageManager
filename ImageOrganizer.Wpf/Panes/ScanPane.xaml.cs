using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageOrganizer.Core;
using Microsoft.Win32;

namespace ImageOrganizer.Wpf.Panes;

/// <summary>
/// The Scan pane: the folder to scan and the database it goes in, how to read the files, and the folders scanned before.
/// Choosing a folder also opens its database.
/// </summary>
public partial class ScanPane : UserControl
{
    /// <summary>Null until <see cref="Attach"/>: the controls raise events while they are being made.</summary>
    private IWorkspace? _workspace;

    /// <summary>The scanned folders in the open database.</summary>
    private IReadOnlyList<RootInfo> _roots = [];

    /// <summary>The folder the database was last looked up for.</summary>
    private string _chosenFolder = "";

    public ScanPane() => InitializeComponent();

    private IWorkspace Workspace => _workspace ?? throw new InvalidOperationException("The pane isn't attached to a window.");

    private Settings Settings => Workspace.Settings;

    /// <summary>Connects the pane to its window, and fills it from the settings.</summary>
    public void Attach(IWorkspace workspace)
    {
        _workspace = workspace;
        DatabaseBox.Text = Settings.DatabasePath ?? DefaultDatabase();
        ListRecentFolders();
        if (Settings.RecentFolders.Count > 0)
            FolderBox.Text = Settings.RecentFolders[0];
        // Start with the database of the last time; without one, look for the folder's.
        if (DatabasePath.Length > 0)
            _chosenFolder = FolderText;
        else
            ChooseFolder(load: false);
        ParallelBox.SelectedItem = ParallelBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == Settings.Parallelism.ToString(CultureInfo.InvariantCulture)) ?? ParallelBox.Items[0];
        HiddenBox.IsChecked = Settings.IncludeHidden;
        TagsBox.IsChecked = Settings.StoreAllTags;
        VerifyBox.IsChecked = Settings.VerifyJpegs;
        QualityBox.IsChecked = Settings.CheckQuality;
        CloudBox.IsChecked = Settings.ReadCloudFiles;
        LocateBox.IsChecked = Settings.LocateWhileScanning;
        workspace.Places.Changed += ShowPlacesHint;
        ShowPlacesHint();
    }

    /// <summary>Fills the folder box's list; the folder in the box stays.</summary>
    private void ListRecentFolders()
    {
        var text = FolderBox.Text;
        FolderBox.Items.Clear();
        foreach (var folder in Settings.RecentFolders)
            FolderBox.Items.Add(folder);
        FolderBox.Text = text;
    }

    /// <summary>The database in Documents, where it was by default before it went into the scanned folder; empty when there is none.</summary>
    private static string DefaultDatabase()
    {
        var path = DatabaseLocation.For(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        return File.Exists(path) ? path : "";
    }

    private string FolderText => FolderBox.Text.Trim().Trim('"');

    private string DatabasePath => DatabaseBox.Text.Trim().Trim('"');

    /// <summary>Online-only files may be opened, which downloads them.</summary>
    public bool ReadCloudFiles => CloudBox.IsChecked == true;

    /// <summary>How many files to read at once; 0 is Auto.</summary>
    public int Parallelism => int.Parse((string)((ComboBoxItem)ParallelBox.SelectedItem).Tag, CultureInfo.InvariantCulture);

    private void OnFolderChanged(object sender, TextChangedEventArgs e)
    {
        var folder = FolderText;
        if (folder.Length > 0 && Directory.Exists(folder))
        {
            var drive = DriveProbe.Describe(folder);
            DriveText.Text = $"{drive.Description} → auto = {drive.RecommendedParallelism}";
        }
        else
            DriveText.Text = "";
    }

    private void OnBrowseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Folder to scan" };
        if (Directory.Exists(FolderText))
            dialog.InitialDirectory = FolderText;
        if (dialog.ShowDialog(Workspace.Window) == true)
            ChooseFolder(dialog.FolderName);
    }

    // Not while typing: "D:\" on the way to "D:\Photos" isn't chosen.
    private void OnFolderLostFocus(object sender, RoutedEventArgs e) => ChooseFolder();

    private void OnFolderDropDownClosed(object? sender, EventArgs e) => ChooseFolder();

    private void OnFolderKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            ChooseFolder();
    }

    private void OnPaneDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return; // text into a box
        e.Effects = DroppedFolder(e) is null ? DragDropEffects.None
            : e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnPaneDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;
        e.Handled = true;
        if (DroppedFolder(e) is { } folder)
            ChooseFolder(folder);
    }

    /// <summary>The first thing dropped: a folder, or the folder a file is in.</summary>
    private static string? DroppedFolder(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths ? null
        : Directory.Exists(paths[0]) ? paths[0]
        : Path.GetDirectoryName(paths[0]);

    private void ChooseFolder(string folder)
    {
        FolderBox.Text = folder;
        ChooseFolder();
    }

    /// <summary>Points the database at the one of the folder in the box, when that is another folder than before.</summary>
    private void ChooseFolder(bool load = true)
    {
        var text = FolderText;
        if (string.Equals(text, _chosenFolder, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(text))
            return;
        _chosenFolder = text;
        var path = DatabaseOf(Scanner.NormalizeRoot(text));
        if (Workspace.HasDatabase && DatabaseLocation.IsSame(path, Workspace.Database) && DatabaseLocation.IsSame(path, DatabasePath))
            return;
        DatabaseBox.Text = path;
        if (load)
            OpenDatabase();
    }

    /// <summary>
    /// The database chosen for the folder at its last scan, the one in the folder, or the open one when it has the
    /// folder. Otherwise a new one in the folder.
    /// </summary>
    private string DatabaseOf(string folder)
    {
        if (Settings.DatabaseOf(folder) is { } remembered && File.Exists(remembered))
            return remembered;
        var path = DatabaseLocation.For(folder);
        if (!File.Exists(path) && Workspace.HasDatabase && _roots.Any(r => DatabaseLocation.IsSame(r.Path, folder)))
            return Workspace.Database;
        return path;
    }

    private void OnDatabaseInFolder(object sender, RoutedEventArgs e)
    {
        if (!Directory.Exists(FolderText))
        {
            Workspace.Status("Choose a folder that exists first.");
            return;
        }
        DatabaseBox.Text = DatabaseLocation.For(Scanner.NormalizeRoot(FolderText));
        OpenDatabase();
    }

    /// <summary>Beside the Scan button: whether the scan can add places.</summary>
    private void ShowPlacesHint() => PlacesHint.Text =
        Workspace.Places.Index is { } index ? $"Places from {index.Places.Count:N0} GeoNames places."
        : LocateBox.IsChecked == true ? "Places: no GeoNames index loaded (Places tab), so positions are stored without places."
        : "";

    private void OnLocateChanged(object sender, RoutedEventArgs e) => ShowPlacesHint();

    // ---------------------------------------------------------------- the database

    /// <summary>Opens the database in the box.</summary>
    public void OpenDatabase(bool create = false)
    {
        // A folder typed as the database means the one in it.
        if (Directory.Exists(DatabasePath))
            DatabaseBox.Text = DatabaseLocation.For(DatabasePath);
        Workspace.OpenDatabase(DatabasePath, create);
    }

    public void FocusDatabase()
    {
        DatabaseBox.Focus();
        DatabaseBox.SelectAll();
    }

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
        if (dialog.ShowDialog(Workspace.Window) != true)
            return;
        DatabaseBox.Text = dialog.FileName;
        OpenDatabase();
    }

    private void OnDatabaseChanged(object sender, RoutedEventArgs e)
    {
        if (!DatabaseLocation.IsSame(Workspace.Database, DatabasePath))
            OpenDatabase();
    }

    private void OnDatabaseKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            OpenDatabase();
    }

    private void OnDatabaseTextChanged(object sender, TextChangedEventArgs e) => ShowDatabaseState();

    /// <summary>Under the database's box: whether it is there yet, and open.</summary>
    private void ShowDatabaseState()
    {
        if (_workspace is null)
            return;
        var path = DatabasePath;
        DatabaseHint.Text = path.Length == 0 ? "Choose a folder: its database goes in the folder itself, unless you choose another place."
            : Workspace.HasDatabase && DatabaseLocation.IsSame(path, Workspace.Database)
                ? $"Open: {_roots.Sum(r => r.Files):N0} files in {_roots.Count:N0} scanned folder{(_roots.Count == 1 ? "" : "s")}."
            : File.Exists(path) ? "Press Enter to open this database."
            : Settings.DatabasePath is { } last && DatabaseLocation.IsSame(path, last)
                ? "Not found. If its folder was moved or renamed, choose the folder at its new place: the database follows without a scan."
            : "New: made when you click Scan.";
    }

    // ---------------------------------------------------------------- scanning

    /// <summary>Puts the choices on the pane into the settings.</summary>
    public void KeepSettings()
    {
        Settings.Parallelism = Parallelism;
        Settings.IncludeHidden = HiddenBox.IsChecked == true;
        Settings.StoreAllTags = TagsBox.IsChecked == true;
        Settings.VerifyJpegs = VerifyBox.IsChecked == true;
        Settings.CheckQuality = QualityBox.IsChecked == true;
        Settings.ReadCloudFiles = ReadCloudFiles;
        Settings.LocateWhileScanning = LocateBox.IsChecked == true;
    }

    private void OnScan(object sender, RoutedEventArgs e)
    {
        ChooseFolder();
        _ = Scan(FolderText);
    }

    private async Task Scan(string folder, bool? fullRescan = null)
    {
        if (!Directory.Exists(folder))
        {
            MessageBox.Show(Workspace.Window, "Choose a folder that exists.", Workspace.Window.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (ReadCloudFiles && !Workspace.Confirm(
                "\"Read cloud files\" is on: OneDrive, iCloud and similar placeholders in the folder will be DOWNLOADED to read their metadata.\n\nContinue?",
                MessageBoxImage.Warning))
            return;
        if (!Workspace.HasDatabase || !DatabaseLocation.IsSame(Workspace.Database, DatabasePath))
            OpenDatabase(create: true);
        if (!Workspace.HasDatabase)
        {
            MessageBox.Show(Workspace.Window, (DatabasePath.Length == 0 ? "Choose where the database goes." : $"The database {DatabasePath} can't be opened or made.") +
                                  "\n\nIf the folder can't be written to, choose another place for its database.",
                Workspace.Window.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var root = Scanner.NormalizeRoot(folder);
        Settings.SetDatabaseOf(root, DatabaseLocation.IsSame(Workspace.Database, DatabaseLocation.For(root)) ? null : Workspace.Database);

        Settings.AddRecentFolder(folder);
        ListRecentFolders();
        KeepSettings();
        Settings.Save();

        var options = new ScanOptions(folder, Workspace.Database)
        {
            Parallelism = Parallelism,
            IncludeHidden = HiddenBox.IsChecked == true,
            StoreAllTags = TagsBox.IsChecked == true,
            VerifyJpegs = VerifyBox.IsChecked == true,
            CheckQuality = QualityBox.IsChecked == true,
            ReadCloudFiles = ReadCloudFiles,
            FullRescan = fullRescan ?? FullBox.IsChecked == true,
        };
        var locate = LocateBox.IsChecked == true;
        ScanResult? result = null;
        var progress = new Progress<ScanProgress>(ShowScanProgress);
        var ok = await Workspace.RunBusy("Starting the scan...", async token =>
        {
            if (locate)
            {
                if (Workspace.Places.Index is null)
                    await Workspace.Places.LoadAsync().WaitAsync(token);
                options = options with { Locator = Workspace.Places.Locator };
            }
            result = await Task.Run(() => Scanner.RunAsync(options, progress, token));
        });
        if (ok && result is { } r)
        {
            var summary =
                $"{(r.Cancelled ? "Cancelled" : "Scanned")} {folder} in {r.Elapsed:hh\\:mm\\:ss} with {r.Parallelism} parallel reads ({r.DriveDescription}): " +
                $"{r.Seen:N0} files, {Format.Bytes(r.BytesTotal)} · {r.Added:N0} added, {r.Updated:N0} updated, {r.Unchanged:N0} unchanged, {r.Removed:N0} removed" +
                (options.Locator is not null ? $", {r.Located:N0} places added" : "") +
                (r.Errors - r.UnreadFolders is > 0 and var errors ? $" · {errors:N0} errors (Statistics → Problems)" : "") +
                (r.UnreadFolders > 0 ? $" · {r.UnreadFolders:N0} folders couldn't be read: what the database has of them is kept" : "");
            Workspace.Status(summary);
            Workspace.Log([], summary);
        }
        Workspace.DatabaseChanged();
    }

    private void ShowScanProgress(ScanProgress p)
    {
        if (p.Phase == ScanPhase.Scanning)
        {
            var rate = p.Elapsed.TotalSeconds > 0.5 ? $" · {(p.Processed - p.Unchanged) / p.Elapsed.TotalSeconds:N0} files/s read" : "";
            Workspace.ShowProgress(p.Found == 0 ? null : 100.0 * p.Processed / p.Found,
                $"Found {p.Found:N0} files ({Format.Bytes(p.BytesFound)}) · processed {p.Processed:N0}" +
                (p.Unchanged > 0 ? $" ({p.Unchanged:N0} unchanged)" : "") +
                (p.Located > 0 ? $" · {p.Located:N0} places" : "") +
                (p.Errors > 0 ? $" · {p.Errors:N0} errors" : "") + rate + $" · {p.Elapsed:hh\\:mm\\:ss}", p.Current);
        }
        else
            Workspace.ShowProgress(null, "Finishing...", null);
    }

    // ---------------------------------------------------------------- the folders in the database

    /// <summary>Lists the scanned folders in the open database.</summary>
    public void ShowRoots(IReadOnlyList<RootInfo> roots)
    {
        _roots = roots;
        RootsGrid.ItemsSource = roots;
        ShowDatabaseState();
        _ = ShowMissing(roots);
    }

    /// <summary>Says so when scanned folders aren't there any more. Looks in the background: a network drive that is off takes long.</summary>
    private async Task ShowMissing(IReadOnlyList<RootInfo> roots)
    {
        MissingHint.Text = "";
        var missing = await Task.Run(() => roots.Where(r => !Directory.Exists(r.Path)).ToList());
        if (missing.Count > 0 && roots == _roots)
            MissingHint.Text = (missing.Count == 1 ? $"{missing[0].Path} isn't there." : $"{missing.Count:N0} folders aren't there.") +
                               " Moved or renamed? Folder moved... updates the database without a scan.";
    }

    /// <summary>The folder box and its list, after scanned folders got another place. The settings have the new ones already.</summary>
    public void FollowMoves(IReadOnlyList<FolderMove> moves)
    {
        ListRecentFolders();
        if (moves.FirstOrDefault(m => DatabaseLocation.IsSame(m.From, FolderText)) is { } move)
            FolderBox.Text = _chosenFolder = move.To;
    }

    private async void OnRootMoved(object sender, RoutedEventArgs e)
    {
        if ((RootsGrid.SelectedItem ?? (_roots.Count == 1 ? _roots[0] : null)) is not RootInfo root)
        {
            Workspace.Status("Select the folder that was moved first.");
            return;
        }
        var dialog = new OpenFolderDialog { Title = $"Where is {root.Path} now?" };
        for (var near = root.Path; near is not null; near = Path.GetDirectoryName(near))
            if (Directory.Exists(near))
            {
                dialog.InitialDirectory = near;
                break;
            }
        if (dialog.ShowDialog(Workspace.Window) == true)
            await MoveRoot(root, dialog.FolderName);
    }

    private async Task MoveRoot(RootInfo root, string folder)
    {
        var database = Workspace.Database;
        IReadOnlyList<FolderMove> moves = [];
        if (!await Workspace.RunBusy("Updating the paths in the database...",
                async token => moves = await Task.Run(() => DatabaseLocation.MoveFolder(database, root.Id, folder, token))))
        {
            Workspace.DatabaseChanged();
            return;
        }
        var files = _roots.Where(r => moves.Any(m => DatabaseLocation.IsSame(m.From, r.Path))).Sum(r => r.Files);
        Workspace.FoldersMoved(moves);
        Workspace.Status($"{files:N0} files are now at {string.Join(", ", moves.Select(m => m.To))}. No file was read.");
    }

    private void OnRescanRoot(object sender, RoutedEventArgs e)
    {
        if (RootsGrid.SelectedItem is RootInfo root)
            _ = Scan(root.Path);
    }

    private void OnRootDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RootsGrid.SelectedItem is not RootInfo root)
            return;
        _chosenFolder = root.Path; // it is in the open database: stay with that one
        FolderBox.Text = root.Path;
    }

    private async void OnRemoveRoot(object sender, RoutedEventArgs e)
    {
        if (RootsGrid.SelectedItem is not RootInfo root)
            return;
        if (!Workspace.Confirm($"Remove {root.Path} and its {root.Files:N0} files from the database?\n\nThe files themselves are not touched."))
            return;
        var database = Workspace.Database;
        long removed = 0;
        if (await Workspace.RunBusy("Removing...", async token => removed = await Task.Run(() => Scanner.RemoveRoot(database, root.Path, token))))
            Workspace.Status($"Removed {root.Path} ({removed:N0} files) from the database.");
        Workspace.DatabaseChanged();
    }
}
