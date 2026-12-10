using GenomeWorldEditor.Dx11.Interfaces;

namespace GenomeWorldEditor.Dx11.Rendering;

/// <summary>Provides the sample scene, its controls and the renderer used by each starter.</summary>
public sealed class DemoScene
{
    private readonly SceneLayer[] layers = [LineRenderer.Registration, CubeRenderer.Registration, LoadedMeshRenderer.Registration, GizmoRenderer.Registration, TextOverlay.Registration];
    private readonly SceneState sceneState;

    public DemoScene()
    {
        sceneState = new SceneState(layers.SelectMany(layer => layer.Commands));
    }

    public CameraSettings Camera { get; } = new();
    public IDrawTarget DrawTarget => sceneState;

    /// <summary>Creates a renderer for this demo scene.</summary>
    /// <param name="waitForVBlank">
    /// Use synchronized presentation. Set to false when the host already supplies a frame callback
    /// and presentation should skip a busy frame instead of blocking the UI thread.
    /// </param>
    public IRenderer CreateRenderer(bool waitForVBlank = true)
        => new Direct3D11(Camera, sceneState, layers, waitForVBlank);
}
