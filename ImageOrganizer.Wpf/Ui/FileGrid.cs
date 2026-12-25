using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ImageOrganizer.Core;

namespace ImageOrganizer.Wpf.Ui;

/// <summary>What the lists of files on several panes have in common.</summary>
internal static class FileGrid
{
    /// <summary>The columns every list of files shows, after any of its own.</summary>
    /// <param name="path">Where a listed item has its file, such as <c>File.</c>; empty when the items are the files.</param>
    public static void AddColumns(DataGrid grid, bool withQuality = false, string path = "")
    {
        var bytes = (IValueConverter)Application.Current.Resources["Bytes"];
        var right = (Style)Application.Current.Resources["RightCell"];
        void Text(object header, string property, double width = double.NaN, IValueConverter? converter = null, string? sort = null,
            Style? style = null, string? format = null)
        {
            var column = new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path + property) { Converter = converter, StringFormat = format },
                SortMemberPath = path + (sort ?? property),
                ElementStyle = style,
            };
            if (!double.IsNaN(width))
                column.Width = width;
            grid.Columns.Add(column);
        }
        Text("Name", nameof(FileRow.Name), 230);
        Text("Size", nameof(FileRow.Size), 90, bytes, style: right);
        Text("Best date", nameof(FileRow.BestDate), 140);
        Text("File date", nameof(FileRow.DateDiffers), 80);
        Text("Kind", nameof(FileRow.Kind), 70);
        Text("Contents", nameof(FileRow.ContentType), 75);
        Text("Camera", nameof(FileRow.Camera), 140);
        Text("Pixels", nameof(FileRow.Dimensions), 95, sort: nameof(FileRow.Width));
        Text("Location", nameof(FileRow.Location), 220);
        Text("Problem", nameof(FileRow.Problem), 140);
        if (withQuality)
        {
            static TextBlock Header(string text, string tip) => new() { Text = text, ToolTip = tip };
            var why = new Style(typeof(TextBlock));
            why.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(path + nameof(FileRow.QualityError))));
            Text(Header("Quality", "The image quality check, made while scanning with \"Image quality\" on: blurry, soft, dark, bright, " +
                     "low contrast, blank (nearly one flat tone) or damaged (decoder warnings), \"good\" when none, \"not read\" when the " +
                     "photo couldn't be decoded (hover for why). The limits are strict on purpose and measured on a copy shrunk to " +
                     $"{ImageQuality.MaxSide} px: fog, night shots and soft backgrounds can be flagged without being faulty."),
                nameof(FileRow.Quality), 120, style: why);
            Text(Header("Sharpness", $"Edge strength (variance of the Laplacian): under {QualityReport.BlurryBelow:0} blurry, " +
                     $"{QualityReport.BlurryBelow:0} to {QualityReport.SoftBelow:0} slightly soft, above {QualityReport.SoftBelow:0} sharp"),
                nameof(FileRow.Sharpness), 85, style: right, format: "N0");
            Text(Header("Brightness", $"Mean gray level, 0 to 255: {QualityReport.DarkBelow:0} to {QualityReport.BrightAbove:0} is normal, " +
                     $"under {QualityReport.DarkBelow:0} very dark, over {QualityReport.BrightAbove:0} very bright"),
                nameof(FileRow.Brightness), 85, style: right, format: "0");
            Text(Header("Contrast", $"Spread of the tones (standard deviation): under {QualityReport.LowContrastBelow:0} low contrast " +
                     $"(flat, hazy), under {QualityReport.BlankContrastBelow:0} almost one flat tone"),
                nameof(FileRow.Contrast), 75, style: right, format: "0");
        }
        Text("Folder", nameof(FileRow.Directory), 400);
    }
}
