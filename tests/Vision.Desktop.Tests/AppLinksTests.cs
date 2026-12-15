using System.Text.RegularExpressions;

namespace Vision.Desktop.Tests;

/// <summary>
/// The update check and the "About" link are built from <see cref="AppLinks"/>. A build that still carries a
/// placeholder owner would look for releases in the wrong place, so this fails until the real owner is set.
/// </summary>
public class AppLinksTests
{
    [Fact]
    public void Owner_is_a_real_github_login_not_a_placeholder()
    {
        Assert.DoesNotContain("__", AppLinks.Owner);
        Assert.Matches(new Regex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?$"), AppLinks.Owner);
    }

    [Fact]
    public void Urls_and_installer_name_are_consistent_with_the_project_identity()
    {
        Assert.Equal("Corbie", AppLinks.Repository);
        Assert.Equal($"https://github.com/{AppLinks.Owner}/Corbie", AppLinks.RepositoryUrl);
        Assert.Equal(AppLinks.RepositoryUrl + "/releases", AppLinks.ReleasesUrl);
        Assert.Equal("Corbie-Setup-", AppLinks.InstallerPrefix);
    }
}
