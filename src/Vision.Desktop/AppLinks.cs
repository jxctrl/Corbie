namespace Vision.Desktop;

/// <summary>Where this build lives on GitHub: the "About" link and the release feed the updater reads.</summary>
internal static class AppLinks
{
    public const string Owner = "jxctrl";

    public const string Repository = "Corbie";

    /// <summary>Releases are matched by this file name: <c>Corbie-Setup-2.2.0.exe</c>.</summary>
    public const string InstallerPrefix = "Corbie-Setup-";

    public const string RepositoryUrl = "https://github.com/" + Owner + "/" + Repository;

    public const string ReleasesUrl = RepositoryUrl + "/releases";
}
