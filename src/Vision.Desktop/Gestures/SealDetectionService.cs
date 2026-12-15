using System.Diagnostics;

using OpenCvSharp;

namespace Vision.Desktop.Gestures;

/// <summary>
/// Watches the live video for the configured hand seal on a background thread and raises <see cref="Triggered"/>
/// when the seal is held long enough (see <see cref="SealHoldTracker"/>). It is fed raw frames from the pipeline
/// (it never touches the camera itself) and samples them at ~15 Hz. <see cref="Offer"/> is called on the video
/// thread: it only swaps a pre-allocated buffer and never waits for an inference, so detection can never stall
/// the video.
/// </summary>
public sealed class SealDetectionService : IDisposable
{
    private readonly HandTracker _tracker;
    private readonly HandSealRecognizer _recognizer = new();
    private readonly SealHoldTracker _hold = new();
    private readonly Mat _frame = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly CancellationTokenSource _cancel = new();
    private readonly object _tuning = new();
    private Thread? _thread;

    // Two buffers exchanged lock-free: the video thread fills one while the detector reads the other.
    private byte[] _spare = [];
    private byte[]? _ready;
    private int _width, _height;
    private long _lastOfferTick;
    private volatile bool _recordRequested;
    private volatile bool _enabled;

    public SealDetectionService(string palmModel, string landmarkModel)
    {
        _tracker = new HandTracker(palmModel, landmarkModel) { AlwaysDetect = true };
    }

    /// <summary>Raised on the detector thread when the seal has been held for <see cref="HoldSeconds"/>.</summary>
    public event Action? Triggered;

    /// <summary>Raised on the detector thread after each analysed sample, for the UI indicator.</summary>
    public event Action<SealProgress>? ProgressChanged;

    /// <summary>Raised on the detector thread when a custom seal was recorded (true) or no hand was seen (false).</summary>
    public event Action<bool>? CustomSealRecorded;

    public double HoldSeconds
    {
        get => _hold.HoldSeconds;
        set => _hold.HoldSeconds = value;
    }

    public double SampleHz { get; set; } = 15;

    /// <summary>
    /// True while triggers must be ignored (a vanish/appear animation is running, or the room is being captured).
    /// Evaluated on the detector thread for every sample.
    /// </summary>
    public Func<bool>? IsBlocked { get; set; }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (!value)
            {
                lock (_tuning)
                {
                    _hold.Reset();
                    _tracker.Reset();
                }
                ProgressChanged?.Invoke(SealProgress.None);
            }
        }
    }

    public SealKind Seal
    {
        get => _recognizer.Seal;
        set => _recognizer.Seal = value;
    }

    public double Sensitivity
    {
        get => _recognizer.Sensitivity;
        set => _recognizer.Sensitivity = value;
    }

    public HandSealRecognizer.CustomTemplate? Template
    {
        get => _recognizer.Template;
        set => _recognizer.Template = value;
    }

    public void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "SealDetection", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>
    /// Offers a BGR frame to the detector. Returns at once. The frame is copied only when a sample is due,
    /// and only into a buffer the detector is not reading.
    /// </summary>
    public void Offer(byte[] bgr, int width, int height)
    {
        if (!_enabled && !_recordRequested) return;
        long now = Stopwatch.GetTimestamp();
        if (now - _lastOfferTick < Stopwatch.Frequency / SampleHz) return;
        _lastOfferTick = now;

        var buffer = Interlocked.Exchange(ref _spare, []);
        if (buffer.Length != bgr.Length) buffer = new byte[bgr.Length];
        Buffer.BlockCopy(bgr, 0, buffer, 0, bgr.Length);
        _width = width;
        _height = height;

        // Publish; whatever the detector had not picked up yet is recycled as the next spare.
        var stale = Interlocked.Exchange(ref _ready, buffer);
        if (stale is not null) _spare = stale;
        _signal.Set();
    }

    /// <summary>Asks the detector to record the hand it sees next as the custom seal. Returns at once.</summary>
    public void RequestCustomSeal() => _recordRequested = true;

    private void Loop()
    {
        var token = _cancel.Token;
        while (!token.IsCancellationRequested)
        {
            _signal.WaitOne(200);
            if (token.IsCancellationRequested) break;

            var frame = Interlocked.Exchange(ref _ready, null);
            if (frame is null) continue;
            try
            {
                if (_enabled || _recordRequested)
                    Analyse(frame, _width, _height);
            }
            catch (Exception ex) when (ex is OpenCVException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
            {
                // A single bad frame must not kill the detector.
                Debug.WriteLine("Seal detection error: " + ex.Message);
            }
            finally
            {
                _spare = frame;
            }
        }
    }

    private void Analyse(byte[] bgr, int width, int height)
    {
        using var view = Mat.FromPixelData(height, width, MatType.CV_8UC3, bgr);
        view.CopyTo(_frame);

        IReadOnlyList<HandPose> hands;
        lock (_tuning)
        {
            var tracked = _tracker.Process(_frame);
            // Tracked readings and independent fresh readings of the same hands: the seal may be in either.
            hands = _tracker.Alternatives.Count == 0 ? tracked : [.. tracked, .. _tracker.Alternatives];
        }

        if (_recordRequested)
        {
            _recordRequested = false;
            bool recorded = _recognizer.RecordCustom(hands);
            CustomSealRecorded?.Invoke(recorded);
        }

        if (!_enabled) return;

        bool posed = _recognizer.Matches(hands);
        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        bool fire;
        SealProgress progress;
        bool blocked = IsBlocked?.Invoke() ?? false;
        lock (_tuning)
            fire = _hold.Update(posed, hands.Count > 0, now, out progress, blocked);

        ProgressChanged?.Invoke(progress);
        if (fire) Triggered?.Invoke();
    }

    public void Dispose()
    {
        _cancel.Cancel();
        _signal.Set();
        _thread?.Join(1000);
        _cancel.Dispose();
        _signal.Dispose();
        _tracker.Dispose();
        _frame.Dispose();
    }
}
