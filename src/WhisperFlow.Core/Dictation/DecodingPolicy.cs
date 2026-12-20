using WhisperFlow.Core.Settings;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Core.Dictation;

/// <summary>
/// Dekodier-Einstellungen für Diktate. VORLÄUFIG – wird nach der Messreihe (docs/DIAGNOSE_SCHREIBWEISE.md) festgelegt.
/// </summary>
public static class DecodingPolicy
{
    public static DecodingOptions For(AppSettings settings) => new()
    {
        Language = settings.Dictation.Language,
        Prompt = StylePrompts.For(settings.Dictation.Language),
        Threads = settings.Models.CpuThreads
    };
}
