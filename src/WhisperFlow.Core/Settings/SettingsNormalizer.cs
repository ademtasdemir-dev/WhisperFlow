namespace WhisperFlow.Core.Settings;

/// <summary>Bringt Einstellungen in einen gültigen Zustand (Grenzen, fehlende Teile, Duplikate).</summary>
public static class SettingsNormalizer
{
    public static readonly IReadOnlySet<string> SupportedLanguages =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "auto", "de", "tr", "en" };

    public const double MinOverlayOpacity = 0.2;
    public const double MaxOverlayOpacity = 1.0;

    /// <summary>Korrigiert die Werte in-place und gibt die Anzahl der Korrekturen zurück.</summary>
    public static int Normalize(AppSettings s)
    {
        var fixes = 0;

        s.General ??= Fix(new GeneralSettings(), ref fixes);
        s.Dictation ??= Fix(new DictationSettings(), ref fixes);
        s.Models ??= Fix(new ModelSettings(), ref fixes);
        s.Output ??= Fix(new OutputSettings(), ref fixes);
        s.Overlay ??= Fix(new OverlaySettings(), ref fixes);
        s.History ??= Fix(new HistorySettings(), ref fixes);
        s.Correction ??= Fix(new CorrectionSettings(), ref fixes);
        s.Snippets ??= Fix(new SnippetSettings(), ref fixes);
        s.Statistics ??= Fix(new StatisticsSettings(), ref fixes);
        s.Diagnostics ??= Fix(new DiagnosticsSettings(), ref fixes);

        // Diktat
        var lang = (s.Dictation.Language ?? string.Empty).Trim().ToLowerInvariant();
        if (!SupportedLanguages.Contains(lang))
        {
            lang = "de";
            fixes++;
        }

        if (lang != s.Dictation.Language)
        {
            s.Dictation.Language = lang;
            fixes++;
        }
        s.Dictation.MicrophoneId ??= Fix(string.Empty, ref fixes);
        s.Dictation.MinRecordingMs = Clamp(s.Dictation.MinRecordingMs, 100, 3000, ref fixes);
        s.Dictation.SilenceRmsThreshold = Clamp(s.Dictation.SilenceRmsThreshold, 0.0, 0.2, 0.006, ref fixes);

        // Modelle
        s.Models.SelectedModelId = (s.Models.SelectedModelId ?? Fix(string.Empty, ref fixes)).Trim();
        s.Models.UnloadAfterMinutes = Clamp(s.Models.UnloadAfterMinutes, 1, 240, ref fixes);
        s.Models.CpuThreads = Clamp(s.Models.CpuThreads, 0, Math.Max(1, Environment.ProcessorCount), ref fixes);

        // Ausgabe
        s.Output.ClipboardRestoreDelayMs = Clamp(s.Output.ClipboardRestoreDelayMs, 50, 2000, ref fixes);

        // Overlay
        s.General.Sounds ??= Fix(new SoundSettings(), ref fixes);
        var snd = s.General.Sounds;
        snd.Start ??= Fix(new SoundEventSettings(), ref fixes);
        snd.Pause ??= Fix(new SoundEventSettings(), ref fixes);
        snd.Stop ??= Fix(new SoundEventSettings(), ref fixes);
        snd.Error ??= Fix(new SoundEventSettings { Sound = SoundChoice.DoubleTone }, ref fixes);
        snd.Cancel ??= Fix(new SoundEventSettings { Enabled = false }, ref fixes);
        snd.Volume = Clamp(snd.Volume, 0, 1, 0.3, ref fixes);
        foreach (var ev in Enum.GetValues<SoundEvent>())
        {
            var es = snd.For(ev);
            es.CustomFile ??= string.Empty;
            if (!Enum.IsDefined(es.Sound) || (es.Sound == SoundChoice.Custom && es.CustomFile.Length == 0)) { es.Sound = SoundChoice.Soft; fixes++; }
        }

        if (!Enum.IsDefined(s.Overlay.Design)) { s.Overlay.Design = OverlayDesign.Capsule; fixes++; }
        if (!Enum.IsDefined(s.Overlay.Skin)) { s.Overlay.Skin = OverlaySkin.WhisperFlow; fixes++; }
        if (!Enum.IsDefined(s.Overlay.ThemeMode)) { s.Overlay.ThemeMode = OverlayThemeMode.Dark; fixes++; }
        if (!Enum.IsDefined(s.Overlay.Visualization)) { s.Overlay.Visualization = OverlayVisualization.Waveform; fixes++; }
        if (!Enum.IsDefined(s.Overlay.Size)) { s.Overlay.Size = OverlaySize.Medium; fixes++; }
        s.Overlay.Opacity = Clamp(s.Overlay.Opacity, MinOverlayOpacity, MaxOverlayOpacity, 0.9, ref fixes);
        var placements = new Dictionary<string, OverlayPlacement>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in s.Overlay.Placements ?? [])
        {
            if (string.IsNullOrWhiteSpace(key) || value is null
                || !double.IsFinite(value.RelativeX) || !double.IsFinite(value.RelativeY))
            {
                fixes++;
                continue;
            }

            var x = Math.Clamp(value.RelativeX, 0, 1);
            var y = Math.Clamp(value.RelativeY, 0, 1);
            if (x != value.RelativeX || y != value.RelativeY) fixes++;
            placements[key] = new OverlayPlacement { RelativeX = x, RelativeY = y };
        }

        s.Overlay.Placements = placements;

        // Verlauf / Statistik / Korrektur
        s.History.AudioRetentionDays = Clamp(s.History.AudioRetentionDays, 0, 3650, ref fixes);
        s.Statistics.TypingWordsPerMinute = Clamp(s.Statistics.TypingWordsPerMinute, 5, 200, ref fixes);
        s.Correction.LlmModelId = (s.Correction.LlmModelId ?? Fix(string.Empty, ref fixes)).Trim();

        fixes += NormalizeHotkeys(s);
        return fixes;
    }

    /// <summary>
    /// Je Aktion genau eine Belegung; fehlende Aktionen erhalten den Standard.
    /// Doppelt belegte Tastenkombinationen werden bei der späteren Aktion deaktiviert (VirtualKey = 0).
    /// </summary>
    private static int NormalizeHotkeys(AppSettings s)
    {
        var fixes = 0;
        var input = s.Hotkeys ?? [];
        if (s.Hotkeys is null) fixes++;

        var result = new List<HotkeyBinding>();
        var defaults = AppSettings.DefaultHotkeys();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var candidates = input.Where(h => h is not null && h.Action == action).ToList();
            if (candidates.Count > 1) fixes += candidates.Count - 1;

            var binding = candidates.FirstOrDefault();
            if (binding is null)
            {
                binding = defaults.First(d => d.Action == action);
                fixes++;
            }

            if (binding.VirtualKey is < 0 or > 0xFE)
            {
                binding.VirtualKey = 0;
                fixes++;
            }

            result.Add(binding);
        }

        var seen = new HashSet<(HotkeyModifiers, int)>();
        foreach (var binding in result)
        {
            if (binding.VirtualKey == 0 || !binding.Enabled)
            {
                continue;
            }

            if (!seen.Add((binding.Modifiers, binding.VirtualKey)))
            {
                binding.VirtualKey = 0;
                fixes++;
            }
        }

        s.Hotkeys = result;
        return fixes;
    }

    private static T Fix<T>(T value, ref int fixes)
    {
        fixes++;
        return value;
    }

    private static int Clamp(int value, int min, int max, ref int fixes)
    {
        var clamped = Math.Clamp(value, min, max);
        if (clamped != value) fixes++;
        return clamped;
    }

    private static double Clamp(double value, double min, double max, double fallback, ref int fixes)
    {
        if (!double.IsFinite(value))
        {
            fixes++;
            return fallback;
        }

        var clamped = Math.Clamp(value, min, max);
        if (clamped != value) fixes++;
        return clamped;
    }
}
