using System.Globalization;
using System.IO;

using OpenCvSharp;

using Vision.Desktop;
using Vision.Desktop.Gestures;

/// <summary>
/// Replays a clip in order through the real tracker + recognizer + hold logic (tracker state carried between
/// frames, 15 Hz sampling, simulated clock) and reports what fired and when. Frames are named
/// &lt;index&gt;.png at 30 fps; the labelled seal range is given by --range.
/// </summary>
internal static class SealTest
{
    public static void Run(string folder, (int A, int B) seal, Rect crop, string outFolder, double sensitivity = 0.5)
    {
        Directory.CreateDirectory(outFolder);
        if (Environment.GetEnvironmentVariable("SEAL_LIVE") == "1")
        {
            RunLive(folder, seal, crop);
            return;
        }
        using var tracker = new HandTracker(AppPaths.PalmModel, AppPaths.HandLandmarkModel) { AlwaysDetect = true };
        var recognizer = new HandSealRecognizer { Seal = SealKind.Tiger, Sensitivity = sensitivity };
        var hold = new SealHoldTracker();

        var files = Directory.EnumerateFiles(folder)
            .Select(f => (File: f, Ok: int.TryParse(Path.GetFileNameWithoutExtension(f), NumberStyles.Integer, CultureInfo.InvariantCulture, out int i), Index: i))
            .Where(f => f.Ok && f.Index <= seal.B + 25)
            .OrderBy(f => f.Index)
            .ToList();

        int sealSamples = 0, sealPosed = 0, otherSamples = 0, otherPosed = 0, otherWithHand = 0;
        var triggers = new List<int>();
        var misses = new List<int>();
        var falseFrames = new List<int>();
        var lastHandFrames = new List<string>();

        foreach (var (file, _, index) in files)
        {
            if (index % 2 != 0) continue; // 15 Hz from a 30 fps clip

            using var raw = Cv2.ImRead(file, ImreadModes.Color);
            using var region = crop.Width > 0 ? new Mat(raw, crop) : raw;
            using var image = new Mat();
            Cv2.Resize(region, image, new Size(1280, 720), 0, 0, InterpolationFlags.Cubic);

            var tracked = tracker.Process(image);
            var hands = tracker.Alternatives.Count == 0 ? tracked : [.. tracked, .. tracker.Alternatives];
            bool posed = recognizer.Matches(hands);
            bool isSeal = index >= seal.A && index <= seal.B;
            if (Environment.GetEnvironmentVariable("SEAL_VERBOSE") == "1" && index >= 40)
            {
                string detail = string.Join(" | ", hands.Select(h =>
                {
                    var f = HandSealRecognizer.Features.From(h);
                    return $"c={h.Confidence:F2} up={f.PalmUp:F0} palmW={f.PalmWidth:F2} idx {f.IndexLength:F2}/{f.IndexAngle:F0} mid {f.MiddleLength:F2}/{f.MiddleAngle:F0} rng {f.RingLength:F2}/{f.RingAngle:F0} pnk {f.PinkyLength:F2}/{f.PinkyAngle:F0} L={h.Size:F0}";
                }));
                Console.WriteLine($"f{index,3} {(isSeal ? "SEAL" : "    ")} posed={posed} hands={hands.Count} {detail}");
            }

            if (isSeal)
            {
                sealSamples++;
                if (posed) sealPosed++; else misses.Add(index);
            }
            else
            {
                otherSamples++;
                if (hands.Count > 0) otherWithHand++;
                if (posed) { otherPosed++; falseFrames.Add(index); }
            }

            if (hold.Update(posed, hands.Count > 0, index / 30.0, out _))
                triggers.Add(index);
        }

        Console.WriteLine($"Replayed {files.Count} frames ({sealSamples + otherSamples} samples at 15 Hz), sensitivity {sensitivity:F2}.");
        Console.WriteLine($"Seal frames {seal.A}-{seal.B}: posed in {sealPosed}/{sealSamples} samples; missed: [{string.Join(", ", misses)}]");
        Console.WriteLine($"Other frames: {otherWithHand}/{otherSamples} samples had a hand; {otherPosed} were wrongly recognised as the seal: [{string.Join(", ", falseFrames)}]");
        Console.WriteLine($"Triggers fired at frames: [{string.Join(", ", triggers)}]  (expected: exactly one, inside {seal.A}-{seal.B + 12})");
    }

    /// <summary>
    /// Real-time replay through <see cref="SealDetectionService"/> exactly as the pipeline uses it: frames are
    /// offered at 30 fps on this (the "video") thread while the detector runs on its own thread with the wall
    /// clock. Also measures how long Offer blocks the video thread.
    /// </summary>
    private static void RunLive(string folder, (int A, int B) seal, Rect crop)
    {
        var frames = new List<byte[]>();
        foreach (var file in Directory.EnumerateFiles(folder)
                     .Select(f => (File: f, Ok: int.TryParse(Path.GetFileNameWithoutExtension(f), out int i), Index: i))
                     .Where(f => f.Ok && f.Index <= seal.B + 25).OrderBy(f => f.Index).Select(f => f.File))
        {
            using var raw = Cv2.ImRead(file, ImreadModes.Color);
            using var region = crop.Width > 0 ? new Mat(raw, crop) : raw;
            using var image = new Mat();
            Cv2.Resize(region, image, new Size(1280, 720), 0, 0, InterpolationFlags.Cubic);
            var bytes = new byte[1280 * 720 * 3];
            System.Runtime.InteropServices.Marshal.Copy(image.Data, bytes, 0, bytes.Length);
            frames.Add(bytes);
        }

        using var service = new SealDetectionService(AppPaths.PalmModel, AppPaths.HandLandmarkModel)
        {
            Seal = SealKind.Tiger,
            Enabled = true,
        };
        int current = 0;
        var fired = new List<int>();
        service.Triggered += () => fired.Add(Volatile.Read(ref current));
        int maxProgressFrame = -1; double maxProgress = 0;
        service.ProgressChanged += p => { if (p.Held01 > maxProgress) { maxProgress = p.Held01; maxProgressFrame = Volatile.Read(ref current); } };
        service.Start();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        double worstOfferMs = 0, totalOfferMs = 0;
        for (int i = 0; i < frames.Count; i++)
        {
            Volatile.Write(ref current, i);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            service.Offer(frames[i], 1280, 720);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            totalOfferMs += ms; worstOfferMs = Math.Max(worstOfferMs, ms);

            // Pace to 30 fps.
            while (clock.Elapsed.TotalSeconds < (i + 1) / 30.0) Thread.Sleep(1);
        }
        Thread.Sleep(600); // let the last sample finish

        Console.WriteLine($"Live replay of {frames.Count} frames at 30 fps (seal frames {seal.A}-{seal.B}).");
        Console.WriteLine($"Offer() on the video thread: avg {totalOfferMs / frames.Count:F2} ms, worst {worstOfferMs:F2} ms");
        Console.WriteLine($"Peak hold progress {maxProgress:F2} at frame {maxProgressFrame}");
        Console.WriteLine($"Triggered {fired.Count}x at frames: [{string.Join(", ", fired)}]  (expected: exactly one, inside {seal.A}-{seal.B + 15})");
    }
}
