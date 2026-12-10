namespace GenomeWorldEditor.Dx11.Interfaces;

/// <summary>
/// Represents a Direct3D renderer that can be initialised and rendered.
/// Consumers of this interface do not need to know about draw-state management.
/// </summary>
public interface IRenderer : IDisposable
{
    /// <summary>
    /// Initialises the renderer for the two presentation hosts.
    /// Call after both UI surfaces are ready.
    /// </summary>
    RendererInfo OnInit(ISwapChainHost left, ISwapChainHost right);
    void OnRender();
}

public sealed record RendererInfo(string AdapterName, string FeatureLevel, string Resolution);

/// <summary>
/// Represents an object whose active draw target can be changed by name.
/// Consumers of this interface do not need to know about rendering internals.
/// </summary>
public interface IDrawTarget
{
    IReadOnlyList<DrawCommand> Commands { get; }
    void SetDrawObject(string name);
}

public sealed record DrawCommand(string Name, string Label);
