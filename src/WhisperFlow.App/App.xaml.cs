using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using WhisperFlow.App.Themes;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Infrastructure;
using WhisperFlow.Core.Logging;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App;

public partial class App : Application
{
    private const string Category = "App";
    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _activateWait;
    private FileLogger? _log;

    public static AppServices Services { get; private set; } = null!;

    internal static bool IsSmokeTest { get; private set; }

    /// <summary>Kindprozess-Modus zur Backend-Prüfung: <c>WhisperFlow.exe --probe-backend=vulkan</c>.
    /// Läuft getrennt, damit ein abstürzender Grafiktreiber nie die App selbst beendet.</summary>
    public const string ProbeArgument = "--probe-backend=";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var probe = e.Args.FirstOrDefault(a => a.StartsWith(ProbeArgument, StringComparison.OrdinalIgnoreCase));
        if (probe is not null)
        {
            // Kein Datenordner, kein Fenster, keine Einzelinstanz-Sperre.
            Console.Out.WriteLine(WhisperFlow.Core.Transcription.BackendProbe.RunInThisProcess(probe[ProbeArgument.Length..]));
            Console.Out.Flush();
            Shutdown(0);
            return;
        }

        var brand = e.Args.FirstOrDefault(a => a.StartsWith("--export-brand=", StringComparison.OrdinalIgnoreCase));
        if (brand is not null)
        {
            // Markendateien (SVG, PNG, ICO) erzeugen – für docs/branding und das Programmsymbol.
            foreach (var file in Branding.ExportAll(Path.GetFullPath(brand["--export-brand=".Length..].Trim('"')))) Console.Out.WriteLine(file);
            Console.Out.Flush();
            Shutdown(0);
            return;
        }

