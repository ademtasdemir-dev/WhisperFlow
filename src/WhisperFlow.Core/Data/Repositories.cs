using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace WhisperFlow.Core.Data;

internal static class Sql
{
    public static string Now() => DateTimeOffset.UtcNow.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    public static DateTimeOffset Time(SqliteDataReader r, int i) =>
        DateTimeOffset.Parse(r.GetString(i), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    /// <summary>Freie Eingabe → sichere FTS5-Abfrage (jedes Wort als Präfix, UND-verknüpft). Null, wenn nichts Suchbares übrig bleibt.</summary>
    public static string? FtsQuery(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var terms = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in input + " ")
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0)
            {
                terms.Add("\"" + sb + "\"*");
                sb.Clear();
            }
        }

        return terms.Count == 0 ? null : string.Join(" AND ", terms);
    }

    public static int Execute(AppDatabase db, string sql, params (string Name, object? Value)[] args)
    {
        using var c = db.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd.ExecuteNonQuery();
    }

    public static object? Scalar(AppDatabase db, string sql, params (string Name, object? Value)[] args)
    {
        using var c = db.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        var result = cmd.ExecuteScalar();
        return result is DBNull ? null : result;
    }

    public static List<T> Query<T>(AppDatabase db, string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] args)
    {
        using var c = db.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(map(r));
        return list;
    }
}

// ------------------------------------------------------------------ Aufnahmen

public sealed record RecordingDetail(
    long Id,
    DateTimeOffset CreatedUtc,
    string Title,
    string RawText,
    string? CorrectedText,
    string FinalText,
    string Language,
    string ModelId,
    string Backend,
    string ProcessingMode,
    long AudioDurationMs,
    long TranscriptionMs,
    long? CorrectionMs,
    int WordCount,
    bool Inserted,
    bool Favorite,
    string? AudioFile);

/// <summary>Verlauf: Suche, Favoriten, Bearbeiten, Löschen. Der Rohtext wird nie überschrieben.</summary>
public sealed class RecordingLibrary(AppDatabase db)
{
    private const string Columns = "r.id, r.created_utc, r.title, r.raw_text, r.corrected_text, r.final_text, r.language, r.model_id, r.backend, r.processing_mode, r.audio_duration_ms, r.transcription_ms, r.correction_ms, r.word_count, r.inserted, r.favorite, r.audio_file";

    private static RecordingDetail Map(SqliteDataReader r) => new(
        r.GetInt64(0), Sql.Time(r, 1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5),
        r.GetString(6), r.GetString(7), r.GetString(8), r.GetString(9), r.GetInt64(10), r.GetInt64(11), r.IsDBNull(12) ? null : r.GetInt64(12),
        r.GetInt32(13), r.GetInt64(14) == 1, r.GetInt64(15) == 1, r.IsDBNull(16) ? null : r.GetString(16));

    public IReadOnlyList<RecordingDetail> Search(string? text, bool favoritesOnly, int limit = 500)
    {
        var fts = Sql.FtsQuery(text);
        var where = new List<string>();
        if (fts is not null) where.Add("r.id IN (SELECT rowid FROM recordings_fts WHERE recordings_fts MATCH $q)");
        if (favoritesOnly) where.Add("r.favorite = 1");
        var sql = $"SELECT {Columns} FROM recordings r {(where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "")} ORDER BY r.created_utc DESC LIMIT $lim;";
        return Sql.Query(db, sql, Map, ("$q", fts), ("$lim", limit));
    }

    public RecordingDetail? Get(long id) => Sql.Query(db, $"SELECT {Columns} FROM recordings r WHERE r.id = $id;", Map, ("$id", id)).FirstOrDefault();

