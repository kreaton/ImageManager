using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ImageOrganizer.Core;
using ImageOrganizer.Wpf.Ui;

namespace ImageOrganizer.Wpf.Panes;

/// <summary>
/// The Fix pane: files whose dates, extension or contents aren't right, listed first and then put right: dated, renamed or
/// deleted.
/// </summary>
public partial class FixPane : UserControl
{
    /// <summary>Null until <see cref="Attach"/>: the controls raise events while they are being made.</summary>
    private IWorkspace? _workspace;
    private FilesFilterChoice? _filter;

    public FixPane() => InitializeComponent();

    /// <summary>The window. Only code that runs after <see cref="Attach"/> may use it.</summary>
    private IWorkspace Workspace => _workspace ?? throw new InvalidOperationException("The pane isn't attached to a window.");

    /// <summary>Connects the pane to its window.</summary>
    public void Attach(IWorkspace workspace)
    {
        _workspace = workspace;
        _filter = new FilesFilterChoice(this, UseFilterBox, workspace, workspace.Settings.FixUseFilter, on => workspace.Settings.FixUseFilter = on,
            listed: () => RowsGrid.ItemsSource is not null, Find);
        ShowKind();
    }

    /// <summary>Empties the list, whose files are from another database.</summary>
    public void Clear()
    {
        RowsGrid.ItemsSource = null;
        StatusText.Text = "";
    }

    /// <summary>Takes files that are gone out of the list.</summary>
    public void RemoveFiles(HashSet<long> ids)
    {
        if (RowsGrid.ItemsSource is not System.Collections.IList items)
            return;
        foreach (var item in items.Cast<object>().Where(i => FileOf(i) is { } file && ids.Contains(file.Id)).ToList())
            items.Remove(item);
        RowsGrid.Items.Refresh();
    }

    /// <summary>Shows the new paths of files that were moved or renamed.</summary>
    public void FollowMoves(IReadOnlyCollection<FileRow> moved)
    {
        if (RowsGrid.ItemsSource is not System.Collections.IList items)
            return;
        FileOps.FollowMoves(items.Cast<object>().Select(FileOf).OfType<FileRow>(), moved);
        RowsGrid.Items.Refresh();
    }

