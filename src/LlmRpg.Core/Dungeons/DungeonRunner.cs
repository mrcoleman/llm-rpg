using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Dungeons;

// DungeonRunner (spec D2 / §12.5 / §12.7): the runtime movement surface over
// an immutable DungeonFile plus a DungeonState. T1.3 implements movement
// only — Move resolves the ABSOLUTE 4-direction delta (N = y-1, E = x+1,
// S = y+1, W = x-1; no diagonals), rejects an out-of-bounds or Wall target
// (BlockedWall) and an unopened LockedDoor target (BlockedLockedDoor) with NO
// state change, and on success advances X/Y, sets Facing to the direction of
// the last successful move (D2 convention 0=N, 1=E, 2=S, 3=W — exactly the
// Direction enum's underlying values, so (Direction)state.Facing and (int)dir
// are the mappings), increments StepsTaken, and appends the destination cell
// key to Visited when absent. Runtime state lives in the state record, never
// in the grid (§12.7); the per-floor grids are parsed lazily and cached by
// floor index. T1.4 adds the tile-event half: a blocked locked-door move
// emits DoorLocked (D5 — the simulated key hand-off note), TryUnlockDoor
// unlocks the adjacent locked door, and the hook point inside Move resolves
// the destination tile (D6 chest open + chest flag, D5 door-crossing flag).
// T1.5 adds the stairs half (D3): moving onto a stairs tile transitions the
// party to the partner stairs tile of the adjacent floor — FloorIndex ± 1,
// facing preserved, FloorChanged event. T1.6 adds the teleport half (D4):
// the constructor precomputes the seeded teleport pairing (every 'T' cell
// across all floors, shuffled with SeededRng.Mix(seed, 31), consecutive
// entries paired — an odd leftover pairs with floor 0's 'E'), and stepping
// onto a 'T' tile fires its teleport-purpose flag (once-only) then warps to
// the pair partner — the floor may change, facing is preserved, no extra
// step is counted, and a Teleported event fires. T1.7 adds the monster /
// exit half (D7): stepping onto an 'M'/'Q' cell whose key is not in
// ClearedCells emits MonsterMarker (the party id resolves from the floor's
// monster_party feature entry first, else the monster-purpose flag
// placement, else "unknown"), SimulateVictory clears the cell (the key
// joins ClearedCells), fires a monster-purpose flag once and emits
// SimulatedVictory, and stepping onto an 'X' cell emits ExitReached. Events
// accumulate in an internal list the caller drains via DrainEvents.
// T1.8 adds the persistence half (D1 / §12.7): Load rehydrates a runner
// from the SaveRepository (the immutable map plus the .state.json runtime
// file — the reader's documented FileNotFoundException IS the first-entry
// existence check, falling back to DungeonState.Spawn), and Save writes
// ONLY the state file; the fired-flag merge into world.json (D12) stays
// the caller's job (T2.2's walk command / T3.5's scene) — the runner never
// touches world.json.
// T1.2 (M5) adds the §12.8 random-encounter state hook: RollEncounters arms
// EncounterInterval from DungeonEncounters.RollInterval (D3 — deterministic
// per campaign + dungeon; holds for the visit per D4) and resets the step
// counter; every successful Move/MoveBackward counts one step BEFORE the
// tile-event hook (stairs/teleport transitions never re-enter the counter),
// fires the step-counted RandomEncounter event when StepsSinceEncounter
// reaches EncounterInterval (detail "random encounter after {interval}
// steps — from around the corner"), then resets the counter. Blocked moves
// never count; interval 0 (un-rolled) never counts and never fires (the
// POC 2 behavior). The T1.2 promotions expose ResolveMonsterPartyId and
// FindFlagPlacement (was private FindPlacement) as public for T1.5 + the
// scenes.

/// <summary>
/// The four absolute movement directions (spec D2). The underlying values
/// are the D2 facing convention — 0=N, 1=E, 2=S, 3=W — so
/// <c>(Direction)state.Facing</c> and <c>(int)dir</c> are the mappings.
/// </summary>
public enum Direction
{
    /// <summary>Up the grid — y decreases by 1.</summary>
    North = 0,

    /// <summary>Right along the grid — x increases by 1.</summary>
    East = 1,

    /// <summary>Down the grid — y increases by 1.</summary>
    South = 2,

    /// <summary>Left along the grid — x decreases by 1.</summary>
    West = 3,
}

/// <summary>
/// The outcome of a <see cref="DungeonRunner.Move"/> call. Blocked outcomes
/// change no state at all (position, facing, steps, visited — everything).
/// </summary>
public enum StepResult
{
    /// <summary>The move succeeded; the state advanced.</summary>
    Moved,

    /// <summary>The target is out of bounds or a Wall; no state changed.</summary>
    BlockedWall,

    /// <summary>The target is a LockedDoor whose key is not unlocked yet; no state changed.</summary>
    BlockedLockedDoor,

    /// <summary>
    /// The target is an impassable floor hazard (water, sewage, pit, lava,
    /// mire or void); no state changed. These are floors, not walls — they
    /// block movement the same way for collision purposes.
    /// </summary>
    BlockedImpassable,
}

/// <summary>
/// The kind of a tile event — what the party just triggered on a tile
/// (spec D5 / D6, §11.2 flag purposes, §21.2). T1.4 produces
/// <see cref="ChestOpened"/>, <see cref="FlagSet"/>, <see
/// cref="DoorLocked"/> and <see cref="DoorUnlocked"/>, T1.5 adds <see
/// cref="FloorChanged"/>, T1.6 adds <see cref="Teleported"/>, and T1.7 adds
/// <see cref="MonsterMarker"/>, <see cref="SimulatedVictory"/> and <see
/// cref="ExitReached"/>. T1.2 (M5) adds <see cref="RandomEncounter"/> — the
/// §12.8 step-counted event (not a tile).
/// </summary>
public enum TileEventKind
{
    /// <summary>The party opened a chest (D6).</summary>
    ChestOpened,

    /// <summary>A quest flag fired at a tile (§11.2).</summary>
    FlagSet,

    /// <summary>A locked door blocked the party (D5).</summary>
    DoorLocked,

    /// <summary>A locked door was unlocked (D5).</summary>
    DoorUnlocked,

    /// <summary>The party used a teleport tile (T1.6).</summary>
    Teleported,

    /// <summary>The party changed floor via stairs (T1.5).</summary>
    FloorChanged,

    /// <summary>A monster marker tile triggered (T1.7).</summary>
    MonsterMarker,

    /// <summary>A simulated battle victory (T1.7).</summary>
    SimulatedVictory,

    /// <summary>The party reached the floor exit (T1.7).</summary>
    ExitReached,

    /// <summary>
    /// A random encounter fired after the rolled step interval (§12.8, T1.2)
    /// — step-counted, NOT a tile: the runner emits it and the caller
    /// decides what to do (battle composition/start).
    /// </summary>
    RandomEncounter,

