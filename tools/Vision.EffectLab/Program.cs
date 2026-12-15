// Vision.EffectLab - offline harness for the teleport pipeline.
//
// Runs the real BackgroundMatter + BackgroundCompositor + concealment + teleport style on frames
// from a video file with a simulated clock, and writes the result (video, snapshots, contact sheet,
// timings). Used to develop and verify the crow substitution without a webcam or Teams.
//
//   Vision.EffectLab --video in.mp4 --out dir [--crop x,y,w,h] [--range a,b] [--empty a,b]
//                    [--vanish 1.5] [--appear 7] [--seconds 11] [--style crows] [--seal]
//                    [--camera-fps 10]   simulate a slow camera: the effect still renders at 30 fps on repeated frames
//                    [--conceal plate|inpaint]   plate = the calibrated clean plate (median of the --empty frames), as in the app
//
// Note: OpenCV's native runtime fails (0xC0000409) when OpenCvSharpExtern.dll sits at a path longer than
// MAX_PATH (260). Run the harness from a short folder if the repository is checked out deep.

using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;

using OpenCvSharp;

using Vision.Desktop;
using Vision.Desktop.Effects;
using Vision.Desktop.Effects.Concealment;
using Vision.Desktop.Effects.Teleport;
using Vision.Desktop.Effects.Teleport.Styles;
using Vision.Desktop.Segmentation;
using Vision.Desktop.Video;

if (args.Length >= 2 && args[0] == "--bench-room")
{
    Bench.Room(args[1]);
    return;
}

if (args.Length >= 2 && args[0] == "--gallery")
{
    Gallery.Render(args[1], args.Length >= 3 ? float.Parse(args[2], CultureInfo.InvariantCulture) : 0.17f);
    return;
}

if (args.Length >= 2 && args[0] == "--icon")
{
    Gallery.RenderIcon(args[1], args.Length >= 3 ? float.Parse(args[2], CultureInfo.InvariantCulture) : 0.5f);
    return;
}

if (args.Length >= 2 && args[0] == "--seal")
{
    var so = LabOptions.Parse(args[1..]);
    SealTest.Run(so.Video, so.Range, so.Crop, so.Output, so.Sensitivity);
    return;
}

var o = LabOptions.Parse(args);
Directory.CreateDirectory(o.Output);

var source = LoadFrames(o);
Console.WriteLine($"Loaded {source.Count} frames ({o.Range}); empty-room prefix: {o.EmptyFrames}");

long ticks = 0;
var teleport = new TeleportEffect(TeleportStyleCatalog.CreateAll(), () => ticks);
teleport.Style = teleport.Styles.First(s => s.Id == o.Style);
var prepareStarted = Stopwatch.GetTimestamp();
teleport.Style.Prepare();
Console.WriteLine($"Style prepared in {Stopwatch.GetElapsedTime(prepareStarted).TotalMilliseconds:F0} ms");

using var matter = new BackgroundMatter(AppPaths.MattingModel, useGpu: !o.Cpu);
int emptyCount = o.EmptyFrames.B > 0 ? Math.Min(source.Count, o.EmptyFrames.B - o.EmptyFrames.A + 1) : 0;
IConcealment concealment = LabHooks.CreateConcealment(o, source.Take(emptyCount).ToList());
using var compositor = new BackgroundCompositor(matter, concealment, ownsConcealment: true);
Console.WriteLine($"Matting: {compositor.Provider} on {matter.Adapter} at {matter.Width}x{matter.Height}");

var hooks = new LabHooks(o, teleport, concealment);

int total = (int)(o.Seconds * OutputFormat.FrameRate);
using var writer = new VideoWriter(Path.Combine(o.Output, "result.avi"), FourCC.MJPG, OutputFormat.FrameRate,
    new Size(OutputFormat.Width, OutputFormat.Height));
var buffer = new byte[OutputFormat.BufferSize];
var applyMs = new List<double>();
var effectMs = new List<double>();
var repeatMs = new List<double>();
int every = Math.Max(1, (int)Math.Round(OutputFormat.FrameRate / (double)o.CameraFps));
var lastCamera = new byte[OutputFormat.BufferSize];
var snapshots = new List<(double T, Mat Image)>();
bool vanished = false, appeared = false;

