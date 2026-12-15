using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

using OpenCvSharp;

using Vision.Desktop.Gpu;

namespace Vision.Desktop.Segmentation;

/// <summary>
/// Robust Video Matting (recurrent, temporally stable person matte). On a GPU it runs on the full 720p frame
/// (finer hair and finger edges); on the CPU it runs at 640x360 to stay real-time.
/// </summary>
public sealed class BackgroundMatter : IDisposable
{
    private static readonly string[] OutputNames = ["pha", "r1o", "r2o", "r3o", "r4o"];

    private readonly InferenceSession _session;
    private readonly float[] _input;
    private readonly DenseTensor<float> _ratio;
    private DenseTensor<float> _r1 = EmptyState(), _r2 = EmptyState(), _r3 = EmptyState(), _r4 = EmptyState();

    public BackgroundMatter(string modelPath, bool useGpu = true)
    {
        if (useGpu && TryCreateGpuSession(modelPath, out var session, out var adapter))
        {
            _session = session!;
            Provider = "GPU";
            Adapter = adapter;
            // RVM's recommended setting for 720p input.
            (Width, Height, DownsampleRatio) = (1280, 720, 0.375f);
        }
        else
        {
            _session = new InferenceSession(modelPath);
            Provider = "CPU";
            Adapter = "CPU";
            (Width, Height, DownsampleRatio) = (640, 360, 0.5f);
        }

        _input = new float[3 * Width * Height];
        _ratio = new DenseTensor<float>(new[] { DownsampleRatio }, new[] { 1 });
        Warmup();
    }

    /// <summary>
    /// The first inference initialises the GPU kernels and takes hundreds of milliseconds; doing it here
    /// (on the loading thread) keeps that stall out of the live video.
    /// </summary>
    private void Warmup()
    {
        using var black = new Mat(Height, Width, MatType.CV_8UC3, Scalar.All(0));
        using var alpha = new Mat();
        for (int i = 0; i < 2; i++)
            Process(black, alpha);
        ResetState();
        LastMs = 0;
    }

    /// <summary>Input (and alpha output) width the model runs at.</summary>
    public int Width { get; }

    public int Height { get; }

    public float DownsampleRatio { get; }

    /// <summary>"GPU" or "CPU".</summary>
    public string Provider { get; }

    /// <summary>Name of the GPU running the model (or "CPU").</summary>
    public string Adapter { get; }

    /// <summary>Smoothed time of one inference, in milliseconds.</summary>
    public double LastMs { get; private set; }

    public void ResetState() => _r1 = _r2 = _r3 = _r4 = EmptyState();

    /// <summary>
    /// Runs the matte on a BGR frame of exactly <see cref="Width"/> x <see cref="Height"/> and writes the
    /// alpha (0..1, CV_32FC1) into <paramref name="alpha"/>.
    /// </summary>
    public unsafe void Process(Mat bgr, Mat alpha)
    {
        if (bgr.Width != Width || bgr.Height != Height || bgr.Type() != MatType.CV_8UC3)
            throw new ArgumentException($"Expected a {Width}x{Height} BGR image.", nameof(bgr));

        var started = Stopwatch.GetTimestamp();

        int plane = Width * Height;
        fixed (float* input = _input)
        {
            for (int y = 0; y < Height; y++)
            {
                byte* row = (byte*)bgr.Ptr(y);
                float* r = input + y * Width;
                float* g = r + plane;
                float* b = g + plane;
                for (int x = 0, p = 0; x < Width; x++, p += 3)
                {
                    r[x] = row[p + 2] * (1f / 255f);
                    g[x] = row[p + 1] * (1f / 255f);
                    b[x] = row[p] * (1f / 255f);
                }
            }
        }

        var inputs = new[]
        {
            NamedOnnxValue.CreateFromTensor("src", new DenseTensor<float>(_input, new[] { 1, 3, Height, Width })),
            NamedOnnxValue.CreateFromTensor("r1i", _r1),
            NamedOnnxValue.CreateFromTensor("r2i", _r2),
            NamedOnnxValue.CreateFromTensor("r3i", _r3),
            NamedOnnxValue.CreateFromTensor("r4i", _r4),
            NamedOnnxValue.CreateFromTensor("downsample_ratio", _ratio),
        };

        // Only the matte and the recurrent state are fetched; the foreground prediction is not needed.
        using var results = _session.Run(inputs, OutputNames);
        foreach (var result in results)
        {
            var tensor = result.AsTensor<float>();
            switch (result.Name)
            {
                case "pha": WriteAlpha(tensor, alpha); break;
                case "r1o": _r1 = Clone(tensor); break;
                case "r2o": _r2 = Clone(tensor); break;
                case "r3o": _r3 = Clone(tensor); break;
                case "r4o": _r4 = Clone(tensor); break;
            }
        }

        LastMs = LastMs == 0 ? Stopwatch.GetElapsedTime(started).TotalMilliseconds
            : LastMs * 0.9 + Stopwatch.GetElapsedTime(started).TotalMilliseconds * 0.1;
    }

    private void WriteAlpha(Tensor<float> pha, Mat alpha)
    {
        alpha.Create(Height, Width, MatType.CV_32FC1);
        if (pha is DenseTensor<float> dense)
        {
            var span = dense.Buffer.Span;
            for (int y = 0; y < Height; y++)
            {
                var row = span.Slice(y * Width, Width);
                unsafe
                {
                    fixed (float* source = row)
                        Buffer.MemoryCopy(source, (void*)alpha.Ptr(y), Width * sizeof(float), Width * sizeof(float));
                }
            }
        }
        else
        {
            var values = pha.ToArray();
            Marshal.Copy(values, 0, alpha.Data, values.Length);
        }

        Cv2.Min(alpha, 1.0, alpha);
        Cv2.Max(alpha, 0.0, alpha);
    }

    private static DenseTensor<float> Clone(Tensor<float> t) => new(t.ToArray(), t.Dimensions.ToArray());

    private static DenseTensor<float> EmptyState() => new(new float[1], new[] { 1, 1, 1, 1 });

    private static bool TryCreateGpuSession(string path, out InferenceSession? session, out string adapter)
    {
        session = null;
        adapter = string.Empty;
        try
        {
            var options = new SessionOptions
            {
                EnableMemoryPattern = false,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            };
            // On hybrid laptops adapter 0 is the integrated GPU; pick the discrete one.
            options.AppendExecutionProvider_DML(GpuAdapters.HighPerformanceIndex);
            session = new InferenceSession(path, options);
            adapter = string.IsNullOrEmpty(GpuAdapters.HighPerformanceName) ? "GPU" : GpuAdapters.HighPerformanceName;
            return true;
        }
        catch (Exception ex) when (ex is OnnxRuntimeException or EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
    }

    public void Dispose() => _session.Dispose();
}
