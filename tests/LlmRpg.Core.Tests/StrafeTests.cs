using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// M13 T13.3 — DungeonRunner strafe surface tests (the smooth 3D dungeon
// navigation fix): StrafeLeft / StrafeRight move one cell perpendicular to
// the facing (LeftOf/RightOf cycle), preserve Facing, count StepsTaken,
// mark the destination Visited, fire the normal tile-event hooks (including
// blocked locked doors + unlocked-door crossing), refuse walls with zero
// state change, and stay deterministic across twin runners. The scene's
// Q/E controls delegate straight to these methods (the runner stays the
// single source of truth); no Core rendering concept is added.
public static class StrafeTests
{
    public static void Run()
    {
        LeftOfAndRightOfCoverTheFourCompassDirections();
        StrafePreservesFacingAndAdvancesState();
        StrafeWalksAllFourPerpendicularMappings();
        StrafeIntoWallBlocksWithNoStateChange();
        StrafeIntoLockedDoorBlocksUntilUnlocked();
        StrafeIsDeterministic();
    }

    /// <summary>
    /// The helper cycle: LeftOf is the 90° counter-clockwise neighbor
    /// (N→W→S→E→N), RightOf the 90° clockwise neighbor (N→E→S→W→N), they
    /// are inverses, and out-of-range casts throw.
    /// </summary>
    private static void LeftOfAndRightOfCoverTheFourCompassDirections()
    {
        Checks.Equal(Direction.West, DungeonRunner.LeftOf(Direction.North), "LeftOf(N) = W");
        Checks.Equal(Direction.South, DungeonRunner.LeftOf(Direction.West), "LeftOf(W) = S");
        Checks.Equal(Direction.East, DungeonRunner.LeftOf(Direction.South), "LeftOf(S) = E");
        Checks.Equal(Direction.North, DungeonRunner.LeftOf(Direction.East), "LeftOf(E) = N");

        Checks.Equal(Direction.East, DungeonRunner.RightOf(Direction.North), "RightOf(N) = E");
        Checks.Equal(Direction.South, DungeonRunner.RightOf(Direction.East), "RightOf(E) = S");
        Checks.Equal(Direction.West, DungeonRunner.RightOf(Direction.South), "RightOf(S) = W");
        Checks.Equal(Direction.North, DungeonRunner.RightOf(Direction.West), "RightOf(W) = N");

        foreach (Direction dir in new[] { Direction.North, Direction.East, Direction.South, Direction.West })
        {
            Checks.Equal(dir, DungeonRunner.RightOf(DungeonRunner.LeftOf(dir)),
                $"RightOf(LeftOf({dir})) = {dir}");
            Checks.Equal(dir, DungeonRunner.LeftOf(DungeonRunner.RightOf(dir)),
                $"LeftOf(RightOf({dir})) = {dir}");
        }

        bool threwLeft = false;
        try { _ = DungeonRunner.LeftOf((Direction)99); }
        catch (ArgumentOutOfRangeException) { threwLeft = true; }
        Checks.True(threwLeft, "LeftOf(undefined) throws ArgumentOutOfRangeException");

        bool threwRight = false;
        try { _ = DungeonRunner.RightOf((Direction)99); }
        catch (ArgumentOutOfRangeException) { threwRight = true; }
        Checks.True(threwRight, "RightOf(undefined) throws ArgumentOutOfRangeException");
    }

