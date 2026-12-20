using WhisperFlow.Core.Logging;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Hardware;
using WhisperFlow.Core.Input;
using WhisperFlow.Core.Models;
using WhisperFlow.Core.Output;
using WhisperFlow.Core.Settings;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.App.Runtime;

/// <summary>
/// Verbindet die Bausteine der Diktierfunktion in der laufenden App: Hardware-Erkennung, Modellverwaltung,
/// globale Hotkeys, Aufnahme, Spracherkennung und Einfügen.
/// </summary>
public sealed class DictationRuntime : IDisposable
{
    private const string Category = "Laufzeit";
    private readonly AppServices _services;
    private readonly HotkeyMatcher _matcher;
    private readonly HttpClient _http;
    private KeyboardHook? _hook;
    private bool _disposed;

    public DictationRuntime(AppServices services)
    {
        _services = services;
        var settings = services.Settings.Current;
        Store = new ModelStore(services.Paths.ModelsDirectory, services.Log);
        Engine = new WhisperEngine(services.Log);
        Models = new ModelManager(Engine, Store, settings.Models, new VramMonitor(), TimeProvider.System, services.Log);
        Inserter = new TextInserter(new Win32Clipboard(), new Win32KeyboardSender(), services.Log);
        var dictationStore = new DictationStore(new RecordingRepository(services.Database), services.Paths.AudioDirectory, services.Log);
        Dictation = new DictationController(
            () => new WasapiAudioSource(_services.Settings.Current.Dictation.MicrophoneId, _services.Log),
            Models, Inserter, dictationStore, () => _services.Settings.Current, services.Log);
        _matcher = new HotkeyMatcher(settings.Hotkeys, a => !HotkeysSuspended && Dictation.IsApplicable(a));
        _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"WhisperFlow/{AppInfo.Version}");
        Downloader = new ModelDownloader(_http, services.Log);
        Dictionary = new DictionaryRepository(services.Database);
        Corrector = new Core.Correction.TextCorrector(() => _services.Settings.Current, () => Dictionary.All(),
            new Core.Correction.LlmCorrector(_http, services.Log), services.Log, spoken =>
            {
                var snippets = new SnippetRepository(services.Database);
                if (snippets.FindByTrigger(spoken) is not { } s) return null;
                snippets.MarkUsed(s.Id);
                return s.Body;
            });
        Dictation.Corrector = Corrector;

