namespace WhisperFlow.Core.Hardware;

/// <summary>Momentaufnahme des Grafikspeichers. Werte, die nicht ermittelbar sind, sind null.</summary>
public sealed record VramSnapshot(string GpuName, long? TotalBytes, long? UsedBytesAllProcesses, long? OwnProcessBytes)
{
    public static readonly VramSnapshot Unavailable = new("keine GPU erkannt", null, null, null);
}

public interface IVramMonitor
{
    VramSnapshot Read();
}

/// <summary>Kombiniert NVML (Gesamtbelegung der NVIDIA-GPU) und DXGI (Belegung durch WhisperFlow selbst).</summary>
public sealed class VramMonitor : IVramMonitor
{
    public VramSnapshot Read()
    {
        (string Name, Dxgi.VideoMemoryInfo Info)? own = null;
        try
        {
            own = Dxgi.QueryOwnProcessUsage();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or DllNotFoundException)
        {
        }

        var nv = Nvml.TryReadDevices();
        var device = own is { } o ? nv.FirstOrDefault(d => string.Equals(d.Name, o.Name, StringComparison.OrdinalIgnoreCase)) : null;
        device ??= nv.Count == 1 ? nv[0] : null;

        if (own is null && device is null)
        {
            return VramSnapshot.Unavailable;
        }

        return new VramSnapshot(
            own?.Name ?? device!.Name,
            device?.TotalBytes,
            device?.UsedBytes,
            own is { } x ? (long)x.Info.CurrentUsage : null);
    }
}
