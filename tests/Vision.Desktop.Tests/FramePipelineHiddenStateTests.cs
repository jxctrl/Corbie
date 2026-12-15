using System.Diagnostics;

using Vision.Desktop.Effects;
using Vision.Desktop.Effects.Teleport;
using Vision.Desktop.Video;

namespace Vision.Desktop.Tests;

/// <summary>
/// Through the real frame pipeline: while the person is hidden (or vanishing / appearing) and the background stage is
/// missing - failed, being rebuilt, switched off - the output is the clean room, or black, but never the camera.
/// The camera in these tests is solid red, the clean room solid green, so a leak cannot be missed.
/// </summary>
public sealed class FramePipelineHiddenStateTests : IDisposable
{
    private const int W = 1280, H = 720;
    private static readonly (byte B, byte G, byte R) Red = (0, 0, 255), Green = (0, 255, 0), Black = (0, 0, 0);

    private sealed class FakePlate : IHiddenFrameSource
    {
        public bool Available = true;
        public bool? LastMirror;

        public bool TryFillHidden(byte[] bgr, bool mirror, int rotation)
        {
            LastMirror = mirror;
            if (!Available) return false;
            for (int i = 0; i < bgr.Length; i += 3)
            {
                bgr[i] = Green.B;
                bgr[i + 1] = Green.G;
                bgr[i + 2] = Green.R;
            }
            return true;
        }
    }

    private readonly FramePipeline _pipeline = new();
    private readonly FakePlate _plate = new();
    private readonly object _gate = new();
    private readonly List<(byte B, byte G, byte R)> _frames = [];

    public FramePipelineHiddenStateTests()
    {
        _pipeline.Teleport.Style = new FakeTeleportStyle(0.25);
        _pipeline.HiddenFallback = _plate;
        _pipeline.FrameReady += frame =>
        {
            lock (_gate)
                _frames.Add((frame[0], frame[1], frame[2]));
        };
    }

    private int Count()
    {
        lock (_gate) return _frames.Count;
    }

    private (byte B, byte G, byte R)[] Since(int mark)
    {
        lock (_gate) return [.. _frames.Skip(mark)];
    }

    /// <summary>Feeds the solid red camera at about 30 fps for <paramref name="seconds"/>, then waits for the worker to drain.</summary>
    private void Pump(double seconds)
    {
        var bgra = new byte[W * H * 4];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            bgra[i + 2] = 255;   // red
            bgra[i + 3] = 255;
        }

        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            _pipeline.SubmitRaw(bgra, W, H);
            Thread.Sleep(30);
        }

        Thread.Sleep(150);
    }

    private int Settle()
    {
        Pump(0.2);
        return Count();
    }

    [Fact]
    public void WithoutABackgroundStage_AVisiblePerson_IsPassedThrough()
    {
        int mark = Settle();
        Pump(0.3);

        var frames = Since(mark);
        Assert.NotEmpty(frames);
        Assert.All(frames, f => Assert.Equal(Red, f));
    }

    [Fact]
    public void HiddenWithoutABackgroundStage_ShowsTheCleanRoom_NeverTheCamera_ForTheWholeStay()
    {
        Settle();
        Assert.True(_pipeline.Teleport.Toggle("test"));
        int mark = Count();

        Pump(0.6);   // the animation (0.25 s) is long over
        Assert.Equal(TeleportEffect.State.Gone, _pipeline.Teleport.Current);

        _pipeline.SetBackgroundCompositor(null);   // what a failing / rebuilding compositor does to the pipeline
        Pump(1.0);

        Assert.Equal(TeleportEffect.State.Gone, _pipeline.Teleport.Current);
        var frames = Since(mark);
        Assert.True(frames.Length > 20);
        Assert.All(frames, f => Assert.Equal(Green, f));
    }

    [Fact]
    public void HiddenWithoutAPlate_ShowsBlack_NeverTheCamera()
    {
        _plate.Available = false;
        Settle();
        Assert.True(_pipeline.Teleport.Toggle("test"));
        int mark = Count();

        Pump(1.0);

        Assert.Equal(TeleportEffect.State.Gone, _pipeline.Teleport.Current);
        Assert.All(Since(mark), f => Assert.Equal(Black, f));
    }

    [Fact]
    public void HiddenWithNoFallbackAtAll_ShowsBlack_NeverTheCamera()
    {
        _pipeline.HiddenFallback = null;
        Settle();
        Assert.True(_pipeline.Teleport.Toggle("test"));
        int mark = Count();

        Pump(1.0);

        Assert.All(Since(mark), f => Assert.Equal(Black, f));
    }

    [Fact]
    public void ReappearingWithoutABackgroundStage_ThenShowsTheCameraAgain()
    {
        Settle();
        _pipeline.Teleport.Toggle("vanish");
        Pump(0.8);
        Assert.Equal(TeleportEffect.State.Gone, _pipeline.Teleport.Current);

        _pipeline.Teleport.Toggle("appear");
        int mark = Count();
        Pump(0.8);

        Assert.Equal(TeleportEffect.State.Visible, _pipeline.Teleport.Current);
        var frames = Since(mark);
        Assert.Equal(Red, frames[^1]);
    }

    [Fact]
    public void ForceVisible_ShowsTheCameraAtOnce()
    {
        Settle();
        _pipeline.Teleport.Toggle("vanish");
        Pump(0.8);

        _pipeline.Teleport.ForceVisible("test");
        int mark = Count();
        Pump(0.3);

        Assert.All(Since(mark), f => Assert.Equal(Red, f));
    }

    [Fact]
    public void ReplacingTheBackgroundStageWhileHidden_DoesNotBringThePersonBack()
    {
        Settle();
        _pipeline.Teleport.Toggle("vanish");
        Pump(0.8);
        Assert.Equal(TeleportEffect.State.Gone, _pipeline.Teleport.Current);

        // What the view model does on a model reload / failure recovery: the stage is removed and later put back.
        for (int i = 0; i < 5; i++)
        {
            _pipeline.SetBackgroundCompositor(null);
            Pump(0.1);
        }

        Assert.Equal(TeleportEffect.State.Gone, _pipeline.Teleport.Current);
    }

    public void Dispose() => _pipeline.Dispose();
}
