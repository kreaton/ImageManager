using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ImageOrganizer.Wpf.Ui;

/// <summary>
/// A lower and an upper limit for a measurement, on a slider with two handles and in a box at each end. The boxes are what
/// counts; a handle at its end of the slider, or an empty box, is no limit.
/// </summary>
public partial class MeasureRange : UserControl
{
    private bool _filling;

    public MeasureRange() => InitializeComponent();

    /// <summary>A limit was changed, by hand or by <see cref="Set"/>.</summary>
    public event EventHandler? Changed;

    public string Caption
    {
        get => CaptionText.Text;
        set
        {
            CaptionText.Text = value;
            foreach (var (part, name) in new (DependencyObject, string)[] { (MinBox, "at least"), (MinThumb, "at least"), (MaxBox, "at most"), (MaxThumb, "at most") })
                AutomationProperties.SetName(part, $"{value} {name}");
        }
    }

    public string Hint
    {
        get => HintText.Text;
        set => HintText.Text = value;
    }

    /// <summary>The value at the right end of the slider. Higher ones can be typed.</summary>
    public double Maximum { get; set; } = 255;

    /// <summary>What the slider rounds to.</summary>
    public double Step { get; set; } = 1;

    /// <summary>1 for an even scale; higher gives the low values more room.</summary>
    public double Curve { get; set; } = 1;

    public double? Min => Limits.Min;
    public double? Max => Limits.Max;

    /// <summary>The limits, the lower one first also when they were typed the other way around.</summary>
    private (double? Min, double? Max) Limits =>
        (Parse(MinBox.Text), Parse(MaxBox.Text)) is var (min, max) && min > max ? (max, min) : (min, max);

    public void Set(double? min, double? max)
    {
        _filling = true;
        MinBox.Text = Show(min);
        MaxBox.Text = Show(max);
        _filling = false;
        PlaceThumbs();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string Show(double? value) => value?.ToString("0.##", CultureInfo.CurrentCulture) ?? "";

    private static double? Parse(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) && value is >= 0 and < 1e9 ? value : null;

    private double PositionOf(double value) => Math.Pow(Math.Clamp(value / Maximum, 0, 1), 1 / Curve);

    private double ValueAt(double position) => Math.Round(Maximum * Math.Pow(Math.Clamp(position, 0, 1), Curve) / Step) * Step;

    private void PlaceThumbs()
    {
        var width = Rail.ActualWidth;
        var low = PositionOf(Min ?? 0) * width;
        var high = PositionOf(Max ?? Maximum) * width;
        Line.Width = width;
        Canvas.SetLeft(Chosen, low);
        Chosen.Width = Math.Max(0, high - low);
        Canvas.SetLeft(MinThumb, low - MinThumb.Width / 2);
        Canvas.SetLeft(MaxThumb, high - MaxThumb.Width / 2);
    }

    /// <summary>Moves a handle to a value, but not past the other one.</summary>
    private void Move(Thumb thumb, double value)
    {
        // The one moved last lies on top, so two handles at the same end can always be parted again.
        Panel.SetZIndex(MinThumb, thumb == MinThumb ? 1 : 0);
        Panel.SetZIndex(MaxThumb, thumb == MaxThumb ? 1 : 0);
        if (thumb == MinThumb)
        {
            value = Math.Clamp(value, 0, Max ?? Maximum);
            Set(value <= 0 ? null : value, Max);
        }
        else
        {
            value = Math.Max(value, Min ?? 0);
            Set(Min, value >= Maximum ? null : value);
        }
    }

    private double MousePosition(MouseEventArgs? e = null) =>
        (e?.GetPosition(Rail) ?? Mouse.GetPosition(Rail)).X / Math.Max(1, Rail.ActualWidth);

    private void OnDrag(object sender, DragDeltaEventArgs e) => Move((Thumb)sender, ValueAt(MousePosition()));

    /// <summary>A click beside the handles brings the nearest one there.</summary>
    private void OnRailMouseDown(object sender, MouseButtonEventArgs e)
    {
        var position = MousePosition(e);
        var low = PositionOf(Min ?? 0);
        var high = PositionOf(Max ?? Maximum);
        var nearest = Math.Abs(position - low) < Math.Abs(position - high) || (low == high && position < low) ? MinThumb : MaxThumb;
        Move(nearest, ValueAt(position));
        nearest.Focus();
        e.Handled = true;
    }

    private void OnThumbKeyDown(object sender, KeyEventArgs e)
    {
        var thumb = (Thumb)sender;
        var value = thumb == MinThumb ? Min ?? 0 : Max ?? Maximum;
        var step = Step * (Keyboard.Modifiers == ModifierKeys.Control ? 10 : 1);
        double? target = e.Key switch
        {
            Key.Left or Key.Down => value - step,
            Key.Right or Key.Up => value + step,
            Key.Home => 0,
            Key.End => Maximum,
            _ => null,
        };
        if (target is not { } to)
            return;
        e.Handled = true;
        Move(thumb, to);
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_filling)
            return;
        PlaceThumbs();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnRailSizeChanged(object sender, SizeChangedEventArgs e) => PlaceThumbs();
}
