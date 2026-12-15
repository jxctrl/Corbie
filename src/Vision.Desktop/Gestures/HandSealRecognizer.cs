using System.Numerics;

namespace Vision.Desktop.Gestures;

public enum SealKind
{
    /// <summary>Hands clasped at the chest, index fingers raised together (detected as a single hand).</summary>
    Tiger,

    /// <summary>Both hands up, palms toward the camera, fingers spread - a two-hand "stop".</summary>
    OpenPalms,

    /// <summary>A pose you record yourself (see <see cref="HandSealRecognizer.RecordCustom"/>).</summary>
    Custom,
}

/// <summary>
/// Decides whether the current hand pose(s) form the configured seal. Works from the geometry of the
/// landmarks (angles and lengths normalised by hand size), not a trained classifier, so it needs no extra
/// model and is easy to tune. The thresholds were calibrated against the reference clip's "Tiger" seal and
/// deliberately reject ordinary gestures such as pointing or an open "one moment" hand.
/// </summary>
public sealed class HandSealRecognizer
{
    /// <summary>0 = very strict (fewest false triggers), 1 = very permissive.</summary>
    public double Sensitivity { get; set; } = 0.5;

    public SealKind Seal { get; set; } = SealKind.Tiger;

    private CustomTemplate? _custom;

    /// <summary>True when the given hands match the configured seal.</summary>
    public bool Matches(IReadOnlyList<HandPose> hands)
    {
        return Seal switch
        {
            SealKind.Tiger => hands.Any(IsTiger),
            SealKind.OpenPalms => IsOpenPalms(hands),
            SealKind.Custom => _custom is not null && hands.Any(h => _custom.Matches(Features.From(h), Tolerance)),
            _ => false,
        };
    }

    /// <summary>Records the current single hand as the custom seal template. Returns false if no hand is given.</summary>
    public bool RecordCustom(IReadOnlyList<HandPose> hands)
    {
        if (hands.Count == 0) return false;
        _custom = CustomTemplate.From(Features.From(hands[0]));
        return true;
    }

    public CustomTemplate? Template
    {
        get => _custom;
        set => _custom = value;
    }

    private double Tolerance => 0.12 + 0.22 * Sensitivity;

    /// <summary>
    /// Tiger seal: palm roughly upright, index finger extended and pointing up, and at least two of the
    /// other long fingers extended (straight up in a prayer grip, or sideways when interlocked). The curled
    /// fingers of a pointing or "one moment" hand make those fingers short, which fails the test.
    /// </summary>
    private bool IsTiger(HandPose hand)
    {
        var f = Features.From(hand);
        double slack = Sensitivity;

        if (MathF.Abs(f.PalmUp) > 30 + 18 * slack) return false;
        if (f.IndexLength < 0.85 - 0.18 * slack) return false;
        if (MathF.Abs(f.IndexAngle) > 25 + 18 * slack) return false;
        if (f.PalmWidth > 0.66 + 0.1 * slack) return false;

        int longFingers = 0;
        foreach (var (length, angle) in new[] { (f.MiddleLength, f.MiddleAngle), (f.RingLength, f.RingAngle), (f.PinkyLength, f.PinkyAngle) })
        {
            bool straightUp = length >= 0.78 - 0.16 * slack && MathF.Abs(angle) < 32 + 16 * slack;
            bool interlocked = length >= 0.72 - 0.16 * slack && MathF.Abs(angle) > 52 - 16 * slack;
            if (straightUp || interlocked) longFingers++;
        }
        return longFingers >= 2;
    }