    /// <summary>A point-of-interest tile was stepped on — detail carries the POI flag name.</summary>
    PointOfInterest,
}

/// <summary>
/// One tile event (plan §5): the kind plus a human-readable <see
/// cref="Detail"/> the harnesses render — the resolved item display name for
/// <see cref="TileEventKind.ChestOpened"/>, the flag name for <see
/// cref="TileEventKind.FlagSet"/>, cell-key messages for the door kinds,
/// and the pinned party / cell-key messages for the T1.7 kinds (<see
/// cref="MonsterMarker"/> / <see cref="SimulatedVictory"/> / <see
/// cref="ExitReached"/>), and the pinned "random encounter after {interval}
/// steps — from around the corner" message for the T1.2 <see
/// cref="TileEventKind.RandomEncounter"/> kind.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="Detail">Human-readable detail of the event.</param>
public readonly record struct TileEvent(TileEventKind Kind, string Detail);

/// <summary>
/// Moves a party through a dungeon (spec D2): the runtime half of the
/// movement surface, pairing an immutable <see cref="DungeonFile"/> with the
/// mutable <see cref="DungeonState"/>. The state is kept in a private field
/// and rebound via <c>with</c> records on every mutation, so
/// <see cref="State"/> is get-only and earlier state instances stay
/// untouched. Every floor's <see cref="Grid"/> is parsed at construction
/// (the D4 teleport pairing scans all floors) and cached by floor index — a
/// floor revisited after a stairs change reuses its cache — and <see
/// cref="CurrentGrid"/> always reflects <see cref="FloorIndex"/>. Tile
/// events accumulate in an internal list — the runner never auto-clears, the
/// caller drains via <see cref="DrainEvents"/> after each operation. T1.8
/// adds the persistence surface (D1 / §12.7): <see cref="Load"/>
/// rehydrates a runner from a <see cref="SaveRepository"/> (map + state
/// file, <see cref="DungeonState.Spawn"/> on the first entry) and <see
/// cref="Save"/> writes ONLY the state file — the runner stays
/// world.json-agnostic (D12's flag merge is the caller's job).
/// </summary>
public sealed class DungeonRunner
{
    private readonly DungeonFile _dungeon;
    private DungeonState _state;
    private readonly Dictionary<int, Grid> _grids = new();
    private readonly List<TileEvent> _events = [];

    // D4 (T1.6): the teleport pairing precomputed at construction — every
    // collected 'T' cell maps to its pair partner: T↔T pairs are mutual
    // (both cells are valid warp triggers); the odd leftover maps to the
    // floor-0 'E' cell, which is DESTINATION-ONLY (stepping onto 'E' fires
    // nothing — D4/§21.2: only teleport tiles warp). Cells without an entry
    // (a degenerate dungeon's unpaired leftover) never warp. See
    // BuildTeleportPairs.
    private readonly Dictionary<(int Floor, int X, int Y), (int Floor, int X, int Y)> _teleportPairs;

