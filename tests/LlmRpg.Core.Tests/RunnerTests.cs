using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for T1.3 (POC 2 phase 1): the DungeonRunner movement surface on a
// generated 2-floor dungeon ("crypt", seed 5157 — in-memory, temp-free;
// 5150 was the card's suggestion but its floor 0 carries no locked door —
// 5157 is the nearest seed providing every scan spot):
// wall blocks leave the state untouched, open-cell moves advance
// position/steps/visited/facing, locked doors block until their key lands
// in UnlockedDoors, out-of-bounds moves are BlockedWall, Facing tracks the
// last successful move, and two runners from the same start state + the
// same move sequence reach identical final states.
//
// T1.4 APPENDS the tile-event scenarios on a quest-BOUND version of the
// same generation (seed 5157 + QuestBinder.BindQuest with binder seed
// 424242): the synthetic quest paints one chest flag ("rubies_recovered",
// chest purpose) + one door flag ("crypt_door_key", door purpose). The
// scenarios locate each FlagPlacement's cell, approach it from a walkable,
// non-locked-door 4-neighbor, and check the event batches: the chest opens
// once (ChestOpened + item display name + FlagSet) and re-steps are silent;
// the locked door blocks with DoorLocked (the simulated key hand-off note),
// TryUnlockDoor fires DoorUnlocked without a flag, crossing fires the door
// flag once (re-crossing silent); the unbound generator cells (no flag
// placement) open/unlock but fire no flag; and DrainEvents returns a
// snapshot then clears.
//
// T1.5 APPENDS the stairs floor-transition scenarios (spec D3) on a
// generated 4-FLOOR version of the same seed 5157 generation (floor 0
// carries E+N, floors 1–2 carry U+N, floor 3 carries U only): stepping onto
// floor 0's 'N' lands exactly on floor 1's FIRST row-major 'U' cell with
// FloorChanged "floor 0 -> floor 1"; stepping onto floor 2's 'U' lands on
// floor 1's FIRST 'N' with "floor 2 -> floor 1"; facing is preserved across
// both transitions, StepsTaken counts the move once, the arrival cell joins
// Visited, CurrentGrid reflects the new floor, and arrival on the partner
// stairs tile fires no further FloorChanged; a hand-built 2-floor dungeon
// whose floor 1 lacks the partner 'U' throws InvalidOperationException
// (generation anomaly) with zero state change.
//
// T1.6 APPENDS the teleport warp scenarios (spec D4) — the seeded pairing
// (constructor precomputation) and the step-on warp. SEED SCAN: seed 5157
// yields 0 'T' tiles on the 2-floor shape and 1 on the 4-floor shape (the
// odd leftover pairs with floor-0 'E' (0:23,9)), so the scenarios use seed
// 5153 (4 floors — scanned 5150–5170: the ≥2-'T' seeds are
// 5153/5154/5155/5156/5167/5168): TWO 'T' cells — floor 0 (21,13) and
// floor 3 (7,15) — pairing into ONE cross-floor pair (0:21,13) <->
// (3:7,15); both cells carry a walkable, non-locked-door approach ((20,13)
// step E, (8,15) step W). Two runners from the same spawn step onto the
// same pad and reach identical final state (JSON + spot-checks + identical
// Teleported detail, matching the reproduced D4 pairing); stepping onto a
// paired pad warps to the partner (facing / steps / visited contract); a
// teleport-only quest (FlagDecl "crypt_warp_gate", bound onto the 2-floor
// seed 5157 generation with the shared binder seed 424242 — the pad lands
// on floor 1 (9,15), approach (9,14) step S; the single 'T' cell pairs with
// floor-0 'E' (0:23,9) as the odd leftover) fires its teleport flag once
// (re-step silent, the warp still happens); a cross-floor warp leaves
// CurrentGrid on the partner's floor; and a hand-built degenerate dungeon
// (floor 0 rows ["..", ".T"], no 'E', exactly ONE 'T' cell) leaves the odd
// leftover unpaired — stepping onto it stays with the pinned
// "no pair — stay" detail. The odd leftover's 'E' partner is
// DESTINATION-ONLY (D4: the warp trigger is stepping onto a 'T' tile;
// §21.2: "teleport tiles warp") — stepping onto the entrance cell fires
// nothing (EntranceIsNeverAWarpSource).
//
// T1.7 APPENDS the monster-marker / simulate-victory / exit scenarios
// (spec D7). The bound monster scenario builds MonsterQuest (ONE monster
// FlagDecl "warden_felled" + BossId "crypt_warden" → the deterministic
// "boss_crypt_warden" party, NO draw), bound onto the shared seed 5157
// generation with the shared binder seed 424242 — the 'Q' cell lands on
// floor 1 (8,15), approach (9,15) step West: stepping onto it emits
// MonsterMarker with the pinned "party boss_crypt_warden — combat TBD —
// simulate victory" detail, SimulateVictory fires FlagSet +
// SimulatedVictory (in that order) and joins the cell key to
// ClearedCells, stepping off and back on is silent (no MonsterMarker),
// and SimulateVictory again on the cleared cell returns false with no
// event. The off-trigger check (a plain floor cell → false, no event,
// state unchanged). The UNBOUND generator M cell — seed 5157's 2-floor
// shape keeps M cells on floor 1 ((11,0) and (14,10), feature party
// "crypt_band1_bonetide", no flag placement; both carry a walkable
// approach, so the shared seed needs NO nearby-seed scan) — which emits
// the marker with the feature's party id, clears, and fires no FlagSet.
// The exit scenario (floor 0's 'X' at (0,12), approach (0,11) step
// South) — stepping onto it fires ExitReached "exit reached at {key}"
// with no flag and no state change beyond the move (re-stepping
// re-fires — no once-only state).
//
// T1.8 APPENDS the session-persistence scenarios (spec D1 / §12.5 / §12.7)
// on a temp-dir SaveRepository ("llm-rpg-runnertests-" roots, cleaned up):
// the resume round-trip drives a deterministic ~30-op mixed session on the
// 4-floor generation (a BFS walk from the floor-0 entrance to the
// down-stairs approach, the stair step onto floor 0's 'N' — the session's
// exactly ONE transition — and a fixed tail of direction attempts incl. an
// out-of-bounds block), then Save → fresh Load reproduces FloorIndex /
// position / facing / steps / ALL list fields + the state JSON
// identically; the loaded runner's re-save writes a byte-identical state
// file (save→load→save); the map file stays untouched through the saves
// (§12.4 immutability); one more fixed move sequence on the loaded runner
// matches the twin that kept running past the save point (final JSON
// equality); and Load with ONLY the map file written falls back to the
// spawn — floor 0's first 'E' cell (independent row-major scan), facing
// South, zero steps, the entrance key the only visited entry, Version 1,
// and no state file written (Load stays read-only).
//
// The PHASE-3 controls rework APPENDS the in-place-turn and backward-step
// scenarios (the 3D-style walk controls — the owner feedback on T3.2's
// absolute-direction movement): TurnRight/TurnLeft rotate Facing through
// the D2 cycle (N→E→S→W→N / its inverse) with nothing else changing and
// no tile event; MoveBackward steps opposite the facing with Facing
// PRESERVED (the party walks backward without turning around — the
// camera does not spin), counting the step and marking the cell visited;
// a backward step into a wall blocks with the state unchanged (the same
// block contract as a forward move into the wall).

/// <summary>
/// Suite for the DungeonRunner movement surface (T1.3): wall / locked-door /
/// out-of-bounds blocks with no state change, successful moves advancing
/// X/Y/Facing/StepsTaken/Visited, the Opposite/Delta helpers against the D2
/// convention, and the replay determinism contract (same start state + same
/// moves → identical final state). T1.4 APPENDS the tile-event scenarios:
/// chest open + flag once (D6), door block / unlock / cross-flag once (D5),
/// unbound generator cells fire no flag, and the DrainEvents snapshot +
/// clear contract. T1.5 APPENDS the stairs floor-transition scenarios
/// (D3): down/up transitions to the partner stairs tile with FloorChanged,
/// facing preserved, the arrival re-event guard, and the missing-partner
/// anomaly throw with zero state change. T1.6 APPENDS the teleport warp
/// scenarios (D4): the seeded pairing is deterministic across runner
/// instances (reproduced pairing + identical final state), stepping onto a
/// paired pad warps to the partner (facing preserved, one step counted,
/// both cells visited), a bound teleport flag fires once-only, a
/// cross-floor warp leaves CurrentGrid on the partner's floor, an
/// unpaired pad stays put with the "no pair — stay" detail, and the odd
/// leftover's 'E' partner is destination-only (stepping onto the
/// entrance cell fires nothing). T1.7 APPENDS the monster / exit
/// scenarios (D7): the bound 'Q' step emits MonsterMarker with the boss
/// party id, SimulateVictory fires the monster flag once + marks the
/// cell cleared (FlagSet first, SimulatedVictory last — re-steps are
/// silent, the re-call returns false), an off-trigger returns false
/// with no event and no state change, an unbound generator 'M' cell
/// clears without a flag, and an 'X' step fires ExitReached with no
/// side effects beyond the move. T1.8 APPENDS the session-persistence
/// scenarios (D1 / §12.7): the save/load resume round-trip on a ~30-op
/// mixed session with exactly one stair transition (state + JSON
/// identity), further moves after resume matching the twin that kept
/// running, the save→load→save byte-identical state file, the map file
/// untouched through the saves, and the first-entry spawn fallback with
/// no state file present. The PHASE-3 controls rework APPENDS the
/// in-place-turn and backward-step scenarios (the 3D-style walk controls):
/// TurnRight/TurnLeft rotate Facing through the D2 cycle with nothing else
/// changing and no events, MoveBackward steps opposite the facing with
/// Facing preserved (steps + visited as usual), and a backward step into
/// a wall blocks with the state unchanged.
/// </summary>
public sealed class RunnerTests
{
    /// <summary>The shared generation seed for every scenario's dungeon.</summary>
    private const long Seed = 5157;

    /// <summary>The QuestBinder seed for the T1.4 event scenarios' bound dungeon.</summary>
    private const long BindSeed = 424242;

    /// <summary>The synthetic quest's chest flag name (T1.4 scenarios).</summary>
    private const string ChestFlagName = "rubies_recovered";

    /// <summary>The synthetic quest's door flag name (T1.4 scenarios).</summary>
    private const string DoorFlagName = "crypt_door_key";

    /// <summary>
    /// The teleport scenarios' generation seed (T1.6): the shared seed 5157
    /// yields 0 'T' tiles on the 2-floor shape and 1 on the 4-floor shape,
    /// so the suite uses 5153 — a 4-floor generation carrying TWO 'T' cells
    /// (floor 0 (21,13) and floor 3 (7,15)) that pair into ONE cross-floor
    /// pair, both with a walkable approach. Scanned 5150–5170: the ≥2-'T'
    /// seeds are 5153/5154/5155/5156/5167/5168.
    /// </summary>
    private const long TeleportSeed = 5153;

    /// <summary>The synthetic quest's teleport flag name (T1.6 scenarios).</summary>
    private const string TeleportFlagName = "crypt_warp_gate";

    /// <summary>The synthetic quest's monster flag name (T1.7 scenarios).</summary>
    private const string MonsterFlagName = "warden_felled";

    /// <summary>
    /// The synthetic monster quest's boss id (T1.7 scenarios) — the bound
    /// party id is the deterministic "boss_" + this id (no draw).
    /// </summary>
    private const string MonsterBossId = "crypt_warden";

    public static void Run()
    {
        HelpersMatchTheD2Convention();
        ConstructorRejectsNullArguments();
        WallBlockLeavesStateUnchanged();
        OpenCellMoveAdvancesStateAndFacing();
        LockedDoorBlocksUntilItsKeyIsUnlocked();
        OutOfBoundsMoveIsBlockedAsWall();
        FacingTracksLastSuccessfulMove();
        DeterminismSameStartSameMoves();
        ChestEventFiresOnceThenGoesSilent();
        DoorUnlockAndCrossFireFlagOnce();
        UnboundGeneratorCellsFireNoFlag();
        DrainEventsReturnsSnapshotAndClears();

        // ---- T1.5: stairs floor transitions (D3) ----
        StairsDownTransitionToNextFloor();
        StairsUpTransitionToPreviousFloor();
        MissingStairsPartnerThrowsWithoutStateChange();

        // ---- T1.6: teleport warp + seeded pairing (D4) ----
        TeleportPairingIsDeterministic();
        TeleportWarpMechanics();
        TeleportFlagFiresOnceOnly();
        CrossFloorTeleportWarpUpdatesCurrentGrid();
        UnpairedTeleportStays();
        EntranceIsNeverAWarpSource();

        // ---- T1.7: monster markers + simulate victory + exit (D7) ----
        BoundMonsterMarkerAndSimulateVictory();
        SimulateVictoryOffTriggerReturnsFalse();
        UnboundMonsterCellClearsWithoutFlag();
        ExitReachedFiresOnExitStep();

        // ---- T1.8: session persistence (D1 / §12.7) ----
        SaveLoadResumeRoundTrip();
        LoadWithoutStateFileSpawnsAtEntrance();

        // ---- Phase 3 controls rework: in-place turns + backward steps ----
        TurnsRotateFacingInPlace();
        BackwardStepPreservesFacing();
        BackwardStepIntoWallIsBlocked();
    }

    /// <summary>
    /// Generates the suite's shared dungeon: 2 floors, "crypt", the shared
    /// seed — in-memory and temp-free.
    /// </summary>
    private static DungeonFile GenerateDungeon() =>
        DungeonGenerator.Generate(new DungeonRequest("dg_runner_test", "crypt", 2, 12, Seed));

    /// <summary>Parses floor 0's tile rows into a grid (the suite's scan surface).</summary>
    private static Grid ParseFloor0(DungeonFile dungeon) =>
        Grid.FromRowStrings(dungeon.Floors[0].Tiles.Split('\n'));

    /// <summary>
    /// Maps an orthogonal (dx, dy) delta to its <see cref="Direction"/>.
    /// </summary>
    private static Direction DirectionFromDelta(int dx, int dy) => (dx, dy) switch
    {
        (0, -1) => Direction.North,
        (1, 0) => Direction.East,
        (0, 1) => Direction.South,
        (-1, 0) => Direction.West,
        _ => throw new ArgumentException($"({dx}, {dy}) is not an orthogonal delta."),
    };

