using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WhisperFlow.App.Views;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App;

/// <summary>
/// Startet die App ohne sichtbares Fenster und prüft die Grundfunktionen:
/// Einstellungen, Datenbank (inkl. FTS5 der ausgelieferten SQLite), Themes und das Rendern der Oberfläche.
/// Ergebnis: <c>smoke-result.txt</c> und PNG-Bilder im Datenordner. Exit-Code 0 = alles in Ordnung.
/// </summary>
internal static class SmokeTest
{
    public const int Width = 1200;
    public const int Height = 780;

    public static int Run(AppServices services)
    {
        var report = new StringBuilder();
        var failures = 0;

        void Check(string name, Func<string> action)
        {
            try
            {
                var detail = action();
                report.AppendLine(CultureInfo.InvariantCulture, $"OK   {name}: {detail}");
            }
            catch (Exception ex)
            {
                failures++;
                report.AppendLine(CultureInfo.InvariantCulture, $"FAIL {name}: {ex.GetType().Name}: {ex.Message}");
                services.Log.Log(Core.Logging.LogLevel.Error, "Smoke", $"Prüfung fehlgeschlagen: {name}", ex);
            }
        }

        Check("Einstellungsdatei", () =>
        {
            if (!File.Exists(services.Paths.SettingsFile)) throw new InvalidOperationException("Datei fehlt.");
            var reloaded = new SettingsStore(services.Paths.SettingsFile).Load();
            if (reloaded.SchemaVersion != AppSettings.CurrentSchemaVersion) throw new InvalidOperationException("Falsches Schema.");
            return $"Schema {reloaded.SchemaVersion}, Theme {reloaded.General.Theme}, Sprache {reloaded.Dictation.Language}";
        });

        Check("Datenbank-Schema", () =>
        {
            var info = DatabaseInfo.Collect(services.Database);
            if (info.SchemaVersion != Migrations.LatestVersion) throw new InvalidOperationException($"Version {info.SchemaVersion}");
            if (!info.IntegrityOk) throw new InvalidOperationException("integrity_check meldet Fehler.");
            return $"Version {info.SchemaVersion}, Integrität ok";
        });

        Check("Volltextsuche (FTS5)", () =>
        {
            using var connection = services.Database.OpenConnection();
            using var tx = connection.BeginTransaction();
            using (var insert = connection.CreateCommand())
            {
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO recordings (created_utc, updated_utc, raw_text, final_text)
                    VALUES ('2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z', 'smoke prüfung', 'Smoke Prüfung');
                    """;
                insert.ExecuteNonQuery();
            }

            using var search = connection.CreateCommand();
            search.Transaction = tx;
            search.CommandText = "SELECT COUNT(*) FROM recordings_fts WHERE recordings_fts MATCH 'prufung';";
            var hits = Convert.ToInt64(search.ExecuteScalar(), CultureInfo.InvariantCulture);
            tx.Rollback(); // Datenbank bleibt unverändert
            if (hits != 1) throw new InvalidOperationException($"{hits} Treffer statt 1.");
            return "Treffer gefunden (diakritikunabhängig), Änderung zurückgerollt";
        });

        Check("Hardware-Erkennung", () =>
        {
            var hw = new Core.Hardware.HardwareDetector().Detect();
            if (hw.LogicalProcessors <= 0 || hw.TotalRamBytes <= 0) throw new InvalidOperationException("Keine CPU/RAM-Werte.");
            return $"{hw.PrimaryGpu?.Name ?? "keine GPU"}, {SystemStatus.FormatBytes(hw.PrimaryGpu?.DedicatedVideoMemoryBytes ?? 0)} VRAM, {SystemStatus.FormatBytes(hw.TotalRamBytes)} RAM, {hw.PhysicalCores} Kerne";
        });

        Check("Backend-Prüfung im Kindprozess (WhisperFlow.exe --probe-backend=…)", () =>
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Programmpfad unbekannt.");
            var b = Core.Transcription.BackendProbe.ProbeAll(exe, App.ProbeArgument, TimeSpan.FromSeconds(30));
            if (!b.CpuUsable) throw new InvalidOperationException($"CPU-Backend nicht nutzbar: {b.CpuDetail}");
            return $"Vulkan {(b.VulkanUsable ? "ja" : "nein")} ({b.VulkanDetail}); CPU ja; CUDA: {b.CudaDetail}";
        });

        Check("Overlay: 5 Designs × Dark/Light × 2 Skins × 2 Visualisierungen × 5 Zustände", () =>
        {
            var dir = Path.Combine(services.Paths.Root, "overlay");
            Directory.CreateDirectory(dir);
            var count = 0;
            var widths = new HashSet<double>();
            foreach (var design in Enum.GetValues<Core.Settings.OverlayDesign>())
            foreach (var theme in new[] { Core.Settings.OverlayThemeMode.Dark, Core.Settings.OverlayThemeMode.Light })
            foreach (var skin in Enum.GetValues<Core.Settings.OverlaySkin>())
            foreach (var viz in Enum.GetValues<Core.Settings.OverlayVisualization>())
            foreach (var state in Enum.GetValues<Core.Overlay.OverlayState>())
            {
                var visual = new Overlay.OverlayVisual();
                visual.Configure(new Core.Settings.OverlaySettings { Design = design, ThemeMode = theme, Skin = skin, Visualization = viz }, true);
                visual.SetState(state, state == Core.Overlay.OverlayState.Error ? "Mikrofon nicht verfügbar" : null);
                for (var i = 0; i < 20; i++) visual.Levels.Push(0.02f + 0.01f * (i % 5));
                visual.SetElapsed(TimeSpan.FromSeconds(83));
                visual.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                visual.Arrange(new Rect(visual.DesiredSize));
                widths.Add(visual.DesiredSize.Width);
                var bmp = new RenderTargetBitmap((int)visual.DesiredSize.Width, (int)visual.DesiredSize.Height, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(visual);
                var px = new int[bmp.PixelWidth * bmp.PixelHeight];
                bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
                if (px.Distinct().Count() < 4) throw new InvalidOperationException($"Overlay leer: {design}/{theme}/{skin}/{viz}/{state}");
                if (state == Core.Overlay.OverlayState.Recording && viz == Core.Settings.OverlayVisualization.Waveform)
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var fs = File.Create(Path.Combine(dir, $"{design}-{theme}-{skin}.png"));
                    enc.Save(fs);
                }

                count++;
            }

            var sizes = Enum.GetValues<Core.Settings.OverlaySize>().Select(sz => Core.Overlay.OverlayLayout.SizeFor(Core.Settings.OverlayDesign.Capsule, sz).Width).ToArray();
            if (sizes.Distinct().Count() != 3) throw new InvalidOperationException("Größen nicht unterschiedlich");
            return $"{count} Varianten gerendert, {widths.Count} Breiten, Größen Kapsel {string.Join("/", sizes)} px, Bilder in {dir}";
        });

        Check("Beispieldaten für die Seiten (Aufnahme, Notiz, Wörterbuch, Baustein)", () =>
        {
            var rec = new Core.Data.RecordingRepository(services.Database);
            rec.Insert(new Core.Data.NewRecording(DateTimeOffset.UtcNow, "hallo welt das ist ein test", "Hallo Welt, das ist ein Test.", "Hallo Welt, das ist ein Test.",
                "de", "large-v3-turbo", "Vulkan", "correction", 3200, 210, true, null, null));
            new Core.Data.NoteRepository(services.Database).Add("Einkauf", "Milch, Brot");
            new Core.Data.DictionaryRepository(services.Database).Add(new Core.Data.DictionaryEntry(0, 0, Core.Data.DictionaryKind.Term, "WhisperFlow", null, null, false, true, true));
            var snippets = new Core.Data.SnippetRepository(services.Database);
            snippets.Add(snippets.AddCategory("E-Mail"), "Gruß", "Viele Grüße", "gruß formell");
            var st = new Core.Data.StatisticsRepository(services.Database).Load();
            return $"{st.Recordings} Aufnahme(n), {st.Words} Wörter, {st.Notes} Notiz(en)";
        });

        Check("Diktierfunktion aufbauen (ohne Mikrofon und Hotkeys)", () =>
        {
            services.Runtime = new Runtime.DictationRuntime(services);
            var mics = Core.Audio.AudioDevices.ListMicrophones();
            return $"Modellordner {services.Paths.ModelsDirectory}, {mics.Count} Mikrofon(e) gefunden";
        });

        var outputDir = Path.Combine(services.Paths.Root, "smoke");
        Directory.CreateDirectory(outputDir);
        var requested = services.Settings.Current.General.Theme;
        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        {
            Check($"Oberfläche rendern ({theme})", () =>
            {
                services.Themes.Apply(theme);
                var file = Path.Combine(outputDir, $"shell-{theme.ToString().ToLowerInvariant()}.png");
                var shell = new ShellView(services);
                var stats = RenderToPng(shell, file);
                // Alle Seiten einzeln aufbauen und rendern (echte Daten aus der Prüf-Datenbank)
                var pages = new List<string>();
                foreach (var key in shell.PageKeys)
                {
                    var pageFile = Path.Combine(outputDir, $"page-{key}-{theme.ToString().ToLowerInvariant()}.png");
                    shell.Navigate(key);
                    RenderToPng(shell, pageFile);
                    pages.Add(key);
                }

                return $"{Path.GetFileName(file)}, {stats}; Seiten gerendert: {string.Join(", ", pages)}";
            });
        }

        Check("Mikrofon-Auswahl (Namen statt Datensatz, Standard zuerst)", () =>
        {
            var picker = new MicrophonePicker(services);
            var names = picker.DisplayNames;
            if (names.Count == 0 || names[0] != "Windows-Standardmikrofon") throw new InvalidOperationException("Standardmikrofon fehlt an erster Stelle");
            if (names.Any(n => n.Contains("AudioDevice", StringComparison.Ordinal) || n.Contains("{", StringComparison.Ordinal))) throw new InvalidOperationException("Datensatz statt Name: " + names[0]);
            return $"{names.Count} Einträge: {string.Join(" | ", names)}";
        });

        Check("Töne: Einstellungen leise, Abbruch aus, alle Klänge erzeugbar", () =>
        {
            var d = new SoundSettings();
            if (d.Volume > 0.35 || d.Cancel.Enabled || !d.Start.Enabled) throw new InvalidOperationException("Standardwerte falsch");
            var g = new GeneralSettings();
            if (g.ShowTrayHintOnClose || g.ShowErrorNotifications || new OverlaySettings().ShowErrorsWhenDisabled) throw new InvalidOperationException("ungefragte Hinweise nicht aus");
            var n = 0;
            foreach (var c in new[] { SoundChoice.Soft, SoundChoice.DoubleTone, SoundChoice.Chime, SoundChoice.Click })
                foreach (var e in Enum.GetValues<SoundEvent>())
                {
                    var smp = WhisperFlow.App.Runtime.FeedbackSounds.Synthesize(c, e, false, out _);
                    if (smp.Length == 0 || smp.Max(Math.Abs) > 0.25f) throw new InvalidOperationException($"{c}/{e} zu laut oder leer");
                    n++;
                }
            var panel = new SoundSettingsPanel(services);
            return $"{n} Klänge, Spitzenpegel ≤ 0,25, Bedienfeld mit {panel.EventRows} Ereignissen";
        });

        Check("Markendateien (SVG, PNG, ICO) erzeugen", () =>
        {
            var files = Branding.ExportAll(Path.Combine(outputDir, "branding"));
            var ico = File.ReadAllBytes(files.First(f => f.EndsWith(".ico", StringComparison.Ordinal)));
            if (ico.Length < 1000 || ico[2] != 1) throw new InvalidOperationException("ICO ungültig");
            return $"{files.Count} Dateien, ICO mit {BitConverter.ToUInt16(ico, 4)} Größen";
        });

        services.Themes.Apply(requested);
        services.Runtime?.Dispose();
        services.Runtime = null;

        report.Insert(0, $"WhisperFlow {AppInfo.Version} Smoke-Test {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}{Environment.NewLine}");
        report.AppendLine(failures == 0 ? "ERGEBNIS: BESTANDEN" : $"ERGEBNIS: {failures} FEHLER");
        File.WriteAllText(Path.Combine(services.Paths.Root, "smoke-result.txt"), report.ToString(), new UTF8Encoding(false));
        services.Log.Log(Core.Logging.LogLevel.Info, "Smoke", failures == 0 ? "Smoke-Test bestanden." : $"Smoke-Test: {failures} Fehler.");
        return failures == 0 ? 0 : 3;
    }

    /// <summary>Rendert ein Element offscreen und prüft, dass das Bild nicht leer/einfarbig ist.</summary>
    internal static string RenderToPng(FrameworkElement element, string file)
    {
        element.Measure(new Size(Width, Height));
        element.Arrange(new Rect(0, 0, Width, Height));
        element.UpdateLayout();

        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        bitmap.Freeze();

        var pixels = new byte[Width * Height * 4];
        bitmap.CopyPixels(pixels, Width * 4, 0);
        var distinct = new HashSet<int>();
        for (var i = 0; i < pixels.Length; i += 4 * 97)
        {
            distinct.Add(BitConverter.ToInt32(pixels, i));
        }

        if (distinct.Count < 8)
        {
            throw new InvalidOperationException($"Bild wirkt leer ({distinct.Count} Farben).");
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
        return $"{Width}×{Height}, {distinct.Count} Farbwerte in Stichprobe";
    }
}
