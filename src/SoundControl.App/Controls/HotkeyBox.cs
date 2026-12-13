using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SoundControl.Core.Config;

namespace SoundControl.App.Controls;

/// <summary>
/// Caja para elegir un atajo: se hace clic y se pulsa la combinación. Retroceso o Supr lo quitan,
/// Esc cancela. Mientras tiene el foco, los atajos globales se pausan para poder reasignarlos.
/// </summary>
public sealed class HotkeyBox : TextBox
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(
        nameof(Hotkey), typeof(string), typeof(HotkeyBox),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((HotkeyBox)d).ShowHotkey()));

    private static int _capturing;

    public HotkeyBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;
        ContextMenu = null;
        Cursor = Cursors.Hand;
        ToolTip = "Haz clic y pulsa la combinación. Retroceso la quita.";
        ShowHotkey();
    }

    /// <summary>Alguna caja está esperando una combinación: los atajos globales deben pausarse.</summary>
    public static event EventHandler<bool>? CapturingChanged;

    public string? Hotkey
    {
        get => (string?)GetValue(HotkeyProperty);
        set => SetValue(HotkeyProperty, value);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (++_capturing == 1)
        {
            CapturingChanged?.Invoke(this, true);
        }

        Text = "Pulsa la combinación…";
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (--_capturing == 0)
        {
            CapturingChanged?.Invoke(this, false);
        }

        ShowHotkey();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key,
        };
        var modifiers = CurrentModifiers();

        switch (key)
        {
            case Key.Tab:
                e.Handled = false;
                return;
            case Key.Escape:
                Leave();
                return;
            case Key.Back or Key.Delete when modifiers == HotkeyModifiers.None:
                Hotkey = null;
                Leave();
                return;
            case Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin:
                Text = new Core.Config.Hotkey(modifiers, "…").Display;
                return;
        }

        var hotkey = new Core.Config.Hotkey(modifiers, key.ToString());
        if (!hotkey.IsValid)
        {
            Text = "Agrega Ctrl, Alt o Shift";
            return;
        }

        Hotkey = hotkey.ToString();
        Leave();
    }

    private static HotkeyModifiers CurrentModifiers()
    {
        var modifiers = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            modifiers |= HotkeyModifiers.Ctrl;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            modifiers |= HotkeyModifiers.Alt;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            modifiers |= HotkeyModifiers.Shift;
        }

        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin))
        {
            modifiers |= HotkeyModifiers.Win;
        }

        return modifiers;
    }

    private void Leave()
    {
        ShowHotkey();
        // Devuelve el foco al contenedor para soltar la captura.
        var scope = FocusManager.GetFocusScope(this);
        FocusManager.SetFocusedElement(scope, null);
        Keyboard.ClearFocus();
    }

    private void ShowHotkey()
    {
        if (!IsKeyboardFocused)
        {
            Text = Core.Config.Hotkey.Parse(Hotkey)?.Display ?? "Sin atajo";
        }
    }
}
