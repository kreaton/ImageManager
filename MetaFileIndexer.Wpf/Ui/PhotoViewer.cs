using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MetaFileIndexer.Core;

namespace MetaFileIndexer.Wpf.Ui;

/// <summary>
/// Borderless full-screen photo viewer on a chosen monitor, ported from GeoLookup.
/// Keys: ←/→ (or PgUp/PgDn, wheel) previous/next · Home/End · R rotate right · L rotate left · I info · Esc close.
/// Rotation is for viewing only; the file is not changed.
/// </summary>
public sealed class PhotoViewer : Window
{
    private readonly IReadOnlyList<FileRow> _items;
    private readonly MonitorInfo _monitor;
    private readonly bool _readCloudFiles;
    private readonly Action<FileRow>? _onShow;
    private readonly Dictionary<string, int> _rotation = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BitmapSource?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private int _index;
    private int _loadVersion;

    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly RotateTransform _rotate = new();
    private readonly TextBlock _info = new() { Foreground = Brushes.White, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _message = new() { Foreground = Brushes.Gray, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
    private readonly Border _bar;
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };

    public PhotoViewer(IReadOnlyList<FileRow> items, int startIndex, MonitorInfo monitor, bool readCloudFiles, Action<FileRow>? onShow)
    {
        _items = items;
        _index = Math.Clamp(startIndex, 0, items.Count - 1);
        _monitor = monitor;
        _readCloudFiles = readCloudFiles;
        _onShow = onShow;

        Title = "Meta File Indexer – photo";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = true;
        // Start inside the target monitor (in screen pixels); SourceInitialized/Loaded then fill it.
        Left = monitor.Bounds.X; Top = monitor.Bounds.Y; Width = 400; Height = 300;

        _image.LayoutTransform = _rotate;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
        buttons.Children.Add(BarButton("⟲", "Rotate left (L)", () => Rotate(-90)));
        buttons.Children.Add(BarButton("⟳", "Rotate right (R)", () => Rotate(90)));
        buttons.Children.Add(BarButton("◀", "Previous (←)", () => Go(-1)));
        buttons.Children.Add(BarButton("▶", "Next (→)", () => Go(1)));
        buttons.Children.Add(BarButton("✕", "Close (Esc)", Close));

        var barGrid = new Grid();
        barGrid.ColumnDefinitions.Add(new ColumnDefinition());
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.Children.Add(_info);
        Grid.SetColumn(buttons, 1);
        barGrid.Children.Add(buttons);
        _bar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)),
            Padding = new Thickness(16, 8, 16, 8),
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = barGrid,
        };

        var root = new Grid();
        root.Children.Add(_image);
        root.Children.Add(_message);
        root.Children.Add(_bar);
        Content = root;

        SourceInitialized += (_, _) => MoveToMonitor();
        Loaded += (_, _) => { WindowState = WindowState.Maximized; Show(_index); ShowBar(); };
        KeyDown += OnKey;
        MouseWheel += (_, e) => Go(e.Delta > 0 ? -1 : 1);
        MouseMove += (_, _) => ShowBar();
        MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left) Close(); };
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); _bar.Visibility = Visibility.Collapsed; Cursor = Cursors.None; };
    }

    private static Button BarButton(string text, string tip, Action action)
    {
        var b = new Button
        {
            Content = text, ToolTip = tip, FontSize = 18, MinWidth = 42, Margin = new Thickness(4, 0, 0, 0),
            Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
            BorderThickness = new Thickness(0), Focusable = false, Cursor = Cursors.Hand,
        };
        b.Click += (_, _) => action();
        return b;
    }

    private void MoveToMonitor()
    {
        var b = _monitor.Bounds;
        var hwnd = new WindowInteropHelper(this).Handle;
        SetWindowPos(hwnd, IntPtr.Zero, b.X, b.Y, b.Width, b.Height, 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
    }

    private void ShowBar()
    {
        _bar.Visibility = Visibility.Visible;
        Cursor = null;
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape or Key.F11: Close(); break;
            case Key.Left or Key.PageUp or Key.Back or Key.Up: Go(-1); break;
            case Key.Right or Key.PageDown or Key.Space or Key.Down: Go(1); break;
            case Key.Home: Show(0); break;
            case Key.End: Show(_items.Count - 1); break;
            case Key.R when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift): Rotate(-90); break;
            case Key.R: Rotate(90); break;
            case Key.L: Rotate(-90); break;
            case Key.I: ShowBar(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Go(int delta)
    {
        int next = _index + delta;
        if (next >= 0 && next < _items.Count) Show(next);
    }

    private void Rotate(int degrees)
    {
        var path = _items[_index].Path;
        int r = ((_rotation.GetValueOrDefault(path) + degrees) % 360 + 360) % 360;
        _rotation[path] = r;
        _rotate.Angle = r;
        UpdateInfo();
    }

    /// <summary>Opening an online-only cloud file makes the provider download it, so that is left to the setting.</summary>
    private BitmapSource? Load(FileRow row, int maxSize) =>
        row.IsCloudFile && !_readCloudFiles ? null : ImageLoader.Load(row.Path, maxSize);

    private async void Show(int index)
    {
        _index = index;
        var item = _items[index];
        _rotate.Angle = _rotation.GetValueOrDefault(item.Path);
        UpdateInfo();
        _onShow?.Invoke(item);

        int version = ++_loadVersion;
        int maxSize = Math.Max(_monitor.Bounds.Width, _monitor.Bounds.Height);
        if (!_cache.TryGetValue(item.Path, out var bmp))
        {
            _image.Source = null;
            _message.Text = "Loading…";
            bmp = await Task.Run(() => Load(item, maxSize));
            Remember(item.Path, bmp);
            if (version != _loadVersion) return;
        }
        _image.Source = bmp;
        _message.Text = bmp is not null ? ""
            : item.IsCloudFile && !_readCloudFiles ? $"{item.Name} is online-only.\nTick \"Read cloud files\" on the Scan tab to let the viewer download it."
            : $"Can't display {item.Name}\n(HEIC needs the \"HEIF Image Extensions\" from Microsoft Store)";

        // Preload the neighbours so stepping through is instant.
        foreach (int n in new[] { index + 1, index - 1 })
        {
            if (n < 0 || n >= _items.Count || _cache.ContainsKey(_items[n].Path)) continue;
            var row = _items[n];
            var pre = await Task.Run(() => Load(row, maxSize));
            Remember(row.Path, pre);
        }
    }

    private void Remember(string path, BitmapSource? bmp)
    {
        if (_cache.Count > 6) // keep memory bounded: drop everything not next to the current photo
        {
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = Math.Max(0, _index - 1); i <= Math.Min(_items.Count - 1, _index + 1); i++) keep.Add(_items[i].Path);
            foreach (var k in _cache.Keys.Where(k => !keep.Contains(k)).ToList()) _cache.Remove(k);
        }
        _cache[path] = bmp;
    }

    private void UpdateInfo()
    {
        var p = _items[_index];
        var parts = new List<string> { $"{_index + 1} / {_items.Count}", p.Name };
        if (p.BestDate is not null) parts.Add(p.BestDate);
        if (p.Location is { } location) parts.Add(location);
        if (p.Camera is { } camera) parts.Add(camera);
        int r = _rotation.GetValueOrDefault(p.Path);
        if (r != 0) parts.Add($"rotated {r}°");
        _info.Text = string.Join("   ·   ", parts);
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
