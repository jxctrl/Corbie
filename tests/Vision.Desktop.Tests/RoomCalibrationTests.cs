using OpenCvSharp;

using Vision.Desktop.Effects.Concealment;

namespace Vision.Desktop.Tests;

/// <summary>
/// The guided recording of the clean plate, on a fake clock: waits until the frame is empty, records ~6 s, throws the
/// recording away when somebody (or anything big) moves in, builds a plate that passes the checks - or says why not.
/// </summary>
public sealed class RoomCalibrationTests : IDisposable
{
    private const double FeedRate = 15;   // the compositor analyses every other camera frame
    private static readonly PlateOrientation Upright = new(false, 0);

    private readonly Mat _clean = SyntheticRoom.Room();
    private readonly List<Mat> _emptyVariants = [];
    private readonly RoomCalibration _calibration = new();
    private readonly List<RoomPlate> _plates = [];
    private readonly ManualResetEventSlim _built = new();
    private double _now;

    public RoomCalibrationTests()
    {
        // Independent noise draws, so the median of a recording behaves like the median of independent camera frames.
        for (int i = 0; i < 16; i++)
            _emptyVariants.Add(SyntheticRoom.Noisy(_clean, 3, (ulong)(300 + i)));
        _calibration.Succeeded += plate =>
        {
            lock (_plates) _plates.Add(plate);
            _built.Set();
        };
    }

    private Mat Empty(int i) => _emptyVariants[i % _emptyVariants.Count];

    /// <summary>Feeds frames for <paramref name="seconds"/>: <paramref name="frame"/> and the share of the picture the person covers, as functions of time since this call.</summary>
    private void Feed(double seconds, Func<double, (Mat Frame, double Person)>? frame = null)
    {
        int count = (int)Math.Round(seconds * FeedRate);
        for (int i = 0; i < count; i++)
        {
            _now += 1 / FeedRate;
            var (picture, person) = frame?.Invoke(i / FeedRate) ?? (Empty(i), 0.0);
            _calibration.Feed(picture, person, _now);
        }
    }

    private bool WaitForBuild() => _built.Wait(TimeSpan.FromSeconds(20));

    [Fact]
    public void Start_AsksTheUserToLeaveTheFrame()
    {
        _calibration.Start("cam", Upright, _now);

        Assert.Equal(CalibrationPhase.WaitingForEmptyFrame, _calibration.Phase);
        Assert.Equal(CalibrationMessage.StepOut, _calibration.Message);
        Assert.True(_calibration.IsRunning);
    }

    [Fact]
    public void WhileSomeoneStaysInFrame_ItWaits_AndRecordsNothing()
    {
        _calibration.Start("cam", Upright, _now);
        using var withPerson = Empty(0).Clone();
        SyntheticRoom.DrawPerson(withPerson, 520).Dispose();

        Feed(30, _ => (withPerson, 0.2));

        Assert.Equal(CalibrationPhase.WaitingForEmptyFrame, _calibration.Phase);
        Assert.Equal(CalibrationMessage.StepOut, _calibration.Message);
        Assert.Empty(_plates);
    }

    [Fact]
    public void RecordingStarts_OnlyAfterTheFrameHasBeenEmptyAndStillForTheQuietTime()
    {
        _calibration.Start("cam", Upright, _now);

        Feed(0.5);   // someone just left: not yet
        Assert.Equal(CalibrationPhase.WaitingForEmptyFrame, _calibration.Phase);
        Assert.Equal(CalibrationMessage.HoldStill, _calibration.Message);

        Feed(RoomCalibration.QuietSeconds);
        Assert.Equal(CalibrationPhase.Capturing, _calibration.Phase);
    }

    [Fact]
    public void ARecordingOfSixSeconds_BuildsAPlateOfTheEmptyRoom_AndReportsDone()
    {
        _calibration.Start("cam", Upright, _now);
        Feed(RoomCalibration.QuietSeconds + 0.2);
        Assert.Equal(CalibrationPhase.Capturing, _calibration.Phase);

        Feed(RoomCalibration.CaptureSeconds + 0.5);
        Assert.True(WaitForBuild(), $"no plate was built; phase {_calibration.Phase}, message {_calibration.Message}");

        Assert.Equal(CalibrationPhase.Done, _calibration.Phase);
        Assert.Equal(CalibrationMessage.Done, _calibration.Message);
        var plate = Assert.Single(_plates);
        Assert.InRange(plate.Info.Frames, RoomCalibration.MinSamples, 30);
        Assert.Equal("cam", plate.Info.SourceId);
        var error = SyntheticRoom.Error(plate.Image, _clean, new Rect(0, 0, 1280, 720));
        Assert.True(error.Mean < 2.0, $"plate differs from the empty room by {error.Mean:F2}");
    }

    [Fact]
    public void SomeoneEnteringDuringTheRecording_DiscardsIt_AndTheRestartedRecordingNeverContainsThem()
    {
        _calibration.Start("cam", Upright, _now);
        Feed(RoomCalibration.QuietSeconds + 3.0);
        Assert.Equal(CalibrationPhase.Capturing, _calibration.Phase);

        // Three seconds in, the person walks back into the frame for 2 s.
        using var withPerson = Empty(1).Clone();
        SyntheticRoom.DrawPerson(withPerson, 520).Dispose();
        Feed(2.0, _ => (withPerson, 0.2));
        Assert.Equal(CalibrationPhase.WaitingForEmptyFrame, _calibration.Phase);
        Assert.Equal(CalibrationMessage.SomeoneEntered, _calibration.Message);
        Assert.Empty(_plates);

        // They leave again: it waits, records afresh, and the finished plate is the empty room.
        Feed(RoomCalibration.QuietSeconds + RoomCalibration.CaptureSeconds + 1.0);
        Assert.True(WaitForBuild());

        var plate = Assert.Single(_plates);
        var error = SyntheticRoom.Error(plate.Image, _clean, SyntheticRoom.PersonBounds(520));
        Assert.True(error.Mean < 2.0, $"the person's area differs from the empty room by {error.Mean:F2}");
        Assert.True(error.Above20 < 0.0005);
    }

