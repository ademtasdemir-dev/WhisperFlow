using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WhisperFlow.Core.Logging;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Views;

public partial class ShellView : UserControl
{
    private readonly AppServices _services;
    private bool _initializing;

    public ShellView() : this(App.Services)
    {
    }

    public ShellView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        VersionText = $"Version {AppInfo.Version} · Vorabversion";
        SyncThemeButtons();
        Refresh();
        InitDictation();
    }

    public string VersionText { get; }

    public void Refresh()
    {
        GeneralRows.ItemsSource = SystemStatus.CollectGeneral(_services);
        DatabaseRows.ItemsSource = SystemStatus.CollectDatabase(_services);
    }

    private void SyncThemeButtons()
    {
        _initializing = true;
        var theme = _services.Settings.Current.General.Theme;
        ThemeDark.IsChecked = theme == AppTheme.Dark;
        ThemeLight.IsChecked = theme == AppTheme.Light;
        ThemeSystem.IsChecked = theme == AppTheme.System;
        _initializing = false;
    }

    private void OnThemeChecked(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        var theme = sender == ThemeLight ? AppTheme.Light : sender == ThemeSystem ? AppTheme.System : AppTheme.Dark;
        _services.Settings.Update(s => s.General.Theme = theme);
        _services.Themes.Apply(theme);
        _services.Log.Info("UI", $"Darstellung umgestellt: {theme}.");
        Refresh();
    }

    private void OnOpenDataFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_services.Paths.Root}\"") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _services.Log.Warn("UI", "Datenordner konnte nicht geöffnet werden.", ex);
        }
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();
}
