using System.IO;
using System.Text.Json;

namespace ImageManager.Wpf;

/// <summary>Remembered between runs, in %APPDATA%\ImageManager\settings.json.</summary>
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
    public int DuplicateKeys { get; set; } = 4 | 32; // size and content
    public bool DuplicateLookAlike { get; set; }
    public int DuplicateDistance { get; set; } = 4;
    public bool DuplicateList { get; set; }
    public bool DuplicateUseFilter { get; set; } = true;
    public bool SetDatesOnCopy { get; set; }

    // Export tab: every file of a kind into folders below an output folder.
    public string? ExportFolder { get; set; }
    public string ExportPattern { get; set; } = @"{yyyy}\{mm}";
    /// <summary>{name}, the default, keeps the names as they are.</summary>
    public string ExportNamePattern { get; set; } = "{name}";
    public bool ExportUseFileDate { get; set; } = true;
    /// <summary>0 images, 1 videos, 2 images and videos, 3 files matching the Files filters, 4 every file.</summary>
    public int ExportFiles { get; set; }
    public bool ExportMove { get; set; }
    public bool ExportSkipExisting { get; set; } = true;
    public bool ExportSkipDuplicates { get; set; } = true;
    public bool ExportSetDates { get; set; }
    public bool ExportSkipCloud { get; set; } = true;

    // Files tab: the map and preview panel.
    public bool ShowFilesPanel { get; set; } = true;
    public double FilesPanelWidth { get; set; } = 460;
    /// <summary>In a window of its own (on another screen when there is one) rather than beside the list.</summary>
    public bool FilesPanelPoppedOut { get; set; }
    public string? FilesPanelMonitor { get; set; }
    /// <summary>The map part of the panel shown; folded away by default, leaving the preview the room.</summary>
    public bool FilesMapShown { get; set; }

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ImageManager", "settings.json");

    /// <summary>Where Meta File Indexer, as the app was called before 2.0, kept them; read until Image Manager saves its own.</summary>
    private static readonly string LegacyFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MetaFileIndexer", "settings.json");

    public static Settings Load()
    {
        try
        {
            var path = File.Exists(FilePath) ? FilePath : LegacyFilePath;
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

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

    public void AddRecentFolder(string folder)
    {
        RecentFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        RecentFolders.Insert(0, folder);
        if (RecentFolders.Count > 15)
            RecentFolders.RemoveRange(15, RecentFolders.Count - 15);
    }
}