    /// <summary>The file of an item in the list: the item itself, or what its fix is for.</summary>
    private static FileRow? FileOf(object? item) => item switch
    {
        FileRow file => file,
        DateFix fix => fix.File,
        ExtensionFix fix => fix.File,
        _ => null,
    };

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FileOf(RowsGrid.SelectedItem) is { } file)
            Shell.Open(file.Path);
    }

    private void OnKindChanged(object sender, RoutedEventArgs e)
    {
        if (_workspace is not null)
            ShowKind();
    }

    /// <summary>Sets up the list and the help text for dates, extensions or invalid files.</summary>
    private void ShowKind()
    {
        RowsGrid.ItemsSource = null;
        RowsGrid.Columns.Clear();
        StatusText.Text = "";
        var file = "File."; // where a listed item has its file
        if (DatesKind.IsChecked == true)
        {
            HelpText.Text = "Sets each file's created and modified dates to its best date: the smallest plausible date in its metadata (EXIF, GPS, IPTC, XMP, QuickTime). " +
                           "Files with no metadata date are left out unless you include them. The contents aren't touched. The earlier dates are kept only in the Log tab, so save it if you want a record.";
            RowsGrid.Columns.Add(new DataGridTextColumn { Header = "Created / modified → best date", Binding = new Binding(nameof(DateFix.Change)), Width = 330 });
            ApplyButton.Content = "Set dates of selected";
        }
        else if (ExtensionsKind.IsChecked == true)
        {
            HelpText.Text = "Files whose contents don't fit their extension, told from their first bytes: a PNG named .jpg, a HEIC or a video named .jpg... " +
                           "They are renamed to the extension that fits, with an XMP sidecar; a name that is taken gets _1, _2 and so on.";
            RowsGrid.Columns.Add(new DataGridTextColumn { Header = "New name", Binding = new Binding(nameof(ExtensionFix.NewName)), Width = 230 });
            ApplyButton.Content = "Rename selected";
        }
        else
        {
            HelpText.Text = "Photo and video files that can't be photos or videos: empty files, files whose contents aren't any known image or video, and JPEGs cut off " +
                           "before the end of their image data (found when JPEGs are read to the end: tick \"Check JPEGs are complete\" when scanning, or use Check JPEGs now).";
            ApplyButton.Content = "Delete selected";
            file = "";
        }
        FileGrid.AddColumns(RowsGrid, path: file);
        FileDatedBox.Visibility = DatesKind.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CheckJpegsButton.Visibility = InvalidKind.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFind(object sender, RoutedEventArgs e) => _ = Find();

    private async Task Find()
    {
        var filter = _filter!.Use();
        var database = Workspace.Database;
        var fileDated = FileDatedBox.IsChecked == true;
        // Read the controls here: the search runs on another thread, which may not touch them.
        var dates = DatesKind.IsChecked == true;
        var extensions = ExtensionsKind.IsChecked == true;
        System.Collections.IList? items = null;
        long unread = 0;
        if (!await Workspace.RunBusy("Looking...", async token => items = await Task.Run<System.Collections.IList>(() =>
            {
                if (dates)
                    return Fixes.FindDateFixes(database, filter, fileDated, token);
                if (extensions)
                    return Fixes.FindExtensionFixes(database, filter, token);
                unread = Fixes.UncheckedJpegs(database);
                return Fixes.FindInvalid(database, filter, token);
            })))
            return;
        RowsGrid.ItemsSource = items;
        StatusText.Text = FilesFilterChoice.Among(filter) + $"{items!.Count:N0} files" + (unread > 0 ? $" · {unread:N0} JPEGs haven't been read to the end yet" : "");
        Workspace.Status("");
    }

    private void OnSelectAll(object sender, RoutedEventArgs e)
    {
        RowsGrid.SelectAll();
        RowsGrid.Focus(); // so the rows show as selected, and Ctrl-click can take some out again
    }

    private async void OnCheckJpegs(object sender, RoutedEventArgs e)
    {
        var database = Workspace.Database;
        var cloud = Workspace.ReadCloudFiles;
        var parallelism = Workspace.Parallelism > 0 ? Workspace.Parallelism : 4;
        var incomplete = 0;
        var progress = Workspace.FileProgress("Reading JPEGs:");
        if (await Workspace.RunBusy("Reading JPEGs...", async token => incomplete = await Task.Run(() => Fixes.CheckJpegsAsync(database, cloud, parallelism, progress, token))))
            Workspace.Status($"{incomplete:N0} incomplete JPEGs found.");
        Workspace.DatabaseChanged();
        await Find();
    }

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        var items = RowsGrid.SelectedItems.Count > 0 ? RowsGrid.SelectedItems.Cast<object>().ToList()
            : RowsGrid.ItemsSource is System.Collections.IEnumerable all ? all.Cast<object>().ToList() : [];
        if (items.Count == 0)
            return;
        var database = Workspace.Database;
        OperationResult? result = null;
        List<FileRow>? moved = null;

        if (InvalidKind.IsChecked == true)
        {
            await Workspace.DeleteFiles(items.OfType<FileRow>().ToList());
            return;
        }
        if (DatesKind.IsChecked == true)
        {
            var fixes = items.OfType<DateFix>().ToList();
            if (!Workspace.Confirm($"Set the created and modified dates of {fixes.Count:N0} files to their best date?\n\nThe earlier dates are kept only in the Log tab."))
                return;
            var progress = Workspace.FileProgress("Setting dates:");
            if (await Workspace.RunBusy("Setting dates...", async token => result = await Task.Run(() => Fixes.ApplyDateFixes(database, fixes, progress, token))))
                Workspace.LogResult("Set dates", result!, "dated");
        }
        else
        {
            var fixes = items.OfType<ExtensionFix>().ToList();
            if (!Workspace.Confirm($"Rename {fixes.Count:N0} files to the extension that fits their contents?"))
                return;
            var progress = Workspace.FileProgress("Renaming");
            if (await Workspace.RunBusy("Renaming...", async token => result = await Task.Run(() => Fixes.ApplyExtensionFixes(database, fixes, progress, token))))
                Workspace.LogResult("Fix extensions", result!, "renamed");
            moved = fixes.Select(f => f.File).ToList(); // also after an error: some may be renamed by then
        }
        Workspace.DatabaseChanged(moved);
        await Find();
    }
}
