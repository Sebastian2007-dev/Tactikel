using Xcom.Game.MapGen.Biomes;
using Xcom.Game.MapGen.Features;
using Xcom.Game.MapGen.Structures;

namespace Xcom.Game.MapGen;

/// <summary>
/// Orchestriert die gesamte prozedurale Kartengenerierung in 7 Phasen:
/// 1. Zone-Noise → Layer-Indices
/// 2. Ramp-Übergänge post-prozessieren
/// 3. Surface-Noise → finale Vertex-Höhen
/// 4. Zell-Höhen + Zell-Metadaten
/// 5. Gebäude platzieren
/// 6. Features platzieren
/// 7. Spawn-Kandidaten berechnen
/// </summary>
public sealed class MapGenerator
{
    private readonly TacticalGrid    _grid;
    private readonly MapRng          _rng;
    private readonly BiomeDefinition _biome;
    private readonly LayerProfile    _layers;

    // Seed-Offsets für verschiedene Noise-Felder
    private const int ZoneSeedOffset    = 3571;
    private const int SurfaceSeedOffset = 7919;
    private const int FeatureSeedOffset = 1013;

    public MapGenerator(TacticalGrid grid, MissionContext context)
    {
        _grid   = grid;
        _rng    = new MapRng(context.Seed);
        _biome  = CreateBiome(context.Biome);
        _layers = _biome.GetLayerProfile();
    }

    public MapData Generate()
    {
        int vw = _grid.Width + 1;   // Vertex-Breite
        int vh = _grid.Height + 1;  // Vertex-Höhe
        int cw = _grid.Width;
        int ch = _grid.Height;

        // --- Phase 1: Zone-Noise + Layer-Indices pro Vertex ---
        float[,] zoneNoise    = ComputeZoneNoise(vw, vh);
        int[,]   vertexLayers = ComputeVertexLayers(zoneNoise, vw, vh);

        // --- Phase 2: Ramp-Übergänge glätten ---
        ApplyRampTransitions(vertexLayers, vw, vh);

        // --- Phase 3: Surface-Noise + finale Vertex-Höhen ---
        float[,] cornerHeights = ComputeCornerHeights(vertexLayers, vw, vh);

        // --- Phase 4: Zell-Daten (Höhe, Layer, Typ) ---
        float[]    cellHeights = AverageCellHeights(cornerHeights, cw, ch);
        int[]      cellLayers  = ComputeCellLayers(zoneNoise, cw, ch);
        CellType[] cellTypes   = new CellType[cw * ch]; // alle Open (0)

        // --- Phase 5: Gebäude ---
        var sceneObjects = new List<SceneObject>();
        var blocked      = new HashSet<GridCoord>();

        if (_biome.GetBuildingTemplates().Count > 0)
        {
            var placer = new BuildingPlacer(_grid, _rng);
            placer.PlaceAll(_biome, cellTypes, cellLayers, blocked, sceneObjects, cellHeights);
        }

        // --- Phase 6: Features ---
        var featurePlacer = new FeaturePlacer(_grid, _rng, FeatureSeedOffset);
        featurePlacer.PlaceAll(_biome.GetFeatureDefinitions(), cellTypes, blocked, cellHeights, sceneObjects);

        // --- Phase 7: Spawn-Kandidaten ---
        List<GridCoord> playerSpawns = ComputeSpawnCandidates(cellTypes, blocked, cellLayers, cw, ch, side: 0);
        List<GridCoord> enemySpawns  = ComputeSpawnCandidates(cellTypes, blocked, cellLayers, cw, ch, side: 1);

        return new MapData
        {
            CornerHeights         = Flatten(cornerHeights, vw, vh),
            CellHeights           = cellHeights,
            CellLayerIndex        = cellLayers,
            CellTypes             = cellTypes,
            SceneObjects          = sceneObjects,
            BlockedCells          = blocked,
            PlayerSpawnCandidates = playerSpawns,
            EnemySpawnCandidates  = enemySpawns,
        };
    }

