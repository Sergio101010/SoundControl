using SoundControl.Core.Rules;

namespace SoundControl.Core.Tests;

public class RestoreThrottleTests
{
    private static readonly DateTime T0 = new(2026, 12, 12, 21, 0, 0);

    [Fact]
    public void FewRestores_AreImmediate()
    {
        var throttle = new RestoreThrottle(burstCount: 5);

        for (var i = 0; i < 4; i++)
        {
            var now = T0.AddMilliseconds(i * 100);
            Assert.Equal(TimeSpan.Zero, throttle.GetDelay("fortnite", now));
            Assert.False(throttle.RecordRestore("fortnite", now));
        }
    }

    [Fact]
    public void Burst_SwitchesToOneRestorePerInterval()
    {
        var throttle = new RestoreThrottle(burstCount: 5, throttledInterval: TimeSpan.FromSeconds(1));
        var entered = false;
        for (var i = 0; i < 5; i++)
        {
            entered = throttle.RecordRestore("fortnite", T0.AddMilliseconds(i * 100));
        }

        Assert.True(entered);
        Assert.Equal(TimeSpan.FromMilliseconds(700), throttle.GetDelay("fortnite", T0.AddMilliseconds(700)));
        Assert.Equal(TimeSpan.Zero, throttle.GetDelay("fortnite", T0.AddMilliseconds(1400)));
    }

    [Fact]
    public void Warning_IsReportedOnlyWhenEntering()
    {
        var throttle = new RestoreThrottle(burstCount: 3);
        var warnings = 0;
        for (var i = 0; i < 10; i++)
        {
            if (throttle.RecordRestore("x", T0.AddMilliseconds(i * 100)))
            {
                warnings++;
            }
        }

        Assert.Equal(1, warnings);
    }

    [Fact]
    public void CalmApp_LeavesThrottledMode()
    {
        var throttle = new RestoreThrottle(burstCount: 3, calmAfter: TimeSpan.FromSeconds(10));
        for (var i = 0; i < 3; i++)
        {
            throttle.RecordRestore("x", T0.AddMilliseconds(i * 100));
        }

        var later = T0.AddSeconds(15);
        Assert.Equal(TimeSpan.Zero, throttle.GetDelay("x", later));
        Assert.False(throttle.RecordRestore("x", later));
    }

    [Fact]
    public void Keys_AreIndependent()
    {
        var throttle = new RestoreThrottle(burstCount: 2);
        throttle.RecordRestore("a", T0);
        throttle.RecordRestore("a", T0.AddMilliseconds(10));

        Assert.NotEqual(TimeSpan.Zero, throttle.GetDelay("a", T0.AddMilliseconds(20)));
        Assert.Equal(TimeSpan.Zero, throttle.GetDelay("b", T0.AddMilliseconds(20)));
    }
}
