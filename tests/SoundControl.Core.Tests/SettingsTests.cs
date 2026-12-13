using SoundControl.Core.Config;
using SoundControl.Core.Rules;

namespace SoundControl.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "SoundControlTests", Guid.NewGuid().ToString("N"));

    private string ConfigPath => Path.Combine(_directory, "config.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void MissingFile_GivesDefaults()
    {
        var result = new SettingsStore(ConfigPath).Load();

        Assert.Null(result.Warning);
        Assert.True(result.Settings.RulesEnabled);
        Assert.True(result.Settings.KeepWindowsDuckingOff);
        Assert.Empty(result.Settings.Apps);
    }

    [Fact]
    public void SaveAndLoad_RoundTrips()
    {
        var store = new SettingsStore(ConfigPath);
        var settings = new SoundControlSettings { PreviousDuckingPreference = 1 }
            .WithApp("FortniteClient-Win64-Shipping.exe", "Fortnite", new RuleSettings(LockedVolume: 80))
            .WithDevice("{0.0.0}.{abc}", "Auriculares", new RuleSettings(MaxVolume: 60, KeepUnmuted: true));

        store.Save(settings);
        var loaded = store.Load().Settings;

        Assert.Equal(80, loaded.ForApp("fortniteclient-win64-shipping.exe")?.LockedVolume);
        Assert.Equal(new RuleSettings(null, 60, true), loaded.ForDevice("{0.0.0}.{ABC}"));
        Assert.Equal(1, loaded.PreviousDuckingPreference);
        var json = File.ReadAllText(ConfigPath);
        Assert.Contains("Fortnite", json);
        Assert.DoesNotContain("\"rule\"", json);
        Assert.DoesNotContain("isEmpty", json);
    }

    [Fact]
    public void CorruptFile_IsBackedUpAndDefaultsAreUsed()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(ConfigPath, "{ esto no es json");

        var result = new SettingsStore(ConfigPath).Load();

        Assert.NotNull(result.Warning);
        Assert.Empty(result.Settings.Apps);
        Assert.False(File.Exists(ConfigPath));
        Assert.Single(Directory.GetFiles(_directory, "config.json.danado-*"));
    }

    [Fact]
    public void WithApp_EmptyRuleRemovesEntry()
    {
        var settings = new SoundControlSettings()
            .WithApp("discord.exe", "Discord", new RuleSettings(LockedVolume: 50))
            .WithApp("Discord.exe", "Discord", RuleSettings.None);

        Assert.Empty(settings.Apps);
    }

    [Fact]
    public void WithApp_ReplacesExistingRule()
    {
        var settings = new SoundControlSettings()
            .WithApp("discord.exe", "Discord", new RuleSettings(LockedVolume: 50))
            .WithApp("discord.exe", "Discord", new RuleSettings(LockedVolume: 70));

        Assert.Equal(70, Assert.Single(settings.Apps).LockedVolume);
    }

    [Fact]
    public void Policy_ConvertsPercentsAndClamps()
    {
        var settings = new SoundControlSettings()
            .WithApp("game.exe", "Game", new RuleSettings(LockedVolume: 150, MaxVolume: 40));

        var rule = RulePolicy.From(settings).ForApp("GAME.EXE");

        Assert.Equal(1f, rule?.LockedVolume);
        Assert.Equal(0.4f, rule?.MaxVolume);
    }

    [Fact]
    public void RuleDescription_IsReadable()
    {
        Assert.Equal("fijo en 80% · máx. 90% · no se silencia", new RuleSettings(80, 90, true).Describe());
        Assert.Equal(string.Empty, RuleSettings.None.Describe());
    }
}