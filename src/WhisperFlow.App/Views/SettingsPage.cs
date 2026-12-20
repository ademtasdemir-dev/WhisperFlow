using WhisperFlow.Core.Logging;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WhisperFlow.Core.Input;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Views;

/// <summary>Einstellungen: Allgemein, Diktat, Tasten, Einfügen/Zwischenablage, Korrektur, Verlauf/Datenschutz, Info.</summary>
public sealed class SettingsPage : UserControl, IRefreshablePage
{
    private readonly AppServices _services;
    private readonly StackPanel _hotkeys = new();
    private readonly TextBlock _hotkeyStatus = Ui.Label("");
    private readonly ItemsControl _infoRows = new();
    private readonly ItemsControl _dbRows = new();

    public SettingsPage(AppServices services)
    {
        _services = services;
        Ui.Page("Einstellungen", null, out var body);
        var s = services.Settings.Current;

        body.Children.Add(Ui.Card("Allgemein",
            Ui.Field("Darstellung", Ui.Segment([(AppTheme.Dark, "Dunkel"), (AppTheme.Light, "Hell"), (AppTheme.System, "Wie Windows")], s.General.Theme, v =>
            {
                Update(x => x.General.Theme = v);
                _services.Themes.Apply(v);
            })),
            Ui.Switch("Mit Windows starten", s.General.StartWithWindows, v =>
            {
                Update(x => x.General.StartWithWindows = v);
                Autostart.Apply(v, _services.Log);
            }),
            Ui.Switch("Beim Start nur im Infobereich (Tray) starten", s.General.StartMinimizedToTray, v => Update(x => x.General.StartMinimizedToTray = v)),
            Ui.Switch("Fenster schließen = in den Infobereich (WhisperFlow läuft weiter)", s.General.CloseToTray, v => Update(x => x.General.CloseToTray = v)),
            Ui.Switch("Töne bei Diktat-Ereignissen (Einzelheiten unten)", s.General.PlayFeedbackSounds, v => Update(x => x.General.PlayFeedbackSounds = v)),
            new SoundSettingsPanel(services),
            Ui.Switch("Hinweis beim Schließen mit X anzeigen", s.General.ShowTrayHintOnClose, v => Update(x => x.General.ShowTrayHintOnClose = v)),
            Ui.Switch("Windows-Benachrichtigung bei Diktatfehlern", s.General.ShowErrorNotifications, v => Update(x => x.General.ShowErrorNotifications = v)),
            Ui.Switch("Fehler im Overlay zeigen, auch wenn das Overlay aus ist", s.Overlay.ShowErrorsWhenDisabled, v => Update(x => x.Overlay.ShowErrorsWhenDisabled = v))));

        body.Children.Add(Ui.Card("Diktat",
            Ui.Field("Mikrofon", new MicrophonePicker(services), "„Windows-Standardmikrofon“ folgt automatisch der Auswahl in Windows. Mit „Pegel testen“ sehen Sie, ob das Mikrofon Sie hört."),
            Ui.Field("Taste Diktat", Ui.Segment([(RecordingMode.Toggle, "Drücken = Start, nochmal = Stopp"), (RecordingMode.PushToTalk, "Gedrückt halten (Push-to-Talk)")], s.Dictation.RecordingMode, v => Update(x => x.Dictation.RecordingMode = v))),
            Ui.Field("Modus", Ui.Segment([(ProcessingMode.Fast, "Schnell"), (ProcessingMode.Correction, "Korrektur")], s.Dictation.ProcessingMode, v => Update(x => x.Dictation.ProcessingMode = v)),
                "Schnell: ohne Nachbearbeitung, minimale Wartezeit. Korrektur: Groß-/Kleinschreibung und Zeichensetzung (optional Grammatik per lokalem Sprachmodell), ohne Inhalt oder Sprache zu ändern. Das Wörterbuch gilt in beiden Modi."),
            Ui.Field("Sprache", Ui.Combo([("de", "Deutsch"), ("tr", "Türkisch"), ("en", "Englisch"), ("auto", "Automatisch erkennen")], s.Dictation.Language, v => Update(x => x.Dictation.Language = v), 240),
                "Es wird nie übersetzt. „Automatisch“ erkennt die Sprache pro Diktat."),
            Ui.Field("Mindestlänge (ms)", Ui.Number(s.Dictation.MinRecordingMs, v => Update(x => x.Dictation.MinRecordingMs = v)), "Kürzere Aufnahmen (z. B. versehentlicher Tastendruck) werden verworfen.")));

        body.Children.Add(Ui.Card("Tastenkürzel", Ui.Label("Die Tasten wirken in jedem Programm, auch wenn WhisperFlow minimiert ist. Esc bricht nur ab, solange ein Diktat läuft – sonst geht Esc normal an das Programm.", new Thickness(0, 0, 0, 8)),
            _hotkeys, _hotkeyStatus, Ui.Row(Ui.Button("Alle auf Standard zurücksetzen", (_, _) =>
            {
                Update(x => x.Hotkeys = AppSettings.DefaultHotkeys());
                BuildHotkeys();
            }))));

        body.Children.Add(Ui.Card("Einfügen und Zwischenablage",
            Ui.Field("Einfügen über", Ui.Segment([(InsertMethod.ClipboardPaste, "Zwischenablage (Strg+V)"), (InsertMethod.DirectTyping, "Direkt tippen")], s.Output.InsertMethod, v => Update(x => x.Output.InsertMethod = v)),
                "„Direkt tippen“ berührt die Zwischenablage gar nicht, ist aber bei langen Texten langsamer."),
            Ui.Field("Danach in der Zwischenablage", Ui.Segment([(ClipboardAfterInsert.RestorePrevious, "Vorherigen Inhalt wiederherstellen"), (ClipboardAfterInsert.KeepDictation, "Diktat behalten")], s.Output.ClipboardAfterInsert, v => Update(x => x.Output.ClipboardAfterInsert = v)),
                "Die Zwischenablage wird nie still geleert. Wurde sie in der Zwischenzeit von Ihnen geändert, bleibt Ihre Änderung."),
            Ui.Field("Verzögerung Wiederherstellen (ms)", Ui.Number(s.Output.ClipboardRestoreDelayMs, v => Update(x => x.Output.ClipboardRestoreDelayMs = v)), "Langsame Programme brauchen etwas Zeit zum Einfügen (Standard 250)."),
            Ui.Switch("Leerzeichen nach dem eingefügten Text", s.Output.AppendTrailingSpace, v => Update(x => x.Output.AppendTrailingSpace = v))));

        body.Children.Add(Ui.Card("Korrekturmodus",
            Ui.Switch("Regeln: Satzanfänge groß, Leerzeichen und Satzzeichen ordnen", s.Correction.RulesEnabled, v => Update(x => x.Correction.RulesEnabled = v)),
            Ui.Switch("Schlusspunkt ergänzen (ab drei Wörtern)", s.Correction.AddFinalPeriod, v => Update(x => x.Correction.AddFinalPeriod = v)),
            Ui.Label("Das optionale lokale Sprachmodell richten Sie unter „KI-Modelle“ ein.", new Thickness(0, 6, 0, 0))));

        body.Children.Add(Ui.Card("Verlauf und Datenschutz",
            Ui.Label("Alles bleibt auf diesem PC. Keine Cloud, keine Telemetrie. Netzwerk nur für Modell-Downloads, die Sie starten.", new Thickness(0, 0, 0, 8)),
            Ui.Switch("Diktate im Verlauf speichern", s.History.SaveHistory, v => Update(x => x.History.SaveHistory = v)),
            Ui.Switch("Audio der Diktate speichern (zum Nachhören)", s.History.SaveAudio, v => Update(x => x.History.SaveAudio = v)),
            Ui.Field("Audio löschen nach (Tagen)", Ui.Number(s.History.AudioRetentionDays, v => Update(x => x.History.AudioRetentionDays = v)), "0 = nie automatisch löschen."),
            Ui.Switch("Erkennungsdetails speichern (Segmente mit Sicherheitswerten, für Fehleranalyse)", s.Diagnostics.SaveRawSegments, v => Update(x => x.Diagnostics.SaveRawSegments = v)),
            Ui.Switch("Ausführliches Protokoll (ohne Diktatinhalt; wirkt nach Neustart)", s.Diagnostics.VerboseLogging, v => Update(x => x.Diagnostics.VerboseLogging = v))));

        _infoRows.ItemTemplate = RowTemplate();
        _dbRows.ItemTemplate = RowTemplate();
        body.Children.Add(Ui.Card("Info", _infoRows, _dbRows,
            Ui.Row(Ui.Button("Datenordner öffnen", (_, _) => Open(_services.Paths.Root)), Ui.Button("Protokolle öffnen", (_, _) => Open(_services.Paths.LogsDirectory)))));
        Content = Ui.Scroll(body);
        BuildHotkeys();
        RefreshPage();
    }

