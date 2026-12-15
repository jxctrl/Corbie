using System.Diagnostics;

using Vision.Desktop.Effects.Teleport;
using Vision.Desktop.Gestures;

namespace Vision.Desktop.Tests;

/// <summary>
/// The two-state behaviour: VISIBLE -> (seal) -> DISAPPEARING -> HIDDEN, and HIDDEN stays hidden until the next
/// deliberate seal / hotkey -> REAPPEARING -> VISIBLE. Everything here runs on a fake clock, so "60 seconds
/// hidden" is simulated frame by frame (30 fps video, 15 Hz seal detector) in a few milliseconds.
/// </summary>
public class TeleportPersistenceTests
{
    private const double Fps = 30;

    private sealed class FakeClock
    {
        private long _ticks;
        public long Now() => _ticks;
        public double Seconds => _ticks / (double)Stopwatch.Frequency;
        public void Advance(double seconds) => _ticks += (long)(seconds * Stopwatch.Frequency);
    }

    /// <summary>The whole trigger chain except the camera: video clock, effect, seal tracker (blocked during transitions) and controller.</summary>
    private sealed class Rig
    {
        public readonly FakeClock Clock = new();
        public readonly TeleportEffect Effect;
        public readonly TeleportController Controller;
        public readonly SealHoldTracker Tracker = new();
        public readonly List<(double Time, TeleportEffect.State From, TeleportEffect.State To, string Reason)> Changes = [];
        public readonly List<(double Time, TeleportOutcome Outcome)> Requests = [];
        public bool CompositorReady = true, PlateAvailable = true, Calibrating;

        public Rig(double animationSeconds = 2.0)
        {
            Effect = new TeleportEffect([new FakeTeleportStyle(animationSeconds)], Clock.Now);
            Effect.StateChanged += (from, to, reason) => Changes.Add((Clock.Seconds, from, to, reason));
            Controller = new TeleportController(Effect, () => new TeleportReadiness(CompositorReady, PlateAvailable, Calibrating));
        }

        public TeleportEffect.State State => Effect.Current;

        public TeleportOutcome Press(string source)
        {
            var outcome = Controller.Request(source);
            Requests.Add((Clock.Seconds, outcome));
            return outcome;
        }

        /// <summary>Runs video frames for <paramref name="seconds"/>; the seal detector samples at 15 Hz and says whether the seal is posed at time t.</summary>
        public void Run(double seconds, Func<double, bool>? sealPosed = null)
        {
            int frames = (int)Math.Round(seconds * Fps);
            for (int i = 0; i < frames; i++)
            {
                Clock.Advance(1 / Fps);
                Effect.Advance();

                if (i % 2 != 0) continue;
                double t = Clock.Seconds;
                bool posed = sealPosed?.Invoke(t) ?? false;
                bool blocked = Effect.Current is TeleportEffect.State.Vanishing or TeleportEffect.State.Appearing;
                if (Tracker.Update(posed, posed, t, out _, blocked))
                    Press("Seal");
            }
        }

        public void RunUntil(double time, Func<double, bool>? sealPosed = null) => Run(Math.Max(0, time - Clock.Seconds), sealPosed);

        public IEnumerable<string> Transitions => Changes.Select(c => $"{c.From}->{c.To}");
    }

    private static Func<double, bool> SealBetween(double from, double to) => t => t >= from && t < to;

    [Fact]
    public void DeliberateSeal_Vanishes_AndTheBodyStaysHiddenForMoreThanSixtySeconds()
    {
        var rig = new Rig();

        rig.RunUntil(1.0, SealBetween(1.0, 2.0));
        rig.RunUntil(10, SealBetween(1.0, 2.0));
        Assert.Equal(TeleportEffect.State.Gone, rig.State);
        double hiddenSince = rig.Changes.Single(c => c.To == TeleportEffect.State.Gone).Time;

        // 75 more seconds: hand down, the person walks around, frames keep arriving.
        for (double minute = 20; minute <= 85; minute += 5)
        {
            rig.RunUntil(minute, SealBetween(1.0, 2.0));
            Assert.Equal(TeleportEffect.State.Gone, rig.State);
        }

        Assert.True(rig.Clock.Seconds - hiddenSince > 60, "the simulation really covered more than 60 s of the hidden state");
        Assert.Equal(["Visible->Vanishing", "Vanishing->Gone"], rig.Transitions);
        Assert.Single(rig.Requests);
    }

    [Fact]
    public void HiddenState_HasNoTimer_ASystemSleepOfAnHourChangesNothing()
    {
        var rig = new Rig();
        Assert.Equal(TeleportOutcome.Started, rig.Press("Hotkey"));
        rig.Run(3);
        Assert.Equal(TeleportEffect.State.Gone, rig.State);

        rig.Clock.Advance(3600);   // the laptop slept for an hour; the next frame arrives
        rig.Effect.Advance();
        rig.Run(5);

        Assert.Equal(TeleportEffect.State.Gone, rig.State);
        Assert.Equal(["Visible->Vanishing", "Vanishing->Gone"], rig.Transitions);
    }

