using System.IO;
using System.Windows;
using System.Windows.Controls;
using ImageManager.Core;
using Microsoft.Win32;

namespace ImageManager.Wpf;

/// <summary>
/// The Export tab: every image (or every file of the kinds chosen) in the database copied or moved to an output
/// folder, into folders made from a pattern such as <c>{yyyy}\{mm}</c> or <c>{camera}\{contents}\{yyyy}\{mm}</c>, and with
/// names made from another, such as <c>[{location} - ]{name}</c>.
/// </summary>
public partial class MainWindow
{
    private IReadOnlyList<PlannedMove> _exportPlan = [];
    /// <summary>What the plan was made for; null when there is no plan, or the database changed since.</summary>
    private ExportRequest? _exportPlanFor;

    /// <summary>Everything a plan depends on, the criteria on the Files tab included. Two that are equal give the same plan.</summary>
    private sealed record ExportRequest(string Database, string Target, string Pattern, string? Names, PatternDate Dates, int Kinds,
        FileFilter Filter, bool Move, bool SkipCloud, bool SkipExisting, bool SkipDuplicates);

    private ExportRequest CurrentExport() => new(_loadedDatabase, ExportFolderText, ExportPatternBox.Text.Trim(), ExportNamePattern,
        ExportFileDate.IsChecked == true ? PatternDate.File : PatternDate.Best, ExportKindsBox.SelectedIndex,
        ExportKindsBox.SelectedIndex == 3 ? CurrentFilter() : new FileFilter(), ExportMove.IsChecked == true,
        ExportSkipCloud.IsChecked == true, ExportSkipExisting.IsChecked == true, ExportSkipDuplicates.IsChecked == true);

    private void InitExport()
    {
        ExportFolderBox.Text = _settings.ExportFolder ?? "";
        ExportPatternBox.Text = _settings.ExportPattern;
        ExportNameBox.Text = _settings.ExportNamePattern;
        ExportFileDate.IsChecked = _settings.ExportUseFileDate;
        ExportBestDate.IsChecked = !_settings.ExportUseFileDate;
        ExportKindsBox.SelectedIndex = Math.Clamp(_settings.ExportFiles, 0, 4);
        ExportMove.IsChecked = _settings.ExportMove;
        ExportSkipExisting.IsChecked = _settings.ExportSkipExisting;
        ExportSkipDuplicates.IsChecked = _settings.ExportSkipDuplicates;
        ExportSetDates.IsChecked = _settings.ExportSetDates;
        ExportSkipCloud.IsChecked = _settings.ExportSkipCloud;
        ExportPatternHelp.Text = "Tokens: " + NamePattern.Help + ". {yyyy} {mm} {dd} {yyyymmdd} and {date:format} take the date chosen below. " +
                                 "A file without a value gets a word such as nodate, nolocation or nocamera; a part in [ ] is left out instead, as in [{location} - ]{name}. A name that is taken gets _1, _2 and so on.";
    }

    private void SaveExportSettings()
    {
        _settings.ExportFolder = ExportFolderText;
        _settings.ExportPattern = ExportPatternBox.Text;
        _settings.ExportNamePattern = ExportNameBox.Text;
        _settings.ExportUseFileDate = ExportFileDate.IsChecked == true;
        _settings.ExportFiles = Math.Max(0, ExportKindsBox.SelectedIndex);
        _settings.ExportMove = ExportMove.IsChecked == true;
        _settings.ExportSkipExisting = ExportSkipExisting.IsChecked == true;
        _settings.ExportSkipDuplicates = ExportSkipDuplicates.IsChecked == true;
        _settings.ExportSetDates = ExportSetDates.IsChecked == true;
        _settings.ExportSkipCloud = ExportSkipCloud.IsChecked == true;
    }

    private string ExportFolderText => ExportFolderBox.Text.Trim().Trim('"');

    /// <summary>The pattern for the names, or null to keep them (exactly: a pattern gives the extension in lower case).</summary>
    private string? ExportNamePattern => ExportNameBox.Text.Trim() is { Length: > 0 } pattern && pattern != "{name}" ? pattern : null;

