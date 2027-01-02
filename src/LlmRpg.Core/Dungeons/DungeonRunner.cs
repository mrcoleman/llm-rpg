using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Dungeons;

// DungeonRunner (spec D2 / §12.5 / §12.7): the runtime movement surface over
// an immutable DungeonFile plus a DungeonState. Absolute 4-direction deltas
// (N = y-1, E = x+1, S = y+1, W = x-1; no diagonals); facing convention
// 0=N, 1=E, 2=S, 3=W (the Direction enum's underlying values). Runtime state
// lives in the state record, never in the grid (§12.7); tile events
// accumulate until the caller drains them (DrainEvents).

/// <summary>The four absolute movement directions (spec D2). The underlying values are the D2 facing convention — 0=N, 1=E, 2=S, 3=W — so (Direction)state.Facing and (int)dir are the mappings.</summary>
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

/// <summary>The outcome of a Move call. Blocked outcomes change no state at all (position, facing, steps, visited — everything).</summary>
public enum StepResult
{
    /// <summary>The move succeeded; the state advanced.</summary>
    Moved,

    /// <summary>The target is out of bounds or a Wall; no state changed.</summary>
    BlockedWall,

    /// <summary>The target is a LockedDoor whose key is not unlocked yet; no state changed.</summary>
    BlockedLockedDoor,

    /// <summary>The target is an impassable floor hazard (water, sewage, pit, lava, mire or void); no state changed. These are floors, not walls — they block movement the same way for collision purposes.</summary>
    BlockedImpassable,
}

/// <summary>The kind of a tile event — what the party just triggered on a tile (spec D5 / D6, §11.2 flag purposes, §21.2). RandomEncounter is the §12.8 step-counted event — not a tile.</summary>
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

    /// <summary>The party used a teleport tile (D4).</summary>
    Teleported,

    /// <summary>The party changed floor via stairs (D3).</summary>
    FloorChanged,

    /// <summary>A monster marker tile triggered (D7).</summary>
    MonsterMarker,

    /// <summary>A simulated battle victory (D7).</summary>
    SimulatedVictory,

    /// <summary>The party reached the floor exit (D7).</summary>
    ExitReached,

    /// <summary>A random encounter fired after the rolled step interval (§12.8) — step-counted, NOT a tile: the runner emits it and the caller decides what to do (battle composition/start).</summary>
    RandomEncounter,

    /// <summary>A point-of-interest tile was stepped on — detail carries the POI flag name.</summary>
    PointOfInterest,
}

/// <summary>One tile event (plan §5): the kind plus a human-readable Detail the harnesses render — resolved item display name for chests, flag names, and pinned cell-key / party messages for the door, stairs, teleport, monster, victory, exit and encounter kinds.</summary>
public readonly record struct TileEvent(TileEventKind Kind, string Detail);

