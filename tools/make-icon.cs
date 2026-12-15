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

// Path data is written with interpolated numbers: keep the decimal point a point whatever the PC's language.
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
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
    System.Windows.Shapes.Path Shape(string data, Brush? fill, Brush? stroke = null, double thickness = 0) =>
        new() { Data = Geometry.Parse(data), Fill = fill, Stroke = stroke, StrokeThickness = thickness,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };

    // Tile: deep teal to petrol, rounded like Windows 11 app icons.
    double inset = tiny ? 4 : 12;
    Place(canvas, new Rectangle
    {
        Width = 256 - 2 * inset, Height = 256 - 2 * inset, RadiusX = 52, RadiusY = 52,
        Fill = Gradient("#0F3D3E", "#0E7490", 50)
    }, inset, inset);
    if (detailed)
        Place(canvas, new Rectangle
        {
            Width = 232, Height = 116, RadiusX = 52, RadiusY = 52,
            Fill = new LinearGradientBrush(Color.FromArgb(45, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90)
        }, 12, 12);

    // The database: three stacked discs at the bottom, drawn bottom up so each one's rim sits on the one below.
    var stack = new System.Windows.Controls.Canvas { Width = 256, Height = 256 };
    double dcx = 128, rx = tiny ? 90 : 78, ry = tiny ? 22 : 19;
    double top = tiny ? 120 : 124, discHeight = tiny ? 26 : 22, gap = tiny ? 9 : 8;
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
            new RectangleGeometry(new Rect(dcx - rx, y, 2 * rx, discHeight)),
            new EllipseGeometry(new Point(dcx, y + discHeight), rx, ry));
        stack.Children.Add(new System.Windows.Shapes.Path { Data = body, Fill = side });
        stack.Children.Add(new System.Windows.Shapes.Path
        {
            Data = new EllipseGeometry(new Point(dcx, y), rx, ry),
            Fill = lid,
            Stroke = i == 0 && detailed ? new SolidColorBrush(Color.FromArgb(70, 15, 23, 42)) : null,
            StrokeThickness = 2
        });
    }
    if (size >= 32)
        stack.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 5, Opacity = 0.4, Direction = 300 };
    canvas.Children.Add(stack);

    // A photo standing on the lid, tilted: white frame, sky, sun and hills.
    if (!tiny)
    {
        var photo = new System.Windows.Controls.Canvas { Width = 256, Height = 256 };
        const double px = 48, py = 40, pw = 112, ph = 90, f = 8;
        Place(photo, new Rectangle { Width = pw, Height = ph, RadiusX = 6, RadiusY = 6, Fill = Brushes.White }, px, py);
        var sky = new Rectangle { Width = pw - 2 * f, Height = ph - 2 * f, Fill = Gradient("#7DD3FC", "#E0F2FE", 90) };
        Place(photo, sky, px + f, py + f);
        double ix = px + f, iy = py + f, iw = pw - 2 * f, ih = sky.Height;
        if (detailed)
            photo.Children.Add(new System.Windows.Shapes.Path { Data = new EllipseGeometry(new Point(ix + 22, iy + 18), 9, 9), Fill = new SolidColorBrush(C("#FACC15")) });
        photo.Children.Add(Shape($"M {ix},{iy + ih} L {ix},{iy + ih - 22} L {ix + 30},{iy + ih - 48} L {ix + 52},{iy + ih - 26} L {ix + 66},{iy + ih - 38} L {ix + iw},{iy + ih - 12} L {ix + iw},{iy + ih} Z",
            Gradient("#16A34A", "#166534", 90)));
        photo.RenderTransform = new RotateTransform(-8, px + pw / 2, py + ph);
        if (size >= 32)
            photo.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 12, ShadowDepth = 4, Opacity = 0.45, Direction = 300 };
        canvas.Children.Add(photo);
    }

    // A red location pin standing on the lid beside the photo: the places.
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
        // Teardrop: a circle centred at (cx,cy) narrowing to a point below it.
        double cx = tiny ? 128 : 180, cy = tiny ? 56 : 62, pr = tiny ? 40 : 32, tip = tiny ? 68 : 68;
        var drop = Geometry.Parse($"M {cx},{cy + tip} C {cx - pr * 0.4},{cy + tip * 0.6} {cx - pr},{cy + pr * 0.9} {cx - pr},{cy} A {pr},{pr} 0 1 1 {cx + pr},{cy} C {cx + pr},{cy + pr * 0.9} {cx + pr * 0.4},{cy + tip * 0.6} {cx},{cy + tip} Z");
        pin.Children.Add(new System.Windows.Shapes.Path { Data = drop, Fill = red, Stroke = new SolidColorBrush(Color.FromArgb(90, 69, 10, 10)), StrokeThickness = 2 });
        pin.Children.Add(new System.Windows.Shapes.Path { Data = new EllipseGeometry(new Point(cx, cy), pr * 0.4, pr * 0.4), Fill = Brushes.White });
        if (detailed) // a glint
            pin.Children.Add(Shape($"M {cx - pr * 0.65},{cy - pr * 0.2} A {pr * 0.7},{pr * 0.7} 0 0 1 {cx - pr * 0.2},{cy - pr * 0.65}", null,
                new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)), 5));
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
