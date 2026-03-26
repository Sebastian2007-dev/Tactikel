using System.Numerics;

namespace Xcom.Game.MapGen;

/// <summary>Vorlage für ein prozedural platziertes Gebäude.</summary>
public sealed class BuildingTemplate
{
    /// <summary>Außenbreite in Grid-Zellen (inkl. Wände).</summary>
    public required int Width { get; init; }

    /// <summary>Außentiefe in Grid-Zellen (inkl. Wände).</summary>
    public required int Depth { get; init; }

    public int   DoorCountMin  { get; init; } = 1;
    public int   DoorCountMax  { get; init; } = 2;

    /// <summary>Höhe der Wandwürfel in Welt-Einheiten.</summary>
    public float WallHeight    { get; init; } = 2.5f;

    public Vector4 WallColor   { get; init; } = new(0.55f, 0.54f, 0.52f, 1f);

    /// <summary>Ob ein flaches Dach als SceneObject erzeugt wird.</summary>
    public bool HasRooftop     { get; init; } = true;

    /// <summary>Gebäude darf auch auf Layer 0 platziert werden (z.B. Dorf-Hütten).</summary>
    public bool AllowOnLayer0  { get; init; } = false;
}
