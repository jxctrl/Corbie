using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Vision.Desktop.Effects.Teleport;
using Vision.Desktop.Effects.Teleport.Styles;
using Vision.Desktop.Gestures;
using Vision.Desktop.Localization;
using Vision.Desktop.Services;
using Vision.Desktop.Settings;
using Vision.Desktop.Video;

namespace Vision.Desktop.ViewModels;

/// <summary>
/// Everything that starts the teleport without clicking: the hand-seal detector and the global hotkey, plus the
/// related options (seal choice, sensitivity, hold time, custom seal) and the crow effect settings.
/// </summary>
public sealed partial class TeleportTriggersViewModel : ObservableObject, IDisposable
{
    private const string Tiger = "Tiger";
    private const string OpenPalms = "OpenPalms";
    private const string Custom = "Custom";
    private static readonly string[] SealIds = [Tiger, OpenPalms, Custom];

    private readonly AppSettings _settings;
    private readonly FramePipeline _pipeline;
    private readonly BackgroundsViewModel _backgrounds;
    private readonly Dispatcher _dispatcher;
    private readonly GlobalHotkeyService _hotkey = new();
    private readonly GlobalHotkeyService _backupHotkey = new(GlobalHotkeyService.BackupId, allowBareFunctionKey: true);
    private readonly CrowSwarmTeleportStyle? _crows;
    private SealDetectionService? _detector;
    private bool _detectorLoading;
    private bool _disposed;

