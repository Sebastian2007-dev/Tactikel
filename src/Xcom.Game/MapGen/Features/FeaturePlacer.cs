using System.Numerics;

namespace Xcom.Game.MapGen.Features;

/// <summary>
/// Streut Biom-Features (Bäume, Steine, Props) auf der Karte.
/// Features blockieren Bewegung + Sichtlinie.
/// </summary>
public sealed class FeaturePlacer
{
    private readonly TacticalGrid _grid;
    private readonly MapRng       _rng;
    private readonly int          _seedOffset;

    public FeaturePlacer(TacticalGrid grid, MapRng rng, int seedOffset = 7919)
    {
        _grid       = grid;
        _rng        = rng;
        _seedOffset = seedOffset;
    }

    public void PlaceAll(
        IReadOnlyList<FeatureDefinition> features,
        CellType[]            cellTypes,
        HashSet<GridCoord>    blocked,
        float[]               cellHeights,
        List<SceneObject>     sceneObjects)
    {
        foreach (FeatureDefinition def in features)
            PlaceFeature(def, cellTypes, blocked, cellHeights, sceneObjects);
    }

    private void PlaceFeature(
        FeatureDefinition  def,
        CellType[]         cellTypes,
        HashSet<GridCoord> blocked,
        float[]            cellHeights,
        List<SceneObject>  sceneObjects)
    {
        for (int z = 0; z < _grid.Height; z++)
        {
            for (int x = 0; x < _grid.Width; x++)
            {
                int idx = z * _grid.Width + x;
                var coord = new GridCoord(x, z);

                // Nur offene Zellen, die noch nicht belegt sind
                if (cellTypes[idx] != CellType.Open)
                    continue;
                if (blocked.Contains(coord))
                    continue;

                // Kein Feature direkt neben einer Wand (1-Zell-Buffer)
                if (HasWallNeighbor(x, z, cellTypes))
                    continue;

                // Cluster-Noise bestimmt räumliche Häufung
                float cluster = NoiseUtil.ValueNoise(
                    x * def.ClusterScale,
                    z * def.ClusterScale,
                    _seedOffset + def.DebugName.GetHashCode());

                float probability = def.Density * (cluster > def.ClusterBias ? 2.5f : 1.0f);

                if (!(_rng.NextFloat() < probability))
                    continue;

                // Feature-Würfel erzeugen
                float sx = _rng.NextFloat(def.ScaleMin.X, def.ScaleMax.X);
                float sy = _rng.NextFloat(def.ScaleMin.Y, def.ScaleMax.Y);
                float sz = _rng.NextFloat(def.ScaleMin.Z, def.ScaleMax.Z);

                float baseY  = cellHeights[idx];
                float cx     = _grid.Origin.X + (x + 0.5f) * _grid.CellSize;
                float cz     = _grid.Origin.Y + (z + 0.5f) * _grid.CellSize;
                float cy     = baseY + sy * 0.5f;

                Matrix4x4 world = Matrix4x4.CreateScale(sx, sy, sz)
                                * Matrix4x4.CreateTranslation(cx, cy, cz);
                sceneObjects.Add(new SceneObject(world, def.Color, def.Mesh));

                // Zelle blockieren
                blocked.Add(coord);
                cellTypes[idx] = CellType.WallBlocked;
            }
        }
    }

    private bool HasWallNeighbor(int x, int z, CellType[] cellTypes)
    {
        Span<(int dx, int dz)> dirs = stackalloc (int, int)[] { (-1,0),(1,0),(0,-1),(0,1) };
        foreach (var (dx, dz) in dirs)
        {
            int nx = x + dx, nz = z + dz;
            if (nx < 0 || nx >= _grid.Width || nz < 0 || nz >= _grid.Height)
                continue;
            if (cellTypes[nz * _grid.Width + nx] == CellType.WallBlocked)
                return true;
        }
        return false;
    }
}
