using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Threading;
using ImageOrganizer.Core;
using ImageOrganizer.Wpf.Ui;

namespace ImageOrganizer.Wpf.Panes;

/// <summary>
/// The Duplicates pane's preview and map (see <see cref="PanelHost"/>), following the selection in the thumbnails or the
/// list, and the full-screen viewer, which goes through a group.
/// </summary>
public partial class DuplicatesPane
{
    private PanelHost? _panel;

    /// <summary>The file selected last, which is the one previewed when several are.</summary>
    private FileRow? _lastSelected;
    private bool _previewPending;

    private void InitPanel() => _panel = new PanelHost(Workspace, Settings.DuplicatesPanel, new PanelParts
    {
        Pane = this,
        Docked = DockedPanel,
        Splitter = Splitter,
        Column = PanelColumn,
        Toggle = PanelToggle,
        Listed = ListedRows,
        Current = Previewed,
        Select = SelectRow,
        OpenViewer = () => OpenViewer(Previewed().File),
        OnlyWithPane = true,
    });

    private IReadOnlyList<FileRow> ListedRows() => RowsGrid.ItemsSource as IReadOnlyList<FileRow> ?? [];

    private (FileRow? File, int Selected) Previewed()
    {
        var selected = SelectedFiles();
        return (_lastSelected is { } last && selected.Contains(last) ? last : selected.FirstOrDefault(), selected.Count);
    }

    /// <summary>Shows the selected file, once after any number of changes: a click can change many thumbnails.</summary>
    private void PreviewSelected()
    {
        if (_previewPending || _panel is null)
            return;
        _previewPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            _previewPending = false;
            var (file, selected) = Previewed();
            _panel.Preview(file, selected);
        });
    }

    private void OnThumbChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ThumbItem.IsSelected) || sender is not ThumbItem item)
            return;
        if (item.IsSelected)
            _lastSelected = item.Row;
        PreviewSelected();
    }

    private void OnRowsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[^1] is FileRow row)
            _lastSelected = row;
        PreviewSelected();
    }

    /// <summary>Selects one file, in whichever view is shown.</summary>
    private void SelectRow(FileRow row)
    {
        if (ThumbnailView)
        {
            foreach (var item in _groups.SelectMany(g => g.Items))
                item.IsSelected = item.Row == row;
            if (_groups.FirstOrDefault(g => g.Items.Any(i => i.Row == row)) is { } group)
                GroupsList.ScrollIntoView(group);
        }
        else
        {
            RowsGrid.SelectedItem = row;
            RowsGrid.ScrollIntoView(row);
        }
    }

    /// <summary>
    /// Opens the photos of a file's group full screen, starting with it, to compare them with the arrow keys; or just the
    /// selected photos when several are.
    /// </summary>
    private void OpenViewer(FileRow? file)
    {
        var selected = SelectedFiles().ToHashSet();
        var browseSelection = selected.Count > 1;
        var photos = ListedRows()
            .Where(r => r.Kind == FileKinds.Image && (browseSelection ? selected.Contains(r) : r.Group == file?.Group))
            .ToList();
        PanelHost.OpenViewer(Workspace, photos, browseSelection ? null : file, browseSelection ? row => _panel?.Preview(row, selected.Count) : SelectRow);
    }
}
