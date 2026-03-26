using System.Numerics;

namespace Xcom.Game;

public sealed class FloatingWorldPopup
{
    public required string Text { get; init; }
    public required Vector3 WorldPosition { get; init; }
    public required Vector4 Color { get; init; }
    public float Lifetime { get; init; } = 0.8f;
    public float RiseSpeed { get; init; } = 1.2f;
    public float Scale { get; init; } = 1f;
    public float Age { get; set; }
}
