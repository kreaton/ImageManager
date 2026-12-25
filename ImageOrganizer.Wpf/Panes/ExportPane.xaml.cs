using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ImageOrganizer.Core;
using ImageOrganizer.Wpf.Ui;
using Microsoft.Win32;

namespace ImageOrganizer.Wpf.Panes;

/// <summary>
/// The Export pane: every image (or every file of the kinds chosen) in the database copied or moved to an output
/// folder, into folders made from a pattern such as <c>{yyyy}\{mm}</c> or <c>{camera}\{contents}\{yyyy}\{mm}</c>, and with
/// names made from another, such as <c>[{location} - ]{name}</c>.
/// </summary>
public partial class ExportPane : UserControl
{
    /// <summary>Null until <see cref="Attach"/>: the controls raise events while they are being made and filled.</summary>
    private IWorkspace? _workspace;

    /// <summary>The plan listed; null when there is none, or the database changed since.</summary>
    private ExportPlan? _plan;

    public ExportPane() => InitializeComponent();

    /// <summary>Connects the pane to its window and fills it from the settings.</summary>
    public void Attach(IWorkspace workspace)
    {
        var settings = workspace.Settings;
        OutputBox.Text = settings.ExportFolder ?? "";
        FoldersBox.Text = settings.ExportPattern;
        NamesBox.Text = settings.ExportNamePattern;
        FileDate.IsChecked = settings.ExportUseFileDate;
        BestDate.IsChecked = !settings.ExportUseFileDate;
        FilesBox.SelectedValue = Enum.IsDefined(settings.ExportFiles) ? settings.ExportFiles : ExportFiles.Images;
        MoveBox.IsChecked = settings.ExportMove;
        SkipExistingBox.IsChecked = settings.ExportSkipExisting;
        SkipDuplicatesBox.IsChecked = settings.ExportSkipDuplicates;
        SetDatesBox.IsChecked = settings.ExportSetDates;
        SkipCloudBox.IsChecked = settings.ExportSkipCloud;
        PatternHelp.Text = "Tokens: " + NamePattern.Help + ". {yyyy} {mm} {dd} {yyyymmdd} and {date:format} take the date chosen below. " +
                           "A file without a value gets a word such as nodate, nolocation or nocamera; a part in [ ] is left out instead, as in [{location} - ]{name}. A name that is taken gets _1, _2 and so on.";
        _workspace = workspace;
        ShowVerb();
        IsVisibleChanged += (_, _) => ShowIfChanged();
    }

    /// <summary>Puts the choices in the settings, without saving them to disk.</summary>
    public void KeepSettings()
    {
        if (_workspace?.Settings is not { } settings)
            return;
        settings.ExportFolder = OutputFolder;
        settings.ExportPattern = FoldersBox.Text;
        settings.ExportNamePattern = NamesBox.Text;
        settings.ExportUseFileDate = FileDate.IsChecked == true;
        settings.ExportFiles = ChosenFiles;
        settings.ExportMove = MoveBox.IsChecked == true;
        settings.ExportSkipExisting = SkipExistingBox.IsChecked == true;
        settings.ExportSkipDuplicates = SkipDuplicatesBox.IsChecked == true;
        settings.ExportSetDates = SetDatesBox.IsChecked == true;
        settings.ExportSkipCloud = SkipCloudBox.IsChecked == true;
    }

    /// <summary>Empties the list, whose files are from another database.</summary>
    public void Clear()
    {
        _plan = null;
        PlanGrid.ItemsSource = null;
        StatusText.Text = "";
    }

    /// <summary>The database changed, so an export has to plan again. The list stays as a record of the last one.</summary>
    public void ForgetPlan() => _plan = null;

    /// <summary>
    /// Says so when the plan listed isn't what an export would do now, which can depend on the Files pane. It doesn't plan
    /// again by itself: that can read many files, to find duplicates.
    /// </summary>
    private void ShowIfChanged()
    {
        if (_workspace is not null && _plan is not null && _plan.Request != CurrentRequest(_workspace))
            StatusText.Text = "Changed: Preview shows the new plan.";
    }

    private string OutputFolder => OutputBox.Text.Trim().Trim('"');

    private ExportFiles ChosenFiles => FilesBox.SelectedValue is ExportFiles files ? files : ExportFiles.Images;

