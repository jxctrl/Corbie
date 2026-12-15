using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

using Vision.Desktop.ViewModels;

namespace Vision.Desktop.Tests;

/// <summary>
/// Cheap guards for things that otherwise only fail at runtime: a binding to a property that does not exist is
/// silently ignored by WPF, and a missing string key silently shows the key itself.
/// </summary>
public partial class UiContractTests
{
    private static string DesktopSource([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Vision.Desktop"));

    private static string Xaml => File.ReadAllText(Path.Combine(DesktopSource(), "Views", "MainWindow.xaml"));

    private static HashSet<string> NeutralKeys() =>
        Regex.Matches(File.ReadAllText(Path.Combine(DesktopSource(), "Localization", "Strings.resx")), "<data name=\"([^\"]+)\"")
            .Select(m => m.Groups[1].Value).ToHashSet();

    [GeneratedRegex(@"Binding (TeleportTriggers|TeleportStyles|Backgrounds)\.(\w+)")]
    private static partial Regex NestedBinding();

    [GeneratedRegex(@"\{loc:T ([\w.]+)\}")]
    private static partial Regex XamlKey();

    [GeneratedRegex(@"Loc\.T\(\s*""([\w.]+)""")]
    private static partial Regex CodeKey();

    [Fact]
    public void NestedBindingsInMainWindow_PointAtRealProperties()
    {
        var types = new Dictionary<string, Type>
        {
            ["TeleportTriggers"] = typeof(TeleportTriggersViewModel),
            ["TeleportStyles"] = typeof(TeleportStylesViewModel),
            ["Backgrounds"] = typeof(BackgroundsViewModel),
        };

        Assert.True(NestedBinding().Count(Xaml) > 20, "the binding pattern should find the panel's bindings");
        var missing = NestedBinding().Matches(Xaml)
            .Select(m => (Owner: m.Groups[1].Value, Name: m.Groups[2].Value))
            .Distinct()
            .Where(b => types[b.Owner].GetProperty(b.Name, BindingFlags.Public | BindingFlags.Instance) is null)
            .Select(b => $"{b.Owner}.{b.Name}")
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void XamlStringKeys_ExistInNeutralResources()
    {
        var keys = NeutralKeys();
        Assert.True(XamlKey().Count(Xaml) > 30, "the key pattern should find the window's strings");
        var missing = XamlKey().Matches(Xaml).Select(m => m.Groups[1].Value).Distinct().Where(k => !keys.Contains(k)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void CodeStringKeys_ExistInNeutralResources()
    {
        var keys = NeutralKeys();
        var missing = Directory.EnumerateFiles(DesktopSource(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => CodeKey().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Distinct()
            .Where(k => !keys.Contains(k))
            .ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void RemovedTexts_AreNotLeftInOtherLanguages()
    {
        // These two sentences used to say "needs a custom background"; stale translations would now be false.
        foreach (var file in Directory.EnumerateFiles(Path.Combine(DesktopSource(), "Localization"), "Strings.*.resx"))
        {
            if (file.EndsWith("Strings.pl.resx")) continue;
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("name=\"Ui.TeleportInfo\"", text);
            Assert.DoesNotContain("name=\"Teleport.HintNeedsBackground\"", text);
        }
    }
}
