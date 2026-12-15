using System.IO;

using OpenCvSharp;

using Vision.Desktop.Effects.Concealment;

namespace Vision.Desktop.Tests;

public sealed class RoomPlateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vision-plate-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly PlateOrientation Upright = new(false, 0);

    private static RoomPlate Build(Mat clean, string source, int count = 15, Func<int, Mat, Mat>? frame = null, PlateOrientation? orientation = null)
    {
        var frames = new List<Mat>();
        for (int i = 0; i < count; i++)
        {
            var noisy = SyntheticRoom.Noisy(clean, 3, (ulong)(200 + i));
            frames.Add(frame?.Invoke(i, noisy) ?? noisy);
        }

        try { return RoomPlate.Build(frames, source, orientation ?? Upright, 6); }
        finally { foreach (var f in frames) f.Dispose(); }
    }

    [Fact]
    public void SavedPlate_LoadsBackIdentically_WithItsMetadata()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = Build(clean, "Integrated Camera", orientation: new PlateOrientation(true, 0));

        plate.Save(_folder);
        using var loaded = RoomPlate.TryLoad(_folder, "Integrated Camera");

        Assert.NotNull(loaded);
        Assert.Equal(0, Cv2.Norm(plate.Image, loaded!.Image, NormTypes.L1));   // PNG is lossless
        Assert.Equal(plate.Info.Frames, loaded.Info.Frames);
        Assert.Equal(new PlateOrientation(true, 0), loaded.Info.Orientation);
        Assert.Equal("Integrated Camera", loaded.Info.SourceId);
        Assert.Equal(plate.Info.NoiseSigma, loaded.Info.NoiseSigma, 6);
        Assert.True(Math.Abs((plate.Info.CapturedUtc - loaded.Info.CapturedUtc).TotalSeconds) < 1);
    }

    [Fact]
    public void EachCamera_HasItsOwnPlate()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = Build(clean, "camera A");
        plate.Save(_folder);

        Assert.Null(RoomPlate.TryLoad(_folder, "camera B"));
        using var loaded = RoomPlate.TryLoad(_folder, "camera A");
        Assert.NotNull(loaded);
    }

    [Fact]
    public void ASecondCalibration_ReplacesTheFirst()
    {
        using var first = SyntheticRoom.Room();
        using var plate1 = Build(first, "cam");
        plate1.Save(_folder);

        using var second = SyntheticRoom.Lit(first, 0.7, 0);
        using var plate2 = Build(second, "cam");
        plate2.Save(_folder);

        using var loaded = RoomPlate.TryLoad(_folder, "cam");
        Assert.NotNull(loaded);
        Assert.True(SyntheticRoom.Error(loaded!.Image, second, new Rect(0, 0, 1280, 720)).Mean < 2.5);
    }

    [Fact]
    public void CorruptOrMissingFiles_MeanNoPlate_NotACrash()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = Build(clean, "cam");
        plate.Save(_folder);

        string png = Path.Combine(_folder, RoomPlate.KeyFor("cam") + ".png");
        File.WriteAllBytes(png, [1, 2, 3, 4]);
        Assert.Null(RoomPlate.TryLoad(_folder, "cam"));

        File.Delete(png);
        Assert.Null(RoomPlate.TryLoad(_folder, "cam"));
        Assert.Null(RoomPlate.TryLoad(Path.Combine(_folder, "nowhere"), "cam"));
    }

    [Fact]
    public void Delete_RemovesThePlate()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = Build(clean, "cam");
        plate.Save(_folder);

        RoomPlate.Delete(_folder, "cam");

        Assert.Null(RoomPlate.TryLoad(_folder, "cam"));
    }

    [Fact]
    public void AFewFramesWithAPersonInThem_NeverBecomePartOfThePlate()
    {
        using var clean = SyntheticRoom.Room();
        // 5 of 15 frames contain the person (e.g. somebody walked through at the start): the median ignores them.
        using var plate = Build(clean, "cam", 15, (i, frame) =>
        {
            if (i < 5) SyntheticRoom.DrawPerson(frame, 520).Dispose();
            return frame;
        });

        var error = SyntheticRoom.Error(plate.Image, clean, SyntheticRoom.PersonBounds(520));
        Assert.True(error.Mean < 2.5, $"mean difference to the clean room {error.Mean:F2}");
        Assert.True(error.Above20 < 0.0005, $"{error.Above20:P3} of the person's area differs from the room");
    }

    [Fact]
    public void Plate_RemovesSensorNoise()
    {
        using var clean = SyntheticRoom.Room();
        using var plate = Build(clean, "cam", 21);
        using var one = SyntheticRoom.Noisy(clean, 3, 1);

        var plateError = SyntheticRoom.Error(plate.Image, clean, new Rect(0, 0, 1280, 720));
        var frameError = SyntheticRoom.Error(one, clean, new Rect(0, 0, 1280, 720));
        Assert.True(plateError.Mean < frameError.Mean * 0.6, $"plate {plateError.Mean:F2} vs one frame {frameError.Mean:F2}");
    }

    [Fact]
    public void FewerThanThreeFrames_AreRefused()
    {
        using var clean = SyntheticRoom.Room();
        var frames = new List<Mat> { clean.Clone(), clean.Clone() };
        try
        {
            Assert.Throws<ArgumentException>(() => RoomPlate.Build(frames, "cam", Upright, 1));
        }
        finally
        {
            foreach (var f in frames) f.Dispose();
        }
    }

    [Fact]
    public void RecordedStability_ReflectsAnUnsteadyRoom()
    {
        using var clean = SyntheticRoom.Room();
        using var steady = Build(clean, "cam", 15);
        using var drifting = Build(clean, "cam", 15, (i, frame) =>
        {
            var lit = SyntheticRoom.Lit(frame, 0.6 + 0.8 * i / 14.0, 0);
            frame.Dispose();
            return lit;
        });

        Assert.True(steady.Info.Instability < 0.01, $"steady room: {steady.Info.Instability:P1} unstable");
        Assert.True(drifting.Info.Instability > 0.08, $"drifting light: {drifting.Info.Instability:P1} unstable");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }
}
