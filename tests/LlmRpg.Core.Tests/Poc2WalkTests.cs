using LlmRpg.Core;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// §21.2 POC-2 acceptance gate (T4.1) — headless end-to-end acceptance over
// seeded campaigns (DungeonRunner + WalkTour). Seed 4242 → campaign_00001092
// (dg_crypt_01, 3-floor crypt — the primary scenario seed); seed 5153 →
// campaign_00001421 (2-floor crypt whose two 'T' cells pair with each
// other). Tile data is probe-pinned; the Phase 1 monster-party roster size
// draw shifts later dead-end feature draws, and the ≥8 monster-party
// guarantee fill (per-floor minimum on a dedicated stream) shifts the
// layout again, so pins were re-probed after both changes (generation
// semantics unchanged — only draw order / fill cells grew).

/// <summary>
/// §21.2 acceptance scenarios: movement/collision, floor transitions, tile
/// events, save/load + map immutability (§12.4), determinism, the D8
/// travelable rule, the D12 world.json flag merge, odd-leftover teleport.
/// </summary>
public sealed class Poc2WalkTests
{
    /// <summary>Primary acceptance seed → campaign_00001092 (dg_crypt_01, 3-floor crypt).</summary>
    private const long WalkSeed = 4242;

    /// <summary>Secondary seed → campaign_00001421: a 2-floor crypt whose
    /// two 'T' cells pair with each other.</summary>
    private const long PairedTeleportSeed = 5153;

    private const string CampaignName = "POC 2 Walk Acceptance";

