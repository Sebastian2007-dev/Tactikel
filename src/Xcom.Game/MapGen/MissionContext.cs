namespace Xcom.Game.MapGen;

public sealed class MissionContext
{
    public int      Seed  { get; init; }
    public BiomeType Biome { get; init; }

    /// <summary>Debug-Einstiegspunkt; zukünftig durch World-Map-System ersetzt.</summary>
    public static MissionContext CreateDebug(BiomeType biome = BiomeType.Forest, int seed = 12345)
        => new() { Biome = biome, Seed = seed };

    /// <summary>Erzeugt einen MissionContext aus einer WorldRegion (Biom + deterministischer Seed).</summary>
    public static MissionContext CreateFromRegion(Xcom.Game.WorldMap.WorldRegion region)
        => new() { Biome = region.Biome, Seed = region.Seed };
}
