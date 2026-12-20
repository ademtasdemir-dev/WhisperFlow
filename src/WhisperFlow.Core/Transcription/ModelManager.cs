using WhisperFlow.Core.Hardware;
using WhisperFlow.Core.Logging;
using WhisperFlow.Core.Models;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.Core.Transcription;

public enum ModelState { NotSelected, NotInstalled, Unloaded, Loading, Loaded, Error }

public sealed record ModelStatusInfo(ModelState State, string? ModelId, string? Backend, bool UsesGpu, string? Message, VramSnapshot? Vram);

/// <summary>
/// Lädt und entlädt das Whisper-Modell nach der Entlade-Regel:
/// <list type="bullet">
/// <item><b>Nie entladen:</b> Kein Timer, keine automatische Entladung. Nur der Nutzer (Knopf „Entladen“),
/// ein Modellwechsel oder das Beenden der App entladen.</item>
/// <item><b>Nach Leerlauf:</b> Entladen, wenn X Minuten kein Diktat lief. Jedes Diktat startet die Frist neu.</item>
/// <item><b>Nach jedem Diktat:</b> sofort nach der Transkription.</item>
/// </list>
/// </summary>
public sealed class ModelManager : Dictation.ITranscriber, IDisposable
{
    private const string Category = "Modell";
    private readonly ISpeechEngine _engine;
    private readonly ModelStore _store;
    private readonly IVramMonitor _vram;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ITimer? _idleTimer;
    private ModelSettings _settings;
    private ModelStatusInfo _status;
    private int _activeTranscriptions;

    public ModelManager(ISpeechEngine engine, ModelStore store, ModelSettings settings, IVramMonitor? vram = null,
        TimeProvider? time = null, ILogger? logger = null)
    {
        _engine = engine;
        _store = store;
        _vram = vram ?? new VramMonitor();
        _time = time ?? TimeProvider.System;
        _log = logger ?? NullLogger.Instance;
        _settings = Clone(settings);
        _status = ComputeIdleStatus(null);
    }

    public event EventHandler<ModelStatusInfo>? StatusChanged;

    public ModelStatusInfo Status => _status;

    /// <summary>Zeitpunkt der geplanten automatischen Entladung (null = keine geplant).</summary>
    public DateTimeOffset? ScheduledUnloadAt { get; private set; }

    public void UpdateSettings(ModelSettings settings)
    {
        var old = _settings;
        _settings = Clone(settings);

        if (!string.Equals(old.SelectedModelId, _settings.SelectedModelId, StringComparison.OrdinalIgnoreCase) ||
            old.PreferredBackend != _settings.PreferredBackend)
        {
            // Anderes Modell oder Backend: altes entladen, neues bei Bedarf laden.
            _ = Task.Run(async () =>
            {
                var wasLoaded = _engine.IsLoaded;
                await UnloadAsync("Modell oder Backend geändert").ConfigureAwait(false);
                if (wasLoaded || _settings.UnloadPolicy == ModelUnloadPolicy.Never) await TryLoadAsync().ConfigureAwait(false);
            });
            return;
        }

        if (old.UnloadPolicy != _settings.UnloadPolicy || old.UnloadAfterMinutes != _settings.UnloadAfterMinutes)
        {
            _log.Info(Category, $"Entlade-Regel: {_settings.UnloadPolicy}, {_settings.UnloadAfterMinutes} min.");
            if (_engine.IsLoaded) ScheduleIdleUnload();
        }
    }

    public async Task<bool> TryLoadAsync(CancellationToken ct = default)
    {
        try
        {
            await EnsureLoadedAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException)
        {
            return false;
        }
    }

    public async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var entry = ModelCatalog.Find(_settings.SelectedModelId);
            if (entry is null)
            {
                Publish(new ModelStatusInfo(ModelState.NotSelected, null, null, false, "Kein Modell ausgewählt.", null));
                throw new InvalidOperationException("Es ist noch kein Spracherkennungsmodell ausgewählt.");
            }

