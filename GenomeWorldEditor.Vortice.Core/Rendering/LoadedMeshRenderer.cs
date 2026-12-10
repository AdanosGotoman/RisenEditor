using System.Numerics;
using GenomeWorldEditor.Dx11.Geometry;
using GenomeWorldEditor.Dx11.Interfaces;
using GenomeWorldEditor.Dx11.TextureLoading;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Color = Vortice.Mathematics.Color;

namespace GenomeWorldEditor.Dx11.Rendering;

public static class MeshViewport
{
    public static void SetMesh(LoadedMeshData? data) => LoadedMeshRenderer.SetMesh(data);
    public static void SetTextureDds(byte[]? ddsBytes) => LoadedMeshRenderer.SetTextureDds(ddsBytes);
}

public sealed class LoadedMeshData
{
    public sealed class Sub
    {
        public VertexPositionNormalTexture[] Vertices = Array.Empty<VertexPositionNormalTexture>();
        public uint[] Indices = Array.Empty<uint>();
    }
    public Sub[] SubMeshes = Array.Empty<Sub>();
    public Vector3 Center;
    public float Radius = 1f;
}

/// <summary>Renders a mesh loaded at runtime (XMSH etc.).</summary>
internal sealed class LoadedMeshRenderer : ISceneLayer
{
    private const string Cmd = "drawLoadedMesh";
    internal static SceneLayer Registration { get; } = new(
        [new DrawCommand(Cmd, "Draw loaded mesh")], device => new LoadedMeshRenderer(device));

    private static LoadedMeshData? _pending;
    private static byte[]? _pendingDds;
    private static readonly object _lock = new();

    public static void SetMesh(LoadedMeshData? data)
    {
        lock (_lock) _pending = data;
    }
    public static void SetTextureDds(byte[]? ddsBytes)
    {
        lock (_lock) _pendingDds = ddsBytes;
    }

    private readonly ID3D11Device1 _device;
    private readonly ShaderPipeline _pipeline = null!;
    private readonly MatrixBuffer _transform = null!;
    private readonly ID3D11SamplerState _sampler = null!;
    private ID3D11Texture2D _tex = null!;
    private ID3D11ShaderResourceView _srv = null!;
    private readonly List<GpuSub> _gpu = new();
    private LoadedMeshData? _current;

    public LoadedMeshRenderer(ID3D11Device1 device)
    {
        _device = device;
        try
        {
            _pipeline = ShaderPipeline.Create(device, "Cube.hlsl", VertexPositionNormalTexture.InputElements);
            _transform = new MatrixBuffer(device);
            _sampler = device.CreateSamplerState(SamplerDescription.PointWrap);
            _tex = CreateCheckerboard(device);
            _srv = device.CreateShaderResourceView(_tex);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Draw(in SceneFrame frame, ISceneVisibility visibility)
    {
        if (!visibility.IsVisible(Cmd)) return;
        LoadedMeshData? pending;
        byte[]? pendingDds;
        lock (_lock) { pending = _pending; _pending = null; pendingDds = _pendingDds; _pendingDds = null; }
        if (pending != null) Upload(pending);
        if (pendingDds != null) UploadTexture(pendingDds);

        if (_gpu.Count == 0) return;

        Matrix4x4 world = Matrix4x4.Identity;
        // auto-fit: center and scale to radius ~2
        if (_current != null)
        {
            float s = _current.Radius > 0.0001f ? 2.0f / _current.Radius : 1.0f;
            world = Matrix4x4.CreateTranslation(-_current.Center) * Matrix4x4.CreateScale(s);
        }
        world = world * Matrix4x4.CreateRotationY(frame.Time * 0.5f);

        _pipeline.Bind(frame.Context);
        _transform.Write(frame.Context, world * frame.Camera.CubeViewProjection(frame.Aspect));
        frame.Context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        frame.Context.VSSetConstantBuffer(0, _transform.Buffer);
        frame.Context.PSSetShaderResource(0, _srv);
        frame.Context.PSSetSampler(0, _sampler);

        for (int i = 0; i < _gpu.Count; i++)
        {
            var g = _gpu[i];
            frame.Context.IASetVertexBuffer(0, g.VB, (uint)VertexPositionNormalTexture.SizeInBytes);
            frame.Context.IASetIndexBuffer(g.IB, Format.R32_UInt, 0);
            frame.Context.DrawIndexed(g.IndexCount, 0, 0);
        }
    }

    private void Upload(LoadedMeshData data)
    {
        ClearGpu();
        _current = data;
        for (int i = 0; i < data.SubMeshes.Length; i++)
        {
            var sm = data.SubMeshes[i];
            if (sm.Vertices.Length == 0 || sm.Indices.Length == 0) continue;
            var g = new GpuSub();
            g.VB = _device.CreateBuffer(sm.Vertices, BindFlags.VertexBuffer);
            g.IB = _device.CreateBuffer(sm.Indices, BindFlags.IndexBuffer);
            g.IndexCount = (uint)sm.Indices.Length;
            _gpu.Add(g);
        }
    }

    private void UploadTexture(byte[] ddsBytes)
    {
        try
        {
            var newTex = DdsTextureLoader.LoadTexture(_device, ddsBytes);
            var newSrv = _device.CreateShaderResourceView(newTex);
            _srv?.Dispose();
            _tex?.Dispose();
            _tex = newTex;
            _srv = newSrv;
        }
        catch
        {
            // keep previous texture on failure
        }
    }

    private void ClearGpu()
    {
        for (int i = 0; i < _gpu.Count; i++) _gpu[i].Dispose();
        _gpu.Clear();
        _current = null;
    }

    private static ID3D11Texture2D CreateCheckerboard(ID3D11Device1 device)
    {
        ReadOnlySpan<Color> pixels = stackalloc Color[16]
        {
            new(0xFFCCCCCC), new(0xFF666666), new(0xFFCCCCCC), new(0xFF666666),
            new(0xFF666666), new(0xFFCCCCCC), new(0xFF666666), new(0xFFCCCCCC),
            new(0xFFCCCCCC), new(0xFF666666), new(0xFFCCCCCC), new(0xFF666666),
            new(0xFF666666), new(0xFFCCCCCC), new(0xFF666666), new(0xFFCCCCCC),
        };
        return device.CreateTexture2D(pixels, Format.R8G8B8A8_UNorm, 4, 4);
    }

    public void Dispose()
    {
        ClearGpu();
        _srv?.Dispose();
        _tex?.Dispose();
        _sampler?.Dispose();
        _transform?.Dispose();
        _pipeline?.Dispose();
    }

    private sealed class GpuSub : IDisposable
    {
        public ID3D11Buffer VB = null!;
        public ID3D11Buffer IB = null!;
        public uint IndexCount;
        public void Dispose() { IB?.Dispose(); VB?.Dispose(); }
    }
}
