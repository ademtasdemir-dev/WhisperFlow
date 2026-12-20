using System.Net.Http;
using System.Text;
using WhisperFlow.Core.Correction;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.Tests;

public class RuleCorrectorTests
{
    [Theory]
    [InlineData("de", "hallo zusammen. wir treffen uns morgen", "Hallo zusammen. Wir treffen uns morgen.")]
    [InlineData("de", "kommst du ?ja ,gern", "Kommst du? Ja, gern.")]
    [InlineData("de", "das kostet z. B. 3,50 euro", "Das kostet z. B. 3,50 euro.")]
    [InlineData("de", "am 3. mai ist frei", "Am 3. mai ist frei.")]
    [InlineData("de", "Schreib an max@example.de bitte", "Schreib an max@example.de bitte.")]
    [InlineData("en", "i think i can do it", "I think I can do it.")]
    [InlineData("tr", "istanbul çok güzel. izmir de öyle", "İstanbul çok güzel. İzmir de öyle.")]
    [InlineData("de", "ok", "Ok")]
    public void Regeln_aendern_nur_Schreibweise_und_Zeichensetzung(string lang, string input, string expected) =>
        Assert.Equal(expected, RuleCorrector.Apply(input, lang));

    [Fact]
    public void Inhalt_bleibt_wortgleich()
    {
        const string input = "die firma SAP und das iPhone von apple sind bekannt";
        var output = RuleCorrector.Apply(input, "de");
        Assert.True(ContentGuard.Check(input, output).Accepted);
        Assert.Contains("SAP", output);
        Assert.Contains("iPhone", output);
    }
}

public class ContentGuardTests
{
    [Theory]
    [InlineData("ich gehe mit dem Hund raus", "Ich gehe mit dem Hund raus.", true)]
    [InlineData("ich habe den Mann gesehen gestern", "Ich habe den Mann gestern gesehen.", false)] // umgestellt
    [InlineData("wir treffen uns morgen", "Wir sehen uns morgen.", false)]                          // Wort ersetzt
    [InlineData("wir treffen uns morgen", "We meet tomorrow.", false)]                               // übersetzt
    [InlineData("das ist gut", "Das ist wirklich sehr gut.", false)]                                 // Wörter ergänzt
    [InlineData("ich gebe es dem Kinder", "Ich gebe es den Kindern.", true)]                         // Grammatik-Endungen
    public void Prueft_inhaltliche_Aenderungen(string original, string candidate, bool accepted) =>
        Assert.Equal(accepted, ContentGuard.Check(original, candidate).Accepted);
}

public class DictionaryTests : IDisposable
{
    private readonly TestDirectory _dir = new();
    private readonly DictionaryRepository _repo;

    public DictionaryTests()
    {
        var db = new AppDatabase(_dir.File("d.db"));
        db.Migrate();
        _repo = new DictionaryRepository(db);
    }

    [Fact]
    public void Ersetzungen_in_Reihenfolge_und_Fachbegriffe()
    {
        _repo.Add(new DictionaryEntry(0, 0, DictionaryKind.Replacement, "mfg", "Mit freundlichen Grüßen", null, false, true, true));
        _repo.Add(new DictionaryEntry(0, 0, DictionaryKind.Replacement, "Grüßen", "Grüßen!", "tr", false, true, true)); // andere Sprache: aus
        _repo.Add(new DictionaryEntry(0, 0, DictionaryKind.Term, "WhisperFlow", null, null, false, true, true));
        _repo.Add(new DictionaryEntry(0, 0, DictionaryKind.Replacement, "test", "X", null, false, true, false)); // deaktiviert
        var text = DictionaryApplier.Apply("whisperflow ist toll, mfg. testen test", _repo.All(), "de");
        Assert.Equal("WhisperFlow ist toll, Mit freundlichen Grüßen. testen test", text);
    }

    [Fact]
    public void Reihenfolge_aendern_und_Export_Import()
    {
        var a = _repo.Add(new DictionaryEntry(0, 0, DictionaryKind.Replacement, "a", "b", null, false, true, true));
        var b = _repo.Add(new DictionaryEntry(0, 0, DictionaryKind.Replacement, "b", "c", null, false, true, true));
        Assert.Equal("c", DictionaryApplier.Apply("a", _repo.All(), "de"));
        _repo.Move(b, -1);
        Assert.Equal(b, _repo.All()[0].Id);
        Assert.Equal("b", DictionaryApplier.Apply("a", _repo.All(), "de"));

        var json = _repo.ExportJson();
        _repo.Delete(a);
        _repo.Delete(b);
        Assert.Equal(2, _repo.ImportJson(json));
        Assert.Equal(2, _repo.All().Count);
    }

    public void Dispose() => _dir.Dispose();
}

public class TextCorrectorTests
{
    private static AppSettings Settings(bool llm = false, string endpoint = "http://127.0.0.1:1/v1/chat/completions")
    {
        var s = new AppSettings();
        s.Correction.LlmEnabled = llm;
        s.Correction.LlmEndpoint = endpoint;
        s.Correction.LlmTimeoutSeconds = 5;
        return s;
    }

    [Fact]
    public async Task Schnellmodus_aendert_nichts_ohne_Woerterbuch()
    {
        var c = new TextCorrector(() => Settings(), () => [], null);
        Assert.Null(await c.CorrectAsync("hallo welt", "de", false, CancellationToken.None));
        Assert.Equal("Hallo welt", await c.CorrectAsync("hallo welt", "de", true, CancellationToken.None));
    }

    [Fact]
    public async Task LLM_Ergebnis_wird_nur_bei_unveraendertem_Inhalt_uebernommen()
    {
        using var http = new HttpClient();
        using var good = new LocalHttpServer(Reply("Ich habe den Hund gesehen."));
        var s = Settings(true, good.Uri.ToString());
        var c = new TextCorrector(() => s, () => [], new LlmCorrector(http));
        Assert.Equal("Ich habe den Hund gesehen.", await c.CorrectAsync("ich habe den hund gesehen", "de", true, CancellationToken.None));
        Assert.StartsWith("übernommen", c.LastLlmVerdict);

        using var bad = new LocalHttpServer(Reply("Ich sah gestern einen großen Hund."));
        s.Correction.LlmEndpoint = bad.Uri.ToString();
        Assert.Equal("Ich habe den hund gesehen.", await c.CorrectAsync("ich habe den hund gesehen", "de", true, CancellationToken.None));
        Assert.StartsWith("verworfen", c.LastLlmVerdict);
    }

    [Fact]
    public async Task Nicht_erreichbarer_Server_faellt_auf_Regeln_zurueck()
    {
        using var http = new HttpClient();
        var c = new TextCorrector(() => Settings(true), () => [], new LlmCorrector(http));
        Assert.Equal("Hallo welt", await c.CorrectAsync("hallo welt", "de", true, CancellationToken.None));
        Assert.Equal("nicht erreichbar", c.LastLlmVerdict);
    }

    [Theory]
    [InlineData("http://127.0.0.1:11434/v1/chat/completions", true)]
    [InlineData("http://localhost:8080/v1/chat/completions", true)]
    [InlineData("https://api.example.com/v1/chat/completions", false)]
    [InlineData("http://192.168.1.5:8080/", false)]
    public void Nur_lokale_Adressen(string endpoint, bool ok) => Assert.Equal(ok, LlmCorrector.IsLocalEndpoint(endpoint));

    private static byte[] Reply(string content) =>
        Encoding.UTF8.GetBytes("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"" + content + "\"}}]}");
}
