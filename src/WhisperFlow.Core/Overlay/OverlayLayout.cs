using WhisperFlow.Core.Settings;

namespace WhisperFlow.Core.Overlay;

/// <summary>Zustand, den das Overlay anzeigt.</summary>
public enum OverlayState { Ready, Recording, Paused, Processing, Error }

/// <summary>Maße und Positionsrechnung des Overlays (logische Pixel bei 100 %; DPI wird beim Platzieren angewendet).</summary>
public static class OverlayLayout
{
    /// <summary>Grundmaß je Design (alle passen in die Höhe einer Browser-Adresszeile).</summary>
    public static (double Width, double Height) BaseSize(OverlayDesign design) => design switch
    {
        OverlayDesign.Bar => (300, 34),
        OverlayDesign.Capsule => (230, 34),
        OverlayDesign.RecordIcon => (96, 30),
        OverlayDesign.StopIcon => (96, 30),
        OverlayDesign.Speaker => (104, 30),
        _ => (230, 34)
    };

    public static double Scale(OverlaySize size) => size switch
    {
        OverlaySize.Small => 0.8,
        OverlaySize.Large => 1.3,
        _ => 1.0
    };

    public static (double Width, double Height) SizeFor(OverlayDesign design, OverlaySize size)
    {
        var (w, h) = BaseSize(design);
        var s = Scale(size);
        return (Math.Round(w * s), Math.Round(h * s));
    }

    /// <summary>Abstand zum Rand des Arbeitsbereichs (logische Pixel).</summary>
    public const double EdgeGap = 12;

    /// <summary>
    /// Standardposition: unten mittig über der Taskleiste – verdeckt keine Browser-Tabs oder Adresszeilen.
    /// Alle Werte in Gerätepixeln.
    /// </summary>
    public static (int X, int Y) DefaultPosition(PixelRect workArea, int width, int height, double dpiScale)
    {
        var gap = (int)Math.Round(EdgeGap * dpiScale);
        return (workArea.Left + (workArea.Width - width) / 2, workArea.Bottom - height - gap);
    }

    /// <summary>Gespeicherte relative Position (0..1 des freien Bereichs) → Gerätepixel, immer vollständig sichtbar.</summary>
    public static (int X, int Y) FromPlacement(OverlayPlacement p, PixelRect workArea, int width, int height)
    {
        var freeW = Math.Max(0, workArea.Width - width);
        var freeH = Math.Max(0, workArea.Height - height);
        var x = workArea.Left + (int)Math.Round(Math.Clamp(p.RelativeX, 0, 1) * freeW);
        var y = workArea.Top + (int)Math.Round(Math.Clamp(p.RelativeY, 0, 1) * freeH);
        return (x, y);
    }

    /// <summary>Fensterposition in Gerätepixeln → relative Position im Arbeitsbereich (unabhängig von Auflösung und DPI).</summary>
    public static OverlayPlacement ToPlacement(int x, int y, PixelRect workArea, int width, int height)
    {
        var freeW = Math.Max(1, workArea.Width - width);
        var freeH = Math.Max(1, workArea.Height - height);
        return new OverlayPlacement
        {
            RelativeX = Math.Clamp((x - workArea.Left) / (double)freeW, 0, 1),
            RelativeY = Math.Clamp((y - workArea.Top) / (double)freeH, 0, 1)
        };
    }

    public static string StateText(OverlayState state) => state switch
    {
        OverlayState.Recording => "Aufnahme",
        OverlayState.Paused => "Pause",
        OverlayState.Processing => "Verarbeitung",
        OverlayState.Error => "Fehler",
        _ => "Bereit"
    };
}

public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
}

/// <summary>Ringpuffer der letzten Mikrofonpegel (threadsicher; schreibt der Audio-Thread, liest die Zeichenroutine).</summary>
public sealed class LevelHistory(int capacity = 32)
{
    private readonly float[] _values = new float[capacity];
    private readonly object _gate = new();
    private int _head;

    public int Capacity => _values.Length;

    /// <summary>RMS-Pegel (0..1) einspeisen; wird wie in der alten Wellenform-Anzeige auf 0..1 gespreizt.</summary>
    public void Push(float rms)
    {
        var normalized = (float)Math.Clamp(Math.Sqrt(Math.Max(0, rms)) * 2.6, 0, 1);
        lock (_gate)
        {
            _head = (_head + 1) % _values.Length;
            _values[_head] = normalized;
        }
    }

    public void Clear()
    {
        lock (_gate) Array.Clear(_values);
    }

    /// <summary>Wert vor <paramref name="age"/> Schritten (0 = neuester).</summary>
    public float this[int age]
    {
        get
        {
            lock (_gate) return _values[((_head - age) % _values.Length + _values.Length) % _values.Length];
        }
    }

    public float Latest => this[0];
}
