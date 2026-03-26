using System.Numerics;

namespace Xcom.Game.MapGen.Structures;

/// <summary>
/// Platziert Gebäude mit Innenräumen auf der Karte.
/// Jedes Gebäude besteht aus:
///   - Perimeter-Wänden (WallBlocked + SceneObject-Würfel)
///   - Türöffnungen (Door, passierbar, kein Würfel)
///   - Innenraum (Interior, begehbar, kein Würfel)
///   - Optionalem Dach (flache SceneObject-Platte)
/// </summary>
public sealed class BuildingPlacer
{
    private readonly TacticalGrid _grid;
    private readonly MapRng       _rng;

    // Minimaler Abstand zum Kartenrand in Zellen
    private const int EdgeBuffer = 3;

    // Minimaler Abstand zwischen zwei Gebäuden (außen)
    private const int BuildingGap = 1;

    public BuildingPlacer(TacticalGrid grid, MapRng rng)
    {
        _grid = grid;
        _rng  = rng;
    }

    public void PlaceAll(
        Biomes.BiomeDefinition biome,
        CellType[]         cellTypes,
        int[]              cellLayers,
        HashSet<GridCoord> blocked,
        List<SceneObject>  sceneObjects,
        float[]            cellHeights)
    {
        var templates = biome.GetBuildingTemplates();
        if (templates.Count == 0) return;

        int targetCount = biome.GetTargetBuildingCount(_rng);
        if (targetCount <= 0) return;

        // Kandidaten-Zellen sammeln (Ankerpunkte oben-links des Gebäudes)
        var candidates = CollectCandidates(templates, cellLayers, cellTypes, blocked);
        _rng.Shuffle(candidates);

        int placed = 0;
        foreach (GridCoord anchor in candidates)
        {
            if (placed >= targetCount) break;

            // Zufällige Vorlage wählen
            BuildingTemplate template = templates[_rng.NextInt(0, templates.Count)];

            // Mindestgröße: mind. 3x3 Innenraum → Gebäude mind. 5x5
            if (template.Width < 3 || template.Depth < 3) continue;

            // Footprint-Check (+ Gap-Buffer)
            if (!IsFootprintFree(anchor, template.Width, template.Depth, blocked, cellTypes))
                continue;

            PlaceBuilding(anchor, template, cellTypes, blocked, sceneObjects, cellHeights);
            placed++;
        }
    }

    // -------------------------------------------------------------------------

    private List<GridCoord> CollectCandidates(
        IReadOnlyList<BuildingTemplate> templates,
        int[]              cellLayers,
        CellType[]         cellTypes,
        HashSet<GridCoord> blocked)
    {
        // Maximale Gebäudegröße berechnen für Edge-Buffer
        int maxW = 0, maxD = 0;
        foreach (var t in templates) { maxW = Math.Max(maxW, t.Width); maxD = Math.Max(maxD, t.Depth); }

        bool anyAllowLayer0 = templates.Any(t => t.AllowOnLayer0);
        var candidates = new List<GridCoord>();

        for (int z = EdgeBuffer; z < _grid.Height - maxD - EdgeBuffer; z++)
        for (int x = EdgeBuffer; x < _grid.Width  - maxW - EdgeBuffer; x++)
        {
            int idx = z * _grid.Width + x;
            if (blocked.Contains(new GridCoord(x, z))) continue;
            if (cellTypes[idx] != CellType.Open)       continue;

            int layer = cellLayers[idx];
            if (layer == 0 && !anyAllowLayer0) continue;

            candidates.Add(new GridCoord(x, z));
        }
        return candidates;
    }

    private bool IsFootprintFree(
        GridCoord anchor, int width, int depth,
        HashSet<GridCoord> blocked, CellType[] cellTypes)
    {
        for (int dz = -BuildingGap; dz < depth + BuildingGap; dz++)
        for (int dx = -BuildingGap; dx < width + BuildingGap; dx++)
        {
            int nx = anchor.X + dx;
            int nz = anchor.Z + dz;
            if (nx < 0 || nx >= _grid.Width || nz < 0 || nz >= _grid.Height)
                return false; // würde aus dem Grid ragen
            var coord = new GridCoord(nx, nz);
            if (blocked.Contains(coord)) return false;
            if (cellTypes[nz * _grid.Width + nx] != CellType.Open) return false;
        }
        return true;
    }

