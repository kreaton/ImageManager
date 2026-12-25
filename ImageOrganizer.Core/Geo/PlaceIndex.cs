using System.IO;

namespace ImageOrganizer.Core.Geo;

/// <summary>
/// The GeoNames index the app uses: which files it comes from, whether it is loaded, and the locator that finds places
/// with it. One load runs at a time, in the background; whoever asks meanwhile waits for that one. Use it from one thread.
/// </summary>
public sealed class PlaceIndex
{
    private GeoData _data = new();
    private Task _loading = Task.CompletedTask;
    private GeoData? _loadingData;
    private PlaceLocator? _locator;
    private bool _populatedOnly = true;

    /// <summary>Raised when anything here changed, also while loading.</summary>
    public event Action? Changed;

    /// <summary>The files and the saved index. Other files are only used after the next load.</summary>
    public GeoData Data
    {
        get => _data;
        set
        {
            _data = value;
            Error = null;
            Changed?.Invoke();
        }
    }

    /// <summary>Null until it is loaded.</summary>
    public GeoIndex? Index { get; private set; }

    public bool IsLoading { get; private set; }

    /// <summary>What a running load is doing, when it says.</summary>
    public string? Progress { get; private set; }

    /// <summary>Why the last load failed; null when it didn't.</summary>
    public string? Error { get; private set; }

    /// <summary>Finds only towns and villages, not the nearest of anything.</summary>
    public bool PopulatedOnly
    {
        get => _populatedOnly;
        set
        {
            if (_populatedOnly == value)
                return;
            _populatedOnly = value;
            _locator = null;
            Changed?.Invoke();
        }
    }

    /// <summary>Null until the index is loaded.</summary>
    public PlaceLocator? Locator => Index is null ? null : _locator ??= new PlaceLocator(Index, PopulatedOnly);

    /// <summary>
    /// Loads the saved index, or builds it when the files changed or <paramref name="rebuild"/> is set. A failure is in
    /// <see cref="Error"/> and keeps the index there was. Does nothing without place files.
    /// </summary>
    public async Task LoadAsync(bool rebuild = false)
    {
        while (!_loading.IsCompleted)
        {
            // A load of other files, or of the saved index, isn't the one asked for.
            var sameLoad = !rebuild && _loadingData == Data;
            await _loading;
            if (sameLoad)
                return;
        }
        await (_loading = Load(rebuild));
    }

    private async Task Load(bool rebuild)
    {
        var data = _loadingData = Data;
        Error = Progress = null;
        if (!data.HasPlaces)
        {
            Changed?.Invoke();
            return;
        }
        IsLoading = true;
        Changed?.Invoke();
        var progress = new Progress<string>(text =>
        {
            if (!IsLoading)
                return; // said just before the load ended
            Progress = text;
            Changed?.Invoke();
        });
        try
        {
            Index = await Task.Run(() => data.LoadAsync(rebuild, progress));
            _locator = null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or OutOfMemoryException)
        {
            Error = ex.Message;
        }
        finally
        {
            IsLoading = false;
            Progress = null;
        }
        Changed?.Invoke();
    }
}