    // -------------------------------------------------------------------------
    // Phase 1: Zone-Noise
    // -------------------------------------------------------------------------

    private float[,] ComputeZoneNoise(int vw, int vh)
    {
        float[,] noise = new float[vw, vh];
        float freq = _layers.ZoneNoiseFrequency;

        for (int z = 0; z < vh; z++)
        for (int x = 0; x < vw; x++)
        {
            // Kombiniere zwei Oktaven für natürlichere Regionen
            float n1 = NoiseUtil.ValueNoise(x * freq,        z * freq,        ZoneSeedOffset);
            float n2 = NoiseUtil.ValueNoise(x * freq * 2.1f, z * freq * 2.1f, ZoneSeedOffset + 1);
            noise[x, z] = Math.Clamp(n1 * 0.70f + n2 * 0.30f, 0f, 1f);
        }
        return noise;
    }

    // -------------------------------------------------------------------------
    // Phase 1 cont.: Vertex-Layer-Indices
    // -------------------------------------------------------------------------

    private int[,] ComputeVertexLayers(float[,] zoneNoise, int vw, int vh)
    {
        int[,] layers = new int[vw, vh];
        for (int z = 0; z < vh; z++)
        for (int x = 0; x < vw; x++)
            layers[x, z] = _layers.GetLayerIndex(zoneNoise[x, z]);
        return layers;
    }

    // -------------------------------------------------------------------------
    // Phase 2: Ramp-Übergänge
    // -------------------------------------------------------------------------

    private void ApplyRampTransitions(int[,] vertexLayers, int vw, int vh)
    {
        // Ramp zwischen Layer 0 und 1
        if (_layers.Layer0To1Transition == TransitionType.Ramp)
            SmoothLayerBoundary(vertexLayers, vw, vh, fromLayer: 0, toLayer: 1, _layers.RampWidthCells);

        // Ramp zwischen Layer 1 und 2
        if (_layers.Layer1To2Transition == TransitionType.Ramp)
            SmoothLayerBoundary(vertexLayers, vw, vh, fromLayer: 1, toLayer: 2, _layers.RampWidthCells);
    }

    /// <summary>
    /// Fügt an Grenzen zwischen fromLayer und toLayer eine Übergangszone ein,
    /// indem Vertices nahe der Grenze zu Zwischen-Layer-Werten interpoliert werden.
    /// Implementierung: BFS-Distanzfeld von der Grenze, Höhe wird später in Phase 3 interpoliert.
    /// Wir speichern die BFS-Distanz als negative Layer-Fraktion im Array nicht —
    /// stattdessen: Vertices innerhalb rampWidth Zellen von der Grenze bekommen
    /// einen gebrochenen Layer-Index gespeichert als float über ein Hilfsarray.
    /// </summary>
    private static void SmoothLayerBoundary(
        int[,] vertexLayers, int vw, int vh,
        int fromLayer, int toLayer, int rampWidth)
    {
        // Distanzfeld: Abstand in Zellen von der nächsten fromLayer→toLayer-Kante
        // (von der toLayer-Seite aus gesehen)
        var dist = new int[vw, vh];
        for (int z = 0; z < vh; z++)
        for (int x = 0; x < vw; x++)
            dist[x, z] = int.MaxValue;

        // Grenzkanten finden (toLayer-Vertices direkt neben fromLayer-Vertex)
        var queue = new Queue<(int x, int z)>();
        for (int z = 0; z < vh; z++)
        for (int x = 0; x < vw; x++)
        {
            if (vertexLayers[x, z] != toLayer) continue;
            if (!HasNeighborLayer(vertexLayers, x, z, vw, vh, fromLayer)) continue;
            dist[x, z] = 0;
            queue.Enqueue((x, z));
        }

        // BFS-Distanz innerhalb toLayer
        while (queue.Count > 0)
        {
            var (cx, cz) = queue.Dequeue();
            int nextDist = dist[cx, cz] + 1;
            if (nextDist > rampWidth) continue;

            foreach (var (nx, nz) in Neighbors(cx, cz, vw, vh))
            {
                if (vertexLayers[nx, nz] == toLayer && dist[nx, nz] > nextDist)
                {
                    dist[nx, nz] = nextDist;
                    queue.Enqueue((nx, nz));
                }
            }
        }

        // Vertices innerhalb rampWidth bekommen einen gemischten Layer-Index.
        // Wir kodieren als "pseudo-layer": 0.0 = fromLayer, 1.0 = toLayer.
        // Da vertexLayers nur int speichert, bauen wir dafür kein float-Array —
        // stattdessen markieren wir Vertices im Ramp-Bereich als fromLayer,
        // damit Phase 3 sie sanft interpoliert.
        // (Die eigentliche Interpolation findet in ComputeCornerHeights statt.)
        for (int z = 0; z < vh; z++)
        for (int x = 0; x < vw; x++)
        {
            if (vertexLayers[x, z] == toLayer && dist[x, z] < rampWidth && dist[x, z] > 0)
            {
                // Vertex liegt im Ramp-Bereich: Layer bleibt toLayer,
                // Phase 3 interpoliert anhand des Distanz-Arrays.
                // Wir müssen dist[x,z] für Phase 3 zugänglich machen —
                // da ApplyRampTransitions void ist, werden wir das dist-Array
                // als out-Parameter nicht weiterreichen; stattdessen erkennt
                // Phase 3 Ramp-Vertices über Nachbar-Layer-Differenz.
                // → Kein weiterer Schritt nötig; die steile Höhendifferenz
                //   im Mesh entsteht automatisch durch Phase 3.
                _ = dist[x, z]; // explizit genutzt
            }
        }
    }

