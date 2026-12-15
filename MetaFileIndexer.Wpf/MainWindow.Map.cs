using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MetaFileIndexer.Core;
using MetaFileIndexer.Wpf.Ui;
using Microsoft.Web.WebView2.Core;

namespace MetaFileIndexer.Wpf;

/// <summary>The Files tab's side panel: a map of the listed files (as in GeoLookup), a preview, and the full-screen viewer.</summary>
public partial class MainWindow
{
    private bool _mapStarted;
    private bool _mapReady;
    private FileRow[] _mapRows = [];
    private int _previewVersion;

    private void InitFilesPanel()
    {
        FilesPanelColumn.Width = new GridLength(Math.Max(200, _settings.FilesPanelWidth));
        FilesPanelToggle.IsChecked = _settings.ShowFilesPanel;
        ShowFilesPanel(_settings.ShowFilesPanel);
    }

    private void SaveFilesPanel()
    {
        if (_settings.ShowFilesPanel && FilesPanelColumn.ActualWidth > 0)
            _settings.FilesPanelWidth = FilesPanelColumn.ActualWidth;
    }

    private void OnToggleFilesPanel(object sender, RoutedEventArgs e)
    {
        SaveFilesPanel();
        _settings.ShowFilesPanel = FilesPanelToggle.IsChecked == true;
        ShowFilesPanel(_settings.ShowFilesPanel);
    }

    private void ShowFilesPanel(bool show)
    {
        FilesPanel.Visibility = FilesSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        FilesPanelColumn.Width = show ? new GridLength(Math.Max(200, _settings.FilesPanelWidth)) : new GridLength(0);
        if (show)
        {
            _ = StartMapAsync();
            ShowPreview(FilesGrid.SelectedItem as FileRow);
        }
    }

    // ---------------------------------------------------------------- map

