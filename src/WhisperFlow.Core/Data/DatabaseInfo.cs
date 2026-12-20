using System.Globalization;

namespace WhisperFlow.Core.Data;

/// <summary>Kennzahlen der Datenbank für die Systemstatus-Anzeige.</summary>
public sealed record DatabaseInfo(int SchemaVersion, bool IntegrityOk, long FileSizeBytes, IReadOnlyDictionary<string, long> RowCounts)
{
    public static readonly IReadOnlyList<string> CountedTables =
        ["recordings", "notes", "dictionary_entries", "snippets", "snippet_categories"];

    public static DatabaseInfo Collect(AppDatabase database)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        using (var connection = database.OpenConnection())
        {
            foreach (var table in CountedTables)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = $"SELECT COUNT(*) FROM {table};"; // feste Tabellennamen, keine Nutzereingabe
                counts[table] = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        var size = File.Exists(database.FilePath) ? new FileInfo(database.FilePath).Length : 0;
        return new DatabaseInfo(database.GetSchemaVersion(), database.CheckIntegrity(), size, counts);
    }
}
