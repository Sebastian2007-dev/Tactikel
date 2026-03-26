namespace Xcom.Game.WorldMap;

public enum MissionDifficulty { Easy, Medium, Hard, Extreme }
public enum MissionBiome      { Urban, Forest, Desert, Arctic, Ocean, Underground }

public sealed class ActiveMission
{
    public uint              CountryId    { get; init; }
    public float             Longitude    { get; init; }   // Länder-Zentroid
    public float             Latitude     { get; init; }
    public MissionEventType  Type         { get; init; }
    public MissionDifficulty Difficulty   { get; init; }
    public MissionBiome      Biome        { get; init; }
    public bool              IsNight      { get; init; }   // zur Spawn-Zeit berechnet
    public string            CountryName  { get; init; } = "";
    public double            SpawnedAtSec { get; init; }   // _gameWorldSec beim Spawn

    // Wird in RenderWorldMapPass() jedes Frame aktualisiert
    public int  ScreenX  { get; set; }
    public int  ScreenY  { get; set; }
    public bool Visible  { get; set; }
}
