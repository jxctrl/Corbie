using OpenCvSharp;

namespace Vision.Desktop.Effects.Teleport;

public interface ITeleportStyle : IDisposable
{
    string Id { get; }
    string Name { get; }
    string Glyph { get; }
    double DurationSeconds { get; }

    /// <summary>
    /// Loads whatever the style needs (GPU device, shaders...) ahead of time, so starting the effect never
    /// stalls the video. Called on a background thread; safe to call more than once.
    /// </summary>
    void Prepare() { }

    void Begin(bool appearing);

    void Transform(Mat person, Mat weights, in TeleportFrame frame);

    void Overlay(Mat output, in TeleportFrame frame);
}
