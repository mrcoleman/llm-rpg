using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Dungeons;

/// <summary>
/// One tileset's individual surface texture paths. Each role (wall, floor,
/// ceiling, door) has one or more PNG paths; the renderer picks a deterministic
/// variant per world cell so multiple variants can be mixed across a floor.
/// </summary>
public record TilesetTextures(
    IReadOnlyList<string> Walls,
    IReadOnlyList<string> Floors,
    IReadOnlyList<string> Ceilings,
    IReadOnlyList<string> Doors);

/// <summary>
/// Multi-tileset helpers for dungeon themes. A theme's ordered tileset list
/// defines its visual sections (e.g. crypt halls, sewer channels, mixed
/// sewer-through-crypt). The generator deterministically partitions walkable
/// cells into weighted nearest-seed regions on a derived RNG stream (so the
/// existing carving RNG draw order is untouched) and stores the assignment as
/// compact base36 row strings on <see cref="FloorFile.TilesetCells"/>. Single-
/// tileset themes omit the field entirely (legacy-compatible maps).
///
/// Tileset art is stored as individual textures per surface role and variant
/// (never a 2x2 atlas). Default convention: <c>themes/{theme}/{role}_{NN}.png</c>
/// for a single-tileset theme and
/// <c>themes/{theme}/tilesets/{tilesetId}/{role}_{NN}.png</c> for multi-
/// tileset themes. Impassable-floor hazard textures are theme-level and
/// always live at <c>themes/{theme}/{hazard}_01.png</c> (water, sewage, pit,
/// lava, mire, void) for the hazards the theme declares.
/// </summary>
public static class DungeonTilesets
{
    private const long AssignmentStreamIndex = 4242;
    private const string DefaultTilesetId = "main";

    /// <summary>The four tileset surface roles, in canonical order.</summary>
    public static IReadOnlyList<string> SurfaceRoles { get; } = ["wall", "floor", "ceiling", "door"];

    /// <summary>The theme-level impassable-floor texture roles, in canonical order.</summary>
    public static IReadOnlyList<string> HazardSurfaceRoles { get; } =
        ["water", "sewage", "pit", "lava", "mire", "void"];

    /// <summary>
    /// Default pack-relative texture path for a theme-level impassable-floor
    /// surface (<c>themes/{theme}/{role}_01.png</c>). Hazards are a property
    /// of the dungeon theme (not an individual tileset section), so every
    /// section of the floor shares the theme's hazard floor textures.
    /// </summary>
    public static string HazardTexturePath(string themeId, TileCode hazard)
    {
        string role = TileRules.ImpassableFloorName(hazard)
            ?? throw new ArgumentException($"Tile {hazard} is not an impassable floor hazard.", nameof(hazard));
        return $"themes/{themeId}/{role}_01.png";
    }

    /// <summary>
    /// The theme's declared impassable-floor textures in canonical hazard
    /// order: one <c>themes/{theme}/{role}_01.png</c> path per hazard in
    /// <see cref="ThemeDef.ImpassableFloors"/>. Themes that declare no
    /// hazards (legacy maps) return an empty list — no unused texture slots
    /// are planned or manifested.
    /// </summary>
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

    /// <summary>All theme-level impassable-floor texture paths declared by <paramref name="theme"/>.</summary>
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

    /// <summary>
    /// Default pack-relative texture path for one tileset surface role variant
    /// (<paramref name="variant"/> is 1-based). Single-tileset themes flatten
    /// into <c>themes/{theme}/{role}_NN.png</c>; multi-tileset themes use a
    /// per-tileset folder <c>themes/{theme}/tilesets/{tilesetId}/{role}_NN.png</c>.
    /// </summary>
    public static string DefaultTexturePath(
        string themeId, string tilesetId, bool singleTileset, string role, int variant)
    {
        string file = $"{role}_{variant:00}.png";
        return singleTileset
            ? $"themes/{themeId}/{file}"
            : $"themes/{themeId}/tilesets/{tilesetId}/{file}";
    }

    /// <summary>
    /// Resolves the individual surface texture paths of one tileset index.
    /// Explicit manifest lists are returned as-is; an omitted role resolves to
    /// its default single variant (<c>_01.png</c>). Out-of-range indexes clamp
    /// to the first tileset.
    /// </summary>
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

    /// <summary>All individual texture paths of one tileset in wall/floor/ceiling/door order.</summary>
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

    /// <summary>All individual texture paths of a theme, grouped by tileset in index order.</summary>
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

    /// <summary>
    /// Assigns a tileset index to every cell of <paramref name="grid"/> for a
    /// multi-tileset theme and returns base36 row strings joined with '\n', or
    /// null for single-tileset themes. Deterministic from
    /// (theme tilesets, grid, floorSeed); uses its own derived RNG stream so
    /// existing map generation output is unchanged.
    /// </summary>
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

        // Pick one distinct seed cell per tileset (shuffled candidates, own RNG).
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

    /// <summary>
    /// The tileset index at (x, y) on a floor (0 for legacy/single-tileset
    /// floors or out-of-range cells).
    /// </summary>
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
