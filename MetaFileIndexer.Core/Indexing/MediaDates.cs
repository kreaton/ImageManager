using System.Globalization;
using System.Text.RegularExpressions;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Iptc;
using MetadataExtractor.Formats.QuickTime;
using MetadataExtractor.Formats.Xmp;
using MxDirectory = MetadataExtractor.Directory;

namespace MetaFileIndexer.Core;

/// <summary>
/// The dates and GPS position in a photo's or video's metadata, as ImageArchiver reads them: EXIF, GPS, IPTC,
/// XMP and QuickTime dates, all in local time. GPS and QuickTime movie header times are UTC and are converted
/// with the photo's own offset when it has one, otherwise with this machine's time zone.
/// </summary>
internal static partial class MediaDates
{
    private static readonly (string Source, string Property)[] XmpDates =
    [
        ("xmp_date_time_original", "exif:DateTimeOriginal"),
        ("xmp_date_time_digitized", "exif:DateTimeDigitized"),
        ("xmp_create_date", "xmp:CreateDate"),
        ("xmp_date_created", "photoshop:DateCreated"),
        ("xmp_modify_date", "xmp:ModifyDate"),
        ("xmp_metadata_date", "xmp:MetadataDate"),
    ];

    public static void Read(IReadOnlyList<MxDirectory> directories, ProcessedFile result)
    {
        var dates = result.Dates;
        void Add(string source, string? raw)
        {
            if (Clean(raw) is not { } text || dates.Any(d => d.Source == source))
                return;
            if (PhotoDate.TryParse(text, out var value, out var isUtc))
                dates.Add(new DateCandidate(source, isUtc ? PhotoDate.ToLocal(value) : value));
        }

        // EXIF; thumbnail and GPS directories share the base class but don't describe the photo itself.
        var exif = directories.OfType<ExifDirectoryBase>().Where(d => d is not ExifThumbnailDirectory and not GpsDirectory).ToList();
        string? Raw(int tag) => exif.Select(d => Clean(d.GetString(tag))).FirstOrDefault(v => v is not null);
        Add("exif_date_time_original", Raw(ExifDirectoryBase.TagDateTimeOriginal));
        Add("exif_date_time_digitized", Raw(ExifDirectoryBase.TagDateTimeDigitized));
        Add("exif_date_time", Raw(ExifDirectoryBase.TagDateTime));
        var offsetText = Raw(ExifDirectoryBase.TagTimeZoneOriginal);

        foreach (var iptc in directories.OfType<IptcDirectory>())
        {
            Add("iptc_date_created", Join(iptc.GetString(IptcDirectory.TagDateCreated), iptc.GetString(IptcDirectory.TagTimeCreated)));
            Add("iptc_digital_creation_date", Join(iptc.GetString(IptcDirectory.TagDigitalDateCreated), iptc.GetString(IptcDirectory.TagDigitalTimeCreated)));
        }

        foreach (var xmp in directories.OfType<XmpDirectory>())
        {
            if (xmp.XmpMeta is null)
                continue;
            var properties = xmp.GetXmpProperties();
            foreach (var (source, property) in XmpDates)
                if (properties.TryGetValue(property, out var value))
                    Add(source, value);
        }

        if (directories.OfType<GpsDirectory>().FirstOrDefault() is { } gps)
        {
            if (gps.TryGetGeoLocation(out var location) && !location.IsZero && Math.Abs(location.Latitude) <= 90 && Math.Abs(location.Longitude) <= 180)
            {
                double? altitude = null;
                if (gps.TryGetRational(GpsDirectory.TagAltitude, out var alt) && alt.Denominator != 0)
                {
                    var below = gps.TryGetInt32(GpsDirectory.TagAltitudeRef, out var reference) && reference == 1;
                    altitude = Math.Round(below ? -alt.ToDouble() : alt.ToDouble(), 2);
                }
                result.Gps = new GpsPosition(Math.Round(location.Latitude, 7), Math.Round(location.Longitude, 7), altitude, "exif");
            }
            if (GpsLocal(gps, offsetText) is { } local)
                dates.Add(new DateCandidate("gps_date_time_local", local));
        }

        ReadQuickTime(directories, result);
    }

