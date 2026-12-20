using System.Globalization;
using System.Runtime.InteropServices;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Views;

public sealed record StatusRow(string Label, string Value);

/// <summary>Daten für die (vorläufige) Systemstatus-Seite.</summary>
public static class SystemStatus
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static IReadOnlyList<StatusRow> CollectGeneral(AppServices services)
    {
        var settings = services.Settings.Current;
        return
        [
            new("Version", AppInfo.Version),
            new(".NET", RuntimeInformation.FrameworkDescription),
            new("Betriebssystem", RuntimeInformation.OSDescription),
            new("Datenordner", services.Paths.Root),
            new("Einstellungen", services.Paths.SettingsFile),
            new("Protokoll", services.Log.CurrentFilePath),
            new("Darstellung", ThemeLabel(settings.General.Theme, services.Themes.Effective))
        ];
    }

    public static IReadOnlyList<StatusRow> CollectDatabase(AppServices services)
    {
        var info = DatabaseInfo.Collect(services.Database);
        return
        [
            new("Datei", services.Database.FilePath),
            new("Schema-Version", info.SchemaVersion.ToString(German)),
            new("Integrität", info.IntegrityOk ? "in Ordnung" : "FEHLER – Protokoll prüfen"),
            new("Größe", FormatBytes(info.FileSizeBytes)),
            new("Aufnahmen", info.RowCounts["recordings"].ToString("N0", German)),
            new("Notizen", info.RowCounts["notes"].ToString("N0", German)),
            new("Wörterbuch-Einträge", info.RowCounts["dictionary_entries"].ToString("N0", German)),
            new("Textbausteine", info.RowCounts["snippets"].ToString("N0", German))
        ];
    }

    public static string ThemeLabel(AppTheme requested, AppTheme effective) => requested switch
    {
        AppTheme.Dark => "Dunkel",
        AppTheme.Light => "Hell",
        _ => effective == AppTheme.Light ? "Wie Windows (zurzeit hell)" : "Wie Windows (zurzeit dunkel)"
    };

    public static string FormatBytes(long bytes)
    {
        string[] units = ["Byte", "KB", "MB", "GB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes.ToString(German)} {units[0]}" : $"{value.ToString("0.0", German)} {units[unit]}";
    }
}
