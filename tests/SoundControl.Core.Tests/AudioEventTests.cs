using SoundControl.Core.Audio;

namespace SoundControl.Core.Tests;

public class AudioEventTests
{
    private static readonly DateTime At = new(2026, 12, 12, 21, 14, 3, 120);

    [Fact]
    public void SessionVolumeChange_DescribesTransition()
    {
        var audioEvent = new AudioEvent(At, AudioEventKind.SessionVolumeChanged, "Altavoces", "Fortnite", 0.8f, 0.02f);

        Assert.Equal("Volumen de app · Fortnite en Altavoces: 80% → 2%", audioEvent.Describe());
        Assert.True(audioEvent.IsExternalChange);
    }

    [Fact]
    public void OwnChange_IsNotExternal()
    {
        var audioEvent = new AudioEvent(At, AudioEventKind.DeviceVolumeChanged, "Altavoces", null, 0.5f, 0.6f, ChangeSource.SoundControl);

        Assert.False(audioEvent.IsExternalChange);
        Assert.Equal("SoundControl", audioEvent.SourceLabel);
    }

    [Fact]
    public void MuteChange_SaysActivatedOrDeactivated()
    {
        var muted = new AudioEvent(At, AudioEventKind.SessionMuteChanged, "Altavoces", "Spotify", 0, 1);
        var unmuted = new AudioEvent(At, AudioEventKind.DeviceMuteChanged, "Altavoces", null, 1, 0);

        Assert.EndsWith("activado", muted.Describe());
        Assert.EndsWith("desactivado", unmuted.Describe());
    }

    [Fact]
    public void NonVolumeEvents_AreNotChanges()
    {
        var audioEvent = new AudioEvent(At, AudioEventKind.SessionAdded, "Altavoces", "Discord");

        Assert.False(audioEvent.IsExternalChange);
        Assert.Equal("-", audioEvent.SourceLabel);
    }

    [Fact]
    public void LogLine_HasTimestampSourceAndText()
    {
        var audioEvent = new AudioEvent(At, AudioEventKind.SessionVolumeChanged, "Altavoces", "Fortnite", 0.8f, 0.02f);

        Assert.Equal("2026-12-12 21:14:03.120 | externo      | Volumen de app · Fortnite en Altavoces: 80% → 2%",
            audioEvent.ToLogLine());
    }

    [Theory]
    [InlineData(0f, "0%")]
    [InlineData(0.005f, "1%")]
    [InlineData(0.4449f, "44%")]
    [InlineData(1f, "100%")]
    public void Percent_RoundsToWholeNumbers(float value, string expected)
    {
        Assert.Equal(expected, AudioEvent.Percent(value));
    }
}
