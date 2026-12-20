using System.ComponentModel;
using System.Runtime.InteropServices;
using WhisperFlow.Core.Logging;

namespace WhisperFlow.Core.Input;

/// <summary>
/// Globaler Tastatur-Hook (WH_KEYBOARD_LL) auf einem eigenen Thread mit Nachrichtenschleife – wie in der alten App.
/// Funktioniert bei minimiertem Fenster und in Spielen im Fenster-/Randlos-Modus. Keine Eingriffe in andere Prozesse:
/// Windows ruft den Hook in WhisperFlow selbst auf.
/// Die Auswertung (<see cref="HotkeyMatcher"/>) läuft im Hook, die Aktion selbst wird entkoppelt ausgeführt,
/// damit der Hook nie blockiert.
/// </summary>
public sealed class KeyboardHook : IDisposable
{
    private const string Category = "Hotkeys";
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmSysKeyDown = 0x0104, WmSysKeyUp = 0x0105;
    private const int WmQuit = 0x0012;
    private const uint LlkhfInjected = 0x10;

    private readonly HotkeyMatcher _matcher;
    private readonly Action<HotkeyHit> _onHit;
    private readonly ILogger _log;
    private readonly HookProc _proc;
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;

    public KeyboardHook(HotkeyMatcher matcher, Action<HotkeyHit> onHit, ILogger? logger = null)
    {
        _matcher = matcher;
        _onHit = onHit;
        _log = logger ?? NullLogger.Instance;
        _proc = HookCallback; // Referenz halten, sonst sammelt der GC den Delegaten ein
    }

    public bool IsRunning => _hook != IntPtr.Zero;

    public void Start()
    {
        if (_thread is not null) return;
        using var ready = new ManualResetEventSlim();
        Exception? error = null;
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero)
            {
                error = new Win32Exception(Marshal.GetLastWin32Error());
                ready.Set();
                return;
            }

            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        })
        {
            IsBackground = true,
            Name = "WhisperFlow Tastatur-Hook",
            Priority = ThreadPriority.AboveNormal
        };
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
        if (error is not null)
        {
            _thread = null;
            throw new InvalidOperationException("Der globale Tastatur-Hook konnte nicht eingerichtet werden.", error);
        }

        _log.Info(Category, "Globaler Tastatur-Hook aktiv.");
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var msg = wParam.ToInt32();
            var isDown = msg is WmKeyDown or WmSysKeyDown;
            var isUp = msg is WmKeyUp or WmSysKeyUp;
            if (isDown || isUp)
            {
                var data = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                var result = _matcher.Process(new KeyEvent((int)data.vkCode, isDown, (data.flags & LlkhfInjected) != 0, data.time, ReadModifiers()));
                if (result.Hit is { } hit)
                {
                    ThreadPool.UnsafeQueueUserWorkItem(static s => s.Self.SafeInvoke(s.Hit), (Self: this, Hit: hit), preferLocal: false);
                }

                if (result.Swallow)
                {
                    return 1;
                }
            }
        }

        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    /// <summary>Tatsächlich gedrückte Modifikatoren (physischer Zustand).</summary>
    private static Settings.HotkeyModifiers ReadModifiers()
    {
        static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
        var m = Settings.HotkeyModifiers.None;
        if (Down(0x10)) m |= Settings.HotkeyModifiers.Shift;
        if (Down(0x11)) m |= Settings.HotkeyModifiers.Control;
        if (Down(0x12)) m |= Settings.HotkeyModifiers.Alt;
        if (Down(0x5B) || Down(0x5C)) m |= Settings.HotkeyModifiers.Win;
        return m;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private void SafeInvoke(HotkeyHit hit)
    {
        try
        {
            _onHit(hit);
        }
        catch (Exception ex)
        {
            _log.Error(Category, $"Fehler bei Hotkey-Aktion {hit.Action}.", ex);
        }
    }

    public void Dispose()
    {
        if (_thread is null) return;
        PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        _log.Info(Category, "Globaler Tastatur-Hook beendet.");
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref Msg lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);
}
