using WhisperFlow.Core.Settings;

namespace WhisperFlow.Core.Input;

/// <param name="TimeMs">Zeitstempel der Taste in ms (Windows-Ereigniszeit).</param>
/// <param name="ActualModifiers">Vom Hook gemessener Modifikatorzustand (GetAsyncKeyState). Ist er gesetzt, hat er Vorrang
/// vor dem intern verfolgten Zustand – so bleiben keine Modifikatoren „hängen“, wenn ein Loslassen verpasst wurde.</param>
public readonly record struct KeyEvent(int VirtualKey, bool IsDown, bool IsInjected, uint TimeMs = 0, HotkeyModifiers? ActualModifiers = null);

public enum HotkeyPhase { Pressed, Released }

public readonly record struct HotkeyHit(HotkeyAction Action, HotkeyPhase Phase);

public readonly record struct MatchResult(HotkeyHit? Hit, bool Swallow)
{
    public static readonly MatchResult PassThrough = new(null, false);
}

/// <summary>
/// Reine Tastenlogik (ohne Windows-Aufrufe, dadurch testbar). Verfolgt die Modifikatortasten,
/// erkennt Bindungen beim Drücken, ignoriert Tastenwiederholung und künstlich erzeugte Eingaben
/// und entscheidet, ob eine Taste an andere Programme weitergereicht wird.
/// </summary>
public sealed class HotkeyMatcher
{
    private readonly object _lock = new();
    private readonly Func<HotkeyAction, bool> _isApplicable;
    private IReadOnlyList<HotkeyBinding> _bindings;
    private HotkeyModifiers _modifiers;
    private readonly Dictionary<int, (HotkeyAction? Action, uint LastMs)> _heldKeys = new();

    /// <summary>Kommt für eine gehaltene Taste länger als so viele ms kein Ereignis, gilt ein neues Drücken als neuer Tastendruck
    /// (Schutz, falls das Loslassen verpasst wurde, z. B. durch UAC-Dialog oder Sperrbildschirm).</summary>
    public const uint StaleHoldMs = 1500;

    /// <param name="isApplicable">Ob eine Aktion gerade sinnvoll ist (z. B. Abbruch nur während Aufnahme/Verarbeitung).
    /// Nicht anwendbare Tasten werden normal an das aktive Programm weitergegeben.</param>
    public HotkeyMatcher(IEnumerable<HotkeyBinding> bindings, Func<HotkeyAction, bool>? isApplicable = null)
    {
        _bindings = bindings.ToList();
        _isApplicable = isApplicable ?? (_ => true);
    }

    public void UpdateBindings(IEnumerable<HotkeyBinding> bindings)
    {
        lock (_lock) _bindings = bindings.ToList();
    }

    public HotkeyModifiers CurrentModifiers
    {
        get { lock (_lock) return _modifiers; }
    }

    public MatchResult Process(KeyEvent e)
    {
        lock (_lock)
        {
            if (e.IsInjected)
            {
                // Eigene SendInput-Eingaben (Strg+V) und die anderer Programme nie als Hotkey werten.
                return MatchResult.PassThrough;
            }

            var modifier = ModifierOf(e.VirtualKey);
            if (modifier != HotkeyModifiers.None)
            {
                _modifiers = e.IsDown ? _modifiers | modifier : _modifiers & ~modifier;
                return MatchResult.PassThrough;
            }

            if (e.IsDown)
            {
                if (_heldKeys.TryGetValue(e.VirtualKey, out var held) && unchecked(e.TimeMs - held.LastMs) < StaleHoldMs)
                {
                    // Tastenwiederholung: nicht erneut auslösen, aber gleich behandeln wie der erste Druck.
                    _heldKeys[e.VirtualKey] = (held.Action, e.TimeMs);
                    return new MatchResult(null, held.Action is not null);
                }

                var mods = e.ActualModifiers ?? _modifiers;
                var binding = _bindings.FirstOrDefault(b => b.Enabled && b.VirtualKey == e.VirtualKey && b.Modifiers == mods);
                if (binding is null || !_isApplicable(binding.Action))
                {
                    _heldKeys[e.VirtualKey] = (null, e.TimeMs);
                    return MatchResult.PassThrough;
                }

                _heldKeys[e.VirtualKey] = (binding.Action, e.TimeMs);
                return new MatchResult(new HotkeyHit(binding.Action, HotkeyPhase.Pressed), true);
            }

            if (_heldKeys.Remove(e.VirtualKey, out var released) && released.Action is { } a)
            {
                // Loslassen einer geschluckten Taste ebenfalls schlucken (für Push-to-Talk wichtig).
                return new MatchResult(new HotkeyHit(a, HotkeyPhase.Released), true);
            }

            return MatchResult.PassThrough;
        }
    }

