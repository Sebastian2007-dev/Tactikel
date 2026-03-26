namespace Xcom.Game;

/// <summary>
/// Willpower, morale and suppression resistance.
/// Will: resists panic, mind control, psi attacks.
/// Stability: how well a unit holds steady under fire (suppression resistance).
/// </summary>
public sealed class MentalStats
{
    public int Will      { get; }   // 0–100; psi / morale resistance
    public int Stability { get; }   // 0–100; suppression resistance

    /// 0 = free, 1 = fully suppressed. Decays at end of turn.
    public float SuppressionLevel { get; set; }

    public bool IsSuppressed => SuppressionLevel > 0.5f;

    public MentalStats(int will = 50, int stability = 50)
    {
        Will      = will;
        Stability = stability;
    }
}
