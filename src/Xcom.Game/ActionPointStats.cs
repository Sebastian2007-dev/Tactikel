namespace Xcom.Game;

public sealed class ActionPointStats
{
    public int MaxActionPoints { get; }
    public int CurrentActionPoints { get; private set; }

    public bool CanAct => CurrentActionPoints > 0;

    public ActionPointStats(int maxActionPoints)
    {
        MaxActionPoints = maxActionPoints;
        CurrentActionPoints = maxActionPoints;
    }

    public void ResetForTurn()
    {
        CurrentActionPoints = MaxActionPoints;
    }

    public bool TrySpend(int amount)
    {
        if (amount <= 0)
            return true;

        if (CurrentActionPoints < amount)
            return false;

        CurrentActionPoints -= amount;
        return true;
    }
}
