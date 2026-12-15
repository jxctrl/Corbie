using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Vision.Desktop.Backgrounds;
using Vision.Desktop.Effects.Concealment;
using Vision.Desktop.Effects.Teleport;
using Vision.Desktop.Segmentation;
using Vision.Desktop.Services;
using Vision.Desktop.Settings;
using Vision.Desktop.Video;
using Vision.Desktop.Localization;

namespace Vision.Desktop.ViewModels;

/// <summary>
/// Owns the person-matting compositor and the clean room plate. The compositor runs in one of two modes: with a
/// custom background picked from the list, or - with no background - in "real room" mode, where the teleport effect
/// replaces the person with the <i>calibrated</i> empty room (<see cref="PlateConcealment"/>).
/// <para>
/// The plate is recorded only on purpose (<see cref="CalibrateRoomCommand"/>: the user leaves the frame, several
/// seconds of the empty room are captured), saved per camera, and outlives the compositor: when the compositor fails and
/// is rebuilt, the plate (and the teleport state) stay as they are.
/// </para>
/// </summary>
public sealed partial class BackgroundsViewModel : ObservableObject, IDisposable
{
    private const int MaxRecoveries = 3;
    private const double MismatchWarning = 0.25;
    private static readonly TimeSpan RecoveryWindow = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ResultShownFor = TimeSpan.FromSeconds(7);

    private readonly FramePipeline _pipeline;
    private readonly AppSettings _settings;
    private readonly IFilePickerService _filePicker;
    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private readonly PlateConcealment _room = new();
    private readonly Queue<DateTime> _recoveries = new();
    private BackgroundCompositor? _compositor;
    private string? _sourceId;
    private bool _suppressApply;
    private bool _forceCpu;
    private long _resultShownAt;
    private CalibrationPhase _lastPhase;

    public BackgroundsViewModel(FramePipeline pipeline, AppSettings settings, IFilePickerService filePicker)
    {
        _pipeline = pipeline;
        _settings = settings;
        _filePicker = filePicker;

        // While the person is hidden and there is no compositor (failed, rebuilding) the plate is what the viewer
        // sees - never the camera.
        pipeline.HiddenFallback = _room;
        _room.Calibration.Changed += OnCalibrationChanged;
        _room.Calibration.Succeeded += OnCalibrationSucceeded;
    }

    public event Action<string>? StatusChanged;

    /// <summary>Raised when the teleport can start or stop being used (a background or real-room mode became active or inactive).</summary>
    public event Action? ReadinessChanged;

    public ObservableCollection<BackgroundItem> Items { get; } = [];

