using System.Windows;
using ImageOrganizer.Core;
using ImageOrganizer.Core.Geo;

namespace ImageOrganizer.Wpf;

/// <summary>What the window offers the panes that are controls of their own.</summary>
public partial class MainWindow : IWorkspace
{
    Window IWorkspace.Window => this;
    Settings IWorkspace.Settings => _settings;
    string IWorkspace.Database => _loadedDatabase;
    bool IWorkspace.HasDatabase => HasDatabase;
    bool IWorkspace.IsBusy => _busy is not null;
    FileFilter IWorkspace.Filter => FilesPane.CurrentFilter();
    bool IWorkspace.ReadCloudFiles => ScanPane.ReadCloudFiles;
    PlaceIndex IWorkspace.Places => _places;
    int IWorkspace.Parallelism => ScanPane.Parallelism;

    bool IWorkspace.Confirm(string text, MessageBoxImage image) => Confirm(text, image);
    Task<bool> IWorkspace.RunBusy(string starting, Func<CancellationToken, Task> work) => RunBusy(starting, work);
    IProgress<OperationProgress> IWorkspace.FileProgress(string verb) => FileProgress(verb);
    void IWorkspace.OpenDatabase(string path, bool create) => OpenDatabase(path, create);
    void IWorkspace.FoldersMoved(IReadOnlyList<FolderMove> moves) => FoldersMoved(moves);
    void IWorkspace.ShowProgress(double? percent, string text, string? current) => ShowProgress(percent, text, current);
    void IWorkspace.Log(IEnumerable<string> lines, string? heading) => LogPane.Add(lines, heading);
    void IWorkspace.SaveText(string path, string text) => SaveText(path, text);
    void IWorkspace.LogResult(string heading, OperationResult result, string verb) => LogResult(heading, result, verb);
    void IWorkspace.Status(string text) => Status(text);
    Task IWorkspace.DeleteFiles(IReadOnlyList<FileRow> files) => DeleteRows(files);
    Task IWorkspace.TransferFiles(IReadOnlyList<FileRow> files, PlanMode mode) => TransferRows(files, mode);
    void IWorkspace.ExportCsv(IEnumerable<FileRow> files, string name) => ExportCsv(files, name);

    void IWorkspace.ShowFilesOf(PlaceStat place)
    {
        FilesPane.ShowPlace(place);
        Tabs.SelectedItem = FilesTab;
    }

    void IWorkspace.DatabaseChanged(IReadOnlyCollection<FileRow>? moved)
    {
        if (moved is not null)
            FilesMoved(moved);
        DatabaseChanged();
    }
}
