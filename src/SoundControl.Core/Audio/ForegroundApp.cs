using System.Runtime.InteropServices;

namespace SoundControl.Core.Audio;

/// <summary>La app de la ventana en primer plano, con la misma clave que usan sus sesiones de audio.</summary>
public static class ForegroundApp
{
    public static string? CurrentAppKey()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero)
        {
            return null;
        }

        _ = GetWindowThreadProcessId(window, out var processId);
        if (processId == 0 || processId == Environment.ProcessId)
        {
            return null;
        }

        var details = ProcessInfo.Resolve((int)processId);
        return string.IsNullOrEmpty(details.ExeName) ? null : AppNaming.GetAppKey(false, details.ExeName, (int)processId);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
