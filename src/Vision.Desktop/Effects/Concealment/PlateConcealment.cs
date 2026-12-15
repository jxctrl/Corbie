using System.Diagnostics;

using OpenCvSharp;

using Vision.Desktop.Video;

namespace Vision.Desktop.Effects.Concealment;

/// <summary>
/// Replaces the whole person with the clean room plate (<see cref="RoomPlate"/>), pixel for pixel.
/// <para>
/// <b>What is replaced.</b> The person matte, widened generously, plus everything next to it that differs from the plate
/// - hair the matte missed, a sleeve, a hand, the shadow on the wall (a hysteresis grow: it spreads from the person
/// through pixels that no longer match the room). Replacing room with room is harmless, so the region errs on the large
/// side, and only its outer edge is feathered: the feather lies where live picture and plate are the same room, so
/// the 100 % plate area starts well beyond the body.
/// </para>
/// <para>
/// <b>Lighting.</b> The plate is never edited. A per-channel gain and offset, fitted on pixels far away from the
/// person, follows exposure and light changes, and a smooth residual measured on a ring around the region makes the
/// plate meet the live picture without a seam. Nothing of the person can get into the plate this way.
/// </para>
/// <para>
/// <b>No plate, no effect.</b> Without a plate there is nothing true to show instead of the person, so this class
/// reports <see cref="IsUsable"/> = false and the effect is refused; it never improvises a smudge.
/// </para>
/// </summary>
public sealed class PlateConcealment : IConcealment, IHiddenFrameSource
{
    private const int W = OutputFormat.Width;
    private const int H = OutputFormat.Height;

    private const float BodyThreshold = 0.04f;

    // Distances in half-resolution pixels (1 unit = 2 output pixels).
    private const float CoreRadius = 7;
    private const float NearRadius = 90;
    private const float FarDistance = 34;
    private const float FeatherSigma = 3;
    private const float FieldLimit = 24;
    private const int GainEvery = 3;
    private const int NoiseTileW = W + 256, NoiseTileH = H + 144;

    private static readonly Size Full = new(W, H);
    private static readonly Size Half = new(W / 2, H / 2);
    private static readonly Size Quarter = new(W / 4, H / 4);
    private static readonly Taps QuarterX = new(W, W / 4);
    private static readonly Taps QuarterY = new(H, H / 4);