    /// <summary>
    /// Creates a runner pairing <paramref name="dungeon"/> with the current
    /// <paramref name="state"/> (the state object itself is never mutated —
    /// every mutation rebinds a new record via <c>with</c>). The constructor
    /// also precomputes the D4 teleport pairing (<see
    /// cref="BuildTeleportPairs"/>) from the dungeon's seed, so every
    /// instance over the same file pairs the 'T' cells identically.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="dungeon"/> or <paramref name="state"/> is
    /// null.
    /// </exception>
    public DungeonRunner(DungeonFile dungeon, DungeonState state)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        ArgumentNullException.ThrowIfNull(state);
        _dungeon = dungeon;
        _state = state;
        _teleportPairs = BuildTeleportPairs();
    }

    // ---- Persistence (D1 / §12.7 — T1.8) ----

    /// <summary>
    /// Loads the runner for <paramref name="dungeonId"/> of
    /// <paramref name="campaignId"/> (spec D1 / §12.7): the immutable map
    /// comes from <see cref="SaveRepository.ReadDungeon"/>, and the runtime
    /// state from <see cref="SaveRepository.ReadDungeonState"/> — when the
    /// state file does not exist the reader's documented <see
    /// cref="FileNotFoundException"/> IS the existence check (the runner
    /// has no path access to probe the file itself), and the first-entry
    /// fallback <see cref="DungeonState.Spawn"/> fires instead. The runner
    /// stays world.json-agnostic: the fired-flag merge into
    /// <c>world.json</c> (D12) is the caller's job.
    /// </summary>
    /// <param name="repo">The save repository holding the campaign files.</param>
    /// <param name="campaignId">The campaign id the dungeon lives under.</param>
    /// <param name="dungeonId">The dungeon id (the map file's name stem).</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="repo"/> is null.
    /// </exception>
    /// <exception cref="FileNotFoundException">
    /// Propagated from <see cref="SaveRepository.ReadDungeon"/> when the MAP
    /// file is missing — the state file's absence falls back to <see
    /// cref="DungeonState.Spawn"/> instead of throwing.
    /// </exception>
    public static DungeonRunner Load(SaveRepository repo, string campaignId, string dungeonId)
    {
        ArgumentNullException.ThrowIfNull(repo);
        DungeonFile dungeon = repo.ReadDungeon(campaignId, dungeonId);

        // D1: the state file's absence is the first-entry signal — the
        // reader's documented FileNotFoundException doubles as the existence
        // check (the runner has no path access).
        DungeonState state;
        try
        {
            state = repo.ReadDungeonState(campaignId, dungeonId);
        }
        catch (FileNotFoundException)
        {
            state = DungeonState.Spawn(dungeon);
        }

        return new DungeonRunner(dungeon, state);
    }

    /// <summary>
    /// Persists the current state (spec D1): writes ONLY the runtime state
    /// file <c>dungeons/&lt;dungeon_id&gt;.state.json</c> through <see
    /// cref="SaveRepository.WriteDungeonState"/> — the runner stays
    /// world.json-agnostic; the fired-flag merge into <c>world.json</c>
    /// (D12 — union, idempotent) is the caller's job (T2.2's walk command /
    /// T3.5's scene).
    /// </summary>
    /// <param name="repo">The save repository the state file lands under.</param>
    /// <param name="campaignId">The campaign id the state file lands under.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="repo"/> is null.
    /// </exception>
    public void Save(SaveRepository repo, string campaignId)
    {
        ArgumentNullException.ThrowIfNull(repo);
        repo.WriteDungeonState(campaignId, State);
    }

    /// <summary>The immutable map file the party traverses.</summary>
    public DungeonFile Dungeon => _dungeon;

    /// <summary>
    /// The current runtime state — mutated by <see cref="Move"/> via
    /// <c>with</c> rebinding, so this property is get-only.
    /// </summary>
    public DungeonState State => _state;

    /// <summary>The current floor file (tileset cell assignment included).</summary>
    public FloorFile CurrentFloor => _dungeon.Floors[_state.FloorIndex];

    /// <summary>The tileset index of the current floor's (x, y) cell (0 for single-tileset floors).</summary>
    public int TilesetIndexAt(int x, int y) => DungeonTilesets.IndexAt(CurrentFloor, x, y);

    /// <summary>The floor index the party stands on (from <see cref="State"/>).</summary>
    public int FloorIndex => _state.FloorIndex;

    /// <summary>The party's tile position (x, y) (from <see cref="State"/>).</summary>
    public (int X, int Y) Position => (_state.X, _state.Y);

    /// <summary>The direction of the last successful move (D2 facing).</summary>
    public Direction Facing => (Direction)_state.Facing;

    /// <summary>
    /// Arms the §12.8 random-encounter step counter for this visit (T1.2 /
    /// D3): sets <see cref="DungeonState.EncounterInterval"/> to
    /// <see cref="DungeonEncounters.RollInterval"/> for <paramref
    /// name="campaignSeed"/> + this dungeon — deterministic per campaign and
    /// dungeon (re-derived identically on every entry, including TPK
    /// re-entry) — and resets <see cref="DungeonState.StepsSinceEncounter"/>
    /// to 0. The interval holds for the visit (D4 — no per-encounter re-roll
    /// code ships). The dive-entry flow calls this on entry; an un-rolled
    /// state (interval 0) never counts steps and never fires.
    /// </summary>
    /// <param name="campaignSeed">The campaign seed the interval roll derives from.</param>
    public void RollEncounters(long campaignSeed)
    {
        _state = _state with
        {
            EncounterInterval = DungeonEncounters.RollInterval(campaignSeed, _dungeon),
            StepsSinceEncounter = 0,
        };
    }

    /// <summary>
    /// The parsed grid of the current floor — lazily parsed and cached per
    /// floor index (a revisited floor reuses its cache), always reflecting
    /// <see cref="FloorIndex"/>.
    /// </summary>
    public Grid CurrentGrid => GetGrid(_state.FloorIndex);

    /// <summary>
    /// Returns the cached grid of <paramref name="floorIndex"/>, parsing it
    /// from the floor's tile rows on first use.
    /// </summary>
    private Grid GetGrid(int floorIndex)
    {
        if (!_grids.TryGetValue(floorIndex, out Grid? grid))
        {
            FloorFile floor = _dungeon.Floors[floorIndex];
            grid = Grid.FromRowStrings(floor.Tiles.Split('\n'));
            _grids[floorIndex] = grid;
        }
        return grid;
    }

    /// <summary>
    /// Moves one step in <paramref name="dir"/> (spec D2). The target is the
    /// current position plus the direction's absolute delta; an
    /// out-of-bounds or <see cref="TileCode.Wall"/> target returns
    /// <see cref="StepResult.BlockedWall"/>, and a <see
    /// cref="TileCode.LockedDoor"/> whose cell key is absent from
    /// <see cref="DungeonState.UnlockedDoors"/> returns
    /// <see cref="StepResult.BlockedLockedDoor"/> — blocked outcomes change
    /// NO state at all (the blocked locked-door move still emits a <see
    /// cref="TileEventKind.DoorLocked"/> event — D5's simulated key
    /// hand-off note). On success the party moves (X/Y), Facing becomes
    /// <paramref name="dir"/>, StepsTaken increments, and the destination
    /// cell key joins <see cref="DungeonState.Visited"/> when absent,
    /// returning <see cref="StepResult.Moved"/>. The hook point then
    /// resolves the destination tile's events: a <see
    /// cref="TileCode.Chest"/> opens once (D6 — <see
    /// cref="TileEventKind.ChestOpened"/> + chest-purpose flag), and
    /// crossing an unlocked door (a <see cref="TileCode.Door"/> tile, or a
    /// <see cref="TileCode.LockedDoor"/> whose key is in
    /// <see cref="DungeonState.UnlockedDoors"/>) fires its door-purpose flag
    /// once (D5). A stairs destination (D3) instead transitions the party to
    /// the partner stairs tile of the adjacent floor — StairsDown lands on
    /// floor + 1's FIRST 'U' cell, StairsUp on floor − 1's FIRST 'N' cell
    /// (both row-major scans) — with facing preserved, StepsTaken NOT
    /// incremented again (the move already counted it), the arrival cell key
    /// joining <see cref="DungeonState.Visited"/>, and a <see
    /// cref="TileEventKind.FloorChanged"/> event carrying the pinned "floor
    /// {from} -&gt; floor {to}" detail. The partner is resolved BEFORE any
    /// state change — a missing partner throws <see
    /// cref="InvalidOperationException"/> (generation anomaly, zero state
    /// change) — and arrival never re-fires tile events (the transition sets
    /// the position directly, never re-entering the hook). A teleport
    /// destination (D4) instead fires the cell's teleport-purpose flag once
    /// (if one sits there) and warps to the cell's seeded pair partner —
    /// FloorIndex/X/Y jump to the partner (another floor included), facing
    /// is preserved, StepsTaken is NOT incremented again, the arrival cell
    /// key joins <see cref="DungeonState.Visited"/>, and a <see
    /// cref="TileEventKind.Teleported"/> event carries the pinned "teleport
    /// {source} -&gt; {partner}" cell-key detail; a cell with no pair entry
    /// stays put with the "no pair — stay" detail (no position change). A
    /// monster / quest destination (D7) instead emits the <see
    /// cref="TileEventKind.MonsterMarker"/> event when the cell key is not
    /// in <see cref="DungeonState.ClearedCells"/> yet (the cleared-cell
    /// guard suppresses re-steps), and an <see cref="TileCode.Exit"/>
    /// destination emits <see cref="TileEventKind.ExitReached"/> — no state
    /// change beyond the move itself (re-stepping re-fires). On the same
    /// success path the §12.8 encounter counter increments (interval &gt; 0
    /// only — BEFORE the tile-event hook, so stairs/teleport steps count
    /// exactly once) and when <see cref="DungeonState.StepsSinceEncounter"/>
    /// reaches <see cref="DungeonState.EncounterInterval"/> a <see
    /// cref="TileEventKind.RandomEncounter"/> event fires and the counter
    /// resets to 0 (T1.2; blocked moves never count).
    /// </summary>
    /// <param name="dir">The direction to move in.</param>
    /// <returns>The outcome of the move.</returns>
    public StepResult Move(Direction dir) => Step(dir, turnTo: true);

    /// <summary>
    /// Moves one step in the OPPOSITE direction of the current facing — the
    /// walk-mode BACKWARD step (the phase-3 controls rework's 3D-style
    /// "back" input): the party steps away from its facing WITHOUT turning
    /// around, so Facing is PRESERVED (D2's "Facing becomes dir" governs
    /// the direction the party FACES, not the direction it steps). Every
    /// other contract matches <see cref="Move"/>: the same blocked outcomes
    /// (no state change), the same StepsTaken / Visited updates and the
    /// same destination tile-event hooks.
    /// </summary>
    /// <returns>The outcome of the backward step.</returns>
    public StepResult MoveBackward() => Step(Opposite(Facing), turnTo: false);

    /// <summary>
    /// M13 T13.3 — the 3D-style walk-mode STRAFE-LEFT step: moves one cell
    /// to the LEFT of the current facing (North → West, West → South,
    /// South → East, East → North) WITHOUT turning around, so Facing is
    /// PRESERVED. Every other contract matches <see cref="Move"/> /
    /// <see cref="MoveBackward"/>: the same blocked outcomes (no state
    /// change), the same StepsTaken / Visited updates and the same
    /// destination tile-event hooks (doors, chests, stairs, teleports,
    /// monster markers, exit, encounters, flags). The probe is the same
    /// <see cref="Step"/> core with <c>turnTo: false</c> — the runner stays
    /// the single source of truth for movement, and the scene renders the
    /// strafe as a smooth sideways camera slide.
    /// </summary>
    /// <returns>The outcome of the strafe step.</returns>
    public StepResult StrafeLeft() => Step(LeftOf(Facing), turnTo: false);

    /// <summary>
    /// M13 T13.3 — the 3D-style walk-mode STRAFE-RIGHT step: moves one cell
    /// to the RIGHT of the current facing (North → East, East → South,
    /// South → West, West → North) WITHOUT turning around, so Facing is
    /// PRESERVED. Same contract as <see cref="StrafeLeft"/> (blocked
    /// outcomes, steps, visited, tile-event hooks, determinism).
    /// </summary>
    /// <returns>The outcome of the strafe step.</returns>
    public StepResult StrafeRight() => Step(RightOf(Facing), turnTo: false);

    /// <summary>The direction 90° counter-clockwise of <paramref name="dir"/> (North → West …).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dir"/> is not a defined direction.</exception>
    public static Direction LeftOf(Direction dir) => dir switch
    {
        Direction.North => Direction.West,
        Direction.West => Direction.South,
        Direction.South => Direction.East,
        Direction.East => Direction.North,
        _ => throw new ArgumentOutOfRangeException(nameof(dir),
            $"Direction {(int)dir} has no left neighbor (spec D2 defines N/E/S/W only)."),
    };

    /// <summary>The direction 90° clockwise of <paramref name="dir"/> (North → East …).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dir"/> is not a defined direction.</exception>
    public static Direction RightOf(Direction dir) => dir switch
    {
        Direction.North => Direction.East,
        Direction.East => Direction.South,
        Direction.South => Direction.West,
        Direction.West => Direction.North,
        _ => throw new ArgumentOutOfRangeException(nameof(dir),
            $"Direction {(int)dir} has no right neighbor (spec D2 defines N/E/S/W only)."),
    };

    /// <summary>
    /// The shared movement core of <see cref="Move"/> and
    /// <see cref="MoveBackward"/>: <paramref name="turnTo"/> decides
    /// whether a successful move sets Facing to the move direction (D2's
    /// Move contract) or preserves the current facing (the backward step).
    /// Everything else — the blocked outcomes, the stairs/teleport
    /// transitions and the tile-event hooks — is identical.
    /// </summary>
    private StepResult Step(Direction dir, bool turnTo)
    {
        (int dx, int dy) = Delta(dir);
        int tx = _state.X + dx;
        int ty = _state.Y + dy;
        Grid grid = CurrentGrid;

        // (a) Out of bounds → wall block (no state change).
        if (!grid.InBounds(tx, ty))
        {
            return StepResult.BlockedWall;
        }

        TileCode tile = grid.Get(tx, ty);

        // (b) Wall → blocked (no state change).
        if (tile == TileCode.Wall)
        {
            return StepResult.BlockedWall;
        }

        // (b2) Impassable floor hazard (water/sewage/pit/lava/mire/void) →
        // blocked, no state change. These are floor surfaces, not walls, so
        // they get their own result for scene feedback.
        if (TileRules.IsImpassableFloor(tile))
        {
            return StepResult.BlockedImpassable;
        }

        string key = DungeonCells.CellKey(_state.FloorIndex, tx, ty);

        // (c) Locked door without its key in UnlockedDoors → blocked (no state
        // change); D5 emits the DoorLocked event (the simulated key hand-off
        // note) before the blocked outcome.
        if (tile == TileCode.LockedDoor && !_state.UnlockedDoors.Contains(key))
        {
            _events.Add(new TileEvent(TileEventKind.DoorLocked,
                $"locked door {key} — simulated key hand-off (TryUnlockDoor)"));
            return StepResult.BlockedLockedDoor;
        }

        // (c2) Stairs anomaly guard (D3): a stairs destination resolves its
        // partner BEFORE any state change — the target floor must carry the
        // partner stairs tile (the generation guarantee: floors > 0 carry
        // 'U', floors < floorCount carry 'N'). A missing partner throws
        // InvalidOperationException naming floor/direction (generation
        // anomaly) with ZERO state change; the resolved arrival cell feeds
        // the transition in the tile-event hook below.
        (int partnerX, int partnerY)? stairsPartner = tile switch
        {
            TileCode.StairsDown => RequireStairsPartner(_state.FloorIndex + 1, TileCode.StairsUp, "down"),
            TileCode.StairsUp => RequireStairsPartner(_state.FloorIndex - 1, TileCode.StairsDown, "up"),
            _ => null,
        };

        // (d) Success: advance position, facing (a turnTo move only — the
        // backward step keeps it) and steps; mark the cell visited.
        _state = _state with
        {
            X = tx,
            Y = ty,
            Facing = turnTo ? (int)dir : _state.Facing,
            StepsTaken = _state.StepsTaken + 1,
        };
        if (!_state.Visited.Contains(key))
        {
            _state = _state with { Visited = [.. _state.Visited, key] };
        }

        // T1.2 / §12.8 / D3-D4: every successful step counts ONE toward the
        // encounter interval BEFORE the tile-event hook — the stairs/teleport
        // transitions in the hook never re-enter the counter, so those steps
        // count exactly once. Blocked outcomes returned above never reach
        // here; interval 0 (un-rolled — fresh Spawn, POC 2 behavior) never
        // counts.
        if (_state.EncounterInterval > 0)
        {
            _state = _state with { StepsSinceEncounter = _state.StepsSinceEncounter + 1 };
        }

        // TILE-EVENT HOOK (T1.4 + T1.5 + T1.6 + T1.7): destination-tile
        // event resolution — chest open (D6), door-crossing flag (D5),
        // stairs floor transitions (D3), teleport warps (D4), monster
        // markers (D7) and exit-reached (§21.2) fire here. The stairs and
        // teleport steps set the position DIRECTLY (ApplyStairsTransition /
        // ApplyTeleportWarp never re-enter this hook), so arrival on the
        // partner cell can never fire another FloorChanged, Teleported or
        // any other tile event.
        if (tile == TileCode.Chest)
        {
            ResolveChest(key, tx, ty);
        }
        else if (tile == TileCode.Door
                 || (tile == TileCode.LockedDoor && _state.UnlockedDoors.Contains(key)))
        {
            // D5: crossing an unlocked door (either kind) fires its
            // door-purpose flag once — re-crossing does not re-fire.
            TryFirePurposeFlag(_state.FloorIndex, tx, ty, "door");
        }
        else if (tile == TileCode.StairsDown && stairsPartner is (int ax, int ay))
        {
            // D3: the move onto the down-stairs completed — transition to
            // floor + 1, landing DIRECTLY on its first 'U' cell.
            ApplyStairsTransition(_state.FloorIndex + 1, ax, ay);
        }
        else if (tile == TileCode.StairsUp && stairsPartner is (int bx, int by))
        {
            // D3: the move onto the up-stairs completed — transition to
            // floor − 1, landing DIRECTLY on its first 'N' cell.
            ApplyStairsTransition(_state.FloorIndex - 1, bx, by);
        }
        else if (tile == TileCode.Teleport)
        {
            // D4: the move onto the teleport tile completed — fire its
            // teleport-purpose flag (once-only) then warp to the seeded
            // pair partner (the floor may change).
            ResolveTeleport(tx, ty);
        }
        else if (tile == TileCode.MonsterSpawn || tile == TileCode.QuestTrigger)
        {
            // D7: stepping onto an 'M'/'Q' cell emits the monster marker —
            // unless the cell is cleared already (the guard inside
            // ResolveMonsterMarker suppresses re-steps). Combat itself is
            // M5: the marker is all POC 2 renders (§21.2 — marker instead
            // of battle; the scene/CLI renders it, the runner stays UI-free).
            ResolveMonsterMarker(key, tx, ty);
        }
        else if (tile == TileCode.PointOfInterest)
        {
            ResolvePointOfInterest(key, tx, ty);
        }
        else if (tile == TileCode.Exit)
        {
            // §21.2 / D7: reaching the exit fires ExitReached — no state
            // change beyond the move itself; re-stepping re-fires (the
            // scene/CLI decides what to do with it).
            _events.Add(new TileEvent(TileEventKind.ExitReached, $"exit reached at {key}"));
        }

        // T1.2 / §12.8 / D4: the step counter reaching the visit's interval
        // fires the RandomEncounter event ("around the corner" — no tile
        // consumed) and resets the counter, so the next fire sits exactly one
        // interval later and the interval holds for the visit (D4 — no
        // re-roll here). Fires AFTER the destination tile's events (the tile
        // resolution lands first). The stairs/teleport transitions above
        // reuse `with` and preserve the counter fields.
        if (_state.EncounterInterval > 0 && _state.StepsSinceEncounter >= _state.EncounterInterval)
        {
            int interval = _state.EncounterInterval;
            _state = _state with { StepsSinceEncounter = 0 };
            _events.Add(new TileEvent(TileEventKind.RandomEncounter,
                $"random encounter after {interval} steps — from around the corner"));
        }

        return StepResult.Moved;
    }

    /// <summary>
    /// Rotates the party IN PLACE 90° clockwise (N→E→S→W→N — the D2 facing
    /// convention on the absolute grid, y grows south). Position, StepsTaken
    /// and Visited are unchanged and NO tile event fires (a turn is not a
    /// move); Facing persists through <see cref="Save"/> like every other
    /// state field. The phase-3 walk controls' right-turn key maps here.
    /// </summary>
    public void TurnRight()
    {
        Direction next = Facing switch
        {
            Direction.North => Direction.East,
            Direction.East => Direction.South,
            Direction.South => Direction.West,
            Direction.West => Direction.North,
            _ => throw new ArgumentOutOfRangeException(nameof(Facing),
                $"Facing {(int)Facing} is not a defined direction (spec D2 defines N/E/S/W only)."),
        };
        _state = _state with { Facing = (int)next };
    }

    /// <summary>
    /// Rotates the party IN PLACE 90° counter-clockwise (N→W→S→E→N — the
    /// inverse of <see cref="TurnRight"/>). Same contract as TurnRight: no
    /// position/steps/visited change, no tile event, Facing persists. The
    /// phase-3 walk controls' left-turn key maps here.
    /// </summary>
    public void TurnLeft()
    {
        Direction next = Facing switch
        {
            Direction.North => Direction.West,
            Direction.West => Direction.South,
            Direction.South => Direction.East,
            Direction.East => Direction.North,
            _ => throw new ArgumentOutOfRangeException(nameof(Facing),
                $"Facing {(int)Facing} is not a defined direction (spec D2 defines N/E/S/W only)."),
        };
        _state = _state with { Facing = (int)next };
    }

    /// <summary>
    /// Attempts to unlock the <see cref="TileCode.LockedDoor"/> in
    /// <paramref name="dir"/> (spec D5): valid only when the target cell from
    /// the current position is a locked door whose cell key is not in
    /// <see cref="DungeonState.UnlockedDoors"/> yet — the key joins the list
    /// and a <see cref="TileEventKind.DoorUnlocked"/> event fires. POC 2 has
    /// no NPC dialog, so this call *simulates* the §11.2 NPC key hand-off
    /// (the K key / walk-command step); unlocking fires NO flag — crossing
    /// the unlocked door does (D5). Any other target (out of bounds, a
    /// non-door tile, or an already-unlocked door) returns false with NO
    /// event and NO state change.
    /// </summary>
    /// <param name="dir">The direction of the door cell.</param>
    /// <returns>True when the door was unlocked; false otherwise.</returns>
    public bool TryUnlockDoor(Direction dir)
    {
        (int dx, int dy) = Delta(dir);
        int tx = _state.X + dx;
        int ty = _state.Y + dy;
        Grid grid = CurrentGrid;

        if (!grid.InBounds(tx, ty) || grid.Get(tx, ty) != TileCode.LockedDoor)
        {
            return false;
        }

        string key = DungeonCells.CellKey(_state.FloorIndex, tx, ty);
        if (_state.UnlockedDoors.Contains(key))
        {
            return false;
        }

        _state = _state with { UnlockedDoors = [.. _state.UnlockedDoors, key] };
        _events.Add(new TileEvent(TileEventKind.DoorUnlocked, $"unlocked door {key}"));
        return true;
    }

    /// <summary>
    /// Simulates the battle won on the cell the party stands on (spec D7 /
    /// §21.2's "simulate victory" button / §11.2's monster row — "Battle
    /// won" flips the flag): valid ONLY while the current position's tile is
    /// <see cref="TileCode.MonsterSpawn"/> or <see
    /// cref="TileCode.QuestTrigger"/> AND its cell key is not in <see
    /// cref="DungeonState.ClearedCells"/> yet — then (a) the key joins
    /// ClearedCells, (b) a monster-purpose <see cref="FlagPlacement"/> on
    /// the cell fires once (the <see cref="TileEventKind.FlagSet"/> event
    /// FIRST, when it fires), and (c) a <see
    /// cref="TileEventKind.SimulatedVictory"/> event fires LAST. POC 2 has
    /// no combat (M5), so this call *simulates* the victory — the runner
    /// stays UI-free (the scene/CLI renders the marker's "simulate victory"
    /// affordance). Any other case (a non-M/Q tile, an already-cleared
    /// cell) returns false with NO event and NO state change.
    /// </summary>
    /// <returns>True when the victory was simulated; false otherwise.</returns>
    public bool SimulateVictory()
    {
        TileCode tile = CurrentGrid.Get(_state.X, _state.Y);
        if (tile is not (TileCode.MonsterSpawn or TileCode.QuestTrigger or TileCode.PointOfInterest))
        {
            return false;
        }

        string key = DungeonCells.CellKey(_state.FloorIndex, _state.X, _state.Y);
        if (_state.ClearedCells.Contains(key))
        {
            return false; // D7: the cell is cleared — nothing to simulate.
        }

        // (a) The cell joins ClearedCells — the map file is NEVER mutated
        // (the cleared cell still reads M/Q/P on the grid; "renders as
        // floor" is a scene concern, T3.4).
        _state = _state with { ClearedCells = [.. _state.ClearedCells, key] };

        // (b) The purpose flag fires once (if one sits on the cell) —
        // FlagSet FIRST, the victory event last (pinned order).
        TryFirePurposeFlag(_state.FloorIndex, _state.X, _state.Y,
            tile == TileCode.PointOfInterest ? "poi" : "monster");

        // (c) The victory event fires last.
        _events.Add(new TileEvent(TileEventKind.SimulatedVictory, $"simulated victory at {key}"));
        return true;
    }

    /// <summary>
    /// Resolves a point-of-interest step: emits a
    /// <see cref="TileEventKind.PointOfInterest"/> event carrying the POI
    /// flag name unless the cell is already cleared. The scene shows the
    /// scripted POI dialogue and then either resolves the POI (no encounter)
    /// or starts a battle; victory later calls <see cref="SimulateVictory"/>
    /// to clear the cell and fire the POI flag.
    /// </summary>
    private void ResolvePointOfInterest(string key, int x, int y)
    {
        if (_state.ClearedCells.Contains(key))
        {
            return;
        }

        FlagPlacement? placement = FindFlagPlacement(_state.FloorIndex, x, y, "poi");
        _events.Add(new TileEvent(TileEventKind.PointOfInterest, placement?.Name ?? "poi"));
    }

    /// <summary>
    /// Returns a snapshot of the tile events accumulated since the last
    /// drain (in emission order) and clears the runner's internal list.
    /// Contract: the runner NEVER auto-clears — the caller drains after
    /// each operation (<see cref="Move"/>, <see cref="TryUnlockDoor"/>,
    /// …); events from earlier operations stay pending until drained.
    /// </summary>
    /// <returns>A copy of the pending events.</returns>
    public IReadOnlyList<TileEvent> DrainEvents()
    {
        TileEvent[] snapshot = [.. _events];
        _events.Clear();
        return snapshot;
    }

    /// <summary>
    /// The opposite direction (N↔S, E↔W).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="dir"/> is not a defined direction value.
    /// </exception>
    public static Direction Opposite(Direction dir) => dir switch
    {
        Direction.North => Direction.South,
        Direction.South => Direction.North,
        Direction.East => Direction.West,
        Direction.West => Direction.East,
        _ => throw new ArgumentOutOfRangeException(nameof(dir),
            $"Direction {(int)dir} has no opposite (spec D2 defines N/E/S/W only)."),
    };

    /// <summary>
    /// The (dx, dy) delta of <paramref name="dir"/> on the absolute grid
    /// axes: North = (0, -1), East = (1, 0), South = (0, 1), West = (-1, 0).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="dir"/> is not a defined direction value.
    /// </exception>
    public static (int dx, int dy) Delta(Direction dir) => dir switch
    {
        Direction.North => (0, -1),
        Direction.East => (1, 0),
        Direction.South => (0, 1),
        Direction.West => (-1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(dir),
            $"Direction {(int)dir} has no delta (spec D2 defines N/E/S/W only)."),
    };

    /// <summary>
    /// Resolves a chest step (spec D6): when the cell key is absent from
    /// <see cref="DungeonState.OpenedChests"/> the chest opens once — the
    /// key joins the list, a <see cref="TileEventKind.ChestOpened"/> event
    /// carries the feature's item display name, and the chest-purpose flag
    /// (if one sits on the cell) fires once. An already-opened chest is
    /// silent (no event, no re-fire).
    /// </summary>
    private void ResolveChest(string key, int x, int y)
    {
        if (_state.OpenedChests.Contains(key))
        {
            return; // D6: re-stepping an opened chest is silent.
        }

        _state = _state with { OpenedChests = [.. _state.OpenedChests, key] };
        _events.Add(new TileEvent(TileEventKind.ChestOpened, ResolveChestItemName(x, y)));
        TryFirePurposeFlag(_state.FloorIndex, x, y, "chest");
    }

    /// <summary>
    /// Resolves the chest item's display name at (x, y) on the current floor:
    /// the "chest" <see cref="FeatureEntry"/>'s ItemId through
    /// <see cref="ItemCatalog"/> (D6: an unknown id falls back to the raw id —
    /// never throws; no entry or a null ItemId → "unknown item").
    /// </summary>
    private string ResolveChestItemName(int x, int y)
    {
        FeatureEntry? entry = null;
        foreach (FeatureEntry feature in _dungeon.Floors[_state.FloorIndex].Features)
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
    /// Fires the <paramref name="purpose"/> flag placed at (x, y) on
    /// <paramref name="floor"/> (once-only): when a matching <see
    /// cref="FlagPlacement"/> exists and its name is not in <see
    /// cref="DungeonState.Flags"/> yet, the name joins the list and a <see
    /// cref="TileEventKind.FlagSet"/> event carries it. No placement or an
    /// already-fired name is silent.
    /// </summary>
    private void TryFirePurposeFlag(int floor, int x, int y, string purpose)
    {
        FlagPlacement? placement = FindFlagPlacement(floor, x, y, purpose);
        if (placement is null || _state.Flags.Contains(placement.Name))
        {
            return;
        }

        _state = _state with { Flags = [.. _state.Flags, placement.Name] };
        _events.Add(new TileEvent(TileEventKind.FlagSet, placement.Name));
    }

    /// <summary>
    /// The first <see cref="FlagPlacement"/> at (<paramref name="x"/>,
    /// <paramref name="y"/>) on <paramref name="floor"/> whose <see
    /// cref="FlagPlacement.Purpose"/> equals <paramref name="purpose"/>
    /// (ordinal string equality), or null when no placement sits there.
    /// Public since T1.2 (was private FindPlacement) — T1.5 + scene marker
    /// rendering consume it.
    /// </summary>
    /// <param name="floor">0-based floor index to search.</param>
    /// <param name="x">Tile x coordinate.</param>
    /// <param name="y">Tile y coordinate.</param>
    /// <param name="purpose">Flag purpose string ("chest", "door", "teleport", "monster").</param>
    public FlagPlacement? FindFlagPlacement(int floor, int x, int y, string purpose)
    {
        foreach (FlagPlacement placement in _dungeon.Flags)
        {
            if (placement.Floor == floor && placement.X == x && placement.Y == y
                && string.Equals(placement.Purpose, purpose, StringComparison.Ordinal))
            {
                return placement;
            }
        }
        return null;
    }

    /// <summary>
    /// D3 stairs validation: scans <paramref name="targetFloor"/> row-major
    /// (y outer, x inner — the <see cref="DungeonState.Spawn"/> convention)
    /// and returns the FIRST <paramref name="partner"/> cell — the arrival
    /// cell of the stairs-<paramref name="direction"/> transition.
    /// </summary>
    /// <param name="targetFloor">The floor index to scan (source floor ± 1).</param>
    /// <param name="partner">The partner stairs tile the floor must carry.</param>
    /// <param name="direction">The transition direction word ("down" / "up").</param>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="targetFloor"/> is out of range or carries
    /// no <paramref name="partner"/> tile — the stairs-<paramref
    /// name="direction"/> arrival partner is missing (generation anomaly).
    /// </exception>
    private (int X, int Y) RequireStairsPartner(int targetFloor, TileCode partner, string direction)
    {
        if (targetFloor >= 0 && targetFloor < _dungeon.Floors.Count)
        {
            Grid grid = GetGrid(targetFloor);
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    if (grid.Get(x, y) == partner)
                    {
                        return (x, y);
                    }
                }
            }
        }

        throw new InvalidOperationException(
            $"Floor {targetFloor} has no {partner} tile — the stairs-{direction} arrival partner " +
            $"for floor {_state.FloorIndex} (generation anomaly).");
    }

    /// <summary>
    /// Applies a D3 stairs transition: the party lands DIRECTLY on the
    /// partner stairs cell (<paramref name="ax"/>, <paramref
    /// name="ay"/>) of <paramref name="targetFloor"/> — <see
    /// cref="DungeonState.FloorIndex"/> advances, facing is PRESERVED
    /// (untouched), StepsTaken is NOT incremented again (the move already
    /// counted it), and the arrival cell key joins <see
    /// cref="DungeonState.Visited"/> when absent (consistent with <see
    /// cref="DungeonState.Spawn"/>, which marks the standing cell — T3.3's
    /// fog-of-war minimap). A <see cref="TileEventKind.FloorChanged"/> event
    /// carries the pinned "floor {from} -&gt; floor {to}" detail. The
    /// position is set directly — the transition never re-enters the
    /// tile-event hook — so arrival on the partner stairs tile can never
    /// fire another <see cref="TileEventKind.FloorChanged"/> or any other
    /// tile event.
    /// </summary>
    /// <param name="targetFloor">The floor index the party lands on.</param>
    /// <param name="ax">The partner stairs cell's x (pre-resolved by <see
    /// cref="RequireStairsPartner"/>).</param>
    /// <param name="ay">The partner stairs cell's y (pre-resolved by <see
    /// cref="RequireStairsPartner"/>).</param>
    private void ApplyStairsTransition(int targetFloor, int ax, int ay)
    {
        int from = _state.FloorIndex;
        _state = _state with
        {
            FloorIndex = targetFloor,
            X = ax,
            Y = ay,
        };
        string arrivalKey = DungeonCells.CellKey(targetFloor, ax, ay);
        if (!_state.Visited.Contains(arrivalKey))
        {
            _state = _state with { Visited = [.. _state.Visited, arrivalKey] };
        }
        _events.Add(new TileEvent(TileEventKind.FloorChanged, $"floor {from} -> floor {targetFloor}"));
    }

    /// <summary>
    /// Resolves a teleport step (spec D4): (a) fires the teleport-purpose
    /// flag placed on the SOURCE cell (the <see cref="TileCode.Teleport"/>
    /// tile just stepped on — once-only via <see
    /// cref="TryFirePurposeFlag"/>), then (b) warps to the cell's pair
    /// partner from the constructor's precomputed <see cref="_teleportPairs"/>
    /// lookup (may cross floors — <see cref="ApplyTeleportWarp"/> sets the
    /// position directly, facing preserved, the warp counts no extra step).
    /// A cell with no pair entry (a degenerate dungeon's unpaired odd
    /// leftover — generated dungeons always pair every 'T' cell) stays put:
    /// a <see cref="TileEventKind.Teleported"/> event carries the pinned
    /// "no pair — stay" detail and the position does not change beyond the
    /// move itself.
    /// </summary>
    /// <param name="tx">The source cell's x (the 'T' tile just stepped on).</param>
    /// <param name="ty">The source cell's y (the 'T' tile just stepped on).</param>
    private void ResolveTeleport(int tx, int ty)
    {
        int floor = _state.FloorIndex;

        // (a) The teleport flag sits on the SOURCE cell (the T tile just
        // stepped on) — fire it before the warp (once-only).
        TryFirePurposeFlag(floor, tx, ty, "teleport");

        // (b) Pair lookup: found → warp; not found → stay ("no pair — stay").
        (int Floor, int X, int Y) source = (floor, tx, ty);
        if (_teleportPairs.TryGetValue(source, out (int Floor, int X, int Y) partner))
        {
            ApplyTeleportWarp(source, partner);
        }
        else
        {
            _events.Add(new TileEvent(TileEventKind.Teleported, "no pair — stay"));
        }
    }

    /// <summary>
    /// Applies a D4 teleport warp: the party lands DIRECTLY on the pair
    /// <paramref name="partner"/> cell (which may sit on a DIFFERENT floor)
    /// — <see cref="DungeonState.FloorIndex"/> and X/Y jump to the partner,
    /// facing is PRESERVED (untouched), StepsTaken is NOT incremented again
    /// (the move already counted it), and the arrival cell key joins <see
    /// cref="DungeonState.Visited"/> when absent (the <see
    /// cref="ApplyStairsTransition"/> consistency — T3.3's fog-of-war
    /// minimap). A <see cref="TileEventKind.Teleported"/> event carries the
    /// pinned "teleport {sourceKey} -&gt; {partnerKey}" detail (both cell
    /// keys). The position is set directly — the warp never re-enters the
    /// tile-event hook — so arrival on the partner cell can never fire
    /// another <see cref="TileEventKind.Teleported"/> or any other tile
    /// event.
    /// </summary>
    /// <param name="source">The source cell (the 'T' tile just stepped on).</param>
    /// <param name="partner">The pair partner the party warps to.</param>
    private void ApplyTeleportWarp((int Floor, int X, int Y) source, (int Floor, int X, int Y) partner)
    {
        _state = _state with
        {
            FloorIndex = partner.Floor,
            X = partner.X,
            Y = partner.Y,
        };
        string partnerKey = DungeonCells.CellKey(partner.Floor, partner.X, partner.Y);
        if (!_state.Visited.Contains(partnerKey))
        {
            _state = _state with { Visited = [.. _state.Visited, partnerKey] };
        }
        string sourceKey = DungeonCells.CellKey(source.Floor, source.X, source.Y);
        _events.Add(new TileEvent(TileEventKind.Teleported, $"teleport {sourceKey} -> {partnerKey}"));
    }

    /// <summary>
    /// Resolves a monster / quest step (spec D7 / §21.2): stepping onto an
    /// 'M'/'Q' cell whose key is not in <see cref="DungeonState.ClearedCells"/>
    /// emits the <see cref="TileEventKind.MonsterMarker"/> event — the
    /// pinned "party {partyId} — combat TBD — simulate victory" detail,
    /// with the party id resolved by <see cref="ResolveMonsterPartyId"/>. A
    /// cleared cell re-emits nothing (the map file is never mutated —
    /// "renders as floor" is a scene concern, T3.4).
    /// </summary>
    /// <param name="key">The destination cell key (already built by <see
    /// cref="Move"/>).</param>
    /// <param name="tx">The destination cell's x.</param>
    /// <param name="ty">The destination cell's y.</param>
    private void ResolveMonsterMarker(string key, int x, int y)
    {
        if (_state.ClearedCells.Contains(key))
        {
            return; // D7: re-stepping a cleared cell is silent.
        }

        _events.Add(new TileEvent(TileEventKind.MonsterMarker,
            $"party {ResolveMonsterPartyId(x, y)} — combat TBD — simulate victory"));
    }

    /// <summary>
    /// Resolves the monster party id for the marker at (<paramref name="x"/>,
    /// <paramref name="y"/>) on the current floor (spec D7; public since T1.2
    /// — T1.5's tile-battle composition consumes it): the "monster_party"
    /// <see cref="FeatureEntry"/>'s PartyId first (the generator's dead-end
    /// 'M' cells AND the binder's 'Q' cells both carry one — for bound cells
    /// the feature and the placement carry the same id), then a
    /// monster-purpose <see cref="FlagPlacement"/>'s PartyId, else
    /// "unknown".
    /// </summary>
    /// <param name="x">Tile x coordinate on the current floor.</param>
    /// <param name="y">Tile y coordinate on the current floor.</param>
    /// <returns>The resolved party id, or "unknown" when no party is placed.</returns>
    public string ResolveMonsterPartyId(int x, int y)
    {
        foreach (FeatureEntry feature in _dungeon.Floors[_state.FloorIndex].Features)
        {
            if (feature.Kind == "monster_party" && feature.X == x && feature.Y == y
                && feature.PartyId is string partyId)
            {
                return partyId;
            }
        }

        FlagPlacement? placement = FindFlagPlacement(_state.FloorIndex, x, y, "monster")
            ?? FindFlagPlacement(_state.FloorIndex, x, y, "poi");
        if (placement?.PartyId is string placementPartyId)
        {
            return placementPartyId;
        }

        return "unknown";
    }

    /// <summary>
    /// Precomputes the D4 teleport pairing (T1.6): collects every <see
    /// cref="TileCode.Teleport"/> cell across all floors in deterministic
    /// order (floors 0..N-1, row-major within each floor — y outer, x
    /// inner), shuffles the list with <c>new SeededRng(SeededRng.Mix(dungeon.
    /// Seed, 31))</c>, and pairs consecutive entries ((0,1), (2,3), …).
    /// Both directions of a T↔T pair land in the lookup (both cells are
    /// Teleport tiles, so both are valid warp triggers). An odd leftover
    /// pairs with floor 0's FIRST 'E' cell (row-major scan — the <see
    /// cref="DungeonState.Spawn"/> entrance convention) DESTINATION-ONLY:
    /// the leftover warps to the entrance, but stepping onto 'E' itself
    /// fires nothing (D4: the warp trigger is stepping onto a 'T' tile;
    /// §21.2: "teleport tiles warp"). A degenerate dungeon without any
    /// floor-0 'E' leaves the leftover unpaired (never throws — the "no
    /// pair — stay" branch covers stepping onto it). Zero 'T' cells → an
    /// empty lookup (no warp can fire). Consecutive entries are always
    /// distinct and the 'E' leftover is an Entrance cell (never a Teleport
    /// cell), so a cell never pairs with itself.
    /// </summary>
    /// <returns>
    /// The (floor, x, y) → (floor, x, y) pair lookup — every entry's key is
    /// a collected 'T' cell; T↔T pairs are mutual, the entrance leftover is
    /// destination-only (no 'E' key).
    /// </returns>
    private Dictionary<(int Floor, int X, int Y), (int Floor, int X, int Y)> BuildTeleportPairs()
    {
        // Deterministic collection order: floors 0..N-1, row-major within
        // each floor (y outer, x inner).
        var cells = new List<(int Floor, int X, int Y)>();
        for (int floor = 0; floor < _dungeon.Floors.Count; floor++)
        {
            Grid grid = GetGrid(floor);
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

        var pairs = new Dictionary<(int Floor, int X, int Y), (int Floor, int X, int Y)>();
        if (cells.Count == 0)
        {
            return pairs; // No teleport tiles → no warp can fire.
        }

        // Seeded shuffle (D4: Mix(dungeon.Seed, 31)) — replayable pairing.
        new SeededRng(SeededRng.Mix(_dungeon.Seed, 31)).Shuffle(cells);

        // Pair consecutive entries: (0,1), (2,3), … — both directions (both
        // cells are 'T' tiles, so both are valid warp triggers).
        for (int i = 0; i + 1 < cells.Count; i += 2)
        {
            (int Floor, int X, int Y) a = cells[i];
            (int Floor, int X, int Y) b = cells[i + 1];
            pairs[a] = b;
            pairs[b] = a;
        }

        // Odd leftover → floor 0's first 'E' cell — DESTINATION-ONLY: the
        // leftover warps to the entrance, but stepping onto 'E' itself fires
        // nothing (D4: the warp trigger is stepping onto a 'T' tile; §21.2:
        // "teleport tiles warp" — no 'E' key lands in the lookup). No
        // floor-0 'E' (hand-built degenerate dungeon only) → leave the
        // leftover unpaired (the "no pair — stay" branch covers it — never
        // throws).
        if (cells.Count % 2 == 1 && FindEntranceCell() is (int entranceX, int entranceY))
        {
            (int Floor, int X, int Y) leftover = cells[^1];
            pairs[leftover] = (0, entranceX, entranceY);
        }

        return pairs;
    }

    /// <summary>
    /// Floor 0's FIRST <see cref="TileCode.Entrance"/> cell by row-major
    /// scan (y outer, x inner — the <see cref="DungeonState.Spawn"/>
    /// convention), or null when floor 0 carries none (the odd-leftover
    /// pairing has no partner then — see <see cref="BuildTeleportPairs"/>).
    /// </summary>
    private (int X, int Y)? FindEntranceCell()
    {
        Grid grid = GetGrid(0);
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == TileCode.Entrance)
                {
                    return (x, y);
                }
            }
        }
        return null;
    }
}
