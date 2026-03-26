namespace Xcom.Game.MapGen;

/// <summary>
/// Output des MapGenerators. Enthält alle Daten, die GameApplication benötigt,
/// um Terrain-Mesh, SceneObjects, BlockedCells und Grid-Metadaten zu befüllen.
/// </summary>
public sealed class MapData
{
    /// <summary>
    /// Vertex-Höhen: (gridWidth+1) * (gridHeight+1) Einträge, row-major Z*(W+1)+X.
    /// Wird direkt als cornerHeights an BuildTerrainVertices übergeben.
    /// </summary>
    public required float[] CornerHeights { get; init; }

    /// <summary>Per-Zelle gemittelte Höhe: gridWidth * gridHeight, row-major Z*W+X.</summary>
    public required float[] CellHeights { get; init; }

    /// <summary>Layer-Index (0/1/2) pro Zelle.</summary>
    public required int[] CellLayerIndex { get; init; }

    /// <summary>Zell-Typ pro Zelle (Open, WallBlocked, Door, Interior).</summary>
    public required CellType[] CellTypes { get; init; }

    /// <summary>Alle zu rendernden Objekte (Wände, Features etc.).</summary>
    public required List<SceneObject> SceneObjects { get; init; }

    /// <summary>Zellen, die Bewegung und LOS blockieren.</summary>
    public required HashSet<GridCoord> BlockedCells { get; init; }

    /// <summary>Empfohlene Spawn-Zellen für Spieler (linke Kartenhälfte, Layer 0).</summary>
    public required List<GridCoord> PlayerSpawnCandidates { get; init; }

    /// <summary>Empfohlene Spawn-Zellen für Feinde (rechte Kartenhälfte, Layer 0).</summary>
    public required List<GridCoord> EnemySpawnCandidates { get; init; }
}
