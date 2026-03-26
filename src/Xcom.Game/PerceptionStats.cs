namespace Xcom.Game;

/// <summary>
/// Vision range, enemy detection and hacking skill.
/// </summary>
public sealed class PerceptionStats
{
    public int Vision    { get; }  // Sight range in grid cells
    public int Detection { get; }  // % chance to spot hidden enemies / traps
    public int Hacking   { get; }  // Tech skill: terminals, drones, mechs, traps

    public PerceptionStats(int vision = 8, int detection = 50, int hacking = 0)
    {
        Vision    = vision;
        Detection = detection;
        Hacking   = hacking;
    }
}
