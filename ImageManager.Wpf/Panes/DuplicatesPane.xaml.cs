using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ImageManager.Core;
using ImageManager.Wpf.Ui;

namespace ImageManager.Wpf.Panes;

/// <summary>
/// The Duplicates pane: files that share what is ticked, or photos that look alike, in groups shown as thumbnails or as
/// a list, and the buttons to delete or move the extra ones.
/// </summary>
public partial class DuplicatesPane : UserControl
{
    /// <summary>Null until <see cref="Attach"/> is done: the controls raise events while they are being made and filled.</summary>
    private IWorkspace? _workspace;
    private List<DuplicateGroupItem> _groups = [];
    /// <summary>What the groups shown were limited to.</summary>
    private FileFilter _shownFor = new();

    public DuplicatesPane() => InitializeComponent();

    /// <summary>The window. Only code that runs after <see cref="Attach"/> may use it.</summary>
    private IWorkspace Workspace => _workspace ?? throw new InvalidOperationException("The pane isn't attached to a window.");
    private Settings Settings => Workspace.Settings;

    /// <summary>Connects the pane to its window and fills it from the settings.</summary>
    public void Attach(IWorkspace workspace)
    {
        var settings = workspace.Settings;
        RowsGrid.Columns.Add(new DataGridTextColumn { Header = "Group", Binding = new Binding(nameof(FileRow.Group)), Width = 60 });
        RowsGrid.Columns.Add(new DataGridCheckBoxColumn { Header = "Keep", Binding = new Binding(nameof(FileRow.Keep)), Width = 50 });
        RowsGrid.Columns.Add(new DataGridTextColumn
        {
            Header = new TextBlock { Text = "Bits apart", ToolTip = "Look-alikes: how many of the 64 dHash bits differ from the group's first photo" },
            Binding = new Binding(nameof(FileRow.Distance)), Width = 70,
        });
        FileGrid.AddColumns(RowsGrid, withQuality: true);
        RowsGrid.Columns.Add(new DataGridTextColumn { Header = "SHA-256", Binding = new Binding(nameof(FileRow.Sha256)), Width = 200 });

        var keys = settings.DuplicateKeys;
        NameBox.IsChecked = keys.HasFlag(DuplicateKeys.Name);
        StemBox.IsChecked = keys.HasFlag(DuplicateKeys.NameWithoutExtension);
        SizeBox.IsChecked = keys.HasFlag(DuplicateKeys.Size);
        DateBox.IsChecked = keys.HasFlag(DuplicateKeys.DateTaken);
        CameraBox.IsChecked = keys.HasFlag(DuplicateKeys.Camera);
        ContentBox.IsChecked = keys.HasFlag(DuplicateKeys.Content);
        DistanceSlider.Value = Math.Clamp(settings.DuplicateDistance, 0, 12);
        (settings.DuplicateLookAlike ? LooksMode : CopiesMode).IsChecked = true;
        (settings.DuplicateList ? ListViewButton : ThumbsViewButton).IsChecked = true;
        UseFilterBox.IsChecked = settings.DuplicateUseFilter;
        _workspace = workspace;
        ShowMode();
        ShowView();
    }

    /// <summary>Empties the lists, whose files are from another database.</summary>
    public void Clear()
    {
        RowsGrid.ItemsSource = null;
        GroupsList.ItemsSource = _groups = [];
        StatusText.Text = "";
    }

    /// <summary>Takes files that are gone out of the lists.</summary>
    public void RemoveFiles(HashSet<long> ids)
    {
        if (RowsGrid.ItemsSource is List<FileRow> rows && rows.RemoveAll(r => ids.Contains(r.Id)) > 0)
            RowsGrid.Items.Refresh();
        RemoveFromGroups(ids);
    }

    /// <summary>Shows the new paths of files that were moved or renamed.</summary>
    public void FollowMoves(IReadOnlyCollection<FileRow> moved)
    {
        // The thumbnails show the same rows.
        FileOps.FollowMoves(RowsGrid.ItemsSource as List<FileRow> ?? [], moved);
        RowsGrid.Items.Refresh();
        GroupsList.Items.Refresh();
    }

