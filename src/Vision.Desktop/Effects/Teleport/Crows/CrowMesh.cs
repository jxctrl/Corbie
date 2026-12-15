using System.Numerics;
using System.Runtime.InteropServices;

namespace Vision.Desktop.Effects.Teleport.Crows;

/// <summary>
/// One vertex of the procedural crow. Wing vertices are stored for the right wing in "canonical"
/// coordinates; the vertex shader mirrors them with <see cref="Side"/> after bending the joints.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct CrowVertex(Vector3 position, Vector3 normal, float side, float outer, float span, float part)
{
    public Vector3 Position = position;
    public Vector3 Normal = normal;
    /// <summary>-1 left wing, +1 right wing, 0 body/tail/feather.</summary>
    public float Side = side;
    /// <summary>How strongly the vertex follows the wrist joint (0 arm, 1 hand).</summary>
    public float Outer = outer;
    /// <summary>0 at the shoulder, 1 at the wing tip (used for folding).</summary>
    public float Span = span;
    /// <summary>0 body, 1 wing, 2 tail, 3 beak, 4 loose feather.</summary>
    public float Part = part;

    public const int Stride = 40;
}

public sealed class MeshData(CrowVertex[] vertices, ushort[] indices)
{
    public CrowVertex[] Vertices { get; } = vertices;
    public ushort[] Indices { get; } = indices;
}

/// <summary>
/// Builds a low-poly but anatomically shaped crow: heavy body, raised head, thick slightly hooked
/// beak, rounded tail fan and long wings with separated primary feathers ("fingers").
/// Model space: X right wing, Y up, Z forward (towards the beak). Wingspan ≈ 2 units.
/// </summary>
public static class CrowMesh
{
    // z, half-width, half-height, centre-y
    private static readonly (float Z, float Rx, float Ry, float Cy)[] BodyRings =
    [
        (-0.31f, 0.018f, 0.016f, 0.006f),
        (-0.25f, 0.050f, 0.044f, 0.000f),
        (-0.16f, 0.080f, 0.072f, -0.006f),
        (-0.05f, 0.098f, 0.090f, -0.010f),
        (0.05f, 0.101f, 0.095f, -0.006f),
        (0.13f, 0.088f, 0.086f, 0.004f),
        (0.19f, 0.068f, 0.072f, 0.018f),
        (0.24f, 0.064f, 0.071f, 0.031f),
        (0.29f, 0.069f, 0.073f, 0.037f),
        (0.335f, 0.058f, 0.062f, 0.033f),
        (0.365f, 0.040f, 0.044f, 0.026f),
        (0.40f, 0.030f, 0.034f, 0.020f),
        (0.44f, 0.019f, 0.022f, 0.012f),
        (0.475f, 0.009f, 0.011f, 0.002f),
        (0.50f, 0.002f, 0.003f, -0.008f),
    ];

    // Tips of the primaries (x, z) from leading to trailing edge, in the canonical right wing.
    private static readonly (float X, float Z)[] PrimaryTips =
    [
        (1.00f, 0.045f), (1.04f, -0.015f), (1.03f, -0.075f), (0.98f, -0.135f), (0.91f, -0.185f), (0.83f, -0.215f),
    ];

    private const float Shoulder = 0.06f;
    private const float Wrist = 0.56f;
    private const float WingTip = 1.04f;

    public static MeshData BuildCrow(bool highDetail)
    {
        var builder = new Builder();
        int segments = highDetail ? 14 : 7;
        var rings = highDetail ? BodyRings : BodyRings.Where((_, i) => i % 2 == 0 || i == BodyRings.Length - 1).ToArray();
        AddBody(builder, rings, segments);
        AddTail(builder, highDetail ? 6 : 3, highDetail ? 7 : 3);
        AddWing(builder, +1, highDetail);
        AddWing(builder, -1, highDetail);
        return builder.ToMesh();
    }

