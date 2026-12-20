using System.Text.RegularExpressions;
using WhisperFlow.Core.Data;

namespace WhisperFlow.Core.Correction;

/// <summary>Wendet das Wörterbuch an: Ersetzungen in Reihenfolge, danach Fachbegriffe mit fester Schreibweise.</summary>
public static class DictionaryApplier
{
    public static string Apply(string text, IEnumerable<DictionaryEntry> entries, string language)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var active = entries.Where(e => e.Enabled && (string.IsNullOrEmpty(e.Language) || e.Language == "auto" ||
                                                       string.Equals(e.Language, language, StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var e in active.Where(e => e.Kind == DictionaryKind.Replacement).OrderBy(e => e.Position))
        {
            text = BuildRegex(e).Replace(text, _ => e.Replacement ?? string.Empty);
        }

        foreach (var e in active.Where(e => e.Kind == DictionaryKind.Term))
        {
            // Fachbegriff: jede Schreibweise des Begriffs wird auf die hinterlegte vereinheitlicht.
            text = BuildRegex(e with { MatchCase = false }).Replace(text, _ => e.Pattern);
        }

        return text;
    }

    private static Regex BuildRegex(DictionaryEntry e)
    {
        var pattern = Regex.Escape(e.Pattern.Trim());
        if (e.WholeWord) pattern = $@"(?<![\p{{L}}\p{{N}}]){pattern}(?![\p{{L}}\p{{N}}])";
        var options = RegexOptions.CultureInvariant | (e.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        return new Regex(pattern, options, TimeSpan.FromMilliseconds(200));
    }
}
