using WhisperFlow.Core.Overlay;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.Tests;

public class OverlayLayoutTests
{
    [Fact]
    public void Designs_und_Groessen_sind_echt_unterschiedlich_und_kompakt()
    {
        foreach (var design in Enum.GetValues<OverlayDesign>())
        {
            var s = OverlayLayout.SizeFor(design, OverlaySize.Small);
            var m = OverlayLayout.SizeFor(design, OverlaySize.Medium);
            var l = OverlayLayout.SizeFor(design, OverlaySize.Large);
            Assert.True(s.Width < m.Width && m.Width < l.Width);
            Assert.True(m.Height <= 34, "Mittel passt in die Höhe einer Adresszeile");
        }

        Assert.True(OverlayLayout.SizeFor(OverlayDesign.RecordIcon, OverlaySize.Medium).Width < OverlayLayout.SizeFor(OverlayDesign.Bar, OverlaySize.Medium).Width / 2);
    }

    [Fact]
    public void Standardposition_unten_mittig_ueber_der_Taskleiste()
    {
        var work = new PixelRect(0, 0, 2560, 1392);
        var (x, y) = OverlayLayout.DefaultPosition(work, 345, 51, 1.5);
        Assert.Equal((2560 - 345) / 2, x);
        Assert.Equal(1392 - 51 - 18, y);
    }

    [Fact]
    public void Position_bleibt_bei_anderer_Aufloesung_und_DPI_sichtbar()
    {
        var work = new PixelRect(1920, 0, 1920, 1040);
        var p = OverlayLayout.ToPlacement(1920 + 1690, 990, work, 230, 34);
        Assert.InRange(p.RelativeX, 0.999, 1.0);

        // Anderer Monitor/Skalierung: rechte untere Ecke bleibt rechte untere Ecke, nie außerhalb
        var small = new PixelRect(-1280, 0, 1280, 984);
        var (x, y) = OverlayLayout.FromPlacement(p, small, 345, 51);
        Assert.Equal(-1280 + 1280 - 345, x);
        Assert.True(y + 51 <= 984);

        var outside = OverlayLayout.FromPlacement(new OverlayPlacement { RelativeX = 7, RelativeY = -3 }, small, 100, 30);
        Assert.Equal((-1280 + 1280 - 100, 0), outside);
    }

    [Fact]
    public void Pegelverlauf_neuester_zuerst()
    {
        var h = new LevelHistory(4);
        h.Push(0.01f);
        h.Push(0.04f);
        Assert.True(h[0] > h[1]);
        Assert.Equal(h[0], h.Latest);
        for (var i = 0; i < 10; i++) h.Push(0);
        Assert.Equal(0, h[3]);
        h.Push(1);
        Assert.Equal(1, h[0]);
    }

    [Fact]
    public void Ungueltige_Overlay_Werte_werden_repariert()
    {
        var s = new AppSettings();
        s.Overlay.Design = (OverlayDesign)99;
        s.Overlay.Size = (OverlaySize)(-1);
        SettingsNormalizer.Normalize(s);
        Assert.Equal(OverlayDesign.Capsule, s.Overlay.Design);
        Assert.Equal(OverlaySize.Medium, s.Overlay.Size);
    }
}
