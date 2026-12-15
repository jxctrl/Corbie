using Vision.Desktop.Gestures;

namespace Vision.Desktop.Tests;

public class SealHoldTrackerTests
{
    private const double Step = 1.0 / 15; // 15 Hz sampling

    private static List<double> Run(SealHoldTracker tracker, IEnumerable<(double Time, bool Posed)> samples)
    {
        var fired = new List<double>();
        foreach (var (time, posed) in samples)
            if (tracker.Update(posed, posed, time, out _))
                fired.Add(time);
        return fired;
    }

    private static IEnumerable<(double, bool)> Pose(double from, double to, Func<double, bool>? posed = null)
    {
        for (double t = from; t < to; t += Step)
            yield return (t, posed?.Invoke(t) ?? true);
    }

    [Fact]
    public void Seal_HeldLongEnough_FiresOnce()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 0.6 };
        var fired = Run(tracker, Pose(0, 2.0));

        Assert.Single(fired);
        Assert.InRange(fired[0], 0.6, 0.7);
    }

    [Fact]
    public void Seal_ShownTooBriefly_DoesNotFire()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 0.6 };
        var samples = Pose(0, 0.45).Concat(Pose(0.45, 3, _ => false));

        Assert.Empty(Run(tracker, samples));
    }

    [Fact]
    public void SingleMissedSample_DoesNotRestartTheHold()
    {
        // Reference seal lasts ~0.73 s; one blurred frame in the middle must not cost the trigger.
        var tracker = new SealHoldTracker { HoldSeconds = 0.6 };
        var fired = Run(tracker, Pose(0, 0.8, t => Math.Abs(t - 0.4) > Step / 2));

        Assert.Single(fired);
    }

    [Fact]
    public void LongDropout_RestartsTheHold()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 0.6 };
        // 0.45 s posed, 0.5 s lost, 0.45 s posed: neither stretch reaches the hold time.
        var samples = Pose(0, 0.45).Concat(Pose(0.45, 0.95, _ => false)).Concat(Pose(0.95, 1.4));

        Assert.Empty(Run(tracker, samples));
    }

    [Fact]
    public void AfterTrigger_SealMustBeReleasedBeforeFiringAgain()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 0.5, CooldownSeconds = 1.0 };
        // Held continuously for 6 s: one trigger only, not one per second.
        Assert.Single(Run(tracker, Pose(0, 6)));
    }

    [Fact]
    public void Released_AndPosedAgainAfterCooldown_FiresAgain()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 0.5, CooldownSeconds = 1.0 };
        var samples = Pose(0, 1.0).Concat(Pose(1.0, 2.5, _ => false)).Concat(Pose(2.5, 4.0));

        Assert.Equal(2, Run(tracker, samples).Count);
    }

    [Fact]
    public void Released_AndPosedAgainDuringCooldown_DoesNotFire()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 0.4, CooldownSeconds = 3.0 };
        var samples = Pose(0, 0.8).Concat(Pose(0.8, 1.3, _ => false)).Concat(Pose(1.3, 2.4));

        Assert.Single(Run(tracker, samples));
    }

    private static List<double> RunBlocked(SealHoldTracker tracker, IEnumerable<(double Time, bool Posed)> samples, Func<double, bool> blocked)
    {
        var fired = new List<double>();
        foreach (var (time, posed) in samples)
            if (tracker.Update(posed, posed, time, out _, blocked(time)))
                fired.Add(time);
        return fired;
    }

    [Fact]
    public void SealKeptUp_WithDetectorDropouts_NeverFiresTwice()
    {
        // The hand stays up for 20 s but the detector loses it for 0.5 s every 2 s: that is not a new seal.
        var tracker = new SealHoldTracker { HoldSeconds = 0.6 };

        Assert.Single(Run(tracker, Pose(0, 20, t => t % 2.0 > 0.5)));
    }

    [Fact]
    public void ReleaseNeedsAFullSecondWithoutTheSeal()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 0.5, CooldownSeconds = 0.5 };
        // Fires at 0.5; the seal is gone for only 0.8 s; posed again for 3 s -> still no second trigger.
        var shortRelease = Pose(0, 1.0).Concat(Pose(1.0, 1.8, _ => false)).Concat(Pose(1.8, 4.8));
        Assert.Single(Run(tracker, shortRelease));

        tracker.Reset();
        var fullRelease = Pose(0, 1.0).Concat(Pose(1.0, 2.2, _ => false)).Concat(Pose(2.2, 4.0));
        Assert.Equal(2, Run(tracker, fullRelease).Count);
    }

    [Fact]
    public void SealHeldThroughTheWholeTransition_DoesNotFireAgainWhenItEnds()
    {
        // The user raises the seal and keeps it up for 12 s while the crows fly for 5 s: one transition, not two.
        var tracker = new SealHoldTracker { HoldSeconds = 0.6 };
        var fired = RunBlocked(tracker, Pose(0, 12), t => t >= 0.7 && t < 5.7);

        Assert.Single(fired);
    }

    [Fact]
    public void PoseShownOnlyDuringTheTransition_IsIgnored()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 0.6 };
        // Posed for 1 s before the transition ends: nothing may be counted, and it needs a release afterwards.
        var samples = Pose(0, 4.0, _ => false).Concat(Pose(4.0, 8.0));
        var fired = RunBlocked(tracker, samples, t => t < 5.0);

        Assert.Empty(fired);
    }

    [Fact]
    public void DeliberateSecondSealAfterTheTransition_FiresOnce()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 0.6 };
        // First seal at 0..1 s (fires at 0.6), crows fly 0.7..5.7, hand down from 1 s on, second seal from 7 s
        // (more than the settle time after the animation ended).
        var samples = Pose(0, 1.0).Concat(Pose(1.0, 7.0, _ => false)).Concat(Pose(7.0, 9.5));
        var fired = RunBlocked(tracker, samples, t => t >= 0.7 && t < 5.7);

        Assert.Equal(2, fired.Count);
        Assert.InRange(fired[1], 7.55, 7.75);
    }

    [Fact]
    public void HandDroppedAndRaisedInsideTheSettleTime_DoesNotFire()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 0.6, SettleSeconds = 0.8 };
        // Transition ends at 5.0; a hand that comes up at 5.1 is still the end of the previous gesture.
        var samples = Pose(0, 1.0).Concat(Pose(1.0, 5.1, _ => false)).Concat(Pose(5.1, 5.7));
        var fired = RunBlocked(tracker, samples, t => t >= 0.7 && t < 5.0);

        Assert.Single(fired);
    }

    [Fact]
    public void Progress_RisesWhileHolding_AndClearsOnRelease()
    {
        var tracker = new SealHoldTracker { HoldSeconds = 1.0 };
        SealProgress half = default;
        for (double t = 0; t <= 0.5 + 1e-9; t += Step)
            tracker.Update(true, true, t, out half);
        Assert.InRange(half.Held01, 0.45, 0.55);
        Assert.True(half.SealPosed);

        tracker.Update(false, true, 5.0, out var released);
        Assert.Equal(0, released.Held01);
        Assert.False(released.SealPosed);
        Assert.True(released.HandVisible);
    }
}