for (int i = 0; i < total; i++)
{
    double t = i / (double)OutputFormat.FrameRate;
    ticks = (long)(t * Stopwatch.Frequency);
    // A slow camera: a new source frame only every "every" outputs, in between the last one is shown again.
    bool repeated = i % every != 0;
    if (!repeated)
    {
        var frame = source[i % source.Count];
        Marshal.Copy(frame.Data, lastCamera, 0, lastCamera.Length);
    }
    Buffer.BlockCopy(lastCamera, 0, buffer, 0, buffer.Length);

    hooks.BeforeFrame(t, buffer);
    if (!vanished && o.VanishAt >= 0 && t >= o.VanishAt)
    {
        vanished = teleport.Toggle();
        Console.WriteLine($"[{t:F2}s] vanish -> {vanished}");
    }
    if (!appeared && o.AppearAt >= 0 && t >= o.AppearAt && teleport.Current == TeleportEffect.State.Gone)
    {
        appeared = teleport.Toggle();
        Console.WriteLine($"[{t:F2}s] appear -> {appeared}");
    }

    var started = Stopwatch.GetTimestamp();
    compositor.Apply(buffer, teleport, repeated);
    double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    applyMs.Add(ms);
    if (repeated && teleport.Current is TeleportEffect.State.Vanishing or TeleportEffect.State.Appearing)
        repeatMs.Add(ms);
    if (teleport.Current is TeleportEffect.State.Vanishing or TeleportEffect.State.Appearing)
        effectMs.Add(ms);
    if (i % 30 == 0)
        Console.WriteLine($"  [{t:F1}s {teleport.Current}] apply {ms:F1}  mask {compositor.StageMs.Mask:F1}  conceal {compositor.StageMs.Conceal:F1}  effect {compositor.StageMs.Effect:F1}");

    using var output = Mat.FromPixelData(OutputFormat.Height, OutputFormat.Width, MatType.CV_8UC3, buffer);
    hooks.AfterFrame(t, output);
    writer.Write(output);

    if (o.SnapshotEvery > 0 && i % o.SnapshotEvery == 0)
    {
        var copy = output.Clone();
        Cv2.ImWrite(Path.Combine(o.Output, $"t{t:00.00}.png".Replace(',', '.')), copy);
        snapshots.Add((t, copy));
    }
}

writer.Release();
WriteContactSheet(snapshots, Path.Combine(o.Output, "sheet.jpg"));

var crows = teleport.Styles.OfType<CrowSwarmTeleportStyle>().FirstOrDefault();
Console.WriteLine();
Console.WriteLine($"Frames: {total}  matting provider: {compositor.Provider}");
Console.WriteLine($"Apply (all frames):    avg {Avg(applyMs):F1} ms  p95 {P95(applyMs):F1} ms  max {applyMs.Max():F1} ms");
if (effectMs.Count > 0)
    Console.WriteLine($"Apply (during effect): avg {Avg(effectMs):F1} ms  p95 {P95(effectMs):F1} ms  max {effectMs.Max():F1} ms");
if (repeatMs.Count > 0)
    Console.WriteLine($"Apply (repeated frames during effect): avg {Avg(repeatMs):F1} ms  p95 {P95(repeatMs):F1} ms  max {repeatMs.Max():F1} ms  (camera {o.CameraFps} fps)");
Console.WriteLine($"Matting avg (EMA): {matter.LastMs:F1} ms   stages (EMA, last state): mask {compositor.StageMs.Mask:F1}  conceal {compositor.StageMs.Conceal:F1}  effect {compositor.StageMs.Effect:F1} ms");
if (crows is not null)
    Console.WriteLine($"Crow renderer: {crows.RendererInfo}  render EMA {crows.RenderMs:F1} ms  last instances {crows.LastInstanceCount}");
hooks.Report();

static double Avg(List<double> v) => v.Count == 0 ? 0 : v.Average();
static double P95(List<double> v) => v.Count == 0 ? 0 : v.OrderBy(x => x).ElementAt((int)(v.Count * 0.95));

