using System.Numerics;

using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

using OpenCvSharp;

namespace Vision.Desktop.Gestures;

/// <summary>21 hand landmarks in image pixels (MediaPipe order: 0 wrist, 4 thumb tip, 8 index tip...).</summary>
public sealed record HandPose(Vector2[] Points, float Confidence, float Handedness)
{
    public Vector2 Wrist => Points[0];

    /// <summary>Wrist to middle-finger knuckle: the natural size unit of a hand.</summary>
    public float Size => Vector2.Distance(Points[0], Points[9]);
}

/// <summary>
/// Local hand tracking with the MediaPipe palm detector and hand landmark model (ONNX exports from the
/// OpenCV Zoo, Apache-2.0). A hand found once is then tracked from its own landmarks; the palm detector only
/// runs when fewer than two hands are tracked. Everything runs on the CPU with two threads, so it never
/// competes with the matting and crow rendering on the GPU.
/// </summary>
public sealed class HandTracker : IDisposable
{
    private const int PalmSize = 192;
    private const int LandmarkSize = 224;
    private const float PalmScoreThreshold = 0.5f;
    private const float LandmarkThreshold = 0.6f;
    private const int RedetectEvery = 6;

    private static readonly int[] RoiLandmarks = [0, 1, 2, 3, 5, 6, 9, 10, 13, 14, 17, 18];
    private static readonly Vector2[] Anchors = BuildAnchors();

    private readonly InferenceSession _palm;
    private readonly InferenceSession _landmarks;
    private readonly float[] _palmInput = new float[PalmSize * PalmSize * 3];
    private readonly float[] _landmarkInput = new float[LandmarkSize * LandmarkSize * 3];
    private readonly Mat _letterbox = new(PalmSize, PalmSize, MatType.CV_8UC3);
    private readonly Mat _resized = new();
    private readonly Mat _crop = new();
    private List<HandPose> _tracked = [];
    private int _framesSinceDetection;

