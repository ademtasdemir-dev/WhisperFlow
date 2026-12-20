using NAudio.Dsp;

namespace WhisperFlow.Core.Audio;

public enum RecordingState { Idle, Recording, Paused, Stopped, Cancelled, Failed }

/// <summary>
/// Eine Aufnahme mit echter Pause: Bei Pause wird das Mikrofon gestoppt, der bisherige Audiopuffer bleibt erhalten
/// und wird bei „Fortsetzen“ weiter gefüllt. Der Puffer liegt bereits in 16 kHz Mono vor (für Whisper).
/// </summary>
public sealed class RecordingSession : IDisposable
{
    private readonly IAudioSource _source;
    private readonly object _lock = new();
    private readonly List<float> _buffer = new(16_000 * 60);
    private WdlResampler? _resampler;
    private int _resamplerInputRate;
    private bool _acceptData;
    private Exception? _error;

    public RecordingSession(IAudioSource source)
    {
        _source = source;
        _source.DataAvailable += OnData;
        _source.Stopped += OnStopped;
    }

    public RecordingState State { get; private set; } = RecordingState.Idle;

    /// <summary>Pegel des letzten Blocks (RMS, 0..1) – für Overlay und Stille-Erkennung.</summary>
    public event Action<float>? Level;

    /// <summary>Gerätefehler während der Aufnahme.</summary>
    public event Action<Exception>? Failed;

    public TimeSpan RecordedDuration
    {
        get { lock (_lock) return TimeSpan.FromSeconds(_buffer.Count / (double)WavFile.WhisperSampleRate); }
    }

    /// <summary>Höchster Block-RMS-Wert der bisherigen Aufnahme.</summary>
    public float PeakLevel { get; private set; }

    /// <summary>Gesamtdauer der Blöcke über der Sprachschwelle (grobe Sprachaktivität).</summary>
    public TimeSpan VoicedDuration { get; private set; }

    public float VoiceThreshold { get; init; } = 0.006f;

    public void Start()
    {
        if (State != RecordingState.Idle) throw new InvalidOperationException($"Start nicht möglich im Zustand {State}.");
        Begin();
    }

    public async Task PauseAsync()
    {
        if (State != RecordingState.Recording) return;
        State = RecordingState.Paused;
        // Daten, die bis zum tatsächlichen Stopp noch eintreffen, gehören zur Aufnahme vor der Pause.
        await _source.StopAsync().ConfigureAwait(false);
        lock (_lock) _acceptData = false;
    }

    public void Resume()
    {
        if (State != RecordingState.Paused) return;
        Begin();
    }

    private void Begin()
    {
        lock (_lock) _acceptData = true;
        State = RecordingState.Recording;
        try
        {
            _source.Start();
        }
        catch
        {
            lock (_lock) _acceptData = false;
            State = RecordingState.Failed;
            throw;
        }
    }

    /// <summary>Beendet die Aufnahme und liefert das Audio (16 kHz Mono).</summary>
    public async Task<float[]> StopAsync()
    {
        if (State is RecordingState.Recording)
        {
            await _source.StopAsync().ConfigureAwait(false);
        }

        lock (_lock)
        {
            _acceptData = false;
            FlushResampler();
            State = _error is null ? RecordingState.Stopped : RecordingState.Failed;
            return _buffer.ToArray();
        }
    }

    /// <summary>Bricht ab und verwirft das Audio.</summary>
    public async Task CancelAsync()
    {
        var wasRecording = State == RecordingState.Recording;
        lock (_lock)
        {
            _acceptData = false;
            _buffer.Clear();
            State = RecordingState.Cancelled;
        }

        if (wasRecording) await _source.StopAsync().ConfigureAwait(false);
    }

    private void OnData(float[] mono, int sampleRate)
    {
        float rms;
        lock (_lock)
        {
            if (!_acceptData) return;
            rms = Rms(mono);
            if (rms > PeakLevel) PeakLevel = rms;
            if (rms >= VoiceThreshold) VoicedDuration += TimeSpan.FromSeconds(mono.Length / (double)sampleRate);
            Append(mono, sampleRate);
        }

        Level?.Invoke(rms);
    }

    private void OnStopped(Exception? error)
    {
        if (error is null) return;
        lock (_lock)
        {
            _error = error;
            _acceptData = false;
        }

        State = RecordingState.Failed;
        Failed?.Invoke(error);
    }

    private void Append(float[] mono, int sampleRate)
    {
        if (sampleRate == WavFile.WhisperSampleRate)
        {
            _buffer.AddRange(mono);
            return;
        }

        if (_resampler is null || _resamplerInputRate != sampleRate)
        {
            FlushResampler();
            _resampler = new WdlResampler();
            _resampler.SetMode(true, 2, false);
            _resampler.SetFilterParms();
            _resampler.SetFeedMode(true);
            _resampler.SetRates(sampleRate, WavFile.WhisperSampleRate);
            _resamplerInputRate = sampleRate;
        }

        var needed = _resampler.ResamplePrepare(mono.Length, 1, out var inBuffer, out var inOffset);
        Array.Copy(mono, 0, inBuffer, inOffset, needed);
        var maxOut = (int)((long)mono.Length * WavFile.WhisperSampleRate / sampleRate) + 64;
        var outBuffer = new float[maxOut];
        var produced = _resampler.ResampleOut(outBuffer, 0, needed, maxOut, 1);
        for (var i = 0; i < produced; i++) _buffer.Add(outBuffer[i]);
    }

    private void FlushResampler()
    {
        // WDL hält wenige Millisekunden Latenz zurück; vernachlässigbar für Sprache.
        _resampler = null;
    }

    internal static float Rms(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0) return 0;
        double sum = 0;
        foreach (var s in samples) sum += s * s;
        return (float)Math.Sqrt(sum / samples.Length);
    }

    public void Dispose()
    {
        _source.DataAvailable -= OnData;
        _source.Stopped -= OnStopped;
        _source.Dispose();
    }
}
