namespace Xcom.Game;

public sealed class MovementStats
{
    public float MoveSpeed     { get; }  // World-units per second (animation)
    public int   MoveRange     { get; }  // Grid cells per action point spent on movement
    public int   MobilityScore { get; }  // General agility score (future: dodge, flanking)

    public MovementStats(float moveSpeed, int moveRange = 4, int mobilityScore = 50)
    {
        MoveSpeed     = moveSpeed;
        MoveRange     = moveRange;
        MobilityScore = mobilityScore;
    }
}