    /// <summary>Ändert nur den Endtext (und den Titel). Rohtext und Korrektur bleiben unverändert.</summary>
    public void UpdateText(long id, string title, string finalText) => Sql.Execute(db,
        "UPDATE recordings SET title = $t, final_text = $f, word_count = $w, char_count = $c, updated_utc = $now WHERE id = $id;",
        ("$t", title.Trim()), ("$f", finalText), ("$w", RecordingRepository.CountWords(finalText)), ("$c", finalText.Length), ("$now", Sql.Now()), ("$id", id));

    public void SetFavorite(long id, bool favorite) =>
        Sql.Execute(db, "UPDATE recordings SET favorite = $f, updated_utc = $now WHERE id = $id;", ("$f", favorite ? 1 : 0), ("$now", Sql.Now()), ("$id", id));

    /// <returns>Audiodatei der gelöschten Aufnahme (zum Mitlöschen) oder null.</returns>
    public string? Delete(long id)
    {
        var audio = Sql.Scalar(db, "SELECT audio_file FROM recordings WHERE id = $id;", ("$id", id)) as string;
        Sql.Execute(db, "DELETE FROM recordings WHERE id = $id;", ("$id", id));
        return audio;
    }

    /// <returns>Liste der Audiodateien aller gelöschten Aufnahmen.</returns>
    public IReadOnlyList<string> DeleteAll()
    {
        var files = Sql.Query(db, "SELECT audio_file FROM recordings WHERE audio_file IS NOT NULL;", r => r.GetString(0));
        Sql.Execute(db, "DELETE FROM recordings;");
        return files;
    }

    public int Count() => Convert.ToInt32(Sql.Scalar(db, "SELECT COUNT(*) FROM recordings;"), CultureInfo.InvariantCulture);
}

// ------------------------------------------------------------------ Notizen

public sealed record Note(long Id, DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc, string Title, string Body, bool Favorite, long? SourceRecordingId);

public sealed class NoteRepository(AppDatabase db)
{
    private static Note Map(SqliteDataReader r) => new(r.GetInt64(0), Sql.Time(r, 1), Sql.Time(r, 2), r.GetString(3), r.GetString(4), r.GetInt64(5) == 1, r.IsDBNull(6) ? null : r.GetInt64(6));

    private const string Columns = "n.id, n.created_utc, n.updated_utc, n.title, n.body, n.favorite, n.source_recording_id";

    public IReadOnlyList<Note> Search(string? text, bool favoritesOnly = false)
    {
        var fts = Sql.FtsQuery(text);
        var where = new List<string>();
        if (fts is not null) where.Add("n.id IN (SELECT rowid FROM notes_fts WHERE notes_fts MATCH $q)");
        if (favoritesOnly) where.Add("n.favorite = 1");
        return Sql.Query(db, $"SELECT {Columns} FROM notes n {(where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "")} ORDER BY n.favorite DESC, n.updated_utc DESC;", Map, ("$q", fts));
    }

    public Note? Get(long id) => Sql.Query(db, $"SELECT {Columns} FROM notes n WHERE n.id = $id;", Map, ("$id", id)).FirstOrDefault();

    public long Add(string title, string body, long? sourceRecordingId = null)
    {
        var now = Sql.Now();
        return Convert.ToInt64(Sql.Scalar(db, "INSERT INTO notes (created_utc, updated_utc, title, body, source_recording_id) VALUES ($n, $n, $t, $b, $s); SELECT last_insert_rowid();",
            ("$n", now), ("$t", title.Trim()), ("$b", body), ("$s", sourceRecordingId)), CultureInfo.InvariantCulture);
    }

    public void Update(long id, string title, string body) =>
        Sql.Execute(db, "UPDATE notes SET title = $t, body = $b, updated_utc = $n WHERE id = $id;", ("$t", title.Trim()), ("$b", body), ("$n", Sql.Now()), ("$id", id));

    public void SetFavorite(long id, bool favorite) => Sql.Execute(db, "UPDATE notes SET favorite = $f WHERE id = $id;", ("$f", favorite ? 1 : 0), ("$id", id));

