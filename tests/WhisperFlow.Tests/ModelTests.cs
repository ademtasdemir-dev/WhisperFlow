using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Diagnostics;
using WhisperFlow.Core.Hardware;
using WhisperFlow.Core.Models;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Tests;

/// <summary>Minimaler HTTP-Server auf 127.0.0.1 für Download-Tests (kein Internet).</summary>
public sealed class LocalHttpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();

    public LocalHttpServer(byte[] content)
    {
        Content = content;
        _listener.Start();
        _ = Task.Run(AcceptLoop);
    }

    public byte[] Content { get; set; }
    public bool SupportRange { get; set; } = true;

    /// <summary>Drosselung: Pause nach jedem 64-KB-Block (0 = ungedrosselt).</summary>
    public int ChunkDelayMs { get; set; }

    /// <summary>Verbindung nach so vielen Bytes abbrechen (simuliert Netzabbruch); danach normal.</summary>
    public int? DropAfterBytesOnce { get; set; }

    public int StatusOverride { get; set; }
    public List<string?> RangeHeaders { get; } = [];
    public Uri Uri => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/model.bin");

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception)
            {
                return;
            }

            _ = Task.Run(() => Handle(client));
        }
    }

    private async Task Handle(TcpClient client)
    {
        using (client)
        {
            var stream = client.GetStream();
            var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
            string? range = null;
            string? line;
            var bodyLength = 0;
            while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
            {
                if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)) range = line[6..].Trim();
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) bodyLength = int.Parse(line[15..].Trim());
            }

            if (bodyLength > 0) await reader.ReadBlockAsync(new char[bodyLength], 0, bodyLength); // POST-Inhalt lesen

            lock (RangeHeaders) RangeHeaders.Add(range);
            long from = 0;
            if (SupportRange && range is not null && range.StartsWith("bytes=", StringComparison.Ordinal))
            {
                from = long.Parse(range[6..].TrimEnd('-'));
            }

            string head;
            if (StatusOverride != 0)
            {
                head = $"HTTP/1.1 {StatusOverride} Fehler\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                return;
            }

            if (from >= Content.Length && from > 0)
            {
                head = $"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{Content.Length}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                return;
            }

            var length = Content.Length - from;
            head = from > 0
                ? $"HTTP/1.1 206 Partial Content\r\nContent-Range: bytes {from}-{Content.Length - 1}/{Content.Length}\r\nContent-Length: {length}\r\nConnection: close\r\n\r\n"
                : $"HTTP/1.1 200 OK\r\nContent-Length: {length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head));

            var toSend = (int)length;
            if (DropAfterBytesOnce is { } drop)
            {
                DropAfterBytesOnce = null;
                toSend = Math.Min(toSend, drop);
                await stream.WriteAsync(Content.AsMemory((int)from, toSend));
                await stream.FlushAsync();
                client.Client.LingerState = new LingerOption(true, 0);
                return; // Verbindung bricht mitten im Inhalt ab
            }

            for (var sent = 0; sent < toSend; sent += 65536)
            {
                await stream.WriteAsync(Content.AsMemory((int)from + sent, Math.Min(65536, toSend - sent)));
                if (ChunkDelayMs > 0) await Task.Delay(ChunkDelayMs);
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
    }
}

public class ModelDownloaderTests : IDisposable
{
    private readonly TestDirectory _dir = new();
    private readonly byte[] _data = RandomNumberGenerator.GetBytes(3 * 1024 * 1024 + 123);
    private readonly HttpClient _http = new();

    private string Sha => Convert.ToHexStringLower(SHA256.HashData(_data));

    private ModelDownloader Create() => new(_http) { RetryDelay = TimeSpan.FromMilliseconds(10) };

    [Fact]
    public async Task Download_prueft_Groesse_und_Pruefsumme()
    {
        using var server = new LocalHttpServer(_data);
        var target = _dir.File("m.bin");
        var reports = new List<DownloadProgress>();
        await Create().DownloadAsync(server.Uri, target, _data.Length, Sha, new SyncProgress<DownloadProgress>(reports.Add));
        Assert.Equal(_data, File.ReadAllBytes(target));
        Assert.False(File.Exists(ModelDownloader.PartPath(target)));
        Assert.Equal(1.0, reports[^1].Fraction);
    }

