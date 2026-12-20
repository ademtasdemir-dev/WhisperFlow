using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using WhisperFlow.Core.Dictation;

namespace WhisperFlow.App.Runtime;

/// <summary>Kurze, leise Rückmeldetöne (Start, Stopp, Pause, Fehler) – selbst erzeugt, keine Audiodateien.</summary>
public sealed class FeedbackSounds : IDisposable
{
    private readonly object _lock = new();
    private WasapiOut? _output;
    private DictationState _last = DictationState.Idle;

    public void OnStatus(DictationStatus status, bool enabled)
    {
        var previous = _last;
        _last = status.State;
        if (!enabled || previous == status.State) return;
        switch (status.State)
        {
            case DictationState.Recording when previous == DictationState.Idle:
                Play((660, 70), (880, 90));
                break;
            case DictationState.Recording when previous == DictationState.Paused:
                Play((660, 60));
                break;
            case DictationState.Paused:
                Play((520, 60), (520, 60));
                break;
            case DictationState.Processing:
                Play((880, 70), (660, 90));
                break;
        }
    }

    public void OnOutcome(DictationOutcome outcome, bool enabled)
    {
        if (!enabled) return;
        if (outcome.Kind is DictationOutcomeKind.Failed or DictationOutcomeKind.NotInserted) Play((330, 140), (247, 200));
        else if (outcome.Kind == DictationOutcomeKind.Cancelled) Play((440, 80), (330, 110));
    }

    private void Play(params (double Hz, int Ms)[] tones)
    {
        try
        {
            const int rate = 44100;
            var samples = new List<float>();
            foreach (var (hz, ms) in tones)
            {
                var n = rate * ms / 1000;
                var fade = Math.Min(n / 4, rate / 200);
                for (var i = 0; i < n; i++)
                {
                    var env = Math.Min(1.0, Math.Min(i, n - 1 - i) / (double)Math.Max(1, fade));
                    samples.Add((float)(0.12 * env * Math.Sin(2 * Math.PI * hz * i / rate)));
                }

                samples.AddRange(new float[rate * 15 / 1000]);
            }

            var provider = new RawSourceWaveStream(ToBytes(samples), 0, samples.Count * 4, WaveFormat.CreateIeeeFloatWaveFormat(rate, 1));
            lock (_lock)
            {
                _output?.Dispose();
                _output = new WasapiOut(AudioClientShareMode.Shared, 60);
                _output.Init(new MonoToStereoSampleProvider(provider.ToSampleProvider()));
                _output.Play();
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException)
        {
            // Kein Ausgabegerät: Töne sind nur Komfort.
        }
    }

    private static byte[] ToBytes(List<float> samples)
    {
        var bytes = new byte[samples.Count * 4];
        Buffer.BlockCopy(samples.ToArray(), 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _output?.Dispose();
            _output = null;
        }
    }
}
