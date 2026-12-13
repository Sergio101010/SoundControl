using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using SoundControl.Core.Config;

namespace SoundControl.App.Services;

/// <summary>Una acción con atajo. <c>Repeat</c>: si al mantener pulsado se repite (subir o bajar volumen).</summary>
public sealed record HotkeyBinding(string Hotkey, string Description, Action Action, bool Repeat = false);

/// <summary>
/// Atajos de teclado globales con RegisterHotKey: funcionan aunque SoundControl no tenga el foco,
/// también dentro de un juego (salvo los que capturan el teclado a bajo nivel).
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;

    private readonly HwndSource _window;
    private readonly Dictionary<int, HotkeyBinding> _registered = [];
    private string _signature = string.Empty;

    public HotkeyService()
    {
        // Ventana solo de mensajes: recibe WM_HOTKEY sin aparecer en ningún lado.
        _window = new HwndSource(new HwndSourceParameters("SoundControlHotkeys") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _window.AddHook(WndProc);
    }

    /// <summary>
    /// Registra exactamente estos atajos (quita los anteriores). Devuelve los que Windows rechazó,
    /// normalmente porque otra app ya los usa. Si nada cambió, no hace nada y devuelve null.
    /// </summary>
    public IReadOnlyList<HotkeyBinding>? Register(IReadOnlyList<HotkeyBinding> bindings)
    {
        var signature = string.Join("|", bindings.Select(b => $"{b.Hotkey}:{b.Description}:{b.Repeat}"));
        if (signature == _signature)
        {
            // Los atajos no cambiaron, pero las acciones pueden apuntar a objetos nuevos.
            var ids = _registered.Keys.ToList();
            foreach (var id in ids)
            {
                var match = bindings.FirstOrDefault(b => b.Hotkey == _registered[id].Hotkey);
                if (match is not null)
                {
                    _registered[id] = match;
                }
            }

            return null;
        }

        _signature = signature;
        UnregisterAll();

        var failed = new List<HotkeyBinding>();
        var nextId = 1;
        foreach (var binding in bindings)
        {
            if (Hotkey.Parse(binding.Hotkey) is not { } hotkey || !Enum.TryParse<Key>(hotkey.Key, out var key))
            {
                failed.Add(binding);
                continue;
            }

            var modifiers = (uint)hotkey.Modifiers | (binding.Repeat ? 0 : ModNoRepeat);
            var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
            if (RegisterHotKey(_window.Handle, nextId, modifiers, virtualKey))
            {
                _registered[nextId] = binding;
            }
            else
            {
                failed.Add(binding);
            }

            nextId++;
        }

        return failed;
    }

    /// <summary>Suelta todos los atajos (mientras se elige uno nuevo). El próximo Register los vuelve a tomar.</summary>
    public void Suspend()
    {
        UnregisterAll();
        _signature = string.Empty;
    }

    public void Dispose()
    {
        UnregisterAll();
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered.Keys)
        {
            UnregisterHotKey(_window.Handle, id);
        }

        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _registered.TryGetValue(wParam.ToInt32(), out var binding))
        {
            handled = true;
            binding.Action();
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
