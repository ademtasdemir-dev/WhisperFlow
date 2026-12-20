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

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        IsSmokeTest = e.Args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));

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

        if (!IsSmokeTest && !AcquireSingleInstance(paths))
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

        var window = new MainWindow();
        MainWindow = window;
        window.Closed += (_, _) => Shutdown(0);
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            Services?.Themes.StopWatchingSystem();
        }
        catch (InvalidOperationException)
        {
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

        if (!createdNew)
        {
            _activateEvent.Set();
            _instanceMutex.Dispose();
            _instanceMutex = null;
            return false;
        }

        _activateWait = ThreadPool.RegisterWaitForSingleObject(_activateEvent, (_, _) =>
            Dispatcher.BeginInvoke(() =>
            {
                if (MainWindow is { } w)
                {
                    if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                    w.Show();
                    w.Activate();
                }
            }), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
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
