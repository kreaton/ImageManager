using System.Windows.Controls;
using ImageOrganizer.Core;

namespace ImageOrganizer.Wpf.Ui;

/// <summary>
/// "Only files matching the Files filters", which works the same on every pane that has it: it is remembered, and a list
/// that is shown is searched for again when it is ticked or unticked, or when the pane is shown and the criteria on the
/// Files pane have changed since.
/// </summary>
internal sealed class FilesFilterChoice
{
    private readonly UserControl _pane;
    private readonly CheckBox _box;
    private readonly IWorkspace _workspace;
    private readonly Func<bool> _listed;
    private readonly Func<Task> _find;

    /// <summary>What the last search was limited to.</summary>
    private FileFilter _used = new();

    /// <param name="ticked">The choice as it was left.</param>
    /// <param name="keep">Puts the choice in the settings.</param>
    /// <param name="listed">Whether the pane has a list that can be out of date.</param>
    /// <param name="find">Searches again; it calls <see cref="Use"/>.</param>
    public FilesFilterChoice(UserControl pane, CheckBox box, IWorkspace workspace, bool ticked, Action<bool> keep, Func<bool> listed, Func<Task> find)
    {
        (_pane, _box, _workspace, _listed, _find) = (pane, box, workspace, listed, find);
        box.IsChecked = ticked;
        box.Checked += (_, _) => Choose();
        box.Unchecked += (_, _) => Choose();
        pane.IsVisibleChanged += (_, _) => FindIfChanged();

        void Choose()
        {
            keep(box.IsChecked == true);
            FindIfChanged();
        }
    }

    /// <summary>The criteria as they are now, or none when the box isn't ticked.</summary>
    public FileFilter Current => _box.IsChecked == true ? _workspace.Filter : new FileFilter();

    /// <summary>What to limit a search to that starts now.</summary>
    public FileFilter Use() => _used = Current;

    /// <summary>To put before what a search found: says so when it only looked at some of the files.</summary>
    public static string Among(FileFilter filter) => filter.IsEmpty ? "" : "Among the files matching the Files filters: ";

    private void FindIfChanged()
    {
        if (_pane.IsVisible && _workspace is { IsBusy: false, HasDatabase: true } && _listed() && Current != _used)
            _ = _find();
    }
}
