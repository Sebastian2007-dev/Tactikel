namespace Xcom.Game.Base;

public sealed class BaseRoom
{
    public FacilityType Type           = FacilityType.None;
    public int          TurnsRemaining = 0;
    public bool         IsCleared      = false;

    public bool IsEmpty       => Type == FacilityType.None;
    public bool IsUnderConstr => Type != FacilityType.None && TurnsRemaining > 0;
    public bool IsComplete    => Type != FacilityType.None && TurnsRemaining == 0;
    public bool IsFixed       => !IsEmpty && FacilityDefs.Get(Type).IsFixed;
}
