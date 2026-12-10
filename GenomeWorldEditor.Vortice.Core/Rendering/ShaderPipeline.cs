using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace GenomeWorldEditor.Dx11.Rendering;

/// <summary>
/// Encapsulates a matched vertex shader, pixel shader, and input layout
/// compiled from a single HLSL file.
/// </summary>
public sealed class ShaderPipeline : IDisposable
{
    public ID3D11VertexShader VertexShader { get; }
    public ID3D11PixelShader PixelShader { get; }
    public ID3D11InputLayout InputLayout { get; }

    private ShaderPipeline(
        ID3D11VertexShader vertexShader,
        ID3D11PixelShader pixelShader,
        ID3D11InputLayout inputLayout)
    {
        VertexShader = vertexShader;
        PixelShader = pixelShader;
        InputLayout = inputLayout;
    }

    /// <summary>
    /// Compiles VS and PS from <paramref name="hlslFile"/> and creates the matching input layout.
    /// Assumes entry points "VSMain" / "PSMain" and shader models "vs_4_0" / "ps_4_0".
    /// </summary>
    public static ShaderPipeline Create(
        ID3D11Device1 device,
        string hlslFile,
        InputElementDescription[] inputElements)
    {
        Span<byte> vsBytes = CompileBytecode(hlslFile, "VSMain", "vs_4_0");
        Span<byte> psBytes = CompileBytecode(hlslFile, "PSMain", "ps_4_0");

        var vertexShader = device.CreateVertexShader(vsBytes);
        try
        {
            var pixelShader = device.CreatePixelShader(psBytes);
            try
            {
                var inputLayout = device.CreateInputLayout(inputElements, vsBytes);
                return new ShaderPipeline(vertexShader, pixelShader, inputLayout);
            }
            catch
            {
                pixelShader.Dispose();
                throw;
            }
        }
        catch
        {
            vertexShader.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Binds the vertex shader, pixel shader, and input layout to the pipeline.
    /// Call once before issuing draw calls for this shader pair.
    /// </summary>
    public void Bind(ID3D11DeviceContext1 context)
    {
        context.IASetInputLayout(InputLayout);
        context.VSSetShader(VertexShader);
        context.PSSetShader(PixelShader);
    }

    private static byte[] CompileBytecode(string shaderName, string entryPoint, string profile)
    {
        string shaderFile = Path.Combine(AppContext.BaseDirectory, "Assets", shaderName);
        var result = Compiler.CompileFromFile(shaderFile, entryPoint, profile, out Blob blob, out Blob errors);
        using (blob)
        using (errors)
        {
            if (result.Failure)
                throw new InvalidOperationException($"Failed to compile {shaderName} ({entryPoint}): {errors?.AsString() ?? result.ToString()}");

            return blob.AsBytes().ToArray();
        }
    }

    public void Dispose()
    {
        InputLayout.Dispose();
        PixelShader.Dispose();
        VertexShader.Dispose();
    }
}
