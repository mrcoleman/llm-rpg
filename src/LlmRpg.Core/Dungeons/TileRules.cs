namespace LlmRpg.Core.Dungeons;

/// <summary>
/// Tile classification shared by generator, runner and renderer: wall layer,
/// floor layer, and entities standing on floor cells. Impassable floors are
/// floor surfaces that block movement without being walls.
/// </summary>
public static class TileRules
{
    /// <summary>The impassable floor tiles in canonical order.</summary>
    public static IReadOnlyList<TileCode> ImpassableFloors { get; } =
        [TileCode.Water, TileCode.Sewage, TileCode.Pit, TileCode.Lava, TileCode.Mire, TileCode.Void];

    /// <summary>Wall-layer geometry (walls, doors, entrance); passable doors/entrance still render as walls.</summary>
    public static bool IsWallLayer(TileCode tile) =>
        tile is TileCode.Wall or TileCode.Door or TileCode.LockedDoor or TileCode.Entrance;

    /// <summary>True for non-wall tiles: floor, stairs, impassable hazards, and entity floor cells.</summary>
    public static bool IsFloorLayer(TileCode tile) => !IsWallLayer(tile);

    /// <summary>True for impassable floor surfaces (water, sewage, pit, lava, mire, void); they render as floors.</summary>
    public static bool IsImpassableFloor(TileCode tile) =>
        tile is TileCode.Water or TileCode.Sewage or TileCode.Pit
            or TileCode.Lava or TileCode.Mire or TileCode.Void;

    /// <summary>True for the stairs tiles (floors, never entities).</summary>
    public static bool IsStairs(TileCode tile) =>
        tile is TileCode.StairsUp or TileCode.StairsDown;

    /// <summary>True for entities on a floor cell (chests, monsters, triggers, POIs, teleports, exits, decor); stairs and doors are not entities.</summary>
    public static bool IsEntity(TileCode tile) =>
        tile is TileCode.Chest or TileCode.Teleport or TileCode.MonsterSpawn
            or TileCode.QuestTrigger or TileCode.PointOfInterest or TileCode.Exit
            or TileCode.Decor;

    /// <summary>True for walls and impassable floors; doors/entrance are handled by the runner.</summary>
    public static bool BlocksMovement(TileCode tile) =>
        tile == TileCode.Wall || IsImpassableFloor(tile);

    /// <summary>True when walkable for collision: everything except walls and impassable floors.</summary>
    public static bool IsWalkable(TileCode tile) => !BlocksMovement(tile);

    /// <summary>Snake_case name for an impassable floor tile, or null for other tiles.</summary>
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

    /// <summary>Parses an impassable-floor manifest name; returns false for any other name.</summary>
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
