using System.Globalization;
using Microsoft.Data.Sqlite;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Core.Data;

public sealed record NewRecording(
    DateTimeOffset CreatedUtc,
    string RawText,
    string? CorrectedText,
    string FinalText,
    string Language,
    string ModelId,
    string Backend,
    string ProcessingMode,
    long AudioDurationMs,
    long TranscriptionMs,
    bool Inserted,
    string? AudioFile,
    IReadOnlyList<TranscriptSegment>? Segments);

public sealed record RecordingSummary(long Id, DateTimeOffset CreatedUtc, string FinalText, string RawText, string Language, string ModelId, long AudioDurationMs, bool Inserted);

/// <summary>Speichert Diktate. Der Rohtext bleibt immer erhalten (raw_text), auch wenn korrigiert wurde.</summary>
public sealed class RecordingRepository(AppDatabase database)
{
    public long Insert(NewRecording r)
    {
        using var c = database.OpenConnection();
        using var tx = c.BeginTransaction();
        var stamp = r.CreatedUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        long id;
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO recordings (created_utc, updated_utc, raw_text, corrected_text, final_text, language, model_id, backend,
                    processing_mode, audio_duration_ms, transcription_ms, word_count, char_count, inserted, audio_file)
                VALUES ($c, $c, $raw, $corr, $final, $lang, $model, $backend, $mode, $dur, $tms, $words, $chars, $ins, $audio);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$c", stamp);
            cmd.Parameters.AddWithValue("$raw", r.RawText);
            cmd.Parameters.AddWithValue("$corr", (object?)r.CorrectedText ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$final", r.FinalText);
            cmd.Parameters.AddWithValue("$lang", r.Language);
            cmd.Parameters.AddWithValue("$model", r.ModelId);
            cmd.Parameters.AddWithValue("$backend", r.Backend);
            cmd.Parameters.AddWithValue("$mode", r.ProcessingMode);
            cmd.Parameters.AddWithValue("$dur", Math.Max(0, r.AudioDurationMs));
            cmd.Parameters.AddWithValue("$tms", Math.Max(0, r.TranscriptionMs));
            cmd.Parameters.AddWithValue("$words", CountWords(r.FinalText));
            cmd.Parameters.AddWithValue("$chars", r.FinalText.Length);
            cmd.Parameters.AddWithValue("$ins", r.Inserted ? 1 : 0);
            cmd.Parameters.AddWithValue("$audio", (object?)r.AudioFile ?? DBNull.Value);
            id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        if (r.Segments is { Count: > 0 })
        {
            using var seg = c.CreateCommand();
            seg.Transaction = tx;
            seg.CommandText = """
                INSERT INTO recording_segments (recording_id, seq, start_ms, end_ms, text, language, avg_logprob, no_speech_prob, temperature)
                VALUES ($id, $seq, $s, $e, $t, $l, $p, $ns, NULL);
                """;
            var pSeq = seg.Parameters.Add("$seq", SqliteType.Integer);
            var pS = seg.Parameters.Add("$s", SqliteType.Integer);
            var pE = seg.Parameters.Add("$e", SqliteType.Integer);
            var pT = seg.Parameters.Add("$t", SqliteType.Text);
            var pL = seg.Parameters.Add("$l", SqliteType.Text);
            var pP = seg.Parameters.Add("$p", SqliteType.Real);
            var pNs = seg.Parameters.Add("$ns", SqliteType.Real);
            seg.Parameters.AddWithValue("$id", id);
            foreach (var s in r.Segments)
            {
                pSeq.Value = s.Index;
                pS.Value = (long)s.Start.TotalMilliseconds;
                pE.Value = (long)s.End.TotalMilliseconds;
                pT.Value = s.Text;
                pL.Value = (object?)s.Language ?? DBNull.Value;
                // Whisper.net liefert die mittlere Token-Wahrscheinlichkeit; gespeichert als natürlicher Logarithmus.
                pP.Value = s.Probability > 0 ? Math.Log(s.Probability) : DBNull.Value;
                pNs.Value = s.NoSpeechProbability;
                seg.ExecuteNonQuery();
            }
        }

        tx.Commit();
        return id;
    }

    public IReadOnlyList<RecordingSummary> Recent(int count)
    {
        using var c = database.OpenConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, created_utc, final_text, raw_text, language, model_id, audio_duration_ms, inserted FROM recordings ORDER BY id DESC LIMIT $n;";
        cmd.Parameters.AddWithValue("$n", count);
        using var r = cmd.ExecuteReader();
        var list = new List<RecordingSummary>();
        while (r.Read())
        {
            list.Add(new RecordingSummary(r.GetInt64(0), DateTimeOffset.Parse(r.GetString(1), CultureInfo.InvariantCulture), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetString(5), r.GetInt64(6), r.GetInt64(7) == 1));
        }

        return list;
    }

    public long AddNote(string title, string body, long? sourceRecordingId)
    {
        using var c = database.OpenConnection();
        using var cmd = c.CreateCommand();
        var stamp = DateTimeOffset.UtcNow.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        cmd.CommandText = "INSERT INTO notes (created_utc, updated_utc, title, body, source_recording_id) VALUES ($c, $c, $t, $b, $s); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$c", stamp);
        cmd.Parameters.AddWithValue("$t", title);
        cmd.Parameters.AddWithValue("$b", body);
        cmd.Parameters.AddWithValue("$s", (object?)sourceRecordingId ?? DBNull.Value);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public static int CountWords(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));
}
