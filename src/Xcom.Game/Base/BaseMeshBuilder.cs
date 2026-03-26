using System.Numerics;
using Xcom.Engine.Renderer;

namespace Xcom.Game.Base;

/// <summary>
/// Generiert prozedurale Geometrie für den 3D-Basis-Screen (Burg-Querschnitt).
/// Koordinatensystem: X = rechts, Y = oben, Z = Richtung Kamera.
/// Gebäude-Front bei Z = 0, Kamera bei Z ≈ +9.
/// Grid-Ursprung: X = 0 in der Mitte, Y = 0 am Boden des Gitters.
/// </summary>
public static class BaseMeshBuilder
{
    // ── Raummaße ─────────────────────────────────────────────────────────────
    public const float CellW      = 1.00f;  // Raumbreite (normale Spalte)
    public const float CellH      = 0.80f;  // Raumhöhe
    public const float WallT      = 0.15f;  // Wanddicke (Trennstreifen)
    public const float WallD      = 0.15f;  // Tiefe der Vorderwand (Z in [-WallD, 0])
    public const float RoomD      = 0.22f;  // Tiefe Raum-Einlass
    public const float ElevW      = 0.70f;  // Aufzugsschacht-Breite
    public const float TopRoomH   = 0.90f;  // Höhe der 3 festen Räume oben
    public const float TopRoomGap = 0.20f;  // Lücke zwischen festen Räumen
    public const float BattleH    = 0.32f;  // Zinnenhöhe
    public const float BattleW    = 0.20f;  // Zinnen-Merlon-Breite
    public const float BattleGap  = 0.12f;  // Zinnen-Lücke-Breite
    public const float TowerW     = 0.40f;  // Turm-Breite
    public const float TowerExtra = 0.45f;  // Turm-Überstand über Zinnen
    public const float InnerWallT = 0.05f;  // Dicke Raum-Innenwände

    // ── Abgeleitete Maße ──────────────────────────────────────────────────────
    // GridW = 6×CellW + ElevW + 8×WallT = 6.0 + 0.70 + 1.20 = 7.90
    public const float GridW        = 6 * CellW + ElevW + 8 * WallT;
    // GridH = 4×CellH + 5×WallT = 3.20 + 0.75 = 3.95
    public const float GridH        = 4 * CellH + 5 * WallT;
    public const float GridLeft     = -GridW / 2f;   // -3.95
    public const float GridRight    =  GridW / 2f;   //  3.95
    public const float GridBottom   = 0f;
    public const float GridTop      = GridH;          // 3.95
    public const float TopRoomsBot  = GridTop;        // 3.95
    public const float TopRoomsTop  = GridTop + TopRoomH;   // 4.85
    public const float ParapetTop   = TopRoomsTop + WallT;  // 5.00
    public const float BattleTop    = ParapetTop + BattleH; // 5.32
    public const float TowerTop     = BattleTop + TowerExtra; // 5.77
    // TopRoomWidth = (GridW - 2×WallT - 2×TopRoomGap) / 3 ≈ 2.40
    public const float TopRoomWidth = (GridW - 2 * WallT - 2 * TopRoomGap) / 3f;

    // ── Spalten-X-Positionen (col 3 = Aufzug) ────────────────────────────────
    public static float ColLeft(int col) => col switch
    {
        < 3 => GridLeft + WallT + col * (CellW + WallT),
          3 => GridLeft + WallT + 3 * (CellW + WallT),                   // Aufzug
          _ => GridLeft + WallT + 3 * (CellW + WallT) + ElevW + WallT + (col - 4) * (CellW + WallT),
    };

    public static float ColRight(int col)  => ColLeft(col) + (col == 3 ? ElevW : CellW);
    public static float ColCenter(int col) => (ColLeft(col) + ColRight(col)) * 0.5f;

    // ── Reihen-Y-Positionen (Reihe 0 = ganz oben) ────────────────────────────
    public static float RowTop(int row)    => GridTop - WallT - row * (CellH + WallT);
    public static float RowBottom(int row) => RowTop(row) - CellH;
    public static float RowCenter(int row) => RowBottom(row) + CellH * 0.5f;

    // ── Top-Raum-X-Positionen ─────────────────────────────────────────────────
    public static float TopRoomLeft(int i)  => GridLeft + WallT + i * (TopRoomWidth + TopRoomGap);
    public static float TopRoomRight(int i) => TopRoomLeft(i) + TopRoomWidth;

    // ── Öffentliche Mesh-Methoden ─────────────────────────────────────────────

