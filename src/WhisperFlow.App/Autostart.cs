using Microsoft.Win32;
using WhisperFlow.Core.Logging;

namespace WhisperFlow.App;

/// <summary>„Mit Windows starten“ über HKCU\…\Run (nur für den angemeldeten Nutzer, keine Adminrechte).</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WhisperFlow";
    public const string MinimizedArgument = "--minimized";

    public static void Apply(bool enabled, ILogger log)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Programmpfad unbekannt");
                key.SetValue(ValueName, $"\"{exe}\" {MinimizedArgument}");
            }
            else if (key.GetValue(ValueName) is not null)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            log.Info("Autostart", enabled ? "Autostart eingetragen." : "Autostart entfernt.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException or InvalidOperationException)
        {
            log.Warn("Autostart", "Autostart konnte nicht geändert werden.", ex);
        }
    }
}
