using System.Windows;
using ImageOrganizer.Core;
using ImageOrganizer.Core.Geo;

namespace ImageOrganizer.Wpf;

/// <summary>
/// What a pane may use of the window it is in: the open database, the settings, the criteria on the Files pane, and the
/// progress line and log that every operation reports to. A pane that knows only this doesn't depend on the other panes.
/// </summary>
public interface IWorkspace
{
    /// <summary>The window itself, to own dialogs and other windows.</summary>
    Window Window { get; }

    Settings Settings { get; }

    /// <summary>The path of the open database; empty when none is.</summary>
    string Database { get; }

    /// <summary>A database is open and its file is still there.</summary>
    bool HasDatabase { get; }

    /// <summary>
    /// Opens a database instead of the one that is open. One that isn't there is only made when <paramref name="create"/>
    /// is set; otherwise none is open then.
    /// </summary>
    void OpenDatabase(string path, bool create);

    /// <summary>Call after scanned folders in the open database got another place: remembers them there, and empties the lists with the old paths.</summary>
    void FoldersMoved(IReadOnlyList<FolderMove> moves);

    /// <summary>The criteria on the Files pane as they are now.</summary>
    FileFilter Filter { get; }

    /// <summary>"Read cloud files" on the Scan pane: online-only files may be opened, which downloads them.</summary>
    bool ReadCloudFiles { get; }

    /// <summary>"Parallel reads" on the Scan pane; 0 is Auto.</summary>
    int Parallelism { get; }

    /// <summary>The GeoNames index, which the Places pane looks after.</summary>
    PlaceIndex Places { get; }

    /// <summary>A long operation is running.</summary>
    bool IsBusy { get; }

    bool Confirm(string text, MessageBoxImage image = MessageBoxImage.Question);

    /// <summary>Runs one long operation at a time, with progress and Cancel. False when it was cancelled, failed or couldn't start.</summary>
    Task<bool> RunBusy(string starting, Func<CancellationToken, Task> work);

    /// <summary>A progress reporter for operations that count files.</summary>
    IProgress<OperationProgress> FileProgress(string verb);

    /// <summary>Shows how far the running operation is, for one that counts something else.</summary>
    /// <param name="percent">Null while that isn't known.</param>
    void ShowProgress(double? percent, string text, string? current);

    /// <summary>Shows a text on the line at the bottom.</summary>
    void Status(string text);

    /// <summary>Adds lines to the Log pane, below a heading with the time.</summary>
    void Log(IEnumerable<string> lines, string? heading = null);

    /// <summary>Logs what an operation did to the files, and shows its summary.</summary>
    void LogResult(string heading, OperationResult result, string verb);

    /// <summary>Asks, then sends the files to the Recycle Bin and takes them out of every list.</summary>
    Task DeleteFiles(IReadOnlyList<FileRow> files);

    /// <summary>Asks where to or what names, shows the plan, then copies, moves or renames the files.</summary>
    Task TransferFiles(IReadOnlyList<FileRow> files, PlanMode mode);

    /// <summary>Asks where to, then saves the list as CSV.</summary>
    void ExportCsv(IEnumerable<FileRow> files, string name);

    /// <summary>Saves a text file, and says whether that worked.</summary>
    void SaveText(string path, string text);

    /// <summary>Goes to the Files pane and lists the files of a country, region or place.</summary>
    void ShowFilesOf(PlaceStat place);

    /// <summary>Call after changing the database, so that every pane shows what is there now.</summary>
    /// <param name="moved">The files that got other paths, if any, so that the other lists can follow.</param>
    void DatabaseChanged(IReadOnlyCollection<FileRow>? moved = null);
}
