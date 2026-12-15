using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Vision.Desktop.Localization;
using Vision.Desktop.Services;
using Vision.Desktop.Settings;

namespace Vision.Desktop.ViewModels;

public enum UpdateMode
{
    Automatic,
    NotifyOnly,
    Off,
}

public enum UpdateState
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Ready,
    Failed,
}

public sealed partial class UpdatesViewModel : ObservableObject, IDisposable
{
    private const string ReleasesPage = AppLinks.ReleasesUrl;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(10);

    private readonly AppSettings _settings;
    private readonly UpdateService _service = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromHours(1) };

    private UpdateInfo? _update;
    private string? _installerPath;
    private string? _notice;
    private string? _error;
    private bool _installLaunched;

    public UpdatesViewModel(AppSettings settings)
    {
        _settings = settings;
        _timer.Tick += (_, _) => _ = CheckIfDueAsync();
        Loc.LanguageChanged += RefreshTexts;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBannerVisible), nameof(IsDownloading), nameof(IsPrimaryVisible),
        nameof(BannerText), nameof(PrimaryText), nameof(StatusText))]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand))]
    public partial UpdateState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BannerText))]
    public partial double DownloadProgress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBannerVisible))]
    public partial bool IsBannerDismissed { get; set; }

    public IReadOnlyList<LocalizedText> Modes { get; } =
    [
        new(() => Loc.T("Update.ModeAutomatic")),
        new(() => Loc.T("Update.ModeNotify")),
        new(() => Loc.T("Update.ModeOff")),
    ];

    public int ModeIndex
    {
        get => (int)Mode;
        set
        {
            if (value < 0 || value > (int)UpdateMode.Off || value == (int)Mode) return;
            _settings.UpdateMode = value;
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(BannerText));

            if (Mode == UpdateMode.Automatic && State == UpdateState.Available && UpdateService.IsInstalled)
                _ = DownloadAsync();
            else if (Mode != UpdateMode.Off)
                _ = CheckIfDueAsync();
        }
    }

    private UpdateMode Mode => Enum.IsDefined((UpdateMode)_settings.UpdateMode) ? (UpdateMode)_settings.UpdateMode : UpdateMode.Automatic;

    public bool IsBannerVisible => !IsBannerDismissed && State is UpdateState.Available or UpdateState.Downloading or UpdateState.Ready;

    public bool IsDownloading => State == UpdateState.Downloading;

    public bool IsPrimaryVisible => State is UpdateState.Available or UpdateState.Ready;

    public string BannerText => State switch
    {
        UpdateState.Available => _notice ?? Loc.T("Update.Available", VersionText),
        UpdateState.Downloading => Loc.T("Update.Downloading", VersionText, (int)Math.Round(DownloadProgress * 100)),
        UpdateState.Ready => _notice ?? Loc.T("Update.ReadyOnExit", VersionText),
        _ => string.Empty,
    };

    public string PrimaryText => State switch
    {
        UpdateState.Ready => Loc.T("Update.InstallNow"),
        _ when !UpdateService.IsInstalled => Loc.T("Update.Download"),
        _ => Loc.T("Update.Install"),
    };

    public string StatusText => State switch
    {
        UpdateState.Checking => Loc.T("Update.Checking"),
        UpdateState.UpToDate => Loc.T("Update.UpToDate", UpdateService.CurrentVersion.ToString(3)),
        UpdateState.Failed => Loc.T("Update.Failed", _error ?? string.Empty),
        UpdateState.Idle => string.Empty,
        _ => BannerText,
    };

    private string VersionText => _update?.Version.ToString(3) ?? string.Empty;

    public void Start()
    {
        UpdateService.CleanUp();
        _timer.Start();
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        await Task.Delay(FirstCheckDelay);
        await CheckIfDueAsync();
    }

    private async Task CheckIfDueAsync()
    {
        if (Mode == UpdateMode.Off) return;
        if (State is UpdateState.Checking or UpdateState.Available or UpdateState.Downloading or UpdateState.Ready) return;
        if (_settings.LastUpdateCheck is { } last && DateTime.UtcNow - last < CheckInterval) return;

        await CheckAsync(manual: false);
    }

    private bool CanCheckNow() => State is not (UpdateState.Checking or UpdateState.Downloading);

    [RelayCommand(CanExecute = nameof(CanCheckNow))]
    private Task CheckNowAsync() => CheckAsync(manual: true);

    private async Task CheckAsync(bool manual)
    {
        State = UpdateState.Checking;
        _notice = null;

        UpdateInfo? update;
        try
        {
            update = await _service.CheckAsync();
            _settings.LastUpdateCheck = DateTime.UtcNow;
            _settings.Save();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _error = ex.Message;
            State = manual ? UpdateState.Failed : UpdateState.Idle;
            return;
        }

        if (update is null)
        {
            _update = null;
            State = UpdateState.UpToDate;
            return;
        }

        if (!manual && _settings.SkippedVersion == update.Version.ToString(3))
        {
            State = UpdateState.Idle;
            return;
        }

        if (_update?.Version != update.Version)
            _installerPath = null;

        _update = update;
        IsBannerDismissed = false;

        if (Mode == UpdateMode.Automatic && UpdateService.IsInstalled)
            await DownloadAsync();
        else
            State = UpdateState.Available;
    }

    private async Task<bool> DownloadAsync()
    {
        if (_update is not { } update) return false;

        _notice = null;
        DownloadProgress = 0;
        State = UpdateState.Downloading;

        var progress = new Progress<double>(value => DownloadProgress = value);
        try
        {
            _installerPath = await _service.DownloadAsync(update, progress);
            State = UpdateState.Ready;
            return true;
        }
        catch (InvalidDataException)
        {
            _notice = Loc.T("Update.InvalidFile");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            _notice = Loc.T("Update.DownloadFailed", ex.Message);
        }

        State = UpdateState.Available;
        return false;
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (!UpdateService.IsInstalled)
        {
            OpenReleasePage();
            return;
        }

        if (State == UpdateState.Available && !await DownloadAsync()) return;
        if (State != UpdateState.Ready || _installerPath is null) return;

        if (UpdateService.Install(_installerPath, relaunch: true))
        {
            _installLaunched = true;
            Application.Current.Shutdown();
        }
        else
        {
            _notice = Loc.T("Update.Cancelled");
            RefreshTexts();
        }
    }

    [RelayCommand]
    private void OpenReleasePage() =>
        Process.Start(new ProcessStartInfo(_update?.PageUrl ?? ReleasesPage) { UseShellExecute = true });

    [RelayCommand]
    private void Skip()
    {
        if (_update is null) return;

        _settings.SkippedVersion = _update.Version.ToString(3);
        _settings.Save();
        _update = null;
        _installerPath = null;
        State = UpdateState.Idle;
    }

    [RelayCommand]
    private void Dismiss() => IsBannerDismissed = true;

    public void InstallOnExit()
    {
        if (_installLaunched || Mode != UpdateMode.Automatic) return;
        if (State != UpdateState.Ready || _installerPath is null || !File.Exists(_installerPath)) return;

        _installLaunched = UpdateService.Install(_installerPath, relaunch: false);
    }

    private void RefreshTexts()
    {
        OnPropertyChanged(nameof(BannerText));
        OnPropertyChanged(nameof(PrimaryText));
        OnPropertyChanged(nameof(StatusText));
    }

    public void Dispose()
    {
        _timer.Stop();
        Loc.LanguageChanged -= RefreshTexts;
        _service.Dispose();
    }
}
