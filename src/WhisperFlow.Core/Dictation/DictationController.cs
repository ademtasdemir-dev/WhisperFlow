using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Logging;
using WhisperFlow.Core.Output;
using WhisperFlow.Core.Settings;
using WhisperFlow.Core.Text;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Core.Dictation;

public enum DictationState { Idle, Recording, Paused, Processing }

/// <summary>Ziel eines Diktats: normal einfügen, mit Korrektur einfügen oder als Notiz speichern.</summary>
public enum DictationTarget { Insert, InsertWithCorrection, Note }

public enum DictationOutcomeKind { Inserted, SavedAsNote, NothingRecognized, Cancelled, Failed, NotInserted }

public sealed record DictationStatus(DictationState State, DictationTarget Target, string? Message);

public sealed record DictationOutcome(
    DictationOutcomeKind Kind,
    string Message,
    string? RawText = null,
    string? FinalText = null,
    TranscriptionResult? Transcription = null,
    InsertOutcome? Insert = null,
    TimeSpan AudioDuration = default);

public interface ITranscriber
{
    Task<TranscriptionResult> TranscribeAsync(float[] samples, DecodingOptions options, CancellationToken ct);
}

public interface ITextOutput
{
    Task<InsertOutcome> InsertAsync(string text, OutputSettings settings, CancellationToken ct);
}

/// <summary>Nachbearbeitung. <paramref name="fullCorrection"/> = Korrekturmodus; sonst nur Wörterbuch.
/// Gibt null zurück, wenn nichts geändert wurde.</summary>
public interface ITextCorrector
{
    Task<string?> CorrectAsync(string rawText, string language, bool fullCorrection, CancellationToken ct);
}

public interface IDictationStore
{
    /// <returns>Id der gespeicherten Aufnahme oder null, wenn der Verlauf ausgeschaltet ist.</returns>
    long? SaveRecording(DictationRecord record, AppSettings settings);

    long SaveNote(string text, long? recordingId);
}

public sealed record DictationRecord(
    DateTimeOffset CreatedUtc,
    float[] Audio,
    TranscriptionResult Transcription,
    string RawText,
    string? CorrectedText,
    string FinalText,
    DictationTarget Target,
    bool Inserted,
    string ModelId);

/// <summary>Steuert ein Diktat von der Taste bis zum eingefügten Text. Alle Befehle sind threadsicher.</summary>
public sealed class DictationController : IDisposable
{
    private const string Category = "Diktat";
    private readonly Func<IAudioSource> _sourceFactory;
    private readonly ITranscriber _transcriber;
    private readonly ITextOutput _output;
    private readonly IDictationStore _store;
    private readonly Func<AppSettings> _settings;
    private readonly ILogger _log;
    private readonly SemaphoreSlim _commands = new(1, 1);
    private RecordingSession? _session;
    private CancellationTokenSource? _processingCts;
    private DictationTarget _target;
    private DateTimeOffset _startedUtc;

    public DictationController(Func<IAudioSource> sourceFactory, ITranscriber transcriber, ITextOutput output, IDictationStore store,
        Func<AppSettings> settings, ILogger? logger = null, ITextCorrector? corrector = null)
    {
        _sourceFactory = sourceFactory;
        _transcriber = transcriber;
        _output = output;
        _store = store;
        _settings = settings;
        _log = logger ?? NullLogger.Instance;
        Corrector = corrector;
    }

    public ITextCorrector? Corrector { get; set; }

    /// <summary>Dauer der letzten Nachbearbeitung in ms.</summary>
    public long CorrectionMs { get; private set; }

    public DictationState State { get; private set; } = DictationState.Idle;

    public DictationTarget Target => _target;

    /// <summary>Ergebnis des letzten Diktats (bleibt erhalten, auch wenn der Verlauf aus ist).</summary>
    public DictationOutcome? LastOutcome { get; private set; }

    /// <summary>Aktuelle Aufnahmedauer (ohne Pausen).</summary>
    public TimeSpan RecordedDuration => _session?.RecordedDuration ?? TimeSpan.Zero;

    public event EventHandler<DictationStatus>? StatusChanged;
    public event EventHandler<float>? Level;
    public event EventHandler<DictationOutcome>? Completed;

    /// <summary>Für den Hotkey-Hook: Ist die Aktion gerade sinnvoll? Sonst geht die Taste an das aktive Programm.</summary>
    public bool IsApplicable(HotkeyAction action) => action switch
    {
        HotkeyAction.Cancel => State != DictationState.Idle,
        HotkeyAction.PauseResume => State is DictationState.Recording or DictationState.Paused,
        _ => true
    };

