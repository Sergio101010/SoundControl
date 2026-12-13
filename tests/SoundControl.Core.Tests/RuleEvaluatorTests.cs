using SoundControl.Core.Rules;

namespace SoundControl.Core.Tests;

public class RuleEvaluatorTests
{
    [Fact]
    public void NoRule_NeedsNothing()
    {
        Assert.Null(RuleEvaluator.Evaluate(null, 0.02f, true));
        Assert.Null(RuleEvaluator.Evaluate(new VolumeRule(), 0.02f, true));
    }

    [Fact]
    public void Lock_RestoresLockedVolume()
    {
        var correction = RuleEvaluator.Evaluate(new VolumeRule(LockedVolume: 0.8f), 0.02f, false);

        Assert.Equal(new Correction(0.8f, false), correction);
    }

    [Fact]
    public void Lock_AtSameVolume_NeedsNothing()
    {
        Assert.Null(RuleEvaluator.Evaluate(new VolumeRule(LockedVolume: 0.8f), 0.80001f, false));
    }

    [Fact]
    public void Max_OnlyLowersVolumeAboveIt()
    {
        var rule = new VolumeRule(MaxVolume: 0.6f);

        Assert.Equal(0.6f, RuleEvaluator.Evaluate(rule, 0.9f, false)?.Volume);
        Assert.Null(RuleEvaluator.Evaluate(rule, 0.3f, false));
    }

    [Fact]
    public void LockAboveMax_IsCappedAtMax()
    {
        var correction = RuleEvaluator.Evaluate(new VolumeRule(LockedVolume: 0.9f, MaxVolume: 0.5f), 0.2f, false);

        Assert.Equal(0.5f, correction?.Volume);
    }

    [Fact]
    public void KeepUnmuted_UnmutesWithoutTouchingVolume()
    {
        var correction = RuleEvaluator.Evaluate(new VolumeRule(KeepUnmuted: true), 0.4f, true);

        Assert.Equal(new Correction(null, true), correction);
        Assert.Null(RuleEvaluator.Evaluate(new VolumeRule(KeepUnmuted: true), 0.4f, false));
    }

    [Fact]
    public void Lock_DoesNotTouchMute()
    {
        Assert.Null(RuleEvaluator.Evaluate(new VolumeRule(LockedVolume: 0.5f), 0.5f, true));
    }
}
