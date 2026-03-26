namespace Xcom.Game;

public sealed class CombatStats
{
    // ---- Core ----
    public AttackType AttackType { get; }
    public int        Damage     { get; }  // Base damage per hit
    public int        CritDamage { get; }  // Bonus damage added on a critical hit
    public int        Range      { get; }  // Max attack range in grid cells

    // ---- Accuracy ----
    public int Aim              { get; }  // Base hit chance %
    public int CritChance       { get; }  // Base crit chance %
    public int RangeFalloffStart { get; } // Cells before accuracy starts falling off
    public int AimPenaltyPerCell { get; } // Aim % lost per cell beyond falloff start

    // ---- Penetration & Melee ----
    public int ArmorPenetration { get; }  // Bypasses this many armor points
    public int MeleeStrength    { get; }  // Bonus damage for melee-type attacks

    // Legacy aliases for code that still uses the old names
    public int BaseHitChancePercent  => Aim;
    public int BaseCritChancePercent => CritChance;

    public CombatStats(
        AttackType attackType,
        int        damage,
        int        range,
        int        aim,
        int        critChance,
        int        critDamage        = 1,
        int        rangeFalloffStart = 4,
        int        aimPenaltyPerCell = 5,
        int        armorPenetration  = 0,
        int        meleeStrength     = 0)
    {
        AttackType          = attackType;
        Damage              = damage;
        Range               = range;
        Aim                 = aim;
        CritChance          = critChance;
        CritDamage          = critDamage;
        RangeFalloffStart   = rangeFalloffStart;
        AimPenaltyPerCell   = aimPenaltyPerCell;
        ArmorPenetration    = armorPenetration;
        MeleeStrength       = meleeStrength;
    }

    public bool IsTargetInRange(GridCoord attacker, GridCoord target)
        => ManhattanDistance(attacker, target) <= Range;

    /// Aim penalty from firing beyond effective range.
    public int GetRangePenalty(GridCoord attacker, GridCoord target)
    {
        int over = ManhattanDistance(attacker, target) - RangeFalloffStart;
        return over > 0 ? over * AimPenaltyPerCell : 0;
    }

    private static int ManhattanDistance(GridCoord a, GridCoord b)
        => int.Abs(a.X - b.X) + int.Abs(a.Z - b.Z);
}