    [Fact]
    public async Task Abbruch_behaelt_Teildatei_und_Fortsetzen_nutzt_Range()
    {
        using var server = new LocalHttpServer(_data) { ChunkDelayMs = 20 };
        var target = _dir.File("m.bin");
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress<DownloadProgress>(p => { if (p.BytesDone > 1_000_000) cts.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().DownloadAsync(server.Uri, target, _data.Length, Sha, progress, cts.Token));
        var partial = new FileInfo(ModelDownloader.PartPath(target)).Length;
        Assert.InRange(partial, 1_000_000, _data.Length - 1);

        server.ChunkDelayMs = 0;
        var reports = new List<DownloadProgress>();
        await Create().DownloadAsync(server.Uri, target, _data.Length, Sha, new SyncProgress<DownloadProgress>(reports.Add));
        Assert.Equal(_data, File.ReadAllBytes(target));
        Assert.Contains($"bytes={partial}-", server.RangeHeaders);
        Assert.True(reports[^1].Resumed);
    }

    [Fact]
    public async Task Server_ohne_Range_beginnt_von_vorn_korrekt()
    {
        using var server = new LocalHttpServer(_data) { SupportRange = false };
        var target = _dir.File("m.bin");
        File.WriteAllBytes(ModelDownloader.PartPath(target), _data.AsSpan(0, 500_000).ToArray());
        await Create().DownloadAsync(server.Uri, target, _data.Length, Sha);
        Assert.Equal(_data, File.ReadAllBytes(target));
    }

    [Fact]
    public async Task Netzabbruch_wird_automatisch_fortgesetzt()
    {
        using var server = new LocalHttpServer(_data) { DropAfterBytesOnce = 700_000 };
        var target = _dir.File("m.bin");
        await Create().DownloadAsync(server.Uri, target, _data.Length, Sha);
        Assert.Equal(_data, File.ReadAllBytes(target));
        Assert.True(server.RangeHeaders.Count >= 2);
    }

    [Fact]
    public async Task Falsche_Pruefsumme_loescht_Datei()
    {
        using var server = new LocalHttpServer(_data);
        var target = _dir.File("m.bin");
        var ex = await Assert.ThrowsAsync<ModelDownloadException>(() => Create().DownloadAsync(server.Uri, target, _data.Length, new string('0', 64)));
        Assert.Equal(DownloadFailure.ChecksumMismatch, ex.Failure);
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(ModelDownloader.PartPath(target)));
    }

    [Fact]
    public async Task Zu_wenig_Speicherplatz_wird_vorher_erkannt()
    {
        using var server = new LocalHttpServer(_data);
        var dl = new ModelDownloader(_http) { FreeSpaceProvider = _ => 1000 };
        var ex = await Assert.ThrowsAsync<ModelDownloadException>(() => dl.DownloadAsync(server.Uri, _dir.File("m.bin"), _data.Length, Sha));
        Assert.Equal(DownloadFailure.NotEnoughSpace, ex.Failure);
    }

    [Fact]
    public async Task Falsche_Groesse_vom_Server_wird_abgelehnt()
    {
        using var server = new LocalHttpServer(_data);
        var ex = await Assert.ThrowsAsync<ModelDownloadException>(() => Create().DownloadAsync(server.Uri, _dir.File("m.bin"), _data.Length + 5, Sha));
        Assert.Equal(DownloadFailure.UnexpectedSize, ex.Failure);
    }

    [Fact]
    public async Task Serverfehler_wird_gemeldet()
    {
        using var server = new LocalHttpServer(_data) { StatusOverride = 404 };
        var ex = await Assert.ThrowsAsync<ModelDownloadException>(() => Create().DownloadAsync(server.Uri, _dir.File("m.bin"), _data.Length, Sha));
        Assert.Equal(DownloadFailure.ServerError, ex.Failure);
    }

    public void Dispose()
    {
        _http.Dispose();
        _dir.Dispose();
    }
}

public sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
{
    public void Report(T value) => action(value);
}

