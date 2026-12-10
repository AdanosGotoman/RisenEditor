using System.Numerics;
using GenomeWorldEditor.Dx11.Geometry;
using GenomeWorldEditor.Dx11.Interfaces;
using GenomeWorldEditor.Dx11.TextureLoading;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.WIC;
using Color = Vortice.Mathematics.Color;

namespace GenomeWorldEditor.Dx11.Rendering;

internal sealed class CubeRenderer : ISceneLayer
{
    private const string Cube = "drawCube";

    internal static SceneLayer Registration { get; } = new(
        [new DrawCommand(Cube, "Draw cube")], device => new CubeRenderer(device));

    private readonly ShaderPipeline pipeline = null!;
    private readonly MatrixBuffer transform = null!;
    private readonly ID3D11SamplerState sampler = null!;
    private readonly TexturedCube checkerboard = null!;
    private readonly TexturedCube image = null!;

    public CubeRenderer(ID3D11Device1 device)
    {
        try
        {
            pipeline = ShaderPipeline.Create(device, "Cube.hlsl", VertexPositionNormalTexture.InputElements);
            transform = new MatrixBuffer(device);
            sampler = device.CreateSamplerState(SamplerDescription.PointWrap);

            using var checkerboardTexture = CreateCheckerboard(device);
            checkerboard = new TexturedCube(device, 3f, checkerboardTexture);

            using var wicFactory = new IWICImagingFactory();
            using var imageTexture = new WicTextureLoader(device, wicFactory).LoadTexture("10points.png");
            image = new TexturedCube(device, 8f, imageTexture);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Draw(in SceneFrame frame, ISceneVisibility visibility)
    {
        if (visibility.IsVisible(Cube))
            DrawCube(frame.Context, frame.Camera.CubeViewProjection(frame.Aspect), frame.Time, frame.IsLeftViewport);
    }

    private void DrawCube(ID3D11DeviceContext1 context, Matrix4x4 viewProjection, float time, bool useImageTexture)
    {
        var world = Matrix4x4.CreateRotationX(time) * Matrix4x4.CreateRotationY(time * 2) * Matrix4x4.CreateRotationZ(time * .7f);
        var cube = useImageTexture ? image : checkerboard;

        pipeline.Bind(context);
        transform.Write(context, world * viewProjection);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.IASetVertexBuffer(0, cube.Vertices, (uint)VertexPositionNormalTexture.SizeInBytes);
        context.IASetIndexBuffer(cube.Indices, Format.R16_UInt, 0);
        context.VSSetConstantBuffer(0, transform.Buffer);
        context.PSSetShaderResource(0, cube.Texture);
        context.PSSetSampler(0, sampler);
        context.DrawIndexed(cube.IndexCount, 0, 0);
    }

    private static ID3D11Texture2D CreateCheckerboard(ID3D11Device1 device)
    {
        ReadOnlySpan<Color> pixels = stackalloc Color[16]
        {
            new(0xFFFFFFFF), new(0x00000000), new(0xFFFFFFFF), new(0x00000000),
            new(0x00000000), new(0xFFFFFFFF), new(0x00000000), new(0xFFFFFFFF),
            new(0xFFFFFFFF), new(0x00000000), new(0xFFFFFFFF), new(0x00000000),
            new(0x00000000), new(0xFFFFFFFF), new(0x00000000), new(0xFFFFFFFF),
        };
        return device.CreateTexture2D(pixels, Format.R8G8B8A8_UNorm, 4, 4);
    }

    public void Dispose()
    {
        image?.Dispose();
        checkerboard?.Dispose();
        sampler?.Dispose();
        transform?.Dispose();
        pipeline?.Dispose();
    }

    private sealed class TexturedCube : IDisposable
    {
        public ID3D11Buffer Vertices { get; } = null!;
        public ID3D11Buffer Indices { get; } = null!;
        public ID3D11ShaderResourceView Texture { get; } = null!;
        public uint IndexCount { get; }

        public TexturedCube(ID3D11Device1 device, float size, ID3D11Texture2D texture)
        {
            var mesh = MeshUtilities.CreateCube(size);
            var indices = mesh.Indices!;
            try
            {
                Vertices = device.CreateBuffer(mesh.Vertices, BindFlags.VertexBuffer);
                Indices = device.CreateBuffer(indices, BindFlags.IndexBuffer);
                Texture = device.CreateShaderResourceView(texture);
                IndexCount = (uint)indices.Length;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            Texture?.Dispose();
            Indices?.Dispose();
            Vertices?.Dispose();
        }
    }
}
