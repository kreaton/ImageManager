namespace MetaFileIndexer.Core;

/// <summary>What a file holds, judged by its first bytes rather than its name.</summary>
public enum ContentKind
{
    Unknown,
    Empty,
    Jpeg,
    Heif,
    Png,
    Gif,
    WebP,
    Mp4,
    QuickTime,
}

/// <summary>Recognizes file contents by their signatures, and checks that a JPEG is complete.</summary>
public static class FileContent
{
    /// <summary>Enough for every signature below.</summary>
    public const int HeaderLength = 16;

    private static readonly string[] HeifBrands = ["heic", "heix", "hevc", "hevx", "heim", "heis", "mif1", "msf1"];

    public static ContentKind Detect(ReadOnlySpan<byte> header)
    {
        if (header.IsEmpty)
            return ContentKind.Empty;
        if (header is [0xFF, 0xD8, 0xFF, ..])
            return ContentKind.Jpeg;
        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return ContentKind.Png;
        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8))
            return ContentKind.Gif;
        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
            return ContentKind.WebP;
        if (header.Length >= 12 && header[4..8].SequenceEqual("ftyp"u8))
        {
            var brand = System.Text.Encoding.ASCII.GetString(header[8..12]);
            if (HeifBrands.Contains(brand))
                return ContentKind.Heif;
            return brand == "qt  " ? ContentKind.QuickTime : ContentKind.Mp4;
        }
        // Older QuickTime movies, from cameras such as Panasonic's, have no ftyp box and start
        // straight with one of these atoms.
        if (header.Length >= 8 && QuickTimeAtoms.Contains(System.Text.Encoding.ASCII.GetString(header[4..8])))
            return ContentKind.QuickTime;
        return ContentKind.Unknown;
    }

    private static readonly string[] QuickTimeAtoms = ["moov", "mdat", "wide", "free", "skip", "pnot"];

    /// <summary>Videos can be larger than an array can hold, so they are read from the file as needed.</summary>
    public static bool IsVideo(ContentKind kind) => kind is ContentKind.Mp4 or ContentKind.QuickTime;

    public static ContentKind Detect(string path)
    {
        Span<byte> header = stackalloc byte[HeaderLength];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return Detect(header[..read]);
    }

    /// <summary>The extension a file of this kind should have, or null when there is none.</summary>
    public static string? Extension(ContentKind kind) => kind switch
    {
        ContentKind.Jpeg => ".jpg",
        ContentKind.Heif => ".heic",
        ContentKind.Png => ".png",
        ContentKind.Gif => ".gif",
        ContentKind.WebP => ".webp",
        ContentKind.Mp4 => ".mp4",
        ContentKind.QuickTime => ".mov",
        _ => null,
    };

    /// <summary>Whether the file's extension already fits its contents (.jpeg and .heif count too).</summary>
    public static bool ExtensionFits(string path, ContentKind kind)
    {
        var extension = Path.GetExtension(path);
        bool Is(string e) => extension.Equals(e, StringComparison.OrdinalIgnoreCase);
        return kind switch
        {
            ContentKind.Jpeg => Is(".jpg") || Is(".jpeg"),
            ContentKind.Heif => Is(".heic") || Is(".heif"),
            _ => Extension(kind) is { } e && Is(e),
        };
    }

    /// <summary>
    /// Why a file of this kind can't be a photo (empty, not an image or video, or an incomplete
    /// JPEG), or null when it can.
    /// </summary>
    public static string? Problem(ContentKind kind, ReadOnlySpan<byte> data) => kind switch
    {
        ContentKind.Empty => "empty file",
        ContentKind.Unknown => "not an image or video",
        ContentKind.Jpeg => JpegProblem(data),
        _ => null,
    };

    /// <summary>Whether the extension is one a file of some known kind should have.</summary>
    public static bool IsKnownExtension(string path)
    {
        var extension = Path.GetExtension(path);
        return Enum.GetValues<ContentKind>().Any(k => Extension(k) is { } e && extension.Equals(e, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Walks the JPEG's segments and returns why it can't be a complete photo, or null when it
    /// can. Data after the end marker is allowed: cameras and editors often leave some.
    /// </summary>
    public static string? JpegProblem(ReadOnlySpan<byte> data)
    {
        if (data is not [0xFF, 0xD8, ..])
            return "not a JPEG";

        var pos = 2;
        var sawScan = false;
        while (true)
        {
            if (pos >= data.Length)
                return sawScan ? "truncated: the image data has no end" : "truncated: no image data";
            if (data[pos] != 0xFF)
                return $"damaged: no segment marker at byte {pos}";
            while (pos < data.Length && data[pos] == 0xFF) // Fill bytes may precede a marker.
                pos++;
            if (pos >= data.Length)
                return "truncated: no image data";

            var marker = data[pos++];
            if (marker == 0xD9)
                return sawScan ? null : "no image data";
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7)) // These markers have no length.
                continue;

            if (pos + 2 > data.Length)
                return "truncated in a segment header";
            var length = (data[pos] << 8) | data[pos + 1];
            if (length < 2)
                return $"damaged: segment length {length} at byte {pos}";
            if (pos + length > data.Length)
                return "truncated in a segment";
            pos += length;

            if (marker != 0xDA)
                continue;

            // The entropy-coded data after a scan header: 0xFF is escaped as FF 00 there, and
            // FF D0-D7 are restart markers, so the next other marker ends the scan.
            sawScan = true;
            while (true)
            {
                var next = data[pos..].IndexOf((byte)0xFF);
                if (next < 0 || pos + next + 1 >= data.Length)
                    return "truncated: the image data has no end";
                pos += next;
                var following = data[pos + 1];
                if (following == 0x00 || following is >= 0xD0 and <= 0xD7 || following == 0xFF)
                {
                    pos += following == 0xFF ? 1 : 2;
                    continue;
                }
                break;
            }
        }
    }

    /// <summary>The name stored in files.content_type: "jpeg", "heif", "png", … or "unknown" and "empty".</summary>
    public static string TypeName(ContentKind kind) => kind.ToString().ToLowerInvariant();

    public static ContentKind ParseTypeName(string? name) =>
        Enum.TryParse<ContentKind>(name, ignoreCase: true, out var kind) ? kind : ContentKind.Unknown;

    /// <summary>
    /// Extensions whose contents are told apart by their first bytes, so a mismatch means a wrong extension.
    /// Others (raw formats, TIFF, AVIF, 3GP…) aren't judged.
    /// </summary>
    public static readonly IReadOnlySet<string> CheckedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jpe", "jfif", "heic", "heif", "png", "gif", "webp", "mp4", "m4v", "mov",
    };

    /// <summary>Whether an extension (without the dot) fits contents of this kind.</summary>
    public static bool Fits(string extension, ContentKind kind) => kind switch
    {
        ContentKind.Jpeg => extension.ToLowerInvariant() is "jpg" or "jpeg" or "jpe" or "jfif",
        ContentKind.Heif => extension.ToLowerInvariant() is "heic" or "heif",
        ContentKind.Mp4 => extension.ToLowerInvariant() is "mp4" or "m4v",
        _ => Extension(kind) is { } e && e[1..].Equals(extension, StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>The extension (without the dot) a checked file should get instead of its own, or null when it fits or isn't judged.</summary>
    public static string? BetterExtension(string extension, ContentKind kind) =>
        CheckedExtensions.Contains(extension) && Extension(kind) is { } right && !Fits(extension, kind) ? right[1..] : null;
}
