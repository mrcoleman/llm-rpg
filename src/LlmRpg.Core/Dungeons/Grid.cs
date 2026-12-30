namespace LlmRpg.Core.Dungeons;

// The fixed-size tile grid (spec Appendix A.2 / §12.7). Layout decision: a
// single 1-D TileCode[] in y-major order — cell (x, y) lives at index
// y * Width + x — so row strings (ToRowStrings / FromRowStrings) map directly
// onto contiguous slices. Runtime state (visited / cleared / flag-set) is
// stored alongside the grid by callers, never inside it.

/// <summary>
/// A fixed-size rectangular dungeon grid of <see cref="TileCode"/>s.
/// Coordinates are (x = column, y = row) with the origin at the top-left.
/// </summary>
public sealed class Grid
{
    private readonly TileCode[] _cells;

    /// <summary>
    /// Creates a <paramref name="width"/> × <paramref name="height"/> grid
    /// whose every cell starts as <paramref name="fill"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when either dimension is not positive.
    /// </exception>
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

    /// <summary>The grid width in cells (chars per row).</summary>
    public int Width { get; }

    /// <summary>The grid height in cells (number of rows).</summary>
    public int Height { get; }

    /// <summary>Returns the tile at (x, y).</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when (x, y) lies outside the grid.
    /// </exception>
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

    /// <summary>Overwrites the tile at (x, y).</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when (x, y) lies outside the grid.
    /// </exception>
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

    /// <summary>True when (x, y) lies inside the grid.</summary>
    public bool InBounds(int x, int y) => x >= 0 && x < Width && y >= 0 && y < Height;

    /// <summary>
    /// Yields the in-bounds orthogonal neighbors of (x, y) in N, E, S, W order.
    /// </summary>
    /// <remarks>
    /// The origin itself must be in bounds; out-of-bounds neighbors are simply
    /// skipped (a corner cell therefore has exactly 2 neighbors, an edge cell
    /// 3, and an interior cell 4).
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when (x, y) itself lies outside the grid — observed on the first
    /// iteration of the returned sequence (the method is an iterator).
    /// </exception>
    public IEnumerable<(int x, int y)> Neighbors4(int x, int y)
    {
        if (!InBounds(x, y))
        {
            throw new ArgumentOutOfRangeException(nameof(x),
                $"({x}, {y}) must be inside the {Width}x{Height} grid.");
        }

        if (y > 0) { yield return (x, y - 1); }           // North
        if (x + 1 < Width) { yield return (x + 1, y); }   // East
        if (y + 1 < Height) { yield return (x, y + 1); }  // South
        if (x > 0) { yield return (x - 1, y); }           // West
    }

    /// <summary>
    /// True when the tile at (x, y) is walkable — not a <see cref="TileCode.Wall"/>
    /// and not an impassable floor hazard (<see cref="TileRules.ImpassableFloors"/>:
    /// water, sewage, pit, lava, mire, void). Doors, chests, stairs, entities
    /// and decor are all walkable (locked doors are enforced by <see cref="DungeonRunner"/>).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when (x, y) lies outside the grid (via <see cref="Get"/>).
    /// </exception>
    public bool IsWalkable(int x, int y) => TileRules.IsWalkable(Get(x, y));

    /// <summary>True when the tile at (x, y) is wall-layer geometry (walls, doors, entrances).</summary>
    public bool IsWall(int x, int y) => TileRules.IsWallLayer(Get(x, y));

    /// <summary>True when the tile at (x, y) is an impassable floor hazard.</summary>
    public bool IsImpassableFloor(int x, int y) => TileRules.IsImpassableFloor(Get(x, y));

    /// <summary>
    /// Renders the grid as y-major row strings: <c>rows[y][x]</c> is the char
    /// of tile (x, y) (see <see cref="TileCodeChars.ToChar(TileCode)"/>).
    /// </summary>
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

    /// <summary>
    /// Parses row strings (as produced by <see cref="ToRowStrings"/>) into a
    /// grid: the width comes from the first row, the height from
    /// <paramref name="rows"/>.Length, and every char is decoded via
    /// <see cref="TileCodeChars.FromChar(char)"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="rows"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="rows"/> is empty, the first row is empty,
    /// any row's length differs from the first row's (ragged rows), or any
    /// char is not a tile code (propagated from
    /// <see cref="TileCodeChars.FromChar(char)"/>).
    /// </exception>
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