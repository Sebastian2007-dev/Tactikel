namespace Xcom.Game.Base;

/// <param name="PowerCost">Positiv = verbraucht Mana, Negativ = liefert Mana</param>
public sealed record FacilityDef(
    FacilityType Type,
    string       Name,
    string       Description,
    int          BuildCost,
    int          BuildTurns,
    int          PowerCost,
    bool         IsFixed);

public static class FacilityDefs
{
    private static readonly FacilityDef[] All =
    [
        new(FacilityType.ArcaneLibrary,  "ARKANBIBLIOTHEK", "Forschung & Wissen",       0,   0,  3, true),
        new(FacilityType.Forge,          "SCHMIEDE",        "Waffen & Rüstungen",        0,   0,  2, true),
        new(FacilityType.CommandCenter,  "KOMMANDOZENTRALE","Strategischer Überblick",   0,   0,  3, true),
        new(FacilityType.ManaConduit,    "MANA-KANAL",      "+4 Mana-Kapazität",        75,   3, -4, false),
        new(FacilityType.Infirmary,      "HEILKAMMER",      "Schnellere Genesung",     100,   4,  2, false),
        new(FacilityType.TrainingGround, "ÜBUNGSPLATZ",     "+XP für Einheiten",       120,   5,  3, false),
        new(FacilityType.Armory,         "WAFFENKAMMER",    "Bessere Ausrüstung",      150,   6,  3, false),
        new(FacilityType.RitualChamber,  "RITUALRAUM",      "Arkankräfte stärken",     200,   8,  4, false),
        new(FacilityType.AlchemyLab,     "ALCHEMIELABOR",   "Seltene Ressourcen",      175,   7,  3, false),
        new(FacilityType.ShadowVault,    "SCHATTENKAMMER",  "Geheimoperationen",       250,  10,  5, false),
    ];

    public static FacilityDef Get(FacilityType t) =>
        All.First(d => d.Type == t);

    public static IEnumerable<FacilityDef> Buildable =>
        All.Where(d => !d.IsFixed && d.Type != FacilityType.None);
}
