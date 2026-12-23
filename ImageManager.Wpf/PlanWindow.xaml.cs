using System.IO;
using System.Windows;
using System.Windows.Threading;
using ImageManager.Core;
using Microsoft.Win32;

namespace ImageManager.Wpf;

public enum PlanMode { Copy, Move, Rename }

/// <summary>Asks where files go or what they are called, and shows what that does to each before anything happens.</summary>
public partial class PlanWindow : Window
{
    private readonly PlanMode _mode;
    private readonly IReadOnlyList<FileRow> _files;
    private readonly Settings _settings;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(350) };

    public sealed record PreviewRow(FileRow File, string Target, string Note);

    public static string SkipNote(PlanSkip skip) => skip switch
    {
        PlanSkip.AlreadyThere => "already there: skipped",
        PlanSkip.Duplicate => "duplicate: skipped",
        _ => "",
    };

    public IReadOnlyList<PlannedMove> Plan { get; private set; } = [];
    public bool SkipExisting => SkipBox.IsChecked == true;
    public bool SetDates => DatesBox.IsChecked == true;

    public PlanWindow(PlanMode mode, IReadOnlyList<FileRow> files, Settings settings)
    {
        InitializeComponent();
        _mode = mode;
        _files = files;
        _settings = settings;
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Preview();
        };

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
        Loaded += (_, _) => Preview();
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

    private void Preview()
    {
        try
        {
            if (_mode == PlanMode.Rename)
            {
                Plan = NamePatternValue is { } pattern ? FileOps.PlanRename(_files, pattern) : [];
            }
            else
            {
                var target = TargetBox.Text.Trim().Trim('"');
                if (target.Length == 0 || !Path.IsPathFullyQualified(target))
                {
                    Plan = [];
                    PreviewGrid.ItemsSource = null;
                    SummaryText.Text = "Choose the folder to " + _mode.ToString().ToLowerInvariant() + " to.";
                    OkButton.IsEnabled = false;
                    return;
                }
                Plan = FileOps.PlanTransfer(_files, target, FolderPatternBox.IsChecked == true ? FolderPatternText.Text : null, NamePatternValue,
                    skipExisting: SkipExisting);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or FormatException or NotSupportedException)
        {
            Plan = [];
            SummaryText.Text = ex.Message;
            OkButton.IsEnabled = false;
            return;
        }

        var rows = Plan.Select(p => new PreviewRow(p.File, p.Target,
            _mode == PlanMode.Rename && File.Exists(p.Target) ? "taken" : SkipNote(p.Skip))).ToList();
        PreviewGrid.ItemsSource = rows;
        var skipped = rows.Count(r => r.Note.Length > 0);
        var unchanged = _files.Count - Plan.Count;
        SummaryText.Text = $"{Plan.Count - skipped:N0} files will be {(_mode == PlanMode.Copy ? "copied" : _mode == PlanMode.Move ? "moved" : "renamed")}" +
                           (skipped > 0 ? $", {skipped:N0} skipped" : "") + (unchanged > 0 ? $", {unchanged:N0} stay as they are" : "") + ".";
        OkButton.IsEnabled = Plan.Count > skipped;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        _debounce.Stop();
        Preview();
        if (!OkButton.IsEnabled)
            return;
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
