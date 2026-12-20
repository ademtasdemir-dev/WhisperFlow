using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WhisperFlow.Core.Overlay;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Overlay;

/// <summary>
/// Zeichnet ein Overlay-Design komplett selbst (keine Bilder): 5 Designs × Dark/Light × 2 Skins × 2 Visualisierungen.
/// Wird im Overlay-Fenster und als Vorschau im Overlay-Studio verwendet.
/// Wellenform nach dem Vorbild der alten App: gespiegelte Balken, neue Pegel in der Mitte, außen auslaufend.
/// </summary>
public sealed class OverlayVisual : FrameworkElement
{
    private static readonly Geometry HeadGeometry = Geometry.Parse(
        "M0.30,1 L0.30,0.80 C0.12,0.72 0.06,0.48 0.13,0.31 C0.23,0.06 0.60,0.00 0.73,0.24 C0.76,0.30 0.77,0.36 0.78,0.40 L0.88,0.55 L0.79,0.58 L0.80,0.66 L0.76,0.69 L0.78,0.74 C0.77,0.82 0.70,0.84 0.60,0.82 L0.60,1 Z");

    private OverlayDesign _design = OverlayDesign.Capsule;
    private OverlaySize _size = OverlaySize.Medium;
    private OverlayVisualization _visualization = OverlayVisualization.Waveform;
    private OverlayPalette _palette = OverlayPalette.For(OverlaySkin.WhisperFlow, true);
    private bool _showLogo = true;
    private OverlayState _state = OverlayState.Ready;
    private string? _message;
    private TimeSpan _elapsed;
    private double _phase;

