using System.Numerics;
using System.Runtime.CompilerServices;
using Vortice.Direct3D11;

namespace GenomeWorldEditor.Dx11.Rendering;

internal sealed class MatrixBuffer(ID3D11Device1 device) : IDisposable
{
    public ID3D11Buffer Buffer { get; } = device.CreateConstantBuffer<Matrix4x4>();

    public unsafe void Write(ID3D11DeviceContext1 context, Matrix4x4 matrix)
    {
        var mapped = context.Map(Buffer, 0, MapMode.WriteDiscard);
        Unsafe.Copy(mapped.DataPointer.ToPointer(), ref matrix);
        context.Unmap(Buffer, 0);
    }

    public void Dispose() => Buffer.Dispose();
}
