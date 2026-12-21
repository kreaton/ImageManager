using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MetaFileIndexer.Core;
using Microsoft.Web.WebView2.Core;

namespace MetaFileIndexer.Wpf.Ui;

/// <summary>
/// A map of the listed files (as in GeoLookup) above a preview of the selected one. It remembers what it was last
/// told to show, so it can start late (the map only loads when first shown) and still show the current state.
/// </summary>
public partial class FilePanel : UserControl
{
    /// <summary>One WebView2 environment for every map in the app, so they share a browser process.</summary>
    private static Task<CoreWebView2Environment>? _environment;

    private bool _started;
    private bool _ready;
    private IReadOnlyList<FileRow> _rows = [];
    private FileRow[] _mapRows = [];
    private FileRow? _selected;
    private int _selectedCount;
    private int _previewVersion;
    private bool _wide;
    private bool _mapCollapsed;
    /// <summary>Shared by the docked and the popped-out panel, so a turned photo stays turned in both.</summary>
    private static readonly Dictionary<string, int> _rotation = new(StringComparer.OrdinalIgnoreCase);

    public FilePanel()
    {
        InitializeComponent();
        PoppedOut = false;
        Layout();
    }

    /// <summary>Side by side (preview left, map right) for a window of its own; otherwise the map is above the preview.</summary>
    public bool Wide
    {
        get => _wide;
        set
        {
            _wide = value;
            Layout();
        }
    }

    /// <summary>The map folded away to its header, so the preview has all the room.</summary>
    public bool MapCollapsed
    {
        get => _mapCollapsed;
        set
        {
            if (_mapCollapsed == value)
                return;
            _mapCollapsed = value;
            Layout();
        }
    }

    /// <summary>The map was folded in or out with its arrow.</summary>
    public event Action<bool>? MapCollapsedChanged;

    private void OnFoldMap(object sender, RoutedEventArgs e)
    {
        MapCollapsed = !MapCollapsed;
        MapCollapsedChanged?.Invoke(MapCollapsed);
    }

