using WhisperFlow.Core.Logging;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.Core.Output;

public sealed record InsertOutcome(InsertMethod MethodUsed, bool Inserted, bool ClipboardRestored, bool DictationLeftInClipboard, string? Note);

/// <summary>
/// Fügt Text in das aktive Programm ein. Regeln für die Zwischenablage:
/// <list type="bullet">
/// <item>Der vorherige Inhalt wird vorher vollständig gesichert und nach der Verzögerung wiederhergestellt (Einstellung).</item>
/// <item>Die Zwischenablage wird nie still geleert. War sie vorher leer, bleibt das Diktat darin.</item>
/// <item>Hat in der Zwischenzeit jemand anderes etwas kopiert, wird nichts überschrieben.</item>
/// <item>Ist der vorherige Inhalt zu groß zum Sichern, wird stattdessen direkt getippt – die Zwischenablage bleibt unberührt.</item>
/// </list>
/// </summary>
public sealed class TextInserter : Dictation.ITextOutput
{
    private const string Category = "Einfügen";
    public const long MaxSnapshotBytes = 64L * 1024 * 1024;

    private readonly IClipboardService _clipboard;
    private readonly IKeyboardSender _keyboard;
    private readonly ILogger _log;

    public TextInserter(IClipboardService clipboard, IKeyboardSender keyboard, ILogger? logger = null)
    {
        _clipboard = clipboard;
        _keyboard = keyboard;
        _log = logger ?? NullLogger.Instance;
    }

    /// <summary>Für Tests: Wartezeit nach dem Einfügen ersetzen.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    public async Task<InsertOutcome> InsertAsync(string text, OutputSettings settings, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new InsertOutcome(settings.InsertMethod, false, false, false, "Kein Text.");
        }

        if (!await _keyboard.WaitForModifiersReleasedAsync(TimeSpan.FromMilliseconds(1500), ct).ConfigureAwait(false))
        {
            _log.Warn(Category, "Modifikatortasten sind noch gedrückt, füge trotzdem ein.");
        }

        var target = _keyboard.GetForeground();
        if (target.LikelyElevated)
        {
            // Windows blockiert Eingaben in Programme mit Administratorrechten (UIPI). Text bereitlegen statt verlieren.
            _clipboard.SetText(text, temporary: false);
            _log.Warn(Category, $"Zielprogramm {target.ProcessName} läuft mit Administratorrechten, Text liegt in der Zwischenablage.");
            return new InsertOutcome(InsertMethod.ClipboardPaste, false, false, true,
                $"„{target.ProcessName}“ läuft als Administrator. Windows erlaubt dort kein automatisches Einfügen. Der Text liegt in der Zwischenablage – mit Strg+V einfügen.");
        }

        if (settings.InsertMethod == InsertMethod.DirectTyping)
        {
            _keyboard.TypeText(text);
            return new InsertOutcome(InsertMethod.DirectTyping, true, false, false, null);
        }

        if (settings.ClipboardAfterInsert == ClipboardAfterInsert.KeepDictation)
        {
            _clipboard.SetText(text, temporary: false);
            _keyboard.SendPaste();
            return new InsertOutcome(InsertMethod.ClipboardPaste, true, false, true, null);
        }

        var snapshot = _clipboard.Capture(MaxSnapshotBytes);
        if (!snapshot.IsComplete)
        {
            _log.Info(Category, $"Zwischenablage zu groß zum Sichern (> {MaxSnapshotBytes / 1_048_576} MB), tippe direkt.");
            _keyboard.TypeText(text);
            return new InsertOutcome(InsertMethod.DirectTyping, true, false, false,
                "Die Zwischenablage enthält sehr große Daten. Damit nichts verloren geht, wurde direkt getippt.");
        }

        var sequenceAfterSet = _clipboard.SetText(text, temporary: true);
        _keyboard.SendPaste();
        await Delay(TimeSpan.FromMilliseconds(settings.ClipboardRestoreDelayMs), ct).ConfigureAwait(false);

        if (snapshot.IsEmpty)
        {
            // Nie leeren: Das Diktat bleibt in der Zwischenablage.
            return new InsertOutcome(InsertMethod.ClipboardPaste, true, false, true, null);
        }

        if (_clipboard.SequenceNumber != sequenceAfterSet)
        {
            _log.Info(Category, "Zwischenablage wurde zwischendurch neu belegt, keine Wiederherstellung.");
            return new InsertOutcome(InsertMethod.ClipboardPaste, true, false, false,
                "Die Zwischenablage wurde zwischendurch neu belegt und deshalb nicht zurückgesetzt.");
        }

        _clipboard.Restore(snapshot);
        return new InsertOutcome(InsertMethod.ClipboardPaste, true, true, false, null);
    }
}