    /// <summary>The fixture premise (non-null; unused by the stub generator).</summary>
    private const string Premise = "Headless acceptance-suite campaigns for the POC 2 gate.";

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
        PairedTeleportWarpsBetweenPads();
        OddLeftoverTeleportWarpsToTheEntrance();
        RefinedTravelableRulePostedSideQuestStaysTravelable();
    }


    /// <summary>
    /// Item 1 — movement/collision on seed 4242: probe-pinned identity and
    /// tile coordinates; spawn is floor 0's 'E' (23,10) facing South; wall and
    /// out-of-bounds blocks leave state untouched; the locked door blocks
    /// until TryUnlockDoor hands over the simulated key (D5 — no flag fires,
    /// no door-purpose placement); Facing tracks the last successful move.
    /// </summary>
    private static void MovementAndCollisionOnTheSeededCampaign()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            SaveRepository repo = fx.Repo;
            DungeonFile dungeon = repo.ReadDungeon(fx.CampaignId, fx.TravelableDungeonId);

            Checks.Equal("campaign_00001092", fx.CampaignId, "the 4242 campaign id is campaign_00001092");
            Checks.Equal("dg_crypt_01", dungeon.Id, "the travelable dungeon is dg_crypt_01");
            Checks.Equal("the Ossuary Warrens", dungeon.Name, "the dungeon name is \"the Ossuary Warrens\"");
            Checks.Equal("crypt", dungeon.ThemeId, "the theme is crypt");
            Checks.Equal(3, dungeon.Level, "the level is 3 (StoryLevel(0))");
            Checks.Equal(3, dungeon.Floors.Count, "the dungeon has 3 floors");

            Grid floor0 = ParseFloor(dungeon, 0);
            Checks.Equal(24, floor0.Width, "floor 0 is 24 wide");
            Checks.Equal(24, floor0.Height, "floor 0 is 24 tall");

            Checks.Equal(TileCode.Entrance, floor0.Get(23, 10), "floor 0 'E' at (23,10)");
            Checks.Equal(TileCode.MonsterSpawn, floor0.Get(0, 0), "floor 0 'M' at (0,0)");
            Checks.Equal(TileCode.MonsterSpawn, floor0.Get(10, 17), "floor 0 'M' at (10,17)");
            Checks.Equal(TileCode.Chest, floor0.Get(13, 14), "floor 0 'C' at (13,14)");
            Checks.Equal(TileCode.StairsDown, floor0.Get(4, 18), "floor 0 'N' at (4,18)");
            Checks.Equal(TileCode.Exit, floor0.Get(1, 21), "floor 0 'X' at (1,21)");
            Grid floor1 = ParseFloor(dungeon, 1);
            Checks.Equal(TileCode.Chest, floor1.Get(13, 9), "floor 1 'C' at (13,9)");
            Checks.Equal(TileCode.LockedDoor, floor1.Get(16, 14), "floor 1 'D' at (16,14)");
            Checks.Equal(TileCode.Teleport, floor1.Get(7, 17), "floor 1 'T' at (7,17)");
            Checks.Equal(TileCode.StairsUp, floor1.Get(18, 21), "floor 1 'U' at (18,21)");
            Grid floor2 = ParseFloor(dungeon, 2);
            Checks.Equal(TileCode.MonsterSpawn, floor2.Get(22, 6), "floor 2 'M' at (22,6)");
            Checks.Equal(TileCode.Teleport, floor2.Get(6, 14), "floor 2 'T' at (6,14)");
            Checks.Equal(TileCode.MonsterSpawn, floor2.Get(17, 0), "floor 2 'M' at (17,0)");
            Checks.Equal(TileCode.Teleport, floor2.Get(23, 12), "floor 2 'T' at (23,12)");

            // First entry: Load without a state file falls back to Spawn (D2).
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

            // Locked door (D5): blocks until TryUnlockDoor hands over the
            // simulated key; no flag fires (this dungeon has no door-purpose placement).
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

                StepResult off = doorRunner.Move(DungeonRunner.Opposite(dir));
                Checks.Equal(StepResult.Moved, off, "re-cross: stepping off the door moves");
                doorRunner.DrainEvents();
                StepResult recross = doorRunner.Move(dir);
                Checks.Equal(StepResult.Moved, recross, "re-cross: stepping back onto the door moves");
                Checks.True(!doorRunner.DrainEvents().Any(e => e.Kind == TileEventKind.FlagSet),
                    "re-cross: re-crossing the door fires no FlagSet (once-only)");
            }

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


    /// <summary>
    /// Item 2 — floor transitions pinned to the probe's arrival cells
    /// (N→U: floor 0 (4,18) → floor 1's first row-major 'U' (18,21); U→N the
    /// mirror), plus a full greedy tour visiting every floor with the
    /// probe-pinned totals (472 steps, 20 targets, 3 flags).
    /// </summary>
    private static void FloorTransitionsArriveExactAndFullTourVisitsEveryFloor()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            DungeonFile dungeon = fx.Repo.ReadDungeon(fx.CampaignId, fx.TravelableDungeonId);

            // (a) N→U: floor 0's 'N' (4,18) → floor 1's first row-major 'U' (18,21).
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

            // (b) U→N: the mirror — floor 1's 'U' (18,21) → floor 0's first row-major 'N' (4,18).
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

            // (c) The full tour: a fresh Load walks every target; the probe-pinned totals must hold.
            var tourRunner = DungeonRunner.Load(fx.Repo, fx.CampaignId, fx.TravelableDungeonId);
            var transcript = new List<string>();
            int skips = WalkAllTargets(tourRunner, transcript);
            Checks.Equal(0, skips, "full tour: no target was skipped");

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

            // A flag-bearing teleport target is covered when every placed flag
            // fired; every other target when its cell key is visited.
            IReadOnlyList<(int Floor, int X, int Y)> targets = WalkTour.CollectTargets(tourRunner.Dungeon);
            Checks.Equal(21, targets.Count, "full tour: the tour collects 21 targets (incl. the barkeep poi)");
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

            // Probe-pinned totals (post-T2.2: the barkeep chest adds a target/chest/flag;
            // re-pinned after the Phase 1 roster size draw and the ≥8
            // monster-party guarantee fill shifted the dead-end feature
            // layout — 9 monsters, 1 door, 3 teleports, 2 chests; the
            // barkeep chest is now floor 1's (13,9) chest itself).
            Checks.Equal(472, tourRunner.State.StepsTaken, "full tour: StepsTaken is 472");
            Checks.Equal(2, tourRunner.State.OpenedChests.Count, "full tour: OpenedChests holds 2");
            Checks.Equal(1, tourRunner.State.UnlockedDoors.Count, "full tour: UnlockedDoors holds 1");
            Checks.Equal(9, tourRunner.State.ClearedCells.Count, "full tour: ClearedCells holds 9");
            Checks.Equal(3, tourRunner.State.Flags.Count, "full tour: exactly three flags fired");
            Checks.True(tourRunner.State.Flags.Contains("slain_crypt_warden")
                    && tourRunner.State.Flags.Contains("barkeeps_lost_locket")
                    && tourRunner.State.Flags.Contains("opened_crypt_vault"),
                "full tour: the fired flags are slain_crypt_warden + barkeeps_lost_locket + opened_crypt_vault");
            Checks.True(tourRunner.State.Flags.OrderBy(f => f, StringComparer.Ordinal)
                    .SequenceEqual(new[] { "barkeeps_lost_locket", "opened_crypt_vault", "slain_crypt_warden" }),
                "full tour: the fired flags set-equal {slain_crypt_warden, barkeeps_lost_locket, opened_crypt_vault}");
            Checks.Equal(1, tourRunner.FloorIndex, "full tour: the run ends on floor 1");
            Checks.Equal((7, 17), tourRunner.Position, "full tour: the run ends at (7,17) — the last warp's arrival");

            // Probe-pinned transcript counts (lines are byte-stable across roots).
            Checks.Equal(2, CountEventLines(transcript, TileEventKind.ChestOpened),
                "full tour: the transcript holds 2 ChestOpened lines");
            Checks.Equal(9, CountEventLines(transcript, TileEventKind.MonsterMarker),
                "full tour: the transcript holds 9 MonsterMarker lines");
            Checks.Equal(9, CountEventLines(transcript, TileEventKind.SimulatedVictory),
                "full tour: the transcript holds 9 SimulatedVictory lines");
            Checks.Equal(3, CountEventLines(transcript, TileEventKind.ExitReached),
                "full tour: the transcript holds 3 ExitReached lines");
            Checks.Equal(1, CountEventLines(transcript, TileEventKind.DoorLocked),
                "full tour: the transcript holds 1 DoorLocked line");
            Checks.Equal(1, CountEventLines(transcript, TileEventKind.DoorUnlocked),
                "full tour: the transcript holds 1 DoorUnlocked line");
            Checks.Equal(3, CountEventLines(transcript, TileEventKind.Teleported),
                "full tour: the transcript holds 3 Teleported lines");
            Checks.Equal(3, CountEventLines(transcript, TileEventKind.FlagSet),
                "full tour: the transcript holds 3 FlagSet lines");
            Checks.Equal(9, CountEventLines(transcript, TileEventKind.FloorChanged),
                "full tour: the transcript holds 9 FloorChanged lines");
            Checks.True(transcript.Any(l => l.Contains("FloorChanged — floor 0 -> floor 1", StringComparison.Ordinal)),
                "full tour: the transcript carries the \"floor 0 -> floor 1\" transition");
            Checks.True(transcript.Any(l => l.Contains("FloorChanged — floor 1 -> floor 2", StringComparison.Ordinal)),
                "full tour: the transcript carries the \"floor 1 -> floor 2\" transition");

            // Chest names resolve through ItemCatalog (D6). The barkeep's
            // chest-purpose placement now lands on floor 1's (13,9) chest
            // itself (re-probed after the ≥8 guarantee fill), so that one
            // chest is both floor 1's chest and the barkeep chest.
            Checks.Equal("Minor Healing Herb", ResolveChestItemName(dungeon, 1, 13, 9),
                "full tour: floor 1's chest resolves to \"Minor Healing Herb\"");
            Checks.Equal("Leather Cap", ResolveChestItemName(dungeon, 0, 13, 14),
                "full tour: floor 0's chest resolves to \"Leather Cap\"");
            FlagPlacement barkeepFlag = dungeon.Flags.Single(f => f.Name == "barkeeps_lost_locket");
            Checks.Equal((1, 13, 9), (barkeepFlag.Floor, barkeepFlag.X, barkeepFlag.Y),
                "full tour: the barkeep chest placement sits on floor 1's chest (13,9)");
            Checks.Equal("Minor Healing Herb", ResolveChestItemName(dungeon, barkeepFlag.Floor, barkeepFlag.X, barkeepFlag.Y),
                "full tour: the barkeep chest resolves to \"Minor Healing Herb\"");
            string floor1ChestName = ResolveChestItemName(dungeon, 1, 13, 9);
            string floor0ChestName = ResolveChestItemName(dungeon, 0, 13, 14);
            string barkeepChestName = ResolveChestItemName(dungeon, barkeepFlag.Floor, barkeepFlag.X, barkeepFlag.Y);
            Checks.True(transcript.Any(l => l.Contains($": ChestOpened — {floor1ChestName}", StringComparison.Ordinal)),
                "full tour: a ChestOpened line carries floor 1's chest display name");
            Checks.True(transcript.Any(l => l.Contains($": ChestOpened — {floor0ChestName}", StringComparison.Ordinal)),
                "full tour: a ChestOpened line carries floor 0's chest display name");
            Checks.True(transcript.Any(l => l.Contains($": ChestOpened — {barkeepChestName}", StringComparison.Ordinal)),
                "full tour: a ChestOpened line carries the barkeep chest's display name");
        }
        finally
        {
            CleanupTempRoot(fx.Root);
        }
    }


    /// <summary>
    /// Item 3 — tile events on seed 4242, each run from a positioned runner
    /// at probe-pinned coordinates: chest opens once and fires the barkeep
    /// flag at (13,9), teleport fires its flag + warps to the seeded partner
    /// (2,23,12) from (1,7,17), the monster marker clears via
    /// SimulateVictory, the exit re-fires on re-step.
    /// </summary>
    private static void TileEventsFireOnceWithPinnedDetails()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            DungeonFile dungeon = fx.Repo.ReadDungeon(fx.CampaignId, fx.TravelableDungeonId);
            string chalkName = ResolveChestItemName(dungeon, 1, 13, 9);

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
                Checks.Equal(2, events.Count, "chest: the opening emits exactly two events");
                Checks.True(events.Count == 2
                        && events[0].Kind == TileEventKind.ChestOpened && events[0].Detail == chalkName
                        && events[1].Kind == TileEventKind.FlagSet && events[1].Detail == "barkeeps_lost_locket",
                    $"chest: the events are [ChestOpened \"{chalkName}\", FlagSet barkeeps_lost_locket] "
                    + "in that order (the barkeep's chest-purpose placement sits on (13,9) itself)");
                Checks.True(runner.State.OpenedChests.Contains(DungeonCells.CellKey(1, 13, 9)),
                    "chest: the cell key joins OpenedChests");
                Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(1, 13, 9)),
                    "chest: the cell key joins Visited");
                Checks.Equal(1, events.Count(e => e.Kind == TileEventKind.FlagSet),
                    "chest: exactly one flag fires (barkeeps_lost_locket on (13,9))");
                Checks.True(runner.State.Flags.Contains("barkeeps_lost_locket"),
                    "chest: barkeeps_lost_locket fired");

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

            {
                var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 1,
                    X = 8, // the probe-pinned approach cell (8,17), moving West onto the pad
                    Y = 17,
                    Facing = (int)Direction.West,
                });
                runner.DrainEvents();
                int stepsBefore = runner.State.StepsTaken;

                StepResult result = runner.Move(Direction.West);
                Checks.Equal(StepResult.Moved, result, "teleport: stepping onto floor 1's 'T' (7,17) moves");
                IReadOnlyList<TileEvent> events = runner.DrainEvents();
                Checks.Equal(2, events.Count, "teleport: the pad step emits exactly two events");
                Checks.True(events.Count == 2
                        && events[0].Kind == TileEventKind.FlagSet && events[0].Detail == "slain_crypt_warden"
                        && events[1].Kind == TileEventKind.Teleported
                        && events[1].Detail == "teleport 1:7,17 -> 2:23,12",
                    "teleport: the events are [FlagSet slain_crypt_warden, Teleported \"teleport 1:7,17 -> 2:23,12\"] "
                    + "in that order (the flag fires on the SOURCE cell, before the warp)");
                Checks.Equal(2, runner.FloorIndex, "teleport: the warp lands on floor 2");
                Checks.Equal((23, 12), runner.Position, "teleport: the warp lands on the seeded partner (23,12)");
                Checks.Equal(Direction.West, runner.Facing,
                    "teleport: facing preserved — the move set it and the warp never touches it");
                Checks.Equal(stepsBefore + 1, runner.State.StepsTaken,
                    "teleport: StepsTaken incremented once (the warp counts no extra step)");
                Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(1, 7, 17)),
                    "teleport: the source pad cell key joins Visited");
                Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(2, 23, 12)),
                    "teleport: the partner cell key joins Visited");
                Checks.True(runner.State.Flags.Contains("slain_crypt_warden"),
                    "teleport: slain_crypt_warden fired");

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
                        && backEvents[1].Detail == "teleport 2:23,12 -> 1:7,17",
                    "teleport partner: the events are [FlagSet opened_crypt_vault, Teleported \"teleport 2:23,12 -> 1:7,17\"]");
                Checks.Equal(1, runner.FloorIndex, "teleport partner: the warp lands back on floor 1");
                Checks.Equal((7, 17), runner.Position, "teleport partner: the warp lands on the floor-1 pad");
                Checks.Equal(2, runner.State.Flags.Count, "teleport partner: both teleport flags fired");
            }

            {
                var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 1,
                    X = 8,
                    Y = 17,
                    Facing = (int)Direction.West,
                    Flags = ["slain_crypt_warden"],
                });
                runner.DrainEvents();

                StepResult result = runner.Move(Direction.West);
                Checks.Equal(StepResult.Moved, result, "pre-fired: stepping onto the pad moves");
                IReadOnlyList<TileEvent> events = runner.DrainEvents();
                Checks.Equal(1, events.Count, "pre-fired: only the warp event fires");
                Checks.True(events.Count == 1 && events[0].Kind == TileEventKind.Teleported
                        && events[0].Detail == "teleport 1:7,17 -> 2:23,12",
                    "pre-fired: the Teleported event fires (the warp is not once-only)");
                Checks.Equal(2, runner.FloorIndex, "pre-fired: the warp still lands on floor 2");
                Checks.Equal((23, 12), runner.Position, "pre-fired: the warp still lands on the partner (23,12)");
                Checks.True(runner.State.Flags.SequenceEqual(new[] { "slain_crypt_warden" }),
                    "pre-fired: no FlagSet re-fires — Flags stay exactly the pre-set list "
                    + "(the warp arrival on the partner cell fires nothing)");
            }

            {
                var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
                {
                    FloorIndex = 0,
                    X = 10, // the probe-pinned approach cell (10,18), moving North onto the 'M'
                    Y = 18,
                });
                runner.DrainEvents();

                StepResult result = runner.Move(Direction.North);
                Checks.Equal(StepResult.Moved, result, "monster: stepping onto floor 0's 'M' (10,17) moves");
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
                        && winEvents[0].Detail == "simulated victory at 0:10,17",
                    "monster: the single event is SimulatedVictory \"simulated victory at 0:10,17\" "
                    + "(no flag — this dungeon carries no monster-purpose placement)");
                Checks.True(runner.State.ClearedCells.Contains(DungeonCells.CellKey(0, 10, 17)),
                    "monster: the cell key joins ClearedCells");

                StepResult off = runner.Move(Direction.South);
                Checks.Equal(StepResult.Moved, off, "monster re-step: stepping off the cleared cell moves");
                runner.DrainEvents();
                StepResult back = runner.Move(Direction.North);
                Checks.Equal(StepResult.Moved, back, "monster re-step: stepping back onto the cleared cell moves");
                Checks.Equal(0, runner.DrainEvents().Count,
                    "monster re-step: the cleared cell re-fires nothing (D7 guard)");
                Checks.True(!runner.SimulateVictory(),
                    "monster re-step: SimulateVictory on the cleared cell returns false");
                Checks.Equal(0, runner.DrainEvents().Count,
                    "monster re-step: the failed re-call fires no event");
            }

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


    /// <summary>
    /// Item 4 — persistence on seed 4242: after walking the first
    /// <see cref="MidRunTargets"/> targets, a fresh Load resumes field-wise
    /// and <see cref="DungeonStateIo"/>-identically; the map file's bytes are
    /// unchanged after the full walk (§12.4).
    /// </summary>
    private static void SaveLoadResumeAndMapImmutability()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            string mapPath = MapFilePath(fx.Root, fx.CampaignId, fx.TravelableDungeonId);
            byte[] mapBefore = File.ReadAllBytes(mapPath);

            var runner = DungeonRunner.Load(fx.Repo, fx.CampaignId, fx.TravelableDungeonId);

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

            var transcript = new List<string>();
            int skips = WalkAllTargets(loaded, transcript);
            Checks.Equal(0, skips, "resume: the continued tour skips nothing");
            Checks.True(loaded.State.StepsTaken > preSave.StepsTaken,
                "resume: the continued tour grew StepsTaken past the mid-run save");

            loaded.Save(fx.Repo, fx.CampaignId);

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


    /// <summary>
    /// Item 5 — determinism: two fixtures over seed 4242 with the same
    /// greedy-walk policy produce byte-identical transcripts, state and map
    /// files (transcript lines carry no paths/timestamps — root-independent).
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


    /// <summary>
    /// Item 6 — the D8 travelable rule (re-pinned per M9 — D-M9-1) over both
    /// seeded campaigns: the quest rows echo the arc, the index carries the
    /// story + 2 inline side dungeons, and the M9 travelable set is quest
    /// 1's dungeon only (posted side quests lock their inline dungeons).
    /// </summary>
    private static void TravelableRuleExcludesHiddenQuestDungeons()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            WorldState world = fx.Repo.ReadWorld(fx.CampaignId);
            int storyCount = fx.Arc.Quests.Count(q => q.Kind == "story");

            // Quest rows echo the arc: story quest 0 visible + active (D10),
            // side entries posted visible + hidden (D1).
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

            // The index: story entries + the 2 inline side dungeons (the
            // barkeep def reuses quest 1's file — no new entry).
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

            string? travelable = SelectTravelableDungeon(world);
            Checks.Equal("dg_crypt_01", travelable, "the travelable dungeon is dg_crypt_01");
            Checks.Equal(fx.Arc.Quests[0].Dungeon, travelable,
                "the travelable dungeon is the arc quest 0's dungeon");
            Checks.Equal(fx.TravelableDungeonId, travelable,
                "the fixture's travelable id matches the rule");

            // M9 travelable set (D-M9-1): quest 1's dungeon is the only entry
            // on a fresh campaign — posted side quests lock theirs until accepted.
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

            // Story entries past quest 0 stay excluded by their invisible
            // quests; side entries are locked by their posted quests (M9 —
            // D-M9-1). The legacy rule diverges only on quest 1's shared
            // file (it locks via the posted barkeep; M9 keeps it travelable).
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

        // Seed 5153: the same M9 rule picks its arc quest 0's dungeon first —
        // the only entry (side dungeons locked while posted).
        Fixture fx2 = CreateFixture(PairedTeleportSeed);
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


    /// <summary>
    /// Item 7 — the D12 world.json flag merge: after the full tour + save,
    /// WalkCommand's merge snippet unions the fired flags into world.json
    /// (leaving quests/index untouched) and is idempotent.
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

            // D12 merge — WalkCommand's snippet: existing flags keep order,
            // new flags append in State.Flags order.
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


    /// <summary>
    /// Seed 5153 (campaign_00001421): the dungeon carries TWO 'T' cells —
    /// (0,22,12) and (0,6,19) — so the D4 pairing warps each pad to the
    /// other (the Phase 1 roster size draw turned the former lone pad into
    /// a pair; the odd-leftover-to-entrance case is no longer generated
    /// here). Checks identity, tile coordinates, the two flag placements
    /// (recovered_chalice + the barkeep's), the warp mechanics, 'E'
    /// inertness, and the full tour.
    /// </summary>
    private static void PairedTeleportWarpsBetweenPads()
    {
        Fixture fx = CreateFixture(PairedTeleportSeed);
        try
        {
            DungeonFile dungeon = fx.Repo.ReadDungeon(fx.CampaignId, fx.TravelableDungeonId);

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

            Checks.Equal(TileCode.Chest, floor0.Get(5, 21), "floor 0 'C' at (5,21) — the barkeep chest overrides the former 'D' dead end");
            Checks.Equal(TileCode.Teleport, floor0.Get(6, 19), "floor 0 'T' at (6,19)");
            Checks.Equal(TileCode.StairsDown, floor0.Get(14, 13), "floor 0 'N' at (14,13)");
            Checks.Equal(TileCode.Teleport, floor0.Get(22, 12), "floor 0 'T' at (22,12)");
            Checks.Equal(TileCode.MonsterSpawn, floor0.Get(21, 7), "floor 0 'M' at (21,7)");
            Checks.Equal(TileCode.Entrance, floor0.Get(0, 11), "floor 0 'E' at (0,11)");
            Checks.Equal(TileCode.Exit, floor0.Get(15, 14), "floor 0 'X' at (15,14)");
            Checks.Equal(TileCode.MonsterSpawn, floor1.Get(23, 16), "floor 1 'M' at (23,16)");
            Checks.Equal(TileCode.MonsterSpawn, floor1.Get(9, 0), "floor 1 'M' at (9,0) — kept as a monster_party (the ≥8 guarantee)");
            Checks.Equal(TileCode.StairsUp, floor1.Get(11, 21), "floor 1 'U' at (11,21)");
            Checks.Equal(TileCode.MonsterSpawn, floor1.Get(23, 7), "floor 1 'M' at (23,7)");
            Checks.Equal(TileCode.MonsterSpawn, floor1.Get(14, 15), "floor 1 'M' at (14,15)");
            Checks.Equal(TileCode.Exit, floor1.Get(14, 19), "floor 1 'X' at (14,19)");

            // TWO 'T' cells — they pair with each other (no odd leftover).
            List<(int Floor, int X, int Y)> cells = CollectTeleportCells(dungeon);
            Checks.Equal(2, cells.Count, "the campaign carries exactly two 'T' cells");
            Checks.True(cells.Contains((0, 22, 12)) && cells.Contains((0, 6, 19)),
                "the 'T' cells are (0,22,12) and (0,6,19)");
            (int x, int y)? entrance = FindFirstTile(floor0, TileCode.Entrance);
            Checks.True(entrance is not null && entrance.Value == (0, 11),
                "floor 0's first 'E' (row-major) is (0,11)");

            // The reproduced D4 pairing: the two pads pair with each other.
            var pairs = ReproduceD4Pairs(dungeon);
            Checks.Equal(1, pairs.Count, "the reproduced pairing has exactly one pair");
            Checks.True(pairs.Count == 1
                    && new HashSet<(int Floor, int X, int Y)> { pairs[0].A, pairs[0].B }
                        .SetEquals(new[] { (0, 22, 12), (0, 6, 19) }),
                "the pair is (0,22,12) <-> (0,6,19) — the pads warp to each other");

            // Three flag placements (T2.2/D9): quest 1's pad flag + the barkeep's chest and poi flags.
            Checks.Equal(3, dungeon.Flags.Count, "the campaign file carries exactly three flag placements");
            FlagPlacement poi = dungeon.Flags.First(p => p.Name == "barkeeps_lost_locket_poi");
            Checks.Equal("poi", poi.Purpose, "the barkeep poi flag is poi-purpose");
            FlagPlacement pad = dungeon.Flags.First(p => p.Name == "recovered_chalice");
            Checks.Equal("recovered_chalice", pad.Name, "the pad flag is recovered_chalice");
            Checks.Equal("teleport", pad.Purpose, "the pad flag is teleport-purpose");
            Checks.Equal(0, pad.Floor, "the pad flag sits on floor 0");
            Checks.Equal(22, pad.X, "the pad flag sits at x 22");
            Checks.Equal(12, pad.Y, "the pad flag sits at y 12");
            Checks.True(pad.PartyId is null, "the pad flag carries no party id");
            FlagPlacement barkeep = dungeon.Flags.First(p => p.Name == "barkeeps_lost_locket");
            Checks.Equal("chest", barkeep.Purpose, "the barkeep flag is chest-purpose");
            Checks.Equal(0, barkeep.Floor, "the barkeep flag sits on floor 0");
            Checks.Equal(5, barkeep.X, "the barkeep flag sits at x 5");
            Checks.Equal(21, barkeep.Y, "the barkeep flag sits at y 21");
            Checks.True(barkeep.PartyId is null, "the barkeep flag carries no party id");

            var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
            {
                FloorIndex = 0,
                X = 22,
                Y = 11,
                Facing = (int)Direction.West,
            });
            runner.DrainEvents();
            int stepsBefore = runner.State.StepsTaken;

            StepResult result = runner.Move(Direction.South);
            Checks.Equal(StepResult.Moved, result, "paired teleport: stepping onto the 'T' cell moves");
            IReadOnlyList<TileEvent> events = runner.DrainEvents();
            Checks.Equal(2, events.Count, "paired teleport: the pad step emits exactly two events");
            Checks.True(events.Count == 2
                    && events[0].Kind == TileEventKind.FlagSet && events[0].Detail == "recovered_chalice"
                    && events[1].Kind == TileEventKind.Teleported
                    && events[1].Detail == "teleport 0:22,12 -> 0:6,19",
                "paired teleport: the events are [FlagSet recovered_chalice, Teleported \"teleport 0:22,12 -> 0:6,19\"]");
            Checks.Equal(0, runner.FloorIndex, "paired teleport: the warp stays on floor 0");
            Checks.Equal((6, 19), runner.Position, "paired teleport: the warp lands on the partner pad (6,19)");
            Checks.Equal(Direction.South, runner.Facing,
                "paired teleport: facing preserved — the move set it and the warp never touches it");
            Checks.Equal(stepsBefore + 1, runner.State.StepsTaken,
                "paired teleport: StepsTaken incremented once (the warp counts no extra step)");
            Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 22, 12)),
                "paired teleport: the pad cell key joins Visited");
            Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 6, 19)),
                "paired teleport: the partner pad cell key is visited");
            Checks.True(runner.State.Flags.Contains("recovered_chalice"),
                "paired teleport: recovered_chalice fired");

            // E-inertness: stepping onto 'E' fires nothing — the entrance is
            // a warp destination only (D4).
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
            Checks.Equal(15, WalkTour.CollectTargets(tourRunner.Dungeon).Count, "5153 tour: the tour collects 15 targets (incl. the barkeep poi)");
            Checks.Equal(329, tourRunner.State.StepsTaken, "5153 tour: StepsTaken is 329");
            Checks.Equal(1, tourRunner.State.OpenedChests.Count, "5153 tour: OpenedChests holds 1");
            Checks.Equal(0, tourRunner.State.UnlockedDoors.Count, "5153 tour: UnlockedDoors holds 0 (the former 'D' cell is now the chest)");
            Checks.Equal(8, tourRunner.State.ClearedCells.Count, "5153 tour: ClearedCells holds 8 (floor 1's (9,0) party is kept)");
            Checks.True(tourRunner.State.Flags.SequenceEqual(new[] { "barkeeps_lost_locket", "recovered_chalice" }),
                "5153 tour: the fired flags are barkeeps_lost_locket then recovered_chalice (probe fire order)");
            Checks.Equal(2, CountEventLines(transcript, TileEventKind.Teleported),
                "5153 tour: the transcript holds 2 Teleported lines");
            Checks.Equal(2, CountEventLines(transcript, TileEventKind.FlagSet),
                "5153 tour: the transcript holds 2 FlagSet lines");
            Checks.Equal(1, CountEventLines(transcript, TileEventKind.FloorChanged),
                "5153 tour: the transcript holds 1 FloorChanged line");
            Checks.Equal(1, tourRunner.FloorIndex, "5153 tour: the run ends on floor 1");
            Checks.Equal((23, 16), tourRunner.Position,
                "5153 tour: the run ends at (23,16) — the last monster target");
        }
        finally
        {
            CleanupTempRoot(fx.Root);
        }
    }


    /// <summary>
    /// D4 odd leftover (synthetic): a dungeon with exactly ONE 'T' cell
    /// pairs it destination-only with floor 0's first 'E' — stepping on the
    /// pad fires its teleport flag and warps to the entrance, while stepping
    /// onto 'E' itself fires nothing. No generated seed in the current
    /// layout has a lone 'T', so the pairing is exercised directly on a
    /// hand-built file instead of a probe pin.
    /// </summary>
    private static void OddLeftoverTeleportWarpsToTheEntrance()
    {
        var dungeon = new DungeonFile(
            Id: "dg_synthetic_odd",
            Name: "Synthetic Odd Leftover",
            ThemeId: "crypt",
            Level: 1,
            Seed: 99,
            EncounterRate: 0,
            CreatedDay: 1,
            Status: "accessible",
            Floors:
            [
                new FloorFile(
                    Index: 0,
                    Width: 5,
                    Height: 5,
                    Tiles: "#####\n#E..#\n#...#\n#..T#\n#####",
                    Features: []),
            ],
            Flags:
            [
                new FlagPlacement("leftover_flag", "teleport", 0, 3, 3, null),
            ]);

        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
        {
            X = 3, // approach cell (3,2), moving South onto the lone 'T'
            Y = 2,
            Facing = (int)Direction.West,
        });
        runner.DrainEvents();
        int stepsBefore = runner.State.StepsTaken;

        StepResult result = runner.Move(Direction.South);
        Checks.Equal(StepResult.Moved, result, "odd leftover: stepping onto the lone 'T' moves");
        IReadOnlyList<TileEvent> events = runner.DrainEvents();
        Checks.Equal(2, events.Count, "odd leftover: the pad step emits exactly two events");
        Checks.True(events.Count == 2
                && events[0].Kind == TileEventKind.FlagSet && events[0].Detail == "leftover_flag"
                && events[1].Kind == TileEventKind.Teleported
                && events[1].Detail == "teleport 0:3,3 -> 0:1,1",
            "odd leftover: the events are [FlagSet leftover_flag, Teleported \"teleport 0:3,3 -> 0:1,1\"]");
        Checks.Equal(0, runner.FloorIndex, "odd leftover: the warp stays on floor 0");
        Checks.Equal((1, 1), runner.Position, "odd leftover: the warp lands on the entrance (1,1)");
        Checks.Equal(Direction.South, runner.Facing,
            "odd leftover: facing preserved — the move set it and the warp never touches it");
        Checks.Equal(stepsBefore + 1, runner.State.StepsTaken,
            "odd leftover: StepsTaken incremented once (the warp counts no extra step)");
        Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 3, 3)),
            "odd leftover: the pad cell key joins Visited");
        Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 1, 1)),
            "odd leftover: the entrance cell key is visited");
        Checks.True(runner.State.Flags.Contains("leftover_flag"),
            "odd leftover: leftover_flag fired");

        // E-inertness: stepping onto 'E' fires nothing — the entrance is a
        // warp destination only (D4).
        var entranceRunner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with
        {
            X = 1, // approach cell (1,2), moving North onto 'E'
            Y = 2,
        });
        entranceRunner.DrainEvents();
        int entranceSteps = entranceRunner.State.StepsTaken;

        StepResult ontoE = entranceRunner.Move(Direction.North);
        Checks.Equal(StepResult.Moved, ontoE, "E-inertness: stepping onto 'E' moves");
        Checks.Equal(0, entranceRunner.DrainEvents().Count,
            "E-inertness: stepping onto 'E' fires zero events (destination-only — D4)");
        Checks.Equal((1, 1), entranceRunner.Position, "E-inertness: the party stands on 'E'");
        Checks.Equal(entranceSteps + 1, entranceRunner.State.StepsTaken,
            "E-inertness: StepsTaken incremented once");
        Checks.Equal(0, entranceRunner.State.Flags.Count,
            "E-inertness: no flag fires on 'E'");
    }


    /// <summary>
    /// The refined D8 travelable rule (D2), re-pinned per M9 (D-M9-1): a
    /// posted side quest locks its dungeon unless another referencing quest
    /// is unlocked (the story-gate escape). Records the divergence from the
    /// legacy two-field rule: once side quests are posted, the legacy first
    /// pick is NONE while the M9 rule picks dg_crypt_01.
    /// </summary>
    private static void RefinedTravelableRulePostedSideQuestStaysTravelable()
    {
        Fixture fx = CreateFixture(WalkSeed);
        try
        {
            WorldState world = fx.Repo.ReadWorld(fx.CampaignId);
            string quest1Dungeon = fx.Arc.Quests[0].Dungeon; // dg_crypt_01 (seed 4242)

            // (d) Stub-arc default: quest 1's dungeon stays travelable via
            // the story-gate escape, other story entries stay excluded by
            // their invisible quests, inline side dungeons are locked while
            // posted (D-M9-1).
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

            // M9: accepting an inline side quest unlocks its dungeon.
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

            // Recorded deviation: T2.1 pinned refined == legacy first pick;
            // T2.2's posted side quests flipped that — the legacy "hidden"
            // conjunct locks every side-referenced entry (quest 1's shared
            // file included), so the legacy first pick is NONE (both seeds)
            // while the M9 rule picks dg_crypt_01 via the story-gate escape.
            Checks.True(SelectTravelableDungeonLegacyTwoField(world) is null,
                "stub arc: the LEGACY two-field first pick is NONE once the posted side quests exist (the recorded T2.2 deviation, still true under M9)");

            // (a) Story-gate escape: a posted side quest on quest 1's
            // dungeon does not lock it — quest 1's visible+active row is the
            // unlocked reference. The legacy rule would lock it (no escape),
            // finding zero travelable dungeons (D2's rationale).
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

            // (b) An invisible story-quest reference excludes the dungeon
            // (forced variant: quest 1's row flipped invisible).
            var rows = new List<QuestEntry>(world.Quests);
            rows[0] = rows[0] with { Visible = false };
            WorldState invisibleQuest1 = world with { Quests = rows };
            Checks.True(!QuestOps.IsTravelable(invisibleQuest1, quest1Dungeon),
                "invisible story quest: quest 1's dungeon is excluded once its quest row is invisible");

            // (c) "accessible" is the only status the factory writes, so
            // "locked" stands in for any future non-accessible status — the
            // rule keys on != "accessible" only.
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


    /// <summary>A Guid-named temp-root path (NOT created — CreateFixture does).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "llm-rpg-poc2walk-" + Guid.NewGuid().ToString("N"));

    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>One seeded-campaign fixture: temp root, repository, campaign
    /// id, generated arc and the M9-rule travelable dungeon id.</summary>
    private sealed record Fixture(
        string Root,
        SaveRepository Repo,
        string CampaignId,
        StoryArcFile Arc,
        string TravelableDungeonId);

    /// <summary>Creates one fixture: temp root, fresh stub-arc campaign and
    /// the M9 travelable pick. Cleans the root up on failure.</summary>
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

    private static string MapFilePath(string root, string campaignId, string dungeonId) =>
        Path.Combine(root, "campaigns", campaignId, "dungeons", $"{dungeonId}.json");

    /// <summary>The D1 runtime state file, stored alongside — never inside — the map file.</summary>
    private static string StateFilePath(string root, string campaignId, string dungeonId) =>
        Path.Combine(root, "campaigns", campaignId, "dungeons", $"{dungeonId}.state.json");

    private static Grid ParseFloor(DungeonFile dungeon, int floor) =>
        Grid.FromRowStrings(dungeon.Floors[floor].Tiles.Split('\n'));


    /// <summary>Maps an orthogonal (dx, dy) delta to its <see cref="Direction"/>
    /// (D2 convention: N = y−1, E = x+1, S = y+1, W = x−1).</summary>
    private static Direction DirectionFromDelta(int dx, int dy) => (dx, dy) switch
    {
        (0, -1) => Direction.North,
        (1, 0) => Direction.East,
        (0, 1) => Direction.South,
        (-1, 0) => Direction.West,
        _ => throw new ArgumentException($"({dx}, {dy}) is not an orthogonal delta."),
    };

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

    /// <summary>First walkable non-locked-door 4-neighbor of (tx, ty) plus the
    /// direction toward it; the door guard keeps re-cross step-offs unblocked.</summary>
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

    /// <summary>Every 'T' cell across all floors, in the D4 deterministic order
    /// (floors 0..N-1, row-major within each).</summary>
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

    /// <summary>Mirrors the runner's D4 pairing: 'T' cells in deterministic
    /// order, shuffled with <c>SeededRng(Mix(seed, 31))</c>, paired
    /// consecutively; an odd leftover pairs with floor 0's first 'E'
    /// DESTINATION-ONLY (the entrance never warps).</summary>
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

    /// <summary>Mirror of the runner's D6 chest-name resolution: an unknown
    /// id falls back to the raw id; no entry or null ItemId → "unknown item".</summary>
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

    /// <summary>Counts transcript lines carrying <paramref name="kind"/>'s
    /// event, keying on the <c>": {Kind} — "</c> segment.</summary>
    private static int CountEventLines(List<string> transcript, TileEventKind kind) =>
        transcript.Count(line => line.Contains($": {kind} — ", StringComparison.Ordinal));

    /// <summary>The SHIPPED D8 travelable rule (WalkCommand.SelectTravelableDungeon
    /// ported; re-pinned per M9 — D-M9-1): the first index-order entry
    /// <see cref="QuestOps.IsTravelable"/> admits, or null.</summary>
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

    /// <summary>The LEGACY two-field D8 rule (pre-T2.1: index "accessible"
    /// AND no referencing quest <c>!Visible</c> OR status "hidden") — kept
    /// only to pin the refined-vs-legacy divergence (scenario 9): once side
    /// quests are posted, the legacy rule finds NO travelable dungeon.</summary>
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


    /// <summary>Per-target alignment budget (WalkCommand pin 5b): stairs hops
    /// before the target is skipped.</summary>
    private const int MaxAlignmentHops = 16;

    /// <summary>Per-target re-path budget (WalkCommand pin 5f): warps away
    /// from an unrelated cell force re-paths; past 8 the target is skipped.</summary>
    private const int MaxRepans = 8;

    /// <summary>Outcome of one alignment operation or path step (a skip's
    /// line is already recorded into the transcript).</summary>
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

    /// <summary>Walks the whole tour (WalkCommand's loop, pin 5), recording
    /// drained events; returns the skip count (done targets are silently
    /// skipped, not counted).</summary>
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

    /// <summary>Walks ONE tour target (WalkCommand's WalkTarget, pin 5):
    /// floor alignment, the direct path (strict BFS first, locked-allow
    /// second) and the step executor, with the re-path and alignment-hop
    /// budgets. Returns true when done, false when skipped.</summary>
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

            // Cross-floor teleports and stair arrivals can strand the runner
            // on the wrong floor.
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

            // The path was exhausted without a warp — the last cell IS the target.
            return true;
        }
    }

    /// <summary>One floor-alignment hop (WalkCommand's AlignOneHop, pins
    /// 5b/5h): walk to a stairs cell of the current floor leading toward the
    /// target floor, or apply the leave-and-reenter rule when standing on
    /// the only one.</summary>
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

        // Value-tuple FirstOrDefault would return (0,0) when standing on
        // the only stairs cell — search explicitly so that case falls
        // through to leave-and-reenter below.
        (int X, int Y)? stairsCell = null;
        foreach ((int X, int Y) cell in stairsCells)
        {
            if (cell != runner.Position) { stairsCell = cell; break; }
        }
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

        // Standing on the only stairs cell — leave-and-reenter (pin 5h).
        return LeaveAndReenter(runner, target, transcript);
    }

    /// <summary>The leave-and-reenter rule (WalkCommand's LeaveAndReenter,
    /// pin 5h): standing on the only stairs cell, try the four directions in
    /// N/E/S/W order — move off, then step back ONTO the cell so the warp
    /// fires; all blocked → skip.</summary>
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
                // Blocked — record any event it emitted (the D5 DoorLocked
                // note), then try the next direction.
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

    /// <summary>The step executor's path walk (WalkCommand's WalkPath, pins
    /// 5d–5g): move per direction (D5 key hand-off on BlockedLockedDoor,
    /// defensive skip on BlockedWall), drain + record events, run the D7
    /// monster check after every successful move, apply the warp rule.</summary>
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
                // D5 key hand-off: unlock the adjacent door, then re-issue
                // the move.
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

            // The runner's position is post-op — a stairs/teleport warp may
            // have moved it already.
            RecordEvents(runner, runner.DrainEvents(), DirLetter(dir), transcript);

            // D7: the monster check runs after EVERY successful move.
            SimulateVictoryIfNeeded(runner, transcript);

            // Warp rule: a warped step ends the walk — done (target reached)
            // or re-path from the new position.
            OpPhase? phase = WarpCheck(runner, target, floorBefore, posBefore, dir);
            if (phase.HasValue)
            {
                return phase.Value;
            }
        }

        // The path was exhausted without a warp — the last cell IS the target.
        return OpPhase.Completed;
    }

    /// <summary>The warp rule (WalkCommand's WarpCheck — position-based):
    /// compare the post-step floor/position against
    /// <c>posBefore + Delta(dir)</c>; a warp onto the target cell →
    /// <see cref="OpPhase.TargetDone"/>, elsewhere →
    /// <see cref="OpPhase.RePath"/>, no warp → null (path continues).</summary>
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

    /// <summary>The D7 monster check (WalkCommand's SimulateVictoryIfNeeded,
    /// pin 5d): fires <c>SimulateVictory()</c> on an uncleared MonsterSpawn /
    /// QuestTrigger cell and records its events with the Facing letter.</summary>
    private static void SimulateVictoryIfNeeded(DungeonRunner runner, List<string> transcript)
    {
        TileCode tile = runner.CurrentGrid.Get(runner.Position.X, runner.Position.Y);
        if ((tile == TileCode.MonsterSpawn || tile == TileCode.QuestTrigger) && runner.SimulateVictory())
        {
            RecordEvents(runner, runner.DrainEvents(), DirLetter(runner.Facing), transcript);
        }
    }

    /// <summary>The target-DONE rule (WalkCommand's IsTargetDone, pin 5a +
    /// refinement 1): a flag-bearing teleport target is done only when EVERY
    /// placed flag fired (a warp arrival visits but fires nothing — D4, so
    /// the caller re-approaches); every other target is done when its cell
    /// key is visited.</summary>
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

    /// <summary>True when <paramref name="target"/>'s tile is Teleport AND
    /// at least one flag sits on it (the cheap flag-scan runs first; the grid
    /// parse only runs for flag-bearing cells).</summary>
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

    /// <summary>Records one drained event per transcript line (WalkCommand's
    /// PrintEvents, pin 5e): <c>floor {F} ({x},{y}) dir {D}: {Kind} — {Detail}</c>.
    /// No paths/timestamps — the lines are byte-stable across roots.</summary>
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

    /// <summary>Records the skip line <c>skip: floor {F} ({x},{y}) {reason}</c>
    /// (WalkCommand's PrintSkip, pin 5); the caller counts the skip.</summary>
    private static void RecordSkip((int Floor, int X, int Y) target, string reason, List<string> transcript) =>
        transcript.Add($"skip: floor {target.Floor} ({target.X},{target.Y}) {reason}");
}
