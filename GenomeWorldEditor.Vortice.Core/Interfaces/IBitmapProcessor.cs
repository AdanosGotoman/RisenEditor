using Vortice.WIC;

namespace GenomeWorldEditor.Dx11.Interfaces;

/// <summary>
/// Handles pixel format conversion and bitmap processing.
/// </summary>
public interface IBitmapProcessor
{
    /// <summary>
    /// Processes bitmap data with optional scaling and format conversion.
    /// </summary>
    byte[] ProcessBitmap(
        IWICBitmapFrameDecode frame,
        int targetWidth,
        int targetHeight,
        Guid targetPixelFormat,
        int rowPitch);
}
