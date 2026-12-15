namespace Vision.Desktop.Video;

/// <summary>
/// A webcam in a dim room cuts its own frame rate (10-15 fps is common). The picture of the person cannot be made
/// smoother than that, but the effect that is drawn on top of it can: while the crows fly, the last camera frame is
/// run through the effect again at the output rate, so the flock still moves at 30 fps.
/// </summary>
internal static class RepeatPlan
{
    public const double OutputPeriodMs = 1000.0 / OutputFormat.FrameRate;

    private const int MaxOutputsPerFrame = 8;

    /// <summary>
    /// How many outputs to make per camera frame (1 = just the frame itself) and how far apart, for a camera that
    /// delivers a frame every <paramref name="cameraPeriodMs"/>. A camera above about 22 fps gets no repeats, so
    /// ordinary timing jitter never produces a doubled frame; the rounding is biased towards fewer repeats.
    /// </summary>
    public static (int Outputs, double IntervalMs) For(double cameraPeriodMs)
    {
        if (cameraPeriodMs <= 0) return (1, OutputPeriodMs);

        int outputs = Math.Clamp((int)Math.Round(cameraPeriodMs / OutputPeriodMs - 0.2), 1, MaxOutputsPerFrame);
        return (outputs, cameraPeriodMs / outputs);
    }
}
