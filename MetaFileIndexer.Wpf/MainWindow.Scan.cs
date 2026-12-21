using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MetaFileIndexer.Core;
using Microsoft.Win32;

namespace MetaFileIndexer.Wpf;

public partial class MainWindow
{
    private void InitScan()
    {
        foreach (var folder in _settings.RecentFolders)
            FolderBox.Items.Add(folder);
        if (_settings.RecentFolders.Count > 0)
            FolderBox.Text = _settings.RecentFolders[0];
        ParallelBox.SelectedItem = ParallelBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Tag == _settings.Parallelism.ToString(CultureInfo.InvariantCulture)) ?? ParallelBox.Items[0];
        HiddenBox.IsChecked = _settings.IncludeHidden;
        TagsBox.IsChecked = _settings.StoreAllTags;
        VerifyBox.IsChecked = _settings.VerifyJpegs;
        QualityBox.IsChecked = _settings.CheckQuality;
        CloudBox.IsChecked = _settings.ReadCloudFiles;
        LocateBox.IsChecked = _settings.LocateWhileScanning;
    }

    private string FolderText => FolderBox.Text.Trim().Trim('"');

    private int Parallelism => int.Parse((string)((ComboBoxItem)ParallelBox.SelectedItem).Tag, CultureInfo.InvariantCulture);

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
        if (dialog.ShowDialog(this) == true)
            FolderBox.Text = dialog.FolderName;
    }

    private void SaveScanSettings()
    {
        _settings.Parallelism = Parallelism;
        _settings.IncludeHidden = HiddenBox.IsChecked == true;
        _settings.StoreAllTags = TagsBox.IsChecked == true;
        _settings.VerifyJpegs = VerifyBox.IsChecked == true;
        _settings.CheckQuality = QualityBox.IsChecked == true;
        _settings.ReadCloudFiles = CloudBox.IsChecked == true;
        _settings.LocateWhileScanning = LocateBox.IsChecked == true;
        _settings.PopulatedPlacesOnly = GeoPopulatedBox.IsChecked == true;
        _settings.LoadGeoIndexAtStart = GeoAutoLoadBox.IsChecked == true;
    }

    private void OnScan(object sender, RoutedEventArgs e) => _ = Scan(FolderText);

    private async Task Scan(string folder, bool? fullRescan = null)
    {
        if (!Directory.Exists(folder))
        {
            MessageBox.Show(this, "Choose a folder that exists.", AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (CloudBox.IsChecked == true && !Confirm(
                "\"Read cloud files\" is on: OneDrive, iCloud and similar placeholders in the folder will be DOWNLOADED to read their metadata.\n\nContinue?",
                MessageBoxImage.Warning))
            return;
        if (LocateBox.IsChecked == true && _geoIndex is null && _geoData.HasPlaces)
            await LoadGeoIndexAsync(force: false, quiet: true);

        _settings.AddRecentFolder(folder);
        var text = FolderBox.Text;
        FolderBox.Items.Clear();
        foreach (var recent in _settings.RecentFolders)
            FolderBox.Items.Add(recent);
        FolderBox.Text = text;
        SaveScanSettings();
        _settings.Save();

        var options = new ScanOptions(folder, _loadedDatabase)
        {
            Parallelism = Parallelism,
            IncludeHidden = HiddenBox.IsChecked == true,
            StoreAllTags = TagsBox.IsChecked == true,
            VerifyJpegs = VerifyBox.IsChecked == true,
            CheckQuality = QualityBox.IsChecked == true,
            ReadCloudFiles = CloudBox.IsChecked == true,
            FullRescan = fullRescan ?? FullBox.IsChecked == true,
            Locator = LocateBox.IsChecked == true ? Locator : null,
        };

        CloseStatistics();
        ScanResult? result = null;
        var progress = new Progress<ScanProgress>(ShowScanProgress);
        var ok = await RunBusy("Starting the scan...", async token => result = await Task.Run(() => Scanner.RunAsync(options, progress, token)));
        if (ok && result is { } r)
        {
            var summary =
                $"{(r.Cancelled ? "Cancelled" : "Scanned")} {folder} in {r.Elapsed:hh\\:mm\\:ss} with {r.Parallelism} parallel reads ({r.DriveDescription}): " +
                $"{r.Seen:N0} files, {Format.Bytes(r.BytesTotal)} · {r.Added:N0} added, {r.Updated:N0} updated, {r.Unchanged:N0} unchanged, {r.Removed:N0} removed" +
                (options.Locator is not null ? $", {r.Located:N0} places added" : "") +
                (r.Errors > 0 ? $" · {r.Errors:N0} errors (Statistics → Problems)" : "");
            Status(summary);
            Log([], summary);
        }
        DatabaseChanged();
    }

    private void ShowScanProgress(ScanProgress p)
    {
        if (p.Phase == ScanPhase.Scanning)
        {
            var rate = p.Elapsed.TotalSeconds > 0.5 ? $" · {(p.Processed - p.Unchanged) / p.Elapsed.TotalSeconds:N0} files/s read" : "";
            Progress.IsIndeterminate = p.Found == 0;
            Progress.Value = p.Found == 0 ? 0 : 100.0 * p.Processed / p.Found;
            StatusText.Text = $"Found {p.Found:N0} files ({Format.Bytes(p.BytesFound)}) · processed {p.Processed:N0}" +
                              (p.Unchanged > 0 ? $" ({p.Unchanged:N0} unchanged)" : "") +
                              (p.Located > 0 ? $" · {p.Located:N0} places" : "") +
                              (p.Errors > 0 ? $" · {p.Errors:N0} errors" : "") + rate + $" · {p.Elapsed:hh\\:mm\\:ss}";
            CurrentText.Text = p.Current ?? "";
        }
        else
        {
            Progress.IsIndeterminate = true;
            StatusText.Text = "Finishing...";
            CurrentText.Text = "";
        }
    }

    // ---------------------------------------------------------------- the folders in the database

    private void LoadRoots()
    {
        var roots = new List<RootInfo>();
        if (HasDatabase)
        {
            try
            {
                using var statistics = new Statistics(_loadedDatabase);
                roots = statistics.Roots().ToList();
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
            {
                Status("Can't read the database: " + ex.Message);
            }
        }
        RootsGrid.ItemsSource = roots;

        var selected = (FilterRoot.SelectedItem as RootInfo)?.Id;
        FilterRoot.Items.Clear();
        FilterRoot.Items.Add(new RootInfo(0, "All folders", null, 0, 0));
        foreach (var root in roots)
            FilterRoot.Items.Add(root);
        FilterRoot.SelectedItem = FilterRoot.Items.Cast<RootInfo>().FirstOrDefault(r => r.Id == selected) ?? FilterRoot.Items[0];

        var statsSelected = (StatsRootBox.SelectedItem as RootInfo)?.Id;
        StatsRootBox.SelectionChanged -= OnStatsRootChanged;
        StatsRootBox.Items.Clear();
        StatsRootBox.Items.Add(new RootInfo(0, $"All folders ({roots.Count})", null, 0, 0));
        foreach (var root in roots)
            StatsRootBox.Items.Add(root);
        StatsRootBox.SelectedItem = StatsRootBox.Items.Cast<RootInfo>().FirstOrDefault(r => r.Id == statsSelected) ?? StatsRootBox.Items[0];
        StatsRootBox.SelectionChanged += OnStatsRootChanged;
    }

    private void OnRescanRoot(object sender, RoutedEventArgs e)
    {
        if (RootsGrid.SelectedItem is RootInfo root)
            _ = Scan(root.Path);
    }

    private void OnRootDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RootsGrid.SelectedItem is RootInfo root)
            FolderBox.Text = root.Path;
    }

    private async void OnRemoveRoot(object sender, RoutedEventArgs e)
    {
        if (RootsGrid.SelectedItem is not RootInfo root)
            return;
        if (!Confirm($"Remove {root.Path} and its {root.Files:N0} files from the database?\n\nThe files themselves are not touched."))
            return;
        var database = _loadedDatabase;
        long removed = 0;
        if (await RunBusy("Removing...", async _ => removed = await Task.Run(() => Scanner.RemoveRoot(database, root.Path))))
            Status($"Removed {root.Path} ({removed:N0} files) from the database.");
        DatabaseChanged();
    }
}
