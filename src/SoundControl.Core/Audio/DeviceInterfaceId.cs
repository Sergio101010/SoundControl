namespace SoundControl.Core.Audio;

/// <summary>
/// La salida por app no usa el id del dispositivo tal cual ("{0.0.0.00000000}.{guid}") sino su ruta
/// de interfaz: "\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{guid}#{clase de audio}".
/// </summary>
public static class DeviceInterfaceId
{
    private const string Prefix = @"\\?\SWD#MMDEVAPI#";
    private const string RenderClass = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    private const string CaptureClass = "#{2eef81be-33fa-4800-9670-1cd474972c3f}";

    public static string Pack(string endpointId, AudioFlow flow) =>
        Prefix + endpointId + (flow == AudioFlow.Output ? RenderClass : CaptureClass);

    /// <summary>De vuelta al id del dispositivo; null si viene vacío.</summary>
    public static string? Unpack(string? interfaceId)
    {
        if (string.IsNullOrWhiteSpace(interfaceId))
        {
            return null;
        }

        var id = interfaceId.Trim();
        if (id.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            id = id[Prefix.Length..];
        }

        foreach (var suffix in new[] { RenderClass, CaptureClass })
        {
            if (id.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                id = id[..^suffix.Length];
            }
        }

        return id.Length == 0 ? null : id;
    }
}