    public void Delete(long id) => Sql.Execute(db, "DELETE FROM notes WHERE id = $id;", ("$id", id));
}

// ------------------------------------------------------------------ Textbausteine

public sealed record SnippetCategory(long Id, string Name, int Position);

public sealed record Snippet(long Id, long? CategoryId, string Title, string Body, string? VoiceTrigger, int UseCount, DateTimeOffset? LastUsedUtc);

public sealed class SnippetRepository(AppDatabase db)
{
    private static Snippet Map(SqliteDataReader r) => new(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.GetString(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4), r.GetInt32(5), r.IsDBNull(6) ? null : Sql.Time(r, 6));

    private const string Columns = "s.id, s.category_id, s.title, s.body, s.voice_trigger, s.use_count, s.last_used_utc";

    public IReadOnlyList<SnippetCategory> Categories() =>
        Sql.Query(db, "SELECT id, name, position FROM snippet_categories ORDER BY position, name;", r => new SnippetCategory(r.GetInt64(0), r.GetString(1), r.GetInt32(2)));

    public long AddCategory(string name) => Convert.ToInt64(Sql.Scalar(db,
        "INSERT INTO snippet_categories (name, position) VALUES ($n, (SELECT COALESCE(MAX(position), 0) + 1 FROM snippet_categories)); SELECT last_insert_rowid();",
        ("$n", name.Trim())), CultureInfo.InvariantCulture);

    public void RenameCategory(long id, string name) => Sql.Execute(db, "UPDATE snippet_categories SET name = $n WHERE id = $id;", ("$n", name.Trim()), ("$id", id));

    public void DeleteCategory(long id) => Sql.Execute(db, "DELETE FROM snippet_categories WHERE id = $id;", ("$id", id));

    /// <param name="categoryId">null = alle Kategorien; -1 = ohne Kategorie.</param>
    public IReadOnlyList<Snippet> Search(string? text, long? categoryId)
    {
        var fts = Sql.FtsQuery(text);
        var where = new List<string>();
        if (fts is not null) where.Add("s.id IN (SELECT rowid FROM snippets_fts WHERE snippets_fts MATCH $q)");
        if (categoryId == -1) where.Add("s.category_id IS NULL");
        else if (categoryId is not null) where.Add("s.category_id = $cat");
        return Sql.Query(db, $"SELECT {Columns} FROM snippets s {(where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "")} ORDER BY s.use_count DESC, s.title;", Map,
            ("$q", fts), ("$cat", categoryId));
    }

    public Snippet? Get(long id) => Sql.Query(db, $"SELECT {Columns} FROM snippets s WHERE s.id = $id;", Map, ("$id", id)).FirstOrDefault();

    public long Add(long? categoryId, string title, string body, string? voiceTrigger)
    {
        var now = Sql.Now();
        return Convert.ToInt64(Sql.Scalar(db,
            "INSERT INTO snippets (category_id, title, body, voice_trigger, created_utc, updated_utc) VALUES ($c, $t, $b, $v, $n, $n); SELECT last_insert_rowid();",
            ("$c", categoryId), ("$t", title.Trim()), ("$b", body), ("$v", NormalizeTrigger(voiceTrigger)), ("$n", now)), CultureInfo.InvariantCulture);
    }

    public void Update(long id, long? categoryId, string title, string body, string? voiceTrigger) => Sql.Execute(db,
        "UPDATE snippets SET category_id = $c, title = $t, body = $b, voice_trigger = $v, updated_utc = $n WHERE id = $id;",
        ("$c", categoryId), ("$t", title.Trim()), ("$b", body), ("$v", NormalizeTrigger(voiceTrigger)), ("$n", Sql.Now()), ("$id", id));

    public void Delete(long id) => Sql.Execute(db, "DELETE FROM snippets WHERE id = $id;", ("$id", id));

