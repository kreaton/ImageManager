using MetaFileIndexer.Core.Geo;
using Microsoft.Data.Sqlite;

namespace MetaFileIndexer.Core;

/// <summary>Writes processed files with prepared commands, in transactions the caller begins and commits.</summary>
internal sealed class DatabaseWriter : IDisposable
{
    private static readonly string[] ImageColumns =
    [
        "width", "height", "date_taken", "make", "model", "lens", "software", "orientation", "iso", "exposure_time",
        "f_number", "focal_length", "flash", "gps_latitude", "gps_longitude", "gps_altitude", "artist", "copyright",
    ];
    private static readonly string[] MediaColumns =
    [
        "duration", "width", "height", "video_codec", "audio_codec", "audio_bitrate", "sample_rate", "channels",
        "bits_per_sample", "date_created", "make", "model", "title", "artist", "album", "album_artist", "genre", "year", "track", "disc",
        "composer", "comment", "has_picture",
    ];
    private static readonly string[] DocumentColumns =
    [
        "title", "author", "subject", "keywords", "description", "application", "producer", "pages", "words",
        "created", "modified", "last_modified_by", "company",
    ];
    private static readonly string[] ExecutableColumns =
    [
        "file_version", "product_version", "product_name", "company", "description", "copyright", "original_filename", "language",
    ];

    private readonly SqliteConnection _connection;
    private readonly long _rootId;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _clear;
    private readonly SqliteCommand _insertDate;
    private readonly SqliteCommand _insertLocation;
    private readonly MetaCommand _image, _media, _document, _executable;
    private readonly SqliteCommand _insertTagName;
    private readonly SqliteCommand _insertTag;
    private readonly SqliteCommand _insertQuality;
    private readonly Dictionary<(string, string), long> _tagIds = [];
    private SqliteTransaction? _transaction;

    public DatabaseWriter(SqliteConnection connection, long rootId)
    {
        _connection = connection;
        _rootId = rootId;

        _upsert = Command("""
            INSERT INTO files(root_id, path, directory, name, extension, kind, size, created_utc, modified_utc, accessed_utc,
                              attributes, detected_type, content_type, problem, full_check, best_date, best_date_source,
                              sha256, extractor, error, scanned_at)
            VALUES (@root, @path, @directory, @name, @extension, @kind, @size, @created, @modified, @accessed,
                    @attributes, @detected, @content, @problem, @full, @best, @bestSource, NULL, @extractor, @error, @scanned)
            ON CONFLICT(path) DO UPDATE SET
                root_id = excluded.root_id, directory = excluded.directory, name = excluded.name,
                extension = excluded.extension, kind = excluded.kind, created_utc = excluded.created_utc,
                accessed_utc = excluded.accessed_utc, attributes = excluded.attributes,
                detected_type = excluded.detected_type, content_type = excluded.content_type, problem = excluded.problem,
                full_check = excluded.full_check, best_date = excluded.best_date, best_date_source = excluded.best_date_source,
                extractor = excluded.extractor, error = excluded.error,
                scanned_at = excluded.scanned_at,
                -- A hash stays valid while the content can't have changed.
                sha256 = CASE WHEN files.size = excluded.size AND files.modified_utc = excluded.modified_utc
                              THEN files.sha256 END,
                size = excluded.size, modified_utc = excluded.modified_utc
            RETURNING id
            """, "@root", "@path", "@directory", "@name", "@extension", "@kind", "@size", "@created", "@modified",
            "@accessed", "@attributes", "@detected", "@content", "@problem", "@full", "@best", "@bestSource",
            "@extractor", "@error", "@scanned");

        _clear = Command("""
            DELETE FROM image_meta WHERE file_id = @id;
            DELETE FROM media_meta WHERE file_id = @id;
            DELETE FROM document_meta WHERE file_id = @id;
            DELETE FROM executable_meta WHERE file_id = @id;
            DELETE FROM metadata_tags WHERE file_id = @id;
            DELETE FROM file_dates WHERE file_id = @id;
            DELETE FROM locations WHERE file_id = @id;
            DELETE FROM image_quality WHERE file_id = @id;
            """, "@id");

        _insertQuality = Command("""
            INSERT OR REPLACE INTO image_quality(file_id, sharpness, brightness, contrast, dark_fraction, bright_fraction,
                                                 problems, warnings, error, dhash)
            VALUES (@file, @sharpness, @brightness, @contrast, @dark, @bright, @problems, @warnings, @error, @dhash)
            """, "@file", "@sharpness", "@brightness", "@contrast", "@dark", "@bright", "@problems", "@warnings", "@error", "@dhash");

        _insertDate = Command("INSERT INTO file_dates(file_id, source, value) VALUES (@file, @source, @value)", "@file", "@source", "@value");
        _insertLocation = Command("""
            INSERT OR REPLACE INTO locations(file_id, latitude, longitude, altitude, source, place_id, place, feature, region,
                                             country_code, country, distance_km, located_with)
            VALUES (@file, @lat, @lon, @alt, @source, @placeId, @place, @feature, @region, @cc, @country, @distance, @with)
            """, "@file", "@lat", "@lon", "@alt", "@source", "@placeId", "@place", "@feature", "@region", "@cc", "@country",
            "@distance", "@with");

        _image = new MetaCommand(this, "image_meta", ImageColumns);
        _media = new MetaCommand(this, "media_meta", MediaColumns);
        _document = new MetaCommand(this, "document_meta", DocumentColumns);
        _executable = new MetaCommand(this, "executable_meta", ExecutableColumns);

        _insertTagName = Command("INSERT INTO tag_names(directory, name) VALUES (@directory, @name) RETURNING id", "@directory", "@name");
        _insertTag = Command("INSERT INTO metadata_tags(file_id, tag_id, value) VALUES (@file, @tag, @value)", "@file", "@tag", "@value");

        using var load = connection.CreateCommand();
        load.CommandText = "SELECT id, directory, name FROM tag_names";
        using var reader = load.ExecuteReader();
        while (reader.Read())
            _tagIds[(reader.GetString(1), reader.GetString(2))] = reader.GetInt64(0);
    }