    public OverlayVisual()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
    }

    public LevelHistory Levels { get; } = new(32);

    /// <summary>Statisches Beispielmuster für Vorschauen.</summary>
    public bool Demo { get; set; }

    public OverlayDesign Design => _design;

    public OverlayState State => _state;

    public Rect PauseButtonRect { get; private set; } = Rect.Empty;

    public Rect StopButtonRect { get; private set; } = Rect.Empty;

    public void Configure(OverlaySettings s, bool appIsDark)
    {
        _design = s.Design;
        _size = s.Size;
        _visualization = s.Visualization;
        _showLogo = s.ShowLogo;
        var dark = s.ThemeMode switch { OverlayThemeMode.Dark => true, OverlayThemeMode.Light => false, _ => appIsDark };
        _palette = OverlayPalette.For(s.Skin, dark);
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void SetState(OverlayState state, string? message = null)
    {
        _state = state;
        _message = message;
        InvalidateVisual();
    }

    public void SetElapsed(TimeSpan elapsed) => _elapsed = elapsed;

    /// <summary>Nächstes Animationsbild (nur während Aufnahme/Verarbeitung aufgerufen).</summary>
    public void Tick()
    {
        _phase += 0.18;
        InvalidateVisual();
    }

    private double S => OverlayLayout.Scale(_size);

    protected override Size MeasureOverride(Size availableSize)
    {
        var (w, h) = OverlayLayout.SizeFor(_design, _size);
        if (_state == OverlayState.Error && !string.IsNullOrEmpty(_message) && _design is not (OverlayDesign.Bar or OverlayDesign.Capsule))
        {
            w = Math.Round(230 * S); // Fehlertext braucht Platz
        }

        return new Size(w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        PauseButtonRect = Rect.Empty;
        StopButtonRect = Rect.Empty;

        var bg = new SolidColorBrush(_palette.Background);
        var border = new Pen(new SolidColorBrush(Blend(_palette.Border, _palette.StateColor(_state), _state == OverlayState.Ready ? 0 : 0.45)), 1);
        dc.DrawRoundedRectangle(bg, border, new Rect(0.5, 0.5, w - 1, h - 1), (h - 1) / 2, (h - 1) / 2);

        var pad = 6 * S;
        var x = pad + 2 * S;
        var cy = h / 2;
        var icon = h - 2 * pad;

        if (_showLogo && _design is OverlayDesign.Bar or OverlayDesign.Capsule)
        {
            DrawLogo(dc, new Rect(x, pad, icon, icon));
            x += icon + 6 * S;
        }

        if (_state == OverlayState.Error)
        {
            DrawDot(dc, x + 4 * S, cy, 4 * S, _palette.StateColor(_state), 1);
            x += 14 * S;
            DrawText(dc, _message is { Length: > 0 } m ? m : "Fehler", x, cy, w - x - pad - 4 * S, 11.5 * S, _palette.Text, FontWeights.SemiBold);
            return;
        }

        if (_state == OverlayState.Ready && !Demo)
        {
            DrawCheck(dc, x + 6 * S, cy, 6 * S, _palette.StateColor(_state));
            x += 18 * S;
            DrawText(dc, _message is { Length: > 0 } m ? m : "Bereit", x, cy, w - x - pad, 11.5 * S, _palette.Text, FontWeights.SemiBold);
            return;
        }

        switch (_design)
        {
            case OverlayDesign.Bar:
            {
                DrawDot(dc, x + 4 * S, cy, 4 * S, _palette.StateColor(_state), PulseOpacity());
                x += 14 * S;
                var textWidth = 82 * S;
                DrawText(dc, OverlayLayout.StateText(_state), x, cy, textWidth, 12 * S, _palette.Text, FontWeights.SemiBold);
                x += textWidth;
                var timerWidth = 40 * S;
                DrawVisualization(dc, new Rect(x, pad, w - x - timerWidth - pad - 4 * S, h - 2 * pad));
                DrawTimer(dc, w - pad - timerWidth, cy, timerWidth);
                break;
            }

            case OverlayDesign.Capsule:
            {
                DrawDot(dc, x + 4 * S, cy, 4 * S, _palette.StateColor(_state), PulseOpacity());
                x += 14 * S;
                var btn = h - 2 * pad;
                var stop = new Rect(w - pad - btn, pad, btn, btn);
                var pause = new Rect(stop.Left - 4 * S - btn, pad, btn, btn);
                StopButtonRect = stop;
                PauseButtonRect = pause;
                var timerWidth = 38 * S;
                var timerX = pause.Left - 4 * S - timerWidth;
                DrawVisualization(dc, new Rect(x, pad, timerX - x - 4 * S, h - 2 * pad));
                DrawTimer(dc, timerX, cy, timerWidth);
                DrawPauseButton(dc, pause);
                DrawStopButton(dc, stop);
                break;
            }

            case OverlayDesign.RecordIcon:
            {
                // Mikrofon mit Aufnahmepunkt, dessen Ring mit dem Pegel pulsiert
                var r = icon / 2;
                var c = new Point(x + r, cy);
                var level = CurrentLevel();
                var state = _palette.StateColor(_state);
                dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(60 + 160 * level), state.R, state.G, state.B)), 1.5 * S), c, r * (0.75 + 0.25 * level), r * (0.75 + 0.25 * level));
                DrawMic(dc, c, r * 0.62, _palette.Text);
                DrawDot(dc, c.X + r * 0.62, c.Y - r * 0.55, 2.6 * S, state, PulseOpacity());
                DrawTimer(dc, x + icon + 6 * S, cy, w - x - icon - 6 * S - pad);
                break;
            }

            case OverlayDesign.StopIcon:
            {
                // Stopp-Symbol in einem Ring, der den Pegel als Bogen zeigt
                var r = icon / 2;
                var c = new Point(x + r, cy);
                var ringPen = new Pen(new SolidColorBrush(Color.FromArgb(70, _palette.Text.R, _palette.Text.G, _palette.Text.B)), 2 * S);
                dc.DrawEllipse(null, ringPen, c, r - S, r - S);
                var level = CurrentLevel();
                var sweep = _state == OverlayState.Processing ? 90 : Math.Max(12, 360 * level);
                var start = _state == OverlayState.Processing ? _phase * 60 : -90;
                DrawArc(dc, c, r - S, start, sweep, new Pen(new SolidColorBrush(_state == OverlayState.Processing ? _palette.Highlight : _palette.StateColor(_state)), 2.2 * S) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                var sq = r * 0.72;
                dc.DrawRoundedRectangle(new SolidColorBrush(_palette.StateColor(_state)), null, new Rect(c.X - sq / 2, c.Y - sq / 2, sq, sq), 2 * S, 2 * S);
                DrawTimer(dc, x + icon + 6 * S, cy, w - x - icon - 6 * S - pad);
                break;
            }

            case OverlayDesign.Speaker:
            {
                var vizWidth = icon * 1.45;
                DrawHead(dc, new Rect(x, pad, vizWidth, icon));
                DrawTimer(dc, x + vizWidth + 4 * S, cy, w - x - vizWidth - 4 * S - pad);
                break;
            }
        }
    }

    private void DrawVisualization(DrawingContext dc, Rect area)
    {
        if (area.Width <= 4 || area.Height <= 2) return;
        if (_visualization == OverlayVisualization.SpeakingHead)
        {
            var headW = Math.Min(area.Width, area.Height * 1.45);
            DrawHead(dc, new Rect(area.Left + (area.Width - headW) / 2, area.Top, headW, area.Height));
        }
        else
        {
            DrawWaveform(dc, area);
        }
    }

    /// <summary>Gespiegelte Wellenform (übernommen aus der Wellenform-Anzeige der alten App, Farben aus dem Skin).</summary>
    private void DrawWaveform(DrawingContext dc, Rect area)
    {
        var barWidth = Math.Max(1.5, 2.6 * S);
        var count = Math.Max(5, (int)(area.Width / (barWidth * 2.1)));
        if (count % 2 == 0) count--;
        var step = area.Width / count;
        var center = (count - 1) / 2.0;
        var half = Math.Max(1.0, center);
        var minHeight = Math.Max(2.0, barWidth);
        var primary = new SolidColorBrush(_palette.Primary);
        var highlight = new SolidColorBrush(_palette.Highlight);
        var active = _state is OverlayState.Recording or OverlayState.Processing || Demo;

        for (var i = 0; i < count; i++)
        {
            var distance = Math.Abs(i - center);
            var rel = distance / half;
            double level;
            if (Demo) level = DemoLevel(i, count);
            else if (_state == OverlayState.Processing) level = 0.25 + 0.2 * Math.Sin(_phase * 2 - distance * 0.7);
            else
            {
                var idx = Math.Min(Levels.Capacity - 1, (int)Math.Round(distance));
                var jitter = 0.78 + 0.22 * Math.Abs(Math.Sin(i * 1.7 + idx * 0.9));
                level = Levels[idx] * jitter;
            }

            var envelope = 1.0 - Math.Pow(rel, 1.6) * 0.72;
            var barHeight = active || _state == OverlayState.Paused ? Math.Max(minHeight, level * envelope * area.Height) : minHeight;
            var bx = area.Left + i * step + (step - barWidth) / 2;
            var by = area.Top + (area.Height - barHeight) / 2;
            var opacity = _state == OverlayState.Paused ? 0.45 : Math.Clamp(1.0 - rel * 0.6, 0.35, 1.0);
            dc.PushOpacity(opacity);
            dc.DrawRoundedRectangle(rel <= 0.22 ? highlight : primary, null, new Rect(bx, by, barWidth, barHeight), barWidth / 2, barWidth / 2);
            dc.Pop();
        }
    }

    /// <summary>Sprechender Kopf im Profil, Schallbögen bewegen sich mit dem Pegel.</summary>
    private void DrawHead(DrawingContext dc, Rect area)
    {
        var headSize = area.Height;
        var head = HeadGeometry.Clone();
        head.Transform = new MatrixTransform(headSize * 0.9, 0, 0, headSize, area.Left, area.Top);
        dc.DrawGeometry(new SolidColorBrush(_palette.Text), null, head);

        var level = Demo ? 0.8 : _state == OverlayState.Processing ? 0.35 + 0.35 * Math.Abs(Math.Sin(_phase)) : CurrentLevel();
        var mouth = new Point(area.Left + headSize * 0.9 * 0.84, area.Top + headSize * 0.62);
        var color = _state is OverlayState.Recording or OverlayState.Processing || Demo ? _palette.Highlight : _palette.TextMuted;
        for (var k = 0; k < 3; k++)
        {
            var threshold = k * 0.22;
            var strength = Math.Clamp((level - threshold) / 0.3, 0, 1);
            if (_state == OverlayState.Paused) strength = 0.25;
            var radius = headSize * (0.22 + 0.17 * k) * (0.92 + 0.08 * level);
            var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(40 + 215 * strength), color.R, color.G, color.B)), Math.Max(1.2, 1.7 * S))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            DrawArc(dc, mouth, radius, -40, 80, pen);
        }
    }

    private void DrawLogo(DrawingContext dc, Rect r)
    {
        dc.DrawRoundedRectangle(new SolidColorBrush(_palette.LogoBack), null, r, r.Width * 0.28, r.Width * 0.28);
        var fore = new SolidColorBrush(_palette.LogoFore);
        double[] heights = [0.32, 0.62, 0.9, 0.62, 0.32];
        var bw = r.Width * 0.1;
        var gap = r.Width * 0.06;
        var total = heights.Length * bw + (heights.Length - 1) * gap;
        var x0 = r.Left + (r.Width - total) / 2;
        for (var i = 0; i < heights.Length; i++)
        {
            var bh = r.Height * 0.62 * heights[i];
            dc.DrawRoundedRectangle(fore, null, new Rect(x0 + i * (bw + gap), r.Top + (r.Height - bh) / 2, bw, bh), bw / 2, bw / 2);
        }
    }

    private void DrawPauseButton(DrawingContext dc, Rect r)
    {
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(36, _palette.Text.R, _palette.Text.G, _palette.Text.B)), null, Center(r), r.Width / 2, r.Height / 2);
        var fore = new SolidColorBrush(_palette.Text);
        if (_state == OverlayState.Paused)
        {
            // Fortsetzen-Dreieck
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(r.Left + r.Width * 0.40, r.Top + r.Height * 0.30), true, true);
                ctx.LineTo(new Point(r.Left + r.Width * 0.72, r.Top + r.Height * 0.50), true, false);
                ctx.LineTo(new Point(r.Left + r.Width * 0.40, r.Top + r.Height * 0.70), true, false);
            }

            dc.DrawGeometry(fore, null, g);
        }
        else
        {
            var bw = r.Width * 0.12;
            dc.DrawRectangle(fore, null, new Rect(r.Left + r.Width * 0.34, r.Top + r.Height * 0.31, bw, r.Height * 0.38));
            dc.DrawRectangle(fore, null, new Rect(r.Left + r.Width * 0.54, r.Top + r.Height * 0.31, bw, r.Height * 0.38));
        }
    }

    private void DrawStopButton(DrawingContext dc, Rect r)
    {
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(36, _palette.Text.R, _palette.Text.G, _palette.Text.B)), null, Center(r), r.Width / 2, r.Height / 2);
        var sq = r.Width * 0.34;
        dc.DrawRoundedRectangle(new SolidColorBrush(_palette.StateColor(OverlayState.Recording)), null, new Rect(Center(r).X - sq / 2, Center(r).Y - sq / 2, sq, sq), 1.5 * S, 1.5 * S);
    }

    private void DrawTimer(DrawingContext dc, double x, double cy, double width)
    {
        var e = _elapsed;
        var text = Demo ? "00:14" : $"{(int)e.TotalMinutes:00}:{e.Seconds:00}";
        DrawText(dc, text, x, cy, width, 12 * S, _state == OverlayState.Paused ? _palette.StateColor(OverlayState.Paused) : _palette.Text, FontWeights.SemiBold, alignRight: true);
    }

    private void DrawText(DrawingContext dc, string text, double x, double cy, double maxWidth, double size, Color color, FontWeight weight, bool alignRight = false)
    {
        if (maxWidth <= 4) return;
        var ft = new FormattedText(text, CultureInfo.GetCultureInfo("de-DE"), FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
            size, new SolidColorBrush(color), VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = maxWidth,
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = alignRight ? TextAlignment.Right : TextAlignment.Left
        };
        dc.DrawText(ft, new Point(x, cy - ft.Height / 2));
    }

    private static void DrawDot(DrawingContext dc, double x, double y, double r, Color c, double opacity)
    {
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(70 * opacity), c.R, c.G, c.B)), null, new Point(x, y), r * 1.8, r * 1.8);
        dc.DrawEllipse(new SolidColorBrush(c), null, new Point(x, y), r, r);
    }

    private void DrawCheck(DrawingContext dc, double x, double y, double r, Color c)
    {
        dc.DrawEllipse(new SolidColorBrush(c), null, new Point(x, y), r * 1.3, r * 1.3);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(x - r * 0.6, y), false, false);
            ctx.LineTo(new Point(x - r * 0.15, y + r * 0.5), true, false);
            ctx.LineTo(new Point(x + r * 0.65, y - r * 0.45), true, false);
        }

        dc.DrawGeometry(null, new Pen(Brushes.White, 1.6 * S) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
    }

    private void DrawMic(DrawingContext dc, Point c, double r, Color color)
    {
        var brush = new SolidColorBrush(color);
        var pen = new Pen(brush, Math.Max(1.2, 1.5 * S)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var bodyW = r * 0.7;
        var bodyH = r * 1.15;
        dc.DrawRoundedRectangle(brush, null, new Rect(c.X - bodyW / 2, c.Y - r, bodyW, bodyH), bodyW / 2, bodyW / 2);
        DrawArc(dc, new Point(c.X, c.Y - r + bodyH * 0.55), r * 0.62, 180, -180, pen);
        dc.DrawLine(pen, new Point(c.X, c.Y + r * 0.2), new Point(c.X, c.Y + r * 0.62));
        dc.DrawLine(pen, new Point(c.X - r * 0.35, c.Y + r * 0.62), new Point(c.X + r * 0.35, c.Y + r * 0.62));
    }

    /// <summary>Kreisbogen; Winkel in Grad, 0° = rechts, positiv im Uhrzeigersinn (Bildschirmkoordinaten).</summary>
    private static void DrawArc(DrawingContext dc, Point c, double r, double startDeg, double sweepDeg, Pen pen)
    {
        if (Math.Abs(sweepDeg) >= 359.9) { dc.DrawEllipse(null, pen, c, r, r); return; }
        var a0 = startDeg * Math.PI / 180;
        var a1 = (startDeg + sweepDeg) * Math.PI / 180;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)), false, false);
            ctx.ArcTo(new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1)), new Size(r, r), 0, Math.Abs(sweepDeg) > 180,
                sweepDeg > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
        }

        dc.DrawGeometry(null, pen, g);
    }

    private double CurrentLevel()
    {
        if (Demo) return 0.7;
        if (_state != OverlayState.Recording) return _state == OverlayState.Paused ? 0.15 : 0.3;
        return Math.Max(Levels[0], Math.Max(Levels[1], Levels[2]));
    }

    private double PulseOpacity() => _state == OverlayState.Recording ? 0.55 + 0.45 * Math.Abs(Math.Sin(_phase * 0.8)) : 1;

    private static Point Center(Rect r) => new(r.Left + r.Width / 2, r.Top + r.Height / 2);

    private static Color Blend(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static double DemoLevel(int i, int count)
    {
        var t = i / (double)Math.Max(1, count - 1);
        var wave = 0.55 * Math.Abs(Math.Sin(t * Math.PI * 3.2)) + 0.35 * Math.Abs(Math.Sin(t * Math.PI * 9.0 + 0.6)) + 0.1;
        var centerBoost = 1.0 - Math.Abs(t - 0.5) * 0.9;
        return Math.Clamp(wave * centerBoost * 1.15, 0.08, 1.0);
    }
}
