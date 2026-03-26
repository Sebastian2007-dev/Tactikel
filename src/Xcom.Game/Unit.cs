using System.Numerics;

namespace Xcom.Game;

public enum UnitTeam
{
    Player,
    Enemy,
}

public sealed class Unit
{
    public UnitTeam  Team          { get; init; }
    public UnitStats Stats         { get; init; } = new(
        maxHealth:       3,
        maxActionPoints: 2,
        moveSpeed:       4.5f,
        attackType:      AttackType.Ranged,
        attackDamage:    1,
        attackRange:     6,
        aim:             75,
        critChance:      15);
    public GridCoord GridPosition  { get; set; }
    public Vector3   WorldPosition { get; set; }
    public bool      IsSelected    { get; set; }
    public Queue<GridCoord> MovePath { get; } = new();

    public bool IsMoving => MovePath.Count > 0;
    public bool IsAlive  => Stats.Health.IsAlive;
}
