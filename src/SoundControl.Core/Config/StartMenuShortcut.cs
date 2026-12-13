namespace SoundControl.Core.Config;

/// <summary>Acceso directo a SoundControl en el menú Inicio del usuario (lo mismo que haría un instalador).</summary>
public static class StartMenuShortcut
{
    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "SoundControl.lnk");

    /// <summary>
    /// Solo se ofrece desde el exe publicado y si aún no hay acceso directo: un acceso a una compilación
    /// de prueba (bin, obj) dejaría de funcionar al recompilar o limpiar.
    /// </summary>
    public static bool ShouldOffer(string? exePath, bool shortcutExists) =>
        !shortcutExists
        && !string.IsNullOrWhiteSpace(exePath)
        && exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && !exePath.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase)
        && !exePath.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase)
        && !exePath.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Crea (o reemplaza) el acceso directo apuntando a <paramref name="exePath"/>.</summary>
    public static void Create(string shortcutPath, string exePath)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows Script Host no está disponible.");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = exePath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(exePath);
            shortcut.Description = "SoundControl: control del volumen de cada app y dispositivo";
            shortcut.IconLocation = exePath + ",0";
            shortcut.Save();
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }
}