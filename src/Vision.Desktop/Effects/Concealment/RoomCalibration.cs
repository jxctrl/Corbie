using OpenCvSharp;

namespace Vision.Desktop.Effects.Concealment;

public enum CalibrationPhase { Idle, WaitingForEmptyFrame, Capturing, Building, Done, Failed }

/// <summary>What the calibration wants to tell the user; the UI turns it into a (localised) sentence.</summary>
public enum CalibrationMessage
{
    None,
    StepOut,
    HoldStill,
    Capturing,
    SomeoneEntered,
    Building,
    Done,
    TimedOut,
    TooDark,
    Unstable,
    Failed,
}

/// <summary>
/// The guided recording of the clean plate:
/// <list type="number">
/// <item><b>Waiting</b>: asks the user to leave the frame and waits until it really is empty - the person matte
/// shows (almost) nothing and the picture is still - for <see cref="QuietSeconds"/>, so the camera's auto exposure
/// has settled too.</item>
/// <item><b>Capturing</b>: records a frame every <see cref="SampleInterval"/> seconds for
/// <see cref="CaptureSeconds"/> seconds. If anybody enters (or the picture starts to move) the capture is thrown
/// away and the wait starts again: no frame that contains a person ever reaches the plate.</item>
/// <item><b>Building</b>: the frames become a per-pixel median plate (<see cref="RoomPlate"/>), which is checked
/// for darkness and instability before it is accepted.</item>
/// </list>
/// Time is passed in, so the whole thing is unit-testable. <see cref="Feed"/> is called on the video thread for every
/// analysed frame; everything else may be called from any thread.
/// </summary>
public sealed class RoomCalibration : IDisposable
{
    public const double QuietSeconds = 1.5;
    public const double CaptureSeconds = 6.0;
    public const double SampleInterval = 0.25;
    public const double TimeoutSeconds = 120;
    public const int MinSamples = 12;

    /// <summary>The share of the frame the person matte may cover for the frame to count as empty.</summary>
    public const double EmptyFraction = 0.003;

    /// <summary>While capturing, a person bigger than this (hysteresis) throws the capture away.</summary>
    public const double AbortFraction = 0.006;

    /// <summary>Share of pixels (at 160x90) that may change between two frames before the picture counts as moving.</summary>
    public const double MotionFraction = 0.012;

    private const double MinLuma = 8;
    private const double MaxInstability = 0.08;

    private readonly Lock _lock = new();
    private readonly List<Mat> _samples = [];
    private readonly Mat _small = new();
    private readonly Mat _gray = new();
    private readonly Mat _previousGray = new();
    private bool _hasPrevious;   // NB: Mat.Release() would dispose the Mat in OpenCvSharp, so "no previous picture" is a flag
    private readonly Mat _motion = new();
    private string _sourceId = "";
    private PlateOrientation _orientation;
    private double _started, _quietSince = double.NaN, _captureStart, _nextSample, _lastNotified;
    private CalibrationPhase _phase;
    private CalibrationMessage _message;
    private double _progress, _personFraction, _motionFraction;
    private int _generation;

    public CalibrationPhase Phase { get { lock (_lock) return _phase; } }

    public CalibrationMessage Message { get { lock (_lock) return _message; } }

    /// <summary>0..1 through the recording.</summary>
    public double Progress { get { lock (_lock) return _progress; } }

    public double SecondsLeft { get { lock (_lock) return _phase == CalibrationPhase.Capturing ? Math.Max(0, CaptureSeconds * (1 - _progress)) : CaptureSeconds; } }

    /// <summary>What the matte saw in the last frame (share of the frame), for diagnostics.</summary>
    public double PersonFraction { get { lock (_lock) return _personFraction; } }

    public bool IsRunning { get { lock (_lock) return _phase is CalibrationPhase.WaitingForEmptyFrame or CalibrationPhase.Capturing or CalibrationPhase.Building; } }

    /// <summary>Raised (on the thread that caused it) when the phase or message changes, and about 4 times a second while capturing.</summary>
    public event Action? Changed;

    /// <summary>Raised when a plate was built and passed the checks. The plate belongs to the receiver.</summary>
    public event Action<RoomPlate>? Succeeded;

    public void Start(string sourceId, PlateOrientation orientation, double now)
    {
        lock (_lock)
        {
            if (_phase is CalibrationPhase.WaitingForEmptyFrame or CalibrationPhase.Capturing or CalibrationPhase.Building) return;
            _generation++;
            ClearSamples();
            _sourceId = sourceId;
            _orientation = orientation;
            _started = now;
            _quietSince = double.NaN;
            _progress = 0;
            _personFraction = 0;
            _hasPrevious = false;
            SetPhase(CalibrationPhase.WaitingForEmptyFrame, CalibrationMessage.StepOut);
        }
        Changed?.Invoke();
    }

    public void Cancel()
    {
        lock (_lock)
        {
            if (_phase is CalibrationPhase.Idle or CalibrationPhase.Done or CalibrationPhase.Failed) return;
            _generation++;
            ClearSamples();
            SetPhase(CalibrationPhase.Idle, CalibrationMessage.None);
        }
        Changed?.Invoke();
    }

    /// <summary>Acknowledges a finished (Done / Failed) calibration so the UI returns to normal.</summary>
    public void Dismiss()
    {
        lock (_lock)
        {
            if (_phase is not (CalibrationPhase.Done or CalibrationPhase.Failed)) return;
            SetPhase(CalibrationPhase.Idle, CalibrationMessage.None);
        }
        Changed?.Invoke();
    }

