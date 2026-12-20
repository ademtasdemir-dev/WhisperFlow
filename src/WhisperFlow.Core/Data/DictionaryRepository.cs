using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace WhisperFlow.Core.Data;

public enum DictionaryKind { Replacement, Term }

public sealed record DictionaryEntry(
    long Id,
    int Position,
    DictionaryKind Kind,
    string Pattern,
    string? Replacement,
    string? Language,
    bool MatchCase,
    bool WholeWord,
    bool Enabled);

/// <summary>Wörterbuch: Ersetzungsregeln (in Reihenfolge) und Fachbegriffe (feste Schreibweise).</summary>
public sealed class DictionaryRepository(AppDatabase database)
{
    public IReadOnlyList<DictionaryEntry> All()
    {
        using var c = database.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, position, kind, pattern, replacement, language, match_case, whole_word, enabled FROM dictionary_entries ORDER BY position, id;";
        using var r = cmd.ExecuteReader();
        var list = new List<DictionaryEntry>();
        while (r.Read())
        {
            list.Add(new DictionaryEntry(r.GetInt64(0), r.GetInt32(1), r.GetString(2) == "term" ? DictionaryKind.Term : DictionaryKind.Replacement,
                r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
                r.GetInt64(6) == 1, r.GetInt64(7) == 1, r.GetInt64(8) == 1));
        }

        return list;
    }

    public long Add(DictionaryEntry e)
    {
        using var c = database.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO dictionary_entries (position, kind, pattern, replacement, language, match_case, whole_word, enabled, created_utc, updated_utc)
            VALUES ((SELECT COALESCE(MAX(position), 0) + 1 FROM dictionary_entries), $k, $p, $r, $l, $mc, $ww, $en, $now, $now);
            SELECT last_insert_rowid();
            """;
        Bind(cmd, e);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void Update(DictionaryEntry e)
    {
        using var c = database.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE dictionary_entries SET kind=$k, pattern=$p, replacement=$r, language=$l, match_case=$mc, whole_word=$ww, enabled=$en, updated_utc=$now WHERE id=$id;";
        Bind(cmd, e);
        cmd.Parameters.AddWithValue("$id", e.Id);
        cmd.ExecuteNonQuery();
    }

    public void Delete(long id)
    {
        using var c = database.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM dictionary_entries WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Verschiebt einen Eintrag um eine Stelle nach oben (-1) oder unten (+1) in der Reihenfolge.</summary>
    public void Move(long id, int direction)
    {
        var list = All().ToList();
        var index = list.FindIndex(e => e.Id == id);
        var target = index + Math.Sign(direction);
        if (index < 0 || target < 0 || target >= list.Count) return;
        (list[index], list[target]) = (list[target], list[index]);
        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();
        for (var i = 0; i < list.Count; i++)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE dictionary_entries SET position=$pos WHERE id=$id;";
            cmd.Parameters.AddWithValue("$pos", i + 1);
            cmd.Parameters.AddWithValue("$id", list[i].Id);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    public string ExportJson() => JsonSerializer.Serialize(All().Select(e => new ExportItem(e.Kind == DictionaryKind.Term ? "term" : "replacement", e.Pattern, e.Replacement, e.Language, e.MatchCase, e.WholeWord, e.Enabled)),
        new JsonSerializerOptions { WriteIndented = true });

    /// <returns>Anzahl importierter Einträge.</returns>
    public int ImportJson(string json)
    {
        var items = JsonSerializer.Deserialize<List<ExportItem>>(json) ?? [];
        var count = 0;
        foreach (var i in items.Where(i => !string.IsNullOrWhiteSpace(i.Pattern)))
        {
            var kind = i.Kind == "term" ? DictionaryKind.Term : DictionaryKind.Replacement;
            if (kind == DictionaryKind.Replacement && i.Replacement is null) continue;
            Add(new DictionaryEntry(0, 0, kind, i.Pattern.Trim(), i.Replacement, i.Language, i.MatchCase, i.WholeWord, i.Enabled));
            count++;
        }

        return count;
    }

    private sealed record ExportItem(string Kind, string Pattern, string? Replacement, string? Language, bool MatchCase, bool WholeWord, bool Enabled);

    private static void Bind(SqliteCommand cmd, DictionaryEntry e)
    {
        cmd.Parameters.AddWithValue("$k", e.Kind == DictionaryKind.Term ? "term" : "replacement");
        cmd.Parameters.AddWithValue("$p", e.Pattern.Trim());
        cmd.Parameters.AddWithValue("$r", (object?)e.Replacement ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$l", string.IsNullOrWhiteSpace(e.Language) ? DBNull.Value : e.Language);
        cmd.Parameters.AddWithValue("$mc", e.MatchCase ? 1 : 0);
        cmd.Parameters.AddWithValue("$ww", e.WholeWord ? 1 : 0);
        cmd.Parameters.AddWithValue("$en", e.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
    }
}
