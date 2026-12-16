using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace MetaFileIndexer.Wpf.Ui;

/// <summary>
/// The map and preview in a window of their own, maximized on another screen when there is one, so the Files list
/// can have the whole main window. Closing it docks the panel back.
/// </summary>
public sealed class PanelWindow : Window
{
    private readonly MonitorInfo? _monitor;

    public FilePanel Panel { get; } = new() { Margin = new Thickness(12), Wide = true };

    /// <param name="owner">The main window; the panel goes to a screen it is not on.</param>
    /// <param name="preferredMonitor">The screen used last time, if it is still there.</param>
    public PanelWindow(Window owner, string? preferredMonitor)
    {
        Owner = owner;
        Title = "Meta File Indexer – map and preview";
        Icon = owner.Icon;
        Content = Panel;
        FontSize = owner.FontSize;
        ShowInTaskbar = true;

        var main = Monitors.ForWindow(owner);
        var others = Monitors.GetAll().Where(m => m.DeviceName != main?.DeviceName).ToList();
        _monitor = others.FirstOrDefault(m => m.DeviceName == preferredMonitor) ?? others.FirstOrDefault();
        if (_monitor is { } monitor)
        {
            // Start inside the other screen (in screen pixels); SourceInitialized moves it there exactly, Loaded maximizes it.
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = 800; Height = 600;
            SourceInitialized += (_, _) =>
            {
                var b = monitor.Bounds;
                SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, b.X + 40, b.Y + 40, Math.Min(1200, b.Width - 80), Math.Min(900, b.Height - 80),
                    0x0004 /* NOZORDER */);
            };
            Loaded += (_, _) => WindowState = WindowState.Maximized;
        }
        else
        {
            // One screen: a window beside the main one, to place as wanted.
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Width = 900; Height = 760;
        }
        // Esc docks the panel back; R/L rotate and F11 opens full screen (the panel handles those).
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
        Activated += (_, _) => Panel.Focus();
    }

    /// <summary>The screen the window is on now, to open it there next time.</summary>
    public string? MonitorName => Monitors.ForWindow(this)?.DeviceName ?? _monitor?.DeviceName;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
