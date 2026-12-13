using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using SoundControl.Core.Config;

namespace SoundControl.App.Services;

/// <summary>
/// Tema claro u oscuro. Cambia la paleta (Themes/Colors.*.xaml) en vivo: todas las vistas la usan con
/// DynamicResource. En "como Windows" sigue el ajuste "Modo de app" y cambia al momento si lo cambias.
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly Application _app;
    private readonly RulesService _rules;
    private readonly List<Window> _windows = [];
    private bool? _isDark;

    public ThemeService(Application app, RulesService rules)
    {
        _app = app;
        _rules = rules;
        _rules.Changed += (_, _) => Apply();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Apply();
    }

    public bool IsDark => _isDark ?? true;

    /// <summary>La barra de título de la ventana sigue el tema (Windows la pinta, no WPF).</summary>
    public void Attach(Window window)
    {
        _windows.Add(window);
        window.SourceInitialized += (_, _) => PaintTitleBar(window);
        PaintTitleBar(window);
    }

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

    /// <summary>Windows en modo oscuro para las apps. Si no se puede leer, oscuro.</summary>
    public static bool WindowsUsesDarkApps()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("AppsUseLightTheme") is not int light || light == 0;
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
        {
            _app.Dispatcher.BeginInvoke(Apply);
        }
    }

    private void Apply()
    {
        var dark = _rules.Theme switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => WindowsUsesDarkApps(),
        };
        if (dark == _isDark)
        {
            return;
        }

        _isDark = dark;
        var dictionaries = _app.Resources.MergedDictionaries;
        var palette = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/SoundControl;component/Themes/Colors.{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute),
        };
        var index = dictionaries.ToList().FindIndex(d => d.Source?.OriginalString.Contains("Colors.", StringComparison.Ordinal) == true);
        if (index >= 0)
        {
            dictionaries[index] = palette;
        }
        else
        {
            dictionaries.Insert(0, palette);
        }

        foreach (var window in _windows)
        {
            PaintTitleBar(window);
        }
    }

    private void PaintTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        const int DwmwaUseImmersiveDarkMode = 20;
        var enabled = IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
