using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using ImageOrganizer.Core;
using ImageOrganizer.Core.Geo;
using ImageOrganizer.Wpf.Ui;
using Microsoft.Win32;

namespace ImageOrganizer.Wpf.Panes;

/// <summary>
/// The Places pane: the GeoNames files, the index made from them, and giving the positions in the database their places.
/// The index itself is the window's, because a scan uses it too.
/// </summary>
public partial class PlacesPane : UserControl
{
    /// <summary>Null until <see cref="Attach"/>.</summary>
    private IWorkspace? _workspace;

    public PlacesPane() => InitializeComponent();

    private IWorkspace Workspace => _workspace ?? throw new InvalidOperationException("The pane isn't attached to a window.");

    private PlaceIndex Places => Workspace.Places;

    /// <summary>Connects the pane to its window, and the index to the files in the settings.</summary>
    public void Attach(IWorkspace workspace)
    {
        _workspace = workspace;
        var settings = workspace.Settings;
        PopulatedBox.IsChecked = Places.PopulatedOnly = settings.PopulatedPlacesOnly;
        AutoLoadBox.IsChecked = settings.LoadGeoIndexAtStart;
        // Sources named inside the old data folder moved with it.
        settings.GeoSources = settings.GeoSources.Select(AppFolders.Relocate).ToList();
        Places.Data = new GeoData(settings.GeoSources);
        ShowSources();
        Places.Changed += ShowState;
        IsVisibleChanged += (_, _) => ShowState();
    }

    /// <summary>Puts the choices on the pane into the settings.</summary>
    public void KeepSettings()
    {
        Workspace.Settings.PopulatedPlacesOnly = PopulatedBox.IsChecked == true;
        Workspace.Settings.LoadGeoIndexAtStart = AutoLoadBox.IsChecked == true;
    }

    private void ShowSources()
    {
        SourcesList.ItemsSource = Places.Data.Sources.ToList();
        var set = Places.Data.Resolve();
        PartsGrid.ItemsSource = set.Parts;
        ProblemsText.Text = string.Join("\n", set.Problems.Select(p => "⚠ " + p));
    }

    private void SetSources(IEnumerable<string> sources)
    {
        var list = sources.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Just the download folder is the default, so it needn't be stored.
        Workspace.Settings.GeoSources = list.Count == 1 && string.Equals(list[0], GeoData.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? [] : list;
        Workspace.Settings.Save();
        Places.Data = new GeoData(Workspace.Settings.GeoSources);
        ShowSources();
    }

    /// <summary>Shows how it is with the index and the positions. Only when the pane is shown: it counts in the database.</summary>
    public void ShowState()
    {
        if (!IsVisible)
            return;
        IndexText.Text = DescribeIndex();
        if (!Places.IsLoading)
            PositionsText.Text = DescribePositions();
    }

    private string DescribeIndex()
    {
        if (Places.IsLoading)
            return Places.Progress ?? "Loading the index...";
        if (Places.Error is { } failure)
            return "The index couldn't be built: " + failure;
        if (Places.Index is { } index)
            return $"Index loaded: {index.Places.Count:N0} places from {string.Join(" + ", index.Sources.Select(s => $"{s.File} ({s.Count:N0})"))}" +
                   (index.FromCache ? $", read from the saved index in {index.LoadTime.TotalSeconds:0.0} s." : $", built in {(index.LoadTime + index.BuildTime).TotalSeconds:0.0} s.") +
                   (index.CacheError is { } error ? $" The index couldn't be saved: {error}" : "");
        if (!Places.Data.HasPlaces)
            return "No place data yet: download it from GeoNames (about 12 MB for every town of 1000+ inhabitants worldwide).";
        return File.Exists(Places.Data.CacheFile) ? "Not loaded. Load index reads the saved one." : "Not built yet: Load index builds it from the files below.";
    }

    private string DescribePositions()
    {
        if (!Workspace.HasDatabase)
            return "";
        try
        {
            var (positions, toLocate) = Locations.Count(Workspace.Database, Places.Locator?.Stamp);
            return $"{positions:N0} files with a GPS position" + (Places.Index is null ? "." : $", {toLocate:N0} without a place from this index.");
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            return "";
        }
    }

    private async Task LoadIndex(bool rebuild = false)
    {
        if (!Places.Data.HasPlaces)
        {
            ShowState();
            MessageBox.Show(Workspace.Window, "There are no GeoNames place files yet. Download them first.", Workspace.Window.Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await Places.LoadAsync(rebuild);
        Workspace.Status(DescribeIndex());
    }

    private async void OnLoad(object sender, RoutedEventArgs e) => await LoadIndex();

    private async void OnRebuild(object sender, RoutedEventArgs e) => await LoadIndex(rebuild: true);

    private void OnPopulated(object sender, RoutedEventArgs e) => Places.PopulatedOnly = PopulatedBox.IsChecked == true;

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        var window = new DownloadWindow(Places.Data.DataFolder) { Owner = Workspace.Window };
        if (window.ShowDialog() != true)
            return;
        // Also when the folder is one already: a load that is running may have begun without the new files.
        SetSources(Places.Data.Sources.Append(window.Folder));
        await LoadIndex();
    }

    private void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add GeoNames files",
            Filter = "GeoNames files (*.zip;*.txt)|*.zip;*.txt|All files|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(Workspace.Window) == true)
            SetSources(Places.Data.Sources.Concat(dialog.FileNames));
    }

    private void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Add a folder of GeoNames files" };
        if (dialog.ShowDialog(Workspace.Window) == true)
            SetSources(Places.Data.Sources.Append(dialog.FolderName));
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (SourcesList.SelectedItem is string source)
            SetSources(Places.Data.Sources.Where(s => s != source));
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Places.Data.DataFolder);
        Shell.ShowInExplorer(Places.Data.DataFolder);
    }

    private void OnLink(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void OnLocateMissing(object sender, RoutedEventArgs e) => _ = Locate(all: false);

    private void OnLocateAll(object sender, RoutedEventArgs e) => _ = Locate(all: true);

    private async Task Locate(bool all)
    {
        if (Places.Index is null)
            await LoadIndex();
        if (Places.Locator is not { } locator)
            return;
        var database = Workspace.Database;
        var located = 0;
        var progress = Workspace.FileProgress("Adding places:");
        if (await Workspace.RunBusy("Adding places...", async token => located = await Task.Run(() => Locations.Locate(database, locator, all, progress, token))))
            Workspace.Status($"{located:N0} positions got a place.");
        Workspace.DatabaseChanged();
    }
}
