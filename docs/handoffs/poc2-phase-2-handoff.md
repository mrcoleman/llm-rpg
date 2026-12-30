# POC 2 handoff — start of Phase 2 (headless walk harness)

**Date:** 2026-12-21 · **Handed off after:** Phase 1 (T1.1–T1.8) · **Commit:** `53e085b`
**Plan:** `docs/plans/poc2.md` (authoritative — §2 delegation rules, §4 design decisions, §6 task cards T2.1/T2.2).

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings/0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **19 suites, 0 failures** (17 POC-1 + DungeonStateTests + RunnerTests).
- Commits: `c57be17` (plan) → `437fa41` (phase 0) → `53e085b` (phase 1). Working tree clean on `main`.
- Phase 1 shipped: `DungeonState`/`DungeonCells`/`DungeonStateIo`, `SaveRepository.WriteDungeonState`/`ReadDungeonState`, the full `DungeonRunner` (movement + tile events + stairs + teleport + monsters + persistence), and extensive RunnerTests coverage.

## Orchestration conventions (carry forward)

1. One task card = one fresh subagent (`general`). Prompt = plan §2 common preamble + the card + referenced Appendix A excerpts + design decisions (D#) + verified API notes below.
2. Dispatch strictly sequentially (build/test races). Subagents never commit; the orchestrator commits per phase. Verify each card's Verify section yourself.
3. After the phase: full test suite → phase commit → next handoff doc (`docs/handoffs/poc2-phase-3-handoff.md`).

## Implemented runner API (final shape — reference for T2.2/T3.x prompts)

```csharp
namespace LlmRpg.Core.Dungeons;

public enum Direction { North = 0, East = 1, South = 2, West = 3 }   // = D2 facing ints
public enum StepResult { Moved, BlockedWall, BlockedLockedDoor }
public enum TileEventKind { ChestOpened, FlagSet, DoorLocked, DoorUnlocked,
                            Teleported, FloorChanged, MonsterMarker,
                            SimulatedVictory, ExitReached }
public readonly record struct TileEvent(TileEventKind Kind, string Detail);

public sealed class DungeonRunner
{
    public DungeonRunner(DungeonFile dungeon, DungeonState state);
    public static DungeonRunner Load(SaveRepository repo, string campaignId, string dungeonId);
    public void Save(SaveRepository repo, string campaignId);   // state file ONLY (D12 merge = caller)

    public DungeonFile Dungeon { get; }
    public DungeonState State { get; }        // get-only; mutated internally via `with` rebinds
    public int FloorIndex { get; }
    public (int X, int Y) Position { get; }
    public Direction Facing { get; }
    public Grid CurrentGrid { get; }          // per-floor cache, always reflects FloorIndex

    public StepResult Move(Direction dir);
    public bool TryUnlockDoor(Direction dir);
    public bool SimulateVictory();
    public IReadOnlyList<TileEvent> DrainEvents();  // snapshot + clear; caller drains per operation
    public static Direction Opposite(Direction dir);
    public static (int dx, int dy) Delta(Direction dir);
}
```

`DungeonState` record (snake_case JSON): Version, DungeonId, FloorIndex, X, Y, Facing (int 0–3), StepsTaken, Visited/OpenedChests/UnlockedDoors/ClearedCells/Flags (`IReadOnlyList<string>` cell keys / flag names). Cell keys: `DungeonCells.CellKey(floor, x, y)` → `"floor:x,y"`.

### Pinned event Detail formats (T2.2 transcript + T3.4 toasts render these)

| Kind | Detail |
|---|---|
| ChestOpened | item display name (raw id if unknown; `"unknown item"` if no chest feature entry) |
| FlagSet | the flag name |
| DoorLocked | `locked door {key} — simulated key hand-off (TryUnlockDoor)` |
| DoorUnlocked | `unlocked door {key}` |
| FloorChanged | `floor {from} -> floor {to}` |
| Teleported | `teleport {sourceKey} -> {partnerKey}` — or EXACTLY `no pair — stay` |
| MonsterMarker | `party {partyId} — combat TBD — simulate victory` |
| SimulatedVictory | `simulated victory at {key}` |
| ExitReached | `exit reached at {key}` |

### Semantics established in phase 1 (do not re-derive)

- **Blocked moves change NO state** (position/facing/steps/visited); `BlockedLockedDoor` emits `DoorLocked`.
- **Stairs (D3):** move onto `N` → floor k+1's FIRST row-major `U`; onto `U` → floor k−1's first `N`; facing preserved; one `FloorChanged`; arrival never re-fires events; missing partner → `InvalidOperationException` with zero state change; arrival cell joins `Visited`.
- **Teleport (D4):** constructor precomputes pairs — collect all `T` cells (floors 0..N-1, row-major), shuffle `SeededRng.Mix(dungeon.Seed, 31)`, pair consecutive entries **mutually** (both cells warp to each other); odd leftover pairs with floor-0 first `E` **destination-only** — stepping onto `E` fires NOTHING (orchestrator fix, orchestrator review of T1.6; test `EntranceIsNeverAWarpSource`). Warp: facing preserved, no extra step, partner joins `Visited`, source-cell teleport flag fires once. Unpaired leftover → `no pair — stay`.
- **Chests (D6):** open once (key → OpenedChests), item name via chest FeatureEntry → `ItemCatalog` (never throws), chest flag once. **Doors (D5):** unlock via `TryUnlockDoor` (no flag), crossing an unlocked `D` (or a `+` door — generator never paints `+`) fires the door flag once. **Monsters (D7):** `M`/`Q` step → `MonsterMarker` unless cleared; `SimulateVictory()` clears + monster flag once; `X` step → `ExitReached` (re-fires).
- **Persistence:** `Load` = map + state (missing state file → `Spawn`; missing map → propagates `FileNotFoundException`); `Save` writes only `<campaign>/dungeons/<dungeonId>.state.json` atomically; map files are never mutated (§12.4 immutability — T4.1 asserts it).
- The runner is **world.json-agnostic** (D12): the fired-flags → world.json union merge is the CALLER's job (T2.2 / T3.5): `repo.ReadWorld` → union `State.Flags` → `repo.WriteWorld`.

## Phase 2 tasks

| # | Card | Files | Depends |
|---|---|---|---|
| T2.1 | `WalkTour` — target collection + BFS pathfinding | `src/LlmRpg.Core/Dungeons/WalkTour.cs` (new), `tests/.../WalkTourTests.cs` (new) | — (uses only existing Grid/TileCode/DungeonModels) |
| T2.2 | `poc2 walk` command | `src/LlmRpg.Poc2/Commands/WalkCommand.cs` (new), `src/LlmRpg.Poc2/Program.cs` (edit: dispatch + usage) | T1.8, T2.1 |

### T2.2 planning notes (orchestrator — resolve these when writing the card prompt)

- **Travelable rule (D8):** dungeon index entry (`WorldState.Dungeons` → `DungeonIndexEntry(Id, ThemeId, Floors, Level, Status)`) with `Status == "accessible"` AND NO `WorldState.Quests` entry (`QuestEntry(Id, Status, Visible, Dungeon)`) referencing that dungeon id that is hidden (`Visible == false` / `Status == "hidden"` — the stub arc sets both for quests 2..N). `--dungeon <id>` overrides the selection (any accessible dungeon).
- **Campaign:** `--create` (or none found at root) → `new CampaignFactory().Create(new CampaignOptions(name, premise?, seed, repo, arc: null))` — `CampaignOptions(Name, Premise, Seed, Repo, Arc)`; default seed fixed constant (e.g. `0xC0DE`); campaign id = `campaign_{seed:x8}`. Else `--campaign <id>` or `repo.ReadCurrentCampaign()`; none → clean `[poc2] walk failed: …` exit 1. Root ALWAYS explicit (`--out` required; never the real XDG dir — Poc1 D8 convention).
- **Greedy walk loop hazards (pin these in the prompt):**
  1. A target that is a teleport pad can never be "stood at" — stepping onto it warps away. Rule: if a `Teleported` event fires during the step toward the current target AND the stepped-on cell == the target → the target is DONE (visited); continue to the next target. Re-path only when the warp happened on a cell that is NOT the target (a path crossed an unrelated pad).
  2. Cap re-pathing per target (e.g. ≤ 8 re-paths, then skip-and-warn + count the skip) to rule out ping-pong loops.
  3. `BlockedLockedDoor` during a walk → immediately `TryUnlockDoor(dir)` + re-issue the move (the card's prescribed variant); the unlock emits `DoorUnlocked`, the retry move emits the door-crossing `FlagSet` when applicable.
  4. Drain + print events per op: `[poc2] floor F (x,y) dir: <kind> — <detail>`.
- **Persist (D12):** `runner.Save(repo, campaignId)` + world.json union merge at tour end. **Summary:** steps, visited count, opened chests, unlocked doors, cleared cells, flag names, final position/floor, skips; exit 0.
- **Verify (card):** create via `poc1 create --name Walk --seed 4242 --out /tmp/opencode/poc2-walk` (or `poc2 walk --create`), then walk; transcript shows chest/door/teleport/stairs/monster events; state file exists; world.json flags include fired names; re-run resumes (no corruption); `--dungeon nosuch` → exit 1; same seed + `--create` twice in fresh dirs → identical transcripts.
- **T2.1 tour policy (card):** targets = every `C D T M Q X` cell + every `N` cell + every `FlagPlacement` cell, deduplicated, ordered by (Floor, X, Y) EXCEPT `N` cells sort LAST within their floor (descending must be the final action on a floor); `U` cells included ONLY when they are flag/feature cells (arrival after descent doesn't count as visiting). `FindPath`: BFS over `IsWalkable` (LockedDoor passable only when `allowLocked`), neighbor order `Grid.Neighbors4` (N/E/S/W) → deterministic; absolute-direction sequence; `from == to` → empty list; unreachable → null.
- **Suite count after phase 2:** 20 (19 + WalkTourTests). Poc2WalkTests (T4.1) brings it to 21.

## Phase 2 completion gate

- T2.1 + T2.2 done; build green; test suite green (20 suites); `poc2 walk` end-to-end verified on a fresh campaign (transcript + state file + world.json merge + resume + determinism per the card's Verify).
- Phase commit message: `feat(poc2): phase 2 — headless walk harness (T2.1–T2.2)`.
- Then write `docs/handoffs/poc2-phase-3-handoff.md`.