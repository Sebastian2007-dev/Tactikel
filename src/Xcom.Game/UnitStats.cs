namespace Xcom.Game;

public sealed class UnitStats
{
    public HealthStats      Health      { get; }
    public ArmorStats       Armor       { get; }
    public ActionPointStats ActionPoints { get; }
    public CombatStats      Combat      { get; }
    public MovementStats    Mobility    { get; }
    public DodgeStats       Dodge       { get; }
    public MentalStats      Mental      { get; }
    public PerceptionStats  Perception  { get; }
    public ResistanceStats  Resistances { get; }

    public UnitStats(
        int        maxHealth,
        int        maxActionPoints,
        float      moveSpeed,
        AttackType attackType,
        int        attackDamage,
        int        attackRange,
        int        aim,
        int        critChance,
        // ---- optional / new ----
        int        armor             = 0,
        int        ablativeArmor     = 0,
        int        armorPenetration  = 0,
        int        critDamage        = 1,
        int        dodge             = 0,
        int        moveRange         = 4,
        int        mobilityScore     = 50,
        int        vision            = 8,
        int        will              = 50,
        int        stability         = 50,
        int        hacking           = 0,
        ResistanceStats? resistances = null)
    {
        Health       = new HealthStats(maxHealth);
        Armor        = new ArmorStats(armor, ablativeArmor);
        ActionPoints = new ActionPointStats(maxActionPoints);
        Combat       = new CombatStats(
            attackType, attackDamage, attackRange, aim, critChance,
            critDamage: critDamage, armorPenetration: armorPenetration);
        Mobility     = new MovementStats(moveSpeed, moveRange, mobilityScore);
        Dodge        = new DodgeStats(dodge);
        Mental       = new MentalStats(will, stability);
        Perception   = new PerceptionStats(vision, hacking: hacking);
        Resistances  = resistances ?? new ResistanceStats();
    }
}