    private ExportRequest CurrentRequest(IWorkspace workspace) => new(workspace.Database, OutputFolder)
    {
        Folders = FoldersBox.Text.Trim(),
        // {name} alone, or nothing, keeps the names as they are.
        Names = NamesBox.Text.Trim() is { Length: > 0 } names && names != "{name}" ? names : null,
        Dates = FileDate.IsChecked == true ? PatternDate.File : PatternDate.Best,
        Files = ChosenFiles,
        Filter = ChosenFiles == ExportFiles.Matching ? workspace.Filter : new FileFilter(),
        Move = MoveBox.IsChecked == true,
        SkipCloudFiles = SkipCloudBox.IsChecked == true,
        SkipExisting = SkipExistingBox.IsChecked == true,
        SkipDuplicates = SkipDuplicatesBox.IsChecked == true,
    };

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_workspace is null)
            return;
        ShowIfChanged();
        ShowVerb();
    }

    private void ShowVerb() => ExportButton.Content = MoveBox.IsChecked == true ? "Move" : "Export";

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Output folder" };
        if (Directory.Exists(OutputFolder))
            dialog.InitialDirectory = OutputFolder;
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            OutputBox.Text = dialog.FolderName;
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlanGrid.SelectedItem is PlanRow row)
            Shell.Open(row.File.Path);
    }

    private async void OnPreview(object sender, RoutedEventArgs e)
    {
        if (_workspace is { } workspace)
            await MakePlan(workspace);
    }

    /// <summary>Finds the files and where each goes, and lists them. Null when there is nothing to do or the input is wrong.</summary>
    private async Task<ExportPlan?> MakePlan(IWorkspace workspace)
    {
        if (!workspace.HasDatabase)
        {
            StatusText.Text = "There is no database open: choose a folder on the Scan tab first.";
            return null;
        }
        var request = CurrentRequest(workspace);
        if (!Path.IsPathFullyQualified(request.OutputFolder))
        {
            StatusText.Text = "Choose the output folder.";
            return null;
        }
        KeepSettings();
        workspace.Settings.Save();

        StatusText.Text = "Planning...";
        try
        {
            var (plan, rows) = await Task.Run(() =>
            {
                var made = ExportPlan.Make(request);
                return (made, PlanRow.For(made));
            });
            if (request.DatabasePath != workspace.Database)
                return null; // another one was opened meanwhile
            if (request != CurrentRequest(workspace))
            {
                StatusText.Text = "Changed while planning: Preview shows the new plan.";
                return null;
            }
            _plan = plan;
            PlanGrid.ItemsSource = rows;
            StatusText.Text = Describe(plan);
            return plan.Count > 0 ? plan : null;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or ArgumentException
                                       or IOException or FormatException or NotSupportedException)
        {
            Clear();
            StatusText.Text = "Can't plan the export: " + ex.Message;
            return null;
        }
    }

    private static string Describe(ExportPlan plan) =>
        FilesFilterChoice.Among(plan.Request.Filter) +
        $"{plan.Count:N0} files ({Format.Bytes(plan.Size)}) will be {(plan.Request.Move ? "moved" : "copied")}" +
        (plan.AlreadyThere > 0 ? $", {plan.AlreadyThere:N0} already there" : "") +
        (plan.Duplicates > 0 ? $", {plan.Duplicates:N0} duplicate{(plan.Duplicates == 1 ? "" : "s")} skipped" : "") +
        (plan.CloudFiles > 0 ? $", {plan.CloudFiles:N0} online-only files left out" : "") + "." +
        (plan.Request is { SkipExisting: true, Names: { } names } && NamePattern.HasCounter(names)
            ? " With {n} a file can get another number next time, and is then exported again." : "");

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        if (_workspace is not { } workspace)
            return;
        var plan = _plan;
        if (plan is null || plan.Count == 0 || plan.Request != CurrentRequest(workspace))
            plan = await MakePlan(workspace);
        if (plan is null)
            return;

        var request = plan.Request;
        var setDates = !request.Move && SetDatesBox.IsChecked == true;
        if (!workspace.Confirm($"{(request.Move ? "Move" : "Copy")} {plan.Count:N0} files ({Format.Bytes(plan.Size)}) to {request.OutputFolder}?" +
                               (request.Move ? "\n\nMoved files leave their folders; files moved out of every scanned folder leave the database." : ""),
                request.Move ? MessageBoxImage.Warning : MessageBoxImage.Question))
            return;
        KeepSettings();
        workspace.Settings.Save();

        OperationResult? result = null;
        var progress = workspace.FileProgress(request.Move ? "Moving" : "Copying");
        if (!await workspace.RunBusy("Exporting...", async token => result = await Task.Run(() =>
                FileOps.Transfer(request.DatabasePath, plan.Files, request.Move, request.SkipExisting, setDates, progress, token))))
            return;
        var verb = request.Move ? "moved" : "copied";
        workspace.LogResult("Export", result!, verb);
        StatusText.Text = $"Export to {request.OutputFolder}: {result!.Summary(verb)}" + (result.Failed.Count > 0 ? " (see the Log tab)" : "");
        workspace.DatabaseChanged(moved: request.Move ? plan.Files.Select(f => f.File).ToList() : null);
    }
}
