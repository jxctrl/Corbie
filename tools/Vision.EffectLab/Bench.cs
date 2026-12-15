using System.Diagnostics;

using OpenCvSharp;

using Vision.Desktop.Effects.Concealment;
using Vision.Desktop.Video;

/// <summary>Micro-benchmark of the clean-plate concealment on a still frame (used as its own plate) and a moving mask.</summary>
internal static class Bench
{
    public static void Room(string framePath)
    {
        using var frame = new Mat();
        using (var raw = Cv2.ImRead(framePath))
            ImageFit.Cover(raw, frame, OutputFormat.Width, OutputFormat.Height);

        using var concealment = new PlateConcealment();
        var plateFrames = Enumerable.Range(0, 5).Select(_ => frame.Clone()).ToList();
        using (var plate = RoomPlate.Build(plateFrames, "bench", new PlateOrientation(false, 0), 1))
            concealment.SetPlate(plate);
        foreach (var f in plateFrames) f.Dispose();

        using var mask = new Mat(OutputFormat.Height, OutputFormat.Width, MatType.CV_32FC1, Scalar.All(0));
        using var scene = new Mat();
        Console.WriteLine($"OpenCV threads {Cv2.GetNumThreads()}  optimized {Cv2.UseOptimized()}");

        var render = new List<double>();
        for (int i = 0; i < 240; i++)
        {
            mask.SetTo(Scalar.All(0));
            Cv2.Ellipse(mask, new Point(640 + (int)(120 * Math.Sin(i * 0.05)), 520), new Size(230, 330), 0, 0, 360, Scalar.All(1), -1);
            var started = Stopwatch.GetTimestamp();
            concealment.Render(frame, mask, scene, true);
            double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (i >= 20) render.Add(ms);
        }
        Console.WriteLine($"Render avg {render.Average():F2} ms max {render.Max():F2}");
    }
}
