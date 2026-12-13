using SoundControl.Core.Audio;

namespace SoundControl.Core.Tests;

public class AppGroupingTests
{
    private static SessionInfo Session(
        string id, string appKey, string name, float volume = 1f, bool muted = false,
        SessionActivity activity = SessionActivity.Inactive, int pid = 100, bool system = false) =>
        new(id, "dev", pid, appKey, appKey, $"C:\\Apps\\{appKey}", name, null, system, volume, muted, activity);

    [Fact]
    public void SessionsOfSameExe_AreGroupedIntoOneApp()
    {
        var apps = AppGrouping.Group("dev",
        [
            Session("a", "discord.exe", "Discord", pid: 10),
            Session("b", "discord.exe", "Discord", pid: 11),
            Session("c", "spotify.exe", "Spotify"),
        ]);

        Assert.Equal(2, apps.Count);
        Assert.Equal(2, apps.Single(a => a.Key == "discord.exe").Sessions.Count);
    }

    [Fact]
    public void AppVolume_ComesFromActiveSession()
    {
        var app = AppGrouping.Group("dev",
        [
            Session("a", "chrome.exe", "Chrome", volume: 0.2f, pid: 1),
            Session("b", "chrome.exe", "Chrome", volume: 0.8f, activity: SessionActivity.Active, pid: 2),
        ]).Single();

        Assert.Equal(0.8f, app.Volume);
        Assert.True(app.IsActive);
    }

    [Fact]
    public void App_IsMutedOnlyWhenAllSessionsAreMuted()
    {
        var partlyMuted = AppGrouping.Group("dev",
        [
            Session("a", "game.exe", "Game", muted: true),
            Session("b", "game.exe", "Game", muted: false),
        ]).Single();
        var allMuted = AppGrouping.Group("dev",
        [
            Session("a", "game.exe", "Game", muted: true),
            Session("b", "game.exe", "Game", muted: true),
        ]).Single();

        Assert.False(partlyMuted.IsMuted);
        Assert.True(allMuted.IsMuted);
    }

    [Fact]
    public void SystemSoundsComeFirst_ThenAppsByName()
    {
        var apps = AppGrouping.Group("dev",
        [
            Session("a", "zoom.exe", "Zoom"),
            Session("b", AppNaming.SystemSoundsKey, AppNaming.SystemSoundsName, system: true, pid: 0),
            Session("c", "brave.exe", "Brave"),
        ]);

        Assert.Equal(["Sonidos del sistema", "Brave", "Zoom"], apps.Select(a => a.DisplayName));
    }

    [Fact]
    public void Grouping_IgnoresKeyCase()
    {
        var apps = AppGrouping.Group("dev",
        [
            Session("a", "Discord.exe", "Discord"),
            Session("b", "discord.exe", "Discord"),
        ]);

        Assert.Single(apps);
    }
}
