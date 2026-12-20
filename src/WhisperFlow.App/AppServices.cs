using WhisperFlow.App.Themes;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Infrastructure;
using WhisperFlow.Core.Logging;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App;

/// <summary>Zentrale Dienste der laufenden App (einfacher Container, keine Magie).</summary>
public sealed class AppServices(AppPaths paths, FileLogger log, SettingsStore settings, AppDatabase database, ThemeManager themes)
{
    public AppPaths Paths { get; } = paths;
    public FileLogger Log { get; } = log;
    public SettingsStore Settings { get; } = settings;
    public AppDatabase Database { get; } = database;
    public ThemeManager Themes { get; } = themes;

    /// <summary>Diktierfunktion (nicht im Smoke-Test).</summary>
    public Runtime.DictationRuntime? Runtime { get; set; }
}
