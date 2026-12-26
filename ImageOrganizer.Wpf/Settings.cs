using System.IO;
using ImageOrganizer.Core;
using ImageOrganizer.Wpf.Ui;

namespace ImageOrganizer.Wpf;

/// <summary>Remembered between runs, in %APPDATA%\ImageOrganizer\settings.json.</summary>
public sealed class Settings
{
    public string? DatabasePath { get; set; }
    public List<string> RecentFolders { get; set; } = [];
    /// <summary>Scanned folders whose database isn't in the folder itself, and where it is.</summary>
    public Dictionary<string, string> FolderDatabases { get; set; } = [];
    public int Parallelism { get; set; }
    public bool IncludeHidden { get; set; } = true;
    public bool StoreAllTags { get; set; }
    public bool VerifyJpegs { get; set; }
    public bool CheckQuality { get; set; } = true;
    public bool ReadCloudFiles { get; set; }
    public bool LocateWhileScanning { get; set; } = true;

    /// <summary>GeoNames sources in priority order; empty means the download folder.</summary>
    public List<string> GeoSources { get; set; } = [];
    public bool PopulatedPlacesOnly { get; set; } = true;
    public bool LoadGeoIndexAtStart { get; set; } = true;

    public string? LastTargetFolder { get; set; }
    public string FolderPattern { get; set; } = @"{date:yyyy}\{date:MM}";
    public string RenamePattern { get; set; } = "{date:yyyy-MM-dd HH.mm.ss}";
    public DuplicateKeys DuplicateKeys { get; set; } = DuplicateKeys.Size | DuplicateKeys.Content;
    public bool DuplicateLookAlike { get; set; }
    public int DuplicateDistance { get; set; } = 4;
    public bool DuplicateList { get; set; }
    public bool DuplicateUseFilter { get; set; } = true;
    public bool FixUseFilter { get; set; } = true;
    public bool SetDatesOnCopy { get; set; }

    // Export tab: every file of a kind into folders below an output folder.
    public string? ExportFolder { get; set; }
    public string ExportPattern { get; set; } = @"{yyyy}\{mm}";
    /// <summary>{name}, the default, keeps the names as they are.</summary>
    public string ExportNamePattern { get; set; } = "{name}";
    public bool ExportUseFileDate { get; set; } = true;
    public ExportFiles ExportFiles { get; set; }
    public bool ExportMove { get; set; }
    public bool ExportSkipExisting { get; set; } = true;
    public bool ExportSkipDuplicates { get; set; } = true;
    public bool ExportSetDates { get; set; }
    public bool ExportSkipCloud { get; set; } = true;

    // The preview and map beside the lists of files.
    public PanelSettings FilesPanel { get; set; } = new();
    public PanelSettings DuplicatesPanel { get; set; } = new();

    // How versions up to 3.0.5 kept FilesPanel: read, but not written any more.
    public bool ShowFilesPanel { set => FilesPanel.Shown = value; }
    public double FilesPanelWidth { set => FilesPanel.Width = value; }
    public bool FilesPanelPoppedOut { set => FilesPanel.PoppedOut = value; }
    public string? FilesPanelMonitor { set => FilesPanel.Monitor = value; }
    public bool FilesMapShown { set => FilesPanel.MapShown = value; }

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ImageOrganizer", "settings.json");

    /// <summary>Where the app kept them under its earlier names, newest first; read until Image Organizer saves its own.</summary>
    private static readonly string[] LegacyFilePaths = new[] { "ImageManager", "MetaFileIndexer" }.Select(name => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), name, "settings.json")).ToArray();

    private static readonly JsonFile<Settings> Stored = new(FilePath);

    public static Settings Load() => Stored.Load(LegacyFilePaths);

    public void Save() => Stored.Save(this);

    public string? DatabaseOf(string folder) =>
        FolderDatabases.FirstOrDefault(p => string.Equals(p.Key, folder, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>Remembers where a folder's database is; null when it is in the folder, where it is found anyway.</summary>
    public void SetDatabaseOf(string folder, string? database)
    {
        foreach (var key in FolderDatabases.Keys.Where(k => string.Equals(k, folder, StringComparison.OrdinalIgnoreCase)).ToList())
            FolderDatabases.Remove(key);
        if (database is not null)
            FolderDatabases[folder] = database;
    }

    /// <summary>A scanned folder is at another place: it stays among the recent folders, and its database is remembered there.</summary>
    public void FollowMove(FolderMove move, string database)
    {
        for (var i = 0; i < RecentFolders.Count; i++)
            if (DatabaseLocation.IsSame(RecentFolders[i], move.From))
                RecentFolders[i] = move.To;
        RecentFolders = RecentFolders.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        SetDatabaseOf(move.From, null);
        SetDatabaseOf(move.To, DatabaseLocation.IsSame(database, DatabaseLocation.For(move.To)) ? null : database);
    }

    public void AddRecentFolder(string folder)
    {
        RecentFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        RecentFolders.Insert(0, folder);
        if (RecentFolders.Count > 15)
            RecentFolders.RemoveRange(15, RecentFolders.Count - 15);
    }
}
