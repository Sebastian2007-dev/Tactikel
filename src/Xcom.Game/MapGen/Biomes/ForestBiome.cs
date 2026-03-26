using System.Numerics;

namespace Xcom.Game.MapGen.Biomes;

public sealed class ForestBiome : BiomeDefinition
{
    private static readonly LayerProfile Profile = new()
    {
        Layer1Threshold    = 0.45f,
        Layer2Threshold    = 0.72f,
        Layer0To1Transition = TransitionType.Cliff,
        Layer1To2Transition = TransitionType.Ramp,
        RampWidthCells     = 4,
        SurfaceNoiseAmplitude = 0.15f,
        ZoneNoiseFrequency = 0.04f,
    };

    private static readonly FeatureDefinition[] Features =
    [
        new()
        {
            DebugName    = "Tree",
            // Weiß = Textur des Meshes wird direkt verwendet (kein Farb-Tint)
            Color        = new Vector4(1f, 1f, 1f, 1f),
            // Scale bezieht sich auf das Welt-Skalierungs-Objekt; OBJ-Einheit = 1m
            ScaleMin     = new Vector3(0.8f, 0.8f, 0.8f),
            ScaleMax     = new Vector3(1.4f, 1.4f, 1.4f),
            Density      = 0.04f,
            ClusterScale = 0.14f,
            ClusterBias  = 0.42f,
            Mesh         = MeshType.Tree,
        },
        new()
        {
            DebugName    = "Rock",
            Color        = new Vector4(1f, 1f, 1f, 1f),
            ScaleMin     = new Vector3(0.6f, 0.6f, 0.6f),
            ScaleMax     = new Vector3(1.4f, 1.4f, 1.4f),
            Density      = 0.04f,
            ClusterScale = 0.12f,
            ClusterBias  = 0.50f,
            Mesh         = MeshType.Boulder,
        },
    ];

    public override LayerProfile                    GetLayerProfile()           => Profile;
    public override IReadOnlyList<FeatureDefinition> GetFeatureDefinitions()    => Features;
    public override IReadOnlyList<BuildingTemplate>  GetBuildingTemplates()     => [];
    public override int                              GetTargetBuildingCount(MapRng rng) => 0;
}
