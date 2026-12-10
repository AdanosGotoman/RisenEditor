using System.Numerics;
using GenomeWorldEditor.Dx11.Interfaces;
using Vortice.Mathematics;

namespace GenomeWorldEditor.Dx11.Geometry.Factories;

/// <summary>
/// Factory for creating grid meshes.
/// </summary>
public class GridMeshFactory : IMeshFactory<VertexPositionColor>
{
    private const float LineOffsetDecrement = 0.05f;
    private const int VertexCountPerDirection = 90;
    private const float InitialOffset = 1.0f;

    public MeshData<VertexPositionColor> Create()
    {
        var colorWhite = Colors.White;
        var horizontalVertices = new List<VertexPositionColor>(VertexCountPerDirection);
        var verticalVertices = new List<VertexPositionColor>(VertexCountPerDirection);

        float offset = InitialOffset;
        for (int i = 0; i < VertexCountPerDirection; i++)
        {
            if (i % 2 == 0)
            {
                horizontalVertices.Add(new VertexPositionColor(new Vector3(-1.0f, offset, 0.0f), colorWhite));
                verticalVertices.Add(new VertexPositionColor(new Vector3(offset, -1.0f, 0.0f), colorWhite));
            }
            else
            {
                horizontalVertices.Add(new VertexPositionColor(new Vector3(1.0f, offset, 0.0f), colorWhite));
                verticalVertices.Add(new VertexPositionColor(new Vector3(offset, 1.0f, 0.0f), colorWhite));
                offset -= LineOffsetDecrement;
            }
        }

        var combined = new List<VertexPositionColor>(horizontalVertices.Count + verticalVertices.Count);
        combined.AddRange(horizontalVertices);
        combined.AddRange(verticalVertices);

        return new MeshData<VertexPositionColor>(combined.ToArray());
    }
}
