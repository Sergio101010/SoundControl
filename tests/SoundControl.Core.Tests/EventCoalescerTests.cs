using SoundControl.Core.Audio;
using SoundControl.Core.Logging;

namespace SoundControl.Core.Tests;

public class EventCoalescerTests
{
    private static readonly DateTime T0 = new(2026, 12, 12, 21, 0, 0);

    private static AudioEvent AppVolume(double secondsAfter, float from, float to, ChangeSource source = ChangeSource.External, string app = "Fortnite") =>
        new(T0.AddSeconds(secondsAfter), AudioEventKind.SessionVolumeChanged, "Auriculares", app, from, to, source);

    [Fact]
    public void ConsecutiveChanges_BecomeOneTransition()
    {
        var coalescer = new EventCoalescer(TimeSpan.FromSeconds(1));

        Assert.Empty(coalescer.Push(AppVolume(0.0, 0.80f, 0.60f)));
        Assert.Empty(coalescer.Push(AppVolume(0.3, 0.60f, 0.30f)));
        Assert.Empty(coalescer.Push(AppVolume(0.6, 0.30f, 0.02f)));

        var merged = Assert.Single(coalescer.Flush(T0.AddSeconds(2)));
        Assert.Equal(0.80f, merged.OldValue);
        Assert.Equal(0.02f, merged.NewValue);
        Assert.Equal(T0, merged.Timestamp);
    }

    [Fact]
    public void Flush_WaitsUntilWindowPasses()
    {
        var coalescer = new EventCoalescer(TimeSpan.FromSeconds(1));
        coalescer.Push(AppVolume(0, 0.5f, 0.4f));

        Assert.Empty(coalescer.Flush(T0.AddMilliseconds(500)));
        Assert.Single(coalescer.Flush(T0.AddMilliseconds(1500)));
        Assert.Empty(coalescer.Flush(T0.AddSeconds(5)));
    }

    [Fact]
    public void DifferentSourceOrApp_IsNotMerged()
    {
        var coalescer = new EventCoalescer(TimeSpan.FromSeconds(1));
        coalescer.Push(AppVolume(0, 0.8f, 0.5f));

        var afterRestore = coalescer.Push(AppVolume(0.1, 0.5f, 0.8f, ChangeSource.SoundControl));
        var afterOtherApp = coalescer.Push(AppVolume(0.2, 1f, 0.5f, app: "Discord"));

        Assert.Equal(0.5f, Assert.Single(afterRestore).NewValue);
        Assert.Equal(ChangeSource.SoundControl, Assert.Single(afterOtherApp).Source);
    }

    [Fact]
    public void OtherEvents_PassThroughAfterPendingGroup()
    {
        var coalescer = new EventCoalescer(TimeSpan.FromSeconds(1));
        coalescer.Push(AppVolume(0, 0.8f, 0.5f));

        var ready = coalescer.Push(new AudioEvent(T0.AddSeconds(0.1), AudioEventKind.SessionAdded, "Auriculares", "Spotify"));

        Assert.Equal([AudioEventKind.SessionVolumeChanged, AudioEventKind.SessionAdded], ready.Select(e => e.Kind));
    }

    [Fact]
    public void GroupEndingWhereItStarted_IsDropped()
    {
        var coalescer = new EventCoalescer(TimeSpan.FromSeconds(1));
        coalescer.Push(AppVolume(0, 0.5f, 0.7f, ChangeSource.SoundControl));
        coalescer.Push(AppVolume(0.2, 0.7f, 0.5f, ChangeSource.SoundControl));

        Assert.Empty(coalescer.FlushAll());
    }

    [Fact]
    public void ChangesFarApart_AreSeparate()
    {
        var coalescer = new EventCoalescer(TimeSpan.FromSeconds(1));
        coalescer.Push(AppVolume(0, 0.8f, 0.5f));

        var ready = coalescer.Push(AppVolume(3, 0.5f, 0.2f));

        Assert.Equal(0.5f, Assert.Single(ready).NewValue);
        Assert.Equal(0.2f, Assert.Single(coalescer.FlushAll()).NewValue);
    }
}
