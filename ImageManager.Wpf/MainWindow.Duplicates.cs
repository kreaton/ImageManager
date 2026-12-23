using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ImageManager.Core;
using ImageManager.Wpf.Ui;

namespace ImageManager.Wpf;

public partial class MainWindow
{
    private List<DuplicateGroupItem> _duplicateGroups = [];
    private bool _duplicatesReady;
    /// <summary>What the groups shown were limited to.</summary>
    private FileFilter _duplicatesFilter = new();

    private void InitDuplicates()
    {
        DuplicatesGrid.Columns.Add(new DataGridTextColumn { Header = "Group", Binding = new Binding(nameof(FileRow.Group)), Width = 60 });
        DuplicatesGrid.Columns.Add(new DataGridCheckBoxColumn { Header = "Keep", Binding = new Binding(nameof(FileRow.Keep)), Width = 50 });
        DuplicatesGrid.Columns.Add(new DataGridTextColumn
        {
            Header = new TextBlock { Text = "Bits apart", ToolTip = "Look-alikes: how many of the 64 dHash bits differ from the group's first photo" },
            Binding = new Binding(nameof(FileRow.Distance)), Width = 70,
        });
        AddFileColumns(DuplicatesGrid, withQuality: true);
        DuplicatesGrid.Columns.Add(new DataGridTextColumn { Header = "SHA-256", Binding = new Binding(nameof(FileRow.Sha256)), Width = 200 });

        var keys = (DuplicateKeys)_settings.DuplicateKeys;
        DupName.IsChecked = keys.HasFlag(DuplicateKeys.Name);
        DupStem.IsChecked = keys.HasFlag(DuplicateKeys.NameWithoutExtension);
        DupSize.IsChecked = keys.HasFlag(DuplicateKeys.Size);
        DupDate.IsChecked = keys.HasFlag(DuplicateKeys.DateTaken);
        DupCamera.IsChecked = keys.HasFlag(DuplicateKeys.Camera);
        DupContent.IsChecked = keys.HasFlag(DuplicateKeys.Content);
        DupDistance.Value = Math.Clamp(_settings.DuplicateDistance, 0, 12);
        (_settings.DuplicateLookAlike ? DupModeLooks : DupModeCopies).IsChecked = true;
        (_settings.DuplicateList ? DupViewList : DupViewThumbs).IsChecked = true;
        DupUseFilter.IsChecked = _settings.DuplicateUseFilter;
        _duplicatesReady = true;
        UpdateDuplicateMode();
        UpdateDuplicateView();
    }

    private bool LookAlikeMode => DupModeLooks.IsChecked == true;
    private bool ThumbnailView => DupViewThumbs.IsChecked == true;

    private void OnDupModeChanged(object sender, RoutedEventArgs e)
    {
        if (_duplicatesReady)
            UpdateDuplicateMode();
    }

    private void UpdateDuplicateMode()
    {
        var looks = LookAlikeMode;
        _settings.DuplicateLookAlike = looks;
        foreach (var box in new[] { DupName, DupStem, DupSize, DupDate, DupCamera, DupContent })
            box.IsEnabled = !looks;
        DupHashButton.IsEnabled = !looks;
        DupDistance.IsEnabled = looks;
        UpdateDistanceText();
    }

