using WhisperFlow.Core.Logging;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Settings;
using MediaColor = System.Windows.Media.Color;

namespace WhisperFlow.App;

/// <summary>
/// Symbol im Infobereich. Übernommen aus der alten App (NotifyIcon, Statuspunkt im Logo, Menü-Farben für Dark/Light),
/// angepasst: WhisperFlow-Logo, Modus Schnell/Korrektur, Overlay an/aus, ohne Update-Prüfung.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly AppServices _services;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _toggleItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _fastItem;
    private readonly ToolStripMenuItem _correctionItem;
    private readonly ToolStripMenuItem _overlayItem;
    private readonly ToolStripMenuItem _copyLastItem;
    private readonly Icon _idleIcon;
    private readonly Icon _recordingIcon;
    private readonly Icon _pausedIcon;
    private readonly Icon _processingIcon;
    private bool _disposed;

    public event EventHandler? OpenRequested;
    public event EventHandler? ExitRequested;

    public TrayIcon(AppServices services)
    {
        _services = services;
        var size = SystemInformation.SmallIconSize.Width;
        _idleIcon = MakeIcon(size, null);
        _recordingIcon = MakeIcon(size, MediaColor.FromRgb(0xFF, 0x4D, 0x45));
        _pausedIcon = MakeIcon(size, MediaColor.FromRgb(0xF5, 0xB8, 0x3D));
        _processingIcon = MakeIcon(size, Branding.Acid);

        _statusItem = new ToolStripMenuItem("Bereit") { Enabled = false };
        _toggleItem = new ToolStripMenuItem("Diktat starten");
        _toggleItem.Click += (_, _) => Run(d => d.ToggleAsync(MainTarget()));
        _pauseItem = new ToolStripMenuItem("Pause / Fortsetzen") { Enabled = false };
        _pauseItem.Click += (_, _) => Run(d => d.PauseResumeAsync());
        _copyLastItem = new ToolStripMenuItem("Letztes Diktat kopieren") { Enabled = false };
        _copyLastItem.Click += (_, _) =>
        {
            if (_services.Runtime?.Dictation.LastOutcome?.FinalText is { Length: > 0 } text) Views.Ui.CopyToClipboard(text);
        };
        _fastItem = new ToolStripMenuItem("Modus: Schnell (ohne Nachbearbeitung)");
        _fastItem.Click += (_, _) => _services.Settings.Update(s => s.Dictation.ProcessingMode = ProcessingMode.Fast);
        _correctionItem = new ToolStripMenuItem("Modus: Korrektur");
        _correctionItem.Click += (_, _) => _services.Settings.Update(s => s.Dictation.ProcessingMode = ProcessingMode.Correction);
        _overlayItem = new ToolStripMenuItem("Overlay anzeigen");
        _overlayItem.Click += (_, _) => _services.Settings.Update(s => s.Overlay.Enabled = !s.Overlay.Enabled);
        var open = new ToolStripMenuItem("WhisperFlow öffnen");
        open.Font = new Font(open.Font, System.Drawing.FontStyle.Bold);
        open.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
        var exit = new ToolStripMenuItem("Beenden");
        exit.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu = new ContextMenuStrip();
        _menu.Items.AddRange([_statusItem, new ToolStripSeparator(), _toggleItem, _pauseItem, _copyLastItem, new ToolStripSeparator(),
            _fastItem, _correctionItem, _overlayItem, new ToolStripSeparator(), open, exit]);

        _notifyIcon = new NotifyIcon { Icon = _idleIcon, Text = "WhisperFlow", Visible = true, ContextMenuStrip = _menu };
        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        ApplyTheme();
        SyncSettings();
        _services.Settings.Changed += (_, _) => Post(SyncSettings);
        _services.Themes.EffectiveThemeChanged += (_, _) => Post(ApplyTheme);
        if (_services.Runtime is { } rt)
        {
            rt.Dictation.StatusChanged += (_, s) => Post(() => ShowState(s.State));
            rt.Dictation.Completed += (_, o) => Post(() =>
            {
                _copyLastItem.Enabled = o.FinalText is { Length: > 0 };
                if (ShouldNotifyError(_services.Settings.Current.General, o.Kind)) ShowBalloon("WhisperFlow", o.Message, ToolTipIcon.Warning);
            });
        }
    }

    private static void Post(Action action) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(action);

    private DictationTarget MainTarget() =>
        _services.Settings.Current.Dictation.ProcessingMode == ProcessingMode.Correction ? DictationTarget.InsertWithCorrection : DictationTarget.Insert;

    private void Run(Func<DictationController, Task> action)
    {
        if (_services.Runtime is { } rt)
        {
            action(rt.Dictation).ContinueWith(t => _services.Log.Error("Tray", "Aktion fehlgeschlagen.", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    private void SyncSettings()
    {
        var s = _services.Settings.Current;
        _fastItem.Checked = s.Dictation.ProcessingMode == ProcessingMode.Fast;
        _correctionItem.Checked = s.Dictation.ProcessingMode == ProcessingMode.Correction;
        _overlayItem.Checked = s.Overlay.Enabled;
        var key = s.Hotkeys.FirstOrDefault(h => h is { Action: HotkeyAction.ToggleRecording, Enabled: true });
        var tip = key is null ? "WhisperFlow" : $"WhisperFlow – Diktat mit {Core.Input.HotkeyValidator.Describe(key)}";
        _notifyIcon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    private void ShowState(DictationState state)
    {
        _statusItem.Text = state switch
        {
            DictationState.Recording => "Aufnahme läuft",
            DictationState.Paused => "Pausiert",
            DictationState.Processing => "Verarbeitung …",
            _ => "Bereit"
        };
        _toggleItem.Text = state is DictationState.Recording or DictationState.Paused ? "Diktat beenden" : "Diktat starten";
        _toggleItem.Enabled = state != DictationState.Processing;
        _pauseItem.Enabled = state is DictationState.Recording or DictationState.Paused;
        _pauseItem.Text = state == DictationState.Paused ? "Fortsetzen" : "Pause";
        _notifyIcon.Icon = state switch
        {
            DictationState.Recording => _recordingIcon,
            DictationState.Paused => _pausedIcon,
            DictationState.Processing => _processingIcon,
            _ => _idleIcon
        };
    }

    /// <summary>Windows-Benachrichtigung nach einem Diktat nur bei Fehlern und nur, wenn eingeschaltet (Standard aus).</summary>
    internal static bool ShouldNotifyError(GeneralSettings settings, DictationOutcomeKind kind) =>
        settings.ShowErrorNotifications && kind is DictationOutcomeKind.Failed or DictationOutcomeKind.NotInserted;

    /// <summary>Anzahl angezeigter Hinweis-Blasen (Selbsttest).</summary>
    internal int BalloonsShown { get; private set; }

    public void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        BalloonsShown++;
        _services.Log.Info("Tray", $"Hinweis angezeigt: {title}");
        try
        {
            _notifyIcon.ShowBalloonTip(4000, title, message, icon);
        }
        catch (InvalidOperationException)
        {
            // Infobereich nicht verfügbar
        }
    }

    private void ApplyTheme()
    {
        var dark = _services.Themes.Effective == AppTheme.Dark;
        _menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors(dark)) { RoundedEdges = true };
        _menu.BackColor = dark ? Color.FromArgb(0x14, 0x1A, 0x17) : Color.White;
        _menu.ForeColor = dark ? Color.FromArgb(0xF4, 0xF7, 0xF2) : Color.FromArgb(0x0E, 0x13, 0x11);
        foreach (ToolStripItem item in _menu.Items) item.ForeColor = _menu.ForeColor;
    }

    private static Icon MakeIcon(int size, MediaColor? dot)
    {
        using var ms = new MemoryStream(Branding.Ico([size], dot));
        return new Icon(ms, size, size);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _idleIcon.Dispose();
        _recordingIcon.Dispose();
        _pausedIcon.Dispose();
        _processingIcon.Dispose();
    }

    private sealed class MenuColors(bool dark) : ProfessionalColorTable
    {
        private readonly Color _bg = dark ? Color.FromArgb(0x14, 0x1A, 0x17) : Color.White;
        private readonly Color _hover = dark ? Color.FromArgb(0x1B, 0x2A, 0x14) : Color.FromArgb(0xEC, 0xF5, 0xE0);
        private readonly Color _border = dark ? Color.FromArgb(0x29, 0x35, 0x2D) : Color.FromArgb(0xCF, 0xD8, 0xD0);

        public override Color ToolStripDropDownBackground => _bg;
        public override Color ImageMarginGradientBegin => _bg;
        public override Color ImageMarginGradientMiddle => _bg;
        public override Color ImageMarginGradientEnd => _bg;
        public override Color MenuBorder => _border;
        public override Color MenuItemBorder => _hover;
        public override Color MenuItemSelected => _hover;
        public override Color MenuItemSelectedGradientBegin => _hover;
        public override Color MenuItemSelectedGradientEnd => _hover;
        public override Color SeparatorDark => _border;
        public override Color SeparatorLight => _bg;
        public override Color CheckBackground => _hover;
        public override Color CheckSelectedBackground => _hover;
        public override Color CheckPressedBackground => _hover;
    }
}
