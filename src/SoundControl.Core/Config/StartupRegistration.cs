using Microsoft.Win32;

namespace SoundControl.Core.Config;

/// <summary>
/// Inicio con Windows: un valor en HKCU\Software\Microsoft\Windows\CurrentVersion\Run que abre
/// SoundControl directo en la bandeja.
/// </summary>
public sealed class StartupRegistration(string valueName = "SoundControl", string runKeyPath = StartupRegistration.DefaultRunKey)
{
    public const string DefaultRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Argumento para arrancar sin mostrar la ventana.</summary>
    public const string TrayArgument = "--tray";

    public bool IsEnabled => RegisteredCommand is not null;

    public string? RegisteredCommand
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(runKeyPath);
            return key?.GetValue(valueName) as string;
        }
    }

    public static string CommandFor(string exePath) => $"\"{exePath}\" {TrayArgument}";

    public void Enable(string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(runKeyPath);
        key.SetValue(valueName, CommandFor(exePath), RegistryValueKind.String);
    }

    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    /// <summary>Si está activado pero apunta a otra ruta (la app se movió), lo corrige. Devuelve true si cambió.</summary>
    public bool RefreshPath(string exePath)
    {
        var current = RegisteredCommand;
        if (current is null || string.Equals(current, CommandFor(exePath), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        Enable(exePath);
        return true;
    }
}
