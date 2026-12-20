using System.Runtime.InteropServices;

namespace WhisperFlow.Core.Hardware;

/// <summary>
/// Minimaler DXGI-Zugriff über COM-Vtables (nur lesend): Grafikkarten auflisten und
/// den Grafikspeicher-Verbrauch des eigenen Prozesses abfragen.
/// </summary>
internal static unsafe class Dxgi
{
    private static readonly Guid IidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IidAdapter3 = new("645967a4-1392-4310-a798-8053ce3e93fd");
    private const int DxgiErrorNotFound = unchecked((int)0x887A0002);
    private const uint FlagSoftware = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VideoMemoryInfo
    {
        public ulong Budget;
        public ulong CurrentUsage;
        public ulong AvailableForReservation;
        public ulong CurrentReservation;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(in Guid riid, out IntPtr factory);

    private static void** Vtbl(IntPtr com) => *(void***)com;

    private static uint Release(IntPtr com) => ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vtbl(com)[2])(com);

    private static int QueryInterface(IntPtr com, in Guid iid, out IntPtr result)
    {
        fixed (Guid* p = &iid)
        {
            IntPtr r;
            var hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Vtbl(com)[0])(com, p, &r);
            result = r;
            return hr;
        }
    }

    /// <summary>Ruft für jede Grafikkarte <paramref name="visit"/> mit Beschreibung und Adapterzeiger auf.</summary>
    private static void ForEachAdapter(Action<AdapterDesc1, IntPtr> visit)
    {
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(IidFactory1, out var factory));
        try
        {
            for (uint i = 0; ; i++)
            {
                IntPtr adapter;
                // IDXGIFactory1::EnumAdapters1 = Vtable-Index 12
                var hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vtbl(factory)[12])(factory, i, &adapter);
                if (hr == DxgiErrorNotFound) break;
                Marshal.ThrowExceptionForHR(hr);
                try
                {
                    var buffer = new byte[Marshal.SizeOf<AdapterDesc1>()];
                    AdapterDesc1 desc;
                    fixed (byte* raw = buffer)
                    {
                        // IDXGIAdapter1::GetDesc1 = Vtable-Index 10
                        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vtbl(adapter)[10])(adapter, raw));
                        desc = Marshal.PtrToStructure<AdapterDesc1>((IntPtr)raw);
                    }

                    visit(desc, adapter);
                }
                finally
                {
                    Release(adapter);
                }
            }
        }
        finally
        {
            Release(factory);
        }
    }

    public static IReadOnlyList<GpuInfo> EnumerateAdapters()
    {
        var list = new List<GpuInfo>();
        ForEachAdapter((d, _) => list.Add(new GpuInfo(
            d.Description.Trim(),
            GpuInfo.VendorFromId(d.VendorId),
            d.VendorId,
            d.DeviceId,
            (long)d.DedicatedVideoMemory,
            (long)d.SharedSystemMemory,
            (d.Flags & FlagSoftware) != 0 || d.VendorId == 0x1414)));
        return list;
    }

    /// <summary>
    /// Grafikspeicher, den der eigene Prozess auf der GPU mit dem größten eigenen Speicher belegt
    /// (IDXGIAdapter3::QueryVideoMemoryInfo, lokales Segment). null, wenn nicht verfügbar.
    /// </summary>
    public static (string Name, VideoMemoryInfo Info)? QueryOwnProcessUsage()
    {
        (string, VideoMemoryInfo)? best = null;
        ulong bestDedicated = 0;
        ForEachAdapter((d, adapter) =>
        {
            if ((d.Flags & FlagSoftware) != 0 || (ulong)d.DedicatedVideoMemory <= bestDedicated) return;
            if (QueryInterface(adapter, IidAdapter3, out var a3) != 0) return;
            try
            {
                VideoMemoryInfo info;
                // IDXGIAdapter3::QueryVideoMemoryInfo = Vtable-Index 14, Segment 0 = lokal
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, int, VideoMemoryInfo*, int>)Vtbl(a3)[14])(a3, 0, 0, &info) == 0)
                {
                    best = (d.Description.Trim(), info);
                    bestDedicated = (ulong)d.DedicatedVideoMemory;
                }
            }
            finally
            {
                Release(a3);
            }
        });
        return best;
    }
}
