using System.Globalization;
using System.Resources;

namespace Vision.Desktop.Localization;

public sealed record LanguageInfo(string Code, string NativeName);

public static class Loc
{
    public const string Polish = "pl";
    public const string English = "en";
    private const string Chinese = "zh-Hans";

    public static IReadOnlyList<LanguageInfo> Languages { get; } =
    [
        new(Polish, "Polski"),
        new(English, "English"),
        new("fr", "Français"),
        new("de", "Deutsch"),
        new("es", "Español"),
        new("pt", "Português"),
        new("it", "Italiano"),
        new("cs", "Čeština"),
        new("tr", "Türkçe"),
        new("ja", "日本語"),
        new(Chinese, "简体中文"),
    ];

    private static readonly ResourceManager Resources = new("Vision.Desktop.Localization.Strings", typeof(Loc).Assembly);
    private static readonly CultureInfo SystemCulture = CultureInfo.CurrentUICulture;

    public static CultureInfo Culture { get; private set; } = CultureInfo.CurrentUICulture;

    public static event Action? LanguageChanged;

    public static void Initialize(string? language) => Apply(language);

    public static void SetLanguage(string? language)
    {
        if (Apply(language))
        {
            LocSource.Instance.Refresh();
            LanguageChanged?.Invoke();
        }
    }

    /// <summary>The name softcam.dll registers its camera under; the translated texts are written with it.</summary>
    public const string StockVirtualCameraName = "DirectShow Softcam";

    /// <summary>
    /// The name Teams, Zoom and friends list for the virtual camera right now. The texts that tell the user which
    /// camera to pick are written with <see cref="StockVirtualCameraName"/> and show this name instead, so they stay
    /// true after the camera has been renamed (installer or Rename-VirtualCamera.ps1).
    /// </summary>
    public static string VirtualCameraName { get; set; } = StockVirtualCameraName;

    public static string T(string key) => WithVirtualCameraName(Resources.GetString(key, Culture) ?? key, VirtualCameraName);

    internal static string WithVirtualCameraName(string text, string name) =>
        string.IsNullOrWhiteSpace(name) || name == StockVirtualCameraName
            ? text
            : text.Replace(StockVirtualCameraName, name, StringComparison.Ordinal);

    public static string T(string key, params object?[] args) => string.Format(Culture, T(key), args);

    private static bool Apply(string? language)
    {
        var culture = CultureInfo.GetCultureInfo(Resolve(language));
        if (Equals(culture, Culture)) return false;

        Culture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
        return true;
    }

    private static string Resolve(string? language)
    {
        if (language is not null && Languages.Any(l => l.Code == language))
            return language;

        var system = SystemCulture.TwoLetterISOLanguageName;
        if (system == "zh")
            return Chinese;

        return Languages.Any(l => l.Code == system) ? system : English;
    }
}