        IsSmokeTest = e.Args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));
        var selfTestInput = e.Args.Any(a => string.Equals(a, "--selftest-input", StringComparison.OrdinalIgnoreCase));
        var selfTestAudio = e.Args.Any(a => string.Equals(a, "--selftest-audio", StringComparison.OrdinalIgnoreCase));

        AppPaths paths;
        try
        {
            paths = AppPaths.FromArguments(e.Args).EnsureCreated();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Fail("Der Datenordner konnte nicht angelegt werden.", ex, logPath: null);
            return;
        }

        if (!IsSmokeTest && !selfTestInput && !selfTestAudio && !AcquireSingleInstance(paths))
        {
            Shutdown(0);
            return;
        }

        _log = new FileLogger(paths.LogsDirectory);
        RegisterGlobalExceptionHandlers();
        _log.Info(Category, $"WhisperFlow {AppInfo.Version} startet. Datenordner: {paths.Root}. Smoke-Test: {IsSmokeTest}.");

        try
        {
            var settingsStore = new SettingsStore(paths.SettingsFile, _log);
            var settings = settingsStore.Load();
            _log.MinimumLevel = settings.Diagnostics.VerboseLogging ? LogLevel.Debug : LogLevel.Info;

            var database = new AppDatabase(paths.DatabaseFile, _log, paths.BackupDirectory);
            database.Migrate();

            var themes = new ThemeManager(Resources);
            themes.Apply(settings.General.Theme);
            themes.StartWatchingSystem();

            Services = new AppServices(paths, _log, settingsStore, database, themes);
        }
        catch (Exception ex)
        {
            Fail(StartupErrorMessage(ex), ex, _log.CurrentFilePath);
            return;
        }

        if (IsSmokeTest)
        {
            var exitCode = SmokeTest.Run(Services);
            Shutdown(exitCode);
            return;
        }

        if (selfTestAudio)
        {
            AudioSelfTest.Start(Services, code => Shutdown(code));
            return;
        }

        if (selfTestInput)
        {
            InputSelfTest.Start(Services, code => Shutdown(code));
            return;
        }

        Services.Runtime = new Runtime.DictationRuntime(Services);
        Services.Runtime.Start();

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var window = new MainWindow();
        MainWindow = window;
        window.Closing += (_, args) =>
        {
            // Schließen = in den Infobereich, solange nicht „Beenden“ gewählt wurde
            if (!_exiting && Services.Settings.Current.General.CloseToTray)
            {
                args.Cancel = true;
                window.Hide();
                if (!_trayHintShown && Services.Settings.Current.General.ShowTrayHintOnClose)
                {
                    _trayHintShown = true;
                    Tray?.ShowBalloon("WhisperFlow läuft weiter", "Diktieren mit der Taste geht weiter. Öffnen oder Beenden über das Symbol im Infobereich.");
                }
            }
        };
        window.Closed += (_, _) => ExitApp();

        Overlay = new Overlay.OverlayWindow(Services, Services.Runtime.Dictation);
        Overlay.ErrorClicked += (_, _) => ShowMainWindow();
        Tray = new TrayIcon(Services);
        Tray.OpenRequested += (_, _) => ShowMainWindow();
        Tray.ExitRequested += (_, _) => ExitApp();

        // Autostart-Eintrag an die Einstellung angleichen (z. B. nach Verschieben des Programms)
        if (Services.Settings.Current.General.StartWithWindows) Autostart.Apply(true, _log!);

        var startHidden = e.Args.Any(a => string.Equals(a, Autostart.MinimizedArgument, StringComparison.OrdinalIgnoreCase))
                          || (Services.Settings.Current.General.StartMinimizedToTray && Services.Runtime.Store.IsInstalled(Services.Settings.Current.Models.SelectedModelId));
        if (!startHidden) window.Show();
    }

    internal Overlay.OverlayWindow? Overlay { get; private set; }

    internal TrayIcon? Tray { get; private set; }

    private bool _exiting;
    private bool _trayHintShown;

    public void ShowMainWindow()
    {
        if (MainWindow is not { } w) return;
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        MainWindow?.Close();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Overlay?.Close();
        Tray?.Dispose();
        try
        {
            Services?.Themes.StopWatchingSystem();
        }
        catch (InvalidOperationException)
        {
        }

        try
        {
            Services?.Runtime?.Dispose();
        }
        catch (Exception ex)
        {
            _log?.Error(Category, "Fehler beim Beenden der Diktierfunktion.", ex);
        }

        _log?.Info(Category, $"WhisperFlow beendet (Code {e.ApplicationExitCode}).");
        _log?.Dispose();
        _activateWait?.Unregister(null);
        _activateEvent?.Dispose();
        if (_instanceMutex is not null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch (ApplicationException) { }
            _instanceMutex.Dispose();
        }

        base.OnExit(e);
    }

    private static string StartupErrorMessage(Exception ex) => ex switch
    {
        DatabaseTooNewException tooNew => tooNew.Message,
        DatabaseMigrationException migration => migration.Message,
        _ => "WhisperFlow konnte nicht gestartet werden."
    };

    /// <summary>
    /// Nur eine Instanz pro Datenordner. Eine zweite Instanz holt das vorhandene Fenster nach vorn und beendet sich.
    /// </summary>
    private bool AcquireSingleInstance(AppPaths paths)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(paths.Root.ToUpperInvariant())))[..16];
        _instanceMutex = new Mutex(initiallyOwned: true, $@"Local\WhisperFlow.Instance.{id}", out var createdNew);
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\WhisperFlow.Activate.{id}");

        if (!createdNew && !TakeOverFromEndingInstance(_instanceMutex))
        {
            _activateEvent.Set();
            _instanceMutex.Dispose();
            _instanceMutex = null;
            return false;
        }

        _activateWait = ThreadPool.RegisterWaitForSingleObject(_activateEvent, (_, _) =>
            Dispatcher.BeginInvoke(() =>
            {
                ShowMainWindow();
            }), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }

    /// <summary>
    /// Die Sperre ist belegt: Endet die andere Instanz gerade (Absturz, hartes Beenden, Neustart direkt nach „Beenden“),
    /// wird die Sperre kurz danach frei oder verwaist. Dann übernimmt dieser Start, statt sich still zu beenden.
    /// </summary>
    private static bool TakeOverFromEndingInstance(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(TimeSpan.FromSeconds(2));
        }
        catch (AbandonedMutexException)
        {
            return true; // Vorgänger ist ohne Freigabe beendet worden – die Sperre gehört jetzt diesem Prozess.
        }
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            _log?.Error(Category, "Unbehandelter Fehler (AppDomain).", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _log?.Error(Category, "Unbeobachteter Task-Fehler.", args.Exception);
            args.SetObserved();
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log?.Error(Category, "Unbehandelter Fehler (UI).", e.Exception);
        if (IsSmokeTest)
        {
            return; // Smoke-Test soll mit Fehlercode enden.
        }

        e.Handled = true;
        MessageBox.Show(
            $"Ein unerwarteter Fehler ist aufgetreten:\n\n{e.Exception.Message}\n\nDetails stehen im Protokoll:\n{_log?.CurrentFilePath}",
            "WhisperFlow", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void Fail(string message, Exception ex, string? logPath)
    {
        _log?.Error(Category, message, ex);
        if (IsSmokeTest)
        {
            Console.Error.WriteLine($"SMOKE FAIL: {message} {ex}");
            Shutdown(2);
            return;
        }

        var details = logPath is null ? ex.Message : $"{ex.Message}\n\nProtokoll: {logPath}";
        MessageBox.Show($"{message}\n\n{details}", "WhisperFlow", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }
}
