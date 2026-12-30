using LlmRpg.Core;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for T4.1 (POC 2 phase 4 — the §21.2 POC-2 acceptance gate, HEADLESS
// ONLY): the end-to-end acceptance over SEEDED campaigns — CampaignFactory
// (stub arc, arc: null) into Guid-named temp roots under Path.GetTempPath(),
// driven through DungeonRunner + WalkTour directly (no CLI invocation, no
// window — the card's headless-only pin; the real XDG dir, the repo dir and
// the later playtest fixture are never touched).
//
// TWO PROBE-VERIFIED CAMPAIGN SEEDS (the card's pre-verified facts, pinned as
// checks — every tile coordinate below was scanned and confirmed against the
// live repo):
//   - 4242 → campaign_00001092 — quest 1 "the Ossuary Warrens" (dg_crypt_01;
//     crypt, level 3, 3 floors 24×24). Floor 0: E (23,10) spawn facing South,
//     M (0,0) crypt_band0_goblins + M (13,14) crypt_band0_skeletons, N (4,18)
//     → floor 1's first row-major U (18,21), X (1,21). Floor 1: C (13,9)
//     chalk_of_warding, D (16,14), T (6,17), U (18,21), N (12,22), X (16,23)
//     + C (11,0) tomb_relic (the T2.2 barkeep side def binds onto this file —
//     M4 T2.2/D9). Floor 2: C (22,6) bone_dust, D (6,14), M (17,0)
//     crypt_band0_goblins, T (23,12), U (18,18), X (10,8). The seeded
//     teleport pairing (D4, Mix(seed, 31)) is ONE cross-floor pair:
//     (1,6,17) ↔ (2,23,12). The file's 3 flag placements:
//     slain_crypt_warden + opened_crypt_vault (teleport-purpose, on the two
//     T cells) + barkeeps_lost_locket (chest-purpose, floor 1 (11,0)).
//     Full-tour totals (probe, post-T2.2): skips 0, steps 357, chests 3,
//     doors 2, cleared 3, ChestOpened 3, MonsterMarker 3, SimulatedVictory 3,
//     ExitReached 3, DoorLocked 2, DoorUnlocked 2, Teleported 2, FlagSet 3
//     (fire order: slain_crypt_warden, barkeeps_lost_locket,
//     opened_crypt_vault).
//   - 5153 → campaign_00001421 — a 2-floor crypt (24×24): floor 0 carries
//     D (5,21), C (6,19) chalk_of_warding, N (14,13), T (23,12), M (21,7)
//     crypt_band0_vermin, E (0,11), X (15,14); floor 1 carries D (23,16),
//     U (11,21), M (23,7) + M (14,15), X (14,19) + C (9,0) crypt_coin_pouch
//     (the T2.2 barkeep def binds onto this file too — M4 T2.2/D9). ONE 'T'
//     cell only — (0,23,12): the odd leftover pairs with floor 0's first 'E'
//     (0,11), DESTINATION-ONLY (D4). The file's 2 flag placements:
//     recovered_chalice (teleport-purpose, on the pad) +
//     barkeeps_lost_locket (chest-purpose, floor 1 (9,0)). Full tour (probe,
//     post-T2.2): skips 0, chests 2, doors 2, cleared 3, Teleported 1,
//     FlagSet 2 (fire order: recovered_chalice, barkeeps_lost_locket).
//
// THE SEVEN §21.2 ACCEPTANCE ITEMS map to the scenarios below:
// 1. Movement/collision — wall + out-of-bounds blocks with no state change;
//    locked door blocks until TryUnlockDoor; Facing tracks moves
//    (MovementAndCollisionOnTheSeededCampaign).
// 2. Floor transitions — N→U / U→N arrivals exact (D3), facing preserved,
//    FloorChanged events; a full tour visits every floor
//    (FloorTransitionsArriveExactAndFullTourVisitsEveryFloor).
// 3. Tile events — chest opens once + item name; door unlock→cross→flag once
//    (the seeded campaign carries NO door-purpose placement — the once-only
//    re-cross stays silent, the flag-placement door path is RunnerTests's
//    bound-dungeon scenario); teleport warps to the seeded partner + the
//    teleport flag fires; M/Q marker → SimulateVictory → cleared; X →
//    ExitReached (TileEventsFireOnceWithPinnedDetails — the seeded campaign's
//    flag-fire path is the TWO teleport flags, merged into world.json in
//    scenario 7).
// 4. Persistence — mid-run Save → fresh Load resumes position/state/flags/
//    steps exactly; map file bytes unchanged after a full walk (§12.4
//    immutability); the state file parses via DungeonStateIo
//    (SaveLoadResumeAndMapImmutability).
// 5. Determinism — same campaign seed + same greedy-walk policy → identical
//    final state and identical event transcript, run twice
//    (DeterminismSameSeedSamePolicy).
// 6. Travelable rule (D8, refined per M4 T2.1/T2.2 — D2) — the posted side
//    quests no longer lock their dungeons: quest 1's dungeon + the inline
//    side dungeons stay travelable; the invisible story quests' dungeons are
//    excluded (TravelableRuleExcludesHiddenQuestDungeons).
// 7. world.json merge (D12) — after save + merge, ReadWorld().Flags contains
//    every fired flag name; the merge is a union, idempotent
//    (WorldJsonFlagMergeIsUnionAndIdempotent).
// Plus the seed-5153 campaign's odd-leftover teleport scenario
// (OddLeftoverTeleportWarpsToTheEntrance): the leftover 'T' fires its flag
// and warps to the entrance (destination-only), stepping onto 'E' itself
// fires nothing, and the campaign's full tour walks cleanly too.
//
// THE GREEDY-WALK DRIVER is a faithful headless port of the production walk
// loop (src/LlmRpg.Poc2/Commands/WalkCommand.cs — the card's tour-loop pins
// 1–4): floor alignment with the leave-and-reenter rule (≤ 16 hops),
// strict-BFS-first locked-allow-second paths, the D5 simulated key hand-off
// on BlockedLockedDoor (TryUnlockDoor + re-issue), the D7 monster check after
// EVERY successful move, the position-based warp rule (a warped step ends the
// walk — the stepped cell equal to the target → done, else re-path; ≤ 8
// re-paths then skip), and the flag-bearing teleport target-DONE refinement
// (a warp arrival visits but never fires — re-approach until every placed
// flag fired). Every drained event is recorded into an in-memory transcript
// (no console output — the determinism scenario diffs two runs' transcripts;
// the lines carry no paths/timestamps, so they are byte-stable across roots).

/// <summary>
/// Suite for the POC 2 acceptance gate (§21.2, T4.1): the headless
/// end-to-end acceptance over two probe-verified seeded campaigns —
/// movement/collision, floor transitions + full-tour floor coverage, tile
/// events (chest / door / teleport / monster / exit) with the pinned detail
/// formats, save/load resume + map immutability (§12.4), same-seed
/// determinism (state + transcript), the D8 travelable rule, the D12
/// world.json flag merge, and the seed-5153 odd-leftover teleport (warp to
/// the entrance, destination-only).
/// </summary>
public sealed class Poc2WalkTests
{
    /// <summary>
    /// The primary acceptance seed (card probe): campaign_00001092, quest 1's
    /// dg_crypt_01 — the 3-floor crypt every scenario 1–5 / 7 walks.
    /// </summary>
    private const long WalkSeed = 4242;

    /// <summary>
    /// The secondary seed (card probe): campaign_00001421, a 2-floor crypt
    /// whose single 'T' cell is the odd leftover pairing with the entrance.
    /// </summary>
    private const long OddLeftoverSeed = 5153;

    /// <summary>The fixed campaign name for the suite's fixtures.</summary>
    private const string CampaignName = "POC 2 Walk Acceptance";

    /// <summary>The fixture premise (non-null; unused by the stub generator).</summary>
    private const string Premise = "Headless acceptance-suite campaigns for the POC 2 gate.";

    /// <summary>The number of tour targets the persistence scenario walks before its mid-run save.</summary>
    private const int MidRunTargets = 3;

    public static void Run()
    {
        MovementAndCollisionOnTheSeededCampaign();
        FloorTransitionsArriveExactAndFullTourVisitsEveryFloor();
        TileEventsFireOnceWithPinnedDetails();
        SaveLoadResumeAndMapImmutability();
        DeterminismSameSeedSamePolicy();
        TravelableRuleExcludesHiddenQuestDungeons();
        WorldJsonFlagMergeIsUnionAndIdempotent();
        OddLeftoverTeleportWarpsToTheEntrance();
        RefinedTravelableRulePostedSideQuestStaysTravelable();
    }

    // ---- Scenario 1: movement / collision (card item 1) ----

    /// <summary>
    /// Item 1 — movement / collision on the seeded campaign (4242): the
    /// campaign / dungeon identity is probe-pinned; the first-entry spawn
    /// (Load without a state file) stands on floor 0's 'E' (23,10) facing
    /// South with the entrance key the only visited cell; a wall block and an
    /// out-of-bounds block both return BlockedWall with zero state change
    /// (field-wise); the locked door blocks with the pinned DoorLocked note
    /// until TryUnlockDoor hands over the simulated key (DoorUnlocked, the key
    /// joins UnlockedDoors, NO flag fires — D5), the second unlock returns
    /// false, then the same move crosses and a re-cross fires nothing; and
    /// Facing tracks the last successful move (a four-direction walk from the
    /// spawn — successful moves set Facing, blocked moves leave everything
    /// untouched).
    /// </summary>
    private static void MovementAndCollisionOnTheSeededCampaign()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            SaveRepository repo = fx.Repo;
            DungeonFile dungeon = repo.ReadDungeon(fx.CampaignId, fx.TravelableDungeonId);

            // The probe-pinned identity (card seed 4242).
            Checks.Equal("campaign_00001092", fx.CampaignId, "the 4242 campaign id is campaign_00001092");
            Checks.Equal("dg_crypt_01", dungeon.Id, "the travelable dungeon is dg_crypt_01");
            Checks.Equal("the Ossuary Warrens", dungeon.Name, "the dungeon name is \"the Ossuary Warrens\"");
            Checks.Equal("crypt", dungeon.ThemeId, "the theme is crypt");
            Checks.Equal(3, dungeon.Level, "the level is 3 (StoryLevel(0))");
            Checks.Equal(3, dungeon.Floors.Count, "the dungeon has 3 floors");

            Grid floor0 = ParseFloor(dungeon, 0);
            Checks.Equal(24, floor0.Width, "floor 0 is 24 wide");
            Checks.Equal(24, floor0.Height, "floor 0 is 24 tall");

            // The probe-pinned tile coordinates (sanity: every tile sits where
            // the probe recorded it).
            Checks.Equal(TileCode.Entrance, floor0.Get(23, 10), "floor 0 'E' at (23,10)");
            Checks.Equal(TileCode.MonsterSpawn, floor0.Get(0, 0), "floor 0 'M' at (0,0)");
            Checks.Equal(TileCode.MonsterSpawn, floor0.Get(13, 14), "floor 0 'M' at (13,14)");
            Checks.Equal(TileCode.StairsDown, floor0.Get(4, 18), "floor 0 'N' at (4,18)");
            Checks.Equal(TileCode.Exit, floor0.Get(1, 21), "floor 0 'X' at (1,21)");
            Grid floor1 = ParseFloor(dungeon, 1);
            Checks.Equal(TileCode.Chest, floor1.Get(13, 9), "floor 1 'C' at (13,9)");
            Checks.Equal(TileCode.LockedDoor, floor1.Get(16, 14), "floor 1 'D' at (16,14)");
            Checks.Equal(TileCode.Teleport, floor1.Get(6, 17), "floor 1 'T' at (6,17)");
            Checks.Equal(TileCode.StairsUp, floor1.Get(18, 21), "floor 1 'U' at (18,21)");
            Grid floor2 = ParseFloor(dungeon, 2);
            Checks.Equal(TileCode.Chest, floor2.Get(22, 6), "floor 2 'C' at (22,6)");
            Checks.Equal(TileCode.LockedDoor, floor2.Get(6, 14), "floor 2 'D' at (6,14)");
            Checks.Equal(TileCode.MonsterSpawn, floor2.Get(17, 0), "floor 2 'M' at (17,0)");
            Checks.Equal(TileCode.Teleport, floor2.Get(23, 12), "floor 2 'T' at (23,12)");

            // First entry: Load without a state file falls back to Spawn —
            // floor 0's 'E' (23,10), facing South (D2 facing 2), zero steps,
            // the entrance key the only visited entry.
            var runner = DungeonRunner.Load(repo, fx.CampaignId, fx.TravelableDungeonId);
            runner.DrainEvents();
            Checks.Equal(23, runner.Position.X, "spawn: X is floor 0's 'E' cell (23,10)");
            Checks.Equal(10, runner.Position.Y, "spawn: Y is floor 0's 'E' cell (23,10)");
            Checks.Equal(0, runner.FloorIndex, "spawn: FloorIndex is 0");
            Checks.Equal(Direction.South, runner.Facing, "spawn: facing South (D2 facing 2)");
            Checks.Equal(0, runner.State.StepsTaken, "spawn: StepsTaken is 0");
            Checks.Equal(1, runner.State.Visited.Count, "spawn: Visited holds exactly the entrance cell");
            Checks.Equal(DungeonCells.CellKey(0, 23, 10), runner.State.Visited[0],
                "spawn: the only visited key is the entrance cell key");

            // Wall block: a walkable cell with a Wall 4-neighbor — BlockedWall,
            // zero state change (field-wise).
            (int x, int y, Direction dir)? wallSpot = FindWalkableCellWithWallNeighbor(floor0);
            Checks.True(wallSpot is not null, "floor 0 holds a walkable cell adjacent to a wall");
            if (wallSpot is not null)
            {
                (int sx, int sy, Direction wallDir) = wallSpot.Value;
                var wallRunner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with { X = sx, Y = sy });
                DungeonState before = wallRunner.State;
                StepResult blocked = wallRunner.Move(wallDir);
                Checks.Equal(StepResult.BlockedWall, blocked, "moving into a wall returns BlockedWall");
                Checks.Equal(before.X, wallRunner.State.X, "wall block: X unchanged");
                Checks.Equal(before.Y, wallRunner.State.Y, "wall block: Y unchanged");
                Checks.Equal(before.Facing, wallRunner.State.Facing, "wall block: Facing unchanged");
                Checks.Equal(before.StepsTaken, wallRunner.State.StepsTaken, "wall block: StepsTaken unchanged");
                Checks.Equal(string.Join(",", before.Visited), string.Join(",", wallRunner.State.Visited),
                    "wall block: Visited unchanged");
            }

            // Out-of-bounds block: a walkable border cell moved outward —
            // BlockedWall, zero state change.
            (int bx, int by, Direction outDir)? border = FindBorderWalkableCell(floor0);
            Checks.True(border is not null, "floor 0 has a walkable cell on the border");
            if (border is not null)
            {
                (int ex, int ey, Direction dir) = border.Value;
                var borderRunner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with { X = ex, Y = ey });
                DungeonState before = borderRunner.State;
                StepResult blocked = borderRunner.Move(dir);
                Checks.Equal(StepResult.BlockedWall, blocked, "an out-of-bounds move returns BlockedWall");
                Checks.Equal(before.X, borderRunner.State.X, "out-of-bounds block: X unchanged");
                Checks.Equal(before.Y, borderRunner.State.Y, "out-of-bounds block: Y unchanged");
                Checks.Equal(before.Facing, borderRunner.State.Facing, "out-of-bounds block: Facing unchanged");
                Checks.Equal(before.StepsTaken, borderRunner.State.StepsTaken,
                    "out-of-bounds block: StepsTaken unchanged");
                Checks.Equal(string.Join(",", before.Visited), string.Join(",", borderRunner.State.Visited),
                    "out-of-bounds block: Visited unchanged");
            }

            // Locked door (D5): blocks with the pinned DoorLocked note and zero
            // state change until TryUnlockDoor hands over the simulated key —
            // the unlock fires DoorUnlocked and joins the key to UnlockedDoors
            // but fires NO flag (this dungeon carries no door-purpose
            // placement), a second unlock returns false, then the same move
            // crosses; re-crossing fires nothing (once-only).
            (int fromX, int fromY, int toX, int toY, Direction doorDir)? door = FindLockedDoorApproach(floor1);
            Checks.True(door is not null, "floor 1 holds a locked door with a walkable 4-neighbor");
            if (door is not null)
            {
                (int appX, int appY, int doorX, int doorY, Direction dir) = door.Value;
                string doorKey = DungeonCells.CellKey(1, doorX, doorY);
                var doorRunner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 1,
                    X = appX,
                    Y = appY,
                });
                doorRunner.DrainEvents();
                DungeonState before = doorRunner.State;

                StepResult blocked = doorRunner.Move(dir);
                Checks.Equal(StepResult.BlockedLockedDoor, blocked,
                    "a locked door whose key is not in UnlockedDoors returns BlockedLockedDoor");
                IReadOnlyList<TileEvent> lockEvents = doorRunner.DrainEvents();
                Checks.Equal(1, lockEvents.Count, "the blocked move emits exactly one event");
                Checks.True(lockEvents.Count == 1 && lockEvents[0].Kind == TileEventKind.DoorLocked
                        && lockEvents[0].Detail == $"locked door {doorKey} — simulated key hand-off (TryUnlockDoor)",
                    $"DoorLocked carries the pinned simulated key hand-off detail for {doorKey}");
                Checks.Equal(before.X, doorRunner.State.X, "locked-door block: X unchanged");
                Checks.Equal(before.Y, doorRunner.State.Y, "locked-door block: Y unchanged");
                Checks.Equal(before.Facing, doorRunner.State.Facing, "locked-door block: Facing unchanged");
                Checks.Equal(before.StepsTaken, doorRunner.State.StepsTaken,
                    "locked-door block: StepsTaken unchanged");
                Checks.Equal(string.Join(",", before.Visited), string.Join(",", doorRunner.State.Visited),
                    "locked-door block: Visited unchanged");

                bool unlocked = doorRunner.TryUnlockDoor(dir);
                Checks.True(unlocked, "TryUnlockDoor toward the locked door returns true");
                IReadOnlyList<TileEvent> unlockEvents = doorRunner.DrainEvents();
                Checks.Equal(1, unlockEvents.Count, "TryUnlockDoor emits exactly one event");
                Checks.True(unlockEvents.Count == 1 && unlockEvents[0].Kind == TileEventKind.DoorUnlocked
                        && unlockEvents[0].Detail == $"unlocked door {doorKey}",
                    "DoorUnlocked carries the pinned cell-key detail");
                Checks.True(doorRunner.State.UnlockedDoors.Contains(doorKey),
                    "the door cell key joins UnlockedDoors");
                Checks.Equal(string.Join(",", before.Flags), string.Join(",", doorRunner.State.Flags),
                    "unlocking fires NO flag (D5 — no door-purpose placement on this dungeon)");

                Checks.True(!doorRunner.TryUnlockDoor(dir),
                    "TryUnlockDoor on an already-unlocked door returns false");
                Checks.Equal(0, doorRunner.DrainEvents().Count, "the second unlock fires no event");

                StepResult crossed = doorRunner.Move(dir);
                Checks.Equal(StepResult.Moved, crossed, "the same move succeeds after the unlock");
                Checks.Equal(doorX, doorRunner.State.X, "the crossing lands on the door cell (X)");
                Checks.Equal(doorY, doorRunner.State.Y, "the crossing lands on the door cell (Y)");
                Checks.True(doorRunner.State.Visited.Contains(doorKey), "the door cell key joins Visited");
                doorRunner.DrainEvents(); // discard the crossing's events

                // Re-cross: step off and back on — no flag re-fires (D5, once-only).
                StepResult off = doorRunner.Move(DungeonRunner.Opposite(dir));
                Checks.Equal(StepResult.Moved, off, "re-cross: stepping off the door moves");
                doorRunner.DrainEvents();
                StepResult recross = doorRunner.Move(dir);
                Checks.Equal(StepResult.Moved, recross, "re-cross: stepping back onto the door moves");
                Checks.True(!doorRunner.DrainEvents().Any(e => e.Kind == TileEventKind.FlagSet),
                    "re-cross: re-crossing the door fires no FlagSet (once-only)");
            }

            // Facing tracks the last successful move: a four-direction walk
            // from the spawn — every blocked move leaves Facing (and the rest
            // of the state) untouched, every successful move sets Facing to
            // the direction moved.
            var facingRunner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));
            int successes = 0;
            int blocks = 0;
            foreach (Direction dir in Enum.GetValues<Direction>())
            {
                (int dx, int dy) = DungeonRunner.Delta(dir);
                int tx = facingRunner.Position.X + dx;
                int ty = facingRunner.Position.Y + dy;

                Direction facingBefore = facingRunner.Facing;
                (int xBefore, int yBefore) = facingRunner.Position;
                int stepsBefore = facingRunner.State.StepsTaken;

                StepResult expected;
                if (!floor0.InBounds(tx, ty))
                {
                    expected = StepResult.BlockedWall;
                }
                else
                {
                    TileCode tile = floor0.Get(tx, ty);
                    string key = DungeonCells.CellKey(0, tx, ty);
                    expected = tile switch
                    {
                        TileCode.Wall => StepResult.BlockedWall,
                        TileCode.LockedDoor when !facingRunner.State.UnlockedDoors.Contains(key)
                            => StepResult.BlockedLockedDoor,
                        _ => StepResult.Moved,
                    };
                }

                StepResult actual = facingRunner.Move(dir);
                Checks.Equal(expected, actual,
                    $"facing walk: {dir} from ({xBefore},{yBefore}) toward ({tx},{ty}) matches the tile outcome");

                if (expected == StepResult.Moved)
                {
                    successes++;
                    Checks.Equal(dir, facingRunner.Facing, $"facing walk: successful {dir} sets Facing to {dir}");
                    Checks.Equal(tx, facingRunner.State.X, $"facing walk: successful {dir} advances X to {tx}");
                    Checks.Equal(ty, facingRunner.State.Y, $"facing walk: successful {dir} advances Y to {ty}");
                    Checks.Equal(stepsBefore + 1, facingRunner.State.StepsTaken,
                        $"facing walk: successful {dir} increments StepsTaken");
                }
                else
                {
                    blocks++;
                    Checks.Equal(facingBefore, facingRunner.Facing,
                        $"facing walk: blocked {dir} leaves Facing unchanged");
                    Checks.Equal(xBefore, facingRunner.State.X, $"facing walk: blocked {dir} leaves X unchanged");
                    Checks.Equal(yBefore, facingRunner.State.Y, $"facing walk: blocked {dir} leaves Y unchanged");
                    Checks.Equal(stepsBefore, facingRunner.State.StepsTaken,
                        $"facing walk: blocked {dir} leaves StepsTaken unchanged");
                }
            }

            Checks.True(successes > 0,
                "facing walk: at least one move succeeded (floor 0 is connected from 'E')");
            Checks.True(blocks > 0, "facing walk: at least one move was blocked");
        }
        finally
        {
            CleanupTempRoot(fx.Root);
        }
    }

    // ---- Scenario 2: floor transitions + full-tour floor coverage (card item 2) ----

    /// <summary>
    /// Item 2 — floor transitions on the seeded campaign (4242), both
    /// directions pinned to the probe's row-major arrival cells: (a) N→U —
    /// the runner stands at floor 0's 'N' (4,18) approach cell facing West
    /// and steps onto the 'N': the D3 transition lands on floor 1's FIRST
    /// row-major 'U' (18,21), facing preserved, StepsTaken 1 (the move
    /// counted it once), exactly one FloorChanged "floor 0 -> floor 1", both
    /// the stepped-on and the arrival cell keys visited, the arrival tile
    /// reads StairsUp; (b) U→N — the mirror from floor 1's 'U' (18,21)
    /// approach facing East lands on floor 0's first 'N' (4,18) with the
    /// pinned "floor 1 -> floor 0" detail; (c) the full tour (fresh Load,
    /// the ported greedy-walk driver) visits every floor {0,1,2}, covers all
    /// 15 targets (the T2.2 barkeep chest at floor 1 (11,0) is the 15th —
    /// M4 T2.2/D9), and the probe-pinned totals hold: skips 0, steps 357,
    /// chests 3, doors 2, cleared 3, the three flags set (the two teleport
    /// flags + the barkeep chest flag), ChestOpened
    /// 3 / MonsterMarker 3 / SimulatedVictory 3 / ExitReached 3 / DoorLocked
    /// 2 / DoorUnlocked 2 / Teleported 2 / FlagSet 3 / FloorChanged 3 (the
    /// transcript carries "floor 0 -> floor 1" and "floor 1 -> floor 2"),
    /// and the three chest display names resolve through ItemCatalog.
    /// </summary>
    private static void FloorTransitionsArriveExactAndFullTourVisitsEveryFloor()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            DungeonFile dungeon = fx.Repo.ReadDungeon(fx.CampaignId, fx.TravelableDungeonId);

            // (a) N→U: floor 0's 'N' (4,18) → floor 1's first row-major 'U'
            // (18,21) (probe-pinned). The runner stands at the 'N' cell's
            // approach (facing West — the move sets the facing, the
            // transition preserves it) and steps onto the 'N'.
            (int floor, int x, int y) stairsDown = (0, 4, 18);
            (int ax, int ay, Direction dir)? approach = FindSafeApproach(ParseFloor(dungeon, 0), stairsDown.x, stairsDown.y);
            Checks.True(approach is not null, "floor 0's 'N' (4,18) has a walkable non-locked-door approach");
            if (approach is not null)
            {
                (int approachX, int approachY, Direction moveDir) = approach.Value;
                var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 0,
                    X = approachX,
                    Y = approachY,
                    Facing = (int)Direction.West,
                });
                runner.DrainEvents();
                int stepsBefore = runner.State.StepsTaken;

                StepResult result = runner.Move(moveDir);
                Checks.Equal(StepResult.Moved, result, "N→U: stepping onto floor 0's 'N' moves");
                Checks.Equal(1, runner.FloorIndex, "N→U: the party lands on floor 1");
                Checks.Equal(18, runner.Position.X, "N→U: the arrival is floor 1's first row-major 'U' (18,21) — x");
                Checks.Equal(21, runner.Position.Y, "N→U: the arrival is floor 1's first row-major 'U' (18,21) — y");
                Checks.Equal(moveDir, runner.Facing,
                    "N→U: facing preserved — the move set it and the FloorChanged transition never touches it");
                Checks.Equal(stepsBefore + 1, runner.State.StepsTaken,
                    "N→U: StepsTaken incremented once (the move counted it; the transition adds no step)");

                IReadOnlyList<TileEvent> events = runner.DrainEvents();
                Checks.Equal(1, events.Count, "N→U: the transition emits exactly one event");
                Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.FloorChanged
                        && events[0].Detail == "floor 0 -> floor 1",
                    "N→U: the single event is FloorChanged \"floor 0 -> floor 1\"");
                Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 4, 18)),
                    "N→U: the stepped-on 'N' cell key joins Visited");
                Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(1, 18, 21)),
                    "N→U: the arrival cell key joins Visited");
                Checks.Equal(TileCode.StairsUp, ParseFloor(dungeon, 1).Get(18, 21),
                    "N→U: the arrival tile reads StairsUp");
            }

            // (b) U→N: the mirror from floor 1's 'U' (18,21) → floor 0's
            // first row-major 'N' (4,18), facing East at rest.
            (int ax, int ay, Direction dir)? upApproach = FindSafeApproach(ParseFloor(dungeon, 1), 18, 21);
            Checks.True(upApproach is not null, "floor 1's 'U' (18,21) has a walkable non-locked-door approach");
            if (upApproach is not null)
            {
                (int approachX, int approachY, Direction moveDir) = upApproach.Value;
                var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 1,
                    X = approachX,
                    Y = approachY,
                    Facing = (int)Direction.East,
                });
                runner.DrainEvents();
                int stepsBefore = runner.State.StepsTaken;

                StepResult result = runner.Move(moveDir);
                Checks.Equal(StepResult.Moved, result, "U→N: stepping onto floor 1's 'U' moves");
                Checks.Equal(0, runner.FloorIndex, "U→N: the party lands on floor 0");
                Checks.Equal(4, runner.Position.X, "U→N: the arrival is floor 0's first row-major 'N' (4,18) — x");
                Checks.Equal(18, runner.Position.Y, "U→N: the arrival is floor 0's first row-major 'N' (4,18) — y");
                Checks.Equal(moveDir, runner.Facing,
                    "U→N: facing preserved through the transition");
                Checks.Equal(stepsBefore + 1, runner.State.StepsTaken,
                    "U→N: StepsTaken incremented once");

                IReadOnlyList<TileEvent> events = runner.DrainEvents();
                Checks.Equal(1, events.Count, "U→N: the transition emits exactly one event");
                Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.FloorChanged
                        && events[0].Detail == "floor 1 -> floor 0",
                    "U→N: the single event is FloorChanged \"floor 1 -> floor 0\"");
                Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(1, 18, 21)),
                    "U→N: the stepped-on 'U' cell key joins Visited");
                Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 4, 18)),
                    "U→N: the arrival cell key joins Visited");
            }

            // (c) The full tour: a fresh Load (spawn — no state file yet)
            // walks every target with the ported greedy-walk driver; the
            // probe-pinned totals must hold.
            var tourRunner = DungeonRunner.Load(fx.Repo, fx.CampaignId, fx.TravelableDungeonId);
            var transcript = new List<string>();
            int skips = WalkAllTargets(tourRunner, transcript);
            Checks.Equal(0, skips, "full tour: no target was skipped");

            // Every floor {0,1,2} visited (the cell keys parse through
            // DungeonCells.TryParseCellKey).
            var visitedFloors = new SortedSet<int>();
            foreach (string key in tourRunner.State.Visited)
            {
                Checks.True(DungeonCells.TryParseCellKey(key, out int floor, out _, out _),
                    $"full tour: the visited cell key parses (got \"{key}\")");
                visitedFloors.Add(floor);
            }

            Checks.Equal(3, visitedFloors.Count, "full tour: exactly three floors were visited");
            Checks.True(visitedFloors.SetEquals(new[] { 0, 1, 2 }),
                "full tour: the visited floors are {0, 1, 2}");

            // All 15 targets covered (the T2.2 barkeep chest is the 15th):
            // a flag-bearing teleport target is
            // covered when every placed flag fired, every other target when
            // its cell key is visited.
            IReadOnlyList<(int Floor, int X, int Y)> targets = WalkTour.CollectTargets(tourRunner.Dungeon);
            Checks.Equal(15, targets.Count, "full tour: the tour collects 15 targets");
            int uncovered = 0;
            foreach ((int floor, int x, int y) in targets)
            {
                bool covered;
                if (IsFlagBearingTeleportTarget(tourRunner.Dungeon, (floor, x, y)))
                {
                    covered = tourRunner.Dungeon.Flags
                        .Where(p => p.Floor == floor && p.X == x && p.Y == y)
                        .All(p => tourRunner.State.Flags.Contains(p.Name, StringComparer.Ordinal));
                }
                else
                {
                    covered = tourRunner.State.Visited.Contains(DungeonCells.CellKey(floor, x, y));
                }

                if (!covered)
                {
                    uncovered++;
                }
            }

            Checks.Equal(0, uncovered, "full tour: every target is covered");

            // The probe-pinned state totals (post-T2.2 — the barkeep chest
            // adds a 3rd target/chest/flag; fire order per the probe:
            // slain_crypt_warden, barkeeps_lost_locket, opened_crypt_vault).
            Checks.Equal(357, tourRunner.State.StepsTaken, "full tour: StepsTaken is 357");
            Checks.Equal(3, tourRunner.State.OpenedChests.Count, "full tour: OpenedChests holds 3");
            Checks.Equal(2, tourRunner.State.UnlockedDoors.Count, "full tour: UnlockedDoors holds 2");
            Checks.Equal(3, tourRunner.State.ClearedCells.Count, "full tour: ClearedCells holds 3");
            Checks.Equal(3, tourRunner.State.Flags.Count, "full tour: exactly three flags fired");
            Checks.True(tourRunner.State.Flags.Contains("slain_crypt_warden")
                    && tourRunner.State.Flags.Contains("barkeeps_lost_locket")
                    && tourRunner.State.Flags.Contains("opened_crypt_vault"),
                "full tour: the fired flags are slain_crypt_warden + barkeeps_lost_locket + opened_crypt_vault");
            Checks.True(tourRunner.State.Flags.OrderBy(f => f, StringComparer.Ordinal)
                    .SequenceEqual(new[] { "barkeeps_lost_locket", "opened_crypt_vault", "slain_crypt_warden" }),
                "full tour: the fired flags set-equal {slain_crypt_warden, barkeeps_lost_locket, opened_crypt_vault}");
            Checks.Equal(1, tourRunner.FloorIndex, "full tour: the run ends on floor 1");
            Checks.Equal((6, 17), tourRunner.Position, "full tour: the run ends at (6,17) — the last warp's arrival");

            // The probe-pinned transcript counts (the in-memory lines carry
            // no paths/timestamps, so they are byte-stable across roots).
            Checks.Equal(3, CountEventLines(transcript, TileEventKind.ChestOpened),
                "full tour: the transcript holds 3 ChestOpened lines");
            Checks.Equal(3, CountEventLines(transcript, TileEventKind.MonsterMarker),
                "full tour: the transcript holds 3 MonsterMarker lines");
            Checks.Equal(3, CountEventLines(transcript, TileEventKind.SimulatedVictory),
                "full tour: the transcript holds 3 SimulatedVictory lines");
            Checks.Equal(3, CountEventLines(transcript, TileEventKind.ExitReached),
                "full tour: the transcript holds 3 ExitReached lines");
            Checks.Equal(2, CountEventLines(transcript, TileEventKind.DoorLocked),
                "full tour: the transcript holds 2 DoorLocked lines");
            Checks.Equal(2, CountEventLines(transcript, TileEventKind.DoorUnlocked),
                "full tour: the transcript holds 2 DoorUnlocked lines");
            Checks.Equal(2, CountEventLines(transcript, TileEventKind.Teleported),
                "full tour: the transcript holds 2 Teleported lines");
            Checks.Equal(3, CountEventLines(transcript, TileEventKind.FlagSet),
                "full tour: the transcript holds 3 FlagSet lines");
            Checks.Equal(3, CountEventLines(transcript, TileEventKind.FloorChanged),
                "full tour: the transcript holds 3 FloorChanged lines");
            Checks.True(transcript.Any(l => l.Contains("FloorChanged — floor 0 -> floor 1", StringComparison.Ordinal)),
                "full tour: the transcript carries the \"floor 0 -> floor 1\" transition");
            Checks.True(transcript.Any(l => l.Contains("FloorChanged — floor 1 -> floor 2", StringComparison.Ordinal)),
                "full tour: the transcript carries the \"floor 1 -> floor 2\" transition");

            // The chest display names resolve through ItemCatalog (D6) —
            // never hardcoded (three chests post-T2.2: the two generator
            // chests + the barkeep's bound chest at floor 1 (11,0)). The
            // floor-1 generator chest now draws from the M14 D14-5 merged
            // pool (ItemPool ++ band gear ladder), so its pin widened to a
            // gear piece — the owner-approved deviation (the draw ORDER is
            // unchanged; only the picked value moved).
            Checks.Equal("Wooden Shield", ResolveChestItemName(dungeon, 1, 13, 9),
                "full tour: floor 1's chest resolves to \"Wooden Shield\"");
            Checks.Equal("Bone Dust", ResolveChestItemName(dungeon, 2, 22, 6),
                "full tour: floor 2's chest resolves to \"Bone Dust\"");
            Checks.Equal("Minor Healing Herb", ResolveChestItemName(dungeon, 1, 11, 0),
                "full tour: the barkeep chest (floor 1 (11,0)) resolves to \"Minor Healing Herb\"");
            string floor1ChestName = ResolveChestItemName(dungeon, 1, 13, 9);
            string boneDustName = ResolveChestItemName(dungeon, 2, 22, 6);
            string barkeepChestName = ResolveChestItemName(dungeon, 1, 11, 0);
            Checks.True(transcript.Any(l => l.Contains($": ChestOpened — {floor1ChestName}", StringComparison.Ordinal)),
                "full tour: a ChestOpened line carries floor 1's chest display name");
            Checks.True(transcript.Any(l => l.Contains($": ChestOpened — {boneDustName}", StringComparison.Ordinal)),
                "full tour: a ChestOpened line carries floor 2's chest display name");
            Checks.True(transcript.Any(l => l.Contains($": ChestOpened — {barkeepChestName}", StringComparison.Ordinal)),
                "full tour: a ChestOpened line carries the barkeep chest's display name");
        }
        finally
        {
            CleanupTempRoot(fx.Root);
        }
    }

    // ---- Scenario 3: tile events fire once with the pinned details (card item 3) ----

    /// <summary>
    /// Item 3 — tile events on the seeded campaign (4242), each scenario
    /// run from a positioned runner (the tile coordinates are the
    /// probe-pinned ones): the chest floor 1 (13,9) opens exactly once with
    /// the ItemCatalog display name and NO flag ((13,9) carries no placement
    /// — the campaign's only chest-purpose placement, the T2.2 barkeep's,
    /// sits at floor 1 (11,0); the teleport pair stays the flag-fire path),
    /// the re-step stays silent; the teleport floor-1 pad (6,17) fires its
    /// teleport flag and warps to the seeded partner (2,23,12) — exactly
    /// [FlagSet, Teleported] in that order, facing preserved through the
    /// warp — and the partner side fires opened_crypt_vault on the way back;
    /// a pre-fired runner re-steps warp WITHOUT re-firing the flag; the
    /// monster floor 0 (13,14) emits the pinned MonsterMarker once,
    /// SimulateVictory clears it (SimulatedVictory, no flag), the re-step
    /// stays silent and the re-call returns false; the exit floor 0 (1,21)
    /// emits ExitReached — re-stepping re-fires (no once-only state).
    /// </summary>
    private static void TileEventsFireOnceWithPinnedDetails()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            DungeonFile dungeon = fx.Repo.ReadDungeon(fx.CampaignId, fx.TravelableDungeonId);
            string chalkName = ResolveChestItemName(dungeon, 1, 13, 9);

            // ---- Chest floor 1 (13,9): opens once, no flag, re-step silent ----
            {
                var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 1,
                    X = 14, // the probe-pinned approach cell (14,9), moving West onto the chest
                    Y = 9,
                });
                runner.DrainEvents();

                StepResult result = runner.Move(Direction.West);
                Checks.Equal(StepResult.Moved, result, "chest: stepping onto floor 1's 'C' (13,9) moves");
                IReadOnlyList<TileEvent> events = runner.DrainEvents();
                Checks.Equal(1, events.Count, "chest: the opening emits exactly one event");
                Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.ChestOpened
                        && events[0].Detail == chalkName,
                    $"chest: the single event is ChestOpened with the display name \"{chalkName}\"");
                Checks.True(runner.State.OpenedChests.Contains(DungeonCells.CellKey(1, 13, 9)),
                    "chest: the cell key joins OpenedChests");
                Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(1, 13, 9)),
                    "chest: the cell key joins Visited");
                Checks.Equal(0, events.Count(e => e.Kind == TileEventKind.FlagSet),
                    "chest: NO flag fires ((13,9) carries no placement — the barkeep's "
                    + "chest-purpose placement sits at (11,0))");

                // Re-step: off and back on — silent (D6: an opened chest never re-fires).
                StepResult off = runner.Move(Direction.East);
                Checks.Equal(StepResult.Moved, off, "chest re-step: stepping off the chest moves");
                runner.DrainEvents();
                StepResult back = runner.Move(Direction.West);
                Checks.Equal(StepResult.Moved, back, "chest re-step: stepping back onto the chest moves");
                Checks.Equal(0, runner.DrainEvents().Count,
                    "chest re-step: the re-step is silent (no ChestOpened, no FlagSet)");
                Checks.Equal(1, runner.State.OpenedChests.Count,
                    "chest re-step: OpenedChests still holds exactly one entry");
            }

            // ---- Teleport floor 1 (6,17) ↔ floor 2 (23,12): flag + warp, both sides ----
            {
                var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 1,
                    X = 6, // the probe-pinned approach cell (6,16), moving South onto the pad
                    Y = 16,
                    Facing = (int)Direction.West,
                });
                runner.DrainEvents();
                int stepsBefore = runner.State.StepsTaken;

                StepResult result = runner.Move(Direction.South);
                Checks.Equal(StepResult.Moved, result, "teleport: stepping onto floor 1's 'T' (6,17) moves");
                IReadOnlyList<TileEvent> events = runner.DrainEvents();
                Checks.Equal(2, events.Count, "teleport: the pad step emits exactly two events");
                Checks.True(events.Count == 2
                        && events[0].Kind == TileEventKind.FlagSet && events[0].Detail == "slain_crypt_warden"
                        && events[1].Kind == TileEventKind.Teleported
                        && events[1].Detail == "teleport 1:6,17 -> 2:23,12",
                    "teleport: the events are [FlagSet slain_crypt_warden, Teleported \"teleport 1:6,17 -> 2:23,12\"] "
                    + "in that order (the flag fires on the SOURCE cell, before the warp)");
                Checks.Equal(2, runner.FloorIndex, "teleport: the warp lands on floor 2");
                Checks.Equal((23, 12), runner.Position, "teleport: the warp lands on the seeded partner (23,12)");
                Checks.Equal(Direction.South, runner.Facing,
                    "teleport: facing preserved — the move set it and the warp never touches it");
                Checks.Equal(stepsBefore + 1, runner.State.StepsTaken,
                    "teleport: StepsTaken incremented once (the warp counts no extra step)");
                Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(1, 6, 17)),
                    "teleport: the source pad cell key joins Visited");
                Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(2, 23, 12)),
                    "teleport: the partner cell key joins Visited");
                Checks.True(runner.State.Flags.Contains("slain_crypt_warden"),
                    "teleport: slain_crypt_warden fired");

                // The partner side: step off the floor-2 pad, step back on —
                // opened_crypt_vault fires + the warp back to floor 1.
                StepResult off = runner.Move(Direction.North);
                Checks.Equal(StepResult.Moved, off, "teleport partner: stepping off the floor-2 pad moves");
                runner.DrainEvents();
                StepResult back = runner.Move(Direction.South);
                Checks.Equal(StepResult.Moved, back, "teleport partner: stepping back onto the floor-2 pad moves");
                IReadOnlyList<TileEvent> backEvents = runner.DrainEvents();
                Checks.Equal(2, backEvents.Count, "teleport partner: the pad step emits exactly two events");
                Checks.True(backEvents.Count == 2
                        && backEvents[0].Kind == TileEventKind.FlagSet
                        && backEvents[0].Detail == "opened_crypt_vault"
                        && backEvents[1].Kind == TileEventKind.Teleported
                        && backEvents[1].Detail == "teleport 2:23,12 -> 1:6,17",
                    "teleport partner: the events are [FlagSet opened_crypt_vault, Teleported \"teleport 2:23,12 -> 1:6,17\"]");
                Checks.Equal(1, runner.FloorIndex, "teleport partner: the warp lands back on floor 1");
                Checks.Equal((6, 17), runner.Position, "teleport partner: the warp lands on the floor-1 pad");
                Checks.Equal(2, runner.State.Flags.Count, "teleport partner: both teleport flags fired");
            }

            // ---- Pre-fired re-step: the warp still fires, the flag does NOT re-fire ----
            {
                var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 1,
                    X = 6,
                    Y = 16,
                    Facing = (int)Direction.West,
                    Flags = ["slain_crypt_warden"],
                });
                runner.DrainEvents();

                StepResult result = runner.Move(Direction.South);
                Checks.Equal(StepResult.Moved, result, "pre-fired: stepping onto the pad moves");
                IReadOnlyList<TileEvent> events = runner.DrainEvents();
                Checks.Equal(1, events.Count, "pre-fired: only the warp event fires");
                Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.Teleported
                        && events[0].Detail == "teleport 1:6,17 -> 2:23,12",
                    "pre-fired: the Teleported event fires (the warp is not once-only)");
                Checks.Equal(2, runner.FloorIndex, "pre-fired: the warp still lands on floor 2");
                Checks.True(runner.State.Flags.SequenceEqual(new[] { "slain_crypt_warden" }),
                    "pre-fired: no FlagSet re-fires — Flags stay exactly the pre-set list "
                    + "(the warp arrival on the partner cell fires nothing)");
            }

            // ---- Monster floor 0 (13,14): marker once, victory clears, re-step silent ----
            {
                var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 0,
                    X = 14, // the probe-pinned approach cell (14,14), moving West onto the 'M'
                    Y = 14,
                });
                runner.DrainEvents();

                StepResult result = runner.Move(Direction.West);
                Checks.Equal(StepResult.Moved, result, "monster: stepping onto floor 0's 'M' (13,14) moves");
                IReadOnlyList<TileEvent> events = runner.DrainEvents();
                Checks.Equal(1, events.Count, "monster: the marker emits exactly one event");
                Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.MonsterMarker
                        && events[0].Detail == "party crypt_band0_skeletons — combat TBD — simulate victory",
                    "monster: the MonsterMarker carries the pinned party detail "
                    + "\"party crypt_band0_skeletons — combat TBD — simulate victory\"");
                Checks.Equal(0, runner.State.ClearedCells.Count,
                    "monster: the marker alone clears nothing (ClearedCells stays empty)");

                bool won = runner.SimulateVictory();
                Checks.True(won, "monster: SimulateVictory on the uncleared cell returns true");
                IReadOnlyList<TileEvent> winEvents = runner.DrainEvents();
                Checks.Equal(1, winEvents.Count, "monster: the victory emits exactly one event");
                Checks.True(winEvents.Count == 1 && winEvents[0].Kind == TileEventKind.SimulatedVictory
                        && winEvents[0].Detail == "simulated victory at 0:13,14",
                    "monster: the single event is SimulatedVictory \"simulated victory at 0:13,14\" "
                    + "(no flag — this dungeon carries no monster-purpose placement)");
                Checks.True(runner.State.ClearedCells.Contains(DungeonCells.CellKey(0, 13, 14)),
                    "monster: the cell key joins ClearedCells");

                // Re-step: off and back on — the cleared cell is silent.
                StepResult off = runner.Move(Direction.East);
                Checks.Equal(StepResult.Moved, off, "monster re-step: stepping off the cleared cell moves");
                runner.DrainEvents();
                StepResult back = runner.Move(Direction.West);
                Checks.Equal(StepResult.Moved, back, "monster re-step: stepping back onto the cleared cell moves");
                Checks.Equal(0, runner.DrainEvents().Count,
                    "monster re-step: the cleared cell re-fires nothing (D7 guard)");
                Checks.True(!runner.SimulateVictory(),
                    "monster re-step: SimulateVictory on the cleared cell returns false");
                Checks.Equal(0, runner.DrainEvents().Count,
                    "monster re-step: the failed re-call fires no event");
            }

            // ---- Exit floor 0 (1,21): ExitReached — re-stepping re-fires ----
            {
                var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 0,
                    X = 1, // the probe-pinned approach cell (1,20), moving South onto the 'X'
                    Y = 20,
                });
                runner.DrainEvents();

                StepResult result = runner.Move(Direction.South);
                Checks.Equal(StepResult.Moved, result, "exit: stepping onto floor 0's 'X' (1,21) moves");
                IReadOnlyList<TileEvent> events = runner.DrainEvents();
                Checks.Equal(1, events.Count, "exit: the reach emits exactly one event");
                Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.ExitReached
                        && events[0].Detail == "exit reached at 0:1,21",
                    "exit: the single event is ExitReached \"exit reached at 0:1,21\"");
                Checks.Equal(0, runner.State.Flags.Count, "exit: no flag fires");

                // Re-step: off and back on — ExitReached re-fires (no once-only state).
                StepResult off = runner.Move(Direction.North);
                Checks.Equal(StepResult.Moved, off, "exit re-step: stepping off the 'X' cell moves");
                runner.DrainEvents();
                StepResult back = runner.Move(Direction.South);
                Checks.Equal(StepResult.Moved, back, "exit re-step: stepping back onto the 'X' cell moves");
                IReadOnlyList<TileEvent> backEvents = runner.DrainEvents();
                Checks.Equal(1, backEvents.Count, "exit re-step: the re-step emits exactly one event");
                Checks.True(backEvents.Count == 1 && backEvents[0].Kind == TileEventKind.ExitReached
                        && backEvents[0].Detail == "exit reached at 0:1,21",
                    "exit re-step: re-stepping the 'X' cell re-fires ExitReached");
            }
        }
        finally
        {
            CleanupTempRoot(fx.Root);
        }
    }

    // ---- Scenario 4: save / load / resume + map immutability (card item 4) ----

    /// <summary>
    /// Item 4 — persistence on the seeded campaign (4242): the first
    /// <see cref="MidRunTargets"/> tour targets are walked, the state is
    /// saved, and a fresh <see cref="DungeonRunner.Load"/> resumes
    /// field-wise (position / facing / steps / every list) AND
    /// <see cref="DungeonStateIo"/>-identically; the continued tour skips
    /// nothing and grows the steps past the mid-run save; the state file
    /// parses through <see cref="DungeonStateIo.FromJson"/> and round-trips
    /// byte-identically; and the map file's bytes are unchanged after the
    /// full walk (§12.4 — runtime state lives alongside, never in the grid).
    /// </summary>
    private static void SaveLoadResumeAndMapImmutability()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            string mapPath = MapFilePath(fx.Root, fx.CampaignId, fx.TravelableDungeonId);
            byte[] mapBefore = File.ReadAllBytes(mapPath);

            var runner = DungeonRunner.Load(fx.Repo, fx.CampaignId, fx.TravelableDungeonId);

            // Walk the first MidRunTargets targets of the tour order.
            IReadOnlyList<(int Floor, int X, int Y)> targets = WalkTour.CollectTargets(runner.Dungeon);
            var midTranscript = new List<string>();
            int walked = 0;
            for (int i = 0; i < MidRunTargets; i++)
            {
                (int Floor, int X, int Y) target = targets[i];
                if (!IsTargetDone(runner, target, DungeonCells.CellKey(target.Floor, target.X, target.Y))
                    && WalkTarget(runner, target, midTranscript))
                {
                    walked++;
                }
            }

            Checks.Equal(MidRunTargets, walked, "mid-run: all three leading targets were walked");

            // Mid-run save, then a fresh Load resumes the run.
            DungeonState preSave = runner.State;
            runner.Save(fx.Repo, fx.CampaignId);

            var loaded = DungeonRunner.Load(fx.Repo, fx.CampaignId, fx.TravelableDungeonId);
            Checks.Equal(preSave.FloorIndex, loaded.State.FloorIndex, "resume: FloorIndex matches");
            Checks.Equal(preSave.X, loaded.State.X, "resume: X matches");
            Checks.Equal(preSave.Y, loaded.State.Y, "resume: Y matches");
            Checks.Equal(preSave.Facing, loaded.State.Facing, "resume: Facing matches");
            Checks.Equal(preSave.StepsTaken, loaded.State.StepsTaken, "resume: StepsTaken matches");
            Checks.True(preSave.Visited.SequenceEqual(loaded.State.Visited), "resume: Visited matches");
            Checks.True(preSave.OpenedChests.SequenceEqual(loaded.State.OpenedChests),
                "resume: OpenedChests matches");
            Checks.True(preSave.UnlockedDoors.SequenceEqual(loaded.State.UnlockedDoors),
                "resume: UnlockedDoors matches");
            Checks.True(preSave.ClearedCells.SequenceEqual(loaded.State.ClearedCells),
                "resume: ClearedCells matches");
            Checks.True(preSave.Flags.SequenceEqual(loaded.State.Flags), "resume: Flags matches");
            Checks.Equal(DungeonStateIo.ToJson(preSave), DungeonStateIo.ToJson(loaded.State),
                "resume: the rehydrated state serializes byte-identically");

            // The resumed runner finishes the tour — nothing skipped, steps grew.
            var transcript = new List<string>();
            int skips = WalkAllTargets(loaded, transcript);
            Checks.Equal(0, skips, "resume: the continued tour skips nothing");
            Checks.True(loaded.State.StepsTaken > preSave.StepsTaken,
                "resume: the continued tour grew StepsTaken past the mid-run save");

            loaded.Save(fx.Repo, fx.CampaignId);

            // The state file parses through DungeonStateIo and round-trips.
            string stateJson = File.ReadAllText(StateFilePath(fx.Root, fx.CampaignId, fx.TravelableDungeonId));
            DungeonState parsed = DungeonStateIo.FromJson(stateJson);
            Checks.Equal(DungeonStateIo.ToJson(loaded.State), DungeonStateIo.ToJson(parsed),
                "state file: FromJson → ToJson round-trips byte-identically");

            // §12.4 immutability: the map file was never touched.
            Checks.True(mapBefore.SequenceEqual(File.ReadAllBytes(mapPath)),
                "map immutability: the map file's bytes are unchanged after the full walk");
        }
        finally
        {
            CleanupTempRoot(fx.Root);
        }
    }

    // ---- Scenario 5: same seed + same policy → identical state + transcript ----

    /// <summary>
    /// Item 5 — determinism: two independent fixtures over the SAME campaign
    /// seed (4242) and the SAME greedy-walk policy produce byte-identical
    /// event transcripts, byte-identical state serializations, identical
    /// spot fields (FloorIndex / Position / Facing / StepsTaken) and
    /// byte-identical map files across the two roots (the transcript lines
    /// carry no paths/timestamps, so the diff is root-independent).
    /// </summary>
    private static void DeterminismSameSeedSamePolicy()
    {
        Fixture fxA = CreateFixture(WalkSeed);
        Fixture fxB = CreateFixture(WalkSeed);
        try
        {
            var runnerA = DungeonRunner.Load(fxA.Repo, fxA.CampaignId, fxA.TravelableDungeonId);
            var runnerB = DungeonRunner.Load(fxB.Repo, fxB.CampaignId, fxB.TravelableDungeonId);

            var transcriptA = new List<string>();
            var transcriptB = new List<string>();
            int skipsA = WalkAllTargets(runnerA, transcriptA);
            int skipsB = WalkAllTargets(runnerB, transcriptB);

            Checks.Equal(0, skipsA, "determinism: run A skips nothing");
            Checks.Equal(0, skipsB, "determinism: run B skips nothing");
            Checks.True(transcriptA.SequenceEqual(transcriptB),
                "determinism: the two runs' event transcripts are identical");
            Checks.Equal(DungeonStateIo.ToJson(runnerA.State), DungeonStateIo.ToJson(runnerB.State),
                "determinism: the two runs' states serialize identically");
            Checks.Equal(runnerA.FloorIndex, runnerB.FloorIndex, "determinism: FloorIndex matches");
            Checks.Equal(runnerA.Position, runnerB.Position, "determinism: Position matches");
            Checks.Equal(runnerA.Facing, runnerB.Facing, "determinism: Facing matches");
            Checks.Equal(runnerA.State.StepsTaken, runnerB.State.StepsTaken,
                "determinism: StepsTaken matches");
            Checks.True(File.ReadAllBytes(MapFilePath(fxA.Root, fxA.CampaignId, fxA.TravelableDungeonId))
                    .SequenceEqual(File.ReadAllBytes(MapFilePath(fxB.Root, fxB.CampaignId, fxB.TravelableDungeonId))),
                "determinism: the two roots' map files are byte-identical");
        }
        finally
        {
            CleanupTempRoot(fxA.Root);
            CleanupTempRoot(fxB.Root);
        }
    }

    // ---- Scenario 6: the D8 travelable rule (card item 6) ----

    /// <summary>
    /// Item 6 — the travelable rule (D8, refined per M4 T2.1/T2.2 — D2;
    /// re-pinned per M9 — D-M9-1: <see cref="QuestOps.IsTravelable"/>,
    /// WalkCommand.SelectTravelableDungeon ported) over both seeded
    /// campaigns: the quest rows echo the arc — the STORY entries with the
    /// D10 rule (quest 0 visible + active, the rest invisible + hidden) and
    /// the 3 posted side entries visible + hidden (D1 — T2.2/D9); the index
    /// carries the story entries (echoing the arc's story quests in order) +
    /// the 2 inline side dungeons (the barkeep def reuses quest 1's file —
    /// no new entry), every entry "accessible". The M9 travelable set is
    /// [quest 1's dungeon] ONLY — the posted side quests lock their inline
    /// dungeons until accepted (the M9 posted lock — D2 superseded,
    /// owner-approved deviation) and the invisible story quests still
    /// exclude theirs; the first pick (index order) is quest 1's dungeon =
    /// the fixture's pick. Seed 4242 → [dg_crypt_01]; seed 5153 →
    /// [dg_crypt_01] (its story quests already consume dg_ember_05/
    /// dg_frost_04 — the D6 index growth shifts the side ids). M8
    /// story/dialogue depth: the middle-chapter theme progression reshaped
    /// the story-quest themes, so the side ids moved to the new per-theme
    /// maxima (probe values).
    /// </summary>
    private static void TravelableRuleExcludesHiddenQuestDungeons()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            WorldState world = fx.Repo.ReadWorld(fx.CampaignId);
            int storyCount = fx.Arc.Quests.Count(q => q.Kind == "story");

            // The quest rows echo the arc: story quest 0 visible + active,
            // the story rest invisible + hidden (D10); the 3 side entries
            // posted visible + hidden (D1 — T2.2/D9).
            Checks.Equal(fx.Arc.Quests.Count, world.Quests.Count,
                "the world echoes every arc quest");
            for (int k = 0; k < world.Quests.Count; k++)
            {
                QuestEntry quest = world.Quests[k];
                Checks.Equal(fx.Arc.Quests[k].Id, quest.Id,
                    $"quest {k}: the world row echoes the arc quest id");
                Checks.Equal(fx.Arc.Quests[k].Dungeon, quest.Dungeon,
                    $"quest {k}: the world row echoes the arc quest dungeon");
                if (fx.Arc.Quests[k].Kind == "story")
                {
                    Checks.True(k == 0 ? quest.Visible : !quest.Visible,
                        $"story quest {k}: visible iff quest 0 (D10)");
                    Checks.Equal(k == 0 ? "active" : "hidden", quest.Status,
                        $"story quest {k}: status active iff quest 0 (D10)");
                }
                else
                {
                    Checks.True(quest.Visible, $"side quest {k} is visible (posted — D1)");
                    Checks.Equal("hidden", quest.Status, $"side quest {k} is hidden (posted — D1)");
                }
            }

            // The index: the story entries (one per story quest, arc order)
            // + the 2 inline side dungeons (T2.2/D9 — the barkeep def reuses
            // quest 1's file, no new entry); every entry "accessible".
            Checks.Equal(storyCount + 2, world.Dungeons.Count,
                "the index carries the story dungeons + the 2 inline side dungeons");
            for (int k = 0; k < storyCount; k++)
            {
                DungeonIndexEntry entry = world.Dungeons[k];
                Checks.Equal("accessible", entry.Status, $"index {k} is accessible");
                Checks.Equal(fx.Arc.Quests[k].Dungeon, entry.Id,
                    $"index {k} is the story quest {k}'s dungeon");
            }
            for (int k = storyCount; k < world.Dungeons.Count; k++)
            {
                Checks.Equal("accessible", world.Dungeons[k].Status,
                    $"index {k} (side) is accessible");
            }

            // The refined rule picks the first admitting entry — quest 1's
            // dungeon (index order).
            string? travelable = SelectTravelableDungeon(world);
            Checks.Equal("dg_crypt_01", travelable, "the travelable dungeon is dg_crypt_01");
            Checks.Equal(fx.Arc.Quests[0].Dungeon, travelable,
                "the travelable dungeon is the arc quest 0's dungeon");
            Checks.Equal(fx.TravelableDungeonId, travelable,
                "the fixture's travelable id matches the rule");

            // The M9 travelable set (probe-pinned — D-M9-1): the posted side
            // quests lock their inline dungeons until accepted; quest 1's
            // dungeon is the ONLY entry on a fresh campaign.
            var refined = new List<string>();
            foreach (DungeonIndexEntry entry in world.Dungeons)
            {
                if (QuestOps.IsTravelable(world, entry.Id))
                {
                    refined.Add(entry.Id);
                }
            }
            Checks.True(refined.SequenceEqual(new[] { "dg_crypt_01" }),
                "the M9 travelable set is [dg_crypt_01] "
                + "(posted side quests lock their inline dungeons — D-M9-1)");

            // The story entries past quest 0 stay excluded by their invisible
            // referencing quests; the side dungeon entries are LOCKED by
            // their posted quests (M9 — D-M9-1) — the LEGACY two-field rule
            // locked them too (the same outcome for the inline side entries;
            // the refined-vs-legacy divergence now lives on quest 1's shared
            // file: legacy locks it via the posted barkeep, M9 keeps it
            // travelable via the story-gate escape).
            for (int k = 1; k < storyCount; k++)
            {
                DungeonIndexEntry entry = world.Dungeons[k];
                bool blockedByInvisibleQuest = world.Quests.Any(q =>
                    string.Equals(q.Dungeon, entry.Id, StringComparison.Ordinal) && !q.Visible);
                Checks.True(blockedByInvisibleQuest,
                    $"index {entry.Id} is excluded by an invisible quest referencing it");
            }
            for (int k = storyCount; k < world.Dungeons.Count; k++)
            {
                DungeonIndexEntry entry = world.Dungeons[k];
                Checks.True(!QuestOps.IsTravelable(world, entry.Id),
                    $"index {entry.Id} (side) is locked by its posted quest (M9 — D-M9-1)");
                bool legacyWouldBlock = world.Quests.Any(q =>
                    string.Equals(q.Dungeon, entry.Id, StringComparison.Ordinal)
                    && (!q.Visible || string.Equals(q.Status, "hidden", StringComparison.Ordinal)));
                Checks.True(legacyWouldBlock,
                    $"index {entry.Id} (side) is excluded by the legacy two-field rule too (both rules lock posted side dungeons)");
            }
        }
        finally
        {
            CleanupTempRoot(fx.Root);
        }

        // The secondary seed (5153): the same M9 rule picks its arc
        // quest 0's dungeon (the visible/active quest 1) first — and it is
        // the ONLY entry (its inline side dungeons are locked while posted;
        // the D6 index growth shifts their ids).
        Fixture fx2 = CreateFixture(OddLeftoverSeed);
        try
        {
            WorldState world = fx2.Repo.ReadWorld(fx2.CampaignId);
            string? travelable = SelectTravelableDungeon(world);
            Checks.Equal(fx2.Arc.Quests[0].Dungeon, travelable,
                "5153: the travelable dungeon is the arc quest 0's dungeon");
            Checks.Equal("dg_crypt_01", travelable, "5153: the travelable dungeon is dg_crypt_01");
            Checks.True(fx2.Arc.Quests[0].Visible,
                "5153: the arc quest 0 is visible — the rule's unblocked quest");
            Checks.Equal(fx2.TravelableDungeonId, travelable,
                "5153: the fixture's travelable id matches the rule");

            var refined = new List<string>();
            foreach (DungeonIndexEntry entry in world.Dungeons)
            {
                if (QuestOps.IsTravelable(world, entry.Id))
                {
                    refined.Add(entry.Id);
                }
            }
            Checks.True(refined.SequenceEqual(new[] { "dg_crypt_01" }),
                "5153: the M9 travelable set is [dg_crypt_01] (the posted side dungeons are locked — D-M9-1)");
        }
        finally
        {
            CleanupTempRoot(fx2.Root);
        }
    }

    // ---- Scenario 7: the D12 world.json flag merge (card item 7) ----

    /// <summary>
    /// Item 7 — the D12 merge on the seeded campaign (4242): after the full
    /// tour + <see cref="DungeonRunner.Save"/>, WalkCommand's merge snippet
    /// (ReadWorld → union the fired flags → WriteWorld) puts EVERY fired
    /// flag name into world.json (the two teleport flags + the barkeep chest
    /// flag, set-equality),
    /// leaves the quest rows and the dungeon index untouched, and a second
    /// merge is idempotent (the fresh world starts flagless — the factory
    /// writes an empty list, so the merge appends in State.Flags order).
    /// </summary>
    private static void WorldJsonFlagMergeIsUnionAndIdempotent()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            var runner = DungeonRunner.Load(fx.Repo, fx.CampaignId, fx.TravelableDungeonId);
            var transcript = new List<string>();
            int skips = WalkAllTargets(runner, transcript);
            Checks.Equal(0, skips, "merge: the full tour skips nothing");
            runner.Save(fx.Repo, fx.CampaignId);

            // The fresh world carries no flags (CampaignFactory clarification 7).
            WorldState before = fx.Repo.ReadWorld(fx.CampaignId);
            Checks.Equal(0, before.Flags.Count, "merge: the fresh world carries no flags");

            // D12 merge — WalkCommand's snippet verbatim: existing world
            // flags keep their order, new flags append in State.Flags order
            // (ordinal comparison) — idempotent.
            WorldState finalWorld = fx.Repo.ReadWorld(fx.CampaignId);
            var mergedFlags = new List<string>(finalWorld.Flags);
            foreach (string flag in runner.State.Flags)
            {
                if (!mergedFlags.Contains(flag, StringComparer.Ordinal))
                {
                    mergedFlags.Add(flag);
                }
            }

            fx.Repo.WriteWorld(fx.CampaignId, finalWorld with { Flags = mergedFlags });

            WorldState after = fx.Repo.ReadWorld(fx.CampaignId);
            Checks.True(after.Flags.Contains("slain_crypt_warden"),
                "merge: world.json carries slain_crypt_warden");
            Checks.True(after.Flags.Contains("barkeeps_lost_locket"),
                "merge: world.json carries barkeeps_lost_locket");
            Checks.True(after.Flags.Contains("opened_crypt_vault"),
                "merge: world.json carries opened_crypt_vault");
            Checks.Equal(3, after.Flags.Count,
                "merge: the merged world carries exactly the three fired flags");
            Checks.True(after.Flags.SequenceEqual(runner.State.Flags),
                "merge: the flags appended in State.Flags order (the world started empty)");
            Checks.True(after.Quests.SequenceEqual(before.Quests),
                "merge: the quest rows are unchanged");
            Checks.True(after.Dungeons.SequenceEqual(before.Dungeons),
                "merge: the dungeon index is unchanged");

            // Second merge — idempotent (nothing new to append).
            WorldState secondWorld = fx.Repo.ReadWorld(fx.CampaignId);
            var secondMerged = new List<string>(secondWorld.Flags);
            foreach (string flag in runner.State.Flags)
            {
                if (!secondMerged.Contains(flag, StringComparer.Ordinal))
                {
                    secondMerged.Add(flag);
                }
            }

            fx.Repo.WriteWorld(fx.CampaignId, secondWorld with { Flags = secondMerged });

            WorldState afterSecond = fx.Repo.ReadWorld(fx.CampaignId);
            Checks.True(afterSecond.Flags.SequenceEqual(after.Flags),
                "merge: the second merge is idempotent — the flags are unchanged");
            Checks.True(afterSecond.Quests.SequenceEqual(before.Quests),
                "merge: the second merge leaves the quest rows unchanged");
            Checks.True(afterSecond.Dungeons.SequenceEqual(before.Dungeons),
                "merge: the second merge leaves the dungeon index unchanged");
        }
        finally
        {
            CleanupTempRoot(fx.Root);
        }
    }

    // ---- Scenario 8: the odd-leftover teleport warps to the entrance (seed 5153) ----

    /// <summary>
    /// The secondary seed's campaign (5153 → campaign_00001421, a 2-floor
    /// crypt): its dungeon carries exactly ONE 'T' cell — (0,23,12) — so the
    /// D4 seeded pairing (reproduced) pairs the odd leftover with floor 0's
    /// first 'E' (0,11), DESTINATION-ONLY. Identity + every probe-pinned
    /// tile coordinate are checked; the file carries TWO flag placements
    /// (T2.2/D9 — the pad's recovered_chalice + the barkeep's chest flag
    /// bound onto this file at floor 1 (9,0)); the pad keeps
    /// recovered_chalice (teleport purpose, no party). Mechanics: the
    /// pad step fires the flag + warps to the entrance (exactly [FlagSet,
    /// Teleported], facing preserved, one step); stepping onto 'E' itself
    /// fires NOTHING (the entrance is destination-only); and the campaign's
    /// full tour walks cleanly (skips 0, floors {0,1}, the probe-pinned
    /// totals post-T2.2: chests 2, doors 2, cleared 3, Teleported 1, FlagSet 2,
    /// FloorChanged 1, ending at floor 1 (23,16)).
    /// </summary>
    private static void OddLeftoverTeleportWarpsToTheEntrance()
    {
        Fixture fx = CreateFixture(OddLeftoverSeed);
        try
        {
            DungeonFile dungeon = fx.Repo.ReadDungeon(fx.CampaignId, fx.TravelableDungeonId);

            // The probe-pinned identity (card seed 5153).
            Checks.Equal("campaign_00001421", fx.CampaignId, "the 5153 campaign id is campaign_00001421");
            Checks.Equal("dg_crypt_01", dungeon.Id, "the travelable dungeon is dg_crypt_01");
            Checks.Equal("The Forgotten Crypts", dungeon.Name, "the dungeon name is \"The Forgotten Crypts\"");
            Checks.Equal("crypt", dungeon.ThemeId, "the theme is crypt");
            Checks.Equal(3, dungeon.Level, "the level is 3 (StoryLevel(0))");
            Checks.Equal(2, dungeon.Floors.Count, "the dungeon has 2 floors");

            Grid floor0 = ParseFloor(dungeon, 0);
            Grid floor1 = ParseFloor(dungeon, 1);
            Checks.Equal(24, floor0.Width, "floor 0 is 24 wide");
            Checks.Equal(24, floor0.Height, "floor 0 is 24 tall");
            Checks.Equal(24, floor1.Width, "floor 1 is 24 wide");
            Checks.Equal(24, floor1.Height, "floor 1 is 24 tall");

            // The probe-pinned tile coordinates.
            Checks.Equal(TileCode.LockedDoor, floor0.Get(5, 21), "floor 0 'D' at (5,21)");
            Checks.Equal(TileCode.Chest, floor0.Get(6, 19), "floor 0 'C' at (6,19)");
            Checks.Equal(TileCode.StairsDown, floor0.Get(14, 13), "floor 0 'N' at (14,13)");
            Checks.Equal(TileCode.Teleport, floor0.Get(23, 12), "floor 0 'T' at (23,12)");
            Checks.Equal(TileCode.MonsterSpawn, floor0.Get(21, 7), "floor 0 'M' at (21,7)");
            Checks.Equal(TileCode.Entrance, floor0.Get(0, 11), "floor 0 'E' at (0,11)");
            Checks.Equal(TileCode.Exit, floor0.Get(15, 14), "floor 0 'X' at (15,14)");
            Checks.Equal(TileCode.LockedDoor, floor1.Get(23, 16), "floor 1 'D' at (23,16)");
            Checks.Equal(TileCode.StairsUp, floor1.Get(11, 21), "floor 1 'U' at (11,21)");
            Checks.Equal(TileCode.MonsterSpawn, floor1.Get(23, 7), "floor 1 'M' at (23,7)");
            Checks.Equal(TileCode.MonsterSpawn, floor1.Get(14, 15), "floor 1 'M' at (14,15)");
            Checks.Equal(TileCode.Exit, floor1.Get(14, 19), "floor 1 'X' at (14,19)");

            // ONE 'T' cell only — the odd leftover; floor 0's first 'E' is
            // the warp's destination.
            List<(int Floor, int X, int Y)> cells = CollectTeleportCells(dungeon);
            Checks.Equal(1, cells.Count, "the campaign carries exactly one 'T' cell");
            Checks.True(cells.Count == 1 && cells[0] == (0, 23, 12),
                "the single 'T' cell is (0,23,12)");
            (int x, int y)? entrance = FindFirstTile(floor0, TileCode.Entrance);
            Checks.True(entrance is not null && entrance.Value == (0, 11),
                "floor 0's first 'E' (row-major) is (0,11)");

            // The reproduced D4 pairing: the odd leftover ↔ the entrance —
            // destination-only (no 'E' key lands in the runner's lookup).
            var pairs = ReproduceD4Pairs(dungeon);
            Checks.Equal(1, pairs.Count, "the reproduced pairing has exactly one pair");
            Checks.True(pairs.Count == 1 && pairs[0] == ((0, 23, 12), (0, 0, 11)),
                "the pair is (0,23,12) <-> (0,0,11) — the leftover warps to the entrance");

            // The file carries TWO flag placements (T2.2/D9 — quest 1's pad
            // flag + the barkeep's chest flag bound onto this file); the pad
            // keeps its pinned identity, the barkeep placement is the
            // probe-pinned chest at floor 1 (9,0).
            Checks.Equal(2, dungeon.Flags.Count, "the campaign file carries exactly two flag placements");
            FlagPlacement pad = dungeon.Flags.First(p => p.Name == "recovered_chalice");
            Checks.Equal("recovered_chalice", pad.Name, "the pad flag is recovered_chalice");
            Checks.Equal("teleport", pad.Purpose, "the pad flag is teleport-purpose");
            Checks.Equal(0, pad.Floor, "the pad flag sits on floor 0");
            Checks.Equal(23, pad.X, "the pad flag sits at x 23");
            Checks.Equal(12, pad.Y, "the pad flag sits at y 12");
            Checks.True(pad.PartyId is null, "the pad flag carries no party id");
            FlagPlacement barkeep = dungeon.Flags.First(p => p.Name == "barkeeps_lost_locket");
            Checks.Equal("chest", barkeep.Purpose, "the barkeep flag is chest-purpose");
            Checks.Equal(1, barkeep.Floor, "the barkeep flag sits on floor 1");
            Checks.Equal(9, barkeep.X, "the barkeep flag sits at x 9");
            Checks.Equal(0, barkeep.Y, "the barkeep flag sits at y 0");
            Checks.True(barkeep.PartyId is null, "the barkeep flag carries no party id");

            // Mechanics: the pad step (approach (23,11), moving South,
            // facing West at rest) fires the flag + warps to the entrance.
            var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
            {
                FloorIndex = 0,
                X = 23,
                Y = 11,
                Facing = (int)Direction.West,
            });
            runner.DrainEvents();
            int stepsBefore = runner.State.StepsTaken;

            StepResult result = runner.Move(Direction.South);
            Checks.Equal(StepResult.Moved, result, "odd leftover: stepping onto the 'T' cell moves");
            IReadOnlyList<TileEvent> events = runner.DrainEvents();
            Checks.Equal(2, events.Count, "odd leftover: the pad step emits exactly two events");
            Checks.True(events.Count == 2
                    && events[0].Kind == TileEventKind.FlagSet && events[0].Detail == "recovered_chalice"
                    && events[1].Kind == TileEventKind.Teleported
                    && events[1].Detail == "teleport 0:23,12 -> 0:0,11",
                "odd leftover: the events are [FlagSet recovered_chalice, Teleported \"teleport 0:23,12 -> 0:0,11\"]");
            Checks.Equal(0, runner.FloorIndex, "odd leftover: the warp stays on floor 0");
            Checks.Equal((0, 11), runner.Position, "odd leftover: the warp lands on the entrance (0,11)");
            Checks.Equal(Direction.South, runner.Facing,
                "odd leftover: facing preserved — the move set it and the warp never touches it");
            Checks.Equal(stepsBefore + 1, runner.State.StepsTaken,
                "odd leftover: StepsTaken incremented once (the warp counts no extra step)");
            Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 23, 12)),
                "odd leftover: the pad cell key joins Visited");
            Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 0, 11)),
                "odd leftover: the entrance cell key is visited");
            Checks.True(runner.State.Flags.Contains("recovered_chalice"),
                "odd leftover: recovered_chalice fired");

            // E-inertness: stepping onto 'E' itself fires NOTHING — the
            // entrance is a warp DESTINATION only (D4).
            var entranceRunner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
            {
                FloorIndex = 0,
                X = 0, // the probe-pinned approach cell (0,12), moving North onto 'E'
                Y = 12,
            });
            entranceRunner.DrainEvents();
            int entranceSteps = entranceRunner.State.StepsTaken;

            StepResult ontoE = entranceRunner.Move(Direction.North);
            Checks.Equal(StepResult.Moved, ontoE, "E-inertness: stepping onto 'E' moves");
            Checks.Equal(0, entranceRunner.DrainEvents().Count,
                "E-inertness: stepping onto 'E' fires zero events (destination-only — D4)");
            Checks.Equal((0, 11), entranceRunner.Position, "E-inertness: the party stands on 'E'");
            Checks.Equal(entranceSteps + 1, entranceRunner.State.StepsTaken,
                "E-inertness: StepsTaken incremented once");
            Checks.Equal(0, entranceRunner.State.Flags.Count,
                "E-inertness: no flag fires on 'E'");

            // The campaign's full tour: a fresh Load walks cleanly.
            var tourRunner = DungeonRunner.Load(fx.Repo, fx.CampaignId, fx.TravelableDungeonId);
            var transcript = new List<string>();
            int skips = WalkAllTargets(tourRunner, transcript);
            Checks.Equal(0, skips, "5153 tour: no target was skipped");

            var visitedFloors = new SortedSet<int>();
            foreach (string key in tourRunner.State.Visited)
            {
                Checks.True(DungeonCells.TryParseCellKey(key, out int floor, out _, out _),
                    $"5153 tour: the visited cell key parses (got \"{key}\")");
                visitedFloors.Add(floor);
            }

            Checks.True(visitedFloors.SetEquals(new[] { 0, 1 }),
                "5153 tour: the visited floors are {0, 1}");
            Checks.Equal(2, tourRunner.State.OpenedChests.Count, "5153 tour: OpenedChests holds 2");
            Checks.Equal(2, tourRunner.State.UnlockedDoors.Count, "5153 tour: UnlockedDoors holds 2");
            Checks.Equal(3, tourRunner.State.ClearedCells.Count, "5153 tour: ClearedCells holds 3");
            Checks.True(tourRunner.State.Flags.SequenceEqual(new[] { "recovered_chalice", "barkeeps_lost_locket" }),
                "5153 tour: the fired flags are recovered_chalice then barkeeps_lost_locket (probe fire order)");
            Checks.Equal(1, CountEventLines(transcript, TileEventKind.Teleported),
                "5153 tour: the transcript holds 1 Teleported line");
            Checks.Equal(2, CountEventLines(transcript, TileEventKind.FlagSet),
                "5153 tour: the transcript holds 2 FlagSet lines");
            Checks.Equal(1, CountEventLines(transcript, TileEventKind.FloorChanged),
                "5153 tour: the transcript holds 1 FloorChanged line");
            Checks.Equal(1, tourRunner.FloorIndex, "5153 tour: the run ends on floor 1");
            Checks.Equal((23, 16), tourRunner.Position,
                "5153 tour: the run ends at (23,16) — the last door crossing");
        }
        finally
        {
            CleanupTempRoot(fx.Root);
        }
    }

    // ---- Scenario 9: the refined D8 travelable rule (M4 T2.1 — D2) ----

    /// <summary>
    /// M4 T2.1 — the refined D8 travelable rule (<see cref="QuestOps.IsTravelable"/>,
    /// D2: index status "accessible" AND NO referencing quest
    /// <c>!Visible</c>), RE-PINNED by M9 (D-M9-1 — a POSTED side quest
    /// (visible + hidden — D1's birth state; QuestEntry carries no Kind, so
    /// the visible+hidden state IS the posted-side echo per the D1
    /// invariant) now LOCKS the dungeon it targets UNLESS another quest
    /// referencing it is already unlocked) over the seeded campaign (4242),
    /// the rule the consumers share (WalkCommand.SelectTravelableDungeon +
    /// LabyrinthScene.BuildTravelableList): (a) a POSTED side quest
    /// referencing quest 1's dungeon does NOT lock it — quest 1's
    /// visible+active row is the unlocked reference (the M9 story-gate
    /// escape; the legacy two-field rule WOULD have locked it via the
    /// posted barkeep); (b) an invisible story-quest reference excludes the
    /// dungeon (the stub arc's natural quests 2..N state + a forced
    /// quest-1-invisible variant); (c) a non-accessible index entry excludes
    /// the dungeon even with every referencing quest visible; (d) the
    /// stub-arc default — quest 1's dungeon stays the M9 rule's first pick
    /// (= the fixture's pick — the fixture mirrors the shipped rule); the
    /// inline side dungeons are LOCKED while posted (the M9 flip) and
    /// accept-unlock — with the RECORDED DEVIATION chain: T2.1's "the
    /// refined first pick equals the legacy two-field pick" agreement NO
    /// LONGER HOLDS (the LEGACY first pick is NONE on both seeds — its
    /// "hidden" conjunct locks every side dungeon + quest 1's shared file —
    /// while the M9 rule picks dg_crypt_01 via the escape).
    /// </summary>
    private static void RefinedTravelableRulePostedSideQuestStaysTravelable()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            WorldState world = fx.Repo.ReadWorld(fx.CampaignId);
            string quest1Dungeon = fx.Arc.Quests[0].Dungeon; // dg_crypt_01 (seed 4242)

            // (d) The stub-arc default: quest 1 (visible + active) keeps its
            // dungeon travelable, the remaining STORY entries stay excluded
            // by their invisible referencing quests, the INLINE side
            // dungeons are LOCKED while their quests sit posted (the M9
            // flip — D-M9-1; the barkeep def bound onto quest 1's dungeon
            // does not lock it — the story-gate escape), and the M9 rule's
            // first pick is quest 1's dungeon (= the fixture's pick — the
            // fixture mirrors the shipped rule).
            Checks.True(QuestOps.IsTravelable(world, quest1Dungeon),
                "stub arc: quest 1's dungeon is travelable (the visible+active quest 1)");
            int storyCount = fx.Arc.Quests.Count(q => q.Kind == "story");
            for (int k = 1; k < storyCount; k++)
            {
                string otherDungeon = fx.Arc.Quests[k].Dungeon;
                Checks.True(!QuestOps.IsTravelable(world, otherDungeon),
                    $"stub arc: story quest {k}'s dungeon ({otherDungeon}) is excluded by its invisible quest");
            }
            foreach (Quest sideQuest in fx.Arc.Quests.Where(q => q.Kind == "side"))
            {
                if (sideQuest.Dungeon == quest1Dungeon)
                {
                    Checks.True(QuestOps.IsTravelable(world, sideQuest.Dungeon),
                        $"stub arc: the posted barkeep does not lock quest 1's dungeon (the M9 story-gate escape)");
                }
                else
                {
                    Checks.True(!QuestOps.IsTravelable(world, sideQuest.Dungeon),
                        $"stub arc: side quest '{sideQuest.Id}'s dungeon ({sideQuest.Dungeon}) is locked while posted (M9 — D-M9-1)");
                }
            }

            // The M9 beat: accepting an inline side quest (hidden → active)
            // unlocks its dungeon (the request-board unlock).
            WorldState afterAccept = world;
            foreach (Quest sideQuest in fx.Arc.Quests.Where(q => q.Kind == "side" && q.Dungeon != quest1Dungeon))
            {
                afterAccept = QuestOps.AcceptQuest(afterAccept, sideQuest.Id);
                Checks.True(QuestOps.IsTravelable(afterAccept, sideQuest.Dungeon),
                    $"stub arc: accepting '{sideQuest.Id}' unlocks '{sideQuest.Dungeon}' (M9)");
            }

            string? refinedFirstPick = null;
            foreach (DungeonIndexEntry entry in world.Dungeons)
            {
                if (QuestOps.IsTravelable(world, entry.Id))
                {
                    refinedFirstPick = entry.Id;
                    break;
                }
            }

            Checks.Equal("dg_crypt_01", refinedFirstPick,
                "stub arc: the refined rule's first pick is dg_crypt_01 (quest 1's dungeon — index order)");
            Checks.Equal(fx.TravelableDungeonId, refinedFirstPick,
                "stub arc: the fixture's pick IS the refined rule's first pick (the fixture mirrors the shipped rule)");

            // DEVIATION chain (recorded): T2.1 pinned that the refined
            // first pick EQUALS the legacy two-field pick on the stub arc.
            // T2.2's posted side quests flipped that — the legacy "hidden"
            // conjunct locks every entry a side quest references (quest 1's
            // shared file included), so the LEGACY first pick is NONE (both
            // seeds, probe fact) while the refined rule picks dg_crypt_01
            // first. M9 (D-M9-1) keeps the divergence: the legacy rule still
            // finds NONE (its conjunct locks the posted inline side
            // dungeons AND quest 1's shared file via the barkeep), while
            // the M9 rule picks dg_crypt_01 via the story-gate escape.
            Checks.True(SelectTravelableDungeonLegacyTwoField(world) is null,
                "stub arc: the LEGACY two-field first pick is NONE once the posted side quests exist (the recorded T2.2 deviation, still true under M9)");

            // (a) The M9 story-gate escape: a POSTED side quest (visible +
            // hidden) on quest 1's dungeon does NOT lock it — quest 1's
            // visible+active row is the unlocked reference (the escape; the
            // posted lock applies only when NO other reference is unlocked).
            // The legacy two-field rule WOULD have locked it (its "hidden"
            // conjunct, no escape) — and with every other entry excluded by
            // invisible quests, the old rule would find ZERO travelable
            // dungeons on the campaign (D2's rationale).
            WorldState posted = world with
            {
                Quests = [.. world.Quests, new QuestEntry("q_posted_side_probe", "hidden", true, quest1Dungeon)],
            };
            Checks.True(QuestOps.IsTravelable(posted, quest1Dungeon),
                "posted side quest: quest 1's dungeon STAYS travelable (the M9 story-gate escape — another reference is unlocked)");
            bool legacyRuleWouldBlock = posted.Quests.Any(q =>
                string.Equals(q.Dungeon, quest1Dungeon, StringComparison.Ordinal)
                && (!q.Visible || string.Equals(q.Status, "hidden", StringComparison.Ordinal)));
            Checks.True(legacyRuleWouldBlock,
                "posted side quest: the legacy two-field rule WOULD have locked the dungeon (D2 dropped the hidden conjunct)");
            Checks.True(SelectTravelableDungeonLegacyTwoField(posted) is null,
                "posted side quest: under the LEGACY two-field rule the fixture would find NO travelable dungeon (D2's rationale)");

            // (b) An invisible story-quest reference excludes the dungeon —
            // the stub arc's natural state (quests 2..N, asserted in (d))
            // plus the forced variant: quest 1's row flipped invisible.
            var rows = new List<QuestEntry>(world.Quests);
            rows[0] = rows[0] with { Visible = false };
            WorldState invisibleQuest1 = world with { Quests = rows };
            Checks.True(!QuestOps.IsTravelable(invisibleQuest1, quest1Dungeon),
                "invisible story quest: quest 1's dungeon is excluded once its quest row is invisible");

            // (c) A non-accessible index entry excludes the dungeon even
            // with every referencing quest visible. "accessible" is the only
            // status the factory writes (the generator assembles every entry
            // with it), so the sentinel stands in for any future
            // non-accessible status — the rule keys on != "accessible" only.
            var entries = new List<DungeonIndexEntry>(world.Dungeons);
            entries[0] = entries[0] with { Status = "locked" };
            WorldState notAccessible = world with { Dungeons = entries };
            Checks.True(!QuestOps.IsTravelable(notAccessible, quest1Dungeon),
                "non-accessible: a non-accessible index entry excludes the dungeon even with every referencing quest visible");
        }
        finally
        {
            CleanupTempRoot(fx.Root);
        }
    }

    // ---- Fixture plumbing (temp roots, campaign creation, file paths) ----

    /// <summary>
    /// A Guid-named temp-root path (NOT created — <see cref="CreateFixture"/>
    /// creates it through the repository). The suite uses its OWN prefix so
    /// its roots never collide with the other suites' — the card's
    /// headless-only pin: never the real XDG dir, the repo dir or any shared
    /// fixture root.
    /// </summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "llm-rpg-poc2walk-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists (the suite never leaks roots).</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// One seeded-campaign fixture: the temp root, its repository, the
    /// campaign id, the full generated arc and the D8-selected travelable
    /// dungeon id (the M9 rule's first pick — M4 T2.1/T2.2, re-pinned by
    /// M9/D-M9-1).
    /// </summary>
    /// <param name="Root">The Guid-named temp root under <see cref="Path.GetTempPath"/>.</param>
    /// <param name="Repo">The repository writing into <see cref="Root"/>.</param>
    /// <param name="CampaignId">The campaign id (<c>campaign_&lt;seed:x8&gt;</c>).</param>
    /// <param name="Arc">The full generated story arc (the factory's stub arc — side quests included, T2.2).</param>
    /// <param name="TravelableDungeonId">The D8-selected travelable dungeon id (M9 rule, index order).</param>
    private sealed record Fixture(
        string Root,
        SaveRepository Repo,
        string CampaignId,
        StoryArcFile Arc,
        string TravelableDungeonId);

    /// <summary>
    /// Creates one fixture: a Guid-named temp root under
    /// <see cref="Path.GetTempPath"/> (prefix <c>llm-rpg-poc2walk-</c>), a
    /// fresh campaign through <see cref="CampaignFactory"/> (stub arc —
    /// <c>arc: null</c>; the campaign id is <c>campaign_&lt;seed:x8&gt;</c>)
    /// and the D8 travelable dungeon selection (the M9 rule —
    /// <see cref="QuestOps.IsTravelable"/>, first index-order pick; on a
    /// fresh campaign quest 1's dungeon is the ONLY entry — the posted side
    /// quests lock their inline dungeons, M9/D-M9-1). A failed creation
    /// cleans the root up before rethrowing.
    /// </summary>
    private static Fixture CreateFixture(long seed)
    {
        string root = NewTempRoot();
        try
        {
            var repo = new SaveRepository(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, seed, repo, null));
            WorldState world = repo.ReadWorld(summary.Id);
            string travelable = SelectTravelableDungeon(world)
                ?? throw new InvalidOperationException(
                    $"seed {seed}: no travelable dungeon — every accessible index entry is "
                    + "referenced by an invisible quest (the refined D2 rule).");
            return new Fixture(root, repo, summary.Id, summary.Arc, travelable);
        }
        catch
        {
            CleanupTempRoot(root);
            throw;
        }
    }

    /// <summary>
    /// The A.5 map-file path under <paramref name="root"/> for
    /// <paramref name="dungeonId"/> of <paramref name="campaignId"/> (the
    /// documented save layout the repository writes to — raw-byte comparison
    /// convenience for the §12.4 immutability check).
    /// </summary>
    private static string MapFilePath(string root, string campaignId, string dungeonId) =>
        Path.Combine(root, "campaigns", campaignId, "dungeons", $"{dungeonId}.json");

    /// <summary>
    /// The A.5 state-file path under <paramref name="root"/> for
    /// <paramref name="dungeonId"/> of <paramref name="campaignId"/> (the D1
    /// runtime file, stored alongside — never inside — the map file).
    /// </summary>
    private static string StateFilePath(string root, string campaignId, string dungeonId) =>
        Path.Combine(root, "campaigns", campaignId, "dungeons", $"{dungeonId}.state.json");

    /// <summary>
    /// Parses floor <paramref name="floor"/>'s tile rows into a grid (the
    /// suite's scan surface — the same parse the runner caches privately).
    /// </summary>
    private static Grid ParseFloor(DungeonFile dungeon, int floor) =>
        Grid.FromRowStrings(dungeon.Floors[floor].Tiles.Split('\n'));

    // ---- Scan helpers (the RunnerTests patterns, suite-local) ----

    /// <summary>
    /// Maps an orthogonal (dx, dy) delta to its <see cref="Direction"/> (the
    /// D2 convention: N = y−1, E = x+1, S = y+1, W = x−1).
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
    /// The first walkable, non-locked-door 4-neighbor of (tx, ty) — the
    /// scenario's approach cell; returns the cell plus the direction from it
    /// toward (tx, ty). The non-locked-door guard keeps the step-off moves of
    /// the re-cross / re-step scenarios from blocking on another door.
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
    /// Collects every 'T' cell across all floors in the D4 deterministic
    /// order (floors 0..N-1, row-major within each floor — y outer, x inner).
    /// </summary>
    private static List<(int Floor, int X, int Y)> CollectTeleportCells(DungeonFile dungeon)
    {
        var cells = new List<(int Floor, int X, int Y)>();
        for (int floor = 0; floor < dungeon.Floors.Count; floor++)
        {
            Grid grid = ParseFloor(dungeon, floor);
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
    /// DESTINATION-ONLY — the entrance never warps.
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
            (int x, int y)? entrance = FindFirstTile(ParseFloor(dungeon, 0), TileCode.Entrance);
            if (entrance is (int ex, int ey))
            {
                pairs.Add((cells[^1], (0, ex, ey)));
            }
        }

        return pairs;
    }

    /// <summary>
    /// Resolves the chest item's display name at (x, y) on
    /// <paramref name="floor"/> — the suite's mirror of the runner's private
    /// resolution (D6): the "chest" <see cref="FeatureEntry"/>'s ItemId
    /// through <see cref="ItemCatalog"/> (an unknown id falls back to the raw
    /// id — never throws; no entry or a null ItemId → "unknown item").
    /// </summary>
    private static string ResolveChestItemName(DungeonFile dungeon, int floor, int x, int y)
    {
        FeatureEntry? entry = null;
        foreach (FeatureEntry feature in dungeon.Floors[floor].Features)
        {
            if (feature.Kind == "chest" && feature.X == x && feature.Y == y)
            {
                entry = feature;
                break;
            }
        }

        if (entry?.ItemId is not string itemId)
        {
            return "unknown item";
        }

        return ItemCatalog.All.FirstOrDefault(item => item.Id == itemId)?.Name ?? itemId;
    }

    /// <summary>
    /// Counts the transcript lines carrying a <paramref name="kind"/>'s
    /// event — the line format is
    /// <c>floor {F} ({x},{y}) dir {D}: {Kind} — {Detail}</c>, so the count
    /// keys on the <c>": {Kind} — "</c> segment.
    /// </summary>
    private static int CountEventLines(List<string> transcript, TileEventKind kind) =>
        transcript.Count(line => line.Contains($": {kind} — ", StringComparison.Ordinal));

    /// <summary>
    /// The D8 travelable rule — the SHIPPED rule (WalkCommand.SelectTravelableDungeon
    /// ported; M4 T2.1 refined it per D2, M9 re-pinned it per D-M9-1): the
    /// FIRST world.json dungeon index entry (index order) that
    /// <see cref="QuestOps.IsTravelable"/> admits — status "accessible", no
    /// referencing quest <c>!Visible</c> (the story gate) and no POSTED
    /// (visible+hidden) referencing quest unless another reference is already
    /// unlocked (the story-gate escape) — or null when none qualifies.
    /// </summary>
    private static string? SelectTravelableDungeon(WorldState world)
    {
        foreach (DungeonIndexEntry entry in world.Dungeons)
        {
            if (QuestOps.IsTravelable(world, entry.Id))
            {
                return entry.Id;
            }
        }

        return null;
    }

    /// <summary>
    /// The LEGACY two-field D8 rule (the pre-T2.1 shipped check: index
    /// "accessible" AND no referencing quest <c>!Visible</c> OR status
    /// "hidden") — kept in-suite ONLY to pin the refined-vs-legacy
    /// divergence the T2.2 side-quest seeding introduced (scenario 9's
    /// recorded deviation, still true under M9): once posted side quests
    /// exist, the legacy rule finds NO travelable dungeon (its "hidden"
    /// conjunct locks every side dungeon + quest 1's shared file via the
    /// barkeep — no escape), while the M9 rule picks quest 1's dungeon via
    /// the story-gate escape.
    /// </summary>
    private static string? SelectTravelableDungeonLegacyTwoField(WorldState world)
    {
        foreach (DungeonIndexEntry entry in world.Dungeons)
        {
            if (!string.Equals(entry.Status, "accessible", StringComparison.Ordinal))
            {
                continue;
            }

            bool blockedByHiddenQuest = false;
            foreach (QuestEntry quest in world.Quests)
            {
                if (string.Equals(quest.Dungeon, entry.Id, StringComparison.Ordinal)
                    && (!quest.Visible || string.Equals(quest.Status, "hidden", StringComparison.Ordinal)))
                {
                    blockedByHiddenQuest = true;
                    break;
                }
            }

            if (!blockedByHiddenQuest)
            {
                return entry.Id;
            }
        }

        return null;
    }

    // ---- The greedy-walk driver (a faithful headless port of WalkCommand's tour loop) ----

    /// <summary>
    /// The per-target alignment budget (WalkCommand pin 5b): at most 16
    /// completed stairs hops per target before the target is skipped.
    /// </summary>
    private const int MaxAlignmentHops = 16;

    /// <summary>
    /// The per-target re-path budget (WalkCommand pin 5f): a teleport that
    /// warps away from an unrelated cell forces a re-path; after more than 8
    /// re-paths the target is skipped.
    /// </summary>
    private const int MaxRepans = 8;

    /// <summary>
    /// The outcome of one alignment operation or path step: completed, the
    /// target reached via a warp, a warp re-path, or a skip (the skip line
    /// is already recorded into the transcript).
    /// </summary>
    private enum OpPhase
    {
        /// <summary>The operation finished normally (no warp interrupted it).</summary>
        Completed,

        /// <summary>The step warped onto the target's cell — the target is done.</summary>
        TargetDone,

        /// <summary>The step warped somewhere else — re-path from the new position.</summary>
        RePath,

        /// <summary>The target must be skipped (the skip line is already recorded).</summary>
        Skipped,
    }

    /// <summary>
    /// Walks the whole target tour (WalkCommand's tour loop, pin 5) over
    /// <paramref name="runner"/>, recording every drained event into
    /// <paramref name="transcript"/>; returns the skip count. A done target
    /// (pin 5a + refinement 1 — the flag-bearing teleport rule) is silently
    /// skipped (not counted).
    /// </summary>
    private static int WalkAllTargets(DungeonRunner runner, List<string> transcript)
    {
        IReadOnlyList<(int Floor, int X, int Y)> targets = WalkTour.CollectTargets(runner.Dungeon);
        int skips = 0;
        foreach ((int floor, int x, int y) in targets)
        {
            if (IsTargetDone(runner, (floor, x, y), DungeonCells.CellKey(floor, x, y)))
            {
                continue;
            }

            if (!WalkTarget(runner, (floor, x, y), transcript))
            {
                skips++;
            }
        }

        return skips;
    }

    /// <summary>
    /// Walks ONE tour target (WalkCommand's WalkTarget, pin 5): floor
    /// alignment, the direct path (strict BFS first, locked-allow second)
    /// and the step executor, with the warp re-path loop (refinement 2 —
    /// the position-based warp rule, budget <see cref="MaxRepans"/>) and the
    /// alignment-hop budget (<see cref="MaxAlignmentHops"/>). Returns true
    /// when the target is done (reached, visited or warped onto), false when
    /// it was skipped (the skip line is already recorded).
    /// </summary>
    private static bool WalkTarget(DungeonRunner runner, (int Floor, int X, int Y) target, List<string> transcript)
    {
        string cellKey = DungeonCells.CellKey(target.Floor, target.X, target.Y);
        int repans = 0;        // the warp re-path budget (refinement 2)
        int alignmentHops = 0; // the stairs-hop budget (pin 5b — per target)

        while (true) // the per-target loop — restarts on a warp re-path
        {
            if (IsTargetDone(runner, target, cellKey))
            {
                return true;
            }

            // FLOOR ALIGNMENT — cross-floor teleports and stair arrivals can
            // strand the runner on the wrong floor.
            bool alignInterrupted = false;
            while (runner.FloorIndex != target.Floor)
            {
                if (alignmentHops >= MaxAlignmentHops)
                {
                    RecordSkip(target, "alignment hop cap", transcript);
                    return false;
                }

                OpPhase phase = AlignOneHop(runner, target, transcript);
                if (phase == OpPhase.Skipped)
                {
                    return false;
                }

                if (phase == OpPhase.RePath)
                {
                    repans++;
                    if (repans > MaxRepans)
                    {
                        RecordSkip(target, "re-path cap", transcript);
                        return false;
                    }

                    alignInterrupted = true;
                    break;
                }

                if (phase == OpPhase.TargetDone)
                {
                    return true; // defensive — cannot fire during alignment (the floors differ)
                }

                alignmentHops++;
            }

            if (alignInterrupted)
            {
                continue; // restart from the top with the new position
            }

            // DIRECT PATH — strict BFS first, locked-allow second.
            IReadOnlyList<Direction>? path =
                WalkTour.FindPath(runner.CurrentGrid, runner.Position, (target.X, target.Y), allowLocked: false)
                ?? WalkTour.FindPath(runner.CurrentGrid, runner.Position, (target.X, target.Y), allowLocked: true);
            if (path is null)
            {
                RecordSkip(target, "unreachable", transcript);
                return false;
            }

            OpPhase phase2 = WalkPath(runner, path, target, transcript);
            if (phase2 == OpPhase.Skipped)
            {
                return false;
            }

            if (phase2 == OpPhase.TargetDone)
            {
                return true; // the warp landed on the target's cell
            }

            if (phase2 == OpPhase.RePath)
            {
                repans++;
                if (repans > MaxRepans)
                {
                    RecordSkip(target, "re-path cap", transcript);
                    return false;
                }

                continue;
            }

            // The path was exhausted without a warp — the last cell IS the
            // target (its events already recorded).
            return true;
        }
    }

    /// <summary>
    /// One floor-alignment hop (WalkCommand's AlignOneHop, pins 5b/5h):
    /// walks the runner to the stairs cell of the current floor that leads
    /// toward the target floor (the first row-major cell with the needed
    /// tile that is NOT the runner's current position), or — when the runner
    /// stands on the ONLY such cell — applies the leave-and-reenter rule.
    /// Under refinement 2 the warp rule inside the step executor reports the
    /// hop's intended warp (and any mid-route N/U crossing or unrelated pad
    /// warp) as <see cref="OpPhase.RePath"/>.
    /// </summary>
    private static OpPhase AlignOneHop(DungeonRunner runner, (int Floor, int X, int Y) target, List<string> transcript)
    {
        // Toward the target floor: down-stairs when below it, up-stairs when
        // above it (D3 partners are guaranteed by the generator).
        TileCode stairsTile = target.Floor > runner.FloorIndex
            ? TileCode.StairsDown
            : TileCode.StairsUp;

        IReadOnlyList<(int X, int Y)> stairsCells = FindStairsCells(runner, stairsTile);
        if (stairsCells.Count == 0)
        {
            RecordSkip(target, "no stairs to the target floor", transcript);
            return OpPhase.Skipped;
        }

        // Prefer the first cell that is NOT the runner's current position.
        (int X, int Y)? stairsCell = stairsCells.FirstOrDefault(cell => cell != runner.Position);
        if (stairsCell is (int sx, int sy))
        {
            IReadOnlyList<Direction>? path =
                WalkTour.FindPath(runner.CurrentGrid, runner.Position, (sx, sy), allowLocked: false)
                ?? WalkTour.FindPath(runner.CurrentGrid, runner.Position, (sx, sy), allowLocked: true);
            if (path is null)
            {
                RecordSkip(target, "unreachable", transcript);
                return OpPhase.Skipped;
            }

            return WalkPath(runner, path, target, transcript);
        }

        // The runner stands on the only stairs cell of this floor —
        // leave-and-reenter (pin 5h).
        return LeaveAndReenter(runner, target, transcript);
    }

    /// <summary>
    /// The leave-and-reenter rule (WalkCommand's LeaveAndReenter, pin 5h +
    /// refinement 2): the runner stands on the only stairs cell of the
    /// current floor — try the four directions in N/E/S/W order:
    /// <c>Move(d)</c> off the cell (the first non-blocked direction), then
    /// <c>Move(Opposite(d))</c> steps back ONTO the stairs cell so the warp
    /// fires. Both steps go through the same step-executor treatment (drain
    /// + record + monster check + the refinement-2 warp rule); a warp
    /// mid-cycle reports <see cref="OpPhase.RePath"/>. All four directions
    /// blocked → alignment impossible → skip.
    /// </summary>
    private static OpPhase LeaveAndReenter(DungeonRunner runner, (int Floor, int X, int Y) target, List<string> transcript)
    {
        Direction[] directions = [Direction.North, Direction.East, Direction.South, Direction.West];
        foreach (Direction dir in directions)
        {
            (int X, int Y) posBefore = runner.Position;
            int floorBefore = runner.FloorIndex;

            StepResult result = runner.Move(dir);
            if (result != StepResult.Moved)
            {
                // Blocked (wall / locked door) — record any event the blocked
                // move emitted (the D5 DoorLocked note), then try the next
                // direction.
                RecordEvents(runner, runner.DrainEvents(), DirLetter(dir), transcript);
                continue;
            }

            RecordEvents(runner, runner.DrainEvents(), DirLetter(dir), transcript);
            SimulateVictoryIfNeeded(runner, transcript);

            OpPhase? phase = WarpCheck(runner, target, floorBefore, posBefore, dir);
            if (phase.HasValue)
            {
                return phase.Value;
            }

            // Step back ONTO the stairs cell — the D3 warp fires.
            Direction back = DungeonRunner.Opposite(dir);
            (int X, int Y) posBack = runner.Position;
            StepResult backResult = runner.Move(back);
            if (backResult != StepResult.Moved)
            {
                RecordEvents(runner, runner.DrainEvents(), DirLetter(back), transcript);
                RecordSkip(target, "blocked", transcript);
                return OpPhase.Skipped;
            }

            RecordEvents(runner, runner.DrainEvents(), DirLetter(back), transcript);
            SimulateVictoryIfNeeded(runner, transcript);

            return WarpCheck(runner, target, floorBefore, posBack, back) ?? OpPhase.Completed;
        }

        RecordSkip(target, "no way off the stairs cell", transcript);
        return OpPhase.Skipped;
    }

    /// <summary>
    /// The step executor's path walk (WalkCommand's WalkPath, pins 5d–5g +
    /// refinement 2): for every direction of the path — capture the position
    /// + floor BEFORE the move, <c>Move(dir)</c>, handle
    /// <see cref="StepResult.BlockedLockedDoor"/> with the D5 simulated key
    /// hand-off (<c>TryUnlockDoor</c> + re-issue) and
    /// <see cref="StepResult.BlockedWall"/> as a defensive skip — then drain
    /// + record the events, run the D7 monster check (the post-op standing
    /// cell) after EVERY successful move, and apply the warp rule.
    /// </summary>
    private static OpPhase WalkPath(
        DungeonRunner runner, IReadOnlyList<Direction> path, (int Floor, int X, int Y) target, List<string> transcript)
    {
        foreach (Direction dir in path)
        {
            (int X, int Y) posBefore = runner.Position;
            int floorBefore = runner.FloorIndex;

            StepResult result = runner.Move(dir);

            if (result == StepResult.BlockedLockedDoor)
            {
                // D5: the simulated key hand-off — unlock the adjacent door,
                // then re-issue the move (the DoorLocked + DoorUnlocked +
                // crossing events all drain together below).
                if (!runner.TryUnlockDoor(dir))
                {
                    RecordEvents(runner, runner.DrainEvents(), DirLetter(dir), transcript);
                    RecordSkip(target, "door would not unlock", transcript);
                    return OpPhase.Skipped;
                }

                result = runner.Move(dir);
                if (result != StepResult.Moved)
                {
                    RecordEvents(runner, runner.DrainEvents(), DirLetter(dir), transcript);
                    RecordSkip(target, "blocked", transcript);
                    return OpPhase.Skipped;
                }
            }
            else if (result == StepResult.BlockedWall)
            {
                // Defensive — a path cell is walkable (BFS); a blocked
                // outcome here is a state inconsistency.
                RecordSkip(target, "blocked", transcript);
                return OpPhase.Skipped;
            }

            // Drain + record the move's events (the runner's position is the
            // post-op one — a stairs/teleport warp already moved it).
            RecordEvents(runner, runner.DrainEvents(), DirLetter(dir), transcript);

            // The D7 monster check after EVERY successful move, wherever it
            // happens (target walk, alignment transit or leave-and-reenter).
            SimulateVictoryIfNeeded(runner, transcript);

            // The warp rule (refinement 2): a warped step ends the walk —
            // the target reached (done) or re-path from the new position.
            OpPhase? phase = WarpCheck(runner, target, floorBefore, posBefore, dir);
            if (phase.HasValue)
            {
                return phase.Value;
            }
        }

        // The path was exhausted without a warp — the last cell IS the target.
        return OpPhase.Completed;
    }

    /// <summary>
    /// The warp rule (WalkCommand's WarpCheck, refinement 2 — position-based):
    /// <c>expected = posBefore + Delta(dir)</c> on <paramref
    /// name="floorBefore"/> (both captured BEFORE the step). When the
    /// runner's floor/position differ from expected, the step warped
    /// somewhere (a stairs transition, a teleport warp): the stepped cell
    /// (<paramref name="floorBefore"/>, expected) equal to the current tour
    /// target → <see cref="OpPhase.TargetDone"/>, else →
    /// <see cref="OpPhase.RePath"/>. A step that did not warp — including a
    /// "no pair — stay" teleport — returns null: the path continues.
    /// </summary>
    private static OpPhase? WarpCheck(
        DungeonRunner runner, (int Floor, int X, int Y) target, int floorBefore, (int X, int Y) posBefore, Direction dir)
    {
        (int dx, int dy) = DungeonRunner.Delta(dir);
        (int X, int Y) expected = (posBefore.X + dx, posBefore.Y + dy);
        if (runner.FloorIndex == floorBefore && runner.Position == expected)
        {
            return null; // no warp — the step landed where the path expected
        }

        (int Floor, int X, int Y) stepped = (floorBefore, expected.X, expected.Y);
        return stepped == target ? OpPhase.TargetDone : OpPhase.RePath;
    }

    /// <summary>
    /// The D7 monster check (WalkCommand's SimulateVictoryIfNeeded, pin 5d):
    /// when the runner stands on an uncleared <see
    /// cref="TileCode.MonsterSpawn"/> / <see cref="TileCode.QuestTrigger"/>
    /// cell, <c>SimulateVictory()</c> fires (it guards the tile + cleared
    /// checks itself) and its events drain + record with the Facing letter
    /// (the op has no move direction).
    /// </summary>
    private static void SimulateVictoryIfNeeded(DungeonRunner runner, List<string> transcript)
    {
        TileCode tile = runner.CurrentGrid.Get(runner.Position.X, runner.Position.Y);
        if ((tile == TileCode.MonsterSpawn || tile == TileCode.QuestTrigger) && runner.SimulateVictory())
        {
            RecordEvents(runner, runner.DrainEvents(), DirLetter(runner.Facing), transcript);
        }
    }

    /// <summary>
    /// The target-DONE rule (WalkCommand's IsTargetDone, pin 5a + refinement
    /// 1): a teleport target that carries ≥1 <see cref="FlagPlacement"/> is
    /// done ONLY when EVERY flag placed there has fired
    /// (<see cref="DungeonState.Flags"/>) — a warp arrival VISITS the cell
    /// but fires nothing (D4), so a visited-but-unfired flag-bearing "T"
    /// target is NOT done: the caller re-approaches it. Every other target —
    /// including "T" targets WITHOUT flag placements — is done when its cell
    /// key is in <see cref="DungeonState.Visited"/>.
    /// </summary>
    private static bool IsTargetDone(DungeonRunner runner, (int Floor, int X, int Y) target, string cellKey)
    {
        if (IsFlagBearingTeleportTarget(runner.Dungeon, target))
        {
            foreach (FlagPlacement placement in runner.Dungeon.Flags)
            {
                if (placement.Floor == target.Floor && placement.X == target.X && placement.Y == target.Y
                    && !runner.State.Flags.Contains(placement.Name, StringComparer.Ordinal))
                {
                    return false; // visited-but-unfired (e.g. a warp arrival) → re-approach
                }
            }

            return true; // every placed flag fired
        }

        return runner.State.Visited.Contains(cellKey);
    }

    /// <summary>
    /// True when <paramref name="target"/>'s tile is <see
    /// cref="TileCode.Teleport"/> AND at least one <see
    /// cref="FlagPlacement"/> sits on the cell — the refinement-1 trigger
    /// (the cheap flag-scan runs first; the tile check parses the target
    /// floor's grid only for flag-bearing cells).
    /// </summary>
    private static bool IsFlagBearingTeleportTarget(DungeonFile dungeon, (int Floor, int X, int Y) target)
    {
        bool hasFlag = false;
        foreach (FlagPlacement placement in dungeon.Flags)
        {
            if (placement.Floor == target.Floor && placement.X == target.X && placement.Y == target.Y)
            {
                hasFlag = true;
                break;
            }
        }

        if (!hasFlag)
        {
            return false;
        }

        return ParseFloor(dungeon, target.Floor).Get(target.X, target.Y) == TileCode.Teleport;
    }

    /// <summary>
    /// The stairs-cell scan for one alignment hop (WalkCommand's
    /// FindStairsCells): every cell of <paramref name="tile"/> on the
    /// runner's current floor in row-major order (y outer, x inner — the
    /// <see cref="DungeonState.Spawn"/> convention).
    /// </summary>
    private static IReadOnlyList<(int X, int Y)> FindStairsCells(DungeonRunner runner, TileCode tile)
    {
        Grid grid = runner.CurrentGrid;
        var cells = new List<(int X, int Y)>();
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == tile)
                {
                    cells.Add((x, y));
                }
            }
        }

        return cells;
    }

    /// <summary>
    /// Records one drained event per transcript line (WalkCommand's
    /// PrintEvents, pin 5e — minus the console prefix):
    /// <c>floor {F} ({x},{y}) dir {D}: {Kind} — {Detail}</c> — the runner's
    /// post-op floor/position, the move's direction letter (or the Facing
    /// letter for the SimulateVictory ops) and the pinned Detail string
    /// verbatim. No paths, no timestamps — the lines are byte-stable across
    /// roots (the determinism scenario diffs two runs' transcripts).
    /// </summary>
    private static void RecordEvents(
        DungeonRunner runner, IReadOnlyList<TileEvent> events, char dirLetter, List<string> transcript)
    {
        foreach (TileEvent ev in events)
        {
            transcript.Add(
                $"floor {runner.FloorIndex} ({runner.Position.X},{runner.Position.Y}) "
                + $"dir {dirLetter}: {ev.Kind} — {ev.Detail}");
        }
    }

    /// <summary>The direction letter (N/E/S/W) for a transcript line (pin 5e).</summary>
    private static char DirLetter(Direction dir) => dir switch
    {
        Direction.North => 'N',
        Direction.East => 'E',
        Direction.South => 'S',
        Direction.West => 'W',
        _ => '?',
    };

    /// <summary>
    /// Records the skip line for an unreachable / capped / blocked target
    /// (WalkCommand's PrintSkip, pin 5 — minus the console prefix):
    /// <c>skip: floor {F} ({x},{y}) {reason}</c>. The caller counts the skip.
    /// </summary>
    private static void RecordSkip((int Floor, int X, int Y) target, string reason, List<string> transcript) =>
        transcript.Add($"skip: floor {target.Floor} ({target.X},{target.Y}) {reason}");
}
