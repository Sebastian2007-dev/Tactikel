using Xcom.Game.MapGen;

namespace Xcom.Game.WorldMap;

public sealed class WorldRegion
{
    public required string          Name;
    public required BiomeType       Biome;
    public          MissionEventType Event       = MissionEventType.Clear;
    public          int              ThreatLevel = 0;   // 0–3
    public          bool             IsSelected;
    public          bool             IsHovered;
    public          int              Seed;
}
