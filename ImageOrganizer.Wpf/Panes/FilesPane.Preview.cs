using System.Windows.Controls;
using ImageOrganizer.Core;
using ImageOrganizer.Wpf.Ui;

namespace ImageOrganizer.Wpf.Panes;

/// <summary>
/// The Files pane's preview and map (see <see cref="PanelHost"/>), following the list's selection, and the full-screen viewer.
/// </summary>
public partial class FilesPane
{
    private PanelHost? _panel;

    private void InitPanel() => _panel = new PanelHost(Workspace, Settings.FilesPanel, new PanelParts
    {
        Pane = this,
        Docked = DockedPanel,
        Splitter = Splitter,
        Column = PanelColumn,
        Toggle = PanelToggle,
        Listed = ListedRows,
        Current = () => (RowsGrid.SelectedItem as FileRow, RowsGrid.SelectedItems.Count),
        Select = SelectRow,
        OpenViewer = OpenViewer,
    });

    private void SelectRow(FileRow row)
    {
        RowsGrid.SelectedItem = row;
        RowsGrid.ScrollIntoView(row);
    }

    private IReadOnlyList<FileRow> ListedRows() => RowsGrid.ItemsSource as IReadOnlyList<FileRow> ?? [];

    /// <summary>After a search or a change to the list.</summary>
    private void ShowOnMap(bool fit) => _panel?.ShowFiles(fit);

    private void ShowPreview(FileRow? row) => _panel?.Preview(row, RowsGrid.SelectedItems.Count);

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // With several selected, show the one just clicked.
        var row = e.AddedItems.Count > 0 ? e.AddedItems[^1] as FileRow : RowsGrid.SelectedItem as FileRow;
        ShowPreview(row);
    }

    /// <summary>
    /// Several photos selected: browse just those. One: browse the listed photos, in the order shown, from that one.
    /// </summary>
    private void OpenViewer()
    {
        var shown = RowsGrid.Items.OfType<FileRow>().Where(r => r.Kind == FileKinds.Image).ToList();
        var selected = RowsGrid.SelectedItems.OfType<FileRow>().Where(r => r.Kind == FileKinds.Image).ToHashSet();
        var browseSelection = selected.Count > 1;
        PanelHost.OpenViewer(Workspace,
            browseSelection ? shown.Where(selected.Contains).ToList() : shown, // in the order shown, not the order clicked
            browseSelection ? null : RowsGrid.SelectedItem as FileRow,
            browseSelection ? ShowPreview : SelectRow,
            () => RowsGrid.Focus());
    }
}
