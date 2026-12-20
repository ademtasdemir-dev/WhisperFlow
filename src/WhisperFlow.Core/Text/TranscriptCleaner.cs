using System.Text.RegularExpressions;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Core.Text;

/// <summary>
/// Entfernt typische Whisper-Artefakte, ohne Wörter oder Schreibweise zu ändern.
/// Anders als die alte App wird ein echtes „Vielen Dank.“ nicht verworfen: Floskeln, die Whisper bei Stille
/// erfindet, werden nur entfernt, wenn Whisper selbst die Aufnahme als sehr wahrscheinlich sprachfrei einstuft.
/// </summary>
public static partial class TranscriptCleaner
{
    private static readonly string[] SilenceHallucinations =
    [
        "Vielen Dank.", "Vielen Dank fürs Zuschauen.", "Danke fürs Zuschauen.", "Untertitel der Amara.org-Community",
        "Untertitel im Auftrag des ZDF", "Thank you.", "Thanks for watching.", "Teşekkürler.", "İzlediğiniz için teşekkürler."
    ];

    public static string Clean(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var text = MarkerRegex().Replace(raw, " ");
        text = SpaceRegex().Replace(text, " ").Trim();
        text = SpaceBeforePunctuationRegex().Replace(text, "$1");
        return text;
    }

    /// <summary>Text des Diktats; leer, wenn nur eine typische Stille-Floskel bei sprachfreier Aufnahme erkannt wurde.</summary>
    public static string CleanResult(TranscriptionResult result, double noSpeechThreshold = 0.6)
    {
        var text = Clean(result.RawText);
        if (text.Length == 0) return text;

        var mostlySilence = result.Segments.Count > 0 && result.Segments.All(s => s.NoSpeechProbability >= noSpeechThreshold);
        if (mostlySilence && SilenceHallucinations.Any(h => string.Equals(h, text, StringComparison.OrdinalIgnoreCase)))
        {
            return string.Empty;
        }

        return text;
    }

    [GeneratedRegex(@"[\[\(](?:BLANK_AUDIO|SILENCE|STILLE|MUSIC|MUSIK|MÜZİK|NOISE|INAUDIBLE|APPLAUSE|LAUGHTER|Musik|Stille|Applaus|Lachen)[\]\)]", RegexOptions.IgnoreCase)]
    private static partial Regex MarkerRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRegex();

    [GeneratedRegex(@"\s+([,.!?;:])(?=\s|$)")]
    private static partial Regex SpaceBeforePunctuationRegex();
}
