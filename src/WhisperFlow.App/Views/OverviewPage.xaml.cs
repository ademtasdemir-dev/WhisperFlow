using WhisperFlow.Core.Logging;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Input;
using WhisperFlow.Core.Models;
using WhisperFlow.Core.Settings;
using WhisperFlow.Core.Transcription;

using WhisperFlow.Core.Data;

namespace WhisperFlow.App.Views;

public partial class OverviewPage : UserControl
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private readonly AppServices _services;
    private readonly Action<string> _navigate;
    private DispatcherTimer? _ticker;
    private bool _syncing;
    private StackPanel? _statsHost;

    public OverviewPage(AppServices services, Action<string> navigate)
    {
        _services = services;
        _navigate = navigate;
        InitializeComponent();
        _statsHost = new StackPanel();
        Body.Children.Insert(3, _statsHost);
        InitDictation();
        RefreshStats();
    }

    private Runtime.DictationRuntime? Runtime => _services.Runtime;

    private void InitDictation()
    {
        SyncDictationSettings();
        if (Runtime is not { } rt)
        {
            DictationStateText.Text = "Diktierfunktion im Prüfmodus nicht aktiv";
            HotkeyRows.ItemsSource = HotkeyDescriptions();
            DictationCard.IsEnabled = false;
            return;
        }

        rt.Dictation.StatusChanged += (_, s) => Dispatcher.BeginInvoke(() => ShowDictationState(s.State, s.Message));
        rt.Dictation.Completed += (_, o) => Dispatcher.BeginInvoke(() => ShowOutcome(o));
        _services.Settings.Changed += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            SyncDictationSettings();
            RefreshWarnings();
        });

        _ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _ticker.Tick += (_, _) => OnTick();
        Unloaded += (_, _) => _ticker?.Stop();
        Loaded += (_, _) =>
        {
            _ticker?.Start();
            RefreshStats();
            RefreshWarnings();
        };

        LoadMicrophones();
        ShowDictationState(rt.Dictation.State, null);
        if (rt.Dictation.LastOutcome is { } last) ShowOutcome(last);
        RefreshWarnings();
    }

    private void OnTick()
    {
        if (Runtime is not { } rt) return;
        if (rt.Dictation.State is DictationState.Recording or DictationState.Paused)
        {
            DictationTimeText.Text = rt.Dictation.RecordedDuration.ToString(@"m\:ss", German);
        }

        if (DateTime.Now.Second % 5 == 0) rt.Models.RefreshVram();
    }

    private void RefreshStats()
    {
        if (_statsHost is null) return;
        _statsHost.Children.Clear();
        try
        {
            var st = new StatisticsRepository(_services.Database).Load(7);
            var saved = st.TimeSaved(_services.Settings.Current.Statistics.TypingWordsPerMinute);
            _statsHost.Children.Add(Ui.Tiles(
                Ui.Tile(st.TodayWords.ToString("N0", German), "Wörter heute"),
                Ui.Tile(st.Words.ToString("N0", German), "Wörter insgesamt"),
                Ui.Tile(st.Recordings.ToString("N0", German), "Diktate"),
                Ui.Tile(saved.TotalHours >= 1 ? $"{saved.TotalHours:0.0} h" : $"{saved.TotalMinutes:0} min", "geschätzt gespart")));
            var recent = new RecordingLibrary(_services.Database).Search(null, false, 5);
            if (recent.Count > 0)
            {
                var list = new StackPanel();
                foreach (var r in recent)
                {
                    var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                    var when = Ui.Label(Ui.Ago(r.CreatedUtc));
                    when.Width = 120;
                    row.Children.Add(when);
                    row.Children.Add(new TextBlock { Text = Ui.Preview(r.FinalText, 110), TextTrimming = TextTrimming.CharacterEllipsis });
                    list.Children.Add(row);
                }

                _statsHost.Children.Add(Ui.Card("Letzte Diktate", list, Ui.Row(Ui.Button("Alle Aufnahmen", (_, _) => _navigate("recordings")))));
            }
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _services.Log.Warn("UI", "Statistik konnte nicht geladen werden.", ex);
        }
    }
    private void RefreshWarnings()
    {
        var warnings = new List<string>();
        if (Runtime is { OtherDictationAppRunning: true })
        {
            warnings.Add("Die alte Diktier-App läuft noch. Beide Programme reagieren auf F9 – bitte die alte App beenden oder hier eine andere Taste wählen.");
        }

        if (Runtime?.HotkeyError is { } err) warnings.Add($"Globale Tasten sind nicht verfügbar: {err}");
        var issues = HotkeyValidator.Validate(_services.Settings.Current.Hotkeys).Where(i => i.IsError).ToList();
        warnings.AddRange(issues.Select(i => $"Taste für „{ActionName(i.Action)}“: {i.Message}"));

        WarningBanner.Visibility = warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        WarningText.Text = string.Join(Environment.NewLine, warnings);
    }

    // ---------- Diktat ----------

    private void SyncDictationSettings()
    {
        _syncing = true;
        var s = _services.Settings.Current;
        LangDe.IsChecked = s.Dictation.Language == "de";
        LangTr.IsChecked = s.Dictation.Language == "tr";
        LangEn.IsChecked = s.Dictation.Language == "en";
        LangAuto.IsChecked = s.Dictation.Language == "auto";
        InsertPaste.IsChecked = s.Output.InsertMethod == InsertMethod.ClipboardPaste;
        InsertType.IsChecked = s.Output.InsertMethod == InsertMethod.DirectTyping;
        HotkeyRows.ItemsSource = HotkeyDescriptions();
        _syncing = false;
    }

    private IReadOnlyList<StatusRow> HotkeyDescriptions() =>
        _services.Settings.Current.Hotkeys.Where(b => b.Enabled && b.VirtualKey != 0)
            .Select(b => new StatusRow(ActionName(b.Action), HotkeyValidator.Describe(b)))
            .ToList();

    private static string ActionName(HotkeyAction a) => a switch
    {
        HotkeyAction.ToggleRecording => "Diktat starten/stoppen",
        HotkeyAction.PauseResume => "Pause/Fortsetzen",
        HotkeyAction.Cancel => "Abbrechen",
        HotkeyAction.DictateWithCorrection => "Diktat mit Korrektur",
        HotkeyAction.QuickNote => "Schnellnotiz",
        _ => a.ToString()
    };

    private void LoadMicrophones()
    {
        _syncing = true;
        try
        {
            var devices = new List<AudioDevice> { new(string.Empty, "Windows-Standardmikrofon", false) };
            devices.AddRange(AudioDevices.ListMicrophones().Select(d => d.IsDefault ? d with { Name = d.Name + " (Standard)" } : d));
            MicrophoneBox.ItemsSource = devices;
            var id = _services.Settings.Current.Dictation.MicrophoneId;
            MicrophoneBox.SelectedItem = devices.FirstOrDefault(d => d.Id == id) ?? devices[0];
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            _services.Log.Warn("UI", "Mikrofone konnten nicht aufgelistet werden.", ex);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnMicrophoneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || MicrophoneBox.SelectedItem is not AudioDevice d) return;
        _services.Settings.Update(s => s.Dictation.MicrophoneId = d.Id);
        _services.Log.Info("UI", $"Mikrofon gewählt: {d.Name}.");
    }

    private void OnLanguageChecked(object sender, RoutedEventArgs e)
    {
        if (_syncing || sender is not RadioButton { Tag: string lang }) return;
        _services.Settings.Update(s => s.Dictation.Language = lang);
    }

    private void OnInsertChecked(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        var method = sender == InsertType ? InsertMethod.DirectTyping : InsertMethod.ClipboardPaste;
        _services.Settings.Update(s => s.Output.InsertMethod = method);
    }

    private void ShowDictationState(DictationState state, string? message)
    {
        (DictationStateText.Text, StateDot.Fill) = state switch
        {
            DictationState.Recording => ("Aufnahme läuft", (System.Windows.Media.Brush)FindResource("Brush.Danger")),
            DictationState.Paused => ("Pausiert – Audio bleibt erhalten", (System.Windows.Media.Brush)FindResource("Brush.Warning")),
            DictationState.Processing => ("Verarbeitung …", (System.Windows.Media.Brush)FindResource("Brush.Accent")),
            _ => ("Bereit", (System.Windows.Media.Brush)FindResource("Brush.Success"))
        };
        if (state == DictationState.Idle) DictationTimeText.Text = "";
        ToggleDictationButton.Content = state switch
        {
            DictationState.Recording or DictationState.Paused => "Diktat beenden",
            DictationState.Processing => "Verarbeitung läuft …",
            _ => "Diktat starten"
        };
        ToggleDictationButton.IsEnabled = state != DictationState.Processing;
    }

    private void ShowOutcome(DictationOutcome o)
    {
        if (o.FinalText is { Length: > 0 } text) LastResultText.Text = text;
        var parts = new List<string> { o.Message };
        if (o.Transcription is { } t) parts.Add($"{o.AudioDuration.TotalSeconds.ToString("0.0", German)} s Audio, erkannt in {t.TranscriptionMs} ms ({t.Backend}), Sprache {t.Language}");
        LastResultInfo.Text = string.Join(" · ", parts);
        if (o.Kind is DictationOutcomeKind.Failed or DictationOutcomeKind.NothingRecognized or DictationOutcomeKind.NotInserted)
        {
            LastResultInfo.Foreground = (System.Windows.Media.Brush)FindResource(o.Kind == DictationOutcomeKind.NothingRecognized ? "Brush.TextSecondary" : "Brush.Danger");
        }
        else
        {
            LastResultInfo.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextSecondary");
        }

        RefreshStats();
    }

    private async void OnToggleDictation(object sender, RoutedEventArgs e)
    {
        if (Runtime is not { } rt) return;
        // Über den Knopf diktiert, landet der Text im Feld „Letztes Diktat“ – eingefügt wird in das Fenster, das danach aktiv ist.
        await rt.Dictation.ToggleAsync();
    }

    private void OnCopyLast(object sender, RoutedEventArgs e)
    {
        if (Runtime?.Dictation.LastOutcome?.FinalText is { Length: > 0 } text)
        {
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Zwischenablage blockiert – ohne Folgen
            }
        }
    }
}

