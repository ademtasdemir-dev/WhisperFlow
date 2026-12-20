using System.Windows;
using Microsoft.Win32;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Themes;

/// <summary>Liest, ob Windows Apps hell oder dunkel darstellen soll.</summary>
public interface ISystemThemeSource
{
    /// <summary>true = Windows-Apps im hellen Modus.</summary>
    bool AppsUseLightTheme();
}

public sealed class RegistrySystemThemeSource : ISystemThemeSource
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public bool AppsUseLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
    }
}

/// <summary>
/// Wechselt die Farbpalette zur Laufzeit. Alle Steuerelemente verwenden DynamicResource,
/// deshalb reicht es, das Farb-Wörterbuch in den Anwendungsressourcen auszutauschen.
/// </summary>
public sealed class ThemeManager
{
    public static readonly Uri DarkColorsUri = new("pack://application:,,,/WhisperFlow;component/Themes/Colors.Dark.xaml", UriKind.Absolute);
    public static readonly Uri LightColorsUri = new("pack://application:,,,/WhisperFlow;component/Themes/Colors.Light.xaml", UriKind.Absolute);

    private readonly ResourceDictionary _target;
    private readonly ISystemThemeSource _system;
    private readonly Func<Uri, ResourceDictionary> _loader;
    private ResourceDictionary? _active;

    public ThemeManager(ResourceDictionary target, ISystemThemeSource? system = null, Func<Uri, ResourceDictionary>? loader = null)
    {
        _target = target;
        _system = system ?? new RegistrySystemThemeSource();
        _loader = loader ?? (uri => new ResourceDictionary { Source = uri });
    }

    public AppTheme Requested { get; private set; } = AppTheme.Dark;

    /// <summary>Tatsächlich aktive Palette (nie <see cref="AppTheme.System"/>).</summary>
    public AppTheme Effective { get; private set; } = AppTheme.Dark;

    public event EventHandler<AppTheme>? EffectiveThemeChanged;

    public AppTheme Resolve(AppTheme requested) => requested switch
    {
        AppTheme.Light => AppTheme.Light,
        AppTheme.System => _system.AppsUseLightTheme() ? AppTheme.Light : AppTheme.Dark,
        _ => AppTheme.Dark
    };

    public void Apply(AppTheme requested)
    {
        Requested = requested;
        var effective = Resolve(requested);
        var dictionary = _loader(effective == AppTheme.Light ? LightColorsUri : DarkColorsUri);

        // Vorherige Palette entfernen – auch die in App.xaml voreingetragene Startpalette.
        foreach (var existing in _target.MergedDictionaries.Where(IsColorDictionary).ToList())
        {
            _target.MergedDictionaries.Remove(existing);
        }

        // Farben zuerst, damit nachfolgende Stil-Wörterbücher sie finden.
        _target.MergedDictionaries.Insert(0, dictionary);
        _active = dictionary;

        var changed = effective != Effective;
        Effective = effective;
        if (changed)
        {
            EffectiveThemeChanged?.Invoke(this, effective);
        }
    }

    private bool IsColorDictionary(ResourceDictionary dictionary)
    {
        if (ReferenceEquals(dictionary, _active))
        {
            return true;
        }

        var source = dictionary.Source?.OriginalString;
        return source is not null
               && (source.EndsWith("Colors.Dark.xaml", StringComparison.OrdinalIgnoreCase)
                   || source.EndsWith("Colors.Light.xaml", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Bei "System" auf Windows-Umschaltungen reagieren.</summary>
    public void StartWatchingSystem()
    {
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public void StopWatchingSystem()
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Requested != AppTheme.System || e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        Application.Current?.Dispatcher.BeginInvoke(() => Apply(AppTheme.System));
    }
}