    public BackgroundItem? SelectedItem
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && !_suppressApply)
                _ = ApplyAsync(value ?? BackgroundItem.None);
        }
    }

    /// <summary>True while a custom background replaces the room behind the person.</summary>
    public bool HasCustomBackground => _compositor is not null && SelectedItem is { IsNone: false };

    /// <summary>Real-room teleport (no background needed) is switched on.</summary>
    public bool RealRoomEnabled
    {
        get => _settings.RealRoomTeleport;
        set
        {
            if (_settings.RealRoomTeleport == value) return;
            _settings.RealRoomTeleport = value;
            _settings.Save();
            OnPropertyChanged();
            if (SelectedItem is null or { IsNone: true })
                _ = ApplyAsync(BackgroundItem.None);
        }
    }

    /// <summary>The effect can run: a custom background is active, or real-room mode is on and the model is loaded.</summary>
    public bool IsTeleportReady => _compositor is not null && (SelectedItem is { IsNone: false } || RealRoomEnabled);

    // ---- the clean plate ---------------------------------------------------------------------------------------

    /// <summary>A plate that fits the current picture exists (recorded for this camera, same rotation).</summary>
    public bool PlateUsable => _room.IsUsable;

    public bool HasPlate => _room.HasPlate;

    /// <summary>Share of the room, far from the person, that no longer matches the plate (smoothed): the camera moved or the room changed.</summary>
    public double PlateMismatch => _room.Mismatch;

    /// <summary>Plate difference left around the person after the last replacement (grey levels): about 0 means no trace of the body.</summary>
    public (double Mean, double Max) PlateLeak => _room.Leak;

    public bool IsCalibrating => _room.Calibration.IsRunning;

    public bool IsCalibrationBannerVisible => _room.Calibration.Phase != CalibrationPhase.Idle;

    public bool CalibrationFailed => _room.Calibration.Phase == CalibrationPhase.Failed;

    public bool CalibrationFinished => _room.Calibration.Phase is CalibrationPhase.Done or CalibrationPhase.Failed;

    public double CalibrationProgress => _room.Calibration.Progress;

    public string CalibrationTitle => Loc.T("Calib.Title");

    public string CalibrationText => _room.Calibration.Message switch
    {
        CalibrationMessage.StepOut => Loc.T("Calib.StepOut"),
        CalibrationMessage.HoldStill => Loc.T("Calib.HoldStill"),
        CalibrationMessage.Capturing => Loc.T("Calib.Capturing", (int)Math.Ceiling(_room.Calibration.SecondsLeft)),
        CalibrationMessage.SomeoneEntered => Loc.T("Calib.SomeoneEntered"),
        CalibrationMessage.Building => Loc.T("Calib.Building"),
        CalibrationMessage.Done => Loc.T("Calib.Done"),
        CalibrationMessage.TimedOut => Loc.T("Calib.TimedOut"),
        CalibrationMessage.TooDark => Loc.T("Calib.TooDark"),
        CalibrationMessage.Unstable => Loc.T("Calib.Unstable"),
        CalibrationMessage.Failed => Loc.T("Calib.Failed"),
        _ => string.Empty,
    };

    /// <summary>What the Teleport panel says about the plate: missing, recorded when, or why it cannot be used.</summary>
    public string PlateText
    {
        get
        {
            if (_room.Calibration.IsRunning)
                return CalibrationText;
            if (_room.PlateInfo is not { } info)
                return Loc.T("Room.PlateMissing");
            if (!_room.IsUsable)
                return Loc.T("Room.PlateRotated");

            string text = Loc.T("Room.PlateInfo", info.CapturedUtc.ToLocalTime().ToString("g", Loc.Culture), info.Frames);
            return _room.Mismatch > MismatchWarning ? $"{text} {Loc.T("Room.PlateMismatch")}" : text;
        }
    }

    public bool CanCalibrate => _compositor is not null && !HasCustomBackground && !_room.Calibration.IsRunning;

    /// <summary>Tells the view model which camera is in use: the saved plate of that camera is loaded (a plate is never shared between cameras).</summary>
    public void SetSource(string sourceId)
    {
        _room.Calibration.Cancel();
        _sourceId = sourceId;

        var plate = RoomPlate.TryLoad(AppPaths.RoomPlates, sourceId);
        try
        {
            _room.SetPlate(plate);
        }
        finally
        {
            plate?.Dispose();
        }

        TriggerLog.Write("plate", _room.HasPlate ? "loaded" : "none");
        OnUi(NotifyPlate);
    }

    [RelayCommand(CanExecute = nameof(CanCalibrate))]
    private void CalibrateRoom()
    {
        if (_compositor is null || _sourceId is null)
        {
            StatusChanged?.Invoke(Loc.T("Calib.NeedsCamera"));
            return;
        }

        if (_pipeline.Teleport.Current != TeleportEffect.State.Visible)
        {
            StatusChanged?.Invoke(Loc.T("Calib.NeedsVisible"));
            return;
        }

        _room.StartCalibration(_sourceId);
        TriggerLog.Write("calibration", "started");
        StatusChanged?.Invoke(Loc.T("Calib.StepOut"));
    }

    /// <summary>Cancels a running calibration, or closes the result of a finished one.</summary>
    [RelayCommand]
    private void DismissCalibration()
    {
        if (_room.Calibration.IsRunning)
        {
            _room.Calibration.Cancel();
            TriggerLog.Write("calibration", "cancelled");
        }

        _room.Calibration.Dismiss();
        OnUi(RefreshCalibration);
    }

    private void OnCalibrationChanged()
    {
        var phase = _room.Calibration.Phase;
        if (phase != _lastPhase)
        {
            _lastPhase = phase;
            TriggerLog.Write("calibration", phase.ToString());
            switch (phase)
            {
                case CalibrationPhase.Capturing:
                    SystemSounds.Asterisk.Play();   // the user is away from the screen: tell them the recording started
                    break;
                case CalibrationPhase.Done:
                    SystemSounds.Exclamation.Play();
                    _resultShownAt = Stopwatch.GetTimestamp();
                    break;
                case CalibrationPhase.Failed:
                    SystemSounds.Hand.Play();
                    _resultShownAt = Stopwatch.GetTimestamp();
                    break;
            }
        }

        OnUi(RefreshCalibration);
    }

    private void OnCalibrationSucceeded(RoomPlate plate)
    {
        string? saveError = null;
        try
        {
            plate.Save(AppPaths.RoomPlates);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            saveError = ex.Message;
        }

        _room.SetPlate(plate);
        TriggerLog.Write("plate", FormattableString.Invariant(
            $"calibrated;frames={plate.Info.Frames};noise={plate.Info.NoiseSigma:F2};luma={plate.Info.MeanLuma:F1};unstable={plate.Info.Instability:F3};saved={(saveError is null ? 1 : 0)}"));
        plate.Dispose();

        OnUi(() =>
        {
            NotifyPlate();
            NotifyReadiness();
            StatusChanged?.Invoke(saveError is null ? Loc.T("Calib.Saved") : Loc.T("Calib.SaveFailed", saveError));
        });
    }

    private void RefreshCalibration()
    {
        OnPropertyChanged(nameof(IsCalibrating));
        OnPropertyChanged(nameof(IsCalibrationBannerVisible));
        OnPropertyChanged(nameof(CalibrationFailed));
        OnPropertyChanged(nameof(CalibrationFinished));
        OnPropertyChanged(nameof(CalibrationProgress));
        OnPropertyChanged(nameof(CalibrationTitle));
        OnPropertyChanged(nameof(CalibrationText));
        OnPropertyChanged(nameof(PlateText));
        OnPropertyChanged(nameof(CanCalibrate));
        CalibrateRoomCommand.NotifyCanExecuteChanged();
        ReadinessChanged?.Invoke();
    }

    private void NotifyPlate()
    {
        OnPropertyChanged(nameof(HasPlate));
        OnPropertyChanged(nameof(PlateUsable));
        OnPropertyChanged(nameof(PlateText));
        OnPropertyChanged(nameof(PlateMismatch));
        RefreshCalibration();
    }

    /// <summary>Called once a second: refreshes values that change without notification and closes a finished calibration after a while.</summary>
    public void RefreshStatus()
    {
        OnPropertyChanged(nameof(PlateText));
        OnPropertyChanged(nameof(PlateMismatch));

        if (CalibrationFinished && _resultShownAt != 0 && Stopwatch.GetElapsedTime(_resultShownAt) > ResultShownFor)
        {
            _resultShownAt = 0;
            _room.Calibration.Dismiss();
            OnUi(RefreshCalibration);
        }
    }

    /// <summary>The language changed: texts that are built from resources are rebuilt.</summary>
    public void RefreshTexts()
    {
        OnPropertyChanged(nameof(CalibrationTitle));
        OnPropertyChanged(nameof(CalibrationText));
        OnPropertyChanged(nameof(PlateText));
    }

    // ---- lifecycle ---------------------------------------------------------------------------------------------

    public void Load()
    {
        foreach (var item in BackgroundLibrary.Load())
            Items.Add(item);

        var last = Items.FirstOrDefault(i =>
            string.Equals(i.FilePath, _settings.LastBackground, StringComparison.OrdinalIgnoreCase));

        if (last is { IsNone: false })
            SelectedItem = last;
        else
        {
            SelectWithoutApplying(BackgroundItem.None);
            if (_settings.RealRoomTeleport)
                _ = ApplyAsync(BackgroundItem.None);
        }
    }

    /// <summary>
    /// The pipeline dropped the compositor after a failure. The faulted compositor is disposed and a new one is built;
    /// the teleport state and the plate are left exactly as they are (a person who is hidden stays hidden: the pipeline
    /// shows the plate meanwhile). After repeated failures the matting falls back to the CPU, and after more of them
    /// the effect is reported as unavailable instead of retrying forever.
    /// </summary>
    public void Recover() => _ = RecoverAsync();

    private async Task RecoverAsync()
    {
        bool rebuild;
        await _applyLock.WaitAsync();
        try
        {
            _pipeline.SetBackgroundCompositor(null);
            _compositor?.Dispose();
            _compositor = null;
            _room.Calibration.Cancel();

            rebuild = AllowRecovery();
            if (!rebuild)
                StatusChanged?.Invoke(Loc.T("Backgrounds.RecoveryGaveUp"));
        }
        finally
        {
            NotifyReadiness();
            _applyLock.Release();
        }

        if (rebuild)
            await ReapplyAsync();
    }

    private bool AllowRecovery()
    {
        var now = DateTime.UtcNow;
        while (_recoveries.Count > 0 && now - _recoveries.Peek() > RecoveryWindow)
            _recoveries.Dequeue();
        _recoveries.Enqueue(now);

        // The second failure in a row: the GPU path is the likely culprit, the CPU path is slower but robust.
        if (_recoveries.Count >= 2 && !_forceCpu && _settings.UseGpu)
        {
            _forceCpu = true;
            TriggerLog.Write("pipeline", "matting-fallback-to-cpu");
        }

        return _recoveries.Count <= MaxRecoveries;
    }

    [RelayCommand]
    private void Add()
    {
        var path = _filePicker.PickFile(Loc.T("Backgrounds.PickTitle"), BackgroundLibrary.DialogFilter);
        if (path is null) return;

        try
        {
            var item = BackgroundLibrary.Import(path);
            Items.Add(item);
            SelectedItem = item;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            StatusChanged?.Invoke(Loc.T("Backgrounds.AddFailed", ex.Message));
        }
    }

    private async Task ApplyAsync(BackgroundItem item)
    {
        await _applyLock.WaitAsync();
        try
        {
            if (item.IsNone)
            {
                _compositor?.ReplaceBackground(null)?.Dispose();
                Save(null);

                if (!_settings.RealRoomTeleport)
                {
                    // The user switched the effect off: the camera comes back (an explicit decision, logged as such).
                    _pipeline.SetBackgroundCompositor(null);
                    _pipeline.Teleport.ForceVisible("effect switched off by the user");
                    StatusChanged?.Invoke(Loc.T("Backgrounds.Off"));
                    return;
                }

                // Real-room mode: keep the compositor in the pipeline with no background.
                await EnsureCompositorAsync();
                _pipeline.SetBackgroundCompositor(_compositor);
                StatusChanged?.Invoke(Loc.T(_room.HasPlate ? "Room.ActiveWithPlate" : "Room.Active", _compositor!.Provider));
                return;
            }

            await EnsureCompositorAsync();

            IBackgroundSource source = await Task.Run<IBackgroundSource>(() => item.IsVideo
                ? new VideoBackground(item.FilePath!)
                : new StaticBackground(item.FilePath!));

            _compositor!.ReplaceBackground(source)?.Dispose();
            _pipeline.SetBackgroundCompositor(_compositor);

            Save(item.FilePath);
            StatusChanged?.Invoke(Loc.T("Backgrounds.Active", item.Name, _compositor!.Provider));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Whatever the teleport state is, it stays: a hidden person is not brought back by a failed model load.
            _pipeline.SetBackgroundCompositor(null);
            _compositor?.Dispose();
            _compositor = null;
            SelectWithoutApplying(BackgroundItem.None);
            StatusChanged?.Invoke(Loc.T("Backgrounds.SetFailed", ex.Message));
        }
        finally
        {
            NotifyReadiness();
            _applyLock.Release();
        }
    }

    /// <summary>Recreates the matting model (GPU/CPU switch) and restores whichever mode was active. The teleport state is not touched.</summary>
    public async Task ReloadModelAsync()
    {
        await _applyLock.WaitAsync();
        try
        {
            _forceCpu = false;
            _pipeline.SetBackgroundCompositor(null);
            _compositor?.Dispose();
            _compositor = null;
        }
        finally
        {
            _applyLock.Release();
        }

        NotifyReadiness();
        await ReapplyAsync();
    }

    private async Task ReapplyAsync()
    {
        if (SelectedItem is { IsNone: false } item)
            await ApplyAsync(item);
        else if (_settings.RealRoomTeleport)
            await ApplyAsync(BackgroundItem.None);
    }

    private void NotifyReadiness()
    {
        OnUi(() =>
        {
            OnPropertyChanged(nameof(HasCustomBackground));
            OnPropertyChanged(nameof(IsTeleportReady));
            OnPropertyChanged(nameof(CanCalibrate));
            CalibrateRoomCommand.NotifyCanExecuteChanged();
            ReadinessChanged?.Invoke();
        });
    }

    private void SelectWithoutApplying(BackgroundItem item)
    {
        _suppressApply = true;
        SelectedItem = item;
        _suppressApply = false;
    }

    private void Save(string? path)
    {
        _settings.LastBackground = path;
        _settings.Save();
    }

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.BeginInvoke(action);
    }

    public void Dispose()
    {
        _room.Calibration.Changed -= OnCalibrationChanged;
        _room.Calibration.Succeeded -= OnCalibrationSucceeded;
        _pipeline.SetBackgroundCompositor(null);
        _pipeline.HiddenFallback = null;
        _compositor?.Dispose();
        _room.Dispose();
        _applyLock.Dispose();
    }

    private async Task EnsureCompositorAsync()
    {
        if (_compositor is not null) return;

        StatusChanged?.Invoke(Loc.T("Backgrounds.LoadingModel"));
        bool useGpu = _settings.UseGpu && !_forceCpu;
        var matter = await Task.Run(() =>
        {
            // Matting warms itself up in its constructor; the crow renderer is warmed up on this background
            // thread too, so the first teleport never stalls the live video.
            var m = new BackgroundMatter(AppPaths.MattingModel, useGpu);
            foreach (var style in _pipeline.Teleport.Styles)
            {
                try { style.Prepare(); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { /* the style falls back to its CPU path */ }
            }
            return m;
        });

        _compositor = new BackgroundCompositor(matter, _room, ownsConcealment: false);
        StatusChanged?.Invoke(Loc.T("Backgrounds.ModelReady", _compositor.Provider));
    }
}