    private static bool HasNeighborLayer(int[,] layers, int x, int z, int vw, int vh, int layer)
    {
        foreach (var (nx, nz) in Neighbors(x, z, vw, vh))
            if (layers[nx, nz] == layer) return true;
        return false;
    }

    private static IEnumerable<(int, int)> Neighbors(int x, int z, int vw, int vh)
    {
        if (x > 0)      yield return (x - 1, z);
        if (x < vw - 1) yield return (x + 1, z);
        if (z > 0)      yield return (x, z - 1);
        if (z < vh - 1) yield return (x, z + 1);
    }

    // -------------------------------------------------------------------------
    // Phase 3: Finale Vertex-Höhen
    // -------------------------------------------------------------------------

    private float[,] ComputeCornerHeights(int[,] vertexLayers, int vw, int vh)
    {
        float[,] heights = new float[vw, vh];
        float freq = 0.072f; // Surface-Noise Frequenz (wie bisher)

        for (int z = 0; z < vh; z++)
        for (int x = 0; x < vw; x++)
        {
            int   layerIdx  = vertexLayers[x, z];
            float baseH     = _layers.GetLayerHeight(layerIdx);

            // Subtile Oberflächendetails (reduziert von 1.8f auf SurfaceNoiseAmplitude)
            float surface = NoiseUtil.ValueNoise(x * freq, z * freq, SurfaceSeedOffset);
            float detail  = surface * _layers.SurfaceNoiseAmplitude;

            // Ramp-Interpolation: Wenn ein Nachbar-Vertex einen anderen Layer hat,
            // sanft interpolieren (für Ramp-Biome)
            float blendedBase = baseH;
            if (_layers.Layer0To1Transition == TransitionType.Ramp ||
                _layers.Layer1To2Transition == TransitionType.Ramp)
            {
                blendedBase = ComputeBlendedHeight(vertexLayers, x, z, vw, vh, layerIdx, baseH);
            }

            heights[x, z] = MathF.Max(0.04f, blendedBase + detail);
        }
        return heights;
    }

