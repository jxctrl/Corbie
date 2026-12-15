using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Vision.Mobile.Camera;
using Vision.Mobile.Localization;
using Vision.Mobile.Networking;
using Vision.Mobile.Services;

namespace Vision.Mobile.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public const string LanguageKey = "language";
    private const string ResolutionKey = "resolution";
    private const string QualityKey = "jpeg_quality";

    private readonly ICameraHost _camera;
    private readonly FrameSender _sender = new();
    private readonly string?[] _languageCodes = [null, .. Loc.Languages.Select(l => l.Code)];
    private Func<string> _status = () => Loc.T("Status_NotConnected");
    private int _frames;
    private bool _ready;

    public MainViewModel(ICameraHost camera)
    {
        _camera = camera;
        Status = _status();
        Stats = string.Empty;

        var height = Preferences.Default.Get(ResolutionKey, 720);
        SelectedResolution = Resolutions.FirstOrDefault(r => r.Height == height) ?? Resolutions[1];
        JpegQuality = Preferences.Default.Get(QualityKey, CameraSettings.JpegQuality);

        var language = Preferences.Default.Get(LanguageKey, string.Empty);
        SelectedLanguage = Languages[Math.Max(0, Array.IndexOf(_languageCodes, string.IsNullOrEmpty(language) ? null : language))];

        _sender.Disconnected += message => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (!IsConnected) return;
            Haptics.Play(HapticKind.Heavy);
            IsConnected = false;
            Stats = string.Empty;
            _camera.StopCamera();
            SetStatus(() => Loc.T("Status_ConnectionLost", message));
        });

        Loc.LanguageChanged += () =>
        {
            Status = _status();
            OnPropertyChanged(nameof(ConnectionText));
            OnPropertyChanged(nameof(ConnectButtonText));
        };

        _ready = true;
    }

    public IReadOnlyList<ResolutionOption> Resolutions { get; } = [new(640, 480), new(1280, 720), new(1920, 1080)];

    public IReadOnlyList<LocalizedText> Languages { get; } =
    [
        new(() => Loc.T("Language_Auto")),
        .. Loc.Languages.Select(l => new LocalizedText(() => l.NativeName)),
    ];

    public string AppVersion { get; } = "Corbie " + AppInfo.Current.VersionString;

    [ObservableProperty]
    public partial string Status { get; set; }

    [ObservableProperty]
    public partial string Stats { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectionText))]
    [NotifyPropertyChangedFor(nameof(ConnectButtonText))]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    public partial bool IsSettingsOpen { get; set; }

    [ObservableProperty]
    public partial ResolutionOption SelectedResolution { get; set; }

    [ObservableProperty]
    public partial double JpegQuality { get; set; }

    [ObservableProperty]
    public partial LocalizedText? SelectedLanguage { get; set; }

    public string ConnectionText => IsConnected ? Loc.T("Pill_Connected") : Loc.T("Status_NotConnected");

    public string ConnectButtonText => IsConnected ? Loc.T("Button_Disconnect") : Loc.T("Button_Connect");

    [RelayCommand]
    private async Task ToggleConnectionAsync()
    {
        Haptics.Play();

        if (IsConnected)
        {
            Disconnect();
            return;
        }

        try
        {
            SetStatus(() => Loc.T("Status_Searching"));
            var host = await DiscoveryClient.FindAsync();
            if (host is null)
            {
                Haptics.Play(HapticKind.Heavy);
                SetStatus(() => Loc.T("Status_NotFound"));
                return;
            }

            SetStatus(() => Loc.T("Status_Connecting", host.Name));
            await _sender.ConnectAsync(host.Address, host.Port);
            _frames = 0;
            IsConnected = true;
            Haptics.Play(HapticKind.Heavy);
            SetStatus(() => Loc.T("Status_Connected", host.Name));

            if (!await _camera.StartCameraAsync())
                SetStatus(() => Loc.T("Status_NoCamera"));
        }
        catch (Exception ex)
        {
            IsConnected = false;
            Haptics.Play(HapticKind.Heavy);
            SetStatus(() => Loc.T("Status_ConnectFailed", ex.Message));
        }
    }

    [RelayCommand]
    private void SwitchCamera()
    {
        Haptics.Play();
        _camera.SwitchCamera();
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        Haptics.Play();
        IsSettingsOpen = !IsSettingsOpen;
    }

    [RelayCommand]
    private void CloseSettings()
    {
        if (!IsSettingsOpen) return;

        Haptics.Play(HapticKind.Heavy);
        IsSettingsOpen = false;
    }

    [RelayCommand]
    private Task OpenRepositoryAsync() => Launcher.Default.OpenAsync("https://github.com/adamosmanski/Vision");

    partial void OnSelectedResolutionChanged(ResolutionOption value)
    {
        if (value is null) return;

        if (_ready) Haptics.Play();
        CameraSettings.Resolution = value;
        Preferences.Default.Set(ResolutionKey, value.Height);
        _camera.ApplyCameraSettings();
    }

    partial void OnJpegQualityChanged(double value)
    {
        CameraSettings.JpegQuality = (int)value;
        Preferences.Default.Set(QualityKey, (int)value);
    }

    partial void OnSelectedLanguageChanged(LocalizedText? value)
    {
        if (value is null) return;

        var index = Languages.ToList().IndexOf(value);
        if (index < 0) return;

        if (_ready) Haptics.Play();
        var code = _languageCodes[index];
        Preferences.Default.Set(LanguageKey, code ?? string.Empty);
        Loc.SetLanguage(code);
    }

    public void OnFrame(byte[] jpeg, int rotation)
    {
        _sender.Send(jpeg, rotation);

        if (++_frames % 30 == 0 && _sender.IsConnected)
        {
            var text = Loc.T("Stats_Format", _frames, CameraStats.JpegMs, _sender.Dropped, jpeg.Length / 1024);
            MainThread.BeginInvokeOnMainThread(() => Stats = text);
        }
    }

    private void Disconnect()
    {
        IsConnected = false;
        _sender.Dispose();
        _camera.StopCamera();
        Stats = string.Empty;
        SetStatus(() => Loc.T("Status_Disconnected"));
    }

    private void SetStatus(Func<string> text)
    {
        _status = text;
        Status = text();
    }
}
