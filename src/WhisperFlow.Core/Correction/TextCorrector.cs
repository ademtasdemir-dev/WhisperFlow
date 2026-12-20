using WhisperFlow.Core.Data;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Logging;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.Core.Correction;

/// <summary>
/// Nachbearbeitung eines Diktats. Schnellmodus: nur Wörterbuch (falls Einträge vorhanden).
/// Korrekturmodus: Regeln → optional LLM (mit Prüfregel) → Wörterbuch. Der Rohtext bleibt immer gespeichert.
/// </summary>
public sealed class TextCorrector(
    Func<AppSettings> settings,
    Func<IReadOnlyList<DictionaryEntry>> dictionary,
    LlmCorrector? llm,
    ILogger? logger = null,
    Func<string, string?>? snippetForTrigger = null)
    : ITextCorrector
{
    private readonly ILogger _log = logger ?? NullLogger.Instance;

    public string? LastLlmVerdict { get; private set; }

    public async Task<string?> CorrectAsync(string rawText, string language, bool fullCorrection, CancellationToken ct)
    {
        var s = settings();
        // Gesprochenes Kürzel eines Textbausteins (nur wenn eingeschaltet) → Baustein statt Diktat
        if (s.Snippets.VoiceTriggerEnabled && snippetForTrigger?.Invoke(rawText) is { } snippet) return snippet;
        var text = rawText;
        if (fullCorrection)
        {
            if (s.Correction.RulesEnabled) text = RuleCorrector.Apply(text, language, s.Correction.AddFinalPeriod);
            if (s.Correction.LlmEnabled && llm is not null)
            {
                var candidate = await llm.CorrectAsync(text, language, s.Correction.LlmEndpoint, s.Correction.LlmModelId,
                    TimeSpan.FromSeconds(Math.Clamp(s.Correction.LlmTimeoutSeconds, 2, 60)), ct).ConfigureAwait(false);
                if (candidate is not null)
                {
                    var verdict = ContentGuard.Check(text, candidate);
                    LastLlmVerdict = verdict.Accepted ? $"übernommen ({verdict.Reason})" : $"verworfen: {verdict.Reason}";
                    _log.Info("Korrektur", $"LLM-Ergebnis {LastLlmVerdict}.");
                    if (verdict.Accepted) text = s.Correction.RulesEnabled ? RuleCorrector.Apply(candidate, language, s.Correction.AddFinalPeriod) : candidate;
                }
                else
                {
                    LastLlmVerdict = "nicht erreichbar";
                }
            }
        }

        var entries = dictionary();
        if (entries.Count > 0) text = DictionaryApplier.Apply(text, entries, language);
        return string.Equals(text, rawText, StringComparison.Ordinal) ? null : text;
    }
}
