using Vortice.DXGI;

namespace GenomeWorldEditor.Dx11.Interfaces;

/// <summary>
/// Validates if a pixel format is supported by a Direct3D device.
/// </summary>
public interface IFormatValidator
{
    /// <summary>
    /// Validates and potentially adjusts the format based on device capabilities.
    /// Returns the final format to use or throws if no suitable format is available.
    /// </summary>
    /// <param name="originalPixelFormat">WIC pixel format that corresponds to the proposed Direct3D format.</param>
    /// <param name="proposedFormat">Direct3D format proposed for upload.</param>
    /// <param name="originalBpp">Bits per pixel of the proposed pixel layout.</param>
    (Format FinalFormat, Guid ConvertGuid, int Bpp) ValidateAndAdjustFormat(
        Guid originalPixelFormat, Format proposedFormat, int originalBpp);
}
