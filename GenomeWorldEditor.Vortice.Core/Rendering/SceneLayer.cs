using System.Drawing;
using GenomeWorldEditor.Dx11.Interfaces;
using Vortice.Direct2D1;
using Vortice.Direct3D11;

namespace GenomeWorldEditor.Dx11.Rendering;

internal sealed record SceneLayer(
    IReadOnlyList<DrawCommand> Commands,
    Func<ID3D11Device1, ISceneLayer> Create,
    int DrawOrder = 0);

internal interface ISceneLayer : IDisposable
{
    void Draw(in SceneFrame frame, ISceneVisibility visibility);
}

// The viewport supplies the frame data shared by all scene layers.
internal readonly record struct SceneFrame(
    ID3D11DeviceContext1 Context,
    ID2D1RenderTarget Target,
    Size Size,
    CameraSettings Camera,
    float Time,
    bool IsLeftViewport)
{
    public float Aspect => (float)Size.Width / Size.Height;
}
