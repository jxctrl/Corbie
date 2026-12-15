namespace Vision.Desktop.Effects;

/// <summary>
/// What the pipeline shows while the person is hidden but the compositor is not available (it failed, or is being
/// rebuilt): the empty room, never the camera.
/// </summary>
public interface IHiddenFrameSource
{
    /// <summary>
    /// Fills <paramref name="bgr"/> (1280x720, 24-bit BGR) with the clean room plate, oriented like the live picture.
    /// Returns false when there is no plate.
    /// </summary>
    bool TryFillHidden(byte[] bgr, bool mirror, int rotation);
}