    public HandTracker(string palmModel, string landmarkModel)
    {
        var options = new SessionOptions
        {
            IntraOpNumThreads = 2,
            InterOpNumThreads = 1,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        _palm = new InferenceSession(palmModel, options);
        _landmarks = new InferenceSession(landmarkModel, options);
    }

    /// <summary>Hands found in the last processed frame.</summary>
    public IReadOnlyList<HandPose> Hands => _tracked;

    /// <summary>
    /// When set, the palm detector runs on every frame, not only when a hand is lost. A tracked hand can lock
    /// onto a wrong reading (for example clasped hands read as one hand rotated by 90 degrees) and keep
    /// reporting high confidence; a fresh detection gives a second, independent reading of the same hand,
    /// returned in <see cref="Alternatives"/>.
    /// </summary>
    public bool AlwaysDetect { get; set; }

    /// <summary>Fresh-detection readings that overlap a tracked hand (only filled with <see cref="AlwaysDetect"/>).</summary>
    public IReadOnlyList<HandPose> Alternatives { get; private set; } = [];

    public void Reset()
    {
        _tracked = [];
        Alternatives = [];
        _framesSinceDetection = 0;
    }

    /// <summary>Finds and tracks up to two hands in a BGR frame.</summary>
    public IReadOnlyList<HandPose> Process(Mat bgr)
    {
        var next = new List<HandPose>(2);
        foreach (var hand in _tracked)
        {
            var pose = Landmarks(bgr, RoiFromLandmarks(hand.Points));
            if (pose is not null && !Overlaps(next, pose))
                next.Add(pose);
        }

        var alternatives = new List<HandPose>();
        _framesSinceDetection++;
        if (AlwaysDetect || next.Count == 0 || (next.Count < 2 && _framesSinceDetection >= RedetectEvery))
        {
            _framesSinceDetection = 0;
            int fresh = 0;
            foreach (var palm in DetectPalms(bgr))
            {
                if (fresh++ >= 2) break;
                bool onTracked = next.Any(h => Contains(h, palm.Center));
                if (onTracked && !AlwaysDetect) continue;
                if (!onTracked && next.Count >= 2) continue;

                var pose = Landmarks(bgr, RoiFromPalm(palm));
                if (pose is null) continue;
                // Refine once from the landmarks themselves (the palm box is coarse).
                pose = Landmarks(bgr, RoiFromLandmarks(pose.Points)) ?? pose;

                if (onTracked || Overlaps(next, pose))
                    alternatives.Add(pose);
                else
                    next.Add(pose);
            }
        }

        Alternatives = alternatives;
        _tracked = next;
        return next;
    }

    private static bool Contains(HandPose hand, Vector2 point)
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var p in hand.Points)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        return point.X >= min.X && point.X <= max.X && point.Y >= min.Y && point.Y <= max.Y;
    }

    private static bool Overlaps(List<HandPose> hands, HandPose pose) =>
        hands.Any(h => Vector2.Distance(h.Points[9], pose.Points[9]) < 0.5f * MathF.Max(h.Size, pose.Size));

    private readonly record struct Palm(float Score, Rect2f Box, Vector2[] Keypoints)
    {
        public Vector2 Center => new(Box.X + Box.Width / 2, Box.Y + Box.Height / 2);
    }

    private readonly record struct Roi(Vector2 Center, float Size, float Rotation);

    private List<Palm> DetectPalms(Mat bgr)
    {
        float scale = PalmSize / (float)Math.Max(bgr.Width, bgr.Height);
        int width = (int)MathF.Round(bgr.Width * scale), height = (int)MathF.Round(bgr.Height * scale);
        int padX = (PalmSize - width) / 2, padY = (PalmSize - height) / 2;
        Cv2.Resize(bgr, _resized, new Size(width, height), 0, 0, InterpolationFlags.Area);
        _letterbox.SetTo(Scalar.All(0));
        using (var roi = new Mat(_letterbox, new Rect(padX, padY, width, height)))
            _resized.CopyTo(roi);
        FillRgb(_letterbox, _palmInput);

        var input = new DenseTensor<float>(_palmInput, [1, PalmSize, PalmSize, 3]);
        using var results = _palm.Run([NamedOnnxValue.CreateFromTensor("input_1", input)]);
        var regression = results.First(r => r.Name == "Identity").AsTensor<float>();
        var scores = results.First(r => r.Name == "Identity_1").AsTensor<float>();

        float ToX(float v) => (v * PalmSize - padX) / scale;
        float ToY(float v) => (v * PalmSize - padY) / scale;

        var palms = new List<Palm>();
        for (int i = 0; i < Anchors.Length; i++)
        {
            float score = 1f / (1f + MathF.Exp(-scores[0, i, 0]));
            if (score < PalmScoreThreshold) continue;

            var anchor = Anchors[i];
            float cx = regression[0, i, 0] / PalmSize + anchor.X;
            float cy = regression[0, i, 1] / PalmSize + anchor.Y;
            float w = regression[0, i, 2] / PalmSize;
            float h = regression[0, i, 3] / PalmSize;
            var keypoints = new Vector2[7];
            for (int k = 0; k < 7; k++)
                keypoints[k] = new Vector2(ToX(regression[0, i, 4 + 2 * k] / PalmSize + anchor.X), ToY(regression[0, i, 5 + 2 * k] / PalmSize + anchor.Y));

            float x0 = ToX(cx - w / 2), y0 = ToY(cy - h / 2), x1 = ToX(cx + w / 2), y1 = ToY(cy + h / 2);
            palms.Add(new Palm(score, new Rect2f(x0, y0, x1 - x0, y1 - y0), keypoints));
        }

        // Non-maximum suppression.
        palms.Sort((a, b) => b.Score.CompareTo(a.Score));
        var kept = new List<Palm>();
        foreach (var palm in palms)
            if (kept.All(k => IoU(k.Box, palm.Box) < 0.3f))
                kept.Add(palm);
        return kept;
    }

    private static float IoU(Rect2f a, Rect2f b)
    {
        float x0 = MathF.Max(a.Left, b.Left), y0 = MathF.Max(a.Top, b.Top);
        float x1 = MathF.Min(a.Right, b.Right), y1 = MathF.Min(a.Bottom, b.Bottom);
        float intersection = MathF.Max(0, x1 - x0) * MathF.Max(0, y1 - y0);
        float union = a.Width * a.Height + b.Width * b.Height - intersection;
        return intersection / MathF.Max(union, 1e-6f);
    }

    private static Roi RoiFromPalm(Palm palm)
    {
        float rotation = NormalizeAngle(MathF.PI / 2 - MathF.Atan2(-(palm.Keypoints[2].Y - palm.Keypoints[0].Y), palm.Keypoints[2].X - palm.Keypoints[0].X));
        var center = palm.Center;
        float shiftY = -0.5f * palm.Box.Height;
        center += new Vector2(-shiftY * MathF.Sin(rotation), shiftY * MathF.Cos(rotation));
        return new Roi(center, MathF.Max(palm.Box.Width, palm.Box.Height) * 2.6f, rotation);
    }

    private static Roi RoiFromLandmarks(Vector2[] points)
    {
        float rotation = NormalizeAngle(MathF.PI / 2 - MathF.Atan2(-(points[9].Y - points[0].Y), points[9].X - points[0].X));
        float c = MathF.Cos(-rotation), s = MathF.Sin(-rotation);
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (int i in RoiLandmarks)
        {
            var p = points[i];
            var r = new Vector2(p.X * c - p.Y * s, p.X * s + p.Y * c);
            min = Vector2.Min(min, r);
            max = Vector2.Max(max, r);
        }

        var centre = (min + max) / 2;
        var size = max - min;
        float cr = MathF.Cos(rotation), sr = MathF.Sin(rotation);
        var image = new Vector2(centre.X * cr - centre.Y * sr, centre.X * sr + centre.Y * cr);
        float shiftY = -0.1f * size.Y;
        image += new Vector2(-shiftY * sr, shiftY * cr);
        return new Roi(image, MathF.Max(size.X, size.Y) * 2.0f, rotation);
    }

    private HandPose? Landmarks(Mat bgr, Roi roi)
    {
        if (roi.Size < 24) return null;

        float c = MathF.Cos(roi.Rotation), s = MathF.Sin(roi.Rotation), k = roi.Size / LandmarkSize;
        float half = LandmarkSize / 2f;
        // crop pixel (u, v) -> image: centre + R * ((u, v) - half) * k
        double[,] affine =
        {
            { c * k, -s * k, roi.Center.X - (c * k * half - s * k * half) },
            { s * k, c * k, roi.Center.Y - (s * k * half + c * k * half) },
        };
        using var matrix = Mat.FromArray(affine);
        Cv2.WarpAffine(bgr, _crop, matrix, new Size(LandmarkSize, LandmarkSize),
            InterpolationFlags.Linear | InterpolationFlags.WarpInverseMap, BorderTypes.Constant, Scalar.All(0));
        FillRgb(_crop, _landmarkInput);

        var input = new DenseTensor<float>(_landmarkInput, [1, LandmarkSize, LandmarkSize, 3]);
        using var results = _landmarks.Run([NamedOnnxValue.CreateFromTensor("input_1", input)]);
        var coordinates = results.First(r => r.Name == "Identity").AsTensor<float>();
        float confidence = results.First(r => r.Name == "Identity_1").AsTensor<float>().GetValue(0);
        float handedness = results.First(r => r.Name == "Identity_2").AsTensor<float>().GetValue(0);
        if (confidence < LandmarkThreshold) return null;

        var points = new Vector2[21];
        for (int i = 0; i < 21; i++)
        {
            float u = coordinates[0, i * 3], v = coordinates[0, i * 3 + 1];
            points[i] = new Vector2(
                (float)(affine[0, 0] * u + affine[0, 1] * v + affine[0, 2]),
                (float)(affine[1, 0] * u + affine[1, 1] * v + affine[1, 2]));
        }
        return new HandPose(points, confidence, handedness);
    }

    private static unsafe void FillRgb(Mat bgr, float[] destination)
    {
        int width = bgr.Width;
        fixed (float* output = destination)
        {
            for (int y = 0; y < bgr.Height; y++)
            {
                byte* row = (byte*)bgr.Ptr(y);
                float* o = output + y * width * 3;
                for (int x = 0, p = 0; x < width; x++, p += 3)
                {
                    o[p] = row[p + 2] * (1f / 255f);
                    o[p + 1] = row[p + 1] * (1f / 255f);
                    o[p + 2] = row[p] * (1f / 255f);
                }
            }
        }
    }

    private static float NormalizeAngle(float angle) => angle - MathF.Tau * MathF.Floor((angle + MathF.PI) / MathF.Tau);

    private static Vector2[] BuildAnchors()
    {
        var anchors = new List<Vector2>(2016);
        foreach (var (stride, count) in new[] { (8, 2), (16, 6) })
        {
            int grid = PalmSize / stride;
            for (int y = 0; y < grid; y++)
                for (int x = 0; x < grid; x++)
                    for (int n = 0; n < count; n++)
                        anchors.Add(new Vector2((x + 0.5f) / grid, (y + 0.5f) / grid));
        }
        return anchors.ToArray();
    }

    public void Dispose()
    {
        _palm.Dispose();
        _landmarks.Dispose();
        _letterbox.Dispose();
        _resized.Dispose();
        _crop.Dispose();
    }
}
