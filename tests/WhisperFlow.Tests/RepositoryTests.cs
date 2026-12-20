using WhisperFlow.Core.Correction;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.Tests;

public class RepositoryTests : IDisposable
{
    private readonly TestDirectory _dir = new();
    private readonly AppDatabase _db;

    public RepositoryTests()
    {
        _db = new AppDatabase(_dir.File("r.db"));
        _db.Migrate();
    }

    private long AddRecording(string raw, string final, DateTimeOffset? when = null, string lang = "de") =>
        new RecordingRepository(_db).Insert(new NewRecording(when ?? DateTimeOffset.UtcNow, raw, final == raw ? null : final, final, lang, "turbo", "Vulkan",
            final == raw ? "fast" : "correction", 4000, 200, true, null, null));

    [Fact]
    public void Aufnahmen_suchen_bearbeiten_Rohtext_bleibt()
    {
        var lib = new RecordingLibrary(_db);
        var id = AddRecording("termin mit herrn müller", "Termin mit Herrn Müller.");
        AddRecording("ganz anderer text", "ganz anderer text");
        Assert.Single(lib.Search("Müll", false));
        Assert.Single(lib.Search("muller", false)); // Umlaute: „muller“ findet „müller“
        Assert.Equal(2, lib.Search("", false).Count);
        Assert.Equal(2, lib.Search("\"*:(", false).Count); // nur Sonderzeichen: keine Einschränkung, kein Fehler

        lib.UpdateText(id, "Termin", "Termin mit Frau Müller.");
        var r = lib.Get(id)!;
        Assert.Equal("Termin mit Frau Müller.", r.FinalText);
        Assert.Equal("termin mit herrn müller", r.RawText);
        Assert.Single(lib.Search("Frau", false));

        lib.SetFavorite(id, true);
        Assert.Single(lib.Search(null, true));
        lib.Delete(id);
        Assert.Null(lib.Get(id));
        Assert.Equal(1, lib.Count());
    }

    [Fact]
    public void Notizen_anlegen_suchen_aendern()
    {
        var notes = new NoteRepository(_db);
        var id = notes.Add("Einkauf", "Milch und Brot");
        notes.Add("Idee", "Neues Projekt");
        Assert.Single(notes.Search("brot"));
        notes.Update(id, "Einkauf Samstag", "Milch, Brot, Käse");
        notes.SetFavorite(id, true);
        var all = notes.Search(null);
        Assert.Equal(id, all[0].Id); // Favoriten zuerst
        Assert.Single(notes.Search("käse"));
        notes.Delete(id);
        Assert.Single(notes.Search(null));
    }

    [Fact]
    public void Textbausteine_Kategorien_und_Sprachkuerzel()
    {
        var repo = new SnippetRepository(_db);
        var cat = repo.AddCategory("E-Mail");
        var id = repo.Add(cat, "Gruß", "Viele Grüße\nAdem", "  Gruß, Formell! ");
        repo.Add(null, "Ohne", "Text", null);
        Assert.Equal("gruß formell", repo.Get(id)!.VoiceTrigger);
        Assert.Equal(id, repo.FindByTrigger("Gruß formell.")!.Id);
        Assert.Null(repo.FindByTrigger("Gruß"));
        Assert.Single(repo.Search(null, cat));
        Assert.Single(repo.Search(null, -1));
        Assert.Equal(2, repo.Search(null, null).Count);
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => repo.Add(null, "Doppelt", "x", "gruß formell"));
        repo.MarkUsed(id);
        Assert.Equal(1, repo.Get(id)!.UseCount);
        repo.DeleteCategory(cat);
        Assert.Null(repo.Get(id)!.CategoryId);
    }

    [Fact]
    public async Task Sprachkuerzel_ersetzt_Diktat_nur_wenn_eingeschaltet()
    {
        var repo = new SnippetRepository(_db);
        repo.Add(null, "Signatur", "Mit freundlichen Grüßen", "signatur firma");
        var settings = new AppSettings();
        var corrector = new TextCorrector(() => settings, () => [], null, null, spoken => repo.FindByTrigger(spoken)?.Body);
        Assert.Null(await corrector.CorrectAsync("Signatur Firma.", "de", false, CancellationToken.None));
        settings.Snippets.VoiceTriggerEnabled = true;
        Assert.Equal("Mit freundlichen Grüßen", await corrector.CorrectAsync("Signatur Firma.", "de", false, CancellationToken.None));
    }

    [Fact]
    public void Statistik_aus_echten_Daten()
    {
        AddRecording("eins zwei drei vier", "eins zwei drei vier");
        AddRecording("one two", "one two", DateTimeOffset.UtcNow.AddDays(-2), "en");
        var st = new StatisticsRepository(_db).Load(7);
        Assert.Equal(2, st.Recordings);
        Assert.Equal(6, st.Words);
        Assert.Equal(4, st.TodayWords);
        Assert.Equal(7, st.Days.Count);
        Assert.Equal(4, st.Days[^1].Words);
        Assert.Equal(2, st.Days[^3].Words);
        Assert.Equal(1, st.Languages["en"]);
        Assert.Equal(45, st.SpeakingWpm, 1); // 6 Wörter in 8 s
        Assert.True(st.TimeSaved(40) > TimeSpan.Zero);
    }

    [Fact]
    public void Export_enthaelt_Rohtext_wenn_abweichend()
    {
        AddRecording("hallo welt", "Hallo Welt.");
        var items = new RecordingLibrary(_db).Search(null, false);
        var md = Export.Recordings(items, ExportFormat.Markdown);
        Assert.Contains("Hallo Welt.", md);
        Assert.Contains("Rohtext: hallo welt", md);
        Assert.Contains("\"Raw\": \"hallo welt\"", Export.Recordings(items, ExportFormat.Json));
        Assert.Equal(ExportFormat.Markdown, Export.FromExtension("a.MD"));
    }

    public void Dispose() => _dir.Dispose();
}