    /// <summary>Zustand zurücksetzen (z. B. nach Sperrbildschirm, wenn Tasten-Loslassen verpasst wurde).</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _modifiers = HotkeyModifiers.None;
            _heldKeys.Clear();
        }
    }

    public static HotkeyModifiers ModifierOf(int vk) => vk switch
    {
        0x10 or 0xA0 or 0xA1 => HotkeyModifiers.Shift,
        0x11 or 0xA2 or 0xA3 => HotkeyModifiers.Control,
        0x12 or 0xA4 or 0xA5 => HotkeyModifiers.Alt,
        0x5B or 0x5C => HotkeyModifiers.Win,
        _ => HotkeyModifiers.None
    };
}

public sealed record HotkeyIssue(HotkeyAction Action, string Message, bool IsError);

/// <summary>Prüft Hotkey-Belegungen auf Fehler und riskante Kombinationen.</summary>
public static class HotkeyValidator
{
    private static readonly (HotkeyModifiers Mods, int Vk, string What)[] Reserved =
    [
        (HotkeyModifiers.Control, 0x43, "Kopieren (Strg+C)"),
        (HotkeyModifiers.Control, 0x56, "Einfügen (Strg+V)"),
        (HotkeyModifiers.Control, 0x58, "Ausschneiden (Strg+X)"),
        (HotkeyModifiers.Control, 0x5A, "Rückgängig (Strg+Z)"),
        (HotkeyModifiers.Control, 0x41, "Alles markieren (Strg+A)"),
        (HotkeyModifiers.Alt, 0x73, "Fenster schließen (Alt+F4)"),
        (HotkeyModifiers.Alt, 0x09, "Fensterwechsel (Alt+Tab)"),
        (HotkeyModifiers.Win, 0x4C, "Sperren (Win+L)"),
    ];

    public static IReadOnlyList<HotkeyIssue> Validate(IEnumerable<HotkeyBinding> bindings)
    {
        var issues = new List<HotkeyIssue>();
        var seen = new Dictionary<(HotkeyModifiers, int), HotkeyAction>();
        foreach (var b in bindings.Where(b => b.Enabled))
        {
            if (b.VirtualKey == 0)
            {
                issues.Add(new HotkeyIssue(b.Action, "Keine Taste belegt.", false));
                continue;
            }

            if (HotkeyMatcher.ModifierOf(b.VirtualKey) != HotkeyModifiers.None)
            {
                issues.Add(new HotkeyIssue(b.Action, "Eine Modifikatortaste allein kann kein Hotkey sein.", true));
                continue;
            }

            if (seen.TryGetValue((b.Modifiers, b.VirtualKey), out var other))
            {
                issues.Add(new HotkeyIssue(b.Action, $"Gleiche Taste wie „{other}“.", true));
            }
            else
            {
                seen[(b.Modifiers, b.VirtualKey)] = b.Action;
            }

            foreach (var r in Reserved.Where(r => r.Mods == b.Modifiers && r.Vk == b.VirtualKey))
            {
                issues.Add(new HotkeyIssue(b.Action, $"Überdeckt die Windows-Funktion {r.What}.", true));
            }

            if (b.Modifiers == HotkeyModifiers.None && b.VirtualKey is >= 0x30 and <= 0x5A && b.Action != HotkeyAction.Cancel)
            {
                issues.Add(new HotkeyIssue(b.Action, "Eine Buchstaben- oder Zifferntaste ohne Strg/Alt/Umschalt stört beim Schreiben.", false));
            }
        }

        return issues;
    }

    public static string Describe(HotkeyBinding b)
    {
        if (b.VirtualKey == 0) return "–";
        var parts = new List<string>();
        if (b.Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Strg");
        if (b.Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (b.Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Umschalt");
        if (b.Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(KeyName(b.VirtualKey));
        return string.Join("+", parts);
    }

    public static string KeyName(int vk) => vk switch
    {
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        0x1B => "Esc",
        0x20 => "Leertaste",
        0x0D => "Eingabe",
        0x09 => "Tab",
        0x13 => "Pause",
        0x91 => "Rollen",
        0x2D => "Einfg",
        0x24 => "Pos1",
        0x23 => "Ende",
        0x21 => "Bild auf",
        0x22 => "Bild ab",
        _ => $"Taste 0x{vk:X2}"
    };
}
