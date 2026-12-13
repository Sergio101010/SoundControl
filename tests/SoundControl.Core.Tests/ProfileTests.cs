using SoundControl.Core.Audio;
using SoundControl.Core.Config;
using SoundControl.Core.Rules;

namespace SoundControl.Core.Tests;

public class ProfileTests
{
    private const string Fortnite = "fortniteclient-win64-shipping.exe";

    [Theory]
    [InlineData("ctrl+alt+d1", "Ctrl+Alt+D1", "Ctrl + Alt + 1")]
    [InlineData("Alt + Shift + Up", "Alt+Shift+Up", "Alt + Shift + ↑")]
    [InlineData("F13", "F13", "F13")]
    [InlineData("Win+Ctrl+NumPad5", "Ctrl+Win+NumPad5", "Ctrl + Win + Num 5")]
    public void Hotkey_ParsesAndNormalizes(string text, string stored, string display)
    {
        var hotkey = Hotkey.Parse(text);
        Assert.NotNull(hotkey);
        Assert.Equal(stored, hotkey!.ToString());
        Assert.Equal(display, hotkey.Display);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("Ctrl+")]
    [InlineData("Hyper+A")]
    public void Hotkey_RejectsInvalid(string text) => Assert.Null(Hotkey.Parse(text));

    [Fact]
    public void Migration_CreatesNormalWithCurrentRules()
    {
        var settings = new SoundControlSettings().WithApp(Fortnite, "Fortnite", new RuleSettings(80)).EnsureProfiles();

        var normal = Assert.Single(settings.Profiles);
        Assert.Equal("Normal", normal.Name);
        Assert.Equal(normal.Id, settings.ActiveProfileId);
        Assert.Single(normal.Apps);
        Assert.Same(settings, settings.EnsureProfiles());
    }

    [Fact]
    public void Activate_SavesCurrentIntoActive_AndLoadsTarget()
    {
        var settings = new SoundControlSettings().EnsureProfiles().AddProfile("Juego", out var game);
        var normalId = settings.ActiveProfileId!;

        settings = settings.ActivateProfile(game)
            .WithApp(Fortnite, "Fortnite", new RuleSettings(80))
            .WithPinned(AudioFlow.Output, new PinnedDevice("{headphones}", "Auriculares"));
        Assert.Equal(game, settings.ActiveProfileId);

        settings = settings.ActivateProfile(normalId);
        Assert.Empty(settings.Apps);
        Assert.Null(settings.PinnedOutput);

        settings = settings.ActivateProfile(game);
        Assert.Equal(80, settings.ForApp(Fortnite)?.LockedVolume);
        Assert.Equal("{headphones}", settings.PinnedOutput?.DeviceId);
        Assert.Equal(2, settings.FindProfile(game)!.RuleCount);
    }

    [Fact]
    public void AddProfile_CopiesCurrentRules_WithUniqueName()
    {
        var settings = new SoundControlSettings().WithApp(Fortnite, "Fortnite", new RuleSettings(80)).EnsureProfiles()
            .AddProfile("Normal", out var copy);

        Assert.Equal("Normal 2", settings.FindProfile(copy)!.Name);
        Assert.Single(settings.FindProfile(copy)!.Apps);
    }

    [Fact]
    public void Remove_KeepsTheLast_AndActivatesAnotherWhenRemovingActive()
    {
        var settings = new SoundControlSettings().EnsureProfiles();
        Assert.Same(settings, settings.RemoveProfile(settings.ActiveProfileId!));

        settings = settings.AddProfile("Juego", out var game).ActivateProfile(game).WithApp(Fortnite, "Fortnite", new RuleSettings(80));
        settings = settings.RemoveProfile(game);

        var remaining = Assert.Single(settings.Profiles);
        Assert.Equal(remaining.Id, settings.ActiveProfileId);
        Assert.Empty(settings.Apps);
    }

    [Fact]
    public void Hotkey_IsUniqueAcrossAllBindings()
    {
        var settings = new SoundControlSettings().EnsureProfiles().AddProfile("Juego", out var game);
        settings = settings.WithProfileHotkey(game, "Ctrl+Alt+D1");
        settings = settings.WithAppHotkeys(Fortnite, "Fortnite", a => a with { VolumeUp = "ctrl+alt+d1" }, "ctrl+alt+d1");

        Assert.Null(settings.FindProfile(game)!.Hotkey);
        Assert.Equal("Ctrl+Alt+D1", Assert.Single(settings.AppHotkeys).VolumeUp);

        settings = settings.WithGlobalHotkeys((h, k) => h with { ToggleRules = k }, "Ctrl+Alt+D1");
        Assert.Empty(settings.AppHotkeys);
        Assert.Equal("Ctrl+Alt+D1", settings.Hotkeys.ToggleRules);
    }

    [Fact]
    public void ProfilesAndHotkeys_RoundTrip()
    {
        var settings = new SoundControlSettings().EnsureProfiles().AddProfile("Juego", out var game)
            .UpdateProfile(game, p => p with { TriggerApps = [new AppTrigger(Fortnite, "Fortnite")] })
            .WithProfileHotkey(game, "Ctrl+Alt+J")
            .WithGlobalHotkeys((h, k) => h with { NextOutput = k }, "Ctrl+Alt+O");

        var directory = Path.Combine(Path.GetTempPath(), "SoundControlTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(directory, "config.json"));
            store.Save(settings);
            var loaded = store.Load().Settings;
            Assert.Equal(2, loaded.Profiles.Count);
            Assert.Equal("Ctrl+Alt+J", loaded.FindProfile(game)!.Hotkey);
            Assert.Equal(Fortnite, Assert.Single(loaded.FindProfile(game)!.TriggerApps).AppKey);
            Assert.Equal("Ctrl+Alt+O", loaded.Hotkeys.NextOutput);
            Assert.DoesNotContain("ruleCount", File.ReadAllText(store.FilePath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void AutoSwitch_ActivatesOnOpen_AndReturnsOnClose()
    {
        var profiles = new[]
        {
            new ProfileSettings("normal", "Normal"),
            new ProfileSettings("game", "Juego") { TriggerApps = [new AppTrigger(Fortnite, "Fortnite")] },
        };
        var auto = new ProfileAutoSwitch();

        Assert.Null(auto.Update(["discord.exe"], profiles, "normal"));
        Assert.Equal("game", auto.Update(["discord.exe", Fortnite.ToUpperInvariant()], profiles, "normal"));
        Assert.Null(auto.Update(["discord.exe", Fortnite], profiles, "game"));
        Assert.Equal("normal", auto.Update(["discord.exe"], profiles, "game"));
        Assert.Null(auto.Update(["discord.exe"], profiles, "normal"));
    }

    [Fact]
    public void AutoSwitch_ManualChoiceCancelsReturn_AndAlreadyActiveDoesNothing()
    {
        var profiles = new[]
        {
            new ProfileSettings("normal", "Normal"),
            new ProfileSettings("music", "Música"),
            new ProfileSettings("game", "Juego") { TriggerApps = [new AppTrigger(Fortnite, "Fortnite")] },
        };
        var auto = new ProfileAutoSwitch();
        auto.Update([], profiles, "normal");

        Assert.Equal("game", auto.Update([Fortnite], profiles, "normal"));
        auto.Reset();
        Assert.Null(auto.Update([], profiles, "music"));

        var manual = new ProfileAutoSwitch();
        manual.Update([], profiles, "game");
        Assert.Null(manual.Update([Fortnite], profiles, "game"));
        Assert.Null(manual.Update([], profiles, "game"));
    }
}
