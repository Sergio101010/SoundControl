using Microsoft.Win32;
using SoundControl.Core.Config;

namespace SoundControl.Core.Tests;

public sealed class StartupRegistrationTests : IDisposable
{
    // Clave de prueba propia: nunca se toca el inicio real de Windows.
    private readonly string _runKey = @"Software\SoundControlTests\Run" + Guid.NewGuid().ToString("N");

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_runKey, throwOnMissingSubKey: false);

    [Fact]
    public void EnableAndDisable()
    {
        var startup = new StartupRegistration("SoundControl", _runKey);
        Assert.False(startup.IsEnabled);

        startup.Enable(@"C:\Apps\SoundControl\SoundControl.App.exe");

        Assert.True(startup.IsEnabled);
        Assert.Equal("\"C:\\Apps\\SoundControl\\SoundControl.App.exe\" --tray", startup.RegisteredCommand);

        startup.Disable();
        Assert.False(startup.IsEnabled);
        startup.Disable();
    }

    [Fact]
    public void RefreshPath_FixesMovedApp_AndIgnoresWhenDisabled()
    {
        var startup = new StartupRegistration("SoundControl", _runKey);
        Assert.False(startup.RefreshPath(@"C:\Nueva\SoundControl.App.exe"));
        Assert.False(startup.IsEnabled);

        startup.Enable(@"C:\Vieja\SoundControl.App.exe");

        Assert.True(startup.RefreshPath(@"C:\Nueva\SoundControl.App.exe"));
        Assert.Contains(@"C:\Nueva\", startup.RegisteredCommand);
        Assert.False(startup.RefreshPath(@"C:\Nueva\SoundControl.App.exe"));
    }
}