    public TeleportTriggersViewModel(AppSettings settings, FramePipeline pipeline, BackgroundsViewModel backgrounds, Dispatcher dispatcher)
    {
        _settings = settings;
        _pipeline = pipeline;
        _backgrounds = backgrounds;
        _dispatcher = dispatcher;
        _crows = pipeline.Teleport.Styles.OfType<CrowSwarmTeleportStyle>().FirstOrDefault();
        ApplyCrowSettings();

        _hotkey.Pressed += () =>
        {
            TriggerLog.Write("trigger", "Hotkey");
            TriggerRequested?.Invoke(TriggerSource.Hotkey);
        };
        _backupHotkey.Pressed += () =>
        {
            TriggerLog.Write("trigger", "BackupKey");
            TriggerRequested?.Invoke(TriggerSource.BackupKey);
        };
        // The seal must keep working while the person is hidden (it is what brings them back), so the detector
        // follows the teleport state, not only the readiness of the compositor.
        pipeline.Teleport.StateChanged += (_, _, _) => _dispatcher.BeginInvoke(RefreshDetector);
        _backgrounds.ReadinessChanged += () => _dispatcher.BeginInvoke(RefreshDetector);
        _backgrounds.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(BackgroundsViewModel.RealRoomEnabled))
                OnPropertyChanged(nameof(RealRoomEnabled));
        };
        Loc.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>Seal = hand seal, Hotkey = the configurable global hotkey, BackupKey = F11 (global), Window = a key or button inside the Corbie window.</summary>
    public enum TriggerSource { Seal, Hotkey, BackupKey, Window }

    /// <summary>A seal was held or the hotkey pressed. Raised on the UI thread.</summary>
    public event Action<TriggerSource>? TriggerRequested;

    // ---- real room -------------------------------------------------------------------------------------------

    public bool RealRoomEnabled
    {
        get => _backgrounds.RealRoomEnabled;
        set
        {
            _backgrounds.RealRoomEnabled = value;
            OnPropertyChanged();
        }
    }

    // ---- hand seal -------------------------------------------------------------------------------------------

    public bool SealEnabled
    {
        get => _settings.SealEnabled;
        set
        {
            if (_settings.SealEnabled == value) return;
            _settings.SealEnabled = value;
            _settings.Save();
            OnPropertyChanged();
            RefreshDetector();
        }
    }

    public IReadOnlyList<LocalizedText> Seals { get; } =
    [
        new(() => Loc.T("Seal.Tiger")),
        new(() => Loc.T("Seal.OpenPalms")),
        new(() => Loc.T("Seal.Custom")),
    ];

    public int SealIndex
    {
        get => Math.Max(0, Array.IndexOf(SealIds, _settings.SealKind));
        set
        {
            if (value < 0 || value >= SealIds.Length || SealIds[value] == _settings.SealKind) return;
            _settings.SealKind = SealIds[value];
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCustomSeal));
            OnPropertyChanged(nameof(SealHint));
            if (_detector is not null) _detector.Seal = CurrentSeal;
        }
    }

    public bool IsCustomSeal => _settings.SealKind == Custom;

    public string SealHint => Loc.T(_settings.SealKind switch
    {
        OpenPalms => "Seal.OpenPalmsHint",
        Custom => string.IsNullOrEmpty(_settings.CustomSeal) ? "Seal.CustomEmpty" : "Seal.CustomHint",
        _ => "Seal.TigerHint",
    });

    /// <summary>0 = strict, 1 = permissive.</summary>
    public double SealSensitivity
    {
        get => _settings.SealSensitivity;
        set
        {
            if (Math.Abs(_settings.SealSensitivity - value) < 1e-6) return;
            _settings.SealSensitivity = value;
            _settings.Save();
            OnPropertyChanged();
            if (_detector is not null) _detector.Sensitivity = value;
        }
    }

    public double SealHoldSeconds
    {
        get => _settings.SealHoldSeconds;
        set
        {
            if (Math.Abs(_settings.SealHoldSeconds - value) < 1e-6) return;
            _settings.SealHoldSeconds = value;
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SealHoldText));
            if (_detector is not null) _detector.HoldSeconds = value;
        }
    }

    public string SealHoldText => Loc.T("Seal.HoldFormat", _settings.SealHoldSeconds.ToString("0.0", Loc.Culture));

    /// <summary>Hold progress (0..1) of the seal currently posed, for the overlay on the preview.</summary>
    [ObservableProperty]
    public partial double SealHoldProgress { get; set; }

    /// <summary>True while a hand is in view and the seal detector is on.</summary>
    [ObservableProperty]
    public partial bool SealIndicatorVisible { get; set; }

    [ObservableProperty]
    public partial bool SealPosed { get; set; }

    [ObservableProperty]
    public partial string SealStatus { get; set; } = string.Empty;

    public bool CanRecordSeal => _detector is not null && _backgrounds.IsTeleportReady;

    [RelayCommand]
    private void RecordSeal()
    {
        if (_detector is null)
        {
            SealStatus = Loc.T("Seal.RecordNeedsDetector");
            return;
        }
        SealStatus = Loc.T("Seal.Recording");
        _detector.RequestCustomSeal();
    }

    private SealKind CurrentSeal => _settings.SealKind switch
    {
        OpenPalms => SealKind.OpenPalms,
        Custom => SealKind.Custom,
        _ => SealKind.Tiger,
    };

    // ---- hotkey ----------------------------------------------------------------------------------------------

    public bool HotkeyEnabled
    {
        get => _settings.HotkeyEnabled;
        set
        {
            if (_settings.HotkeyEnabled == value) return;
            _settings.HotkeyEnabled = value;
            _settings.Save();
            OnPropertyChanged();
            RegisterHotkey();
        }
    }

    public string HotkeyText => HotkeyGesture.TryParse(_settings.Hotkey, out var gesture) ? gesture.ToString() : HotkeyGesture.Default.ToString();

    /// <summary>F11 as a second, fixed shortcut for the same toggle (works from other apps too).</summary>
    public bool BackupHotkeyEnabled
    {
        get => _settings.BackupHotkeyEnabled;
        set
        {
            if (_settings.BackupHotkeyEnabled == value) return;
            _settings.BackupHotkeyEnabled = value;
            _settings.Save();
            OnPropertyChanged();
            RegisterBackupHotkey();
        }
    }

    [ObservableProperty]
    public partial string BackupHotkeyStatus { get; set; } = string.Empty;

    /// <summary>Why the hotkey is not active (taken by another program...), or empty.</summary>
    [ObservableProperty]
    public partial string HotkeyStatus { get; set; } = string.Empty;

    public bool HotkeyIsPasteShortcut => HotkeyText == HotkeyGesture.Default.ToString();

    /// <summary>Called from the capture box: records the pressed combination as the new hotkey.</summary>
    public void CaptureHotkey(Key key, ModifierKeys modifiers)
    {
        var gesture = HotkeyGesture.FromKeyPress(key, modifiers);
        if (gesture is not { IsValid: true } g)
        {
            HotkeyStatus = Loc.T("Hotkey.NeedsModifier");
            return;
        }

        _settings.Hotkey = g.ToString();
        _settings.Save();
        OnPropertyChanged(nameof(HotkeyText));
        OnPropertyChanged(nameof(HotkeyIsPasteShortcut));
        RegisterHotkey();
    }

    [RelayCommand]
    private void ResetHotkey()
    {
        _settings.Hotkey = HotkeyGesture.Default.ToString();
        _settings.Save();
        OnPropertyChanged(nameof(HotkeyText));
        OnPropertyChanged(nameof(HotkeyIsPasteShortcut));
        RegisterHotkey();
    }

    public void AttachWindow(Window window)
    {
        _hotkey.Attach(window);
        _backupHotkey.Attach(window);
        RegisterHotkey();
        RegisterBackupHotkey();
    }

    private void RegisterBackupHotkey()
    {
        if (!_settings.BackupHotkeyEnabled)
        {
            _backupHotkey.Unregister();
            BackupHotkeyStatus = string.Empty;
            return;
        }

        bool registered = _backupHotkey.TryRegister(HotkeyGesture.BackupKey, out var error);
        TriggerLog.Write("hotkey", registered ? $"registered;{HotkeyGesture.BackupKey}" : $"failed;{HotkeyGesture.BackupKey};{error}");
        BackupHotkeyStatus = registered
            ? string.Empty
            : Loc.T("Hotkey.BackupFailed", error ?? string.Empty);
    }

    private void RegisterHotkey()
    {
        if (!_settings.HotkeyEnabled)
        {
            _hotkey.Unregister();
            HotkeyStatus = string.Empty;
            return;
        }

        if (!HotkeyGesture.TryParse(_settings.Hotkey, out var gesture))
            gesture = HotkeyGesture.Default;

        bool registered = _hotkey.TryRegister(gesture, out var error);
        TriggerLog.Write("hotkey", registered ? $"registered;{gesture}" : $"failed;{gesture};{error}");
        HotkeyStatus = registered
            ? string.Empty
            : Loc.T("Hotkey.Failed", gesture.ToString(), error);
    }

    // ---- crow options ----------------------------------------------------------------------------------------

    public int CrowCount
    {
        get => _settings.CrowCount;
        set
        {
            value = Math.Clamp(value, 60, 700);
            if (_settings.CrowCount == value) return;
            _settings.CrowCount = value;
            _settings.Save();
            OnPropertyChanged();
            ApplyCrowSettings();
        }
    }

    public bool CrowRedFlash
    {
        get => _settings.CrowRedFlash;
        set
        {
            if (_settings.CrowRedFlash == value) return;
            _settings.CrowRedFlash = value;
            _settings.Save();
            OnPropertyChanged();
            ApplyCrowSettings();
        }
    }

    private void ApplyCrowSettings()
    {
        if (_crows is null) return;
        _crows.CrowCount = _settings.CrowCount;
        _crows.FeatherCount = Math.Clamp(_settings.CrowCount * 3 / 4, 40, 500);
        _crows.RedFlash = _settings.CrowRedFlash;
    }

    // ---- lifecycle -------------------------------------------------------------------------------------------

    /// <summary>
    /// Seal detection runs only while it is wanted: enabled, and a teleport is possible - or the person is hidden,
    /// when the seal is the way back.
    /// </summary>
    private void RefreshDetector()
    {
        if (_disposed) return;

        OnPropertyChanged(nameof(CanRecordSeal));
        OnPropertyChanged(nameof(RealRoomEnabled));

        bool wanted = SealEnabled && (_backgrounds.IsTeleportReady || _pipeline.Teleport.Current != TeleportEffect.State.Visible);
        if (wanted && _detector is null)
        {
            LoadDetector();
            return;
        }

        if (_detector is not null)
            _detector.Enabled = wanted;
        if (!wanted)
        {
            SealIndicatorVisible = false;
            SealHoldProgress = 0;
        }
    }

    private void LoadDetector()
    {
        if (_detector is not null || _detectorLoading) return;
        _detectorLoading = true;

        Task.Run(() =>
        {
            try
            {
                var detector = new SealDetectionService(AppPaths.PalmModel, AppPaths.HandLandmarkModel)
                {
                    Seal = CurrentSeal,
                    Sensitivity = _settings.SealSensitivity,
                    HoldSeconds = _settings.SealHoldSeconds,
                    Template = HandSealRecognizer.CustomTemplate.Deserialize(_settings.CustomSeal),
                    // No seal counts while the crows are flying or the room is being recorded: one transition per deliberate seal.
                    IsBlocked = () => _pipeline.Teleport.Current is TeleportEffect.State.Vanishing or TeleportEffect.State.Appearing
                        || _backgrounds.IsCalibrating,
                };
                detector.Triggered += () =>
                {
                    TriggerLog.Write("trigger", "Seal");
                    _dispatcher.BeginInvoke(() => TriggerRequested?.Invoke(TriggerSource.Seal));
                };
                detector.ProgressChanged += OnSealProgress;
                detector.CustomSealRecorded += OnCustomSealRecorded;
                detector.Start();
                return detector;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _dispatcher.BeginInvoke(() => SealStatus = Loc.T("Seal.LoadFailed", ex.Message));
                return null;
            }
        }).ContinueWith(task => _dispatcher.BeginInvoke(() =>
        {
            _detectorLoading = false;
            if (task.Result is not { } detector) return;
            if (_disposed)
            {
                detector.Dispose();
                return;
            }

            _detector = detector;
            OnPropertyChanged(nameof(CanRecordSeal));
            _pipeline.SealDetector = detector;
            detector.Enabled = SealEnabled && (_backgrounds.IsTeleportReady || _pipeline.Teleport.Current != TeleportEffect.State.Visible);
        }));
    }

    private void OnSealProgress(SealProgress progress)
    {
        TriggerLog.Write("seal", FormattableString.Invariant($"hand={(progress.HandVisible ? 1 : 0)};posed={(progress.SealPosed ? 1 : 0)};held={progress.Held01:F2}"));
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            SealIndicatorVisible = progress.HandVisible;
            SealPosed = progress.SealPosed;
            SealHoldProgress = progress.Held01;
        });
    }

    private void OnCustomSealRecorded(bool recorded) => _dispatcher.BeginInvoke(() =>
    {
        if (recorded && _detector?.Template is { } template)
        {
            _settings.CustomSeal = template.Serialize();
            _settings.Save();
            SealStatus = Loc.T("Seal.Recorded");
        }
        else
        {
            SealStatus = Loc.T("Seal.RecordNoHand");
        }
        OnPropertyChanged(nameof(SealHint));
    });

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(SealHint));
        OnPropertyChanged(nameof(SealHoldText));
    }

    public void Dispose()
    {
        _disposed = true;
        Loc.LanguageChanged -= OnLanguageChanged;
        _pipeline.SealDetector = null;
        _hotkey.Dispose();
        _backupHotkey.Dispose();
        _detector?.Dispose();
    }
}
