namespace WhisperFlow.Core.Hardware;

public enum GpuVendor { Unknown, Nvidia, Amd, Intel, Microsoft }

public sealed record GpuInfo(
    string Name,
    GpuVendor Vendor,
    uint VendorId,
    uint DeviceId,
    long DedicatedVideoMemoryBytes,
    long SharedSystemMemoryBytes,
    bool IsSoftware)
{
    /// <summary>Diskrete GPU mit eigenem Grafikspeicher (≥ 1 GB), keine Software-/Basic-Render-GPU.</summary>
    public bool IsDiscrete => !IsSoftware && DedicatedVideoMemoryBytes >= 1L << 30;

    public static GpuVendor VendorFromId(uint vendorId) => vendorId switch
    {
        0x10DE => GpuVendor.Nvidia,
        0x1002 or 0x1022 => GpuVendor.Amd,
        0x8086 => GpuVendor.Intel,
        0x1414 => GpuVendor.Microsoft,
        _ => GpuVendor.Unknown
    };
}

public sealed record HardwareInfo(
    IReadOnlyList<GpuInfo> Gpus,
    long TotalRamBytes,
    long AvailableRamBytes,
    int LogicalProcessors,
    int PhysicalCores,
    bool SupportsAvx2)
{
    /// <summary>Die GPU, die für Whisper genutzt würde: die mit dem größten eigenen Grafikspeicher.</summary>
    public GpuInfo? PrimaryGpu => Gpus.Where(g => !g.IsSoftware).OrderByDescending(g => g.DedicatedVideoMemoryBytes).FirstOrDefault();
}

/// <summary>Ergebnis der Backend-Probe (in einem eigenen Prozess ermittelt).</summary>
public sealed record BackendAvailability(bool VulkanUsable, string VulkanDetail, bool CudaUsable, string CudaDetail, bool CpuUsable, string CpuDetail)
{
    public bool AnyGpu => VulkanUsable || CudaUsable;

    public static BackendAvailability CpuOnly(string reason) =>
        new(false, reason, false, "CUDA-Laufzeit ist in WhisperFlow nicht enthalten.", true, "CPU");
}