public class ModelCatalogAndStoreTests : IDisposable
{
    private readonly TestDirectory _dir = new();

    [Fact]
    public void Katalog_ist_vollstaendig_und_eindeutig()
    {
        Assert.Equal(ModelCatalog.All.Count, ModelCatalog.All.Select(m => m.Id).Distinct().Count());
        Assert.All(ModelCatalog.All, m =>
        {
            Assert.Matches("^[0-9a-f]{64}$", m.Sha256);
            Assert.StartsWith("https://huggingface.co/ggerganov/whisper.cpp/resolve/main/", m.DownloadUri.ToString());
            Assert.True(m.SizeBytes > 50_000_000);
        });
        Assert.NotNull(ModelCatalog.Find("large-v3-turbo"));
        Assert.NotNull(ModelCatalog.Find("large-v3"));
    }

    [Fact]
    public void Status_unterscheidet_fehlend_teilweise_vollstaendig()
    {
        var store = new ModelStore(_dir.Path);
        var tiny = ModelCatalog.Get("tiny");
        Assert.Equal(ModelInstallState.NotInstalled, store.GetStatus(tiny).State);
        File.WriteAllBytes(ModelDownloader.PartPath(store.PathFor(tiny)), new byte[100]);
        var partial = store.GetStatus(tiny);
        Assert.Equal(ModelInstallState.Partial, partial.State);
        Assert.Equal(100, partial.PartialBytes);
        using (var fs = File.Create(store.PathFor(tiny))) fs.SetLength(tiny.SizeBytes);
        Assert.Equal(ModelInstallState.Installed, store.GetStatus(tiny).State);
        store.Delete(tiny);
        Assert.Equal(ModelInstallState.NotInstalled, store.GetStatus(tiny).State);
    }

    [Fact]
    public async Task Import_unbekannter_Datei_wird_abgelehnt()
    {
        var store = new ModelStore(_dir.File("models"));
        var src = _dir.File("fremd.bin");
        File.WriteAllBytes(src, new byte[1000]);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(src));
        Assert.DoesNotContain(store.GetAll(), s => s.State == ModelInstallState.Installed);
    }

    public void Dispose() => _dir.Dispose();
}

public class ModelRecommenderTests
{
    private static HardwareInfo Hw(long vramGiB, int cores = 16, long ramGiB = 32, GpuVendor vendor = GpuVendor.Nvidia) =>
        new(vramGiB > 0 ? [new GpuInfo("Test-GPU", vendor, 0x10DE, 1, vramGiB << 30, 16L << 30, false)] : [],
            ramGiB << 30, ramGiB << 29, cores * 2, cores, true);

    private static readonly BackendAvailability Gpu = new(true, "ok", false, "nicht enthalten", true, "ok");
    private static readonly BackendAvailability CpuOnly = BackendAvailability.CpuOnly("kein Vulkan");

    [Fact]
    public void RTX_4080_bekommt_Large_V3_Turbo_auf_GPU()
    {
        var r = ModelRecommender.Recommend(Hw(16), Gpu);
        Assert.Equal("large-v3-turbo", r.Recommended.Id);
        Assert.True(r.UseGpu);
        Assert.Contains(r.Alternatives, a => a.Model.Id == "large-v3");
    }

    [Fact]
    public void Kleine_GPU_bekommt_quantisiertes_Modell()
    {
        var r = ModelRecommender.Recommend(Hw(4), Gpu);
        Assert.Equal("large-v3-turbo-q5_0", r.Recommended.Id);
        Assert.DoesNotContain(r.Alternatives, a => a.Model.Id == "large-v3");
    }

    [Theory]
    [InlineData(16, 32, "large-v3-turbo-q5_0")]
    [InlineData(4, 8, "small")]
    [InlineData(2, 4, "base")]
    public void Ohne_GPU_nach_CPU_und_RAM(int cores, int ram, string expected) =>
        Assert.Equal(expected, ModelRecommender.Recommend(Hw(0, cores, ram), CpuOnly).Recommended.Id);

