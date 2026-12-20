using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WhisperFlow.App.Runtime;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Views;

/// <summary>Töne pro Ereignis: an/aus, Tonauswahl oder eigene WAV-Datei, Probehören, gemeinsame Lautstärke.</summary>
public sealed class SoundSettingsPanel : StackPanel
{
    private static readonly (SoundEvent Event, string Text)[] Events =
    [
        (SoundEvent.Start, "Start"),
        (SoundEvent.Pause, "Pause / Fortsetzen"),
        (SoundEvent.Stop, "Ende"),
        (SoundEvent.Error, "Fehler"),
        (SoundEvent.Cancel, "Abbruch")
    ];

    private static readonly (SoundChoice, string)[] Choices =
    [
        (SoundChoice.Soft, "Sanft"),
        (SoundChoice.DoubleTone, "Doppelton"),
        (SoundChoice.Chime, "Glocke"),
        (SoundChoice.Click, "Klick"),
        (SoundChoice.Custom, "Eigene WAV-Datei …")
    ];

    private readonly AppServices _services;
    private readonly FeedbackSounds _preview = new();
    private readonly TextBlock _status = Ui.Label("", new Thickness(0, 6, 0, 0));

    public SoundSettingsPanel(AppServices services)
    {
        _services = services;
        PickFile = ShowFileDialog;
        var sounds = services.Settings.Current.General.Sounds;

        var slider = new Slider { Minimum = 0, Maximum = 100, Value = Math.Round(sounds.Volume * 100), Width = 260, IsSnapToTickEnabled = true, TickFrequency = 5, VerticalAlignment = VerticalAlignment.Center };
        var volText = Ui.Label($"{slider.Value:0} %", new Thickness(10, 0, 0, 0));
        volText.VerticalAlignment = VerticalAlignment.Center;
        slider.ValueChanged += (_, e) =>
        {
            volText.Text = $"{e.NewValue:0} %";
            Update(s => s.Sounds.Volume = e.NewValue / 100.0);
        };
        VolumeSlider = slider;
        Children.Add(Ui.Field("Lautstärke", Ui.Row(slider, volText)));

        foreach (var (ev, text) in Events) Children.Add(BuildRow(ev, text));
        Children.Add(_status);
        Unloaded += (_, _) => _preview.Dispose();
    }

    /// <summary>Anzahl der Ereigniszeilen (für den Smoke-Test).</summary>
    internal int EventRows => Events.Length;

    /// <summary>Bedienelemente je Ereignis (für den Selbsttest).</summary>
    internal Dictionary<SoundEvent, SoundRow> Rows { get; } = [];

    internal Slider VolumeSlider { get; private set; } = null!;

    internal string StatusText => _status.Text;

    internal FeedbackSounds Previewer => _preview;

    /// <summary>Dateiauswahl; im Selbsttest ersetzbar. Parameter: Fenstertitel, Rückgabe: Pfad oder null.</summary>
    internal Func<string, string?> PickFile { get; set; }

    internal sealed record SoundRow(CheckBox Enabled, ComboBox Sound, Button Play, Button File, TextBlock FileName);

    private string? ShowFileDialog(string title)
    {
        var dlg = new OpenFileDialog { Filter = "WAV-Dateien (*.wav)|*.wav", Title = title };
        return dlg.ShowDialog(Window.GetWindow(this)) == true ? dlg.FileName : null;
    }

    private Grid BuildRow(SoundEvent ev, string text)
    {
        var es = _services.Settings.Current.General.Sounds.For(ev);
        var fileLabel = Ui.Label(FileText(es), new Thickness(10, 0, 0, 0));
        fileLabel.VerticalAlignment = VerticalAlignment.Center;
        Button? fileButton = null;
        ComboBox? combo = null;

        // Eigene Datei wählen; bei Abbruch bleibt die bisherige Auswahl unverändert.
        bool ChooseFile()
        {
            var path = PickFile($"Ton für „{text}“ wählen");
            if (string.IsNullOrEmpty(path)) return false;
            Update(s => { s.Sounds.For(ev).Sound = SoundChoice.Custom; s.Sounds.For(ev).CustomFile = path; });
            return true;
        }

        void Refresh()
        {
            var cur = Current(ev);
            fileLabel.Text = FileText(cur);
            fileButton!.Visibility = cur.Sound == SoundChoice.Custom ? Visibility.Visible : Visibility.Collapsed;
        }

        combo = Ui.Combo(Choices, es.Sound, v =>
        {
            if (v == SoundChoice.Custom)
            {
                if (Current(ev).Sound != SoundChoice.Custom && !ChooseFile())
                {
                    combo!.SelectedIndex = Array.FindIndex(Choices, c => c.Item1 == Current(ev).Sound);
                    return;
                }
            }
            else
            {
                Update(s => s.Sounds.For(ev).Sound = v);
            }

            Refresh();
        }, 200);

        fileButton = Ui.Button("Datei …", (_, _) =>
        {
            ChooseFile();
            Refresh();
        });
        fileButton.Margin = new Thickness(10, 0, 0, 0);

        var enabled = Ui.Switch("", es.Enabled, v => Update(s => s.Sounds.For(ev).Enabled = v));
        enabled.VerticalAlignment = VerticalAlignment.Center;
        enabled.Margin = new Thickness(0, 0, 12, 0);
        var play = Ui.Button("▶ Probehören", (_, _) =>
        {
            var note = _preview.Preview(ev, Current(ev), _services.Settings.Current.General.Sounds.Volume, resumed: false);
            _status.Text = note ?? string.Empty;
        });
        play.Margin = new Thickness(10, 0, 0, 0);
        Refresh();
        Rows[ev] = new SoundRow(enabled, combo, play, fileButton, fileLabel);
        return Ui.Field(text, Ui.Row(enabled, combo, play, fileButton, fileLabel));
    }
    private SoundEventSettings Current(SoundEvent ev) => _services.Settings.Current.General.Sounds.For(ev);

    private static string FileText(SoundEventSettings es) => es.Sound == SoundChoice.Custom ? Path.GetFileName(es.CustomFile) : string.Empty;

    private void Update(Action<GeneralSettings> change) => _services.Settings.Update(s => change(s.General));
}
