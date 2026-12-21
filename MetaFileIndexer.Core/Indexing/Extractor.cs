using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.FileType;
using MetadataExtractor.Formats.QuickTime;
using UglyToad.PdfPig;
using MxDirectory = MetadataExtractor.Directory;

namespace MetaFileIndexer.Core;

/// <summary>Reads the metadata of one file. Thread-safe: every call works on its own file.</summary>
internal static class Extractor
{
    /// <summary>Longer raw tag values, mostly binary blobs, are cut.</summary>
    private const int MaxTagValueLength = 500;

    /// <summary>Attributes of files whose content may not be on the disk: opening them can start a download.</summary>
    private const FileAttributes CloudAttributes = FileAttributes.ReparsePoint | FileAttributes.Offline |
        (FileAttributes)0x00040000 /* RECALL_ON_OPEN */ | (FileAttributes)0x00400000 /* RECALL_ON_DATA_ACCESS */;

    /// <summary>True for cloud placeholders and other files that shouldn't be opened without asking.</summary>
    public static bool IsCloudFile(FileAttributes attributes) => (attributes & CloudAttributes) != 0;

    public static ProcessedFile Process(FoundFile file, bool storeAllTags, bool readCloudFiles, bool verifyJpegs = false,
        bool checkQuality = false)
    {
        var extension = FileKinds.ExtensionOf(file.Name);
        var result = new ProcessedFile { File = file, Extension = extension, Kind = FileKinds.Of(extension) };
        try
        {
            Read(result, storeAllTags, readCloudFiles, verifyJpegs, checkQuality);
        }
        finally
        {
            MediaDates.Resolve(result);
        }
        return result;
    }

    private static void Read(ProcessedFile result, bool storeAllTags, bool readCloudFiles, bool verifyJpegs, bool checkQuality)
    {
        var file = result.File;
        var extension = result.Extension;
        var media = result.Kind is FileKinds.Image or FileKinds.Video || FileContent.CheckedExtensions.Contains(extension);
        if (file.Size == 0)
        {
            if (media)
            {
                result.ContentType = FileContent.TypeName(ContentKind.Empty);
                result.Problem = "empty file";
            }
            return;
        }
        if (!readCloudFiles && IsCloudFile(file.Attributes))
            return;

        var errors = new List<string>();
        if (media)
            Try(errors, "content", () => CheckContent(result, verifyJpegs));
        if (checkQuality && ImageQuality.Supports(extension))
            CheckQuality(result);
        if (!FileKinds.HasReader(extension))
        {
            if (errors.Count > 0)
                result.Error = string.Join("; ", errors);
            return;
        }

        // Libraries format values ("f/2.8", "1/250 sec") by the current culture; a database shouldn't
        // depend on the machine that wrote it.
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            // A file whose contents are known not to be media (a text file named .jpg) isn't worth parsing.
            if (FileKinds.MetadataExtractorTypes.Contains(extension) && result.Problem is null)
                Try(errors, "metadata", () => ReadMetadataExtractor(file.Path, result, storeAllTags));
            if (FileKinds.TagLibTypes.Contains(extension) && result.Problem is null)
            {
                var mediaErrors = new List<string>();
                Try(mediaErrors, "media", () => ReadTagLib(file.Path, result));
                // When MetadataExtractor already got the basics from the QuickTime headers, TagLib# failing on
                // an older layout isn't worth reporting.
                if (!(result.Media?.ContainsKey("duration") == true && result.Kind == FileKinds.Video))
                    errors.AddRange(mediaErrors);
            }
            if (extension == "pdf")
                Try(errors, "pdf", () => ReadPdf(file.Path, result));
            if (FileKinds.OfficeTypes.Contains(extension))
                Try(errors, "office", () => ReadOffice(file.Path, result));
            if (FileKinds.PeTypes.Contains(extension) && OperatingSystem.IsWindows())
                Try(errors, "version", () => ReadVersionInfo(file.Path, result));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
        if (errors.Count > 0)
            result.Error = string.Join("; ", errors);
    }