    /// <summary>
    /// From the open middle cell facing North: StrafeLeft steps West with
    /// Facing preserved, steps/visited updated and no tile events; the
    /// following StrafeRight returns East; a second StrafeRight steps East.
    /// </summary>
    private static void StrafePreservesFacingAndAdvancesState()
    {
        DungeonFile dungeon = OpenRoom();
        var runner = new DungeonRunner(dungeon, StartAt(2, 2, Direction.North));
        runner.DrainEvents();

        StepResult left = runner.StrafeLeft();
        Checks.Equal(StepResult.Moved, left, "strafe left: moves");
        Checks.Equal(1, runner.State.X, "strafe left: X moved West");
        Checks.Equal(2, runner.State.Y, "strafe left: Y unchanged");
        Checks.Equal(Direction.North, runner.Facing, "strafe left: Facing preserved (North)");
        Checks.Equal(1, runner.State.StepsTaken, "strafe left: StepsTaken incremented");
        Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 1, 2)),
            "strafe left: destination joins Visited");
        Checks.Equal(0, runner.DrainEvents().Count, "strafe left: plain floor fires no event");

        StepResult backRight = runner.StrafeRight();
        Checks.Equal(StepResult.Moved, backRight, "strafe right (return): moves");
        Checks.Equal(2, runner.State.X, "strafe right (return): X returned East");
        Checks.Equal(2, runner.State.Y, "strafe right (return): Y unchanged");
        Checks.Equal(Direction.North, runner.Facing, "strafe right (return): Facing preserved");
        Checks.Equal(2, runner.State.StepsTaken, "strafe right (return): StepsTaken incremented");

        StepResult right = runner.StrafeRight();
        Checks.Equal(StepResult.Moved, right, "strafe right: moves");
        Checks.Equal(3, runner.State.X, "strafe right: X moved East");
        Checks.Equal(2, runner.State.Y, "strafe right: Y unchanged");
        Checks.Equal(Direction.North, runner.Facing, "strafe right: Facing preserved");
        Checks.Equal(3, runner.State.StepsTaken, "strafe right: StepsTaken incremented");
        Checks.True(runner.State.Visited.Contains(DungeonCells.CellKey(0, 3, 2)),
            "strafe right: destination joins Visited");
    }

    /// <summary>
    /// The four facing → perpendicular mappings, each verified by a fresh
    /// runner at the room center (all four neighbors are open floor).
    /// </summary>
    private static void StrafeWalksAllFourPerpendicularMappings()
    {
        DungeonFile dungeon = OpenRoom();
        (Direction Facing, Direction Left, Direction Right)[] cases =
        [
            (Direction.North, Direction.West, Direction.East),
            (Direction.East, Direction.North, Direction.South),
            (Direction.South, Direction.East, Direction.West),
            (Direction.West, Direction.South, Direction.North),
        ];

        foreach ((Direction facing, Direction left, Direction right) in cases)
        {
            var leftRunner = new DungeonRunner(dungeon, StartAt(2, 2, facing));
            StepResult lr = leftRunner.StrafeLeft();
            (int ldx, int ldy) = DungeonRunner.Delta(left);
            Checks.Equal(StepResult.Moved, lr, $"strafe left facing {facing}: moves");
            Checks.Equal((2 + ldx, 2 + ldy), leftRunner.Position,
                $"strafe left facing {facing}: lands on the {left} cell");
            Checks.Equal(facing, leftRunner.Facing, $"strafe left facing {facing}: Facing preserved");

            var rightRunner = new DungeonRunner(dungeon, StartAt(2, 2, facing));
            StepResult rr = rightRunner.StrafeRight();
            (int rdx, int rdy) = DungeonRunner.Delta(right);
            Checks.Equal(StepResult.Moved, rr, $"strafe right facing {facing}: moves");
            Checks.Equal((2 + rdx, 2 + rdy), rightRunner.Position,
                $"strafe right facing {facing}: lands on the {right} cell");
            Checks.Equal(facing, rightRunner.Facing, $"strafe right facing {facing}: Facing preserved");
        }
    }

    /// <summary>
    /// Strafing into a wall (out-of-bounds counts too) returns BlockedWall
    /// with Every state field untouched and no event.
    /// </summary>
    private static void StrafeIntoWallBlocksWithNoStateChange()
    {
        DungeonFile dungeon = OpenRoom();
        // (1, 1) facing North: left is West → wall/out-of-bounds (0, 1).
        var runner = new DungeonRunner(dungeon, StartAt(1, 1, Direction.North));
        runner.DrainEvents();
        DungeonState before = runner.State;

        StepResult blockedLeft = runner.StrafeLeft();
        Checks.Equal(StepResult.BlockedWall, blockedLeft, "strafe left into wall: BlockedWall");
        ChecksAStateUnchanged(before, runner.State, "strafe left block");

        // (3, 1) facing East: right is South (open); use facing North at
        // (3, 1): right is East → wall (4, 1).
        var runner2 = new DungeonRunner(dungeon, StartAt(3, 1, Direction.North));
        runner2.DrainEvents();
        DungeonState before2 = runner2.State;

        StepResult blockedRight = runner2.StrafeRight();
        Checks.Equal(StepResult.BlockedWall, blockedRight, "strafe right into wall: BlockedWall");
        ChecksAStateUnchanged(before2, runner2.State, "strafe right block");
        Checks.Equal(0, runner2.DrainEvents().Count, "strafe right block: no tile event");
    }

    /// <summary>
    /// A locked door beside the facing blocks both strafes (BlockedLockedDoor
    /// + the DoorLocked event, zero state change); once the cell key joins
    /// UnlockedDoors the strafe crosses it (Moved, Facing preserved, no
    /// DoorLocked event), matching the forward-walk door contract.
    /// </summary>
    private static void StrafeIntoLockedDoorBlocksUntilUnlocked()
    {
        DungeonFile dungeon = RoomWithLockedDoorAt(1, 2);
        string doorKey = DungeonCells.CellKey(0, 1, 2);

        var lockedRunner = new DungeonRunner(dungeon, StartAt(2, 2, Direction.North));
        lockedRunner.DrainEvents();
        DungeonState before = lockedRunner.State;

        StepResult blocked = lockedRunner.StrafeLeft();
        Checks.Equal(StepResult.BlockedLockedDoor, blocked, "strafe into locked door: BlockedLockedDoor");
        ChecksAStateUnchanged(before, lockedRunner.State, "locked-door strafe block");
        IReadOnlyList<TileEvent> blockedEvents = lockedRunner.DrainEvents();
        Checks.Equal(1, blockedEvents.Count, "strafe into locked door: one DoorLocked event");
        Checks.Equal(TileEventKind.DoorLocked, blockedEvents[0].Kind,
            "strafe into locked door: event kind is DoorLocked");

        var unlockedRunner = new DungeonRunner(
            dungeon, StartAt(2, 2, Direction.North) with { UnlockedDoors = [doorKey] });
        unlockedRunner.DrainEvents();

        StepResult crossed = unlockedRunner.StrafeLeft();
        Checks.Equal(StepResult.Moved, crossed, "strafe through unlocked door: moves");
        Checks.Equal(1, unlockedRunner.State.X, "strafe through unlocked door: X = 1");
        Checks.Equal(2, unlockedRunner.State.Y, "strafe through unlocked door: Y = 2");
        Checks.Equal(Direction.North, unlockedRunner.Facing,
            "strafe through unlocked door: Facing preserved");
        Checks.Equal(0, unlockedRunner.DrainEvents().Count,
            "strafe through unlocked door: no event without a door flag placement");
    }

    /// <summary>
    /// Same sequence, same start state → identical final state JSON.
    /// </summary>
    private static void StrafeIsDeterministic()
    {
        DungeonFile dungeon = OpenRoom();
        var runnerA = new DungeonRunner(dungeon, StartAt(2, 2, Direction.North));
        var runnerB = new DungeonRunner(dungeon, StartAt(2, 2, Direction.North));

        foreach (var runner in new[] { runnerA, runnerB })
        {
            runner.StrafeLeft();
            runner.StrafeLeft();
            runner.StrafeRight();
            runner.StrafeLeft();
        }

        Checks.Equal(DungeonStateIo.ToJson(runnerA.State), DungeonStateIo.ToJson(runnerB.State),
            "strafe determinism: twin runners end with identical state JSON");
        Checks.Equal((1, 2), runnerA.Position, "strafe determinism: expected final position");
        Checks.Equal(Direction.North, runnerA.Facing, "strafe determinism: Facing preserved");
    }

    // ---- Helpers ----

    private static DungeonState StartAt(int x, int y, Direction facing) =>
        DungeonState.Spawn(OpenRoom()) with
        {
            X = x,
            Y = y,
            Facing = (int)facing,
        };

    /// <summary>A 5×5 walled room with an open 3×3 floor interior (E pasted at 2,2).</summary>
    private static DungeonFile OpenRoom()
    {
        const string tiles =
            "#####\n" +
            "#...#\n" +
            "#.E.#\n" +
            "#...#\n" +
            "#####";
        return Build(tiles);
    }

    /// <summary>The open room with the cell (<paramref name="x"/>, <paramref name="y"/>) turned into a locked door.</summary>
    private static DungeonFile RoomWithLockedDoorAt(int x, int y)
    {
        string[] rows =
        [
            "#####",
            "#...#",
            "#.E.#",
            "#...#",
            "#####",
        ];
        char[] row = rows[y].ToCharArray();
        row[x] = 'D';
        rows[y] = new string(row);
        return Build(string.Join("\n", rows));
    }

    private static DungeonFile Build(string tiles) =>
        new(
            "dg_strafe_test",
            "Strafe Test",
            "crypt",
            1,
            1234,
            12,
            1,
            "accessible",
            [new FloorFile(0, 5, 5, tiles, [])],
            []);

    private static void ChecksAStateUnchanged(DungeonState before, DungeonState after, string what)
    {
        Checks.Equal(before.X, after.X, $"{what}: X unchanged");
        Checks.Equal(before.Y, after.Y, $"{what}: Y unchanged");
        Checks.Equal(before.Facing, after.Facing, $"{what}: Facing unchanged");
        Checks.Equal(before.FloorIndex, after.FloorIndex, $"{what}: FloorIndex unchanged");
        Checks.Equal(before.StepsTaken, after.StepsTaken, $"{what}: StepsTaken unchanged");
        Checks.Equal(string.Join(",", before.Visited), string.Join(",", after.Visited),
            $"{what}: Visited unchanged");
        Checks.Equal(string.Join(",", before.Flags), string.Join(",", after.Flags),
            $"{what}: Flags unchanged");
    }
}
