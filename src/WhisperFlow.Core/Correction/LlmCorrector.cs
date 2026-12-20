using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using WhisperFlow.Core.Logging;

namespace WhisperFlow.Core.Correction;

/// <summary>
/// Optionale LLM-Korrektur über einen lokal laufenden, OpenAI-kompatiblen Server (z. B. llama.cpp „llama-server“ oder Ollama).
/// Nur Adressen auf diesem PC (localhost/127.0.0.1/::1) sind erlaubt – nichts verlässt den Rechner.
/// </summary>
public sealed class LlmCorrector(HttpClient http, ILogger? logger = null)
{
    private readonly ILogger _log = logger ?? NullLogger.Instance;

    public static bool IsLocalEndpoint(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.IsLoopback;

    public static string SystemPrompt(string language) => language switch
    {
        "tr" => "Metindeki yalnızca büyük/küçük harf, noktalama ve dilbilgisi hatalarını düzelt. Kelime ekleme, silme, değiştirme veya çeviri yapma. Sadece düzeltilmiş metni döndür.",
        "en" => "Fix only capitalization, punctuation and grammar errors in the text. Do not add, remove, replace, reorder or translate words. Return only the corrected text.",
        _ => "Korrigiere im Text ausschließlich Groß- und Kleinschreibung, Zeichensetzung und Grammatikfehler. Füge keine Wörter hinzu, entferne keine, ersetze und übersetze nichts und formuliere nichts um. Gib nur den korrigierten Text zurück."
    };

    /// <returns>Korrigierter Text oder null bei Fehler/Zeitüberschreitung.</returns>
    public async Task<string?> CorrectAsync(string text, string language, string endpoint, string model, TimeSpan timeout, CancellationToken ct)
    {
        if (!IsLocalEndpoint(endpoint))
        {
            _log.Warn("Korrektur", "LLM-Adresse ist nicht lokal und wird nicht verwendet.");
            return null;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            var request = new ChatRequest(string.IsNullOrWhiteSpace(model) ? "local" : model,
                [new ChatMessage("system", SystemPrompt(language)), new ChatMessage("user", text)], 0, false);
            using var response = await http.PostAsJsonAsync(endpoint, request, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _log.Warn("Korrektur", $"LLM-Server antwortet mit {(int)response.StatusCode}.");
                return null;
            }

            var result = await response.Content.ReadFromJsonAsync<ChatResponse>(cancellationToken: cts.Token).ConfigureAwait(false);
            var content = result?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();
            return string.IsNullOrWhiteSpace(content) ? null : content.Trim('"', '„', '“');
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            _log.Warn("Korrektur", $"LLM-Korrektur nicht verfügbar: {ex.GetType().Name}.");
            return null;
        }
    }

    private sealed record ChatRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] ChatMessage[] Messages,
        [property: JsonPropertyName("temperature")] double Temperature,
        [property: JsonPropertyName("stream")] bool Stream);

    private sealed record ChatMessage([property: JsonPropertyName("role")] string Role, [property: JsonPropertyName("content")] string Content);

    private sealed record ChatResponse([property: JsonPropertyName("choices")] List<Choice>? Choices);

    private sealed record Choice([property: JsonPropertyName("message")] ChatMessage? Message);
}
