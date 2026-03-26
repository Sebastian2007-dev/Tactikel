using System.Numerics;

namespace Xcom.Game;

public readonly record struct SceneObject(Matrix4x4 World, Vector4 Color, MeshType Mesh = MeshType.Cube);
