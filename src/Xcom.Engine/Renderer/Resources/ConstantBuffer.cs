using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.Direct3D11;


namespace Xcom.Engine.Renderer.Resources;

/// <summary>
/// Typed wrapper around a DYNAMIC D3D11 constant buffer.
/// T must be an unmanaged struct. Its size is automatically padded to a 16-byte multiple.
/// </summary>
public sealed class ConstantBuffer<T> : IDisposable where T : unmanaged
{
    private readonly ID3D11Buffer _buffer;

    public ConstantBuffer(ID3D11Device device)
    {
        // D3D11 requires CB size to be a multiple of 16 bytes
        uint size = AlignedSize();

        _buffer = device.CreateBuffer(
            size,
            BindFlags.ConstantBuffer,
            ResourceUsage.Dynamic,
            CpuAccessFlags.Write,
            ResourceOptionFlags.None,
            0u);
    }

    /// <summary>Upload new data to the GPU. Call once per frame before binding.</summary>
    public unsafe void Update(in T data, ID3D11DeviceContext context)
    {
        var mapped = context.Map(_buffer, MapMode.WriteDiscard, MapFlags.None);
        Unsafe.Copy((void*)mapped.DataPointer, ref Unsafe.AsRef(in data));
        context.Unmap(_buffer, 0u);
    }

    /// <summary>Bind to the vertex shader constant buffer slot.</summary>
    public void VSBind(ID3D11DeviceContext context, uint slot)
        => BindUnsafe(context, slot, isVS: true);

    /// <summary>Bind to the pixel shader constant buffer slot.</summary>
    public void PSBind(ID3D11DeviceContext context, uint slot)
        => BindUnsafe(context, slot, isVS: false);

    /// <summary>Bind to both vertex and pixel shader at the same slot.</summary>
    public void BindAll(ID3D11DeviceContext context, uint slot)
    {
        BindUnsafe(context, slot, isVS: true);
        BindUnsafe(context, slot, isVS: false);
    }

    private void BindUnsafe(ID3D11DeviceContext context, uint slot, bool isVS)
    {
        if (isVS) context.VSSetConstantBuffer(slot, _buffer);
        else      context.PSSetConstantBuffer(slot, _buffer);
    }

    private static uint AlignedSize()
    {
        uint raw = (uint)Marshal.SizeOf<T>();
        return (raw + 15u) & ~15u;
    }

    public void Dispose() => _buffer.Dispose();
}
