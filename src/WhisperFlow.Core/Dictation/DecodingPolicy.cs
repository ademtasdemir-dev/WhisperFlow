using WhisperFlow.Core.Settings;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Core.Dictation;

/// <summary>
/// Dekodier-Einstellungen für Diktate – festgelegt nach der Messreihe in docs/DIAGNOSE_SCHREIBWEISE.md.
/// <list type="bullet">
/// <item>Immer: feste Sprache (Einstellung), Greedy, Temperatur-Fallback an (whisper.cpp-Standard, Schutz vor
/// Wiederholungsschleifen bei echtem Audio). Beam 5 kostete 40 % mehr Zeit ohne messbaren Gewinn.</item>
/// <item>Große Modelle (Large V3/Turbo): kein Stil-Prompt. Schreibweise war in allen Messungen fehlerfrei; der Prompt
/// verschlechterte die Worterkennung bei verrauschten Kurzdiktaten (11,8 % statt 9,7 % WER).</item>
/// <item>Kleine Modelle (tiny, base, small): Stil-Prompt. Bei tiny mit Rauschen senkte er klein geschriebene
/// Satzanfänge von 2,3 % auf 0 % ohne schlechtere Worterkennung. Gemessen an tiny, für base/small übernommen.</item>
/// </list>
/// </summary>
public static class DecodingPolicy
{
    private static readonly HashSet<string> SmallModels = new(StringComparer.OrdinalIgnoreCase) { "tiny", "base", "small" };

    public static bool UsesStylePrompt(string modelId) => SmallModels.Contains(modelId);

    public static DecodingOptions For(AppSettings settings) => new()
    {
        Language = settings.Dictation.Language,
        Prompt = UsesStylePrompt(settings.Models.SelectedModelId) ? StylePrompts.For(settings.Dictation.Language) : null,
        TemperatureFallback = true,
        BeamSize = 0,
        Threads = settings.Models.CpuThreads
    };
}
