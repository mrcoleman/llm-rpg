using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Dungeons;

/// <summary>One tileset's surface texture paths, per role (wall/floor/ceiling/door).</summary>
public record TilesetTextures(
    IReadOnlyList<string> Walls,
    IReadOnlyList<string> Floors,
    IReadOnlyList<string> Ceilings,
    IReadOnlyList<string> Doors);

/// <summary>
/// Multi-tileset helpers. Cells are deterministically partitioned into
/// weighted nearest-seed regions on a derived RNG stream (leaving carving RNG
/// draw order untouched), stored as base36 rows on
/// <see cref="FloorFile.TilesetCells"/>; single-tileset themes omit the field.
/// Art is individual role textures, never a 2x2 atlas.
/// </summary>
public static class DungeonTilesets
{
    private const long AssignmentStreamIndex = 4242;
    private const string DefaultTilesetId = "main";

    public static IReadOnlyList<string> SurfaceRoles { get; } = ["wall", "floor", "ceiling", "door"];

    public static IReadOnlyList<string> HazardSurfaceRoles { get; } =
        ["water", "sewage", "pit", "lava", "mire", "void"];

    /// <summary>Default pack-relative path for a theme-level hazard surface; hazards are shared by every tileset section.</summary>
    public static string HazardTexturePath(string themeId, TileCode hazard)
    {
        string role = TileRules.ImpassableFloorName(hazard)
            ?? throw new ArgumentException($"Tile {hazard} is not an impassable floor hazard.", nameof(hazard));
        return $"themes/{themeId}/{role}_01.png";
    }

    /// <summary>The theme's declared hazard textures in canonical hazard order; empty when none are declared.</summary>
    public static IReadOnlyList<(TileCode Tile, string Path)> HazardTexturesOf(ThemeDef theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var result = new List<(TileCode, string)>();
        if (theme.ImpassableFloors is not { Count: > 0 } hazards)
        {
            return result;
        }
        foreach (TileCode tile in TileRules.ImpassableFloors)
        {
            if (hazards.Contains(tile))
            {
                result.Add((tile, HazardTexturePath(theme.Id, tile)));
            }
        }
        return result;
    }

    public static IReadOnlyList<string> HazardTexturePaths(ThemeDef theme) =>
        HazardTexturesOf(theme).Select(entry => entry.Path).ToArray();

    /// <summary>The theme's effective tileset list (legacy fallback = one "main").</summary>
    public static IReadOnlyList<TilesetDef> TilesetsOf(ThemeDef theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return theme.Tilesets is { Count: > 0 } list
            ? list
            : [new TilesetDef(DefaultTilesetId, "Main", theme.DisplayName, 1)];
    }

    /// <summary>Default pack-relative path for one role variant (1-based); single-tileset themes flatten into <c>themes/{theme}/{role}_NN.png</c>, multi-tileset themes use a per-tileset folder.</summary>
    public static string DefaultTexturePath(
        string themeId, string tilesetId, bool singleTileset, string role, int variant)
    {
        string file = $"{role}_{variant:00}.png";
        return singleTileset
            ? $"themes/{themeId}/{file}"
            : $"themes/{themeId}/tilesets/{tilesetId}/{file}";
    }

    /// <summary>Resolves one tileset's texture paths: explicit manifest lists as-is, omitted roles default to <c>_01.png</c>; out-of-range indexes clamp to the first tileset.</summary>
    public static TilesetTextures TexturesOf(ThemeDef theme, int index)
    {
        ArgumentNullException.ThrowIfNull(theme);
        IReadOnlyList<TilesetDef> list = TilesetsOf(theme);
        if (index < 0 || index >= list.Count) index = 0;
        TilesetDef ts = list[index];
        bool single = list.Count == 1;
        return new TilesetTextures(
            ResolveRole(ts.Walls, theme.Id, ts.Id, single, "wall"),
            ResolveRole(ts.Floors, theme.Id, ts.Id, single, "floor"),
            ResolveRole(ts.Ceilings, theme.Id, ts.Id, single, "ceiling"),
            ResolveRole(ts.Doors, theme.Id, ts.Id, single, "door"));
    }

