namespace Xcom.Game;

/// <summary>
/// Typed damage resistances in percent.
/// Positive = resistant (takes less). Negative = vulnerable (takes more).
/// 100 = immune. Values typically range -50 to 100.
/// </summary>
public sealed class ResistanceStats
{
    public int Fire      { get; }
    public int Poison    { get; }
    public int Emp       { get; }   // vs drones, mechs, electronics
    public int Psi       { get; }
    public int Bleed     { get; }
    public int Explosive { get; }

    public ResistanceStats(
        int fire      = 0,
        int poison    = 0,
        int emp       = 0,
        int psi       = 0,
        int bleed     = 0,
        int explosive = 0)
    {
        Fire      = fire;
        Poison    = poison;
        Emp       = emp;
        Psi       = psi;
        Bleed     = bleed;
        Explosive = explosive;
    }

    /// Scale raw damage by this type's resistance. Returns final damage (min 0).
    public int Apply(DamageType type, int rawDamage)
    {
        int resistPercent = type switch
        {
            DamageType.Fire      => Fire,
            DamageType.Poison    => Poison,
            DamageType.Emp       => Emp,
            DamageType.Psi       => Psi,
            DamageType.Bleed     => Bleed,
            DamageType.Explosive => Explosive,
            _                    => 0,
        };

        return Math.Max(0, (int)MathF.Round(rawDamage * (1f - resistPercent / 100f)));
    }
}
