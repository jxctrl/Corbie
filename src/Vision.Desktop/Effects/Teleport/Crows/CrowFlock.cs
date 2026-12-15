using System.Numerics;
using System.Runtime.InteropServices;

using OpenCvSharp;

using Vision.Desktop.Video;

namespace Vision.Desktop.Effects.Teleport.Crows;

/// <summary>Per-instance data for one (motion-blur sample of a) crow or feather. 80 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct CrowInstance
{
    public Vector4 Row0;
    public Vector4 Row1;
    public Vector4 Row2;
    /// <summary>x flap phase (rad), y flap amplitude (rad), z wing fold 0..1, w blend weight.</summary>
    public Vector4 Anim;
    /// <summary>x sheen seed, y body bob, zw unused.</summary>
    public Vector4 Extra;

    public const int Stride = 80;
}

/// <summary>
/// Choreography of the crow substitution. Everything is a closed-form function of the effect time
/// <c>t</c> (seconds since the vanish started), so motion-blur samples are exact and the
/// reappearance is the true time-reversal of the disappearance.
/// </summary>
/// <remarks>
/// Camera space: X right, Y up, Z forward (metres-ish). The person stands on the plane Z = 1;
/// image pixel (x, y) maps to X = (x - cx) / F, Y = -(y - cy) / F on that plane.
/// </remarks>
public sealed class CrowFlock
{
    public const float Duration = 4.4f;
    public const float Focal = 900f;
    public const float PersonDepth = 1f;
    public const float NearPlane = 0.07f;
    public const float Shutter = 0.032f;
    public const int MapScale = 4;
    public const int MapWidth = OutputFormat.Width / MapScale;
    public const int MapHeight = OutputFormat.Height / MapScale;

    public const float DissolveStart = 0.34f;
    public const float DissolveSpread = 1.05f;
    private const float ExitTime = 3.45f;
    private const float FeatherFadeFrom = 3.55f;
    private const float FeatherFadeTo = 4.3f;
    private const float LowDetailBelowPixels = 70f;

    private const float Cx = OutputFormat.Width / 2f;
    private const float Cy = OutputFormat.Height / 2f;

    private Crow[] _crows = [];
    private Feather[] _feathers = [];
    private Random _random = new(1);

    /// <summary>Time (s) at which each pixel of the person (at 1/4 resolution) turns into crows.</summary>
    public float[] TimeMap { get; } = new float[MapWidth * MapHeight];

    /// <summary>Average colour of the scene (BGR, 0..1) when the effect started.</summary>
    public Vector3 SceneAverage { get; private set; } = new(0.5f, 0.5f, 0.5f);

    public int CrowCount => _crows.Length;

    public void Spawn(Mat weights, Mat scene, int crowCount, int featherCount, int seed)
    {
        _random = new Random(seed);
        var mask = SampleMask(weights);
        var bounds = Measure(mask, out var inside, out float centroidX);
        BuildTimeMap(bounds);
        SceneAverage = AverageColor(scene);

        if (inside.Count == 0)
            inside = DefaultSilhouette();

        _crows = new Crow[crowCount];
        float axisX = (centroidX - Cx) / Focal * PersonDepth;
        for (int i = 0; i < crowCount; i++)
            _crows[i] = NewCrow(inside[_random.Next(inside.Count)], axisX);

        _feathers = new Feather[featherCount];
        for (int i = 0; i < featherCount; i++)
            _feathers[i] = NewFeather();
    }

    public void BuildInstances(float t, bool appearing, List<CrowInstance> high, List<CrowInstance> low, List<CrowInstance> feathers)
    {
        high.Clear();
        low.Clear();
        feathers.Clear();

        for (int i = 0; i < _crows.Length; i++)
            AddCrow(ref _crows[i], t, appearing, high, low);

        for (int i = 0; i < _feathers.Length; i++)
            AddFeather(ref _feathers[i], t, appearing, feathers);
    }

    /// <summary>Global "look" curves shared by the shader: grade, red genjutsu flash, darkening gain.</summary>
    public static (float Grade, float Flash, float Darken) Look(float t, bool appearing)
    {
        float grade = Smooth(0.1f, 0.55f, t) * (1f - Smooth(3.25f, 4.3f, t));
        float flash = appearing ? 0f : MathF.Exp(-MathF.Pow((t - 0.14f) / 0.09f, 2));
        float darken = Smooth(0.02f, 0.3f, t);
        return (grade, flash, darken);
    }