    [Fact]
    public void SealKeptRaisedFor30Seconds_VanishesOnce_AndNeverBringsThePersonBack()
    {
        var rig = new Rig();

        rig.RunUntil(60, SealBetween(1.0, 31.0));

        Assert.Equal(TeleportEffect.State.Gone, rig.State);
        Assert.Equal(["Visible->Vanishing", "Vanishing->Gone"], rig.Transitions);
        Assert.Single(rig.Requests);
    }

    [Fact]
    public void SealThatTheDetectorLosesAndFindsAgainWhileHidden_DoesNotReappear()
    {
        var rig = new Rig();

        // A normal seal hides the person (1 s .. 2 s). Later the hand is back in view but the detector flickers:
        // posed for 0.4 s, lost for 0.3 s, over and over for 20 s - and, in another stretch, 0.5 s posed / 1.3 s lost.
        rig.RunUntil(80, t => (t >= 1.0 && t < 2.0)
            || (t >= 10.0 && t < 30.0 && (t % 0.7) < 0.4)
            || (t >= 40.0 && t < 70.0 && (t % 1.8) < 0.5));

        Assert.Equal(TeleportEffect.State.Gone, rig.State);
        Assert.Equal(["Visible->Vanishing", "Vanishing->Gone"], rig.Transitions);
        Assert.Single(rig.Requests);
    }

    [Fact]
    public void SecondDeliberateSeal_ReconstructsThePerson_ExactlyOneTransitionEachWay()
    {
        var rig = new Rig();

        rig.RunUntil(70, SealBetween(1.0, 2.0));
        Assert.Equal(TeleportEffect.State.Gone, rig.State);

        rig.RunUntil(100, t => (t >= 1.0 && t < 2.0) || (t >= 70.0 && t < 71.2));

        Assert.Equal(TeleportEffect.State.Visible, rig.State);
        Assert.Equal(
            ["Visible->Vanishing", "Vanishing->Gone", "Gone->Appearing", "Appearing->Visible"],
            rig.Transitions);
        Assert.Equal(2, rig.Requests.Count);
        Assert.All(rig.Requests, r => Assert.Equal(TeleportOutcome.Started, r.Outcome));
    }

    [Fact]
    public void SealHeldContinuouslyThroughTheReturn_DoesNotVanishAgain()
    {
        var rig = new Rig();

        // Hidden at ~3.6 s; the second seal is raised at 70 s and then simply kept up for 20 s.
        rig.RunUntil(120, t => (t >= 1.0 && t < 2.0) || (t >= 70.0 && t < 90.0));

        Assert.Equal(TeleportEffect.State.Visible, rig.State);
        Assert.Equal(4, rig.Changes.Count);
        Assert.Equal(2, rig.Requests.Count);
    }

    [Fact]
    public void SealStillUpWhenTheCrowsHaveFinished_DoesNotFireASecondTransition()
    {
        var rig = new Rig(animationSeconds: 1.0);

        // Seal from 1 s to 8 s: the vanish (1.6 s .. 2.6 s) is over long before the hand comes down.
        rig.RunUntil(30, SealBetween(1.0, 8.0));

        Assert.Equal(TeleportEffect.State.Gone, rig.State);
        Assert.Single(rig.Requests);
    }

    [Fact]
    public void ThirdSealAfterTheReturn_VanishesAgain_SoTheCycleRepeatsIndefinitely()
    {
        var rig = new Rig();

        rig.RunUntil(150, t => (t >= 1.0 && t < 2.0) || (t >= 70.0 && t < 71.2) || (t >= 100.0 && t < 101.2));

        Assert.Equal(TeleportEffect.State.Gone, rig.State);
        Assert.Equal(6, rig.Changes.Count);
        Assert.Equal(3, rig.Requests.Count);
    }

    [Fact]
    public void BackupKey_TogglesBothWays_AndIgnoresPressesDuringAndRightAfterTheAnimation()
    {
        var rig = new Rig(animationSeconds: 1.0);

        Assert.Equal(TeleportOutcome.Started, rig.Press("BackupKey"));     // vanish
        Assert.Equal(TeleportOutcome.Busy, rig.Press("BackupKey"));        // double press
        rig.Run(0.5);
        Assert.Equal(TeleportOutcome.Busy, rig.Press("BackupKey"));        // still flying
        rig.Run(0.55);                                                      // animation ends at ~1.0 s
        Assert.Equal(TeleportEffect.State.Gone, rig.State);
        Assert.Equal(TeleportOutcome.Busy, rig.Press("BackupKey"));        // within the lockout after the end

        rig.Run(0.6);
        Assert.Equal(TeleportOutcome.Started, rig.Press("BackupKey"));     // appear
        rig.Run(1.5);
        Assert.Equal(TeleportEffect.State.Visible, rig.State);
        Assert.Equal(["Visible->Vanishing", "Vanishing->Gone", "Gone->Appearing", "Appearing->Visible"], rig.Transitions);
    }

