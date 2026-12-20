using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Runtime;

/// <summary>
/// Rückmeldetöne pro Ereignis (Start, Pause, Ende, Fehler, Abbruch): dezente, selbst erzeugte Töne
/// oder eine eigene WAV-Datei, mit Lautstärke. Keine mitgelieferten Audiodateien.
/// </summary>
public sealed class FeedbackSounds : IDisposable
{
    private readonly object _lock = new();
    private WasapiOut? _output;
    private IDisposable? _file;
    private DictationState _last = DictationState.Idle;

    public void OnStatus(DictationStatus status, GeneralSettings settings)
    {
        var previous = _last;
        _last = status.State;
        if (previous == status.State) return;
        SoundEvent? ev = status.State switch
        {
            DictationState.Recording when previous == DictationState.Idle => SoundEvent.Start,
            DictationState.Recording when previous == DictationState.Paused => SoundEvent.Pause,
            DictationState.Paused => SoundEvent.Pause,
            DictationState.Processing => SoundEvent.Stop,
            _ => null
        };
        if (ev is { } e) Play(e, settings, resumed: previous == DictationState.Paused);
    }

    public void OnOutcome(DictationOutcome outcome, GeneralSettings settings)
    {
        if (outcome.Kind is DictationOutcomeKind.Failed or DictationOutcomeKind.NotInserted) Play(SoundEvent.Error, settings);
        else if (outcome.Kind == DictationOutcomeKind.Cancelled) Play(SoundEvent.Cancel, settings);
    }

    private void Play(SoundEvent ev, GeneralSettings settings, bool resumed = false)
    {
        if (!settings.PlayFeedbackSounds) return;
        var es = settings.Sounds.For(ev);
        if (!es.Enabled) return;
        Preview(ev, es, settings.Sounds.Volume, resumed);
    }

    /// <summary>Spielt einen Ton unabhängig vom Ein/Aus-Schalter (Probehören). Liefert eine Fehlermeldung oder null.</summary>
    public string? Preview(SoundEvent ev, SoundEventSettings es, double volume, bool resumed = false)
    {
        try
        {
            ISampleProvider source;
            WaveFileReader? reader = null;
            if (es.Sound == SoundChoice.Custom)
            {
                if (!File.Exists(es.CustomFile)) return "Die WAV-Datei wurde nicht gefunden.";
                reader = new WaveFileReader(es.CustomFile);
                source = new OffsetSampleProvider(reader.ToSampleProvider()) { Take = TimeSpan.FromSeconds(3) };
                if (source.WaveFormat.Channels > 2) throw new FormatException("Nur Mono- oder Stereo-WAV-Dateien werden unterstützt.");
            }
            else
            {
                var bytes = ToBytes(Synthesize(es.Sound, ev, resumed, out var rate));
                source = new RawSourceWaveStream(bytes, 0, bytes.Length, WaveFormat.CreateIeeeFloatWaveFormat(rate, 1)).ToSampleProvider();
            }

            if (source.WaveFormat.Channels == 1) source = new MonoToStereoSampleProvider(source);
            var vol = new VolumeSampleProvider(source) { Volume = (float)Math.Clamp(volume, 0, 1) };
            lock (_lock)
            {
                _output?.Dispose();
                _file?.Dispose();
                _file = reader;
                _output = new WasapiOut(AudioClientShareMode.Shared, 60);
                _output.Init(vol);
                _output.Play();
            }

            return null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or IOException or FormatException or InvalidDataException)
        {
            // Kein Ausgabegerät oder ungültige Datei: Töne sind nur Komfort.
            return $"Ton nicht abspielbar: {ex.Message}";
        }
    }

    /// <summary>Erzeugt kurze, weiche Töne. Pegel bewusst niedrig; die Lautstärke regelt der Nutzer zusätzlich.</summary>
    internal static float[] Synthesize(SoundChoice choice, SoundEvent ev, bool resumed, out int rate)
    {
        rate = 44100;
        // Tonhöhen je Ereignis: Start steigend, Ende fallend, Pause gleich, Fehler tief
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
            SoundChoice.DoubleTone => [(a, 60, 0.5), (0, 40, 0), (a, 60, 0.5)],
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
                    ? Math.Min(1.0, i / (double)attack) * Math.Exp(-5.0 * i / n)
                    : Math.Min(1.0, Math.Min(i, n - 1 - i) / (double)attack);
                // weicher Klang: Grundton plus leiser Oberton
                var t = 2 * Math.PI * hz * i / rate;
                samples.Add(hz <= 0 ? 0f : (float)(0.18 * amp * env * (Math.Sin(t) + 0.15 * Math.Sin(2 * t))));
            }
        }

        samples.AddRange(new float[rate * 20 / 1000]);
        return [.. samples];
    }

    private static byte[] ToBytes(float[] samples)
    {
        var bytes = new byte[samples.Length * 4];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _output?.Dispose();
            _output = null;
            _file?.Dispose();
            _file = null;
        }
    }
}
