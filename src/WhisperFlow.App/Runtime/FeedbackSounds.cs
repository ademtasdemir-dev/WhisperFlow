using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Runtime;

/// <summary>
/// Rückmeldetöne pro Ereignis (Start, Pause/Fortsetzen, Ende, Fehler, Abbruch): dezente, selbst erzeugte Töne
/// oder eine eigene WAV-Datei, mit Lautstärke. Keine mitgelieferten Audiodateien.
/// </summary>
public sealed class FeedbackSounds : IDisposable
{
    /// <summary>Höchstlänge einer eigenen WAV-Datei bei der Wiedergabe.</summary>
    internal static readonly TimeSpan MaxCustomLength = TimeSpan.FromSeconds(3);

    private readonly object _lock = new();
    private WasapiOut? _output;
    private IDisposable? _file;
    private DictationState _last = DictationState.Idle;

    /// <summary>Wird für jeden tatsächlich ausgelösten Ton gemeldet (nach den Ein/Aus-Prüfungen).</summary>
    internal event Action<SoundEvent>? Played;

    /// <summary>Ende einer Wiedergabe (Ausnahme bei Gerätefehler).</summary>
    internal event Action<Exception?>? PlaybackStopped;

    /// <summary>Ersetzt die Ausgabe auf das Gerät (Tests): erhält den fertigen Klang.</summary>
    internal Action<ISampleProvider>? OutputOverride { get; set; }

    /// <summary>Welcher Ton gehört zu einem Zustandswechsel? null = kein Ton.</summary>
    internal static SoundEvent? EventForStatus(DictationState previous, DictationState current) => (previous, current) switch
    {
        _ when previous == current => null,
        (DictationState.Idle, DictationState.Recording) => SoundEvent.Start,
        (DictationState.Paused, DictationState.Recording) => SoundEvent.Pause,
        (_, DictationState.Paused) => SoundEvent.Pause,
        (_, DictationState.Processing) => SoundEvent.Stop,
        _ => null
    };

    internal static SoundEvent? EventForOutcome(DictationOutcomeKind kind) => kind switch
    {
        DictationOutcomeKind.Failed or DictationOutcomeKind.NotInserted => SoundEvent.Error,
        DictationOutcomeKind.Cancelled => SoundEvent.Cancel,
        _ => null
    };

    public void OnStatus(DictationStatus status, GeneralSettings settings)
    {
        var previous = _last;
        _last = status.State;
        if (EventForStatus(previous, status.State) is { } ev) Play(ev, settings, resumed: previous == DictationState.Paused);
    }

    public void OnOutcome(DictationOutcome outcome, GeneralSettings settings)
    {
        if (EventForOutcome(outcome.Kind) is { } ev) Play(ev, settings);
    }

    private void Play(SoundEvent ev, GeneralSettings settings, bool resumed = false)
    {
        if (!settings.PlayFeedbackSounds) return;
        var es = settings.Sounds.For(ev);
        if (!es.Enabled) return;
        Played?.Invoke(ev);
        Preview(ev, es, settings.Sounds.Volume, resumed);
    }

    /// <summary>
    /// Spielt einen Ton unabhängig vom Ein/Aus-Schalter (Probehören). Liefert einen Hinweis oder null.
    /// Fehlt die eigene WAV-Datei oder ist sie unlesbar, erklingt der Standardton „Sanft“.
    /// </summary>
    public string? Preview(SoundEvent ev, SoundEventSettings es, double volume, bool resumed = false)
    {
        var source = BuildSource(ev, es, volume, resumed, out var file, out var note);
        try
        {
            if (OutputOverride is { } sink)
            {
                sink(source);
                file?.Dispose();
                return note;
            }

            lock (_lock)
            {
                ReleaseOutput();
                _file = file;
                var output = new WasapiOut(AudioClientShareMode.Shared, 60);
                output.PlaybackStopped += (_, e) => PlaybackStopped?.Invoke(e.Exception);
                output.Init(source);
                _output = output;
                output.Play();
            }

            return note;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // Kein Ausgabegerät: Töne sind nur Komfort.
            return $"Ton nicht abspielbar: {ex.Message}";
        }
    }

