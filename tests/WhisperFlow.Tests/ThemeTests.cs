using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using WhisperFlow.App.Themes;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.Tests;

public sealed class ThemeTests
{
    private static string ThemeFile(string name) => Path.Combine(RepoPaths.Root, "src", "WhisperFlow.App", "Themes", name);

    private static ResourceDictionary LoadDictionary(string name)
    {
        using var stream = File.OpenRead(ThemeFile(name));
        return (ResourceDictionary)XamlReader.Load(stream);
    }

    [Fact]
    public void DarkAndLight_DefineIdenticalKeys()
    {
        Sta.Run(() =>
        {
            var dark = LoadDictionary("Colors.Dark.xaml").Keys.Cast<string>().Order().ToList();
            var light = LoadDictionary("Colors.Light.xaml").Keys.Cast<string>().Order().ToList();

            Assert.NotEmpty(dark);
            Assert.Equal(dark, light);
            // Zu jeder Farbe gibt es einen Pinsel
            Assert.All(dark.Where(k => k.StartsWith("Color.", StringComparison.Ordinal)),
                k => Assert.Contains("Brush." + k["Color.".Length..], dark));
        });
    }

    [Fact]
    public void Controls_UseOnlyDynamicColorReferences()
    {
        var xaml = File.ReadAllText(ThemeFile("Controls.xaml"));
        Assert.DoesNotContain("{StaticResource Brush.", xaml);
        Assert.DoesNotContain("{StaticResource Color.", xaml);
    }

    public static TheoryData<string, string, string> ContrastPairs()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var file in new[] { "Colors.Dark.xaml", "Colors.Light.xaml" })
        {
            foreach (var (fg, bg) in new[]
                     {
                         ("TextPrimary", "WindowBackground"), ("TextPrimary", "Surface"), ("TextPrimary", "SurfaceAlt"),
                         ("TextSecondary", "WindowBackground"), ("TextSecondary", "Surface"),
                         ("AccentText", "Surface"), ("AccentText", "WindowBackground"),
                         ("OnAccent", "Accent"), ("OnAccent", "AccentHover"),
                         ("SidebarText", "Sidebar"), ("SidebarTextMuted", "Sidebar"), ("SidebarText", "SidebarItemActive"),
                         ("BottomBarText", "BottomBar"),
                         ("Danger", "Surface"), ("Warning", "Surface"), ("Success", "Surface"),
                         ("TextPrimary", "AccentSubtle")
                     })
            {
                data.Add(file, fg, bg);
            }
        }

        return data;
    }

    /// <summary>WCAG 2.x: normaler Text braucht mindestens 4,5 : 1.</summary>
    [Theory]
    [MemberData(nameof(ContrastPairs))]
    public void TextColors_MeetWcagAA(string file, string foreground, string background)
    {
        Sta.Run(() =>
        {
            var d = LoadDictionary(file);
            var ratio = ContrastRatio((Color)d["Color." + foreground], (Color)d["Color." + background]);
            Assert.True(ratio >= 4.5, $"{file}: {foreground} auf {background} = {ratio:0.00} : 1");
        });
    }

    [Fact]
    public void ContrastFormula_IsCorrect()
    {
        Assert.Equal(21.0, ContrastRatio(Colors.Black, Colors.White), 2);
        Assert.Equal(1.0, ContrastRatio(Colors.Gray, Colors.Gray), 2);
    }

    [Fact]
    public void ThemeManager_SwapsPalette_AndResolvesSystem()
    {
        Sta.Run(() =>
        {
            var target = new ResourceDictionary();
            target.MergedDictionaries.Add(new ResourceDictionary()); // anderes Wörterbuch bleibt erhalten
            var system = new FakeSystemTheme { Light = true };
            var manager = new ThemeManager(target, system, uri =>
                LoadDictionary(uri == ThemeManager.LightColorsUri ? "Colors.Light.xaml" : "Colors.Dark.xaml"));
            var changes = new List<AppTheme>();
            manager.EffectiveThemeChanged += (_, t) => changes.Add(t);

            manager.Apply(AppTheme.Dark);
            Assert.Equal(2, target.MergedDictionaries.Count);
            Assert.Equal(Color.FromRgb(0x0E, 0x13, 0x11), (Color)target["Color.WindowBackground"]);

            manager.Apply(AppTheme.Light);
            Assert.Equal(2, target.MergedDictionaries.Count);
            Assert.Equal(Color.FromRgb(0xEE, 0xF2, 0xEC), (Color)target["Color.WindowBackground"]);
            Assert.Equal(AppTheme.Light, manager.Effective);

            manager.Apply(AppTheme.System);
            Assert.Equal(AppTheme.Light, manager.Effective);
            system.Light = false;
            manager.Apply(AppTheme.System);
            Assert.Equal(AppTheme.Dark, manager.Effective);
            Assert.Equal(AppTheme.System, manager.Requested);

            Assert.Equal([AppTheme.Light, AppTheme.Dark], changes);
        });
    }

    [Fact]
    public void ThemeManager_ReplacesPaletteDeclaredInAppXaml()
    {
        Sta.Run(() =>
        {
            // Wie in App.xaml: Palette über Source aus den eingebetteten Ressourcen der App geladen
            var target = new ResourceDictionary();
            var initial = new ResourceDictionary { Source = ThemeManager.DarkColorsUri };
            target.MergedDictionaries.Add(initial);
            Assert.True(initial.Contains("Brush.Accent"));

            var manager = new ThemeManager(target, new FakeSystemTheme(), _ => LoadDictionary("Colors.Light.xaml"));
            manager.Apply(AppTheme.Light);

            Assert.Single(target.MergedDictionaries);
            Assert.DoesNotContain(initial, target.MergedDictionaries);
        });
    }

    internal static double ContrastRatio(Color a, Color b)
    {
        var la = RelativeLuminance(a);
        var lb = RelativeLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double RelativeLuminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    private sealed class FakeSystemTheme : ISystemThemeSource
    {
        public bool Light { get; set; }
        public bool AppsUseLightTheme() => Light;
    }
}
