using System.Drawing;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace GenomeWorldEditor.Dx11.Rendering;

/// <summary>Creates a DXGI swap chain for a native window owned by the UI.</summary>
public static class HwndSwapChain
{
    public static IDXGISwapChain1 Create(
        IDXGIFactory2 factory, ID3D11Device1 device, nint hwnd, Size pixelSize, bool stretch)
    {
        if (hwnd == 0)
        {
            throw new InvalidOperationException("The swap chain requires a created window handle.");
        }

        var description = new SwapChainDescription1
        {
            Width = (uint)pixelSize.Width,
            Height = (uint)pixelSize.Height,
            Format = Format.B8G8R8A8_UNorm,
            BufferCount = 2,
            BufferUsage = Usage.RenderTargetOutput,
            SampleDescription = SampleDescription.Default,
            Scaling = stretch ? Scaling.Stretch : Scaling.None,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = AlphaMode.Ignore
        };
        var fullscreen = new SwapChainFullscreenDescription { Windowed = true };
        var swapChain = factory.CreateSwapChainForHwnd(device, hwnd, description, fullscreen);
        try
        {
            factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter);
            return swapChain;
        }
        catch
        {
            swapChain.Dispose();
            throw;
        }
    }
}
