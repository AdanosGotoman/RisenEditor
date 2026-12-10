using System.Numerics;
using GenomeWorldEditor.Dx11.Geometry;
using GenomeWorldEditor.Dx11.Interfaces;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace GenomeWorldEditor.Dx11.Rendering;

internal sealed class LineRenderer : ISceneLayer
{
    private const string Grid = "drawGrid";
    private const string Signal = "drawLine";

    internal static SceneLayer Registration { get; } = new(
        [new DrawCommand(Grid, "Draw grid"), new DrawCommand(Signal, "Draw line")],
        device => new LineRenderer(device));

    private readonly ShaderPipeline pipeline = null!;
    private readonly ID3D11Buffer gridBuffer = null!;
    private readonly ID3D11Buffer signalBuffer = null!;
    private readonly MatrixBuffer transform = null!;
    private readonly uint gridVertexCount;
    private readonly uint signalVertexCount;

    public LineRenderer(ID3D11Device1 device)
    {
        try
        {
            pipeline = ShaderPipeline.Create(device, "PositionColor.hlsl", VertexPositionColor.InputElements);
            var grid = MeshUtilities.CreateGrid();
            gridVertexCount = (uint)grid.Vertices.Length;
            gridBuffer = device.CreateBuffer(grid.Vertices, BindFlags.VertexBuffer);
            var signal = MeshUtilities.CreateSignal();
            signalVertexCount = (uint)signal.Vertices.Length;
            signalBuffer = device.CreateBuffer(signal.Vertices, BindFlags.VertexBuffer);
            transform = new MatrixBuffer(device);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Draw(in SceneFrame frame, ISceneVisibility visibility)
    {
        bool drawGrid = visibility.IsVisible(Grid);
        bool drawSignal = visibility.IsVisible(Signal);
        if (drawGrid || drawSignal)
            DrawLines(frame.Context, frame.Camera.GridViewProjection(frame.Aspect), drawGrid, drawSignal);
    }

    private void DrawLines(ID3D11DeviceContext1 context, Matrix4x4 viewProjection, bool drawGrid, bool drawSignal)
    {
        pipeline.Bind(context);
        transform.Write(context, viewProjection);
        context.VSSetConstantBuffer(1, transform.Buffer);

        if (drawGrid)
            DrawLines(context, gridBuffer, gridVertexCount, PrimitiveTopology.LineList);
        if (drawSignal)
            DrawLines(context, signalBuffer, signalVertexCount, PrimitiveTopology.LineStrip);
    }

    private static void DrawLines(ID3D11DeviceContext1 context, ID3D11Buffer buffer, uint vertexCount, PrimitiveTopology topology)
    {
        context.IASetPrimitiveTopology(topology);
        context.IASetVertexBuffer(0, buffer, (uint)VertexPositionColor.SizeInBytes);
        context.Draw(vertexCount, 0);
    }

    public void Dispose()
    {
        transform?.Dispose();
        signalBuffer?.Dispose();
        gridBuffer?.Dispose();
        pipeline?.Dispose();
    }
}
