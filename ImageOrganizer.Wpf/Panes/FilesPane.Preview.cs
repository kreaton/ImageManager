using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageOrganizer.Core;
using ImageOrganizer.Wpf.Ui;

namespace ImageOrganizer.Wpf.Panes;

/// <summary>
/// The Files pane's map and preview (<see cref="FilePanel"/>): docked beside the list, or in a window of its own on
/// another screen, following the list's selection either way. Also the full-screen viewer.
/// </summary>
public partial class FilesPane
{
    private PanelWindow? _panelWindow;
    private bool _closingPanelWindow;

    /// <summary>The panel that is showing, if any.</summary>
    private FilePanel? ActivePanel =>
        !Settings.ShowFilesPanel ? null : _panelWindow?.Panel ?? DockedPanel;

    private void InitPanel()
    {
        PanelToggle.IsChecked = Settings.ShowFilesPanel;
        HookPanel(DockedPanel, docked: true);
        ShowPanel();
        IsVisibleChanged += (_, _) => StartMap();
        // A panel left on another screen comes back there.
        Workspace.Window.Loaded += (_, _) =>
        {
            if (Settings.ShowFilesPanel && Settings.FilesPanelPoppedOut)
                ShowPanel();
        };
    }

    private void HookPanel(FilePanel panel, bool docked)
    {
        panel.ReadCloudFiles = Settings.ReadCloudFiles;
        panel.MapCollapsed = !Settings.FilesMapShown;
        panel.MapCollapsedChanged += collapsed => Settings.FilesMapShown = !collapsed;
        panel.PoppedOut = !docked;
        panel.FileClicked += row =>
        {
            RowsGrid.SelectedItem = row;
            RowsGrid.ScrollIntoView(row);
        };
        panel.FullscreenRequested += OpenViewer;
        panel.PopOutRequested += () =>
        {
            KeepPanel();
            Settings.FilesPanelPoppedOut = docked;
            ShowPanel();
        };
    }

    private void KeepPanel()
    {
        if (DockedPanel.IsVisible && PanelColumn.ActualWidth > 0)
            Settings.FilesPanelWidth = PanelColumn.ActualWidth;
        if (_panelWindow?.MonitorName is { } monitor)
            Settings.FilesPanelMonitor = monitor;
    }

    private void OnTogglePanel(object sender, RoutedEventArgs e)
    {
        KeepPanel();
        Settings.ShowFilesPanel = PanelToggle.IsChecked == true;
        ShowPanel();
    }

    /// <summary>Shows the panel where the settings say (beside the list, in its own window, or not at all) with the current list.</summary>
    private void ShowPanel()
    {
        var poppedOut = Settings.ShowFilesPanel && Settings.FilesPanelPoppedOut && Workspace.Window.IsLoaded;
        var docked = Settings.ShowFilesPanel && !Settings.FilesPanelPoppedOut;

        DockedPanel.Visibility = Splitter.Visibility = docked ? Visibility.Visible : Visibility.Collapsed;
        PanelColumn.Width = docked ? new GridLength(Math.Max(200, Settings.FilesPanelWidth)) : new GridLength(0);

        if (poppedOut && _panelWindow is null)
        {
            _panelWindow = new PanelWindow(Workspace.Window, Settings.FilesPanelMonitor);
            HookPanel(_panelWindow.Panel, docked: false);
            _panelWindow.Closed += (_, _) =>
            {
                _panelWindow = null;
                if (_closingPanelWindow)
                    return;
                // Closed by the user: dock it back (unless the whole app is closing, when it reopens next time).
                if (Workspace.Window.IsVisible)
                {
                    Settings.FilesPanelPoppedOut = false;
                    ShowPanel();
                }
            };
            _panelWindow.Show();
            _panelWindow.Panel.Start();
        }
        else if (!poppedOut && _panelWindow is not null)
        {
            KeepPanel();
            _closingPanelWindow = true;
            _panelWindow.Close();
            _closingPanelWindow = false;
        }

        if (docked)
            StartMap();
        if (ActivePanel is { } panel)
        {
            panel.ReadCloudFiles = Settings.ReadCloudFiles;
            panel.SetFiles(ListedRows(), fit: true);
            panel.Select(RowsGrid.SelectedItem as FileRow, RowsGrid.SelectedItems.Count);
        }
    }

    /// <summary>The docked map loads only once the pane is shown, so other panes don't pay for it.</summary>
    private void StartMap()
    {
        if (Settings.ShowFilesPanel && !Settings.FilesPanelPoppedOut && IsVisible)
            DockedPanel.Start();
    }

    private IReadOnlyList<FileRow> ListedRows() => RowsGrid.ItemsSource as IReadOnlyList<FileRow> ?? [];

    /// <summary>After a search or a change to the list.</summary>
    private void ShowOnMap(bool fit) => ActivePanel?.SetFiles(ListedRows(), fit);

    private void ShowPreview(FileRow? row) => ActivePanel?.Select(row, RowsGrid.SelectedItems.Count);

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // With several selected, show the one just clicked.
        var row = e.AddedItems.Count > 0 ? e.AddedItems[^1] as FileRow : RowsGrid.SelectedItem as FileRow;
        ShowPreview(row);
    }

    // ---------------------------------------------------------------- full screen

    /// <summary>
    /// Several photos selected: browse just those. One: browse the listed photos, in the order shown, from that one.
    /// </summary>
    private void OpenViewer()
    {
        var shown = RowsGrid.Items.OfType<FileRow>().Where(r => r.Kind == FileKinds.Image).ToList();
        var selected = RowsGrid.SelectedItems.OfType<FileRow>().Where(r => r.Kind == FileKinds.Image).ToList();
        if (selected.Count > 1)
            selected = shown.Where(selected.Contains).ToList(); // in the order shown, not the order clicked
        var browseSelection = selected.Count > 1;
        var items = browseSelection ? selected : shown;
        if (items.Count == 0)
        {
            Workspace.Status("No photos to show: list or select some images.");
            return;
        }
        var start = browseSelection || RowsGrid.SelectedItem is not FileRow current ? 0 : Math.Max(0, items.IndexOf(current));
        if (Monitors.ForWindow(Workspace.Window) is not { } monitor)
            return;
        var viewer = new PhotoViewer(items, start, monitor, Settings.ReadCloudFiles, row =>
        {
            if (browseSelection)
                ShowPreview(row);
            else
            {
                RowsGrid.SelectedItem = row;
                RowsGrid.ScrollIntoView(row);
            }
        });
        viewer.Closed += (_, _) => { Workspace.Window.Activate(); RowsGrid.Focus(); };
        viewer.Show();
    }
}
