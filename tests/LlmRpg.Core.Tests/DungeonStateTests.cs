using System.Text.Json;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for T1.1 (POC 2 phase 1): the DungeonState record, the cell-key
// helpers, Spawn, and the DungeonStateIo surface. Covers the card's four
// verification bullets: full round-trip (incl. empty lists),
// CellKey/TryParseCellKey round-trip (incl. multi-digit coords), Spawn on
// a generated 2-floor dungeon, and unknown-field tolerance in FromJson.

/// <summary>
/// Suite for the runtime dungeon-state surface (T1.1): DungeonState
/// round-trips through DungeonStateIo field-for-field (scalars and list
/// fields compared element-wise — record equality on IReadOnlyList&lt;T&gt;
/// is reference-based), the cell-key helpers round-trip, Spawn lands on a
/// generated dungeon's floor-0 entrance, and FromJson tolerates unknown
/// fields.
/// </summary>
public sealed class DungeonStateTests
{
    public static void Run()
    {
        FullRoundTripPreservesEveryField();
        EmptyListsRoundTripAsEmptyArrays();
        CellKeyRoundTrips();
        TryParseCellKeyRejectsMalformedKeys();
        SpawnLandsOnGeneratedEntrance();
        FromJsonToleratesUnknownFields();
        FromJsonRejectsNullAndNullDocuments();
    }

    /// <summary>
    /// A fully populated state round-trips through DungeonStateIo with
    /// every field preserved; the JSON uses snake_case keys and indented
    /// output, and re-serializes byte-identically.
    /// </summary>
    private static void FullRoundTripPreservesEveryField()
    {
        DungeonState original = new(
            Version: 1,
            DungeonId: "dg_state_test",
            FloorIndex: 0,
            X: 12,
            Y: 5,
            Facing: 2,
            StepsTaken: 42,
            Visited: ["0:12,5", "0:13,5", "1:0,0"],
            OpenedChests: ["0:7,3"],
            UnlockedDoors: ["0:8,4"],
            ClearedCells: ["0:12,5", "0:13,5"],
            Flags: ["slain_crypt_warden"]);

        string json = DungeonStateIo.ToJson(original);
        DungeonState roundTripped = DungeonStateIo.FromJson(json);

        Checks.Equal(1, roundTripped.Version, "round-trip: Version");
        Checks.Equal("dg_state_test", roundTripped.DungeonId, "round-trip: DungeonId");
        Checks.Equal(0, roundTripped.FloorIndex, "round-trip: FloorIndex");
        Checks.Equal(12, roundTripped.X, "round-trip: X");
        Checks.Equal(5, roundTripped.Y, "round-trip: Y");
        Checks.Equal(2, roundTripped.Facing, "round-trip: Facing");
        Checks.Equal(42, roundTripped.StepsTaken, "round-trip: StepsTaken");

        // NB: record equality on IReadOnlyList<string> is reference-based,
        // so the list fields are compared element-wise via their joined form.
        Checks.Equal("0:12,5,0:13,5,1:0,0", string.Join(",", roundTripped.Visited), "round-trip: Visited");
        Checks.Equal("0:7,3", string.Join(",", roundTripped.OpenedChests), "round-trip: OpenedChests");
        Checks.Equal("0:8,4", string.Join(",", roundTripped.UnlockedDoors), "round-trip: UnlockedDoors");
        Checks.Equal("0:12,5,0:13,5", string.Join(",", roundTripped.ClearedCells), "round-trip: ClearedCells");
        Checks.Equal("slain_crypt_warden", string.Join(",", roundTripped.Flags), "round-trip: Flags");

        // snake_case keys (the D1 record shape) — no PascalCase member leak.
        foreach (string key in new[]
        {
            "\"version\"", "\"dungeon_id\"", "\"floor_index\"", "\"x\"", "\"y\"",
            "\"facing\"", "\"steps_taken\"", "\"visited\"", "\"opened_chests\"",
            "\"unlocked_doors\"", "\"cleared_cells\"", "\"flags\"",
        })
        {
            Checks.True(json.Contains(key, StringComparison.Ordinal), $"JSON contains key {key}");
        }

        Checks.True(!json.Contains("DungeonId", StringComparison.Ordinal), "no DungeonId leak");
        Checks.True(!json.Contains("StepsTaken", StringComparison.Ordinal), "no StepsTaken leak");
        Checks.True(!json.Contains("OpenedChests", StringComparison.Ordinal), "no OpenedChests leak");

        // Indented output + deterministic re-serialization.
        Checks.True(json.Contains('\n') || json.Contains('\r'), "ToJson is indented");
        Checks.Equal(json, DungeonStateIo.ToJson(roundTripped), "re-serialize after round-trip matches");
    }

