using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageOrganizer.Core;

namespace ImageOrganizer.Wpf.Ui;

/// <summary>
/// The Quality criterion: a drop-down that says in a few words what is chosen, with presets, a tick box for each label of
/// the quality check and a slider for each measurement.
/// </summary>
public partial class QualityBox : UserControl
{
    private static readonly (string Name, string Tip, QualityFilter Filter)[] PresetChoices =
    [
        ("Good", "Nothing wrong was found", new() { Labels = QualityLabels.Good }),
        ("Sharpest", "Good, and sharpness 1000 or more", new() { Labels = QualityLabels.Good, MinSharpness = 1000 }),
        ("Any problem", "Everything the check flagged, or couldn't read", new() { Labels = QualityLabels.AnyProblem }),
        ("Blurry", $"Sharpness under {QualityReport.BlurryBelow:0}", new() { Labels = QualityLabels.Blurry }),
        ("Very blurry", "Sharpness 50 or less", new() { MaxSharpness = 50 }),
        ("Too dark or bright", "Under- or overexposed", new() { Labels = QualityLabels.Dark | QualityLabels.Bright }),
        ("Flat or blank", "Low contrast, or nearly one tone", new() { Labels = QualityLabels.LowContrast | QualityLabels.Blank }),
        ("Damaged", "The decoder warned, or couldn't read the photo", new() { Labels = QualityLabels.Damaged | QualityLabels.NotRead }),
    ];

    private static readonly Dictionary<QualityLabels, string> Tips = new()
    {
        [QualityLabels.Good] = "Checked, and nothing wrong was found",
        [QualityLabels.Soft] = $"Sharpness {QualityReport.BlurryBelow:0} to {QualityReport.SoftBelow:0}",
        [QualityLabels.Blurry] = $"Sharpness under {QualityReport.BlurryBelow:0}",
        [QualityLabels.Dark] = $"Brightness under {QualityReport.DarkBelow:0}",
        [QualityLabels.Bright] = $"Brightness over {QualityReport.BrightAbove:0}",
        [QualityLabels.LowContrast] = $"Contrast under {QualityReport.LowContrastBelow:0}: flat, hazy or washed out",
        [QualityLabels.Blank] = "Nearly one flat tone",
        [QualityLabels.Damaged] = "The decoder gave warnings",
        [QualityLabels.NotRead] = "The photo couldn't be decoded",
    };

    private bool _filling;

    public QualityBox()
    {
        InitializeComponent();
        Sharpness.Hint = $"Under {QualityReport.BlurryBelow:0} is blurry, under {QualityReport.SoftBelow:0} slightly soft";
        Brightness.Hint = $"Under {QualityReport.DarkBelow:0} is very dark, over {QualityReport.BrightAbove:0} very bright";
        Contrast.Hint = $"Under {QualityReport.LowContrastBelow:0} is flat, under {QualityReport.BlankContrastBelow:0} nearly one tone";
        foreach (var (name, tip, filter) in PresetChoices)
        {
            var button = new Button { Content = name, ToolTip = tip, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 4, 10, 5) };
            button.Click += (_, _) => Filter = filter;
            Presets.Children.Add(button);
        }
        foreach (var (label, text) in QualityFilter.Names)
        {
            var box = new CheckBox { Content = char.ToUpperInvariant(text[0]) + text[1..], Tag = label, ToolTip = Tips[label] };
            box.Click += (_, _) => OnChanged();
            Labels.Children.Add(box);
        }
        foreach (var range in new[] { Sharpness, Brightness, Contrast })
            range.Changed += (_, _) => OnChanged();
        OnChanged();
    }

    /// <summary>Something else was chosen, or the list was opened: time to call <see cref="ShowCount"/>.</summary>
    public event EventHandler? CountWanted;

    /// <summary>Search was chosen, or Enter pressed.</summary>
    public event EventHandler? SearchWanted;

    public bool IsOpen => List.IsOpen;

    /// <summary>What is chosen; null when quality doesn't matter.</summary>
    public QualityFilter? Filter
    {
        get
        {
            var filter = new QualityFilter
            {
                Labels = Labels.Children.OfType<CheckBox>().Where(b => b.IsChecked == true)
                    .Aggregate(QualityLabels.None, (all, box) => all | (QualityLabels)box.Tag),
                MinSharpness = Sharpness.Min,
                MaxSharpness = Sharpness.Max,
                MinBrightness = Brightness.Min,
                MaxBrightness = Brightness.Max,
                MinContrast = Contrast.Min,
                MaxContrast = Contrast.Max,
            };
            return filter.IsEmpty ? null : filter;
        }
        set
        {
            var filter = value ?? new QualityFilter();
            _filling = true;
            foreach (var box in Labels.Children.OfType<CheckBox>())
                box.IsChecked = filter.Labels.HasFlag((QualityLabels)box.Tag);
            Sharpness.Set(filter.MinSharpness, filter.MaxSharpness);
            Brightness.Set(filter.MinBrightness, filter.MaxBrightness);
            Contrast.Set(filter.MinContrast, filter.MaxContrast);
            _filling = false;
            OnChanged();
        }
    }

    /// <summary>Says how many files fit, beside the Search button.</summary>
    public void ShowCount(string text) => CountText.Text = text;

    private void OnChanged()
    {
        if (_filling)
            return;
        var filter = Filter;
        Summary.Text = (filter ?? new QualityFilter()).ToString();
        OpenButton.ToolTip = filter is null
            ? "The quality check made while scanning: blurry, dark, damaged and so on, or limits for sharpness, brightness and contrast"
            : Summary.Text;
        CountWanted?.Invoke(this, EventArgs.Empty);
    }

    private void OnReset(object sender, RoutedEventArgs e) => Filter = null;

    private void OnSearch(object sender, RoutedEventArgs e) => Search();

    private void Search()
    {
        List.IsOpen = false;
        SearchWanted?.Invoke(this, EventArgs.Empty);
    }

    private void OnOpen(object sender, RoutedEventArgs e) => List.IsOpen = true;

    private void OnListOpened(object? sender, EventArgs e)
    {
        OpenButton.IsHitTestVisible = false;
        CountText.Text = "";
        Presets.Children[0].Focus();
        CountWanted?.Invoke(this, EventArgs.Empty);
    }

    private void OnListClosed(object? sender, EventArgs e)
    {
        OpenButton.IsHitTestVisible = true;
        if (Keyboard.FocusedElement is null || List.IsKeyboardFocusWithin)
            OpenButton.Focus();
    }

    /// <summary>Down and F4 open the list, as in a drop-down.</summary>
    private void OnButtonKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.F4) && !(e.Key == Key.System && e.SystemKey == Key.Down))
            return;
        e.Handled = true;
        List.IsOpen = true;
    }

    /// <summary>Esc and F4 close the list. Enter searches, except on a button, which it presses.</summary>
    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.F4)
        {
            e.Handled = true;
            List.IsOpen = false;
        }
        else if (e.Key == Key.Enter && e.OriginalSource is not Button)
        {
            e.Handled = true;
            Search();
        }
    }
}
