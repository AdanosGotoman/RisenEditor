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
    public enum GizmoModeKind { Move, Rotate, Scale }
    public static GizmoModeKind GizmoMode { get; set; } = GizmoModeKind.Move;
    public static bool ShowTextures { get; set; } = true;
    public static bool ShowWireframe { get; set; } = false;
    public static bool ShowBBox { get; set; } = false;
    public static bool ShowGizmo { get; set; } = false;
    public static int SceneVertexCount { get; internal set; }
    public static int SceneTriangleCount { get; internal set; }
    public static void SetMesh(LoadedMeshData? data) => LoadedMeshRenderer.SetMesh(data);
    public static void SetTextureDds(byte[]? ddsBytes) => LoadedMeshRenderer.SetTextureDds(ddsBytes);
    public static void SetScene(LoadedScene? scene) => LoadedMeshRenderer.SetScene(scene);
    public static LoadedScene? CurrentScene => LoadedMeshRenderer.CurrentScene;
    public static int Pick(float sx, float sy, float width, float height, CameraSettings cam) => LoadedMeshRenderer.Pick(sx, sy, width, height, cam);
    public static void Select(int index) => LoadedMeshRenderer.Select(index);
    public static void FocusSelected(CameraSettings cam) => LoadedMeshRenderer.FocusSelected(cam);
    public static void MoveSelected(System.Numerics.Vector3 delta) => LoadedMeshRenderer.MoveSelected(delta);
    public static void RotateSelected(int axis, float radians) => LoadedMeshRenderer.RotateSelected(axis, radians);
    public static void ScaleSelected(int axis, float factor) => LoadedMeshRenderer.ScaleSelected(axis, factor);
    public static int PickGizmoAxis(float sx, float sy, float width, float height, CameraSettings cam) => LoadedMeshRenderer.PickGizmoAxis(sx, sy, width, height, cam);
    public static System.Numerics.Vector3 AxisVector(int axis) => LoadedMeshRenderer.AxisVector(axis);
    public static System.Numerics.Vector2? ProjectWorld(System.Numerics.Vector3 world, float width, float height, CameraSettings cam) => LoadedMeshRenderer.ProjectWorld(world, width, height, cam);
    public static float AxisDragAmount(int axis, float mouseDx, float mouseDy, float width, float height, CameraSettings cam) => LoadedMeshRenderer.AxisDragAmount(axis, mouseDx, mouseDy, width, height, cam);
    public static void ClearScene() { LoadedMeshRenderer.ClearAll(); }
}

public sealed class LoadedMeshData
{
    public sealed class Sub
    {
        public VertexPositionNormalTexture[] Vertices = Array.Empty<VertexPositionNormalTexture>();
        public uint[] Indices = Array.Empty<uint>();
        public string MaterialName = string.Empty;
        public byte[]? TextureDds;
        public byte[]? SpecularDds;
        public byte[]? NormalDds;
        public bool Alpha;
        public bool AlphaBlend;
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
        public Vector3 WorldCenter;
        public float WorldRadius = 1f;
        public string Name = string.Empty;
    }
    public readonly List<Item> Items = new List<Item>();
    public Vector3 Center;
    public float Radius = 1f;
    public int SelectedIndex = -1;
}

internal sealed class LoadedMeshRenderer : ISceneLayer
{
    private const string Cmd = "drawLoadedMesh";
    internal static SceneLayer Registration { get; } = new(
        [new DrawCommand(Cmd, "Draw loaded mesh")], device => new LoadedMeshRenderer(device));

    private static LoadedMeshData? _pendingMesh;
    private static LoadedScene? _pendingScene;
    private static byte[]? _pendingDds;
    private static bool _pendingClear;
    private static readonly object _lock = new();
    private static LoadedScene? _activeScene;

    public static LoadedScene? CurrentScene { get { lock(_lock) return _activeScene; } }

