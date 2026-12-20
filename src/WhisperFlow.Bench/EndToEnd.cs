using System.Diagnostics;
using System.Globalization;
using System.Text;
using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Diagnostics;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Hardware;
using WhisperFlow.Core.Models;
using WhisperFlow.Core.Output;
using WhisperFlow.Core.Settings;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Bench;

/// <summary>
/// Durchlauf der ganzen Diktierkette ohne Mikrofon und ohne Einfügen in fremde Fenster:
/// synthetische Sprache (48 kHz, damit das Resampling mitläuft) → RecordingSession mit echter Pause →
/// ModelManager („Nie entladen“) → Whisper → Bereinigung → Verlauf (eigene Test-Datenbank). Dazu VRAM- und Zeitmessung.
/// </summary>
internal static class EndToEnd
{
    public static async Task<int> RunAsync(string[] args)
    {
        var modelPath = Path.GetFullPath(args[0]);
        var corpusDir = args[1];
        var workDir = Path.GetFullPath(args[2]);
        if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
        Directory.CreateDirectory(workDir);
        var report = new StringBuilder();
        void Log(string line)
        {
            Console.WriteLine(line);
            report.AppendLine(line);
        }

        var entry = ModelCatalog.FindBySha256(await ModelDownloader.ComputeSha256Async(modelPath)) ?? throw new InvalidDataException("Modell nicht im Katalog.");
        var store = new ModelStore(Path.Combine(workDir, "models"));
        Directory.CreateDirectory(store.Directory);
        // Hardlink statt Kopie (gleicher Datenträger), sonst Kopie.
        if (!CreateHardLink(store.PathFor(entry), modelPath, IntPtr.Zero)) File.Copy(modelPath, store.PathFor(entry));

        var vram = new VramMonitor();
        Log($"Modell {entry.Id}; VRAM vor dem Laden: {Fmt(vram.Read())}");

        var settings = new AppSettings();
        settings.Models.SelectedModelId = entry.Id;
        settings.Models.UnloadPolicy = ModelUnloadPolicy.Never;
        settings.History.SaveAudio = true;

        foreach (var gpu in new[] { true, false })
        {
            settings.Models.PreferredBackend = gpu ? PreferredBackend.Auto : PreferredBackend.Cpu;
            using var engine = new WhisperEngine();
            using var models = new ModelManager(engine, store, settings.Models, vram);
            var watch = Stopwatch.StartNew();
            await models.EnsureLoadedAsync();
            Log($"\n== {(gpu ? "GPU-Pfad" : "CPU-Pfad")}: geladen in {watch.ElapsedMilliseconds} ms, Backend {models.Status.Backend}{(models.Status.Message is { } m ? " (" + m + ")" : "")}");
            Log($"VRAM nach dem Laden: {Fmt(vram.Read())}");

            var db = new AppDatabase(Path.Combine(workDir, gpu ? "gpu.db" : "cpu.db"));
            db.Migrate();
            var output = new CapturingOutput();
            var source = new PushAudioSource();
            using var controller = new DictationController(() => source, models, output,
                new DictationStore(new RecordingRepository(db), Path.Combine(workDir, "audio")), () => settings);

            var items = Corpus.Load(corpusDir).Where(i => i.Language == "de" && i.Voice == "Katja" && i.Rate == 0).Take(gpu ? 6 : 2).ToList();
            var totalWer = 0.0;
            var casing = 0;
            foreach (var item in items)
            {
                var (samples, _) = WavFile.ReadMono(Path.Combine(corpusDir, item.File));
                var hi = Upsample3(samples); // 16 kHz → 48 kHz
                var tcs = new TaskCompletionSource<DictationOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnDone(object? s, DictationOutcome o) => tcs.TrySetResult(o);
                controller.Completed += OnDone;

                await controller.ToggleAsync();
                var half = hi.Length / 2;
                source.Push(hi.AsSpan(0, half));
                await controller.PauseResumeAsync();          // echte Pause
                source.Push(new float[48000]);                // Geräusch in der Pause: darf nicht in die Aufnahme
                await controller.PauseResumeAsync();          // fortsetzen
                source.Push(hi.AsSpan(half));
                watch.Restart();
                await controller.ToggleAsync();               // stoppen → verarbeiten
                var outcome = await tcs.Task.WaitAsync(TimeSpan.FromMinutes(2));
                controller.Completed -= OnDone;

                var rep = CasingAnalyzer.Compare(item.Text, outcome.FinalText ?? "");
                totalWer += rep.WordErrorRate;
                casing += rep.CasingErrors;
                var expected = samples.Length / 16000.0;
                Log(string.Create(CultureInfo.InvariantCulture,
                    $"{item.Id}: {outcome.Kind}, Audio {outcome.AudioDuration.TotalSeconds:0.00} s (erwartet {expected:0.00} s), bis Ergebnis {watch.ElapsedMilliseconds} ms (Whisper {outcome.Transcription?.TranscriptionMs} ms), WER {rep.WordErrorRate:P1}, Schreibfehler {rep.CasingErrors}"));
                Log($"   „{outcome.FinalText}“");
            }

            var saved = new RecordingRepository(db).Recent(100);
            Log(string.Create(CultureInfo.InvariantCulture, $"Mittlere WER {totalWer / items.Count:P1}, Schreibfehler gesamt {casing}, gespeicherte Diktate {saved.Count}, eingefügte Texte {output.Texts.Count}"));
            Log($"VRAM nach den Diktaten (Modell bleibt geladen): {Fmt(vram.Read())}");
            await models.UnloadAsync("Messung");
            await Task.Delay(500);
            Log($"VRAM nach dem Entladen: {Fmt(vram.Read())}");
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }

        File.WriteAllText(Path.Combine(workDir, "e2e-result.txt"), report.ToString(), new UTF8Encoding(true));
        return 0;
    }