    private void AddCrow(ref Crow c, float t, bool appearing, List<CrowInstance> high, List<CrowInstance> low)
    {
        float tau = t - c.T0;
        if (tau < 0) return;

        var p = Position(c, t);
        var previous = Position(c, t - Shutter);
        if (!TryProject(p, out var screen) | !TryProject(previous, out var screenPrevious))
        {
            if (p.Z < NearPlane && previous.Z < NearPlane) return;
        }

        float opacity = Smooth(NearPlane, NearPlane + 0.09f, p.Z) * (1f - Smooth(3.0f, 4.2f, p.Z));
        if (opacity <= 0.01f) return;

        float size = c.Size * (0.32f + 0.68f * Smooth(0f, 0.22f, tau));
        float pixels = 2f * size * Focal / MathF.Max(p.Z, NearPlane);
        float margin = pixels * 0.6f + 20f;
        if (screen.X < -margin || screen.X > OutputFormat.Width + margin || screen.Y < -margin || screen.Y > OutputFormat.Height + margin)
        {
            if (screenPrevious.X < -margin || screenPrevious.X > OutputFormat.Width + margin
                || screenPrevious.Y < -margin || screenPrevious.Y > OutputFormat.Height + margin)
                return;
        }

        float travel = Vector2.Distance(screen, screenPrevious);
        int samples = Math.Clamp(1 + (int)(travel / 3f), 1, 16);
        var target = pixels < LowDetailBelowPixels ? low : high;
        float fold = 1f - Smooth(0f, 0.26f, tau);
        float weight = opacity / samples;

        for (int k = 0; k < samples; k++)
        {
            float ts = samples == 1 ? t : t - Shutter * k / (samples - 1);
            float taus = ts - c.T0;
            if (taus < 0) continue;

            var ps = Position(c, ts);
            if (ps.Z < NearPlane * 0.6f) continue;
            var velocity = (Position(c, ts + 0.01f) - Position(c, ts - 0.01f)) / 0.02f;
            var accel = (Position(c, ts + 0.01f) - 2 * ps + Position(c, ts - 0.01f)) / 0.0001f;
            if (appearing) velocity = -velocity;

            float burstFlap = 1f + 0.7f * MathF.Exp(-taus / 0.45f);
            float phase = c.Phase + MathF.Tau * c.FlapRate * (taus + 0.7f * 0.45f * (1f - MathF.Exp(-taus / 0.45f)));
            float amp = c.FlapAmp * (0.62f + 0.38f * MathF.Sin(0.9f * taus + c.Phase)) * MathF.Min(1.25f, burstFlap);

            float s = c.Size * (0.32f + 0.68f * Smooth(0f, 0.22f, taus));
            target.Add(new CrowInstance
            {
                Anim = new Vector4(phase, amp, fold, weight),
                Extra = new Vector4(c.Sheen, 0.035f * amp, 0, 0),
            }.WithTransform(ps, velocity, accel, s));
        }
    }

    private void AddFeather(ref Feather f, float t, bool appearing, List<CrowInstance> output)
    {
        float tau = t - f.Release;
        if (tau < 0) return;

        float opacity = Smooth(0f, 0.08f, tau) * (1f - Smooth(FeatherFadeFrom, FeatherFadeTo, t));
        if (opacity <= 0.01f) return;

        var p = FeatherPosition(f, t);
        if (!TryProject(p, out var screen)) return;
        if (screen.X < -60 || screen.X > OutputFormat.Width + 60 || screen.Y < -60 || screen.Y > OutputFormat.Height + 60) return;
        TryProject(FeatherPosition(f, t - Shutter), out var previous);
        int samples = Math.Clamp(1 + (int)(Vector2.Distance(screen, previous) / 4f), 1, 4);

        for (int k = 0; k < samples; k++)
        {
            float ts = samples == 1 ? t : t - Shutter * k / (samples - 1);
            float taus = MathF.Max(0f, ts - f.Release);
            var ps = FeatherPosition(f, ts);
            float flutter = MathF.Sin(f.FlutterRate * taus + f.Phase);
            float yaw = f.Yaw + f.Spin * taus;
            float pitch = 0.55f * flutter + f.Tilt;
            float roll = 0.9f * MathF.Cos(f.FlutterRate * taus + f.Phase) + f.Roll;
            if (appearing) roll = -roll;

            var rotation = Matrix4x4.CreateFromYawPitchRoll(yaw, pitch, roll);
            var right = Vector3.TransformNormal(Vector3.UnitX, rotation);
            var up = Vector3.TransformNormal(Vector3.UnitY, rotation);
            var forward = Vector3.TransformNormal(Vector3.UnitZ, rotation);
            output.Add(new CrowInstance
            {
                Row0 = new Vector4(right.X * f.Size, up.X * f.Size, forward.X * f.Size, ps.X),
                Row1 = new Vector4(right.Y * f.Size, up.Y * f.Size, forward.Y * f.Size, ps.Y),
                Row2 = new Vector4(right.Z * f.Size, up.Z * f.Size, forward.Z * f.Size, ps.Z),
                Anim = new Vector4(0, 0, 0, opacity / samples),
                Extra = new Vector4(f.Phase, 0, 0, 0),
            });
        }
    }