    /// <summary>Alle Stein-Trennstreifen (horiz. + vertikal, inkl. Top-Sektion).</summary>
    public static (Vertex[], uint[]) BuildFacade()
    {
        var vv = new List<Vertex>(); var ii = new List<uint>();
        float z0 = -WallD, z1 = 0f;

        // 5 horizontale Streifen (volle Gitterbreite)
        AddBox(vv, ii, GridLeft, GridBottom, z0, GridRight, RowBottom(BaseData.Rows - 1), z1);
        for (int r = BaseData.Rows - 2; r >= 0; r--)
            AddBox(vv, ii, GridLeft, RowTop(r + 1), z0, GridRight, RowBottom(r), z1);
        AddBox(vv, ii, GridLeft, RowTop(0), z0, GridRight, GridTop, z1);

        // Linke + rechte Außenwände (nur innerhalb der Reihen, um Z-Fighting zu vermeiden)
        for (int r = 0; r < BaseData.Rows; r++)
        {
            float ry0 = RowBottom(r), ry1 = RowTop(r);
            AddBox(vv, ii, GridLeft,         ry0, z0, GridLeft + WallT,  ry1, z1);
            AddBox(vv, ii, GridRight - WallT, ry0, z0, GridRight,        ry1, z1);
        }

        // 6 innere vertikale Wände (zwischen Spalten, nur innerhalb jeder Reihe)
        float[] wallX = [ColRight(0), ColRight(1), ColRight(2), ColRight(3), ColRight(4), ColRight(5)];
        for (int r = 0; r < BaseData.Rows; r++)
        {
            float ry0 = RowBottom(r), ry1 = RowTop(r);
            foreach (float wx in wallX)
                AddBox(vv, ii, wx, ry0, z0, wx + WallT, ry1, z1);
        }

        // Top-Sektion: linke + rechte Außenwände (GridTop → TopRoomsTop)
        AddBox(vv, ii, GridLeft,          GridTop, z0, GridLeft + WallT,  TopRoomsTop, z1);
        AddBox(vv, ii, GridRight - WallT, GridTop, z0, GridRight,         TopRoomsTop, z1);

        // Lücken zwischen den 3 Top-Räumen
        for (int i = 0; i < 2; i++)
            AddBox(vv, ii, TopRoomRight(i), GridTop, z0, TopRoomLeft(i + 1), TopRoomsTop, z1);

        // Parapet-Streifen (über den Top-Räumen, Basis der Zinnen)
        AddBox(vv, ii, GridLeft, TopRoomsTop, z0, GridRight, ParapetTop, z1);

        return ([.. vv], [.. ii]);
    }

    /// <summary>Die 3 festen Top-Räume über dem Gitter (als Einlass-Geometrie).</summary>
    public static (Vertex[], uint[]) BuildTopRooms()
    {
        var vv = new List<Vertex>(); var ii = new List<uint>();
        for (int i = 0; i < 3; i++)
            AddRoomInlet(vv, ii, TopRoomLeft(i), TopRoomsBot, TopRoomRight(i), TopRoomsTop);
        return ([.. vv], [.. ii]);
    }

    /// <summary>Alle Zinnen-Merlone entlang der Oberkante + Turmzinnen.</summary>
    public static (Vertex[], uint[]) BuildBattlements()
    {
        var vv = new List<Vertex>(); var ii = new List<uint>();
        float z0 = -WallD, z1 = 0f;
        float y0 = ParapetTop, y1 = BattleTop;
        float step = BattleW + BattleGap;

        AddMerlons(vv, ii, GridLeft,         GridRight,         y0, y1, z0, z1, step);
        AddMerlons(vv, ii, GridLeft - TowerW, GridLeft,          y0, y1, z0, z1, step);
        AddMerlons(vv, ii, GridRight,        GridRight + TowerW, y0, y1, z0, z1, step);

        return ([.. vv], [.. ii]);
    }

    /// <summary>Ein Turm-Kasten (links oder rechts).</summary>
    public static (Vertex[], uint[]) BuildTower(bool right)
    {
        var vv = new List<Vertex>(); var ii = new List<uint>();
        float x0 = right ? GridRight        : GridLeft - TowerW;
        float x1 = right ? GridRight + TowerW : GridLeft;
        AddBox(vv, ii, x0, GridBottom, -WallD * 2f, x1, TowerTop, 0f);
        return ([.. vv], [.. ii]);
    }

    /// <summary>Aufzugsschacht-Einlass-Template, zentriert bei (0,0).</summary>
    public static (Vertex[], uint[]) BuildElevatorTemplate()
    {
        var vv = new List<Vertex>(); var ii = new List<uint>();
        AddRoomInlet(vv, ii, -ElevW * 0.5f, -CellH * 0.5f, ElevW * 0.5f, CellH * 0.5f);
        return ([.. vv], [.. ii]);
    }

