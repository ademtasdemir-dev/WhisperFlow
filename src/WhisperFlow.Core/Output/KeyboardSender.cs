using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WhisperFlow.Core.Output;

public sealed record ForegroundInfo(IntPtr Window, int ProcessId, string ProcessName, bool LikelyElevated);

public interface IKeyboardSender
{
    void SendPaste();
    void TypeText(string text);

    /// <summary>Wartet, bis Strg/Alt/Umschalt/Win losgelassen sind (sonst würde z. B. Strg+Umschalt+V gesendet).</summary>
    Task<bool> WaitForModifiersReleasedAsync(TimeSpan timeout, CancellationToken ct);

    ForegroundInfo GetForeground();
}

/// <summary>Tastatureingaben über SendInput – wie in der alten App, keine Eingriffe in Zielprozesse.</summary>
public sealed class Win32KeyboardSender : IKeyboardSender
{
    private const ushort VkControl = 0x11, VkV = 0x56, VkReturn = 0x0D, VkTab = 0x09;
    private const uint KeyeventfKeyup = 0x0002, KeyeventfUnicode = 0x0004;

    public void SendPaste()
    {
        var inputs = new[] { Key(VkControl, false), Key(VkV, false), Key(VkV, true), Key(VkControl, true) };
        Send(inputs);
    }

    public void TypeText(string text)
    {
        var inputs = new List<Input>(text.Length * 2);
        foreach (var ch in text.Replace("\r\n", "\n"))
        {
            switch (ch)
            {
                case '\r':
                    continue;
                case '\n':
                    inputs.Add(Key(VkReturn, false));
                    inputs.Add(Key(VkReturn, true));
                    break;
                case '\t':
                    inputs.Add(Key(VkTab, false));
                    inputs.Add(Key(VkTab, true));
                    break;
                default:
                    inputs.Add(Unicode(ch, false));
                    inputs.Add(Unicode(ch, true));
                    break;
            }
        }

        // In Blöcken senden, damit langsame Zielprogramme nichts verlieren.
        for (var i = 0; i < inputs.Count; i += 200)
        {
            Send(inputs.Skip(i).Take(200).ToArray());
            Thread.Sleep(5);
        }
    }

    public async Task<bool> WaitForModifiersReleasedAsync(TimeSpan timeout, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            if (!(Down(0x10) || Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C))) return true;
            await Task.Delay(15, ct).ConfigureAwait(false);
        }

        return false;
    }

    public ForegroundInfo GetForeground()
    {
        var hwnd = GetForegroundWindow();
        GetWindowThreadProcessId(hwnd, out var pid);
        var name = string.Empty;
        var elevated = false;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            name = p.ProcessName;
        }
        catch (ArgumentException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        var handle = OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, pid);
        if (handle != IntPtr.Zero)
        {
            try
            {
                if (OpenProcessToken(handle, 0x0008 /*TOKEN_QUERY*/, out var token))
                {
                    try
                    {
                        elevated = GetTokenInformation(token, 20 /*TokenElevation*/, out var elevation, 4, out _) && elevation != 0;
                    }
                    finally
                    {
                        CloseHandle(token);
                    }
                }
                else
                {
                    // Zugriff verweigert: Zielprozess läuft mit höheren Rechten.
                    elevated = Marshal.GetLastWin32Error() == 5 && !IsSelfElevated();
                }
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        return new ForegroundInfo(hwnd, (int)pid, name, elevated);
    }

    private static bool IsSelfElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static void Send(Input[] inputs)
    {
        if (inputs.Length == 0) return;
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent != inputs.Length)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Tastatureingabe wurde von Windows blockiert.");
        }
    }

    private static Input Key(ushort vk, bool up) => new()
    {
        Type = 1,
        Ki = new KeybdInput { Vk = vk, Scan = (ushort)MapVirtualKey(vk, 0), Flags = up ? KeyeventfKeyup : 0 }
    };

    private static Input Unicode(char ch, bool up) => new()
    {
        Type = 1,
        Ki = new KeybdInput { Vk = 0, Scan = ch, Flags = KeyeventfUnicode | (up ? KeyeventfKeyup : 0) }
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    // INPUT: Typ + Union. Die Union ist so groß wie MOUSEINPUT (auf x64 32 Byte), daher Platzhalter.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public KeybdInput Ki;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint uCode, uint uMapType);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int length, out int returned);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
