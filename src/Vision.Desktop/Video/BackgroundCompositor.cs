using OpenCvSharp;

using Vision.Desktop.Backgrounds;
using Vision.Desktop.Effects;
using Vision.Desktop.Effects.Teleport;
using Vision.Desktop.Segmentation;

namespace Vision.Desktop.Video;

public sealed class BackgroundCompositor(BackgroundMatter matter, IConcealment concealment, bool ownsConcealment = true) : IDisposable
{
    private const int W = OutputFormat.Width;
    private const int H = OutputFormat.Height;

    private readonly CloakShimmer _shimmer = new();
    private readonly Mat _small = new();
    private readonly Mat _weightsSmall = new();
    private readonly Mat _weights = new();
    private readonly Mat _inverse = new();
    private readonly Mat _blended = new();
    private readonly Mat _concealed = new();
    private readonly Mat _gray = new();
    private readonly Mat _previousGray = new();
    private readonly Mat _motion = new();
    private readonly Mat _previousWeights = new();
    private bool _hasPrevious;
    private int _idleTick;
    private readonly Mat _matteCache = new();
    private bool _matteCached;
    private int _matteTick;
    private IBackgroundSource? _background;
    private bool _concealing;

    public string Provider => matter.Provider;

    public double MattingMs => matter.LastMs;

    /// <summary>Smoothed timings of the last frames (ms): person mask incl. matting, room concealment, effect.</summary>
    public (double Mask, double Conceal, double Effect) StageMs => (_maskMs, _concealMs, _effectMs);

    private double _maskMs, _concealMs, _effectMs;

    private static void Track(ref double average, long started)
    {
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        average = average == 0 ? ms : average * 0.9 + ms * 0.1;
    }

    public bool ShowShimmer { get; set; }

    /// <summary>Mirror and rotation of the live picture, set by the pipeline for every frame.</summary>
    public (bool Mirror, int Rotation) Orientation
    {
        set => concealment.SetOrientation(value.Mirror, value.Rotation);
    }

    public IBackgroundSource? ReplaceBackground(IBackgroundSource? background) =>
        Interlocked.Exchange(ref _background, background);

    /// <param name="repeated">The same camera frame as the previous call, run through the effect again: the person matte is reused.</param>
    public void Apply(byte[] frame, TeleportEffect teleport, bool repeated = false)
    {
        var source = _background;
        var backgroundFrame = source?.CurrentFrame;
        if (source is not null && backgroundFrame is null) return;

        bool withoutBackground = source is null;
        var effect = teleport.Advance();
        if (!effect.IsActive && !effect.IsHidden)
            _matteCached = false;

        if (!withoutBackground)
            EndConcealment();

        using var person = Mat.FromPixelData(H, W, MatType.CV_8UC3, frame);

        if (withoutBackground && !effect.IsActive)
        {
            if (!concealment.LearnsWhileVisible)
            {
                EndConcealment();
                return;
            }

            // The room only needs learning at ~15 Hz: skipping every other idle frame halves the cost of
            // having real-room teleport switched on while nothing is happening.
            if ((++_idleTick & 1) == 1) return;

            _concealing = true;
            var maskStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            ComputePersonMask(person);
            Track(ref _maskMs, maskStarted);
            var observeStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            concealment.Observe(person, _weights);
            Track(ref _concealMs, observeStarted);
            return;
        }

        if (!withoutBackground && effect.IsHidden)
        {
            using var background = Mat.FromPixelData(H, W, MatType.CV_8UC3, backgroundFrame!);
            background.CopyTo(person);
            teleport.Overlay(person, effect);
            return;
        }

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (ReuseMatte(effect, repeated))
        {
            // The effects zero the matte in place, so what is reused is a pristine copy.
            _matteCache.CopyTo(_weights);
        }
        else
        {
            ComputePersonMask(person);
            if (effect.IsActive || effect.IsHidden)
            {
                _weights.CopyTo(_matteCache);
                _matteCached = true;
            }
        }

        Track(ref _maskMs, started);

        using var background2 = withoutBackground ? null : Mat.FromPixelData(H, W, MatType.CV_8UC3, backgroundFrame!);
        Mat scene;
        if (withoutBackground)
        {
            _concealing = true;
            var concealStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            concealment.Render(person, _weights, _concealed, effect.IsHidden, repeated);
            Track(ref _concealMs, concealStarted);
            if (effect.IsHidden && ShowShimmer)
                _shimmer.Apply(_concealed, _weights);
            scene = _concealed;
        }
        else
        {
            scene = background2!;
        }

        var effectStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        if (effect.IsHidden)
        {
            scene.CopyTo(person);
            teleport.Overlay(person, effect);
            Track(ref _effectMs, effectStarted);
            return;
        }

        if (effect.IsActive)
            teleport.Transform(person, _weights, effect);

        _weights.ConvertTo(_inverse, MatType.CV_32F, -1.0, 1.0);
        Cv2.BlendLinear(person, scene, _weights, _inverse, _blended);
        _blended.CopyTo(person);

        if (effect.IsActive)
            teleport.Overlay(person, effect);
        Track(ref _effectMs, effectStarted);
    }

