using System.Numerics;

namespace Xcom.Game.MapGen.Biomes;

public sealed class VillageBiome : BiomeDefinition
{
    private static readonly LayerProfile Profile = new()
    {
        Layer1Threshold    = 0.55f,
        Layer2Threshold    = 0.80f,
        Layer0To1Transition = TransitionType.Ramp,
        Layer1To2Transition = TransitionType.Ramp,
        RampWidthCells     = 5,
        SurfaceNoiseAmplitude = 0.18f,
        ZoneNoiseFrequency = 0.035f,
    };

    private static readonly FeatureDefinition[] Features =
    [
        new()
        {
            DebugName    = "HayBale",
            Color        = new Vector4(0.78f, 0.68f, 0.28f, 1f),
            ScaleMin     = new Vector3(0.60f, 0.60f, 0.60f),
            ScaleMax     = new Vector3(0.90f, 0.90f, 0.90f),
            Density      = 0.04f,
            ClusterScale = 0.18f,
            ClusterBias  = 0.48f,
        },
        new()
        {
            DebugName    = "FencePost",
            Color        = new Vector4(0.52f, 0.38f, 0.20f, 1f),
            ScaleMin     = new Vector3(0.15f, 0.80f, 0.80f),
            ScaleMax     = new Vector3(0.20f, 1.00f, 0.90f),
            Density      = 0.05f,
            ClusterScale = 0.22f,
            ClusterBias  = 0.40f,
        },
        new()
        {
            DebugName    = "Tree",
            Color        = new Vector4(0.18f, 0.36f, 0.12f, 1f),
            ScaleMin     = new Vector3(0.30f, 2.0f, 0.30f),
            ScaleMax     = new Vector3(0.45f, 3.5f, 0.45f),
            Density      = 0.05f,
            ClusterScale = 0.12f,
            ClusterBias  = 0.50f,
        },
    ];

    private static readonly BuildingTemplate[] Buildings =
    [
        new() { Width = 3, Depth = 3, WallHeight = 2.0f, DoorCountMin = 1, DoorCountMax = 1, WallColor = new(0.62f, 0.50f, 0.35f, 1f), AllowOnLayer0 = true },
        new() { Width = 4, Depth = 4, WallHeight = 2.2f, DoorCountMin = 1, DoorCountMax = 2, WallColor = new(0.58f, 0.46f, 0.32f, 1f), AllowOnLayer0 = true },
        new() { Width = 5, Depth = 4, WallHeight = 2.5f, DoorCountMin = 1, DoorCountMax = 2, WallColor = new(0.60f, 0.48f, 0.34f, 1f), AllowOnLayer0 = true },
    ];

    public override LayerProfile                    GetLayerProfile()           => Profile;
    public override IReadOnlyList<FeatureDefinition> GetFeatureDefinitions()    => Features;
    public override IReadOnlyList<BuildingTemplate>  GetBuildingTemplates()     => Buildings;
    public override int                              GetTargetBuildingCount(MapRng rng) => rng.NextInt(2, 5);
}
