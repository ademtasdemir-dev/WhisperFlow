using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Overlay;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Overlay;

/// <summary>
/// Kompaktes Aufnahme-Overlay. Grundlage ist das Overlay-Fenster der alten App (nie Fokus stehlen, klickdurchlässig,
/// Toolfenster), erweitert um: STRG + Ziehen, Knöpfe nur mit STRG, Position pro Monitor in Gerätepixeln (DPI-/Mehrmonitor-fest),
/// 5 Designs, Zustände Aufnahme/Pause/Verarbeitung/Bereit/Fehler. Zeichnet nur während Aufnahme/Verarbeitung (≤ 30 fps).
/// </summary>
public sealed class OverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000, WsExToolWindow = 0x00000080, WsExTransparent = 0x00000020, WsExTopmost = 0x00000008;
    private const int VkControl = 0x11;

    private readonly AppServices _services;
    private readonly DictationController _dictation;
    private readonly OverlayVisual _visual = new();
    private readonly DispatcherTimer _frameTimer;
    private readonly DispatcherTimer _ctrlTimer;
    private readonly DispatcherTimer _hideTimer;
    private IntPtr _hwnd;
    private bool _clickThrough = true;

    public OverlayWindow(AppServices services, DictationController dictation)
    {
        _services = services;
        _dictation = dictation;
        Title = "WhisperFlow Overlay";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Content = _visual;

        _frameTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _frameTimer.Tick += (_, _) =>
        {
            _visual.SetElapsed(_dictation.RecordedDuration);
            _visual.Tick();
        };
        _ctrlTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _ctrlTimer.Tick += (_, _) => UpdateClickThrough();
        _hideTimer = new DispatcherTimer();
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (_services.Settings.Current.Overlay.ShowWhenIdle) SetVisualState(OverlayState.Ready, null);
            else HideOverlay();
        };

        ApplySettings();
        _services.Settings.Changed += (_, _) => Dispatcher.BeginInvoke(ApplySettings);
        _services.Themes.EffectiveThemeChanged += (_, _) => Dispatcher.BeginInvoke(ApplySettings);
        _dictation.StatusChanged += (_, s) => Dispatcher.BeginInvoke(() => OnStatus(s));
        _dictation.Level += (_, level) => _visual.Levels.Push(level);
        _dictation.Completed += (_, o) => Dispatcher.BeginInvoke(() => OnCompleted(o));
    }

    /// <summary>Klick auf eine Fehlermeldung (öffnet das Hauptfenster mit Details).</summary>
    public event EventHandler? ErrorClicked;

    public OverlayVisual Visual => _visual;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        // Nie den Eingabefokus stehlen und Klicks durchlassen (wie in der alten App).
        SetWindowLong(_hwnd, GwlExStyle, GetWindowLong(_hwnd, GwlExStyle) | WsExNoActivate | WsExToolWindow | WsExTransparent | WsExTopmost);
    }

    public void ApplySettings()
    {
        var s = _services.Settings.Current.Overlay;
        Opacity = Math.Clamp(s.Opacity, 0.2, 1.0);
        _visual.Configure(s, _services.Themes.Effective == AppTheme.Dark);
        if (!s.Enabled)
        {
            HideOverlay();
            return;
        }

        if (s.ShowWhenIdle && _dictation.State == DictationState.Idle && !IsVisible) SetVisualState(OverlayState.Ready, null);
        else if (!s.ShowWhenIdle && _dictation.State == DictationState.Idle && _visual.State == OverlayState.Ready && !_hideTimer.IsEnabled) HideOverlay();
        else if (IsVisible) Dispatcher.BeginInvoke(PlaceOnScreen, DispatcherPriority.Loaded);
    }

    private void OnStatus(DictationStatus status)
    {
        if (!_services.Settings.Current.Overlay.Enabled) return;
        _hideTimer.Stop();
        switch (status.State)
        {
            case DictationState.Recording:
                if (_visual.State is OverlayState.Ready or OverlayState.Error) _visual.Levels.Clear();
                SetVisualState(OverlayState.Recording, null);
                break;
            case DictationState.Paused:
                SetVisualState(OverlayState.Paused, null);
                break;
            case DictationState.Processing:
                SetVisualState(OverlayState.Processing, null);
                break;
        }
    }

    private void OnCompleted(DictationOutcome outcome)
    {
        var settings = _services.Settings.Current.Overlay;
        switch (outcome.Kind)
        {
            case DictationOutcomeKind.Failed:
            case DictationOutcomeKind.NotInserted:
                if (!ShouldShowError(settings)) return;
                SetVisualState(OverlayState.Error, Shorten(outcome.Message));
                StartHide(5000);
                return;
            case DictationOutcomeKind.Inserted:
                if (!settings.Enabled) return;
                SetVisualState(OverlayState.Ready, "Fertig");
                StartHide(1200);
                return;
            case DictationOutcomeKind.SavedAsNote:
                if (!settings.Enabled) return;
                SetVisualState(OverlayState.Ready, "Als Notiz gespeichert");
                StartHide(1500);
                return;
            case DictationOutcomeKind.NothingRecognized:
                if (!settings.Enabled) return;
                SetVisualState(OverlayState.Ready, "Kein Text erkannt");
                StartHide(1500);
                return;
            default:
                if (!settings.Enabled) return;
                SetVisualState(OverlayState.Ready, "Abgebrochen");
                StartHide(900);
                return;
        }
    }

    /// <summary>Fehler im Overlay: nur wenn das Overlay an ist, oder ausdrücklich auch im ausgeschalteten Zustand (Standard aus).</summary>
    internal static bool ShouldShowError(OverlaySettings settings) => settings.Enabled || settings.ShowErrorsWhenDisabled;

    private static string Shorten(string message)
    {
        var line = message.Split('\n')[0].Trim();
        return line.Length > 60 ? line[..57] + "…" : line;
    }

    private void StartHide(int ms)
    {
        _hideTimer.Interval = TimeSpan.FromMilliseconds(ms);
        _hideTimer.Start();
    }

    public void SetVisualState(OverlayState state, string? message)
    {
        _visual.SetState(state, message);
        _visual.SetElapsed(_dictation.RecordedDuration);
        if (state is OverlayState.Recording or OverlayState.Processing) _frameTimer.Start();
        else _frameTimer.Stop();
        _visual.InvalidateMeasure();
        ShowOverlay();
        UpdateClickThrough();
    }

    private void ShowOverlay()
    {
        var wasVisible = IsVisible;
        if (!wasVisible)
        {
            new WindowInteropHelper(this).EnsureHandle();
            Show();
        }

        _ctrlTimer.Start();
        // Nach dem Layout platzieren (Größe kann sich mit dem Zustand ändern).
        Dispatcher.BeginInvoke(PlaceOnScreen, DispatcherPriority.Loaded);
    }

    public void HideOverlay()
    {
        _frameTimer.Stop();
        _ctrlTimer.Stop();
        _hideTimer.Stop();
        if (IsVisible) Hide();
    }

    /// <summary>Positioniert auf dem Monitor des aktiven Fensters: gespeicherte Position oder unten mittig.</summary>
    private void PlaceOnScreen()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        var foreground = GetForegroundWindow();
        var monitor = MonitorFromWindow(foreground == IntPtr.Zero ? _hwnd : foreground, 2);
        if (!TryGetMonitor(monitor, out var device, out var work)) return;
        var dpi = GetMonitorDpi(monitor);
        var width = (int)Math.Round(ActualWidth * dpi);
        var height = (int)Math.Round(ActualHeight * dpi);
        var placements = _services.Settings.Current.Overlay.Placements;
        var (x, y) = placements.TryGetValue(device, out var p)
            ? OverlayLayout.FromPlacement(p, work, width, height)
            : OverlayLayout.DefaultPosition(work, width, height, dpi);
        SetWindowPos(_hwnd, new IntPtr(-1), x, y, 0, 0, 0x0001 | 0x0010); // HWND_TOPMOST, NOSIZE | NOACTIVATE
    }

    private void SavePlacement()
    {
        if (!GetWindowRect(_hwnd, out var r)) return;
        var monitor = MonitorFromWindow(_hwnd, 2);
        if (!TryGetMonitor(monitor, out var device, out var work)) return;
        var placement = OverlayLayout.ToPlacement(r.Left, r.Top, work, r.Right - r.Left, r.Bottom - r.Top);
        _services.Settings.Update(s => s.Overlay.Placements[device] = placement);
    }

    /// <summary>Greifbar nur mit gedrückter STRG-Taste oder bei einer Fehlermeldung; sonst gehen Klicks durch.</summary>
    private void UpdateClickThrough()
    {
        if (_hwnd == IntPtr.Zero) return;
        var grab = (GetAsyncKeyState(VkControl) & 0x8000) != 0 || _visual.State == OverlayState.Error;
        if (grab == !_clickThrough) return;
        _clickThrough = !grab;
        var ex = GetWindowLong(_hwnd, GwlExStyle);
        SetWindowLong(_hwnd, GwlExStyle, grab ? ex & ~WsExTransparent : ex | WsExTransparent);
        Cursor = grab ? Cursors.SizeAll : null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (!ctrl)
        {
            if (_visual.State == OverlayState.Error) ErrorClicked?.Invoke(this, EventArgs.Empty);
            return;
        }

        var pos = e.GetPosition(_visual);
        if (_visual.PauseButtonRect.Contains(pos))
        {
            _ = _dictation.PauseResumeAsync();
            return;
        }

        if (_visual.StopButtonRect.Contains(pos))
        {
            _ = _dictation.ToggleAsync(_dictation.Target);
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            return; // Maustaste schon losgelassen
        }

        SavePlacement();
    }

    private static bool TryGetMonitor(IntPtr monitor, out string device, out PixelRect work)
    {
        var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            device = string.Empty;
            work = default;
            return false;
        }

        device = info.Device;
        work = new PixelRect(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        return true;
    }

    private static double GetMonitorDpi(IntPtr monitor) =>
        GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0 && dpiX > 0 ? dpiX / 96.0 : 1.0;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
}