    [Fact]
    public void GPU_ohne_nutzbares_Backend_faellt_auf_CPU_zurueck()
    {
        var r = ModelRecommender.Recommend(Hw(16), CpuOnly);
        Assert.False(r.UseGpu);
        Assert.False(string.IsNullOrWhiteSpace(r.Reason));
    }
}

public class CasingAnalyzerTests
{
    [Fact]
    public void Identischer_Text_hat_keine_Fehler()
    {
        var r = CasingAnalyzer.Compare("Der Zug kommt. Wir warten.", "Der Zug kommt. Wir warten.");
        Assert.Equal(0, r.CasingErrors);
        Assert.Equal(0, r.WordErrors);
        Assert.Equal(5, r.MatchedWords);
        Assert.Equal(2, r.SentenceStarts);
    }

    [Fact]
    public void Kleingeschriebenes_Substantiv_wird_erkannt()
    {
        var r = CasingAnalyzer.Compare("Der Zug hat Verspätung.", "Der zug hat verspätung.");
        Assert.Equal(2, r.CapitalizedInnerLower);
        Assert.Equal(2, r.CasingErrors);
    }

    [Fact]
    public void Kleiner_Satzanfang_und_grosses_Kleinwort()
    {
        var r = CasingAnalyzer.Compare("Wir gehen heute.", "wir Gehen heute.");
        Assert.Equal(1, r.SentenceStartsLower);
        Assert.Equal(1, r.LowercaseInnerUpper);
    }

    [Fact]
    public void Punkt_statt_Komma_ist_kein_Schreibfehler()
    {
        var r = CasingAnalyzer.Compare("Ich bin gleich da, der Zug kommt.", "Ich bin gleich da. Der Zug kommt.");
        Assert.Equal(0, r.CasingErrors);
        Assert.Equal(1, r.PunctuationShifts);
    }

    [Fact]
    public void Komma_statt_Punkt_mit_kleinem_Funktionswort_ist_kein_Schreibfehler()
    {
        var r = CasingAnalyzer.Compare("Ich komme. Die Bahn fährt.", "Ich komme, die Bahn fährt.");
        Assert.Equal(0, r.CasingErrors);
        Assert.Equal(1, r.PunctuationShifts);
    }

    [Fact]
    public void Wortfehler_werden_ohne_Schreibweise_gezaehlt()
    {
        var r = CasingAnalyzer.Compare("Wir treffen uns morgen", "wir treffen euch morgen früh");
        Assert.Equal(2, r.WordErrors);
    }
}

public class WavAndProbeTests : IDisposable
{
    private readonly TestDirectory _dir = new();

    [Fact]
    public void Wav_Schreiben_und_Lesen()
    {
        var samples = Enumerable.Range(0, 1600).Select(i => (float)Math.Sin(i / 10.0) * 0.5f).ToArray();
        var path = _dir.File("a.wav");
        WavFile.WriteMono16(path, samples);
        var (read, rate) = WavFile.ReadMono(path);
        Assert.Equal(16000, rate);
        Assert.Equal(samples.Length, read.Length);
        Assert.All(samples.Zip(read), p => Assert.InRange(p.First - p.Second, -0.0001f, 0.0001f));
    }

    [Fact]
    public void Probe_Ausgabe_wird_gelesen_und_Muell_ignoriert()
    {
        var ok = BackendProbe.ParseOutput("ggml log\nWFPROBE {\"Library\":\"vulkan\",\"Loaded\":true,\"LoadedLibrary\":\"Vulkan\",\"GpuDeviceFound\":true,\"Detail\":\"RTX\"}\n");
        Assert.NotNull(ok);
        Assert.True(ok.GpuDeviceFound);
        Assert.Null(BackendProbe.ParseOutput("abgestürzt"));
        Assert.Null(BackendProbe.ParseOutput("WFPROBE {kaputt"));
    }

    [Fact]
    public void Stilvorgabe_nur_fuer_feste_Sprache()
    {
        Assert.Equal(StylePrompts.German, StylePrompts.For("de"));
        Assert.Equal(StylePrompts.Turkish, StylePrompts.For("tr"));
        Assert.Null(StylePrompts.For("auto"));
    }

    public void Dispose() => _dir.Dispose();
}
