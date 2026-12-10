// Copyright © Amer Koleci and Contributors.
// Licensed under the MIT License (MIT). See LICENSE in the repository root for more information.

using System.Numerics;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace GenomeWorldEditor.Dx11.Geometry;

public readonly struct VertexPositionTexture(Vector3 position, Vector2 textCoord)
{
    public static readonly unsafe int SizeInBytes = sizeof(VertexPositionTexture);

    public static InputElementDescription[] InputElements =
    [
        new("POSITION", 0, Format.R32G32B32_Float, 0, 0),
        new("TEXCOORD", 0, Format.R32G32_Float, 12, 0)
    ];

    public readonly Vector3 Position = position;
    public readonly Vector2 TexCoord = textCoord;
}
