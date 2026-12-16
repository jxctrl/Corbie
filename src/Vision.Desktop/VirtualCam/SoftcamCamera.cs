using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text;

using Microsoft.Win32;

using Vision.Desktop.Video;
using Vision.Desktop.Localization;

namespace Vision.Desktop.VirtualCam;

public sealed class SoftcamCamera : IDisposable
{
    /// <summary>The name Teams, Zoom, Meet, Discord and Telegram list for the virtual camera.</summary>
    public const string DeviceName = "Corbie Virtual Camera";

    /// <summary>The name the early 2.2.0 preview builds registered; a PC that still carries it must not offer it as an input either.</summary>
    private const string PreviewDeviceName = "Vision Virtual Camera";

    /// <summary>
    /// True for the app's own virtual camera, under the name softcam.dll registers itself with ("DirectShow Softcam"),
    /// the friendlier <see cref="DeviceName"/> or the name the preview builds used. It must never be offered as an
    /// input: reading it would feed the output back into the app.
    /// </summary>
    public static bool IsOwnDevice(string displayName) =>
        displayName.Contains("Softcam", StringComparison.OrdinalIgnoreCase) ||
        displayName.Contains(DeviceName, StringComparison.OrdinalIgnoreCase) ||
        displayName.Contains(PreviewDeviceName, StringComparison.OrdinalIgnoreCase);

    // softcam.dll registers one DirectShow filter instance; its FriendlyName is what applications list.
    private const string InstancesKey = @"SOFTWARE\Classes\CLSID\{860BB310-5D01-11d0-BD3B-00A0C911CE86}\Instance";
    private const string FilterClsid = "{AEF3B972-5FA5-4647-9571-358EB472BC9E}";

    /// <summary>
    /// The name the virtual camera is registered under on this machine: "DirectShow Softcam" as registered by
    /// softcam.dll, or "Corbie Virtual Camera" once the installer or tools\Rename-VirtualCamera.ps1 has renamed it.
    /// </summary>
    public static string RegisteredName()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var instances = hklm.OpenSubKey(InstancesKey);
            foreach (var name in instances?.GetSubKeyNames() ?? [])
            {
                using var instance = instances!.OpenSubKey(name);
                if (string.Equals(instance?.GetValue("CLSID") as string, FilterClsid, StringComparison.OrdinalIgnoreCase) &&
                    instance!.GetValue("FriendlyName") is string { Length: > 0 } friendly)
                    return friendly;
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Not readable: fall through to the stock name.
        }

        return Loc.StockVirtualCameraName;
    }

    private readonly nint _handle;
    private readonly Lock _lock = new();
    private bool _disposed;

    public SoftcamCamera()
    {
        _handle = SoftcamNative.scCreateCamera(OutputFormat.Width, OutputFormat.Height, OutputFormat.FrameRate);
        if (_handle == 0)
            throw new InvalidOperationException(Loc.T("VirtualCam.CreateFailed"));
    }

    public void Send(byte[] frame)
    {
        lock (_lock)
        {
            if (!_disposed)
                SoftcamNative.scSendFrame(_handle, frame);
        }
    }

    public bool IsConnected
    {
        get
        {
            lock (_lock)
            {
                return !_disposed && SoftcamNative.scIsConnected(_handle);
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            SoftcamNative.scDeleteCamera(_handle);
        }
    }
}