        Dictation.StatusChanged += (_, s) => Sounds.OnStatus(s, _services.Settings.Current.General.PlayFeedbackSounds);
        Dictation.Completed += (_, o) => Sounds.OnOutcome(o, _services.Settings.Current.General.PlayFeedbackSounds);
        services.Settings.Changed += OnSettingsChanged;
        DictationStorePurge = dictationStore;
    }

    public ModelStore Store { get; }
    public WhisperEngine Engine { get; }
    public ModelManager Models { get; }
    public TextInserter Inserter { get; }
    public DictationController Dictation { get; }
    public ModelDownloader Downloader { get; }
    public DictionaryRepository Dictionary { get; }
    public Core.Correction.TextCorrector Corrector { get; }
    public FeedbackSounds Sounds { get; } = new();
    private DictationStore DictationStorePurge { get; }

    public HardwareInfo? Hardware { get; private set; }
    public BackendAvailability? Backends { get; private set; }
    public ModelRecommendation? Recommendation { get; private set; }
    public string? HotkeyError { get; private set; }

    /// <summary>Läuft gerade die alte Diktier-App (gleiche Taste F9)?</summary>
    public bool OtherDictationAppRunning { get; private set; }

    /// <summary>Hardware und Backends sind ermittelt.</summary>
    public event EventHandler? HardwareReady;

    /// <summary>Während der Tasteneingabe im Hotkey-Editor: globale Tasten lösen nichts aus und gehen an das Fenster.</summary>
    public bool HotkeysSuspended
    {
        get => Volatile.Read(ref _hotkeysSuspended);
        set => Volatile.Write(ref _hotkeysSuspended, value);
    }

    private bool _hotkeysSuspended;

    public void Start()
    {
        try
        {
            _hook = new KeyboardHook(_matcher, OnHotkey, _services.Log);
            _hook.Start();
        }
        catch (InvalidOperationException ex)
        {
            HotkeyError = ex.Message;
            _services.Log.Error(Category, "Hotkeys nicht verfügbar.", ex);
        }

        OtherDictationAppRunning = DetectOtherDictationApp();
        if (OtherDictationAppRunning)
        {
            _services.Log.Warn(Category, "Eine andere Diktier-App läuft (Prozess „Sohbet“). Beide reagieren auf F9.");
        }

        _ = Task.Run(async () =>
        {
            try
            {
                DetectHardware();
                var removed = DictationStorePurge.PurgeOldAudio(_services.Settings.Current.History.AudioRetentionDays, DateTimeOffset.UtcNow);
                if (removed > 0) _services.Log.Info(Category, $"{removed} alte Audiodateien gelöscht (Aufbewahrungsfrist).");
                if (_services.Settings.Current.Models.UnloadPolicy == ModelUnloadPolicy.Never)
                {
                    await Models.TryLoadAsync().ConfigureAwait(false); // „Nie entladen“: gleich beim Start laden
                }
            }
            catch (Exception ex)
            {
                _services.Log.Error(Category, "Start im Hintergrund fehlgeschlagen.", ex);
            }
        });
    }

    private void DetectHardware()
    {
        Hardware = new HardwareDetector(_services.Log).Detect();
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "WhisperFlow.exe");
        Backends = BackendProbe.ProbeAll(exe, App.ProbeArgument, TimeSpan.FromSeconds(20));
        _services.Log.Info(Category, $"Backends: Vulkan {(Backends.VulkanUsable ? "ja" : "nein")} ({Backends.VulkanDetail}); CPU {(Backends.CpuUsable ? "ja" : "nein")}.");
        Recommendation = ModelRecommender.Recommend(Hardware, Backends);
        HardwareReady?.Invoke(this, EventArgs.Empty);
    }

    private void OnHotkey(HotkeyHit hit)
    {
        var settings = _services.Settings.Current;
        var pushToTalk = settings.Dictation.RecordingMode == RecordingMode.PushToTalk;
        var correctionDefault = settings.Dictation.ProcessingMode == ProcessingMode.Correction;
        var mainTarget = correctionDefault ? DictationTarget.InsertWithCorrection : DictationTarget.Insert;

        Task task = (hit.Action, hit.Phase) switch
        {
            (HotkeyAction.ToggleRecording, HotkeyPhase.Pressed) => pushToTalk ? Dictation.PushToTalkDownAsync(mainTarget) : Dictation.ToggleAsync(mainTarget),
            (HotkeyAction.ToggleRecording, HotkeyPhase.Released) when pushToTalk => Dictation.PushToTalkUpAsync(),
            (HotkeyAction.DictateWithCorrection, HotkeyPhase.Pressed) => Dictation.ToggleAsync(DictationTarget.InsertWithCorrection),
            (HotkeyAction.QuickNote, HotkeyPhase.Pressed) => Dictation.ToggleAsync(DictationTarget.Note),
            (HotkeyAction.PauseResume, HotkeyPhase.Pressed) => Dictation.PauseResumeAsync(),
            (HotkeyAction.Cancel, HotkeyPhase.Pressed) => Dictation.CancelAsync(),
            _ => Task.CompletedTask
        };
        task.ContinueWith(t => _services.Log.Error(Category, "Hotkey-Aktion fehlgeschlagen.", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        _matcher.UpdateBindings(settings.Hotkeys);
        Models.UpdateSettings(settings.Models);
    }

    public async Task DownloadModelAsync(ModelEntry entry, IProgress<DownloadProgress> progress, CancellationToken ct)
    {
        await Downloader.DownloadAsync(entry.DownloadUri, Store.PathFor(entry), entry.SizeBytes, entry.Sha256, progress, ct).ConfigureAwait(false);
        _services.Log.Info(Category, $"Modell {entry.Id} heruntergeladen und geprüft.");
    }

    private static bool DetectOtherDictationApp()
    {
        // Nur der Prozessname wird geprüft – keine Daten der anderen App werden gelesen.
        var processes = Process.GetProcessesByName("Sohbet");
        foreach (var p in processes) p.Dispose();
        return processes.Length > 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _services.Settings.Changed -= OnSettingsChanged;
        _hook?.Dispose();
        Dictation.Dispose();
        Models.Dispose();
        _http.Dispose();
        Sounds.Dispose();
    }
}
