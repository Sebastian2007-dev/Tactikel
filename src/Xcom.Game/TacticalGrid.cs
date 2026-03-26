using System.Numerics;
using Xcom.Game.MapGen;

namespace Xcom.Game;

public sealed class TacticalGrid
{
    private readonly float[]    _cellHeights;
    private readonly int[]      _cellLayerIndex;
    private readonly CellType[] _cellTypes;

    public int Width { get; }
    public int Height { get; }
    public float CellSize { get; }
    public Vector2 Origin { get; }

    public TacticalGrid(int width, int height, float cellSize)
    {
        Width = width;
        Height = height;
        CellSize = cellSize;
        Origin = new Vector2(-width * cellSize * 0.5f, -height * cellSize * 0.5f);
        _cellHeights    = new float[width * height];
        _cellLayerIndex = new int[width * height];
        _cellTypes      = new CellType[width * height]; // all CellType.Open (0) by default
    }

    public bool IsInside(GridCoord coord)
    {
        return coord.X >= 0 && coord.X < Width && coord.Z >= 0 && coord.Z < Height;
    }

    public Vector3 GetCellCenter(GridCoord coord, float y = 0f)
    {
        return new Vector3(
            Origin.X + (coord.X + 0.5f) * CellSize,
            y,
            Origin.Y + (coord.Z + 0.5f) * CellSize);
    }

    public float GetCellHeight(GridCoord coord)
    {
        return _cellHeights[GetIndex(coord)];
    }

    public void SetCellHeight(GridCoord coord, float height)
    {
        _cellHeights[GetIndex(coord)] = height;
    }

    public int GetCellLayerIndex(GridCoord coord)
    {
        return _cellLayerIndex[GetIndex(coord)];
    }

    public void SetCellLayerIndex(GridCoord coord, int layer)
    {
        _cellLayerIndex[GetIndex(coord)] = layer;
    }

    public CellType GetCellType(GridCoord coord)
    {
        return _cellTypes[GetIndex(coord)];
    }

    public void SetCellType(GridCoord coord, CellType type)
    {
        _cellTypes[GetIndex(coord)] = type;
    }

    public bool TryGetCoord(Vector3 world, out GridCoord coord)
    {
        int x = (int)MathF.Floor((world.X - Origin.X) / CellSize);
        int z = (int)MathF.Floor((world.Z - Origin.Y) / CellSize);
        coord = new GridCoord(x, z);
        return IsInside(coord);
    }

    private int GetIndex(GridCoord coord)
    {
        return coord.Z * Width + coord.X;
    }
}