    [Fact]
    public void AGlobalLightChange_CountsAsMovement_AndRestartsTheWait()
    {
        _calibration.Start("cam", Upright, _now);
        Feed(RoomCalibration.QuietSeconds + 2.0);
        Assert.Equal(CalibrationPhase.Capturing, _calibration.Phase);

        using var brighter = SyntheticRoom.Lit(Empty(0), 1.35, 0);
        Feed(0.2, _ => (brighter, 0.0));   // someone switched a lamp on

        Assert.Equal(CalibrationPhase.WaitingForEmptyFrame, _calibration.Phase);
    }

    [Fact]
    public void WhenTheFrameNeverBecomesEmpty_ItGivesUpAfterTwoMinutes_AndSaysSo()
    {
        _calibration.Start("cam", Upright, _now);
        using var withPerson = Empty(0).Clone();
        SyntheticRoom.DrawPerson(withPerson, 520).Dispose();

        Feed(RoomCalibration.TimeoutSeconds + 2, _ => (withPerson, 0.2));

        Assert.Equal(CalibrationPhase.Failed, _calibration.Phase);
        Assert.Equal(CalibrationMessage.TimedOut, _calibration.Message);
        Assert.False(_calibration.IsRunning);
        Assert.Empty(_plates);
    }

    [Fact]
    public void ADarkRoom_IsRefused_BecauseNoUsablePictureCanBeMade()
    {
        _calibration.Start("cam", Upright, _now);
        using var dark = new Mat(720, 1280, MatType.CV_8UC3, new Scalar(3, 3, 3));

        Feed(RoomCalibration.QuietSeconds + RoomCalibration.CaptureSeconds + 1.0, _ => (dark, 0.0));
        SpinWait.SpinUntil(() => _calibration.Phase == CalibrationPhase.Failed, TimeSpan.FromSeconds(20));

        Assert.Equal(CalibrationPhase.Failed, _calibration.Phase);
        Assert.Equal(CalibrationMessage.TooDark, _calibration.Message);
        Assert.Empty(_plates);
    }

    [Fact]
    public void LightThatDriftsDuringTheRecording_IsRefusedAsUnstable()
    {
        _calibration.Start("cam", Upright, _now);
        Feed(RoomCalibration.QuietSeconds + 0.2);   // empty and still: recording starts

        var frames = new List<Mat>();
        try
        {
            // Over 6 s the light slowly brightens by 60 %: no sudden movement, but no steady room either.
            Feed(RoomCalibration.CaptureSeconds + 0.5, t =>
            {
                var lit = SyntheticRoom.Lit(Empty(0), 1.0 + 0.6 * Math.Min(1, t / RoomCalibration.CaptureSeconds), 0);
                frames.Add(lit);
                return (lit, 0.0);
            });
            SpinWait.SpinUntil(() => _calibration.Phase == CalibrationPhase.Failed, TimeSpan.FromSeconds(20));
        }
        finally
        {
            foreach (var f in frames) f.Dispose();
        }

        Assert.Equal(CalibrationPhase.Failed, _calibration.Phase);
        Assert.Equal(CalibrationMessage.Unstable, _calibration.Message);
        Assert.Empty(_plates);
    }

    [Fact]
    public void Cancel_StopsEverything_AndNothingIsInstalledLater()
    {
        _calibration.Start("cam", Upright, _now);
        Feed(RoomCalibration.QuietSeconds + 3.0);

        _calibration.Cancel();
        Feed(10);

        Assert.Equal(CalibrationPhase.Idle, _calibration.Phase);
        Assert.False(_calibration.IsRunning);
        Assert.False(_built.Wait(300));
        Assert.Empty(_plates);
    }

    [Fact]
    public void StartingAgainWhileRunning_IsIgnored()
    {
        _calibration.Start("cam", Upright, _now);
        Feed(RoomCalibration.QuietSeconds + 3.0);
        Assert.Equal(CalibrationPhase.Capturing, _calibration.Phase);

        _calibration.Start("other", Upright, _now);

        Assert.Equal(CalibrationPhase.Capturing, _calibration.Phase);
    }

    [Fact]
    public void ProgressRunsFromZeroToOne_WhileRecording()
    {
        _calibration.Start("cam", Upright, _now);
        Feed(RoomCalibration.QuietSeconds + 0.2);
        Assert.InRange(_calibration.Progress, 0, 0.1);

        Feed(3.0);
        Assert.InRange(_calibration.Progress, 0.4, 0.6);
        Assert.InRange(_calibration.SecondsLeft, 2.5, 3.5);
    }

    [Fact]
    public void Dismiss_ClosesAFinishedCalibration()
    {
        _calibration.Start("cam", Upright, _now);
        using var withPerson = Empty(0).Clone();
        Feed(RoomCalibration.TimeoutSeconds + 2, _ => (withPerson, 0.2));
        Assert.Equal(CalibrationPhase.Failed, _calibration.Phase);

        _calibration.Dismiss();

        Assert.Equal(CalibrationPhase.Idle, _calibration.Phase);
    }

    public void Dispose()
    {
        _calibration.Dispose();
        foreach (var f in _emptyVariants) f.Dispose();
        _clean.Dispose();
        lock (_plates)
            foreach (var p in _plates) p.Dispose();
        _built.Dispose();
    }
}
