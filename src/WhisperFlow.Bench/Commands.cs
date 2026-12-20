using System.Diagnostics;
using WhisperFlow.Core.Hardware;
using WhisperFlow.Core.Models;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Bench;

internal static class Commands
{
    public static int Hardware()
    {
        var hw = new HardwareDetector().Detect();
        foreach (var g in hw.Gpus)
        {
            Console.WriteLine($"GPU  {g.Name} | Hersteller {g.Vendor} (0x{g.VendorId:X4}) | eigener Speicher {g.DedicatedVideoMemoryBytes / 1_048_576} MiB | Software {g.IsSoftware}");
        }

        Console.WriteLine($"RAM  gesamt {hw.TotalRamBytes / 1_048_576} MiB, frei {hw.AvailableRamBytes / 1_048_576} MiB");
        Console.WriteLine($"CPU  {hw.PhysicalCores} Kerne / {hw.LogicalProcessors} Threads, AVX2 {hw.SupportsAvx2}");
        var v = new VramMonitor().Read();
        Console.WriteLine($"VRAM {v.GpuName}: gesamt {v.TotalBytes / 1_048_576} MiB, belegt (alle) {v.UsedBytesAllProcesses / 1_048_576} MiB, dieser Prozess {v.OwnProcessBytes / 1_048_576} MiB");

        var backends = BackendProbe.ProbeAll(Environment.ProcessPath!, "probe");
        Console.WriteLine($"Backend Vulkan: {backends.VulkanUsable} ({backends.VulkanDetail})");
        Console.WriteLine($"Backend CUDA:   {backends.CudaUsable} ({backends.CudaDetail})");
        Console.WriteLine($"Backend CPU:    {backends.CpuUsable} ({backends.CpuDetail})");
        var rec = ModelRecommender.Recommend(hw, backends);
        Console.WriteLine($"Empfehlung: {rec.Recommended.Id} über {rec.Backend} – {rec.Reason}");
        foreach (var (m, note) in rec.Alternatives) Console.WriteLine($"  Alternative: {m.Id} ({note})");
        return 0;
    }

    public static int Probe(string library)
    {
        Console.WriteLine(BackendProbe.RunInThisProcess(library));
        return 0;
    }

    public static async Task<int> DownloadAsync(string[] args)
    {
        var entry = ModelCatalog.Get(args[0]);
        var dir = args[1];
        var cancelAfter = args.Length > 3 && args[2] == "--cancel-after-mb" ? long.Parse(args[3]) * 1_048_576 : (long?)null;
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("WhisperFlow/0.1");
        var downloader = new ModelDownloader(http);
        using var cts = new CancellationTokenSource();
        var target = Path.Combine(dir, entry.FileName);
        var watch = Stopwatch.StartNew();
        var last = 0L;
        var progress = new SyncProgress<DownloadProgress>(p =>
        {
            if (p.BytesDone - last >= 10 * 1_048_576 || p.BytesDone == p.BytesTotal)
            {
                last = p.BytesDone;
                Console.WriteLine($"  {p.BytesDone / 1_048_576,6} / {p.BytesTotal / 1_048_576} MiB  {p.Fraction:P0}  {p.BytesPerSecond / 1_048_576:0.0} MiB/s  fortgesetzt={p.Resumed}");
            }

            if (cancelAfter is { } c && p.BytesDone >= c && !cts.IsCancellationRequested)
            {
                Console.WriteLine($"  -> Abbruch bei {p.BytesDone / 1_048_576} MiB (Test)");
                cts.Cancel();
            }
        });

        try
        {
            await downloader.DownloadAsync(entry.DownloadUri, target, entry.SizeBytes, entry.Sha256, progress, cts.Token);
            Console.WriteLine($"FERTIG nach {watch.Elapsed.TotalSeconds:0.0} s: {target} (SHA-256 geprüft)");
            return 0;
        }
        catch (OperationCanceledException)
        {
            var part = ModelDownloader.PartPath(target);
            Console.WriteLine($"ABGEBROCHEN: Teil-Datei {new FileInfo(part).Length / 1_048_576} MiB bleibt zum Fortsetzen liegen.");
            return 3;
        }
    }
}

/// <summary>Progress ohne SynchronizationContext-Umweg (Konsole).</summary>
internal sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
