using System.Runtime.InteropServices;
using System.Text;

namespace SoundControl.Core.Interop;

internal static class NativeMethods
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder exeName, ref uint size);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder output, uint outputSize, IntPtr reserved);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    /// <summary>Ruta completa del ejecutable de un proceso, o null si no se puede leer.</summary>
    public static string? GetProcessImagePath(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            var size = (uint)buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>Resuelve nombres del tipo "@%SystemRoot%\System32\x.dll,-123"; devuelve null si no se puede.</summary>
    public static string? ResolveIndirectString(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.TrimStart().StartsWith('@'))
        {
            return value;
        }

        var buffer = new StringBuilder(512);
        return SHLoadIndirectString(value.Trim(), buffer, (uint)buffer.Capacity, IntPtr.Zero) == 0
            ? buffer.ToString()
            : null;
    }

    public static uint? ReadUInt32Property(IPropertyStore store, PropertyKey key)
    {
        store.GetValue(ref key, out var value);
        try
        {
            return value.ValueType == PropVariant.VtUi4 ? value.UInt32 : null;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    public static string? ReadStringProperty(IPropertyStore store, PropertyKey key)
    {
        store.GetValue(ref key, out var value);
        try
        {
            return value.ValueType == PropVariant.VtLpwstr ? Marshal.PtrToStringUni(value.Pointer) : null;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }
}