    private static string Fmt(VramSnapshot v) =>
        $"WhisperFlow-Prozess {(v.OwnProcessBytes is { } o ? (o / 1048576) + " MiB" : "–")}, GPU gesamt belegt {(v.UsedBytesAllProcesses is { } u ? (u / 1048576) + " MiB" : "–")} von {(v.TotalBytes is { } t ? (t / 1048576) + " MiB" : "–")}";

    private static float[] Upsample3(float[] s)
    {
        var r = new float[s.Length * 3];
        for (var i = 0; i < s.Length; i++)
        {
            var next = i + 1 < s.Length ? s[i + 1] : s[i];
            r[3 * i] = s[i];
            r[3 * i + 1] = s[i] + (next - s[i]) / 3;
            r[3 * i + 2] = s[i] + 2 * (next - s[i]) / 3;
        }

        return r;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string newFile, string existingFile, IntPtr security);

    /// <summary>Audioquelle, die vom Test befüllt wird – in 10-ms-Blöcken zu 48 kHz wie WASAPI.</summary>
    private sealed class PushAudioSource : IAudioSource
    {
        private bool _running;
        public event Action<float[], int>? DataAvailable;
        public event Action<Exception?>? Stopped;
        public void Start() => _running = true;

        public Task StopAsync()
        {
            _running = false;
            Stopped?.Invoke(null);
            return Task.CompletedTask;
        }

        public void Push(ReadOnlySpan<float> samples)
        {
            for (var i = 0; i < samples.Length; i += 480)
            {
                if (!_running) return; // gestopptes Mikrofon liefert nichts
                DataAvailable?.Invoke(samples.Slice(i, Math.Min(480, samples.Length - i)).ToArray(), 48000);
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class CapturingOutput : ITextOutput
    {
        public List<string> Texts { get; } = [];

        public Task<InsertOutcome> InsertAsync(string text, OutputSettings settings, CancellationToken ct)
        {
            Texts.Add(text);
            return Task.FromResult(new InsertOutcome(InsertMethod.ClipboardPaste, true, true, false, null));
        }
    }
}
