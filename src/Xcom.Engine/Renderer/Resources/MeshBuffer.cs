using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Xcom.Engine.Renderer.Resources;

/// <summary>
/// Holds immutable GPU vertex and index buffers for a single mesh.
/// Upload once, draw many times.
/// </summary>
public sealed class MeshBuffer : IDisposable
{
    private ID3D11Buffer  _vertexBuffer = null!;
    private ID3D11Buffer? _indexBuffer;
    private uint          _stride;
    private uint          _vertexCount;
    private uint          _indexCount;

    public uint VertexCount => _vertexCount;
    public uint IndexCount  => _indexCount;
    public bool HasIndices  => _indexBuffer != null;

    /// <summary>Upload a typed vertex array (+ optional index array) to the GPU.</summary>
    public void Upload<TVertex>(TVertex[] vertices, uint[]? indices, ID3D11Device device)
        where TVertex : unmanaged
    {
        _stride      = (uint)Marshal.SizeOf<TVertex>();
        _vertexCount = (uint)vertices.Length;

        _vertexBuffer = device.CreateBuffer(
            vertices,
            BindFlags.VertexBuffer,
            ResourceUsage.Immutable,
            CpuAccessFlags.None,
            ResourceOptionFlags.None,
            0u, 0u);

        if (indices != null && indices.Length > 0)
        {
            _indexCount   = (uint)indices.Length;
            _indexBuffer = device.CreateBuffer(
                indices,
                BindFlags.IndexBuffer,
                ResourceUsage.Immutable,
                CpuAccessFlags.None,
                ResourceOptionFlags.None,
                0u, 0u);
        }
    }

    /// <summary>
    /// Bind the vertex/index buffers and issue a draw call.
    /// The caller is responsible for setting topology and shaders.
    /// </summary>
    public void Draw(ID3D11DeviceContext context)
    {
        context.IASetVertexBuffer(0u, _vertexBuffer, _stride, 0u);

        if (_indexBuffer != null)
        {
            context.IASetIndexBuffer(_indexBuffer, Format.R32_UInt, 0u);
            context.DrawIndexed(_indexCount, 0u, 0);
        }
        else
        {
            context.Draw(_vertexCount, 0u);
        }
    }

    /// <summary>
    /// Rendert alle Instanzen in einem einzigen Draw Call.
    /// Slot 0 = per-Vertex-Daten, Slot 1 = per-Instance-Daten (instanceBuffer).
    /// </summary>
    public void DrawInstanced(ID3D11DeviceContext context, ID3D11Buffer instanceBuffer, uint instanceStride, int instanceCount)
    {
        if (instanceCount <= 0) return;

        context.IASetVertexBuffer(0u, _vertexBuffer, _stride, 0u);
        context.IASetVertexBuffer(1u, instanceBuffer, instanceStride, 0u);

        if (_indexBuffer != null)
        {
            context.IASetIndexBuffer(_indexBuffer, Format.R32_UInt, 0u);
            context.DrawIndexedInstanced(_indexCount, (uint)instanceCount, 0u, 0, 0u);
        }
        else
        {
            context.DrawInstanced(_vertexCount, (uint)instanceCount, 0u, 0u);
        }
    }

    public void Dispose()
    {
        _indexBuffer?.Dispose();
        _vertexBuffer.Dispose();
    }
}
