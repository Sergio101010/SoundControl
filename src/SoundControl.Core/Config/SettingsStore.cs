using System.Text.Encodings.Web;
using System.Text.Json;

namespace SoundControl.Core.Config;

public sealed record SettingsLoadResult(SoundControlSettings Settings, string? Warning);

/// <summary>Lee y guarda config.json. La escritura es atómica: un corte a mitad no deja el archivo dañado.</summary>
public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string DefaultPath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundControl", "config.json");

    public string FilePath { get; } = path;

    public SettingsLoadResult Load()
    {
        if (!File.Exists(FilePath))
        {
            return new SettingsLoadResult(new SoundControlSettings(), null);
        }

        try
        {
            var settings = JsonSerializer.Deserialize<SoundControlSettings>(File.ReadAllText(FilePath), JsonOptions)
                ?? new SoundControlSettings();
            return new SettingsLoadResult(settings, null);
        }
        catch (JsonException ex)
        {
            var backup = FilePath + $".danado-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(FilePath, backup, overwrite: true);
            return new SettingsLoadResult(
                new SoundControlSettings(),
                $"config.json estaba dañado ({ex.Message}). Se guardó una copia en {backup} y se empezó con la configuración por defecto.");
        }
    }

    public void Save(SoundControlSettings settings) => WriteAtomically(FilePath, Serialize(settings));

    /// <summary>Copia de seguridad de la configuración en un archivo elegido por el usuario.</summary>
    public static void Export(SoundControlSettings settings, string path) => WriteAtomically(path, Serialize(settings));

    /// <summary>Lee una copia exportada. Lanza InvalidDataException si el archivo no es una configuración de SoundControl.</summary>
    public static SoundControlSettings Import(string path) => Parse(File.ReadAllText(path));

    /// <summary>
    /// Guarda la configuración actual junto a config.json antes de reemplazarla (al importar o restaurar),
    /// para poder volver atrás. Devuelve la ruta de la copia.
    /// </summary>
    public string BackupBeforeReplace(SoundControlSettings current, string reason)
    {
        var folder = System.IO.Path.GetDirectoryName(FilePath)!;
        var path = System.IO.Path.Combine(folder, $"config.antes-de-{reason}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        WriteAtomically(path, Serialize(current));
        return path;
    }

    public static string Serialize(SoundControlSettings settings) => JsonSerializer.Serialize(settings, JsonOptions);

    public static SoundControlSettings Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.EnumerateObject().Any(p => KnownProperties.Contains(p.Name)))
            {
                throw new InvalidDataException("El archivo no es una configuración de SoundControl.");
            }

            return JsonSerializer.Deserialize<SoundControlSettings>(json, JsonOptions)
                ?? throw new InvalidDataException("El archivo está vacío.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("El archivo no es un JSON válido: " + ex.Message, ex);
        }
    }

    private static readonly HashSet<string> KnownProperties = typeof(SoundControlSettings).GetProperties()
        .Where(p => !p.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), inherit: true))
        .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static void WriteAtomically(string path, string content)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }
}
