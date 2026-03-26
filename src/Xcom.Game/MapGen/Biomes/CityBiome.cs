using System.Numerics;

namespace Xcom.Game.MapGen.Biomes;

public sealed class CityBiome : BiomeDefinition
{
    // Stadt: hauptsächlich flach, Erhöhungen nur an den Rändern
    private static readonly LayerProfile Profile = new()
    {
        Layer1Threshold    = 0.62f,   // Höhere Schwelle → weniger Layer-1-Regionen
        Layer2Threshold    = 0.88f,
        Layer0To1Transition = TransitionType.Cliff,
        Layer1To2Transition = TransitionType.Cliff,
        SurfaceNoiseAmplitude = 0.08f, // Stadt ist sehr flach
        ZoneNoiseFrequency = 0.03f,
    };

    private static readonly FeatureDefinition[] Features =
    [
        new()
        {
            DebugName    = "LampPost",
            Color        = new Vector4(0.62f, 0.62f, 0.60f, 1f),
            ScaleMin     = new Vector3(0.12f, 2.0f, 0.12f),
            ScaleMax     = new Vector3(0.15f, 2.5f, 0.15f),
            Density      = 0.03f,
            ClusterScale = 0.20f,
            ClusterBias  = 0.60f,
        },
        new()
        {
            DebugName    = "Barrier",
            Color        = new Vector4(0.38f, 0.38f, 0.40f, 1f),
            ScaleMin     = new Vector3(0.8f, 0.4f, 0.4f),
            ScaleMax     = new Vector3(1.2f, 0.6f, 0.6f),
            Density      = 0.05f,
            ClusterScale = 0.18f,
            ClusterBias  = 0.45f,
        },
    ];

    private static readonly BuildingTemplate[] Buildings =
    [
        new() { Width = 6,  Depth = 6,  WallHeight = 3.0f, DoorCountMin = 1, DoorCountMax = 2, WallColor = new(0.52f, 0.50f, 0.48f, 1f) },
        new() { Width = 8,  Depth = 6,  WallHeight = 3.5f, DoorCountMin = 1, DoorCountMax = 2, WallColor = new(0.48f, 0.46f, 0.45f, 1f) },
        new() { Width = 10, Depth = 8,  WallHeight = 4.0f, DoorCountMin = 2, DoorCountMax = 3, WallColor = new(0.55f, 0.53f, 0.50f, 1f) },
        new() { Width = 5,  Depth = 5,  WallHeight = 2.5f, DoorCountMin = 1, DoorCountMax = 1, WallColor = new(0.50f, 0.48f, 0.46f, 1f) },
    ];

    public override LayerProfile                    GetLayerProfile()           => Profile;
    public override IReadOnlyList<FeatureDefinition> GetFeatureDefinitions()    => Features;
    public override IReadOnlyList<BuildingTemplate>  GetBuildingTemplates()     => Buildings;
    public override int                              GetTargetBuildingCount(MapRng rng) => rng.NextInt(4, 8);
}