    /// <summary>
    /// A state whose lists are all empty serializes them as [] and
    /// round-trips them back as empty lists.
    /// </summary>
    private static void EmptyListsRoundTripAsEmptyArrays()
    {
        DungeonState original = new(
            Version: 1,
            DungeonId: "dg_state_empty",
            FloorIndex: 0,
            X: 0,
            Y: 0,
            Facing: 2,
            StepsTaken: 0,
            Visited: [],
            OpenedChests: [],
            UnlockedDoors: [],
            ClearedCells: [],
            Flags: []);

        string json = DungeonStateIo.ToJson(original);
        Checks.True(json.Contains("[]", StringComparison.Ordinal), "empty lists serialize as []");

        DungeonState roundTripped = DungeonStateIo.FromJson(json);
        Checks.Equal(0, roundTripped.Visited.Count, "empty Visited round-trips empty");
        Checks.Equal(0, roundTripped.OpenedChests.Count, "empty OpenedChests round-trips empty");
        Checks.Equal(0, roundTripped.UnlockedDoors.Count, "empty UnlockedDoors round-trips empty");
        Checks.Equal(0, roundTripped.ClearedCells.Count, "empty ClearedCells round-trips empty");
        Checks.Equal(0, roundTripped.Flags.Count, "empty Flags round-trips empty");
    }

    /// <summary>
    /// CellKey builds "floor:x,y" and TryParseCellKey round-trips it —
    /// including multi-digit and negative coordinates (any int values are
    /// accepted).
    /// </summary>
    private static void CellKeyRoundTrips()
    {
        Checks.Equal("0:12,5", DungeonCells.CellKey(0, 12, 5), "CellKey(0, 12, 5)");

        // Multi-digit coordinates round-trip.
        Checks.Equal("12:345,6789", DungeonCells.CellKey(12, 345, 6789), "CellKey multi-digit");
        Checks.True(DungeonCells.TryParseCellKey("12:345,6789", out int mf, out int mx, out int my),
            "TryParseCellKey accepts a multi-digit key");
        Checks.Equal(12, mf, "multi-digit: floor");
        Checks.Equal(345, mx, "multi-digit: x");
        Checks.Equal(6789, my, "multi-digit: y");

        // CellKey/TryParseCellKey round-trip over a spread of values,
        // negatives included.
        foreach ((int floor, int x, int y) in new[]
        {
            (0, 0, 0), (3, 23, 7), (99, 100, 200), (-2, -1, 0), (-7, 42, -42),
        })
        {
            string key = DungeonCells.CellKey(floor, x, y);
            Checks.True(DungeonCells.TryParseCellKey(key, out int pf, out int px, out int py),
                $"round-trip parses {key}");
            Checks.Equal(floor, pf, $"round-trip floor of {key}");
            Checks.Equal(x, px, $"round-trip x of {key}");
            Checks.Equal(y, py, $"round-trip y of {key}");
        }
    }

    /// <summary>
    /// Malformed keys are rejected with false and all outs set to 0:
    /// null/empty, wrong part count, extra parts, non-integer parts.
    /// </summary>
    private static void TryParseCellKeyRejectsMalformedKeys()
    {
        string?[] badKeys =
        [
            null,            // null key
            "",              // empty key
            "0",             // no colon (wrong part count)
            "0:5",           // no comma (wrong part count)
            "0:1,2,3",       // extra comma parts
            "0:1:2",         // extra colon parts
            "abc",           // no colon at all
            "x:1,2",         // non-integer floor
            "0:x,2",         // non-integer x
            "0:1,y",         // non-integer y
            "0:1,",          // empty y part
            ":1,2",          // empty floor part
        ];

        foreach (string? key in badKeys)
        {
            bool parsed = DungeonCells.TryParseCellKey(key!, out int f, out int x, out int y);
            Checks.True(!parsed, $"TryParseCellKey rejects {key ?? "null"}");
            Checks.Equal(0, f, $"reject {key ?? "null"}: floor out is 0");
            Checks.Equal(0, x, $"reject {key ?? "null"}: x out is 0");
            Checks.Equal(0, y, $"reject {key ?? "null"}: y out is 0");
        }
    }

