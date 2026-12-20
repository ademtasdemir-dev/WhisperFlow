using System.Runtime.InteropServices;
using System.Text;

namespace WhisperFlow.Core.Hardware;

public sealed record NvmlDevice(string Name, long TotalBytes, long UsedBytes, long FreeBytes);

/// <summary>
/// NVIDIA Management Library (nvml.dll, kommt mit dem NVIDIA-Treiber). Nur lesend.
/// Fehlt die Bibliothek (keine NVIDIA-GPU), wird eine leere Liste geliefert.
/// </summary>
public static class Nvml
{
    private static readonly object Gate = new();

    public static IReadOnlyList<NvmlDevice> TryReadDevices()
    {
        lock (Gate)
        {
            try
            {
                if (nvmlInit_v2() != 0) return [];
                try
                {
                    if (nvmlDeviceGetCount_v2(out var count) != 0) return [];
                    var list = new List<NvmlDevice>();
                    for (uint i = 0; i < count; i++)
                    {
                        if (nvmlDeviceGetHandleByIndex_v2(i, out var handle) != 0) continue;
                        var nameBuffer = new byte[96];
                        var name = nvmlDeviceGetName(handle, nameBuffer, (uint)nameBuffer.Length) == 0
                            ? Encoding.UTF8.GetString(nameBuffer).TrimEnd('\0').Trim()
                            : "NVIDIA GPU";
                        if (nvmlDeviceGetMemoryInfo(handle, out var mem) == 0)
                        {
                            list.Add(new NvmlDevice(name, (long)mem.Total, (long)mem.Used, (long)mem.Free));
                        }
                    }

                    return list;
                }
                finally
                {
                    nvmlShutdown();
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return [];
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] private static extern int nvmlShutdown();
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetName(IntPtr device, byte[] name, uint length);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);
}