    private static Vector3 Position(in Crow c, float t)
    {
        float tau = MathF.Max(0f, t - c.T0);

        float radius = c.R0 + (c.RMax - c.R0) * (1f - MathF.Exp(-tau / c.RadiusTime));
        float angle = c.Theta0 + c.Omega * tau;
        var swirl = new Vector3(c.AxisX + radius * MathF.Cos(angle), c.Origin.Y + c.Rise * tau, PersonDepth + radius * MathF.Sin(angle));

        // Keep the crow on the side of the body it came from for the first instants.
        float settle = MathF.Exp(-tau / 0.12f);
        swirl = Vector3.Lerp(swirl, c.Origin, settle);

        var burst = c.Burst * (0.24f * (1f - MathF.Exp(-tau / 0.24f)));
        var wobble = new Vector3(
            0.022f * MathF.Sin(2.3f * tau + c.Phase),
            0.016f * MathF.Sin(3.1f * tau + c.Phase * 1.7f),
            0.02f * MathF.Sin(1.7f * tau + c.Phase * 0.6f)) * (1f - settle);

        float sigma = MathF.Max(0f, t - c.ScatterAt);
        var scatter = c.ScatterDir * (c.ScatterSpeed * sigma + 0.5f * c.ScatterAccel * sigma * sigma);

        return swirl + burst + wobble + scatter;
    }

    private static Vector3 FeatherPosition(in Feather f, float t)
    {
        float tau = MathF.Max(0f, t - f.Release);
        const float drag = 0.35f, fall = 0.3f;
        float glide = drag * (1f - MathF.Exp(-tau / drag));
        float sink = f.Terminal * (tau - fall * (1f - MathF.Exp(-tau / fall)));
        float sway = f.Sway * MathF.Sin(f.FlutterRate * 0.5f * tau + f.Phase);
        return new Vector3(
            f.Origin.X + f.Velocity.X * glide + sway,
            f.Origin.Y + f.Velocity.Y * glide - sink,
            f.Origin.Z + f.Velocity.Z * glide + 0.6f * f.Sway * MathF.Cos(f.FlutterRate * 0.5f * tau + f.Phase));
    }

    private Crow NewCrow(int cell, float axisX)
    {
        int mx = cell % MapWidth, my = cell / MapWidth;
        float px = mx * MapScale + Next(0, MapScale);
        float py = my * MapScale + Next(0, MapScale);
        float z = PersonDepth + Next(-0.05f, 0.05f);
        var origin = new Vector3((px - Cx) / Focal * z, -(py - Cy) / Focal * z, z);

        float side = origin.X >= axisX ? 1f : -1f;
        var radial = new Vector2(origin.X - axisX, origin.Z - PersonDepth);
        float r0 = MathF.Max(0.01f, radial.Length());

        var crow = new Crow
        {
            Origin = origin,
            AxisX = axisX,
            T0 = TimeMap[cell] + Next(-0.03f, 0.05f),
            R0 = r0,
            Theta0 = MathF.Atan2(radial.Y, radial.X),
            RMax = Next(0.2f, 0.52f),
            RadiusTime = Next(0.35f, 0.65f),
            Omega = (_random.NextDouble() < 0.8 ? 1f : -1f) * Next(1.3f, 2.8f),
            Rise = Next(-0.02f, 0.2f),
            Burst = Vector3.Normalize(new Vector3(side * Next(0.2f, 1f), Next(0.25f, 1f), Next(-0.7f, 0.4f))) * Next(0.6f, 1.6f),
            Size = Next(0.05f, 0.095f),
            FlapRate = Next(4.2f, 6.2f),
            FlapAmp = Next(0.85f, 1.15f),
            Phase = Next(0f, MathF.Tau),
            Sheen = Next(0f, 1f),
        };

        double kind = _random.NextDouble();
        crow.ScatterDir = Vector3.Normalize(kind switch
        {
            < 0.3 => new Vector3(Next(-0.7f, 0.7f), Next(-0.15f, 0.55f), -1f),
            < 0.82 => new Vector3(side * Next(0.45f, 1f), Next(0.15f, 1f), Next(-0.35f, 0.45f)),
            _ => new Vector3(Next(-0.5f, 0.5f), Next(0f, 0.5f), 1f),
        });
        crow.ScatterAt = MathF.Max(Next(1.3f, 2.25f), crow.T0 + 0.32f);
        crow.ScatterSpeed = Next(0.3f, 0.8f);
        crow.ScatterAccel = Next(1.1f, 2.4f);

        // Every crow must have left the picture (or the depth of field) before the vanish ends.
        for (int attempt = 0; attempt < 10 && StillVisible(crow, ExitTime); attempt++)
        {
            crow.ScatterAccel *= 1.45f;
            crow.ScatterSpeed *= 1.2f;
        }
        return crow;
    }

