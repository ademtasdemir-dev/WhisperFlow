namespace WhisperFlow.Core.Settings;

public enum AppTheme { Dark, Light, System }

public enum RecordingMode { Toggle, PushToTalk }

public enum ProcessingMode { Fast, Correction }

public enum InsertMethod { ClipboardPaste, DirectTyping }

/// <summary>Was nach dem Einfügen in der Windows-Zwischenablage liegt. Geleert wird sie nie.</summary>
public enum ClipboardAfterInsert { RestorePrevious, KeepDictation }

public enum PreferredBackend { Auto, Vulkan, Cuda, Cpu }

public enum ModelUnloadPolicy { Never, AfterIdle, AfterEachTranscription }

public enum OverlayDesign { Bar, Capsule, RecordIcon, StopIcon, Speaker }

public enum OverlaySkin { WhisperFlow, Classic }

public enum OverlayThemeMode { FollowApp, Dark, Light }

public enum OverlayVisualization { Waveform, SpeakingHead }

public enum OverlaySize { Small, Medium, Large }

/// <summary>Auswahl für einen Rückmeldeton: selbst erzeugte dezente Töne oder eigene WAV-Datei.</summary>
public enum SoundChoice { Soft, DoubleTone, Chime, Click, Custom }

public enum SoundEvent { Start, Pause, Stop, Error, Cancel }

public sealed class SoundEventSettings
{
    public bool Enabled { get; set; } = true;
    public SoundChoice Sound { get; set; } = SoundChoice.Soft;
    /// <summary>Pfad einer eigenen WAV-Datei (nur bei <see cref="SoundChoice.Custom"/>).</summary>
    public string CustomFile { get; set; } = string.Empty;
}

public sealed class SoundSettings
{
    /// <summary>Lautstärke 0..1. Standard bewusst leise.</summary>
    public double Volume { get; set; } = 0.3;
    public SoundEventSettings Start { get; set; } = new();
    public SoundEventSettings Pause { get; set; } = new();
    public SoundEventSettings Stop { get; set; } = new();
    public SoundEventSettings Error { get; set; } = new() { Sound = SoundChoice.DoubleTone };
    /// <summary>Abbruch-Ton war nicht beauftragt: Standard AUS.</summary>
    public SoundEventSettings Cancel { get; set; } = new() { Enabled = false };

    public SoundEventSettings For(SoundEvent e) => e switch
    {
        SoundEvent.Start => Start,
        SoundEvent.Pause => Pause,
        SoundEvent.Stop => Stop,
        SoundEvent.Error => Error,
        _ => Cancel
    };
}

public enum HotkeyAction
{
    ToggleRecording,
    PauseResume,
    Cancel,
    DictateWithCorrection,
    QuickNote
}

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8
}

public sealed class HotkeyBinding
{
    public HotkeyAction Action { get; set; }
    public HotkeyModifiers Modifiers { get; set; }
    /// <summary>Windows Virtual-Key-Code (z. B. 0x78 = F9). 0 = nicht belegt.</summary>
    public int VirtualKey { get; set; }
    public bool Enabled { get; set; } = true;
}

public sealed class GeneralSettings
{
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public bool StartWithWindows { get; set; }
    public bool StartMinimizedToTray { get; set; } = true;
    /// <summary>Schließen des Fensters blendet es nur aus; Beenden über das Tray-Menü.</summary>
    public bool CloseToTray { get; set; } = true;
    /// <summary>Hauptschalter für alle Rückmeldetöne; Einzelheiten in <see cref="Sounds"/>.</summary>
    public bool PlayFeedbackSounds { get; set; } = true;
    public SoundSettings Sounds { get; set; } = new();
    /// <summary>Hinweis-Blase beim Schließen mit X („läuft im Infobereich weiter“). Standard AUS (Nutzerwunsch).</summary>
    public bool ShowTrayHintOnClose { get; set; }
    /// <summary>Windows-Benachrichtigung bei Diktatfehlern. Standard AUS (nicht beauftragt).</summary>
    public bool ShowErrorNotifications { get; set; }
}

public sealed class DictationSettings
{
    public RecordingMode RecordingMode { get; set; } = RecordingMode.Toggle;
    public ProcessingMode ProcessingMode { get; set; } = ProcessingMode.Fast;
    /// <summary>"auto", "de", "tr" oder "en". Es wird nie übersetzt.</summary>
    public string Language { get; set; } = "de";
    /// <summary>Leer = Windows-Standardmikrofon.</summary>
    public string MicrophoneId { get; set; } = string.Empty;
    public int MinRecordingMs { get; set; } = 250;
    public double SilenceRmsThreshold { get; set; } = 0.006;
}

public sealed class ModelSettings
{
    /// <summary>Leer = noch kein Modell gewählt (Erststart-Assistent).</summary>
    public string SelectedModelId { get; set; } = string.Empty;
    public PreferredBackend PreferredBackend { get; set; } = PreferredBackend.Auto;
    public ModelUnloadPolicy UnloadPolicy { get; set; } = ModelUnloadPolicy.AfterIdle;
    public int UnloadAfterMinutes { get; set; } = 10;
    public int CpuThreads { get; set; }
}

public sealed class OutputSettings
{
    public InsertMethod InsertMethod { get; set; } = InsertMethod.ClipboardPaste;
    public ClipboardAfterInsert ClipboardAfterInsert { get; set; } = ClipboardAfterInsert.RestorePrevious;
    public int ClipboardRestoreDelayMs { get; set; } = 250;
    public bool AppendTrailingSpace { get; set; } = true;
    public bool PreviewBeforeInsert { get; set; }
}