            if (_engine.IsLoaded && string.Equals(_engine.Current?.ModelId, entry.Id, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var status = _store.GetStatus(entry);
            if (status.State != ModelInstallState.Installed)
            {
                Publish(new ModelStatusInfo(ModelState.NotInstalled, entry.Id, null, false, "Modell ist nicht heruntergeladen.", null));
                throw new InvalidOperationException($"Das Modell „{entry.DisplayName}“ ist nicht heruntergeladen.");
            }

            Publish(new ModelStatusInfo(ModelState.Loading, entry.Id, null, false, "Modell wird geladen …", null));
            var useGpu = _settings.PreferredBackend != PreferredBackend.Cpu;
            try
            {
                var info = await Task.Run(() => _engine.Load(status.Path, entry.Id, useGpu), ct).ConfigureAwait(false);
                Publish(new ModelStatusInfo(ModelState.Loaded, entry.Id, info.Backend, info.UsesGpu, info.FallbackReason, ReadVram()));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Error(Category, $"Modell {entry.Id} konnte nicht geladen werden.", ex);
                Publish(new ModelStatusInfo(ModelState.Error, entry.Id, null, false, $"Laden fehlgeschlagen: {ex.Message}", null));
                throw new InvalidOperationException($"Das Modell konnte nicht geladen werden: {ex.Message}", ex);
            }
        }
        finally
        {
            _gate.Release();
        }

        ScheduleIdleUnload();
    }

    public async Task<TranscriptionResult> TranscribeAsync(float[] samples, DecodingOptions options, CancellationToken ct)
    {
        Interlocked.Increment(ref _activeTranscriptions);
        CancelIdleTimer();
        try
        {
            await EnsureLoadedAsync(ct).ConfigureAwait(false);
            return await _engine.TranscribeAsync(samples, options, ct).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _activeTranscriptions);
            if (_settings.UnloadPolicy == ModelUnloadPolicy.AfterEachTranscription)
            {
                await UnloadAsync("nach dem Diktat (Einstellung)").ConfigureAwait(false);
            }
            else
            {
                ScheduleIdleUnload();
            }
        }
    }

    public async Task UnloadAsync(string reason)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            CancelIdleTimer();
            if (!_engine.IsLoaded) return;
            _engine.Unload();
            _log.Info(Category, $"Entladen: {reason}.");
            Publish(ComputeIdleStatus(reason));
        }
        finally
        {
            _gate.Release();
        }
    }

    public void RefreshVram()
    {
        if (_status.State == ModelState.Loaded) Publish(_status with { Vram = ReadVram() });
    }

    private void ScheduleIdleUnload()
    {
        CancelIdleTimer();
        if (!_engine.IsLoaded || _settings.UnloadPolicy != ModelUnloadPolicy.AfterIdle) return;
        var due = TimeSpan.FromMinutes(_settings.UnloadAfterMinutes);
        ScheduledUnloadAt = _time.GetUtcNow() + due;
        _idleTimer = _time.CreateTimer(_ =>
        {
            if (Volatile.Read(ref _activeTranscriptions) > 0 || _settings.UnloadPolicy != ModelUnloadPolicy.AfterIdle) return;
            _ = UnloadAsync($"{_settings.UnloadAfterMinutes} min ohne Diktat");
        }, null, due, Timeout.InfiniteTimeSpan);
    }

    private void CancelIdleTimer()
    {
        _idleTimer?.Dispose();
        _idleTimer = null;
        ScheduledUnloadAt = null;
    }

    private ModelStatusInfo ComputeIdleStatus(string? message)
    {
        var entry = ModelCatalog.Find(_settings.SelectedModelId);
        if (entry is null) return new ModelStatusInfo(ModelState.NotSelected, null, null, false, "Kein Modell ausgewählt.", null);
        return _store.GetStatus(entry).State == ModelInstallState.Installed
            ? new ModelStatusInfo(ModelState.Unloaded, entry.Id, null, false, message, null)
            : new ModelStatusInfo(ModelState.NotInstalled, entry.Id, null, false, "Modell ist nicht heruntergeladen.", null);
    }

    private VramSnapshot? ReadVram()
    {
        try
        {
            return _vram.Read();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private void Publish(ModelStatusInfo status)
    {
        _status = status;
        StatusChanged?.Invoke(this, status);
    }

    private static ModelSettings Clone(ModelSettings s) => new()
    {
        SelectedModelId = s.SelectedModelId,
        PreferredBackend = s.PreferredBackend,
        UnloadPolicy = s.UnloadPolicy,
        UnloadAfterMinutes = s.UnloadAfterMinutes,
        CpuThreads = s.CpuThreads
    };

    public void Dispose()
    {
        CancelIdleTimer();
        _engine.Dispose();
        _gate.Dispose();
    }
}
