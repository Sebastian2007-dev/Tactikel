namespace Xcom.Game.WorldMap;

public enum MissionEventType
{
    Clear,            // keine aktive Mission
    Dungeon,          // Dungeon schließen
    MonsterOutbreak,  // Monsterausbruch stoppen
    DemonOutpost,     // Dämonischen Vorposten zerstören
    ThreatenedRegion, // Region schützen / evakuieren
    RareResource,     // Seltene Ressource bergen
    EliteEnemy,       // Elite-Gegner eliminieren
}
