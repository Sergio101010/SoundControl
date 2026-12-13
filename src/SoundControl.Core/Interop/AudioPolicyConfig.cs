using System.Runtime.InteropServices;

namespace SoundControl.Core.Interop;

/// <summary>
/// Salida (o entrada) por app: la misma función que "Volumen de la app y preferencias de dispositivo"
/// de la configuración de Windows. Usa una fábrica WinRT interna y no documentada
/// (Windows.Media.Internal.AudioPolicyConfig). Para no depender de su forma exacta:
/// - Se pide con el IID de la versión de Windows. Si Microsoft cambia la interfaz, cambia el IID,
///   la activación falla y la función queda desactivada en vez de llamar a una tabla equivocada.
/// - Solo se usan tres métodos, llamados por su posición en la tabla virtual.
/// </summary>
internal sealed unsafe class AudioPolicyConfig : IDisposable
{
    private const string ClassName = "Windows.Media.Internal.AudioPolicyConfig";

    // Windows 10 21H2 (compilación 21390) en adelante, y la versión anterior.
    private static readonly Guid Iid21H2 = new("AB3D4648-E242-459F-B02F-541C70306324");
    private static readonly Guid IidDownlevel = new("2A59116D-6C4F-45E0-A74F-707E3FEF9258");

    // IUnknown (3) + IInspectable (3) + 19 métodos que no se usan.
    private const int SetPersistedDefaultSlot = 25;
    private const int GetPersistedDefaultSlot = 26;

    private IntPtr _factory;

    private AudioPolicyConfig(IntPtr factory) => _factory = factory;

    /// <summary>Intenta obtener la fábrica. Devuelve null (y el motivo) si este Windows no la tiene.</summary>
    public static AudioPolicyConfig? TryCreate(out string? error)
    {
        error = null;
        var iid = Environment.OSVersion.Version.Build >= 21390 ? Iid21H2 : IidDownlevel;
        var hr = WindowsCreateString(ClassName, ClassName.Length, out var className);
        if (hr < 0)
        {
            error = $"No se pudo preparar la activación (0x{hr:X8}).";
            return null;
        }

        try
        {
            hr = RoGetActivationFactory(className, ref iid, out var factory);
            if (hr < 0 || factory == IntPtr.Zero)
            {
                error = $"Esta versión de Windows no ofrece la salida por app (0x{hr:X8}).";
                return null;
            }

            return new AudioPolicyConfig(factory);
        }
        finally
        {
            WindowsDeleteString(className);
        }
    }

    /// <summary>Fija el dispositivo de una app (identificada por uno de sus procesos). null vuelve al predeterminado.</summary>
    public int SetPersistedDefault(int processId, EDataFlow flow, ERole role, string? deviceInterfaceId)
    {
        var value = IntPtr.Zero;
        if (deviceInterfaceId is not null)
        {
            var hr = WindowsCreateString(deviceInterfaceId, deviceInterfaceId.Length, out value);
            if (hr < 0)
            {
                return hr;
            }
        }

        try
        {
            var function = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr, int>)Slot(SetPersistedDefaultSlot);
            return function(_factory, (uint)processId, (int)flow, (int)role, value);
        }
        finally
        {
            if (value != IntPtr.Zero)
            {
                WindowsDeleteString(value);
            }
        }
    }

    public int GetPersistedDefault(int processId, EDataFlow flow, ERole role, out string? deviceInterfaceId)
    {
        deviceInterfaceId = null;
        var value = IntPtr.Zero;
        var function = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr*, int>)Slot(GetPersistedDefaultSlot);
        var hr = function(_factory, (uint)processId, (int)flow, (int)role, &value);
        if (value != IntPtr.Zero)
        {
            var buffer = WindowsGetStringRawBuffer(value, out var length);
            deviceInterfaceId = length == 0 ? null : new string(buffer, 0, (int)length);
            WindowsDeleteString(value);
        }

        return hr;
    }

    public void Dispose()
    {
        if (_factory != IntPtr.Zero)
        {
            Marshal.Release(_factory);
            _factory = IntPtr.Zero;
        }
    }

    private IntPtr Slot(int index)
    {
        ObjectDisposedException.ThrowIf(_factory == IntPtr.Zero, this);
        return (*(IntPtr**)_factory)[index];
    }

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr value);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr value);

    [DllImport("combase.dll")]
    private static extern char* WindowsGetStringRawBuffer(IntPtr value, out uint length);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
}