    private void OnExportChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        ShowExportChanged();
        ExportButton.Content = ExportMove.IsChecked == true ? "Move" : "Export";
    }

    /// <summary>Says so when the plan listed isn't what an export would do now.</summary>
    private void ShowExportChanged()
    {
        if (_exportPlanFor is not null && _exportPlanFor != CurrentExport())
            ExportStatus.Text = "Changed: Preview shows the new plan.";
    }

    private void OnBrowseExportFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Output folder" };
        if (Directory.Exists(ExportFolderText))
            dialog.InitialDirectory = ExportFolderText;
        if (dialog.ShowDialog(this) == true)
            ExportFolderBox.Text = dialog.FolderName;
    }

    private async void OnPreviewExport(object sender, RoutedEventArgs e) => await PlanExport();

    /// <summary>Finds the files and where each goes, and lists them. False when there is nothing to do or the input is wrong.</summary>
    private async Task<bool> PlanExport()
    {
        if (!HasDatabase)
        {
            ExportStatus.Text = "There is no database open: choose a folder on the Scan tab first.";
            return false;
        }
        var request = CurrentExport();
        var (database, target, pattern, names, dates, kinds, filter, move, skipCloud, skipExisting, skipDuplicates) = request;
        if (target.Length == 0 || !Path.IsPathFullyQualified(target))
        {
            ExportStatus.Text = "Choose the output folder.";
            return false;
        }
        SaveExportSettings();
        _settings.Save();

        ExportStatus.Text = "Planning...";
        try
        {
            var (plan, files, cloud) = await Task.Run(() =>
            {
                var rows = FileQuery.Find(database, filter, int.MaxValue).Rows
                    .Where(r => kinds switch
                    {
                        0 => r.Kind == FileKinds.Image,
                        1 => r.Kind == FileKinds.Video,
                        2 => r.Kind is FileKinds.Image or FileKinds.Video,
                        _ => true, // matching the Files filters, or every file

                    })
                    // Files already in the output folder stay where they are.
                    .Where(r => !r.Path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(target)) + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var cloudCount = skipCloud ? rows.RemoveAll(r => r.IsCloudFile) : 0;
                var planned = FileOps.PlanTransfer(rows, target, pattern.Length == 0 ? null : pattern, names, dates,
                    skipExisting: skipExisting, skipDuplicates: skipDuplicates);
                var preview = planned.Select(p => new PlanWindow.PreviewRow(p.File, p.Target,
                    PlanWindow.SkipNote(p.Skip))).ToList();
                return (planned, preview, cloudCount);
            });
            if (database != _loadedDatabase)
                return false; // another one was opened meanwhile
            if (request != CurrentExport())
            {
                ExportStatus.Text = "Changed while planning: Preview shows the new plan.";
                return false;
            }
            _exportPlan = plan;
            _exportPlanFor = request;
            ExportGrid.ItemsSource = files;
            var verb = move ? "moved" : "copied";
            var (count, size) = ToExport(plan);
            var there = plan.Count(p => p.Skip == PlanSkip.AlreadyThere);
            var duplicates = plan.Count(p => p.Skip == PlanSkip.Duplicate);
            ExportStatus.Text = $"{count:N0} files ({Format.Bytes(size)}) will be {verb}" +
                                (there > 0 ? $", {there:N0} already there" : "") +
                                (duplicates > 0 ? $", {duplicates:N0} duplicate{(duplicates == 1 ? "" : "s")} skipped" : "") +
                                (cloud > 0 ? $", {cloud:N0} online-only files left out" : "") + "." +
                                (skipExisting && names is not null && NamePattern.HasCounter(names)
                                    ? " With {n} a file can get another number next time, and is then exported again." : "");
            return count > 0;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or ArgumentException
                                       or IOException or FormatException or NotSupportedException)
        {
            _exportPlan = [];
            _exportPlanFor = null;
            ExportGrid.ItemsSource = null;
            ExportStatus.Text = "Can't plan the export: " + ex.Message;
            return false;
        }
    }

    /// <summary>How many files of the plan aren't skipped, and their size.</summary>
    private static (int Count, long Size) ToExport(IReadOnlyList<PlannedMove> plan)
    {
        var files = plan.Where(p => p.Skip == PlanSkip.None).ToList();
        return (files.Count, files.Sum(p => p.File.Size));
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        if (_exportPlanFor != CurrentExport() || ToExport(_exportPlan).Count == 0)
        {
            if (!await PlanExport())
                return;
        }
        var move = ExportMove.IsChecked == true;
        var skip = ExportSkipExisting.IsChecked == true;
        var setDates = !move && ExportSetDates.IsChecked == true;
        var plan = _exportPlan;
        var target = ExportFolderText;
        var (count, size) = ToExport(plan);
        if (!Confirm($"{(move ? "Move" : "Copy")} {count:N0} files ({Format.Bytes(size)}) to {target}?" +
                     (move ? "\n\nMoved files leave their folders; files moved out of every scanned folder leave the database." : ""),
                move ? MessageBoxImage.Warning : MessageBoxImage.Question))
            return;
        SaveExportSettings();
        _settings.Save();
        var database = _loadedDatabase;
        OperationResult? result = null;
        var progress = FileProgress(move ? "Moving" : "Copying");
        if (await RunBusy("Exporting...", async token =>
                result = await Task.Run(() => FileOps.Transfer(database, plan, move, skip, setDates, progress, token))))
        {
            LogResult("Export", result!, move ? "moved" : "copied");
            ExportStatus.Text = $"Export to {target}: {result!.Summary(move ? "moved" : "copied")}" +
                                (result.Failed.Count > 0 ? " (see the Log tab)" : "");
            if (move)
            {
                FilesGrid.Items.Refresh();
                DuplicatesGrid.Items.Refresh();
            }
            DatabaseChanged();
        }
    }
}