    private void Layout()
    {
        MapBorder.Visibility = _mapCollapsed ? Visibility.Collapsed : Visibility.Visible;
        PanelSplitter.Visibility = _mapCollapsed ? Visibility.Collapsed : Visibility.Visible;
        // Down when open, pointing the way it would go: right when folded (towards where the map was, in a wide panel left).
        MapFoldArrow.Text = !_mapCollapsed ? "\uE70D" : _wide ? "\uE76B" : "\uE76C";
        MapFoldButton.ToolTip = _mapCollapsed ? "Show the map" : "Fold the map away";
        Root.RowDefinitions.Clear();
        Root.ColumnDefinitions.Clear();
        if (_wide)
        {
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star), MinWidth = 200 });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Root.ColumnDefinitions.Add(_mapCollapsed
                ? new ColumnDefinition { Width = GridLength.Auto }
                : new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 200 });
            Place(PreviewArea, 0, 0);
            Place(PanelSplitter, 0, 1);
            Place(MapArea, 0, 2);
            PanelSplitter.Width = 8;
            PanelSplitter.Height = double.NaN;
            PanelSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            PanelSplitter.VerticalAlignment = VerticalAlignment.Stretch;
            PanelSplitter.ResizeDirection = GridResizeDirection.Columns;
        }
        else
        {
            Root.RowDefinitions.Add(_mapCollapsed
                ? new RowDefinition { Height = GridLength.Auto }
                : new RowDefinition { Height = new GridLength(3, GridUnitType.Star), MinHeight = 120 });
            Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star), MinHeight = 120 });
            Place(MapArea, 0, 0);
            Place(PanelSplitter, 1, 0);
            Place(PreviewArea, 2, 0);
            PanelSplitter.Width = double.NaN;
            PanelSplitter.Height = 6;
            PanelSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            PanelSplitter.VerticalAlignment = VerticalAlignment.Stretch;
            PanelSplitter.ResizeDirection = GridResizeDirection.Rows;
        }

        static void Place(UIElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
        }
    }

    // ---------------------------------------------------------------- rotation (for viewing only)

    /// <summary>Turns the preview by 90° steps; remembered per file while the app runs, and the file isn't changed.</summary>
    public void Rotate(int degrees)
    {
        if (_selected is not { } row || PreviewImage.Source is null)
            return;
        var angle = ((_rotation.GetValueOrDefault(row.Path) + degrees) % 360 + 360) % 360;
        _rotation[row.Path] = angle;
        PreviewRotation.Angle = angle;
    }

    private void OnRotateLeft(object sender, RoutedEventArgs e) => Rotate(-90);

    private void OnRotateRight(object sender, RoutedEventArgs e) => Rotate(90);

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox)
            return;
        switch (e.Key)
        {
            case Key.R when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift): Rotate(-90); break;
            case Key.R: Rotate(90); break;
            case Key.L: Rotate(-90); break;
            case Key.F11: FullscreenRequested?.Invoke(); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>Opening an online-only cloud file makes the provider download it, so previews of those are left to this.</summary>
    public bool ReadCloudFiles { get; set; }

    /// <summary>In a window of its own; sets the icon and tip of the button that moves the panel between there and the Files tab.</summary>
    public bool PoppedOut
    {
        set
        {
            PopOutButton.Content = value ? "\uE73F" : "\uE8A7"; // back to window : open in new window
            PopOutButton.ToolTip = value
                ? "Dock: put the map and preview back beside the list on the Files tab (closing this window does too)"
                : "Other screen: move the map and preview to a window of their own, on another screen when there is one. They keep following the list.";
            System.Windows.Automation.AutomationProperties.SetName(PopOutButton, value ? "Dock" : "Other screen");
        }
    }

    /// <summary>A dot on the map was clicked.</summary>
    public event Action<FileRow>? FileClicked;

    public event Action? FullscreenRequested;

    public event Action? PopOutRequested;

    /// <summary>Loads the map, once. Until it has loaded, what it should show is kept and shown then.</summary>
    public async void Start()
    {
        if (_started)
            return;
        _started = true;
        try
        {
            _environment ??= CoreWebView2Environment.CreateAsync(null,
                Path.Combine(AppFolders.Data, "WebView2"));
            await Map.EnsureCoreWebView2Async(await _environment);
            // Serve the page from a virtual https origin so the tile server gets a proper Referer.
            Map.CoreWebView2.SetVirtualHostNameToFolderMapping("metafileindexer.local",
                Path.Combine(AppContext.BaseDirectory, "Map"), CoreWebView2HostResourceAccessKind.Allow);
            Map.CoreWebView2.Settings.AreDevToolsEnabled = false;
            Map.CoreWebView2.Settings.IsStatusBarEnabled = false;
            Map.CoreWebView2.WebMessageReceived += OnMapMessage;
            Map.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                _ready = e.IsSuccess;
                MapMessage.Visibility = Visibility.Collapsed;
                ShowFilesOnMap(fit: true);
                ShowFileOnMap();
            };
            Map.CoreWebView2.Navigate("https://metafileindexer.local/map.html");
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or ArgumentException)
        {
            MapMessage.Text = "The map needs the Microsoft Edge WebView2 Runtime: " + ex.Message;
        }
    }

    /// <summary>The listed files; those with a GPS position become dots on the map.</summary>
    public void SetFiles(IReadOnlyList<FileRow> rows, bool fit)
    {
        _rows = rows;
        ShowFilesOnMap(fit);
    }

    /// <summary>The file to show: highlighted on the map and previewed.</summary>
    public void Select(FileRow? row, int selectedCount)
    {
        _selected = row;
        _selectedCount = selectedCount;
        ShowFileOnMap();
        ShowPreview();
    }

    // ---------------------------------------------------------------- map

    private async Task MapCallAsync(string function, params object?[] args)
    {
        if (!_ready)
            return;
        var js = $"window.{function} && window.{function}({string.Join(",", args.Select(a => JsonSerializer.Serialize(a)))});";
        try
        {
            await Map.CoreWebView2.ExecuteScriptAsync(js);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException)
        {
            // The map went away (its window closed); nothing to show it on.
        }
    }

    /// <summary>The map refers back to the dots by index into <see cref="_mapRows"/>.</summary>
    private void ShowFilesOnMap(bool fit)
    {
        _mapRows = _rows.Where(r => r.Latitude is not null && r.Longitude is not null).ToArray();
        var points = _mapRows.Select((r, i) => new { index = i, name = r.Name, lat = r.Latitude!.Value, lon = r.Longitude!.Value }).ToArray();
        _ = MapCallAsync("showFiles", points, fit);
    }

    private void ShowFileOnMap() =>
        _ = MapCallAsync("showFile", _selected is { Latitude: { } lat, Longitude: { } lon } row
            ? new { name = row.Name, taken = row.BestDate, place = row.Location, lat, lon }
            : null);

    private void OnMapMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var message = JsonDocument.Parse(e.WebMessageAsJson);
        var root = message.RootElement;
        if (root.GetProperty("type").GetString() == "file" && root.GetProperty("index").GetInt32() is var i && i >= 0 && i < _mapRows.Length)
            FileClicked?.Invoke(_mapRows[i]);
    }

    // ---------------------------------------------------------------- preview

    private async void ShowPreview()
    {
        int version = ++_previewVersion;
        var row = _selected;
        PreviewImage.Source = null;
        PreviewRotation.Angle = row is null ? 0 : _rotation.GetValueOrDefault(row.Path);
        if (row is null)
        {
            PreviewDetails.Inlines.Clear();
            PreviewQuality.Visibility = Visibility.Collapsed;
            PreviewMessage.Text = _selectedCount == 0 ? "Select a file to preview it." : "";
            return;
        }

        ShowDetails(row);
        ShowQuality(row);

        if (row.Kind != FileKinds.Image)
        {
            PreviewMessage.Text = row.Kind == FileKinds.Video ? "A video: double-click it in the list to play it." : "No preview for this kind of file.";
            return;
        }
        if (row.IsCloudFile && !ReadCloudFiles)
        {
            PreviewMessage.Text = "Online-only file: showing it would download it.\nTick \"Read cloud files\" on the Scan tab to preview these.";
            return;
        }
        PreviewMessage.Text = "Loading…";
        // Decode to about the size shown (more on a big screen), not the full photo.
        var size = (int)Math.Clamp(Math.Max(ActualWidth, ActualHeight) * 1.25, 400, 2400);
        var image = await Task.Run(() => ImageLoader.Load(row.Path, size));
        if (version != _previewVersion)
            return;
        PreviewImage.Source = image;
        PreviewMessage.Text = image is not null ? ""
            : !File.Exists(row.Path) ? "The file is gone; rescan to update the database."
            : "Can't show this image (HEIC needs the \"HEIF Image Extensions\" from Microsoft Store).";
    }

    /// <summary>A red that reads on both the light and the dark theme.</summary>
    private static readonly System.Windows.Media.Brush ProblemBrush = Frozen(System.Windows.Media.Color.FromRgb(0xD9, 0x3A, 0x3A));

    private static System.Windows.Media.Brush Frozen(System.Windows.Media.Color color)
    {
        var brush = new System.Windows.Media.SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static readonly string QualityHelp =
        "How to read the quality check (problems are shown in bold red)\n\n" +
        $"Sharpness (edge strength): under {QualityReport.BlurryBelow:0} = blurry, {QualityReport.BlurryBelow:0} to {QualityReport.SoftBelow:0} = slightly soft, above {QualityReport.SoftBelow:0} = sharp.\n" +
        $"Brightness (0 to 255): {QualityReport.DarkBelow:0} to {QualityReport.BrightAbove:0} is normal. Under {QualityReport.DarkBelow:0} is very dark, over {QualityReport.BrightAbove:0} is very bright.\n" +
        $"Contrast (spread of tones): under {QualityReport.LowContrastBelow:0} = low contrast (flat, hazy). Under {QualityReport.BlankContrastBelow:0} means the picture is almost one flat tone.\n\n" +
        $"The limits are strict on purpose and are a rough guide made on a copy shrunk to {ImageQuality.MaxSide} px. " +
        "Fog, night shots and soft backgrounds can be flagged without being faulty.";

    /// <summary>The quality check of the photo under it: problems in bold red, then the measurements, as ImageDescriber shows them.</summary>
    private void ShowQuality(FileRow row)
    {
        PreviewQuality.Inlines.Clear();
        if (row.Quality is null)
        {
            PreviewQuality.Visibility = Visibility.Collapsed;
            return;
        }
        PreviewQuality.Visibility = Visibility.Visible;
        PreviewQuality.ToolTip = QualityHelp;
        var secondary = (System.Windows.Media.Brush)FindResource("TextFillColorSecondaryBrush");
        PreviewQuality.Inlines.Add(new System.Windows.Documents.Run("Quality: ") { Foreground = secondary });
        if (row.QualityError is { } error)
        {
            PreviewQuality.Inlines.Add(new System.Windows.Documents.Run("! not read") { FontWeight = FontWeights.Bold, Foreground = ProblemBrush });
            PreviewQuality.Inlines.Add(new System.Windows.Documents.Run($"  ({error})") { Foreground = secondary });
            return;
        }
        if (row.QualityProblems is { } problems)
            PreviewQuality.Inlines.Add(new System.Windows.Documents.Run("! " + problems)
                { FontWeight = FontWeights.Bold, Foreground = ProblemBrush });
        else
            PreviewQuality.Inlines.Add(new System.Windows.Documents.Run("good"));
        PreviewQuality.Inlines.Add(new System.Windows.Documents.Run(
            $"  ·  sharpness {row.Sharpness:N0}  ·  brightness {row.Brightness:0}/255  ·  contrast {row.Contrast:0}") { Foreground = secondary });
    }

    /// <summary>
    /// The name, date and size on one line, camera and place on the next in a quieter colour, so the eye finds the
    /// name first and nothing is cut off.
    /// </summary>
    private void ShowDetails(FileRow row)
    {
        PreviewDetails.Inlines.Clear();
        static string Join(params string?[] parts) => string.Join("  ·  ", parts.Where(p => !string.IsNullOrEmpty(p)));
        if (_selectedCount > 1)
            PreviewDetails.Inlines.Add(new System.Windows.Documents.Run($"{_selectedCount:N0} selected  ·  "));
        PreviewDetails.Inlines.Add(new System.Windows.Documents.Run(row.Name) { FontWeight = FontWeights.SemiBold });
        var first = Join(row.BestDate, row.Dimensions);
        if (first.Length > 0)
            PreviewDetails.Inlines.Add(new System.Windows.Documents.Run("  ·  " + first));
        var second = Join(row.Camera, row.Location);
        if (second.Length > 0)
        {
            PreviewDetails.Inlines.Add(new System.Windows.Documents.LineBreak());
            PreviewDetails.Inlines.Add(new System.Windows.Documents.Run(second)
                { Foreground = (System.Windows.Media.Brush)FindResource("TextFillColorSecondaryBrush") });
        }
    }

    /// <summary>A click on the photo opens it full screen.</summary>
    private void OnPreviewClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        FullscreenRequested?.Invoke();
    }

    private void OnFullscreen(object sender, RoutedEventArgs e) => FullscreenRequested?.Invoke();

    private void OnPopOut(object sender, RoutedEventArgs e) => PopOutRequested?.Invoke();
}