    public void RefreshPage()
    {
        _infoRows.ItemsSource = SystemStatus.CollectGeneral(_services);
        _dbRows.ItemsSource = SystemStatus.CollectDatabase(_services);
    }

    private void Update(Action<AppSettings> change) => _services.Settings.Update(change);

    private static DataTemplate RowTemplate()
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(MarginProperty, new Thickness(0, 3, 0, 3));
        var c1 = new FrameworkElementFactory(typeof(ColumnDefinition));
        c1.SetValue(ColumnDefinition.WidthProperty, new GridLength(220));
        var c2 = new FrameworkElementFactory(typeof(ColumnDefinition));
        grid.AppendChild(c1);
        grid.AppendChild(c2);
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(StatusRow.Label)));
        label.SetResourceReference(StyleProperty, "Text.Label");
        var value = new FrameworkElementFactory(typeof(TextBlock));
        value.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(StatusRow.Value)));
        value.SetValue(Grid.ColumnProperty, 1);
        value.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        grid.AppendChild(label);
        grid.AppendChild(value);
        return new DataTemplate { VisualTree = grid };
    }

    private void BuildHotkeys()
    {
        _hotkeys.Children.Clear();
        var bindings = _services.Settings.Current.Hotkeys;
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var b = bindings.FirstOrDefault(x => x.Action == action);
            var text = b is { Enabled: true, VirtualKey: not 0 } ? HotkeyValidator.Describe(b) : "aus";
            var keyText = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, MinWidth = 170, VerticalAlignment = VerticalAlignment.Center };
            var a = action;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(keyText);
            row.Children.Add(Ui.Button("Ändern …", (_, _) => Capture(a)));
            row.Children.Add(Ui.Button(b is { Enabled: true } ? "Ausschalten" : "Einschalten", (_, _) =>
            {
                Update(x =>
                {
                    var bb = x.Hotkeys.FirstOrDefault(h => h.Action == a);
                    if (bb is null) x.Hotkeys.Add(AppSettings.DefaultHotkeys().First(h => h.Action == a));
                    else bb.Enabled = !bb.Enabled;
                });
                BuildHotkeys();
            }));
            _hotkeys.Children.Add(Ui.Field(ActionName(action), row));
        }

        var issues = HotkeyValidator.Validate(_services.Settings.Current.Hotkeys);
        _hotkeyStatus.Text = string.Join(Environment.NewLine, issues.Select(i => $"{(i.IsError ? "Fehler" : "Hinweis")} bei „{ActionName(i.Action)}“: {i.Message}"));
        _hotkeyStatus.Margin = new Thickness(0, issues.Count > 0 ? 8 : 0, 0, 0);
    }

    /// <summary>Wartet auf die nächste Tastenkombination. Globale Tasten sind währenddessen ausgesetzt.</summary>
    private void Capture(HotkeyAction action)
    {
        var dialog = new Window
        {
            Title = $"Taste für „{ActionName(action)}“",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(this),
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        dialog.SetResourceReference(StyleProperty, "Window.Base");
        var hint = Ui.Text("Drücken Sie jetzt die gewünschte Tastenkombination (z. B. F9, Strg+F9 oder Strg+Umschalt+N). Esc = abbrechen.");
        var result = Ui.Label("", new Thickness(0, 10, 0, 0));
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(hint);
        panel.Children.Add(result);
        dialog.Content = new Border { Child = panel }.Fg("Brush.TextPrimary");
        ((Border)dialog.Content).SetResourceReference(Border.BackgroundProperty, "Brush.WindowBackground");

        dialog.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
            var mods = HotkeyModifiers.None;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) mods |= HotkeyModifiers.Control;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) mods |= HotkeyModifiers.Shift;
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) mods |= HotkeyModifiers.Alt;
            if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) mods |= HotkeyModifiers.Win;
            if (key == Key.Escape && mods == HotkeyModifiers.None && action != HotkeyAction.Cancel)
            {
                dialog.Close();
                return;
            }

            var vk = KeyInterop.VirtualKeyFromKey(key);
            var candidate = _services.Settings.Current.Hotkeys.Select(h => new HotkeyBinding { Action = h.Action, Modifiers = h.Modifiers, VirtualKey = h.VirtualKey, Enabled = h.Enabled }).ToList();
            var target = candidate.FirstOrDefault(h => h.Action == action);
            if (target is null) candidate.Add(target = new HotkeyBinding { Action = action });
            target.Modifiers = mods;
            target.VirtualKey = vk;
            target.Enabled = true;
            var errors = HotkeyValidator.Validate(candidate).Where(i => i.IsError && i.Action == action).ToList();
            if (errors.Count > 0)
            {
                result.Text = $"{HotkeyValidator.Describe(target)}: {errors[0].Message} Bitte eine andere Kombination drücken.";
                return;
            }

            Update(x => x.Hotkeys = candidate);
            dialog.Close();
        };

        if (_services.Runtime is { } rt) rt.HotkeysSuspended = true;
        try
        {
            dialog.ShowDialog();
        }
        finally
        {
            if (_services.Runtime is { } rt2) rt2.HotkeysSuspended = false;
        }

        BuildHotkeys();
    }

    public static string ActionName(HotkeyAction a) => a switch
    {
        HotkeyAction.ToggleRecording => "Diktat starten/stoppen",
        HotkeyAction.PauseResume => "Pause/Fortsetzen",
        HotkeyAction.Cancel => "Abbrechen",
        HotkeyAction.DictateWithCorrection => "Diktat mit Korrektur",
        HotkeyAction.QuickNote => "Schnellnotiz",
        _ => a.ToString()
    };

    private void Open(string path)
    {
        try
        {
            System.IO.Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _services.Log.Warn("UI", "Ordner konnte nicht geöffnet werden.", ex);
        }
    }
}