    private Feather NewFeather()
    {
        var source = _crows[_random.Next(_crows.Length)];
        float release = MathF.Min(2.5f, MathF.Max(source.T0 + 0.08f, Next(0.4f, 2.4f)));
        var at = Position(source, release);
        var velocity = (Position(source, release + 0.01f) - Position(source, release - 0.01f)) / 0.02f;
        if (at.Z < 0.35f)
            at.Z = 0.35f + Next(0f, 0.4f);

        return new Feather
        {
            Origin = at + new Vector3(Next(-0.03f, 0.03f), Next(-0.03f, 0.03f), Next(-0.03f, 0.03f)),
            Velocity = velocity * 0.32f + new Vector3(Next(-0.15f, 0.15f), Next(-0.05f, 0.2f), Next(-0.1f, 0.1f)),
            Release = release,
            Terminal = Next(0.09f, 0.21f),
            Sway = Next(0.02f, 0.065f),
            FlutterRate = Next(4f, 8.5f),
            Phase = Next(0f, MathF.Tau),
            Yaw = Next(0f, MathF.Tau),
            Spin = Next(-3.5f, 3.5f),
            Tilt = Next(-0.4f, 0.4f),
            Roll = Next(-0.6f, 0.6f),
            Size = Next(0.03f, 0.058f),
        };
    }

    private static bool StillVisible(in Crow c, float t)
    {
        var p = Position(c, t);
        if (p.Z < NearPlane || p.Z > 3.3f) return false;
        if (!TryProject(p, out var s)) return false;
        float half = c.Size * Focal / p.Z;
        return s.X > -half && s.X < OutputFormat.Width + half && s.Y > -half && s.Y < OutputFormat.Height + half;
    }

    private static bool TryProject(Vector3 p, out Vector2 screen)
    {
        if (p.Z <= 0.01f)
        {
            screen = new Vector2(-10000, -10000);
            return false;
        }
        screen = new Vector2(Cx + Focal * p.X / p.Z, Cy - Focal * p.Y / p.Z);
        return true;
    }

    private static float[] SampleMask(Mat weights)
    {
        using var small = new Mat();
        Cv2.Resize(weights, small, new Size(MapWidth, MapHeight), 0, 0, InterpolationFlags.Area);
        var values = new float[MapWidth * MapHeight];
        using (var continuous = small.IsContinuous() ? small : small.Clone())
            Marshal.Copy(continuous.Data, values, 0, values.Length);
        return values;
    }

    private static (int Left, int Top, int Right, int Bottom) Measure(float[] mask, out List<int> inside, out float centroidX)
    {
        inside = [];
        int left = MapWidth, top = MapHeight, right = -1, bottom = -1;
        double sumX = 0;
        for (int y = 0; y < MapHeight; y++)
            for (int x = 0; x < MapWidth; x++)
            {
                if (mask[y * MapWidth + x] < 0.5f) continue;
                inside.Add(y * MapWidth + x);
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                sumX += x;
            }

        if (inside.Count < 30)
        {
            inside.Clear();
            centroidX = Cx;
            return (MapWidth * 3 / 10, MapHeight / 4, MapWidth * 7 / 10, MapHeight - 1);
        }

        centroidX = (float)(sumX / inside.Count) * MapScale + MapScale / 2f;
        return (left, top, right, bottom);
    }

    private List<int> DefaultSilhouette()
    {
        var cells = new List<int>();
        for (int y = MapHeight / 4; y < MapHeight; y++)
            for (int x = 0; x < MapWidth; x++)
            {
                float dx = (x - MapWidth / 2f) / (MapWidth * (y < MapHeight * 0.45f ? 0.07f : 0.2f));
                if (dx * dx < 1f)
                    cells.Add(y * MapWidth + x);
            }
        return cells;
    }

