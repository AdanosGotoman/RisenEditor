using GenomeWorldEditor.Dx11.Interfaces;
using Vortice.WIC;

namespace GenomeWorldEditor.Dx11.TextureLoading;

/// <summary>
/// Processes bitmaps using WIC (Windows Imaging Component).
/// </summary>
public class WicBitmapProcessor : IBitmapProcessor
{
    private readonly IWICImagingFactory _wicFactory;

    public WicBitmapProcessor(IWICImagingFactory wicFactory)
    {
        ArgumentNullException.ThrowIfNull(wicFactory);
        _wicFactory = wicFactory;
    }

    public byte[] ProcessBitmap(
        IWICBitmapFrameDecode frame,
        int targetWidth,
        int targetHeight,
        Guid targetPixelFormat,
        int rowPitch)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (targetWidth <= 0 || targetHeight <= 0)
            throw new ArgumentException("Target dimensions must be positive");

        var sourceSize = frame.Size;
        if (sourceSize.Width == targetWidth && sourceSize.Height == targetHeight)
        {
            return ReadPixels(frame, targetPixelFormat, rowPitch);
        }

        using var scaler = _wicFactory.CreateBitmapScaler();
        scaler.Initialize(frame, (uint)targetWidth, (uint)targetHeight, BitmapInterpolationMode.Fant);
        return ReadPixels(scaler, targetPixelFormat, rowPitch);
    }

    private byte[] ReadPixels(
        IWICBitmapSource source,
        Guid targetPixelFormat,
        int rowPitch)
    {
        var sourcePixelFormat = source.PixelFormat;
        if (sourcePixelFormat == targetPixelFormat)
        {
            return CopyPixels(source, rowPitch);
        }

        using var converter = _wicFactory.CreateFormatConverter();

        if (!converter.CanConvert(sourcePixelFormat, targetPixelFormat))
            throw new InvalidOperationException(
                $"Cannot convert from {sourcePixelFormat} to {targetPixelFormat}");

        converter.Initialize(source, targetPixelFormat, BitmapDitherType.ErrorDiffusion,
            null, 0, BitmapPaletteType.MedianCut);

        return CopyPixels(converter, rowPitch);
    }

    private static byte[] CopyPixels(IWICBitmapSource source, int rowPitch)
    {
        var pixels = new byte[checked(rowPitch * source.Size.Height)];
        source.CopyPixels((uint)rowPitch, pixels);
        return pixels;
    }
}