static List<Mat> LoadFrames(LabOptions o)
{
    var all = new Dictionary<int, Mat>();
    bool Wanted(int index) => (index >= o.Range.A && index <= o.Range.B) || (o.EmptyFrames.B > 0 && index >= o.EmptyFrames.A && index <= o.EmptyFrames.B);
    if (Directory.Exists(o.Video))
    {
        // A folder of frames named <index>.png / .jpg (extracted beforehand).
        foreach (var file in Directory.EnumerateFiles(o.Video))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(file), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) || !Wanted(index))
                continue;
            using var raw = Cv2.ImRead(file, ImreadModes.Color);
            using var crop = o.Crop.Width > 0 ? new Mat(raw, o.Crop) : raw.Clone();
            var sized = new Mat();
            ImageFit.Cover(crop, sized, OutputFormat.Width, OutputFormat.Height);
            all[index] = sized;
        }
    }
    else
    using (var capture = new VideoCapture(o.Video))
    {
        if (!capture.IsOpened()) throw new FileNotFoundException("Cannot open video", o.Video);
        int index = 0;
        using var raw = new Mat();
        while (capture.Read(raw) && !raw.Empty())
        {
            bool wanted = (index >= o.Range.A && index <= o.Range.B) || (o.EmptyFrames.B > 0 && index >= o.EmptyFrames.A && index <= o.EmptyFrames.B);
            if (wanted)
            {
                var crop = o.Crop.Width > 0 ? new Mat(raw, o.Crop) : raw;
                var sized = new Mat();
                ImageFit.Cover(crop, sized, OutputFormat.Width, OutputFormat.Height);
                all[index] = sized;
                if (!ReferenceEquals(crop, raw)) crop.Dispose();
            }
            index++;
        }
    }

    var frames = new List<Mat>();
    if (o.EmptyFrames.B > 0)
        for (int i = o.EmptyFrames.A; i <= o.EmptyFrames.B; i++)
            if (all.TryGetValue(i, out var m)) frames.Add(m);

    var range = Enumerable.Range(o.Range.A, o.Range.B - o.Range.A + 1).Where(all.ContainsKey).Select(i => all[i]).ToList();
    // Ping-pong the clip so the person stays in frame for as long as needed.
    var loop = new List<Mat>(range);
    for (int i = range.Count - 2; i > 0; i--) loop.Add(range[i]);
    int repeats = 0;
    while (frames.Count < 30 * 40 && repeats++ < 100)
        frames.AddRange(loop);
    return frames;
}

static void WriteContactSheet(List<(double T, Mat Image)> shots, string path)
{
    if (shots.Count == 0) return;
    const int tw = 426, th = 240, columns = 4;
    int rows = (shots.Count + columns - 1) / columns;
    using var sheet = new Mat(rows * th, columns * tw, MatType.CV_8UC3, Scalar.All(0));
    for (int i = 0; i < shots.Count; i++)
    {
        using var thumb = new Mat();
        Cv2.Resize(shots[i].Image, thumb, new Size(tw, th), 0, 0, InterpolationFlags.Area);
        Cv2.PutText(thumb, shots[i].T.ToString("F2", CultureInfo.InvariantCulture) + "s", new Point(6, 20),
            HersheyFonts.HersheySimplex, 0.6, new Scalar(0, 255, 255), 2);
        using var roi = new Mat(sheet, new Rect(i % columns * tw, i / columns * th, tw, th));
        thumb.CopyTo(roi);
    }
    Cv2.ImWrite(path, sheet);
}

internal sealed record LabOptions
{
    public string Video { get; init; } = "";
    public string Output { get; init; } = "lab-out";
    public Rect Crop { get; init; }
    public (int A, int B) Range { get; init; } = (0, 85);
    public (int A, int B) EmptyFrames { get; init; } = (0, 0);
    public double VanishAt { get; init; } = 1.5;
    public double AppearAt { get; init; } = 7.5;
    public double Seconds { get; init; } = 12;
    public string Style { get; init; } = "crows";
    public string Concealment { get; init; } = "plate";
    public int SnapshotEvery { get; init; } = 6;
    public int CameraFps { get; init; } = 30;
    public bool Cpu { get; init; }
    public double Sensitivity { get; init; } = 0.5;

    public static LabOptions Parse(string[] args)
    {
        var o = new LabOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => args[++i];
            o = args[i] switch
            {
                "--video" => o with { Video = Next() },
                "--out" => o with { Output = Next() },
                "--crop" => o with { Crop = ParseRect(Next()) },
                "--range" => o with { Range = ParsePair(Next()) },
                "--empty" => o with { EmptyFrames = ParsePair(Next()) },
                "--vanish" => o with { VanishAt = double.Parse(Next(), CultureInfo.InvariantCulture) },
                "--appear" => o with { AppearAt = double.Parse(Next(), CultureInfo.InvariantCulture) },
                "--seconds" => o with { Seconds = double.Parse(Next(), CultureInfo.InvariantCulture) },
                "--style" => o with { Style = Next() },
                "--conceal" => o with { Concealment = Next() },
                "--snap" => o with { SnapshotEvery = int.Parse(Next(), CultureInfo.InvariantCulture) },
                "--camera-fps" => o with { CameraFps = Math.Clamp(int.Parse(Next(), CultureInfo.InvariantCulture), 1, (int)OutputFormat.FrameRate) },
                "--cpu" => o with { Cpu = true },
                "--sens" => o with { Sensitivity = double.Parse(Next(), CultureInfo.InvariantCulture) },
                _ => throw new ArgumentException("Unknown option " + args[i]),
            };
        }
        return o;
    }

    private static (int, int) ParsePair(string s)
    {
        var p = s.Split(',');
        return (int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture));
    }

    private static Rect ParseRect(string s)
    {
        var p = s.Split(',').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        return new Rect(p[0], p[1], p[2], p[3]);
    }
}
