using System.IO;
using System.Text.Json;

namespace Vision.Desktop.Settings;

public sealed class AppSettings
{
    public string? LastBackground { get; set; }

    public string? TeleportStyle { get; set; }

    public string? TeleportColor { get; set; }

    public string? LastSource { get; set; }

    /// <summary>
    /// True once the user picked a source in the list. <see cref="LastSource"/> is only restored then: before this
    /// existed the app stored whatever it had selected itself (the phone input, or a phone-linked virtual camera),
    /// so an old value says nothing about what the user wants, and the built-in camera is the default instead.
    /// </summary>
    public bool LastSourceIsUserChoice { get; set; }

    public bool MirrorCameras { get; set; } = true;

    public bool MirrorPhone { get; set; }

    public bool StartMinimized { get; set; }

    public bool RememberSession { get; set; } = true;

    public bool UseGpu { get; set; } = true;

    /// <summary>Teleport without a custom background: the real room is remembered and shown instead of the person.</summary>
    public bool RealRoomTeleport { get; set; } = true;

    /// <summary>Trigger the teleport with a hand seal held in front of the camera.</summary>
    public bool SealEnabled { get; set; } = true;

    public string SealKind { get; set; } = "Tiger";

    /// <summary>0 = strict (fewest false triggers) .. 1 = permissive.</summary>
    public double SealSensitivity { get; set; } = 0.5;

    public double SealHoldSeconds { get; set; } = 0.6;

    /// <summary>Feature vector of the user-recorded seal (see HandSealRecognizer.CustomTemplate).</summary>
    public string? CustomSeal { get; set; }

    public bool HotkeyEnabled { get; set; } = true;

    /// <summary>Global hotkey, e.g. "Ctrl+Shift+V".</summary>
    public string Hotkey { get; set; } = "Ctrl+Shift+V";

    /// <summary>F11 as a second, fixed backup shortcut for the same toggle (system-wide, so it also works from other apps).</summary>
    public bool BackupHotkeyEnabled { get; set; } = true;

    public int CrowCount { get; set; } = 340;

    public bool CrowRedFlash { get; set; } = true;

    public string? Language { get; set; }

    /// <summary>0 = install automatically, 1 = only notify, 2 = off. A new installation only notifies: nothing is downloaded or run without a click.</summary>
    public int UpdateMode { get; set; } = 1;

    public DateTime? LastUpdateCheck { get; set; }

    public string? SkippedVersion { get; set; }

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(AppPaths.SettingsFile)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.UserData);
            File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}