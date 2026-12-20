using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Hardware;
using WhisperFlow.Core.Output;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Tests;

/// <summary>Steuerbare Zeit für Timer-Tests.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public int ActiveTimers
    {
        get { lock (_timers) return _timers.Count(t => t.Due is not null); }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var t = new ManualTimer(this, callback, state);
        t.Change(dueTime, period);
        lock (_timers) _timers.Add(t);
        return t;
    }

    public void Advance(TimeSpan by)
    {
        _now += by;
        List<ManualTimer> due;
        lock (_timers) due = _timers.Where(t => t.Due is { } d && d <= _now).ToList();
        foreach (var t in due)
        {
            t.Due = null;
            t.Fire();
        }
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset? Due { get; set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime;
            return true;
        }

        public void Fire() => callback(state);

        public void Dispose() => Due = null;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

public sealed class FakeSpeechEngine : ISpeechEngine
{
    public int LoadCount { get; private set; }
    public int UnloadCount { get; private set; }
    public bool IsLoaded => Current is not null;
    public EngineLoadInfo? Current { get; private set; }
    public string Text { get; set; } = "Hallo Welt.";
    public float NoSpeech { get; set; } = 0.01f;
    public DecodingOptions? LastOptions { get; private set; }
    public TaskCompletionSource? Gate { get; set; }
    public Exception? Fail { get; set; }

    public EngineLoadInfo Load(string modelPath, string modelId, bool useGpu)
    {
        LoadCount++;
        Current = new EngineLoadInfo(modelId, useGpu ? "Vulkan (GPU)" : "CPU", useGpu, 5, null);
        return Current;
    }

    public void Unload()
    {
        UnloadCount++;
        Current = null;
    }

    public async Task<TranscriptionResult> TranscribeAsync(float[] samples16kMono, DecodingOptions options, CancellationToken ct)
    {
        LastOptions = options;
        if (Gate is { } g) await g.Task.WaitAsync(ct);
        if (Fail is { } fail) throw fail;
        var seg = new TranscriptSegment(0, TimeSpan.Zero, TimeSpan.FromSeconds(1), Text, options.Language, 0.9f, 0.5f, NoSpeech);
        return new TranscriptionResult(Text, [seg], options.Language, 12, Current?.Backend ?? "?");
    }

    public void Dispose()
    {
    }
}

public sealed class FakeVram : IVramMonitor
{
    public VramSnapshot Read() => new("Test-GPU", 16L << 30, 2L << 30, 1L << 30);
}

/// <summary>Mikrofon-Ersatz: Daten werden vom Test eingespeist.</summary>
public sealed class FakeAudioSource : IAudioSource
{
    public int StartCount { get; private set; }
    public int StopCount { get; private set; }
    public bool Running { get; private set; }
    public bool FailOnStart { get; set; }

    public event Action<float[], int>? DataAvailable;
    public event Action<Exception?>? Stopped;

    public void Start()
    {
        if (FailOnStart) throw new InvalidOperationException("Kein Mikrofon gefunden.");
        StartCount++;
        Running = true;
    }

    public Task StopAsync()
    {
        if (Running)
        {
            StopCount++;
            Running = false;
            Stopped?.Invoke(null);
        }

        return Task.CompletedTask;
    }

    /// <summary>Speist Daten ein – unabhängig davon, ob „läuft“ (prüft, dass die Sitzung selbst filtert).</summary>
    public void Feed(float[] samples, int rate = 16000) => DataAvailable?.Invoke(samples, rate);

    public void FeedTone(double seconds, int rate = 16000, float amplitude = 0.2f)
    {
        var n = (int)(seconds * rate);
        var data = new float[n];
        for (var i = 0; i < n; i++) data[i] = amplitude * (float)Math.Sin(2 * Math.PI * 440 * i / rate);
        Feed(data, rate);
    }

    public void FailDevice() => Stopped?.Invoke(new IOException("Gerät entfernt"));

    public void Dispose()
    {
    }
}

public sealed class FakeClipboard : IClipboardService
{
    public List<(uint Format, byte[] Data)> Content { get; set; } = [];
    public uint SequenceNumber { get; set; } = 1;
    public bool LastSetTemporary { get; private set; }
    public int RestoreCount { get; private set; }
    public bool Incomplete { get; set; }
    public List<string> History { get; } = [];

    public ClipboardSnapshot Capture(long maxBytes) => new(Content.ToList(), !Incomplete, 0);

    public uint SetText(string text, bool temporary)
    {
        Content = [(13, System.Text.Encoding.Unicode.GetBytes(text + "\0"))];
        LastSetTemporary = temporary;
        History.Add(text);
        return ++SequenceNumber;
    }

    public void Restore(ClipboardSnapshot snapshot)
    {
        RestoreCount++;
        Content = snapshot.Formats.ToList();
        SequenceNumber++;
    }

    public string? GetText()
    {
        var t = Content.FirstOrDefault(c => c.Format == 13);
        return t.Data is null ? null : System.Text.Encoding.Unicode.GetString(t.Data).TrimEnd('\0');
    }

    public static (uint, byte[]) Text(string s) => (13, System.Text.Encoding.Unicode.GetBytes(s + "\0"));
}

public sealed class FakeKeyboard : IKeyboardSender
{
    public int PasteCount { get; private set; }
    public List<string> Typed { get; } = [];
    public ForegroundInfo Foreground { get; set; } = new(1, 4242, "notepad", false);
    public Action? OnPaste { get; set; }

    public void SendPaste()
    {
        PasteCount++;
        OnPaste?.Invoke();
    }

    public void TypeText(string text) => Typed.Add(text);

    public Task<bool> WaitForModifiersReleasedAsync(TimeSpan timeout, CancellationToken ct) => Task.FromResult(true);

    public ForegroundInfo GetForeground() => Foreground;
}