    private static DateTime? GpsLocal(GpsDirectory gps, string? offsetText)
    {
        if (!PhotoDate.TryParse(gps.GetString(GpsDirectory.TagDateStamp), out var utc, out _))
            return null;
        var hasTime = false;
        if (gps.GetRationalArray(GpsDirectory.TagTimeStamp) is [var h, var m, var s]
            && h.Denominator != 0 && m.Denominator != 0 && s.Denominator != 0)
        {
            // Garbage stamps exist; keep the date alone rather than move it to another day.
            var seconds = h.ToDouble() * 3600 + m.ToDouble() * 60 + s.ToDouble();
            if (seconds is >= 0 and < 86400)
            {
                utc = utc.AddSeconds(Math.Floor(seconds));
                hasTime = true;
            }
        }
        return !hasTime ? utc
            : PhotoDate.TryParseOffset(offsetText, out var offset) ? utc + offset
            : PhotoDate.ToLocal(utc);
    }

    /// <summary>
    /// An iPhone writes the exact moment of recording, with its offset, as com.apple.quicktime.creationdate.
    /// The movie header's creation time is UTC by the specification; cameras without a clock write
    /// placeholders there, such as 1904-01-01, which stay as they are so they are recognised and ignored.
    /// </summary>
    private static void ReadQuickTime(IReadOnlyList<MxDirectory> directories, ProcessedFile result)
    {
        if (directories.OfType<QuickTimeMetadataHeaderDirectory>().FirstOrDefault() is { } header)
        {
            if (header.GetObject(QuickTimeMetadataHeaderDirectory.TagCreationDate) is DateTime creation)
            {
                var local = creation.Kind == DateTimeKind.Utc ? PhotoDate.ToLocal(creation) : DateTime.SpecifyKind(creation, DateTimeKind.Unspecified);
                result.Dates.Add(new DateCandidate("quicktime_creation_date", local));
            }
            if (result.Gps is null && Iso6709().Match(header.GetString(QuickTimeMetadataHeaderDirectory.TagGpsLocation) ?? "") is { Success: true } location
                && Number(location.Groups[1].Value) is { } lat && Number(location.Groups[2].Value) is { } lon
                && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 && (lat != 0 || lon != 0))
            {
                result.Gps = new GpsPosition(lat, lon, location.Groups[3].Success ? Number(location.Groups[3].Value) : null, "quicktime");
            }
            if (Clean(header.GetString(QuickTimeMetadataHeaderDirectory.TagMake)) is { } make)
                (result.Media ??= [])["make"] = make;
            if (Clean(header.GetString(QuickTimeMetadataHeaderDirectory.TagModel)) is { } model)
                (result.Media ??= [])["model"] = model;
        }

        if (directories.OfType<QuickTimeMovieHeaderDirectory>().FirstOrDefault()?.GetObject(QuickTimeMovieHeaderDirectory.TagCreated) is DateTime created)
        {
            var utc = DateTime.SpecifyKind(created, DateTimeKind.Unspecified);
            result.Dates.Add(new DateCandidate("quicktime_created_local", PhotoDate.IsPlaceholder(utc) ? utc : PhotoDate.ToLocal(utc)));
        }

        static double? Number(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    /// <summary>
    /// Picks the smallest plausible metadata date: placeholder dates (1970-01-01 and the like), dates before 1800
    /// and dates in the future don't count. Only a file without one falls back to its own created or modified date,
    /// because file dates are what the date fixes correct: copies and tools often leave them too early (truncated
    /// to midnight, say) as well as too late.
    /// </summary>
    public static void Resolve(ProcessedFile result)
    {
        var now = DateTime.Now;
        var created = result.File.CreatedUtc.ToLocalTime();
        var modified = result.File.ModifiedUtc.ToLocalTime();
        var date = result.Dates.Any(d => PhotoDate.IsPlausible(d.Value, now))
            ? PhotoDate.Resolve(result.Dates, DateTime.MinValue, DateTime.MinValue, now) // MinValue is never plausible
            : PhotoDate.Resolve(result.Dates, DateTime.SpecifyKind(created, DateTimeKind.Unspecified),
                DateTime.SpecifyKind(modified, DateTimeKind.Unspecified), now);
        result.BestDate = Schema.Local(date.Value);
        result.BestDateSource = date.Source;
    }

    /// <summary>An ISO 6709 location as QuickTime stores it, such as +57.5653+009.9229+018.770/.</summary>
    [GeneratedRegex(@"^([+-]\d+(?:\.\d+)?)([+-]\d+(?:\.\d+)?)([+-]\d+(?:\.\d+)?)?")]
    private static partial Regex Iso6709();

    private static string? Join(string? date, string? time) =>
        Clean(date) is { } d ? (Clean(time) is { } t ? $"{d} {t}" : d) : null;

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim(' ', '\0', '\t', '\r', '\n');
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
