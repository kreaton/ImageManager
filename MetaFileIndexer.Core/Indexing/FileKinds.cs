namespace MetaFileIndexer.Core;

/// <summary>Sorts files into broad kinds by extension, and says which reader handles them.</summary>
public static class FileKinds
{
    public const string Image = "image", Video = "video", Audio = "audio", Document = "document",
        Executable = "executable", Archive = "archive", Code = "code", Text = "text", Other = "other";

    private static readonly Dictionary<string, string> ByExtension = Build();

    /// <summary>Images and videos whose embedded metadata MetadataExtractor reads.</summary>
    internal static readonly HashSet<string> MetadataExtractorTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jpe", "jfif", "heic", "heif", "avif", "png", "gif", "bmp", "tif", "tiff", "webp", "ico", "psd",
        "dng", "cr2", "cr3", "nef", "arw", "orf", "rw2", "raf", "pef", "srw", "x3f", "crw", "nrw", "eps",
        "mov", "mp4", "m4v", "3gp", "avi", "wav",
    };

    /// <summary>Audio and video whose properties and tags TagLib# reads.</summary>
    internal static readonly HashSet<string> TagLibTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp3", "flac", "m4a", "m4b", "aac", "ogg", "oga", "opus", "wav", "wma", "aif", "aiff", "ape", "wv", "dsf", "mpc",
        "mp4", "m4v", "mov", "3gp", "mkv", "webm", "avi", "wmv", "asf", "mpg", "mpeg",
    };

    internal static readonly HashSet<string> OfficeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "docx", "docm", "dotx", "xlsx", "xlsm", "xltx", "pptx", "pptm", "potx", "vsdx",
    };

    internal static readonly HashSet<string> PeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "dll", "sys", "ocx", "scr", "cpl", "drv", "mui", "efi",
    };

    public static string Of(string extension) => ByExtension.GetValueOrDefault(extension, Other);

    /// <summary>"photo.JPG" → "jpg"; no extension → "".</summary>
    public static string ExtensionOf(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot <= 0 || dot == name.Length - 1 ? "" : name[(dot + 1)..].ToLowerInvariant();
    }

    internal static bool HasReader(string extension) =>
        MetadataExtractorTypes.Contains(extension) || TagLibTypes.Contains(extension) ||
        OfficeTypes.Contains(extension) || PeTypes.Contains(extension) || extension == "pdf";

    private static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string kind, string extensions)
        {
            foreach (var extension in extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                map[extension] = kind;
        }
        Add(Image, "jpg jpeg jpe jfif heic heif avif png gif bmp tif tiff webp ico psd svg dng cr2 cr3 nef nrw arw orf rw2 raf pef srw x3f crw eps xcf jxl");
        Add(Video, "mp4 m4v mov 3gp avi mkv webm wmv asf mpg mpeg mts m2ts flv vob");
        Add(Audio, "mp3 flac m4a m4b aac ogg oga opus wav wma aif aiff ape wv dsf mpc mid midi");
        Add(Document, "pdf doc docx docm dotx xls xlsx xlsm xltx ppt pptx pptm potx odt ods odp rtf epub mobi vsdx pages numbers key");
        Add(Executable, "exe dll sys ocx scr cpl drv mui efi msi msix appx com bat cmd ps1 jar apk");
        Add(Archive, "zip 7z rar gz tgz bz2 xz zst tar cab iso img dmg vhd vhdx wim nupkg");
        Add(Code, "cs csproj sln slnx vb fs c h cpp hpp java kt py js mjs ts tsx jsx go rs swift rb php sql xaml razor css scss html htm sh");
        Add(Text, "txt md log csv tsv json xml yaml yml ini cfg conf toml srt");
        return map;
    }
}
