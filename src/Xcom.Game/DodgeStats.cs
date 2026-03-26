namespace Xcom.Game;

/// <summary>
/// Flat percentage subtracted from attacker's hit chance.
/// </summary>
public sealed class DodgeStats
{
    /// Flat % penalty applied to incoming hit chance (0–50 typical range).
    public int DodgeChance { get; }

    public DodgeStats(int dodgeChance = 0)
    {
        DodgeChance = dodgeChance;
    }
}
