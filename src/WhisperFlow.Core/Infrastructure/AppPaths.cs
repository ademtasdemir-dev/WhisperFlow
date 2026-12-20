namespace WhisperFlow.Core.Infrastructure;

/// <summary>
/// Alle Datenpfade von WhisperFlow. Standard: <c>%LocalAppData%\WhisperFlow</c>.
/// Mit <c>--data-dir="…"</c> lässt sich ein eigener Ordner setzen (portabel, Tests).
/// </summary>
public sealed class AppPaths
{
    public const string AppFolderName = "WhisperFlow";
    public const string DataDirArgument = "--data-dir=";

    public AppPaths(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            throw new ArgumentException("Datenordner darf nicht leer sein.", nameof(rootDirectory));
        }

        Root = Path.GetFullPath(rootDirectory);
    }

    public string Root { get; }
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string DatabaseFile => Path.Combine(Root, "whisperflow.db");
    public string LogsDirectory => Path.Combine(Root, "logs");
    public string AudioDirectory => Path.Combine(Root, "audio");
    public string ModelsDirectory => Path.Combine(Root, "models");
    public string BackupDirectory => Path.Combine(Root, "backup");

    /// <summary>Legt alle benötigten Unterordner an (idempotent).</summary>
    public AppPaths EnsureCreated()
    {
        foreach (var dir in new[] { Root, LogsDirectory, AudioDirectory, ModelsDirectory, BackupDirectory })
        {
            Directory.CreateDirectory(dir);
        }

        return this;
    }

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName);

    /// <summary>Liest <c>--data-dir=</c> aus den Startargumenten, sonst Standardordner.</summary>
    public static AppPaths FromArguments(IEnumerable<string> args)
    {
        var custom = TryGetDataDirArgument(args);
        return new AppPaths(custom ?? DefaultRoot);
    }

    internal static string? TryGetDataDirArgument(IEnumerable<string> args)
    {
        foreach (var arg in args)
        {
            if (arg.StartsWith(DataDirArgument, StringComparison.OrdinalIgnoreCase))
            {
                var value = arg[DataDirArgument.Length..].Trim().Trim('"').Trim();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }

        return null;
    }
}
