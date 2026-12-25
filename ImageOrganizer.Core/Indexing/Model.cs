using ImageOrganizer.Core.Geo;

namespace ImageOrganizer.Core;

/// <summary>What to scan and how.</summary>
public sealed record ScanOptions(string Root, string DatabasePath)
{
    /// <summary>Files read at the same time. 0 picks a value for the drive (see <see cref="DriveProbe"/>).</summary>
    public int Parallelism { get; init; }

    /// <summary>Include files and folders marked hidden or system.</summary>
    public bool IncludeHidden { get; init; } = true;

    /// <summary>Also store every raw tag the readers find, as name/value rows.</summary>
    public bool StoreAllTags { get; init; }

    /// <summary>Read JPEGs to the end to find ones cut off before the end of their image data.</summary>
    public bool VerifyJpegs { get; init; }

    /// <summary>
    /// Decode photos (see <see cref="ImageQuality.Extensions"/>) to measure sharpness, brightness and contrast and flag
    /// blurry, dark, bright, flat or damaged ones. Decoding reads the whole file, so it is far slower than the headers.
    /// When on, a rescan also reads unchanged photos that have no quality yet.
    /// </summary>
    public bool CheckQuality { get; init; } = true;

    /// <summary>
    /// Open cloud placeholders (OneDrive, iCloud, Dropbox: files that are reparse points or marked offline or
    /// recall-on-access) to read their metadata. Off by default, because opening one makes the provider
    /// download it. Their name, size and dates are recorded either way.
    /// </summary>
    public bool ReadCloudFiles { get; init; }

    /// <summary>Read every file again, even those unchanged since the last scan.</summary>
    public bool FullRescan { get; init; }

    /// <summary>When set, the GPS position of every photo and video read gets its place while it is stored.</summary>
    public IPlaceLocator? Locator { get; init; }

    /// <summary>How many files can wait between the steps of a scan.</summary>
    internal int QueueSize { get; init; } = 4000;
}

/// <summary>A snapshot of a running scan. Counters only grow.</summary>
public sealed record ScanProgress(
    ScanPhase Phase,
    long Found,
    long Processed,
    long Unchanged,
    long Errors,
    long BytesFound,
    long Located,
    string? Current,
    TimeSpan Elapsed);

public enum ScanPhase { Scanning, Finishing, Done }

public sealed record ScanResult(
    long ScanId,
    long Seen,
    long Added,
    long Updated,
    long Unchanged,
    long Removed,
    long Located,
    long Errors,
    long BytesTotal,
    int Parallelism,
    string DriveDescription,
    bool Cancelled,
    TimeSpan Elapsed)
{
    /// <summary>Folders that couldn't be listed (access denied, drive gone). What the database has of them is kept.</summary>
    public int UnreadFolders { get; init; }
}

/// <summary>One file found on disk, with what the enumeration already knows about it.</summary>
internal sealed record FoundFile(
    string Path,
    string Directory,
    string Name,
    long Size,
    DateTime CreatedUtc,
    DateTime ModifiedUtc,
    DateTime AccessedUtc,
    FileAttributes Attributes,
    long? ExistingId);

/// <summary>A GPS position read from a file.</summary>
internal sealed record GpsPosition(double Latitude, double Longitude, double? Altitude, string Source);

/// <summary>A file with its metadata read, ready to be written.</summary>
internal sealed class ProcessedFile
{
    public required FoundFile File { get; init; }
    public required string Extension { get; init; }
    public required string Kind { get; init; }
    public string? DetectedType { get; set; }
    public string? ContentType { get; set; }
    public string? Problem { get; set; }
    public bool FullCheck { get; set; }
    public string? Error { get; set; }
    public List<DateCandidate> Dates { get; } = [];
    public string? BestDate { get; set; }
    public string? BestDateSource { get; set; }
    public GpsPosition? Gps { get; set; }
    public PlaceInfo? Place { get; set; }
    public string? LocatedWith { get; set; }
    public Dictionary<string, object?>? Image { get; set; }
    public Dictionary<string, object?>? Media { get; set; }
    public Dictionary<string, object?>? Document { get; set; }
    public Dictionary<string, object?>? Executable { get; set; }
    public List<(string Directory, string Name, string Value)>? Tags { get; set; }

    /// <summary>True when the quality check was made (or tried), so a row goes to image_quality.</summary>
    public bool QualityChecked { get; set; }
    public QualityReport? Quality { get; set; }

    /// <summary>Why the picture couldn't be measured, when it couldn't.</summary>
    public string? QualityError { get; set; }
}
