using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Vision.Desktop.Services;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Windows = 0x8,
}

/// <summary>A keyboard shortcut such as Ctrl+Shift+V, stored in settings as its text form.</summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, Key Key)
{
    /// <summary>
    /// The default asked for by the feature. Note that Ctrl+Shift+V is "paste as plain text" in many apps
    /// (including Teams); as a global hotkey it overrides that shortcut everywhere while Corbie runs, which is
    /// why the key is configurable.
    /// </summary>
    public static readonly HotkeyGesture Default = new(HotkeyModifiers.Control | HotkeyModifiers.Shift, Key.V);

    /// <summary>The fixed backup shortcut: a bare function key (see <see cref="GlobalHotkeyService"/> with allowBareFunctionKey).</summary>
    public static readonly HotkeyGesture BackupKey = new(HotkeyModifiers.None, Key.F11);

    /// <summary>A global hotkey needs at least one modifier (a bare letter would block typing).</summary>
    public bool IsValid => Modifiers != HotkeyModifiers.None && Key != Key.None && !IsModifierKey(Key);

    /// <summary>A function key on its own never blocks typing, so it may be registered without a modifier where that was asked for.</summary>
    public bool IsBareFunctionKey => Modifiers == HotkeyModifiers.None && Key is >= Key.F1 and <= Key.F24;

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Windows)) parts.Add("Win");
        parts.Add(Key.ToString());
        return string.Join('+', parts);
    }

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var modifiers = HotkeyModifiers.None;
        var key = Key.None;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= HotkeyModifiers.Control; break;
                case "alt": modifiers |= HotkeyModifiers.Alt; break;
                case "shift": modifiers |= HotkeyModifiers.Shift; break;
                case "win" or "windows": modifiers |= HotkeyModifiers.Windows; break;
                default:
                    if (key != Key.None || !Enum.TryParse(part, ignoreCase: true, out key)) return false;
                    break;
            }
        }

        gesture = new HotkeyGesture(modifiers, key);
        return gesture.IsValid;
    }

    /// <summary>Builds a gesture from a key press in the capture box; null while only modifiers are down.</summary>
    public static HotkeyGesture? FromKeyPress(Key key, ModifierKeys modifiers)
    {
        if (IsModifierKey(key) || key == Key.None) return null;

        var mods = HotkeyModifiers.None;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Control;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Windows;
        return new HotkeyGesture(mods, key);
    }

    private static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.ImeProcessed or Key.DeadCharProcessed;
}

/// <summary>
/// System-wide hotkey (works while Teams or any other app has the focus, no clicking in Corbie needed),
/// registered with RegisterHotKey on the main window's handle. Registration can fail when another program
/// already owns the combination; that is reported, never ignored.
/// </summary>
public sealed class GlobalHotkeyService(int hotkeyId = GlobalHotkeyService.PrimaryId, bool allowBareFunctionKey = false) : IDisposable
{
    public const int PrimaryId = 0x5649; // "VI"
    public const int BackupId = 0x564A;

    private const int WmHotkey = 0x0312;
    private const uint NoRepeat = 0x4000;

    private HwndSource? _source;
    private IntPtr _handle;
    private bool _registered;

    /// <summary>Raised on the UI thread when the hotkey is pressed.</summary>
    public event Action? Pressed;

    public HotkeyGesture Current { get; private set; }

    public bool IsRegistered => _registered;

    /// <summary>Hooks the window's message loop. Call once the window has a handle (SourceInitialized).</summary>
    public void Attach(Window window)
    {
        _handle = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(_handle);
        _source?.AddHook(WndProc);
    }

    /// <summary>Registers <paramref name="gesture"/>, replacing the previous one. Returns false with a reason on failure.</summary>
    public bool TryRegister(HotkeyGesture gesture, out string? error)
    {
        error = null;
        Unregister();
        Current = gesture;
        if (_handle == IntPtr.Zero)
        {
            error = "window not ready";
            return false;
        }
        if (!gesture.IsValid && !(allowBareFunctionKey && gesture.IsBareFunctionKey))
        {
            error = "needs at least one modifier key";
            return false;
        }

        uint modifiers = (uint)gesture.Modifiers | NoRepeat;
        uint virtualKey = (uint)KeyInterop.VirtualKeyFromKey(gesture.Key);
        if (!RegisterHotKey(_handle, hotkeyId, modifiers, virtualKey))
        {
            int code = Marshal.GetLastWin32Error();
            error = code == 1409 ? "already used by another program" : $"Windows error {code}";
            return false;
        }

        _registered = true;
        return true;
    }

    public void Unregister()
    {
        if (!_registered) return;
        UnregisterHotKey(_handle, hotkeyId);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == hotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source?.RemoveHook(WndProc);
        _source = null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
