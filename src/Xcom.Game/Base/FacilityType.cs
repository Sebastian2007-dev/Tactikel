namespace Xcom.Game.Base;

public enum FacilityType
{
    None,
    // Feste Gebäude (nicht baubar, nicht abreißbar)
    ArcaneLibrary,    // Arkanbibliothek – Forschung
    Forge,            // Schmiede – Herstellung
    CommandCenter,    // Kommandozentrale
    // Baubare Gebäude
    ManaConduit,      // Mana-Kanal (+4 Mana)
    Infirmary,        // Heilkammer – Soldaten erholen sich schneller
    TrainingGround,   // Übungsplatz – +XP für Einheiten
    Armory,           // Waffenkammer – bessere Ausrüstung
    RitualChamber,    // Ritualraum – Arkankräfte
    AlchemyLab,       // Alchemielabor – seltene Ressourcen
    ShadowVault,      // Schattenkammer – Geheimoperationen
}
