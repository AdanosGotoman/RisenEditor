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
    public static void SetScene(LoadedScene? scene) => LoadedMeshRenderer.SetScene(scene);
}

public sealed class LoadedMeshData
{
    public sealed class Sub
    {
        public VertexPositionNormalTexture[] Vertices = Array.Empty<VertexPositionNormalTexture>();
        public uint[] Indices = Array.Empty<uint>();
        public string MaterialName = string.Empty;
        public byte[]? TextureDds;
    }
    public Sub[] SubMeshes = Array.Empty<Sub>();
    public Vector3 Center;
    public float Radius = 1f;
    public string SourceName = string.Empty;
}

public sealed class LoadedScene
{
    public sealed class Item
    {
        public LoadedMeshData Mesh = new LoadedMeshData();
        public Matrix4x4 Transform = Matrix4x4.Identity;
        public byte[]? TextureDds;
    }
    public readonly List<Item> Items = new List<Item>();
    public Vector3 Center;
    public float Radius = 1f;
}

internal sealed class LoadedMeshRenderer : ISceneLayer
{
    private const string Cmd = "drawLoadedMesh";
    internal static SceneLayer Registration { get; } = new(
        [new DrawCommand(Cmd, "Draw loaded mesh")], device => new LoadedMeshRenderer(device));

    private static LoadedMeshData? _pendingMesh;
    private static LoadedScene? _pendingScene;
    private static byte[]? _pendingDds;
    private static readonly object _lock = new();

    public static void SetMesh(LoadedMeshData? data)
    {
        lock (_lock) { _pendingMesh = data; _pendingScene = null; }
    }
    public static void SetScene(LoadedScene? scene)
    {
        lock (_lock) { _pendingScene = scene; _pendingMesh = null; }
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
    private readonly List<GpuItem> _sceneGpu = new();
    private LoadedMeshData? _current;
    private LoadedScene? _currentScene;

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
        LoadedMeshData? pendingMesh;
        LoadedScene? pendingScene;
        byte[]? pendingDds;
        lock (_lock) { pendingMesh = _pendingMesh; _pendingMesh = null; pendingScene = _pendingScene; _pendingScene = null; pendingDds = _pendingDds; _pendingDds = null; }
        if (pendingScene != null) UploadScene(pendingScene);
        else if (pendingMesh != null) Upload(pendingMesh);
        if (pendingDds != null) UploadTexture(pendingDds);

        _pipeline.Bind(frame.Context);
        frame.Context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        frame.Context.VSSetConstantBuffer(0, _transform.Buffer);
        frame.Context.PSSetSampler(0, _sampler);

        if (_sceneGpu.Count > 0 && _currentScene != null)
        {
            float s = _currentScene.Radius > 0.0001f ? 2.0f / _currentScene.Radius : 1.0f;
            Matrix4x4 baseWorld = Matrix4x4.CreateTranslation(-_currentScene.Center) * Matrix4x4.CreateScale(s) * Matrix4x4.CreateRotationY(frame.Time * 0.2f);
            for (int i = 0; i < _sceneGpu.Count; i++)
            {
                var gi = _sceneGpu[i];
                Matrix4x4 world = gi.Transform * baseWorld;
                _transform.Write(frame.Context, world * frame.Camera.CubeViewProjection(frame.Aspect));
                for (int j = 0; j < gi.Subs.Count; j++)
                {
                    var g = gi.Subs[j];
                    frame.Context.PSSetShaderResource(0, g.Srv ?? gi.Srv ?? _srv);
                    frame.Context.IASetVertexBuffer(0, g.VB, (uint)VertexPositionNormalTexture.SizeInBytes);
                    frame.Context.IASetIndexBuffer(g.IB, Format.R32_UInt, 0);
                    frame.Context.DrawIndexed(g.IndexCount, 0, 0);
                }
            }
            return;
        }

        if (_gpu.Count == 0) return;
        Matrix4x4 worldSingle = Matrix4x4.Identity;
        if (_current != null)
        {
            float s = _current.Radius > 0.0001f ? 2.0f / _current.Radius : 1.0f;
            worldSingle = Matrix4x4.CreateTranslation(-_current.Center) * Matrix4x4.CreateScale(s);
        }
        worldSingle = worldSingle * Matrix4x4.CreateRotationY(frame.Time * 0.5f);
        _transform.Write(frame.Context, worldSingle * frame.Camera.CubeViewProjection(frame.Aspect));
        for (int i = 0; i < _gpu.Count; i++)
        {
            var g = _gpu[i];
            frame.Context.PSSetShaderResource(0, g.Srv ?? _srv);
            frame.Context.IASetVertexBuffer(0, g.VB, (uint)VertexPositionNormalTexture.SizeInBytes);
            frame.Context.IASetIndexBuffer(g.IB, Format.R32_UInt, 0);
            frame.Context.DrawIndexed(g.IndexCount, 0, 0);
        }
    }