    public static void SetMesh(LoadedMeshData? data)
    {
        lock (_lock) { _pendingMesh = data; _pendingScene = null; _activeScene = null; _pendingClear = data == null; }
    }
    public static void SetScene(LoadedScene? scene)
    {
        lock (_lock) { _pendingScene = scene; _pendingMesh = null; _activeScene = scene; _pendingClear = scene == null; }
    }
    public static void SetTextureDds(byte[]? ddsBytes)
    {
        lock (_lock) _pendingDds = ddsBytes;
    }
    public static void ClearAll()
    {
        lock (_lock) { _pendingClear = true; _pendingMesh = null; _pendingScene = null; _pendingDds = null; _activeScene = null; }
    }
    public static void Select(int index)
    {
        lock (_lock) { if (_activeScene != null) _activeScene.SelectedIndex = index; }
    }
    public static void FocusSelected(CameraSettings cam)
    {
        LoadedScene? s; LoadedMeshData? m;
        lock(_lock) { s = _activeScene; m = _current; }
        if (s != null)
        {
            if (s.SelectedIndex >= 0 && s.SelectedIndex < s.Items.Count)
            {
                var it = s.Items[s.SelectedIndex];
                cam.Target = it.WorldCenter;
                cam.Distance = Math.Max(2f, it.WorldRadius * 3f);
                return;
            }
            cam.Target = s.Center;
            cam.Distance = Math.Max(2f, s.Radius * 2.2f);
            return;
        }
        if (m != null)
        {
            cam.Target = m.Center;
            cam.Distance = Math.Max(2f, m.Radius * 2.5f);
        }
    }

