using System.Globalization;
using System.Windows.Data;
using MetaFileIndexer.Core;

namespace MetaFileIndexer.Wpf;

/// <summary>Shows a byte count as "1.5 GB"; sorting still uses the number underneath.</summary>
public sealed class BytesConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is long bytes ? Format.Bytes(bytes) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