    private SqliteCommand Command(string sql, params string[] parameters)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach (var name in parameters)
            command.Parameters.Add(new SqliteParameter(name, DBNull.Value));
        return command;
    }

    public void Begin() => _transaction = _connection.BeginTransaction();

    public void Commit()
    {
        _transaction?.Commit();
        _transaction?.Dispose();
        _transaction = null;
    }

    public void Write(ProcessedFile file)
    {
        var found = file.File;
        var p = _upsert.Parameters;
        p["@root"].Value = _rootId;
        p["@path"].Value = found.Path;
        p["@directory"].Value = found.Directory;
        p["@name"].Value = found.Name;
        p["@extension"].Value = file.Extension;
        p["@kind"].Value = file.Kind;
        p["@size"].Value = found.Size;
        p["@created"].Value = Schema.Utc(found.CreatedUtc);
        p["@modified"].Value = Schema.Utc(found.ModifiedUtc);
        p["@accessed"].Value = Schema.Utc(found.AccessedUtc);
        p["@attributes"].Value = (int)found.Attributes;
        p["@detected"].Value = (object?)file.DetectedType ?? DBNull.Value;
        p["@content"].Value = (object?)file.ContentType ?? DBNull.Value;
        p["@problem"].Value = (object?)file.Problem ?? DBNull.Value;
        p["@full"].Value = file.FullCheck ? 1 : 0;
        p["@best"].Value = (object?)file.BestDate ?? DBNull.Value;
        p["@bestSource"].Value = (object?)file.BestDateSource ?? DBNull.Value;
        p["@extractor"].Value = Schema.ExtractorVersion;
        p["@error"].Value = (object?)file.Error ?? DBNull.Value;
        p["@scanned"].Value = Schema.Utc(DateTime.UtcNow);
        var id = (long)Run(_upsert, scalar: true)!;

        // The path may also have been in the database under another root, so old metadata is always cleared
        // when the file was known; new files have none.
        if (found.ExistingId is not null)
        {
            _clear.Parameters["@id"].Value = id;
            Run(_clear);
        }

        if (file.Image is not null) _image.Insert(id, file.Image);
        if (file.Media is not null) _media.Insert(id, file.Media);
        if (file.Document is not null) _document.Insert(id, file.Document);
        if (file.Executable is not null) _executable.Insert(id, file.Executable);

        if (file.Dates.Count > 0)
        {
            _insertDate.Parameters["@file"].Value = id;
            foreach (var date in file.Dates)
            {
                _insertDate.Parameters["@source"].Value = date.Source;
                _insertDate.Parameters["@value"].Value = Schema.Local(date.Value);
                Run(_insertDate);
            }
        }

        if (file.Gps is { } gps)
        {
            var l = _insertLocation.Parameters;
            l["@file"].Value = id;
            l["@lat"].Value = gps.Latitude;
            l["@lon"].Value = gps.Longitude;
            l["@alt"].Value = (object?)gps.Altitude ?? DBNull.Value;
            l["@source"].Value = gps.Source;
            var place = file.Place;
            l["@placeId"].Value = (object?)place?.PlaceId ?? DBNull.Value;
            l["@place"].Value = (object?)place?.Place ?? DBNull.Value;
            l["@feature"].Value = (object?)place?.Feature ?? DBNull.Value;
            l["@region"].Value = (object?)place?.Region ?? DBNull.Value;
            l["@cc"].Value = (object?)place?.CountryCode ?? DBNull.Value;
            l["@country"].Value = (object?)place?.Country ?? DBNull.Value;
            l["@distance"].Value = (object?)place?.DistanceKm ?? DBNull.Value;
            l["@with"].Value = (object?)file.LocatedWith ?? DBNull.Value;
            Run(_insertLocation);
        }

        if (file.QualityChecked)
        {
            var q = _insertQuality.Parameters;
            var report = file.Quality;
            q["@file"].Value = id;
            q["@sharpness"].Value = (object?)report?.Sharpness ?? DBNull.Value;
            q["@brightness"].Value = (object?)report?.MeanBrightness ?? DBNull.Value;
            q["@contrast"].Value = (object?)report?.Contrast ?? DBNull.Value;
            q["@dark"].Value = (object?)report?.DarkFraction ?? DBNull.Value;
            q["@bright"].Value = (object?)report?.BrightFraction ?? DBNull.Value;
            q["@problems"].Value = report?.Labels is { Count: > 0 } labels ? string.Join(", ", labels) : DBNull.Value;
            q["@warnings"].Value = report?.DecoderWarnings is { Count: > 0 } warnings
                ? string.Join("; ", warnings.Distinct()) : DBNull.Value;
            q["@error"].Value = (object?)file.QualityError ?? DBNull.Value;
            // SQLite integers are signed: the 64 bits are stored as they are.
            q["@dhash"].Value = report is null ? DBNull.Value : unchecked((long)report.DHash);
            Run(_insertQuality);
        }

        if (file.Tags is { Count: > 0 } tags)
        {
            _insertTag.Parameters["@file"].Value = id;
            foreach (var (directory, name, value) in tags)
            {
                _insertTag.Parameters["@tag"].Value = TagId(directory, name);
                _insertTag.Parameters["@value"].Value = value;
                Run(_insertTag);
            }
        }
    }

    private long TagId(string directory, string name)
    {
        if (_tagIds.TryGetValue((directory, name), out var id))
            return id;
        _insertTagName.Parameters["@directory"].Value = directory;
        _insertTagName.Parameters["@name"].Value = name;
        id = (long)Run(_insertTagName, scalar: true)!;
        _tagIds[(directory, name)] = id;
        return id;
    }

    private object? Run(SqliteCommand command, bool scalar = false)
    {
        command.Transaction = _transaction;
        return scalar ? command.ExecuteScalar() : command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        Commit();
        _upsert.Dispose();
        _clear.Dispose();
        _insertDate.Dispose();
        _insertLocation.Dispose();
        _image.Dispose();
        _media.Dispose();
        _document.Dispose();
        _executable.Dispose();
        _insertTagName.Dispose();
        _insertTag.Dispose();
        _insertQuality.Dispose();
    }

    /// <summary>An INSERT OR REPLACE into one metadata table, filled from a column → value dictionary.</summary>
    private sealed class MetaCommand : IDisposable
    {
        private readonly DatabaseWriter _owner;
        private readonly SqliteCommand _command;
        private readonly string[] _columns;

        public MetaCommand(DatabaseWriter owner, string table, string[] columns)
        {
            _owner = owner;
            _columns = columns;
            _command = owner.Command(
                $"INSERT OR REPLACE INTO {table}(file_id, {string.Join(", ", columns)}) " +
                $"VALUES (@file_id, {string.Join(", ", columns.Select(c => "@" + c))})",
                ["@file_id", .. columns.Select(c => "@" + c)]);
        }

        public void Insert(long fileId, Dictionary<string, object?> values)
        {
            _command.Parameters["@file_id"].Value = fileId;
            foreach (var column in _columns)
                _command.Parameters["@" + column].Value = values.GetValueOrDefault(column) ?? DBNull.Value;
            _owner.Run(_command);
        }

        public void Dispose() => _command.Dispose();
    }
}
