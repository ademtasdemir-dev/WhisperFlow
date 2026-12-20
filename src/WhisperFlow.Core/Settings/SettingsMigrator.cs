namespace WhisperFlow.Core.Settings;

/// <summary>
/// Hebt ältere Einstellungsdateien schrittweise auf das aktuelle Schema.
/// Schema 1 ist die erste Version; neue Schritte werden hier ergänzt (n -> n+1).
/// </summary>
public static class SettingsMigrator
{
    private static readonly SortedDictionary<int, Action<AppSettings>> Steps = new()
    {
        // 0 -> 1: Datei mit "SchemaVersion": 0 (Vorabstand). Keine Feldänderungen nötig.
        // Fehlt das Feld ganz, gilt der Standardwert (aktuelles Schema).
        [0] = _ => { }
    };

    public static void Migrate(AppSettings settings)
    {
        if (settings.SchemaVersion < 0)
        {
            settings.SchemaVersion = 0;
        }

        while (settings.SchemaVersion < AppSettings.CurrentSchemaVersion)
        {
            if (!Steps.TryGetValue(settings.SchemaVersion, out var step))
            {
                throw new InvalidOperationException($"Kein Migrationsschritt für Einstellungsschema {settings.SchemaVersion}.");
            }

            step(settings);
            settings.SchemaVersion++;
        }

        // Neuere Schemata werden nicht zurückgestuft; beim Speichern gilt das aktuelle Schema.
        if (settings.SchemaVersion > AppSettings.CurrentSchemaVersion)
        {
            settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
        }
    }
}
