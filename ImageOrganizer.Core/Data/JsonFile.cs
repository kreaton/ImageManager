using System.Text.Json;

namespace ImageOrganizer.Core;

/// <summary>
/// An object kept in a JSON file, so that neither a crash nor a file that can't be read loses what was in it: a save
/// replaces the file in one step, a damaged file is kept beside the new one, and one that couldn't be opened is left alone.
/// </summary>
public sealed class JsonFile<T>(string path) where T : class, new()
{
    private const int Attempts = 5;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>The file is there but couldn't be opened, so what it holds isn't known and must not be replaced.</summary>
    private bool _unknown;

    /// <summary>Where a file that isn't valid JSON is kept.</summary>
    public string DamagedPath => Path.ChangeExtension(path, ".damaged.json");

    /// <summary>What is in the file, or the first of <paramref name="legacyPaths"/> there is while there is none; a new object when that fails.</summary>
    public T Load(params string[] legacyPaths)
    {
        _unknown = false;
        var source = File.Exists(path) ? path : legacyPaths.FirstOrDefault(File.Exists) ?? path;
        for (var attempt = 1; File.Exists(source); attempt++)
        {
            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(source)) ?? new();
            }
            catch (JsonException)
            {
                if (source == path)
                    KeepDamaged();
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A backup or virus scanner can hold it for a moment.
                if (attempt < Attempts)
                {
                    Thread.Sleep(100);
                    continue;
                }
                _unknown = true;
                break;
            }
        }
        return new();
    }

    /// <summary>
    /// Writes the object to a file beside it and puts that in its place, so there is always a whole one.
    /// False when that failed, or when <see cref="Load"/> couldn't open the file; it is as it was then.
    /// </summary>
    public bool Save(T value)
    {
        if (_unknown)
            return false;
        var temporary = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, Options);
                // On the disk before it gets the name: after a power cut the file could otherwise be there, but empty.
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void KeepDamaged()
    {
        try
        {
            File.Copy(path, DamagedPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _unknown = true;
        }
    }
}
