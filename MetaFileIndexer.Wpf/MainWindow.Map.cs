using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MetaFileIndexer.Core;
using MetaFileIndexer.Wpf.Ui;

namespace MetaFileIndexer.Wpf;

/// <summary>
/// The Files tab's map and preview (<see cref="FilePanel"/>): docked beside the list, or in a window of its own on
/// another screen, following the list's selection either way. Also the full-screen viewer.
/// </summary>
public partial class MainWindow
{
    private PanelWindow? _panelWindow;
    private bool _closingPanelWindow;

    /// <summary>The panel that is showing, if any.</summary>
    private FilePanel? ActivePanel =>
        !_settings.ShowFilesPanel ? null : _panelWindow?.Panel ?? DockedPanel;

    private void InitFilesPanel()
    {
        FilesPanelToggle.IsChecked = _settings.ShowFilesPanel;
        HookPanel(DockedPanel, docked: true);
        UpdateFilesPanel();
        // A panel left on another screen comes back there.
        Loaded += (_, _) =>
        {
            if (_settings.ShowFilesPanel && _settings.FilesPanelPoppedOut)
                UpdateFilesPanel();
        };
    }

    private void HookPanel(FilePanel panel, bool docked)
    {
        panel.ReadCloudFiles = _settings.ReadCloudFiles;
        panel.MapCollapsed = _settings.FilesMapCollapsed;
        panel.MapCollapsedChanged += collapsed => _settings.FilesMapCollapsed = collapsed;
        panel.PopOutText = docked ? "Other screen" : "Dock";
        panel.PopOutTip = docked
            ? "Move the map and preview to a window of their own, on another screen when there is one. They keep following the list."
            : "Put the map and preview back beside the list on the Files tab (closing this window does too).";
        panel.FileClicked += row =>
        {
            FilesGrid.SelectedItem = row;
            FilesGrid.ScrollIntoView(row);
        };
        panel.FullscreenRequested += OpenViewer;
        panel.PopOutRequested += () =>
        {
            SaveFilesPanel();
            _settings.FilesPanelPoppedOut = docked;
            UpdateFilesPanel();
        };
    }

    private void SaveFilesPanel()
    {
        if (DockedPanel.IsVisible && FilesPanelColumn.ActualWidth > 0)
            _settings.FilesPanelWidth = FilesPanelColumn.ActualWidth;
        if (_panelWindow?.MonitorName is { } monitor)
            _settings.FilesPanelMonitor = monitor;
    }

    private void OnToggleFilesPanel(object sender, RoutedEventArgs e)
    {
        SaveFilesPanel();
        _settings.ShowFilesPanel = FilesPanelToggle.IsChecked == true;
        UpdateFilesPanel();
    }

    /// <summary>Shows the panel where the settings say (beside the list, in its own window, or not at all) with the current list.</summary>
    private void UpdateFilesPanel()
    {
        var poppedOut = _settings.ShowFilesPanel && _settings.FilesPanelPoppedOut && IsLoaded;
        var docked = _settings.ShowFilesPanel && !_settings.FilesPanelPoppedOut;

        DockedPanel.Visibility = FilesSplitter.Visibility = docked ? Visibility.Visible : Visibility.Collapsed;
        FilesPanelColumn.Width = docked ? new GridLength(Math.Max(200, _settings.FilesPanelWidth)) : new GridLength(0);

        if (poppedOut && _panelWindow is null)
        {
            _panelWindow = new PanelWindow(this, _settings.FilesPanelMonitor);
            HookPanel(_panelWindow.Panel, docked: false);
            _panelWindow.Closed += (_, _) =>
            {
                _panelWindow = null;
                if (_closingPanelWindow)
                    return;
                // Closed by the user: dock it back (unless the whole app is closing, when it reopens next time).
                if (IsVisible)
                {
                    _settings.FilesPanelPoppedOut = false;
                    UpdateFilesPanel();
                }
            };
            _panelWindow.Show();
            _panelWindow.Panel.Start();
        }
        else if (!poppedOut && _panelWindow is not null)
        {
            SaveFilesPanel();
            _closingPanelWindow = true;
            _panelWindow.Close();
            _closingPanelWindow = false;
        }

        if (docked)
            StartDockedMap();
        if (ActivePanel is { } panel)
        {
            panel.ReadCloudFiles = _settings.ReadCloudFiles;
            panel.SetFiles(ListedRows(), fit: true);
            panel.Select(FilesGrid.SelectedItem as FileRow, FilesGrid.SelectedItems.Count);
        }
    }

    /// <summary>The docked map loads only once the Files tab is shown, so other tabs don't pay for it.</summary>
    private void StartDockedMap()
    {
        if (_settings.ShowFilesPanel && !_settings.FilesPanelPoppedOut && Tabs.SelectedItem is TabItem { Header: "Files" })
            DockedPanel.Start();
    }

    private IReadOnlyList<FileRow> ListedRows() => FilesGrid.ItemsSource as IReadOnlyList<FileRow> ?? [];

    /// <summary>After a search or a change to the list.</summary>
    private void ShowFilesOnMap(bool fit) => ActivePanel?.SetFiles(ListedRows(), fit);

    private void ShowPreview(FileRow? row) => ActivePanel?.Select(row, FilesGrid.SelectedItems.Count);

    private void OnFilesSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // With several selected, show the one just clicked.
        var row = e.AddedItems.Count > 0 ? e.AddedItems[^1] as FileRow : FilesGrid.SelectedItem as FileRow;
        ShowPreview(row);
    }

    // ---------------------------------------------------------------- full screen

    private void OnFilesPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            e.Handled = true;
            OpenViewer();
        }
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true; // before the grid copies the cell text itself
            CopySelectedPaths();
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
                ShowPreview(row);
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
