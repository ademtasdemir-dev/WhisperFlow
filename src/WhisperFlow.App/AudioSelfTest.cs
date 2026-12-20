using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using WhisperFlow.App.Overlay;
using WhisperFlow.App.Runtime;
using WhisperFlow.App.Views;
using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App;

/// <summary>
/// <c>WhisperFlow.exe --selftest-audio --data-dir=…</c>: automatische Abnahme der Ton- und Mikrofon-Einstellungen
/// (Ereignisse, alle Klangvarianten, eigene WAV-Dateien, Lautstärke, Speicherung, Mikrofon-Auswahl mit Pegel,
/// ungefragte Hinweise). Spielt Töne hörbar ab und misst sie über die Windows-Loopback-Aufnahme.
/// Mikrofone werden nur kurz geöffnet; es wird ausschließlich der Pegel ausgewertet, nichts gespeichert.
/// Ergebnis: <c>selftest-audio.txt</c> im Datenordner, Exit-Code 0 = bestanden.
/// </summary>
internal static class AudioSelfTest
{
    private static readonly SoundChoice[] BuiltIn = [SoundChoice.Soft, SoundChoice.DoubleTone, SoundChoice.Chime, SoundChoice.Click];
    private static readonly List<string> Lines = [];
    private static int _failures;

