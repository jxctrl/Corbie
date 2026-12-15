using System.IO;
using System.Numerics;

using OpenCvSharp;

using Vision.Desktop.Effects.Teleport.Crows;
using Vision.Desktop.Video;

/// <summary>
/// Renders a grid of large crows (several orientations x wing-beat phases) without motion blur on a
/// light background, to check the model and the flap animation by eye.
/// </summary>
internal static class Gallery
{
    public static void Render(string outputFolder, float scale)
    {
        Directory.CreateDirectory(outputFolder);
        using var renderer = CrowSwarmRenderer.TryCreate(out var error) ?? throw new InvalidOperationException(error);
        using var scene = new Mat(OutputFormat.Height, OutputFormat.Width, MatType.CV_8UC3, new Scalar(205, 212, 218));
        using var person = scene.Clone();
        using var mask = new Mat(OutputFormat.Height, OutputFormat.Width, MatType.CV_8UC1, Scalar.All(0));
        var timeMap = new float[CrowFlock.MapWidth * CrowFlock.MapHeight];
        Array.Fill(timeMap, 100f);
        renderer.UploadTimeMap(timeMap);

        // (forward, up) pairs: side, top-down, front, back, three-quarter.
        (Vector3 F, Vector3 U)[] views =
        [
            (new(1, 0, 0), new(0, 1, 0)),
            (new(1, 0, 0), new(0, 0.3f, -1)),
            (new(0, 0.05f, -1), new(0, 1, 0)),
            (new(0, 0.2f, 1), new(0, 1, 0)),
            (new(0.7f, 0.25f, -0.6f), new(0, 1, 0)),
            (new(-0.6f, 0.5f, 0.6f), new(0, 1, 0)),
        ];
        float[] phases = [0f, 1.57f, 3.14f, 4.71f];

        const float depth = 1.6f;
        var instances = new List<CrowInstance>();
        for (int r = 0; r < phases.Length; r++)
            for (int c = 0; c < views.Length; c++)
            {
                float sx = (c + 0.5f) / views.Length * OutputFormat.Width;
                float sy = (r + 0.5f) / phases.Length * OutputFormat.Height;
                var position = new Vector3((sx - OutputFormat.Width / 2f) * depth / CrowFlock.Focal,
                    -(sy - OutputFormat.Height / 2f) * depth / CrowFlock.Focal, depth);
                var f = Vector3.Normalize(views[c].F);
                var right = Vector3.Normalize(Vector3.Cross(views[c].U, f));
                var up = Vector3.Cross(f, right);
                instances.Add(new CrowInstance
                {
                    Row0 = new Vector4(right.X * scale, up.X * scale, f.X * scale, position.X),
                    Row1 = new Vector4(right.Y * scale, up.Y * scale, f.Y * scale, position.Y),
                    Row2 = new Vector4(right.Z * scale, up.Z * scale, f.Z * scale, position.Z),
                    Anim = new Vector4(phases[r], 0.85f, 0, 1),
                    Extra = new Vector4(c * 0.17f, 0.03f, 0, 0),
                });
            }

        var constants = new CrowFrameConstants
        {
            Proj = new Vector4(2f * CrowFlock.Focal / OutputFormat.Width, 2f * CrowFlock.Focal / OutputFormat.Height, CrowFlock.NearPlane, CrowFlock.PersonDepth),
            Timing = new Vector4(0, CrowFlock.Duration, 0, 0),
            Light = new Vector4(Vector3.Normalize(new Vector3(-0.35f, 0.8f, -0.5f)), 0.9f),
            Scene = new Vector4(0.82f, 0.8f, 0.78f, 0),
            Screen = new Vector4(OutputFormat.Width, OutputFormat.Height, 1f / OutputFormat.Width, 1f / OutputFormat.Height),
            Dissolve = new Vector4(0.07f, 0.42f, 0, 0.14f),
        };

        using var output = scene.Clone();
        renderer.Render(output, person, mask, constants, instances, [], []);
        Cv2.ImWrite(Path.Combine(outputFolder, "gallery.png"), output);

        // Low LOD for comparison.
        using var low = scene.Clone();
        renderer.Render(low, person, mask, constants, [], instances, []);
        Cv2.ImWrite(Path.Combine(outputFolder, "gallery-low.png"), low);
        Console.WriteLine("Gallery written to " + outputFolder);
    }