    private readonly object _gate = new();
    private readonly Random _random = new();
    private readonly Mat _kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));

    // The plate, as recorded and as oriented for the current picture.
    private Mat _plateBase = new();
    private readonly Mat _plate8 = new();
    private readonly Mat _plateF = new();
    private readonly Mat _plateQ = new();
    private RoomPlateInfo? _info;
    private PlateOrientation _orientation;
    private bool _orientationKnown;
    private bool _usable;

    // Analysis at half and quarter resolution.
    private readonly Mat _maskHalf = new(), _bodyF = new(), _body8 = new(), _notBody = new(), _dist = new();
    private readonly Mat _coreF = new(), _core8 = new(), _near8 = new(), _far8 = new();
    private readonly Mat _frameQ = new(), _frameQf = new(), _plateAdjQ = new(), _diffQ = new(), _diffMax = new();
    private readonly Mat _low = new(), _lowNear = new(), _coreQ = new(), _grow = new(), _labels = new();
    private readonly Mat _coverHalf = new(), _coverHalf8 = new(), _kHalf = new(), _coverFull = new();
    private readonly Mat _ring = new(), _ringInner = new(), _ringOuter = new(), _valid = new(), _farQ = new();
    private readonly Mat _resid = new(), _field = new(Quarter, MatType.CV_32FC3, Scalar.All(0));
    private readonly Mat _noise = new(NoiseTileH, NoiseTileW, MatType.CV_8UC3);
    private readonly Mat _lastScene = new();
    private readonly Mat _kQ = new(), _leak = new(), _small = new();

    private readonly float[] _gain = [1, 1, 1];
    private readonly float[] _offset = [0, 0, 0];
    private bool _gainValid, _fieldValid, _sceneValid, _orientationDirty;
    private int _frameCounter;
    private double _mismatch;

    public PlateConcealment()
    {
        Cv2.Randn(_noise, Scalar.All(128), Scalar.All(32));
        Calibration.Changed += () => { lock (_gate) _sceneValid = false; };
    }

    /// <summary>The guided recording of the plate (see <see cref="RoomCalibration"/>).</summary>
    public RoomCalibration Calibration { get; } = new();

    /// <summary>Only while the room is being captured does the compositor analyse frames while nothing is happening.</summary>
    public bool LearnsWhileVisible => Calibration.IsRunning;

    /// <summary>A plate exists and fits the current picture (same rotation; a mirror change is handled by flipping).</summary>
    public bool IsUsable
    {
        get { lock (_gate) { EnsureOriented(); return _usable; } }
    }

    public bool HasPlate
    {
        get { lock (_gate) return !_plateBase.Empty(); }
    }

    public RoomPlateInfo? PlateInfo
    {
        get { lock (_gate) return _info; }
    }

    /// <summary>Share (0..1) of the room far from the person that no longer matches the plate (smoothed): the camera moved or the room changed a lot.</summary>
    public double Mismatch
    {
        get { lock (_gate) return _mismatch; }
    }

    /// <summary>How much of the person may still show next to the replaced region, for diagnostics: mean and maximum (grey levels) of the remaining plate difference around the person.</summary>
    public (double Mean, double Max) Leak { get; private set; }

    public double NoiseSigma
    {
        get { lock (_gate) return _info?.NoiseSigma ?? 0; }
    }

    /// <summary>Installs the plate. The image is copied; the caller keeps ownership of <paramref name="plate"/>.</summary>
    public void SetPlate(RoomPlate? plate)
    {
        lock (_gate)
        {
            if (plate is null)
            {
                // (Mat.Release() would dispose the Mat in OpenCvSharp: start over with a fresh, empty one.)
                _plateBase.Dispose();
                _plateBase = new Mat();
                _info = null;
            }
            else
            {
                plate.Image.CopyTo(_plateBase);
                _info = plate.Info;
            }

            _orientationDirty = true;
            _gainValid = false;
            _fieldValid = false;
            _sceneValid = false;
            _mismatch = 0;
        }
    }

    public void SetOrientation(bool mirror, int rotation)
    {
        var orientation = new PlateOrientation(mirror, rotation);
        lock (_gate)
        {
            if (_orientationKnown && orientation == _orientation) return;
            _orientation = orientation;
            _orientationKnown = true;
            _orientationDirty = true;
            _sceneValid = false;
        }
    }

    /// <summary>Starts the guided recording of a new plate for the camera <paramref name="sourceId"/>.</summary>
    public void StartCalibration(string sourceId)
    {
        PlateOrientation orientation;
        lock (_gate) orientation = _orientation;
        Calibration.Start(sourceId, orientation, Now());
    }

    private static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    // ---- IConcealment ----------------------------------------------------------------------------------------

    /// <summary>Called for analysed frames while the room is being captured.</summary>
    public void Observe(Mat frame, Mat personMask)
    {
        if (!Calibration.IsRunning) return;

        Cv2.Resize(personMask, _small, new Size(160, 90), 0, 0, InterpolationFlags.Area);
        Cv2.Threshold(_small, _small, 0.5, 1, ThresholdTypes.Binary);
        double fraction = Cv2.CountNonZero(_small) / (double)(_small.Rows * _small.Cols);
        Calibration.Feed(frame, fraction, Now());
    }

    public void Render(Mat frame, Mat personMask, Mat scene, bool fullyHidden, bool repeated = false)
    {
        lock (_gate)
        {
            EnsureOriented();
            scene.Create(H, W, MatType.CV_8UC3);
            if (!_usable)
            {
                // Never the camera in place of the room: without a plate the picture is black (the effect cannot start in this state).
                scene.SetTo(Scalar.All(0));
                return;
            }

            if (repeated && _sceneValid)
            {
                _lastScene.CopyTo(scene);
                return;
            }

            Analyse(frame, personMask);
            Blend(frame, scene);
            scene.CopyTo(_lastScene);
            _sceneValid = true;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            // The plate stays; what was measured against the live picture (gain, residual) is measured anew next time.
            _gainValid = false;
            _fieldValid = false;
            _sceneValid = false;
            _frameCounter = 0;
        }
    }

    public bool TryFillHidden(byte[] bgr, bool mirror, int rotation)
    {
        lock (_gate)
        {
            SetOrientationLocked(new PlateOrientation(mirror, rotation));
            EnsureOriented();
            if (!_usable || bgr.Length != _plate8.Total() * 3) return false;
            System.Runtime.InteropServices.Marshal.Copy(_plate8.Data, bgr, 0, bgr.Length);
            return true;
        }
    }

    private void SetOrientationLocked(PlateOrientation orientation)
    {
        if (_orientationKnown && orientation == _orientation) return;
        _orientation = orientation;
        _orientationKnown = true;
        _orientationDirty = true;
        _sceneValid = false;
    }

    // ---- orientation -----------------------------------------------------------------------------------------

    private void EnsureOriented()
    {
        if (!_orientationDirty) return;
        _orientationDirty = false;

        if (_plateBase.Empty() || _info is null)
        {
            _usable = false;
            return;
        }

        var recorded = _info.Orientation;
        var current = _orientationKnown ? _orientation : recorded;
        if (recorded.Rotation != current.Rotation)
        {
            // A rotated picture cannot be matched to a plate recorded upright; the plate must be recorded again.
            _usable = false;
            return;
        }

        if (recorded.Mirror != current.Mirror)
            Cv2.Flip(_plateBase, _plate8, FlipMode.Y);
        else
            _plateBase.CopyTo(_plate8);

        _plate8.ConvertTo(_plateF, MatType.CV_32FC3);
        using var quarter = new Mat();
        Cv2.Resize(_plate8, quarter, Quarter, 0, 0, InterpolationFlags.Area);
        quarter.ConvertTo(_plateQ, MatType.CV_32FC3);
        _usable = true;
    }

    // ---- analysis --------------------------------------------------------------------------------------------

    private void Analyse(Mat frame, Mat personMask)
    {
        _frameCounter++;
        double noise = _info?.NoiseSigma ?? 2;
        float low = (float)Math.Max(11, noise * 3);

        // 1. The person, at half resolution: a distance map gives every band at once.
        Cv2.Resize(personMask, _maskHalf, Half, 0, 0, InterpolationFlags.Area);
        Cv2.Threshold(_maskHalf, _bodyF, BodyThreshold, 255, ThresholdTypes.Binary);
        _bodyF.ConvertTo(_body8, MatType.CV_8UC1);
        Cv2.BitwiseNot(_body8, _notBody);
        Cv2.DistanceTransform(_notBody, _dist, DistanceTypes.L2, DistanceTransformMasks.Mask3);
        Cv2.Threshold(_dist, _coreF, CoreRadius, 255, ThresholdTypes.BinaryInv);
        _coreF.ConvertTo(_core8, MatType.CV_8UC1);
        Cv2.Threshold(_dist, _coreF, NearRadius, 255, ThresholdTypes.BinaryInv);
        _coreF.ConvertTo(_near8, MatType.CV_8UC1);

        // 2. The live picture at quarter resolution, and the plate adapted to the current light.
        Cv2.Resize(frame, _frameQ, Quarter, 0, 0, InterpolationFlags.Area);
        _frameQ.ConvertTo(_frameQf, MatType.CV_32FC3);
        if (!_gainValid || _frameCounter % GainEvery == 0)
        {
            Cv2.Threshold(_dist, _coreF, FarDistance, 255, ThresholdTypes.Binary);
            _coreF.ConvertTo(_far8, MatType.CV_8UC1);
            Cv2.Resize(_far8, _farQ, Quarter, 0, 0, InterpolationFlags.Nearest);
            FitLight();
        }
        ApplyLight(_plateQ, _plateAdjQ);

        // 2b. How different is the live picture from the (adapted) plate?
        Cv2.Absdiff(_frameQf, _plateAdjQ, _diffQ);
        var channels = Cv2.Split(_diffQ);
        Cv2.Max(channels[0], channels[1], _diffMax);
        Cv2.Max(_diffMax, channels[2], _diffMax);
        foreach (var c in channels) c.Dispose();
        Cv2.GaussianBlur(_diffMax, _diffMax, new Size(0, 0), 1.2);

        // 3. The region to replace: the person's core plus everything connected to it that no longer matches the room
        // (hair the matte missed, a sleeve, the shadow on the wall), near the person only.
        Cv2.Resize(_core8, _coreQ, Quarter, 0, 0, InterpolationFlags.Nearest);
        Cv2.Resize(_near8, _kQ, Quarter, 0, 0, InterpolationFlags.Nearest);
        Cv2.Compare(_diffMax, Scalar.All(low), _low, CmpTypes.GT);
        Cv2.BitwiseAnd(_low, _kQ, _lowNear);
        Cv2.BitwiseOr(_lowNear, _coreQ, _lowNear);
        Cv2.MorphologyEx(_lowNear, _lowNear, MorphTypes.Close, _kernel);
        GrowFromCore();

        // 4. The feathered cover at half resolution: a little wider than the region, soft only at its outer edge.
        Cv2.Resize(_grow, _coverHalf8, Half, 0, 0, InterpolationFlags.Nearest);
        Cv2.BitwiseOr(_coverHalf8, _core8, _coverHalf8);
        Cv2.Dilate(_coverHalf8, _coverHalf8, _kernel, iterations: 2);
        _coverHalf8.ConvertTo(_coverHalf, MatType.CV_32FC1, 1.0 / 255);
        Cv2.GaussianBlur(_coverHalf, _kHalf, new Size(0, 0), FeatherSigma);
        Cv2.Resize(_kHalf, _coverFull, Full, 0, 0, InterpolationFlags.Linear);

        // 5. Smooth residual on a ring around the region, so plate and live picture meet without a seam.
        if (!_fieldValid || _frameCounter % GainEvery == 0)
            UpdateField();

        MeasureLeak();
    }

    /// <summary>Keeps the connected pieces of <c>_lowNear</c> that contain a core pixel: the region may reach as far as the mismatch does (within the near zone).</summary>
    private unsafe void GrowFromCore()
    {
        int labels = Cv2.ConnectedComponents(_lowNear, _labels, PixelConnectivity.Connectivity8, MatType.CV_32S);
        var touches = new bool[labels];
        int rows = _labels.Rows, cols = _labels.Cols;
        _grow.Create(rows, cols, MatType.CV_8UC1);

        for (int y = 0; y < rows; y++)
        {
            int* label = (int*)(_labels.Data + y * _labels.Step());
            byte* core = (byte*)(_coreQ.Data + y * _coreQ.Step());
            for (int x = 0; x < cols; x++)
                if (core[x] != 0) touches[label[x]] = true;
        }

        touches[0] = false;
        for (int y = 0; y < rows; y++)
        {
            int* label = (int*)(_labels.Data + y * _labels.Step());
            byte* grow = (byte*)(_grow.Data + y * _grow.Step());
            for (int x = 0; x < cols; x++)
                grow[x] = touches[label[x]] ? (byte)255 : (byte)0;
        }
    }

    /// <summary>Fits live = gain * plate + offset per channel on pixels far from the person (two passes, outliers dropped).</summary>
    private void FitLight()
    {
        if (Cv2.CountNonZero(_farQ) < 1500) return;

        var live = Cv2.Split(_frameQf);
        var plate = Cv2.Split(_plateQ);
        try
        {
            var gain = new float[3];
            var offset = new float[3];
            double residual = 0;
            using var mask = _farQ.Clone();
            for (int pass = 0; pass < 2; pass++)
            {
                residual = 0;
                for (int c = 0; c < 3; c++)
                {
                    using var pp = new Mat();
                    using var pl = new Mat();
                    Cv2.Multiply(plate[c], plate[c], pp);
                    Cv2.Multiply(plate[c], live[c], pl);
                    double mp = Cv2.Mean(plate[c], mask).Val0, ml = Cv2.Mean(live[c], mask).Val0;
                    double mpp = Cv2.Mean(pp, mask).Val0, mpl = Cv2.Mean(pl, mask).Val0;
                    double variance = mpp - mp * mp, covariance = mpl - mp * ml;
                    double a = variance > 25 ? Math.Clamp(covariance / variance, 0.5, 2.0) : 1.0;
                    double b = Math.Clamp(ml - a * mp, -60, 60);
                    gain[c] = (float)a;
                    offset[c] = (float)b;

                    using var model = new Mat();
                    plate[c].ConvertTo(model, MatType.CV_32FC1, a, b);
                    using var error = new Mat();
                    Cv2.Absdiff(model, live[c], error);
                    if (pass == 0)
                    {
                        using var squared = new Mat();
                        Cv2.Multiply(error, error, squared);
                        residual = Math.Max(residual, Math.Sqrt(Cv2.Mean(squared, mask).Val0));
                    }
                    else
                    {
                        // Fraction of the far room that still disagrees with the plate after the light was matched.
                        using var bad = new Mat();
                        Cv2.Compare(error, Scalar.All(30), bad, CmpTypes.GT);
                        Cv2.BitwiseAnd(bad, _farQ, bad);
                        double share = Cv2.CountNonZero(bad) / (double)Math.Max(1, Cv2.CountNonZero(_farQ));
                        _mismatch = _mismatch == 0 ? share : _mismatch * 0.9 + share * 0.1;
                    }
                }

                if (pass == 0)
                {
                    // Second pass: leave out what does not follow the model (a moved object, a screen).
                    using var worst = new Mat();
                    double limit = Math.Max(16, residual * 2.5);
                    worst.Create(mask.Size(), MatType.CV_8UC1);
                    worst.SetTo(Scalar.All(0));
                    for (int c = 0; c < 3; c++)
                    {
                        using var model = new Mat();
                        plate[c].ConvertTo(model, MatType.CV_32FC1, gain[c], offset[c]);
                        using var error = new Mat();
                        Cv2.Absdiff(model, live[c], error);
                        using var outlier = new Mat();
                        Cv2.Compare(error, Scalar.All(limit), outlier, CmpTypes.GT);
                        Cv2.BitwiseOr(worst, outlier, worst);
                    }
                    using var inverse = new Mat();
                    Cv2.BitwiseNot(worst, inverse);
                    Cv2.BitwiseAnd(_farQ, inverse, mask);
                    if (Cv2.CountNonZero(mask) < 1000) break;
                }
            }

            for (int c = 0; c < 3; c++)
            {
                // Smoothed over time; the first fit is taken as it is.
                _gain[c] = _gainValid ? _gain[c] + 0.35f * (gain[c] - _gain[c]) : gain[c];
                _offset[c] = _gainValid ? _offset[c] + 0.35f * (offset[c] - _offset[c]) : offset[c];
            }
            _gainValid = true;
        }
        finally
        {
            foreach (var m in live) m.Dispose();
            foreach (var m in plate) m.Dispose();
        }
    }

    private void ApplyLight(Mat source, Mat destination)
    {
        var channels = Cv2.Split(source);
        try
        {
            for (int c = 0; c < 3; c++)
                channels[c].ConvertTo(channels[c], MatType.CV_32FC1, _gain[c], _offset[c]);
            Cv2.Merge(channels, destination);
        }
        finally
        {
            foreach (var m in channels) m.Dispose();
        }
    }

    private void UpdateField()
    {
        // Ring: 3..10 quarter pixels outside the replaced region, minus anything that does not look like the room.
        Cv2.Dilate(_grow, _ringInner, _kernel, iterations: 3);
        Cv2.Dilate(_grow, _ringOuter, _kernel, iterations: 10);
        Cv2.Subtract(_ringOuter, _ringInner, _ring);
        // Only pixels that look like the room: a shadow's fringe must not be carried into the region as "lighting".
        Cv2.Compare(_diffMax, Scalar.All(Math.Max(8, (_info?.NoiseSigma ?? 2) * 2.5)), _valid, CmpTypes.LT);
        Cv2.BitwiseAnd(_ring, _valid, _valid);
        if (Cv2.CountNonZero(_valid) < 40)
            return;

        Cv2.Subtract(_frameQf, _plateAdjQ, _resid);
        using var field = PushPull.Interpolate(_resid, _valid);
        Cv2.Min(field, new Scalar(FieldLimit, FieldLimit, FieldLimit), field);
        Cv2.Max(field, new Scalar(-FieldLimit, -FieldLimit, -FieldLimit), field);
        Cv2.GaussianBlur(field, field, new Size(0, 0), 2);

        if (_fieldValid)
            Cv2.AddWeighted(_field, 0.5, field, 0.5, 0, _field);
        else
            field.CopyTo(_field);
        _fieldValid = true;
    }

    private void MeasureLeak()
    {
        // What differs from the plate next to the person although it is (almost) not covered: should be ~0.
        Cv2.Resize(_kHalf, _kQ, Quarter, 0, 0, InterpolationFlags.Linear);
        Cv2.Subtract(Scalar.All(1), _kQ, _leak);
        Cv2.Multiply(_leak, _diffMax, _leak);
        Cv2.Resize(_near8, _ringOuter, Quarter, 0, 0, InterpolationFlags.Nearest);
        Cv2.Resize(_core8, _ringInner, Quarter, 0, 0, InterpolationFlags.Nearest);
        // Only around the person: near the region, but not in the ring where live picture and plate are blended on purpose.
        Cv2.Dilate(_grow, _ring, _kernel, iterations: 6);
        Cv2.BitwiseAnd(_ring, _ringOuter, _ring);
        if (Cv2.CountNonZero(_ring) < 50)
        {
            Leak = (0, 0);
            return;
        }

        double mean = Cv2.Mean(_leak, _ring).Val0;
        Cv2.MinMaxLoc(_leak, out _, out double max, out _, out _, _ring);
        Leak = (mean, max);
    }

    // ---- blend -----------------------------------------------------------------------------------------------

    /// <summary>scene = live + cover * (plate adapted to the light + residual + sensor noise - live), in one parallel pass.</summary>
    private unsafe void Blend(Mat frame, Mat scene)
    {
        byte* frameData = (byte*)frame.Data;
        float* plateData = (float*)_plateF.Data;
        byte* sceneData = (byte*)scene.Data;
        float* coverData = (float*)_coverFull.Data;
        float* fieldData = (float*)_field.Data;
        byte* noiseData = (byte*)_noise.Data;
        long frameStep = frame.Step(), sceneStep = scene.Step(), noiseStep = _noise.Step();
        long plateStep = _plateF.Step() / sizeof(float);
        long coverStep = _coverFull.Step() / sizeof(float);
        long quarterStep = _field.Step() / sizeof(float);
        bool useField = _fieldValid;
        float g0 = _gain[0], g1 = _gain[1], g2 = _gain[2];
        float o0 = _offset[0], o1 = _offset[1], o2 = _offset[2];
        float noiseScale = (float)(Math.Clamp((_info?.NoiseSigma ?? 0) * 0.9, 0, 7) / 32.0);
        int noiseX = _random.Next(0, NoiseTileW - W), noiseY = _random.Next(0, NoiseTileH - H);
        var qx = QuarterX;
        var qy = QuarterY;

        Parallel.For(0, H, y =>
        {
            byte* f = frameData + y * frameStep;
            float* p = plateData + y * plateStep;
            byte* o = sceneData + y * sceneStep;
            float* c = coverData + y * coverStep;
            byte* nz = noiseData + (y + noiseY) * noiseStep + noiseX * 3;
            int y0 = qy.Low[y], y1 = qy.High[y];
            float wy = qy.Weight[y];
            float* field0 = fieldData + y0 * quarterStep, field1 = fieldData + y1 * quarterStep;

            for (int x = 0, i = 0; x < W; x++, i += 3)
            {
                float k = c[x];
                if (k <= 0.002f)
                {
                    o[i] = f[i];
                    o[i + 1] = f[i + 1];
                    o[i + 2] = f[i + 2];
                    continue;
                }

                int a = qx.Low[x] * 3, b = qx.High[x] * 3;
                float wx = qx.Weight[x];
                for (int ch = 0; ch < 3; ch++)
                {
                    float room = p[i + ch] * (ch == 0 ? g0 : ch == 1 ? g1 : g2) + (ch == 0 ? o0 : ch == 1 ? o1 : o2);
                    if (useField) room += Sample(field0, field1, a + ch, b + ch, wx, wy);
                    room += (nz[i + ch] - 128) * noiseScale;
                    float value = f[i + ch] + k * (room - f[i + ch]);
                    o[i + ch] = (byte)(value <= 0f ? 0 : value >= 255f ? 255 : value + 0.5f);
                }
            }
        });
    }

    private static unsafe float Sample(float* row0, float* row1, int a, int b, float wx, float wy)
    {
        float top = row0[a] + (row0[b] - row0[a]) * wx;
        float bottom = row1[a] + (row1[b] - row1[a]) * wx;
        return top + (bottom - top) * wy;
    }

    public void Dispose()
    {
        Calibration.Dispose();
        foreach (var mat in new[]
        {
            _kernel, _plateBase, _plate8, _plateF, _plateQ, _maskHalf, _bodyF, _body8, _notBody, _dist, _coreF, _core8,
            _near8, _far8, _frameQ, _frameQf, _plateAdjQ, _diffQ, _diffMax, _low, _lowNear, _coreQ, _grow,
            _coverHalf, _coverHalf8, _kHalf, _coverFull, _ring, _ringInner, _ringOuter, _valid, _farQ, _resid, _field,
            _noise, _lastScene, _kQ, _leak, _small, _labels,
        })
            mat.Dispose();
    }

    /// <summary>Precomputed bilinear taps for upsampling one axis (pixel-centre aligned, like cv::resize).</summary>
    private sealed class Taps
    {
        public Taps(int full, int small)
        {
            Low = new int[full];
            High = new int[full];
            Weight = new float[full];
            float scale = small / (float)full;
            for (int i = 0; i < full; i++)
            {
                float s = Math.Clamp((i + 0.5f) * scale - 0.5f, 0, small - 1);
                Low[i] = (int)s;
                High[i] = Math.Min(Low[i] + 1, small - 1);
                Weight[i] = s - Low[i];
            }
        }

        public int[] Low { get; }

        public int[] High { get; }

        public float[] Weight { get; }
    }
}