    public static MeshData BuildFeather()
    {
        var builder = new Builder();
        const int rows = 9;
        int[,] grid = new int[rows, 3];
        for (int r = 0; r < rows; r++)
        {
            float t = r / (float)(rows - 1);
            float z = -0.5f + t;
            float width = t < 0.12f ? 0.012f : 0.11f * MathF.Pow(MathF.Sin(MathF.PI * Math.Clamp((t - 0.08f) / 0.95f, 0f, 1f)), 0.55f) + 0.006f;
            float y = 0.07f * t * t;
            var normal = Vector3.Normalize(new Vector3(0, 1, -0.14f * t));
            grid[r, 0] = builder.Add(new Vector3(-width * 0.62f, y - 0.008f, z), normal, 0, 0, 0, 4);
            grid[r, 1] = builder.Add(new Vector3(0, y + 0.006f, z), normal, 0, 0, 0, 4);
            grid[r, 2] = builder.Add(new Vector3(width, y - 0.01f, z), normal, 0, 0, 0, 4);
        }
        for (int r = 0; r < rows - 1; r++)
            for (int c = 0; c < 2; c++)
                builder.Quad(grid[r, c], grid[r, c + 1], grid[r + 1, c + 1], grid[r + 1, c]);
        return builder.ToMesh();
    }

    private static void AddBody(Builder b, (float Z, float Rx, float Ry, float Cy)[] rings, int segments)
    {
        var ringStart = new int[rings.Length];
        for (int r = 0; r < rings.Length; r++)
        {
            var (z, rx, ry, cy) = rings[r];
            float slope = 0;
            if (r > 0 && r < rings.Length - 1)
            {
                float dr = (rings[r + 1].Rx + rings[r + 1].Ry - rings[r - 1].Rx - rings[r - 1].Ry) * 0.5f;
                slope = -dr / (rings[r + 1].Z - rings[r - 1].Z);
            }

            float part = z > 0.355f ? 3 : 0;
            ringStart[r] = b.Count;
            for (int s = 0; s < segments; s++)
            {
                float a = MathF.Tau * s / segments;
                float ca = MathF.Cos(a), sa = MathF.Sin(a);
                // Belly a little flatter than the back.
                float ryLocal = sa < 0 ? ry * 0.9f : ry;
                float fat = z > 0.2f ? 1.12f : 1.22f;
                var position = new Vector3(rx * fat * ca, cy + ryLocal * fat * sa, z);
                var normal = Vector3.Normalize(new Vector3(ca / MathF.Max(rx, 0.001f), sa / MathF.Max(ryLocal, 0.001f), slope * 12f));
                b.Add(position, normal, 0, 0, 0, part);
            }
        }

        for (int r = 0; r < rings.Length - 1; r++)
            for (int s = 0; s < segments; s++)
            {
                int s1 = (s + 1) % segments;
                b.Quad(ringStart[r] + s, ringStart[r] + s1, ringStart[r + 1] + s1, ringStart[r + 1] + s);
            }

        int tailCap = b.Add(new Vector3(0, rings[0].Cy, rings[0].Z - 0.01f), -Vector3.UnitZ, 0, 0, 0, 0);
        int beakCap = b.Add(new Vector3(0, rings[^1].Cy - 0.004f, rings[^1].Z + 0.008f), Vector3.UnitZ, 0, 0, 0, 3);
        for (int s = 0; s < segments; s++)
        {
            int s1 = (s + 1) % segments;
            b.Triangle(tailCap, ringStart[0] + s1, ringStart[0] + s);
            b.Triangle(beakCap, ringStart[^1] + s, ringStart[^1] + s1);
        }
    }

