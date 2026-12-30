namespace LlmRpg.Core.Dungeons;

// Shared tile semantics for generation, collision and rendering. The map
// char table (TileCodeChars) is the serialization format; this file is the
// single source of truth for what a tile MEANS:
//   * Walls: Wall, Door, LockedDoor and Entrance are wall-layer geometry.
//     Doors and the entrance are passable openings (and locked doors need
//     their key), but they are still drawn as walls, never as floor sprites.
//   * Floors: Floor, StairsUp, StairsDown plus the impassable floor hazards
//     (Water, Sewage, Pit, Lava, Mire, Void). Entity tiles (chests, POIs,
//     monsters, ...) sit ON a floor cell and are drawn as entities in the
//     room.
//   * Impassable floors are floor/liquid/pit surfaces that block movement
//     but are NOT walls: they keep their floor identity for rendering, the
//     minimap and the generator, while Grid.IsWalkable / DungeonRunner treat
//     them exactly like solid rock for collision. Themes opt into the subset
//     that fits their fiction via ThemeDef.ImpassableFloors.

/// <summary>
/// Tile classification rules shared by the generator, runner and renderer:
/// the wall layer (walls + doors + entrances), the floor layer (floors,
/// stairs and impassable floor hazards) and the entities that stand on floor
/// cells (chests, bosses/monsters, points of interest, teleports, exits and
/// decor).
/// </summary>
public static class TileRules
{
    /// <summary>The impassable floor tiles in canonical order.</summary>
    public static IReadOnlyList<TileCode> ImpassableFloors { get; } =
        [TileCode.Water, TileCode.Sewage, TileCode.Pit, TileCode.Lava, TileCode.Mire, TileCode.Void];

    /// <summary>
    /// True for wall-layer geometry: solid walls, doors, locked doors and the
    /// dungeon entrance. Doors and entrances remain passable at runtime
    /// (locked doors once unlocked) — this is the rendering/terrain category.
    /// </summary>
    public static bool IsWallLayer(TileCode tile) =>
        tile is TileCode.Wall or TileCode.Door or TileCode.LockedDoor or TileCode.Entrance;

    /// <summary>
    /// True for floor-layer tiles — everything that is not wall geometry:
    /// plain floor, stairs, impassable floor hazards and the floor cells an
    /// entity stands on. Rendering uses this to draw floor-cast surfaces
    /// under every non-wall tile.
    /// </summary>
    public static bool IsFloorLayer(TileCode tile) => !IsWallLayer(tile);

    /// <summary>
    /// True for the non-wall floor surfaces a player cannot cross: water,
    /// sewage, pits, lava, mire and void tears. They render as floors but
    /// block movement.
    /// </summary>
    public static bool IsImpassableFloor(TileCode tile) =>
        tile is TileCode.Water or TileCode.Sewage or TileCode.Pit
            or TileCode.Lava or TileCode.Mire or TileCode.Void;

    /// <summary>True for the stairs tiles (floors, never entities).</summary>
    public static bool IsStairs(TileCode tile) =>
        tile is TileCode.StairsUp or TileCode.StairsDown;

    /// <summary>
    /// True for entities that live in a room on a floor cell: chests,
    /// monsters (including bosses), quest triggers, points of interest,
    /// teleports, exits and decor. Stairs and doors/entrances are NOT
    /// entities — stairs are floors and doors/entrances are walls.
    /// </summary>
    public static bool IsEntity(TileCode tile) =>
        tile is TileCode.Chest or TileCode.Teleport or TileCode.MonsterSpawn
            or TileCode.QuestTrigger or TileCode.PointOfInterest or TileCode.Exit
            or TileCode.Decor;

    /// <summary>
    /// True when a tile blocks movement unconditionally: solid walls and
    /// impassable floor hazards. Doors, locked doors and the entrance are not
    /// blocked here — the runner applies door/key and entrance rules.
    /// </summary>
    public static bool BlocksMovement(TileCode tile) =>
        tile == TileCode.Wall || IsImpassableFloor(tile);

    /// <summary>
    /// True when a tile is walkable for collision purposes: everything except
    /// walls and impassable floors (doors/fixtures/features are walkable
    /// subject to the runner's door rules).
    /// </summary>
    public static bool IsWalkable(TileCode tile) => !BlocksMovement(tile);

    /// <summary>
    /// The manifest/theme snake_case name for an impassable floor tile
    /// (<c>water</c>, <c>sewage</c>, <c>pit</c>, <c>lava</c>, <c>mire</c>,
    /// <c>void</c>), or null for other tiles.
    /// </summary>
    public static string? ImpassableFloorName(TileCode tile) => tile switch
    {
        TileCode.Water => "water",
        TileCode.Sewage => "sewage",
        TileCode.Pit => "pit",
        TileCode.Lava => "lava",
        TileCode.Mire => "mire",
        TileCode.Void => "void",
        _ => null,
    };

    /// <summary>
    /// Parses an impassable-floor manifest name (<c>water</c>, <c>sewage</c>,
    /// <c>pit</c>, <c>lava</c>, <c>mire</c>, <c>void</c>). Returns false for
    /// any other name.
    /// </summary>
    public static bool TryParseImpassableFloor(string? name, out TileCode tile)
    {
        switch (name?.Trim().ToLowerInvariant())
        {
            case "water":
                tile = TileCode.Water;
                return true;
            case "sewage":
                tile = TileCode.Sewage;
                return true;
            case "pit":
                tile = TileCode.Pit;
                return true;
            case "lava":
                tile = TileCode.Lava;
                return true;
            case "mire":
                tile = TileCode.Mire;
                return true;
            case "void":
                tile = TileCode.Void;
                return true;
            default:
                tile = default;
                return false;
        }
    }
}
