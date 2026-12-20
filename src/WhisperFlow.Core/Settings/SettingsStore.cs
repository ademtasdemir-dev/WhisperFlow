using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using WhisperFlow.Core.Infrastructure;
using WhisperFlow.Core.Logging;

namespace WhisperFlow.Core.Settings;

/// <summary>
/// Lädt und speichert <see cref="AppSettings"/> als JSON (atomar). Beschädigte Dateien werden
/// gesichert (<c>settings.bad-….json</c>) und durch Standardwerte ersetzt – nie stillschweigend verworfen.
/// </summary>
public sealed class SettingsStore
{
    private const string Category = "Settings";
    private readonly object _lock = new();
    private readonly string _filePath;
    private readonly ILogger _log;
    private AppSettings _current;

    internal static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public SettingsStore(string filePath, ILogger? logger = null)
    {
        _filePath = Path.GetFullPath(filePath);
        _log = logger ?? NullLogger.Instance;
        _current = new AppSettings();
        SettingsNormalizer.Normalize(_current);
    }

    public string FilePath => _filePath;

    /// <summary>Wird nach jedem erfolgreichen Speichern ausgelöst (mit einer Kopie).</summary>
    public event EventHandler<AppSettings>? Changed;

    /// <summary>Gibt eine Kopie der aktuellen Einstellungen zurück.</summary>
    public AppSettings Current
    {
        get { lock (_lock) return Clone(_current); }
    }

    /// <summary>Lädt die Datei. Fehlt sie, werden Standardwerte angelegt und gespeichert.</summary>
    public AppSettings Load()
    {
        lock (_lock)
        {
            if (!File.Exists(_filePath))
            {
                _current = new AppSettings();
                SettingsNormalizer.Normalize(_current);
                WriteFile(_current);
                _log.Info(Category, "Keine Einstellungsdatei gefunden, Standardwerte angelegt.");
                return Clone(_current);
            }

            try
            {
                var json = File.ReadAllText(_filePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                             ?? throw new JsonException("Leere Einstellungsdatei.");

                var fileVersion = loaded.SchemaVersion;
                if (fileVersion > AppSettings.CurrentSchemaVersion)
                {
                    // Neuere Version hat geschrieben: Kopie sichern, bevor wir sie mit älterem Schema überschreiben.
                    BackupFile($"v{fileVersion}");
                    _log.Warn(Category, $"Einstellungen stammen aus neuerer Version (Schema {fileVersion}), Sicherung angelegt.");
                }

                SettingsMigrator.Migrate(loaded);
                var corrections = SettingsNormalizer.Normalize(loaded);
                _current = loaded;
                if (corrections > 0 || fileVersion != AppSettings.CurrentSchemaVersion)
                {
                    WriteFile(_current);
                    _log.Info(Category, $"Einstellungen geladen, {corrections} Wert(e) korrigiert, Schema {fileVersion} -> {AppSettings.CurrentSchemaVersion}.");
                }
                else
                {
                    _log.Info(Category, "Einstellungen geladen.");
                }
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
            {
                var backup = BackupFile("bad");
                _log.Error(Category, $"Einstellungsdatei beschädigt, gesichert als {Path.GetFileName(backup)}. Standardwerte werden verwendet.", ex);
                _current = new AppSettings();
                SettingsNormalizer.Normalize(_current);
                WriteFile(_current);
            }

            return Clone(_current);
        }
    }

    /// <summary>Speichert die übergebenen Einstellungen (nach Normalisierung) atomar.</summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AppSettings snapshot;
        lock (_lock)
        {
            var copy = Clone(settings);
            copy.SchemaVersion = AppSettings.CurrentSchemaVersion;
            SettingsNormalizer.Normalize(copy);
            WriteFile(copy);
            _current = copy;
            snapshot = Clone(copy);
        }

        Changed?.Invoke(this, snapshot);
    }

    /// <summary>Ändert die aktuellen Einstellungen über eine Funktion und speichert sie.</summary>
    public void Update(Action<AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var copy = Current;
        change(copy);
        Save(copy);
    }

    public static AppSettings Clone(AppSettings settings) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, JsonOptions), JsonOptions)!;

    public static string Serialize(AppSettings settings) => JsonSerializer.Serialize(settings, JsonOptions);

    private void WriteFile(AppSettings settings) => AtomicFile.WriteAllText(_filePath, Serialize(settings));

    private string BackupFile(string tag)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var name = $"{Path.GetFileNameWithoutExtension(_filePath)}.{tag}-{stamp}.json";
        var target = Path.Combine(Path.GetDirectoryName(_filePath)!, name);
        File.Copy(_filePath, target, overwrite: true);
        return target;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip
        };
        options.Converters.Add(new TolerantEnumConverterFactory());
        return options;
    }
}
