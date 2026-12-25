namespace ImageOrganizer.Core;

/// <summary>
/// Where the app keeps its own data: the GeoNames downloads, the saved place index and the map's browser cache.
/// It is <c>%LOCALAPPDATA%\ImageOrganizer.Data</c>, not <c>%LOCALAPPDATA%\ImageOrganizer</c>, because the
/// installer puts the app itself in that folder by default and removes it all on uninstall.
/// </summary>
public static class AppFolders
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string Data { get; } = Path.Combine(LocalAppData, "ImageOrganizer.Data");

    /// <summary>
    /// Where earlier versions kept the data, newest first: Image Manager, as the app was called in 2.x, Meta File Indexer,
    /// its name before that, and the versions before 0.1.6, whose data folder was also the install folder.
    /// </summary>
    public static IReadOnlyList<string> LegacyFolders { get; } =
        [Path.Combine(LocalAppData, "ImageManager.Data"), Path.Combine(LocalAppData, "MetaFileIndexer.Data"), Path.Combine(LocalAppData, "MetaFileIndexer")];

    private static readonly string[] Items = ["GeoData", "index.bin", "WebView2"];

    /// <summary>
    /// Moves data left by older versions into <see cref="Data"/>, once; anything already there is kept. Only the
    /// app's own items move, never the install (current, packages, Update.exe). Failures leave the old copy where it
    /// was: the downloads can be fetched again and the index rebuilt.
    /// </summary>
    public static void MoveLegacyData()
    {
        foreach (var folder in LegacyFolders)
            MoveLegacyData(folder, Data);
    }

    public static void MoveLegacyData(string from, string to)
    {
        if (!Directory.Exists(from))
            return;
        foreach (var item in Items)
        {
            var source = Path.Combine(from, item);
            var target = Path.Combine(to, item);
            try
            {
                if (Directory.Exists(source) && !Directory.Exists(target))
                {
                    Directory.CreateDirectory(to);
                    Directory.Move(source, target);
                }
                else if (File.Exists(source) && !File.Exists(target))
                {
                    Directory.CreateDirectory(to);
                    File.Move(source, target);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // In use (another copy of the app running) or not allowed: try again next start.
            }
        }
    }

    /// <summary>A path inside an old data folder, pointed at the same place in the new one.</summary>
    public static string Relocate(string path)
    {
        foreach (var folder in LegacyFolders)
        {
            var old = folder + Path.DirectorySeparatorChar;
            if (path.StartsWith(old, StringComparison.OrdinalIgnoreCase)
                && Items.Any(i => path.AsSpan(old.Length).StartsWith(i, StringComparison.OrdinalIgnoreCase)))
                return Path.Combine(Data, path[old.Length..]);
        }
        return path;
    }
}
