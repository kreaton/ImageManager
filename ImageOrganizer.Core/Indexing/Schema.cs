using System.Globalization;
using Microsoft.Data.Sqlite;

namespace ImageOrganizer.Core;

/// <summary>
/// The database layout. One narrow <c>files</c> table holds what every file has (path, size, dates, attributes,
/// what its first bytes say it is, and the best date found for it); each kind of metadata has its own table keyed
/// by <c>file_id</c>, so a row only exists for files that have that kind. <c>locations</c> holds the GPS position
/// of photos and videos with the place the GeoNames index gives it, and <c>file_dates</c> every date found.
/// Everything else a reader finds goes to <c>metadata_tags</c> (name/value pairs) when "store all tags" is on.
/// </summary>
public static class Schema
{
    /// <summary>Stored in PRAGMA user_version.</summary>
    public const int Version = 1;

    /// <summary>
    /// Bumped when extraction changes, so a rescan reads files again that were read by an older version
    /// even when they are unchanged on disk.
    /// </summary>
    public const int ExtractorVersion = 1;

    private const string CreateSql = """
        CREATE TABLE IF NOT EXISTS roots (
            id            INTEGER PRIMARY KEY,
            path          TEXT NOT NULL UNIQUE COLLATE NOCASE,
            first_scan    TEXT,
            last_scan     TEXT,
            relative_path TEXT -- from the database's folder, when the root is in it (see DatabaseLocation)
        );

        CREATE TABLE IF NOT EXISTS scans (
            id              INTEGER PRIMARY KEY,
            root_id         INTEGER NOT NULL REFERENCES roots(id) ON DELETE CASCADE,
            started_at      TEXT NOT NULL,
            finished_at     TEXT,
            parallelism     INTEGER,
            drive           TEXT,
            files_seen      INTEGER,
            files_added     INTEGER,
            files_updated   INTEGER,
            files_unchanged INTEGER,
            files_removed   INTEGER,
            files_hashed    INTEGER,
            files_located   INTEGER,
            errors          INTEGER,
            bytes_total     INTEGER,
            cancelled       INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS files (
            id               INTEGER PRIMARY KEY,
            root_id          INTEGER NOT NULL REFERENCES roots(id) ON DELETE CASCADE,
            path             TEXT NOT NULL UNIQUE COLLATE NOCASE,
            directory        TEXT NOT NULL COLLATE NOCASE,
            name             TEXT NOT NULL,
            extension        TEXT NOT NULL,
            kind             TEXT NOT NULL,
            size             INTEGER NOT NULL,
            created_utc      TEXT,
            modified_utc     TEXT,
            accessed_utc     TEXT,
            attributes       INTEGER NOT NULL,
            detected_type    TEXT,
            content_type     TEXT,
            problem          TEXT,
            full_check       INTEGER NOT NULL DEFAULT 0,
            best_date        TEXT,
            best_date_source TEXT,
            sha256           TEXT,
            extractor        INTEGER NOT NULL DEFAULT 0,
            error            TEXT,
            scanned_at       TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_files_root      ON files(root_id);
        CREATE INDEX IF NOT EXISTS ix_files_directory ON files(directory);
        CREATE INDEX IF NOT EXISTS ix_files_name      ON files(name COLLATE NOCASE);
        CREATE INDEX IF NOT EXISTS ix_files_extension ON files(extension);
        CREATE INDEX IF NOT EXISTS ix_files_size      ON files(size);
        CREATE INDEX IF NOT EXISTS ix_files_best_date ON files(best_date);
        CREATE INDEX IF NOT EXISTS ix_files_sha256    ON files(sha256) WHERE sha256 IS NOT NULL;
        CREATE INDEX IF NOT EXISTS ix_files_problem   ON files(problem) WHERE problem IS NOT NULL;

        -- Every date found in a file, in local time as yyyy-MM-dd HH:mm:ss; source names where it came from.
        CREATE TABLE IF NOT EXISTS file_dates (
            file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE,
            source  TEXT NOT NULL,
            value   TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_file_dates_file ON file_dates(file_id);

        CREATE TABLE IF NOT EXISTS image_meta (
            file_id         INTEGER PRIMARY KEY REFERENCES files(id) ON DELETE CASCADE,
            width           INTEGER,
            height          INTEGER,
            date_taken      TEXT,
            make            TEXT,
            model           TEXT,
            lens            TEXT,
            software        TEXT,
            orientation     INTEGER,
            iso             INTEGER,
            exposure_time   REAL,
            f_number        REAL,
            focal_length    REAL,
            flash           INTEGER,
            gps_latitude    REAL,
            gps_longitude   REAL,
            gps_altitude    REAL,
            artist          TEXT,
            copyright       TEXT
        );

        CREATE TABLE IF NOT EXISTS media_meta (
            file_id         INTEGER PRIMARY KEY REFERENCES files(id) ON DELETE CASCADE,
            duration        REAL,
            width           INTEGER,
            height          INTEGER,
            video_codec     TEXT,
            audio_codec     TEXT,
            audio_bitrate   INTEGER,
            sample_rate     INTEGER,
            channels        INTEGER,
            bits_per_sample INTEGER,
            date_created    TEXT,
            make            TEXT,
            model           TEXT,
            title           TEXT,
            artist          TEXT,
            album           TEXT,
            album_artist    TEXT,
            genre           TEXT,
            year            INTEGER,
            track           INTEGER,
            disc            INTEGER,
            composer        TEXT,
            comment         TEXT,
            has_picture     INTEGER
        );

        CREATE TABLE IF NOT EXISTS document_meta (
            file_id          INTEGER PRIMARY KEY REFERENCES files(id) ON DELETE CASCADE,
            title            TEXT,
            author           TEXT,
            subject          TEXT,
            keywords         TEXT,
            description      TEXT,
            application      TEXT,
            producer         TEXT,
            pages            INTEGER,
            words            INTEGER,
            created          TEXT,
            modified         TEXT,
            last_modified_by TEXT,
            company          TEXT
        );

        CREATE TABLE IF NOT EXISTS executable_meta (
            file_id           INTEGER PRIMARY KEY REFERENCES files(id) ON DELETE CASCADE,
            file_version      TEXT,
            product_version   TEXT,
            product_name      TEXT,
            company           TEXT,
            description       TEXT,
            copyright         TEXT,
            original_filename TEXT,
            language          TEXT
        );

        -- The GPS position of a photo or video, and the nearest place in the GeoNames index (filled when an
        -- index is loaded; located_with names the index, so a rebuilt index can fill them again).
        CREATE TABLE IF NOT EXISTS locations (
            file_id       INTEGER PRIMARY KEY REFERENCES files(id) ON DELETE CASCADE,
            latitude      REAL NOT NULL,
            longitude     REAL NOT NULL,
            altitude      REAL,
            source        TEXT,
            place_id      INTEGER,
            place         TEXT,
            feature       TEXT,
            region        TEXT,
            country_code  TEXT,
            country       TEXT,
            distance_km   REAL,
            located_with  TEXT
        );
        CREATE INDEX IF NOT EXISTS ix_locations_country ON locations(country, region, place);

        -- Every raw tag a reader found, as name/value pairs. Tag names are stored once.
        CREATE TABLE IF NOT EXISTS tag_names (
            id        INTEGER PRIMARY KEY,
            directory TEXT NOT NULL,
            name      TEXT NOT NULL,
            UNIQUE (directory, name)
        );
        CREATE TABLE IF NOT EXISTS metadata_tags (
            file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE,
            tag_id  INTEGER NOT NULL REFERENCES tag_names(id),
            value   TEXT
        );
        CREATE INDEX IF NOT EXISTS ix_metadata_tags_file ON metadata_tags(file_id);
        CREATE INDEX IF NOT EXISTS ix_metadata_tags_tag  ON metadata_tags(tag_id);

        CREATE VIEW IF NOT EXISTS metadata_tags_view AS
            SELECT f.path, t.directory, t.name, m.value
            FROM metadata_tags m
            JOIN tag_names t ON t.id = m.tag_id
            JOIN files f ON f.id = m.file_id;

        -- The quality check of a photo (see ImageQuality), measured on a copy shrunk to at most 896 px:
        -- sharpness is the variance of the Laplacian (under 200 blurry, under 400 soft), brightness the mean gray
        -- level 0-255 (under 60 dark, over 195 bright), contrast its standard deviation (under 25 flat, under 8 blank),
        -- dark_fraction and bright_fraction the share of pixels under 16 and over 240. problems holds short labels
        -- (blurry, soft, dark, bright, low contrast, blank, damaged) separated by ", ", NULL when none; warnings the
        -- decoder's warnings; error why the picture couldn't be measured. dhash is the 64 bit difference hash (signed)
        -- that finds photos that look alike.
        CREATE TABLE IF NOT EXISTS image_quality (
            file_id         INTEGER PRIMARY KEY REFERENCES files(id) ON DELETE CASCADE,
            sharpness       REAL,
            brightness      REAL,
            contrast        REAL,
            dark_fraction   REAL,
            bright_fraction REAL,
            problems        TEXT,
            warnings        TEXT,
            error           TEXT,
            dhash           INTEGER
        );
        CREATE INDEX IF NOT EXISTS ix_image_quality_problems ON image_quality(problems) WHERE problems IS NOT NULL;
        """;