    /// <summary>
    /// Spawn on a generated 2-floor dungeon lands on floor 0's 'E' tile
    /// (row-major scan) with the entrance visited and everything else
    /// empty.
    /// </summary>
    private static void SpawnLandsOnGeneratedEntrance()
    {
        DungeonFile dungeon = DungeonGenerator.Generate(new DungeonRequest("dg_state_test", "crypt", 2, 12, 918273));
        DungeonState state = DungeonState.Spawn(dungeon);

        // Locate floor 0's entrance tile independently of Spawn — row-major
        // (y outer, x inner), the same order Spawn scans in.
        FloorFile floor0 = dungeon.Floors[0];
        Grid grid = Grid.FromRowStrings(floor0.Tiles.Split('\n'));
        (int x, int y)? entrance = null;
        for (int y = 0; y < grid.Height && entrance is null; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == TileCode.Entrance)
                {
                    entrance = (x, y);
                    break;
                }
            }
        }

        Checks.True(entrance is not null, "generated floor 0 has an entrance tile");
        (int ex, int ey) = entrance ?? (-1, -1);

        Checks.Equal(ex, state.X, "Spawn X is the entrance tile's x");
        Checks.Equal(ey, state.Y, "Spawn Y is the entrance tile's y");
        Checks.True(grid.InBounds(state.X, state.Y), "Spawn position is in bounds");
        if (grid.InBounds(state.X, state.Y))
        {
            Checks.Equal(TileCode.Entrance, grid.Get(state.X, state.Y), "Spawn position holds the entrance tile");
        }

        Checks.Equal("dg_state_test", state.DungeonId, "Spawn DungeonId echoes the dungeon id");
        Checks.Equal(0, state.FloorIndex, "Spawn FloorIndex is 0");
        Checks.Equal(2, state.Facing, "Spawn Facing is South (2, per D2)");
        Checks.Equal(0, state.StepsTaken, "Spawn StepsTaken is 0");
        Checks.Equal(1, state.Version, "Spawn Version is 1");

        Checks.Equal(1, state.Visited.Count, "Spawn Visited holds exactly one cell");
        Checks.Equal($"0:{ex},{ey}", state.Visited[0], "Spawn Visited[0] is the entrance cell key");

        Checks.Equal(0, state.OpenedChests.Count, "Spawn OpenedChests is empty");
        Checks.Equal(0, state.UnlockedDoors.Count, "Spawn UnlockedDoors is empty");
        Checks.Equal(0, state.ClearedCells.Count, "Spawn ClearedCells is empty");
        Checks.Equal(0, state.Flags.Count, "Spawn Flags is empty");
    }

    /// <summary>
    /// FromJson tolerates an unknown JSON field (System.Text.Json's
    /// default): the hand-built document parses and the known fields
    /// deserialize.
    /// </summary>
    private static void FromJsonToleratesUnknownFields()
    {
        const string json = """
            {
              "version": 1,
              "dungeon_id": "dg_state_test",
              "floor_index": 0,
              "x": 3,
              "y": 7,
              "facing": 1,
              "steps_taken": 9,
              "visited": ["0:3,7"],
              "opened_chests": [],
              "unlocked_doors": [],
              "cleared_cells": [],
              "flags": [],
              "future_field": 42
            }
            """;

        DungeonState? state = null;
        bool threw = false;
        try
        {
            state = DungeonStateIo.FromJson(json);
        }
        catch (Exception)
        {
            // Report via the check below instead of crashing the suite.
            threw = true;
        }

        Checks.True(!threw, "FromJson tolerates an unknown field");
        if (threw || state is null)
        {
            return;
        }

        Checks.Equal("dg_state_test", state.DungeonId, "unknown-field JSON: DungeonId");
        Checks.Equal(3, state.X, "unknown-field JSON: X");
        Checks.Equal(7, state.Y, "unknown-field JSON: Y");
        Checks.Equal(1, state.Facing, "unknown-field JSON: Facing");
        Checks.Equal(9, state.StepsTaken, "unknown-field JSON: StepsTaken");
        Checks.Equal(1, state.Visited.Count, "unknown-field JSON: Visited count");
        Checks.Equal("0:3,7", state.Visited[0], "unknown-field JSON: Visited[0]");
    }

    /// <summary>
    /// FromJson's documented guards: a null argument throws
    /// ArgumentNullException, the JSON null literal throws JsonException.
    /// </summary>
    private static void FromJsonRejectsNullAndNullDocuments()
    {
        bool nullArgThrew = false;
        try
        {
            DungeonStateIo.FromJson(null!);
        }
        catch (ArgumentNullException)
        {
            nullArgThrew = true;
        }
        Checks.True(nullArgThrew, "FromJson(null) throws ArgumentNullException");

        bool nullDocThrew = false;
        try
        {
            DungeonStateIo.FromJson("null");
        }
        catch (JsonException)
        {
            nullDocThrew = true;
        }
        Checks.True(nullDocThrew, "FromJson(\"null\") throws JsonException");
    }
}