/// <summary>Moves a party through a dungeon (spec D2): the runtime half of the movement surface, pairing an immutable DungeonFile with the mutable DungeonState. State is kept private and rebound via with records on every mutation, so State is get-only and earlier state instances stay untouched.</summary>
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

    /// <summary>Creates a runner pairing dungeon with the current state (never mutated — every mutation rebinds a new record via with), precomputing the D4 teleport pairing (BuildTeleportPairs) from the dungeon's seed so every instance over the same file pairs the 'T' cells identically.</summary>
    public DungeonRunner(DungeonFile dungeon, DungeonState state)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        ArgumentNullException.ThrowIfNull(state);
        _dungeon = dungeon;
        _state = state;
        _teleportPairs = BuildTeleportPairs();
    }

    /// <summary>Loads the runner for dungeonId of campaignId (spec D1 / §12.7): the immutable map comes from ReadDungeon, and the runtime state from ReadDungeonState — when the state file does not exist the reader's documented FileNotFoundException IS the existence check (the runner has no path access to probe the file itself), and the first-entry fallback Spawn fires instead. The runner stays world.json-agnostic: the fired-flag merge into world.json (D12) is the caller's job.</summary>
    /// <exception>Propagated from ReadDungeon when the MAP file is missing — the state file's absence falls back to Spawn instead of throwing.</exception>
    public static DungeonRunner Load(SaveRepository repo, string campaignId, string dungeonId)
    {
        ArgumentNullException.ThrowIfNull(repo);
        DungeonFile dungeon = repo.ReadDungeon(campaignId, dungeonId);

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

    /// <summary>Persists the current state (spec D1): writes ONLY the runtime state file dungeons/&lt;dungeon_id&gt;.state.json through WriteDungeonState — the runner stays world.json-agnostic; the fired-flag merge into world.json (D12 — union, idempotent) is the caller's job.</summary>
    public void Save(SaveRepository repo, string campaignId)
    {
        ArgumentNullException.ThrowIfNull(repo);
        repo.WriteDungeonState(campaignId, State);
    }

    /// <summary>The immutable map file the party traverses.</summary>
    public DungeonFile Dungeon => _dungeon;

    /// <summary>The current runtime state — mutated by Move via with rebinding, so this property is get-only.</summary>
    public DungeonState State => _state;

    /// <summary>The current floor file (tileset cell assignment included).</summary>
    public FloorFile CurrentFloor => _dungeon.Floors[_state.FloorIndex];

    /// <summary>The tileset index of the current floor's (x, y) cell (0 for single-tileset floors).</summary>
    public int TilesetIndexAt(int x, int y) => DungeonTilesets.IndexAt(CurrentFloor, x, y);

    /// <summary>The floor index the party stands on (from State).</summary>
    public int FloorIndex => _state.FloorIndex;

    /// <summary>The party's tile position (x, y) (from State).</summary>
    public (int X, int Y) Position => (_state.X, _state.Y);

    /// <summary>The direction of the last successful move (D2 facing).</summary>
    public Direction Facing => (Direction)_state.Facing;

    /// <summary>Arms the §12.8 random-encounter step counter for this visit (D3): sets EncounterInterval to RollInterval for campaignSeed + this dungeon — deterministic per campaign and dungeon (re-derived identically on every entry, TPK re-entry included) — and resets StepsSinceEncounter to 0. The interval holds for the visit (D4 — no per-encounter re-roll).</summary>
    public void RollEncounters(long campaignSeed)
    {
        _state = _state with
        {
            EncounterInterval = DungeonEncounters.RollInterval(campaignSeed, _dungeon),
            StepsSinceEncounter = 0,
        };
    }

    /// <summary>The roster at the persisted <see cref="DungeonState.NextEncounterPoolIndex"/>
    /// of the dungeon's encounter pool, or null when the pool is null/empty.
    /// The index is normalized modulo the pool length, so an out-of-range
    /// persisted value never throws.</summary>
    public PartyRoster? NextEncounterRoster()
    {
        if (_dungeon.EncounterPool is not { Count: > 0 } pool)
        {
            return null;
        }
        int index = ((_state.NextEncounterPoolIndex % pool.Count) + pool.Count) % pool.Count;
        return pool[index];
    }

    /// <summary>Advances <see cref="DungeonState.NextEncounterPoolIndex"/>
    /// by one modulo the pool length, via the same <c>with</c> rebinding as
    /// every other state mutation. A no-op when the pool is null/empty;
    /// never throws on exhaustion — the pool cycles as-is.</summary>
    public void AdvanceEncounterPool()
    {
        if (_dungeon.EncounterPool is not { Count: > 0 } pool)
        {
            return;
        }
        _state = _state with
        {
            NextEncounterPoolIndex = ((_state.NextEncounterPoolIndex + 1) % pool.Count + pool.Count) % pool.Count,
        };
    }

    /// <summary>The parsed grid of the current floor — lazily parsed and cached per floor index (a revisited floor reuses its cache), always reflecting FloorIndex.</summary>
    public Grid CurrentGrid => GetGrid(_state.FloorIndex);

    /// <summary>Returns the cached grid of floorIndex, parsing it from the floor's tile rows on first use.</summary>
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

    /// <summary>Moves one step in dir (spec D2). The target is the current position plus the direction's absolute delta.</summary>
    public StepResult Move(Direction dir) => Step(dir, turnTo: true);

    /// <summary>Walk-mode BACKWARD step: moves one step opposite the current facing WITHOUT turning around (Facing PRESERVED — D2's "Facing becomes dir" governs the direction the party FACES, not the direction it steps). Every other contract matches Move.</summary>
    public StepResult MoveBackward() => Step(Opposite(Facing), turnTo: false);

    /// <summary>Walk-mode STRAFE-LEFT (M13 T13.3): moves one cell to the LEFT of the current facing (North → West, West → South, South → East, East → North) WITHOUT turning around (Facing PRESERVED). Every other contract matches Move — the scene renders the strafe as a smooth sideways camera slide.</summary>
    public StepResult StrafeLeft() => Step(LeftOf(Facing), turnTo: false);

    /// <summary>Walk-mode STRAFE-RIGHT (M13 T13.3): moves one cell to the RIGHT of the current facing (North → East, East → South, South → West, West → North) WITHOUT turning around (Facing PRESERVED). Same contract as StrafeLeft.</summary>
    public StepResult StrafeRight() => Step(RightOf(Facing), turnTo: false);

    /// <summary>The direction 90° counter-clockwise of dir (North → West …).</summary>
    /// <exception>dir is not a defined direction.</exception>
    public static Direction LeftOf(Direction dir) => dir switch
    {
        Direction.North => Direction.West,
        Direction.West => Direction.South,
        Direction.South => Direction.East,
        Direction.East => Direction.North,
        _ => throw new ArgumentOutOfRangeException(nameof(dir),
            $"Direction {(int)dir} has no left neighbor (spec D2 defines N/E/S/W only)."),
    };

    /// <summary>The direction 90° clockwise of dir (North → East …).</summary>
    /// <exception>dir is not a defined direction.</exception>
    public static Direction RightOf(Direction dir) => dir switch
    {
        Direction.North => Direction.East,
        Direction.East => Direction.South,
        Direction.South => Direction.West,
        Direction.West => Direction.North,
        _ => throw new ArgumentOutOfRangeException(nameof(dir),
            $"Direction {(int)dir} has no right neighbor (spec D2 defines N/E/S/W only)."),
    };

    /// <summary>The shared movement core of Move and MoveBackward: turnTo decides whether a successful move sets Facing to the move direction (D2's Move contract) or preserves the current facing (the backward step). Everything else — the blocked outcomes, the stairs/teleport transitions and the tile-event hooks — is identical.</summary>
    private StepResult Step(Direction dir, bool turnTo)
    {
        (int dx, int dy) = Delta(dir);
        int tx = _state.X + dx;
        int ty = _state.Y + dy;
        Grid grid = CurrentGrid;

        if (!grid.InBounds(tx, ty))
        {
            return StepResult.BlockedWall;
        }

        TileCode tile = grid.Get(tx, ty);

        if (tile == TileCode.Wall)
        {
            return StepResult.BlockedWall;
        }

        if (TileRules.IsImpassableFloor(tile))
        {
            return StepResult.BlockedImpassable;
        }

        string key = DungeonCells.CellKey(_state.FloorIndex, tx, ty);

        if (tile == TileCode.LockedDoor && !_state.UnlockedDoors.Contains(key))
        {
            _events.Add(new TileEvent(TileEventKind.DoorLocked,
                $"locked door {key} — simulated key hand-off (TryUnlockDoor)"));
            return StepResult.BlockedLockedDoor;
        }

        // D3 stairs anomaly guard: a stairs destination resolves its partner
        // BEFORE any state change (the generation guarantee: floors > 0
        // carry 'U', floors < floorCount carry 'N'). A missing partner throws
        // InvalidOperationException with ZERO state change; the resolved
        // arrival cell feeds the transition in the tile-event hook below.
        (int partnerX, int partnerY)? stairsPartner = tile switch
        {
            TileCode.StairsDown => RequireStairsPartner(_state.FloorIndex + 1, TileCode.StairsUp, "down"),
            TileCode.StairsUp => RequireStairsPartner(_state.FloorIndex - 1, TileCode.StairsDown, "up"),
            _ => null,
        };

        // Success: advance position, facing (a turnTo move only — the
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

        // §12.8 / D3-D4: every successful step counts ONE toward the
        // encounter interval BEFORE the tile-event hook — the
        // stairs/teleport transitions never re-enter the counter, so those
        // steps count exactly once. Blocked outcomes never reach here;
        // interval 0 (un-rolled) never counts.
        if (_state.EncounterInterval > 0)
        {
            _state = _state with { StepsSinceEncounter = _state.StepsSinceEncounter + 1 };
        }

        // Tile-event hook: destination-tile event resolution — chest open
        // (D6), door-crossing flag (D5), stairs floor transitions (D3),
        // teleport warps (D4), monster markers (D7) and exit-reached
        // (§21.2) fire here. The stairs and teleport steps set the position
        // DIRECTLY (ApplyStairsTransition / ApplyTeleportWarp never re-enter
        // this hook), so arrival on the partner cell can never fire another
        // tile event.
        if (tile == TileCode.Chest)
        {
            ResolveChest(key, tx, ty);
        }
        else if (tile == TileCode.Door
                 || (tile == TileCode.LockedDoor && _state.UnlockedDoors.Contains(key)))
        {
            TryFirePurposeFlag(_state.FloorIndex, tx, ty, "door");
        }
        else if (tile == TileCode.StairsDown && stairsPartner is (int ax, int ay))
        {
            ApplyStairsTransition(_state.FloorIndex + 1, ax, ay);
        }
        else if (tile == TileCode.StairsUp && stairsPartner is (int bx, int by))
        {
            ApplyStairsTransition(_state.FloorIndex - 1, bx, by);
        }
        else if (tile == TileCode.Teleport)
        {
            ResolveTeleport(tx, ty);
        }
        else if (tile == TileCode.MonsterSpawn || tile == TileCode.QuestTrigger)
        {
            // D7: the marker is all the runner emits for 'M'/'Q' cells —
            // combat is the scene's job (§21.2 — marker instead of battle;
            // the runner stays UI-free). The cleared-cell guard inside
            // ResolveMonsterMarker suppresses re-steps.
            ResolveMonsterMarker(key, tx, ty);
        }
        else if (tile == TileCode.PointOfInterest)
        {
            ResolvePointOfInterest(key, tx, ty);
        }
        else if (tile == TileCode.Exit)
        {
            _events.Add(new TileEvent(TileEventKind.ExitReached, $"exit reached at {key}"));
        }

        // §12.8 / D4: reaching the visit's interval fires the RandomEncounter
        // event ("around the corner" — no tile consumed) and resets the
        // counter, so the next fire sits exactly one interval later (D4 — no
        // re-roll here). Fires AFTER the destination tile's events land; the
        // stairs/teleport transitions above rebind with `with` and preserve
        // the counter fields.
        if (_state.EncounterInterval > 0 && _state.StepsSinceEncounter >= _state.EncounterInterval)
        {
            int interval = _state.EncounterInterval;
            _state = _state with { StepsSinceEncounter = 0 };
            _events.Add(new TileEvent(TileEventKind.RandomEncounter,
                $"random encounter after {interval} steps — from around the corner"));
        }

        return StepResult.Moved;
    }

    /// <summary>Rotates the party IN PLACE 90° clockwise (N→E→S→W→N — the D2 facing convention on the absolute grid, y grows south). Position, StepsTaken and Visited are unchanged and NO tile event fires (a turn is not a move); Facing persists through Save like every other state field.</summary>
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

    /// <summary>Rotates the party IN PLACE 90° counter-clockwise (N→W→S→E→N — the inverse of TurnRight). Same contract as TurnRight: no position/steps/visited change, no tile event, Facing persists.</summary>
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

    /// <summary>Attempts to unlock the LockedDoor in dir (spec D5): valid only when the target cell is a locked door not in UnlockedDoors yet — the key joins the list and a DoorUnlocked event fires. Unlocking fires NO flag — crossing the unlocked door does (D5).</summary>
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

    /// <summary>Simulates the battle won on the cell the party stands on (spec D7 / §21.2 / §11.2's "Battle won"): valid ONLY while the current tile is MonsterSpawn, QuestTrigger or PointOfInterest AND its cell key is not in ClearedCells yet — then the key joins ClearedCells, a monster/POI-purpose flag fires (the FlagSet event FIRST, when it fires), and the SimulatedVictory event fires LAST (pinned order). Any other case returns false with NO event and NO state change.</summary>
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
            return false;
        }

        // The map file is NEVER mutated — the cleared cell still reads M/Q/P
        // on the grid ("renders as floor" is a scene concern).
        _state = _state with { ClearedCells = [.. _state.ClearedCells, key] };

        TryFirePurposeFlag(_state.FloorIndex, _state.X, _state.Y,
            tile == TileCode.PointOfInterest ? "poi" : "monster");

        _events.Add(new TileEvent(TileEventKind.SimulatedVictory, $"simulated victory at {key}"));
        return true;
    }

    /// <summary>Resolves a point-of-interest step: emits a PointOfInterest event carrying the POI flag name unless the cell is already cleared. The scene shows the scripted POI dialogue and then either resolves the POI (no encounter) or starts a battle; victory later calls SimulateVictory to clear the cell and fire the POI flag.</summary>
    private void ResolvePointOfInterest(string key, int x, int y)
    {
        if (_state.ClearedCells.Contains(key))
        {
            return;
        }

        FlagPlacement? placement = FindFlagPlacement(_state.FloorIndex, x, y, "poi");
        _events.Add(new TileEvent(TileEventKind.PointOfInterest, placement?.Name ?? "poi"));
    }

    /// <summary>Returns a snapshot of the tile events accumulated since the last drain (in emission order) and clears the runner's internal list. Contract: the runner NEVER auto-clears — the caller drains after each operation; events from earlier operations stay pending until drained.</summary>
    public IReadOnlyList<TileEvent> DrainEvents()
    {
        TileEvent[] snapshot = [.. _events];
        _events.Clear();
        return snapshot;
    }

    /// <summary>The opposite direction (N↔S, E↔W).</summary>
    /// <exception>dir is not a defined direction.</exception>
    public static Direction Opposite(Direction dir) => dir switch
    {
        Direction.North => Direction.South,
        Direction.South => Direction.North,
        Direction.East => Direction.West,
        Direction.West => Direction.East,
        _ => throw new ArgumentOutOfRangeException(nameof(dir),
            $"Direction {(int)dir} has no opposite (spec D2 defines N/E/S/W only)."),
    };

    /// <summary>The (dx, dy) delta of dir on the absolute grid axes: North = (0, -1), East = (1, 0), South = (0, 1), West = (-1, 0).</summary>
    /// <exception>dir is not a defined direction.</exception>
    public static (int dx, int dy) Delta(Direction dir) => dir switch
    {
        Direction.North => (0, -1),
        Direction.East => (1, 0),
        Direction.South => (0, 1),
        Direction.West => (-1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(dir),
            $"Direction {(int)dir} has no delta (spec D2 defines N/E/S/W only)."),
    };

    /// <summary>Resolves a chest step (spec D6): when the cell key is absent from OpenedChests the chest opens once — the key joins the list, a ChestOpened event carries the feature's item display name, and the chest-purpose flag (if one sits on the cell) fires once. An already-opened chest is silent (no event, no re-fire).</summary>
    private void ResolveChest(string key, int x, int y)
    {
        if (_state.OpenedChests.Contains(key))
        {
            return;
        }

        _state = _state with { OpenedChests = [.. _state.OpenedChests, key] };
        _events.Add(new TileEvent(TileEventKind.ChestOpened, ResolveChestItemName(x, y)));
        TryFirePurposeFlag(_state.FloorIndex, x, y, "chest");
    }

    /// <summary>Resolves the chest item's display name at (x, y) on the current floor: the "chest" FeatureEntry's ItemId through ItemCatalog (D6: an unknown id falls back to the raw id — never throws; no entry or a null ItemId → "unknown item").</summary>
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

    /// <summary>Fires the purpose flag placed at (x, y) on floor (once-only): when a matching FlagPlacement exists and its name is not in Flags yet, the name joins the list and a FlagSet event carries it. No placement or an already-fired name is silent.</summary>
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

    /// <summary>The first FlagPlacement at (x, y) on floor whose Purpose equals purpose (ordinal string equality), or null when no placement sits there. Purposes: "chest", "door", "teleport", "monster", "poi".</summary>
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

    /// <summary>D3 stairs validation: scans targetFloor row-major (y outer, x inner — the Spawn convention) and returns the FIRST partner cell — the arrival cell of the stairs-direction transition.</summary>
    /// <exception>Thrown when targetFloor is out of range or carries no partner tile (generation anomaly).</exception>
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

    /// <summary>Applies a D3 stairs transition: the party lands DIRECTLY on the partner stairs cell (ax, ay) of targetFloor. Facing is PRESERVED, StepsTaken is NOT incremented again (the move already counted it), and the arrival cell key joins Visited when absent (consistent with Spawn, which marks the standing cell — the fog-of-war minimap).</summary>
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

    /// <summary>Resolves a teleport step (spec D4): fires the teleport-purpose flag placed on the SOURCE cell (the Teleport tile just stepped on — once-only via TryFirePurposeFlag), then warps to the cell's pair partner from the precomputed _teleportPairs lookup (may cross floors). A cell with no pair entry (a degenerate dungeon's unpaired odd leftover — generated dungeons always pair every 'T' cell) stays put: a Teleported event carries the pinned "no pair — stay" detail and the position does not change beyond the move itself.</summary>
    private void ResolveTeleport(int tx, int ty)
    {
        int floor = _state.FloorIndex;

        TryFirePurposeFlag(floor, tx, ty, "teleport");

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

    /// <summary>Applies a D4 teleport warp: the party lands DIRECTLY on the pair partner cell (which may sit on a DIFFERENT floor). Facing is PRESERVED, StepsTaken is NOT incremented again (the move already counted it), and the arrival cell key joins Visited when absent (the ApplyStairsTransition consistency — the fog-of-war minimap).</summary>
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

    /// <summary>Resolves a monster / quest step (spec D7 / §21.2): stepping onto an 'M'/'Q' cell whose key is not in ClearedCells emits the MonsterMarker event — the pinned "party {partyId} — combat TBD — simulate victory" detail, with the party id resolved by ResolveMonsterPartyId. A cleared cell re-emits nothing (the map file is never mutated — "renders as floor" is a scene concern).</summary>
    private void ResolveMonsterMarker(string key, int x, int y)
    {
        if (_state.ClearedCells.Contains(key))
        {
            return;
        }

        _events.Add(new TileEvent(TileEventKind.MonsterMarker,
            $"party {ResolveMonsterPartyId(x, y)} — combat TBD — simulate victory"));
    }

    /// <summary>Resolves the persisted party roster at (x, y) on the current
    /// floor: the "monster_party" FeatureEntry's Roster first, then a
    /// monster/poi-purpose FlagPlacement's Roster (POI placements carry
    /// rosters; quest Monster placements keep theirs on the feature).
    /// Null when no roster is persisted at the cell (legacy file).</summary>
    public PartyRoster? ResolvePartyRoster(int x, int y)
    {
        foreach (FeatureEntry feature in _dungeon.Floors[_state.FloorIndex].Features)
        {
            if (feature.Kind == "monster_party" && feature.X == x && feature.Y == y
                && feature.Roster is PartyRoster roster)
            {
                return roster;
            }
        }

        FlagPlacement? placement = FindFlagPlacement(_state.FloorIndex, x, y, "monster")
            ?? FindFlagPlacement(_state.FloorIndex, x, y, "poi");
        return placement?.Roster;
    }

    /// <summary>Resolves the monster party id for the marker at (x, y) on the current floor (spec D7): the template id of the persisted roster when one is present (<see cref="ResolvePartyRoster"/>), otherwise the legacy string lookup — the "monster_party" FeatureEntry's PartyId first (the generator's dead-end 'M' cells AND the binder's 'Q' cells both carry one — for bound cells the feature and the placement carry the same id), then a monster/poi-purpose FlagPlacement's PartyId, else "unknown".</summary>
    public string ResolveMonsterPartyId(int x, int y)
    {
        if (ResolvePartyRoster(x, y) is PartyRoster roster)
        {
            return roster.TemplateId;
        }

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

    /// <summary>Precomputes the D4 teleport pairing: collects every Teleport cell across all floors in deterministic order (floors 0..N-1, row-major within each floor — y outer, x inner), shuffles the list with new SeededRng(SeededRng.Mix(dungeon. Seed, 31)), and pairs consecutive entries ((0,1), (2,3), …).</summary>
    private Dictionary<(int Floor, int X, int Y), (int Floor, int X, int Y)> BuildTeleportPairs()
    {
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
            return pairs;
        }

        // Seeded shuffle (D4: Mix(dungeon.Seed, 31)) — replayable pairing.
        new SeededRng(SeededRng.Mix(_dungeon.Seed, 31)).Shuffle(cells);

        for (int i = 0; i + 1 < cells.Count; i += 2)
        {
            (int Floor, int X, int Y) a = cells[i];
            (int Floor, int X, int Y) b = cells[i + 1];
            pairs[a] = b;
            pairs[b] = a;
        }

        // Odd leftover → floor 0's first 'E' — DESTINATION-ONLY: the
        // leftover warps to the entrance, but stepping onto 'E' fires
        // nothing (D4 — only 'T' tiles warp; no 'E' key lands in the
        // lookup). No floor-0 'E' (degenerate dungeons only) → leave the
        // leftover unpaired (never throws — the "no pair — stay" branch
        // covers it).
        if (cells.Count % 2 == 1 && FindEntranceCell() is (int entranceX, int entranceY))
        {
            (int Floor, int X, int Y) leftover = cells[^1];
            pairs[leftover] = (0, entranceX, entranceY);
        }

        return pairs;
    }

    /// <summary>Floor 0's FIRST Entrance cell by row-major scan (y outer, x inner — the Spawn convention), or null when floor 0 carries none (the odd-leftover pairing has no partner then — see BuildTeleportPairs).</summary>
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
