using System.IO;
using System.Windows;
using System.Windows.Threading;
using ImageOrganizer.Core;
using ImageOrganizer.Wpf.Ui;
using Microsoft.Win32;

namespace ImageOrganizer.Wpf;

public enum PlanMode { Copy, Move, Rename }

/// <summary>Asks where files go or what they are called, and shows what that does to each before anything happens.</summary>
public partial class PlanWindow : Window
{
    private readonly PlanMode _mode;
    private readonly IReadOnlyList<FileRow> _files;
    private readonly Settings _settings;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(350) };

    /// <summary>What was typed and ticked that a plan depends on.</summary>
    private sealed record Choices(string Target, string? Folders, string? Names, bool SkipExisting);

    /// <summary>The plan that was confirmed, once the dialog is closed with OK.</summary>
    public FilePlan? Plan { get; private set; }
    public bool SkipExisting => SkipBox.IsChecked == true;
    public bool SetDates => DatesBox.IsChecked == true;

    public PlanWindow(PlanMode mode, IReadOnlyList<FileRow> files, Settings settings)
    {
        InitializeComponent();
        _mode = mode;
        _files = files;
        _settings = settings;
        _debounce.Tick += async (_, _) => await MakePlan();

        Title = $"{mode} {files.Count:N0} file{(files.Count == 1 ? "" : "s")}";
        OkButton.Content = mode.ToString();
        PatternHelp.Text = "Tokens: " + NamePattern.Help + ". A part in [ ] is left out when a token in it has no value, as in [{place} ]{name}. The date is the best date; formats as in .NET, such as yyyy-MM-dd HH.mm.ss. " +
                           "Without {ext} a new name keeps its extension. A name that is taken gets _1, _2 and so on.";
        TargetBox.Text = settings.LastTargetFolder ?? "";
        FolderPatternText.Text = settings.FolderPattern;
        NamePatternText.Text = settings.RenamePattern;
        DatesBox.IsChecked = settings.SetDatesOnCopy;

        if (mode == PlanMode.Rename)
        {
            TargetLabel.Visibility = TargetBox.Visibility = BrowseButton.Visibility = Visibility.Collapsed;
            FolderPatternBox.Visibility = FolderPatternText.Visibility = Visibility.Collapsed;
            SkipBox.Visibility = DatesBox.Visibility = Visibility.Collapsed;
            NamePatternBox.IsChecked = true;
            NamePatternBox.IsEnabled = false;
        }
        else
        {
            FolderPatternBox.IsChecked = true;
            if (mode == PlanMode.Move)
                DatesBox.Visibility = Visibility.Collapsed;
        }
        Loaded += async (_, _) => await MakePlan();
        Closed += (_, _) => _debounce.Stop();
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        _debounce.Stop();
        _debounce.Start();
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = $"{_mode} to" };
        if (Directory.Exists(TargetBox.Text))
            dialog.InitialDirectory = TargetBox.Text;
        if (dialog.ShowDialog(this) == true)
            TargetBox.Text = dialog.FolderName;
    }

    private string? NamePatternValue => NamePatternBox.IsChecked == true && !string.IsNullOrWhiteSpace(NamePatternText.Text) ? NamePatternText.Text.Trim() : null;

    private Choices CurrentChoices() => new(TargetBox.Text.Trim().Trim('"'),
        FolderPatternBox.IsChecked == true ? FolderPatternText.Text : null, NamePatternValue, SkipExisting);

    /// <summary>
    /// Plans in the background, since it looks at the disk for every file, and lists the result. Null when there is
    /// nothing to do, the input is wrong, or it changed meanwhile (it is then planned again).
    /// </summary>
    private async Task<FilePlan?> MakePlan()
    {
        _debounce.Stop();
        OkButton.IsEnabled = false;
        var choices = CurrentChoices();
        if (_mode != PlanMode.Rename && !Path.IsPathFullyQualified(choices.Target))
        {
            PreviewGrid.ItemsSource = null;
            SummaryText.Text = "Choose the folder to " + _mode.ToString().ToLowerInvariant() + " to.";
            return null;
        }
        try
        {
            var (plan, rows) = await Task.Run(() =>
            {
                var made = _mode == PlanMode.Rename
                    ? FilePlan.Rename(_files, choices.Names)
                    : FilePlan.Transfer(_files, choices.Target, choices.Folders, choices.Names, choices.SkipExisting);
                return (made, PlanRow.For(made));
            });
            if (choices != CurrentChoices())
                return null;
            PreviewGrid.ItemsSource = rows;
            SummaryText.Text = $"{plan.Count:N0} files will be {(_mode == PlanMode.Copy ? "copied" : _mode == PlanMode.Move ? "moved" : "renamed")}" +
                               (plan.AlreadyThere > 0 ? $", {plan.AlreadyThere:N0} skipped" : "") +
                               (plan.Unchanged > 0 ? $", {plan.Unchanged:N0} stay as they are" : "") + ".";
            OkButton.IsEnabled = plan.Count > 0;
            return plan.Count > 0 ? plan : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or FormatException or NotSupportedException)
        {
            if (choices == CurrentChoices())
                SummaryText.Text = ex.Message;
            return null;
        }
    }

    private async void OnOk(object sender, RoutedEventArgs e)
    {
        // Again, since files may have changed on disk since the list was made.
        if (await MakePlan() is not { } plan || !IsVisible)
            return;
        Plan = plan;
        if (_mode != PlanMode.Rename)
        {
            _settings.LastTargetFolder = TargetBox.Text.Trim().Trim('"');
            if (FolderPatternBox.IsChecked == true)
                _settings.FolderPattern = FolderPatternText.Text;
            _settings.SetDatesOnCopy = DatesBox.IsChecked == true;
        }
        if (NamePatternValue is { } pattern)
            _settings.RenamePattern = pattern;
        DialogResult = true;
    }
}
