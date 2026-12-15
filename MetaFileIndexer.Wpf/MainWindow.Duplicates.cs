using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MetaFileIndexer.Core;

namespace MetaFileIndexer.Wpf;

public partial class MainWindow
{
    private void InitDuplicates()
    {
        DuplicatesGrid.Columns.Add(new DataGridTextColumn { Header = "Group", Binding = new Binding(nameof(FileRow.Group)), Width = 60 });
        DuplicatesGrid.Columns.Add(new DataGridCheckBoxColumn { Header = "Keep", Binding = new Binding(nameof(FileRow.Keep)), Width = 50 });
        AddFileColumns(DuplicatesGrid);
        DuplicatesGrid.Columns.Add(new DataGridTextColumn { Header = "SHA-256", Binding = new Binding(nameof(FileRow.Sha256)), Width = 200 });

        var keys = (DuplicateKeys)_settings.DuplicateKeys;
        DupName.IsChecked = keys.HasFlag(DuplicateKeys.Name);
        DupStem.IsChecked = keys.HasFlag(DuplicateKeys.NameWithoutExtension);
        DupSize.IsChecked = keys.HasFlag(DuplicateKeys.Size);
        DupDate.IsChecked = keys.HasFlag(DuplicateKeys.DateTaken);
        DupCamera.IsChecked = keys.HasFlag(DuplicateKeys.Camera);
        DupContent.IsChecked = keys.HasFlag(DuplicateKeys.Content);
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
        var keys = ChosenKeys();
        if (keys == DuplicateKeys.None)
        {
            DuplicatesStatus.Text = "Tick at least one thing duplicates must share.";
            return;
        }
        var filter = DupUseFilter.IsChecked == true ? CurrentFilter() : null;
        var database = _loadedDatabase;
        List<DuplicateGroup>? groups = null;
        if (!await RunBusy("Finding duplicates...", async _ => groups = await Task.Run(() => Duplicates.Find(database, keys, filter))))
            return;
        ShowDuplicates(groups!);
        Status("");
    }

    private void ShowDuplicates(List<DuplicateGroup> groups)
    {
        var rows = groups.SelectMany(g => g.Files).ToList();
        DuplicatesGrid.ItemsSource = rows;
        var unhashed = rows.Count(r => r.Sha256 is null);
        DuplicatesStatus.Text = groups.Count == 0
            ? "No duplicates found."
            : $"{groups.Count:N0} groups, {rows.Count:N0} files, {Format.Bytes(groups.Sum(g => g.Wasted))} in extra copies" +
              (DupContent.IsChecked != true && unhashed > 0 ? $" · {unhashed:N0} not hashed yet: probable, not proven, duplicates" : "");
    }

    private async void OnHashDuplicates(object sender, RoutedEventArgs e)
    {
        var keys = ChosenKeys() & ~DuplicateKeys.Content;
        var filter = DupUseFilter.IsChecked == true ? CurrentFilter() : null;
        var database = _loadedDatabase;
        var cloud = CloudBox.IsChecked == true;
        var parallelism = Parallelism > 0 ? Parallelism : 4;
        var hashed = 0;
        var progress = FileProgress("Hashing");
        if (!await RunBusy("Finding the files to hash...", async token =>
                hashed = await Duplicates.HashCandidatesAsync(database, keys, filter, cloud, parallelism, progress, token)))
            return;
        Status($"Hashed {hashed:N0} files. Tick \"contents (hash)\" and Find to see the proven duplicates.");
        DupContent.IsChecked = true;
        OnFindDuplicates(sender, e);
    }

    private void OnSelectExtraCopies(object sender, RoutedEventArgs e)
    {
        DuplicatesGrid.SelectedItems.Clear();
        if (DuplicatesGrid.ItemsSource is not List<FileRow> rows)
            return;
        foreach (var row in rows.Where(r => !r.Keep))
            DuplicatesGrid.SelectedItems.Add(row);
        DuplicatesStatus.Text = $"{DuplicatesGrid.SelectedItems.Count:N0} extra copies selected, " +
                                $"{Format.Bytes(rows.Where(r => !r.Keep).Sum(r => r.Size))}.";
        DuplicatesGrid.Focus();
    }

    private void OnDeleteDuplicates(object sender, RoutedEventArgs e)
    {
        var selected = DuplicatesGrid.SelectedItems.OfType<FileRow>().ToList();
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
        var selected = DuplicatesGrid.SelectedItems.OfType<FileRow>().ToList();
        if (selected.Count > 0)
            _ = TransferRows(selected, PlanMode.Move);
    }

    private bool WouldEmptyGroups(List<FileRow> selected)
    {
        if (DuplicatesGrid.ItemsSource is not List<FileRow> rows)
            return false;
        var ids = selected.Select(r => r.Id).ToHashSet();
        return rows.GroupBy(r => r.Group).Any(g => g.All(r => ids.Contains(r.Id)));
    }

    private void OnExportDuplicates(object sender, RoutedEventArgs e) => ExportCsv(SelectedOrAll(DuplicatesGrid), "Duplicates");
}
