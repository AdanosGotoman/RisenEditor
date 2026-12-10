using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace GenomeWorldEditor.Dx11.Rendering;

/// <summary>
/// Holds the result of a successful Direct3D 11 device creation.
/// </summary>
public sealed class DeviceCreationResult
{
    public required ID3D11Device1 Device { get; init; }
    public required ID3D11DeviceContext1 DeviceContext { get; init; }
    public required FeatureLevel FeatureLevel { get; init; }
    public required string AdapterName { get; init; }
    public required string Resolution { get; init; }
}