    public void MarkUsed(long id) => Sql.Execute(db, "UPDATE snippets SET use_count = use_count + 1, last_used_utc = $n WHERE id = $id;", ("$n", Sql.Now()), ("$id", id));

    /// <summary>Sucht einen Baustein, dessen Sprachkürzel genau dem gesprochenen Text entspricht (ohne Satzzeichen, Groß/Klein egal).</summary>
    public Snippet? FindByTrigger(string spoken)
    {
        var key = NormalizeTrigger(spoken);
        return key is null ? null : Sql.Query(db, $"SELECT {Columns} FROM snippets s WHERE s.voice_trigger = $v;", Map, ("$v", key)).FirstOrDefault();
    }

    public static string? NormalizeTrigger(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var sb = new StringBuilder();
        foreach (var ch in text.Trim())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (char.IsWhiteSpace(ch) && sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }

        var result = sb.ToString().Trim();
        return result.Length == 0 ? null : result;
    }
}

// ------------------------------------------------------------------ Statistik

public sealed record DayStat(DateOnly Day, int Recordings, int Words, long AudioMs);

public sealed record StatisticsSummary(
    int Recordings,
    long Words,
    long AudioMs,
    double AvgTranscriptionMs,
    int TodayRecordings,
    long TodayWords,
    IReadOnlyList<DayStat> Days,
    IReadOnlyDictionary<string, int> Languages,
    IReadOnlyDictionary<string, int> Modes,
    int Notes,
    int Snippets,
    int DictionaryEntries)
{
    /// <summary>Gesprochene Wörter pro Minute (über alle Aufnahmen).</summary>
    public double SpeakingWpm => AudioMs > 0 ? Words / (AudioMs / 60000.0) : 0;

    /// <summary>Geschätzte Zeitersparnis gegenüber Tippen mit <paramref name="typingWpm"/> Wörtern pro Minute.</summary>
    public TimeSpan TimeSaved(int typingWpm) =>
        TimeSpan.FromMinutes(Math.Max(0, Words / (double)Math.Max(1, typingWpm) - AudioMs / 60000.0));
}

public sealed class StatisticsRepository(AppDatabase db)
{
    public StatisticsSummary Load(int days = 14, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var rows = Sql.Query(db, "SELECT created_utc, word_count, audio_duration_ms, transcription_ms, language, processing_mode FROM recordings;",
            r => (Time: Sql.Time(r, 0), Words: r.GetInt32(1), Audio: r.GetInt64(2), Tms: r.GetInt64(3), Lang: r.GetString(4), Mode: r.GetString(5)));
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date);
        var byDay = rows.GroupBy(r => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(r.Time, zone).Date)).ToDictionary(g => g.Key, g => g.ToList());
        var dayStats = Enumerable.Range(0, days).Select(i => today.AddDays(i - days + 1)).Select(d =>
            byDay.TryGetValue(d, out var list) ? new DayStat(d, list.Count, list.Sum(x => x.Words), list.Sum(x => x.Audio)) : new DayStat(d, 0, 0, 0)).ToList();
        var todayList = byDay.GetValueOrDefault(today) ?? [];
        int Count(string table) => Convert.ToInt32(Sql.Scalar(db, $"SELECT COUNT(*) FROM {table};"), CultureInfo.InvariantCulture);
        return new StatisticsSummary(
            rows.Count, rows.Sum(r => (long)r.Words), rows.Sum(r => r.Audio), rows.Count > 0 ? rows.Average(r => r.Tms) : 0,
            todayList.Count, todayList.Sum(x => (long)x.Words), dayStats,
            rows.GroupBy(r => string.IsNullOrEmpty(r.Lang) ? "?" : r.Lang).ToDictionary(g => g.Key, g => g.Count()),
            rows.GroupBy(r => r.Mode).ToDictionary(g => g.Key, g => g.Count()),
            Count("notes"), Count("snippets"), Count("dictionary_entries"));
    }
}