    /// <summary>The default single-variant texture set for a theme id (unknown-theme fallback).</summary>
    public static TilesetTextures DefaultTextures(string themeId)
    {
        return new TilesetTextures(
            [DefaultTexturePath(themeId, DefaultTilesetId, true, "wall", 1)],
            [DefaultTexturePath(themeId, DefaultTilesetId, true, "floor", 1)],
            [DefaultTexturePath(themeId, DefaultTilesetId, true, "ceiling", 1)],
            [DefaultTexturePath(themeId, DefaultTilesetId, true, "door", 1)]);
    }

    public static IReadOnlyList<string> TexturePaths(ThemeDef theme, int index)
    {
        TilesetTextures textures = TexturesOf(theme, index);
        var paths = new List<string>();
        paths.AddRange(textures.Walls);
        paths.AddRange(textures.Floors);
        paths.AddRange(textures.Ceilings);
        paths.AddRange(textures.Doors);
        return paths;
    }

    public static IReadOnlyList<string> ArtPaths(ThemeDef theme)
    {
        IReadOnlyList<TilesetDef> list = TilesetsOf(theme);
        var paths = new List<string>();
        for (int i = 0; i < list.Count; i++)
        {
            paths.AddRange(TexturePaths(theme, i));
        }
        return paths;
    }

    private static IReadOnlyList<string> ResolveRole(
        IReadOnlyList<string>? configured, string themeId, string tilesetId, bool single, string role)
    {
        return configured is { Count: > 0 }
            ? configured
            : [DefaultTexturePath(themeId, tilesetId, single, role, 1)];
    }

    /// <summary>Assigns a tileset index to every cell, returning base36 rows joined with '\n' (null for single-tileset themes). Deterministic; uses its own derived RNG stream so map generation is unchanged.</summary>
    public static string? AssignCells(ThemeDef theme, Grid grid, long floorSeed)
    {
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(grid);
        IReadOnlyList<TilesetDef> tilesets = TilesetsOf(theme);
        if (tilesets.Count <= 1)
        {
            return null;
        }

        int width = grid.Width;
        int height = grid.Height;
        var cells = new List<Point>(width * height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                cells.Add(new Point(x, y));
            }
        }

        var rng = new SeededRng(SeededRng.Mix(floorSeed, AssignmentStreamIndex));
        var shuffled = new List<Point>(cells);
        rng.Shuffle(shuffled);
        var seeds = new Point[tilesets.Count];
        for (int i = 0; i < tilesets.Count; i++)
        {
            seeds[i] = shuffled[i % shuffled.Count];
        }

        int[] assignment = new int[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double bestScore = double.MaxValue;
                int best = 0;
                for (int i = 0; i < tilesets.Count; i++)
                {
                    int distance = Math.Abs(x - seeds[i].X) + Math.Abs(y - seeds[i].Y);
                    double weight = Math.Max(1, tilesets[i].Weight);
                    double score = distance / weight;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = i;
                    }
                }
                assignment[y * width + x] = best;
            }
        }

        // Guarantee every declared tileset appears at least at its seed.
        for (int i = 0; i < tilesets.Count; i++)
        {
            Point s = seeds[i];
            assignment[s.Y * width + s.X] = i;
        }

        var rows = new string[height];
        var buffer = new char[width];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                buffer[x] = IndexToChar(assignment[y * width + x]);
            }
            rows[y] = new string(buffer);
        }
        return string.Join("\n", rows);
    }

    /// <summary>The tileset index at (x, y); 0 for single-tileset floors or out-of-range cells.</summary>
    public static int IndexAt(FloorFile floor, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(floor);
        if (floor.TilesetCells is null || x < 0 || y < 0 || x >= floor.Width || y >= floor.Height)
        {
            return 0;
        }

        string[] rows = floor.TilesetCells.Split('\n');
        if (y >= rows.Length || x >= rows[y].Length)
        {
            return 0;
        }
        return CharToIndex(rows[y][x]);
    }

    private static char IndexToChar(int index) =>
        index < 10 ? (char)('0' + index) : (char)('a' + (index - 10));

    private static int CharToIndex(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'z' => c - 'a' + 10,
        _ => 0,
    };
}