    /// <summary>
    /// Renders single large crows (every view x wing phase of the gallery) twice, on white and on black, so that a
    /// transparent picture can be recovered from the pair (difference matting). Used to make the application icon.
    /// </summary>
    public static void RenderIcon(string outputFolder, float scale)
    {
        Directory.CreateDirectory(outputFolder);
        using var renderer = CrowSwarmRenderer.TryCreate(out var error) ?? throw new InvalidOperationException(error);
        var timeMap = new float[CrowFlock.MapWidth * CrowFlock.MapHeight];
        Array.Fill(timeMap, 100f);
        renderer.UploadTimeMap(timeMap);

        (Vector3 F, Vector3 U)[] views =
        [
            (new(1, 0, 0), new(0, 1, 0)),
            (new(1, 0, 0), new(0, 0.3f, -1)),
            (new(0, 0.05f, -1), new(0, 1, 0)),
            (new(0, 0.2f, 1), new(0, 1, 0)),
            (new(0.7f, 0.25f, -0.6f), new(0, 1, 0)),
            (new(-0.6f, 0.5f, 0.6f), new(0, 1, 0)),
        ];
        float[] phases = [0f, 0.8f, 1.57f, 2.4f, 3.14f, 4.71f];

        var constants = new CrowFrameConstants
        {
            Proj = new Vector4(2f * CrowFlock.Focal / OutputFormat.Width, 2f * CrowFlock.Focal / OutputFormat.Height, CrowFlock.NearPlane, CrowFlock.PersonDepth),
            Timing = new Vector4(0, CrowFlock.Duration, 0, 0),
            Light = new Vector4(Vector3.Normalize(new Vector3(-0.35f, 0.8f, -0.5f)), 0.9f),
            Scene = new Vector4(0.82f, 0.8f, 0.78f, 0),
            Screen = new Vector4(OutputFormat.Width, OutputFormat.Height, 1f / OutputFormat.Width, 1f / OutputFormat.Height),
            Dissolve = new Vector4(0.07f, 0.42f, 0, 0.14f),
        };

        const float depth = 1.6f;
        for (int v = 0; v < views.Length; v++)
            for (int p = 0; p < phases.Length; p++)
            {
                var f = Vector3.Normalize(views[v].F);
                var right = Vector3.Normalize(Vector3.Cross(views[v].U, f));
                var up = Vector3.Cross(f, right);
                var instance = new CrowInstance
                {
                    Row0 = new Vector4(right.X * scale, up.X * scale, f.X * scale, 0),
                    Row1 = new Vector4(right.Y * scale, up.Y * scale, f.Y * scale, -0.3f),   // a little below the centre: a raised wing must not leave the picture
                    Row2 = new Vector4(right.Z * scale, up.Z * scale, f.Z * scale, depth),
                    Anim = new Vector4(phases[p], 0.85f, 0, 1),
                    Extra = new Vector4(v * 0.17f, 0.03f, 0, 0),
                };
                foreach (var (name, level) in new[] { ("white", 255.0), ("black", 0.0) })
                {
                    using var scene = new Mat(OutputFormat.Height, OutputFormat.Width, MatType.CV_8UC3, Scalar.All(level));
                    using var person = scene.Clone();
                    using var mask = new Mat(OutputFormat.Height, OutputFormat.Width, MatType.CV_8UC1, Scalar.All(0));
                    using var output = scene.Clone();
                    renderer.Render(output, person, mask, constants, [instance], [], []);
                    Cv2.ImWrite(Path.Combine(outputFolder, $"crow-v{v}-p{p}-{name}.png"), output);
                }
            }
        Console.WriteLine("Icon renders written to " + outputFolder);
    }
}