    /// <summary>Start/Stopp. Läuft gerade eine Verarbeitung, wird der Tastendruck ignoriert.</summary>
    public async Task ToggleAsync(DictationTarget target = DictationTarget.Insert)
    {
        await _commands.WaitAsync().ConfigureAwait(false);
        try
        {
            switch (State)
            {
                case DictationState.Idle:
                    StartCore(target);
                    break;
                case DictationState.Recording:
                case DictationState.Paused:
                    _ = StopAndProcessCoreAsync();
                    break;
                case DictationState.Processing:
                    _log.Info(Category, "Verarbeitung läuft noch, Tastendruck ignoriert.");
                    break;
            }
        }
        finally
        {
            _commands.Release();
        }
    }

    /// <summary>Push-to-Talk: Taste gedrückt.</summary>
    public async Task PushToTalkDownAsync(DictationTarget target = DictationTarget.Insert)
    {
        await _commands.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State == DictationState.Idle) StartCore(target);
        }
        finally
        {
            _commands.Release();
        }
    }

    /// <summary>Push-to-Talk: Taste losgelassen.</summary>
    public async Task PushToTalkUpAsync()
    {
        await _commands.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State is DictationState.Recording or DictationState.Paused) _ = StopAndProcessCoreAsync();
        }
        finally
        {
            _commands.Release();
        }
    }

    public async Task PauseResumeAsync()
    {
        await _commands.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State == DictationState.Recording && _session is not null)
            {
                SetState(DictationState.Paused, "Pausiert");
                await _session.PauseAsync().ConfigureAwait(false);
            }
            else if (State == DictationState.Paused && _session is not null)
            {
                try
                {
                    _session.Resume();
                    SetState(DictationState.Recording, null);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
                {
                    await FailRecordingAsync("Das Mikrofon konnte nicht wieder gestartet werden.", ex).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _commands.Release();
        }
    }

    public async Task CancelAsync()
    {
        await _commands.WaitAsync().ConfigureAwait(false);
        try
        {
            switch (State)
            {
                case DictationState.Recording:
                case DictationState.Paused:
                    var session = _session;
                    _session = null;
                    if (session is not null)
                    {
                        await session.CancelAsync().ConfigureAwait(false);
                        session.Dispose();
                    }

                    SetState(DictationState.Idle, "Abgebrochen");
                    Finish(new DictationOutcome(DictationOutcomeKind.Cancelled, "Aufnahme abgebrochen."));
                    break;
                case DictationState.Processing:
                    _processingCts?.Cancel();
                    break;
            }
        }
        finally
        {
            _commands.Release();
        }
    }

    private void StartCore(DictationTarget target)
    {
        var settings = _settings();
        var source = _sourceFactory();
        var session = new RecordingSession(source) { VoiceThreshold = (float)settings.Dictation.SilenceRmsThreshold };
        session.Level += rms => Level?.Invoke(this, rms);
        session.Failed += ex => _ = OnSessionFailedAsync(session, ex);
        try
        {
            session.Start();
        }
        catch (Exception ex)
        {
            session.Dispose();
            _log.Error(Category, "Aufnahme konnte nicht gestartet werden.", ex);
            Finish(new DictationOutcome(DictationOutcomeKind.Failed, MicrophoneMessage(ex)));
            return;
        }

        _session = session;
        _target = target;
        _startedUtc = DateTimeOffset.UtcNow;
        SetState(DictationState.Recording, null);
        _log.Info(Category, $"Aufnahme gestartet ({target}).");
    }

    private async Task OnSessionFailedAsync(RecordingSession session, Exception ex)
    {
        await _commands.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(session, _session)) return;
            await FailRecordingAsync("Das Mikrofon wurde während der Aufnahme getrennt.", ex).ConfigureAwait(false);
        }
        finally
        {
            _commands.Release();
        }
    }

    private async Task FailRecordingAsync(string message, Exception ex)
    {
        _log.Error(Category, message, ex);
        // Bereits Aufgenommenes nicht wegwerfen: verarbeiten, falls genug da ist.
        if (_session is { } s && s.RecordedDuration >= TimeSpan.FromMilliseconds(_settings().Dictation.MinRecordingMs))
        {
            _ = StopAndProcessCoreAsync(message);
            return;
        }

        var session = _session;
        _session = null;
        if (session is not null)
        {
            await session.CancelAsync().ConfigureAwait(false);
            session.Dispose();
        }

        SetState(DictationState.Idle, message);
        Finish(new DictationOutcome(DictationOutcomeKind.Failed, message));
    }

    private async Task StopAndProcessCoreAsync(string? note = null)
    {
        var session = _session;
        if (session is null) return;
        _session = null;
        var cts = new CancellationTokenSource();
        _processingCts = cts;
        SetState(DictationState.Processing, "Verarbeite …");
        var target = _target;
        var settings = _settings();

        try
        {
            var audio = await session.StopAsync().ConfigureAwait(false);
            var voiced = session.VoicedDuration;
            session.Dispose();
            var duration = TimeSpan.FromSeconds(audio.Length / (double)WavFile.WhisperSampleRate);

            if (duration < TimeSpan.FromMilliseconds(settings.Dictation.MinRecordingMs))
            {
                Done(new DictationOutcome(DictationOutcomeKind.NothingRecognized, "Aufnahme zu kurz.", AudioDuration: duration));
                return;
            }

            if (voiced < TimeSpan.FromMilliseconds(150))
            {
                Done(new DictationOutcome(DictationOutcomeKind.NothingRecognized,
                    "Keine Sprache gehört. Ist das richtige Mikrofon gewählt und nicht stummgeschaltet?", AudioDuration: duration));
                return;
            }

            var options = DecodingPolicy.For(settings);
            var result = await _transcriber.TranscribeAsync(audio, options, cts.Token).ConfigureAwait(false);
            cts.Token.ThrowIfCancellationRequested();

            var raw = TranscriptCleaner.CleanResult(result);
            if (raw.Length == 0)
            {
                Done(new DictationOutcome(DictationOutcomeKind.NothingRecognized, "Nichts erkannt.", Transcription: result, AudioDuration: duration));
                return;
            }

            string? corrected = null;
            if (Corrector is { } corrector)
            {
                var full = target == DictationTarget.InsertWithCorrection;
                var language = settings.Dictation.Language == "auto" ? result.Language : settings.Dictation.Language;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    corrected = await corrector.CorrectAsync(raw, language, full, cts.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.Error(Category, "Korrektur fehlgeschlagen, Rohtext wird verwendet.", ex);
                }

                CorrectionMs = watch.ElapsedMilliseconds;
            }

            var final = corrected ?? raw;
            cts.Token.ThrowIfCancellationRequested();

            InsertOutcome? insert = null;
            long? recordingId;
            if (target == DictationTarget.Note)
            {
                recordingId = SafeSave(new DictationRecord(_startedUtc, audio, result, raw, corrected, final, target, false, CurrentModel(settings)), settings);
                _store.SaveNote(final, recordingId);
                Done(new DictationOutcome(DictationOutcomeKind.SavedAsNote, note ?? "Als Notiz gespeichert.", raw, final, result, null, duration));
                return;
            }

            var toInsert = settings.Output.AppendTrailingSpace ? final + " " : final;
            try
            {
                insert = await _output.InsertAsync(toInsert, settings.Output, cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Error(Category, "Einfügen fehlgeschlagen.", ex);
            }

            recordingId = SafeSave(new DictationRecord(_startedUtc, audio, result, raw, corrected, final, target, insert?.Inserted == true, CurrentModel(settings)), settings);
            var kind = insert?.Inserted == true ? DictationOutcomeKind.Inserted : DictationOutcomeKind.NotInserted;
            var message = insert?.Note ?? note ?? (kind == DictationOutcomeKind.Inserted ? "Eingefügt." : "Text konnte nicht eingefügt werden – er ist im Verlauf gespeichert.");
            Done(new DictationOutcome(kind, message, raw, final, result, insert, duration));
        }
        catch (OperationCanceledException)
        {
            Done(new DictationOutcome(DictationOutcomeKind.Cancelled, "Verarbeitung abgebrochen."));
        }
        catch (Exception ex)
        {
            _log.Error(Category, "Diktat fehlgeschlagen.", ex);
            Done(new DictationOutcome(DictationOutcomeKind.Failed, ex.Message));
        }
        finally
        {
            if (ReferenceEquals(_processingCts, cts)) _processingCts = null;
            cts.Dispose();
        }
    }

    private static string CurrentModel(AppSettings s) => s.Models.SelectedModelId;

    private long? SafeSave(DictationRecord record, AppSettings settings)
    {
        try
        {
            return _store.SaveRecording(record, settings);
        }
        catch (Exception ex)
        {
            _log.Error(Category, "Diktat konnte nicht im Verlauf gespeichert werden.", ex);
            return null;
        }
    }

    private void Done(DictationOutcome outcome)
    {
        SetState(DictationState.Idle, outcome.Message);
        Finish(outcome);
    }

    private void Finish(DictationOutcome outcome)
    {
        LastOutcome = outcome;
        _log.Info(Category, $"Ergebnis: {outcome.Kind}, Audio {outcome.AudioDuration.TotalSeconds:0.0} s, {outcome.FinalText?.Length ?? 0} Zeichen.");
        Completed?.Invoke(this, outcome);
    }

    private void SetState(DictationState state, string? message)
    {
        State = state;
        StatusChanged?.Invoke(this, new DictationStatus(state, _target, message));
    }

    private static string MicrophoneMessage(Exception ex) =>
        ex is InvalidOperationException ? ex.Message : $"Das Mikrofon konnte nicht gestartet werden: {ex.Message}";

    public void Dispose()
    {
        _processingCts?.Cancel();
        _session?.Dispose();
        _commands.Dispose();
    }
}
