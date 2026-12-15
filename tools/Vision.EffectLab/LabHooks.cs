using OpenCvSharp;

using Vision.Desktop.Effects;
using Vision.Desktop.Effects.Concealment;
using Vision.Desktop.Effects.Teleport;

internal sealed class LabHooks(LabOptions options, TeleportEffect teleport, IConcealment concealment)
{
    private readonly List<(double T, double Mean, double Max, double Mismatch)> _leak = [];

    /// <param name="emptyFrames">The empty-room frames at the start of the sequence: the "calibration" for <c>--conceal plate</c>.</param>
    public static IConcealment CreateConcealment(LabOptions options, IReadOnlyList<Mat> emptyFrames)
    {
        switch (options.Concealment)
        {
            case "inpaint":
                return new InpaintConcealment();
            case "plate":
                // The calibrated clean plate, exactly as the app records it: the median of the empty-room frames.
                if (emptyFrames.Count < 3)
                    throw new ArgumentException("--conceal plate needs --empty a,b with at least three empty-room frames");
                var concealment = new PlateConcealment();
                using (var plate = RoomPlate.Build(emptyFrames, "lab", new PlateOrientation(false, 0), emptyFrames.Count / 30.0))
                {
                    concealment.SetPlate(plate);
                    Console.WriteLine($"Calibrated plate from {emptyFrames.Count} frames: noise sigma {plate.Info.NoiseSigma:F2}, mean luma {plate.Info.MeanLuma:F1}, instability {plate.Info.Instability:P1}");
                }
                return concealment;
            default:
                throw new ArgumentException("Unknown concealment " + options.Concealment);
        }
    }

    public void BeforeFrame(double t, byte[] frame)
    {
    }

    public void AfterFrame(double t, Mat output)
    {
        bool half = Math.Abs(t * 2 - Math.Round(t * 2)) < 1e-6;
        if (concealment is PlateConcealment plate && half && teleport.Current != TeleportEffect.State.Visible)
            _leak.Add((t, plate.Leak.Mean, plate.Leak.Max, plate.Mismatch));
    }

    public void Report()
    {
        if (_leak.Count > 0)
            Console.WriteLine("Plate leak next to the person (mean/max grey levels) and mismatch: " + string.Join("  ",
                _leak.Select(c => $"{c.T:F1}s {c.Mean:F1}/{c.Max:F0} m{c.Mismatch:P0}")));
    }
}
