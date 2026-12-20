using System.Diagnostics;
using System.Text;
using System.Text.Json;
using WhisperFlow.Core.Hardware;
using Whisper.net;
using Whisper.net.LibraryLoader;
using Whisper.net.Logger;

namespace WhisperFlow.Core.Transcription;

public sealed record ProbeResult(string Library, bool Loaded, string? LoadedLibrary, bool GpuDeviceFound, string Detail);

/// <summary>
/// Prüft, ob eine native Whisper-Laufzeit wirklich lädt. Läuft in einem eigenen Kindprozess,
/// weil eine einmal geladene native Bibliothek im Prozess nicht wieder entladen werden kann.
/// </summary>
public static class BackendProbe
{
    public const string ResultPrefix = "WFPROBE ";

    /// <summary>Im Kindprozess aufrufen. Gibt eine Zeile "WFPROBE {json}" zurück.</summary>
    public static string RunInThisProcess(string library)
    {
        var lib = library.ToLowerInvariant() switch
        {
            "vulkan" => RuntimeLibrary.Vulkan,
            "cuda" => RuntimeLibrary.Cuda,
            _ => RuntimeLibrary.Cpu
        };

        var log = new StringBuilder();
        using var subscription = LogProvider.AddLogger((level, text) =>
        {
            lock (log)
            {
                log.Append(text);
                if (text is null || !text.EndsWith('\n')) log.Append('\n');
            }
        });

        ProbeResult result;
        try
        {
            RuntimeOptions.RuntimeLibraryOrder = [lib];
            var info = WhisperFactory.GetRuntimeInfo();
            var loaded = RuntimeOptions.LoadedLibrary;
            string logText;
            lock (log) logText = log.ToString();
            var deviceLine = FindVulkanDeviceLine(logText + "\n" + info);
            var ok = loaded == lib;
            var gpu = lib switch
            {
                RuntimeLibrary.Vulkan => ok && deviceLine is not null,
                RuntimeLibrary.Cuda => ok,
                _ => false
            };
            var detail = lib == RuntimeLibrary.Vulkan
                ? deviceLine ?? (ok ? "Vulkan-Bibliothek geladen, aber kein Vulkan-Gerät gemeldet" : "nicht geladen")
                : ok ? "geladen" : "nicht geladen";
            result = new ProbeResult(library, ok, loaded?.ToString(), gpu, detail);
        }
        catch (Exception ex)
        {
            result = new ProbeResult(library, false, null, false, $"{ex.GetType().Name}: {ex.Message}");
        }

        return ResultPrefix + JsonSerializer.Serialize(result);
    }

    internal static string? FindVulkanDeviceLine(string text)
    {
        // ggml-vulkan meldet z. B. "ggml_vulkan: Found 1 Vulkan devices:" und "ggml_vulkan: 0 = NVIDIA GeForce RTX 4080 (NVIDIA) | uma: 0 ..."
        string? found = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("ggml_vulkan: 0 = ", StringComparison.Ordinal))
            {
                return line["ggml_vulkan: ".Length..];
            }

            if (found is null && line.StartsWith("ggml_vulkan: Found ", StringComparison.Ordinal) && !line.StartsWith("ggml_vulkan: Found 0", StringComparison.Ordinal))
            {
                found = line["ggml_vulkan: ".Length..].TrimEnd(':');
            }
        }

        return found;
    }

    public static ProbeResult? ParseOutput(string stdout)
    {
        foreach (var line in stdout.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith(ResultPrefix, StringComparison.Ordinal))
            {
                try
                {
                    return JsonSerializer.Deserialize<ProbeResult>(t[ResultPrefix.Length..]);
                }
                catch (JsonException)
                {
                    return null;
                }
            }
        }

        return null;
    }

    /// <summary>Startet je Backend einen Kindprozess <c>exe probeArgument library</c> und wertet das Ergebnis aus.</summary>
    public static BackendAvailability ProbeAll(string exePath, string probeArgumentPrefix, TimeSpan? timeout = null)
    {
        var vulkan = RunChild(exePath, probeArgumentPrefix, "vulkan", timeout ?? TimeSpan.FromSeconds(30));
        var cpu = RunChild(exePath, probeArgumentPrefix, "cpu", timeout ?? TimeSpan.FromSeconds(30));
        return new BackendAvailability(
            vulkan?.GpuDeviceFound == true, vulkan?.Detail ?? "Probe ohne Ergebnis",
            false, "CUDA-Laufzeit ist in WhisperFlow nicht enthalten (Vulkan nutzt NVIDIA-Karten mit dem normalen Treiber).",
            cpu?.Loaded == true, cpu?.Detail ?? "Probe ohne Ergebnis");
    }

    private static ProbeResult? RunChild(string exePath, string prefix, string library, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        // Präfix kann ein Unterbefehl ("probe") oder eine Option ("--probe-backend=") sein.
        if (prefix.EndsWith('='))
        {
            psi.ArgumentList.Add(prefix + library);
        }
        else
        {
            psi.ArgumentList.Add(prefix);
            psi.ArgumentList.Add(library);
        }

        try
        {
            using var p = Process.Start(psi);
            if (p is null) return null;
            var stdout = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeout))
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return new ProbeResult(library, false, null, false, "Zeitüberschreitung");
            }

            return ParseOutput(stdout.GetAwaiter().GetResult()) ?? new ProbeResult(library, false, null, false, $"kein Ergebnis (Exit {p.ExitCode})");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new ProbeResult(library, false, null, false, ex.Message);
        }
    }
}