    private void OnDupDistanceChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_duplicatesReady)
            return;
        _settings.DuplicateDistance = (int)DupDistance.Value;
        UpdateDistanceText();
    }

    private void UpdateDistanceText()
    {
        var d = (int)DupDistance.Value;
        DupDistanceText.Text = d == 0 ? "the same fingerprint" : $"up to {d} of 64 bits apart";
        DupDistanceText.Opacity = LookAlikeMode ? 1 : 0.5;
    }

    private void OnDupViewChanged(object sender, RoutedEventArgs e)
    {
        if (_duplicatesReady)
            UpdateDuplicateView();
    }

    private void UpdateDuplicateView()
    {
        // The selection of the view being left, carried over to the one being shown.
        var selected = (_settings.DuplicateList
                ? DuplicatesGrid.SelectedItems.OfType<FileRow>()
                : _duplicateGroups.SelectMany(g => g.Items).Where(i => i.IsSelected).Select(i => i.Row))
            .Select(r => r.Id).ToHashSet();
        _settings.DuplicateList = !ThumbnailView;
        DuplicateGroups.Visibility = ThumbnailView ? Visibility.Visible : Visibility.Collapsed;
        DuplicatesGrid.Visibility = ThumbnailView ? Visibility.Collapsed : Visibility.Visible;
        if (ThumbnailView)
        {
            foreach (var item in _duplicateGroups.SelectMany(g => g.Items))
                item.IsSelected = selected.Contains(item.Row.Id);
        }
        else if (DuplicatesGrid.ItemsSource is List<FileRow> rows)
        {
            DuplicatesGrid.SelectedItems.Clear();
            foreach (var row in rows.Where(r => selected.Contains(r.Id)))
                DuplicatesGrid.SelectedItems.Add(row);
        }
    }

    private FileFilter DuplicatesFilter() => DupUseFilter.IsChecked == true ? CurrentFilter() : new FileFilter();

    private void OnDupFilterChanged(object sender, RoutedEventArgs e)
    {
        if (!_duplicatesReady)
            return;
        _settings.DuplicateUseFilter = DupUseFilter.IsChecked == true;
        RefreshDuplicates();
    }

    /// <summary>Finds again when groups are shown and the criteria they were limited to have changed since.</summary>
    private void RefreshDuplicates()
    {
        if (_busy is null && HasDatabase && DuplicatesGrid.ItemsSource is not null && DuplicatesFilter() != _duplicatesFilter)
            OnFindDuplicates(this, new RoutedEventArgs());
    }

    private DuplicateKeys ChosenKeys()
    {
        var keys = DuplicateKeys.None;
        if (DupName.IsChecked == true) keys |= DuplicateKeys.Name;
        if (DupStem.IsChecked == true) keys |= DuplicateKeys.NameWithoutExtension;
        if (DupSize.IsChecked == true) keys |= DuplicateKeys.Size;
        if (DupDate.IsChecked == true) keys |= DuplicateKeys.DateTaken;
        if (DupCamera.IsChecked == true) keys |= DuplicateKeys.Camera;
        if (DupContent.IsChecked == true) keys |= DuplicateKeys.Content;
        _settings.DuplicateKeys = (int)keys;
        return keys;
    }

    private async void OnFindDuplicates(object sender, RoutedEventArgs e)
    {
        var filter = _duplicatesFilter = DuplicatesFilter();
        var database = _loadedDatabase;
        List<DuplicateGroup>? groups = null;
        if (LookAlikeMode)
        {
            var distance = (int)DupDistance.Value;
            long missing = 0;
            if (!await RunBusy("Finding photos that look alike...", async token => await Task.Run(() =>
                {
                    groups = Duplicates.FindLookAlikes(database, distance, filter, token);
                    missing = Duplicates.CountWithoutDHash(database, filter);
                })))
                return;
            ShowDuplicates(groups!, lookAlike: true, missing);
        }
        else
        {
            var keys = ChosenKeys();
            if (keys == DuplicateKeys.None)
            {
                DuplicatesStatus.Text = "Tick at least one thing duplicates must share.";
                return;
            }
            if (!await RunBusy("Finding duplicates...", async token => groups = await Task.Run(() =>
                    Duplicates.Find(database, keys, filter, cancellationToken: token))))
                return;
            ShowDuplicates(groups!, lookAlike: false, 0);
        }
        Status("");
    }

    private void ShowDuplicates(List<DuplicateGroup> groups, bool lookAlike, long withoutFingerprint)
    {
        var rows = groups.SelectMany(g => g.Files).ToList();
        DuplicatesGrid.ItemsSource = rows;
        var cloud = _settings.ReadCloudFiles;
        _duplicateGroups = groups
            .Select(g => new DuplicateGroupItem(GroupTitle(g, lookAlike), g.Files.Select(f => new ThumbItem(f, cloud)).ToList()))
            .ToList();
        DuplicateGroups.ItemsSource = _duplicateGroups;
        if (_duplicateGroups.Count > 0)
            DuplicateGroups.ScrollIntoView(_duplicateGroups[0]);

        var unhashed = rows.Count(r => r.Sha256 is null);
        var missing = withoutFingerprint > 0
            ? $" · {withoutFingerprint:N0} photos have no fingerprint yet: scan again with Image quality on to include them"
            : "";
        DuplicatesStatus.Text = groups.Count == 0
            ? (lookAlike ? "No photos that look alike." : "No duplicates found.") + missing
            : lookAlike
                ? $"{groups.Count:N0} groups, {rows.Count:N0} photos that look alike" + missing
                : $"{groups.Count:N0} groups, {rows.Count:N0} files, {Format.Bytes(groups.Sum(g => g.Wasted))} in extra copies" +
                  (DupContent.IsChecked != true && unhashed > 0 ? $" · {unhashed:N0} not hashed yet: probable, not proven, duplicates" : "");
        if (_duplicatesFilter != new FileFilter())
            DuplicatesStatus.Text = "Among the files matching the Files filters: " + DuplicatesStatus.Text;
        DuplicatesStatus.ToolTip = DuplicatesStatus.Text;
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
    private List<FileRow> SelectedDuplicates() => ThumbnailView
        ? _duplicateGroups.SelectMany(g => g.Items).Where(i => i.IsSelected).Select(i => i.Row).ToList()
        : DuplicatesGrid.SelectedItems.OfType<FileRow>().ToList();

    private void RemoveFromDuplicateGroups(HashSet<long> ids)
    {
        if (!_duplicateGroups.SelectMany(g => g.Items).Any(i => ids.Contains(i.Row.Id)))
            return;
        // A group with one photo left has nothing to compare it with.
        _duplicateGroups = _duplicateGroups
            .Select(g => new DuplicateGroupItem(g.Title, g.Items.Where(i => !ids.Contains(i.Row.Id)).ToList()))
            .Where(g => g.Items.Count > 1)
            .ToList();
        DuplicateGroups.ItemsSource = _duplicateGroups;
    }

    private async void OnHashDuplicates(object sender, RoutedEventArgs e)
    {
        var keys = ChosenKeys() & ~DuplicateKeys.Content;
        var filter = DuplicatesFilter();
        var database = _loadedDatabase;
        var cloud = CloudBox.IsChecked == true;
        var parallelism = Parallelism > 0 ? Parallelism : 4;
        var hashed = 0;
        var progress = FileProgress("Hashing");
        if (!await RunBusy("Finding the files to hash...", async token =>
                hashed = await Task.Run(() => Duplicates.HashCandidatesAsync(database, keys, filter, cloud, parallelism, progress, token))))
            return;
        Status($"Hashed {hashed:N0} files. Tick \"contents (hash)\" and Find to see the proven duplicates.");
        DupContent.IsChecked = true;
        OnFindDuplicates(sender, e);
    }

    private void OnSelectExtraCopies(object sender, RoutedEventArgs e)
    {
        if (DuplicatesGrid.ItemsSource is not List<FileRow> rows)
            return;
        if (ThumbnailView)
        {
            foreach (var item in _duplicateGroups.SelectMany(g => g.Items))
                item.IsSelected = !item.Row.Keep;
        }
        else
        {
            DuplicatesGrid.SelectedItems.Clear();
            foreach (var row in rows.Where(r => !r.Keep))
                DuplicatesGrid.SelectedItems.Add(row);
            DuplicatesGrid.Focus();
        }
        var extra = SelectedDuplicates();
        DuplicatesStatus.Text = $"{extra.Count:N0} extra {(LookAlikeMode ? "photos" : "copies")} selected, {Format.Bytes(extra.Sum(r => r.Size))}.";
    }

    private void OnDeleteDuplicates(object sender, RoutedEventArgs e) => DeleteSelectedDuplicates();

    private void DeleteSelectedDuplicates()
    {
        var selected = SelectedDuplicates();
        if (selected.Count == 0)
        {
            DuplicatesStatus.Text = "Select the files to delete first, for instance with \"Select extra copies\".";
            return;
        }
        if (WouldEmptyGroups(selected) && !Confirm("Every file of at least one group is selected, so no copy of it would be kept. Delete anyway?", MessageBoxImage.Warning))
            return;
        _ = DeleteRows(selected);
    }

    private void OnMoveDuplicates(object sender, RoutedEventArgs e)
    {
        var selected = SelectedDuplicates();
        if (selected.Count > 0)
            _ = TransferRows(selected, PlanMode.Move);
    }

    private void OnShowDuplicate(object sender, RoutedEventArgs e)
    {
        if (SelectedDuplicates().FirstOrDefault() is { } row)
            ShowInExplorer(row.Path);
    }

    private bool WouldEmptyGroups(List<FileRow> selected)
    {
        if (DuplicatesGrid.ItemsSource is not List<FileRow> rows)
            return false;
        var ids = selected.Select(r => r.Id).ToHashSet();
        return rows.GroupBy(r => r.Group).Any(g => g.All(r => ids.Contains(r.Id)));
    }

    private void OnExportDuplicates(object sender, RoutedEventArgs e)
    {
        var selected = SelectedDuplicates();
        ExportCsv(selected.Count > 0 ? selected : DuplicatesGrid.ItemsSource as List<FileRow> ?? [], "Duplicates");
    }

    // ---- The thumbnail view, as in PhotoSearch

    /// <summary>A plain click in one group clears the selection in the others; Ctrl or Shift adds to it.</summary>
    private void OnThumbSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 0 || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
            return;
        var list = (ListBox)sender;
        foreach (var group in _duplicateGroups.Where(g => !ReferenceEquals(g.Items, list.ItemsSource)))
            foreach (var item in group.Items)
                item.IsSelected = false;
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
            DeleteSelectedDuplicates();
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
        var group = _duplicateGroups.FirstOrDefault(g => g.Items.Contains(item));
        if (group is null)
            return;
        var photos = group.Items.Where(i => i.Row.Kind == FileKinds.Image).Select(i => i.Row).ToList();
        if (!photos.Contains(item.Row))
        {
            OpenFile(item.Row.Path);
            return;
        }
        if (Monitors.ForWindow(this) is not { } monitor)
            return;
        var viewer = new PhotoViewer(photos, photos.IndexOf(item.Row), monitor, _settings.ReadCloudFiles, null);
        viewer.Closed += (_, _) => Activate();
        viewer.Show();
    }

    /// <summary>The inner lists of photos don't scroll; the wheel scrolls the list of groups instead.</summary>
    private void OnInnerListMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled)
            return;
        e.Handled = true;
        DuplicateGroups.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = MouseWheelEvent,
            Source = sender,
        });
    }
}
