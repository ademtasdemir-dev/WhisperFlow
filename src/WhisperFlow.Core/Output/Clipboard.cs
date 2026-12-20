using System.Runtime.InteropServices;
using System.Text;

namespace WhisperFlow.Core.Output;

/// <summary>Gesicherter Inhalt der Zwischenablage (alle sicher kopierbaren Formate).</summary>
public sealed class ClipboardSnapshot
{
    public ClipboardSnapshot(IReadOnlyList<(uint Format, byte[] Data)> formats, bool complete, int skippedFormats)
    {
        Formats = formats;
        IsComplete = complete;
        SkippedFormats = skippedFormats;
    }

    public IReadOnlyList<(uint Format, byte[] Data)> Formats { get; }

    /// <summary>false, wenn Formate wegen Größe nicht gesichert werden konnten – dann darf die Zwischenablage nicht überschrieben werden.</summary>
    public bool IsComplete { get; }

    /// <summary>Formate ohne kopierbare Speicherdaten (z. B. GDI-Handles), die Windows aus anderen Formaten wieder erzeugt.</summary>
    public int SkippedFormats { get; }

    public bool IsEmpty => Formats.Count == 0;

    public long TotalBytes => Formats.Sum(f => (long)f.Data.Length);
}

public interface IClipboardService
{
    ClipboardSnapshot Capture(long maxBytes);

    /// <summary>Setzt Text. <paramref name="temporary"/>: vom Windows-Zwischenablageverlauf und Cloud-Sync ausnehmen.</summary>
    /// <returns>Sequenznummer der Zwischenablage nach dem Setzen.</returns>
    uint SetText(string text, bool temporary);

    void Restore(ClipboardSnapshot snapshot);

    uint SequenceNumber { get; }

    string? GetText();
}

/// <summary>Win32-Zwischenablage. Leert die Zwischenablage nie ohne sie direkt neu zu befüllen.</summary>
public sealed class Win32Clipboard : IClipboardService
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    // Formate mit GDI-/Sonder-Handles statt Speicherblöcken: nicht kopierbar, werden von Windows synthetisiert.
    private static readonly HashSet<uint> HandleFormats = [2 /*BITMAP*/, 3 /*METAFILEPICT*/, 9 /*PALETTE*/, 14 /*ENHMETAFILE*/, 0x80, 0x82, 0x83, 0x8E];

    // Aus CF_UNICODETEXT synthetisiert: nicht separat sichern, sonst passen sie nach dem Wiederherstellen nicht zusammen.
    private static readonly HashSet<uint> SynthesizedFromUnicode = [1 /*TEXT*/, 7 /*OEMTEXT*/, 16 /*LOCALE*/];

    public uint SequenceNumber => GetClipboardSequenceNumber();

    public ClipboardSnapshot Capture(long maxBytes)
    {
        using var _ = OpenWithRetry();
        var formats = new List<(uint, byte[])>();
        var skipped = 0;
        var complete = true;
        long total = 0;
        var hasUnicode = IsClipboardFormatAvailable(CfUnicodeText);

        for (uint f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f))
        {
            if (HandleFormats.Contains(f) || f is >= 0x200 and <= 0x3FF || (hasUnicode && SynthesizedFromUnicode.Contains(f)))
            {
                skipped++;
                continue;
            }

            var handle = GetClipboardData(f);
            if (handle == IntPtr.Zero)
            {
                skipped++;
                continue;
            }

            var size = (long)GlobalSize(handle);
            if (size <= 0)
            {
                skipped++;
                continue;
            }

            if (total + size > maxBytes)
            {
                complete = false;
                break;
            }

            var ptr = GlobalLock(handle);
            if (ptr == IntPtr.Zero)
            {
                skipped++;
                continue;
            }

            try
            {
                var data = new byte[size];
                Marshal.Copy(ptr, data, 0, (int)size);
                formats.Add((f, data));
                total += size;
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }

        return new ClipboardSnapshot(formats, complete, skipped);
    }

    public uint SetText(string text, bool temporary)
    {
        using (OpenWithRetry())
        {
            if (!EmptyClipboard()) throw new InvalidOperationException("Zwischenablage konnte nicht übernommen werden.");
            SetBytes(CfUnicodeText, Encoding.Unicode.GetBytes(text + "\0"));
            if (temporary)
            {
                // Dokumentierte Windows-Formate: nicht in den Verlauf (Win+V), nicht in die Cloud, nicht von Überwachungsprogrammen erfassen.
                SetBytes(RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"), [0]);
                SetBytes(RegisterClipboardFormat("CanIncludeInClipboardHistory"), BitConverter.GetBytes(0));
                SetBytes(RegisterClipboardFormat("CanUploadToCloudClipboard"), BitConverter.GetBytes(0));
            }
        }

        return GetClipboardSequenceNumber();
    }

    public void Restore(ClipboardSnapshot snapshot)
    {
        if (snapshot.IsEmpty) return; // nie leeren
        using (OpenWithRetry())
        {
            if (!EmptyClipboard()) throw new InvalidOperationException("Zwischenablage konnte nicht übernommen werden.");
            foreach (var (format, data) in snapshot.Formats)
            {
                SetBytes(format, data);
            }
        }
    }

    public string? GetText()
    {
        using var _ = OpenWithRetry();
        var handle = GetClipboardData(CfUnicodeText);
        if (handle == IntPtr.Zero) return null;
        var ptr = GlobalLock(handle);
        if (ptr == IntPtr.Zero) return null;
        try
        {
            return Marshal.PtrToStringUni(ptr);
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static void SetBytes(uint format, byte[] data)
    {
        var h = GlobalAlloc(GmemMoveable, (nuint)Math.Max(1, data.Length));
        if (h == IntPtr.Zero) throw new OutOfMemoryException("Kein Speicher für die Zwischenablage.");
        var p = GlobalLock(h);
        try
        {
            Marshal.Copy(data, 0, p, data.Length);
        }
        finally
        {
            GlobalUnlock(h);
        }

        if (SetClipboardData(format, h) == IntPtr.Zero)
        {
            GlobalFree(h); // nur bei Fehler selbst freigeben, sonst gehört der Speicher Windows
            throw new InvalidOperationException($"Format {format} konnte nicht gesetzt werden (Fehler {Marshal.GetLastWin32Error()}).");
        }
    }

    private static ClipboardLease OpenWithRetry()
    {
        // Ein unsichtbares Nachrichtenfenster als Besitzer: Mit OpenClipboard(NULL) wäre der Besitzer nach EmptyClipboard
        // leer, und SetClipboardData darf laut Windows-Dokumentation dann fehlschlagen.
        var owner = CreateWindowEx(0, "STATIC", "WhisperFlow Zwischenablage", 0, 0, 0, 0, 0, new IntPtr(-3) /*HWND_MESSAGE*/, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        // Andere Programme halten die Zwischenablage oft kurz offen.
        for (var i = 0; i < 20; i++)
        {
            if (OpenClipboard(owner)) return new ClipboardLease(owner);
            Thread.Sleep(15);
        }

        if (owner != IntPtr.Zero) DestroyWindow(owner);
        throw new InvalidOperationException("Die Zwischenablage ist durch ein anderes Programm blockiert.");
    }

    private readonly struct ClipboardLease(IntPtr owner) : IDisposable
    {
        public void Dispose()
        {
            CloseClipboard();
            if (owner != IntPtr.Zero) DestroyWindow(owner);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetClipboardData(uint uFormat);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint RegisterClipboardFormat(string lpszFormat);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalFree(IntPtr hMem);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nuint GlobalSize(IntPtr hMem);
}
