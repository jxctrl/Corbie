using System.IO;

using OpenCvSharp;

using Vision.Desktop.Effects.Concealment;

namespace Vision.Desktop.Tests;

/// <summary>
/// The clean-plate replacement against a made-up room: the hidden picture has to look like the empty room, with no
/// body-shaped ghost, even when the matte is poor or the light has changed.
/// </summary>
public class PlateConcealmentTests
{
    private const int Frames = 20;
    private static readonly PlateOrientation Upright = new(false, 0);

    private static RoomPlate RecordPlate(Mat clean, double noise)
    {
        var frames = new List<Mat>();
        for (int i = 0; i < Frames; i++)
            frames.Add(SyntheticRoom.Noisy(clean, noise, (ulong)(100 + i)));
        try { return RoomPlate.Build(frames, "synthetic", Upright, 6); }
        finally { foreach (var f in frames) f.Dispose(); }
    }

    private static PlateConcealment Concealment(RoomPlate plate, bool mirror = false)
    {
        var concealment = new PlateConcealment();
        concealment.SetOrientation(mirror, 0);
        concealment.SetPlate(plate);
        return concealment;
    }

    private static Mat Hidden(PlateConcealment concealment, Mat live, Mat matte)
    {
        var scene = new Mat();
        // Two frames: the first one measures the light, the second one is what the viewer sees.
        concealment.Render(live, matte, scene, fullyHidden: true);
        concealment.Render(live, matte, scene, fullyHidden: true);
        return scene;
    }

    /// <summary>Set CORBIE_TEST_DUMP to a folder to get the pictures of a failing case.</summary>
    private static void Dump(string name, Mat image)
    {
        if (Environment.GetEnvironmentVariable("CORBIE_TEST_DUMP") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            Cv2.ImWrite(Path.Combine(folder, name + ".png"), image);
        }
    }

    private static void DumpError(string name, Mat hidden, Mat reference)
    {
        using var diff = new Mat();
        Cv2.Absdiff(hidden, reference, diff);
        using var amplified = new Mat();
        diff.ConvertTo(amplified, MatType.CV_8UC3, 6);
        Dump(name + "-hidden", hidden);
        Dump(name + "-error-x6", amplified);
    }

    /// <summary>What an empty room with the same sensor noise scores against the clean room: the floor no replacement can beat.</summary>
    private static (double Mean, double P99, double Above20) NoiseFloor(Mat clean, double sigma, Rect roi)
    {
        using var empty = SyntheticRoom.Noisy(clean, sigma, 999);
        return SyntheticRoom.Error(empty, clean, roi);
    }

    [Fact]
    public void PlateIsTheMedianOfTheEmptyRoom_NotTheNoise()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = RecordPlate(clean, 4);

