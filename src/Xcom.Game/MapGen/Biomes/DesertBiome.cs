using System.Numerics;

namespace Xcom.Game.MapGen.Biomes;

public sealed class DesertBiome : BiomeDefinition
{
    // Wüste: fast keine Layer-Erhöhungen, sehr flach
    private static readonly LayerProfile Profile = new()
    {
        Layer1Threshold    = 0.82f,   // Sehr hohe Schwelle → kaum Layer 1/2
        Layer2Threshold    = 0.96f,
        Layer0To1Transition = TransitionType.Cliff,
        Layer1To2Transition = TransitionType.Cliff,
        SurfaceNoiseAmplitude = 0.10f,
        ZoneNoiseFrequency = 0.05f,
    };

    private static readonly FeatureDefinition[] Features =
    [
        new()
        {
            DebugName    = "Rubble",
            Color        = new Vector4(0.72f, 0.62f, 0.45f, 1f),
            ScaleMin     = new Vector3(0.4f, 0.20f, 0.4f),
            ScaleMax     = new Vector3(1.2f, 0.50f, 1.2f),
            Density      = 0.06f,
            ClusterScale = 0.20f,
            ClusterBias  = 0.40f,
        },
        new()
        {
            DebugName    = "SandstonePillar",
            Color        = new Vector4(0.80f, 0.68f, 0.45f, 1f),
            ScaleMin     = new Vector3(0.4f, 1.5f, 0.4f),
            ScaleMax     = new Vector3(0.7f, 3.0f, 0.7f),
            Density      = 0.03f,
            ClusterScale = 0.16f,
            ClusterBias  = 0.55f,
        },
    ];

    public override LayerProfile                    GetLayerProfile()           => Profile;
    public override IReadOnlyList<FeatureDefinition> GetFeatureDefinitions()    => Features;
    public override IReadOnlyList<BuildingTemplate>  GetBuildingTemplates()     => [];
    public override int                              GetTargetBuildingCount(MapRng rng) => 0;
}
