namespace LlmRpg.Core.Dungeons;

// Single 1-D TileCode[] in y-major order (cell (x, y) at y * Width + x), so row
// strings map onto contiguous slices. Runtime state is stored by callers, never inside the grid.

/// <summary>A fixed-size rectangular dungeon grid; coordinates are (x = column, y = row), origin at the top-left.</summary>
public sealed class Grid
{
    private readonly TileCode[] _cells;

    /// <summary>Creates a grid filled with <paramref name="fill"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when either dimension is not positive.</exception>
    public Grid(int width, int height, TileCode fill = TileCode.Wall)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), $"Width must be positive, got {width}.");
        }
        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), $"Height must be positive, got {height}.");
        }

        Width = width;
        Height = height;
        _cells = new TileCode[width * height];
        Array.Fill(_cells, fill);
    }

    public int Width { get; }

    public int Height { get; }

    /// <exception cref="ArgumentOutOfRangeException">Thrown when (x, y) lies outside the grid.</exception>
    public TileCode Get(int x, int y)
    {
        if (x < 0 || x >= Width)
        {
            throw new ArgumentOutOfRangeException(nameof(x), $"x ({x}) must be in [0, {Width}).");
        }
        if (y < 0 || y >= Height)
        {
            throw new ArgumentOutOfRangeException(nameof(y), $"y ({y}) must be in [0, {Height}).");
        }
        return _cells[y * Width + x];
    }

    /// <exception cref="ArgumentOutOfRangeException">Thrown when (x, y) lies outside the grid.</exception>
    public void Set(int x, int y, TileCode tile)
    {
        if (x < 0 || x >= Width)
        {
            throw new ArgumentOutOfRangeException(nameof(x), $"x ({x}) must be in [0, {Width}).");
        }
        if (y < 0 || y >= Height)
        {
            throw new ArgumentOutOfRangeException(nameof(y), $"y ({y}) must be in [0, {Height}).");
        }
        _cells[y * Width + x] = tile;
    }

    public bool InBounds(int x, int y) => x >= 0 && x < Width && y >= 0 && y < Height;

    /// <summary>Yields in-bounds orthogonal neighbors in N, E, S, W order, skipping out-of-bounds neighbors.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when (x, y) itself is outside the grid, on first iteration (iterator).</exception>
    public IEnumerable<(int x, int y)> Neighbors4(int x, int y)
    {
        if (!InBounds(x, y))
        {
            throw new ArgumentOutOfRangeException(nameof(x),
                $"({x}, {y}) must be inside the {Width}x{Height} grid.");
        }

        if (y > 0) { yield return (x, y - 1); }
        if (x + 1 < Width) { yield return (x + 1, y); }
        if (y + 1 < Height) { yield return (x, y + 1); }
        if (x > 0) { yield return (x - 1, y); }
    }

    /// <summary>True when (x, y) is not a wall or impassable-floor hazard; doors, chests, stairs, entities and decor are walkable (locked doors are enforced by <see cref="DungeonRunner"/>).</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when (x, y) lies outside the grid (via <see cref="Get"/>).</exception>
    public bool IsWalkable(int x, int y) => TileRules.IsWalkable(Get(x, y));

    public bool IsWall(int x, int y) => TileRules.IsWallLayer(Get(x, y));

    public bool IsImpassableFloor(int x, int y) => TileRules.IsImpassableFloor(Get(x, y));
    public string[] ToRowStrings()
    {
        var rows = new string[Height];
        var buffer = new char[Width];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                buffer[x] = _cells[y * Width + x].ToChar();
            }
            rows[y] = new string(buffer);
        }
        return rows;
    }

    /// <summary>Parses row strings: width from the first row, height from <paramref name="rows"/>.Length.</summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="rows"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when rows are empty/ragged or any char is not a tile code.</exception>
    public static Grid FromRowStrings(string[] rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Length == 0)
        {
            throw new ArgumentException("At least one row is required.", nameof(rows));
        }

        int width = rows[0].Length;
        if (width == 0)
        {
            throw new ArgumentException("The first row must be non-empty.", nameof(rows));
        }

        var grid = new Grid(width, rows.Length);
        for (int y = 0; y < rows.Length; y++)
        {
            string row = rows[y];
            if (row.Length != width)
            {
                throw new ArgumentException(
                    $"Row {y} has {row.Length} chars; expected {width} (the width of the first row).",
                    nameof(rows));
            }
            for (int x = 0; x < width; x++)
            {
                grid.Set(x, y, TileCodeChars.FromChar(row[x]));
            }
        }
        return grid;
    }
}