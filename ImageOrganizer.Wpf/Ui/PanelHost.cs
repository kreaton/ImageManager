using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ImageOrganizer.Core;

namespace ImageOrganizer.Wpf.Ui;

/// <summary>How a pane's preview and map were left.</summary>
public sealed class PanelSettings
{
    public bool Shown { get; set; } = true;
    public double Width { get; set; } = 460;
    /// <summary>In a window of its own (on another screen when there is one) rather than beside the list.</summary>
    public bool PoppedOut { get; set; }
    public string? Monitor { get; set; }
    /// <summary>The map part shown; folded away by default, leaving the preview the room.</summary>
    public bool MapShown { get; set; }
}

/// <summary>What a pane gives its <see cref="PanelHost"/>: the parts of its layout, and what it lists and has selected.</summary>
public sealed class PanelParts
{
    public required UserControl Pane { get; init; }
    public required FilePanel Docked { get; init; }
    public required GridSplitter Splitter { get; init; }
    public required ColumnDefinition Column { get; init; }
    public required ToggleButton Toggle { get; init; }

    /// <summary>The files listed, for the map.</summary>
    public required Func<IReadOnlyList<FileRow>> Listed { get; init; }

    /// <summary>The file to preview, and how many are selected.</summary>
    public required Func<(FileRow? File, int Selected)> Current { get; init; }

    /// <summary>Selects a file whose dot on the map was clicked.</summary>
    public required Action<FileRow> Select { get; init; }
    public required Action OpenViewer { get; init; }

    /// <summary>A window of its own is only there while the pane is shown.</summary>
    public bool OnlyWithPane { get; init; }
}

/// <summary>
/// Puts a preview and map (<see cref="FilePanel"/>) beside a pane's list, or in a window of its own on another screen,
/// and remembers which. The Files and Duplicates panes each have one.
/// </summary>
public sealed class PanelHost
{
    private readonly IWorkspace _workspace;
    private readonly PanelSettings _settings;
    private readonly PanelParts _parts;
    private PanelWindow? _window;
    private bool _closingWindow;

    public PanelHost(IWorkspace workspace, PanelSettings settings, PanelParts parts)
    {
        (_workspace, _settings, _parts) = (workspace, settings, parts);
        parts.Toggle.IsChecked = settings.Shown;
        parts.Toggle.Click += (_, _) =>
        {
            KeepState();
            settings.Shown = parts.Toggle.IsChecked == true;
            Show();
        };
        Hook(parts.Docked, docked: true);
        Show();
        parts.Pane.IsVisibleChanged += (_, _) => OnPaneVisibleChanged();
        // A panel left on another screen comes back there.
        workspace.Window.Loaded += (_, _) =>
        {
            if (settings.Shown && settings.PoppedOut)
                Show();
        };
    }

    /// <summary>The panel that is showing, if any.</summary>
    private FilePanel? Active => !_settings.Shown ? null : _window?.Panel ?? _parts.Docked;

    /// <summary>After a search or a change to the list.</summary>
    public void ShowFiles(bool fit) => Active?.SetFiles(_parts.Listed(), fit);

    public void Preview(FileRow? file, int selected) => Active?.Select(file, selected);

    /// <summary>
    /// Call when the main window is about to close: puts the size and place in the settings, without saving them to disk.
    /// A preview in its own window then closes along, and opens again next time.
    /// </summary>
    public void PrepareToClose()
    {
        KeepState();
        _closingWindow = true;
    }

    /// <summary>Opens photos full screen on the main window's screen.</summary>
    /// <param name="onShow">Called with every photo that comes on.</param>
    public static void OpenViewer(IWorkspace workspace, IReadOnlyList<FileRow> photos, FileRow? first, Action<FileRow> onShow, Action? onClosed = null)
    {
        if (photos.Count == 0)
        {
            workspace.Status("No photos to show: list or select some images.");
            return;
        }
        if (Monitors.ForWindow(workspace.Window) is not { } monitor)
            return;
        var start = Math.Max(0, photos.ToList().FindIndex(p => p == first));
        var viewer = new PhotoViewer(photos, start, monitor, workspace.Settings.ReadCloudFiles, onShow);
        viewer.Closed += (_, _) =>
        {
            workspace.Window.Activate();
            onClosed?.Invoke();
        };
        viewer.Show();
    }

