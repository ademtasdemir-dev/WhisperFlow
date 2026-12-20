using System.Globalization;
using Microsoft.Data.Sqlite;
using WhisperFlow.Core.Data;

namespace WhisperFlow.Tests;

public sealed class DatabaseTests : IDisposable
{
    private readonly TestDirectory _dir = new();
    private string DbFile => _dir.File("whisperflow.db");

    public void Dispose() => _dir.Dispose();

    private AppDatabase CreateMigrated()
    {
        var db = new AppDatabase(DbFile, backupDirectory: _dir.File("backup"));
        Assert.Equal(Migrations.LatestVersion, db.Migrate());
        return db;
    }

    [Fact]
    public void Migrate_CreatesSchemaWithAllTables()
    {
        var db = CreateMigrated();
        using var c = db.OpenConnection();

        var tables = Query(c, "SELECT name FROM sqlite_master WHERE type IN ('table') ORDER BY name;");
        foreach (var expected in new[]
                 {
                     "recordings", "recording_segments", "recording_tags", "notes", "note_tags",
                     "dictionary_entries", "snippet_categories", "snippets", "recordings_fts", "notes_fts", "snippets_fts"
                 })
        {
            Assert.Contains(expected, tables);
        }

        Assert.True(db.CheckIntegrity());
        Assert.Equal("wal", Scalar(c, "PRAGMA journal_mode;"));
        Assert.Equal(1L, Convert.ToInt64(Scalar(c, "PRAGMA foreign_keys;"), CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Migrate_IsIdempotentAndCreatesNoBackupWhenCurrent()
    {
        var db = CreateMigrated();
        Assert.Equal(Migrations.LatestVersion, db.Migrate());
        Assert.Equal(Migrations.LatestVersion, new AppDatabase(DbFile).Migrate());
        Assert.False(Directory.Exists(_dir.File("backup")) && Directory.EnumerateFiles(_dir.File("backup")).Any());
    }

    [Fact]
    public void Migrate_RefusesNewerDatabase()
    {
        var db = CreateMigrated();
        using (var c = db.OpenConnection())
        {
            Exec(c, "PRAGMA user_version = 99;");
        }

        var ex = Assert.Throws<DatabaseTooNewException>(() => new AppDatabase(DbFile).Migrate());
        Assert.Equal(99, ex.FileVersion);
        Assert.Equal(99, new AppDatabase(DbFile).GetSchemaVersion()); // nichts verändert
    }

    [Fact]
    public void FailingMigration_RollsBackCompletelyAndKeepsBackup()
    {
        CreateMigrated();
        using (var c = new AppDatabase(DbFile).OpenConnection())
        {
            InsertRecording(c, "bleibt erhalten");
        }

        var broken = Migrations.All.Append(new Migration(2, "kaputt", """
            CREATE TABLE should_not_exist (a INTEGER);
            ALTER TABLE recordings ADD COLUMN extra TEXT;
            THIS IS NOT SQL;
            """)).ToList();
        var db = new AppDatabase(DbFile, broken, backupDirectory: _dir.File("backup"));

        var ex = Assert.Throws<DatabaseMigrationException>(() => db.Migrate());
        Assert.Equal(2, ex.TargetVersion);

        using var check = db.OpenConnection();
        Assert.Equal(1, db.GetSchemaVersion());
        Assert.DoesNotContain("should_not_exist", Query(check, "SELECT name FROM sqlite_master;"));
        Assert.DoesNotContain("extra", Query(check, "SELECT name FROM pragma_table_info('recordings');"));
        Assert.Equal("bleibt erhalten", Scalar(check, "SELECT raw_text FROM recordings;"));
        Assert.Single(Directory.GetFiles(_dir.File("backup"), "whisperflow.v1-*.db"));
    }

    [Fact]
    public void SuccessfulUpgrade_AppliesNewStep()
    {
        CreateMigrated();
        var next = Migrations.All.Append(new Migration(2, "Test", "ALTER TABLE notes ADD COLUMN color TEXT NULL;")).ToList();
        var db = new AppDatabase(DbFile, next, backupDirectory: _dir.File("backup"));

        Assert.Equal(2, db.Migrate());
        using var c = db.OpenConnection();
        Assert.Contains("color", Query(c, "SELECT name FROM pragma_table_info('notes');"));
    }

    [Fact]
    public void MigrationList_MustBeContiguous()
    {
        var gap = new List<Migration> { new(1, "a", "SELECT 1;"), new(3, "c", "SELECT 1;") };
        Assert.Throws<InvalidOperationException>(() => new AppDatabase(DbFile, gap));
    }

    [Fact]
    public void FullTextSearch_FollowsInsertUpdateDelete_AndIgnoresDiacritics()
    {
        var db = CreateMigrated();
        using var c = db.OpenConnection();
        var id = InsertRecording(c, "Grüße aus İstanbul und Köln");

        Assert.Equal(1L, CountFts(c, "recordings_fts", "grüße"));
        Assert.Equal(1L, CountFts(c, "recordings_fts", "koln"));

        Exec(c, $"UPDATE recordings SET final_text = 'Neuer Text über Hamburg', raw_text = 'neu' WHERE id = {id};");
        Assert.Equal(0L, CountFts(c, "recordings_fts", "koln"));
        Assert.Equal(1L, CountFts(c, "recordings_fts", "hamburg"));

        Exec(c, $"DELETE FROM recordings WHERE id = {id};");
        Assert.Equal(0L, CountFts(c, "recordings_fts", "hamburg"));
    }

    [Fact]
    public void NotesAndSnippets_AreSearchable()
    {
        var db = CreateMigrated();
        using var c = db.OpenConnection();
        Exec(c, "INSERT INTO notes (created_utc, updated_utc, title, body) VALUES ('t', 't', 'Einkauf', 'Milch und Brot');");
        Exec(c, "INSERT INTO snippets (title, body, created_utc, updated_utc) VALUES ('Signatur', 'Mit freundlichen Grüßen', 't', 't');");

        Assert.Equal(1L, CountFts(c, "notes_fts", "brot"));
        Assert.Equal(1L, CountFts(c, "snippets_fts", "FREUNDLICHEN"));
    }

    [Fact]
    public void DeletingRecording_CascadesToSegmentsAndTags_AndDetachesNotes()
    {
        var db = CreateMigrated();
        using var c = db.OpenConnection();
        var id = InsertRecording(c, "Text");
        Exec(c, $"INSERT INTO recording_segments (recording_id, seq, text, avg_logprob, temperature) VALUES ({id}, 0, 'Text', -0.2, 0.0);");
        Exec(c, $"INSERT INTO recording_tags (recording_id, tag) VALUES ({id}, 'Arbeit');");
        Exec(c, $"INSERT INTO notes (created_utc, updated_utc, body, source_recording_id) VALUES ('t', 't', 'aus Diktat', {id});");

        Exec(c, $"DELETE FROM recordings WHERE id = {id};");

        Assert.Equal("0", Scalar(c, "SELECT COUNT(*) FROM recording_segments;"));
        Assert.Equal("0", Scalar(c, "SELECT COUNT(*) FROM recording_tags;"));
        Assert.Equal("1", Scalar(c, "SELECT COUNT(*) FROM notes WHERE source_recording_id IS NULL;"));
    }

    [Fact]
    public void ForeignKeys_AreEnforced()
    {
        var db = CreateMigrated();
        using var c = db.OpenConnection();
        var ex = Assert.Throws<SqliteException>(() =>
            Exec(c, "INSERT INTO recording_segments (recording_id, seq, text) VALUES (12345, 0, 'x');"));
        Assert.Equal(19, ex.SqliteErrorCode); // SQLITE_CONSTRAINT
    }

    [Fact]
    public void CheckConstraints_RejectInvalidData()
    {
        var db = CreateMigrated();
        using var c = db.OpenConnection();

        // Ersetzung ohne Ersatztext
        Assert.Throws<SqliteException>(() => Exec(c,
            "INSERT INTO dictionary_entries (position, kind, pattern, created_utc, updated_utc) VALUES (0, 'replacement', 'abc', 't', 't');"));
        // Leeres Muster
        Assert.Throws<SqliteException>(() => Exec(c,
            "INSERT INTO dictionary_entries (position, kind, pattern, created_utc, updated_utc) VALUES (0, 'term', '  ', 't', 't');"));
        // Unbekannter Modus
        Assert.Throws<SqliteException>(() => Exec(c,
            "INSERT INTO recordings (created_utc, updated_utc, raw_text, final_text, processing_mode) VALUES ('t','t','a','a','smart');"));
        // Fachbegriff ohne Ersatz ist erlaubt
        Exec(c, "INSERT INTO dictionary_entries (position, kind, pattern, created_utc, updated_utc) VALUES (0, 'term', 'WhisperFlow', 't', 't');");
    }

    [Fact]
    public void SnippetVoiceTrigger_IsUniqueIgnoringCase_ButOptional()
    {
        var db = CreateMigrated();
        using var c = db.OpenConnection();
        Exec(c, "INSERT INTO snippets (title, body, voice_trigger, created_utc, updated_utc) VALUES ('A', 'a', 'meine adresse', 't', 't');");
        Exec(c, "INSERT INTO snippets (title, body, created_utc, updated_utc) VALUES ('B', 'b', 't', 't');");
        Exec(c, "INSERT INTO snippets (title, body, created_utc, updated_utc) VALUES ('C', 'c', 't', 't');");

        Assert.Throws<SqliteException>(() => Exec(c,
            "INSERT INTO snippets (title, body, voice_trigger, created_utc, updated_utc) VALUES ('D', 'd', 'Meine Adresse', 't', 't');"));
    }

    [Fact]
    public void DatabaseInfo_CountsRows()
    {
        var db = CreateMigrated();
        using (var c = db.OpenConnection())
        {
            InsertRecording(c, "eins");
            InsertRecording(c, "zwei");
        }

        var info = DatabaseInfo.Collect(db);
        Assert.Equal(2, info.RowCounts["recordings"]);
        Assert.Equal(0, info.RowCounts["notes"]);
        Assert.True(info.IntegrityOk);
        Assert.True(info.FileSizeBytes > 0);
    }

    private static long InsertRecording(SqliteConnection c, string text)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO recordings (created_utc, updated_utc, raw_text, final_text, language, model_id)
            VALUES ($t, $t, $raw, $final, 'de', 'large-v3-turbo');
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$raw", text);
        cmd.Parameters.AddWithValue("$final", text);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static long CountFts(SqliteConnection c, string table, string match)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table} WHERE {table} MATCH $m;";
        cmd.Parameters.AddWithValue("$m", match);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static List<string> Query(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }
}
