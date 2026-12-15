namespace MetaFileIndexer.Core;

/// <summary>
/// Where the app keeps its own data: the GeoNames downloads, the saved place index and the map's browser cache.
/// It is <c>%LOCALAPPDATA%\MetaFileIndexer.Data</c>, not <c>%LOCALAPPDATA%\MetaFileIndexer</c>, because the
/// installer puts the app itself in that folder by default and removes it all on uninstall.
/// </summary>
public static class AppFolders
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string Data { get; } = Path.Combine(LocalAppData, "MetaFileIndexer.Data");

    /// <summary>Where versions before 0.1.6 kept the data, which may also be the install folder.</summary>
    public static string LegacyData { get; } = Path.Combine(LocalAppData, "MetaFileIndexer");

    private static readonly string[] Items = ["GeoData", "index.bin", "WebView2"];

    /// <summary>
    /// Moves data left by older versions into <see cref="Data"/>, once; anything already there is kept. Only the
    /// app's own items move, never the install (current, packages, Update.exe). Failures leave the old copy where it
    /// was: the downloads can be fetched again and the index rebuilt.
    /// </summary>
    public static void MoveLegacyData() => MoveLegacyData(LegacyData, Data);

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

    /// <summary>A path inside the old data folder, pointed at the same place in the new one.</summary>
    public static string Relocate(string path)
    {
        var old = LegacyData + Path.DirectorySeparatorChar;
        return path.StartsWith(old, StringComparison.OrdinalIgnoreCase)
            && Items.Any(i => path.AsSpan(old.Length).StartsWith(i, StringComparison.OrdinalIgnoreCase))
            ? Path.Combine(Data, path[old.Length..])
            : path;
    }
}