    private static void AddTail(Builder b, int rows, int columns)
    {
        // Rounded, slightly wedge-shaped fan under the rump.
        var grid = new int[rows + 1, columns + 1];
        for (int r = 0; r <= rows; r++)
        {
            float t = r / (float)rows;
            for (int c = 0; c <= columns; c++)
            {
                float u = c / (float)columns * 2f - 1f;
                float half = 0.045f + 0.115f * t;
                float x = u * half;
                float zEnd = -0.64f + 0.05f * u * u;
                float z = -0.22f + (zEnd + 0.22f) * t;
                float y = -0.01f + 0.012f * (1 - u * u) - 0.02f * t;
                var normal = Vector3.Normalize(new Vector3(-0.05f * u, 1, 0.08f));
                grid[r, c] = b.Add(new Vector3(x, y, z), normal, 0, 0, 0, 2);
            }
        }
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < columns; c++)
                b.Quad(grid[r, c], grid[r, c + 1], grid[r + 1, c + 1], grid[r + 1, c]);
    }

    private static float OuterWeight(float x) => SmoothStep(Wrist - 0.07f, Wrist + 0.06f, x);

    private static float SpanOf(float x) => Math.Clamp((x - Shoulder) / (WingTip - Shoulder), 0f, 1f);

    private static void AddWing(Builder b, float side, bool highDetail)
    {
        // Inner wing (arm + base of the hand): grid over span and chord with a scalloped trailing edge.
        int columns = highDetail ? 12 : 5;
        int rows = highDetail ? 4 : 2;
        const float innerEnd = 0.63f;
        var grid = new int[rows + 1, columns + 1];
        for (int c = 0; c <= columns; c++)
        {
            float s = c / (float)columns;
            float x = Shoulder + (innerEnd - Shoulder) * s;
            float lead = 0.105f + 0.045f * MathF.Sin(MathF.PI * MathF.Min(1f, s * 1.15f)) - 0.02f * s;
            float trail = -0.10f - 0.105f * SmoothStep(0f, 0.45f, s) + 0.035f * SmoothStep(0.75f, 1f, s);
            if (highDetail)
                trail -= 0.016f * MathF.Abs(MathF.Sin(MathF.PI * (x - Shoulder) / 0.055f));

            for (int r = 0; r <= rows; r++)
            {
                float t = r / (float)rows;
                float z = lead + (trail - lead) * t;
                float camber = 0.028f * MathF.Sin(MathF.PI * MathF.Min(1f, t * 1.25f)) * (1f - 0.5f * s);
                float y = 0.018f + camber;
                float slope = 0.028f * MathF.PI * MathF.Cos(MathF.PI * t) / MathF.Max(0.05f, lead - trail);
                var normal = Vector3.Normalize(new Vector3(0, 1, -slope));
                grid[r, c] = b.Add(new Vector3(x, y, z), normal, side, OuterWeight(x), SpanOf(x), 1);
            }
        }
        for (int c = 0; c < columns; c++)
            for (int r = 0; r < rows; r++)
                b.Quad(grid[r, c], grid[r, c + 1], grid[r + 1, c + 1], grid[r + 1, c]);

        // Primaries: separate tapered feathers fanning out from the hand, slightly curled upwards.
        var tips = highDetail ? PrimaryTips : PrimaryTips.Where((_, i) => i % 2 == 0 || i == PrimaryTips.Length - 1).ToArray();
        int segments = highDetail ? 6 : 2;
        for (int k = 0; k < tips.Length; k++)
        {
            float f = k / (float)(tips.Length - 1);
            var root = new Vector2(Wrist + 0.035f * f, 0.085f - 0.25f * f);
            var tip = new Vector2(tips[k].X, tips[k].Z);
            var axis = tip - root;
            float length = axis.Length();
            var dir = axis / length;
            var across = new Vector2(dir.Y, -dir.X);
            float rootWidth = highDetail ? 0.05f : 0.08f;
            var feather = new int[segments + 1, 3];
            for (int s = 0; s <= segments; s++)
            {
                float t = s / (float)segments;
                float width = rootWidth * (1f - 0.55f * t) * (t > 0.85f ? MathF.Sqrt(MathF.Max(0f, (1f - t) / 0.15f)) * 0.9f + 0.1f : 1f);
                var centre = root + axis * t;
                float y = 0.02f + 0.045f * t * t;
                for (int e = 0; e < 3; e++)
                {
                    float o = (e - 1) * width;
                    var p = centre + across * o;
                    float ridge = e == 1 ? 0.004f : -0.002f;
                    var normal = Vector3.Normalize(new Vector3(-across.X * (e - 1) * 0.25f, 1, -across.Y * (e - 1) * 0.25f - 0.1f * t));
                    feather[s, e] = b.Add(new Vector3(p.X, y + ridge, p.Y), normal, side, OuterWeight(p.X), SpanOf(p.X), 1);
                }
            }
            for (int s = 0; s < segments; s++)
                for (int e = 0; e < 2; e++)
                    b.Quad(feather[s, e], feather[s, e + 1], feather[s + 1, e + 1], feather[s + 1, e]);
        }
    }

    private static float SmoothStep(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private sealed class Builder
    {
        private readonly List<CrowVertex> _vertices = [];
        private readonly List<ushort> _indices = [];

        public int Count => _vertices.Count;

        public int Add(Vector3 position, Vector3 normal, float side, float outer, float span, float part)
        {
            _vertices.Add(new CrowVertex(position, normal, side, outer, span, part));
            return _vertices.Count - 1;
        }

        public void Triangle(int a, int b, int c)
        {
            _indices.Add((ushort)a);
            _indices.Add((ushort)b);
            _indices.Add((ushort)c);
        }

        public void Quad(int a, int b, int c, int d)
        {
            Triangle(a, b, c);
            Triangle(a, c, d);
        }

        public MeshData ToMesh() => new(_vertices.ToArray(), _indices.ToArray());
    }
}
