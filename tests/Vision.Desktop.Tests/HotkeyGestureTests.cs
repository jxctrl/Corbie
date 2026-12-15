using System.Windows.Input;

using Vision.Desktop.Services;

namespace Vision.Desktop.Tests;

public class HotkeyGestureTests
{
    [Fact]
    public void Default_IsCtrlShiftV()
    {
        Assert.Equal("Ctrl+Shift+V", HotkeyGesture.Default.ToString());
        Assert.True(HotkeyGesture.Default.IsValid);
    }

    [Theory]
    [InlineData("Ctrl+Shift+V")]
    [InlineData("Alt+F9")]
    [InlineData("Ctrl+Alt+Shift+Z")]
    [InlineData("Win+D1")]
    public void RoundTrip_Preserves_Gesture(string text)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out var again));
        Assert.Equal(gesture, again);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("V")]                 // no modifier: would block typing the letter
    [InlineData("Ctrl+Shift")]        // no key
    [InlineData("Ctrl+V+B")]          // two keys
    [InlineData("Ctrl+NotAKey")]
    public void Invalid_Text_IsRejected(string? text) =>
        Assert.False(HotkeyGesture.TryParse(text, out _));

    [Fact]
    public void KeyPress_BuildsGesture_OnlyForRealKeys()
    {
        Assert.Null(HotkeyGesture.FromKeyPress(Key.LeftCtrl, ModifierKeys.Control));
        Assert.Null(HotkeyGesture.FromKeyPress(Key.System, ModifierKeys.Alt));

        var gesture = HotkeyGesture.FromKeyPress(Key.V, ModifierKeys.Control | ModifierKeys.Shift);
        Assert.Equal(HotkeyGesture.Default, gesture);
    }
}
