using System.IO;
using System.Windows;
using ImageManager.Core;
using ImageManager.Wpf.Ui;
using ImageManager.Core.Geo;
using Microsoft.Win32;

namespace ImageManager.Wpf;

public partial class MainWindow
{
    private GeoData _geoData = new();
    private GeoIndex? _geoIndex;
    private PlaceLocator? _locator;
    private Task? _geoLoading;

    /// <summary>The locator for the loaded index, with the populated-places choice as it is now.</summary>
    private PlaceLocator? Locator
    {
        get
        {
            if (_geoIndex is null)
                return null;
            var populated = GeoPopulatedBox.IsChecked == true;
            if (_locator is null || _locator.Index != _geoIndex || _locator.Stamp.EndsWith("(any feature)") == populated)
                _locator = new PlaceLocator(_geoIndex, populated);
            return _locator;
        }
    }

    private void InitPlaces()
    {
        GeoPopulatedBox.IsChecked = _settings.PopulatedPlacesOnly;
        GeoAutoLoadBox.IsChecked = _settings.LoadGeoIndexAtStart;
        // Sources named inside the old data folder moved with it.
        _settings.GeoSources = _settings.GeoSources.Select(AppFolders.Relocate).ToList();
        _geoData = new GeoData(_settings.GeoSources);
        ShowGeoSources();
    }

    private void ShowGeoSources()
    {
        GeoSourcesList.ItemsSource = _geoData.Sources.ToList();
        var set = _geoData.Resolve();
        GeoPartsGrid.ItemsSource = set.Parts;
        GeoProblems.Text = string.Join("\n", set.Problems.Select(p => "⚠ " + p));
    }

    private void SetGeoSources(IEnumerable<string> sources)
    {
        var list = sources.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Just the download folder is the default, so it needn't be stored.
        _settings.GeoSources = list.Count == 1 && string.Equals(list[0], GeoData.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? [] : list;
        _settings.Save();
        _geoData = new GeoData(_settings.GeoSources);
        ShowGeoSources();
        UpdateGeoStatus();
    }

    private void UpdateGeoStatus()
    {
        var cache = new FileInfo(_geoData.CacheFile);
        GeoStatus.Text = _geoIndex is { } index
            ? $"Index loaded: {index.Places.Count:N0} places from {string.Join(" + ", index.Sources.Select(s => $"{s.File} ({s.Count:N0})"))}" +
              (index.FromCache ? $", read from the saved index in {index.LoadTime.TotalSeconds:0.0} s." : $", built in {(index.LoadTime + index.BuildTime).TotalSeconds:0.0} s.") +
              (index.CacheError is { } error ? $" The index couldn't be saved: {error}" : "")
            : _geoLoading is not null ? "Loading the index..."
            : !_geoData.HasPlaces ? "No place data yet: download it from GeoNames (about 12 MB for every town of 1000+ inhabitants worldwide)."
            : cache.Exists ? "Not loaded. Load index reads the saved one." : "Not built yet: Load index builds it from the files below.";
        GeoHint.Text = _geoIndex is null
            ? (LocateBox.IsChecked == true ? "Places: no GeoNames index loaded (Places tab), so positions are stored without places." : "")
            : $"Places from {_geoIndex.Places.Count:N0} GeoNames places.";

        if (HasDatabase)
        {
            try
            {
                var (positions, toLocate) = Locations.Count(_loadedDatabase, Locator?.Stamp);
                LocateStatus.Text = $"{positions:N0} files with a GPS position" + (_geoIndex is null ? "." : $", {toLocate:N0} without a place from this index.");
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
            {
                LocateStatus.Text = "";
            }
        }
    }

    /// <summary>Loads (or builds) the index in the background; a scan started meanwhile waits for it.</summary>
    private async Task LoadGeoIndexAsync(bool force, bool quiet)
    {
        if (_geoLoading is not null)
        {
            await _geoLoading;
            if (!force)
                return;
        }
        if (!_geoData.HasPlaces)
        {
            UpdateGeoStatus();
            if (!quiet)
                MessageBox.Show(this, "There are no GeoNames place files yet. Download them first.", AppTitle, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var progress = new Progress<string>(text => GeoStatus.Text = text);
        var data = _geoData;
        var loading = Task.Run(async () => await data.LoadAsync(force, progress));
        _geoLoading = loading;
        UpdateGeoStatus();
        try
        {
            _geoIndex = await loading;
            _locator = null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or OutOfMemoryException)
        {
            GeoStatus.Text = "The index couldn't be built: " + ex.Message;
            _geoLoading = null;
            return;
        }
        _geoLoading = null;
        UpdateGeoStatus();
        if (!quiet)
            Status(GeoStatus.Text);
    }

    private async void OnGeoLoad(object sender, RoutedEventArgs e) => await LoadGeoIndexAsync(force: false, quiet: false);

    private async void OnGeoRebuild(object sender, RoutedEventArgs e) => await LoadGeoIndexAsync(force: true, quiet: false);

    private async void OnGeoDownload(object sender, RoutedEventArgs e)
    {
        var window = new DownloadWindow(_geoData.DataFolder) { Owner = this };
        if (window.ShowDialog() != true)
            return;
        if (!_geoData.Sources.Contains(window.Folder, StringComparer.OrdinalIgnoreCase))
            SetGeoSources(_geoData.Sources.Append(window.Folder));
        else
            ShowGeoSources();
        await LoadGeoIndexAsync(force: false, quiet: false);
    }

    private void OnGeoAddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add GeoNames files",
            Filter = "GeoNames files (*.zip;*.txt)|*.zip;*.txt|All files|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true)
            SetGeoSources(_geoData.Sources.Concat(dialog.FileNames));
    }

    private void OnGeoAddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Add a folder of GeoNames files" };
        if (dialog.ShowDialog(this) == true)
            SetGeoSources(_geoData.Sources.Append(dialog.FolderName));
    }

    private void OnGeoRemove(object sender, RoutedEventArgs e)
    {
        if (GeoSourcesList.SelectedItem is string source)
            SetGeoSources(_geoData.Sources.Where(s => s != source));
    }

    private void OnGeoOpenFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_geoData.DataFolder);
        Shell.ShowInExplorer(_geoData.DataFolder);
    }

    private void OnLocateMissing(object sender, RoutedEventArgs e) => _ = Locate(all: false);

    private void OnLocateAll(object sender, RoutedEventArgs e) => _ = Locate(all: true);

    private async Task Locate(bool all)
    {
        if (_geoIndex is null)
            await LoadGeoIndexAsync(force: false, quiet: false);
        if (Locator is not { } locator)
            return;
        _settings.PopulatedPlacesOnly = GeoPopulatedBox.IsChecked == true;
        var database = _loadedDatabase;
        var located = 0;
        var progress = FileProgress("Adding places:");
        if (await RunBusy("Adding places...", async token => located = await Task.Run(() => Locations.Locate(database, locator, all, progress, token))))
            Status($"{located:N0} positions got a place.");
        DatabaseChanged();
    }
}
