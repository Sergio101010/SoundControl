using SoundControl.Core.Config;

namespace SoundControl.Core.Tests;

public class SettingsTransferTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sc-transfer-" + Guid.NewGuid().ToString("N"));

    public SettingsTransferTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ExportThenImport_KeepsEverything()
    {
        var settings = new SoundControlSettings { Theme = AppTheme.Light, FollowHeadphones = true }
            .EnsureProfiles()
            .WithRoute("discord.exe", "Discord", "{0.0.0.00000000}.{a}", "Auriculares");
        var path = Path.Combine(_folder, "copia.json");

        SettingsStore.Export(settings, path);
        var imported = SettingsStore.Import(path);

        Assert.Equal(AppTheme.Light, imported.Theme);
        Assert.True(imported.FollowHeadphones);
        Assert.Equal("Auriculares", imported.RouteFor("discord.exe")?.DeviceName);
        Assert.Contains("\"theme\": \"Light\"", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("{ \"name\": \"otra-app\", \"version\": \"1.0\" }")]
    [InlineData("[1, 2, 3]")]
    [InlineData("esto no es json")]
    [InlineData("")]
    public void Import_RejectsFilesThatAreNotSoundControlSettings(string content)
    {
        var path = Path.Combine(_folder, "otro.json");
        File.WriteAllText(path, content);

        Assert.Throws<InvalidDataException>(() => SettingsStore.Import(path));
    }

    [Fact]
    public void BackupBeforeReplace_WritesACopyNextToConfig()
    {
        var store = new SettingsStore(Path.Combine(_folder, "config.json"));

        var backup = store.BackupBeforeReplace(new SoundControlSettings { RulesEnabled = false }, "restaurar");

        Assert.Equal(_folder, Path.GetDirectoryName(backup));
        Assert.StartsWith("config.antes-de-restaurar-", Path.GetFileName(backup));
        Assert.False(SettingsStore.Import(backup).RulesEnabled);
    }
}