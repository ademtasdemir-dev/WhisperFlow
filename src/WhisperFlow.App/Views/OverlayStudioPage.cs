using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WhisperFlow.App.Overlay;
using WhisperFlow.Core.Overlay;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Views;

/// <summary>Overlay-Studio: Design, Skin, Theme, Visualisierung, Größe, Deckkraft, Logo – mit Live-Vorschau aller Designs.</summary>
public sealed class OverlayStudioPage : UserControl
{
    private readonly AppServices _services;
    private readonly WrapPanel _gallery = new();
    private readonly StackPanel _states = new();
    private readonly TextBlock _opacityText = Ui.Label("");

    public OverlayStudioPage(AppServices services)
    {
        _services = services;
        Ui.Page("Overlay-Studio", "Das Overlay zeigt während des Diktats den Zustand und Ihren Mikrofonpegel. Es nimmt nie den Fokus und lässt Klicks durch – " +
                                  "mit gedrückter STRG-Taste können Sie es verschieben und die Knöpfe benutzen. Die Position wird pro Monitor gespeichert.", out var body);
        var s = services.Settings.Current.Overlay;

        body.Children.Add(Ui.Card("Design wählen (Klick auf eine Vorschau)", _gallery));
        var opacity = new Slider { Minimum = 20, Maximum = 100, Value = s.Opacity * 100, Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        opacity.ValueChanged += (_, e) =>
        {
            _opacityText.Text = $"{e.NewValue:0} %";
            Update(x => x.Overlay.Opacity = Math.Round(e.NewValue) / 100.0);
        };
        _opacityText.Text = $"{opacity.Value:0} %";
        var opacityRow = new StackPanel { Orientation = Orientation.Horizontal };
        opacityRow.Children.Add(opacity);
        _opacityText.Margin = new Thickness(12, 0, 0, 0);
        _opacityText.VerticalAlignment = VerticalAlignment.Center;
        opacityRow.Children.Add(_opacityText);

        body.Children.Add(Ui.Card("Aussehen",
            Ui.Field("Farben", Ui.Segment([(OverlaySkin.WhisperFlow, "WhisperFlow Grün"), (OverlaySkin.Classic, "Klassik Blau-Orange")], s.Skin, v => Update(x => x.Overlay.Skin = v))),
            Ui.Field("Hell / Dunkel", Ui.Segment([(OverlayThemeMode.Dark, "Dunkel"), (OverlayThemeMode.Light, "Hell"), (OverlayThemeMode.FollowApp, "Wie WhisperFlow")], s.ThemeMode, v => Update(x => x.Overlay.ThemeMode = v))),
            Ui.Field("Visualisierung", Ui.Segment([(OverlayVisualization.Waveform, "Wellenform"), (OverlayVisualization.SpeakingHead, "Sprechender Kopf")], s.Visualization, v => Update(x => x.Overlay.Visualization = v)),
                "Gilt für Leiste und Kapsel. Aufnahme-Icon, Stopp-Icon und Sprecher haben ihre eigene Anzeige."),
            Ui.Field("Größe", Ui.Segment([(OverlaySize.Small, "Klein"), (OverlaySize.Medium, "Mittel"), (OverlaySize.Large, "Groß")], s.Size, v => Update(x => x.Overlay.Size = v))),
            Ui.Field("Deckkraft", opacityRow),
            Ui.Switch("Logo im Overlay zeigen", s.ShowLogo, v => Update(x => x.Overlay.ShowLogo = v))));

        body.Children.Add(Ui.Card("Verhalten",
            Ui.Switch("Overlay während des Diktats anzeigen", s.Enabled, v => Update(x => x.Overlay.Enabled = v)),
            Ui.Switch("Auch im Leerlauf anzeigen („Bereit“)", s.ShowWhenIdle, v => Update(x => x.Overlay.ShowWhenIdle = v)),
            Ui.Label("Fehlermeldungen erscheinen immer, auch wenn das Overlay ausgeschaltet ist.", new Thickness(0, 6, 0, 0)),
            Ui.Row(
                Ui.Button("Vorschau auf dem Bildschirm", (_, _) => ShowLivePreview(), primary: true),
                Ui.Button("Position zurücksetzen", (_, _) => Update(x => x.Overlay.Placements.Clear())))));

        body.Children.Add(Ui.Card("Zustände des gewählten Designs", _states));
        Content = Ui.Scroll(body);
        Rebuild();
    }

    private void Update(Action<AppSettings> change)
    {
        _services.Settings.Update(change);
        Rebuild();
    }

    private bool AppDark => _services.Themes.Effective == AppTheme.Dark;

    private void Rebuild()
    {
        var current = _services.Settings.Current.Overlay;
        _gallery.Children.Clear();
        foreach (var design in Enum.GetValues<OverlayDesign>())
        {
            var settings = Clone(current);
            settings.Design = design;
            var visual = new OverlayVisual { Demo = true, Margin = new Thickness(10) };
            visual.Configure(settings, AppDark);
            visual.SetState(OverlayState.Recording);
            var panel = new StackPanel();
            var stage = new Border { Child = visual, CornerRadius = new CornerRadius(8), Padding = new Thickness(6), Background = new SolidColorBrush(Color.FromRgb(0x80, 0x88, 0x84)), HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(stage);
            panel.Children.Add(Ui.Label(DesignName(design), new Thickness(4, 6, 0, 0)));
            var selected = design == current.Design;
            var button = new Button { Content = panel, Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(8), BorderThickness = new Thickness(selected ? 2 : 1) };
            button.SetResourceReference(Control.BorderBrushProperty, selected ? "Brush.Accent" : "Brush.Border");
            var d = design;
            button.Click += (_, _) => Update(x => x.Overlay.Design = d);
            _gallery.Children.Add(button);
        }

        _states.Children.Clear();
        var states = new WrapPanel();
        foreach (var (state, msg) in new[] { (OverlayState.Recording, (string?)null), (OverlayState.Paused, null), (OverlayState.Processing, null), (OverlayState.Ready, "Fertig"), (OverlayState.Error, "Mikrofon nicht verfügbar") })
        {
            var visual = new OverlayVisual { Demo = state == OverlayState.Recording };
            visual.Configure(current, AppDark);
            visual.SetState(state, msg);
            for (var i = 0; i < 32; i++) visual.Levels.Push(0.02f + 0.03f * (float)Math.Abs(Math.Sin(i * 0.7)));
            visual.SetElapsed(TimeSpan.FromSeconds(42));
            var p = new StackPanel { Margin = new Thickness(0, 0, 16, 12) };
            p.Children.Add(new Border { Child = visual, Padding = new Thickness(6), CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(0x80, 0x88, 0x84)), HorizontalAlignment = HorizontalAlignment.Left });
            p.Children.Add(Ui.Label(OverlayLayout.StateText(state), new Thickness(4, 4, 0, 0)));
            states.Children.Add(p);
        }

        _states.Children.Add(states);
        var size = OverlayLayout.SizeFor(current.Design, current.Size);
        _states.Children.Add(Ui.Label($"Maß bei 100 % Skalierung: {size.Width} × {size.Height} Pixel (wird mit der Windows-Skalierung des Monitors vergrößert).", new Thickness(0, 4, 0, 0)));
    }

    private void ShowLivePreview()
    {
        if (Application.Current is App { Overlay: { } overlay })
        {
            overlay.ApplySettings();
            overlay.SetVisualState(OverlayState.Ready, "Vorschau – mit STRG verschieben");
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (_services.Runtime?.Dictation.State is null or Core.Dictation.DictationState.Idle && !_services.Settings.Current.Overlay.ShowWhenIdle) overlay.HideOverlay();
            };
            timer.Start();
        }
    }

    public static string DesignName(OverlayDesign d) => d switch
    {
        OverlayDesign.Bar => "Leiste",
        OverlayDesign.Capsule => "Kapsel",
        OverlayDesign.RecordIcon => "Aufnahme-Icon",
        OverlayDesign.StopIcon => "Stopp-Icon",
        OverlayDesign.Speaker => "Sprecher",
        _ => d.ToString()
    };

    private static OverlaySettings Clone(OverlaySettings s) => new()
    {
        Enabled = s.Enabled,
        Design = s.Design,
        Skin = s.Skin,
        ThemeMode = s.ThemeMode,
        Visualization = s.Visualization,
        Size = s.Size,
        Opacity = s.Opacity,
        ShowLogo = s.ShowLogo
    };
}
