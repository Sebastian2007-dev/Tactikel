namespace Xcom.Game.Save;

public sealed class GameSaveData
{
    public int      Version              { get; set; } = 1;
    public DateTime SavedAt              { get; set; }

    // ── Weltkarte ──────────────────────────────────────────────────────────
    public string   AppStateStr          { get; set; } = "WorldMap"; // "WorldMap" | "InGame"
    public double   GameWorldSec         { get; set; }
    public float    GlobeBaseRotX        { get; set; }
    public float    GlobeBaseRotY        { get; set; }
    public float    GlobeBaseRotZ        { get; set; }
    public float    GlobeBaseRotW        { get; set; } = 1f;
    public float    GlobeYaw             { get; set; }
    public float    GlobePitch           { get; set; }
    public float    GlobeCamDist         { get; set; } = 5f;
    public double   NextMissionSpawnSec  { get; set; }
    public int      WorldMapTurn         { get; set; } = 1;
    public int      GlobalThreat         { get; set; } = 10;
    public List<SavedActiveMission> ActiveMissions { get; set; } = [];

    // ── Taktischer Kampf (null wenn auf Weltkarte) ─────────────────────────
    public string?  MissionBiome         { get; set; }
    public int?     MissionSeed          { get; set; }
    public string?  TurnPhaseStr         { get; set; }
    public List<SavedUnit>? Units        { get; set; }

    // ── Basis ───────────────────────────────────────────────────────────────
    public SavedBaseData?   Base         { get; set; }
}

public sealed class SavedActiveMission
{
    public uint    CountryId    { get; set; }
    public float   Longitude    { get; set; }
    public float   Latitude     { get; set; }
    public string  Type         { get; set; } = "";
    public string  Difficulty   { get; set; } = "";
    public string  Biome        { get; set; } = "";
    public bool    IsNight      { get; set; }
    public string  CountryName  { get; set; } = "";
    public double  SpawnedAtSec { get; set; }
}

public sealed class SavedUnit
{
    public string  Team          { get; set; } = "";
    public int     GridX         { get; set; }
    public int     GridY         { get; set; }
    public int     CurrentHealth { get; set; }
    public int     CurrentAp     { get; set; }
}

public sealed class SavedBaseData
{
    public int Gold        { get; set; }
    public int GoldIncome  { get; set; }
    public int Handwerker  { get; set; }
    public int Gelehrte    { get; set; }
    public List<SavedBaseRoom> Rooms { get; set; } = [];
}

public sealed class SavedBaseRoom
{
    public int    Col             { get; set; }
    public int    Row             { get; set; }
    public string FacilityTypeStr { get; set; } = "None";
    public int    TurnsRemaining  { get; set; }
    public bool   IsCleared       { get; set; } = false;
}
