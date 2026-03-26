using System.Numerics;

namespace Xcom.Game.MapGen.Biomes;

/// <summary>
/// Abstrakte Basis für alle Biom-Definitionen.
/// Neues Biom anlegen = neue Klasse, die von BiomeDefinition erbt.
/// </summary>
public abstract class BiomeDefinition
{
    /// <summary>Höhen-Layer-Konfiguration dieses Bioms.</summary>
    public abstract LayerProfile GetLayerProfile();

    /// <summary>Feature-Typen, die auf dieser Karte gestreut werden.</summary>
    public abstract IReadOnlyList<FeatureDefinition> GetFeatureDefinitions();

    /// <summary>Verfügbare Gebäude-Vorlagen (leer = keine Gebäude).</summary>
    public abstract IReadOnlyList<BuildingTemplate> GetBuildingTemplates();

    /// <summary>Gewünschte Anzahl Gebäude-Platzierungsversuche.</summary>
    public abstract int GetTargetBuildingCount(MapRng rng);

    /// <summary>Farbton, der auf den Boden-Tint angewendet wird (Standard: neutral weiß).</summary>
    public virtual Vector4 GetGroundTintColor() => Vector4.One;
}
