using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WhisperFlow.App;

/// <summary>
/// WhisperFlow-Marke: abgerundetes Quadrat in Schwarz/Waldgrün mit fünf giftgrünen Wellenbalken (Stimme → Text).
/// Eine Quelle für Oberfläche, Overlay, Tray, ICO, PNG und SVG. Name „WhisperFlow“ ist Arbeitstitel (Markenprüfung offen).
/// </summary>
public static class Branding
{
    public static readonly Color Ink = Color.FromRgb(0x09, 0x0C, 0x0B);
    public static readonly Color Forest = Color.FromRgb(0x10, 0x27, 0x1C);
    public static readonly Color ForestLight = Color.FromRgb(0x1D, 0x4A, 0x33);
    public static readonly Color Acid = Color.FromRgb(0xB7, 0xF5, 0x00);
    public static readonly Color White = Color.FromRgb(0xF4, 0xF7, 0xF2);

    /// <summary>Balkenhöhen relativ zur Innenhöhe.</summary>
    private static readonly double[] Bars = [0.34, 0.66, 1.0, 0.66, 0.34];

    /// <summary>Logo im Einheitsquadrat 0..100, optional mit Statuspunkt (Tray).</summary>
    public static DrawingGroup LogoDrawing(Color? statusDot = null)
    {
        var g = new DrawingGroup();
        var bg = new LinearGradientBrush(ForestLight, Ink, new Point(0, 0), new Point(1, 1));
        g.Children.Add(new GeometryDrawing(bg, null, new RectangleGeometry(new Rect(0, 0, 100, 100), 24, 24)));
        g.Children.Add(new GeometryDrawing(null, new Pen(new SolidColorBrush(Color.FromArgb(0x55, Acid.R, Acid.G, Acid.B)), 2), new RectangleGeometry(new Rect(1, 1, 98, 98), 23, 23)));
        var acid = new SolidColorBrush(Acid);
        foreach (var (x, y, w, h) in BarRects())
        {
            g.Children.Add(new GeometryDrawing(acid, null, new RectangleGeometry(new Rect(x, y, w, h), w / 2, w / 2)));
        }

        if (statusDot is { } c)
        {
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(Ink), null, new EllipseGeometry(new Point(76, 76), 25, 25)));
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(c), null, new EllipseGeometry(new Point(76, 76), 19, 19)));
        }

        g.Freeze();
        return g;
    }

    private static IEnumerable<(double X, double Y, double W, double H)> BarRects()
    {
        const double barW = 10, gap = 7, innerH = 56;
        var total = Bars.Length * barW + (Bars.Length - 1) * gap;
        var x0 = (100 - total) / 2;
        for (var i = 0; i < Bars.Length; i++)
        {
            var h = innerH * Bars[i];
            yield return (x0 + i * (barW + gap), (100 - h) / 2, barW, h);
        }
    }

    public static ImageSource LogoImage(int size = 64)
    {
        var img = new DrawingImage(LogoDrawing());
        img.Freeze();
        return img;
    }

    public static BitmapSource Render(int size, Color? statusDot = null)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 100.0, size / 100.0));
            dc.DrawDrawing(LogoDrawing(statusDot));
        }

        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    public static byte[] Png(BitmapSource bmp)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>ICO mit PNG-Einträgen (Windows Vista+), mehrere Größen.</summary>
    public static byte[] Ico(IReadOnlyList<int> sizes, Color? statusDot = null)
    {
        var images = sizes.Select(s => (Size: s, Data: Png(Render(s, statusDot)))).ToList();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)images.Count);
        var offset = 6 + 16 * images.Count;
        foreach (var (size, data) in images)
        {
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write(data.Length);
            w.Write(offset);
            offset += data.Length;
        }

        foreach (var (_, data) in images) w.Write(data);
        w.Flush();
        return ms.ToArray();
    }

    public static string Svg(bool withWordmark = false)
    {
        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        var width = withWordmark ? 420 : 100;
        sb.Append(inv, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"100\" viewBox=\"0 0 {width} 100\">\n");
        sb.Append(inv, $"  <defs><linearGradient id=\"bg\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\"><stop offset=\"0\" stop-color=\"{Hex(ForestLight)}\"/><stop offset=\"1\" stop-color=\"{Hex(Ink)}\"/></linearGradient></defs>\n");
        sb.Append("  <rect x=\"0\" y=\"0\" width=\"100\" height=\"100\" rx=\"24\" fill=\"url(#bg)\"/>\n");
        sb.Append(inv, $"  <rect x=\"1\" y=\"1\" width=\"98\" height=\"98\" rx=\"23\" fill=\"none\" stroke=\"{Hex(Acid)}\" stroke-opacity=\"0.33\" stroke-width=\"2\"/>\n");
        foreach (var (x, y, w, h) in BarRects())
        {
            sb.Append(inv, $"  <rect x=\"{x:0.##}\" y=\"{y:0.##}\" width=\"{w:0.##}\" height=\"{h:0.##}\" rx=\"{w / 2:0.##}\" fill=\"{Hex(Acid)}\"/>\n");
        }

        if (withWordmark)
        {
            sb.Append(inv, $"  <text x=\"122\" y=\"64\" font-family=\"Segoe UI Variable Display, Segoe UI, sans-serif\" font-size=\"44\" font-weight=\"600\" fill=\"{Hex(Ink)}\">Whisper<tspan fill=\"{Hex(ForestLight)}\">Flow</tspan></text>\n");
        }

        sb.Append("</svg>\n");
        return sb.ToString();
    }

    /// <summary>Schreibt alle Markendateien (SVG, PNG 16–1024, ICO) in einen Ordner. Aufruf: WhisperFlow.exe --export-brand=&lt;Ordner&gt;.</summary>
    public static IReadOnlyList<string> ExportAll(string directory)
    {
        Directory.CreateDirectory(directory);
        var files = new List<string>();
        void Write(string name, byte[] data)
        {
            var path = Path.Combine(directory, name);
            File.WriteAllBytes(path, data);
            files.Add(path);
        }

        Write("whisperflow-logo.svg", Encoding.UTF8.GetBytes(Svg()));
        Write("whisperflow-wordmark.svg", Encoding.UTF8.GetBytes(Svg(true)));
        foreach (var s in new[] { 16, 24, 32, 48, 64, 128, 256, 512, 1024 }) Write($"whisperflow-{s}.png", Png(Render(s)));
        Write("app.ico", Ico([16, 20, 24, 32, 40, 48, 64, 256]));
        return files;
    }
}