    /// <summary>
    /// Row-major scan for the first walkable cell with a Wall 4-neighbor;
    /// returns the cell plus the direction toward that wall.
    /// </summary>
    private static (int x, int y, Direction dir)? FindWalkableCellWithWallNeighbor(Grid grid)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (!grid.IsWalkable(x, y))
                {
                    continue;
                }
                foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                {
                    if (grid.Get(nx, ny) == TileCode.Wall)
                    {
                        return (x, y, DirectionFromDelta(nx - x, ny - y));
                    }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Row-major scan for the first LockedDoor with a walkable 4-neighbor;
    /// returns the approach cell, the door cell, and the direction from the
    /// approach toward the door.
    /// </summary>
    private static (int fromX, int fromY, int toX, int toY, Direction dir)? FindLockedDoorApproach(Grid grid)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) != TileCode.LockedDoor)
                {
                    continue;
                }
                foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                {
                    if (grid.IsWalkable(nx, ny))
                    {
                        return (nx, ny, x, y, DirectionFromDelta(x - nx, y - ny));
                    }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Row-major scan for the first walkable cell on the floor border
    /// (x == 0 || y == 0 || x == Width-1 || y == Height-1); returns the cell
    /// plus the direction leading OUT of the grid from it.
    /// </summary>
    private static (int x, int y, Direction dir)? FindBorderWalkableCell(Grid grid)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                bool border = x == 0 || y == 0 || x == grid.Width - 1 || y == grid.Height - 1;
                if (!border || !grid.IsWalkable(x, y))
                {
                    continue;
                }
                Direction dir = x == 0 ? Direction.West
                    : y == 0 ? Direction.North
                    : x == grid.Width - 1 ? Direction.East
                    : Direction.South;
                return (x, y, dir);
            }
        }
        return null;
    }

    /// <summary>
    /// The Direction underlying values are the D2 convention (0=N, 1=E,
    /// 2=S, 3=W), and Opposite/Delta agree with it (N↔S, E↔W; N = y-1,
    /// E = x+1, S = y+1, W = x-1).
    /// </summary>
    private static void HelpersMatchTheD2Convention()
    {
        Checks.Equal(0, (int)Direction.North, "Direction.North is 0 (D2 convention)");
        Checks.Equal(1, (int)Direction.East, "Direction.East is 1 (D2 convention)");
        Checks.Equal(2, (int)Direction.South, "Direction.South is 2 (D2 convention)");
        Checks.Equal(3, (int)Direction.West, "Direction.West is 3 (D2 convention)");

        Checks.Equal(Direction.South, DungeonRunner.Opposite(Direction.North), "Opposite(North) is South");
        Checks.Equal(Direction.North, DungeonRunner.Opposite(Direction.South), "Opposite(South) is North");
        Checks.Equal(Direction.West, DungeonRunner.Opposite(Direction.East), "Opposite(East) is West");
        Checks.Equal(Direction.East, DungeonRunner.Opposite(Direction.West), "Opposite(West) is East");

        Checks.Equal((0, -1), DungeonRunner.Delta(Direction.North), "Delta(North) is (0, -1) — y-1");
        Checks.Equal((1, 0), DungeonRunner.Delta(Direction.East), "Delta(East) is (1, 0) — x+1");
        Checks.Equal((0, 1), DungeonRunner.Delta(Direction.South), "Delta(South) is (0, 1) — y+1");
        Checks.Equal((-1, 0), DungeonRunner.Delta(Direction.West), "Delta(West) is (-1, 0) — x-1");
    }

    /// <summary>
    /// The constructor's guards: a null dungeon or a null state throws
    /// ArgumentNullException.
    /// </summary>
    private static void ConstructorRejectsNullArguments()
    {
        DungeonFile dungeon = GenerateDungeon();
        DungeonState state = DungeonState.Spawn(dungeon);

        bool dungeonThrew = false;
        try { _ = new DungeonRunner(null!, state); }
        catch (ArgumentNullException) { dungeonThrew = true; }
        Checks.True(dungeonThrew, "constructor with a null dungeon throws ArgumentNullException");

        bool stateThrew = false;
        try { _ = new DungeonRunner(dungeon, null!); }
        catch (ArgumentNullException) { stateThrew = true; }
        Checks.True(stateThrew, "constructor with a null state throws ArgumentNullException");
    }

    /// <summary>
    /// Walking into a Wall cell returns BlockedWall with the state
    /// UNCHANGED (position / facing / steps / visited — field-wise against
    /// the pre-move state).
    /// </summary>
    private static void WallBlockLeavesStateUnchanged()
    {
        DungeonFile dungeon = GenerateDungeon();
        Grid grid = ParseFloor0(dungeon);

        (int x, int y, Direction dir)? spot = FindWalkableCellWithWallNeighbor(grid);
        Checks.True(spot is not null, "floor 0 holds a walkable cell adjacent to a wall");
        if (spot is null)
        {
            return;
        }
        (int sx, int sy, Direction wallDir) = spot.Value;

        // Place the runner on the spot (Spawn + X/Y override) and move into
        // the wall neighbor.
        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with { X = sx, Y = sy });
        Checks.Equal(sx, runner.Position.X, "wall-block setup: X is the scan spot");
        Checks.Equal(sy, runner.Position.Y, "wall-block setup: Y is the scan spot");

        DungeonState before = runner.State;
        StepResult result = runner.Move(wallDir);

        Checks.Equal(StepResult.BlockedWall, result, "moving into a wall returns BlockedWall");
        Checks.Equal(before.X, runner.State.X, "wall block: X unchanged");
        Checks.Equal(before.Y, runner.State.Y, "wall block: Y unchanged");
        Checks.Equal(before.Facing, runner.State.Facing, "wall block: Facing unchanged");
        Checks.Equal(before.StepsTaken, runner.State.StepsTaken, "wall block: StepsTaken unchanged");
        Checks.Equal(string.Join(",", before.Visited), string.Join(",", runner.State.Visited),
            "wall block: Visited unchanged");
    }

    /// <summary>
    /// Walking from the spawn into an open (walkable, non-locked-door) cell
    /// returns Moved: X/Y advance, StepsTaken is 1, the spawn cell AND the
    /// new cell are visited, and Facing is the direction moved.
    /// </summary>
    private static void OpenCellMoveAdvancesStateAndFacing()
    {
        DungeonFile dungeon = GenerateDungeon();
        Grid grid = ParseFloor0(dungeon);
        DungeonState spawn = DungeonState.Spawn(dungeon);
        var runner = new DungeonRunner(dungeon, spawn);

        // From the spawn, find an open 4-neighbor — walkable and not a
        // LockedDoor (the generated floor is connected from 'E', so at least
        // one exists; a locked-door neighbor would block instead of move).
        (int nx, int ny, Direction dir)? neighbor = null;
        foreach ((int cx, int cy) in grid.Neighbors4(spawn.X, spawn.Y))
        {
            if (grid.IsWalkable(cx, cy) && grid.Get(cx, cy) != TileCode.LockedDoor)
            {
                neighbor = (cx, cy, DirectionFromDelta(cx - spawn.X, cy - spawn.Y));
                break;
            }
        }
        Checks.True(neighbor is not null, "floor 0 spawn has a walkable, non-locked-door 4-neighbor");
        if (neighbor is null)
        {
            return;
        }
        (int tx, int ty, Direction dir) = neighbor.Value;

        string spawnKey = DungeonCells.CellKey(0, spawn.X, spawn.Y);
        string targetKey = DungeonCells.CellKey(0, tx, ty);

        StepResult result = runner.Move(dir);

        Checks.Equal(StepResult.Moved, result, "moving into an open cell returns Moved");
        Checks.Equal(tx, runner.State.X, "open-cell move: X advanced to the target");
        Checks.Equal(ty, runner.State.Y, "open-cell move: Y advanced to the target");
        Checks.Equal(1, runner.State.StepsTaken, "open-cell move: StepsTaken is 1");
        Checks.Equal(dir, runner.Facing, "open-cell move: Facing is the direction moved");
        Checks.True(runner.State.Visited.Contains(spawnKey), "open-cell move: the spawn cell stays visited");
        Checks.True(runner.State.Visited.Contains(targetKey), "open-cell move: the target cell is marked visited");
        Checks.Equal(2, runner.State.Visited.Count, "open-cell move: Visited holds spawn + target");
    }

    /// <summary>
    /// A LockedDoor blocks (BlockedLockedDoor, state unchanged) until its
    /// cell key is added to UnlockedDoors — then the same move succeeds.
    /// </summary>
    private static void LockedDoorBlocksUntilItsKeyIsUnlocked()
    {
        DungeonFile dungeon = GenerateDungeon();
        Grid grid = ParseFloor0(dungeon);

        (int fromX, int fromY, int toX, int toY, Direction dir)? approach = FindLockedDoorApproach(grid);
        Checks.True(approach is not null, "floor 0 holds a locked door with a walkable 4-neighbor");
        if (approach is null)
        {
            return;
        }
        (int fx, int fy, int dx, int dy, Direction doorDir) = approach.Value;
        string doorKey = DungeonCells.CellKey(0, dx, dy);

        // Runner on the approach cell: the locked door blocks (no state change).
        DungeonState baseState = DungeonState.Spawn(dungeon) with { X = fx, Y = fy };
        var lockedRunner = new DungeonRunner(dungeon, baseState);
        Checks.Equal(fx, lockedRunner.Position.X, "locked-door setup: X is the approach cell");
        Checks.Equal(fy, lockedRunner.Position.Y, "locked-door setup: Y is the approach cell");

        DungeonState before = lockedRunner.State;
        StepResult blocked = lockedRunner.Move(doorDir);
        Checks.Equal(StepResult.BlockedLockedDoor, blocked,
            "a locked door whose key is not in UnlockedDoors returns BlockedLockedDoor");
        Checks.Equal(before.X, lockedRunner.State.X, "locked-door block: X unchanged");
        Checks.Equal(before.Y, lockedRunner.State.Y, "locked-door block: Y unchanged");
        Checks.Equal(before.Facing, lockedRunner.State.Facing, "locked-door block: Facing unchanged");
        Checks.Equal(before.StepsTaken, lockedRunner.State.StepsTaken, "locked-door block: StepsTaken unchanged");
        Checks.Equal(string.Join(",", before.Visited), string.Join(",", lockedRunner.State.Visited),
            "locked-door block: Visited unchanged");

        // Second runner with the door's key in UnlockedDoors: the same move succeeds.
        var unlockedRunner = new DungeonRunner(dungeon, baseState with { UnlockedDoors = [doorKey] });
        StepResult moved = unlockedRunner.Move(doorDir);
        Checks.Equal(StepResult.Moved, moved, "a locked door whose key is in UnlockedDoors moves");
        Checks.Equal(dx, unlockedRunner.State.X, "unlocked-door move: X is the door cell");
        Checks.Equal(dy, unlockedRunner.State.Y, "unlocked-door move: Y is the door cell");
        Checks.Equal(1, unlockedRunner.State.StepsTaken, "unlocked-door move: StepsTaken is 1");
        Checks.Equal(doorDir, unlockedRunner.Facing, "unlocked-door move: Facing is the direction moved");
        Checks.True(unlockedRunner.State.Visited.Contains(doorKey),
            "unlocked-door move: the door cell is marked visited");
    }

    /// <summary>
    /// Moving outward from a walkable border cell is out of bounds →
    /// BlockedWall with no state change.
    /// </summary>
    private static void OutOfBoundsMoveIsBlockedAsWall()
    {
        DungeonFile dungeon = GenerateDungeon();
        Grid grid = ParseFloor0(dungeon);

        (int x, int y, Direction dir)? border = FindBorderWalkableCell(grid);
        Checks.True(border is not null, "floor 0 has a walkable cell on the border");
        if (border is null)
        {
            return;
        }
        (int bx, int by, Direction outDir) = border.Value;

        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with { X = bx, Y = by });
        DungeonState before = runner.State;
        StepResult result = runner.Move(outDir);

        Checks.Equal(StepResult.BlockedWall, result, "an out-of-bounds move returns BlockedWall");
        Checks.Equal(before.X, runner.State.X, "out-of-bounds block: X unchanged");
        Checks.Equal(before.Y, runner.State.Y, "out-of-bounds block: Y unchanged");
        Checks.Equal(before.Facing, runner.State.Facing, "out-of-bounds block: Facing unchanged");
        Checks.Equal(before.StepsTaken, runner.State.StepsTaken, "out-of-bounds block: StepsTaken unchanged");
        Checks.Equal(string.Join(",", before.Visited), string.Join(",", runner.State.Visited),
            "out-of-bounds block: Visited unchanged");
    }

    /// <summary>
    /// Facing tracks the last successful move: walking all four directions
    /// from the spawn, every blocked move leaves Facing (and the rest of the
    /// state) untouched, and every successful move sets Facing to the
    /// direction moved.
    /// </summary>
    private static void FacingTracksLastSuccessfulMove()
    {
        DungeonFile dungeon = GenerateDungeon();
        Grid grid = ParseFloor0(dungeon);
        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));

        // Walk all four directions from the spawn, recomputing the expected
        // outcome from the CURRENT position each iteration (a successful
        // move shifts the position, so the next direction is evaluated
        // from there).
        int successes = 0;
        int blocks = 0;
        foreach (Direction dir in Enum.GetValues<Direction>())
        {
            (int dx, int dy) = DungeonRunner.Delta(dir);
            int tx = runner.Position.X + dx;
            int ty = runner.Position.Y + dy;

            Direction facingBefore = runner.Facing;
            (int xBefore, int yBefore) = runner.Position;
            int stepsBefore = runner.State.StepsTaken;

            StepResult expected;
            if (!grid.InBounds(tx, ty))
            {
                expected = StepResult.BlockedWall;
            }
            else
            {
                TileCode tile = grid.Get(tx, ty);
                string key = DungeonCells.CellKey(0, tx, ty);
                expected = tile switch
                {
                    TileCode.Wall => StepResult.BlockedWall,
                    TileCode.LockedDoor when !runner.State.UnlockedDoors.Contains(key) => StepResult.BlockedLockedDoor,
                    _ => StepResult.Moved,
                };
            }

            StepResult actual = runner.Move(dir);
            Checks.Equal(expected, actual,
                $"facing walk: {dir} from ({xBefore},{yBefore}) toward ({tx},{ty}) matches the tile outcome");

            if (expected == StepResult.Moved)
            {
                successes++;
                Checks.Equal(dir, runner.Facing, $"facing walk: successful {dir} sets Facing to {dir}");
                Checks.Equal(tx, runner.State.X, $"facing walk: successful {dir} advances X to {tx}");
                Checks.Equal(ty, runner.State.Y, $"facing walk: successful {dir} advances Y to {ty}");
                Checks.Equal(stepsBefore + 1, runner.State.StepsTaken,
                    $"facing walk: successful {dir} increments StepsTaken");
            }
            else
            {
                blocks++;
                Checks.Equal(facingBefore, runner.Facing, $"facing walk: blocked {dir} leaves Facing unchanged");
                Checks.Equal(xBefore, runner.State.X, $"facing walk: blocked {dir} leaves X unchanged");
                Checks.Equal(yBefore, runner.State.Y, $"facing walk: blocked {dir} leaves Y unchanged");
                Checks.Equal(stepsBefore, runner.State.StepsTaken,
                    $"facing walk: blocked {dir} leaves StepsTaken unchanged");
            }
        }

        Checks.True(successes > 0,
            "facing walk: at least one move succeeded (the generated floor is connected from 'E')");
        Checks.True(blocks > 0, "facing walk: at least one move was blocked");
    }

    /// <summary>
    /// Determinism (spec Appendix A.1 rule 6 / D2): two runners from the
    /// SAME start state applying the SAME fixed move sequence produce an
    /// identical final state — same result sequence, same JSON, and the
    /// scalar/list spot-checks agree.
    /// </summary>
    private static void DeterminismSameStartSameMoves()
    {
        DungeonFile dungeon = GenerateDungeon();
        DungeonState spawn = DungeonState.Spawn(dungeon);

        Direction[] moves =
        [
            Direction.South, Direction.South, Direction.East, Direction.North,
            Direction.West, Direction.South, Direction.East, Direction.West,
        ];

        var runnerA = new DungeonRunner(dungeon, spawn);
        var runnerB = new DungeonRunner(dungeon, spawn);

        var resultsA = new List<StepResult>();
        var resultsB = new List<StepResult>();
        foreach (Direction dir in moves)
        {
            resultsA.Add(runnerA.Move(dir));
            resultsB.Add(runnerB.Move(dir));
        }

        Checks.True(resultsA.SequenceEqual(resultsB),
            "determinism: the two runners produced the same result sequence");
        Checks.True(DungeonStateIo.ToJson(runnerA.State) == DungeonStateIo.ToJson(runnerB.State),
            "determinism: identical final state JSON from the same start + same moves");
        Checks.Equal(runnerA.State.X, runnerB.State.X, "determinism: final X matches");
        Checks.Equal(runnerA.State.Y, runnerB.State.Y, "determinism: final Y matches");
        Checks.Equal(runnerA.State.Facing, runnerB.State.Facing, "determinism: final Facing matches");
        Checks.Equal(runnerA.State.StepsTaken, runnerB.State.StepsTaken, "determinism: final StepsTaken matches");
        Checks.Equal(string.Join(",", runnerA.State.Visited), string.Join(",", runnerB.State.Visited),
            "determinism: final Visited matches");

        int movedCount = resultsA.Count(r => r == StepResult.Moved);
        Checks.Equal(movedCount, runnerA.State.StepsTaken,
            "determinism: StepsTaken equals the number of successful moves");
    }

    // ---- T1.4: tile-event scenarios (chest / door / drain contract) ----

    /// <summary>
    /// The synthetic quest for the T1.4 event scenarios (the §11.3 worked
    /// example, condensed): ONE chest FlagDecl + ONE door FlagDecl.
    /// </summary>
    private static Quest EventQuest() => new(
        Id: "q_rubies",
        Title: "The Amber Rubies",
        Description: "Recover the rubies hidden at the crypt's dead end.",
        Kind: "story",
        Giver: "npc_ruler",
        Dungeon: "dg_runner_test",
        Flags:
        [
            new FlagDecl(ChestFlagName, FlagPurpose.Chest, "the dead-end chest"),
            new FlagDecl(DoorFlagName, FlagPurpose.Door, "the crypt door key"),
        ],
        Reward: new QuestReward(50, []),
        BossId: null,
        Status: "active",
        Visible: true,
        Floors: 2);

    /// <summary>
    /// The T1.4 event scenarios' dungeon: the shared seed 5157 generation,
    /// bound with <see cref="EventQuest"/> (QuestBinder is pure — the bound
    /// file keeps the generator's unbound chest/door cells alongside the
    /// bound ones).
    /// </summary>
    private static DungeonFile GenerateBoundDungeon() =>
        QuestBinder.BindQuest(GenerateDungeon(), EventQuest(), new SeededRng(BindSeed));

    /// <summary>
    /// A runner whose party stands at (x, y) on <paramref name="floor"/> —
    /// the Spawn state with the floor index and position overridden (the
    /// scenarios place the party next to their target cell).
    /// </summary>
    private static DungeonRunner RunnerAt(DungeonFile dungeon, int floor, int x, int y) =>
        new(dungeon, DungeonState.Spawn(dungeon) with { FloorIndex = floor, X = x, Y = y });

    /// <summary>
    /// The first walkable, non-locked-door 4-neighbor of (tx, ty) — the
    /// scenario's approach cell; returns the cell plus the direction from it
    /// toward (tx, ty). The non-locked-door guard keeps the step-off moves
    /// of the re-cross / re-step scenarios from blocking on another door.
    /// </summary>
    private static (int fromX, int fromY, Direction dir)? FindSafeApproach(Grid grid, int tx, int ty)
    {
        foreach ((int nx, int ny) in grid.Neighbors4(tx, ty))
        {
            if (grid.IsWalkable(nx, ny) && grid.Get(nx, ny) != TileCode.LockedDoor)
            {
                return (nx, ny, DirectionFromDelta(tx - nx, ty - ny));
            }
        }
        return null;
    }

    /// <summary>
    /// True when any <see cref="FlagPlacement"/> of <paramref name="dungeon"/>
    /// sits at (x, y) on <paramref name="floor"/> (any purpose) — the
    /// unbound-cell scan excludes every cell the quest bound this way.
    /// </summary>
    private static bool HasAnyPlacementAt(DungeonFile dungeon, int floor, int x, int y)
    {
        foreach (FlagPlacement placement in dungeon.Flags)
        {
            if (placement.Floor == floor && placement.X == x && placement.Y == y)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Scans the bound dungeon's floors row-major for the first cell whose
    /// tile is <paramref name="tile"/>, that carries NO FlagPlacement of any
    /// purpose, and that has a walkable, non-locked-door 4-neighbor; returns
    /// the cell plus its approach cell and the direction from the approach
    /// toward the cell (null when no such cell exists).
    /// </summary>
    private static (int floor, int x, int y, int fromX, int fromY, Direction dir)? FindUnboundCellWithApproach(
        DungeonFile dungeon, TileCode tile)
    {
        for (int floor = 0; floor < dungeon.Floors.Count; floor++)
        {
            Grid grid = Grid.FromRowStrings(dungeon.Floors[floor].Tiles.Split('\n'));
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    if (grid.Get(x, y) != tile || HasAnyPlacementAt(dungeon, floor, x, y))
                    {
                        continue;
                    }
                    (int ax, int ay, Direction dir)? approach = FindSafeApproach(grid, x, y);
                    if (approach is not null)
                    {
                        (int fx, int fy, Direction d) = approach.Value;
                        return (floor, x, y, fx, fy, d);
                    }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// T1.4 chest scenario (D6): stepping onto the bound chest cell opens it
    /// once — ChestOpened carries the feature entry's item display name, the
    /// chest flag fires (FlagSet), OpenedChests + Flags update — and stepping
    /// off and back on is silent (no ChestOpened, no FlagSet re-fire).
    /// </summary>
    private static void ChestEventFiresOnceThenGoesSilent()
    {
        DungeonFile bound = GenerateBoundDungeon();
        FlagPlacement? chest = bound.Flags.FirstOrDefault(f => f.Name == ChestFlagName);
        Checks.True(chest is not null, "bound dungeon holds the chest flag placement");
        if (chest is null)
        {
            return;
        }
        Checks.True(chest.Purpose == "chest", "the chest placement's purpose is \"chest\"");

        (int cx, int cy) = (chest.X, chest.Y);
        Grid grid = Grid.FromRowStrings(bound.Floors[chest.Floor].Tiles.Split('\n'));
        Checks.Equal(TileCode.Chest, grid.Get(cx, cy), "the bound chest cell is a Chest tile");

        (int ax, int ay, Direction toChest)? approach = FindSafeApproach(grid, cx, cy);
        Checks.True(approach is not null,
            "the bound chest cell has a walkable, non-locked-door 4-neighbor");
        if (approach is null)
        {
            return;
        }
        (int appX, int appY, Direction chestDir) = approach.Value;
        string chestKey = DungeonCells.CellKey(chest.Floor, cx, cy);

        // The expected item display name: the chest feature entry's ItemId
        // resolved through the catalog (D6 — the binder always paints a
        // theme-pool item, so the id must resolve).
        FeatureEntry? chestFeature = bound.Floors[chest.Floor].Features
            .FirstOrDefault(f => f.Kind == "chest" && f.X == cx && f.Y == cy);
        Checks.True(chestFeature?.ItemId is not null,
            "the bound chest cell carries a chest feature entry with an item id");
        if (chestFeature?.ItemId is not string itemId)
        {
            return;
        }
        ItemDef? item = ItemCatalog.All.FirstOrDefault(i => i.Id == itemId);
        Checks.True(item is not null, $"the chest feature's item id '{itemId}' resolves in ItemCatalog");
        if (item is null)
        {
            return;
        }

        var runner = RunnerAt(bound, chest.Floor, appX, appY);
        runner.DrainEvents(); // start from an empty batch

        StepResult result = runner.Move(chestDir);
        Checks.Equal(StepResult.Moved, result, "chest open: stepping onto the bound chest moves");

        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.True(events.Any(e => e.Kind == TileEventKind.ChestOpened && e.Detail == item.Name),
            $"chest open: ChestOpened carries the item display name \"{item.Name}\"");
        Checks.True(events.Any(e => e.Kind == TileEventKind.FlagSet && e.Detail == ChestFlagName),
            "chest open: FlagSet carries the bound chest flag name");
        Checks.True(runner.State.OpenedChests.Contains(chestKey),
            "chest open: the cell key joins OpenedChests");
        Checks.True(runner.State.Flags.Contains(ChestFlagName),
            "chest open: the chest flag name joins Flags");

        // Step off and back on — the re-step is silent (D6).
        StepResult off = runner.Move(DungeonRunner.Opposite(chestDir));
        Checks.Equal(StepResult.Moved, off, "chest re-step: stepping off the chest moves");
        Checks.True(!runner.DrainEvents().Any(e => e.Kind == TileEventKind.ChestOpened),
            "chest re-step: stepping off fires no ChestOpened");

        StepResult back = runner.Move(chestDir);
        Checks.Equal(StepResult.Moved, back, "chest re-step: stepping back onto the chest moves");
        IReadOnlyList<TileEvent> backEvents = runner.DrainEvents();
        Checks.True(!backEvents.Any(e => e.Kind == TileEventKind.ChestOpened),
            "chest re-step: re-stepping the opened chest fires no ChestOpened");
        Checks.True(!backEvents.Any(e => e.Kind == TileEventKind.FlagSet),
            "chest re-step: re-stepping the opened chest fires no FlagSet");
    }

    /// <summary>
    /// T1.4 door scenario (D5): moving into the bound locked door is blocked
    /// with a DoorLocked event (the simulated key hand-off note) and NO state
    /// change; TryUnlockDoor toward it succeeds (DoorUnlocked, the key joins
    /// UnlockedDoors) and fires NO flag yet; moving onto it fires the door
    /// flag once (FlagSet), and re-crossing does not re-fire. TryUnlockDoor
    /// toward a non-door cell returns false with no event.
    /// </summary>
    private static void DoorUnlockAndCrossFireFlagOnce()
    {
        DungeonFile bound = GenerateBoundDungeon();
        FlagPlacement? door = bound.Flags.FirstOrDefault(f => f.Name == DoorFlagName);
        Checks.True(door is not null, "bound dungeon holds the door flag placement");
        if (door is null)
        {
            return;
        }
        Checks.True(door.Purpose == "door", "the door placement's purpose is \"door\"");

        int doorX = door.X;
        int doorY = door.Y;
        Grid grid = Grid.FromRowStrings(bound.Floors[door.Floor].Tiles.Split('\n'));
        Checks.Equal(TileCode.LockedDoor, grid.Get(doorX, doorY),
            "the bound door cell is a LockedDoor tile");

        (int fx, int fy, Direction toDoor)? approach = FindSafeApproach(grid, doorX, doorY);
        Checks.True(approach is not null,
            "the bound door cell has a walkable, non-locked-door 4-neighbor");
        if (approach is null)
        {
            return;
        }
        (int appX, int appY, Direction doorDir) = approach.Value;
        string doorKey = DungeonCells.CellKey(door.Floor, doorX, doorY);

        var runner = RunnerAt(bound, door.Floor, appX, appY);
        runner.DrainEvents();
        DungeonState start = runner.State;

        // Negative: TryUnlockDoor toward a non-door cell → false, no event.
        Direction? nonDoorDir = null;
        foreach (Direction dir in Enum.GetValues<Direction>())
        {
            (int dx, int dy) = DungeonRunner.Delta(dir);
            int tx = appX + dx;
            int ty = appY + dy;
            if (grid.InBounds(tx, ty) && grid.Get(tx, ty) != TileCode.LockedDoor)
            {
                nonDoorDir = dir;
                break;
            }
        }
        Checks.True(nonDoorDir is not null,
            "the door approach cell has an in-bounds non-door neighbor for the negative TryUnlockDoor check");
        if (nonDoorDir is null)
        {
            return;
        }

        bool negUnlock = runner.TryUnlockDoor(nonDoorDir.Value);
        Checks.True(!negUnlock, "TryUnlockDoor toward a non-door cell returns false");
        Checks.Equal(0, runner.DrainEvents().Count,
            "TryUnlockDoor toward a non-door cell fires no event");
        Checks.Equal(string.Join(",", start.Flags), string.Join(",", runner.State.Flags),
            "TryUnlockDoor toward a non-door cell: Flags unchanged");
        Checks.Equal(string.Join(",", start.UnlockedDoors), string.Join(",", runner.State.UnlockedDoors),
            "TryUnlockDoor toward a non-door cell: UnlockedDoors unchanged");

        // Blocked move: DoorLocked event + no state change.
        DungeonState before = runner.State;
        StepResult blocked = runner.Move(doorDir);
        Checks.Equal(StepResult.BlockedLockedDoor, blocked,
            "door scenario: moving into the locked door is BlockedLockedDoor");

        IReadOnlyList<TileEvent> lockedEvents = runner.DrainEvents();
        Checks.Equal(1, lockedEvents.Count, "door scenario: the blocked move emits exactly one event");
        Checks.True(lockedEvents.Any(e => e.Kind == TileEventKind.DoorLocked
                && e.Detail == $"locked door {doorKey} — simulated key hand-off (TryUnlockDoor)"),
            "door scenario: DoorLocked carries the pinned simulated key hand-off detail");
        Checks.Equal(before.X, runner.State.X, "door scenario: the blocked move leaves X unchanged");
        Checks.Equal(before.Y, runner.State.Y, "door scenario: the blocked move leaves Y unchanged");
        Checks.Equal(before.Facing, runner.State.Facing, "door scenario: the blocked move leaves Facing unchanged");
        Checks.Equal(before.StepsTaken, runner.State.StepsTaken,
            "door scenario: the blocked move leaves StepsTaken unchanged");
        Checks.Equal(string.Join(",", before.Visited), string.Join(",", runner.State.Visited),
            "door scenario: the blocked move leaves Visited unchanged");

        // TryUnlockDoor toward the door: DoorUnlocked + the key joins
        // UnlockedDoors — and NO flag fires yet (D5).
        bool unlocked = runner.TryUnlockDoor(doorDir);
        Checks.True(unlocked, "TryUnlockDoor toward the locked door returns true");

        IReadOnlyList<TileEvent> unlockEvents = runner.DrainEvents();
        Checks.Equal(1, unlockEvents.Count, "TryUnlockDoor: the unlock emits exactly one event");
        Checks.True(unlockEvents.Any(e => e.Kind == TileEventKind.DoorUnlocked
                && e.Detail == $"unlocked door {doorKey}"),
            "TryUnlockDoor: DoorUnlocked carries the pinned cell-key detail");
        Checks.True(runner.State.UnlockedDoors.Contains(doorKey),
            "TryUnlockDoor: the door cell key joins UnlockedDoors");
        Checks.Equal(string.Join(",", before.Flags), string.Join(",", runner.State.Flags),
            "TryUnlockDoor: unlocking fires NO flag yet");

        // Crossing the unlocked door fires the door flag once.
        StepResult crossed = runner.Move(doorDir);
        Checks.Equal(StepResult.Moved, crossed,
            "door scenario: moving onto the unlocked door moves");
        Checks.True(runner.DrainEvents().Any(e => e.Kind == TileEventKind.FlagSet && e.Detail == DoorFlagName),
            "door cross: FlagSet carries the bound door flag name");
        Checks.True(runner.State.Flags.Contains(DoorFlagName),
            "door cross: the door flag name joins Flags");

        // Re-cross: step off and back on — no re-fire (D5, once-only).
        StepResult off = runner.Move(DungeonRunner.Opposite(doorDir));
        Checks.Equal(StepResult.Moved, off, "door re-cross: stepping off the door moves");
        runner.DrainEvents();
        StepResult recross = runner.Move(doorDir);
        Checks.Equal(StepResult.Moved, recross,
            "door re-cross: stepping back onto the door moves");
        Checks.True(!runner.DrainEvents().Any(e => e.Kind == TileEventKind.FlagSet),
            "door re-cross: re-crossing the door fires no FlagSet");
    }

    /// <summary>
    /// T1.4 unbound-cell scenario (D5/D6): the generator's own dead-end cells
    /// carry NO flag placement — a generator chest still opens (ChestOpened,
    /// no FlagSet) and a generator locked door still unlocks (DoorUnlocked,
    /// no FlagSet); the runner's Flags stay empty throughout.
    /// </summary>
    private static void UnboundGeneratorCellsFireNoFlag()
    {
        DungeonFile bound = GenerateBoundDungeon();

        // (a) An unbound generator chest cell (a dead-end pocket stub — the
        // quest's chest override could have claimed a generator chest cell,
        // but HasAnyPlacementAt excludes every bound cell).
        (int cf, int ccx, int ccy, int cax, int cay, Direction cToChest)? chestSpot =
            FindUnboundCellWithApproach(bound, TileCode.Chest);
        Checks.True(chestSpot is not null,
            "the bound dungeon keeps an unbound generator chest cell with a walkable approach");
        if (chestSpot is not null)
        {
            (int floor, int cx, int cy, int ax, int ay, Direction toChest) = chestSpot.Value;
            var runner = RunnerAt(bound, floor, ax, ay);
            runner.DrainEvents();

            StepResult result = runner.Move(toChest);
            Checks.Equal(StepResult.Moved, result, "unbound chest: stepping onto it moves");
            IReadOnlyList<TileEvent> events = runner.DrainEvents();
            Checks.True(events.Any(e => e.Kind == TileEventKind.ChestOpened),
                "unbound chest: ChestOpened fires");
            Checks.True(!events.Any(e => e.Kind == TileEventKind.FlagSet),
                "unbound chest: no flag placement → no FlagSet");
            Checks.True(runner.State.OpenedChests.Contains(DungeonCells.CellKey(floor, cx, cy)),
                "unbound chest: the cell key joins OpenedChests");
        }

        // (b) An unbound generator locked-door cell — TryUnlockDoor succeeds
        // (DoorUnlocked) but fires no flag.
        (int df, int ddx, int ddy, int dax, int day, Direction dToDoor)? doorSpot =
            FindUnboundCellWithApproach(bound, TileCode.LockedDoor);
        Checks.True(doorSpot is not null,
            "the bound dungeon keeps an unbound generator locked-door cell with a walkable approach");
        if (doorSpot is not null)
        {
            (int floor, int dx, int dy, int ax, int ay, Direction toDoor) = doorSpot.Value;
            var runner = RunnerAt(bound, floor, ax, ay);
            runner.DrainEvents();

            bool unlocked = runner.TryUnlockDoor(toDoor);
            Checks.True(unlocked, "unbound door: TryUnlockDoor succeeds");
            IReadOnlyList<TileEvent> events = runner.DrainEvents();
            Checks.True(events.Any(e => e.Kind == TileEventKind.DoorUnlocked
                    && e.Detail == $"unlocked door {DungeonCells.CellKey(floor, dx, dy)}"),
                "unbound door: DoorUnlocked fires with the pinned detail");
            Checks.True(!events.Any(e => e.Kind == TileEventKind.FlagSet),
                "unbound door: no flag placement → no FlagSet");
            Checks.Equal(0, runner.State.Flags.Count,
                "unbound door: the runner's Flags stay empty");
        }
    }

    /// <summary>
    /// T1.4 DrainEvents contract: the first drain of a non-empty batch
    /// returns the events (ChestOpened + FlagSet from the bound chest open),
    /// and the second drain of the same runner returns empty — the internal
    /// list is cleared on drain and the runner never auto-clears.
    /// </summary>
    private static void DrainEventsReturnsSnapshotAndClears()
    {
        DungeonFile bound = GenerateBoundDungeon();
        FlagPlacement? chest = bound.Flags.FirstOrDefault(f => f.Name == ChestFlagName);
        Checks.True(chest is not null, "bound dungeon holds the chest flag placement");
        if (chest is null)
        {
            return;
        }

        (int cx, int cy) = (chest.X, chest.Y);
        Grid grid = Grid.FromRowStrings(bound.Floors[chest.Floor].Tiles.Split('\n'));
        (int ax, int ay, Direction toChest)? approach = FindSafeApproach(grid, cx, cy);
        Checks.True(approach is not null,
            "the bound chest cell has a walkable, non-locked-door 4-neighbor");
        if (approach is null)
        {
            return;
        }
        (int appX, int appY, Direction chestDir) = approach.Value;

        var runner = RunnerAt(bound, chest.Floor, appX, appY);
        Checks.Equal(0, runner.DrainEvents().Count, "a fresh runner holds no events");

        StepResult result = runner.Move(chestDir);
        Checks.Equal(StepResult.Moved, result, "drain setup: stepping onto the chest moves");

        IReadOnlyList<TileEvent> first = runner.DrainEvents();
        Checks.True(first.Count > 0, "drain: the first drain returns the non-empty batch");
        Checks.True(first.Any(e => e.Kind == TileEventKind.ChestOpened)
                && first.Any(e => e.Kind == TileEventKind.FlagSet),
            "drain: the batch holds the ChestOpened + FlagSet events");
        Checks.Equal(0, runner.DrainEvents().Count,
            "drain: the second drain returns empty (the internal list was cleared)");
    }

    // ---- T1.5: stairs floor-transition scenarios (D3) ----

    /// <summary>
    /// Generates the T1.5 scenarios' dungeon: 4 floors, "crypt", the shared
    /// seed 5157 (per-floor seeds derive from the dungeon seed alone, so
    /// floors 0–1 match the T1.3/T1.4 two-floor generation; floors 1–2
    /// carry U+N, floor 3 carries U only) — in-memory and temp-free.
    /// </summary>
    private static DungeonFile GenerateFourFloorDungeon() =>
        DungeonGenerator.Generate(new DungeonRequest("dg_runner_4f", "crypt", 4, 12, Seed));

    /// <summary>
    /// Row-major scan (y outer, x inner — the <see cref="DungeonState.Spawn"/>
    /// convention) for the FIRST cell whose tile is <paramref name="tile"/>;
    /// null when the grid carries none.
    /// </summary>
    private static (int x, int y)? FindFirstTile(Grid grid, TileCode tile)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == tile)
                {
                    return (x, y);
                }
            }
        }
        return null;
    }

    /// <summary>
    /// The first walkable, non-locked-door, NON-stairs 4-neighbor of (tx, ty)
    /// — the extra-move target after an arrival on a stairs tile (stepping
    /// onto stairs again would transition floors again); returns the cell
    /// plus the direction from (tx, ty) toward it.
    /// </summary>
    private static (int fromX, int fromY, Direction dir)? FindPlainNeighbor(Grid grid, int tx, int ty)
    {
        foreach ((int nx, int ny) in grid.Neighbors4(tx, ty))
        {
            TileCode tile = grid.Get(nx, ny);
            if (grid.IsWalkable(nx, ny) && tile != TileCode.LockedDoor
                && tile != TileCode.StairsUp && tile != TileCode.StairsDown)
            {
                return (nx, ny, DirectionFromDelta(nx - tx, ny - ty));
            }
        }
        return null;
    }

    /// <summary>
    /// T1.5 down-stairs scenario (D3), on the generated 4-floor dungeon
    /// (seed 5157): stepping onto floor 0's 'N' cell transitions to floor 1
    /// — FloorIndex 1, position == floor 1's FIRST row-major 'U' cell,
    /// facing preserved across the transition, StepsTaken incremented
    /// exactly once, exactly one FloorChanged ("floor 0 -&gt; floor 1")
    /// event, Visited holds both the source 'N' key and the arrival 'U'
    /// key, and CurrentGrid reflects floor 1 (dimensions + the arrival tile
    /// reading as the partner stairs code).
    /// </summary>
    private static void StairsDownTransitionToNextFloor()
    {
        DungeonFile dungeon = GenerateFourFloorDungeon();
        Grid floor0 = Grid.FromRowStrings(dungeon.Floors[0].Tiles.Split('\n'));
        Grid floor1 = Grid.FromRowStrings(dungeon.Floors[1].Tiles.Split('\n'));

        (int downX, int downY)? down = FindFirstTile(floor0, TileCode.StairsDown);
        Checks.True(down is not null, "floor 0 carries the down-stairs ('N')");
        if (down is null)
        {
            return;
        }
        (int dX, int dY) = down.Value;

        (int appX, int appY, Direction downDir)? approach = FindSafeApproach(floor0, dX, dY);
        Checks.True(approach is not null,
            "floor 0's 'N' cell has a walkable, non-locked-door 4-neighbor");
        if (approach is null)
        {
            return;
        }
        (int aX, int aY, Direction dir) = approach.Value;

        (int arrX, int arrY)? arrival = FindFirstTile(floor1, TileCode.StairsUp);
        Checks.True(arrival is not null, "floor 1 carries the up-stairs ('U')");
        if (arrival is null)
        {
            return;
        }
        (int uX, int uY) = arrival.Value;

        // Known facing before the move (D3 preserves facing across the
        // transition); Spawn defaults to South, so set a distinct value.
        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
        {
            X = aX,
            Y = aY,
            Facing = (int)Direction.West,
        });
        runner.DrainEvents(); // start from an empty batch
        int stepsBefore = runner.State.StepsTaken;

        StepResult result = runner.Move(dir);
        Checks.Equal(StepResult.Moved, result, "stairs down: stepping onto the 'N' cell moves");

        Checks.Equal(1, runner.FloorIndex, "stairs down: FloorIndex is 1");
        Checks.Equal(uX, runner.Position.X, "stairs down: X is floor 1's first 'U' cell");
        Checks.Equal(uY, runner.Position.Y, "stairs down: Y is floor 1's first 'U' cell");
        Checks.Equal(dir, runner.Facing,
            "stairs down: facing preserved across the transition (the move direction)");
        Checks.Equal(stepsBefore + 1, runner.State.StepsTaken,
            "stairs down: StepsTaken incremented exactly once (the move, not the transition)");

        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.Equal(1, events.Count, "stairs down: the transition drains exactly one event");
        Checks.True(events.Any(e => e.Kind == TileEventKind.FloorChanged
                && e.Detail == "floor 0 -> floor 1"),
            "stairs down: the event is FloorChanged \"floor 0 -> floor 1\"");

        Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, dX, dY)),
            "stairs down: the source 'N' key stays visited");
        Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(1, uX, uY)),
            "stairs down: the arrival 'U' key joins Visited");

        Checks.Equal(dungeon.Floors[1].Width, runner.CurrentGrid.Width,
            "stairs down: CurrentGrid width matches floor 1");
        Checks.Equal(dungeon.Floors[1].Height, runner.CurrentGrid.Height,
            "stairs down: CurrentGrid height matches floor 1");
        Checks.Equal(TileCode.StairsUp, runner.CurrentGrid.Get(runner.Position.X, runner.Position.Y),
            "stairs down: the arrival cell reads as the partner stairs tile");
    }

    /// <summary>
    /// T1.5 up-stairs scenario (D3): the runner placed on a walkable,
    /// non-locked-door approach neighbor of floor 2's 'U' steps onto it and
    /// transitions to floor 1 — FloorIndex 1, position == floor 1's FIRST
    /// row-major 'N' cell, FloorChanged "floor 2 -&gt; floor 1", facing
    /// preserved, the arrival 'N' key joins Visited, and NO second
    /// FloorChanged fires: the transition drains exactly one event, and one
    /// more legal move from the arrival cell fires no FloorChanged.
    /// </summary>
    private static void StairsUpTransitionToPreviousFloor()
    {
        DungeonFile dungeon = GenerateFourFloorDungeon();
        Grid floor2 = Grid.FromRowStrings(dungeon.Floors[2].Tiles.Split('\n'));
        Grid floor1 = Grid.FromRowStrings(dungeon.Floors[1].Tiles.Split('\n'));

        (int upX, int upY)? up = FindFirstTile(floor2, TileCode.StairsUp);
        Checks.True(up is not null, "floor 2 carries the up-stairs ('U')");
        if (up is null)
        {
            return;
        }
        (int uX, int uY) = up.Value;

        (int appX, int appY, Direction upDir)? approach = FindSafeApproach(floor2, uX, uY);
        Checks.True(approach is not null,
            "floor 2's 'U' cell has a walkable, non-locked-door 4-neighbor");
        if (approach is null)
        {
            return;
        }
        (int aX, int aY, Direction dir) = approach.Value;

        (int arrX, int arrY)? arrival = FindFirstTile(floor1, TileCode.StairsDown);
        Checks.True(arrival is not null, "floor 1 carries the down-stairs ('N')");
        if (arrival is null)
        {
            return;
        }
        (int nX, int nY) = arrival.Value;

        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
        {
            FloorIndex = 2,
            X = aX,
            Y = aY,
            Facing = (int)Direction.West,
        });
        runner.DrainEvents(); // start from an empty batch

        StepResult result = runner.Move(dir);
        Checks.Equal(StepResult.Moved, result, "stairs up: stepping onto the 'U' cell moves");

        Checks.Equal(1, runner.FloorIndex, "stairs up: FloorIndex is 1");
        Checks.Equal(nX, runner.State.X, "stairs up: X is floor 1's first 'N' cell");
        Checks.Equal(nY, runner.State.Y, "stairs up: Y is floor 1's first 'N' cell");
        Checks.Equal(dir, runner.Facing,
            "stairs up: facing preserved across the transition (the move direction)");
        Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(1, nX, nY)),
            "stairs up: the arrival 'N' key joins Visited");

        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.Equal(1, events.Count, "stairs up: the transition drains exactly one event");
        Checks.True(events.Any(e => e.Kind == TileEventKind.FloorChanged
                && e.Detail == "floor 2 -> floor 1"),
            "stairs up: the event is FloorChanged \"floor 2 -> floor 1\"");

        // Arrival never re-fires: one more legal move from the arrival cell
        // (a walkable, non-locked-door, NON-stairs neighbor — stepping onto
        // stairs again would transition again) fires no FloorChanged.
        (int ex, int ey, Direction extraDir)? extra = FindPlainNeighbor(floor1, nX, nY);
        Checks.True(extra is not null,
            "floor 1's first 'N' cell has a walkable, non-locked-door, non-stairs neighbor");
        if (extra is null)
        {
            return;
        }
        (int pX, int pY, Direction extraMove) = extra.Value;

        StepResult extraResult = runner.Move(extraMove);
        Checks.Equal(StepResult.Moved, extraResult,
            "stairs up: the extra move from the arrival cell moves");
        Checks.Equal(pX, runner.State.X, "stairs up: the extra move advanced X");
        Checks.Equal(pY, runner.State.Y, "stairs up: the extra move advanced Y");
        Checks.Equal(1, runner.FloorIndex, "stairs up: the extra move stays on floor 1");
        Checks.True(!runner.DrainEvents().Any(e => e.Kind == TileEventKind.FloorChanged),
            "stairs up: arriving on the partner 'N' tile emits no further FloorChanged");
    }

    /// <summary>
    /// T1.5 anomaly scenario: a hand-built 2-floor dungeon whose floor 1
    /// carries no 'U' — stepping onto floor 0's 'N' (the down-stairs, whose
    /// arrival partner would be floor 1's 'U') throws InvalidOperationException
    /// (generation anomaly) BEFORE any state change: floor, position, facing,
    /// steps and visited stay exactly as before the move, and no event fires.
    /// </summary>
    private static void MissingStairsPartnerThrowsWithoutStateChange()
    {
        // 2×2 degenerate dungeon: floor 0 rows ["..", ".N"], floor 1 rows
        // ["..", ".."] — no 'U' anywhere. Spawn lands on the first walkable
        // cell (0, 0) (floor 0 carries no 'E').
        DungeonFile dungeon = new(
            Id: "dg_runner_stairs_anomaly",
            Name: "Anomaly Crypt",
            ThemeId: "crypt",
            Level: 12,
            Seed: Seed,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors:
            [
                new FloorFile(0, 2, 2, "..\n.N", []),
                new FloorFile(1, 2, 2, "..\n..", []),
            ],
            Flags: []);

        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));
        Checks.Equal(0, runner.Position.X, "anomaly setup: the spawn X is (0, 0)");
        Checks.Equal(0, runner.Position.Y, "anomaly setup: the spawn Y is (0, 0)");
        runner.DrainEvents();

        // Walk to the cell beside the 'N': the 'N' sits at (1, 1) (rows
        // ["..", ".N"], row-major) — East to (1, 0), then South steps onto
        // it. The anomaly guard must fire on THAT move.
        StepResult approachStep = runner.Move(Direction.East);
        Checks.Equal(StepResult.Moved, approachStep, "anomaly setup: the step to (1, 0) moves");
        runner.DrainEvents();

        DungeonState before = runner.State;
        bool threw = false;
        string message = "";
        try
        {
            runner.Move(Direction.South); // (1, 0) → (1, 1) = the 'N' cell
        }
        catch (InvalidOperationException ex)
        {
            threw = true;
            message = ex.Message;
        }
        Checks.True(threw, "a missing stairs partner throws InvalidOperationException");
        Checks.True(message.Contains("Floor 1") && message.Contains("StairsUp")
                && message.Contains("stairs-down") && message.Contains("floor 0"),
            $"anomaly: the message names the floor/direction (got \"{message}\")");

        Checks.Equal(before.FloorIndex, runner.State.FloorIndex, "anomaly: FloorIndex unchanged");
        Checks.Equal(before.X, runner.State.X, "anomaly: X unchanged");
        Checks.Equal(before.Y, runner.State.Y, "anomaly: Y unchanged");
        Checks.Equal(before.Facing, runner.State.Facing, "anomaly: Facing unchanged");
        Checks.Equal(before.StepsTaken, runner.State.StepsTaken, "anomaly: StepsTaken unchanged");
        Checks.Equal(string.Join(",", before.Visited), string.Join(",", runner.State.Visited),
            "anomaly: Visited unchanged");
        Checks.Equal(0, runner.DrainEvents().Count, "anomaly: the throw emits no event");
    }

    // ---- T1.6: teleport warp + seeded pairing (D4) ----

    /// <summary>
    /// Generates the T1.6 scenarios' dungeon: 4 floors, "crypt", the
    /// teleport seed 5153 (see <see cref="TeleportSeed"/>) — in-memory and
    /// temp-free.
    /// </summary>
    private static DungeonFile GenerateTeleportDungeon() =>
        DungeonGenerator.Generate(new DungeonRequest("dg_runner_teleport", "crypt", 4, 12, TeleportSeed));

    /// <summary>
    /// Collects every 'T' cell across all floors in the D4 deterministic
    /// order (floors 0..N-1, row-major within each floor — y outer, x
    /// inner).
    /// </summary>
    private static List<(int Floor, int X, int Y)> CollectTeleportCells(DungeonFile dungeon)
    {
        var cells = new List<(int Floor, int X, int Y)>();
        for (int floor = 0; floor < dungeon.Floors.Count; floor++)
        {
            Grid grid = Grid.FromRowStrings(dungeon.Floors[floor].Tiles.Split('\n'));
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    if (grid.Get(x, y) == TileCode.Teleport)
                    {
                        cells.Add((floor, x, y));
                    }
                }
            }
        }
        return cells;
    }

    /// <summary>
    /// Mirrors the runner constructor's D4 pairing (spec D4): collects every
    /// 'T' cell in the deterministic order (floors 0..N-1, row-major within
    /// each floor — y outer, x inner), shuffles with <c>SeededRng(Mix(seed,
    /// 31))</c>, pairs consecutive entries ((0,1), (2,3), …) — and an odd
    /// leftover pairs with floor 0's FIRST 'E' cell (row-major scan — the
    /// <see cref="DungeonState.Spawn"/> convention; no 'E' → unpaired).
    /// Direction note: the runner's lookup holds T↔T pairs MUTUAL (both
    /// cells are Teleport tiles); the leftover → 'E' pairing is
    /// DESTINATION-ONLY — the entrance never warps (see
    /// <see cref="EntranceIsNeverAWarpSource"/>).
    /// </summary>
    private static List<((int Floor, int X, int Y) A, (int Floor, int X, int Y) B)> ReproduceD4Pairs(DungeonFile dungeon)
    {
        List<(int Floor, int X, int Y)> cells = CollectTeleportCells(dungeon);
        if (cells.Count == 0)
        {
            return [];
        }

        new SeededRng(SeededRng.Mix(dungeon.Seed, 31)).Shuffle(cells);

        var pairs = new List<((int Floor, int X, int Y) A, (int Floor, int X, int Y) B)>();
        for (int i = 0; i + 1 < cells.Count; i += 2)
        {
            pairs.Add((cells[i], cells[i + 1]));
        }

        if (cells.Count % 2 == 1)
        {
            Grid floor0 = Grid.FromRowStrings(dungeon.Floors[0].Tiles.Split('\n'));
            (int x, int y)? entrance = FindFirstTile(floor0, TileCode.Entrance);
            if (entrance is (int ex, int ey))
            {
                pairs.Add((cells[^1], (0, ex, ey)));
            }
        }

        return pairs;
    }

    /// <summary>
    /// Row-major scan (floor-major, then y outer, x inner — the D4
    /// collection order) for the first 'T' cell with a walkable,
    /// non-locked-door 4-neighbor; returns the cell plus its approach cell
    /// and the direction from the approach toward the cell (null when no
    /// 'T' cell qualifies).
    /// </summary>
    private static (int floor, int x, int y, int fromX, int fromY, Direction dir)? FindTeleportCellWithApproach(DungeonFile dungeon)
    {
        for (int floor = 0; floor < dungeon.Floors.Count; floor++)
        {
            Grid grid = Grid.FromRowStrings(dungeon.Floors[floor].Tiles.Split('\n'));
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    if (grid.Get(x, y) != TileCode.Teleport)
                    {
                        continue;
                    }
                    (int ax, int ay, Direction dir)? approach = FindSafeApproach(grid, x, y);
                    if (approach is not null)
                    {
                        (int fx, int fy, Direction d) = approach.Value;
                        return (floor, x, y, fx, fy, d);
                    }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// The synthetic quest for the T1.6 teleport-flag scenarios: ONE
    /// teleport FlagDecl (the §12.6 / A.6 binder paints the pad tile +
    /// placement — no feature entry).
    /// </summary>
    private static Quest TeleportQuest() => new(
        Id: "q_warp_gate",
        Title: "The Warp Gate",
        Description: "A teleport pad hums at the crypt's edge.",
        Kind: "story",
        Giver: "npc_ruler",
        Dungeon: "dg_runner_test",
        Flags:
        [
            new FlagDecl(TeleportFlagName, FlagPurpose.Teleport, "the teleport pad"),
        ],
        Reward: new QuestReward(50, []),
        BossId: null,
        Status: "active",
        Visible: true,
        Floors: 2);

    /// <summary>
    /// The T1.6 flag scenario's dungeon: the shared seed 5157 2-floor
    /// generation bound with <see cref="TeleportQuest"/> (binder seed 424242
    /// — the bound pad lands on floor 1 (9,15) with approach (9,14) step S;
    /// the single 'T' cell pairs with floor-0 'E' (0:23,9) as the odd
    /// leftover).
    /// </summary>
    private static DungeonFile GenerateTeleportBoundDungeon() =>
        QuestBinder.BindQuest(GenerateDungeon(), TeleportQuest(), new SeededRng(BindSeed));

    /// <summary>
    /// T1.6 pairing-determinism scenario (D4), on the seed-5153 generation
    /// (TWO 'T' cells): the two runner instances constructed from the same
    /// dungeon each precompute the SAME pairing — stepping onto the SAME
    /// 'T' cell from the same approach yields identical final state (JSON +
    /// scalar/list spot-checks) and an identical Teleported detail that
    /// matches the reproduced D4 pairing (shuffle with Mix(seed, 31),
    /// consecutive pairing).
    /// </summary>
    private static void TeleportPairingIsDeterministic()
    {
        DungeonFile dungeon = GenerateTeleportDungeon();

        // (i) The generation carries >= 2 'T' cells (the scan spot).
        List<(int Floor, int X, int Y)> cells = CollectTeleportCells(dungeon);
        Checks.True(cells.Count >= 2,
            $"teleport determinism: the seed-{TeleportSeed} dungeon carries >= 2 'T' cells (found {cells.Count})");
        if (cells.Count < 2)
        {
            return;
        }

        // (ii) The reproduced D4 pairing is non-empty.
        List<((int Floor, int X, int Y) A, (int Floor, int X, int Y) B)> pairs = ReproduceD4Pairs(dungeon);
        Checks.True(pairs.Count >= 1, "teleport determinism: the reproduced pairing is non-empty");

        // (iii) The scan spot: the first 'T' cell with a walkable approach.
        (int floor, int x, int y, int fromX, int fromY, Direction dir)? spot =
            FindTeleportCellWithApproach(dungeon);
        Checks.True(spot is not null,
            "teleport determinism: the dungeon holds a 'T' cell with a walkable approach");
        if (spot is null)
        {
            return;
        }
        (int tf, int tx, int ty, int ax, int ay, Direction stepDir) = spot.Value;

        // The reproduced partner of the scan cell.
        ((int Floor, int X, int Y) A, (int Floor, int X, int Y) B)? pair = null;
        foreach (var (a, b) in pairs)
        {
            if ((a.Floor == tf && a.X == tx && a.Y == ty) || (b.Floor == tf && b.X == tx && b.Y == ty))
            {
                pair = (a, b);
                break;
            }
        }
        Checks.True(pair is not null, "teleport determinism: the reproduced pairing covers the scan cell");
        if (pair is null)
        {
            return;
        }
        (int Floor, int X, int Y) expectedPartner =
            (pair.Value.A.Floor == tf && pair.Value.A.X == tx && pair.Value.A.Y == ty)
                ? pair.Value.B
                : pair.Value.A;

        // (iv) Two runners from the SAME spawn state step onto the SAME cell.
        DungeonState start = DungeonState.Spawn(dungeon) with { FloorIndex = tf, X = ax, Y = ay };
        var runnerA = new DungeonRunner(dungeon, start);
        var runnerB = new DungeonRunner(dungeon, start);

        StepResult resultA = runnerA.Move(stepDir);
        StepResult resultB = runnerB.Move(stepDir);
        Checks.Equal(StepResult.Moved, resultA, "teleport determinism: runner A steps onto the 'T' cell");
        Checks.Equal(StepResult.Moved, resultB, "teleport determinism: runner B steps onto the 'T' cell");

        IReadOnlyList<TileEvent> eventsA = runnerA.DrainEvents();
        IReadOnlyList<TileEvent> eventsB = runnerB.DrainEvents();
        Checks.True(eventsA.Any(e => e.Kind == TileEventKind.Teleported),
            "teleport determinism: runner A emits a Teleported event");
        Checks.True(eventsB.Any(e => e.Kind == TileEventKind.Teleported),
            "teleport determinism: runner B emits a Teleported event");
        if (!eventsA.Any(e => e.Kind == TileEventKind.Teleported)
            || !eventsB.Any(e => e.Kind == TileEventKind.Teleported))
        {
            return;
        }
        TileEvent teleA = eventsA.First(e => e.Kind == TileEventKind.Teleported);
        TileEvent teleB = eventsB.First(e => e.Kind == TileEventKind.Teleported);

        Checks.Equal(teleA.Detail, teleB.Detail,
            "teleport determinism: identical Teleported detail across the two runner instances");
        Checks.Equal(
            $"teleport {DungeonCells.CellKey(tf, tx, ty)} -> {DungeonCells.CellKey(expectedPartner.Floor, expectedPartner.X, expectedPartner.Y)}",
            teleA.Detail,
            "teleport determinism: the detail matches the reproduced D4 pairing");
        Checks.True(DungeonStateIo.ToJson(runnerA.State) == DungeonStateIo.ToJson(runnerB.State),
            "teleport determinism: identical final state JSON");
        Checks.Equal(runnerA.State.FloorIndex, runnerB.State.FloorIndex,
            "teleport determinism: final FloorIndex matches");
        Checks.Equal(runnerA.Position.X, runnerB.Position.X, "teleport determinism: final X matches");
        Checks.Equal(runnerA.Position.Y, runnerB.Position.Y, "teleport determinism: final Y matches");
        Checks.Equal(runnerA.State.StepsTaken, runnerB.State.StepsTaken,
            "teleport determinism: final StepsTaken matches");
        Checks.Equal(string.Join(",", runnerA.State.Visited), string.Join(",", runnerB.State.Visited),
            "teleport determinism: final Visited matches");

        // The observed warp destination equals the reproduced partner.
        Checks.Equal(expectedPartner.Floor, runnerA.State.FloorIndex,
            "teleport determinism: runner A warped to the reproduced partner's floor");
        Checks.Equal(expectedPartner.X, runnerA.State.X,
            "teleport determinism: runner A warped to the reproduced partner's X");
        Checks.Equal(expectedPartner.Y, runnerA.State.Y,
            "teleport determinism: runner A warped to the reproduced partner's Y");
    }

    /// <summary>
    /// T1.6 warp-mechanics scenario (D4): stepping onto a paired 'T' cell
    /// moves (Moved), drains exactly one Teleported event with the pinned
    /// "teleport {source} -&gt; {partner}" detail, lands on the partner cell
    /// (floor included), preserves the facing the move set, counts the step
    /// exactly once (the warp adds nothing), and marks BOTH the source and
    /// the partner cell keys visited.
    /// </summary>
    private static void TeleportWarpMechanics()
    {
        DungeonFile dungeon = GenerateTeleportDungeon();

        (int floor, int x, int y, int fromX, int fromY, Direction dir)? spot =
            FindTeleportCellWithApproach(dungeon);
        Checks.True(spot is not null,
            "warp mechanics: the dungeon holds a 'T' cell with a walkable approach");
        if (spot is null)
        {
            return;
        }
        (int tf, int tx, int ty, int ax, int ay, Direction stepDir) = spot.Value;

        // Known facing before the move (the warp must preserve the facing
        // the move set); Spawn defaults to South, so set a distinct value.
        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
        {
            FloorIndex = tf,
            X = ax,
            Y = ay,
            Facing = (int)Direction.West,
        });
        runner.DrainEvents(); // start from an empty batch
        int stepsBefore = runner.State.StepsTaken;

        StepResult result = runner.Move(stepDir);
        Checks.Equal(StepResult.Moved, result, "warp mechanics: stepping onto the 'T' cell moves");

        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.Equal(1, events.Count, "warp mechanics: the step drains exactly one event");
        Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.Teleported,
            "warp mechanics: the single event is Teleported");
        if (events.Count != 1 || events[0].Kind != TileEventKind.Teleported)
        {
            return;
        }

        string detail = events[0].Detail;
        string sourceKey = DungeonCells.CellKey(tf, tx, ty);
        Checks.True(detail.StartsWith($"teleport {sourceKey} -> "),
            $"warp mechanics: the detail carries the pinned source key (got \"{detail}\")");

        // The partner cell, parsed from the pinned detail's second key.
        string[] parts = detail.Split(" -> ");
        Checks.Equal(2, parts.Length, "warp mechanics: the detail splits into source + partner keys");
        int partnerFloor = 0;
        int partnerX = 0;
        int partnerY = 0;
        bool parsed = parts.Length == 2
            && DungeonCells.TryParseCellKey(parts[^1], out partnerFloor, out partnerX, out partnerY);
        Checks.True(parsed, "warp mechanics: the partner key parses as a cell key");
        if (!parsed)
        {
            return;
        }

        Checks.Equal(partnerFloor, runner.State.FloorIndex,
            "warp mechanics: FloorIndex is the partner's floor");
        Checks.Equal(partnerX, runner.Position.X, "warp mechanics: X is the partner cell's x");
        Checks.Equal(partnerY, runner.Position.Y, "warp mechanics: Y is the partner cell's y");
        Checks.Equal(stepDir, runner.Facing,
            "warp mechanics: facing preserved (the move's direction — the warp did not touch it)");
        Checks.Equal(stepsBefore + 1, runner.State.StepsTaken,
            "warp mechanics: StepsTaken incremented exactly once (the move; the warp adds nothing)");
        Checks.True(runner.State.Visited.Contains(sourceKey),
            "warp mechanics: the source 'T' cell key joins Visited (the move)");
        Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(partnerFloor, partnerX, partnerY)),
            "warp mechanics: the partner cell key joins Visited (the warp)");
    }

    /// <summary>
    /// T1.6 teleport-flag scenario (§11.2 / D4): a quest-bound teleport pad
    /// fires its flag when the party steps onto it (FlagSet + the warp
    /// still happens — exactly two events), and a runner whose state already
    /// carries the fired flag warps again but the flag does NOT re-fire
    /// (once-only).
    /// </summary>
    private static void TeleportFlagFiresOnceOnly()
    {
        DungeonFile bound = GenerateTeleportBoundDungeon();
        FlagPlacement? pad = bound.Flags.FirstOrDefault(f => f.Name == TeleportFlagName);
        Checks.True(pad is not null, "bound dungeon holds the teleport flag placement");
        if (pad is null)
        {
            return;
        }
        Checks.True(pad.Purpose == "teleport", "the teleport placement's purpose is \"teleport\"");

        (int px, int py) = (pad.X, pad.Y);
        Grid grid = Grid.FromRowStrings(bound.Floors[pad.Floor].Tiles.Split('\n'));
        Checks.Equal(TileCode.Teleport, grid.Get(px, py), "the bound teleport cell is a Teleport tile");

        (int ax, int ay, Direction toPad)? approach = FindSafeApproach(grid, px, py);
        Checks.True(approach is not null,
            "the bound teleport cell has a walkable, non-locked-door 4-neighbor");
        if (approach is null)
        {
            return;
        }
        (int appX, int appY, Direction padDir) = approach.Value;
        string padKey = DungeonCells.CellKey(pad.Floor, px, py);

        // First runner: the pad's teleport flag fires (FlagSet) AND the
        // warp still happens (Teleported) — exactly two events.
        var runner = RunnerAt(bound, pad.Floor, appX, appY);
        runner.DrainEvents(); // start from an empty batch

        StepResult result = runner.Move(padDir);
        Checks.Equal(StepResult.Moved, result, "teleport flag: stepping onto the bound pad moves");

        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.Equal(2, events.Count, "teleport flag: the step drains exactly FlagSet + Teleported");
        Checks.True(events.Any(e => e.Kind == TileEventKind.FlagSet && e.Detail == TeleportFlagName),
            "teleport flag: FlagSet carries the bound teleport flag name");
        Checks.True(events.Any(e => e.Kind == TileEventKind.Teleported
                && e.Detail.StartsWith($"teleport {padKey} -> ")),
            "teleport flag: the warp still happens (Teleported carries the pad's source key)");
        Checks.True(runner.State.Flags.Contains(TeleportFlagName),
            "teleport flag: the flag name joins Flags");

        // Second runner: the state already carries the fired flag — stepping
        // onto the same pad warps again but the flag does NOT re-fire.
        var prefired = new DungeonRunner(bound, DungeonState.Spawn(bound) with
        {
            FloorIndex = pad.Floor,
            X = appX,
            Y = appY,
            Flags = [TeleportFlagName],
        });
        prefired.DrainEvents();

        StepResult second = prefired.Move(padDir);
        Checks.Equal(StepResult.Moved, second, "teleport flag re-step: stepping onto the bound pad moves");
        IReadOnlyList<TileEvent> secondEvents = prefired.DrainEvents();
        Checks.True(!secondEvents.Any(e => e.Kind == TileEventKind.FlagSet),
            "teleport flag re-step: the already-fired flag does NOT re-fire");
        Checks.True(secondEvents.Any(e => e.Kind == TileEventKind.Teleported),
            "teleport flag re-step: the warp still happens");
    }

    /// <summary>
    /// T1.6 cross-floor warp scenario (D4): the seed-5153 pairing carries a
    /// CROSS-FLOOR pair — stepping onto the higher-floor pad warps to the
    /// lower-floor partner: FloorIndex becomes the partner's floor,
    /// CurrentGrid reflects that floor (dimensions + the arrival tile reads
    /// as the partner Teleport tile), and the Teleported detail carries both
    /// cell keys with different floor prefixes.
    /// </summary>
    private static void CrossFloorTeleportWarpUpdatesCurrentGrid()
    {
        DungeonFile dungeon = GenerateTeleportDungeon();
        List<((int Floor, int X, int Y) A, (int Floor, int X, int Y) B)> pairs = ReproduceD4Pairs(dungeon);

        // The first cross-floor pair (the seed-5153 pairing has one).
        ((int Floor, int X, int Y) A, (int Floor, int X, int Y) B)? cross = null;
        foreach (var (a, b) in pairs)
        {
            if (a.Floor != b.Floor)
            {
                cross = (a, b);
                break;
            }
        }
        Checks.True(cross is not null,
            $"teleport cross-floor: the seed-{TeleportSeed} pairing carries a cross-floor pair");
        if (cross is null)
        {
            return;
        }

        // The step target: the pair's higher-floor cell (the warp-DOWN
        // direction); the runner stands on its approach cell.
        ((int Floor, int X, int Y) target, (int Floor, int X, int Y) partner) =
            cross.Value.A.Floor > cross.Value.B.Floor
                ? (cross.Value.A, cross.Value.B)
                : (cross.Value.B, cross.Value.A);

        Grid targetGrid = Grid.FromRowStrings(dungeon.Floors[target.Floor].Tiles.Split('\n'));
        (int ax, int ay, Direction dir)? approach = FindSafeApproach(targetGrid, target.X, target.Y);
        Checks.True(approach is not null,
            "teleport cross-floor: the higher-floor pad has a walkable, non-locked-door 4-neighbor");
        if (approach is null)
        {
            return;
        }
        (int appX, int appY, Direction stepDir) = approach.Value;

        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
        {
            FloorIndex = target.Floor,
            X = appX,
            Y = appY,
            Facing = (int)Direction.East,
        });
        runner.DrainEvents(); // start from an empty batch

        StepResult result = runner.Move(stepDir);
        Checks.Equal(StepResult.Moved, result, "teleport cross-floor: stepping onto the pad moves");

        string sourceKey = DungeonCells.CellKey(target.Floor, target.X, target.Y);
        string partnerKey = DungeonCells.CellKey(partner.Floor, partner.X, partner.Y);
        Checks.True(target.Floor != partner.Floor,
            "teleport cross-floor: the pair spans two floors");
        Checks.Equal(partner.Floor, runner.FloorIndex,
            "teleport cross-floor: FloorIndex is the partner's floor");
        Checks.Equal(dungeon.Floors[partner.Floor].Width, runner.CurrentGrid.Width,
            "teleport cross-floor: CurrentGrid width matches the partner's floor");
        Checks.Equal(dungeon.Floors[partner.Floor].Height, runner.CurrentGrid.Height,
            "teleport cross-floor: CurrentGrid height matches the partner's floor");
        Checks.Equal(TileCode.Teleport, runner.CurrentGrid.Get(runner.Position.X, runner.Position.Y),
            "teleport cross-floor: the arrival cell reads as the partner teleport tile");
        Checks.Equal(partner.X, runner.Position.X, "teleport cross-floor: X is the partner cell's x");
        Checks.Equal(partner.Y, runner.Position.Y, "teleport cross-floor: Y is the partner cell's y");

        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.Equal(1, events.Count, "teleport cross-floor: the step drains exactly one event");
        Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.Teleported
                && events[0].Detail == $"teleport {sourceKey} -> {partnerKey}",
            $"teleport cross-floor: the detail is the pinned \"teleport {sourceKey} -> {partnerKey}\"");
        Checks.True(sourceKey.StartsWith($"{target.Floor}:") && partnerKey.StartsWith($"{partner.Floor}:"),
            "teleport cross-floor: the detail's cell keys carry different floor prefixes");
    }

    /// <summary>
    /// T1.6 no-pair scenario (D4 fallback): a hand-built degenerate dungeon
    /// whose floor 0 carries NO 'E' and exactly ONE 'T' cell leaves the odd
    /// leftover unpaired (no floor-0 'E' to pair with) — stepping onto the
    /// pad moves, emits exactly one Teleported with the pinned
    /// "no pair — stay" detail, and does NOT warp: the party stands on the
    /// 'T' cell it moved onto (floor/X/Y unchanged beyond the move, one
    /// step counted, only the move's own visited addition).
    /// </summary>
    private static void UnpairedTeleportStays()
    {
        // 2×2 degenerate dungeon: floor 0 rows ["..", ".T"] (no 'E' — the
        // spawn falls back to the first walkable cell (0, 0); exactly ONE
        // 'T' cell at (1, 1) — the odd leftover with no 'E' partner), floor 1
        // plain floor (unused).
        DungeonFile dungeon = new(
            Id: "dg_runner_teleport_unpaired",
            Name: "Unpaired Crypt",
            ThemeId: "crypt",
            Level: 12,
            Seed: Seed,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors:
            [
                new FloorFile(0, 2, 2, "..\n.T", []),
                new FloorFile(1, 2, 2, "..\n..", []),
            ],
            Flags: []);

        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));
        Checks.Equal(0, runner.Position.X, "no-pair setup: the spawn fallback lands on (0, 0)");
        Checks.Equal(0, runner.Position.Y, "no-pair setup: the spawn fallback lands on (0, 0)");
        runner.DrainEvents();

        // Walk to the cell beside the 'T': the 'T' sits at (1, 1) (rows
        // ["..", ".T"], row-major) — East to (1, 0), then South steps onto
        // it. The unpaired-leftover branch must fire on THAT move.
        StepResult approachStep = runner.Move(Direction.East);
        Checks.Equal(StepResult.Moved, approachStep, "no-pair setup: the step to (1, 0) moves");
        runner.DrainEvents();

        DungeonState before = runner.State;
        StepResult result = runner.Move(Direction.South); // (1, 0) → (1, 1) = the 'T' cell
        Checks.Equal(StepResult.Moved, result, "no-pair: stepping onto the unpaired 'T' moves");

        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.Equal(1, events.Count, "no-pair: the step drains exactly one event");
        Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.Teleported
                && events[0].Detail == "no pair — stay",
            "no-pair: the event is Teleported \"no pair — stay\"");

        // No warp: the party stands ON the 'T' cell it moved onto —
        // floor/X/Y unchanged beyond the move itself.
        Checks.Equal(before.FloorIndex, runner.State.FloorIndex, "no-pair: FloorIndex unchanged");
        Checks.Equal(1, runner.State.X, "no-pair: X is the 'T' cell's x (the party stands on it)");
        Checks.Equal(1, runner.State.Y, "no-pair: Y is the 'T' cell's y (the party stands on it)");
        Checks.Equal(Direction.South, runner.Facing,
            "no-pair: facing is the move's direction (the stay changed nothing)");
        Checks.Equal(before.StepsTaken + 1, runner.State.StepsTaken,
            "no-pair: StepsTaken counted the move once (the stay adds nothing)");
        Checks.Equal(before.Visited.Count + 1, runner.State.Visited.Count,
            "no-pair: Visited gained only the move's own cell key");
        Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 1, 1)),
            "no-pair: the 'T' cell key joins Visited (the move's own addition)");
    }

    /// <summary>
    /// T1.6 entrance-inertness scenario (D4 / §21.2 "teleport tiles warp"):
    /// the odd leftover's 'E' partner is DESTINATION-ONLY — the bound pad
    /// warps TO the entrance (see <see cref="TeleportFlagFiresOnceOnly"/>),
    /// but stepping onto the floor-0 entrance cell itself fires NO warp and
    /// NO event (D4: the warp trigger is stepping onto a 'T' tile).
    /// </summary>
    private static void EntranceIsNeverAWarpSource()
    {
        DungeonFile bound = GenerateTeleportBoundDungeon();
        Grid floor0 = ParseFloor0(bound);

        (int x, int y)? entrance = FindFirstTile(floor0, TileCode.Entrance);
        Checks.True(entrance is not null, "entrance inertness: floor 0 carries the entrance 'E'");
        if (entrance is null)
        {
            return;
        }

        (int ax, int ay, Direction toEntrance)? approach =
            FindSafeApproach(floor0, entrance.Value.x, entrance.Value.y);
        Checks.True(approach is not null,
            "entrance inertness: the entrance cell has a walkable, non-locked-door 4-neighbor");
        if (approach is null)
        {
            return;
        }

        (int appX, int appY, Direction dir) = approach.Value;
        var runner = RunnerAt(bound, 0, appX, appY);
        runner.DrainEvents(); // start from an empty batch

        DungeonState before = runner.State;
        StepResult result = runner.Move(dir);
        Checks.Equal(StepResult.Moved, result, "entrance inertness: stepping onto the 'E' cell moves");

        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.Equal(0, events.Count, "entrance inertness: the step fires NO event at all");
        Checks.True(!events.Any(e => e.Kind == TileEventKind.Teleported),
            "entrance inertness: no Teleported event (the entrance is destination-only)");

        Checks.Equal(0, runner.State.FloorIndex, "entrance inertness: FloorIndex stays 0");
        Checks.Equal(entrance.Value.x, runner.State.X, "entrance inertness: X is the entrance cell's x");
        Checks.Equal(entrance.Value.y, runner.State.Y, "entrance inertness: Y is the entrance cell's y");
        Checks.Equal(dir, runner.Facing, "entrance inertness: facing tracks the move");
        Checks.Equal(before.StepsTaken + 1, runner.State.StepsTaken,
            "entrance inertness: StepsTaken counted the move once");
    }

    // ---- T1.7: monster markers + simulate victory + exit (D7) ----

    /// <summary>
    /// The synthetic quest for the T1.7 monster scenarios: ONE monster
    /// FlagDecl + the boss id set (the §12.6 / A.6 binder paints the 'Q'
    /// QuestTrigger tile + monster_party feature + placement; the party id
    /// is the deterministic "boss_" + BossId — NO draw).
    /// </summary>
    private static Quest MonsterQuest() => new(
        Id: "q_crypt_warden",
        Title: "The Crypt Warden",
        Description: "Slay the warden that guards the crypt's heart.",
        Kind: "story",
        Giver: "npc_ruler",
        Dungeon: "dg_runner_test",
        Flags:
        [
            new FlagDecl(MonsterFlagName, FlagPurpose.Monster, "the crypt warden"),
        ],
        Reward: new QuestReward(50, []),
        BossId: MonsterBossId,
        Status: "active",
        Visible: true,
        Floors: 2);

    /// <summary>
    /// The T1.7 monster scenario's dungeon: the shared seed 5157 2-floor
    /// generation bound with <see cref="MonsterQuest"/> (binder seed 424242
    /// — the bound 'Q' cell lands on floor 1 (8,15) with approach (9,15)
    /// step West; the party id is the deterministic "boss_crypt_warden").
    /// </summary>
    private static DungeonFile GenerateMonsterBoundDungeon() =>
        QuestBinder.BindQuest(GenerateDungeon(), MonsterQuest(), new SeededRng(BindSeed));

    /// <summary>
    /// Row-major scan (floors 0..N-1, y outer, x inner) for the first
    /// <see cref="TileCode.MonsterSpawn"/> cell carrying NO monster-purpose
    /// <see cref="FlagPlacement"/> and a walkable, non-locked-door
    /// 4-neighbor; returns the cell plus its approach cell and the
    /// direction from the approach toward the cell (null when no such cell
    /// exists).
    /// </summary>
    private static (int floor, int x, int y, int fromX, int fromY, Direction dir)? FindUnboundMonsterCellWithApproach(
        DungeonFile dungeon)
    {
        for (int floor = 0; floor < dungeon.Floors.Count; floor++)
        {
            Grid grid = Grid.FromRowStrings(dungeon.Floors[floor].Tiles.Split('\n'));
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    if (grid.Get(x, y) != TileCode.MonsterSpawn)
                    {
                        continue;
                    }
                    if (dungeon.Flags.Any(p => p.Floor == floor && p.X == x && p.Y == y
                            && p.Purpose == "monster"))
                    {
                        continue;
                    }
                    (int ax, int ay, Direction dir)? approach = FindSafeApproach(grid, x, y);
                    if (approach is not null)
                    {
                        (int fx, int fy, Direction d) = approach.Value;
                        return (floor, x, y, fx, fy, d);
                    }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Row-major scan (floors 0..N-1, y outer, x inner) for the first
    /// <see cref="TileCode.Exit"/> cell with a walkable, non-locked-door
    /// 4-neighbor; returns the cell plus its approach cell and the
    /// direction from the approach toward the cell (null when no such cell
    /// exists).
    /// </summary>
    private static (int floor, int x, int y, int fromX, int fromY, Direction dir)? FindExitCellWithApproach(
        DungeonFile dungeon)
    {
        for (int floor = 0; floor < dungeon.Floors.Count; floor++)
        {
            Grid grid = Grid.FromRowStrings(dungeon.Floors[floor].Tiles.Split('\n'));
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    if (grid.Get(x, y) != TileCode.Exit)
                    {
                        continue;
                    }
                    (int ax, int ay, Direction dir)? approach = FindSafeApproach(grid, x, y);
                    if (approach is not null)
                    {
                        (int fx, int fy, Direction d) = approach.Value;
                        return (floor, x, y, fx, fy, d);
                    }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// T1.7 bound monster scenario (D7 / §21.2): stepping onto the bound
    /// 'Q' cell emits MonsterMarker with the pinned "party
    /// boss_crypt_warden — combat TBD — simulate victory" detail (the
    /// feature entry's party id — the boss-prefixed deterministic pick);
    /// SimulateVictory returns true, fires FlagSet (the monster flag)
    /// FIRST + SimulatedVictory LAST, joins the cell key to ClearedCells
    /// and the flag name to Flags; stepping off and back on is silent (no
    /// MonsterMarker on the cleared cell); SimulateVictory again on the
    /// cleared cell returns false with no event.
    /// </summary>
    private static void BoundMonsterMarkerAndSimulateVictory()
    {
        DungeonFile bound = GenerateMonsterBoundDungeon();
        FlagPlacement? monster = bound.Flags.FirstOrDefault(f => f.Name == MonsterFlagName);
        Checks.True(monster is not null, "bound dungeon holds the monster flag placement");
        if (monster is null)
        {
            return;
        }
        Checks.True(monster.Purpose == "monster", "the monster placement's purpose is \"monster\"");
        Checks.Equal($"boss_{MonsterBossId}", monster.PartyId,
            "the monster placement carries the boss-prefixed party id");

        (int qx, int qy) = (monster.X, monster.Y);
        Grid grid = Grid.FromRowStrings(bound.Floors[monster.Floor].Tiles.Split('\n'));
        Checks.Equal(TileCode.QuestTrigger, grid.Get(qx, qy),
            "the bound monster cell is a QuestTrigger tile");

        (int ax, int ay, Direction toMonster)? approach = FindSafeApproach(grid, qx, qy);
        Checks.True(approach is not null,
            "the bound monster cell has a walkable, non-locked-door 4-neighbor");
        if (approach is null)
        {
            return;
        }
        (int appX, int appY, Direction monsterDir) = approach.Value;
        string cellKey = DungeonCells.CellKey(monster.Floor, qx, qy);
        string expectedParty = $"boss_{MonsterBossId}";

        var runner = RunnerAt(bound, monster.Floor, appX, appY);
        runner.DrainEvents(); // start from an empty batch

        // Step onto the bound 'Q' cell → MonsterMarker with the boss party id.
        StepResult result = runner.Move(monsterDir);
        Checks.Equal(StepResult.Moved, result,
            "monster marker: stepping onto the bound 'Q' cell moves");

        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.Equal(1, events.Count, "monster marker: the step drains exactly one event");
        Checks.True(events.Any(e => e.Kind == TileEventKind.MonsterMarker
                && e.Detail == $"party {expectedParty} — combat TBD — simulate victory"),
            $"monster marker: MonsterMarker carries the pinned \"party {expectedParty}\" detail");
        Checks.Equal(0, runner.State.Flags.Count,
            "monster marker: stepping onto the cell fires no flag yet");

        // SimulateVictory → true: FlagSet (monster flag) FIRST,
        // SimulatedVictory LAST; the cell clears, the flag fires.
        bool victory = runner.SimulateVictory();
        Checks.True(victory,
            "simulate victory: SimulateVictory on the uncleared M/Q cell returns true");

        IReadOnlyList<TileEvent> victoryEvents = runner.DrainEvents();
        Checks.Equal(2, victoryEvents.Count,
            "simulate victory: the call drains exactly FlagSet + SimulatedVictory");
        Checks.True(victoryEvents.Any(e => e.Kind == TileEventKind.FlagSet && e.Detail == MonsterFlagName),
            "simulate victory: FlagSet carries the monster flag name");
        Checks.True(victoryEvents.Any(e => e.Kind == TileEventKind.SimulatedVictory
                && e.Detail == $"simulated victory at {cellKey}"),
            "simulate victory: SimulatedVictory carries the pinned cell-key detail");
        if (victoryEvents.Count == 2)
        {
            Checks.Equal(TileEventKind.FlagSet, victoryEvents[0].Kind,
                "simulate victory: FlagSet fires FIRST");
            Checks.Equal(TileEventKind.SimulatedVictory, victoryEvents[1].Kind,
                "simulate victory: SimulatedVictory fires LAST");
        }
        Checks.True(runner.State.ClearedCells.Contains(cellKey),
            "simulate victory: the cell key joins ClearedCells");
        Checks.True(runner.State.Flags.Contains(MonsterFlagName),
            "simulate victory: the monster flag name joins Flags");

        // Step off and back on — the cleared cell re-emits no marker (D7).
        StepResult off = runner.Move(DungeonRunner.Opposite(monsterDir));
        Checks.Equal(StepResult.Moved, off, "monster re-step: stepping off the cell moves");
        runner.DrainEvents(); // discard the step-off's own events
        StepResult back = runner.Move(monsterDir);
        Checks.Equal(StepResult.Moved, back,
            "monster re-step: stepping back onto the cleared cell moves");
        Checks.True(!runner.DrainEvents().Any(e => e.Kind == TileEventKind.MonsterMarker),
            "monster re-step: re-stepping the cleared cell fires no MonsterMarker");

        // SimulateVictory on the cleared cell → false, no event.
        bool second = runner.SimulateVictory();
        Checks.True(!second,
            "simulate victory re-call: SimulateVictory on the cleared cell returns false");
        Checks.Equal(0, runner.DrainEvents().Count,
            "simulate victory re-call: no event fires");
    }

    /// <summary>
    /// T1.7 off-trigger scenario (D7): a runner standing on a plain floor
    /// cell — SimulateVictory returns false with NO event and NO state
    /// change (position / facing / steps / visited / cleared / flags all
    /// field-wise unchanged).
    /// </summary>
    private static void SimulateVictoryOffTriggerReturnsFalse()
    {
        DungeonFile dungeon = GenerateDungeon();
        Grid grid = ParseFloor0(dungeon);

        // The off-trigger spot: floor 0's first plain Floor cell (row-major).
        (int x, int y)? spot = null;
        for (int y = 0; y < grid.Height && spot is null; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == TileCode.Floor)
                {
                    spot = (x, y);
                    break;
                }
            }
        }
        Checks.True(spot is not null, "floor 0 holds a plain floor cell for the off-trigger check");
        if (spot is null)
        {
            return;
        }
        (int sx, int sy) = spot.Value;

        var runner = RunnerAt(dungeon, 0, sx, sy);
        runner.DrainEvents();
        DungeonState before = runner.State;

        bool victory = runner.SimulateVictory();
        Checks.True(!victory, "off-trigger: SimulateVictory on a plain floor cell returns false");
        Checks.Equal(0, runner.DrainEvents().Count, "off-trigger: no event fires");
        Checks.Equal(before.FloorIndex, runner.State.FloorIndex, "off-trigger: FloorIndex unchanged");
        Checks.Equal(before.X, runner.State.X, "off-trigger: X unchanged");
        Checks.Equal(before.Y, runner.State.Y, "off-trigger: Y unchanged");
        Checks.Equal(before.Facing, runner.State.Facing, "off-trigger: Facing unchanged");
        Checks.Equal(before.StepsTaken, runner.State.StepsTaken, "off-trigger: StepsTaken unchanged");
        Checks.Equal(string.Join(",", before.Visited), string.Join(",", runner.State.Visited),
            "off-trigger: Visited unchanged");
        Checks.Equal(string.Join(",", before.ClearedCells), string.Join(",", runner.State.ClearedCells),
            "off-trigger: ClearedCells unchanged");
        Checks.Equal(string.Join(",", before.Flags), string.Join(",", runner.State.Flags),
            "off-trigger: Flags unchanged");
    }

    /// <summary>
    /// T1.7 unbound monster scenario (D7): the RAW generation's dead-end 'M'
    /// cell carries NO monster flag placement — stepping onto it emits
    /// MonsterMarker with the feature entry's party id (resolved
    /// independently in the test from the floor's features), SimulateVictory
    /// returns true and clears the cell, but NO FlagSet fires (the runner's
    /// Flags stay empty).
    /// </summary>
    private static void UnboundMonsterCellClearsWithoutFlag()
    {
        DungeonFile dungeon = GenerateDungeon();

        (int floor, int x, int y, int fromX, int fromY, Direction dir)? spot =
            FindUnboundMonsterCellWithApproach(dungeon);
        Checks.True(spot is not null,
            "the raw generation keeps an unbound monster cell with a walkable approach");
        if (spot is null)
        {
            return;
        }
        (int mf, int mx, int my, int ax, int ay, Direction toMonster) = spot.Value;

        // Resolve the expected party id independently from the floor's features.
        FeatureEntry? feature = dungeon.Floors[mf].Features
            .FirstOrDefault(f => f.Kind == "monster_party" && f.X == mx && f.Y == my);
        Checks.True(feature?.PartyId is not null,
            "the unbound monster cell carries a monster_party feature entry with a party id");
        if (feature?.PartyId is not string partyId)
        {
            return;
        }

        string cellKey = DungeonCells.CellKey(mf, mx, my);

        var runner = RunnerAt(dungeon, mf, ax, ay);
        runner.DrainEvents(); // start from an empty batch

        StepResult result = runner.Move(toMonster);
        Checks.Equal(StepResult.Moved, result, "unbound monster: stepping onto the 'M' cell moves");
        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.True(events.Any(e => e.Kind == TileEventKind.MonsterMarker
                && e.Detail == $"party {partyId} — combat TBD — simulate victory"),
            $"unbound monster: MonsterMarker carries the feature's party id \"{partyId}\"");

        bool victory = runner.SimulateVictory();
        Checks.True(victory, "unbound monster: SimulateVictory returns true");
        Checks.True(runner.State.ClearedCells.Contains(cellKey),
            "unbound monster: the cell key joins ClearedCells");
        Checks.True(!runner.DrainEvents().Any(e => e.Kind == TileEventKind.FlagSet),
            "unbound monster: no monster placement → no FlagSet");
        Checks.Equal(0, runner.State.Flags.Count,
            "unbound monster: the runner's Flags stay empty");
    }

    /// <summary>
    /// T1.7 exit scenario (§21.2 / D7): stepping onto the 'X' cell moves
    /// and fires exactly one ExitReached with the pinned "exit reached at
    /// {key}" detail — no flag fires, the position IS the exit cell, and no
    /// state changes beyond the move itself (Flags / ClearedCells stay
    /// empty). Re-stepping re-fires ExitReached (no once-only state).
    /// </summary>
    private static void ExitReachedFiresOnExitStep()
    {
        DungeonFile dungeon = GenerateDungeon();

        (int floor, int x, int y, int fromX, int fromY, Direction dir)? spot =
            FindExitCellWithApproach(dungeon);
        Checks.True(spot is not null, "the generation keeps an exit cell with a walkable approach");
        if (spot is null)
        {
            return;
        }
        (int ef, int ex, int ey, int ax, int ay, Direction toExit) = spot.Value;

        string exitKey = DungeonCells.CellKey(ef, ex, ey);

        var runner = RunnerAt(dungeon, ef, ax, ay);
        runner.DrainEvents(); // start from an empty batch

        StepResult result = runner.Move(toExit);
        Checks.Equal(StepResult.Moved, result, "exit: stepping onto the 'X' cell moves");

        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.Equal(1, events.Count, "exit: the step drains exactly one event");
        Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.ExitReached
                && events[0].Detail == $"exit reached at {exitKey}",
            $"exit: the event is ExitReached \"exit reached at {exitKey}\"");

        Checks.Equal(ef, runner.State.FloorIndex, "exit: the floor stays the exit cell's floor");
        Checks.Equal(ex, runner.State.X, "exit: X is the exit cell's x");
        Checks.Equal(ey, runner.State.Y, "exit: Y is the exit cell's y");
        Checks.Equal(0, runner.State.Flags.Count, "exit: no flag fires — Flags stay empty");
        Checks.Equal(0, runner.State.ClearedCells.Count, "exit: ClearedCells stays empty");

        // Re-stepping re-fires (clarification 5: no once-only state — the
        // card's "no state change beyond the move itself").
        StepResult off = runner.Move(DungeonRunner.Opposite(toExit));
        Checks.Equal(StepResult.Moved, off, "exit re-step: stepping off the 'X' cell moves");
        runner.DrainEvents(); // discard the step-off's own events
        StepResult back = runner.Move(toExit);
        Checks.Equal(StepResult.Moved, back, "exit re-step: stepping back onto the 'X' cell moves");
        Checks.True(runner.DrainEvents().Any(e => e.Kind == TileEventKind.ExitReached
                && e.Detail == $"exit reached at {exitKey}"),
            "exit re-step: re-stepping the 'X' cell re-fires ExitReached");
    }

    // ---- T1.8: session persistence scenarios (D1 / §12.7) ----

    /// <summary>
    /// A Guid-named temp root path (NOT created — the scenario creates it;
    /// the suite uses its OWN prefix so its roots never collide with the
    /// SaveRepository suite's).
    /// </summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "llm-rpg-runnertests-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists (the suite never leaks roots).</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The A.5 state-file path under <paramref name="root"/> for
    /// <paramref name="dungeonId"/> of <paramref name="campaignId"/> — the
    /// documented save layout the repository writes to (raw-text
    /// comparison convenience for the byte-identical save check).
    /// </summary>
    private static string DungeonStatePath(string root, string campaignId, string dungeonId) =>
        Path.Combine(root, "campaigns", campaignId, "dungeons", $"{dungeonId}.state.json");

    /// <summary>
    /// BFS shortest path on <paramref name="grid"/> from <paramref
    /// name="from"/> to <paramref name="to"/> through passable cells —
    /// walkable, not a LockedDoor, not a stairs tile, not a Teleport tile
    /// (the persistence scenario walks the party without surprise warps or
    /// floor changes) — returning the direction sequence (null when
    /// unreachable). Deterministic: neighbors are visited in the grid's
    /// N/E/S/W order (<see cref="Grid.Neighbors4"/>).
    /// </summary>
    private static List<Direction>? FindWalkablePath(Grid grid, (int X, int Y) from, (int X, int Y) to)
    {
        bool Passable(int x, int y)
        {
            if (!grid.InBounds(x, y) || !grid.IsWalkable(x, y))
            {
                return false;
            }
            TileCode tile = grid.Get(x, y);
            return tile != TileCode.LockedDoor
                && tile != TileCode.StairsUp
                && tile != TileCode.StairsDown
                && tile != TileCode.Teleport;
        }

        var cameFrom = new Dictionary<(int X, int Y), (int X, int Y)>
        {
            [from] = (-1, -1),
        };
        var queue = new Queue<(int X, int Y)>();
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            (int X, int Y) current = queue.Dequeue();
            if (current == to)
            {
                break;
            }
            foreach ((int nx, int ny) in grid.Neighbors4(current.X, current.Y))
            {
                if (cameFrom.ContainsKey((nx, ny)) || !Passable(nx, ny))
                {
                    continue;
                }
                cameFrom[(nx, ny)] = current;
                queue.Enqueue((nx, ny));
            }
        }

        if (!cameFrom.ContainsKey(to))
        {
            return null; // Unreachable — the scenario guards on this.
        }

        // Trace the parent chain back from the target, then reverse: each
        // entry is the direction from the parent cell toward its child.
        var path = new List<Direction>();
        (int X, int Y) cursor = to;
        while (cursor != from)
        {
            (int X, int Y) parent = cameFrom[cursor];
            path.Add((cursor.X - parent.X, cursor.Y - parent.Y) switch
            {
                (0, 1) => Direction.South,
                (1, 0) => Direction.East,
                (0, -1) => Direction.North,
                (-1, 0) => Direction.West,
                _ => throw new InvalidOperationException("The BFS parent chain broke."),
            });
            cursor = parent;
        }
        path.Reverse();
        return path;
    }

    /// <summary>
    /// T1.8 resume round-trip scenario (D1 / §12.5 / §12.7), on a temp-dir
    /// repository and the generated 4-floor dungeon: a deterministic ~30-op
    /// mixed session (a BFS walk from the floor-0 entrance to the
    /// down-stairs approach, the stair step onto floor 0's 'N' — the
    /// session's exactly ONE transition — and a fixed tail of direction
    /// attempts incl. an out-of-bounds block) drives the runner, then
    /// <see cref="DungeonRunner.Save"/> + a fresh <see
    /// cref="DungeonRunner.Load"/> reproduce FloorIndex / position /
    /// facing / steps / ALL list fields (Visited / OpenedChests /
    /// UnlockedDoors / ClearedCells / Flags) + the state JSON identically;
    /// the loaded runner's re-save writes a byte-identical state file
    /// (save→load→save); the map file stays untouched through the saves
    /// (§12.4); and one more fixed move sequence on the loaded runner
    /// matches the twin that kept running past the save point — the
    /// original runner IS that twin (Save never reset it; it carries the
    /// same pre-save state the loaded runner resumed from).
    /// </summary>
    private static void SaveLoadResumeRoundTrip()
    {
        string root = NewTempRoot();
        try
        {
            DungeonFile dungeon = GenerateFourFloorDungeon();
            var repo = new SaveRepository(root);
            repo.WriteDungeon("campaign_rt", dungeon.Id, dungeon);
            string writtenMapJson = DungeonFileIo.ToJson(dungeon);

            Grid floor0 = ParseFloor0(dungeon);
            Grid floor1 = Grid.FromRowStrings(dungeon.Floors[1].Tiles.Split('\n'));

            (int x, int y)? down = FindFirstTile(floor0, TileCode.StairsDown);
            Checks.True(down is not null, "persistence setup: floor 0 carries the down-stairs ('N')");
            if (down is null)
            {
                return;
            }
            (int dX, int dY) = down.Value;

            (int appX, int appY, Direction stairDir)? approach = FindSafeApproach(floor0, dX, dY);
            Checks.True(approach is not null,
                "persistence setup: floor 0's 'N' cell has a walkable, non-locked-door 4-neighbor");
            if (approach is null)
            {
                return;
            }
            (int aX, int aY, Direction stairStep) = approach.Value;

            (int arrX, int arrY)? arrival = FindFirstTile(floor1, TileCode.StairsUp);
            Checks.True(arrival is not null, "persistence setup: floor 1 carries the up-stairs ('U')");
            if (arrival is null)
            {
                return;
            }
            (int uX, int uY) = arrival.Value;

            // The session runner: first entry at the spawn (floor 0's 'E').
            var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));
            runner.DrainEvents();

            int movedCount = 0;
            int floorChangedCount = 0;

            // Phase 1: the BFS walk from the spawn to the 'N' approach.
            List<Direction>? path = FindWalkablePath(floor0, runner.Position, (aX, aY));
            Checks.True(path is not null && path.Count > 0,
                "persistence: the spawn reaches floor 0's 'N' approach on the passable grid");
            if (path is null)
            {
                return;
            }

            bool allPathMoved = true;
            foreach (Direction pathDir in path)
            {
                StepResult result = runner.Move(pathDir);
                floorChangedCount += runner.DrainEvents().Count(e => e.Kind == TileEventKind.FloorChanged);
                if (result == StepResult.Moved)
                {
                    movedCount++;
                }
                else
                {
                    allPathMoved = false;
                }
            }
            Checks.True(allPathMoved,
                "persistence: every BFS path move succeeded (the path avoids walls / doors / stairs / teleports)");

            // Phase 2: the stair step — the session's ONE transition.
            StepResult stair = runner.Move(stairStep);
            if (stair == StepResult.Moved)
            {
                movedCount++; // The transition's move counts its step once.
            }
            IReadOnlyList<TileEvent> stairEvents = runner.DrainEvents();
            floorChangedCount += stairEvents.Count(e => e.Kind == TileEventKind.FloorChanged);
            Checks.Equal(StepResult.Moved, stair, "persistence: stepping onto the 'N' cell moves");
            Checks.Equal(1, runner.FloorIndex, "persistence: the stair step transitioned to floor 1");
            Checks.Equal(uX, runner.Position.X, "persistence: the party landed on floor 1's first 'U' cell (X)");
            Checks.Equal(uY, runner.Position.Y, "persistence: the party landed on floor 1's first 'U' cell (Y)");
            Checks.True(stairEvents.Any(e => e.Kind == TileEventKind.FloorChanged
                    && e.Detail == "floor 0 -> floor 1"),
                "persistence: the stair step fired FloorChanged \"floor 0 -> floor 1\"");

            // Phase 3: the fixed tail of direction attempts (mixed — the
            // second North is out of bounds at (18,0); blocked attempts
            // change nothing, events are incidental).
            Direction[] tail =
            [
                Direction.North, Direction.North, Direction.East, Direction.South,
                Direction.South, Direction.West, Direction.West,
            ];
            foreach (Direction tailDir in tail)
            {
                StepResult result = runner.Move(tailDir);
                floorChangedCount += runner.DrainEvents().Count(e => e.Kind == TileEventKind.FloorChanged);
                if (result == StepResult.Moved)
                {
                    movedCount++;
                }
            }

            Checks.Equal(1, floorChangedCount,
                "persistence: the session holds exactly one stair transition");
            Checks.Equal(movedCount, runner.State.StepsTaken,
                "persistence: StepsTaken equals the number of successful moves");
            int totalOps = path.Count + 1 + tail.Length;
            Checks.Between(totalOps, 25, 40,
                $"persistence: the session drove ~30 mixed ops ({totalOps} total)");

            // (a) Save → fresh Load → the state is identical.
            DungeonState preSave = runner.State;
            runner.Save(repo, "campaign_rt");
            var loaded = DungeonRunner.Load(repo, "campaign_rt", dungeon.Id);
            loaded.DrainEvents();

            Checks.Equal(preSave.Version, loaded.State.Version, "round-trip: Version identical");
            Checks.Equal(preSave.DungeonId, loaded.State.DungeonId, "round-trip: DungeonId identical");
            Checks.Equal(preSave.FloorIndex, loaded.State.FloorIndex, "round-trip: FloorIndex identical");
            Checks.Equal(preSave.X, loaded.State.X, "round-trip: X identical");
            Checks.Equal(preSave.Y, loaded.State.Y, "round-trip: Y identical");
            Checks.Equal(preSave.Facing, loaded.State.Facing, "round-trip: Facing identical");
            Checks.Equal(preSave.StepsTaken, loaded.State.StepsTaken, "round-trip: StepsTaken identical");
            Checks.Equal(string.Join(",", preSave.Visited), string.Join(",", loaded.State.Visited),
                "round-trip: Visited identical (element-wise)");
            Checks.Equal(string.Join(",", preSave.OpenedChests), string.Join(",", loaded.State.OpenedChests),
                "round-trip: OpenedChests identical (element-wise)");
            Checks.Equal(string.Join(",", preSave.UnlockedDoors), string.Join(",", loaded.State.UnlockedDoors),
                "round-trip: UnlockedDoors identical (element-wise)");
            Checks.Equal(string.Join(",", preSave.ClearedCells), string.Join(",", loaded.State.ClearedCells),
                "round-trip: ClearedCells identical (element-wise)");
            Checks.Equal(string.Join(",", preSave.Flags), string.Join(",", loaded.State.Flags),
                "round-trip: Flags identical (element-wise)");
            Checks.Equal(DungeonStateIo.ToJson(preSave), DungeonStateIo.ToJson(loaded.State),
                "round-trip: the state JSON is identical pre-save vs loaded");
            Checks.Equal(runner.FloorIndex, loaded.FloorIndex, "round-trip: the loaded runner's FloorIndex matches");
            Checks.Equal(runner.Position, loaded.Position, "round-trip: the loaded runner's Position matches");
            Checks.Equal(runner.Facing, loaded.Facing, "round-trip: the loaded runner's Facing matches");

            // (d) save→load→save: the re-save writes a byte-identical file.
            DungeonState firstReadBack = repo.ReadDungeonState("campaign_rt", dungeon.Id);
            string firstJson = DungeonStateIo.ToJson(firstReadBack);
            string rawBefore = File.ReadAllText(DungeonStatePath(root, "campaign_rt", dungeon.Id));
            loaded.Save(repo, "campaign_rt");
            DungeonState secondReadBack = repo.ReadDungeonState("campaign_rt", dungeon.Id);
            Checks.Equal(firstJson, DungeonStateIo.ToJson(secondReadBack),
                "save→load→save: the read-back state JSON is identical");
            Checks.Equal(rawBefore, File.ReadAllText(DungeonStatePath(root, "campaign_rt", dungeon.Id)),
                "save→load→save: the raw state-file text is byte-identical");

            // (e) Map immutability (§12.4): the state writes never touch
            // the map file.
            Checks.Equal(writtenMapJson, DungeonFileIo.ToJson(repo.ReadDungeon("campaign_rt", dungeon.Id)),
                "map immutability: the map file's JSON is unchanged through the saves");

            // (b) Further moves after resume: the loaded runner and the
            // twin that kept running past the save point (the original
            // runner — same pre-save state, same ops) end identical.
            Direction[] extra =
            [
                Direction.South, Direction.South, Direction.East, Direction.North,
                Direction.West, Direction.South,
            ];
            foreach (Direction extraDir in extra)
            {
                runner.Move(extraDir);
                runner.DrainEvents();
                loaded.Move(extraDir);
                loaded.DrainEvents();
            }
            Checks.Equal(DungeonStateIo.ToJson(runner.State), DungeonStateIo.ToJson(loaded.State),
                "resume moves: the loaded runner and the kept-running twin end identical (JSON)");
            Checks.Equal(runner.State.StepsTaken, loaded.State.StepsTaken,
                "resume moves: StepsTaken matches");
            Checks.Equal(runner.Position, loaded.Position,
                "resume moves: the final Position matches");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// T1.8 first-entry scenario (D1): with ONLY the map file written (no
    /// state file on disk), <see cref="DungeonRunner.Load"/> falls back to
    /// <see cref="DungeonState.Spawn"/> — the runner stands on floor 0's
    /// first 'E' cell (independent row-major scan), FloorIndex 0, facing 2
    /// (South), zero steps, the entrance cell key the only Visited entry,
    /// Version 1 — and the Load itself stays read-only (no state file
    /// written).
    /// </summary>
    private static void LoadWithoutStateFileSpawnsAtEntrance()
    {
        string root = NewTempRoot();
        try
        {
            DungeonFile dungeon = GenerateFourFloorDungeon();
            var repo = new SaveRepository(root);
            repo.WriteDungeon("campaign_first_entry", dungeon.Id, dungeon);

            (int x, int y)? entrance = FindFirstTile(ParseFloor0(dungeon), TileCode.Entrance);
            Checks.True(entrance is not null, "first entry: floor 0 carries the entrance 'E'");
            if (entrance is null)
            {
                return;
            }
            (int eX, int eY) = entrance.Value;

            var loaded = DungeonRunner.Load(repo, "campaign_first_entry", dungeon.Id);
            loaded.DrainEvents();

            Checks.Equal(eX, loaded.State.X, "first entry: X is floor 0's first 'E' cell");
            Checks.Equal(eY, loaded.State.Y, "first entry: Y is floor 0's first 'E' cell");
            Checks.Equal(0, loaded.FloorIndex, "first entry: FloorIndex is 0");
            Checks.Equal(2, loaded.State.Facing, "first entry: Facing is 2 (the Spawn's South)");
            Checks.Equal(Direction.South, loaded.Facing, "first entry: the runner's Facing reads South");
            Checks.Equal(0, loaded.State.StepsTaken, "first entry: StepsTaken is 0");
            Checks.Equal(1, loaded.State.Visited.Count,
                "first entry: Visited holds exactly the entrance cell");
            Checks.Equal(DungeonCells.CellKey(0, eX, eY), loaded.State.Visited[0],
                "first entry: the only visited key is the entrance cell key");
            Checks.Equal(1, loaded.State.Version, "first entry: Version is 1");
            Checks.Equal(dungeon.Id, loaded.State.DungeonId,
                "first entry: DungeonId is the map file's id");
            Checks.Equal(0, loaded.State.OpenedChests.Count,
                "first entry: OpenedChests is empty");
            Checks.Equal(0, loaded.State.Flags.Count,
                "first entry: Flags is empty");
            Checks.True(!File.Exists(DungeonStatePath(root, "campaign_first_entry", dungeon.Id)),
                "first entry: Load wrote no state file (read-only fallback)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Phase 3 controls rework: in-place turns + backward steps ----

    /// <summary>
    /// The D2 clockwise neighbor of a direction (N→E→S→W→N — the enum
    /// values' order on the absolute grid, y grows south).
    /// </summary>
    private static Direction ClockwiseOf(Direction dir) => dir switch
    {
        Direction.North => Direction.East,
        Direction.East => Direction.South,
        Direction.South => Direction.West,
        Direction.West => Direction.North,
        _ => throw new ArgumentException($"{dir} is not a defined direction."),
    };

    /// <summary>
    /// Row-major scan for a cell whose tile is plain Floor and whose BOTH
    /// opposite 4-neighbors (for one axis) are plain Floor too — the
    /// backward-step scenario's spot (the party can step forward AND
    /// backward from it without leaving the floor's plain corridors, so
    /// the steps fire no tile events). Returns the cell plus the forward
    /// direction; null when the grid carries none.
    /// </summary>
    private static (int x, int y, Direction dir)? FindCellWithOpenFrontAndBack(Grid grid)
    {
        foreach (Direction dir in new[] { Direction.North, Direction.East })
        {
            (int dx, int dy) = DungeonRunner.Delta(dir);
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    if (grid.Get(x, y) != TileCode.Floor)
                    {
                        continue;
                    }

                    int fx = x + dx;
                    int fy = y + dy;
                    int bx = x - dx;
                    int by = y - dy;
                    if (!grid.InBounds(fx, fy) || !grid.InBounds(bx, by))
                    {
                        continue;
                    }

                    if (grid.Get(fx, fy) == TileCode.Floor && grid.Get(bx, by) == TileCode.Floor)
                    {
                        return (x, y, dir);
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The in-place turns (the phase-3 controls rework): TurnRight follows
    /// the D2 clockwise cycle (N→E→S→W→N — the enum values' order),
    /// TurnLeft is its inverse, four TurnRight calls return to the start
    /// facing, and a turn changes NOTHING but Facing (position, steps and
    /// visited untouched; no tile event fires — a turn is not a move).
    /// </summary>
    private static void TurnsRotateFacingInPlace()
    {
        DungeonFile dungeon = GenerateDungeon();
        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));
        runner.DrainEvents();
        DungeonState start = runner.State;
        Direction facing = runner.Facing;

        runner.TurnRight();
        Checks.Equal(ClockwiseOf(facing), runner.Facing,
            $"TurnRight: {facing} turns to {ClockwiseOf(facing)} (the D2 clockwise cycle)");

        runner.TurnLeft();
        Checks.Equal(facing, runner.Facing, "TurnLeft: the inverse of TurnRight");

        // Four CONSECUTIVE TurnRights from the start facing complete the
        // D2 cycle (N→E→S→W→N) and return to the start facing.
        runner.TurnRight();
        runner.TurnRight();
        runner.TurnRight();
        runner.TurnRight();
        Checks.Equal(facing, runner.Facing, "four TurnRight calls return to the start facing");

        Checks.Equal(start.X, runner.State.X, "turn: X unchanged");
        Checks.Equal(start.Y, runner.State.Y, "turn: Y unchanged");
        Checks.Equal(start.StepsTaken, runner.State.StepsTaken, "turn: StepsTaken unchanged");
        Checks.Equal(string.Join(",", start.Visited), string.Join(",", runner.State.Visited),
            "turn: Visited unchanged");
        Checks.Equal(0, runner.DrainEvents().Count, "turn: no tile event fires");
    }

    /// <summary>
    /// The backward step (the phase-3 controls rework): from a cell with
    /// open front AND back, MoveBackward steps onto the OPPOSITE cell with
    /// Facing PRESERVED (the party walks backward without turning around —
    /// the 3D-style controls' camera contract), StepsTaken increments, the
    /// stepped-onto cell joins Visited, and plain floor cells fire no
    /// events; a forward step from the backward cell then returns to the
    /// start cell (the facing was the forward direction all along) with
    /// the steps counted once more.
    /// </summary>
    private static void BackwardStepPreservesFacing()
    {
        DungeonFile dungeon = GenerateDungeon();
        Grid grid = ParseFloor0(dungeon);

        (int x, int y, Direction dir)? spot = FindCellWithOpenFrontAndBack(grid);
        Checks.True(spot is not null,
            "floor 0 holds a Floor cell with Floor neighbors on both sides of one axis");
        if (spot is null)
        {
            return;
        }
        (int sx, int sy, Direction dir) = spot.Value;
        (int dx, int dy) = DungeonRunner.Delta(dir);

        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
        {
            X = sx,
            Y = sy,
            Facing = (int)dir,
        });
        runner.DrainEvents();

        string backKey = DungeonCells.CellKey(0, sx - dx, sy - dy);

        StepResult back = runner.MoveBackward();
        Checks.Equal(StepResult.Moved, back, "backward step: stepping away from the facing moves");
        Checks.Equal(sx - dx, runner.State.X, "backward step: X moved opposite the facing");
        Checks.Equal(sy - dy, runner.State.Y, "backward step: Y moved opposite the facing");
        Checks.Equal(dir, runner.Facing,
            "backward step: Facing is PRESERVED (the party did not turn around)");
        Checks.Equal(1, runner.State.StepsTaken, "backward step: StepsTaken incremented");
        Checks.True(runner.State.Visited.Contains(backKey),
            "backward step: the stepped-onto cell joins Visited");
        Checks.Equal(0, runner.DrainEvents().Count, "backward step: plain floor cells fire no events");

        // A FORWARD step from the backward cell returns to the start cell
        // (the facing was the forward direction all along — the backward
        // step never turned the party around), steps counted once more.
        StepResult fwd = runner.Move(dir);
        Checks.Equal(StepResult.Moved, fwd, "backward step: the forward step returns to the start cell");
        Checks.Equal(sx, runner.State.X, "backward step: position returned to the start cell (X)");
        Checks.Equal(sy, runner.State.Y, "backward step: position returned to the start cell (Y)");
        Checks.Equal(dir, runner.Facing, "backward step: Facing unchanged across the return step");
        Checks.Equal(2, runner.State.StepsTaken, "backward step: StepsTaken counted both steps");
    }

    /// <summary>
    /// The backward step's blocked outcome: facing AWAY from a wall
    /// neighbor, MoveBackward steps toward the wall → BlockedWall with the
    /// state unchanged (position / facing / steps / visited) — the same
    /// block contract as a forward move into the wall.
    /// </summary>
    private static void BackwardStepIntoWallIsBlocked()
    {
        DungeonFile dungeon = GenerateDungeon();
        Grid grid = ParseFloor0(dungeon);

        (int x, int y, Direction wallDir)? spot = FindWalkableCellWithWallNeighbor(grid);
        Checks.True(spot is not null, "floor 0 holds a walkable cell adjacent to a wall");
        if (spot is null)
        {
            return;
        }
        (int sx, int sy, Direction wallDir) = spot.Value;

        // Face AWAY from the wall: the backward step then steps toward it.
        Direction away = DungeonRunner.Opposite(wallDir);
        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
        {
            X = sx,
            Y = sy,
            Facing = (int)away,
        });
        runner.DrainEvents();
        DungeonState before = runner.State;

        StepResult result = runner.MoveBackward();
        Checks.Equal(StepResult.BlockedWall, result,
            "backward block: stepping backward into a wall returns BlockedWall");
        Checks.Equal(before.X, runner.State.X, "backward block: X unchanged");
        Checks.Equal(before.Y, runner.State.Y, "backward block: Y unchanged");
        Checks.Equal(before.Facing, runner.State.Facing, "backward block: Facing unchanged");
        Checks.Equal(before.StepsTaken, runner.State.StepsTaken, "backward block: StepsTaken unchanged");
        Checks.Equal(string.Join(",", before.Visited), string.Join(",", runner.State.Visited),
            "backward block: Visited unchanged");
    }
}