/// <summary>Gespeicherte Overlay-Position, relativ zum Arbeitsbereich eines Monitors (0..1).</summary>
public sealed class OverlayPlacement
{
    public double RelativeX { get; set; }
    public double RelativeY { get; set; }
}

public sealed class OverlaySettings
{
    public bool Enabled { get; set; } = true;
    public OverlayDesign Design { get; set; } = OverlayDesign.Capsule;
    public OverlaySkin Skin { get; set; } = OverlaySkin.WhisperFlow;
    public OverlayThemeMode ThemeMode { get; set; } = OverlayThemeMode.Dark;
    public OverlayVisualization Visualization { get; set; } = OverlayVisualization.Waveform;
    public OverlaySize Size { get; set; } = OverlaySize.Medium;
    public double Opacity { get; set; } = 0.9;
    public bool ShowLogo { get; set; } = true;
    /// <summary>Overlay auch im Leerlauf („Bereit“) zeigen. Standard: nur während eines Diktats.</summary>
    public bool ShowWhenIdle { get; set; }
    /// <summary>Fehlermeldung im Overlay auch dann zeigen, wenn das Overlay ausgeschaltet ist. Standard AUS.</summary>
    public bool ShowErrorsWhenDisabled { get; set; }
    private Dictionary<string, OverlayPlacement> _placements = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Position pro Monitor (Schlüssel = Gerätename des Monitors, Groß-/Kleinschreibung egal).</summary>
    public Dictionary<string, OverlayPlacement> Placements
    {
        get => _placements;
        // Auch nach dem JSON-Lesen bleibt der Vergleich unabhängig von Groß-/Kleinschreibung.
        set
        {
            if (value is null || value.Comparer == StringComparer.OrdinalIgnoreCase)
            {
                _placements = value!; // null wird vom SettingsNormalizer ersetzt
                return;
            }

            var copy = new Dictionary<string, OverlayPlacement>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, placement) in value)
            {
                copy[key] = placement; // bei Schlüsseln, die sich nur in der Schreibweise unterscheiden: letzter gewinnt
            }

            _placements = copy;
        }
    }
}

public sealed class HistorySettings
{
    public bool SaveHistory { get; set; } = true;
    public bool SaveAudio { get; set; } = true;
    /// <summary>Audiodateien werden nach so vielen Tagen gelöscht (0 = nie).</summary>
    public int AudioRetentionDays { get; set; } = 30;
}

public sealed class CorrectionSettings
{
    public bool RulesEnabled { get; set; } = true;
    public bool AddFinalPeriod { get; set; } = true;
    public bool LlmEnabled { get; set; }
    public string LlmModelId { get; set; } = string.Empty;
    /// <summary>OpenAI-kompatibler Endpunkt eines lokal laufenden Servers (nur localhost erlaubt). Standard: Ollama.</summary>
    public string LlmEndpoint { get; set; } = "http://127.0.0.1:11434/v1/chat/completions";
    public int LlmTimeoutSeconds { get; set; } = 15;
}

public sealed class SnippetSettings
{
    /// <summary>Auslösen von Textbausteinen per gesprochenem Kürzel. Standard AUS (Nutzerentscheidung).</summary>
    public bool VoiceTriggerEnabled { get; set; }
}

public sealed class StatisticsSettings
{
    /// <summary>Annahme für die geschätzte Zeitersparnis.</summary>
    public int TypingWordsPerMinute { get; set; } = 40;
}

public sealed class DiagnosticsSettings
{
    /// <summary>Speichert Whisper-Rohsegmente mit Dekodier-Metadaten (für die Groß-/Klein-Untersuchung).</summary>
    public bool SaveRawSegments { get; set; } = true;
    public bool VerboseLogging { get; set; }
}

/// <summary>Alle Einstellungen von WhisperFlow. Wird als JSON gespeichert.</summary>
public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public GeneralSettings General { get; set; } = new();
    public DictationSettings Dictation { get; set; } = new();
    public List<HotkeyBinding> Hotkeys { get; set; } = DefaultHotkeys();
    public ModelSettings Models { get; set; } = new();
    public OutputSettings Output { get; set; } = new();
    public OverlaySettings Overlay { get; set; } = new();
    public HistorySettings History { get; set; } = new();
    public CorrectionSettings Correction { get; set; } = new();
    public SnippetSettings Snippets { get; set; } = new();
    public StatisticsSettings Statistics { get; set; } = new();
    public DiagnosticsSettings Diagnostics { get; set; } = new();

    public const int VkF9 = 0x78;
    public const int VkEscape = 0x1B;
    public const int VkN = 0x4E;

    public static List<HotkeyBinding> DefaultHotkeys() =>
    [
        new() { Action = HotkeyAction.ToggleRecording, Modifiers = HotkeyModifiers.None, VirtualKey = VkF9 },
        new() { Action = HotkeyAction.PauseResume, Modifiers = HotkeyModifiers.Shift, VirtualKey = VkF9 },
        new() { Action = HotkeyAction.Cancel, Modifiers = HotkeyModifiers.None, VirtualKey = VkEscape },
        new() { Action = HotkeyAction.DictateWithCorrection, Modifiers = HotkeyModifiers.Control, VirtualKey = VkF9 },
        new() { Action = HotkeyAction.QuickNote, Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift, VirtualKey = VkN }
    ];

    public HotkeyBinding? GetHotkey(HotkeyAction action) => Hotkeys.FirstOrDefault(h => h.Action == action);
}
