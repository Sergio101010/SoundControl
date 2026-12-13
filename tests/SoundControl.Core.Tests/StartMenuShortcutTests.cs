using SoundControl.Core.Config;

namespace SoundControl.Core.Tests;

public class StartMenuShortcutTests
{
    [Theory]
    [InlineData(@"C:\SoundControl\dist\SoundControl.exe", false, true)]
    [InlineData(@"C:\Users\x\AppData\Local\Programs\SoundControl\SoundControl.exe", false, true)]
    [InlineData(@"C:\SoundControl\dist\SoundControl.exe", true, false)]
    [InlineData(@"C:\SoundControl\src\SoundControl.App\bin\Debug\net10.0-windows\SoundControl.exe", false, false)]
    [InlineData(@"C:\SoundControl\src\SoundControl.App\bin\Release\net10.0-windows\SoundControl.exe", false, false)]
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe", false, false)]
    [InlineData(null, false, false)]
    public void ShouldOffer_OnlyForThePublishedExeWithoutShortcut(string? exe, bool exists, bool expected) =>
        Assert.Equal(expected, StartMenuShortcut.ShouldOffer(exe, exists));

    [Fact]
    public void Create_WritesAShortcutToTheExe()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sc-lnk-" + Guid.NewGuid().ToString("N"));
        var link = Path.Combine(folder, "SoundControl.lnk");
        try
        {
            StartMenuShortcut.Create(link, Environment.ProcessPath!);

            Assert.True(File.Exists(link));
            Assert.True(new FileInfo(link).Length > 0);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}