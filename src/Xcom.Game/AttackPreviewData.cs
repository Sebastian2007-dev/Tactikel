namespace Xcom.Game;

public sealed class AttackPreviewData
{
    public required Unit      Attacker          { get; init; }
    public required Unit      Target            { get; init; }
    public CoverState         CoverState        { get; init; }
    public int                HitChancePercent  { get; init; }
    public int                CritChancePercent { get; init; }
    public int                RawDamage         { get; init; }  // Before armor
    public int                ArmorReduction    { get; init; }  // Absorbed by armor
    public int                EffectiveDamage   { get; init; }  // After armor (min 1)
    public bool               IsAvailable       { get; init; }

    // Legacy alias so existing code using .Damage still compiles
    public int Damage => EffectiveDamage;
}
