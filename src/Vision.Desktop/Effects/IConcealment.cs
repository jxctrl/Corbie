using OpenCvSharp;

namespace Vision.Desktop.Effects;

public interface IConcealment : IDisposable
{
    bool LearnsWhileVisible { get; }

    void Observe(Mat frame, Mat personMask);

    /// <param name="repeated">The same frame and mask as the previous call (a slow camera's frame shown again): nothing new to learn, only the picture to redo.</param>
    void Render(Mat frame, Mat personMask, Mat scene, bool fullyHidden, bool repeated = false);

    void Reset();

    /// <summary>Tells the concealment how the live picture is oriented (mirror, rotation); only a recorded plate cares.</summary>
    void SetOrientation(bool mirror, int rotation) { }
}
