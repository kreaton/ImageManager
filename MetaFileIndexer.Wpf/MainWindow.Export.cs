using System.IO;
using System.Windows;
using System.Windows.Controls;
using MetaFileIndexer.Core;
using Microsoft.Win32;

namespace MetaFileIndexer.Wpf;

/// <summary>
/// The Export tab: every image (or every file of the kinds chosen) in the database copied or moved to an output
/// folder, into folders made from a pattern such as <c>{yyyy}\{mm}</c> or <c>{camera}\{contents}\{yyyy}\{mm}</c>.
/// </summary>
public partial class MainWindow
{
    private IReadOnlyList<PlannedMove> _exportPlan = [];
    private bool _exportPlanStale = true;

    private void InitExport()
    {
        ExportFolderBox.Text = _settings.ExportFolder ?? "";
        ExportPatternBox.Text = _settings.ExportPattern;
        ExportFileDate.IsChecked = _settings.ExportUseFileDate;
        ExportBestDate.IsChecked = !_settings.ExportUseFileDate;
        ExportKindsBox.SelectedIndex = Math.Clamp(_settings.ExportFiles, 0, 4);
        ExportMove.IsChecked = _settings.ExportMove;
        ExportSkipExisting.IsChecked = _settings.ExportSkipExisting;
        ExportSetDates.IsChecked = _settings.ExportSetDates;
        ExportSkipCloud.IsChecked = _settings.ExportSkipCloud;
        ExportPatternHelp.Text = "Tokens: " + NamePattern.Help + ". {yyyy} {mm} {dd} {yyyymmdd} and {date:format} take the date chosen below. " +
                                 "A file without a value goes to a folder such as nodate, nolocation or nocamera. A name that is taken gets _1, _2 and so on.";
    }

    private void SaveExportSettings()
    {
        _settings.ExportFolder = ExportFolderText;
        _settings.ExportPattern = ExportPatternBox.Text;
        _settings.ExportUseFileDate = ExportFileDate.IsChecked == true;
        _settings.ExportFiles = Math.Max(0, ExportKindsBox.SelectedIndex);
        _settings.ExportMove = ExportMove.IsChecked == true;
        _settings.ExportSkipExisting = ExportSkipExisting.IsChecked == true;
        _settings.ExportSetDates = ExportSetDates.IsChecked == true;
        _settings.ExportSkipCloud = ExportSkipCloud.IsChecked == true;
    }

    private string ExportFolderText => ExportFolderBox.Text.Trim().Trim('"');

    private void OnExportChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        _exportPlanStale = true;
        if (_exportPlan.Count > 0)
            ExportStatus.Text = "Changed: Preview shows the new plan.";
        ExportButton.Content = ExportMove.IsChecked == true ? "Move" : "Export";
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
            ExportStatus.Text = "Choose a database first.";
            return false;
        }
        var target = ExportFolderText;
        if (target.Length == 0 || !Path.IsPathFullyQualified(target))
        {
            ExportStatus.Text = "Choose the output folder.";
            return false;
        }
        var pattern = ExportPatternBox.Text.Trim();
        var dates = ExportFileDate.IsChecked == true ? PatternDate.File : PatternDate.Best;
        var kinds = ExportKindsBox.SelectedIndex;
        var filter = kinds == 3 ? CurrentFilter() : new FileFilter();
        var skipCloud = ExportSkipCloud.IsChecked == true;
        var skipExisting = ExportSkipExisting.IsChecked == true;
        var database = _loadedDatabase;
        SaveExportSettings();
        _settings.Save();

        ExportStatus.Text = "Planning...";
        try
        {
            var (plan, files, cloud, there) = await Task.Run(() =>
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
                var planned = FileOps.PlanTransfer(rows, target, pattern.Length == 0 ? null : pattern, dates: dates);
                var preview = planned.Select(p => new PlanWindow.PreviewRow(p.File, p.Target,
                    File.Exists(p.Target) ? (skipExisting ? "already there: skipped" : "taken") : "")).ToList();
                return (planned, preview, cloudCount, preview.Count(r => r.Note.Length > 0));
            });
            _exportPlan = plan;
            _exportPlanStale = false;
            ExportGrid.ItemsSource = files;
            var verb = ExportMove.IsChecked == true ? "moved" : "copied";
            var size = plan.Sum(p => p.File.Size);
            ExportStatus.Text = $"{plan.Count - there:N0} files ({Format.Bytes(size)}) will be {verb}" +
                                (there > 0 ? $", {there:N0} {(skipExisting ? "already there" : "get a new name")}" : "") +
                                (cloud > 0 ? $", {cloud:N0} online-only files left out" : "") + ".";
            return plan.Count > (skipExisting ? there : 0);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or ArgumentException
                                       or IOException or FormatException or NotSupportedException)
        {
            _exportPlan = [];
            ExportGrid.ItemsSource = null;
            ExportStatus.Text = "Can't plan the export: " + ex.Message;
            return false;
        }
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        if (_exportPlanStale || _exportPlan.Count == 0)
        {
            if (!await PlanExport())
                return;
        }
        var move = ExportMove.IsChecked == true;
        var skip = ExportSkipExisting.IsChecked == true;
        var setDates = !move && ExportSetDates.IsChecked == true;
        var plan = _exportPlan;
        var target = ExportFolderText;
        if (!Confirm($"{(move ? "Move" : "Copy")} {plan.Count:N0} files ({Format.Bytes(plan.Sum(p => p.File.Size))}) to {target}?" +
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
            _exportPlanStale = true;
            if (move)
            {
                FilesGrid.Items.Refresh();
                DuplicatesGrid.Items.Refresh();
            }
            DatabaseChanged();
        }
    }
}