    private bool LookAlikeMode => LooksMode.IsChecked == true;
    private bool ThumbnailView => ThumbsViewButton.IsChecked == true;

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (_workspace is not null)
            ShowMode();
    }

    private void ShowMode()
    {
        var looks = LookAlikeMode;
        Settings.DuplicateLookAlike = looks;
        foreach (var box in new[] { NameBox, StemBox, SizeBox, DateBox, CameraBox, ContentBox })
            box.IsEnabled = !looks;
        HashButton.IsEnabled = !looks;
        DistanceSlider.IsEnabled = looks;
        ShowDistance();
    }

    private void OnDistanceChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_workspace is null)
            return;
        Settings.DuplicateDistance = (int)DistanceSlider.Value;
        ShowDistance();
    }

    private void ShowDistance()
    {
        var d = (int)DistanceSlider.Value;
        DistanceText.Text = d == 0 ? "the same fingerprint" : $"up to {d} of 64 bits apart";
        DistanceText.Opacity = LookAlikeMode ? 1 : 0.5;
    }

    private void OnViewChanged(object sender, RoutedEventArgs e)
    {
        if (_workspace is not null)
            ShowView();
    }

    private void ShowView()
    {
        // The selection of the view being left, carried over to the one being shown.
        var selected = (Settings.DuplicateList
                ? RowsGrid.SelectedItems.OfType<FileRow>()
                : _groups.SelectMany(g => g.Items).Where(i => i.IsSelected).Select(i => i.Row))
            .Select(r => r.Id).ToHashSet();
        Settings.DuplicateList = !ThumbnailView;
        GroupsList.Visibility = ThumbnailView ? Visibility.Visible : Visibility.Collapsed;
        RowsGrid.Visibility = ThumbnailView ? Visibility.Collapsed : Visibility.Visible;
        if (ThumbnailView)
        {
            foreach (var item in _groups.SelectMany(g => g.Items))
                item.IsSelected = selected.Contains(item.Row.Id);
        }
        else if (RowsGrid.ItemsSource is List<FileRow> rows)
        {
            RowsGrid.SelectedItems.Clear();
            foreach (var row in rows.Where(r => selected.Contains(r.Id)))
                RowsGrid.SelectedItems.Add(row);
        }
    }

    private FileFilter ChosenFilter() => UseFilterBox.IsChecked == true ? Workspace.Filter : new FileFilter();

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (_workspace is null)
            return;
        Settings.DuplicateUseFilter = UseFilterBox.IsChecked == true;
        RefreshIfChanged();
    }

    /// <summary>
    /// Finds again when groups are shown and the criteria they were limited to have changed since. Call when the pane is
    /// shown: the criteria are on the Files pane.
    /// </summary>
    public void RefreshIfChanged()
    {
        if (_workspace is { IsBusy: false, HasDatabase: true } && RowsGrid.ItemsSource is not null && ChosenFilter() != _shownFor)
            _ = Find();
    }

    private DuplicateKeys ChosenKeys()
    {
        var keys = DuplicateKeys.None;
        if (NameBox.IsChecked == true) keys |= DuplicateKeys.Name;
        if (StemBox.IsChecked == true) keys |= DuplicateKeys.NameWithoutExtension;
        if (SizeBox.IsChecked == true) keys |= DuplicateKeys.Size;
        if (DateBox.IsChecked == true) keys |= DuplicateKeys.DateTaken;
        if (CameraBox.IsChecked == true) keys |= DuplicateKeys.Camera;
        if (ContentBox.IsChecked == true) keys |= DuplicateKeys.Content;
        Settings.DuplicateKeys = keys;
        return keys;
    }

    private void OnFind(object sender, RoutedEventArgs e) => _ = Find();

    private async Task Find()
    {
        var filter = _shownFor = ChosenFilter();
        var database = Workspace.Database;
        List<DuplicateGroup>? groups = null;
        if (LookAlikeMode)
        {
            var distance = (int)DistanceSlider.Value;
            long missing = 0;
            if (!await Workspace.RunBusy("Finding photos that look alike...", async token => await Task.Run(() =>
                {
                    groups = Duplicates.FindLookAlikes(database, distance, filter, token);
                    missing = Duplicates.CountWithoutDHash(database, filter);
                })))
                return;
            ShowGroups(groups!, lookAlike: true, missing);
        }
        else
        {
            var keys = ChosenKeys();
            if (keys == DuplicateKeys.None)
            {
                StatusText.Text = "Tick at least one thing duplicates must share.";
                return;
            }
            if (!await Workspace.RunBusy("Finding duplicates...", async token => groups = await Task.Run(() =>
                    Duplicates.Find(database, keys, filter, cancellationToken: token))))
                return;
            ShowGroups(groups!, lookAlike: false, 0);
        }
        Workspace.Status("");
    }

    private void ShowGroups(List<DuplicateGroup> groups, bool lookAlike, long withoutFingerprint)
    {
        var rows = groups.SelectMany(g => g.Files).ToList();
        RowsGrid.ItemsSource = rows;
        var cloud = Settings.ReadCloudFiles;
        _groups = groups
            .Select(g => new DuplicateGroupItem(GroupTitle(g, lookAlike), g.Files.Select(f => new ThumbItem(f, cloud)).ToList()))
            .ToList();
        GroupsList.ItemsSource = _groups;
        if (_groups.Count > 0)
            GroupsList.ScrollIntoView(_groups[0]);

        var unhashed = rows.Count(r => r.Sha256 is null);
        var missing = withoutFingerprint > 0
            ? $" · {withoutFingerprint:N0} photos have no fingerprint yet: scan again with Image quality on to include them"
            : "";
        StatusText.Text = groups.Count == 0
            ? (lookAlike ? "No photos that look alike." : "No duplicates found.") + missing
            : lookAlike
                ? $"{groups.Count:N0} groups, {rows.Count:N0} photos that look alike" + missing
                : $"{groups.Count:N0} groups, {rows.Count:N0} files, {Format.Bytes(groups.Sum(g => g.Wasted))} in extra copies" +
                  (ContentBox.IsChecked != true && unhashed > 0 ? $" · {unhashed:N0} not hashed yet: probable, not proven, duplicates" : "");
        if (_shownFor != new FileFilter())
            StatusText.Text = "Among the files matching the Files filters: " + StatusText.Text;
        StatusText.ToolTip = StatusText.Text;
    }

    private static string GroupTitle(DuplicateGroup group, bool lookAlike)
    {
        var count = group.Files.Count;
        if (!lookAlike)
            return $"Group {group.Number}  ·  {count} copies  ·  {Format.Bytes(group.Wasted)} in extra copies";
        var most = group.Files.Max(f => f.Distance ?? 0);
        return $"Group {group.Number}  ·  {count} photos  ·  " +
               (most == 0 ? "the same fingerprint" : $"up to {most} bit{(most == 1 ? "" : "s")} apart");
    }

    /// <summary>The files selected in whichever view is shown.</summary>
    private List<FileRow> SelectedFiles() => ThumbnailView
        ? _groups.SelectMany(g => g.Items).Where(i => i.IsSelected).Select(i => i.Row).ToList()
        : RowsGrid.SelectedItems.OfType<FileRow>().ToList();

    private void RemoveFromGroups(HashSet<long> ids)
    {
        if (!_groups.SelectMany(g => g.Items).Any(i => ids.Contains(i.Row.Id)))
            return;
        // A group with one photo left has nothing to compare it with.
        _groups = _groups
            .Select(g => new DuplicateGroupItem(g.Title, g.Items.Where(i => !ids.Contains(i.Row.Id)).ToList()))
            .Where(g => g.Items.Count > 1)
            .ToList();
        GroupsList.ItemsSource = _groups;
    }

    private async void OnHash(object sender, RoutedEventArgs e)
    {
        var keys = ChosenKeys() & ~DuplicateKeys.Content;
        var filter = ChosenFilter();
        var database = Workspace.Database;
        var cloud = Workspace.ReadCloudFiles;
        var parallelism = Workspace.Parallelism > 0 ? Workspace.Parallelism : 4;
        var hashed = 0;
        var progress = Workspace.FileProgress("Hashing");
        if (!await Workspace.RunBusy("Finding the files to hash...", async token =>
                hashed = await Task.Run(() => Duplicates.HashCandidatesAsync(database, keys, filter, cloud, parallelism, progress, token))))
            return;
        Workspace.Status($"Hashed {hashed:N0} files. Tick \"contents (hash)\" and Find to see the proven duplicates.");
        ContentBox.IsChecked = true;
        await Find();
    }

    private void OnSelectExtraCopies(object sender, RoutedEventArgs e)
    {
        if (RowsGrid.ItemsSource is not List<FileRow> rows)
            return;
        if (ThumbnailView)
        {
            foreach (var item in _groups.SelectMany(g => g.Items))
                item.IsSelected = !item.Row.Keep;
        }
        else
        {
            RowsGrid.SelectedItems.Clear();
            foreach (var row in rows.Where(r => !r.Keep))
                RowsGrid.SelectedItems.Add(row);
            RowsGrid.Focus();
        }
        var extra = SelectedFiles();
        StatusText.Text = $"{extra.Count:N0} extra {(LookAlikeMode ? "photos" : "copies")} selected, {Format.Bytes(extra.Sum(r => r.Size))}.";
    }

    private void OnDelete(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        var selected = SelectedFiles();
        if (selected.Count == 0)
        {
            StatusText.Text = "Select the files to delete first, for instance with \"Select extra copies\".";
            return;
        }
        if (RowsGrid.ItemsSource is List<FileRow> rows && Duplicates.LeavesNoCopy(rows, selected) &&
            !Workspace.Confirm("Every file of at least one group is selected, so no copy of it would be kept. Delete anyway?", MessageBoxImage.Warning))
            return;
        _ = Workspace.DeleteFiles(selected);
    }

    private void OnMove(object sender, RoutedEventArgs e)
    {
        var selected = SelectedFiles();
        if (selected.Count > 0)
            _ = Workspace.TransferFiles(selected, PlanMode.Move);
    }

    private void OnShowInExplorer(object sender, RoutedEventArgs e)
    {
        if (SelectedFiles().FirstOrDefault() is { } row)
            Shell.ShowInExplorer(row.Path);
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowsGrid.SelectedItem is FileRow row)
            Shell.Open(row.Path);
    }

    /// <summary>On the preview event, since the grid takes both keys for itself on KeyDown.</summary>
    private void OnRowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            e.Handled = true;
            DeleteSelected();
        }
        else if (e.Key == Key.Enter && RowsGrid.SelectedItem is FileRow row)
        {
            e.Handled = true;
            Shell.Open(row.Path);
        }
    }

    private void OnExportCsv(object sender, RoutedEventArgs e)
    {
        var selected = SelectedFiles();
        Workspace.ExportCsv(selected.Count > 0 ? selected : RowsGrid.ItemsSource as List<FileRow> ?? [], "Duplicates");
    }

    // ---- The thumbnail view, as in PhotoSearch

    // Not on SelectionChanged: that is also raised when the code selects ("Select extra copies"), and when a selected photo
    // scrolls into view.
    private void OnThumbMouseDown(object sender, MouseButtonEventArgs e)
    {
        // A right click on a selected photo keeps the selection, as in any list.
        if (sender is ListBoxItem { DataContext: ThumbItem item } &&
            (e.ChangedButton == MouseButton.Left || (e.ChangedButton == MouseButton.Right && !item.IsSelected)))
            ClearOtherGroups(item);
    }

    private void OnThumbPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: ThumbItem item } &&
            e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Space)
            ClearOtherGroups(item);
    }

    /// <summary>Selecting a photo by hand clears the selection in the other groups, unless Ctrl or Shift adds to it.</summary>
    private void ClearOtherGroups(ThumbItem chosen)
    {
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
            return;
        foreach (var other in _groups.Where(g => !g.Items.Contains(chosen)).SelectMany(g => g.Items))
            other.IsSelected = false;
    }

    private void OnThumbDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: ThumbItem item })
        {
            e.Handled = true;
            CompareGroup(item);
        }
    }

    private void OnThumbKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ListBoxItem { DataContext: ThumbItem item })
            return;
        if (e.Key == Key.Delete)
        {
            e.Handled = true;
            DeleteSelected();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CompareGroup(item);
        }
    }

    /// <summary>Opens the photos of the item's group full screen, starting with it, to compare them with the arrow keys.</summary>
    private void CompareGroup(ThumbItem item)
    {
        var group = _groups.FirstOrDefault(g => g.Items.Contains(item));
        if (group is null)
            return;
        var photos = group.Items.Where(i => i.Row.Kind == FileKinds.Image).Select(i => i.Row).ToList();
        if (!photos.Contains(item.Row))
        {
            Shell.Open(item.Row.Path);
            return;
        }
        if (Window.GetWindow(this) is not { } window || Monitors.ForWindow(window) is not { } monitor)
            return;
        var viewer = new PhotoViewer(photos, photos.IndexOf(item.Row), monitor, Settings.ReadCloudFiles, null);
        viewer.Closed += (_, _) => window.Activate();
        viewer.Show();
    }

    /// <summary>The inner lists of photos don't scroll; the wheel scrolls the list of groups instead.</summary>
    private void OnInnerListMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled)
            return;
        e.Handled = true;
        GroupsList.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = MouseWheelEvent,
            Source = sender,
        });
    }
}
