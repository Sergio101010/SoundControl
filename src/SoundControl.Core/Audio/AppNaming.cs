namespace SoundControl.Core.Audio;

public static class AppNaming
{
    public const string SystemSoundsKey = "#system";
    public const string SystemSoundsName = "Sonidos del sistema";

    /// <summary>Clave estable de una app: el nombre del ejecutable en minúsculas. Las reglas se guardan con ella.</summary>
    public static string GetAppKey(bool isSystemSounds, string? exeName, int processId)
    {
        if (isSystemSounds)
        {
            return SystemSoundsKey;
        }

        return string.IsNullOrWhiteSpace(exeName) ? $"#pid{processId}" : exeName.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Nombre para mostrar, en orden de preferencia: el que declara la sesión, la descripción del ejecutable
    /// y el nombre del ejecutable sin extensión.
    /// </summary>
    public static string GetDisplayName(bool isSystemSounds, string? sessionName, string? fileDescription, string? exeName, int processId)
    {
        if (isSystemSounds)
        {
            return SystemSoundsName;
        }

        if (IsUsable(sessionName))
        {
            return sessionName!.Trim();
        }

        if (IsUsable(fileDescription))
        {
            return fileDescription!.Trim();
        }

        if (!string.IsNullOrWhiteSpace(exeName))
        {
            return Path.GetFileNameWithoutExtension(exeName.Trim());
        }

        return processId > 0 ? $"Proceso {processId}" : "Desconocido";
    }

    // Los nombres "@dll,-id" sin resolver no sirven para mostrar.
    private static bool IsUsable(string? name) => !string.IsNullOrWhiteSpace(name) && !name.TrimStart().StartsWith('@');
}
