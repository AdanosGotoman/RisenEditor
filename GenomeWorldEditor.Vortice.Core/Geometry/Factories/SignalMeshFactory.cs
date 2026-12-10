using System.Numerics;
using GenomeWorldEditor.Dx11.Interfaces;
using Vortice.Mathematics;

namespace GenomeWorldEditor.Dx11.Geometry.Factories;

/// <summary>
/// Factory for creating signal/waveform meshes.
/// </summary>
public class SignalMeshFactory : IMeshFactory<VertexPositionColor>
{
    private const float PlaneZ = 0.0f;

    public MeshData<VertexPositionColor> Create()
    {
        var black = Colors.Black;
        var yellow = Colors.Yellow;

        VertexPositionColor[] signalVertices =
        [
            new VertexPositionColor(new Vector3(-1.0f, -0.5f, PlaneZ), black),
            new VertexPositionColor(new Vector3(-0.75f, -0.2f, PlaneZ), black),
            new VertexPositionColor(new Vector3(-0.2f, -0.1f, PlaneZ), black),
            new VertexPositionColor(new Vector3(-0.1f, 0.2f, PlaneZ), black),
            new VertexPositionColor(new Vector3(0.2f, -0.25f, PlaneZ), black),
            new VertexPositionColor(new Vector3(0.25f, 0.37f, PlaneZ), yellow),
            new VertexPositionColor(new Vector3(0.37f, -0.5f, PlaneZ), yellow),
            new VertexPositionColor(new Vector3(0.5f, -0.6f, PlaneZ), yellow),
            new VertexPositionColor(new Vector3(0.6f, 0.8f, PlaneZ), yellow),
            new VertexPositionColor(new Vector3(0.8f, 1.0f, PlaneZ), yellow)
        ];

        return new MeshData<VertexPositionColor>(signalVertices);
    }
}
