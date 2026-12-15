using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Vision.Desktop.Services;

public sealed record UpdateInfo(Version Version, string InstallerUrl, string PageUrl, long Size, string? Sha256);

public sealed partial class UpdateService : IDisposable
{
    private const string Owner = AppLinks.Owner;
    private const string Repository = AppLinks.Repository;
    private const string ReleasesUrl = $"https://api.github.com/repos/{Owner}/{Repository}/releases?per_page=20";
    private const string DownloadPrefix = $"https://github.com/{Owner}/{Repository}/releases/download/";
    private const int ErrorCancelled = 1223;

    private readonly HttpClient _http;

    public UpdateService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppLinks.Repository}/{CurrentVersion}");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static Version CurrentVersion { get; } = ReadCurrentVersion();

    public static bool IsInstalled => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    private static string DownloadFolder => Path.Combine(Path.GetTempPath(), AppLinks.Repository, "Updates");

    public async Task<UpdateInfo?> CheckAsync(CancellationToken cancellationToken = default)
    {
        var releases = await _http.GetFromJsonAsync<List<GitHubRelease>>(ReleasesUrl, cancellationToken) ?? [];

        foreach (var release in releases)
        {
            if (release.Draft || release.Prerelease) continue;

            foreach (var asset in release.Assets)
            {
                var match = InstallerName().Match(asset.Name);
                if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var version)) continue;
                if (!asset.DownloadUrl.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase)) continue;

                return version > CurrentVersion
                    ? new UpdateInfo(version, asset.DownloadUrl, release.PageUrl, asset.Size, ParseSha256(asset.Digest))
                    : null;
            }
        }

        return null;
    }

    public async Task<string> DownloadAsync(UpdateInfo update, IProgress<double>? progress, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(DownloadFolder);
        var target = Path.Combine(DownloadFolder, $"{AppLinks.InstallerPrefix}{update.Version.ToString(3)}.exe");

        if (File.Exists(target) && await IsValidAsync(target, update, cancellationToken))
        {
            progress?.Report(1);
            return target;
        }

        var partial = target + ".part";
        using (var response = await _http.GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? update.Size;

            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var destination = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

            var buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;
                if (total > 0)
                    progress?.Report((double)received / total);
            }
        }

        if (!await IsValidAsync(partial, update, cancellationToken))
        {
            File.Delete(partial);
            throw new InvalidDataException();
        }

        File.Move(partial, target, overwrite: true);
        return target;
    }

    public static bool Install(string installerPath, bool relaunch)
    {
        var arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS";
        if (relaunch)
            arguments += " /RELAUNCH=1";

        try
        {
            Process.Start(new ProcessStartInfo(installerPath, arguments) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return false;
        }
    }

    public static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(DownloadFolder)) return;

            foreach (var file in Directory.EnumerateFiles(DownloadFolder))
            {
                var match = InstallerName().Match(Path.GetFileName(file));
                if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var version) || version <= CurrentVersion)
                    File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static async Task<bool> IsValidAsync(string path, UpdateInfo update, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (update.Size > 0 && info.Length != update.Size) return false;
        if (update.Sha256 is null) return true;

        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return string.Equals(Convert.ToHexString(hash), update.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ParseSha256(string? digest) =>
        digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? digest["sha256:".Length..]
            : null;

    private static Version ReadCurrentVersion()
    {
        var text = Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
        return Version.TryParse(text, out var version) ? version : new Version(0, 0, 0);
    }

    [GeneratedRegex($@"^{AppLinks.InstallerPrefix}(\d+\.\d+\.\d+)\.exe$", RegexOptions.IgnoreCase)]
    private static partial Regex InstallerName();

    public void Dispose() => _http.Dispose();

    private sealed class GitHubRelease
    {
        [JsonPropertyName("html_url")] public string PageUrl { get; set; } = string.Empty;
        [JsonPropertyName("draft")] public bool Draft { get; set; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
        [JsonPropertyName("assets")] public List<GitHubAsset> Assets { get; set; } = [];
    }

    private sealed class GitHubAsset
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("browser_download_url")] public string DownloadUrl { get; set; } = string.Empty;
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("digest")] public string? Digest { get; set; }
    }
}