    /// <summary>Made again on every open for writing, so a database made by an older version gets the newer columns.</summary>
    private const string ViewSql = """
        DROP VIEW IF EXISTS file_view;
        -- One row per file with the columns most queries want.
        CREATE VIEW file_view AS
            SELECT f.id, f.path, f.directory, f.name, f.extension, f.kind, f.size, f.content_type, f.problem,
                   f.best_date, f.best_date_source, f.created_utc, f.modified_utc, f.sha256,
                   COALESCE(i.make, m.make) AS make, COALESCE(i.model, m.model) AS model,
                   COALESCE(i.width, m.width) AS width, COALESCE(i.height, m.height) AS height, m.duration,
                   l.latitude, l.longitude, l.place, l.region, l.country, l.distance_km,
                   q.sharpness, q.brightness, q.contrast, q.problems AS quality, q.error AS quality_error
            FROM files f
            LEFT JOIN image_meta i ON i.file_id = f.id
            LEFT JOIN media_meta m ON m.file_id = f.id
            LEFT JOIN locations l ON l.file_id = f.id
            LEFT JOIN image_quality q ON q.file_id = f.id;
        """;

    /// <summary>Opens (creating if needed) a database for writing.</summary>
    public static SqliteConnection Open(string databasePath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString());
        connection.Open();
        Execute(connection, "PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON; PRAGMA synchronous = NORMAL; PRAGMA busy_timeout = 30000;");

