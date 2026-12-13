using Microsoft.Win32;

namespace SoundControl.Core.Rules;

/// <summary>Opciones de la pestaña Comunicaciones del panel de sonido de Windows.</summary>
public enum DuckingPreference
{
    MuteOthers = 0,
    ReduceBy80 = 1,
    ReduceBy50 = 2,
    DoNothing = 3,
}

/// <summary>
/// Atenuación de comunicaciones de Windows ("cuando Windows detecte actividad de comunicaciones").
/// Vive en HKCU\Software\Microsoft\Multimedia\Audio\UserDuckingPreference; sin valor, Windows reduce un 80%.
/// </summary>
public sealed class WindowsDucking(string subKeyPath = WindowsDucking.DefaultSubKey)
{
    public const string DefaultSubKey = @"Software\Microsoft\Multimedia\Audio";
    private const string ValueName = "UserDuckingPreference";

    public DuckingPreference Get()
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKeyPath);
        return key?.GetValue(ValueName) is int value && Enum.IsDefined((DuckingPreference)value)
            ? (DuckingPreference)value
            : DuckingPreference.ReduceBy80;
    }

    public void Set(DuckingPreference preference)
    {
        using var key = Registry.CurrentUser.CreateSubKey(subKeyPath);
        key.SetValue(ValueName, (int)preference, RegistryValueKind.DWord);
    }

    public static string Describe(DuckingPreference preference) => preference switch
    {
        DuckingPreference.MuteOthers => "silenciar todos los demás sonidos",
        DuckingPreference.ReduceBy80 => "reducir los demás sonidos un 80%",
        DuckingPreference.ReduceBy50 => "reducir los demás sonidos un 50%",
        DuckingPreference.DoNothing => "no hacer nada",
        _ => preference.ToString(),
    };
}