        var error = SyntheticRoom.Error(plate.Image, clean, new Rect(0, 0, 1280, 720));
        Assert.True(error.Mean < 1.5, $"the median of {Frames} noisy frames should sit close to the room, mean error was {error.Mean:F2}");
        Assert.InRange(plate.Info.NoiseSigma, 2.5, 5.5);
    }

    [Theory]
    [InlineData(0)]    // exact matte
    [InlineData(10)]   // a matte that misses 10 px of hair, sleeve and fingers all round
    [InlineData(18)]
    public void HiddenPicture_ShowsTheEmptyRoom_WithNoBodyShapedGhost(int matteShrink)
    {
        using var clean = SyntheticRoom.Room();
        using var plate = RecordPlate(clean, 3);
        using var concealment = Concealment(plate);

        using var live = SyntheticRoom.Noisy(clean, 3, 7);
        using var matte = SyntheticRoom.DrawPerson(live, 520, matteShrink);
        using var hidden = Hidden(concealment, live, matte);

        DumpError($"hidden-shrink{matteShrink}", hidden, clean);
        var roi = SyntheticRoom.PersonBounds(520);
        var floor = NoiseFloor(clean, 3, roi);
        var error = SyntheticRoom.Error(hidden, clean, roi);
        Assert.True(error.Mean < floor.Mean + 1.5, $"mean difference to the empty room {error.Mean:F2} (a noisy empty room scores {floor.Mean:F2})");
        Assert.True(error.Above20 < 0.004, $"{error.Above20:P2} of the region still differs from the empty room by more than 20 levels");
        Assert.True(error.P99 < floor.P99 + 8, $"99th percentile {error.P99} (empty room: {floor.P99})");

        // Nothing of the skin / shirt colours may remain at the body's centre.
        var bodyCore = new Rect(430, 330, 180, 300);
        Assert.True(SyntheticRoom.Error(hidden, clean, bodyCore).Mean < floor.Mean + 1.5);
    }

    [Fact]
    public void LightChangedSinceTheCalibration_StillMatchesTheLiveRoomAroundThePerson()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = RecordPlate(clean, 3);
        using var concealment = Concealment(plate);

        // The room is now darker and a little warmer than when the plate was recorded.
        using var darker = SyntheticRoom.Lit(clean, 0.82, -6);
        using var live = SyntheticRoom.Noisy(darker, 3, 9);
        using var matte = SyntheticRoom.DrawPerson(live, 600, 8);
        using var hidden = Hidden(concealment, live, matte);

        DumpError("light-changed", hidden, darker);
        var roi = SyntheticRoom.PersonBounds(600);
        var floor = NoiseFloor(darker, 3, roi);
        var error = SyntheticRoom.Error(hidden, darker, roi);
        Assert.True(error.Mean < floor.Mean + 2.0, $"mean difference to the (darker) empty room {error.Mean:F2} (noise floor {floor.Mean:F2})");
        Assert.True(error.Above20 < 0.006, $"{error.Above20:P2} of the region is off by more than 20 levels");
    }

    [Fact]
    public void Plate_IsNeverChangedByTheLiveFrames()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = RecordPlate(clean, 3);
        using var before = plate.Image.Clone();
        using var concealment = Concealment(plate);

        for (int i = 0; i < 6; i++)
        {
            using var live = SyntheticRoom.Noisy(clean, 3, (ulong)(50 + i));
            using var matte = SyntheticRoom.DrawPerson(live, 400 + i * 40, 12);
            using var hidden = Hidden(concealment, live, matte);
        }

        Assert.Equal(0, Cv2.Norm(plate.Image, before, NormTypes.L1));
        // The concealment's own copy, as shown while the compositor is down, is still the clean room.
        var picture = new byte[1280 * 720 * 3];
        Assert.True(concealment.TryFillHidden(picture, mirror: false, rotation: 0));
        using var shown = Mat.FromPixelData(720, 1280, MatType.CV_8UC3, picture);
        Assert.Equal(0, Cv2.Norm(shown, before, NormTypes.L1));
    }

    [Fact]
    public void NobodyInFrame_LeavesTheLivePictureUntouched()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = RecordPlate(clean, 3);
        using var concealment = Concealment(plate);

        using var live = SyntheticRoom.Noisy(clean, 3, 11);
        using var noMatte = new Mat(live.Size(), MatType.CV_32FC1, Scalar.All(0));
        using var shown = Hidden(concealment, live, noMatte);

        Assert.Equal(0, Cv2.Norm(shown, live, NormTypes.L1));
    }

    [Fact]
    public void WithoutAPlate_NothingIsFaked()
    {
        using var concealment = new PlateConcealment();
        using var clean = SyntheticRoom.Room();
        using var live = SyntheticRoom.Noisy(clean, 3, 12);
        using var matte = SyntheticRoom.DrawPerson(live, 520);

        Assert.False(concealment.IsUsable);
        Assert.False(concealment.TryFillHidden(new byte[1280 * 720 * 3], false, 0));

        using var scene = new Mat();
        concealment.Render(live, matte, scene, fullyHidden: true);
        // Black, never the camera and never a blurred guess.
        Assert.Equal(0, Cv2.CountNonZero(scene.Reshape(1)));
    }

    [Fact]
    public void MirroredPicture_UsesTheMirroredPlate()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = RecordPlate(clean, 3);
        using var concealment = Concealment(plate, mirror: true);

        using var mirroredRoom = new Mat();
        Cv2.Flip(clean, mirroredRoom, FlipMode.Y);
        using var live = SyntheticRoom.Noisy(mirroredRoom, 3, 13);
        using var matte = SyntheticRoom.DrawPerson(live, 700, 8);
        using var hidden = Hidden(concealment, live, matte);

        var roi = SyntheticRoom.PersonBounds(700);
        var floor = NoiseFloor(mirroredRoom, 3, roi);
        var error = SyntheticRoom.Error(hidden, mirroredRoom, roi);
        Assert.True(error.Mean < floor.Mean + 1.5, $"mean difference {error.Mean:F2} (noise floor {floor.Mean:F2})");
    }

    [Fact]
    public void PlateRecordedUpright_IsNotUsableForARotatedPicture()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = RecordPlate(clean, 3);
        using var concealment = new PlateConcealment();
        concealment.SetOrientation(false, 90);
        concealment.SetPlate(plate);

        Assert.True(concealment.HasPlate);
        Assert.False(concealment.IsUsable);
    }

    [Fact]
    public void RepeatedFrame_ReusesTheSceneWithoutAnalysing()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = RecordPlate(clean, 3);
        using var concealment = Concealment(plate);
        using var live = SyntheticRoom.Noisy(clean, 3, 14);
        using var matte = SyntheticRoom.DrawPerson(live, 520, 6);

        using var first = new Mat();
        concealment.Render(live, matte, first, true);
        using var again = new Mat();
        concealment.Render(live, matte, again, true, repeated: true);

        Assert.Equal(0, Cv2.Norm(first, again, NormTypes.L1));
    }
}
