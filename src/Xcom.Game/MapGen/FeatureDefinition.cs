using System.Numerics;

namespace Xcom.Game.MapGen;

/// <summary>Beschreibt einen platzierbaren Biom-Feature-Typ (Baum, Stein, Prop etc.).</summary>
public sealed class FeatureDefinition
{
    public required Vector4 Color        { get; init; }
    public required Vector3 ScaleMin     { get; init; }
    public required Vector3 ScaleMax     { get; init; }

    /// <summary>Grundwahrscheinlichkeit pro Zelle (0..1).</summary>
    public float Density      { get; init; } = 0.08f;

    /// <summary>Frequenz des Cluster-Noise-Felds (höher = kleinere Cluster).</summary>
    public float ClusterScale { get; init; } = 0.15f;

    /// <summary>Cluster-Noise-Schwelle: Zellen darüber erhalten multiplizierte Dichte.</summary>
    public float ClusterBias  { get; init; } = 0.45f;

    public string   DebugName { get; init; } = "feature";

    /// <summary>Welches Mesh für dieses Feature verwendet wird (Cube = Platzhalter-Würfel).</summary>
    public MeshType Mesh      { get; init; } = MeshType.Cube;
}
