using System.Numerics;
using System.Runtime.InteropServices;

namespace Xcom.Engine.Renderer;

/// <summary>
/// Standard vertex layout for the engine.
/// All mesh data uses this struct. Matches HLSL input layout below.
///
/// HLSL binding:
///   float3 Position  : POSITION
///   float3 Normal    : NORMAL
///   float2 TexCoord  : TEXCOORD0
///   float3 Tangent   : TANGENT    (used from Phase 3 / normal maps)
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct Vertex
{
    public Vector3 Position;   // 12 bytes — offset  0
    public Vector3 Normal;     // 12 bytes — offset 12
    public Vector2 TexCoord;   //  8 bytes — offset 24
    public Vector3 Tangent;    // 12 bytes — offset 32 (reserved for Phase 3)

    // Total: 44 bytes per vertex

    public Vertex(Vector3 position, Vector3 normal, Vector2 texCoord)
    {
        Position = position;
        Normal   = normal;
        TexCoord = texCoord;
        Tangent  = Vector3.UnitX;  // default tangent
    }
}
