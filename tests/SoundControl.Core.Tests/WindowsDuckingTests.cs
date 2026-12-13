using Microsoft.Win32;
using SoundControl.Core.Rules;

namespace SoundControl.Core.Tests;

public sealed class WindowsDuckingTests : IDisposable
{
    // Clave de prueba propia: nunca se toca la configuración real de Windows.
    private readonly string _subKey = @"Software\SoundControlTests\" + Guid.NewGuid().ToString("N");

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_subKey, throwOnMissingSubKey: false);

    [Fact]
    public void MissingValue_MeansWindowsDefaultReduceBy80()
    {
        Assert.Equal(DuckingPreference.ReduceBy80, new WindowsDucking(_subKey).Get());
    }

    [Fact]
    public void Set_IsReadBack()
    {
        var ducking = new WindowsDucking(_subKey);

        ducking.Set(DuckingPreference.DoNothing);

        Assert.Equal(DuckingPreference.DoNothing, ducking.Get());
        using var key = Registry.CurrentUser.OpenSubKey(_subKey);
        Assert.Equal(RegistryValueKind.DWord, key!.GetValueKind("UserDuckingPreference"));
        Assert.Equal(3, key.GetValue("UserDuckingPreference"));
    }

    [Fact]
    public void UnknownValue_FallsBackToDefault()
    {
        using (var key = Registry.CurrentUser.CreateSubKey(_subKey))
        {
            key.SetValue("UserDuckingPreference", 42, RegistryValueKind.DWord);
        }

        Assert.Equal(DuckingPreference.ReduceBy80, new WindowsDucking(_subKey).Get());
    }
}