    /// <summary>Starts WebView2 the first time the panel is shown on the Files tab, so other tabs don't pay for it.</summary>
    private async Task StartMapAsync()
    {
        if (_mapStarted || !_settings.ShowFilesPanel || Tabs.SelectedItem is not TabItem { Header: "Files" })
            return;
        _mapStarted = true;
        try
        {
            var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MetaFileIndexer", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(null, userData);
            await Map.EnsureCoreWebView2Async(environment);
            // Serve the page from a virtual https origin so the tile server gets a proper Referer.
            Map.CoreWebView2.SetVirtualHostNameToFolderMapping("metafileindexer.local",
                Path.Combine(AppContext.BaseDirectory, "Map"), CoreWebView2HostResourceAccessKind.Allow);
            Map.CoreWebView2.Settings.AreDevToolsEnabled = false;
            Map.CoreWebView2.Settings.IsStatusBarEnabled = false;
            Map.CoreWebView2.WebMessageReceived += OnMapMessage;
            Map.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                _mapReady = e.IsSuccess;
                MapMessage.Visibility = Visibility.Collapsed;
                ShowFilesOnMap(fit: true);
                if (FilesGrid.SelectedItem is FileRow row)
                    ShowFileOnMap(row);
            };
            Map.CoreWebView2.Navigate("https://metafileindexer.local/map.html");
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or ArgumentException)
        {
            MapMessage.Text = "The map needs the Microsoft Edge WebView2 Runtime: " + ex.Message;
        }
    }

    private async Task MapCallAsync(string function, params object?[] args)
    {
        if (!_mapReady)
            return;
        var js = $"window.{function} && window.{function}({string.Join(",", args.Select(a => JsonSerializer.Serialize(a)))});";
        try
        {
            await Map.CoreWebView2.ExecuteScriptAsync(js);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            // The map went away (closing); nothing to show it on.
        }
    }

    /// <summary>Every listed file with a GPS position, as dots; the map refers back to them by index into <see cref="_mapRows"/>.</summary>
    private void ShowFilesOnMap(bool fit)
    {
        _mapRows = FilesGrid.ItemsSource is IEnumerable<FileRow> rows
            ? rows.Where(r => r.Latitude is not null && r.Longitude is not null).ToArray()
            : [];
        var points = _mapRows.Select((r, i) => new { index = i, name = r.Name, lat = r.Latitude!.Value, lon = r.Longitude!.Value }).ToArray();
        _ = MapCallAsync("showFiles", points, fit);
    }

    private void ShowFileOnMap(FileRow? row) =>
        _ = MapCallAsync("showFile", row is { Latitude: { } lat, Longitude: { } lon }
            ? new { name = row.Name, taken = row.BestDate, place = row.Location, lat, lon }
            : null);

    private void OnMapMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var message = JsonDocument.Parse(e.WebMessageAsJson);
        var root = message.RootElement;
        if (root.GetProperty("type").GetString() == "file" && root.GetProperty("index").GetInt32() is var i && i >= 0 && i < _mapRows.Length)
        {
            FilesGrid.SelectedItem = _mapRows[i];
            FilesGrid.ScrollIntoView(_mapRows[i]);
        }
    }

    // ---------------------------------------------------------------- preview

    private void OnFilesSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_settings.ShowFilesPanel)
            return;
        // With several selected, show the one just clicked.
        var row = e.AddedItems.Count > 0 ? e.AddedItems[^1] as FileRow : FilesGrid.SelectedItem as FileRow;
        ShowPreview(row);
        ShowFileOnMap(row);
    }

    private async void ShowPreview(FileRow? row)
    {
        int version = ++_previewVersion;
        PreviewImage.Source = null;
        if (row is null)
        {
            PreviewDetails.Text = "";
            PreviewMessage.Text = FilesGrid.SelectedItems.Count == 0 ? "Select a file to preview it." : "";
            return;
        }

        var selected = FilesGrid.SelectedItems.Count;
        PreviewDetails.Text = string.Join("  ·  ", new[]
        {
            selected > 1 ? $"{selected:N0} selected" : null,
            row.Name, row.BestDate, row.Dimensions, row.Camera, row.Location,
        }.Where(s => !string.IsNullOrEmpty(s)));

        if (row.Kind != FileKinds.Image)
        {
            PreviewMessage.Text = row.Kind == FileKinds.Video ? "A video: double-click to play it." : "No preview for this kind of file.";
            return;
        }
        if (row.IsCloudFile && !_settings.ReadCloudFiles)
        {
            PreviewMessage.Text = "Online-only file: showing it would download it.\nTick \"Read cloud files\" on the Scan tab to preview these.";
            return;
        }
        PreviewMessage.Text = "Loading…";
        var size = (int)Math.Clamp(Math.Max(FilesPanelColumn.ActualWidth, 300) * 1.5, 400, 1600);
        var image = await Task.Run(() => ImageLoader.Load(row.Path, size));
        if (version != _previewVersion)
            return;
        PreviewImage.Source = image;
        PreviewMessage.Text = image is not null ? ""
            : !File.Exists(row.Path) ? "The file is gone; rescan to update the database."
            : "Can't show this image (HEIC needs the \"HEIF Image Extensions\" from Microsoft Store).";
    }

    private void OnPreviewClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            OpenViewer();
    }

    // ---------------------------------------------------------------- full screen

    private void OnFullscreen(object sender, RoutedEventArgs e) => OpenViewer();

    private void OnFilesPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            e.Handled = true;
            OpenViewer();
        }
    }

    /// <summary>
    /// Several photos selected: browse just those. One: browse the listed photos, in the order shown, from that one.
    /// </summary>
    private void OpenViewer()
    {
        var shown = FilesGrid.Items.OfType<FileRow>().Where(r => r.Kind == FileKinds.Image).ToList();
        var selected = FilesGrid.SelectedItems.OfType<FileRow>().Where(r => r.Kind == FileKinds.Image).ToList();
        if (selected.Count > 1)
            selected = shown.Where(selected.Contains).ToList(); // in the order shown, not the order clicked
        var browseSelection = selected.Count > 1;
        var items = browseSelection ? selected : shown;
        if (items.Count == 0)
        {
            Status("No photos to show: list or select some images.");
            return;
        }
        var start = browseSelection || FilesGrid.SelectedItem is not FileRow current ? 0 : Math.Max(0, items.IndexOf(current));
        if (Monitors.ForWindow(this) is not { } monitor)
            return;
        var viewer = new PhotoViewer(items, start, monitor, _settings.ReadCloudFiles, row =>
        {
            if (browseSelection)
            {
                ShowPreview(row);
                ShowFileOnMap(row);
            }
            else
            {
                FilesGrid.SelectedItem = row;
                FilesGrid.ScrollIntoView(row);
            }
        });
        viewer.Closed += (_, _) => { Activate(); FilesGrid.Focus(); };
        viewer.Show();
    }
}