    private void Hook(FilePanel panel, bool docked)
    {
        panel.ReadCloudFiles = _workspace.Settings.ReadCloudFiles;
        panel.MapCollapsed = !_settings.MapShown;
        panel.MapCollapsedChanged += collapsed => _settings.MapShown = !collapsed;
        panel.PoppedOut = !docked;
        panel.FileClicked += _parts.Select;
        panel.FullscreenRequested += _parts.OpenViewer;
        panel.PopOutRequested += () =>
        {
            KeepState();
            _settings.PoppedOut = docked;
            Show();
        };
    }

    private void KeepState()
    {
        if (_parts.Docked.IsVisible && _parts.Column.ActualWidth > 0)
            _settings.Width = _parts.Column.ActualWidth;
        if (_window?.MonitorName is { } monitor)
            _settings.Monitor = monitor;
    }

    /// <summary>Shows the panel where the settings say (beside the list, in its own window, or not at all) with the current list.</summary>
    private void Show()
    {
        var poppedOut = _settings.Shown && _settings.PoppedOut && _workspace.Window.IsLoaded;
        var docked = _settings.Shown && !_settings.PoppedOut;

        _parts.Docked.Visibility = _parts.Splitter.Visibility = docked ? Visibility.Visible : Visibility.Collapsed;
        _parts.Column.Width = docked ? new GridLength(Math.Max(200, _settings.Width)) : new GridLength(0);

        if (poppedOut && _window is null && (!_parts.OnlyWithPane || _parts.Pane.IsVisible))
            OpenWindow();
        else if (!poppedOut && _window is not null)
        {
            KeepState();
            _closingWindow = true;
            _window.Close();
            _closingWindow = false;
        }

        if (docked)
            StartMap();
        if (Active is { } panel)
        {
            panel.ReadCloudFiles = _workspace.Settings.ReadCloudFiles;
            panel.SetFiles(_parts.Listed(), fit: true);
            var (file, selected) = _parts.Current();
            panel.Select(file, selected);
        }
    }

    private void OpenWindow()
    {
        _window = new PanelWindow(_workspace.Window, _settings.Monitor);
        Hook(_window.Panel, docked: false);
        _window.Closed += (_, _) =>
        {
            _window = null;
            if (_closingWindow)
                return;
            // Closed by the user: dock it back (unless the whole app is closing, when it reopens next time).
            if (_workspace.Window.IsVisible)
            {
                _settings.PoppedOut = false;
                Show();
            }
        };
        _window.Show();
        _window.Panel.Start();
    }

    private void OnPaneVisibleChanged()
    {
        StartMap();
        // Later, since the pane comes and goes in the middle of a layout, and by then it may have changed again.
        if (_parts.OnlyWithPane)
            _parts.Pane.Dispatcher.BeginInvoke(ShowWindowWithPane);
    }

    private void ShowWindowWithPane()
    {
        if (_closingWindow || !_settings.Shown || !_settings.PoppedOut || _window?.IsVisible == _parts.Pane.IsVisible)
            return;
        if (!_parts.Pane.IsVisible)
        {
            _window?.Hide();
            return;
        }
        if (_window is null)
            Show();
        else
            _window.Show();
        _workspace.Window.Activate(); // the keyboard stays with the pane
    }

    /// <summary>The docked map loads only once the pane is shown, so other panes don't pay for it.</summary>
    private void StartMap()
    {
        if (_settings.Shown && !_settings.PoppedOut && _parts.Pane.IsVisible)
            _parts.Docked.Start();
    }
}