        var version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version"), CultureInfo.InvariantCulture);
        if (version > Version)
            throw new InvalidOperationException(
                $"The database was made by a newer version of Image Organizer (schema {version}, this version knows {Version}).");
        Execute(connection, CreateSql);
        // Databases made before the look-alike search have image_quality without dhash.
        if (Convert.ToInt64(Scalar(connection, "SELECT COUNT(*) FROM pragma_table_info('image_quality') WHERE name = 'dhash'")) == 0)
            Execute(connection, "ALTER TABLE image_quality ADD COLUMN dhash INTEGER");
        // And databases made before they could move along with their folder have roots without relative_path.
        if (Convert.ToInt64(Scalar(connection, "SELECT COUNT(*) FROM pragma_table_info('roots') WHERE name = 'relative_path'")) == 0)
            Execute(connection, "ALTER TABLE roots ADD COLUMN relative_path TEXT");
        Execute(connection, ViewSql);
        Execute(connection, $"PRAGMA user_version = {Version}");
        return connection;
    }

    /// <summary>Opens an existing database read-only, for statistics and queries.</summary>
    public static SqliteConnection OpenReadOnly(string databasePath)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString());
        connection.Open();
        return connection;
    }

    /// <summary>
    /// Runs a query that can take long, and stops it when cancelled, which SQLite doesn't do by itself. An interrupted
    /// change is undone.
    /// </summary>
    internal static T Interruptible<T>(SqliteConnection connection, CancellationToken cancellationToken, Func<T> query)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var registration = cancellationToken.Register(() => SQLitePCL.raw.sqlite3_interrupt(connection.Handle));
        try
        {
            return query();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == SQLitePCL.raw.SQLITE_INTERRUPT)
        {
            throw new OperationCanceledException("Cancelled.", ex, cancellationToken);
        }
    }

    internal static int Execute(SqliteConnection connection, string sql, SqliteTransaction? transaction = null,
        params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command.ExecuteNonQuery();
    }

    internal static object? Scalar(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters) =>
        Scalar(connection, sql, null, parameters);

    internal static object? Scalar(SqliteConnection connection, string sql, SqliteTransaction? transaction,
        params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command.ExecuteScalar();
    }

    /// <summary>The text form used for file timestamps: ISO 8601 UTC with milliseconds, which SQLite's date functions read.</summary>
    public static string Utc(DateTime time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>The text form of a local date such as a photo's date taken: yyyy-MM-dd HH:mm:ss, no zone.</summary>
    public static string Local(DateTime time) => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public static DateTime? ParseLocal(string? text) =>
        DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value : null;

    public static DateTime? ParseUtc(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var value)
            ? value : null;
}
