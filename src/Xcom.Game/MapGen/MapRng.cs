namespace Xcom.Game.MapGen;

/// <summary>Seed-basierter Zufallszahlengenerator für deterministische Kartengenerierung.</summary>
public sealed class MapRng
{
    private readonly Random _rng;

    public MapRng(int seed) => _rng = new Random(seed);

    public float NextFloat()                       => (float)_rng.NextDouble();
    public float NextFloat(float min, float max)   => min + NextFloat() * (max - min);
    public int   NextInt(int min, int max)         => _rng.Next(min, max);   // [min, max)
    public bool  NextBool(float probability = 0.5f) => NextFloat() < probability;

    public void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = _rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
