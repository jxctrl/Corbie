using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

using Microsoft.ML.OnnxRuntime;

using OpenCvSharp;

using Vision.Desktop.Effects;
using Vision.Desktop.Effects.Teleport;
using Vision.Desktop.Gestures;
using Vision.Desktop.Localization;
using Vision.Desktop.Services;

namespace Vision.Desktop.Video;

public sealed class FramePipeline : IDisposable
{
    private readonly Lock _stageLock = new();
    private readonly FrameComposer _composer = new(); 
    public TeleportEffect Teleport { get; } = new(TeleportStyleCatalog.CreateAll());
    private BackgroundCompositor? _compositor;
    private readonly byte[] _output = new byte[OutputFormat.BufferSize];
    private readonly byte[] _lastCamera = new byte[OutputFormat.BufferSize];
    private bool _hasCamera;
    private int _rotation;
    private int _userRotation;
    private volatile bool _mirror;
    private volatile SealDetectionService? _sealDetector;
    private IHiddenFrameSource? _hiddenFallback;

    // Camera frames reach a dedicated worker through a "newest frame wins" mailbox (see LatestMailbox): the worker
    // takes the latest frame the moment it is free, older unprocessed ones are replaced rather than queued.
    private readonly LatestMailbox<Slot> _mailbox = new();
    private readonly Lock _slotLock = new();
    private readonly Stack<Slot> _freeSlots = new();
    private readonly Thread _worker;
    private long _replaced;

    private sealed class Slot
    {
        public readonly Mat Raw = new();
        public byte[]? Jpeg;
        public int Rotation;
        public long Arrived;
    }

