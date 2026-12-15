using System.Diagnostics;
using System.Media;
using System.Net.Sockets;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Vision.Desktop.Effects.Teleport;
using Vision.Desktop.Localization;
using Vision.Desktop.Networking;
using Vision.Desktop.Services;
using Vision.Desktop.Settings;
using Vision.Desktop.Sources;
using Vision.Desktop.Video;
using Vision.Desktop.VirtualCam;
using Vision.Protocol;

namespace Vision.Desktop.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    // The phone input (a TCP listener on every interface plus a UDP discovery responder) only exists while the
    // Phone source is selected. A webcam-only session opens no network port, so it also never triggers the
    // Windows Firewall prompt.
    private FrameReceiver? _receiver;
    private DiscoveryResponder? _discovery;
    private readonly FramePipeline _pipeline = new();
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;
    private readonly DispatcherTimer _statsTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(7) };
    private readonly TeleportController _teleportController;
    private string? _notice;

    private readonly WriteableBitmap _previewBitmap = new(OutputFormat.Width, OutputFormat.Height, 96, 96, PixelFormats.Bgr24, null);
    private readonly byte[] _previewBuffer = new byte[OutputFormat.BufferSize];
    private readonly byte[] _blankFrame = new byte[OutputFormat.BufferSize];

    private SoftcamCamera? _virtualCamera;
    private int _previewPending;
    private int _frameCount;
    private long _byteCount;
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly SemaphoreSlim _switchLock = new(1, 1);
    private LocalCamera? _camera;
    private int _cameraSize;
    private int _outputCount;
    private long _replacedBefore;
    private volatile VideoSourceItem _source = VideoSourceItem.Phone;
    private string _phoneStatus = string.Empty;
    private volatile bool _outputEnabled;
    private volatile bool _phoneConnected;
    private volatile bool _cameraRunning;
    private Func<string> _virtualCameraText = () => string.Empty;

    public SourcesViewModel Sources { get; }

    public BackgroundsViewModel Backgrounds { get; }

    public TeleportStylesViewModel TeleportStyles { get; }

    public TeleportTriggersViewModel TeleportTriggers { get; }

    public UpdatesViewModel Updates { get; }

    public MainViewModel()
    {
        Preview = _previewBitmap;
        Status = Loc.T("App.Starting");
        Stats = string.Empty;
        VirtualCameraStatus = string.Empty;

        Sources = new SourcesViewModel(_settings);
        Sources.StatusChanged += s => _dispatcher.BeginInvoke(() => Status = s);
        Sources.SourceChanged += item => _ = SwitchSourceAsync(item);

        Backgrounds = new BackgroundsViewModel(_pipeline, _settings, new FilePickerService());
        Backgrounds.StatusChanged += s => _dispatcher.BeginInvoke(() => Status = s);

        // One gate for every trigger (seal, hotkeys, T / F11 in the window, the button): see TeleportController.
        _teleportController = new TeleportController(_pipeline.Teleport, () => new TeleportReadiness(
            CompositorReady: Backgrounds.IsTeleportReady,
            PlateAvailable: Backgrounds.HasCustomBackground || Backgrounds.PlateUsable,
            Calibrating: Backgrounds.IsCalibrating));
        _pipeline.Teleport.StateChanged += OnTeleportStateChanged;
        _noticeTimer.Tick += (_, _) =>
        {
            _noticeTimer.Stop();
            _notice = null;
            UpdatePreviewNotice();
        };

        TeleportStyles = new TeleportStylesViewModel(_pipeline.Teleport, _settings);
        TeleportTriggers = new TeleportTriggersViewModel(_settings, _pipeline, Backgrounds, _dispatcher);
        TeleportTriggers.TriggerRequested += source => _dispatcher.BeginInvoke(() => StartTeleport(source));
        Updates = new UpdatesViewModel(_settings);
        Backgrounds.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(BackgroundsViewModel.IsTeleportReady) or nameof(BackgroundsViewModel.PlateUsable))
            {
                _dispatcher.BeginInvoke(() =>
                {
                    TeleportCommand.NotifyCanExecuteChanged();
                    OnPropertyChanged(nameof(TeleportHint));
                });
            }
        };

        _pipeline.StageFailed += message => _dispatcher.BeginInvoke(() =>
        {
            // The compositor is rebuilt; the teleport state and the room plate are left alone.
            Backgrounds.Recover();
            Status = message;
        });
        _pipeline.FrameReady += OnFrameComposed;
        _statsTimer.Tick += (_, _) =>
        {
            UpdateStats();
            UpdateVirtualCameraUsage();
            Backgrounds.RefreshStatus();
        };
        Loc.LanguageChanged += OnLanguageChanged;
    }

    [ObservableProperty]
    public partial ImageSource Preview { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; }

    [ObservableProperty]
    public partial string Stats { get; set; }

    /// <summary>A line over the preview (never in the video): the person is hidden and how to come back, or why a trigger was refused.</summary>
    [ObservableProperty]
    public partial string PreviewNotice { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VirtualCameraStatus { get; set; }

    [ObservableProperty]
    public partial bool IsVirtualCameraActive { get; set; }

    [ObservableProperty]
    public partial bool IsVirtualCameraInUse { get; set; }

    public string? ActivePanel
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;

            OnPropertyChanged(nameof(IsPanelOpen));
            OnPropertyChanged(nameof(IsBackgroundsPanel));
            OnPropertyChanged(nameof(IsTeleportPanel));
            OnPropertyChanged(nameof(IsHelpPanel));
            OnPropertyChanged(nameof(IsSettingsPanel));
        }
    }

    public bool IsPanelOpen => ActivePanel is not null;
    public bool IsBackgroundsPanel => ActivePanel == "Backgrounds";
    public bool IsTeleportPanel => ActivePanel == "Teleport";
    public bool IsHelpPanel => ActivePanel == "Help";
    public bool IsSettingsPanel => ActivePanel == "Settings";

    public string TeleportHint
    {
        get
        {
            if (!CanTeleport())
                return Loc.T("Teleport.HintNeedsBackground");
            bool needsPlate = !Backgrounds.HasCustomBackground && !_pipeline.Teleport.IsHiddenOrHiding && !Backgrounds.PlateUsable;
            return needsPlate
                ? Loc.T("Teleport.HintNeedsPlate")
                : Loc.T(Backgrounds.HasCustomBackground ? "Teleport.HintReady" : "Teleport.HintReadyRoom", TeleportTriggers.HotkeyText);
        }
    }

    public bool MirrorCameras
    {
        get => _settings.MirrorCameras;
        set
        {
            if (_settings.MirrorCameras == value) return;
            _settings.MirrorCameras = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool MirrorPhone
    {
        get => _settings.MirrorPhone;
        set
        {
            if (_settings.MirrorPhone == value) return;
            _settings.MirrorPhone = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool StartWithWindows
    {
        get => StartupService.IsEnabled;
        set
        {
            try
            {
                StartupService.SetEnabled(value);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
            {
                Status = Loc.T("Startup.Failed", ex.Message);
            }
            OnPropertyChanged();
        }
    }

    public bool StartMinimized
    {
        get => _settings.StartMinimized;
        set
        {
            if (_settings.StartMinimized == value) return;
            _settings.StartMinimized = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool RememberSession
    {
        get => _settings.RememberSession;
        set
        {
            if (_settings.RememberSession == value) return;
            _settings.RememberSession = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<LocalizedText> MattingDevices { get; } =
    [
        new(() => Loc.T("Matting.Gpu")),
        new(() => Loc.T("Matting.Cpu")),
    ];

    private static readonly string?[] LanguageCodes = [null, .. Loc.Languages.Select(l => l.Code)];

    public IReadOnlyList<LocalizedText> Languages { get; } =
    [
        new(() => Loc.T("Language.Auto")),
        .. Loc.Languages.Select(l => new LocalizedText(() => l.NativeName)),
    ];

    public int LanguageIndex
    {
        get => Math.Max(0, Array.IndexOf(LanguageCodes, _settings.Language));
        set
        {
            if (value < 0 || value >= LanguageCodes.Length || LanguageCodes[value] == _settings.Language) return;
            _settings.Language = LanguageCodes[value];
            _settings.Save();
            OnPropertyChanged();
            Loc.SetLanguage(_settings.Language);
        }
    }

    public int MattingDeviceIndex
    {
        get => _settings.UseGpu ? 0 : 1;
        set
        {
            if (value < 0) return;
            bool useGpu = value == 0;
            if (_settings.UseGpu == useGpu) return;
            _settings.UseGpu = useGpu;
            _settings.Save();
            OnPropertyChanged();
            _ = Backgrounds.ReloadModelAsync();
        }
    }

    public string AppVersion { get; } = "Corbie " + (Assembly.GetEntryAssembly()?
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? string.Empty);

    public void Start()
    {
        if (!_settings.RememberSession)
        {
            _settings.LastBackground = null;
            _settings.LastSource = null;
        }

        StartVirtualCamera();
        _statsTimer.Start();
        Backgrounds.Load();
        TeleportStyles.Load();
        _ = Sources.LoadAsync();
        Updates.Start();
    }

    /// <summary>Opens the phone input (idempotent). Failure to bind a port is reported, not fatal.</summary>
    private void StartPhoneInput()
    {
        if (_receiver is not null) return;

        var receiver = new FrameReceiver(Ports.Frames);
        receiver.FrameReceived += OnFrameReceived;
        receiver.Connected += () =>
        {
            _phoneConnected = true;
            NotifySourceState();
        };
        receiver.Disconnected += () =>
        {
            _phoneConnected = false;
            NotifySourceState();
            if (_source.IsPhone)
                ClearOutput();
        };
        receiver.StatusChanged += s => _dispatcher.BeginInvoke(() =>
        {
            _phoneStatus = s;
            if (_source.IsPhone)
                Status = s;
        });

        DiscoveryResponder? discovery = null;
        try
        {
            discovery = new DiscoveryResponder(Ports.Frames);
            receiver.Start();
            discovery.Start();
        }
        catch (SocketException ex)
        {
            discovery?.Dispose();
            receiver.Dispose();
            Status = Loc.T("Phone.Error", ex.Message);
            return;
        }

        _receiver = receiver;
        _discovery = discovery;
    }

    private void StopPhoneInput()
    {
        _phoneConnected = false;
        _phoneStatus = string.Empty;
        var receiver = Interlocked.Exchange(ref _receiver, null);
        var discovery = Interlocked.Exchange(ref _discovery, null);
        receiver?.Dispose();
        discovery?.Dispose();
    }

    [RelayCommand]
    private void RotateRight() => _pipeline.RotateClockwise();

    [RelayCommand]
    private void RotateLeft() => _pipeline.RotateCounterClockwise();

    [RelayCommand]
    private void Mirror() => _pipeline.ToggleMirror();

    [RelayCommand]
    private void ResetImage()
    {
        _pipeline.ResetRotation();
        _pipeline.SetMirror(DefaultMirror(_source));
    }

    [RelayCommand]
    private void TogglePanel(string panel) => ActivePanel = ActivePanel == panel ? null : panel;

    [RelayCommand]
    private void OpenRepository() =>
        Process.Start(new ProcessStartInfo(AppLinks.RepositoryUrl) { UseShellExecute = true });

    [RelayCommand]
    private void OpenSupport() =>
        Process.Start(new ProcessStartInfo("https://buycoffee.to/laos144") { UseShellExecute = true });

    private bool DefaultMirror(VideoSourceItem source) => source.IsPhone ? _settings.MirrorPhone : _settings.MirrorCameras;

    private void StartVirtualCamera()
    {
        Loc.VirtualCameraName = SoftcamCamera.RegisteredName();
        try
        {
            _virtualCamera = new SoftcamCamera();
            _virtualCameraText = () => Loc.T(IsVirtualCameraInUse ? "VirtualCam.InUse" : "VirtualCam.Active");
            IsVirtualCameraActive = true;
        }
        catch (DllNotFoundException)
        {
            _virtualCameraText = () => Loc.T("VirtualCam.Missing");
        }
        catch (InvalidOperationException ex)
        {
            _virtualCameraText = () => Loc.T("VirtualCam.Error", ex.Message);
        }
        VirtualCameraStatus = _virtualCameraText();
    }

    private void OnLanguageChanged()
    {
        VirtualCameraStatus = _virtualCameraText();
        OnPropertyChanged(nameof(TeleportHint));
        Backgrounds.RefreshTexts();
        UpdatePreviewNotice();

        if (_source.IsPhone)
            Status = string.IsNullOrEmpty(_phoneStatus) ? Loc.T("Phone.Waiting") : _phoneStatus;
        else if (_camera is not null)
            Status = Loc.T("Camera.Active", _source.Name);
    }

    [RelayCommand(CanExecute = nameof(CanTeleport))]
    private void Teleport() => StartTeleport(TeleportTriggersViewModel.TriggerSource.Window);

    /// <summary>
    /// The effect can run: a custom background is active, or real-room mode is on and the model is loaded. A hidden
    /// person can always ask to come back, even while the compositor is being rebuilt.
    /// </summary>
    private bool CanTeleport() => Backgrounds.IsTeleportReady || _pipeline.Teleport.IsHiddenOrHiding;

    /// <summary>
    /// Single entry point for every trigger (hand seal, hotkeys, T / F11 in the window, button). The controller
    /// decides - and says why when it refuses (no calibrated room yet, calibration running, not ready): a refusal is
    /// shown and heard, never silent, and never replaced by a blurred guess.
    /// </summary>
    private void StartTeleport(TeleportTriggersViewModel.TriggerSource source)
    {
        var outcome = _teleportController.Request(source.ToString());
        TriggerLog.Write("teleport", $"{outcome};source={source};state={_pipeline.Teleport.Current}");

        string? refusal = outcome switch
        {
            TeleportOutcome.NoPlate => "Teleport.NeedsPlate",
            TeleportOutcome.Calibrating => "Teleport.Calibrating",
            TeleportOutcome.NotReady => "Teleport.NotReady",
            _ => null,
        };
        if (refusal is null) return;

        string text = Loc.T(refusal);
        Status = text;
        ShowNotice(text);
        SystemSounds.Beep.Play();
    }

    private void OnTeleportStateChanged(TeleportEffect.State from, TeleportEffect.State to, string reason)
    {
        TriggerLog.Write("state", $"{from}->{to};{reason}");
        _dispatcher.BeginInvoke(() =>
        {
            UpdatePreviewNotice();
            TeleportCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(TeleportHint));
        });
    }

    private void ShowNotice(string text)
    {
        _notice = text;
        UpdatePreviewNotice();
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    private void UpdatePreviewNotice() => PreviewNotice = !string.IsNullOrEmpty(_notice)
        ? _notice
        : _pipeline.Teleport.Current == TeleportEffect.State.Gone
            ? Loc.T("Teleport.HiddenBanner", TeleportTriggers.HotkeyText)
            : string.Empty;

    /// <summary>Gives the hotkey service the window handle. Call from the window's SourceInitialized.</summary>
    public void AttachWindow(Window window) => TeleportTriggers.AttachWindow(window);

    private async Task SwitchSourceAsync(VideoSourceItem item)
    {
        await _switchLock.WaitAsync();
        try
        {
            _source = item;
            TriggerLog.Write("source", $"selected;phone={item.IsPhone};name={item.Name}");
            Backgrounds.SetSource(item.Id);   // the clean room plate belongs to one camera
            await StopCameraAsync();
            NotifySourceState();
            ClearOutput();
            _pipeline.ResetRotation();
            _pipeline.SetMirror(DefaultMirror(item));

            if (item.IsPhone)
            {
                StartPhoneInput();
                if (_receiver is not null)
                    Status = string.IsNullOrEmpty(_phoneStatus) ? Loc.T("Phone.Waiting") : _phoneStatus;
                return;
            }

            StopPhoneInput();
            Status = Loc.T("Camera.Starting", item.Name);
            var camera = new LocalCamera();
            camera.FrameArrived += OnCameraFrame;
            camera.Failed += message =>
            {
                _cameraRunning = false;
                NotifySourceState();
                ClearOutput();
                _dispatcher.BeginInvoke(() => Status = Loc.T("Camera.Stopped", message));
            };

            try
            {
                await camera.StartAsync(item.Id);
                TriggerLog.Write("source", $"camera-started;name={item.Name}");
                _camera = camera;
                _cameraRunning = true;
                NotifySourceState();
                Status = Loc.T("Camera.Active", item.Name);
            }
            catch (Exception ex)
            {
                camera.FrameArrived -= OnCameraFrame;
                await camera.DisposeAsync();
                Status = Loc.T("Camera.StartFailed", ex.Message);
            }
        }
        finally
        {
            _switchLock.Release();
        }
    }

    private async Task StopCameraAsync()
    {
        if (_camera is null) return;

        _cameraRunning = false;
        _camera.FrameArrived -= OnCameraFrame;
        await _camera.DisposeAsync();
        _camera = null;
    }

    private void OnCameraFrame(byte[] bgra, int width, int height)
    {
        _cameraSize = (width << 16) | height;
        _outputEnabled = true;
        Interlocked.Increment(ref _frameCount);
        _pipeline.SubmitRaw(bgra, width, height);
    }

    private void OnFrameReceived(byte[] jpeg, int deviceRotation)
    {
        if (!_source.IsPhone) return;

        _outputEnabled = true;
        Interlocked.Increment(ref _frameCount);
        Interlocked.Add(ref _byteCount, jpeg.Length);
        _pipeline.Submit(jpeg, deviceRotation);
    }

    private void OnFrameComposed(byte[] frame)
    {
        if (!_outputEnabled) return;

        Interlocked.Increment(ref _outputCount);
        _virtualCamera?.Send(frame);

        if (Interlocked.Exchange(ref _previewPending, 1) == 1) return;

        Buffer.BlockCopy(frame, 0, _previewBuffer, 0, OutputFormat.BufferSize);
        _dispatcher.BeginInvoke(() =>
        {
            if (_outputEnabled)
            {
                _previewBitmap.WritePixels(
                    new Int32Rect(0, 0, OutputFormat.Width, OutputFormat.Height),
                    _previewBuffer, OutputFormat.Stride, 0);
            }
            Interlocked.Exchange(ref _previewPending, 0);
        });
    }

    public bool IsSourceConnected => _source.IsPhone ? _phoneConnected : _cameraRunning;

    private void NotifySourceState() =>
        _dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(IsSourceConnected)));

    private void ClearOutput()
    {
        _outputEnabled = false;
        _virtualCamera?.Send(_blankFrame);
        _dispatcher.BeginInvoke(() => _previewBitmap.WritePixels(
            new Int32Rect(0, 0, OutputFormat.Width, OutputFormat.Height),
            _blankFrame, OutputFormat.Stride, 0));
    }

    private void UpdateVirtualCameraUsage()
    {
        if (_virtualCamera is null) return;

        bool inUse;
        try
        {
            inUse = _virtualCamera.IsConnected;
        }
        catch (EntryPointNotFoundException)
        {
            return;
        }

        if (inUse == IsVirtualCameraInUse) return;
        IsVirtualCameraInUse = inUse;
        VirtualCameraStatus = _virtualCameraText();
    }

    private void UpdateStats()
    {
        var frames = Interlocked.Exchange(ref _frameCount, 0);
        var output = Interlocked.Exchange(ref _outputCount, 0);
        var bytes = Interlocked.Exchange(ref _byteCount, 0); 
        var size = Volatile.Read(ref _cameraSize);
        var bandwidth = _source.IsPhone
            ? $" · {bytes * 8 / 1_000_000.0:F1} Mb/s"
            : size == 0 ? string.Empty : $" · camera {size >> 16}×{size & 0xFFFF} → output {output}";
        Stats = Loc.T("Stats.Format", frames, bandwidth, _pipeline.ProcessingMs, _pipeline.MattingMs);

        var replaced = _pipeline.ReplacedFrames;
        var leak = Backgrounds.PlateLeak;
        TriggerLog.Write("perf", FormattableString.Invariant(
            $"in={frames};out={output};replaced={replaced - _replacedBefore};proc={_pipeline.ProcessingMs:F1};matting={_pipeline.MattingMs:F1};state={_pipeline.Teleport.Current};plate={(Backgrounds.PlateUsable ? 1 : 0)};mismatch={Backgrounds.PlateMismatch:F3};leak={leak.Mean:F2}/{leak.Max:F1}"));
        _replacedBefore = replaced;
    }

    public void Dispose()
    {
        _statsTimer.Stop();
        _noticeTimer.Stop();
        _pipeline.Teleport.StateChanged -= OnTeleportStateChanged;
        Loc.LanguageChanged -= OnLanguageChanged;
        if (_camera is { } camera)
        {
            camera.FrameArrived -= OnCameraFrame;
            Task.Run(() => camera.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(2));
        }
        StopPhoneInput();
        _virtualCamera?.Dispose();
        TeleportTriggers.Dispose();
        Backgrounds.Dispose();
        _pipeline.Dispose();
        Updates.InstallOnExit();
        Updates.Dispose();
    }
}