    public static int PickGizmoAxis(float sx, float sy, float width, float height, CameraSettings cam)
    {
        LoadedScene? s; lock(_lock) s = _activeScene;
        if (s == null || s.SelectedIndex < 0 || s.SelectedIndex >= s.Items.Count) return -1;
        var it = s.Items[s.SelectedIndex];
        float size = Math.Max(0.5f, it.WorldRadius * 0.6f);
        Vector3 c = it.WorldCenter;
        Vector3[] dirs = { new Vector3(-1,0,0), new Vector3(0,-1,0), new Vector3(0,0,1) };
        int best = -1; float bestDist = 16f; // pixels
        for (int i=0;i<3;i++)
        {
            var p0 = Project(c, width, height, cam);
            var p1 = Project(c + dirs[i]*size, width, height, cam);
            if (p0 == null || p1 == null) continue;
            float d = DistanceToSegment(new Vector2(sx,sy), p0.Value, p1.Value);
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best; // 0=X,1=Y,2=Z
    }

    public static Vector3 AxisVector(int axis) => axis switch { 0 => -Vector3.UnitX, 1 => -Vector3.UnitY, 2 => Vector3.UnitZ, _ => Vector3.Zero };

    public static float AxisDragAmount(int axis, float mouseDx, float mouseDy, float width, float height, CameraSettings cam)
    {
        LoadedScene? s; lock(_lock) s = _activeScene;
        if (s == null || s.SelectedIndex < 0 || s.SelectedIndex >= s.Items.Count) return 0;
        var it = s.Items[s.SelectedIndex];
        var p0 = Project(it.WorldCenter, width, height, cam);
        var p1 = Project(it.WorldCenter + AxisVector(axis), width, height, cam);
        if (p0 == null || p1 == null) return 0;
        Vector2 axis2 = p1.Value - p0.Value;
        if (axis2.LengthSquared() < 0.0001f) return 0;
        axis2 = Vector2.Normalize(axis2);
        float pixels = Vector2.Dot(new Vector2(mouseDx, mouseDy), axis2);
        // convert pixels to world-ish using distance
        return pixels * cam.Distance * 0.002f;
    }

    public static Vector2? ProjectWorld(Vector3 world, float width, float height, CameraSettings cam) => Project(world, width, height, cam);

    private static Vector2? Project(Vector3 world, float width, float height, CameraSettings cam)
    {
        float aspect = width / height;
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, aspect, 0.1f, 100000f);
        var view = Matrix4x4.CreateLookAt(cam.GetEye(), cam.Target, new Vector3(cam.UpX, cam.UpY, cam.UpZ));
        var clip = Vector4.Transform(new Vector4(world, 1f), view * proj);
        if (clip.W == 0) return null;
        var ndc = new Vector3(clip.X/clip.W, clip.Y/clip.W, clip.Z/clip.W);
        return new Vector2((ndc.X + 1f) * 0.5f * width, (1f - ndc.Y) * 0.5f * height);
    }

    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.LengthSquared();
        t = t <= 0 ? 0 : Math.Clamp(Vector2.Dot(p-a, ab) / t, 0, 1);
        Vector2 proj = a + ab * t;
        return (p - proj).Length();
    }
    public static void MoveSelected(Vector3 delta)
    {
        LoadedScene? s; lock(_lock) s = _activeScene;
        if (s == null || s.SelectedIndex < 0 || s.SelectedIndex >= s.Items.Count) return;
        var it = s.Items[s.SelectedIndex];
        it.Transform = Matrix4x4.CreateTranslation(delta) * it.Transform;
        it.WorldCenter += delta;
    }

    public static void RotateSelected(int axis, float radians)
    {
        LoadedScene? s; lock(_lock) s = _activeScene;
        if (s == null || s.SelectedIndex < 0 || s.SelectedIndex >= s.Items.Count) return;
        var it = s.Items[s.SelectedIndex];
        Vector3 c = it.WorldCenter;
        Matrix4x4 rot = axis switch {
            0 => Matrix4x4.CreateRotationX(radians),
            1 => Matrix4x4.CreateRotationY(radians),
            2 => Matrix4x4.CreateRotationZ(radians),
            _ => Matrix4x4.Identity
        };
        it.Transform = it.Transform * Matrix4x4.CreateTranslation(-c) * rot * Matrix4x4.CreateTranslation(c);
    }

    public static void ScaleSelected(int axis, float factor)
    {
        LoadedScene? s; lock(_lock) s = _activeScene;
        if (s == null || s.SelectedIndex < 0 || s.SelectedIndex >= s.Items.Count) return;
        var it = s.Items[s.SelectedIndex];
        if (factor < 0.01f) factor = 0.01f;
        Vector3 c = it.WorldCenter;
        Vector3 scale = axis switch {
            0 => new Vector3(factor, 1, 1),
            1 => new Vector3(1, factor, 1),
            2 => new Vector3(1, 1, factor),
            _ => new Vector3(factor, factor, factor)
        };
        it.Transform = it.Transform * Matrix4x4.CreateTranslation(-c) * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(c);
        it.WorldRadius *= Math.Max(scale.X, Math.Max(scale.Y, scale.Z));
    }
    public static int Pick(float sx, float sy, float width, float height, CameraSettings cam)
    {
        LoadedScene? s; LoadedMeshData? m;
        lock(_lock) { s = _activeScene; m = _current; }
        if (width <= 0 || height <= 0) return -1;
        // build ray in world space
        float x = (2f * sx / width - 1f);
        float y = (1f - 2f * sy / height);
        float aspect = width / height;
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, aspect, 0.1f, 100000f);
        var view = Matrix4x4.CreateLookAt(cam.GetEye(), cam.Target, new Vector3(cam.UpX, cam.UpY, cam.UpZ));
        if (!Matrix4x4.Invert(view * proj, out var inv)) return -1;
        var near = Vector4.Transform(new Vector4(x, y, 0f, 1f), inv);
        var far = Vector4.Transform(new Vector4(x, y, 1f, 1f), inv);
        Vector3 n = new Vector3(near.X/near.W, near.Y/near.W, near.Z/near.W);
        Vector3 f = new Vector3(far.X/far.W, far.Y/far.W, far.Z/far.W);
        Vector3 dir = Vector3.Normalize(f - n);

        // single mesh mode: hit-test bounding sphere
        if (s == null)
        {
            if (m == null) return -1;
            float tHit;
            return RayHitsSphere(n, dir, m.Center, m.Radius, out tHit) ? 0 : -1;
        }

        int best = -1; float bestT = float.MaxValue;
        for (int i = 0; i < s.Items.Count; i++)
        {
            var it = s.Items[i];
            if (RayHitsSphere(n, dir, it.WorldCenter, it.WorldRadius, out float tHit) && tHit < bestT) { bestT = tHit; best = i; }
        }
        return best;
    }

    private static bool RayHitsSphere(Vector3 origin, Vector3 dir, Vector3 center, float radius, out float tHit)
    {
        tHit = 0;
        Vector3 oc = origin - center;
        float b = Vector3.Dot(oc, dir);
        float c = Vector3.Dot(oc, oc) - radius * radius;
        float h = b*b - c;
        if (h < 0) return false;
        float t = -b - MathF.Sqrt(h);
        if (t < 0) t = -b + MathF.Sqrt(h);
        if (t < 0) return false;
        tHit = t;
        return true;
    }

    private readonly ID3D11Device1 _device;
    private readonly ShaderPipeline _pipeline = null!;
    private readonly MatrixBuffer _transform = null!;
    private readonly ID3D11Buffer _materialCb = null!;
    private readonly ID3D11SamplerState _sampler = null!;
    private readonly ID3D11BlendState _alphaBlend = null!;
    private readonly ID3D11RasterizerState _rsSolid = null!;
    private readonly ID3D11RasterizerState _rsWire = null!;
    private ID3D11Texture2D _tex = null!;
    private ID3D11ShaderResourceView _srv = null!;
    private ID3D11Texture2D _whiteTex = null!;
    private ID3D11ShaderResourceView _whiteSrv = null!;
    private readonly List<GpuSub> _gpu = new();
    private readonly List<GpuItem> _sceneGpu = new();
    private readonly Dictionary<int, (ID3D11Texture2D tex, ID3D11ShaderResourceView srv)> _srvCache = new();
    private static LoadedMeshData? _current;
    private static LoadedScene? _currentScene;

    public LoadedMeshRenderer(ID3D11Device1 device)
    {
        _device = device;
        try
        {
            _pipeline = ShaderPipeline.Create(device, "Cube.hlsl", VertexPositionNormalTexture.InputElements);
            _transform = new MatrixBuffer(device);
            _materialCb = device.CreateConstantBuffer<Vector4>();
            _sampler = device.CreateSamplerState(SamplerDescription.PointWrap);
            var bd = new BlendDescription();
            bd.RenderTarget[0] = new RenderTargetBlendDescription
            {
                BlendEnable = true,
                SourceBlend = Blend.SourceAlpha,
                DestinationBlend = Blend.InverseSourceAlpha,
                BlendOperation = BlendOperation.Add,
                SourceBlendAlpha = Blend.One,
                DestinationBlendAlpha = Blend.InverseSourceAlpha,
                BlendOperationAlpha = BlendOperation.Add,
                RenderTargetWriteMask = ColorWriteEnable.All
            };
            _alphaBlend = device.CreateBlendState(bd);
            _rsSolid = device.CreateRasterizerState(new RasterizerDescription { CullMode = CullMode.None, FillMode = FillMode.Solid, DepthClipEnable = true });
            _rsWire = device.CreateRasterizerState(new RasterizerDescription { CullMode = CullMode.None, FillMode = FillMode.Wireframe, DepthClipEnable = true, DepthBias = -1000, DepthBiasClamp = 0.0f, SlopeScaledDepthBias = -1.0f });
            _tex = CreateCheckerboard(device);
            _srv = device.CreateShaderResourceView(_tex);
            _whiteTex = CreateSolid(device, new Color(0xFFFFFFFF));
            _whiteSrv = device.CreateShaderResourceView(_whiteTex);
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
        bool pendingClear;
        lock (_lock) { pendingMesh = _pendingMesh; _pendingMesh = null; pendingScene = _pendingScene; _pendingScene = null; pendingDds = _pendingDds; _pendingDds = null; pendingClear = _pendingClear; _pendingClear = false; }
        if (pendingClear) { ClearGpu(); ClearScene(); _current = null; _currentScene = null; }
        if (pendingScene != null) UploadScene(pendingScene);
        else if (pendingMesh != null) Upload(pendingMesh);
        if (pendingDds != null) UploadTexture(pendingDds);

        var ctx = frame.Context;
        var cam = frame.Camera;
        float aspect = frame.Aspect;

        _pipeline.Bind(ctx);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetConstantBuffer(0, _transform.Buffer);
        ctx.PSSetSampler(0, _sampler);

        void DrawPass(bool wireOverlay)
        {
            ctx.RSSetState(wireOverlay ? _rsWire : _rsSolid);
            WriteMaterial(ctx, wireOverlay ? new Vector4(1f, 0.15f, 0.15f, 1f) : new Vector4(0, 0, 0, 0));
            if (_sceneGpu.Count > 0 && _currentScene != null)
            {
                for (int i = 0; i < _sceneGpu.Count; i++)
                {
                    var gi = _sceneGpu[i];
                    Matrix4x4 world = (_currentScene.Items.Count > i) ? _currentScene.Items[i].Transform : gi.Transform;
                    _transform.Write(ctx, world * cam.CubeViewProjection(aspect));
                    for (int j = 0; j < gi.Subs.Count; j++)
                    {
                        var g = gi.Subs[j];
                        ctx.OMSetBlendState(null); // cutout via shader discard; avoids alpha-sort artifacts
                        var srv = MeshViewport.ShowTextures ? (g.Srv ?? gi.Srv ?? _srv) : _srv;
                        ctx.PSSetShaderResource(0, srv);
                        ctx.PSSetShaderResource(1, MeshViewport.ShowTextures ? (g.SpecSrv ?? _whiteSrv) : _whiteSrv);
                        ctx.IASetVertexBuffer(0, g.VB, (uint)VertexPositionNormalTexture.SizeInBytes);
                        ctx.IASetIndexBuffer(g.IB, Format.R32_UInt, 0);
                        ctx.DrawIndexed(g.IndexCount, 0, 0);
                    }
                }
            }
            else if (_gpu.Count > 0)
            {
                Matrix4x4 worldSingle = Matrix4x4.Identity;
                _transform.Write(ctx, worldSingle * cam.CubeViewProjection(aspect));
                for (int i = 0; i < _gpu.Count; i++)
                {
                    var g = _gpu[i];
                    ctx.OMSetBlendState(null); // cutout via shader discard; avoids alpha-sort artifacts
                    ctx.PSSetShaderResource(0, MeshViewport.ShowTextures ? (g.Srv ?? _srv) : _srv);
                    ctx.PSSetShaderResource(1, MeshViewport.ShowTextures ? (g.SpecSrv ?? _whiteSrv) : _whiteSrv);
                    ctx.IASetVertexBuffer(0, g.VB, (uint)VertexPositionNormalTexture.SizeInBytes);
                    ctx.IASetIndexBuffer(g.IB, Format.R32_UInt, 0);
                    ctx.DrawIndexed(g.IndexCount, 0, 0);
                }
            }
            ctx.OMSetBlendState(null);
        }

        // solid pass
        DrawPass(false);
        // wireframe overlay (red lines over model), like Android build
        if (MeshViewport.ShowWireframe)
            DrawPass(true);
    }

    private void Upload(LoadedMeshData data)
    {
        ClearScene();
        ClearGpu();
        _current = data;
        int v = 0, t = 0;
        for (int i = 0; i < data.SubMeshes.Length; i++)
        {
            var sm = data.SubMeshes[i];
            if (sm.Vertices.Length == 0 || sm.Indices.Length == 0) continue;
            var g = new GpuSub();
            g.VB = _device.CreateBuffer(sm.Vertices, BindFlags.VertexBuffer);
            g.IB = _device.CreateBuffer(sm.Indices, BindFlags.IndexBuffer);
            g.IndexCount = (uint)sm.Indices.Length;
            g.Alpha = sm.AlphaBlend || sm.Alpha;
            if (sm.TextureDds != null && sm.TextureDds.Length > 0)
            {
                g.Srv = GetOrCreateSrv(sm.TextureDds);
                if (!g.Alpha) g.Alpha = DdsTextureLoader.HasAlpha(sm.TextureDds);
            }
            if (sm.SpecularDds != null && sm.SpecularDds.Length > 0) g.SpecSrv = GetOrCreateSrv(sm.SpecularDds);
            _gpu.Add(g);
            v += sm.Vertices.Length;
            t += sm.Indices.Length / 3;
        }
        MeshViewport.SceneVertexCount = v;
        MeshViewport.SceneTriangleCount = t;
    }

    private void UploadScene(LoadedScene scene)
    {
        ClearGpu();
        ClearScene();
        _currentScene = scene;
        int v = 0, t = 0;
        for (int i = 0; i < scene.Items.Count; i++)
        {
            var item = scene.Items[i];
            var gi = new GpuItem { Transform = item.Transform };
            if (item.TextureDds != null && item.TextureDds.Length > 0)
            {
                gi.Srv = GetOrCreateSrv(item.TextureDds);
            }
            for (int s = 0; s < item.Mesh.SubMeshes.Length; s++)
            {
                var sm = item.Mesh.SubMeshes[s];
                if (sm.Vertices.Length == 0 || sm.Indices.Length == 0) continue;
                var g = new GpuSub();
                g.VB = _device.CreateBuffer(sm.Vertices, BindFlags.VertexBuffer);
                g.IB = _device.CreateBuffer(sm.Indices, BindFlags.IndexBuffer);
                g.IndexCount = (uint)sm.Indices.Length;
                g.Alpha = sm.AlphaBlend;
                if (sm.TextureDds != null && sm.TextureDds.Length > 0)
                {
                    g.Srv = GetOrCreateSrv(sm.TextureDds);
                    if (!g.Alpha) g.Alpha = DdsTextureLoader.HasAlpha(sm.TextureDds);
                }
                if (sm.SpecularDds != null && sm.SpecularDds.Length > 0) g.SpecSrv = GetOrCreateSrv(sm.SpecularDds);
                gi.Subs.Add(g);
                v += sm.Vertices.Length;
                t += sm.Indices.Length / 3;
            }
            if (gi.Subs.Count > 0) _sceneGpu.Add(gi);
            else gi.Dispose();
        }
        MeshViewport.SceneVertexCount = v;
        MeshViewport.SceneTriangleCount = t;
    }

    private ID3D11ShaderResourceView? GetOrCreateSrv(byte[] ddsBytes)
    {
        int key = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ddsBytes);
        if (_srvCache.TryGetValue(key, out var cached)) return cached.srv;
        try
        {
            var tex = DdsTextureLoader.LoadTexture(_device, ddsBytes);
            var srv = _device.CreateShaderResourceView(tex);
            _srvCache[key] = (tex, srv);
            return srv;
        }
        catch { return null; }
    }

    private void UploadTexture(byte[] ddsBytes)
    {
        var srv = GetOrCreateSrv(ddsBytes);
        if (srv != null) { _srv = srv; }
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
        MeshViewport.SceneVertexCount = 0;
        MeshViewport.SceneTriangleCount = 0;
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
    private static ID3D11Texture2D CreateSolid(ID3D11Device1 device, Color c)
    {
        ReadOnlySpan<Color> pixels = stackalloc Color[4] { c, c, c, c };
        return device.CreateTexture2D(pixels, Format.R8G8B8A8_UNorm, 2, 2);
    }

    private unsafe void WriteMaterial(ID3D11DeviceContext1 context, Vector4 v)
    {
        var mapped = context.Map(_materialCb, 0, MapMode.WriteDiscard);
        *(Vector4*)mapped.DataPointer.ToPointer() = v;
        context.Unmap(_materialCb, 0);
        context.PSSetConstantBuffer(1, _materialCb);
    }

    public void Dispose()
    {
        ClearGpu();
        ClearScene();
        foreach (var kv in _srvCache.Values) { kv.srv.Dispose(); kv.tex.Dispose(); }
        _srvCache.Clear();
        _whiteSrv?.Dispose();
        _whiteTex?.Dispose();
        _srv?.Dispose();
        _tex?.Dispose();
        _rsWire?.Dispose();
        _rsSolid?.Dispose();
        _alphaBlend?.Dispose();
        _sampler?.Dispose();
        _materialCb?.Dispose();
        _transform?.Dispose();
        _pipeline?.Dispose();
    }

    private sealed class GpuSub : IDisposable
    {
        public ID3D11Buffer VB = null!;
        public ID3D11Buffer IB = null!;
        public uint IndexCount;
        public ID3D11ShaderResourceView? Srv; // may be cached (not owned)
        public ID3D11ShaderResourceView? SpecSrv; // cached
        public bool Alpha;
        public void Dispose() { IB?.Dispose(); VB?.Dispose(); }
    }
    private sealed class GpuItem : IDisposable
    {
        public Matrix4x4 Transform = Matrix4x4.Identity;
        public readonly List<GpuSub> Subs = new List<GpuSub>();
        public ID3D11ShaderResourceView? Srv; // cached, not owned
        public void Dispose()
        {
            for (int i = 0; i < Subs.Count; i++) Subs[i].Dispose();
            Subs.Clear();
        }
    }
}
