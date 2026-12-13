using System.ComponentModel;
using System.Diagnostics;
using SoundControl.Core.Interop;

namespace SoundControl.Core.Audio;

internal sealed record ProcessDetails(string ExeName, string? ExePath, string? Description)
{
    public static ProcessDetails Empty { get; } = new(string.Empty, null, null);
}

internal static class ProcessInfo
{
    public static ProcessDetails Resolve(int processId)
    {
        if (processId <= 0)
        {
            return ProcessDetails.Empty;
        }

        var path = NativeMethods.GetProcessImagePath(processId);
        if (path is not null)
        {
            return new ProcessDetails(Path.GetFileName(path), path, ReadDescription(path));
        }

        // Proceso protegido: al menos el nombre.
        try
        {
            using var process = Process.GetProcessById(processId);
            return new ProcessDetails(process.ProcessName + ".exe", null, null);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return ProcessDetails.Empty;
        }
    }

    public static bool IsRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Sin permiso para consultarlo: se asume vivo.
            return true;
        }
    }

    private static string? ReadDescription(string path)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(path).FileDescription;
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
