using System.Diagnostics;
using GenomeWorldEditor.Dx11.Interfaces;
using Vortice.Direct2D1;
using Vortice.Direct3D11;
using Vortice.Direct3D11.Debug;
using Vortice.DXGI;
using Vortice.DXGI.Debug;
using Vortice.Mathematics;

namespace GenomeWorldEditor.Dx11.Rendering;

internal sealed class Direct3D11(
    CameraSettings camera, ISceneVisibility visibility, IReadOnlyList<SceneLayer> layers, bool waitForVBlank)
    : IRenderer
{
    private ISwapChainHost leftHost = null!;
    private ISwapChainHost? rightHost;
    private ID3D11Device1 device = null!;
    private ID3D11DeviceContext1 deviceContext = null!;
    private ID2D1Factory d2dFactory = null!;
    private SwapChainManager leftViewport = null!;
    private SwapChainManager? rightViewport;
    private readonly List<ISceneLayer> sceneLayers = [];
    private Stopwatch? clock;
    private bool disposed;

#if DEBUG
    private ID3D11Debug? debugInterface;
    private DxgiInfoManager? infoManager;
#endif

    public RendererInfo OnInit(ISwapChainHost left, ISwapChainHost right)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (leftHost is not null)
            throw new InvalidOperationException("The renderer has already been initialised.");
        leftHost = left;
        rightHost = right;
        using IDXGIFactory2 dxgiFactory = DXGI.CreateDXGIFactory1<IDXGIFactory2>();
        d2dFactory = D2D1.D2D1CreateFactory<ID2D1Factory>();

        var deviceResult = DeviceFactory.CreateHardwareDevice();
        device = deviceResult.Device;
        deviceContext = deviceResult.DeviceContext;
#if DEBUG
        if (D3D11.SdkLayersAvailable())
        {
            if (Environment.GetEnvironmentVariable("D3D11_REPORT_LIVE_OBJECTS") == "1")
                debugInterface = device.QueryInterface<ID3D11Debug>();
            if (DXGI.DXGIGetDebugInterface1<IDXGIInfoQueue>(out var queue).Success)
                infoManager = new DxgiInfoManager(queue);
        }
#endif

        leftViewport = SwapChainManager.Create(device, dxgiFactory, d2dFactory, leftHost);
        if (!ReferenceEquals(leftHost, rightHost))
            rightViewport = SwapChainManager.Create(device, dxgiFactory, d2dFactory, rightHost);
        else
            rightHost = null;

        foreach (var layer in layers.OrderBy(layer => layer.DrawOrder))
            sceneLayers.Add(layer.Create(device));

        clock = Stopwatch.StartNew();
        return new RendererInfo(deviceResult.AdapterName, deviceResult.FeatureLevel.ToString(), deviceResult.Resolution);
    }

    public void OnRender()
    {
        if (disposed || clock is null)
            return;

        var time = (float)clock.Elapsed.TotalSeconds;
        if (rightViewport != null && rightHost != null)
            RenderViewport(time, rightViewport, rightHost, isLeftViewport: false);
        RenderViewport(time, leftViewport, leftHost, isLeftViewport: true);
#if DEBUG
        infoManager?.PrintMessages();
        infoManager?.Set();
#endif
    }

    private void RenderViewport(
        float time,
        SwapChainManager viewport,
        ISwapChainHost host,
        bool isLeftViewport)
    {
        var size = host.PixelSize;
        if (size.Width <= 0 || size.Height <= 0)
            return;

        viewport.Resize(device, deviceContext, d2dFactory, size);

        // Clear
        deviceContext.ClearRenderTargetView(viewport.RenderTargetView, new Vortice.Mathematics.Color4(0.12f, 0.12f, 0.12f, 1.0f));
        deviceContext.ClearDepthStencilView(viewport.DepthStencilView, DepthStencilClearFlags.Depth, 1.0f, 0);

        // Bind
        deviceContext.OMSetRenderTargets(viewport.RenderTargetView, viewport.DepthStencilView);
        deviceContext.RSSetViewport(new Viewport(size.Width, size.Height));
        deviceContext.RSSetScissorRect(size.Width, size.Height);

        var frame = new SceneFrame(deviceContext, viewport.RenderTarget2D, size, camera, time, isLeftViewport);
        foreach (var layer in sceneLayers)
            layer.Draw(in frame, visibility);

        viewport.Present(waitForVBlank);
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;

        deviceContext?.ClearState();
        leftViewport?.Dispose();
        rightViewport?.Dispose();

        for (int i = sceneLayers.Count - 1; i >= 0; i--)
            sceneLayers[i].Dispose();
        sceneLayers.Clear();
        d2dFactory?.Dispose();

        deviceContext?.Flush();
        deviceContext?.Dispose();
        device?.Dispose();
#if DEBUG
        // The reporter itself keeps the device alive until the report is complete.
        debugInterface?.ReportLiveDeviceObjects(ReportLiveDeviceObjectFlags.Detail | ReportLiveDeviceObjectFlags.IgnoreInternal);
        debugInterface?.Dispose();
        infoManager?.PrintMessages();
        infoManager?.Dispose();
#endif
    }
}
