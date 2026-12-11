using System.Numerics;
using System.Collections.Generic;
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
        var scene = MeshViewport.CurrentScene;
        if (scene == null) return;

        bool drawGizmo = visibility.IsVisible(Cmd) && MeshViewport.ShowGizmo && scene.SelectedIndex >= 0 && scene.SelectedIndex < scene.Items.Count;
        bool drawBBox = MeshViewport.ShowBBox && scene.Items.Count > 0;
        if (!drawGizmo && !drawBBox) return;

        var verts = new List<VertexPositionColor>(256);

        if (drawBBox)
        {
            var col = new Vortice.Mathematics.Color4(1f, 1f, 0.2f, 1f);
            var selCol = new Vortice.Mathematics.Color4(1f, 0.5f, 0.1f, 1f);
            // draw bounds for selected or for all (limit)
            int max = Math.Min(scene.Items.Count, 200);
            for (int i = 0; i < max; i++)
            {
                var it = scene.Items[i];
                AddBox(verts, it.WorldCenter, it.WorldRadius, i == scene.SelectedIndex ? selCol : col);
            }
        }

        if (drawGizmo)
        {
            var it = scene.Items[scene.SelectedIndex];
            Vector3 c = it.WorldCenter;
            float s = Math.Max(0.5f, it.WorldRadius * 0.3f);
            var red = new Vortice.Mathematics.Color4(1,0,0,1);
            var green = new Vortice.Mathematics.Color4(0,1,0,1);
            var blue = new Vortice.Mathematics.Color4(0,0,1,1);
            verts.Add(new(c, red)); verts.Add(new(c + new Vector3(s,0,0), red));
            verts.Add(new(c, green)); verts.Add(new(c + new Vector3(0,s,0), green));
            verts.Add(new(c, blue)); verts.Add(new(c + new Vector3(0,0,s), blue));
        }

        if (verts.Count == 0) return;
        _vb?.Dispose();
        _vb = _device.CreateBuffer(verts.ToArray(), BindFlags.VertexBuffer);
        _count = (uint)verts.Count;

        _pipeline.Bind(frame.Context);
        _transform.Write(frame.Context, frame.Camera.CubeViewProjection(frame.Aspect));
        frame.Context.VSSetConstantBuffer(1, _transform.Buffer);
        frame.Context.IASetPrimitiveTopology(PrimitiveTopology.LineList);
        frame.Context.IASetVertexBuffer(0, _vb, (uint)VertexPositionColor.SizeInBytes);
        frame.Context.Draw(_count, 0);
    }

    private static void AddBox(List<VertexPositionColor> verts, Vector3 center, float radius, Vortice.Mathematics.Color4 col)
    {
        float r = Math.Max(0.1f, radius);
        Vector3 min = center - new Vector3(r);
        Vector3 max = center + new Vector3(r);
        Vector3 a = new(min.X, min.Y, min.Z);
        Vector3 b = new(max.X, min.Y, min.Z);
        Vector3 c = new(max.X, min.Y, max.Z);
        Vector3 d = new(min.X, min.Y, max.Z);
        Vector3 e = new(min.X, max.Y, min.Z);
        Vector3 f = new(max.X, max.Y, min.Z);
        Vector3 g = new(max.X, max.Y, max.Z);
        Vector3 h = new(min.X, max.Y, max.Z);
        void L(Vector3 p1, Vector3 p2) { verts.Add(new(p1, col)); verts.Add(new(p2, col)); }
        L(a,b); L(b,c); L(c,d); L(d,a);
        L(e,f); L(f,g); L(g,h); L(h,e);
        L(a,e); L(b,f); L(c,g); L(d,h);
    }

    public void Dispose()
    {
        _vb?.Dispose();
        _transform?.Dispose();
        _pipeline?.Dispose();
    }
}
