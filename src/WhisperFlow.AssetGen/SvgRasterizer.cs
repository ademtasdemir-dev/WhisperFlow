using SkiaSharp;
using Svg.Skia;

namespace WhisperFlow.AssetGen;

/// <summary>Rastert ein SVG in quadratische PNGs (zentriert, Seitenverhältnis erhalten, transparenter Hintergrund).</summary>
public sealed class SvgRasterizer : IDisposable
{
    private readonly SKSvg _svg = new();
    private readonly SKPicture _picture;

    public SvgRasterizer(string svgPath)
    {
        if (!File.Exists(svgPath))
        {
            throw new FileNotFoundException("SVG-Datei nicht gefunden.", svgPath);
        }

        _picture = _svg.Load(svgPath) ?? throw new InvalidDataException($"SVG konnte nicht gelesen werden: {svgPath}");
        var bounds = _picture.CullRect;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            throw new InvalidDataException("SVG hat keine darstellbare Fläche.");
        }
    }

    public byte[] RenderPng(int size)
    {
        if (size is < 1 or > 4096) throw new ArgumentOutOfRangeException(nameof(size));

        var info = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info) ?? throw new InvalidOperationException("Zeichenfläche konnte nicht erstellt werden.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        var bounds = _picture.CullRect;
        var scale = Math.Min(size / bounds.Width, size / bounds.Height);
        var dx = (size - bounds.Width * scale) / 2f - bounds.Left * scale;
        var dy = (size - bounds.Height * scale) / 2f - bounds.Top * scale;

        canvas.Translate(dx, dy);
        canvas.Scale(scale);
        canvas.DrawPicture(_picture);
        canvas.Flush();

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public void Dispose()
    {
        _svg.Dispose();
    }
}