    public static void Start(AppServices services, Action<int> exit)
    {
        Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
        {
            int code;
            try
            {
                code = await RunAsync(services);
            }
            catch (Exception ex)
            {
                Fail("Selbsttest abgebrochen", ex.ToString());
                code = 1;
            }

            File.WriteAllText(Path.Combine(services.Paths.Root, "selftest-audio.txt"), string.Join(Environment.NewLine, Lines) + Environment.NewLine, Encoding.UTF8);
            exit(code);
        });
    }

    private static async Task<int> RunAsync(AppServices services)
    {
        Lines.Add($"WhisperFlow {AppInfo.Version} Audio-Selbsttest {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        var work = Directory.CreateDirectory(Path.Combine(services.Paths.Root, "selftest-audio")).FullName;

        Check("Standardwerte Töne", () =>
        {
            var s = new SoundSettings();
            Expect(Math.Abs(s.Volume - 0.3) < 1e-9, "Lautstärke nicht 30 %");
            Expect(s.Start.Enabled && s.Pause.Enabled && s.Stop.Enabled && s.Error.Enabled && !s.Cancel.Enabled, "Ein/Aus-Standard falsch");
            Expect(new GeneralSettings().PlayFeedbackSounds, "Hauptschalter aus");
            return "Lautstärke 30 %, Start/Pause/Ende/Fehler an, Abbruch aus";
        });

        CheckEventMapping();
        CheckEventSwitching();
        CheckVariantsAnalysis();
        CheckVolume();
        var wavs = CreateWavFiles(work);
        CheckCustomWavDecoding(wavs);

        using var loop = LoopbackMeter.TryStart(out var loopError);
        if (loop is null) Info("Loopback-Messung", $"nicht verfügbar ({loopError}) – Wiedergabe nur ohne Messung geprüft");
        await CheckPlaybackVariantsAsync(loop);
        await CheckPlaybackWavAsync(loop, wavs);

        var host = new Window { Width = 900, Height = 700, ShowInTaskbar = false, WindowStyle = WindowStyle.None, ShowActivated = false, Left = -10000, Top = -10000 };
        CheckSoundPanel(services, host, wavs);
        CheckPersistenceAndNormalization(services, work);
        await CheckMicrophonesAsync(services, host);
        CheckUnrequestedNotifications();
        host.Close();

        Lines.Add(_failures == 0 ? "ERGEBNIS: BESTANDEN" : $"ERGEBNIS: NICHT BESTANDEN ({_failures} Fehler)");
        return _failures == 0 ? 0 : 1;
    }

    // ---------- Ereignisse ----------

    private static void CheckEventMapping() => Check("Ereignis-Zuordnung (alle Zustandswechsel)", () =>
    {
        var expected = new Dictionary<(DictationState, DictationState), SoundEvent?>
        {
            [(DictationState.Idle, DictationState.Recording)] = SoundEvent.Start,
            [(DictationState.Recording, DictationState.Paused)] = SoundEvent.Pause,
            [(DictationState.Paused, DictationState.Recording)] = SoundEvent.Pause,
            [(DictationState.Recording, DictationState.Processing)] = SoundEvent.Stop,
            [(DictationState.Paused, DictationState.Processing)] = SoundEvent.Stop,
            [(DictationState.Processing, DictationState.Idle)] = null,
            [(DictationState.Recording, DictationState.Idle)] = null,
            [(DictationState.Paused, DictationState.Idle)] = null,
        };
        foreach (var ((a, b), want) in expected)
        {
            var got = FeedbackSounds.EventForStatus(a, b);
            Expect(got == want, $"{a}→{b}: erwartet {want?.ToString() ?? "kein Ton"}, erhalten {got?.ToString() ?? "kein Ton"}");
        }

        foreach (var s in Enum.GetValues<DictationState>()) Expect(FeedbackSounds.EventForStatus(s, s) is null, $"{s}→{s} spielt Ton");
        var outcomes = new Dictionary<DictationOutcomeKind, SoundEvent?>
        {
            [DictationOutcomeKind.Failed] = SoundEvent.Error,
            [DictationOutcomeKind.NotInserted] = SoundEvent.Error,
            [DictationOutcomeKind.Cancelled] = SoundEvent.Cancel,
            [DictationOutcomeKind.Inserted] = null,
            [DictationOutcomeKind.SavedAsNote] = null,
            [DictationOutcomeKind.NothingRecognized] = null,
        };
        foreach (var (k, want) in outcomes) Expect(FeedbackSounds.EventForOutcome(k) == want, $"Ergebnis {k}: falscher Ton");
        return $"{expected.Count + 4} Zustandswechsel, {outcomes.Count} Ergebnisarten korrekt";
    });

    private static void CheckEventSwitching() => Check("Ereignisse Start, Pause/Fortsetzen, Ende, Abbruch, Fehler mit Schaltern", () =>
    {
        List<SoundEvent> Run(GeneralSettings g)
        {
            using var fs = new FeedbackSounds { OutputOverride = _ => { } };
            var played = new List<SoundEvent>();
            fs.Played += played.Add;
            void St(DictationState s) => fs.OnStatus(new DictationStatus(s, DictationTarget.Insert, null), g);
            // Diktat mit Pause und Fortsetzen
            St(DictationState.Recording); St(DictationState.Paused); St(DictationState.Recording); St(DictationState.Processing);
            fs.OnOutcome(Outcome(DictationOutcomeKind.Inserted), g); St(DictationState.Idle);
            // Abbruch
            St(DictationState.Recording); fs.OnOutcome(Outcome(DictationOutcomeKind.Cancelled), g); St(DictationState.Idle);
            // Fehler
            St(DictationState.Recording); St(DictationState.Processing); fs.OnOutcome(Outcome(DictationOutcomeKind.Failed), g); St(DictationState.Idle);
            return played;
        }

        var all = new GeneralSettings();
        all.Sounds.Cancel.Enabled = true;
        var seq = string.Join(",", Run(all));
        Expect(seq == "Start,Pause,Pause,Stop,Start,Cancel,Start,Stop,Error", "Folge: " + seq);
        Expect(string.Join(",", Run(new GeneralSettings())) == "Start,Pause,Pause,Stop,Start,Start,Stop,Error", "Abbruch-Ton im Standard nicht aus");
        var off = new GeneralSettings { PlayFeedbackSounds = false };
        Expect(Run(off).Count == 0, "Hauptschalter aus spielt Töne");
        foreach (var ev in Enum.GetValues<SoundEvent>())
        {
            var g = new GeneralSettings();
            g.Sounds.Cancel.Enabled = true;
            g.Sounds.For(ev).Enabled = false;
            Expect(!Run(g).Contains(ev), $"{ev} ausgeschaltet, klingt aber");
        }

        return "Folge: " + seq + "; Hauptschalter und jeder Einzelschalter wirken";
    });

    private static DictationOutcome Outcome(DictationOutcomeKind kind) => new(kind, "Test");

    // ---------- Klangvarianten ----------

    private static void CheckVariantsAnalysis() => Check("20 Klangvarianten (4 Klänge × 5 Ereignisse): Signal, Pegel, Länge, kein Knacken", () =>
    {
        var fingerprints = new HashSet<string>();
        var details = new List<string>();
        foreach (var choice in BuiltIn)
            foreach (var ev in Enum.GetValues<SoundEvent>())
            {
                var src = FeedbackSounds.BuildSource(ev, new SoundEventSettings { Sound = choice }, 1.0, false, out var file, out var note);
                file?.Dispose();
                Expect(note is null, $"{choice}/{ev}: Hinweis {note}");
                Expect(src.WaveFormat.Channels == 2, $"{choice}/{ev}: nicht Stereo");
                var s = ReadAll(src);
                var ms = s.Length / 2 * 1000.0 / src.WaveFormat.SampleRate;
                var peak = s.Max(Math.Abs);
                Expect(s.All(float.IsFinite), $"{choice}/{ev}: ungültige Werte");
                Expect(ms is >= 30 and <= 400, $"{choice}/{ev}: Länge {ms:0} ms");
                Expect(peak is > 0.02f and <= 0.25f, $"{choice}/{ev}: Spitzenpegel {peak:0.000}");
                Expect(Math.Abs(s[0]) < 0.005 && Math.Abs(s[^1]) < 0.005, $"{choice}/{ev}: hartes Ein-/Ausschalten (Knacken)");
                for (var i = 0; i < s.Length; i += 2) Expect(s[i] == s[i + 1], $"{choice}/{ev}: Kanäle ungleich");
                Expect(fingerprints.Add(Fingerprint(s)), $"{choice}/{ev}: identisch mit einer anderen Variante");
                details.Add($"{choice}/{ev} {ms:0} ms, Spitze {peak:0.000}");
            }

        var resume = ReadAll(FeedbackSounds.BuildSource(SoundEvent.Pause, new SoundEventSettings(), 1, true, out _, out _));
        Expect(fingerprints.Add(Fingerprint(resume)), "Fortsetzen klingt gleich wie Pause");
        return $"{details.Count} Varianten alle verschieden, Fortsetzen ≠ Pause; " + string.Join("; ", details.Take(5)) + " …";
    });

    private static void CheckVolume() => Check("Lautstärkeregelung (0 bis 100 %)", () =>
    {
        var reference = ReadAll(FeedbackSounds.BuildSource(SoundEvent.Start, new SoundEventSettings(), 1.0, false, out _, out _)).Max(Math.Abs);
        var report = new List<string>();
        foreach (var v in new[] { 0.0, 0.05, 0.15, 0.3, 0.55, 0.8, 1.0 })
        {
            var p = ReadAll(FeedbackSounds.BuildSource(SoundEvent.Start, new SoundEventSettings(), v, false, out _, out _)).Max(Math.Abs);
            Expect(Math.Abs(p - reference * v) <= reference * 0.01 + 1e-6, $"Lautstärke {v:P0}: Spitze {p:0.0000}, erwartet {reference * v:0.0000}");
            report.Add($"{v:P0}→{p:0.0000}");
        }

        var clamped = ReadAll(FeedbackSounds.BuildSource(SoundEvent.Start, new SoundEventSettings(), 3.0, false, out _, out _)).Max(Math.Abs);
        Expect(Math.Abs(clamped - reference) < 1e-6, "Werte über 100 % nicht begrenzt");
        return "linear: " + string.Join(", ", report);
    });

    // ---------- Eigene WAV-Dateien ----------

    private sealed record Wav(string Name, string Path, bool Playable, double Seconds, int Rate);

    private static List<Wav> CreateWavFiles(string dir)
    {
        var list = new List<Wav>();
        Wav Make(string name, int rate, int bits, int channels, double seconds, bool isFloat = false)
        {
            var path = System.IO.Path.Combine(dir, name);
            var format = isFloat ? WaveFormat.CreateIeeeFloatWaveFormat(rate, channels) : new WaveFormat(rate, bits, channels);
            using (var w = new WaveFileWriter(path, format))
            {
                var frames = (int)(rate * seconds);
                for (var i = 0; i < frames; i++)
                {
                    var env = Math.Min(1.0, Math.Min(i, frames - 1 - i) / (rate * 0.005));
                    var v = (float)(0.5 * env * Math.Sin(2 * Math.PI * 440 * i / rate));
                    for (var c = 0; c < channels; c++)
                    {
                        if (bits == 8) w.WriteByte((byte)Math.Clamp(128 + (int)Math.Round(v * 127), 0, 255));
                        else w.WriteSample(v);
                    }
                }
            }

            return new Wav(name, path, channels <= 2, Math.Min(seconds, FeedbackSounds.MaxCustomLength.TotalSeconds), rate);
        }

        list.Add(Make("mono-16bit-44100.wav", 44100, 16, 1, 0.5));
        list.Add(Make("stereo-16bit-48000.wav", 48000, 16, 2, 0.5));
        list.Add(Make("stereo-float-96000.wav", 96000, 32, 2, 0.5, isFloat: true));
        list.Add(Make("mono-24bit-22050.wav", 22050, 24, 1, 0.5));
        list.Add(Make("mono-8bit-8000.wav", 8000, 8, 1, 0.5));
        list.Add(Make("lang-10s-44100.wav", 44100, 16, 1, 10));
        list.Add(Make("sechs-kanaele-48000.wav", 48000, 16, 6, 0.3));
        var corrupt = System.IO.Path.Combine(dir, "kaputt.wav");
        File.WriteAllBytes(corrupt, [.. Encoding.ASCII.GetBytes("RIFF\x10\0\0\0WAVEfmt "), .. new byte[] { 1, 2, 3, 4, 5, 6, 7 }]);
        list.Add(new Wav("kaputt.wav", corrupt, false, 0, 0));
        var empty = System.IO.Path.Combine(dir, "leer.wav");
        File.WriteAllBytes(empty, []);
        list.Add(new Wav("leer.wav", empty, false, 0, 0));
        var text = System.IO.Path.Combine(dir, "text-als-wav.wav");
        File.WriteAllText(text, "Das ist keine Audiodatei.");
        list.Add(new Wav("text-als-wav.wav", text, false, 0, 0));
        list.Add(new Wav("fehlt.wav", System.IO.Path.Combine(dir, "fehlt.wav"), false, 0, 0));
        return list;
    }

    private static void CheckCustomWavDecoding(List<Wav> wavs) => Check("Eigene WAV-Dateien: Inhalt, Länge, Fehlerfälle", () =>
    {
        var report = new List<string>();
        foreach (var w in wavs)
        {
            var es = new SoundEventSettings { Sound = SoundChoice.Custom, CustomFile = w.Path };
            var src = FeedbackSounds.BuildSource(SoundEvent.Start, es, 1.0, false, out var file, out var note);
            try
            {
                var s = ReadAll(src);
                var seconds = s.Length / 2.0 / src.WaveFormat.SampleRate;
                var hz = DominantFrequency(s, src.WaveFormat.SampleRate);
                if (w.Playable)
                {
                    Expect(note is null, $"{w.Name}: unerwarteter Hinweis {note}");
                    Expect(Math.Abs(seconds - w.Seconds) < 0.02, $"{w.Name}: Länge {seconds:0.00} s statt {w.Seconds:0.00} s");
                    Expect(Math.Abs(hz - 440) < 15, $"{w.Name}: Frequenz {hz:0} Hz statt 440 Hz (falscher Inhalt?)");
                    Expect(Math.Abs(s.Max(Math.Abs) - 0.5) < 0.02, $"{w.Name}: Pegel {s.Max(Math.Abs):0.000} statt 0,5");
                    report.Add($"{w.Name} ok ({seconds:0.00} s, {hz:0} Hz)");
                }
                else
                {
                    Expect(note is { Length: > 0 }, $"{w.Name}: kein Hinweis");
                    Expect(Math.Abs(hz - 440) > 50 && s.Max(Math.Abs) > 0.02, $"{w.Name}: kein Standardton als Ersatz");
                    report.Add($"{w.Name} → Ersatzton, Hinweis „{note}“");
                }
            }
            finally
            {
                file?.Dispose();
            }

            // Datei darf nach der Wiedergabe nicht gesperrt bleiben
            if (File.Exists(w.Path)) using (File.Open(w.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        }

        return string.Join("; ", report);
    });

    // ---------- Wiedergabe auf dem Gerät ----------

    private static async Task CheckPlaybackVariantsAsync(LoopbackMeter? loop) => await CheckAsync("Wiedergabe aller 20 Klangvarianten auf dem Standard-Ausgabegerät", async () =>
    {
        using var fs = new FeedbackSounds();
        var heard = 0;
        var played = 0;
        var report = new List<string>();
        foreach (var choice in BuiltIn)
            foreach (var ev in Enum.GetValues<SoundEvent>())
            {
                var (error, peak) = await PlayAndMeasure(fs, loop, ev, new SoundEventSettings { Sound = choice }, 0.6);
                Expect(error is null, $"{choice}/{ev}: {error}");
                played++;
                if (peak > 0.005) heard++;
                report.Add($"{choice}/{ev} {peak:0.000}");
            }

        Expect(played == 20, "nicht alle Varianten abgespielt");
        if (loop is not null) Expect(heard == 20, $"nur {heard}/20 im Systemmix gemessen");
        return $"{played}/20 ohne Fehler abgespielt" + (loop is null ? "" : $", {heard}/20 im Systemmix gemessen (Spitze je Variante: {string.Join(", ", report)})");
    });

    private static async Task CheckPlaybackWavAsync(LoopbackMeter? loop, List<Wav> wavs) => await CheckAsync("Wiedergabe eigener WAV-Dateien (verschiedene Formate und Abtastraten)", async () =>
    {
        using var fs = new FeedbackSounds();
        var report = new List<string>();
        foreach (var w in wavs.Where(w => w.Playable && w.Seconds <= 1))
        {
            var (error, peak) = await PlayAndMeasure(fs, loop, SoundEvent.Start, new SoundEventSettings { Sound = SoundChoice.Custom, CustomFile = w.Path }, 0.3);
            Expect(error is null, $"{w.Name}: {error}");
            if (loop is not null) Expect(peak > 0.005, $"{w.Name}: im Systemmix nicht gemessen");
            report.Add($"{w.Name} {peak:0.000}");
        }

        var (err2, _) = await PlayAndMeasure(fs, loop, SoundEvent.Start, new SoundEventSettings { Sound = SoundChoice.Custom, CustomFile = wavs.First(w => w.Name == "kaputt.wav").Path }, 0.3);
        Expect(err2 is { Length: > 0 }, "kaputte Datei ohne Hinweis");
        return string.Join("; ", report) + "; kaputte Datei → Hinweis und Ersatzton";
    });

    /// <summary>Spielt einen Ton und wartet auf das Ende. Liefert Fehler/Hinweis und den im Systemmix gemessenen Spitzenpegel.</summary>
    private static async Task<(string? Error, float Peak)> PlayAndMeasure(FeedbackSounds fs, LoopbackMeter? loop, SoundEvent ev, SoundEventSettings es, double volume)
    {
        var done = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(Exception? e) => done.TrySetResult(e);
        fs.PlaybackStopped += Handler;
        try
        {
            loop?.Reset();
            var note = fs.Preview(ev, es, volume);
            if (note is { } n && n.StartsWith("Ton nicht abspielbar", StringComparison.Ordinal)) return (n, 0);
            var finished = await Task.WhenAny(done.Task, Task.Delay(5000));
            if (finished != done.Task) return ("Wiedergabe endet nicht", loop?.Peak ?? 0);
            if (done.Task.Result is { } ex) return ("Gerätefehler: " + ex.Message, loop?.Peak ?? 0);
            await Task.Delay(120); // Nachlauf der Loopback-Puffer
            return (note, loop?.Peak ?? 0);
        }
        finally
        {
            fs.PlaybackStopped -= Handler;
        }
    }

    // ---------- Bedienfeld und Speicherung ----------

    private static void CheckSoundPanel(AppServices services, Window host, List<Wav> wavs) => Check("Bedienfeld Töne: Auswahl, eigene Datei, Abbruch der Dateiwahl, Probehören, Lautstärke", () =>
    {
        var panel = new SoundSettingsPanel(services);
        host.Content = panel;
        host.Show();
        Pump();
        var good = wavs.First(w => w.Name == "stereo-16bit-48000.wav").Path;
        var other = wavs.First(w => w.Name == "mono-16bit-44100.wav").Path;
        string? nextPick = good;
        panel.PickFile = _ => nextPick;
        // Ersatzausgabe liest den Klang sofort vollständig (wie das Gerät), bevor die Datei geschlossen wird
        (float[] Samples, int Rate)? lastPlayed = null;
        panel.Previewer.OutputOverride = p => lastPlayed = (ReadAll(p), p.WaveFormat.SampleRate);

        // Eigene Datei für „Start“ wählen
        var start = panel.Rows[SoundEvent.Start];
        start.Sound.SelectedIndex = 4;
        Pump();
        var cur = services.Settings.Current.General.Sounds.Start;
        Expect(cur.Sound == SoundChoice.Custom && cur.CustomFile == good, "eigene Datei nicht übernommen");
        Expect(start.FileName.Text == Path.GetFileName(good), "Dateiname nicht angezeigt");
        Expect(start.File.Visibility == Visibility.Visible, "Knopf „Datei …“ nicht sichtbar");

        // Probehören spielt genau diese Datei
        start.Play.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Expect(lastPlayed is not null, "Probehören spielt nichts");
        Expect(Math.Abs(DominantFrequency(lastPlayed!.Value.Samples, lastPlayed.Value.Rate) - 440) < 15, "Probehören spielt nicht die gewählte Datei");
        Expect(panel.StatusText.Length == 0, "Hinweis beim Probehören: " + panel.StatusText);

        // Datei wechseln über „Datei …“
        nextPick = other;
        start.File.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Expect(services.Settings.Current.General.Sounds.Start.CustomFile == other, "Dateiwechsel nicht übernommen");

        // Abbruch der Dateiwahl lässt „Pause“ unverändert
        var pause = panel.Rows[SoundEvent.Pause];
        var before = services.Settings.Current.General.Sounds.Pause.Sound;
        nextPick = null;
        pause.Sound.SelectedIndex = 4;
        Pump();
        Expect(services.Settings.Current.General.Sounds.Pause.Sound == before, "Abbruch der Dateiwahl ändert die Einstellung");
        Expect(pause.Sound.SelectedIndex == Array.IndexOf(Enum.GetValues<SoundChoice>(), before), "Auswahl springt nach Abbruch nicht zurück");
        Expect(pause.File.Visibility == Visibility.Collapsed, "Knopf „Datei …“ ohne eigene Datei sichtbar");

        // Zurück auf eingebauten Ton
        start.Sound.SelectedIndex = 2;
        Expect(services.Settings.Current.General.Sounds.Start.Sound == SoundChoice.Chime, "Wechsel auf Glocke nicht übernommen");
        Expect(start.File.Visibility == Visibility.Collapsed && start.FileName.Text.Length == 0, "Dateianzeige bleibt nach Wechsel");

        // Probehören einer gelöschten Datei: Hinweis
        var gone = Path.Combine(Path.GetDirectoryName(good)!, "geloescht.wav");
        File.Copy(good, gone, true);
        nextPick = gone;
        var err = panel.Rows[SoundEvent.Error];
        err.Sound.SelectedIndex = 4;
        File.Delete(gone);
        err.Play.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Expect(panel.StatusText.Contains("nicht gefunden", StringComparison.Ordinal), "kein Hinweis bei fehlender Datei");

        // Lautstärkeregler
        panel.VolumeSlider.Value = 55;
        Expect(Math.Abs(services.Settings.Current.General.Sounds.Volume - 0.55) < 1e-9, "Lautstärke nicht gespeichert");
        panel.VolumeSlider.Value = 0;
        Expect(services.Settings.Current.General.Sounds.Volume == 0, "Lautstärke 0 nicht gespeichert");
        host.Content = null;
        return "alle Bedienschritte wirken auf die Einstellungen; Probehören spielt die gewählte Datei (440 Hz)";
    });

    private static void CheckPersistenceAndNormalization(AppServices services, string work) => Check("Speicherung aller Ton-Einstellungen und robuste Konfiguration", () =>
    {
        // Alle Felder über die Oberfläche setzen, dann aus der Datei neu laden (wie nach einem Neustart)
        var panel = new SoundSettingsPanel(services);
        var choices = Enum.GetValues<SoundChoice>();
        var i = 0;
        var expected = new Dictionary<SoundEvent, (bool, SoundChoice)>();
        foreach (var ev in Enum.GetValues<SoundEvent>())
        {
            var row = panel.Rows[ev];
            var choice = BuiltIn[i++ % BuiltIn.Length];
            row.Sound.SelectedIndex = Array.IndexOf(choices, choice);
            var enable = ev is SoundEvent.Cancel or SoundEvent.Pause;
            row.Enabled.IsChecked = enable;
            expected[ev] = (enable, choice);
        }

        panel.VolumeSlider.Value = 35;
        var reloaded = new SettingsStore(services.Paths.SettingsFile).Load().General.Sounds;
        foreach (var (ev, (en, ch)) in expected)
        {
            var es = reloaded.For(ev);
            Expect(es.Enabled == en && es.Sound == ch, $"{ev}: gespeichert {es.Enabled}/{es.Sound}, erwartet {en}/{ch}");
        }

        Expect(Math.Abs(reloaded.Volume - 0.35) < 1e-9, $"Lautstärke gespeichert {reloaded.Volume}");
        var fresh = new SoundSettingsPanel(services);
        foreach (var (ev, (en, ch)) in expected)
            Expect(fresh.Rows[ev].Enabled.IsChecked == en && fresh.Rows[ev].Sound.SelectedIndex == Array.IndexOf(choices, ch), $"{ev}: Oberfläche zeigt nach Neuladen falschen Wert");
        Expect(Math.Abs(fresh.VolumeSlider.Value - 35) < 1e-9, "Regler zeigt nach Neuladen falschen Wert");

        // Fehlerhafte oder ältere Konfigurationen
        var baseJson = JsonNode.Parse(SettingsStore.Serialize(new AppSettings()))!.AsObject();
        SoundSettings LoadVariant(string name, Action<JsonObject> change)
        {
            var copy = JsonNode.Parse(baseJson.ToJsonString())!.AsObject();
            change(copy);
            var path = Path.Combine(work, name + ".json");
            File.WriteAllText(path, copy.ToJsonString());
            return new SettingsStore(path).Load().General.Sounds;
        }

        JsonObject Sounds(JsonObject root) => Get(Get(root, "General"), "Sounds");
        var v1 = LoadVariant("lautstaerke-700", r => Sounds(r)[Key(Sounds(r), "Volume")] = 7.0);
        Expect(v1.Volume == 1.0, $"Lautstärke 7 → {v1.Volume}");
        var v2 = LoadVariant("lautstaerke-negativ", r => Sounds(r)[Key(Sounds(r), "Volume")] = -1.0);
        Expect(v2.Volume == 0.0, $"Lautstärke -1 → {v2.Volume}");
        var v3 = LoadVariant("eigene-ohne-datei", r => Get(Sounds(r), "Start")[Key(Get(Sounds(r), "Start"), "Sound")] = "Custom");
        Expect(v3.Start.Sound == SoundChoice.Soft, "eigene Datei ohne Pfad nicht auf Standard gesetzt");
        var v4 = LoadVariant("unbekannter-klang", r => Get(Sounds(r), "Stop")[Key(Get(Sounds(r), "Stop"), "Sound")] = "Trompete");
        Expect(Enum.IsDefined(v4.Stop.Sound), "unbekannter Klang nicht abgefangen");
        var v5 = LoadVariant("alte-version-ohne-toene", r => Get(r, "General").Remove(Key(Get(r, "General"), "Sounds")));
        Expect(v5.Volume == 0.3 && v5.Start.Enabled && !v5.Cancel.Enabled, "Einstellungsdatei ohne Töne-Abschnitt ergibt falsche Werte");
        var v6 = LoadVariant("ereignis-null", r => Sounds(r)[Key(Sounds(r), "Pause")] = null);
        Expect(v6.Pause is { Enabled: true }, "fehlendes Ereignis nicht ergänzt");
        var mainOff = LoadVariant("toene-aus", r => Get(r, "General")[Key(Get(r, "General"), "PlayFeedbackSounds")] = false);
        _ = mainOff;
        var offStore = new SettingsStore(Path.Combine(work, "toene-aus.json")).Load();
        Expect(!offStore.General.PlayFeedbackSounds, "ausgeschaltete Töne aus älterer Datei wieder eingeschaltet");
        return "alle 5 Ereignisse + Lautstärke nach Neuladen identisch; 7 fehlerhafte/ältere Dateien korrekt behandelt";
    });

    private static JsonObject Get(JsonObject o, string name) => o[Key(o, name)]!.AsObject();

    private static string Key(JsonObject o, string name) =>
        o.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) ?? name;

    // ---------- Mikrofon ----------

    private static async Task CheckMicrophonesAsync(AppServices services, Window host) => await CheckAsync("Mikrofon-Auswahl und Pegelanzeige (alle Eingabegeräte)", async () =>
    {
        var savedId = services.Settings.Current.Dictation.MicrophoneId;
        var picker = new MicrophonePicker(services);
        host.Content = picker;
        Pump();
        var devices = picker.Combo.ItemsSource.Cast<AudioDevice>().ToList();
        Expect(devices.Count >= 1 && devices[0].Id.Length == 0 && devices[0].Name == "Windows-Standardmikrofon", "Standard-Eintrag fehlt");
        Expect(devices.Count(d => d.Name.Contains("(aktueller Windows-Standard)", StringComparison.Ordinal)) <= 1, "mehrere Windows-Standardgeräte markiert");
        var report = new List<string>();
        foreach (var d in devices)
        {
            picker.Combo.SelectedItem = d;
            Expect(services.Settings.Current.Dictation.MicrophoneId == d.Id, $"{d.Name}: Auswahl nicht gespeichert");
            using var raw = RawCapture.Start(d.Id);
            picker.StartLevelTest();
            Expect(picker.IsTesting, $"{d.Name}: Test startet nicht ({picker.StatusText})");
            double maxMeter = 0;
            for (var t = 0; t < 30; t++)
            {
                await Task.Delay(50);
                maxMeter = Math.Max(maxMeter, picker.MeterValue);
            }

            var buffers = picker.BuffersReceived;
            var peak = picker.PeakLevel;
            var rawPeak = raw?.PeakRms ?? -1;
            // Unabhängige Rohmessung am selben Gerät: unsere Mono-Umwandlung darf kein vorhandenes Signal verlieren
            if (rawPeak > 0.0005) Expect(peak >= rawPeak * 0.3, $"{d.Name}: Pegel {peak:0.00000} deutlich unter Rohmessung {rawPeak:0.00000}");
            Expect(buffers > 10, $"{d.Name}: keine Audiodaten ({buffers} Puffer)");
            Expect(Math.Abs(maxMeter - MicrophonePicker.MeterTarget(peak)) < 0.35 || maxMeter <= MicrophonePicker.MeterTarget(peak) + 1e-9, $"{d.Name}: Balken {maxMeter:0.00} passt nicht zum Pegel");
            picker.StopLevelTest();
            Expect(!picker.IsTesting && picker.MeterValue == 0, $"{d.Name}: Test endet nicht sauber");
            report.Add($"{d.Name}: {buffers} Puffer, RMS-Spitze {peak:0.00000} (Rohmessung {rawPeak:0.00000}), Balken max {maxMeter:0.00} – {picker.StatusText}");
        }

        // Echtes Signal über ein virtuelles Kabel (Wiedergabe → Aufnahme), falls vorhanden
        report.Add(await LoopThroughVirtualCableAsync(picker, devices));

        // Pegel → Balken
        Expect(MicrophonePicker.MeterTarget(0) == 0 && MicrophonePicker.MeterTarget(1) == 1 && MicrophonePicker.MeterTarget(-1) == 0, "Balken-Grenzwerte");
        double prev = -1;
        for (var r = 0f; r <= 0.2f; r += 0.001f)
        {
            var m = MicrophonePicker.MeterTarget(r);
            Expect(m >= prev, "Balken nicht monoton");
            prev = m;
        }

        // Nicht angeschlossenes Gerät: Hinweis, Einstellung bleibt erhalten
        services.Settings.Update(s => s.Dictation.MicrophoneId = "{nicht-vorhanden}");
        var p2 = new MicrophonePicker(services);
        Expect(p2.StatusText.Contains("nicht angeschlossen", StringComparison.Ordinal), "kein Hinweis bei fehlendem Gerät");
        Expect(p2.Combo.SelectedIndex == 0, "fehlendes Gerät: Standard nicht angezeigt");
        Expect(services.Settings.Current.Dictation.MicrophoneId == "{nicht-vorhanden}", "Einstellung für fehlendes Gerät überschrieben");
        services.Settings.Update(s => s.Dictation.MicrophoneId = savedId);
        host.Content = null;
        return $"{devices.Count} Einträge; " + string.Join(" | ", report);
    });

    /// <summary>
    /// Spielt einen 440-Hz-Ton (Amplitude 0,5) in den Wiedergabe-Eingang eines virtuellen Kabels und prüft die Pegelanzeige
    /// am zugehörigen Aufnahme-Ausgang. Nur virtuelle Geräte, nichts Hörbares, nichts gespeichert.
    /// </summary>
    private static async Task<string> LoopThroughVirtualCableAsync(MicrophonePicker picker, List<AudioDevice> devices)
    {
        string[] families = ["VB-Audio Virtual Cable", "VB-Audio Voicemeeter VAIO"];
        using var en = new MMDeviceEnumerator();
        foreach (var family in families)
        {
            var capture = devices.FirstOrDefault(d => d.Name.Contains(family, StringComparison.OrdinalIgnoreCase));
            var render = en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).FirstOrDefault(r => r.FriendlyName.Contains(family, StringComparison.OrdinalIgnoreCase));
            if (capture is null || render is null) continue;

            var rate = 48000;
            var tone = new float[rate * 3];
            for (var i = 0; i < tone.Length; i++) tone[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 440 * i / rate));
            var bytes = new byte[tone.Length * 4];
            Buffer.BlockCopy(tone, 0, bytes, 0, bytes.Length);
            using var output = new WasapiOut(render, AudioClientShareMode.Shared, true, 60);
            output.Init(new RawSourceWaveStream(bytes, 0, bytes.Length, WaveFormat.CreateIeeeFloatWaveFormat(rate, 1)));
            picker.Combo.SelectedItem = capture;
            output.Play();
            await Task.Delay(200);
            picker.StartLevelTest();
            double maxMeter = 0;
            for (var t = 0; t < 30; t++)
            {
                await Task.Delay(50);
                maxMeter = Math.Max(maxMeter, picker.MeterValue);
            }

            var peak = picker.PeakLevel;
            picker.StopLevelTest();
            output.Stop();
            var status = picker.StatusText;
            Expect(peak > 0.05, $"Signal über {family} nicht angekommen (RMS {peak:0.0000}) – Kabel-Lautstärke?");
            Expect(maxMeter > 0.5, $"Balken zeigt Signal nicht an ({maxMeter:0.00})");
            Expect(status.Contains("funktioniert", StringComparison.Ordinal), "Status meldet kein Signal: " + status);
            return $"Signaltest über {render.FriendlyName} → {capture.Name}: RMS {peak:0.000} (Sinus 0,5 ⇒ 0,354 erwartet, abzüglich Kabel-Lautstärke), Balken max {maxMeter:0.00}, Status „{status}“";
        }

        Info("Signaltest Mikrofon", "kein virtuelles Kabel gefunden – Pegelanzeige nur mit Stille geprüft");
        return "kein virtuelles Kabel für Signaltest";
    }

    // ---------- Ungefragte Hinweise ----------

    private static void CheckUnrequestedNotifications() => Check("Ungefragte Hinweise standardmäßig aus", () =>
    {
        var g = new GeneralSettings();
        var o = new OverlaySettings();
        Expect(!g.ShowTrayHintOnClose, "Hinweis beim Schließen an");
        Expect(!g.ShowErrorNotifications, "Windows-Benachrichtigung bei Fehlern an");
        Expect(!o.ShowErrorsWhenDisabled, "Overlay-Fehler bei ausgeschaltetem Overlay an");
        Expect(!o.ShowWhenIdle, "Overlay im Ruhezustand an");
        Expect(!g.Sounds.Cancel.Enabled, "Abbruch-Ton an");
        foreach (var k in Enum.GetValues<DictationOutcomeKind>()) Expect(!TrayIcon.ShouldNotifyError(g, k), $"Benachrichtigung bei {k}");
        Expect(TrayIcon.ShouldNotifyError(new GeneralSettings { ShowErrorNotifications = true }, DictationOutcomeKind.Failed), "eingeschaltete Benachrichtigung wirkt nicht");
        Expect(!TrayIcon.ShouldNotifyError(new GeneralSettings { ShowErrorNotifications = true }, DictationOutcomeKind.Inserted), "Benachrichtigung bei Erfolg");
        Expect(!OverlayWindow.ShouldShowError(new OverlaySettings { Enabled = false }), "Overlay-Fehler trotz ausgeschaltetem Overlay");
        Expect(OverlayWindow.ShouldShowError(new OverlaySettings { Enabled = true }), "Overlay-Fehler bei eingeschaltetem Overlay fehlt");
        Expect(OverlayWindow.ShouldShowError(new OverlaySettings { Enabled = false, ShowErrorsWhenDisabled = true }), "Einstellung „Fehler trotzdem zeigen“ wirkt nicht");
        return "Schließen-Hinweis, Fehler-Benachrichtigung, Overlay-Fehler bei aus, Overlay im Ruhezustand, Abbruch-Ton: alle aus; Schalter wirken";
    });

    // ---------- Hilfen ----------

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static float[] ReadAll(ISampleProvider p)
    {
        var all = new List<float>();
        var buf = new float[4096];
        int n;
        while ((n = p.Read(buf, 0, buf.Length)) > 0 && all.Count < 48000 * 2 * 20) all.AddRange(buf.AsSpan(0, n).ToArray());
        return [.. all];
    }

    private static string Fingerprint(float[] s)
    {
        var sb = new StringBuilder();
        sb.Append(s.Length).Append(':');
        for (var i = 0; i < s.Length; i += 97) sb.Append(Math.Round(s[i], 3).ToString(CultureInfo.InvariantCulture)).Append(',');
        return sb.ToString();
    }

    /// <summary>Grundfrequenz über Nulldurchgänge (linker Kanal, Stereo-Daten).</summary>
    private static double DominantFrequency(float[] stereo, int rate)
    {
        var crossings = 0;
        var frames = stereo.Length / 2;
        for (var i = 2; i < stereo.Length; i += 2)
            if (stereo[i - 2] < 0 && stereo[i] >= 0) crossings++;
        return frames == 0 ? 0 : crossings * rate / (double)frames;
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new SelfTestFailure(message);
    }

    private static void Check(string name, Func<string> body)
    {
        try
        {
            Lines.Add($"OK   {name}: {body()}");
        }
        catch (Exception ex)
        {
            Fail(name, ex is SelfTestFailure ? ex.Message : ex.ToString());
        }
    }

    private static async Task CheckAsync(string name, Func<Task<string>> body)
    {
        try
        {
            Lines.Add($"OK   {name}: {await body()}");
        }
        catch (Exception ex)
        {
            Fail(name, ex is SelfTestFailure ? ex.Message : ex.ToString());
        }
    }

    private static void Fail(string name, string detail)
    {
        _failures++;
        Lines.Add($"FAIL {name}: {detail}");
    }

    private static void Info(string name, string detail) => Lines.Add($"INFO {name}: {detail}");

    private sealed class SelfTestFailure(string message) : Exception(message);

    /// <summary>Unabhängige Rohaufnahme eines Eingabegeräts (nur RMS-Pegel je Puffer, nichts gespeichert).</summary>
    private sealed class RawCapture : IDisposable
    {
        private readonly MMDevice _device;
        private readonly WasapiCapture _capture;
        private float _peak;

        private RawCapture(MMDevice device)
        {
            _device = device;
            _capture = new WasapiCapture(device, true, 40);
            var format = _capture.WaveFormat;
            var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat || (format is WaveFormatExtensible x && x.SubFormat == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);
            _capture.DataAvailable += (_, e) =>
            {
                double sum = 0;
                var n = 0;
                if (isFloat && format.BitsPerSample == 32)
                    for (var i = 0; i + 4 <= e.BytesRecorded; i += 4, n++) { var v = BitConverter.ToSingle(e.Buffer, i); sum += v * v; }
                else if (format.BitsPerSample == 16)
                    for (var i = 0; i + 2 <= e.BytesRecorded; i += 2, n++) { var v = BitConverter.ToInt16(e.Buffer, i) / 32768.0; sum += v * v; }
                if (n == 0) return;
                var rms = (float)Math.Sqrt(sum / n);
                lock (this) _peak = Math.Max(_peak, rms);
            };
        }

        public float PeakRms
        {
            get { lock (this) return _peak; }
        }

        public static RawCapture? Start(string id)
        {
            try
            {
                using var en = new MMDeviceEnumerator();
                var dev = id.Length == 0 ? en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications) : en.GetDevice(id);
                var r = new RawCapture(dev);
                r._capture.StartRecording();
                return r;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException)
            {
                return null;
            }
        }

        public void Dispose()
        {
            try { _capture.StopRecording(); } catch (InvalidOperationException) { }
            _capture.Dispose();
            _device.Dispose();
        }
    }

    /// <summary>Misst den Spitzenpegel dessen, was Windows auf dem Standard-Ausgabegerät ausgibt (nur Pegel, nichts gespeichert).</summary>
    private sealed class LoopbackMeter : IDisposable
    {
        private readonly WasapiLoopbackCapture _capture;
        private float _peak;

        private LoopbackMeter(WasapiLoopbackCapture capture)
        {
            _capture = capture;
            var format = capture.WaveFormat;
            capture.DataAvailable += (_, e) =>
            {
                float p = 0;
                if (format.Encoding == WaveFormatEncoding.IeeeFloat || (format is WaveFormatExtensible x && x.SubFormat == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT))
                {
                    for (var i = 0; i + 4 <= e.BytesRecorded; i += 4) p = Math.Max(p, Math.Abs(BitConverter.ToSingle(e.Buffer, i)));
                }
                else if (format.BitsPerSample == 16)
                {
                    for (var i = 0; i + 2 <= e.BytesRecorded; i += 2) p = Math.Max(p, Math.Abs(BitConverter.ToInt16(e.Buffer, i) / 32768f));
                }

                lock (this) _peak = Math.Max(_peak, p);
            };
        }

        public float Peak
        {
            get { lock (this) return _peak; }
        }

        public static LoopbackMeter? TryStart(out string? error)
        {
            try
            {
                var m = new LoopbackMeter(new WasapiLoopbackCapture());
                m._capture.StartRecording();
                error = null;
                return m;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException)
            {
                error = ex.Message;
                return null;
            }
        }

        public void Reset()
        {
            lock (this) _peak = 0;
        }

        public void Dispose()
        {
            try { _capture.StopRecording(); } catch (InvalidOperationException) { }
            _capture.Dispose();
        }
    }
}
