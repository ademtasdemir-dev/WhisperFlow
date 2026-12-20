using NAudio.CoreAudioApi;
using NAudio.Wave;
using WhisperFlow.Core.Logging;

namespace WhisperFlow.Core.Audio;

public sealed record AudioDevice(string Id, string Name, bool IsDefault)
{
    public override string ToString() => Name;
}

/// <summary>Liefert Mikrofon-Daten als Mono-float in der Geräte-Abtastrate.</summary>
public interface IAudioSource : IDisposable
{
    event Action<float[], int>? DataAvailable;

    /// <summary>Wird nach dem Stoppen ausgelöst (Exception = Gerätefehler, z. B. Mikrofon abgezogen).</summary>
    event Action<Exception?>? Stopped;

    void Start();

    /// <summary>Stoppt und wartet, bis die letzten Daten geliefert wurden.</summary>
    Task StopAsync();
}

public static class AudioDevices
{
    public static IReadOnlyList<AudioDevice> ListMicrophones()
    {
        using var enumerator = new MMDeviceEnumerator();
        string? defaultId = null;
        try
        {
            defaultId = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications).ID;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // kein Standardgerät
        }

        var list = new List<AudioDevice>();
        foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            list.Add(new AudioDevice(d.ID, d.FriendlyName, d.ID == defaultId));
            d.Dispose();
        }

        return list;
    }
}

/// <summary>WASAPI-Aufnahme (Shared Mode). Leere Geräte-ID = Windows-Standardmikrofon (Kommunikation).</summary>
public sealed class WasapiAudioSource : IAudioSource
{
    private const string Category = "Audio";
    private readonly string _deviceId;
    private readonly ILogger _log;
    private WasapiCapture? _capture;
    private MMDevice? _device;
    private TaskCompletionSource? _stopped;

    public WasapiAudioSource(string deviceId, ILogger? logger = null)
    {
        _deviceId = deviceId;
        _log = logger ?? NullLogger.Instance;
    }

    public event Action<float[], int>? DataAvailable;
    public event Action<Exception?>? Stopped;

    public string DeviceName { get; private set; } = string.Empty;

    public void Start()
    {
        if (_capture is not null) return;
        using var enumerator = new MMDeviceEnumerator();
        _device = ResolveDevice(enumerator);
        DeviceName = _device.FriendlyName;
        _capture = new WasapiCapture(_device, useEventSync: true, audioBufferMillisecondsLength: 40);
        var format = _capture.WaveFormat;
        _capture.DataAvailable += (_, e) =>
        {
            if (e.BytesRecorded <= 0) return;
            DataAvailable?.Invoke(ToMono(e.Buffer, e.BytesRecorded, format), format.SampleRate);
        };
        _capture.RecordingStopped += (_, e) =>
        {
            var tcs = _stopped;
            Cleanup();
            if (e.Exception is not null) _log.Error(Category, "Aufnahme durch Gerätefehler beendet.", e.Exception);
            Stopped?.Invoke(e.Exception);
            tcs?.TrySetResult();
        };
        _stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _capture.StartRecording();
        _log.Info(Category, $"Aufnahme gestartet: {DeviceName}, {format.SampleRate} Hz, {format.Channels} Kanal/Kanäle, {format.Encoding} {format.BitsPerSample} Bit.");
    }

    private MMDevice ResolveDevice(MMDeviceEnumerator enumerator)
    {
        if (!string.IsNullOrWhiteSpace(_deviceId))
        {
            try
            {
                var d = enumerator.GetDevice(_deviceId);
                if (d.State == DeviceState.Active) return d;
                _log.Warn(Category, "Gewähltes Mikrofon ist nicht aktiv, verwende Standardmikrofon.");
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                _log.Warn(Category, "Gewähltes Mikrofon nicht gefunden, verwende Standardmikrofon.");
            }
        }

        try
        {
            return enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            throw new InvalidOperationException("Kein Mikrofon gefunden. Bitte ein Mikrofon anschließen oder in Windows aktivieren.", ex);
        }
    }

    public Task StopAsync()
    {
        var capture = _capture;
        var tcs = _stopped;
        if (capture is null || tcs is null) return Task.CompletedTask;
        capture.StopRecording();
        return tcs.Task.WaitAsync(TimeSpan.FromSeconds(2)).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    private void Cleanup()
    {
        _capture?.Dispose();
        _capture = null;
        _device?.Dispose();
        _device = null;
    }

    internal static float[] ToMono(byte[] buffer, int bytes, WaveFormat format)
    {
        var channels = Math.Max(1, format.Channels);
        var bytesPerSample = format.BitsPerSample / 8;
        var frames = bytes / (bytesPerSample * channels);
        var result = new float[frames];
        var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat ||
                      (format is WaveFormatExtensible ext && ext.SubFormat == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);

        for (var f = 0; f < frames; f++)
        {
            float sum = 0;
            for (var c = 0; c < channels; c++)
            {
                var o = (f * channels + c) * bytesPerSample;
                sum += bytesPerSample switch
                {
                    4 when isFloat => BitConverter.ToSingle(buffer, o),
                    4 => BitConverter.ToInt32(buffer, o) / 2147483648f,
                    3 => ((buffer[o] << 8 | buffer[o + 1] << 16 | buffer[o + 2] << 24) >> 8) / 8388608f,
                    2 => BitConverter.ToInt16(buffer, o) / 32768f,
                    _ => 0f
                };
            }

            result[f] = sum / channels;
        }

        return result;
    }

    public void Dispose()
    {
        Cleanup();
    }
}
