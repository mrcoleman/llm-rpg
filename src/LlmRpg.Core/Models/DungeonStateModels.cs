using System.Text.Json.Serialization;
using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Models;

// Runtime dungeon state lives in a separate .state.json file next to the
// immutable map file, never in the grid itself.

/// <summary>
/// Runtime state of a played dungeon, stored in
/// <c>dungeons/&lt;dungeon_id&gt;.state.json</c> alongside the map file.
/// </summary>
/// <param name="Facing">Direction of the last successful move: 0=N, 1=E, 2=S, 3=W.</param>
/// <param name="EncounterInterval">
/// Step interval rolled on entry; 0 = un-rolled. Holds for the visit, and
/// documents written before the field existed deserialize to 0.
/// </param>
/// <param name="StepsSinceEncounter">
/// Successful steps since the last random encounter; 0 on spawn and after
/// one fires. Documents written before the field existed deserialize to 0.
/// </param>
/// <param name="NextEncounterPoolIndex">
/// Index into the dungeon's encounter pool for the next random encounter;
/// advanced modulo the pool length. Documents written before the field
/// existed deserialize to 0.
/// </param>
public record DungeonState(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("dungeon_id")] string DungeonId,
    [property: JsonPropertyName("floor_index")] int FloorIndex,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("facing")] int Facing,
    [property: JsonPropertyName("steps_taken")] int StepsTaken,
    [property: JsonPropertyName("visited")] IReadOnlyList<string> Visited,
    [property: JsonPropertyName("opened_chests")] IReadOnlyList<string> OpenedChests,
    [property: JsonPropertyName("unlocked_doors")] IReadOnlyList<string> UnlockedDoors,
    [property: JsonPropertyName("cleared_cells")] IReadOnlyList<string> ClearedCells,
    [property: JsonPropertyName("flags")] IReadOnlyList<string> Flags,
    [property: JsonPropertyName("encounter_interval")] int EncounterInterval = 0,
    [property: JsonPropertyName("steps_since_encounter")] int StepsSinceEncounter = 0,
    [property: JsonPropertyName("next_encounter_pool_index")] int NextEncounterPoolIndex = 0)
{
    private const int SpawnFacing = 2; // South

    /// <summary>
    /// Initial state for a freshly entered dungeon: on floor 0's entrance
    /// tile, facing South, with only the entrance cell visited.
    /// </summary>
    /// <remarks>
    /// Row-major scan (y outer, x inner): the first <see cref="TileCode.Entrance"/>
    /// tile wins; otherwise the first walkable cell. Generated dungeons always
    /// carry an entrance, so the fallback and throw are defensive only.
    /// </remarks>
    public static DungeonState Spawn(DungeonFile dungeon)
    {
        ArgumentNullException.ThrowIfNull(dungeon);

        string[] rows = dungeon.Floors[0].Tiles.Split('\n');
        char entranceChar = TileCodeChars.ToChar(TileCode.Entrance);

        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[y].Length; x++)
            {
                if (rows[y][x] == entranceChar)
                {
                    return SpawnAt(dungeon, x, y);
                }
            }
        }

        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[y].Length; x++)
            {
                if (TileRules.IsWalkable(TileCodeChars.FromChar(rows[y][x])))
                {
                    return SpawnAt(dungeon, x, y);
                }
            }
        }

        throw new InvalidOperationException(
            $"Dungeon '{dungeon.Id}' floor 0 has no walkable cell — no spawn position exists.");
    }

    private static DungeonState SpawnAt(DungeonFile dungeon, int x, int y) => new(
        Version: 1,
        DungeonId: dungeon.Id,
        FloorIndex: 0,
        X: x,
        Y: y,
        Facing: SpawnFacing,
        StepsTaken: 0,
        Visited: [DungeonCells.CellKey(0, x, y)],
        OpenedChests: [],
        UnlockedDoors: [],
        ClearedCells: [],
        Flags: []);
}

/// <summary>Cell keys for <see cref="DungeonState"/> lists, in the form <c>"floor:x,y"</c>.</summary>
public static class DungeonCells
{
    public static string CellKey(int floor, int x, int y) => $"{floor}:{x},{y}";

    /// <summary>
    /// Parses a <see cref="CellKey"/> value. Returns false, with all outs
    /// left at 0, for null/empty, wrong part count, or non-integer parts;
    /// any int values (including negatives) are accepted on success.
    /// </summary>
    public static bool TryParseCellKey(string key, out int floor, out int x, out int y)
    {
        floor = 0;
        x = 0;
        y = 0;

        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        string[] floorParts = key.Split(':');
        if (floorParts.Length != 2)
        {
            return false;
        }

        string[] coordParts = floorParts[1].Split(',');
        if (coordParts.Length != 2)
        {
            return false;
        }

        // Parse into temporaries so a failed part leaves all outs at 0.
        if (!int.TryParse(floorParts[0], out int parsedFloor) ||
            !int.TryParse(coordParts[0], out int parsedX) ||
            !int.TryParse(coordParts[1], out int parsedY))
        {
            return false;
        }

        floor = parsedFloor;
        x = parsedX;
        y = parsedY;
        return true;
    }
}
