using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using WhisperFlow.Core.Logging;

namespace WhisperFlow.Core.Models;

public sealed record DownloadProgress(long BytesDone, long BytesTotal, double BytesPerSecond, bool Resumed)
{
    public double Fraction => BytesTotal <= 0 ? 0 : Math.Clamp((double)BytesDone / BytesTotal, 0, 1);
}

public enum DownloadFailure
{
    Network,
    ChecksumMismatch,
    NotEnoughSpace,
    ServerError,
    UnexpectedSize
}

public sealed class ModelDownloadException(DownloadFailure failure, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public DownloadFailure Failure { get; } = failure;
}

/// <summary>
/// Lädt eine Datei mit Fortsetzen (HTTP-Range) in eine <c>.part</c>-Datei, prüft Größe und SHA-256
/// und benennt sie erst danach in den Zielnamen um. Abbruch lässt die <c>.part</c>-Datei zum Fortsetzen liegen.
/// </summary>
public sealed class ModelDownloader
{
    private const string Category = "Download";
    private const int BufferSize = 1 << 20;
    private const long SpaceReserveBytes = 64L * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly ILogger _log;

    public ModelDownloader(HttpClient http, ILogger? logger = null)
    {
        _http = http;
        _log = logger ?? NullLogger.Instance;
    }

    /// <summary>Anzahl der automatischen Wiederholungen bei Netzwerkfehlern (jeweils mit Fortsetzen).</summary>
    public int MaxRetries { get; init; } = 3;

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Für Tests: freier Speicherplatz am Ziel. Standard: tatsächlicher Wert des Laufwerks.</summary>
    public Func<string, long>? FreeSpaceProvider { get; init; }

    public static string PartPath(string targetPath) => targetPath + ".part";

    public async Task DownloadAsync(
        Uri source,
        string targetPath,
        long expectedSize,
        string expectedSha256,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        targetPath = Path.GetFullPath(targetPath);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var partPath = PartPath(targetPath);

        var attempt = 0;
        while (true)
        {
            try
            {
                await DownloadOnceAsync(source, partPath, expectedSize, progress, cancellationToken).ConfigureAwait(false);
                break;
            }
            catch (ModelDownloadException ex) when (ex.Failure == DownloadFailure.Network && attempt < MaxRetries)
            {
                attempt++;
                _log.Warn(Category, $"Verbindung unterbrochen, Versuch {attempt} von {MaxRetries} setzt fort.", ex.InnerException);
                await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var actualSize = new FileInfo(partPath).Length;
        if (actualSize != expectedSize)
        {
            File.Delete(partPath);
            throw new ModelDownloadException(DownloadFailure.UnexpectedSize,
                $"Die Datei hat {actualSize} statt {expectedSize} Byte und wurde verworfen.");
        }

        var actualHash = await ComputeSha256Async(partPath, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(actualHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(partPath);
            _log.Error(Category, $"Prüfsumme falsch für {Path.GetFileName(targetPath)}: {actualHash}.");
            throw new ModelDownloadException(DownloadFailure.ChecksumMismatch,
                "Die Prüfsumme stimmt nicht. Die Datei ist beschädigt oder verändert und wurde gelöscht.");
        }

        File.Move(partPath, targetPath, overwrite: true);
        _log.Info(Category, $"{Path.GetFileName(targetPath)} geladen und geprüft (SHA-256 ok).");
    }

    private async Task DownloadOnceAsync(Uri source, string partPath, long expectedSize,
        IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        if (existing > expectedSize)
        {
            File.Delete(partPath);
            existing = 0;
        }

        if (existing == expectedSize)
        {
            progress?.Report(new DownloadProgress(existing, expectedSize, 0, Resumed: true));
            return;
        }

        var free = (FreeSpaceProvider ?? DefaultFreeSpace)(partPath);
        if (free < expectedSize - existing + SpaceReserveBytes)
        {
            throw new ModelDownloadException(DownloadFailure.NotEnoughSpace,
                $"Nicht genug Speicherplatz: benötigt {(expectedSize - existing) / 1_048_576} MB, frei {free / 1_048_576} MB.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, source);
        if (existing > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existing, null);
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new ModelDownloadException(DownloadFailure.Network, "Keine Verbindung zum Server.", ex);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                // Teil-Datei passt nicht zum Server-Stand: neu beginnen.
                File.Delete(partPath);
                throw new ModelDownloadException(DownloadFailure.Network, "Fortsetzen nicht möglich, Download beginnt neu.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new ModelDownloadException(DownloadFailure.ServerError,
                    $"Der Server antwortet mit {(int)response.StatusCode} {response.ReasonPhrase}.");
            }

            var resumed = response.StatusCode == HttpStatusCode.PartialContent && existing > 0;
            if (resumed)
            {
                var start = response.Content.Headers.ContentRange?.From;
                if (start != existing)
                {
                    File.Delete(partPath);
                    throw new ModelDownloadException(DownloadFailure.Network, "Server setzt an falscher Stelle fort, Download beginnt neu.");
                }

                _log.Info(Category, $"Setze Download bei {existing / 1_048_576} MB fort.");
            }
            else
            {
                existing = 0; // Server ignoriert Range oder neuer Download: von vorn
            }

            var announced = response.Content.Headers.ContentLength;
            if (announced is { } len && existing + len != expectedSize)
            {
                throw new ModelDownloadException(DownloadFailure.UnexpectedSize,
                    $"Der Server meldet {existing + len} statt {expectedSize} Byte.");
            }

            await using var file = new FileStream(partPath, resumed ? FileMode.Append : FileMode.Create,
                FileAccess.Write, FileShare.Read, BufferSize, FileOptions.Asynchronous);
            Stream body;
            try
            {
                body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new ModelDownloadException(DownloadFailure.Network, "Verbindung unterbrochen.", ex);
            }

            await using (body)
            {
                var buffer = new byte[BufferSize];
                var done = existing;
                var watch = Stopwatch.StartNew();
                var lastReport = TimeSpan.Zero;
                var bytesThisSession = 0L;
                progress?.Report(new DownloadProgress(done, expectedSize, 0, resumed));

                while (true)
                {
                    int read;
                    try
                    {
                        read = await body.ReadAsync(buffer, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or HttpRequestException)
                    {
                        await file.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                        throw new ModelDownloadException(DownloadFailure.Network, "Verbindung während des Downloads unterbrochen.", ex);
                    }

                    if (read == 0)
                    {
                        break;
                    }

                    if (done + read > expectedSize)
                    {
                        throw new ModelDownloadException(DownloadFailure.UnexpectedSize, "Der Server liefert mehr Daten als erwartet.");
                    }

                    await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    bytesThisSession += read;

                    if (watch.Elapsed - lastReport > TimeSpan.FromMilliseconds(200))
                    {
                        lastReport = watch.Elapsed;
                        progress?.Report(new DownloadProgress(done, expectedSize, bytesThisSession / Math.Max(0.001, watch.Elapsed.TotalSeconds), resumed));
                    }
                }

                await file.FlushAsync(ct).ConfigureAwait(false);
                progress?.Report(new DownloadProgress(done, expectedSize, bytesThisSession / Math.Max(0.001, watch.Elapsed.TotalSeconds), resumed));

                if (done < expectedSize)
                {
                    throw new ModelDownloadException(DownloadFailure.Network, "Die Verbindung wurde vorzeitig beendet.");
                }
            }
        }
    }

    public static async Task<string> ComputeSha256Async(string path, CancellationToken ct = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private static long DefaultFreeSpace(string path)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        return root is null ? long.MaxValue : new DriveInfo(root).AvailableFreeSpace;
    }
}
