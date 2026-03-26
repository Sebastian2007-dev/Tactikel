namespace Xcom.Game.MapGen;

public enum TransitionType { Ramp, Cliff }

/// <summary>Konfiguriert das Höhen-Layer-System eines Bioms.</summary>
public sealed class LayerProfile
{
    // Zone-Noise-Schwellen: bestimmen welcher Layer einer Zelle zugewiesen wird
    public float Layer1Threshold { get; init; } = 0.45f;
    public float Layer2Threshold { get; init; } = 0.72f;

    // Basis-Höhen der drei Layer
    public float Layer0Height { get; init; } = 0.12f;
    public float Layer1Height { get; init; } = 2.12f;
    public float Layer2Height { get; init; } = 4.12f;

    // Oberflächenrauschen (Feindetail, deutlich reduziert gegenüber alter 1.8f-Amplitude)
    public float SurfaceNoiseAmplitude { get; init; } = 0.15f;

    // Zone-Noise-Frequenz (niedrig = große Layer-Regionen)
    public float ZoneNoiseFrequency { get; init; } = 0.04f;

    // Übergangstyp an den Layer-Grenzen
    public TransitionType Layer0To1Transition { get; init; } = TransitionType.Cliff;
    public TransitionType Layer1To2Transition { get; init; } = TransitionType.Ramp;

    // Breite einer Ramp-Übergangszone in Zellen
    public int RampWidthCells { get; init; } = 3;

    public float GetLayerHeight(int layerIndex) => layerIndex switch
    {
        0 => Layer0Height,
        1 => Layer1Height,
        2 => Layer2Height,
        _ => Layer0Height,
    };

    public int GetLayerIndex(float zoneNoise)
    {
        if (zoneNoise >= Layer2Threshold) return 2;
        if (zoneNoise >= Layer1Threshold) return 1;
        return 0;
    }
}
