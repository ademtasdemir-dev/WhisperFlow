namespace WhisperFlow.Core.Data;

/// <summary>Ein Schemaschritt. <see cref="Version"/> ist die Zielversion (PRAGMA user_version) nach dem Schritt.</summary>
public sealed record Migration(int Version, string Name, string Sql);

/// <summary>
/// Alle Schemaschritte in aufsteigender Reihenfolge. Bestehende Schritte werden NIE geändert,
/// neue Änderungen kommen als neuer Schritt hinzu.
/// </summary>
public static class Migrations
{
    public static IReadOnlyList<Migration> All { get; } =
    [
        new Migration(1, "Grundschema: Aufnahmen, Segmente, Notizen, Wörterbuch, Textbausteine, Volltextsuche", V1)
    ];

    public static int LatestVersion => All[^1].Version;

    private const string V1 = """
        -- Aufnahmen / Diktate. Rohtext bleibt immer erhalten, korrigierte Fassung separat.
        CREATE TABLE recordings (
            id                 INTEGER PRIMARY KEY,
            created_utc        TEXT    NOT NULL,
            updated_utc        TEXT    NOT NULL,
            title              TEXT    NOT NULL DEFAULT '',
            raw_text           TEXT    NOT NULL,
            corrected_text     TEXT    NULL,
            final_text         TEXT    NOT NULL,
            language           TEXT    NOT NULL DEFAULT '',
            model_id           TEXT    NOT NULL DEFAULT '',
            backend            TEXT    NOT NULL DEFAULT '',
            processing_mode    TEXT    NOT NULL DEFAULT 'fast' CHECK (processing_mode IN ('fast', 'correction')),
            audio_duration_ms  INTEGER NOT NULL DEFAULT 0 CHECK (audio_duration_ms >= 0),
            transcription_ms   INTEGER NOT NULL DEFAULT 0 CHECK (transcription_ms >= 0),
            correction_ms      INTEGER NULL,
            word_count         INTEGER NOT NULL DEFAULT 0 CHECK (word_count >= 0),
            char_count         INTEGER NOT NULL DEFAULT 0 CHECK (char_count >= 0),
            inserted           INTEGER NOT NULL DEFAULT 0 CHECK (inserted IN (0, 1)),
            favorite           INTEGER NOT NULL DEFAULT 0 CHECK (favorite IN (0, 1)),
            audio_file         TEXT    NULL
        );
        CREATE INDEX ix_recordings_created ON recordings (created_utc);
        CREATE INDEX ix_recordings_favorite ON recordings (favorite) WHERE favorite = 1;

        -- Whisper-Rohsegmente mit Dekodier-Metadaten (Diagnose Groß-/Kleinschreibung).
        CREATE TABLE recording_segments (
            id              INTEGER PRIMARY KEY,
            recording_id    INTEGER NOT NULL REFERENCES recordings (id) ON DELETE CASCADE,
            seq             INTEGER NOT NULL,
            start_ms        INTEGER NOT NULL DEFAULT 0,
            end_ms          INTEGER NOT NULL DEFAULT 0,
            text            TEXT    NOT NULL,
            language        TEXT    NULL,
            avg_logprob     REAL    NULL,
            no_speech_prob  REAL    NULL,
            temperature     REAL    NULL,
            UNIQUE (recording_id, seq)
        );

        CREATE TABLE recording_tags (
            recording_id  INTEGER NOT NULL REFERENCES recordings (id) ON DELETE CASCADE,
            tag           TEXT    NOT NULL COLLATE NOCASE,
            PRIMARY KEY (recording_id, tag)
        );

        -- Notizen
        CREATE TABLE notes (
            id                   INTEGER PRIMARY KEY,
            created_utc          TEXT    NOT NULL,
            updated_utc          TEXT    NOT NULL,
            title                TEXT    NOT NULL DEFAULT '',
            body                 TEXT    NOT NULL DEFAULT '',
            favorite             INTEGER NOT NULL DEFAULT 0 CHECK (favorite IN (0, 1)),
            source_recording_id  INTEGER NULL REFERENCES recordings (id) ON DELETE SET NULL
        );
        CREATE INDEX ix_notes_updated ON notes (updated_utc);

        CREATE TABLE note_tags (
            note_id  INTEGER NOT NULL REFERENCES notes (id) ON DELETE CASCADE,
            tag      TEXT    NOT NULL COLLATE NOCASE,
            PRIMARY KEY (note_id, tag)
        );

        -- Wörterbuch: Ersetzungsregeln (in Reihenfolge) und Fachbegriffe
        CREATE TABLE dictionary_entries (
            id           INTEGER PRIMARY KEY,
            position     INTEGER NOT NULL,
            kind         TEXT    NOT NULL CHECK (kind IN ('replacement', 'term')),
            pattern      TEXT    NOT NULL CHECK (length(trim(pattern)) > 0),
            replacement  TEXT    NULL,
            language     TEXT    NULL,
            match_case   INTEGER NOT NULL DEFAULT 0 CHECK (match_case IN (0, 1)),
            whole_word   INTEGER NOT NULL DEFAULT 1 CHECK (whole_word IN (0, 1)),
            enabled      INTEGER NOT NULL DEFAULT 1 CHECK (enabled IN (0, 1)),
            created_utc  TEXT    NOT NULL,
            updated_utc  TEXT    NOT NULL,
            CHECK (kind = 'term' OR replacement IS NOT NULL)
        );
        CREATE INDEX ix_dictionary_position ON dictionary_entries (position);

        -- Textbausteine mit Kategorien; Sprachkürzel optional und eindeutig
        CREATE TABLE snippet_categories (
            id        INTEGER PRIMARY KEY,
            name      TEXT    NOT NULL UNIQUE COLLATE NOCASE,
            position  INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE snippets (
            id             INTEGER PRIMARY KEY,
            category_id    INTEGER NULL REFERENCES snippet_categories (id) ON DELETE SET NULL,
            title          TEXT    NOT NULL,
            body           TEXT    NOT NULL,
            voice_trigger  TEXT    NULL COLLATE NOCASE,
            created_utc    TEXT    NOT NULL,
            updated_utc    TEXT    NOT NULL,
            use_count      INTEGER NOT NULL DEFAULT 0 CHECK (use_count >= 0),
            last_used_utc  TEXT    NULL
        );
        CREATE UNIQUE INDEX ux_snippets_voice_trigger ON snippets (voice_trigger) WHERE voice_trigger IS NOT NULL;

        -- Volltextsuche (FTS5, external content) mit Synchronisations-Triggern
        CREATE VIRTUAL TABLE recordings_fts USING fts5 (
            title, final_text, raw_text,
            content = 'recordings', content_rowid = 'id',
            tokenize = 'unicode61 remove_diacritics 2'
        );
        CREATE TRIGGER recordings_ai AFTER INSERT ON recordings BEGIN
            INSERT INTO recordings_fts (rowid, title, final_text, raw_text) VALUES (new.id, new.title, new.final_text, new.raw_text);
        END;
        CREATE TRIGGER recordings_ad AFTER DELETE ON recordings BEGIN
            INSERT INTO recordings_fts (recordings_fts, rowid, title, final_text, raw_text) VALUES ('delete', old.id, old.title, old.final_text, old.raw_text);
        END;
        CREATE TRIGGER recordings_au AFTER UPDATE OF title, final_text, raw_text ON recordings BEGIN
            INSERT INTO recordings_fts (recordings_fts, rowid, title, final_text, raw_text) VALUES ('delete', old.id, old.title, old.final_text, old.raw_text);
            INSERT INTO recordings_fts (rowid, title, final_text, raw_text) VALUES (new.id, new.title, new.final_text, new.raw_text);
        END;

        CREATE VIRTUAL TABLE notes_fts USING fts5 (
            title, body,
            content = 'notes', content_rowid = 'id',
            tokenize = 'unicode61 remove_diacritics 2'
        );
        CREATE TRIGGER notes_ai AFTER INSERT ON notes BEGIN
            INSERT INTO notes_fts (rowid, title, body) VALUES (new.id, new.title, new.body);
        END;
        CREATE TRIGGER notes_ad AFTER DELETE ON notes BEGIN
            INSERT INTO notes_fts (notes_fts, rowid, title, body) VALUES ('delete', old.id, old.title, old.body);
        END;
        CREATE TRIGGER notes_au AFTER UPDATE OF title, body ON notes BEGIN
            INSERT INTO notes_fts (notes_fts, rowid, title, body) VALUES ('delete', old.id, old.title, old.body);
            INSERT INTO notes_fts (rowid, title, body) VALUES (new.id, new.title, new.body);
        END;

        CREATE VIRTUAL TABLE snippets_fts USING fts5 (
            title, body,
            content = 'snippets', content_rowid = 'id',
            tokenize = 'unicode61 remove_diacritics 2'
        );
        CREATE TRIGGER snippets_ai AFTER INSERT ON snippets BEGIN
            INSERT INTO snippets_fts (rowid, title, body) VALUES (new.id, new.title, new.body);
        END;
        CREATE TRIGGER snippets_ad AFTER DELETE ON snippets BEGIN
            INSERT INTO snippets_fts (snippets_fts, rowid, title, body) VALUES ('delete', old.id, old.title, old.body);
        END;
        CREATE TRIGGER snippets_au AFTER UPDATE OF title, body ON snippets BEGIN
            INSERT INTO snippets_fts (snippets_fts, rowid, title, body) VALUES ('delete', old.id, old.title, old.body);
            INSERT INTO snippets_fts (rowid, title, body) VALUES (new.id, new.title, new.body);
        END;
        """;
}
