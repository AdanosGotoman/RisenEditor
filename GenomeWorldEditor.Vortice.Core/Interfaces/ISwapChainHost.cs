using System.Drawing;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace GenomeWorldEditor.Dx11.Interfaces;

/// <summary>Connects a viewport to the presentation surface supplied by the UI.</summary>
public interface ISwapChainHost
{
    /// <summary>The current drawable size in physical pixels.</summary>
    Size PixelSize { get; }

    /// <summary>
    /// Creates and attaches a swap chain with a BGRA8 render target at the supplied pixel size.
    /// The caller owns the returned swap chain. The host owns the UI surface and its lifetime.
    /// </summary>
    IDXGISwapChain1 CreateSwapChain(IDXGIFactory2 factory, ID3D11Device1 device, Size pixelSize);
}