    /// <summary>Feeds one analysed frame with the share of it that the person matte covers.</summary>
    public void Feed(Mat frame, double personFraction, double now)
    {
        bool notify = false;
        bool build = false;
        int generation;
        lock (_lock)
        {
            if (_phase is not (CalibrationPhase.WaitingForEmptyFrame or CalibrationPhase.Capturing)) return;
            generation = _generation;

            _personFraction = personFraction;
            _motionFraction = MeasureMotion(frame);
            bool still = _motionFraction <= MotionFraction;

            if (_phase == CalibrationPhase.WaitingForEmptyFrame)
            {
                if (now - _started > TimeoutSeconds)
                {
                    ClearSamples();
                    SetPhase(CalibrationPhase.Failed, CalibrationMessage.TimedOut);
                    notify = true;
                }
                else if (personFraction > EmptyFraction || !still)
                {
                    _quietSince = double.NaN;
                    // "Something moved, the recording was discarded" stays on screen until the frame is quiet again.
                    if (_message != CalibrationMessage.SomeoneEntered)
                        notify = SetMessage(CalibrationMessage.StepOut);
                }
                else
                {
                    if (double.IsNaN(_quietSince)) _quietSince = now;
                    notify = SetMessage(CalibrationMessage.HoldStill);
                    if (now - _quietSince >= QuietSeconds)
                    {
                        ClearSamples();
                        _captureStart = now;
                        _nextSample = now;
                        _progress = 0;
                        _lastNotified = now;
                        SetPhase(CalibrationPhase.Capturing, CalibrationMessage.Capturing);
                        notify = true;
                    }
                }
            }
            else
            {
                if (personFraction > AbortFraction || !still)
                {
                    ClearSamples();
                    _quietSince = double.NaN;
                    _progress = 0;
                    SetPhase(CalibrationPhase.WaitingForEmptyFrame, CalibrationMessage.SomeoneEntered);
                    notify = true;
                }
                else
                {
                    if (now >= _nextSample)
                    {
                        _samples.Add(frame.Clone());
                        _nextSample = Math.Max(_nextSample + SampleInterval, now + SampleInterval * 0.5);
                    }

                    _progress = Math.Clamp((now - _captureStart) / CaptureSeconds, 0, 1);
                    if (now - _lastNotified >= 0.25)
                    {
                        _lastNotified = now;
                        notify = true;
                    }

                    if (_progress >= 1)
                    {
                        if (_samples.Count >= MinSamples)
                        {
                            SetPhase(CalibrationPhase.Building, CalibrationMessage.Building);
                            build = true;
                        }
                        else
                        {
                            ClearSamples();
                            SetPhase(CalibrationPhase.Failed, CalibrationMessage.Failed);
                        }
                        notify = true;
                    }
                }
            }
        }

        if (notify) Changed?.Invoke();
        if (build) Task.Run(() => BuildPlate(generation, now - CaptureSeconds, now));
    }

    private void BuildPlate(int generation, double from, double to)
    {
        List<Mat> frames;
        string source;
        PlateOrientation orientation;
        lock (_lock)
        {
            if (generation != _generation) return;
            frames = [.. _samples];
            _samples.Clear();
            source = _sourceId;
            orientation = _orientation;
        }

        RoomPlate? plate = null;
        CalibrationMessage failure = CalibrationMessage.None;
        try
        {
            plate = RoomPlate.Build(frames, source, orientation, to - from);
            if (plate.Info.MeanLuma < MinLuma)
                failure = CalibrationMessage.TooDark;
            else if (plate.Info.Instability > MaxInstability)
                failure = CalibrationMessage.Unstable;
        }
        catch (Exception ex) when (ex is OpenCVException or ArgumentException)
        {
            failure = CalibrationMessage.Failed;
        }
        finally
        {
            foreach (var frame in frames) frame.Dispose();
        }

        lock (_lock)
        {
            if (generation != _generation)
            {
                plate?.Dispose();
                return;
            }

            if (failure != CalibrationMessage.None || plate is null)
            {
                plate?.Dispose();
                SetPhase(CalibrationPhase.Failed, failure == CalibrationMessage.None ? CalibrationMessage.Failed : failure);
            }
            else
            {
                SetPhase(CalibrationPhase.Done, CalibrationMessage.Done);
            }
        }

        if (failure == CalibrationMessage.None && plate is not null)
            Succeeded?.Invoke(plate);
        Changed?.Invoke();
    }

    private double MeasureMotion(Mat frame)
    {
        Cv2.Resize(frame, _small, new Size(160, 90), 0, 0, InterpolationFlags.Area);
        Cv2.CvtColor(_small, _gray, ColorConversionCodes.BGR2GRAY);
        if (!_hasPrevious)
        {
            _gray.CopyTo(_previousGray);
            _hasPrevious = true;
            return 0;
        }

        Cv2.Absdiff(_gray, _previousGray, _motion);
        _gray.CopyTo(_previousGray);
        Cv2.Threshold(_motion, _motion, 14, 255, ThresholdTypes.Binary);
        return Cv2.CountNonZero(_motion) / (double)(_motion.Rows * _motion.Cols);
    }

    private void SetPhase(CalibrationPhase phase, CalibrationMessage message)
    {
        _phase = phase;
        _message = message;
    }

    private bool SetMessage(CalibrationMessage message)
    {
        if (_message == message) return false;
        _message = message;
        return true;
    }

    private void ClearSamples()
    {
        foreach (var sample in _samples) sample.Dispose();
        _samples.Clear();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _generation++;
            ClearSamples();
        }
        _small.Dispose();
        _gray.Dispose();
        _previousGray.Dispose();
        _motion.Dispose();
    }
}
