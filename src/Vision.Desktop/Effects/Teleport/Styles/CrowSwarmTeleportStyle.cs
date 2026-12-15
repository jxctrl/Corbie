using System.Numerics;

using OpenCvSharp;

using Vision.Desktop.Effects.Teleport.Crows;
using Vision.Desktop.Localization;
using Vision.Desktop.Video;

namespace Vision.Desktop.Effects.Teleport.Styles;

/// <summary>
/// Karasu Bunshin: the person darkens into ink, breaks into hundreds of animated 3D crows that
/// swirl around the body and scatter, leaving falling feathers and the empty room. Reappearing is
/// the exact reverse. Rendered on the GPU (Direct3D 11); falls back to the CPU sprite version when
/// no Direct3D 11 device is available.
/// </summary>
public sealed class CrowSwarmTeleportStyle : ITeleportStyle
{
    private static readonly Vector3 KeyLight = Vector3.Normalize(new Vector3(-0.35f, 0.8f, -0.5f));

    private readonly CrowTeleportStyle _fallback = new(new ProceduralCrowSprites());
    private readonly CrowFlock _flock = new();
    private readonly Mat _person = new();
    private readonly Mat _mask8 = new();
    private readonly List<CrowInstance> _high = [];
    private readonly List<CrowInstance> _low = [];
    private readonly List<CrowInstance> _feathers = [];
    private CrowSwarmRenderer? _renderer;
    private bool _rendererFailed;
    private bool _useFallback;
    private volatile bool _needsSpawn = true;
    private int _seed = Environment.TickCount;
    private readonly Lock _prepareLock = new();
    private bool _warmedUp;

    public string Id => "crows";
    public string Name => Loc.T("Style.Crows");
    public string Glyph => "🐦";
    public double DurationSeconds => CrowFlock.Duration;

    /// <summary>Number of crows the body turns into.</summary>
    public int CrowCount { get; set; } = 340;

    public int FeatherCount { get; set; } = 260;

    /// <summary>Brief red "genjutsu" flash at the start of the vanish, as in the reference.</summary>
    public bool RedFlash { get; set; } = true;

    /// <summary>Description of the renderer in use (GPU name or CPU fallback), for diagnostics.</summary>
    public string RendererInfo { get; private set; } = string.Empty;

    public double RenderMs => _renderer?.LastMs ?? 0;

    public int LastInstanceCount { get; private set; }

    public void Begin(bool appearing)
    {
        _needsSpawn = true;
        _fallback.Begin(appearing);
    }

    public void Transform(Mat person, Mat weights, in TeleportFrame frame)
    {
        if (_needsSpawn)
        {
            _needsSpawn = false;
            EnsureRenderer();
            _useFallback = _renderer is null;
            if (!_useFallback)
            {
                _flock.Spawn(weights, person, CrowCount, FeatherCount, ++_seed);
                lock (_prepareLock)
                    _renderer!.UploadTimeMap(_flock.TimeMap);
            }
        }

        if (_useFallback)
        {
            _fallback.Transform(person, weights, frame);
            return;
        }

        // The GPU pass composites the (dissolving) person itself, so hand the compositor an empty
        // matte: it then produces the clean room, which becomes the background of the effect.
        person.CopyTo(_person);
        weights.ConvertTo(_mask8, MatType.CV_8UC1, 255);
        weights.SetTo(Scalar.All(0));
    }

    public void Overlay(Mat output, in TeleportFrame frame)
    {
        if (frame.IsHidden) return;

        if (_useFallback || _renderer is null || _person.Empty())
        {
            _fallback.Overlay(output, frame);
            return;
        }

        float t = (float)(frame.Progress * CrowFlock.Duration);
        _flock.BuildInstances(t, frame.IsAppearing, _high, _low, _feathers);
        LastInstanceCount = _high.Count + _low.Count + _feathers.Count;

        var constants = Constants(t, frame.IsAppearing);

        try
        {
            // Shares the D3D immediate context with Prepare(), which may be warming the style up.
            lock (_prepareLock)
                _renderer.Render(output, _person, _mask8, constants, _high, _low, _feathers);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Device removed (driver update, GPU reset...): keep the stream alive on the CPU path.
            FallBackToCpu(ex);
        }
    }

    public void Prepare()
    {
        lock (_prepareLock)
        {
            EnsureRenderer();
            if (_renderer is null || _warmedUp) return;
            try
            {

            // First draw compiles the pipeline state in the driver; do it now with a dummy frame.
            using var scene = new Mat(OutputFormat.Height, OutputFormat.Width, MatType.CV_8UC3, Scalar.All(0));
            using var person = scene.Clone();
            using var mask = new Mat(OutputFormat.Height, OutputFormat.Width, MatType.CV_8UC1, Scalar.All(0));
            var instance = new CrowInstance
            {
                Row0 = new Vector4(0.1f, 0, 0, 0),
                Row1 = new Vector4(0, 0.1f, 0, 0),
                Row2 = new Vector4(0, 0, 0.1f, 1.5f),
                Anim = new Vector4(0, 0.8f, 0, 1),
            };
            var constants = Constants(0, appearing: false);
                _renderer.Render(scene, person, mask, constants, [instance], [instance], [instance]);
                _warmedUp = true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                FallBackToCpu(ex);
            }
        }
    }

    private void FallBackToCpu(Exception ex)
    {
        _renderer?.Dispose();
        _renderer = null;
        _rendererFailed = true;
        _useFallback = true;
        RendererInfo = "CPU (" + ex.Message + ")";
    }

    private void EnsureRenderer()
    {
        lock (_prepareLock)
        {
            if (_renderer is not null || _rendererFailed) return;

            _renderer = CrowSwarmRenderer.TryCreate(out var error);
            if (_renderer is null)
            {
                _rendererFailed = true;
                RendererInfo = "CPU (" + error + ")";
            }
            else
            {
                RendererInfo = "GPU: " + _renderer.AdapterName;
            }
        }
    }

    private CrowFrameConstants Constants(float t, bool appearing)
    {
        var (grade, flash, darken) = CrowFlock.Look(t, appearing);
        var average = _flock.SceneAverage;
        return new CrowFrameConstants
        {
            Proj = new Vector4(2f * CrowFlock.Focal / OutputFormat.Width, 2f * CrowFlock.Focal / OutputFormat.Height,
                CrowFlock.NearPlane, CrowFlock.PersonDepth),
            Timing = new Vector4(t, CrowFlock.Duration, appearing ? 1 : 0, grade),
            Light = new Vector4(KeyLight, 0.9f),
            Scene = new Vector4(average.Z, average.Y, average.X, RedFlash ? flash : 0f),
            Screen = new Vector4(OutputFormat.Width, OutputFormat.Height, 1f / OutputFormat.Width, 1f / OutputFormat.Height),
            Dissolve = new Vector4(0.07f, 0.42f, darken, 0.14f),
        };
    }

    public void Dispose()
    {
        _renderer?.Dispose();
        _fallback.Dispose();
        _person.Dispose();
        _mask8.Dispose();
    }
}
