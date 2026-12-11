using System.Numerics;
using GenomeWorldEditor.Dx11.Geometry;
using GenomeWorldEditor.Dx11.Interfaces;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace GenomeWorldEditor.Dx11.Rendering;

internal sealed class GizmoRenderer : ISceneLayer
{
    private const string Cmd = "drawGizmo";
    internal static SceneLayer Registration { get; } = new([new DrawCommand(Cmd, "Draw gizmo")], d => new GizmoRenderer(d));

    private readonly ID3D11Device1 _device;
    private readonly ShaderPipeline _pipeline = null!;
    private readonly MatrixBuffer _transform = null!;
    private ID3D11Buffer? _vb;
    private uint _count;

    public GizmoRenderer(ID3D11Device1 device)
    {
        _device = device;
        try
        {
            _pipeline = ShaderPipeline.Create(device, "PositionColor.hlsl", VertexPositionColor.InputElements);
            _transform = new MatrixBuffer(device);
        }
        catch { Dispose(); throw; }
    }

    public void Draw(in SceneFrame frame, ISceneVisibility visibility)
    {
        if (!visibility.IsVisible(Cmd) || !MeshViewport.ShowGizmo) return;
        var scene = MeshViewport.CurrentScene;
        if (scene == null || scene.SelectedIndex < 0 || scene.SelectedIndex >= scene.Items.Count) return;
        var it = scene.Items[scene.SelectedIndex];
        BuildIfNeeded(_device, it.WorldCenter, Math.Max(0.5f, it.WorldRadius * 0.3f));
        if (_vb == null || _count == 0) return;
        _pipeline.Bind(frame.Context);
        _transform.Write(frame.Context, frame.Camera.CubeViewProjection(frame.Aspect));
        frame.Context.VSSetConstantBuffer(1, _transform.Buffer);
        frame.Context.IASetPrimitiveTopology(PrimitiveTopology.LineList);
        frame.Context.IASetVertexBuffer(0, _vb, (uint)VertexPositionColor.SizeInBytes);
        frame.Context.Draw(_count, 0);
    }

    private Vector3 _lastCenter;
    private float _lastSize;
    private void BuildIfNeeded(ID3D11Device1 device, Vector3 c, float s)
    {
        if (_vb != null && Vector3.DistanceSquared(c, _lastCenter) < 0.0001f && Math.Abs(s - _lastSize) < 0.0001f) return;
        _vb?.Dispose();
        _lastCenter = c; _lastSize = s;
        var red = new Vortice.Mathematics.Color4(1,0,0,1); var green = new Vortice.Mathematics.Color4(0,1,0,1); var blue = new Vortice.Mathematics.Color4(0,0,1,1);
        VertexPositionColor[] verts =
        [
            new(c, red), new(c + new Vector3(s,0,0), red),
            new(c, green), new(c + new Vector3(0,s,0), green),
            new(c, blue), new(c + new Vector3(0,0,s), blue),
        ];
        _vb = device.CreateBuffer(verts, BindFlags.VertexBuffer);
        _count = (uint)verts.Length;
    }

    public void Dispose()
    {
        _vb?.Dispose();
        _transform?.Dispose();
        _pipeline?.Dispose();
    }
}