    /// <summary>Normaler Raum-Einlass-Template, zentriert bei (0,0).</summary>
    public static (Vertex[], uint[]) BuildRoomTemplate()
    {
        var vv = new List<Vertex>(); var ii = new List<uint>();
        AddRoomInlet(vv, ii, -CellW * 0.5f, -CellH * 0.5f, CellW * 0.5f, CellH * 0.5f);
        return ([.. vv], [.. ii]);
    }

    // ── Hilfsmethoden ─────────────────────────────────────────────────────────

    private static void AddMerlons(List<Vertex> vv, List<uint> ii,
        float xStart, float xEnd, float y0, float y1, float z0, float z1, float step)
    {
        float x = xStart;
        while (x < xEnd - 0.001f)
        {
            float x1 = MathF.Min(x + BattleW, xEnd);
            if (x1 - x > 0.01f)
                AddBox(vv, ii, x, y0, z0, x1, y1, z1);
            x += step;
        }
    }

    /// <summary>Erzeugt Rückwand + 4 Innenwände eines rechteckigen Einlasses.</summary>
    private static void AddRoomInlet(List<Vertex> vv, List<uint> ii,
        float x0, float y0, float x1, float y1)
    {
        float rz0 = -RoomD, rz1 = 0f;
        // Rückwand (dünne Platte am hinteren Ende)
        AddBox(vv, ii, x0, y0, rz0, x1, y1, rz0 + 0.01f);
        // Obere Innenwand
        AddBox(vv, ii, x0, y1 - InnerWallT, rz0, x1, y1, rz1);
        // Untere Innenwand
        AddBox(vv, ii, x0, y0, rz0, x1, y0 + InnerWallT, rz1);
        // Linke Innenwand
        AddBox(vv, ii, x0, y0, rz0, x0 + InnerWallT, y1, rz1);
        // Rechte Innenwand
        AddBox(vv, ii, x1 - InnerWallT, y0, rz0, x1, y1, rz1);
    }

    /// <summary>Generiert alle 6 Flächen einer Axis-Aligned-Box mit korrekter Wickelreihenfolge.</summary>
    private static void AddBox(List<Vertex> vv, List<uint> ii,
        float x0, float y0, float z0, float x1, float y1, float z1)
    {
        // +X face
        AddQuad(vv, ii,
            new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1), new(x1, y0, z1),
            Vector3.UnitX);
        // -X face
        AddQuad(vv, ii,
            new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0), new(x0, y0, z0),
            -Vector3.UnitX);
        // +Y face
        AddQuad(vv, ii,
            new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, z0), new(x0, y1, z0),
            Vector3.UnitY);
        // -Y face
        AddQuad(vv, ii,
            new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1), new(x0, y0, z1),
            -Vector3.UnitY);
        // +Z face (Vorderseite, Richtung Kamera)
        AddQuad(vv, ii,
            new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1),
            Vector3.UnitZ);
        // -Z face (Rückseite)
        AddQuad(vv, ii,
            new(x1, y0, z0), new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0),
            -Vector3.UnitZ);
    }

    // UV-Skalierung: 1 Textur-Kachel = UvScale Welt-Einheiten
    private const float UvScale = 0.8f;

    private static void AddQuad(List<Vertex> vv, List<uint> ii,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        // Planare UV aus Welt-Position, basierend auf der dominanten Normalenachse
        static Vector2 UV(Vector3 p, Vector3 n)
        {
            float ax = MathF.Abs(n.X), ay = MathF.Abs(n.Y), az = MathF.Abs(n.Z);
            if (ax >= ay && ax >= az)      // X-Fläche
                return new Vector2(p.Z / UvScale, p.Y / UvScale);
            else if (ay >= ax && ay >= az) // Y-Fläche
                return new Vector2(p.X / UvScale, p.Z / UvScale);
            else                           // Z-Fläche (Vorderseite)
                return new Vector2(p.X / UvScale, p.Y / UvScale);
        }

        uint i = (uint)vv.Count;
        vv.Add(new Vertex(a, normal, UV(a, normal)));
        vv.Add(new Vertex(b, normal, UV(b, normal)));
        vv.Add(new Vertex(c, normal, UV(c, normal)));
        vv.Add(new Vertex(d, normal, UV(d, normal)));
        // Zwei Dreiecke: a-b-c und a-c-d
        ii.Add(i); ii.Add(i + 1); ii.Add(i + 2);
        ii.Add(i); ii.Add(i + 2); ii.Add(i + 3);
    }
}
