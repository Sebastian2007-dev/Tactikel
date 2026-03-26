using Xcom.Game.MapGen;

namespace Xcom.Game.WorldMap;

public sealed class WorldMapManager
{
    private static readonly string[] RegionNames =
    [
        "Nordostküste", "Zentralebene",  "Südwald",       "Westgebirge",   "Küstenstadt",
        "Nebeltal",     "Eisenmine",     "Drachenkamm",   "Salzwüste",     "Großes Moor",
        "Sonnenfelder", "Ruinenstadt",   "Dunkelforst",   "Hafenbucht",    "Steinpfade",
        "Rote Felsen",  "Flussübergang", "Turm der Asche","Vergessener See","Grenzposten",
    ];

    private static readonly BiomeType[] Biomes =
    [
        BiomeType.City,    BiomeType.Village, BiomeType.Forest,  BiomeType.Desert,  BiomeType.City,
        BiomeType.Forest,  BiomeType.Village, BiomeType.Desert,  BiomeType.Desert,  BiomeType.Forest,
        BiomeType.Village, BiomeType.City,    BiomeType.Forest,  BiomeType.City,    BiomeType.Village,
        BiomeType.Desert,  BiomeType.Village, BiomeType.City,    BiomeType.Forest,  BiomeType.Village,
    ];

    private static readonly MissionEventType[] NonClearEvents =
    [
        MissionEventType.Dungeon,
        MissionEventType.MonsterOutbreak,
        MissionEventType.DemonOutpost,
        MissionEventType.ThreatenedRegion,
        MissionEventType.RareResource,
        MissionEventType.EliteEnemy,
    ];

    public WorldMapData Initialize(int seed)
    {
        var data = new WorldMapData();
        var rng  = new Random(seed);

        // Flatten 2D grid into linear index for shuffling event placement
        int total = WorldMapData.Cols * WorldMapData.Rows;

        for (int c = 0; c < WorldMapData.Cols; c++)
        {
            for (int r = 0; r < WorldMapData.Rows; r++)
            {
                int idx = c * WorldMapData.Rows + r;
                data.Regions[c, r] = new WorldRegion
                {
                    Name  = RegionNames[idx],
                    Biome = Biomes[idx],
                    Seed  = rng.Next(),
                };
            }
        }

        // Place 7 initial events randomly
        var indices = Enumerable.Range(0, total).OrderBy(_ => rng.Next()).Take(7).ToList();
        foreach (int idx in indices)
        {
            int c = idx / WorldMapData.Rows;
            int r = idx % WorldMapData.Rows;
            var region = data.Regions[c, r];
            region.Event       = NonClearEvents[rng.Next(NonClearEvents.Length)];
            region.ThreatLevel = rng.Next(1, 3); // 1 or 2 initially
        }

        data.ActiveMissionCount = CountActiveMissions(data);
        return data;
    }

    public void EndTurn(WorldMapData data)
    {
        var rng = new Random(data.Turn * 31337);

        data.Turn++;
        data.GlobalThreat = Math.Min(100, data.GlobalThreat + rng.Next(5, 11));

        // Escalate existing threats
        for (int c = 0; c < WorldMapData.Cols; c++)
        {
            for (int r = 0; r < WorldMapData.Rows; r++)
            {
                var region = data.Regions[c, r];
                if (region.Event != MissionEventType.Clear && region.ThreatLevel < 3)
                    region.ThreatLevel++;
            }
        }

        // Add 1-2 new events on Clear regions
        var clearRegions = GetClearRegions(data).OrderBy(_ => rng.Next()).ToList();
        int newCount = Math.Min(rng.Next(1, 3), clearRegions.Count);
        for (int i = 0; i < newCount; i++)
        {
            clearRegions[i].Event       = NonClearEvents[rng.Next(NonClearEvents.Length)];
            clearRegions[i].ThreatLevel = 1;
        }

        data.ActiveMissionCount = CountActiveMissions(data);
    }

    public void OnMissionCompleted(WorldMapData data, WorldRegion region)
    {
        region.Event       = MissionEventType.Clear;
        region.ThreatLevel = 0;
        region.IsSelected  = false;
        if (data.SelectedRegion == region)
            data.SelectedRegion = null;
        data.ActiveMissionCount = CountActiveMissions(data);
    }

    public MissionContext CreateMissionContext(WorldRegion region)
        => new() { Biome = region.Biome, Seed = region.Seed };

    // ---- Helpers ----

    private static int CountActiveMissions(WorldMapData data)
    {
        int count = 0;
        for (int c = 0; c < WorldMapData.Cols; c++)
            for (int r = 0; r < WorldMapData.Rows; r++)
                if (data.Regions[c, r].Event != MissionEventType.Clear)
                    count++;
        return count;
    }

    private static IEnumerable<WorldRegion> GetClearRegions(WorldMapData data)
    {
        for (int c = 0; c < WorldMapData.Cols; c++)
            for (int r = 0; r < WorldMapData.Rows; r++)
                if (data.Regions[c, r].Event == MissionEventType.Clear)
                    yield return data.Regions[c, r];
    }
}
