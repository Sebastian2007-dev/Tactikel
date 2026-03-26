namespace Xcom.Game.MapGen;

public enum CellType
{
    Open,         // Normale begehbare Zelle
    WallBlocked,  // Solide Wand; blockiert Bewegung + Sicht
    Door,         // Türöffnung; begehbar, kein SceneObject
    Interior,     // Gebäude-Innenraum; begehbar
}
