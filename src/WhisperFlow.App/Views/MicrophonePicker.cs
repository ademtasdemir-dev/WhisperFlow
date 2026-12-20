using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Logging;

namespace WhisperFlow.App.Views;

/// <summary>
/// Mikrofon-Auswahl mit allen aktiven Eingabegeräten (Anzeige: Gerätename) und Pegeltest.
/// Erster Eintrag = Windows-Standardmikrofon (gespeichert als leere Geräte-ID).
/// </summary>
public sealed class MicrophonePicker : StackPanel
{
    private static readonly TimeSpan TestDuration = TimeSpan.FromSeconds(20);
    private readonly AppServices _services;
    private readonly ComboBox _combo = new() { Width = 380, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ProgressBar _meter = new() { Minimum = 0, Maximum = 1, Height = 8, Width = 380, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _testButton;
    private readonly TextBlock _status = Ui.Label("", new Thickness(0, 6, 0, 0));
    private readonly DispatcherTimer _ui = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private WasapiAudioSource? _source;
    private DateTime _testStarted;
    private float _level;
    private float _peak;
    private int _buffers;
    private bool _syncing;

    public MicrophonePicker(AppServices services)
    {
        _services = services;
        _testButton = Ui.Button("Pegel testen", (_, _) => ToggleTest());
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_combo);
        _testButton.Margin = new Thickness(10, 0, 0, 0);
        row.Children.Add(_testButton);
        row.Children.Add(Ui.Button("Liste aktualisieren", (_, _) => Load()));
        Children.Add(row);
        Children.Add(_meter);
        Children.Add(_status);

        _combo.SelectionChanged += (_, _) =>
        {
            if (_syncing || _combo.SelectedItem is not AudioDevice d) return;
            _services.Settings.Update(s => s.Dictation.MicrophoneId = d.Id);
            _services.Log.Info("UI", $"Mikrofon gewählt: {d.Name}.");
            if (_source is not null)
            {
                StopTest();
                StartTest(); // Test mit dem neuen Gerät fortsetzen
            }
        };
        _ui.Tick += (_, _) => UpdateMeter();
        Unloaded += (_, _) => StopTest();
        Loaded += (_, _) => Load();
        Load();
    }

    /// <summary>Angezeigte Texte der Auswahl (für den Smoke-Test).</summary>
    internal IReadOnlyList<string> DisplayNames => (_combo.ItemsSource as IEnumerable<AudioDevice> ?? []).Select(d => d.ToString()).ToList();

    internal ComboBox Combo => _combo;
    internal double MeterValue => _meter.Value;
    internal float PeakLevel => _peak;
    internal string StatusText => _status.Text;
    internal bool IsTesting => _source is not null;
    internal int BuffersReceived => Volatile.Read(ref _buffers);
    internal void StartLevelTest() => StartTest();
    internal void StopLevelTest() => StopTest();

    /// <summary>Balkenwert für einen RMS-Pegel (gleiche Spreizung wie die Wellenform im Overlay).</summary>
    internal static double MeterTarget(float rms) => Math.Clamp(Math.Sqrt(Math.Max(0, rms)) * 2.6, 0, 1);

    public void Load()
    {
        _syncing = true;
        try
        {
            var devices = new List<AudioDevice> { new(string.Empty, "Windows-Standardmikrofon", false) };
            devices.AddRange(AudioDevices.ListMicrophones().Select(d => d.IsDefault ? d with { Name = d.Name + " (aktueller Windows-Standard)" } : d));
            _combo.ItemsSource = devices;
            var id = _services.Settings.Current.Dictation.MicrophoneId;
            var selected = devices.FirstOrDefault(d => d.Id == id);
            if (selected is null && id.Length > 0)
            {
                _status.Text = "Das gespeicherte Mikrofon ist nicht angeschlossen. Diktiert wird mit dem Windows-Standardmikrofon.";
            }

            _combo.SelectedItem = selected ?? devices[0];
            if (devices.Count == 1) _status.Text = "Kein Mikrofon gefunden. Bitte ein Mikrofon anschließen und „Liste aktualisieren“ klicken.";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            _services.Log.Warn("UI", "Mikrofone konnten nicht aufgelistet werden.", ex);
            _status.Text = "Die Mikrofone konnten nicht abgefragt werden.";
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ToggleTest()
    {
        if (_source is not null) StopTest();
        else StartTest();
    }

    private void StartTest()
    {
        if (_services.Runtime?.Dictation.State is { } state && state != DictationState.Idle)
        {
            _status.Text = "Während eines Diktats ist der Test nicht möglich.";
            return;
        }

        var id = (_combo.SelectedItem as AudioDevice)?.Id ?? string.Empty;
        try
        {
            _source = new WasapiAudioSource(id, _services.Log);
            _source.DataAvailable += (samples, _) =>
            {
                double sum = 0;
                foreach (var s in samples) sum += s * s;
                var rms = samples.Length > 0 ? (float)Math.Sqrt(sum / samples.Length) : 0;
                _level = rms;
                Interlocked.Increment(ref _buffers);
                if (rms > _peak) _peak = rms;
            };
            _source.Stopped += ex =>
            {
                if (ex is not null) Dispatcher.BeginInvoke(() =>
                {
                    StopTest();
                    _status.Text = $"Mikrofon-Fehler: {ex.Message}";
                });
            };
            _source.Start();
            _testStarted = DateTime.UtcNow;
            _peak = 0;
            _level = 0;
            _buffers = 0;
            _testButton.Content = "Test beenden";
            _status.Text = $"Sprechen Sie jetzt … ({_source.DeviceName})";
            _ui.Start();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            _services.Log.Warn("UI", "Mikrofontest fehlgeschlagen.", ex);
            _source?.Dispose();
            _source = null;
            _status.Text = "Das Mikrofon lässt sich nicht öffnen. Ist es angeschlossen und unter Windows (Datenschutz → Mikrofon) erlaubt?";
        }
    }

    private void StopTest()
    {
        _ui.Stop();
        if (_source is { } s)
        {
            _source = null;
            _ = s.StopAsync().ContinueWith(_ => s.Dispose(), TaskScheduler.Default);
            _status.Text = _peak < 0.004 ? "Kein Signal erkannt. Richtiges Mikrofon gewählt? Stummschaltung prüfen." : "Test beendet. Das Mikrofon funktioniert.";
        }

        _testButton.Content = "Pegel testen";
        _meter.Value = 0;
    }

    private void UpdateMeter()
    {
        var target = MeterTarget(_level);
        _meter.Value = target > _meter.Value ? target : _meter.Value * 0.85 + target * 0.15;
        if (DateTime.UtcNow - _testStarted > TestDuration) StopTest();
    }
}
