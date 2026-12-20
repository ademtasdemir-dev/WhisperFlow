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

namespace WhisperFlow.App.Views;

/// <summary>Auswahl-Eintrag für die Modellliste der Einrichtung.</summary>
public sealed class ModelChoice(ModelEntry entry, string tag, string detail, bool installed)
{
    public ModelEntry Entry { get; } = entry;
    public string Title => Entry.DisplayName;
    public string Tag { get; } = tag;
    public string Detail { get; } = detail;
    public bool Installed { get; } = installed;
    public bool IsSelected { get; set; }
}

public partial class ShellView
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private DispatcherTimer? _ticker;
    private CancellationTokenSource? _downloadCts;
    private bool _syncing;
    private bool _forceSetup;

    private Runtime.DictationRuntime? Runtime => _services.Runtime;

    private void InitDictation()
    {
        SyncDictationSettings();
        if (Runtime is not { } rt)
        {
            DictationStateText.Text = "Diktierfunktion im Prüfmodus nicht aktiv";
            ModelRows.ItemsSource = new[] { new StatusRow("Zustand", "im Prüfmodus nicht gestartet") };
            HotkeyRows.ItemsSource = HotkeyDescriptions();
            ModelCard.IsEnabled = false;
            DictationCard.IsEnabled = false;
            return;
        }

        rt.Models.StatusChanged += (_, _) => Dispatcher.BeginInvoke(RefreshModel);
        rt.HardwareReady += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            RefreshSetup();
            RefreshModel();
        });
        rt.Dictation.StatusChanged += (_, s) => Dispatcher.BeginInvoke(() => ShowDictationState(s.State, s.Message));
        rt.Dictation.Completed += (_, o) => Dispatcher.BeginInvoke(() => ShowOutcome(o));

        _ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _ticker.Tick += (_, _) => OnTick();
        _ticker.Start();
        Unloaded += (_, _) => _ticker?.Stop();
        Loaded += (_, _) => _ticker?.Start();

        LoadMicrophones();
        RefreshSetup();
        RefreshModel();
        ShowDictationState(rt.Dictation.State, null);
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

    // ---------- Einrichtung / Modellwahl ----------

    private void RefreshSetup()
    {
        if (Runtime is not { } rt) return;
        var settings = _services.Settings.Current;
        var selectedInstalled = rt.Store.IsInstalled(settings.Models.SelectedModelId);
        SetupCard.Visibility = _forceSetup || !selectedInstalled || _downloadCts is not null ? Visibility.Visible : Visibility.Collapsed;

        if (rt.Hardware is { } hw)
        {
            var gpu = hw.PrimaryGpu is { } g ? $"{g.Name} ({SystemStatus.FormatBytes(g.DedicatedVideoMemoryBytes)} Grafikspeicher)" : "keine geeignete Grafikkarte";
            var backend = rt.Backends is { } b ? (b.VulkanUsable ? "GPU-Beschleunigung über Vulkan verfügbar" : $"keine GPU-Beschleunigung ({b.VulkanDetail})") : "";
            SetupHardwareText.Text = $"Erkannt: {gpu}, {SystemStatus.FormatBytes(hw.TotalRamBytes)} Arbeitsspeicher, {hw.PhysicalCores} CPU-Kerne. {backend}.";
        }
        else
        {
            SetupHardwareText.Text = "Hardware wird erkannt …";
        }

        var rec = rt.Recommendation;
        SetupRecommendText.Text = rec is null ? "" : $"Empfehlung: {rec.Recommended.DisplayName}. {rec.Reason}";

        var current = ModelChoices.ItemsSource as IEnumerable<ModelChoice>;
        var keepSelection = current?.FirstOrDefault(c => c.IsSelected)?.Entry.Id;
        var preferred = keepSelection ?? (selectedInstalled ? settings.Models.SelectedModelId : rec?.Recommended.Id) ?? "large-v3-turbo";
        var choices = new List<ModelChoice>();
        foreach (var entry in ModelCatalog.All.OrderByDescending(e => e.QualityRank))
        {
            var status = rt.Store.GetStatus(entry);
            var tags = new List<string>();
            if (rec?.Recommended.Id == entry.Id) tags.Add("empfohlen");
            if (status.State == ModelInstallState.Installed) tags.Add("installiert");
            else if (status.State == ModelInstallState.Partial) tags.Add($"teilweise geladen ({SystemStatus.FormatBytes(status.PartialBytes)})");
            var detail = $"{SystemStatus.FormatBytes(entry.SizeBytes)} · {entry.Description}";
            choices.Add(new ModelChoice(entry, tags.Count > 0 ? " – " + string.Join(", ", tags) : "", detail, status.State == ModelInstallState.Installed)
            {
                IsSelected = entry.Id == preferred
            });
        }

        ModelChoices.ItemsSource = choices;
        UpdateSetupButtons();
    }

    private ModelChoice? SelectedChoice => (ModelChoices.ItemsSource as IEnumerable<ModelChoice>)?.FirstOrDefault(c => c.IsSelected);

    private void UpdateSetupButtons()
    {
        var downloading = _downloadCts is not null;
        DownloadButton.Visibility = downloading ? Visibility.Collapsed : Visibility.Visible;
        CancelDownloadButton.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        DownloadProgressPanel.Visibility = downloading || DownloadProgressText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ImportButton.IsEnabled = !downloading;
        ModelChoices.IsEnabled = !downloading;
        var choice = SelectedChoice;
        DownloadButton.Content = choice is null ? "Herunterladen" : choice.Installed ? "Ist bereits installiert" : $"{choice.Entry.DisplayName} herunterladen ({SystemStatus.FormatBytes(choice.Entry.SizeBytes)})";
        DownloadButton.IsEnabled = choice is { Installed: false };
        UseInstalledButton.IsEnabled = choice is { Installed: true } && !downloading;
    }

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        if (Runtime is not { } rt || SelectedChoice is not { } choice) return;
        _downloadCts = new CancellationTokenSource();
        DownloadProgressText.Text = "Verbinde …";
        UpdateSetupButtons();
        var progress = new Progress<DownloadProgress>(p =>
        {
            DownloadProgress.Value = p.Fraction;
            var speed = p.BytesPerSecond > 0 ? $" · {SystemStatus.FormatBytes((long)p.BytesPerSecond)}/s" : "";
            var eta = p.BytesPerSecond > 0 ? $" · noch ca. {FormatDuration(TimeSpan.FromSeconds((p.BytesTotal - p.BytesDone) / p.BytesPerSecond))}" : "";
            DownloadProgressText.Text = $"{SystemStatus.FormatBytes(p.BytesDone)} von {SystemStatus.FormatBytes(p.BytesTotal)} ({p.Fraction:P0}){speed}{eta}{(p.Resumed ? " · fortgesetzt" : "")}";
        });

        try
        {
            await rt.DownloadModelAsync(choice.Entry, progress, _downloadCts.Token);
            DownloadProgressText.Text = $"{choice.Entry.DisplayName} heruntergeladen und geprüft (SHA-256).";
            UseModel(choice.Entry.Id);
        }
        catch (OperationCanceledException)
        {
            DownloadProgressText.Text = "Download angehalten. Ein erneuter Klick setzt ihn an derselben Stelle fort.";
        }
        catch (ModelDownloadException ex)
        {
            DownloadProgressText.Text = ex.Message;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            DownloadProgressText.Text = $"Datei konnte nicht gespeichert werden: {ex.Message}";
        }
        finally
        {
            _downloadCts.Dispose();
            _downloadCts = null;
            RefreshSetup();
            RefreshModel();
        }
    }

    private void OnCancelDownload(object sender, RoutedEventArgs e) => _downloadCts?.Cancel();

    private void OnModelChoiceChecked(object sender, RoutedEventArgs e) => UpdateSetupButtons();

    private async void OnImportModel(object sender, RoutedEventArgs e)
    {
        if (Runtime is not { } rt) return;
        var dialog = new OpenFileDialog { Filter = "Whisper-Modell (*.bin)|*.bin", Title = "Whisper-Modell importieren" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        DownloadProgressText.Text = "Prüfe Datei (SHA-256) …";
        UpdateSetupButtons();
        try
        {
            var entry = await rt.Store.ImportAsync(dialog.FileName);
            DownloadProgressText.Text = $"{entry.DisplayName} importiert und geprüft.";
            UseModel(entry.Id);
        }
        catch (Exception ex) when (ex is System.IO.InvalidDataException or System.IO.IOException or UnauthorizedAccessException)
        {
            DownloadProgressText.Text = ex.Message;
        }

        RefreshSetup();
    }

    private void OnUseSelectedModel(object sender, RoutedEventArgs e)
    {
        if (SelectedChoice is { Installed: true } choice) UseModel(choice.Entry.Id);
    }

    private void UseModel(string id)
    {
        _forceSetup = false;
        _services.Settings.Update(s => s.Models.SelectedModelId = id);
        _services.Log.Info("UI", $"Modell gewählt: {id}.");
        RefreshSetup();
        RefreshModel();
        if (_services.Settings.Current.Models.UnloadPolicy == ModelUnloadPolicy.Never && Runtime is { } rt) _ = rt.Models.TryLoadAsync();
    }

    private void OnShowSetup(object sender, RoutedEventArgs e)
    {
        _forceSetup = true;
        RefreshSetup();
        SetupCard.BringIntoView();
    }

    // ---------- Modellstatus ----------

    private void RefreshModel()
    {
        if (Runtime is not { } rt) return;
        var s = rt.Models.Status;
        var settings = _services.Settings.Current;
        var entry = ModelCatalog.Find(settings.Models.SelectedModelId);
        var rows = new List<StatusRow>
        {
            new("Modell", entry?.DisplayName ?? "noch keines ausgewählt"),
            new("Zustand", StateText(s)),
            new("Rechenweg", s.State == ModelState.Loaded ? s.Backend + (s.Message is { Length: > 0 } m ? $" – {m}" : "") : BackendHint(rt))
        };
        if (s.Vram is { } v)
        {
            var own = v.OwnProcessBytes is { } o ? $"WhisperFlow belegt {SystemStatus.FormatBytes(o)}" : "Anteil von WhisperFlow nicht messbar";
            var total = v.TotalBytes is { } t && v.UsedBytesAllProcesses is { } u ? $", GPU gesamt {SystemStatus.FormatBytes(u)} von {SystemStatus.FormatBytes(t)}" : "";
            rows.Add(new("Grafikspeicher", $"{own}{total} ({v.GpuName})"));
        }

        if (rt.Models.ScheduledUnloadAt is { } at)
        {
            rows.Add(new("Automatisch entladen", $"um {at.ToLocalTime():HH:mm} Uhr, falls bis dahin kein Diktat"));
        }
        else if (s.State == ModelState.Loaded && settings.Models.UnloadPolicy == ModelUnloadPolicy.Never)
        {
            rows.Add(new("Automatisch entladen", "nie – das Modell bleibt geladen, bis Sie es entladen oder WhisperFlow beenden"));
        }

        ModelRows.ItemsSource = rows;
        LoadButton.IsEnabled = s.State is ModelState.Unloaded or ModelState.Error;
        UnloadButton.IsEnabled = s.State == ModelState.Loaded;
        if (_downloadCts is null && SetupCard.Visibility == Visibility.Collapsed && !rt.Store.IsInstalled(settings.Models.SelectedModelId)) RefreshSetup();
    }

    private static string BackendHint(Runtime.DictationRuntime rt) => rt.Backends is null
        ? "wird geprüft …"
        : rt.Backends.VulkanUsable ? "Grafikkarte (Vulkan) verfügbar" : $"nur Prozessor ({rt.Backends.VulkanDetail})";

    private static string StateText(ModelStatusInfo s) => s.State switch
    {
        ModelState.NotSelected => "Kein Modell gewählt",
        ModelState.NotInstalled => "Nicht heruntergeladen",
        ModelState.Unloaded => "Bereit, nicht geladen (wird beim ersten Diktat geladen)" + (s.Message is { Length: > 0 } m ? $" – zuletzt entladen: {m}" : ""),
        ModelState.Loading => "Wird geladen …",
        ModelState.Loaded => "Geladen",
        ModelState.Error => s.Message ?? "Fehler",
        _ => s.State.ToString()
    };

    private async void OnLoadModel(object sender, RoutedEventArgs e)
    {
        if (Runtime is not { } rt) return;
        LoadButton.IsEnabled = false;
        await rt.Models.TryLoadAsync();
        RefreshModel();
    }

    private async void OnUnloadModel(object sender, RoutedEventArgs e)
    {
        if (Runtime is not { } rt) return;
        await rt.Models.UnloadAsync("vom Nutzer");
        RefreshModel();
    }

    private void OnUnloadPolicyChecked(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        var policy = sender == UnloadNever ? ModelUnloadPolicy.Never : sender == UnloadEach ? ModelUnloadPolicy.AfterEachTranscription : ModelUnloadPolicy.AfterIdle;
        _services.Settings.Update(s => s.Models.UnloadPolicy = policy);
        SyncDictationSettings();
        if (policy == ModelUnloadPolicy.Never && Runtime is { } rt) _ = rt.Models.TryLoadAsync();
        RefreshModel();
    }

    private void OnUnloadMinutesKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnUnloadMinutesChanged(sender, e);
    }

    private void OnUnloadMinutesChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        if (int.TryParse(UnloadMinutesBox.Text, NumberStyles.Integer, German, out var minutes))
        {
            _services.Settings.Update(s => s.Models.UnloadAfterMinutes = minutes);
        }

        SyncDictationSettings(); // zeigt den normalisierten Wert (1–1440)
        RefreshModel();
    }

    // ---------- Diktat ----------

    private void SyncDictationSettings()
    {
        _syncing = true;
        var s = _services.Settings.Current;
        UnloadNever.IsChecked = s.Models.UnloadPolicy == ModelUnloadPolicy.Never;
        UnloadIdle.IsChecked = s.Models.UnloadPolicy == ModelUnloadPolicy.AfterIdle;
        UnloadEach.IsChecked = s.Models.UnloadPolicy == ModelUnloadPolicy.AfterEachTranscription;
        UnloadMinutesBox.Text = s.Models.UnloadAfterMinutes.ToString(German);
        var idle = s.Models.UnloadPolicy == ModelUnloadPolicy.AfterIdle;
        UnloadMinutesBox.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        UnloadMinutesLabel.Visibility = UnloadMinutesBox.Visibility;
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
            .Select(b => new StatusRow(ActionName(b.Action), HotkeyValidator.Describe(b) + (b.Action == HotkeyAction.DictateWithCorrection ? " (Korrektur folgt in Phase D)" : "")))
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

        Refresh();
        RefreshModel();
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

    private static string FormatDuration(TimeSpan t) => t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min {t.Seconds} s" : $"{Math.Max(1, t.Seconds)} s";
}
