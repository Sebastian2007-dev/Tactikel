namespace Xcom.Game.Base;

public sealed class BaseData
{
    public const int Cols          = 7;
    public const int Rows          = 4;
    public const int ElevatorCol   = 3;
    public const int ClearCostGold = 50;
    public const int ClearTurns    = 3;

    public BaseRoom[,] Rooms = new BaseRoom[Cols, Rows];

    public int Gold        = 150;
    public int GoldIncome  =  50;   // pro WorldMap-Runde
    public int Handwerker  =   3;
    public int Gelehrte    =   2;

    // Die 3 festen Räume über dem Gitter (links → rechts)
    public readonly FacilityType[] TopFacilities =
        [FacilityType.ArcaneLibrary, FacilityType.CommandCenter, FacilityType.Forge];

    public int ManaVerbraucht => SumRooms(d => d.PowerCost > 0 ? d.PowerCost : 0);
    public int ManaGesamt     => 10 + SumRooms(d => d.PowerCost < 0 ? -d.PowerCost : 0);

    public BaseData()
    {
        for (int c = 0; c < Cols; c++)
        for (int r = 0; r < Rows; r++)
            Rooms[c, r] = new BaseRoom();

        // Reihe 0 startet geräumt
        for (int c = 0; c < Cols; c++)
            Rooms[c, 0].IsCleared = true;
    }

    // Darf Aufzug (col=ElevatorCol) in Zeile row geräumt werden?
    public bool CanClearElevator(int row) =>
        row == 0 || Rooms[ElevatorCol, row - 1].IsCleared;

    // Darf normaler Raum (col != ElevatorCol) in Zeile row geräumt werden?
    public bool CanClearRoom(int col, int row) =>
        col != ElevatorCol && Rooms[ElevatorCol, row].IsCleared;

    public void AdvanceTurn()
    {
        Gold += GoldIncome;
        foreach (var room in Rooms)
        {
            if (room.TurnsRemaining > 0)
            {
                room.TurnsRemaining--;
                if (room.TurnsRemaining == 0 && !room.IsCleared)
                    room.IsCleared = true;   // Freiräumen abgeschlossen
            }
        }
    }

    private int SumRooms(Func<FacilityDef, int> selector)
    {
        int total = 0;
        foreach (var room in Rooms)
            if (room.IsComplete)
                total += selector(FacilityDefs.Get(room.Type));
        return total;
    }
}
