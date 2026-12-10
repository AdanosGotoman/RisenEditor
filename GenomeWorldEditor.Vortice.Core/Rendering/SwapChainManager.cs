using System.Drawing;
using GenomeWorldEditor.Dx11.Interfaces;
using Vortice.Direct2D1;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace GenomeWorldEditor.Dx11.Rendering;

/// <summary>
/// Manages all swap-chain related resources for a single viewport.
/// </summary>
internal sealed class SwapChainManager : IDisposable
{
    private readonly IDXGISwapChain1 swapChain;
    private readonly SwapChainFlags flags;
    private Size bufferSize;

    public ID3D11RenderTargetView RenderTargetView { get; private set; } = null!;
    public ID3D11DepthStencilView DepthStencilView { get; private set; } = null!;
    public ID2D1RenderTarget RenderTarget2D { get; private set; } = null!;

    private SwapChainManager(IDXGISwapChain1 swapChain)
    {
        this.swapChain = swapChain;
        flags = swapChain.Description1.Flags;
    }

    /// <summary>
    /// Creates a fully initialised <see cref="SwapChainManager"/> for the given presentation host.
    /// </summary>
    public static SwapChainManager Create(
        ID3D11Device1 device,
        IDXGIFactory2 dxgiFactory,
        ID2D1Factory d2dFactory,
        ISwapChainHost host)
    {
        var hostSize = host.PixelSize;
        var size = new Size(Math.Max(1, hostSize.Width), Math.Max(1, hostSize.Height));
        var swapChain = host.CreateSwapChain(dxgiFactory, device, size);

        var viewport = new SwapChainManager(swapChain);
        try
        {
            viewport.CreateTargets(device, d2dFactory, size);
            return viewport;
        }
        catch
        {
            viewport.Dispose();
            throw;
        }
    }

    public void Resize(ID3D11Device1 device, ID3D11DeviceContext1 context, ID2D1Factory d2dFactory, Size size)
    {
        if (size == bufferSize)
            return;

        context.ClearState();
        ReleaseTargets();
        swapChain.ResizeBuffers(0, (uint)size.Width, (uint)size.Height, Format.Unknown, flags).CheckError();
        CreateTargets(device, d2dFactory, size);
    }

    private void CreateTargets(ID3D11Device1 device, ID2D1Factory d2dFactory, Size size)
    {
        using var backBuffer = swapChain.GetBuffer<ID3D11Texture2D>(0);
        RenderTargetView = device.CreateRenderTargetView(backBuffer);

        using var depthTexture = device.CreateTexture2D(
            Format.D32_Float, (uint)size.Width, (uint)size.Height, 1, 1, null, BindFlags.DepthStencil);
        DepthStencilView = device.CreateDepthStencilView(
            depthTexture, new DepthStencilViewDescription(depthTexture, DepthStencilViewDimension.Texture2D));

        var properties = new RenderTargetProperties
        {
            Type = RenderTargetType.Default,
            DpiX = 96,
            DpiY = 96,
            PixelFormat = Vortice.DCommon.PixelFormat.Premultiplied
        };
        using var surface = swapChain.GetBuffer<IDXGISurface>(0);
        RenderTarget2D = d2dFactory.CreateDxgiSurfaceRenderTarget(surface, properties);
        bufferSize = size;
    }

    public void Present(bool waitForVBlank)
    {
        var result = waitForVBlank
            ? swapChain.Present(1, PresentFlags.None)
            : swapChain.Present(0, PresentFlags.DoNotWait);

        if (!waitForVBlank && result.Code == Vortice.DXGI.ResultCode.WasStillDrawing.Code)
        {
            return;
        }

        result.CheckError();
    }

    public void Dispose()
    {
        ReleaseTargets();
        swapChain.Dispose();
    }

    private void ReleaseTargets()
    {
        RenderTarget2D?.Dispose();
        DepthStencilView?.Dispose();
        RenderTargetView?.Dispose();
        RenderTarget2D = null!;
        DepthStencilView = null!;
        RenderTargetView = null!;
        bufferSize = Size.Empty;
    }
}
