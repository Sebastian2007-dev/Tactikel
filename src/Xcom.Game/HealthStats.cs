namespace Xcom.Game;

public sealed class HealthStats
{
    public int MaxHealth     { get; }
    public int CurrentHealth { get; private set; }

    public bool  IsAlive  => CurrentHealth > 0;
    public float Percent  => MaxHealth > 0 ? CurrentHealth / (float)MaxHealth : 0f;

    public HealthStats(int maxHealth)
    {
        MaxHealth     = maxHealth;
        CurrentHealth = maxHealth;
    }

    public void ApplyDamage(int damage)
    {
        CurrentHealth = Math.Max(0, CurrentHealth - Math.Max(0, damage));
    }

    public void Reset()
    {
        CurrentHealth = MaxHealth;
    }
}
