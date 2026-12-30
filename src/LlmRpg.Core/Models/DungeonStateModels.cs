using System.Text.Json.Serialization;
using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Models;

// Runtime dungeon-state records for spec D1 / §12.5 / §12.7: the state of a
// played dungeon lives in a SEPARATE file
// campaigns/<campaign_id>/dungeons/<dungeon_id>.state.json, next to the
// (immutable) map file — runtime overrides (visited / opened chests /
// unlocked doors / cleared cells / position / facing / steps / fired flags)
// never go into the grid itself (§12.7: "Runtime state … is stored
// alongside, not in the grid"). JSON names are snake_case via
// [JsonPropertyName] attributes (same convention as DungeonModels.cs).
// Cells are identified by "floor:x,y" keys (<see cref="DungeonCells"/>);
// <see cref="DungeonState.Spawn"/> derives the initial position from a
// <see cref="DungeonFile"/>'s entrance tile.

/// <summary>
/// The runtime state of a played dungeon (spec D1, §12.5, §12.7) — the root
/// record of <c>dungeons/&lt;dungeon_id&gt;.state.json</c>, stored alongside
/// (never inside) the immutable map file. Created via <see cref="Spawn"/>
/// and persisted by T1.2's SaveRepository wiring.
/// </summary>
/// <param name="Version">
/// Save-format version for migrations (A.5) — currently 1.
/// </param>
/// <param name="DungeonId">Id of the dungeon this state belongs to.</param>
/// <param name="FloorIndex">0-based index of the floor the party stands on.</param>
/// <param name="X">Tile x coordinate of the party's position.</param>
/// <param name="Y">Tile y coordinate of the party's position.</param>
/// <param name="Facing">
/// Direction of the last successful move — 0=N, 1=E, 2=S, 3=W (D2).
/// </param>
/// <param name="StepsTaken">
/// Total steps taken in this dungeon (§12.5 step counter); persisted.
/// </param>
/// <param name="Visited">Cell keys of visited cells (<see cref="DungeonCells"/>).</param>
/// <param name="OpenedChests">Cell keys of opened chests.</param>
/// <param name="UnlockedDoors">Cell keys of unlocked doors.</param>
/// <param name="ClearedCells">Cell keys of cleared cells.</param>
/// <param name="Flags">Fired flag names.</param>
/// <param name="EncounterInterval">
/// The §12.8 step interval rolled on dungeon entry (D3 —
/// <see cref="Dungeons.DungeonRunner.RollEncounters"/>); 0 = un-rolled
/// (a fresh <see cref="Spawn"/> state never fires encounters — the POC 2
/// behavior). The interval holds for the visit (D4). A state document
/// written before this field existed deserializes to the 0 default (the
/// M2 D3 <c>CampaignMeta.time</c> precedent).
/// </param>
/// <param name="StepsSinceEncounter">
/// Successful steps taken since the last random encounter (§12.8 / §12.5
/// persistence; D3) — 0 on spawn and after an encounter fires. A state
/// document written before this field existed deserializes to the 0
/// default.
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
    [property: JsonPropertyName("steps_since_encounter")] int StepsSinceEncounter = 0)
{
    /// <summary>
    /// The facing of a freshly spawned party: South (D2 convention
    /// 0=N, 1=E, 2=S, 3=W).
    /// </summary>
    private const int SpawnFacing = 2;

    /// <summary>
    /// Creates the initial state for a freshly entered dungeon: the party
    /// stands on floor 0's entrance tile ('E', spec Appendix A.3), facing
    /// South, with zero steps and only the entrance cell visited.
    /// </summary>
    /// <remarks>
    /// The entrance is found by a row-major scan (y outer, x inner) of
    /// floor 0: the first <see cref="TileCode.Entrance"/> tile wins; the
    /// fallback is the first walkable cell in the same order (impassable
    /// floors are not walkable). Generated dungeons always carry an 'E', so the
    /// fallback and the pathological throw below are defensive only.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="dungeon"/> is null.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when floor 0 has no walkable cell at all — no spawn position
    /// exists (defensive only; generated dungeons always have an 'E').
    /// </exception>
    public static DungeonState Spawn(DungeonFile dungeon)
    {
        ArgumentNullException.ThrowIfNull(dungeon);

        string[] rows = dungeon.Floors[0].Tiles.Split('\n');
        char entranceChar = TileCodeChars.ToChar(TileCode.Entrance);

        // Row-major scan (y outer, x inner): the first 'E' tile wins.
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

        // Fallback: the first walkable cell (non-wall, non-impassable-floor)
        // in the same order.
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

    /// <summary>
    /// Builds the spawn state at (x, y) on floor 0.
    /// </summary>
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

/// <summary>
/// Cell-key helpers for the <see cref="DungeonState"/> list fields: the cell
/// (x, y) on floor <c>f</c> is identified by the string <c>"f:x,y"</c>
/// (e.g. <c>"0:12,5"</c>).
/// </summary>
public static class DungeonCells
{
    /// <summary>
    /// Builds the cell key for (x, y) on <paramref name="floor"/>:
    /// <c>"floor:x,y"</c> — <c>CellKey(0, 12, 5)</c> → <c>"0:12,5"</c>.
    /// </summary>
    public static string CellKey(int floor, int x, int y) => $"{floor}:{x},{y}";

    /// <summary>
    /// Parses a cell key produced by <see cref="CellKey"/>. Returns false —
    /// with all outs set to 0 — for null/empty keys, a wrong part count, or
    /// non-integer parts; any int values are accepted on success (negative
    /// coordinates included).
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
