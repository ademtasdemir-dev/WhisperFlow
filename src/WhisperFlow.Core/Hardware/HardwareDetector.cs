using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using WhisperFlow.Core.Logging;

namespace WhisperFlow.Core.Hardware;

public interface IHardwareDetector
{
    HardwareInfo Detect();
}

/// <summary>Liest GPUs (DXGI), Arbeitsspeicher und CPU-Kerne aus. Nur lesend, keine Treiber- oder Prozesseingriffe.</summary>
public sealed class HardwareDetector(ILogger? logger = null) : IHardwareDetector
{
    private const string Category = "Hardware";
    private readonly ILogger _log = logger ?? NullLogger.Instance;

    public HardwareInfo Detect()
    {
        var gpus = new List<GpuInfo>();
        try
        {
            gpus.AddRange(Dxgi.EnumerateAdapters());
        }
        catch (Exception ex) when (ex is COMException or DllNotFoundException or EntryPointNotFoundException or InvalidCastException)
        {
            _log.Warn(Category, "DXGI-Abfrage fehlgeschlagen, GPU unbekannt.", ex);
        }

        // NVML liefert bei NVIDIA den exakten Grafikspeicher (DXGI meldet manchmal gerundete Werte).
        var nvml = Nvml.TryReadDevices();
        for (var i = 0; i < gpus.Count; i++)
        {
            var g = gpus[i];
            if (g.Vendor != GpuVendor.Nvidia) continue;
            var match = nvml.FirstOrDefault(n => string.Equals(n.Name, g.Name, StringComparison.OrdinalIgnoreCase)) ?? (nvml.Count == 1 ? nvml[0] : null);
            if (match is not null && match.TotalBytes > 0)
            {
                gpus[i] = g with { DedicatedVideoMemoryBytes = match.TotalBytes };
            }
        }

        var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        long total = 0, available = 0;
        if (GlobalMemoryStatusEx(ref memory))
        {
            total = (long)memory.ullTotalPhys;
            available = (long)memory.ullAvailPhys;
        }

        var info = new HardwareInfo(gpus, total, available, Environment.ProcessorCount, CountPhysicalCores(), Avx2.IsSupported);
        _log.Info(Category, $"Erkannt: {string.Join("; ", gpus.Select(g => $"{g.Name} {g.DedicatedVideoMemoryBytes / 1_048_576} MB"))}; RAM {total / 1_048_576} MB; {info.PhysicalCores} Kerne/{info.LogicalProcessors} Threads; AVX2 {info.SupportsAvx2}.");
        return info;
    }

    internal static int CountPhysicalCores()
    {
        const int RelationProcessorCore = 0;
        uint length = 0;
        GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
        if (length == 0) return Environment.ProcessorCount;

        var buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length))
            {
                return Environment.ProcessorCount;
            }

            var count = 0;
            var offset = 0;
            while (offset < length)
            {
                // SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX: Relationship (int), Size (uint), ...
                var size = Marshal.ReadInt32(buffer, offset + 4);
                if (size <= 0) break;
                count++;
                offset += size;
            }

            return count > 0 ? count : Environment.ProcessorCount;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(int relationshipType, IntPtr buffer, ref uint returnedLength);
}
