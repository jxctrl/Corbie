using OpenCvSharp;

namespace Vision.Desktop.Tests;

/// <summary>A made-up room and person for testing the clean-plate replacement without a camera.</summary>
internal static class SyntheticRoom
{
    public const int W = 1280, H = 720;

    /// <summary>A textured, noise-free 1280x720 room (wallpaper-like pattern, gradient, a picture frame and a shelf).</summary>
    public static Mat Room()
    {
        var room = new Mat(H, W, MatType.CV_8UC3);
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                double pattern = 28 * Math.Sin(x / 23.0) * Math.Cos(y / 31.0) + 14 * Math.Sin((x + y) / 11.0);
                double wall = 150 + 40 * (y / (double)H) - 25 * (x / (double)W);
                byte b = Clamp(wall + pattern - 12), g = Clamp(wall + pattern), r = Clamp(wall + pattern + 14);
                room.Set(y, x, new Vec3b(b, g, r));
            }
        }

        Cv2.Rectangle(room, new Rect(120, 90, 220, 150), new Scalar(60, 90, 160), -1);
        Cv2.Rectangle(room, new Rect(150, 120, 160, 90), new Scalar(200, 210, 170), -1);
        Cv2.Rectangle(room, new Rect(880, 380, 300, 40), new Scalar(40, 60, 90), -1);
        Cv2.Circle(room, new Point(1000, 200), 60, new Scalar(80, 150, 90), -1);
        return room;
    }

    private static byte Clamp(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);

    /// <summary>Adds Gaussian sensor noise (sigma in grey levels), a different draw for every seed.</summary>
    public static Mat Noisy(Mat clean, double sigma, ulong seed)
    {
        var result = clean.Clone();
        if (sigma <= 0) return result;

        // Box-Muller from a seeded generator: deterministic, and a different draw for every seed.
        var random = new Random(unchecked((int)seed));
        var buffer = new byte[checked(clean.Rows * clean.Cols * 3)];
        System.Runtime.InteropServices.Marshal.Copy(clean.Data, buffer, 0, buffer.Length);
        for (int i = 0; i < buffer.Length; i += 2)
        {
            double u1 = 1.0 - random.NextDouble(), u2 = random.NextDouble();
            double radius = sigma * Math.Sqrt(-2.0 * Math.Log(u1));
            buffer[i] = (byte)Math.Clamp((int)Math.Round(buffer[i] + radius * Math.Cos(2 * Math.PI * u2)), 0, 255);
            if (i + 1 < buffer.Length)
                buffer[i + 1] = (byte)Math.Clamp((int)Math.Round(buffer[i + 1] + radius * Math.Sin(2 * Math.PI * u2)), 0, 255);
        }
        System.Runtime.InteropServices.Marshal.Copy(buffer, 0, result.Data, buffer.Length);
        return result;
    }

    /// <summary>Light changed since the plate was recorded: live = room * gain + offset.</summary>
    public static Mat Lit(Mat room, double gain, double offset)
    {
        var result = new Mat();
        room.ConvertTo(result, MatType.CV_8UC3, gain, offset);
        return result;
    }

    /// <summary>
    /// A person (head, hair, dark torso, one raised arm) drawn into <paramref name="frame"/> with a soft shadow on the wall to
    /// their right. Returns the matte (0..1). <paramref name="matteShrink"/> makes the matte smaller than the body by that
    /// many pixels all round, like a matting model that misses hair and sleeves.
    /// </summary>
    public static Mat DrawPerson(Mat frame, int centerX, int matteShrink = 0)
    {
        using var shadow = new Mat(frame.Size(), MatType.CV_32FC1, Scalar.All(0));
        Cv2.Ellipse(shadow, new RotatedRect(new Point2f(centerX + 170, 500), new Size2f(190, 560), 8), Scalar.All(1), -1);
        Cv2.GaussianBlur(shadow, shadow, new Size(0, 0), 28);
        using var darker = new Mat();
        Cv2.Multiply(shadow, Scalar.All(0.28), darker);
        using var shadowShade = new Mat();
        Cv2.Subtract(Scalar.All(1), darker, shadowShade);
        using var f = new Mat();
        frame.ConvertTo(f, MatType.CV_32FC3);
        using var s3 = new Mat();
        Cv2.Merge([shadowShade, shadowShade, shadowShade], s3);
        Cv2.Multiply(f, s3, f);
        f.ConvertTo(frame, MatType.CV_8UC3);

        var matte = new Mat(frame.Size(), MatType.CV_32FC1, Scalar.All(0));
        void Body(Mat target, Scalar? color, int shrink)
        {
            Cv2.Ellipse(target, new Point(centerX, 230), new Size(70 - shrink, 90 - shrink), 0, 0, 360, color ?? Scalar.All(1), -1);
            Cv2.Rectangle(target, new Rect(centerX - 140 + shrink, 320 + shrink, 280 - 2 * shrink, 400 - 2 * shrink), color ?? Scalar.All(1), -1);
            Cv2.Line(target, new Point(centerX + 120, 360), new Point(centerX + 260, 190), color ?? Scalar.All(1), 60 - 2 * shrink);
        }

        Body(frame, null, 0);
        // paint the real person with colours: skin head, dark hair cap, dark shirt, skin hand at the end of the raised arm
        Cv2.Ellipse(frame, new Point(centerX, 230), new Size(70, 90), 0, 0, 360, new Scalar(140, 170, 215), -1);
        Cv2.Ellipse(frame, new Point(centerX, 170), new Size(72, 50), 0, 180, 360, new Scalar(25, 25, 30), -1);
        Cv2.Rectangle(frame, new Rect(centerX - 140, 320, 280, 400), new Scalar(35, 30, 30), -1);
        Cv2.Line(frame, new Point(centerX + 120, 360), new Point(centerX + 260, 190), new Scalar(35, 30, 30), 60);
        Cv2.Circle(frame, new Point(centerX + 262, 186), 36, new Scalar(140, 170, 215), -1);

        Body(matte, null, matteShrink);
        Cv2.Circle(matte, new Point(centerX + 262, 186), 36 - matteShrink, Scalar.All(1), -1);
        Cv2.GaussianBlur(matte, matte, new Size(0, 0), 2);
        return matte;
    }

    public static Rect PersonBounds(int centerX) => new(Math.Max(0, centerX - 150), 130, Math.Min(W - Math.Max(0, centerX - 150), 520), 590);

    /// <summary>Error between two pictures inside <paramref name="roi"/>: mean, 99th percentile and the share of pixels above 20 grey levels (max over channels).</summary>
    public static (double Mean, double P99, double Above20) Error(Mat a, Mat b, Rect roi)
    {
        using var diff = new Mat();
        Cv2.Absdiff(new Mat(a, roi), new Mat(b, roi), diff);
        var channels = Cv2.Split(diff);
        using var max = new Mat();
        Cv2.Max(channels[0], channels[1], max);
        Cv2.Max(max, channels[2], max);
        foreach (var c in channels) c.Dispose();

        var histogram = new int[256];
        double sum = 0;
        for (int y = 0; y < max.Rows; y++)
        {
            for (int x = 0; x < max.Cols; x++)
            {
                byte v = max.At<byte>(y, x);
                histogram[v]++;
                sum += v;
            }
        }

        long total = (long)max.Rows * max.Cols, running = 0;
        int p99 = 255;
        for (int i = 0; i < 256; i++)
        {
            running += histogram[i];
            if (running >= total * 0.99) { p99 = i; break; }
        }

        long above = 0;
        for (int i = 21; i < 256; i++) above += histogram[i];
        return (sum / total, p99, above / (double)total);
    }
}
