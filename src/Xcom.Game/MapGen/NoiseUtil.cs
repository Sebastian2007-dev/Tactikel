namespace Xcom.Game.MapGen;

/// <summary>
/// Noise-Hilfsfunktionen für die Kartengenerierung.
/// seedOffset erlaubt mehrere unabhängige Noise-Felder aus demselben Seed.
/// </summary>
public static class NoiseUtil
{
    public static float ValueNoise(float x, float z, int seedOffset = 0)
    {
        int x0 = (int)MathF.Floor(x);
        int z0 = (int)MathF.Floor(z);
        int x1 = x0 + 1;
        int z1 = z0 + 1;

        float tx = SmoothStep(x - x0);
        float tz = SmoothStep(z - z0);

        float v00 = HashToUnitFloat(x0, z0, seedOffset);
        float v10 = HashToUnitFloat(x1, z0, seedOffset);
        float v01 = HashToUnitFloat(x0, z1, seedOffset);
        float v11 = HashToUnitFloat(x1, z1, seedOffset);

        float vx0 = Lerp(v00, v10, tx);
        float vx1 = Lerp(v01, v11, tx);
        return Lerp(vx0, vx1, tz);
    }

    public static float HashToUnitFloat(int x, int z, int seedOffset = 0)
    {
        uint hash = (uint)(x * 374761393 + z * 668265263 + seedOffset * 1013904223);
        hash = (hash ^ (hash >> 13)) * 1274126177u;
        hash ^= hash >> 16;
        return (hash & 0x00FFFFFF) / 16777215f;
    }

    public static float SmoothStep(float t) => t * t * (3f - 2f * t);

    public static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
