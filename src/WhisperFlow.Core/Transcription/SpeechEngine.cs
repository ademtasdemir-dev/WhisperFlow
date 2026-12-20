namespace WhisperFlow.Core.Transcription;

/// <summary>Dekodier-Einstellungen für einen Transkriptionsaufruf.</summary>
public sealed record DecodingOptions
{
    /// <summary>"auto", "de", "tr" oder "en". Es wird nie übersetzt.</summary>
    public string Language { get; init; } = "de";

    /// <summary>Stil-Vorgabe (Initial Prompt). null = keiner.</summary>
    public string? Prompt { get; init; }

    /// <summary>Prompt in jedes 30-s-Fenster übernehmen (whisper.cpp carry_initial_prompt).</summary>
    public bool CarryPrompt { get; init; }

    /// <summary>Temperatur-Fallback von whisper.cpp (bei unsicheren Fenstern zufälliges Sampling). Standard in whisper.cpp: an.</summary>
    public bool TemperatureFallback { get; init; } = true;

    /// <summary>0 = Greedy, sonst Beam-Search mit dieser Breite.</summary>
    public int BeamSize { get; init; }

    /// <summary>Kein Text des vorherigen 30-s-Fensters als Kontext für das nächste.</summary>
    public bool NoContext { get; init; }

    /// <summary>0 = automatisch.</summary>
    public int Threads { get; init; }
}

public sealed record TranscriptSegment(
    int Index,
    TimeSpan Start,
    TimeSpan End,
    string Text,
    string? Language,
    float Probability,
    float MinProbability,
    float NoSpeechProbability);

public sealed record TranscriptionResult(
    string RawText,
    IReadOnlyList<TranscriptSegment> Segments,
    string Language,
    long TranscriptionMs,
    string Backend);

public sealed record EngineLoadInfo(string ModelId, string Backend, bool UsesGpu, long LoadMs, string? FallbackReason);

/// <summary>Spracherkennung (austauschbar für Tests).</summary>
public interface ISpeechEngine : IDisposable
{
    bool IsLoaded { get; }
    EngineLoadInfo? Current { get; }
    EngineLoadInfo Load(string modelPath, string modelId, bool useGpu);
    void Unload();
    Task<TranscriptionResult> TranscribeAsync(float[] samples16kMono, DecodingOptions options, CancellationToken ct);
}

/// <summary>Stil-Vorgaben je Sprache: korrekt geschriebene Beispielsätze, die Whisper den Schreibstil zeigen.</summary>
public static class StylePrompts
{
    public const string German = "Hallo, hier ist mein Diktat. Die Rechtschreibung, die Groß- und Kleinschreibung sowie die Zeichensetzung sind korrekt.";
    public const string Turkish = "Merhaba, bu benim dikte metnim. Yazım, büyük ve küçük harfler ve noktalama işaretleri doğrudur.";
    public const string English = "Hello, this is my dictation. Spelling, capitalization and punctuation are correct.";

    /// <summary>Für "auto" bewusst kein Prompt: ein Prompt in einer Sprache würde die Spracherkennung beeinflussen.</summary>
    public static string? For(string language) => language switch
    {
        "de" => German,
        "tr" => Turkish,
        "en" => English,
        _ => null
    };
}