    private void BuildTimeMap((int Left, int Top, int Right, int Bottom) bounds)
    {
        var coarse = Noise(7, 5);
        var fine = Noise(16, 9);
        float height = MathF.Max(1, bounds.Bottom - bounds.Top);
        float minNoise = float.MaxValue, maxNoise = float.MinValue;
        var noise = new float[TimeMap.Length];
        for (int y = 0; y < MapHeight; y++)
            for (int x = 0; x < MapWidth; x++)
            {
                float u = x / (float)(MapWidth - 1), v = y / (float)(MapHeight - 1);
                float n = 0.7f * Sample(coarse, 7, 5, u, v) + 0.3f * Sample(fine, 16, 9, u, v);
                noise[y * MapWidth + x] = n;
                minNoise = MathF.Min(minNoise, n);
                maxNoise = MathF.Max(maxNoise, n);
            }

        for (int y = 0; y < MapHeight; y++)
        {
            // Bottom of the body first, the head last - like in the reference.
            float vertical = Math.Clamp((bounds.Bottom - y) / height, 0f, 1f);
            for (int x = 0; x < MapWidth; x++)
            {
                int i = y * MapWidth + x;
                float n = (noise[i] - minNoise) / MathF.Max(1e-4f, maxNoise - minNoise);
                float field = Math.Clamp(0.58f * vertical + 0.42f * n, 0f, 1f);
                TimeMap[i] = DissolveStart + field * DissolveSpread;
            }
        }
    }

    private float[] Noise(int w, int h)
    {
        var grid = new float[w * h];
        for (int i = 0; i < grid.Length; i++)
            grid[i] = (float)_random.NextDouble();
        return grid;
    }

    private static float Sample(float[] grid, int w, int h, float u, float v)
    {
        float x = u * (w - 1), y = v * (h - 1);
        int x0 = Math.Min((int)x, w - 2), y0 = Math.Min((int)y, h - 2);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        float a = grid[y0 * w + x0], b = grid[y0 * w + x0 + 1];
        float c = grid[(y0 + 1) * w + x0], d = grid[(y0 + 1) * w + x0 + 1];
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    private static Vector3 AverageColor(Mat scene)
    {
        var mean = Cv2.Mean(scene);
        return new Vector3((float)mean.Val0 / 255f, (float)mean.Val1 / 255f, (float)mean.Val2 / 255f);
    }

    private float Next(float min, float max) => min + (float)_random.NextDouble() * (max - min);

    private static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private struct Crow
    {
        public Vector3 Origin;
        public float AxisX;
        public float T0;
        public float R0;
        public float Theta0;
        public float RMax;
        public float RadiusTime;
        public float Omega;
        public float Rise;
        public Vector3 Burst;
        public Vector3 ScatterDir;
        public float ScatterAt;
        public float ScatterSpeed;
        public float ScatterAccel;
        public float Size;
        public float FlapRate;
        public float FlapAmp;
        public float Phase;
        public float Sheen;
    }

    private struct Feather
    {
        public Vector3 Origin;
        public Vector3 Velocity;
        public float Release;
        public float Terminal;
        public float Sway;
        public float FlutterRate;
        public float Phase;
        public float Yaw;
        public float Spin;
        public float Tilt;
        public float Roll;
        public float Size;
    }
}

internal static class CrowInstanceExtensions
{
    /// <summary>Orients a crow along its flight direction and banks it into turns.</summary>
    public static CrowInstance WithTransform(this CrowInstance instance, Vector3 position, Vector3 velocity, Vector3 acceleration, float scale)
    {
        var forward = velocity.LengthSquared() > 1e-6f ? Vector3.Normalize(velocity) : Vector3.UnitY;
        var upHint = MathF.Abs(forward.Y) > 0.97f ? Vector3.UnitZ : Vector3.UnitY;
        var right = Vector3.Normalize(Vector3.Cross(upHint, forward));
        var up = Vector3.Cross(forward, right);

        float bank = Math.Clamp(-0.11f * Vector3.Dot(acceleration, right), -1.0f, 1.0f);
        float cb = MathF.Cos(bank), sb = MathF.Sin(bank);
        var r = right * cb + up * sb;
        var u = up * cb - right * sb;

        instance.Row0 = new Vector4(r.X * scale, u.X * scale, forward.X * scale, position.X);
        instance.Row1 = new Vector4(r.Y * scale, u.Y * scale, forward.Y * scale, position.Y);
        instance.Row2 = new Vector4(r.Z * scale, u.Z * scale, forward.Z * scale, position.Z);
        return instance;
    }
}
