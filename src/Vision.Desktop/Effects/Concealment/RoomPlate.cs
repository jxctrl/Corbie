using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using OpenCvSharp;

using Vision.Desktop.Video;

namespace Vision.Desktop.Effects.Concealment;

/// <summary>How the picture was oriented when the plate was recorded (the plate is a camera picture, so it follows them).</summary>
public readonly record struct PlateOrientation(bool Mirror, int Rotation);

/// <summary>What is known about a recorded plate.</summary>
public sealed record RoomPlateInfo(
    DateTime CapturedUtc,
    string SourceId,
    PlateOrientation Orientation,
    int Frames,
    double DurationSeconds,
    double NoiseSigma,
    double MeanLuma,
    double Instability);

/// <summary>
/// The clean plate: one picture of the empty room, built as the per-pixel <b>median</b> of several frames recorded
/// while nobody was in view. A median (unlike an average) ignores anything that passed through for a moment and
/// removes sensor noise, so the plate is the room and nothing else.
/// The plate is only ever created by an explicit calibration and is never modified afterwards: nothing seen later,
/// least of all the person, can become part of it.
/// </summary>
public sealed class RoomPlate : IDisposable
{
    private const int Version = 1;

    private RoomPlate(Mat image, RoomPlateInfo info)
    {
        Image = image;
        Info = info;
    }

    /// <summary>1280x720, 24-bit BGR, in the orientation given by <see cref="RoomPlateInfo.Orientation"/>.</summary>
    public Mat Image { get; }

    public RoomPlateInfo Info { get; }

    /// <summary>Builds the plate from the recorded frames (all 1280x720 BGR). Takes a few hundred milliseconds.</summary>
    public static RoomPlate Build(IReadOnlyList<Mat> frames, string sourceId, PlateOrientation orientation, double durationSeconds)
    {
        if (frames.Count < 3)
            throw new ArgumentException("A plate needs at least three frames.", nameof(frames));

        var median = Median(frames);
        var (noise, instability) = Spread(frames, median);
        using var gray = new Mat();
        Cv2.CvtColor(median, gray, ColorConversionCodes.BGR2GRAY);
        double luma = Cv2.Mean(gray).Val0;

        return new RoomPlate(median, new RoomPlateInfo(
            DateTime.UtcNow, sourceId, orientation, frames.Count, durationSeconds, noise, luma, instability));
    }

    private static unsafe Mat Median(IReadOnlyList<Mat> frames)
    {
        const int W = OutputFormat.Width, H = OutputFormat.Height;
        int n = frames.Count;
        var sources = new Mat[n];
        for (int i = 0; i < n; i++)
        {
            if (frames[i].Rows != H || frames[i].Cols != W || frames[i].Type() != MatType.CV_8UC3)
                throw new ArgumentException("Frames must be 1280x720 BGR.");
            sources[i] = frames[i].IsContinuous() ? frames[i] : frames[i].Clone();
        }

        var result = new Mat(H, W, MatType.CV_8UC3);
        var pointers = new nint[n];
        for (int i = 0; i < n; i++) pointers[i] = (nint)sources[i].Data;
        long srcStep = sources[0].Step();
        byte* dst = (byte*)result.Data;
        long dstStep = result.Step();

        Parallel.For(0, H, y =>
        {
            Span<byte> v = stackalloc byte[n];
            byte* d = dst + y * dstStep;
            long rowOffset = y * srcStep;
            for (int x = 0; x < W * 3; x++)
            {
                for (int i = 0; i < n; i++)
                {
                    byte value = ((byte*)pointers[i])[rowOffset + x];
                    int j = i - 1;
                    while (j >= 0 && v[j] > value)
                    {
                        v[j + 1] = v[j];
                        j--;
                    }
                    v[j + 1] = value;
                }

                d[x] = (n & 1) == 1 ? v[n / 2] : (byte)((v[n / 2 - 1] + v[n / 2] + 1) >> 1);
            }
        });

        for (int i = 0; i < n; i++)
            if (!ReferenceEquals(sources[i], frames[i])) sources[i].Dispose();
        return result;
    }

