using OpenCvSharp;

namespace Vision.Desktop.Effects.Concealment;

/// <summary>
/// Push-pull interpolation: averages known pixels down an image pyramid and pulls the result back up into
/// the gaps. Gives a smooth, seam-free estimate of unknown values from their surroundings.
/// </summary>
internal static class PushPull
{
    /// <summary>
    /// Returns a 3-channel float image equal to <paramref name="values"/> where <paramref name="known8"/>
    /// is set and smoothly interpolated everywhere else.
    /// </summary>
    public static Mat Interpolate(Mat values, Mat known8)
    {
        using var weight = new Mat();
        known8.ConvertTo(weight, MatType.CV_32FC1, 1.0 / 255);
        using var weight3 = new Mat();
        Cv2.Merge([weight, weight, weight], weight3);
        var premultiplied = new Mat();
        Cv2.Multiply(values, weight3, premultiplied);

        var colors = new List<Mat> { premultiplied };
        var weights = new List<Mat> { weight.Clone() };
        var levelSize = premultiplied.Size();
        while (levelSize.Width > 4 && levelSize.Height > 4)
        {
            var c = new Mat();
            var w = new Mat();
            var size = new Size((levelSize.Width + 1) / 2, (levelSize.Height + 1) / 2);
            levelSize = size;
            Cv2.Resize(colors[^1], c, size, 0, 0, InterpolationFlags.Area);
            Cv2.Resize(weights[^1], w, size, 0, 0, InterpolationFlags.Area);
            colors.Add(c);
            weights.Add(w);
        }

        var filled = Normalize(colors[^1], weights[^1]);
        for (int level = colors.Count - 2; level >= 0; level--)
        {
            using var up = new Mat();
            Cv2.Resize(filled, up, colors[level].Size(), 0, 0, InterpolationFlags.Linear);
            using var own = Normalize(colors[level], weights[level]);
            using var alpha = new Mat();
            weights[level].ConvertTo(alpha, MatType.CV_32FC1, 4.0);
            Cv2.Min(alpha, 1.0, alpha);
            using var alpha3 = new Mat();
            Cv2.Merge([alpha, alpha, alpha], alpha3);
            using var inverse3 = new Mat();
            alpha3.ConvertTo(inverse3, MatType.CV_32FC3, -1.0, 1.0);
            var next = new Mat();
            Cv2.Multiply(own, alpha3, next);
            using var rest = new Mat();
            Cv2.Multiply(up, inverse3, rest);
            Cv2.Add(next, rest, next);
            filled.Dispose();
            filled = next;
        }

        foreach (var m in colors) m.Dispose();
        foreach (var m in weights) m.Dispose();
        return filled;
    }

    private static Mat Normalize(Mat premultiplied, Mat weight)
    {
        using var safe = new Mat();
        Cv2.Max(weight, 1e-4, safe);
        using var safe3 = new Mat();
        Cv2.Merge([safe, safe, safe], safe3);
        var result = new Mat();
        Cv2.Divide(premultiplied, safe3, result);
        return result;
    }
}
