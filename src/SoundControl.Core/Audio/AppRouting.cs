using System.Runtime.InteropServices;
using SoundControl.Core.Interop;

namespace SoundControl.Core.Audio;

/// <summary>
/// Elegir la salida de cada app. Envuelve la API interna de Windows y se apaga sola si no existe
/// o si falla: entonces <see cref="IsSupported"/> es false y la interfaz esconde la opción.
/// Debe usarse desde un hilo MTA (el AudioThread del motor).
/// </summary>
public sealed class AppRouting : IDisposable
{
    private AudioPolicyConfig? _config;

    private AppRouting(AudioPolicyConfig? config, string? unsupportedReason)
    {
        _config = config;
        UnsupportedReason = unsupportedReason;
    }

    public bool IsSupported => _config is not null;

    public string? UnsupportedReason { get; private set; }

    public static AppRouting Create()
    {
        try
        {
            var config = AudioPolicyConfig.TryCreate(out var error);
            return new AppRouting(config, error);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            return new AppRouting(null, "Esta versión de Windows no ofrece la salida por app: " + ex.Message);
        }
    }

    /// <summary>La salida elegida para la app del proceso, o null si usa la predeterminada.</summary>
    public string? GetOutput(int processId)
    {
        if (_config is null)
        {
            return null;
        }

        var hr = _config.GetPersistedDefault(processId, EDataFlow.Render, ERole.Multimedia, out var interfaceId);
        return hr < 0 ? null : DeviceInterfaceId.Unpack(interfaceId);
    }

    /// <summary>Manda la app del proceso a una salida; null la devuelve a la predeterminada. Lanza COMException si Windows se niega.</summary>
    public void SetOutput(int processId, string? endpointId)
    {
        if (_config is null)
        {
            throw new InvalidOperationException(UnsupportedReason ?? "La salida por app no está disponible.");
        }

        var interfaceId = endpointId is null ? null : DeviceInterfaceId.Pack(endpointId, AudioFlow.Output);
        foreach (var role in new[] { ERole.Multimedia, ERole.Console })
        {
            var hr = _config.SetPersistedDefault(processId, EDataFlow.Render, role, interfaceId);
            if (hr < 0)
            {
                Marshal.ThrowExceptionForHR(hr);
            }
        }
    }

    /// <summary>Tras un fallo inesperado se apaga, para no insistir con una API que no responde como se espera.</summary>
    public void Disable(string reason)
    {
        UnsupportedReason = reason;
        _config?.Dispose();
        _config = null;
    }

    public void Dispose() => _config?.Dispose();
}
