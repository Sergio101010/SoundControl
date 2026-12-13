namespace SoundControl.Core.Config;

/// <summary>Modificadores con los mismos valores que MOD_ALT, MOD_CONTROL, MOD_SHIFT y MOD_WIN de RegisterHotKey.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Ctrl = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>
/// Un atajo de teclado global, guardado como texto: "Ctrl+Alt+D1". La tecla usa los nombres de
/// System.Windows.Input.Key (D1, F5, Up, NumPad3…), que la app convierte a código de tecla.
/// </summary>
public sealed record Hotkey(HotkeyModifiers Modifiers, string Key)
{
    private static readonly (HotkeyModifiers Flag, string Name)[] ModifierNames =
    [
        (HotkeyModifiers.Ctrl, "Ctrl"),
        (HotkeyModifiers.Alt, "Alt"),
        (HotkeyModifiers.Shift, "Shift"),
        (HotkeyModifiers.Win, "Win"),
    ];

    /// <summary>Sin modificadores solo valen las teclas de función: lo demás chocaría con escribir o jugar.</summary>
    public bool IsValid => Key.Length > 0 && (Modifiers != HotkeyModifiers.None || IsFunctionKey(Key));

    /// <summary>Texto para mostrar: "Ctrl + Alt + 1".</summary>
    public string Display => string.Join(" + ", ModifierNames.Where(m => Modifiers.HasFlag(m.Flag)).Select(m => m.Name).Append(DisplayKey(Key)));

    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        var modifiers = HotkeyModifiers.None;
        foreach (var part in parts[..^1])
        {
            modifiers |= part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => HotkeyModifiers.Ctrl,
                "alt" => HotkeyModifiers.Alt,
                "shift" or "mayús" => HotkeyModifiers.Shift,
                "win" or "windows" => HotkeyModifiers.Win,
                _ => (HotkeyModifiers)(-1),
            };
            if ((int)modifiers < 0)
            {
                return null;
            }
        }

        // Los nombres de tecla van como en System.Windows.Input.Key: empiezan en mayúscula.
        var key = parts[^1];
        var hotkey = new Hotkey(modifiers, char.ToUpperInvariant(key[0]) + key[1..]);
        return hotkey.IsValid ? hotkey : null;
    }

    /// <summary>Forma guardada y comparable: "Ctrl+Alt+D1".</summary>
    public override string ToString() =>
        string.Join("+", ModifierNames.Where(m => Modifiers.HasFlag(m.Flag)).Select(m => m.Name).Append(Key));

    /// <summary>Normaliza un texto de atajo; null si está vacío o no es válido.</summary>
    public static string? Normalize(string? text) => Parse(text)?.ToString();

    public static bool SameHotkey(string? a, string? b) =>
        Normalize(a) is { } left && string.Equals(left, Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static bool IsFunctionKey(string key) =>
        key.Length is 2 or 3 && (key[0] is 'F' or 'f') && int.TryParse(key[1..], out var n) && n is >= 1 and <= 24;

    private static string DisplayKey(string key) => key switch
    {
        _ when key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1]) => key[1..],
        _ when key.StartsWith("NumPad", StringComparison.Ordinal) && key.Length == 7 => "Num " + key[6..],
        "Up" => "↑",
        "Down" => "↓",
        "Left" => "←",
        "Right" => "→",
        "OemPlus" or "Add" => "+",
        "OemMinus" or "Subtract" => "-",
        "OemComma" => ",",
        "OemPeriod" => ".",
        "PageUp" or "Prior" => "Re Pág",
        "PageDown" or "Next" => "Av Pág",
        "Space" => "Espacio",
        "Return" or "Enter" => "Enter",
        "Insert" => "Insert",
        "Delete" => "Supr",
        "Home" => "Inicio",
        "End" => "Fin",
        _ => key,
    };
}