    /// <summary>
    /// While the effect runs or the person is hidden, the matte only has to follow them roughly (the crows or the
    /// remembered room cover the edges), so it is refreshed at about 15 Hz and reused in between. The matting alone
    /// takes about half of a 30 fps frame period, so this is what lets the whole frame fit.
    /// </summary>
    private bool ReuseMatte(in TeleportFrame effect, bool repeated) =>
        (effect.IsActive || effect.IsHidden) && _matteCached && (repeated || (++_matteTick & 1) == 1);

    private void ComputePersonMask(Mat person)
    {
        if (matter.Width == W && matter.Height == H)
        {
            matter.Process(person, _weights);
        }
        else
        {
            Cv2.Resize(person, _small, new Size(matter.Width, matter.Height), 0, 0, InterpolationFlags.Area);
            matter.Process(_small, _weightsSmall);
            Cv2.Resize(_weightsSmall, _weights, new Size(W, H), 0, 0, InterpolationFlags.Linear);
        }

        StabiliseMatte(person);
    }

    /// <summary>
    /// Motion-adaptive temporal smoothing: where the image is still, the matte is averaged with the previous
    /// one (removes edge shimmer on hair and fingers); where things move it follows the new matte at once,
    /// so fast hands do not leave trails.
    /// </summary>
    private void StabiliseMatte(Mat person)
    {
        Cv2.Resize(person, _small, new Size(W / 4, H / 4), 0, 0, InterpolationFlags.Area);
        Cv2.CvtColor(_small, _gray, ColorConversionCodes.BGR2GRAY);
        if (!_hasPrevious || _previousWeights.Size() != _weights.Size())
        {
            _gray.CopyTo(_previousGray);
            _weights.CopyTo(_previousWeights);
            _hasPrevious = true;
            return;
        }

        Cv2.Absdiff(_gray, _previousGray, _motion);
        _gray.CopyTo(_previousGray);
        Cv2.Dilate(_motion, _motion, null, iterations: 2);
        // 0 change -> keep 45 % of the previous matte; >= 12 grey levels of change -> take the new one.
        _motion.ConvertTo(_motion, MatType.CV_32FC1, 0.55 / 12.0, 0.45);
        Cv2.Min(_motion, 1.0, _motion);
        Cv2.Resize(_motion, _inverse, new Size(W, H), 0, 0, InterpolationFlags.Linear);

        // weights = prev + k * (new - prev)
        Cv2.Subtract(_weights, _previousWeights, _blended);
        Cv2.Multiply(_blended, _inverse, _blended);
        Cv2.Add(_previousWeights, _blended, _weights);
        _weights.CopyTo(_previousWeights);
    }

    private void EndConcealment()
    {
        if (!_concealing) return;
        _concealing = false;
        concealment.Reset();
        matter.ResetState();
        _hasPrevious = false;
    }

    public void Dispose()
    {
        ReplaceBackground(null)?.Dispose();
        matter.Dispose();
        // The room plate outlives a compositor that failed or was rebuilt: its owner disposes it.
        if (ownsConcealment) concealment.Dispose();
        _shimmer.Dispose();
        _small.Dispose();
        _weightsSmall.Dispose();
        _weights.Dispose();
        _inverse.Dispose();
        _blended.Dispose();
        _concealed.Dispose();
        _gray.Dispose();
        _previousGray.Dispose();
        _motion.Dispose();
        _previousWeights.Dispose();
        _matteCache.Dispose();
    }
}