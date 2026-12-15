namespace MetaFileIndexer.Core.Geo;

/// <summary>
/// Where the GeoNames files and the index cache live, and how the index is built from them. By default the
/// files are downloaded into <c>%LOCALAPPDATA%\MetaFileIndexer\GeoData</c> and the index is saved next to them
/// as <c>index.bin</c>, so later starts load it in about half a second instead of building it again.
/// </summary>
public sealed class GeoData
{
    public static string DefaultFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MetaFileIndexer", "GeoData");

    /// <param name="sources">Folders, .zip and .txt files in priority order; empty means <see cref="DataFolder"/>.</param>
    /// <param name="dataFolder">Where downloads go; null means <see cref="DefaultFolder"/>.</param>
    /// <param name="cacheFile">The saved index; null means index.bin in the data folder's parent.</param>
    public GeoData(IEnumerable<string>? sources = null, string? dataFolder = null, string? cacheFile = null)
    {
        DataFolder = string.IsNullOrWhiteSpace(dataFolder) ? DefaultFolder : dataFolder;
        var list = (sources ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        Sources = list.Count > 0 ? list : [DataFolder];
        CacheFile = cacheFile ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(DataFolder))!, "index.bin");
    }

    public string DataFolder { get; }
    public IReadOnlyList<string> Sources { get; }
    public string CacheFile { get; }

    /// <summary>What the sources resolve to right now: the files, what each holds, and what is missing.</summary>
    public SourceSet Resolve() => GeoSources.Resolve(Sources.Where(s => Directory.Exists(s) || File.Exists(s)));

    /// <summary>Whether there is anything to build an index from.</summary>
    public bool HasPlaces => Resolve().Places.Any();

    /// <summary>Downloads files from GeoNames into the data folder (the starter set when none are named).</summary>
    public Task DownloadAsync(IEnumerable<string>? files = null, IProgress<(string File, long Done, long? Total)>? progress = null,
        CancellationToken cancellationToken = default) =>
        GeoNamesDownload.DownloadAsync(files ?? GeoNamesDownload.StarterFiles, DataFolder, progress, cancellationToken);

    /// <summary>
    /// Loads the saved index when it was built from exactly the current source files, and otherwise builds it
    /// and saves it. Returns null when there are no place tables.
    /// </summary>
    public async Task<GeoIndex?> LoadAsync(bool forceRebuild = false, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var set = Resolve();
        if (!set.Places.Any())
            return null;
        return await GeoIndex.LoadOrBuildAsync(set, CacheFile, forceRebuild, progress, cancellationToken);
    }
}