    [Fact]
    public void SealAndHotkeyInTheSameMoment_MakeOneTransition()
    {
        var rig = new Rig();

        Assert.Equal(TeleportOutcome.Started, rig.Press("Seal"));
        Assert.Equal(TeleportOutcome.Busy, rig.Press("Hotkey"));
        Assert.Equal(TeleportOutcome.Busy, rig.Press("BackupKey"));
        Assert.Single(rig.Changes);
    }

    [Fact]
    public void WithoutACleanPlate_TheVanishIsRefused_ButTheReturnIsNeverRefused()
    {
        var rig = new Rig();
        rig.PlateAvailable = false;

        Assert.Equal(TeleportOutcome.NoPlate, rig.Press("Seal"));
        Assert.Equal(TeleportEffect.State.Visible, rig.State);
        Assert.Empty(rig.Changes);

        rig.PlateAvailable = true;
        Assert.Equal(TeleportOutcome.Started, rig.Press("Seal"));
        rig.Run(3);
        Assert.Equal(TeleportEffect.State.Gone, rig.State);

        rig.PlateAvailable = false;   // e.g. the plate file was removed meanwhile
        Assert.Equal(TeleportOutcome.Started, rig.Press("Hotkey"));
        rig.Run(3);
        Assert.Equal(TeleportEffect.State.Visible, rig.State);
    }

    [Fact]
    public void WhileTheRoomIsBeingCalibrated_NoTriggerStartsAnything()
    {
        var rig = new Rig();
        rig.Calibrating = true;

        Assert.Equal(TeleportOutcome.Calibrating, rig.Press("Seal"));
        Assert.Equal(TeleportOutcome.Calibrating, rig.Press("BackupKey"));
        Assert.Empty(rig.Changes);
    }

    [Fact]
    public void CompositorLostWhileHidden_StaysHidden_UntilTheUserAsksToComeBack()
    {
        var rig = new Rig();
        Assert.Equal(TeleportOutcome.Started, rig.Press("Hotkey"));
        rig.Run(3);
        Assert.Equal(TeleportEffect.State.Gone, rig.State);

        rig.CompositorReady = false;   // the matting stage failed and is being rebuilt
        rig.Run(90);
        Assert.Equal(TeleportEffect.State.Gone, rig.State);
        Assert.Equal(2, rig.Changes.Count);

        // The user asks: the person is shown again at once (there is nothing left that could play the crows).
        Assert.Equal(TeleportOutcome.Started, rig.Press("BackupKey"));
        Assert.Equal(TeleportEffect.State.Visible, rig.State);
        Assert.Contains("appear without compositor", rig.Changes[^1].Reason);
    }

    [Fact]
    public void WithoutACompositor_AVisiblePersonCannotVanish_AndStaysVisible()
    {
        var rig = new Rig();
        rig.CompositorReady = false;

        Assert.Equal(TeleportOutcome.NotReady, rig.Press("Seal"));
        Assert.Equal(TeleportEffect.State.Visible, rig.State);
    }

    [Fact]
    public void StateChanges_NameWhatCausedThem()
    {
        var rig = new Rig();
        rig.Press("Hotkey");
        rig.Run(3);
        rig.Press("Seal");
        rig.Run(3);

        Assert.Equal(["Hotkey", "animation finished", "Seal", "animation finished"], rig.Changes.Select(c => c.Reason));
    }

    [Fact]
    public void ForceVisible_IsTheOnlyWayBackWithoutATrigger_AndIsLoggedAsSuch()
    {
        var rig = new Rig();
        rig.Press("Hotkey");
        rig.Run(3);

        rig.Effect.ForceVisible("effect switched off by the user");

        Assert.Equal(TeleportEffect.State.Visible, rig.State);
        Assert.Equal("effect switched off by the user", rig.Changes[^1].Reason);

        int before = rig.Changes.Count;
        rig.Effect.ForceVisible("again");   // already visible: nothing to report
        Assert.Equal(before, rig.Changes.Count);
    }

    [Fact]
    public void FrameOfTheHiddenState_IsMarkedHidden_ForEveryFrameUntilTheNextTrigger()
    {
        var rig = new Rig();
        rig.Press("Hotkey");
        rig.Run(3);

        for (int i = 0; i < 30 * 60; i++)
        {
            rig.Clock.Advance(1 / Fps);
            var frame = rig.Effect.Advance();
            Assert.True(frame.IsHidden && frame.IsActive, "every frame of the hidden state asks for the room, never the camera");
        }
    }
}
