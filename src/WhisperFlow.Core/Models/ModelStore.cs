using WhisperFlow.Core.Logging;

namespace WhisperFlow.Core.Models;

public enum ModelInstallState { NotInstalled, Partial, Installed }

public sealed record ModelStatus(ModelEntry Entry, ModelInstallState State, long PartialBytes, string Path);

/// <summary>Verwaltet die Modelldateien im Modellordner (installiert, teilweise geladen, importiert, gelöscht).</summary>
public sealed class ModelStore
{
    private const string Category = "Models";
    private readonly ILogger _log;

    public ModelStore(string directory, ILogger? logger = null)
    {
        Directory = System.IO.Path.GetFullPath(directory);
        _log = logger ?? NullLogger.Instance;
    }

    public string Directory { get; }

    public string PathFor(ModelEntry entry) => System.IO.Path.Combine(Directory, entry.FileName);

    /// <summary>Installiert = Datei vorhanden und Größe stimmt (die Prüfsumme wurde beim Download/Import geprüft).</summary>
    public ModelStatus GetStatus(ModelEntry entry)
    {
        var path = PathFor(entry);
        if (File.Exists(path) && new FileInfo(path).Length == entry.SizeBytes)
        {
            return new ModelStatus(entry, ModelInstallState.Installed, entry.SizeBytes, path);
        }

        var part = ModelDownloader.PartPath(path);
        if (File.Exists(part))
        {
            return new ModelStatus(entry, ModelInstallState.Partial, new FileInfo(part).Length, path);
        }

        return new ModelStatus(entry, ModelInstallState.NotInstalled, 0, path);
    }

    public IReadOnlyList<ModelStatus> GetAll() => ModelCatalog.All.Select(GetStatus).ToList();

    public bool IsInstalled(string? modelId) =>
        ModelCatalog.Find(modelId) is { } entry && GetStatus(entry).State == ModelInstallState.Installed;

    public void Delete(ModelEntry entry)
    {
        var path = PathFor(entry);
        foreach (var file in new[] { path, ModelDownloader.PartPath(path) })
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }

        _log.Info(Category, $"Modell {entry.Id} gelöscht.");
    }

    /// <summary>
    /// Übernimmt eine vorhandene .bin-Datei, wenn ihre SHA-256 zu einem Katalogmodell passt (Kopie, Original bleibt).
    /// </summary>
    public async Task<ModelEntry> ImportAsync(string sourceFile, CancellationToken ct = default)
    {
        var hash = await ModelDownloader.ComputeSha256Async(sourceFile, ct).ConfigureAwait(false);
        var entry = ModelCatalog.FindBySha256(hash)
                    ?? throw new InvalidDataException("Die Datei entspricht keinem bekannten Whisper-Modell (Prüfsumme unbekannt).");

        System.IO.Directory.CreateDirectory(Directory);
        var target = PathFor(entry);
        var temp = target + ".import";
        File.Copy(sourceFile, temp, overwrite: true);
        File.Move(temp, target, overwrite: true);
        _log.Info(Category, $"Modell {entry.Id} importiert (Prüfsumme ok).");
        return entry;
    }
}