    /// <summary>Two hands, both upright with the palm toward the camera and fingers reasonably spread.</summary>
    private bool IsOpenPalms(IReadOnlyList<HandPose> hands)
    {
        if (hands.Count < 2) return false;
        double slack = Sensitivity;
        int open = 0;
        foreach (var hand in hands)
        {
            var f = Features.From(hand);
            bool upright = MathF.Abs(f.PalmUp) < 32 + 16 * slack;
            bool extended = f.IndexLength > 0.8 - 0.2 * slack && f.MiddleLength > 0.85 - 0.2 * slack
                && f.RingLength > 0.8 - 0.2 * slack && f.PinkyLength > 0.7 - 0.2 * slack;
            bool spread = f.TipSpread > 0.6 - 0.2 * slack;
            if (upright && extended && spread) open++;
        }
        return open >= 2;
    }

    /// <summary>Scale- and rotation-aware geometric features of one hand.</summary>
    internal readonly record struct Features(
        float PalmUp, float PalmWidth, float TipSpread,
        float IndexLength, float IndexAngle,
        float MiddleLength, float MiddleAngle,
        float RingLength, float RingAngle,
        float PinkyLength, float PinkyAngle)
    {
        public static Features From(HandPose hand)
        {
            var p = hand.Points;
            float size = Vector2.Distance(p[9], p[0]) + 1e-3f;

            float AngleUp(int a, int b)
            {
                var v = p[b] - p[a];
                return RadToDeg(MathF.Atan2(v.X, -v.Y)); // 0 = straight up
            }

            float Length(int mcp, int tip) => Vector2.Distance(p[tip], p[mcp]) / size;

            float spread = (Max(p, 8, 12, 16, 20, axisX: true) - Min(p, 8, 12, 16, 20, axisX: true)) / size;

            return new Features(
                AngleUp(0, 9), Vector2.Distance(p[5], p[17]) / size, spread,
                Length(5, 8), AngleUp(5, 8),
                Length(9, 12), AngleUp(9, 12),
                Length(13, 16), AngleUp(13, 16),
                Length(17, 20), AngleUp(17, 20));
        }

        private static float Max(Vector2[] p, int a, int b, int c, int d, bool axisX) =>
            MathF.Max(MathF.Max(V(p[a], axisX), V(p[b], axisX)), MathF.Max(V(p[c], axisX), V(p[d], axisX)));

        private static float Min(Vector2[] p, int a, int b, int c, int d, bool axisX) =>
            MathF.Min(MathF.Min(V(p[a], axisX), V(p[b], axisX)), MathF.Min(V(p[c], axisX), V(p[d], axisX)));

        private static float V(Vector2 v, bool axisX) => axisX ? v.X : v.Y;

        private static float RadToDeg(float radians) => radians * 180f / MathF.PI;
    }

    /// <summary>A recorded custom seal: the feature vector of the example pose, matched within a tolerance.</summary>
    public sealed class CustomTemplate
    {
        private readonly float[] _values;

        private CustomTemplate(float[] values) => _values = values;

        /// <summary>Comma-separated feature vector, for persistence in settings.</summary>
        public string Serialize() => string.Join(',', _values.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));

        public static CustomTemplate? Deserialize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var parts = text.Split(',');
            if (parts.Length != 11) return null;
            var values = new float[11];
            for (int i = 0; i < 11; i++)
                if (!float.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out values[i]))
                    return null;
            return new CustomTemplate(values);
        }

        internal static CustomTemplate From(Features f) => new(Vector(f));

        internal bool Matches(Features f, double tolerance)
        {
            var candidate = Vector(f);
            // Normalised distance per feature: angles by 180 degrees, lengths/ratios by 1.
            double sum = 0;
            for (int i = 0; i < _values.Length; i++)
            {
                float scale = i is 0 or 2 or 4 or 6 or 8 or 10 ? 120f : 1f; // angle features
                double d = (candidate[i] - _values[i]) / scale;
                sum += d * d;
            }
            return Math.Sqrt(sum / _values.Length) < tolerance;
        }

        private static float[] Vector(Features f) =>
        [
            f.PalmUp, f.PalmWidth, f.TipSpread, f.IndexAngle, f.IndexLength,
            f.MiddleAngle, f.MiddleLength, f.RingAngle, f.RingLength, f.PinkyAngle, f.PinkyLength,
        ];
    }
}