    private void PlaceBuilding(
        GridCoord         anchor,
        BuildingTemplate  template,
        CellType[]        cellTypes,
        HashSet<GridCoord> blocked,
        List<SceneObject> sceneObjects,
        float[]           cellHeights)
    {
        int w = template.Width;
        int d = template.Depth;

        // Boden-Höhe aus der Anker-Zelle
        float floorY = cellHeights[anchor.Z * _grid.Width + anchor.X];

        // --- Türen bestimmen: auf Nord- oder Südwand, nicht an Ecken ---
        int doorCount = _rng.NextInt(template.DoorCountMin, template.DoorCountMax + 1);
        var doorCells = PickDoorCells(anchor, w, d, doorCount);

        // --- Wände + Innenraum setzen ---
        for (int dz = 0; dz < d; dz++)
        {
            for (int dx = 0; dx < w; dx++)
            {
                int cx    = anchor.X + dx;
                int cz    = anchor.Z + dz;
                var coord = new GridCoord(cx, cz);
                int idx   = cz * _grid.Width + cx;

                bool isPerimeter = dx == 0 || dx == w - 1 || dz == 0 || dz == d - 1;

                if (isPerimeter)
                {
                    if (doorCells.Contains(coord))
                    {
                        // Tür: passierbar, kein Würfel
                        cellTypes[idx] = CellType.Door;
                    }
                    else
                    {
                        // Wand
                        cellTypes[idx] = CellType.WallBlocked;
                        blocked.Add(coord);
                        sceneObjects.Add(BuildWallCube(cx, cz, floorY, template));
                    }
                }
                else
                {
                    // Innenraum
                    cellTypes[idx] = CellType.Interior;
                }
            }
        }

        // --- Dach ---
        if (template.HasRooftop)
            sceneObjects.Add(BuildRooftop(anchor, w, d, floorY, template));
    }

    private HashSet<GridCoord> PickDoorCells(GridCoord anchor, int w, int d, int count)
    {
        var doors = new HashSet<GridCoord>();

        // Kandidaten: N-Wand (dz=0) und S-Wand (dz=d-1), jeweils dx=1..w-2
        var northCandidates = new List<int>();
        var southCandidates = new List<int>();
        for (int dx = 1; dx < w - 1; dx++)
        {
            northCandidates.Add(dx);
            southCandidates.Add(dx);
        }
        _rng.Shuffle(northCandidates);
        _rng.Shuffle(southCandidates);

        // Immer mindestens eine Tür auf der Nordseite
        if (northCandidates.Count > 0)
        {
            doors.Add(new GridCoord(anchor.X + northCandidates[0], anchor.Z));
            count--;
        }

        // Weitere Türen abwechselnd Süd/Nord
        if (count > 0 && southCandidates.Count > 0)
        {
            doors.Add(new GridCoord(anchor.X + southCandidates[0], anchor.Z + d - 1));
            count--;
        }

        if (count > 0 && northCandidates.Count > 1)
            doors.Add(new GridCoord(anchor.X + northCandidates[1], anchor.Z));

        return doors;
    }

    private SceneObject BuildWallCube(int cx, int cz, float floorY, BuildingTemplate template)
    {
        float worldX = _grid.Origin.X + (cx + 0.5f) * _grid.CellSize;
        float worldZ = _grid.Origin.Y + (cz + 0.5f) * _grid.CellSize;
        float worldY = floorY + template.WallHeight * 0.5f;

        Matrix4x4 world = Matrix4x4.CreateScale(1.0f, template.WallHeight, 1.0f)
                        * Matrix4x4.CreateTranslation(worldX, worldY, worldZ);
        return new SceneObject(world, template.WallColor);
    }

    private SceneObject BuildRooftop(
        GridCoord anchor, int w, int d, float floorY, BuildingTemplate template)
    {
        float roofThickness = 0.12f;
        float centerX = _grid.Origin.X + (anchor.X + w * 0.5f) * _grid.CellSize;
        float centerZ = _grid.Origin.Y + (anchor.Z + d * 0.5f) * _grid.CellSize;
        float centerY = floorY + template.WallHeight + roofThickness * 0.5f;

        // Dunklere Variante der Wandfarbe
        Vector4 roofColor = template.WallColor * new Vector4(0.75f, 0.75f, 0.75f, 1f);

        Matrix4x4 world = Matrix4x4.CreateScale(w * _grid.CellSize, roofThickness, d * _grid.CellSize)
                        * Matrix4x4.CreateTranslation(centerX, centerY, centerZ);
        return new SceneObject(world, roofColor);
    }
}