    private void Upload(LoadedMeshData data)
    {
        ClearScene();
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
            if (sm.TextureDds != null && sm.TextureDds.Length > 0)
            {
                try { g.Tex = DdsTextureLoader.LoadTexture(_device, sm.TextureDds); g.Srv = _device.CreateShaderResourceView(g.Tex); } catch { g.Srv = null; g.Tex?.Dispose(); g.Tex = null; }
            }
            _gpu.Add(g);
        }
    }

    private void UploadScene(LoadedScene scene)
    {
        ClearGpu();
        ClearScene();
        _currentScene = scene;
        for (int i = 0; i < scene.Items.Count; i++)
        {
            var item = scene.Items[i];
            var gi = new GpuItem { Transform = item.Transform };
            if (item.TextureDds != null && item.TextureDds.Length > 0)
            {
                try
                {
                    gi.Tex = DdsTextureLoader.LoadTexture(_device, item.TextureDds);
                    gi.Srv = _device.CreateShaderResourceView(gi.Tex);
                }
                catch { gi.Srv = null; gi.Tex?.Dispose(); gi.Tex = null; }
            }
            for (int s = 0; s < item.Mesh.SubMeshes.Length; s++)
            {
                var sm = item.Mesh.SubMeshes[s];
                if (sm.Vertices.Length == 0 || sm.Indices.Length == 0) continue;
                var g = new GpuSub();
                g.VB = _device.CreateBuffer(sm.Vertices, BindFlags.VertexBuffer);
                g.IB = _device.CreateBuffer(sm.Indices, BindFlags.IndexBuffer);
                g.IndexCount = (uint)sm.Indices.Length;
                if (sm.TextureDds != null && sm.TextureDds.Length > 0)
                {
                    try { g.Tex = DdsTextureLoader.LoadTexture(_device, sm.TextureDds); g.Srv = _device.CreateShaderResourceView(g.Tex); } catch { g.Srv = null; g.Tex?.Dispose(); g.Tex = null; }
                }
                gi.Subs.Add(g);
            }
            if (gi.Subs.Count > 0) _sceneGpu.Add(gi);
            else gi.Dispose();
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
        catch { }
    }

    private void ClearGpu()
    {
        for (int i = 0; i < _gpu.Count; i++) _gpu[i].Dispose();
        _gpu.Clear();
        _current = null;
    }
    private void ClearScene()
    {
        for (int i = 0; i < _sceneGpu.Count; i++) _sceneGpu[i].Dispose();
        _sceneGpu.Clear();
        _currentScene = null;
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
        ClearScene();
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
        public ID3D11Texture2D? Tex;
        public ID3D11ShaderResourceView? Srv;
        public void Dispose() { IB?.Dispose(); VB?.Dispose(); Srv?.Dispose(); Tex?.Dispose(); }
    }
    private sealed class GpuItem : IDisposable
    {
        public Matrix4x4 Transform = Matrix4x4.Identity;
        public readonly List<GpuSub> Subs = new List<GpuSub>();
        public ID3D11Texture2D? Tex;
        public ID3D11ShaderResourceView? Srv;
        public void Dispose()
        {
            for (int i = 0; i < Subs.Count; i++) Subs[i].Dispose();
            Subs.Clear();
            Srv?.Dispose(); Tex?.Dispose();
        }
    }
}
