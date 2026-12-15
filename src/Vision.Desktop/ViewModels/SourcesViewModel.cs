using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Vision.Desktop.Settings;
using Vision.Desktop.Sources;
using Vision.Desktop.Localization;

namespace Vision.Desktop.ViewModels;

public sealed partial class SourcesViewModel(AppSettings settings) : ObservableObject
{
    private VideoSourceItem? _selected;
    private bool _refreshing;
    private bool _automatic;

    public ObservableCollection<VideoSourceItem> Items { get; } = [VideoSourceItem.Phone];

    public event Action<VideoSourceItem>? SourceChanged;
    public event Action<string>? StatusChanged;

    public VideoSourceItem? SelectedItem
    {
        get => _selected;
        set
        {
            if (_refreshing || value is null || ReferenceEquals(value, _selected)) return;

            _selected = value;
            OnPropertyChanged();
            if (!_automatic)
            {
                settings.LastSource = value.Id;
                settings.LastSourceIsUserChoice = true;
                settings.Save();
            }

            SourceChanged?.Invoke(value);
        }
    }

    public async Task LoadAsync()
    {
        await RefreshAsync();
        SelectAutomatically(ChooseInitialSource(Items, settings.LastSource, settings.LastSourceIsUserChoice));
    }

    /// <summary>Selects a source on the app's own initiative: it is used now but not remembered as the user's choice.</summary>
    private void SelectAutomatically(VideoSourceItem item)
    {
        _automatic = true;
        try
        {
            SelectedItem = item;
        }
        finally
        {
            _automatic = false;
        }
    }

    /// <summary>
    /// The source to start with: the one the user picked last time if it is still there, otherwise the computer's own
    /// camera, and only when there is no camera at all the phone input.
    /// </summary>
    internal static VideoSourceItem ChooseInitialSource(IReadOnlyCollection<VideoSourceItem> items, string? lastSource, bool lastSourceIsUserChoice)
    {
        if (lastSourceIsUserChoice && items.FirstOrDefault(i => i.Id == lastSource) is { } remembered)
            return remembered;

        return PickDefaultCamera(items) ?? VideoSourceItem.Phone;
    }

    /// <summary>
    /// The source used when nothing was remembered: the computer's own camera. The first real camera wins;
    /// phone-linked "virtual" cameras (Windows Phone Link, for example) are only used if nothing else exists.
    /// Returns null when there is no camera at all (the phone input is then the fallback).
    /// </summary>
    internal static VideoSourceItem? PickDefaultCamera(IEnumerable<VideoSourceItem> items)
    {
        var cameras = items.Where(i => !i.IsPhone).ToList();
        return cameras.FirstOrDefault(c => !c.Name.Contains("virtual", StringComparison.OrdinalIgnoreCase))
            ?? cameras.FirstOrDefault();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IReadOnlyList<CameraInfo> cameras;
        try
        {
            cameras = await LocalCamera.FindAllAsync();
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke(Loc.T("Sources.SearchFailed", ex.Message));
            return;
        }

        var selectedId = _selected?.Id;
        _refreshing = true;
        try
        {
            Items.Clear();
            Items.Add(VideoSourceItem.Phone);
            foreach (var camera in cameras)
                Items.Add(new VideoSourceItem(camera.Id, camera.Name, false));
        }
        finally
        {
            _refreshing = false;
        }

        if (selectedId is not null)
        {
            var match = Items.FirstOrDefault(i => i.Id == selectedId);
            if (match is not null)
            {
                _selected = match;
                OnPropertyChanged(nameof(SelectedItem));
            }
            else
            {
                // The camera that was in use is gone (unplugged): fall back to the built-in one, not the phone.
                SelectAutomatically(PickDefaultCamera(Items) ?? VideoSourceItem.Phone);
            }
        }

        StatusChanged?.Invoke(cameras.Count switch
        {
            0 => Loc.T("Sources.None"),
            1 => Loc.T("Sources.One"),
            _ => Loc.T("Sources.Many", cameras.Count),
        });
    }
}
