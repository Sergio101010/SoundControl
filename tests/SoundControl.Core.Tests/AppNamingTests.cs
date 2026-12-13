using SoundControl.Core.Audio;

namespace SoundControl.Core.Tests;

public class AppNamingTests
{
    [Fact]
    public void AppKey_IsLowercaseExeName()
    {
        Assert.Equal("fortniteclient-win64-shipping.exe",
            AppNaming.GetAppKey(false, "FortniteClient-Win64-Shipping.exe", 1234));
    }

    [Fact]
    public void AppKey_ForSystemSounds_IsFixed()
    {
        Assert.Equal(AppNaming.SystemSoundsKey, AppNaming.GetAppKey(true, "", 0));
    }

    [Fact]
    public void AppKey_WithoutExeName_UsesProcessId()
    {
        Assert.Equal("#pid42", AppNaming.GetAppKey(false, "  ", 42));
    }

    [Fact]
    public void DisplayName_PrefersSessionName()
    {
        Assert.Equal("Discord", AppNaming.GetDisplayName(false, " Discord ", "Discord Desktop", "Discord.exe", 1));
    }

    [Fact]
    public void DisplayName_IgnoresUnresolvedResourceName()
    {
        Assert.Equal("Spotify", AppNaming.GetDisplayName(false, "@%SystemRoot%\\x.dll,-101", "Spotify", "Spotify.exe", 1));
    }

    [Fact]
    public void DisplayName_FallsBackToExeWithoutExtension()
    {
        Assert.Equal("FortniteClient-Win64-Shipping",
            AppNaming.GetDisplayName(false, null, "", "FortniteClient-Win64-Shipping.exe", 1));
    }

    [Fact]
    public void DisplayName_ForSystemSounds_IsSpanishLabel()
    {
        Assert.Equal("Sonidos del sistema", AppNaming.GetDisplayName(true, "@whatever", null, null, 0));
    }

    [Fact]
    public void DisplayName_WithNothingKnown_UsesProcessId()
    {
        Assert.Equal("Proceso 77", AppNaming.GetDisplayName(false, null, null, null, 77));
    }
}
