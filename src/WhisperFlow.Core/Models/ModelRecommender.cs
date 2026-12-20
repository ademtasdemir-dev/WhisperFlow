using WhisperFlow.Core.Hardware;

namespace WhisperFlow.Core.Models;

public sealed record ModelRecommendation(
    ModelEntry Recommended,
    bool UseGpu,
    string Backend,
    string Reason,
    IReadOnlyList<(ModelEntry Model, string Note)> Alternatives);

/// <summary>
/// Nachvollziehbare Regeltabelle (TECHNIK.md §3a). Grundlage ist der eigene Grafikspeicher der
/// GPU, nicht der momentan freie (der schwankt z. B. mit Spielen). Beim Laden wird der freie Speicher zusätzlich geprüft.
/// </summary>
public static class ModelRecommender
{
    private const long GiB = 1L << 30;

    public static ModelRecommendation Recommend(HardwareInfo hw, BackendAvailability backends)
    {
        var gpu = hw.PrimaryGpu;
        var vram = gpu?.DedicatedVideoMemoryBytes ?? 0;
        var gpuBackend = backends.CudaUsable ? "CUDA" : backends.VulkanUsable ? "Vulkan" : null;
        var gb = (vram / (double)GiB).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));

        if (gpuBackend is not null && gpu is not null && vram >= 6 * GiB)
        {
            var alternatives = new List<(ModelEntry, string)>();
            if (vram >= 10 * GiB)
            {
                alternatives.Add((ModelCatalog.Get(ModelCatalog.LargeV3), "langsamer, maximale Präzision"));
            }

            alternatives.Add((ModelCatalog.Get(ModelCatalog.LargeV3TurboQ5), "kleinerer Download, fast gleich genau"));
            return new ModelRecommendation(ModelCatalog.Get(ModelCatalog.LargeV3Turbo), true, gpuBackend,
                $"{gpu.Name} mit {gb} GB Grafikspeicher, nutzbar über {gpuBackend}. Large V3 Turbo ist darauf schnell und sehr genau.",
                alternatives);
        }

        if (gpuBackend is not null && gpu is not null && vram >= 2 * GiB)
        {
            return new ModelRecommendation(ModelCatalog.Get(ModelCatalog.LargeV3TurboQ5), true, gpuBackend,
                $"{gpu.Name} mit {gb} GB Grafikspeicher über {gpuBackend}. Die komprimierte Turbo-Variante passt sicher in den Speicher.",
                [(ModelCatalog.Get(ModelCatalog.Small), "noch weniger Speicher, ungenauer")]);
        }

        var ramGb = hw.TotalRamBytes / (double)GiB;
        var why = gpuBackend is null
            ? "Keine nutzbare Grafikkarte gefunden, gerechnet wird auf dem Prozessor."
            : $"Die Grafikkarte hat nur {gb} GB, gerechnet wird auf dem Prozessor.";

        if (hw.PhysicalCores >= 8 && ramGb >= 7.5)
        {
            return new ModelRecommendation(ModelCatalog.Get(ModelCatalog.LargeV3TurboQ5), false, "CPU",
                $"{why} Mit {hw.PhysicalCores} Kernen ist die komprimierte Turbo-Variante noch flüssig.",
                [(ModelCatalog.Get(ModelCatalog.Small), "schneller, etwas ungenauer")]);
        }

        if (hw.PhysicalCores >= 4 && ramGb >= 3.5)
        {
            return new ModelRecommendation(ModelCatalog.Get(ModelCatalog.Small), false, "CPU",
                $"{why} Für {hw.PhysicalCores} Kerne ist Small der beste Kompromiss aus Tempo und Genauigkeit.",
                [(ModelCatalog.Get(ModelCatalog.Base), "schneller, ungenauer"), (ModelCatalog.Get(ModelCatalog.LargeV3TurboQ5), "genauer, deutlich langsamer")]);
        }

        return new ModelRecommendation(ModelCatalog.Get(ModelCatalog.Base), false, "CPU",
            $"{why} Bei {hw.PhysicalCores} Kernen und {ramGb:0.#} GB Arbeitsspeicher bleibt Base flüssig.",
            [(ModelCatalog.Get(ModelCatalog.Tiny), "noch schneller, deutlich ungenauer")]);
    }
}