    /// <summary>Sensor noise (sigma of a single frame) and how much the frames disagreed with the plate beyond noise.</summary>
    private static unsafe (double Noise, double Instability) Spread(IReadOnlyList<Mat> frames, Mat median)
    {
        const int W = OutputFormat.Width, H = OutputFormat.Height;
        const int Stride = 7;
        double sum = 0, sumLarge = 0;
        long count = 0, large = 0;
        byte* m = (byte*)median.Data;
        long mStep = median.Step();
        foreach (var frame in frames)
        {
            byte* f = (byte*)frame.Data;
            long fStep = frame.Step();
            for (int y = 0; y < H; y += Stride)
            {
                for (int x = 0; x < W * 3; x += Stride)
                {
                    int d = Math.Abs(f[y * fStep + x] - m[y * mStep + x]);
                    sum += d;
                    count++;
                    if (d > 24) large++;
                }
            }
        }

        double meanAbs = count == 0 ? 0 : sum / count;
        sumLarge = count == 0 ? 0 : large / (double)count;
        return (meanAbs * 1.2533, sumLarge);
    }

    // ---- storage ---------------------------------------------------------------------------------------------

    /// <summary>One plate per camera: the file name is a hash of the camera's id.</summary>
    public static string KeyFor(string sourceId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sourceId));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        string key = KeyFor(Info.SourceId);

        Cv2.ImEncode(".png", Image, out var png);
        var meta = new StoredInfo(Version, Info.CapturedUtc, Info.SourceId, Info.Orientation.Mirror, Info.Orientation.Rotation,
            Info.Frames, Info.DurationSeconds, Info.NoiseSigma, Info.MeanLuma, Info.Instability, Image.Width, Image.Height);

        // Written through temporary files so a crash never leaves half a plate behind.
        string pngPath = Path.Combine(folder, key + ".png"), jsonPath = Path.Combine(folder, key + ".json");
        File.WriteAllBytes(pngPath + ".tmp", png);
        File.WriteAllText(jsonPath + ".tmp", JsonSerializer.Serialize(meta));
        File.Move(pngPath + ".tmp", pngPath, overwrite: true);
        File.Move(jsonPath + ".tmp", jsonPath, overwrite: true);
    }

    /// <summary>Loads the plate saved for this camera, or null if there is none (or it is unreadable / the wrong size).</summary>
    public static RoomPlate? TryLoad(string folder, string sourceId)
    {
        try
        {
            string key = KeyFor(sourceId);
            string pngPath = Path.Combine(folder, key + ".png"), jsonPath = Path.Combine(folder, key + ".json");
            if (!File.Exists(pngPath) || !File.Exists(jsonPath)) return null;

            var meta = JsonSerializer.Deserialize<StoredInfo>(File.ReadAllText(jsonPath));
            if (meta is null || meta.Version != Version || meta.SourceId != sourceId) return null;

            var image = Cv2.ImDecode(File.ReadAllBytes(pngPath), ImreadModes.Color);
            if (image.Empty() || image.Cols != OutputFormat.Width || image.Rows != OutputFormat.Height)
            {
                image.Dispose();
                return null;
            }

            return new RoomPlate(image, new RoomPlateInfo(meta.CapturedUtc, meta.SourceId,
                new PlateOrientation(meta.Mirror, meta.Rotation), meta.Frames, meta.DurationSeconds,
                meta.NoiseSigma, meta.MeanLuma, meta.Instability));
        }
        catch (Exception ex) when (ex is IOException or JsonException or OpenCVException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Delete(string folder, string sourceId)
    {
        string key = KeyFor(sourceId);
        foreach (var path in new[] { Path.Combine(folder, key + ".png"), Path.Combine(folder, key + ".json") })
        {
            try { File.Delete(path); }
            catch (IOException) { }
        }
    }

    private sealed record StoredInfo(int Version, DateTime CapturedUtc, string SourceId, bool Mirror, int Rotation,
        int Frames, double DurationSeconds, double NoiseSigma, double MeanLuma, double Instability, int Width, int Height);

    public void Dispose() => Image.Dispose();
}