    /// <summary>
    /// Tells what the file holds from its first bytes, as ImageArchiver does: an unknown signature under a photo
    /// or video extension makes it invalid, and so does a JPEG cut off before the end when it is read to the end.
    /// </summary>
    private static void CheckContent(ProcessedFile result, bool verifyJpegs)
    {
        Span<byte> header = stackalloc byte[FileContent.HeaderLength];
        using var stream = OpenRead(result.File.Path);
        var kind = FileContent.Detect(header[..stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false)]);
        result.ContentType = FileContent.TypeName(kind);
        if (kind == ContentKind.Unknown && FileContent.CheckedExtensions.Contains(result.Extension))
            result.Problem = "not an image or video";
        else if (kind == ContentKind.Jpeg && verifyJpegs)
        {
            result.Problem = JpegCheck(stream);
            result.FullCheck = true;
        }
    }

    /// <summary>
    /// Decodes a photo and measures its sharpness, brightness and contrast. A file that can't be decoded gets the reason
    /// instead, so it isn't tried again on every rescan.
    /// </summary>
    private static void CheckQuality(ProcessedFile result)
    {
        result.QualityChecked = true;
        if (result.Problem is { } problem)
        {
            result.QualityError = problem;
            return;
        }
        try
        {
            using var stream = OpenRead(result.File.Path);
            result.Quality = ImageQuality.Check(stream);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            result.QualityError = FirstLine(ex.Message);
        }
    }

    /// <summary>Reads a whole JPEG and says why it is incomplete, or null when it is fine.</summary>
    internal static string? JpegCheck(Stream stream)
    {
        if (stream.Length > int.MaxValue)
            return null;
        var data = new byte[stream.Length];
        stream.Position = 0;
        stream.ReadExactly(data);
        return FileContent.JpegProblem(data);
    }

    private static void Try(List<string> errors, string reader, Action read)
    {
        try
        {
            read();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            errors.Add($"{reader}: {ex.GetType().Name}: {FirstLine(ex.Message)}");
        }
    }

    private static string FirstLine(string text)
    {
        var line = text.AsSpan().Trim();
        var end = line.IndexOfAny('\r', '\n');
        return (end < 0 ? line : line[..end]).ToString();
    }

    internal static FileStream OpenRead(string path) =>
        new(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.ReadWrite | FileShare.Delete,
            BufferSize = 64 * 1024,
        });

    // ---------------------------------------------------------------- images (and QuickTime video)

    private static void ReadMetadataExtractor(string path, ProcessedFile result, bool storeAllTags)
    {
        IReadOnlyList<MxDirectory> directories;
        using (var stream = OpenRead(path))
        {
            try
            {
                directories = ImageMetadataReader.ReadMetadata(stream);
            }
            catch (ImageProcessingException) when (result.Extension is "mov" or "mp4" or "m4v" or "3gp")
            {
                // Older QuickTime files start with an mdat atom and no ftyp, so detection fails; the
                // QuickTime reader itself copes.
                stream.Position = 0;
                directories = MetadataExtractor.Formats.QuickTime.QuickTimeMetadataReader.ReadMetadata(stream);
            }
        }

        result.DetectedType = directories.OfType<FileTypeDirectory>().FirstOrDefault()
            ?.GetDescription(FileTypeDirectory.TagDetectedFileTypeName);

        if (storeAllTags)
        {
            var tags = new List<(string, string, string)>();
            foreach (var directory in directories)
            {
                if (directory is FileTypeDirectory)
                    continue;
                foreach (var tag in directory.Tags)
                {
                    var value = tag.Description;
                    if (string.IsNullOrEmpty(value))
                        continue;
                    if (value.Length > MaxTagValueLength)
                        value = value[..MaxTagValueLength] + "…";
                    tags.Add((directory.Name, tag.Name, value));
                }
            }
            result.Tags = tags;
        }

        MediaDates.Read(directories, result);

        if (result.Kind == FileKinds.Video)
        {
            // TagLib# fills the rest; QuickTime's created date is what MetadataExtractor adds.
            var header = directories.OfType<QuickTimeMovieHeaderDirectory>().FirstOrDefault();
            if (header is not null)
            {
                var media = result.Media ??= [];
                if (header.TryGetDateTime(QuickTimeMovieHeaderDirectory.TagCreated, out var date) && date.Year > 1904)
                    media["date_created"] = Schema.Utc(DateTime.SpecifyKind(date, DateTimeKind.Utc));
                if (header.GetObject(QuickTimeMovieHeaderDirectory.TagDuration) is TimeSpan duration && duration > TimeSpan.Zero)
                    media["duration"] = Math.Round(duration.TotalSeconds, 3);
                // The first track with a frame size is the video track. TagLib# overwrites these when it can read the file.
                foreach (var track in directories.OfType<QuickTimeTrackHeaderDirectory>())
                {
                    if (track.TryGetInt32(QuickTimeTrackHeaderDirectory.TagWidth, out var w) && w > 0 &&
                        track.TryGetInt32(QuickTimeTrackHeaderDirectory.TagHeight, out var h) && h > 0)
                    {
                        media["width"] = w;
                        media["height"] = h;
                        break;
                    }
                }
            }
            return;
        }
        if (result.Kind != FileKinds.Image)
            return;

        var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        var sub = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        var image = new Dictionary<string, object?>();

        var (width, height) = Dimensions(directories, sub);
        image["width"] = width;
        image["height"] = height;

        DateTime? taken = null;
        if (sub is not null && sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var original))
            taken = original;
        else if (sub is not null && sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeDigitized, out var digitized))
            taken = digitized;
        else if (ifd0 is not null && ifd0.TryGetDateTime(ExifDirectoryBase.TagDateTime, out var modified))
            taken = modified;
        // EXIF dates are local camera time without a zone, so they are stored as they are.
        image["date_taken"] = taken?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        image["make"] = Text(ifd0, ExifDirectoryBase.TagMake);
        image["model"] = Text(ifd0, ExifDirectoryBase.TagModel);
        image["software"] = Text(ifd0, ExifDirectoryBase.TagSoftware);
        image["artist"] = Text(ifd0, ExifDirectoryBase.TagArtist);
        image["copyright"] = Text(ifd0, ExifDirectoryBase.TagCopyright);
        image["orientation"] = Int(ifd0, ExifDirectoryBase.TagOrientation);
        image["lens"] = Text(sub, ExifDirectoryBase.TagLensModel);
        image["iso"] = Int(sub, ExifDirectoryBase.TagIsoEquivalent);
        image["exposure_time"] = Real(sub, ExifDirectoryBase.TagExposureTime);
        image["f_number"] = Real(sub, ExifDirectoryBase.TagFNumber);
        image["focal_length"] = Real(sub, ExifDirectoryBase.TagFocalLength);
        image["flash"] = Int(sub, ExifDirectoryBase.TagFlash);

        if (result.Gps is { } position)
        {
            image["gps_latitude"] = position.Latitude;
            image["gps_longitude"] = position.Longitude;
            image["gps_altitude"] = position.Altitude;
        }
        result.Image = image;
    }

    /// <summary>Width and height from whichever directory has them: the format's own header first, then EXIF.</summary>
    private static (int?, int?) Dimensions(IReadOnlyList<MxDirectory> directories, ExifSubIfdDirectory? sub)
    {
        foreach (var directory in directories)
        {
            if (directory is ExifDirectoryBase)
                continue;
            int? width = null, height = null;
            foreach (var tag in directory.Tags)
            {
                if (tag.Name is "Image Width" or "Width" && directory.TryGetInt32(tag.Type, out var w) && w > 0)
                    width ??= w;
                else if (tag.Name is "Image Height" or "Height" && directory.TryGetInt32(tag.Type, out var h) && h > 0)
                    height ??= h;
            }
            if (width is not null && height is not null)
                return (width, height);
        }
        if (sub is not null &&
            sub.TryGetInt32(ExifDirectoryBase.TagExifImageWidth, out var exifWidth) &&
            sub.TryGetInt32(ExifDirectoryBase.TagExifImageHeight, out var exifHeight))
            return (exifWidth, exifHeight);
        return (null, null);
    }

    private static string? Text(MxDirectory? directory, int tag)
    {
        var value = directory?.GetDescription(tag)?.Trim().TrimEnd('\0');
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static int? Int(MxDirectory? directory, int tag) =>
        directory is not null && directory.TryGetInt32(tag, out var value) ? value : null;

    private static double? Real(MxDirectory? directory, int tag)
    {
        if (directory is null)
            return null;
        if (directory.TryGetRational(tag, out var rational))
            return rational.Denominator == 0 ? null : Math.Round(rational.ToDouble(), 6);
        return directory.TryGetDouble(tag, out var value) ? value : null;
    }

    // ---------------------------------------------------------------- audio and video

    private static void ReadTagLib(string path, ProcessedFile result)
    {
        // TagLib# picks the format by extension and has no entry for .mov, which is the same container as MP4.
        var mime = result.Extension is "mov" or "qt" or "3gp" or "m4v" ? "video/mp4" : null;
        using var file = mime is null
            ? TagLib.File.Create(path, TagLib.ReadStyle.Average)
            : TagLib.File.Create(path, mime, TagLib.ReadStyle.Average);
        var media = result.Media ??= [];
        var properties = file.Properties;
        if (properties is not null)
        {
            if (properties.Duration > TimeSpan.Zero)
                media["duration"] = Math.Round(properties.Duration.TotalSeconds, 3);
            if (properties.VideoWidth > 0)
            {
                media["width"] = properties.VideoWidth;
                media["height"] = properties.VideoHeight;
            }
            if (properties.AudioBitrate > 0) media["audio_bitrate"] = properties.AudioBitrate;
            if (properties.AudioSampleRate > 0) media["sample_rate"] = properties.AudioSampleRate;
            if (properties.AudioChannels > 0) media["channels"] = properties.AudioChannels;
            if (properties.BitsPerSample > 0) media["bits_per_sample"] = properties.BitsPerSample;
            foreach (var codec in properties.Codecs.Where(c => c is not null))
            {
                if (codec.MediaTypes.HasFlag(TagLib.MediaTypes.Video))
                    media.TryAdd("video_codec", NullIfEmpty(codec.Description));
                else if (codec.MediaTypes.HasFlag(TagLib.MediaTypes.Audio))
                    media.TryAdd("audio_codec", NullIfEmpty(codec.Description));
            }
        }

        var tag = file.Tag;
        if (tag is null)
            return;
        media["title"] = NullIfEmpty(tag.Title);
        media["artist"] = NullIfEmpty(tag.JoinedPerformers);
        media["album"] = NullIfEmpty(tag.Album);
        media["album_artist"] = NullIfEmpty(tag.JoinedAlbumArtists);
        media["genre"] = NullIfEmpty(tag.JoinedGenres);
        media["composer"] = NullIfEmpty(tag.JoinedComposers);
        media["comment"] = NullIfEmpty(tag.Comment);
        if (tag.Year > 0) media["year"] = (int)tag.Year;
        if (tag.Track > 0) media["track"] = (int)tag.Track;
        if (tag.Disc > 0) media["disc"] = (int)tag.Disc;
        media["has_picture"] = tag.Pictures is { Length: > 0 } ? 1 : 0;
    }

    private static string? NullIfEmpty(string? text)
    {
        text = text?.Trim().TrimEnd('\0');
        return string.IsNullOrEmpty(text) ? null : text;
    }

    // ---------------------------------------------------------------- documents

    private static void ReadPdf(string path, ProcessedFile result)
    {
        using var stream = OpenRead(path);
        using var pdf = PdfDocument.Open(stream, new ParsingOptions { UseLenientParsing = true });
        var info = pdf.Information;
        result.DetectedType = "PDF";
        result.Document = new Dictionary<string, object?>
        {
            ["title"] = NullIfEmpty(info.Title),
            ["author"] = NullIfEmpty(info.Author),
            ["subject"] = NullIfEmpty(info.Subject),
            ["keywords"] = NullIfEmpty(info.Keywords),
            ["application"] = NullIfEmpty(info.Creator),
            ["producer"] = NullIfEmpty(info.Producer),
            ["pages"] = pdf.NumberOfPages,
            ["created"] = PdfDate(info.GetCreatedDateTimeOffset()),
            ["modified"] = PdfDate(info.GetModifiedDateTimeOffset()),
        };
    }

    private static string? PdfDate(DateTimeOffset? date) => date is { } d ? Schema.Utc(d.UtcDateTime) : null;

    private static void ReadOffice(string path, ProcessedFile result)
    {
        using var stream = OpenRead(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var document = new Dictionary<string, object?>();
        result.DetectedType = "Office Open XML";

        if (Xml(zip, "docProps/core.xml") is { } core)
        {
            document["title"] = Element(core, "title");
            document["author"] = Element(core, "creator");
            document["subject"] = Element(core, "subject");
            document["keywords"] = Element(core, "keywords");
            document["description"] = Element(core, "description");
            document["last_modified_by"] = Element(core, "lastModifiedBy");
            document["created"] = IsoDate(Element(core, "created"));
            document["modified"] = IsoDate(Element(core, "modified"));
        }
        if (Xml(zip, "docProps/app.xml") is { } app)
        {
            document["application"] = Element(app, "Application");
            document["company"] = Element(app, "Company");
            // Word counts pages, PowerPoint slides; Excel has neither.
            document["pages"] = IntElement(app, "Pages") ?? IntElement(app, "Slides");
            document["words"] = IntElement(app, "Words");
        }
        result.Document = document;
    }

    private static XDocument? Xml(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);
        if (entry is null || entry.Length > 4 * 1024 * 1024)
            return null;
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static string? Element(XDocument xml, string localName) =>
        NullIfEmpty(xml.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value);

    private static int? IntElement(XDocument xml, string localName) =>
        int.TryParse(Element(xml, localName), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string? IsoDate(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)
            ? Schema.Utc(date)
            : null;

    // ---------------------------------------------------------------- executables

    private static void ReadVersionInfo(string path, ProcessedFile result)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        var values = new Dictionary<string, object?>
        {
            ["file_version"] = NullIfEmpty(info.FileVersion),
            ["product_version"] = NullIfEmpty(info.ProductVersion),
            ["product_name"] = NullIfEmpty(info.ProductName),
            ["company"] = NullIfEmpty(info.CompanyName),
            ["description"] = NullIfEmpty(info.FileDescription),
            ["copyright"] = NullIfEmpty(info.LegalCopyright),
            ["original_filename"] = NullIfEmpty(info.OriginalFilename),
            ["language"] = NullIfEmpty(info.Language),
        };
        if (values.Values.Any(v => v is not null))
            result.Executable = values;
    }
}
