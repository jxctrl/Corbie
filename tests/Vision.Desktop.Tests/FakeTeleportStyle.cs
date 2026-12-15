using OpenCvSharp;

using Vision.Desktop.Effects;
using Vision.Desktop.Effects.Teleport;

namespace Vision.Desktop.Tests;

/// <summary>A teleport style that draws nothing and lasts as long as asked: for testing the state machine and the pipeline.</summary>
internal sealed class FakeTeleportStyle(double seconds) : ITeleportStyle
{
    public string Id => "fake";
    public string Name => "Fake";
    public string Glyph => "";
    public double DurationSeconds => seconds;
    public void Begin(bool appearing) { }
    public void Transform(Mat person, Mat weights, in TeleportFrame frame) { }
    public void Overlay(Mat output, in TeleportFrame frame) { }
    public void Dispose() { }
}