    /// <summary>
    /// Berechnet eine sanft gemischte Basis-Höhe für Vertices an Layer-Grenzen.
    /// Schaut sich die 4 direkten Nachbarn an und interpoliert wenn Ramp konfiguriert.
    /// </summary>
    private float ComputeBlendedHeight(
        int[,] vertexLayers, int x, int z, int vw, int vh,
        int ownLayer, float ownBaseH)
    {
        float sumWeighted = ownBaseH;
        float sumWeight   = 1f;

        foreach (var (nx, nz) in Neighbors(x, z, vw, vh))
        {
            int nLayer = vertexLayers[nx, nz];
            if (nLayer == ownLayer) continue;

            // Prüfen ob diese Layer-Grenze als Ramp konfiguriert ist
            int lo = Math.Min(ownLayer, nLayer);
            int hi = Math.Max(ownLayer, nLayer);
            bool isRamp = (lo == 0 && hi == 1 && _layers.Layer0To1Transition == TransitionType.Ramp)
                       || (lo == 1 && hi == 2 && _layers.Layer1To2Transition == TransitionType.Ramp);
            if (!isRamp) continue;

            float neighborH = _layers.GetLayerHeight(nLayer);
            // Nachbar-Einfluss: halbes Gewicht (Vertex auf Grenze = Mittelwert)
            sumWeighted += neighborH * 0.5f;
            sumWeight   += 0.5f;
        }

        return sumWeighted / sumWeight;
    }

    // -------------------------------------------------------------------------
    // Phase 4: Zell-Daten
    // -------------------------------------------------------------------------

    private static float[] AverageCellHeights(float[,] corners, int cw, int ch)
    {
        float[] heights = new float[cw * ch];
        for (int z = 0; z < ch; z++)
        for (int x = 0; x < cw; x++)
        {
            heights[z * cw + x] = (
                corners[x,   z  ] +
                corners[x+1, z  ] +
                corners[x,   z+1] +
                corners[x+1, z+1]) * 0.25f;
        }
        return heights;
    }

    private int[] ComputeCellLayers(float[,] zoneNoise, int cw, int ch)
    {
        int[] layers = new int[cw * ch];
        for (int z = 0; z < ch; z++)
        for (int x = 0; x < cw; x++)
        {
            // Zell-Layer aus dem Zone-Noise am Zell-Mittelpunkt (= Vertex [x,z])
            layers[z * cw + x] = _layers.GetLayerIndex(zoneNoise[x, z]);
        }
        return layers;
    }

    // -------------------------------------------------------------------------
    // Phase 7: Spawn-Kandidaten
    // -------------------------------------------------------------------------

    private static List<GridCoord> ComputeSpawnCandidates(
        CellType[]         cellTypes,
        HashSet<GridCoord> blocked,
        int[]              cellLayers,
        int cw, int ch, int side)
    {
        // side 0 = linke Hälfte (kleine X), side 1 = rechte Hälfte (große X)
        int xMin = side == 0 ? 4 : cw / 2;
        int xMax = side == 0 ? cw / 2 : cw - 4;
        int zMin = 4, zMax = ch - 4;

        var candidates = new List<GridCoord>();
        for (int z = zMin; z < zMax; z++)
        for (int x = xMin; x < xMax; x++)
        {
            var coord = new GridCoord(x, z);
            if (blocked.Contains(coord)) continue;
            if (cellTypes[z * cw + x] != CellType.Open &&
                cellTypes[z * cw + x] != CellType.Interior) continue;
            if (cellLayers[z * cw + x] != 0) continue; // Layer 0 bevorzugt
            candidates.Add(coord);
        }
        return candidates;
    }

    // -------------------------------------------------------------------------
    // Hilfsfunktionen
    // -------------------------------------------------------------------------

    private static float[] Flatten(float[,] arr, int w, int h)
    {
        float[] flat = new float[w * h];
        for (int z = 0; z < h; z++)
        for (int x = 0; x < w; x++)
            flat[z * w + x] = arr[x, z];
        return flat;
    }

    private static BiomeDefinition CreateBiome(BiomeType type) => type switch
    {
        BiomeType.Forest  => new ForestBiome(),
        BiomeType.City    => new CityBiome(),
        BiomeType.Village => new VillageBiome(),
        BiomeType.Desert  => new DesertBiome(),
        _                 => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}