    public FramePipeline()
    {
        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "Corbie pipeline" };
        _worker.Start();
    }

    /// <summary>Camera frames that were replaced by a newer one before the worker got to them.</summary>
    public long ReplacedFrames => Interlocked.Read(ref _replaced);

    /// <summary>Receives every composed camera frame <i>before</i> any effect is applied, so the hand seal stays visible while the person is hidden.</summary>
    public SealDetectionService? SealDetector
    {
        get => _sealDetector;
        set => _sealDetector = value;
    }

    /// <summary>
    /// Shown instead of the camera while the person is hidden and there is no compositor (failed, rebuilding). The
    /// camera picture is never the fallback for a hidden person.
    /// </summary>
    public IHiddenFrameSource? HiddenFallback
    {
        get { lock (_stageLock) return _hiddenFallback; }
        set { lock (_stageLock) _hiddenFallback = value; }
    }

    public double ProcessingMs { get; private set; }
    public double MattingMs => _compositor?.MattingMs ?? 0;
    public event Action<byte[]>? FrameReady;

    public event Action<string>? StageFailed;

    public void RotateClockwise() => Interlocked.Exchange(ref _userRotation, (_userRotation + 90) % 360);

    public void RotateCounterClockwise() => Interlocked.Exchange(ref _userRotation, (_userRotation + 270) % 360);

    public void ToggleMirror() => _mirror = !_mirror;

    public void SetMirror(bool mirror) => _mirror = mirror;

    public void ResetRotation() => Interlocked.Exchange(ref _userRotation, 0);

    public void Submit(byte[] jpeg, int deviceRotation)
    {
        var slot = RentSlot();
        slot.Jpeg = jpeg;
        slot.Rotation = deviceRotation;
        Post(slot);
    }

    public void SubmitRaw(byte[] bgra, int width, int height)
    {
        var slot = RentSlot();
        try
        {
            using var source = Mat.FromPixelData(height, width, MatType.CV_8UC4, bgra);
            Cv2.CvtColor(source, slot.Raw, ColorConversionCodes.BGRA2BGR);
            slot.Jpeg = null;
            slot.Rotation = 0;
        }
        catch
        {
            ReturnSlot(slot);
            throw;
        }

        Post(slot);
    }

    private Slot RentSlot()
    {
        lock (_slotLock)
            return _freeSlots.Count > 0 ? _freeSlots.Pop() : new Slot();
    }

    private void ReturnSlot(Slot slot)
    {
        slot.Jpeg = null;
        lock (_slotLock)
            _freeSlots.Push(slot);
    }

    private void Post(Slot slot)
    {
        slot.Arrived = Stopwatch.GetTimestamp();
        if (_mailbox.Post(slot) is { } replaced)
        {
            Interlocked.Increment(ref _replaced);
            ReturnSlot(replaced);
        }
    }

    private void WorkerLoop()
    {
        // Gap between the camera frames that were processed (smoothed): it decides whether the crows need
        // repeated frames to keep flying at the output rate (see RepeatPlan).
        double periodMs = RepeatPlan.OutputPeriodMs;
        long lastArrival = 0;
        int repeatsLeft = 0;
        long nextRepeat = 0, repeatStep = 0;

        while (true)
        {
            Slot? slot;
            if (repeatsLeft > 0)
            {
                var wait = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), nextRepeat);
                var result = _mailbox.Take(wait, out slot);
                if (result == TakeResult.Closed) break;
                if (result == TakeResult.Timeout)
                {
                    repeatsLeft--;
                    nextRepeat += repeatStep;
                    Guarded(ProcessRepeat);
                    continue;
                }
            }
            else
            {
                slot = _mailbox.Take();
                if (slot is null) break;
            }

            // A new camera frame: it replaces whatever repeats were still planned for the previous one.
            repeatsLeft = 0;
            long arrived = slot!.Arrived;
            if (lastArrival != 0)
            {
                double gapMs = Stopwatch.GetElapsedTime(lastArrival, arrived).TotalMilliseconds;
                if (gapMs is > 0 and < 500)
                    periodMs += (gapMs - periodMs) * 0.2;
            }
            lastArrival = arrived;

            var current = slot;
            Guarded(() => Process(current));
            ReturnSlot(slot);

            if (_hasCamera && Teleport.Current is TeleportEffect.State.Vanishing or TeleportEffect.State.Appearing)
            {
                var (outputs, intervalMs) = RepeatPlan.For(periodMs);
                if (outputs > 1)
                {
                    repeatsLeft = outputs - 1;
                    repeatStep = (long)(intervalMs * Stopwatch.Frequency / 1000);
                    nextRepeat = arrived + repeatStep;
                }
            }
        }
    }

    private static void Guarded(Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // One bad frame must not take the pipeline down: the next frame starts from a clean slate.
            Debug.WriteLine($"Frame processing failed: {ex}");
        }
    }

    private void Process(Slot slot)
    {
        var started = Stopwatch.GetTimestamp();
        var rotation = (slot.Rotation + Volatile.Read(ref _userRotation)) % 360;
        _rotation = rotation;

        bool composed = slot.Jpeg is { } jpeg
            ? _composer.Compose(jpeg, rotation, _mirror, _output)
            : _composer.Compose(slot.Raw, rotation, _mirror, _output);
        if (!composed) return;

        Buffer.BlockCopy(_output, 0, _lastCamera, 0, _output.Length);
        _hasCamera = true;

        _sealDetector?.Offer(_output, OutputFormat.Width, OutputFormat.Height);
        ApplyBackground(repeated: false);
        ProcessingMs = ProcessingMs * 0.9 + Stopwatch.GetElapsedTime(started).TotalMilliseconds * 0.1;
        FrameReady?.Invoke(_output);
    }

    /// <summary>The last camera frame once more, so the effect keeps moving between slow camera frames.</summary>
    private void ProcessRepeat()
    {
        if (!_hasCamera) return;

        Buffer.BlockCopy(_lastCamera, 0, _output, 0, _output.Length);
        ApplyBackground(repeated: true);
        FrameReady?.Invoke(_output);
    }

    private void ApplyBackground(bool repeated)
    {
        lock (_stageLock)
        {
            if (_compositor is null)
            {
                ApplyWithoutCompositor(partlyProcessed: false);
                return;
            }

            try
            {
                _compositor.Orientation = (_mirror, _rotation);
                _compositor.Apply(_output, Teleport, repeated);
            }
            catch (Exception ex) when (ex is OnnxRuntimeException or OpenCVException)
            {
                // The frame may be half processed: whatever happens, it is not sent as it is.
                _compositor = null;
                TriggerLog.Write("pipeline", $"compositor-failed;{ex.GetType().Name};{ex.Message.ReplaceLineEndings(" ")}");
                ApplyWithoutCompositor(partlyProcessed: true);
                StageFailed?.Invoke(Loc.T("Pipeline.BackgroundFailed", ex.Message));
            }
        }
    }

    /// <summary>
    /// No compositor (not loaded, failed, being rebuilt). A visible person passes through unchanged. A hidden or
    /// vanishing one is <b>not</b> shown: the clean room plate is sent instead (black when there is none), and the
    /// state machine keeps running so the animation timers still finish. A failure never ends the hidden state.
    /// </summary>
    private void ApplyWithoutCompositor(bool partlyProcessed)
    {
        var effect = Teleport.Advance();
        if (!effect.IsActive && !effect.IsHidden)
        {
            if (partlyProcessed)
                Buffer.BlockCopy(_lastCamera, 0, _output, 0, _output.Length);
            return;
        }

        if (_hiddenFallback?.TryFillHidden(_output, _mirror, _rotation) != true)
            Array.Clear(_output);
    }

    /// <summary>Swaps the compositor. The hidden/visible state is deliberately left alone: only a trigger changes it.</summary>
    public void SetBackgroundCompositor(BackgroundCompositor? compositor)
    {
        lock (_stageLock)
            _compositor = compositor;
    }
    public void Dispose()
    {
        _mailbox.Close();

        // Only free what the worker uses once it has really stopped (it may be inside a model call).
        if (_worker.Join(TimeSpan.FromSeconds(2)))
        {
            _mailbox.Dispose();
            _composer.Dispose();
            lock (_slotLock)
            {
                foreach (var slot in _freeSlots)
                    slot.Raw.Dispose();
            }
        }

        Teleport.Dispose();
    }
}