    /// <summary>Baut den fertigen Klang (Stereo, mit Lautstärke). Hinweis in <paramref name="note"/>, falls die WAV-Datei ersetzt wurde.</summary>
    internal static ISampleProvider BuildSource(SoundEvent ev, SoundEventSettings es, double volume, bool resumed, out IDisposable? file, out string? note)
    {
        file = null;
        note = null;
        ISampleProvider? source = null;
        if (es.Sound == SoundChoice.Custom)
        {
            if (!File.Exists(es.CustomFile))
            {
                note = "Die WAV-Datei wurde nicht gefunden – es erklingt der Standardton.";
            }
            else
            {
                WaveFileReader? reader = null;
                try
                {
                    reader = new WaveFileReader(es.CustomFile);
                    var samples = reader.ToSampleProvider();
                    if (samples.WaveFormat.Channels > 2) throw new FormatException("Nur Mono- oder Stereo-WAV-Dateien werden unterstützt.");
                    source = new OffsetSampleProvider(samples) { Take = MaxCustomLength };
                    file = reader;
                }
                catch (Exception ex) when (ex is FormatException or InvalidDataException or IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
                {
                    reader?.Dispose();
                    note = $"Die WAV-Datei ist nicht abspielbar ({ex.Message}) – es erklingt der Standardton.";
                }
            }
        }

        if (source is null)
        {
            var choice = es.Sound == SoundChoice.Custom ? SoundChoice.Soft : es.Sound;
            var data = Synthesize(choice, ev, resumed, out var rate);
            var bytes = new byte[data.Length * 4];
            Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
            source = new RawSourceWaveStream(bytes, 0, bytes.Length, WaveFormat.CreateIeeeFloatWaveFormat(rate, 1)).ToSampleProvider();
        }

        if (source.WaveFormat.Channels == 1) source = new MonoToStereoSampleProvider(source);
        return new VolumeSampleProvider(source) { Volume = (float)Math.Clamp(volume, 0, 1) };
    }

    /// <summary>Erzeugt kurze, weiche Töne. Pegel bewusst niedrig; die Lautstärke regelt der Nutzer zusätzlich.</summary>
    internal static float[] Synthesize(SoundChoice choice, SoundEvent ev, bool resumed, out int rate)
    {
        rate = 44100;
        // Tonhöhen je Ereignis: Start steigend, Ende fallend, Pause/Fortsetzen gespiegelt, Fehler tief
        (double a, double b) = ev switch
        {
            SoundEvent.Start => (587, 784),
            SoundEvent.Stop => (784, 587),
            SoundEvent.Pause => resumed ? (523, 659) : (659, 523),
            SoundEvent.Error => (392, 294),
            _ => (523, 440)
        };
        var parts = choice switch
        {
            SoundChoice.Soft => new[] { (a, 90, 0.5), (b, 120, 0.5) },
            SoundChoice.DoubleTone => [(a, 60, 0.5), (0, 40, 0), (b, 60, 0.5)],
            SoundChoice.Chime => [(b * 2, 260, 0.35)],
            SoundChoice.Click => [(a * 2, 12, 0.6)],
            _ => [(a, 90, 0.5)]
        };
        var samples = new List<float>();
        foreach (var (hz, ms, amp) in parts)
        {
            var n = rate * ms / 1000;
            var attack = Math.Max(1, Math.Min(n / 4, rate / 250));
            for (var i = 0; i < n; i++)
            {
                double env = choice == SoundChoice.Chime
                    ? Math.Min(1.0, i / (double)attack) * Math.Exp(-5.0 * i / n) * Math.Min(1.0, (n - 1 - i) / (double)attack)
                    : Math.Min(1.0, Math.Min(i, n - 1 - i) / (double)attack);
                // weicher Klang: Grundton plus leiser Oberton
                var t = 2 * Math.PI * hz * i / rate;
                samples.Add(hz <= 0 ? 0f : (float)(0.18 * amp * env * (Math.Sin(t) + 0.15 * Math.Sin(2 * t))));
            }
        }

        samples.AddRange(new float[rate * 20 / 1000]);
        return [.. samples];
    }

    private void ReleaseOutput()
    {
        _output?.Stop();
        _output?.Dispose();
        _output = null;
        _file?.Dispose();
        _file = null;
    }

    public void Dispose()
    {
        lock (_lock) ReleaseOutput();
    }
}
