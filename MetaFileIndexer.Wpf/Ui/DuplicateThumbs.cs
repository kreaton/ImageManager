using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MetaFileIndexer.Core;

namespace MetaFileIndexer.Wpf.Ui;

/// <summary>A group of duplicates or look-alikes, shown as a heading over its thumbnails (as PhotoSearch does).</summary>
public sealed class DuplicateGroupItem(string title, IReadOnlyList<ThumbItem> items)
{
    public string Title { get; } = title;
    public IReadOnlyList<ThumbItem> Items { get; } = items;
}

/// <summary>One photo of a group: its thumbnail, loaded the first time it is shown, and whether it is selected.</summary>
public sealed class ThumbItem(FileRow row, bool readCloudFiles) : Notifier
{
    private const int ThumbnailSide = 320;

    /// <summary>Only a few thumbnails are decoded at once, so scrolling through many groups doesn't swamp the disk.</summary>
    private static readonly SemaphoreSlim Decoding = new(4);

    private bool _requested, _isSelected;
    private ImageSource? _thumbnail;
    private string? _message;

    public FileRow Row { get; } = row;
    public string Name => Row.Name;
    public string ToolTip => Row.Path;

    /// <summary>Pixels and size, then the date, then how far it is from the group's first photo when it was found by looks.</summary>
    public string Details => string.Join("  ·  ", new[] { Row.Dimensions, Format.Bytes(Row.Size) }.Where(s => !string.IsNullOrEmpty(s)));

    public string? Date => Row.BestDate;

    public string? Badge => Row.Keep ? "keep" : Row.Distance is { } d ? (d == 0 ? "same look" : $"{d} bit{(d == 1 ? "" : "s")} apart") : null;
    public bool IsKeep => Row.Keep;
    public string? Quality => Row.QualityProblems;

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    /// <summary>Shown over the thumbnail when there is none: online only, gone, or not a picture it can show.</summary>
    public string? Message
    {
        get
        {
            _ = Thumbnail;
            return _message;
        }
        private set
        {
            Set(ref _message, value);
            Changed(nameof(HasMessage));
        }
    }

    public bool HasMessage => _message is not null;

    public ImageSource? Thumbnail
    {
        get
        {
            if (!_requested)
            {
                _requested = true;
                _ = Load();
            }
            return _thumbnail;
        }
    }

    private async Task Load()
    {
        if (Row.IsCloudFile && !readCloudFiles)
        {
            Message = "Online only";
            return;
        }
        if (Row.Kind != FileKinds.Image)
        {
            Message = Row.Kind;
            return;
        }
        var path = Row.Path;
        BitmapImage? image = null;
        string? message = null;
        await Decoding.WaitAsync();
        try
        {
            image = await Task.Run(() =>
            {
                if (!File.Exists(path))
                    return null;
                var jpeg = ImageQuality.Thumbnail(path, ThumbnailSide);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = new MemoryStream(jpeg);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            });
            if (image is null)
                message = "Gone";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            message = "Can't show it";
        }
        finally
        {
            Decoding.Release();
        }
        Application.Current?.Dispatcher.Invoke(() =>
        {
            _thumbnail = image;
            Changed(nameof(Thumbnail));
            if (message is not null)
                Message = message;
        });
    }
}
