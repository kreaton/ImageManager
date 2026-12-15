#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property PublishTrimmed=false

// Renders the Meta File Indexer icon with WPF and writes a multi-size .ico plus a preview PNG.
//   dotnet run tools/make-icon.cs -- <output folder>
// The design is drawn on a 256 x 256 canvas and scaled; the smallest sizes drop the fine details.

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

var outDir = args.Length > 0 ? args[0] : ".";
Directory.CreateDirectory(outDir);

var thread = new Thread(() =>
{
    int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
    var pngs = sizes.Select(s => (Size: s, Png: Render(s))).ToList();
    WriteIco(System.IO.Path.Combine(outDir, "MetaFileIndexer.ico"), pngs);
    File.WriteAllBytes(System.IO.Path.Combine(outDir, "MetaFileIndexer-256.png"), pngs[^1].Png);
    File.WriteAllBytes(System.IO.Path.Combine(outDir, "preview.png"), RenderPreview(sizes));
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
Console.WriteLine($"Icon written to {System.IO.Path.GetFullPath(outDir)}");

static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

static Brush Gradient(string from, string to, double angle = 45)
{
    var b = new LinearGradientBrush(C(from), C(to), angle);
    b.Freeze();
    return b;
}

static void Place(System.Windows.Controls.Canvas canvas, UIElement e, double x, double y)
{
    System.Windows.Controls.Canvas.SetLeft(e, x);
    System.Windows.Controls.Canvas.SetTop(e, y);
    canvas.Children.Add(e);
}

static Visual Design(int size)
{
    bool detailed = size >= 40;
    bool tiny = size <= 24;
    var canvas = new System.Windows.Controls.Canvas { Width = 256, Height = 256 };

    // Tile: deep indigo to blue, rounded like Windows 11 app icons.
    double inset = tiny ? 4 : 12;
    Place(canvas, new Rectangle
    {
        Width = 256 - 2 * inset, Height = 256 - 2 * inset, RadiusX = 52, RadiusY = 52,
        Fill = Gradient("#1E1B4B", "#2563EB", 50)
    }, inset, inset);

    if (detailed)
        Place(canvas, new Rectangle
        {
            Width = 232, Height = 116, RadiusX = 52, RadiusY = 52,
            Fill = new LinearGradientBrush(Color.FromArgb(50, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90)
        }, 12, 12);

    // The database: three stacked discs, drawn bottom up so each one's rim sits on the one below.
    var stack = new System.Windows.Controls.Canvas { Width = 256, Height = 256 };
    double cx = tiny ? 128 : 112, rx = tiny ? 84 : 70, ry = tiny ? 24 : 20;
    double top = tiny ? 52 : 46, discHeight = tiny ? 40 : 38, gap = tiny ? 12 : 10;
    var side = new LinearGradientBrush
    {
        StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
        GradientStops =
        [
            new GradientStop(C("#CBD5E1"), 0),
            new GradientStop(C("#F8FAFC"), 0.35),
            new GradientStop(C("#94A3B8"), 1)
        ]
    };
    var lid = Gradient("#FFFFFF", "#E2E8F0", 90);
    for (int i = 2; i >= 0; i--)
    {
        double y = top + i * (discHeight + gap);
        var body = new CombinedGeometry(GeometryCombineMode.Union,
            new RectangleGeometry(new Rect(cx - rx, y, 2 * rx, discHeight)),
            new EllipseGeometry(new Point(cx, y + discHeight), rx, ry));
        stack.Children.Add(new System.Windows.Shapes.Path { Data = body, Fill = side });
        stack.Children.Add(new System.Windows.Shapes.Path
        {
            Data = new EllipseGeometry(new Point(cx, y), rx, ry),
            Fill = lid,
            Stroke = i == 0 && detailed ? new SolidColorBrush(Color.FromArgb(70, 15, 23, 42)) : null,
            StrokeThickness = 2
        });
    }
    if (size >= 32)
        stack.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 5, Opacity = 0.4, Direction = 300 };
    canvas.Children.Add(stack);

    // A red location pin in front: the places. Left out at the smallest sizes, where it would be mush.
    if (!tiny)
    {
        var pin = new System.Windows.Controls.Canvas { Width = 256, Height = 256 };
        var red = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0.5, 1),
            GradientStops =
            [
                new GradientStop(C("#FCA5A5"), 0),
                new GradientStop(C("#EF4444"), 0.45),
                new GradientStop(C("#B91C1C"), 1)
            ]
        };
        // Teardrop: a circle of radius 40 centred at (176,138) narrowing to a point at (176,226).
        var drop = Geometry.Parse("M 176,226 C 160,196 136,174 136,138 A 40,40 0 1 1 216,138 C 216,174 192,196 176,226 Z");
        pin.Children.Add(new System.Windows.Shapes.Path { Data = drop, Fill = red, Stroke = new SolidColorBrush(Color.FromArgb(90, 69, 10, 10)), StrokeThickness = 2 });
        pin.Children.Add(new System.Windows.Shapes.Path { Data = new EllipseGeometry(new Point(176, 138), 16, 16), Fill = Brushes.White });
        if (detailed) // a glint
            pin.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 150,128 A 28,28 0 0 1 168,110"),
                Stroke = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)), StrokeThickness = 6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            });
        if (size >= 32)
            pin.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 12, ShadowDepth = 4, Opacity = 0.45, Direction = 300 };
        canvas.Children.Add(pin);
    }

    canvas.Measure(new Size(256, 256));
    canvas.Arrange(new Rect(0, 0, 256, 256));
    return canvas;
}

static byte[] Render(int size)
{
    var visual = Design(size);
    var dv = new DrawingVisual();
    using (var dc = dv.RenderOpen())
    {
        dc.PushTransform(new ScaleTransform(size / 256.0, size / 256.0));
        dc.DrawRectangle(new VisualBrush(visual), null, new Rect(0, 0, 256, 256));
    }
    var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
    RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
    bmp.Render(dv);
    return Png(bmp);
}

static byte[] RenderPreview(int[] sizes)
{
    var dv = new DrawingVisual();
    double width = sizes.Sum() + 20 * (sizes.Length + 1);
    using (var dc = dv.RenderOpen())
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, 276));
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(32, 32, 32)), null, new Rect(0, 276, width, 276));
        double x = 20;
        foreach (var s in sizes)
        {
            var img = BitmapFrame.Create(new MemoryStream(Render(s)));
            dc.DrawImage(img, new Rect(x, 266 - s, s, s));
            dc.DrawImage(img, new Rect(x, 542 - s, s, s));
            x += s + 20;
        }
    }
    var bmp = new RenderTargetBitmap((int)width, 552, 96, 96, PixelFormats.Pbgra32);
    bmp.Render(dv);
    return Png(bmp);
}

static byte[] Png(BitmapSource bmp)
{
    var enc = new PngBitmapEncoder();
    enc.Frames.Add(BitmapFrame.Create(bmp));
    using var ms = new MemoryStream();
    enc.Save(ms);
    return ms.ToArray();
}

static void WriteIco(string path, List<(int Size, byte[] Png)> images)
{
    using var w = new BinaryWriter(File.Create(path));
    w.Write((short)0);
    w.Write((short)1);                  // type: icon
    w.Write((short)images.Count);
    int offset = 6 + 16 * images.Count;
    foreach (var (size, png) in images)
    {
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)0);               // palette
        w.Write((byte)0);
        w.Write((short)1);              // planes
        w.Write((short)32);             // bits per pixel
        w.Write(png.Length);
        w.Write(offset);
        offset += png.Length;
    }
    foreach (var (_, png) in images) w.Write(png);
}
