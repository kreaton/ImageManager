using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MetaFileIndexer.Core;

namespace MetaFileIndexer.Wpf;

public partial class MainWindow
{
    private void InitFix() => ShowFixKind();

    private void OnFixKindChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            ShowFixKind();
    }

    /// <summary>Sets up the list and the help text for dates, extensions or invalid files.</summary>
    private void ShowFixKind()
    {
        FixGrid.ItemsSource = null;
        FixGrid.Columns.Clear();
        FixStatus.Text = "";
        var path = "File.";
        if (FixDates.IsChecked == true)
        {
            FixHelp.Text = "Sets each file's created and modified dates to its best date: the smallest plausible date in its metadata (EXIF, GPS, IPTC, XMP, QuickTime). " +
                           "Files with no metadata date are left out unless you include them. The contents aren't touched. The earlier dates are kept only in the Log tab, so save it if you want a record.";
            FixGrid.Columns.Add(new DataGridTextColumn { Header = "Created / modified → best date", Binding = new Binding(nameof(DateFix.Change)), Width = 330 });
            ApplyFixButton.Content = "Set dates of selected";
        }
        else if (FixExtensions.IsChecked == true)
        {
            FixHelp.Text = "Files whose contents don't fit their extension, told from their first bytes: a PNG named .jpg, a HEIC or a video named .jpg... " +
                           "They are renamed to the extension that fits, with an XMP sidecar; a name that is taken gets _1, _2 and so on.";
            FixGrid.Columns.Add(new DataGridTextColumn { Header = "New name", Binding = new Binding(nameof(ExtensionFix.NewName)), Width = 230 });
            ApplyFixButton.Content = "Rename selected";
        }
        else
        {
            FixHelp.Text = "Photo and video files that can't be photos or videos: empty files, files whose contents aren't any known image or video, and JPEGs cut off " +
                           "before the end of their image data (found when JPEGs are read to the end: tick \"Check JPEGs are complete\" when scanning, or use Check JPEGs now).";
            ApplyFixButton.Content = "Delete selected";
            path = "";
        }
        AddFileColumns(FixGrid);
        if (path.Length > 0)
            foreach (var column in FixGrid.Columns.OfType<DataGridBoundColumn>().Skip(1))
                if (column.Binding is Binding binding)
                {
                    column.Binding = new Binding(path + binding.Path.Path) { Converter = binding.Converter };
                    column.SortMemberPath = path + column.SortMemberPath;
                }
        FixFileDated.Visibility = FixDates.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CheckJpegsButton.Visibility = FixInvalid.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnFindFixes(object sender, RoutedEventArgs e)
    {
        var filter = FixUseFilter.IsChecked == true ? CurrentFilter() : null;
        var database = _loadedDatabase;
        var fileDated = FixFileDated.IsChecked == true;
        // Read the controls here: the search runs on another thread, which may not touch them.
        var dates = FixDates.IsChecked == true;
        var extensions = FixExtensions.IsChecked == true;
        System.Collections.IList? items = null;
        if (!await RunBusy("Looking...", async _ => items = await Task.Run<System.Collections.IList>(() =>
                dates ? Fixes.FindDateFixes(database, filter, fileDated)
                : extensions ? Fixes.FindExtensionFixes(database, filter)
                : Fixes.FindInvalid(database, filter))))
            return;
        FixGrid.ItemsSource = items;
        var unchecked_ = !dates && !extensions ? Fixes.UncheckedJpegs(database) : 0;
        FixStatus.Text = $"{items!.Count:N0} files" + (unchecked_ > 0 ? $" · {unchecked_:N0} JPEGs haven't been read to the end yet" : "");
        Status("");
    }

    private async void OnCheckJpegs(object sender, RoutedEventArgs e)
    {
        var database = _loadedDatabase;
        var cloud = CloudBox.IsChecked == true;
        var parallelism = Parallelism > 0 ? Parallelism : 4;
        var incomplete = 0;
        var progress = FileProgress("Reading JPEGs:");
        if (await RunBusy("Reading JPEGs...", async token => incomplete = await Fixes.CheckJpegsAsync(database, cloud, parallelism, progress, token)))
            Status($"{incomplete:N0} incomplete JPEGs found.");
        DatabaseChanged();
        OnFindFixes(sender, e);
    }

    private async void OnApplyFixes(object sender, RoutedEventArgs e)
    {
        var items = FixGrid.SelectedItems.Count > 0 ? FixGrid.SelectedItems.Cast<object>().ToList()
            : FixGrid.ItemsSource is System.Collections.IEnumerable all ? all.Cast<object>().ToList() : [];
        if (items.Count == 0)
            return;
        var database = _loadedDatabase;
        OperationResult? result = null;

        if (FixInvalid.IsChecked == true)
        {
            await DeleteRows(items.OfType<FileRow>().ToList());
            return;
        }
        if (FixDates.IsChecked == true)
        {
            var fixes = items.OfType<DateFix>().ToList();
            if (!Confirm($"Set the created and modified dates of {fixes.Count:N0} files to their best date?\n\nThe earlier dates are kept only in the Log tab."))
                return;
            var progress = FileProgress("Setting dates:");
            if (await RunBusy("Setting dates...", async token => result = await Task.Run(() => Fixes.ApplyDateFixes(database, fixes, progress, token))))
                LogResult("Set dates", result!, "dated");
        }
        else
        {
            var fixes = items.OfType<ExtensionFix>().ToList();
            if (!Confirm($"Rename {fixes.Count:N0} files to the extension that fits their contents?"))
                return;
            var progress = FileProgress("Renaming");
            if (await RunBusy("Renaming...", async token => result = await Task.Run(() => Fixes.ApplyExtensionFixes(database, fixes, progress, token))))
                LogResult("Fix extensions", result!, "renamed");
        }
        DatabaseChanged();
        OnFindFixes(sender, e);
    }

    private void OnExportFixes(object sender, RoutedEventArgs e) =>
        ExportCsv((FixGrid.ItemsSource as System.Collections.IEnumerable)?.Cast<object>().Select(RowOf).OfType<FileRow>() ?? [], "Fixes");
}
