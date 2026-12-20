using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Models;
using WhisperFlow.Core.Settings;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.App.Views;

/// <summary>Hauptoberfläche: Navigation links, Seite rechts, untere Leiste mit Zustand, Modus, Sprache und Modellstatus.</summary>
public partial class ShellView : UserControl
{
    private static readonly (string Code, string Name)[] Languages = [("de", "Deutsch"), ("tr", "Türkisch"), ("en", "Englisch"), ("auto", "Automatisch")];
    private readonly AppServices _services;
    private readonly Dictionary<string, FrameworkElement> _pages = [];
    private bool _syncing;

    public ShellView() : this(App.Services)
    {
    }

    public ShellView(AppServices services, string startPage = "overview")
    {
        _services = services;
        InitializeComponent();
        VersionText = $"Version {AppInfo.Version}";
        LogoImage.Source = Branding.LogoImage(64);
        BarLanguage.ItemsSource = Languages.Select(l => l.Name).ToList();
        SyncBar();
        _services.Settings.Changed += (_, _) => Dispatcher.BeginInvoke(SyncBar);
        if (_services.Runtime is { } rt)
        {
            rt.Dictation.StatusChanged += (_, s) => Dispatcher.BeginInvoke(() => ShowState(s.State));
            rt.Models.StatusChanged += (_, _) => Dispatcher.BeginInvoke(SyncModel);
            rt.HardwareReady += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                SyncModel();
                // Erster Start ohne Modell: direkt zur Einrichtung
                if (!rt.Store.IsInstalled(_services.Settings.Current.Models.SelectedModelId)) Navigate("models");
            });
            ShowState(rt.Dictation.State);
        }
        else
        {
            BarToggle.IsEnabled = false;
        }

        SyncModel();
        Navigate(startPage);
    }

    public string VersionText { get; }

    public IReadOnlyList<string> PageKeys => NavPanel.Children.OfType<RadioButton>().Select(r => (string)r.Tag).ToList();

    public void Navigate(string key)
    {
        var button = NavPanel.Children.OfType<RadioButton>().FirstOrDefault(r => (string)r.Tag == key);
        if (button is null) return;
        if (button.IsChecked == true) ShowPage(key);
        else button.IsChecked = true;
    }

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string key }) ShowPage(key);
    }

    private void ShowPage(string key)
    {
        if (!_pages.TryGetValue(key, out var page))
        {
            page = CreatePage(key);
            _pages[key] = page;
        }
        else if (page is IRefreshablePage refreshable)
        {
            refreshable.RefreshPage();
        }

        PageHost.Content = page;
    }

    /// <summary>Erzeugt eine Seite (öffentlich für den Smoke-Test, der alle Seiten rendert).</summary>
    public FrameworkElement CreatePage(string key) => key switch
    {
        "overview" => new OverviewPage(_services, Navigate),
        "recordings" => new RecordingsPage(_services),
        "notes" => new NotesPage(_services),
        "dictionary" => new DictionaryPage(_services),
        "snippets" => new SnippetsPage(_services),
        "statistics" => new StatisticsPage(_services),
        "models" => new ModelsPage(_services),
        "overlay" => new OverlayStudioPage(_services),
        "settings" => new SettingsPage(_services),
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unbekannte Seite")
    };

    private void SyncBar()
    {
        _syncing = true;
        var s = _services.Settings.Current;
        ModeFast.IsChecked = s.Dictation.ProcessingMode == ProcessingMode.Fast;
        ModeCorrection.IsChecked = s.Dictation.ProcessingMode == ProcessingMode.Correction;
        BarLanguage.SelectedIndex = Math.Max(0, Array.FindIndex(Languages, l => l.Code == s.Dictation.Language));
        _syncing = false;
        SyncModel();
    }

    private void SyncModel()
    {
        var entry = ModelCatalog.Find(_services.Settings.Current.Models.SelectedModelId);
        if (_services.Runtime is not { } rt || entry is null)
        {
            BarModel.Text = entry is null ? "Kein Modell gewählt" : entry.DisplayName;
            return;
        }

        var st = rt.Models.Status;
        var state = st.State switch
        {
            ModelState.Loaded => $"geladen ({st.Backend})",
            ModelState.Loading => "wird geladen …",
            ModelState.NotInstalled => "nicht heruntergeladen",
            ModelState.Error => "Fehler",
            _ => "nicht geladen"
        };
        BarModel.Text = $"{entry.DisplayName} · {state}";
    }

    private void ShowState(DictationState state)
    {
        (BarState.Text, var brushKey) = state switch
        {
            DictationState.Recording => ("Aufnahme", "Brush.Danger"),
            DictationState.Paused => ("Pause", "Brush.Warning"),
            DictationState.Processing => ("Verarbeitung …", "Brush.Accent"),
            _ => ("Bereit", "Brush.Success")
        };
        BarDot.SetResourceReference(Shape.FillProperty, brushKey);
        BarToggle.Content = state is DictationState.Recording or DictationState.Paused ? "Diktat beenden" : "Diktat starten";
        BarToggle.IsEnabled = state != DictationState.Processing;
    }

    private void OnModeChecked(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        var mode = sender == ModeCorrection ? ProcessingMode.Correction : ProcessingMode.Fast;
        _services.Settings.Update(s => s.Dictation.ProcessingMode = mode);
    }

    private void OnBarLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || BarLanguage.SelectedIndex < 0) return;
        var code = Languages[BarLanguage.SelectedIndex].Code;
        _services.Settings.Update(s => s.Dictation.Language = code);
    }

    private async void OnBarToggle(object sender, RoutedEventArgs e)
    {
        if (_services.Runtime is not { } rt) return;
        var target = _services.Settings.Current.Dictation.ProcessingMode == ProcessingMode.Correction ? DictationTarget.InsertWithCorrection : DictationTarget.Insert;
        await rt.Dictation.ToggleAsync(target);
    }
}

/// <summary>Seiten, die beim erneuten Öffnen ihre Daten neu laden.</summary>
public interface IRefreshablePage
{
    void RefreshPage();
}
