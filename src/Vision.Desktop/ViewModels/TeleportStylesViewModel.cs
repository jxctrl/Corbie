using System.Windows.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Vision.Desktop.Effects.Teleport;
using Vision.Desktop.Effects.Teleport.Styles;
using Vision.Desktop.Localization;
using Vision.Desktop.Settings;

namespace Vision.Desktop.ViewModels;

public sealed class TeleportStyleItem(ITeleportStyle style) : LocalizedText(() => style.Name)
{
    private static readonly Dictionary<string, string> Inspirations = new()
    {
        ["blink"] = "Dragon Ball Z",
        ["crows"] = "Naruto",
        ["beam"] = "Power Rangers",
        ["substitution"] = "Naruto",
        ["vortex"] = "Naruto",
        ["bamf"] = "X-Men",
        ["flash"] = "Naruto",
        ["portal"] = "Doctor Strange",
        ["leaves"] = "Naruto",
        ["apparition"] = "Harry Potter",
        ["lightning"] = "Thor",
        ["speed"] = "The Flash",
        ["rain"] = "The Matrix",
    };

    public string Id => style.Id;
    public string Glyph => style.Glyph;
    public string Inspiration => Inspirations.GetValueOrDefault(style.Id, string.Empty);
    public string Tooltip => string.IsNullOrEmpty(Inspiration) ? Name : $"{Name}\n{Loc.T("Ui.InspiredBy", Inspiration)}";
}

public sealed class TeleportColorItem(BeamColor color, Brush brush) : LocalizedText(() => color.Name)
{
    public BeamColor Color => color;
    public Brush Brush => brush;
}

public sealed partial class TeleportStylesViewModel(TeleportEffect teleport, AppSettings settings) : ObservableObject
{
    private const string DefaultStyleId = "crows";

    private readonly LightBeamTeleportStyle? _beam = teleport.Styles.OfType<LightBeamTeleportStyle>().FirstOrDefault();

    public IReadOnlyList<TeleportStyleItem> Items { get; } =
        teleport.Styles.Select(s => new TeleportStyleItem(s)).ToList();

    public IReadOnlyList<TeleportColorItem> Colors { get; } =
        LightBeamTeleportStyle.Colors.Select(c => new TeleportColorItem(c, ToBrush(c))).ToList();

    public TeleportStyleItem? SelectedItem
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || value is null) return;

            var style = teleport.Styles.First(s => s.Id == value.Id);
            teleport.Style = style;
            settings.TeleportStyle = value.Id;
            settings.Save();
            OnPropertyChanged(nameof(HasColors));
            OnPropertyChanged(nameof(HasCrowOptions));
            // Load the style's GPU resources now, off the video thread, so the first teleport does not stall.
            _ = Task.Run(() =>
            {
                try { style.Prepare(); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { /* the style falls back to its CPU path */ }
            });
        }
    }

    public TeleportColorItem? SelectedColor
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || value is null) return;

            if (_beam is not null)
                _beam.Color = value.Color;
            settings.TeleportColor = value.Color.Id;
            settings.Save();
        }
    }

    public bool HasColors => _beam is not null && SelectedItem?.Id == _beam.Id;

    public bool HasCrowOptions => SelectedItem?.Id == "crows";

    public void Load()
    {
        // First run: the crow substitution, not whichever style happens to be listed first.
        SelectedItem = Items.FirstOrDefault(i => i.Id == settings.TeleportStyle)
            ?? Items.FirstOrDefault(i => i.Id == DefaultStyleId)
            ?? Items[0];
        SelectedColor = Colors.FirstOrDefault(c => c.Color.Id == settings.TeleportColor) ?? Colors[0];
    }


    private static Brush ToBrush(BeamColor color)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)color.Bgr.Val2, (byte)color.Bgr.Val1, (byte)color.Bgr.Val0));
        brush.Freeze();
        return brush;
    }
}
