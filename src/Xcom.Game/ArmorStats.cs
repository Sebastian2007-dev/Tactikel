namespace Xcom.Game;

/// <summary>
/// Flat damage reduction per hit.
/// BaseArmor is permanent. AblativeArmor stacks on top and loses 1 layer per hit.
/// </summary>
public sealed class ArmorStats
{
    public int BaseArmor      { get; }
    public int AblativeArmor  { get; private set; }

    /// Total armor currently active.
    public int TotalArmor => BaseArmor + AblativeArmor;

    public ArmorStats(int baseArmor = 0, int ablativeArmor = 0)
    {
        BaseArmor     = baseArmor;
        AblativeArmor = ablativeArmor;
    }

    /// <summary>
    /// Called when a hit lands. Returns effective armor absorbed,
    /// and strips one layer of ablative armor.
    /// </summary>
    public int TakeHit(int armorPenetration)
    {
        int absorbed = Math.Max(0, TotalArmor - armorPenetration);
        if (AblativeArmor > 0)
            AblativeArmor--;
        return absorbed;
    }
}
