namespace Xcom.Game.WorldMap;

public sealed class WorldMapData
{
    public const int Cols = 5;
    public const int Rows = 4;

    public WorldRegion[,] Regions = new WorldRegion[Cols, Rows];
    public int            Turn          = 1;
    public int            GlobalThreat  = 10;   // 0–100
    public int            ActiveMissionCount;
    public WorldRegion?   SelectedRegion;
}
