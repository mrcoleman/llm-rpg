# POC 2 — Implementation plan (dungeon walkthrough, no combat)

**Status:** plan, ready to delegate · **Date:** 2026-12-21
**Source:** `docs/design/game-spec.md` v0.10 — §21.2 (POC 2), supported by §5.2, §11.2–11.3, §12.4–12.8, §16.
**Baseline:** POC 1 complete (commits `8559bc4`..`1cd374d`); `dotnet build llm-rpg.slnx -c Release` green (0 warnings, 0 errors, verified 2026-12-21); `tests/LlmRpg.Core.Tests` green — 17 suites, 0 failures. `LlmRpg.Core` already ships: `SeededRng`, `Grid`/`TileCode`, `DungeonGenerator` (v3 corridor-walker), `QuestBinder`, `DungeonFileIo`, `SaveRepository` (§5.2 layout, atomic writes), `CampaignFactory` + `StubArcGenerator`, catalogs (`ThemeCatalog`/`ItemCatalog`/`BossCatalog`/`CastleCatalog`), `LevelScaling`. POC 2 adds the **exploration runtime** on top — no generator work.

---

## 1. What POC 2 is (spec §21.2)

**Goal:** pick a dungeon from a campaign and walk it floor-to-floor, validating exploration before combat exists.

**Scope:**

- Dungeon selection from the campaign's travelable list (§12.5) — minimal list UI (front-runs the M2 Labyrinth Entrance entry).
- Grid navigation: cell-by-cell movement (keyboard + gamepad), wall/door collision, first-person view with theme tilesets (placeholder colors if theme packs aren't ready), minimap (§16).
- Tile interactions, non-lethal: chests open (item toast), locked doors show locked/unlocked state (flag-driven, §11.2), teleport tiles warp, stairs change floors. Quest trigger tiles show a "monster here — combat TBD" marker instead of starting a battle; a "simulate victory" button fires the flag so the flag flow is validated without combat.
- Persistence: visited tiles / opened chests / unlocked doors / flag state saved per dungeon (§12.5); re-entry resumes.

**Acceptance (what it validates):** movement/collision feel, view + minimap readability, floor transitions, tile-event wiring (QuestBinder ↔ flags ↔ saves), theme-texture legibility, frame rate on target hardware.

**Out of scope:** combat, battle screen, loot tables beyond chest items, NPC dialog.

## 2. How to delegate

One task card = one fresh subagent. Cards are self-contained: paste the card **plus the Appendix A excerpts it references** plus the common preamble below. Cards are deliberately tiny — one file (or one file + one test file) each.

**Common preamble — paste at the top of every subagent prompt:**

```text
Repo: /media/markc/models/projects/games/llm-rpg (.NET 10 SDK, git).
Build:  dotnet build llm-rpg.slnx -c Release
Tests:  dotnet run --project tests/LlmRpg.Core.Tests -c Release   (exit 0 = pass)
POC 2:  dotnet run --project src/LlmRpg.Poc2 -c Release -- walk …
        dotnet run --project src/LlmRpg.Game -c Release -- --explore <campaign dir>
Conventions:
- File-scoped namespaces; Nullable enable; ImplicitUsings; match existing code style.
- src/LlmRpg.Core has ZERO NuGet dependencies (System.Text.Json ships in the BCL — allowed).
- Tests are a console harness (no xunit): each suite is a public static class in its OWN
  file under tests/LlmRpg.Core.Tests with `public static void Run()`; the runner
  auto-discovers suites by reflection. Never edit Program.cs or another suite's file
  (exception: your card may say "append to an existing suite's file").
- src/LlmRpg.Poc2 follows the src/LlmRpg.Poc1 harness style: switch-based arg parsing,
  `[poc2]` log prefix, failure counters, exit codes.
- Before starting, READ the existing files your card names (they are the style and API
  reference — e.g. PocGridScene.cs, SaveRepository.cs, DungeonGenerator.cs).
- Create/edit ONLY the files listed in your task card. No reformatting of unrelated code.
- Do NOT read docs/design/game-spec.md in full — your card and the quoted spec excerpts
  below contain everything you need.
- Definition of done: build green, your test suite green, only listed files changed,
  no leftover TODOs. Report: files touched, test output tail, any deviation from the card.
```

**Execution order:** phases in order; tasks marked `∥` touch disjoint files and may run concurrently. Phase 1 is mostly sequential (one shared `DungeonRunner.cs`). Commit per phase (orchestrator, not subagents).

**Task summary:**

| Phase | Tasks | Theme |
|---|---|---|
| 0 | T0.1 | Poc2 project skeleton |
| 1 | T1.1 (∥ T0.1) → T1.2 ∥ T1.3 → T1.4 → T1.5 → T1.6 → T1.7 → T1.8 | Core exploration runtime: state, movement, tile events, persistence |
| 2 | T2.1 (∥ phase 1) → T2.2 (after T1.8, T2.1) | headless walk harness |
| 3 | T3.1 (after T1.8; ∥ T2.2) → T3.2 → T3.3 → T3.4 → T3.5 | MonoGame exploration scene |
| 4 | T4.1 (after phase 2; ∥ phase 3) → T4.2 | acceptance suite + sign-off |

---

## 3. Reuse map — leverage what POC 1 already shipped

POC 2 adds no new infrastructure ideas; it extends POC 1's patterns:

| Existing code | What it gives us | Where POC 2 uses it |
|---|---|---|
| `src/LlmRpg.Core/Save/SaveRepository.cs` | Atomic writes (tmp + rename), campaign-dir id guards, XDG root resolution, readers (`ReadDungeon`, `ReadWorld`, `ReadCurrentCampaign`) | T1.2: `WriteDungeonState`/`ReadDungeonState` extend it; T2.2/T3.x use it for every read/write |
| `src/LlmRpg.Core/Dungeons/Grid.cs` | `IsWalkable`, `Neighbors4` (N/E/S/W order), `FromRowStrings`/`ToRowStrings` | T1.3 collision, T2.1 BFS pathfinding |
| `src/LlmRpg.Core/Dungeons/TileCode.cs` | Tile enum + char table (A.4) | every task |
| `src/LlmRpg.Core/Dungeons/QuestBinder.cs` + `DungeonFile.Flags` | `FlagPlacement` records (POC 1 output) the runner consumes | T1.4–T1.7 flag firing |
| `src/LlmRpg.Core/CampaignFactory.cs` + `Story/StubArcGenerator.cs` | Seeded campaign creation (stub arc) | T2.2 test campaigns, T4.1 acceptance batch |
| `src/LlmRpg.Core/Dungeons/ItemCatalog.cs` | `ItemDef.ById` — chest toast names | T1.4, T3.4 |
| `src/LlmRpg.Core/Rng/SeededRng.cs` | `SeededRng.Mix(a, b)` sub-seed derivation | T1.6 teleport pairing seed |
| `src/LlmRpg.Game/Scenes/PocGridScene.cs` | Tile color table (`LegendOrder`), font-fallback degradation, key edge-detection (`_previousKeyboard`), load-before-window pattern | T3.1–T3.5 scene |
| `src/LlmRpg.Game/GridViewerGame.cs` + `Program.cs` `--grid` hook | GameBase host pattern + arg-hook + stderr/exit-1-without-window pattern | T3.1: `DungeonWalkGame` + `--explore` hook mirror it |
| `src/LlmRpg.Game/Game1.cs` | Threading contract | T3.x note: the exploration scene has **no background work** (all files load in the ctor before the window opens, like PocGridScene) — no lock needed, Update/Draw touch render-thread state only |
| `tests/LlmRpg.Core.Tests/TestFramework.cs` | `Checks` helpers + reflection suite runner | every test suite |

---

## 4. Design decisions & assumptions (flag for owner review)

| # | Decision | Rationale |
|---|---|---|
| D1 | Runtime state lives in a **separate file** `campaigns/<id>/dungeons/<dungeon_id>.state.json`, next to the (immutable) map file. The map file keeps the §12.4/A.3 shape untouched; runtime overrides (visited / opened chests / unlocked doors / cleared cells / position / facing / steps / fired flags) live in `DungeonState`. | §12.7: "Runtime state … is stored alongside, not in the grid." §12.4 map files must round-trip byte-identically (POC 1 acceptance), so state cannot be embedded there. |
| D2 | Movement is **absolute** 4-directional (N/E/S/W); `Facing` = direction of the last successful move; no diagonals; warps preserve facing. | Simplest thing that validates "cell-by-cell movement + collision feel" (§21.2); the first-person camera derives from `Facing`. Wizardry-style turn-relative movement is a post-POC option. |
| D3 | **Stairs arrival rule** (cross-floor topology — POC 1 D5 deferred this to POC 2): stepping onto `N` on floor k → player appears on the `U` tile of floor k+1; stepping onto `U` on floor k → appears on the `N` tile of floor k−1. Arrival position = the stairs tile itself; facing preserved; the stairs event fires only when *moving onto* stairs, never on arrival. Missing partner stairs → throw (POC 1 generation guarantees both exist: floors >1 have `U`, floors <N have `N`). | §12.2 step 5 fixes which stairs exist per floor but not where arrival lands; this is the minimal consistent rule. |
| D4 | **Teleport pairing**: at runner construction, collect all `T` tiles across all floors, shuffle with `SeededRng.Mix(dungeon.Seed, 31)`, pair consecutive tiles; an odd leftover pairs with the floor-0 `E` tile. Stepping onto `T` fires its teleport flag (if a `FlagPlacement` sits there) then warps to the partner (facing preserved; warp does NOT increment `StepsTaken`). | §21.2 says "teleport tiles warp" without specifying destinations; deterministic seeded pairing is replayable and testable. Multi-hop chains are deferred. |
| D5 | **Locked doors**: any `LockedDoor` blocks movement until `TryUnlockDoor` adds its cell to `State.UnlockedDoors` (debug affordance — POC 2 has no NPC dialog, so the K key / walk-command step *simulates* the §11.2 NPC key hand-off). Unlocking does NOT fire the flag; **crossing** the unlocked door fires a door-purpose `FlagPlacement` once (§11.2: "Flag set when: Player crosses the unlocked door"). The map file is never mutated — `UnlockedDoors` is a runtime override; view/collision consult it. Generator dead-end doors (no flag placement) unlock the same way but fire no flag. | §11.2 + §12.6: "Quest-gated locked doors stay locked until the binding flag is set by an NPC" — POC 2 must validate the flag flow without dialog (§21.2 out of scope). |
| D6 | **Chests**: stepping onto an unopened `Chest` tile opens it once (cell key → `OpenedChests`), emits a `ChestOpened` event carrying the item name (`ItemCatalog.ById` on the feature's `ItemId`; unknown id → raw id, never throws), and fires a chest-purpose `FlagPlacement` if present. Re-stepping an opened chest: no event, no re-fire. | §21.2 "chests open (item toast)"; §11.2 "Flag set when: Player opens it". |
| D7 | **Monster/quest triggers**: stepping onto `M`/`Q` emits a `MonsterMarker` event ("monster here — combat TBD" + party id from the feature entry / flag placement) — never a battle. `SimulateVictory()` (valid only while standing on an `M`/`Q` cell) adds the cell to `ClearedCells`, fires a monster-purpose `FlagPlacement` once, emits `SimulatedVictory`. Cleared cells render as floor and re-emitting markers is suppressed. `X` tiles emit `ExitReached` (no state change; the scene/CLI decides what to do). | §21.2 verbatim: marker instead of battle + "simulate victory" button fires the flag. |
| D8 | **Travelable list** (§12.5): a dungeon is travelable when its `world.json` index `status == "accessible"` AND no `world.json` quest entry referencing it is `hidden`. POC 2 has no quest-completion loop (M4), so in practice only quest 1's dungeon lists; the CLI accepts `--dungeon <id>` to override for testing any accessible dungeon. | §12.5: "story dungeons appear only when their quest is visible". |
| D9 | `StepsTaken` persists in `DungeonState` (§12.5 lists the step counter), but **no encounter interval is rolled and no encounter fires** — combat is M5. | POC 1 already deferred "encounter stepping"; §21.2 has no combat. |
| D10 | Project layout: **`src/LlmRpg.Poc2`** console harness (headless walk driver, mirrors Poc1's D4 pattern) + the MonoGame exploration scene lives in **`src/LlmRpg.Game`** (`--explore` Program.cs hook, mirroring `--grid`). | POC 1 precedent; the scene needs MonoGame + Core, both already referenced by LlmRpg.Game. |
| D11 | First-person view = **placeholder colors** per tile code (theme packs are M7 — §21.2 explicitly allows this); the minimap reuses PocGridScene's `LegendOrder` color table; fog-of-war: only visited cells draw. | §21.2 "placeholder colors if theme packs aren't ready"; §16 minimap. |
| D12 | Fired flags are recorded in `DungeonState.Flags` (single source for runner logic) AND merged into `world.json`'s flag list on dungeon save (§5.2: world.json holds "flags"). Merge = union, idempotent. | §5.2 save layout; keeps re-entry logic per-dungeon while world.json stays the campaign-level record. |

---

## 5. Target file map

```
src/LlmRpg.Core/                    EXTEND
  Models/DungeonStateModels.cs      NEW — DungeonState record + cell-key helpers + Spawn
  Save/DungeonStateIo.cs            NEW — state JSON serializer
  Save/SaveRepository.cs            EDIT — WriteDungeonState / ReadDungeonState (T1.2)
  Dungeons/DungeonRunner.cs         NEW — movement, collision, tile events, flags, save/load
  Dungeons/WalkTour.cs              NEW — target collection + BFS pathfinding (headless driver)
tests/LlmRpg.Core.Tests/            EXTEND
  DungeonStateTests.cs              NEW
  RunnerTests.cs                    NEW
  WalkTourTests.cs                  NEW
  Poc2WalkTests.cs                  NEW — §21.2 acceptance suite (T4.1)
  SaveRepositoryTests.cs            EDIT — append state-IO cases (T1.2)
src/LlmRpg.Poc2/                    NEW — headless walk harness (D10)
  LlmRpg.Poc2.csproj  Program.cs  Commands/WalkCommand.cs
src/LlmRpg.Game/                    EXTEND — exploration scene (D10)
  Program.cs                        EDIT — `--explore <dir> [--dungeon <id>]` hook
  DungeonWalkGame.cs                NEW
  Scenes/DungeonWalkScene.cs        NEW
llm-rpg.slnx                        EDIT — add LlmRpg.Poc2 under /src/ (T0.1)
README.md                           EDIT — POC 2 section (T4.2)
```

**Shared API sketch (keep signatures stable across phase-1 cards):**

```csharp
namespace LlmRpg.Core.Dungeons;

public enum Direction { North, East, South, West }
public enum StepResult { Moved, BlockedWall, BlockedLockedDoor }
public enum TileEventKind { ChestOpened, FlagSet, DoorLocked, DoorUnlocked,
                            Teleported, FloorChanged, MonsterMarker,
                            SimulatedVictory, ExitReached }
public readonly record struct TileEvent(TileEventKind Kind, string Detail);

public sealed class DungeonRunner
{
    public DungeonRunner(DungeonFile dungeon, DungeonState state);
    public static DungeonRunner Load(SaveRepository repo, string campaignId, string dungeonId); // T1.8
    public void Save(SaveRepository repo, string campaignId);                                    // T1.8

    public DungeonFile Dungeon { get; }
    public DungeonState State { get; }          // mutated by Move/Unlock/SimulateVictory
    public int FloorIndex { get; }
    public (int X, int Y) Position { get; }
    public Direction Facing { get; }
    public Grid CurrentGrid { get; }            // parsed current floor, cached per floor

    public StepResult Move(Direction dir);      // T1.3 (+ event hooks T1.4–T1.7)
    public bool TryUnlockDoor(Direction dir);   // T1.4 — target cell in dir is LockedDoor
    public bool SimulateVictory();              // T1.7 — standing on M/Q
    public IReadOnlyList<TileEvent> DrainEvents(); // caller drains after each operation
}
```

---

## 6. Task cards

### Phase 0 — scaffolding

#### T0.1 — Poc2 project skeleton
- **Depends:** — (∥ T1.1)
- **Files:** `src/LlmRpg.Poc2/LlmRpg.Poc2.csproj` (new), `src/LlmRpg.Poc2/Program.cs` (new); `llm-rpg.slnx` (edit: add project under `<Folder Name="/src/">`)
- **Do:** Console csproj mirroring `src/LlmRpg.Poc1/LlmRpg.Poc1.csproj`'s property block (Exe, net10.0, nullable + implicit usings, `RootNamespace LlmRpg.Poc2`) with a single `ProjectReference` to `src/LlmRpg.Core` (NO Inference reference — POC 2 has no LLM path). Follow the `src/LlmRpg.Poc1/Program.cs` harness style: subcommand dispatch on `args[0]` — `walk` and `play` each print a one-line "not implemented yet" placeholder and exit 0; unknown/missing command prints usage and exits 2. Usage line documents both commands; log prefix `[poc2]`. No `CopyRaonNative` target.
- **Verify:** `dotnet build llm-rpg.slnx -c Release` green; `dotnet run --project src/LlmRpg.Poc2 -c Release` prints usage, exit 2; with `walk` prints placeholder, exit 0.

---

### Phase 1 — Core exploration runtime

Sequential except where noted: T1.2 and T1.3 touch disjoint files (∥). T1.3→T1.8 all edit `DungeonRunner.cs` / its test file — strictly sequential. Shared test file for T1.3–T1.7: `tests/LlmRpg.Core.Tests/RunnerTests.cs` (each card appends its own test method(s) and registers them — sequential edits, no conflicts).

**Spec context for the whole phase:** Appendix A.2 (flag purposes), A.3 (tile codes), A.5 (§11.3 worked example). Read first: `src/LlmRpg.Core/Dungeons/Grid.cs`, `TileCode.cs`, `Models/DungeonModels.cs`, `Save/SaveRepository.cs`.

#### T1.1 — DungeonState record + cell keys + Spawn + IO
- **Depends:** — (∥ T0.1)
- **Files:** `src/LlmRpg.Core/Models/DungeonStateModels.cs` (new), `src/LlmRpg.Core/Save/DungeonStateIo.cs` (new), `tests/LlmRpg.Core.Tests/DungeonStateTests.cs` (new)
- **Spec context:** D1, D9, A.5 (world.json flags line).
- **Do:**
  - `public record DungeonState` in `LlmRpg.Core.Models`, snake_case `[JsonPropertyName]` attributes (same style as `DungeonModels.cs`): `Version` (int), `DungeonId` (string), `FloorIndex` (int), `X` (int), `Y` (int), `Facing` (int — 0=N, 1=E, 2=S, 3=W per D2), `StepsTaken` (int), `Visited` / `OpenedChests` / `UnlockedDoors` / `ClearedCells` (all `IReadOnlyList<string>` of cell keys), `Flags` (`IReadOnlyList<string>`).
  - Cell-key helpers (static, same file): `static string CellKey(int floor, int x, int y)` → `"floor:x,y"`; `static bool TryParseCellKey(string key, out int floor, out int x, out int y)`.
  - `static DungeonState Spawn(DungeonFile dungeon)`: entrance = first `E` tile on floor 0 (row-major scan; fallback = first walkable cell on floor 0); returns state at that cell, `FloorIndex = 0`, `Facing = South (2)`, `StepsTaken = 0`, `Version = 1`, `Visited = [entrance key]`, everything else empty.
  - `DungeonStateIo` (in `LlmRpg.Core.Save`): `string ToJson(DungeonState)` (indented; default STJ options — the record attributes handle snake_case) and `DungeonState FromJson(string json)` (tolerates unknown fields).
- **Verify:** `DungeonStateTests`: full round-trip preserves every field (incl. empty lists); `CellKey`/`TryParseCellKey` round-trip incl. multi-digit coords; `Spawn` on a generated 2-floor dungeon (via `DungeonGenerator.Generate`) lands on the floor-0 `E` tile with entrance visited; `FromJson` with an extra unknown field does not throw.

#### T1.2 — SaveRepository state IO
- **Depends:** T1.1
- **Files:** `src/LlmRpg.Core/Save/SaveRepository.cs` (edit), `tests/LlmRpg.Core.Tests/SaveRepositoryTests.cs` (append)
- **Do:** Add `void WriteDungeonState(string campaignId, DungeonState state)` → writes `<root>/campaigns/<campaignId>/dungeons/<state.DungeonId>.state.json` (D1 — note the `.state.json` suffix, distinct from the map file `dungeons/<id>.json`), atomic tmp+rename exactly like `WriteDungeon`, same id guards. Add `DungeonState ReadDungeonState(string campaignId, string dungeonId)` → missing file throws `FileNotFoundException` naming the path (same convention as the existing readers). Do NOT touch the existing A.5 skeleton test — state files are written only on explicit call, so that test's exact-path assertion stays valid.
- **Verify:** appended `SaveRepositoryTests` cases (temp-dir root): write → file exists at the exact expected relative path, no `.tmp` lingers, read-back equals written; read of a missing state file → `FileNotFoundException`; empty/separator-containing ids throw like the existing writers.

#### T1.3 — DungeonRunner: movement + collision
- **Depends:** T1.1 (∥ T1.2)
- **Files:** `src/LlmRpg.Core/Dungeons/DungeonRunner.cs` (new), `tests/LlmRpg.Core.Tests/RunnerTests.cs` (new)
- **Spec context:** D2, A.3 (tile codes).
- **Do:** Create `DungeonRunner` per the shared API sketch (see §5) implementing **movement only** (no events yet — T1.4+ adds them):
  - Constructor takes `(DungeonFile dungeon, DungeonState state)`; caches the parsed `Grid` per floor (`CurrentGrid`, invalidation on floor change); `FloorIndex`/`Position`/`Facing` read from `State`.
  - `StepResult Move(Direction dir)`: target = position + dir delta (absolute, N = y−1, E = x+1, S = y+1, W = x−1). Out-of-bounds or `Wall` → `BlockedWall`, **no state change**. `LockedDoor` whose cell key is not in `State.UnlockedDoors` → `BlockedLockedDoor`, no state change. Otherwise: move (X/Y), `Facing = dir`, `StepsTaken++`, add the new cell key to `Visited` if absent, return `Moved`. (T1.4–T1.7 insert tile-event resolution here after the move — leave a clearly-marked hook point.)
  - Static helpers: `Direction Opposite(Direction)`, `static (int dx, int dy) Delta(Direction)`.
- **Verify:** `RunnerTests` on a generated 2-floor dungeon (temp-free, in-memory `DungeonGenerator.Generate`): walking into a `Wall` cell returns `BlockedWall` with state unchanged (position/steps/visited); walking into an open cell moves, increments steps, marks visited; `LockedDoor` blocks (`BlockedLockedDoor`) until its key is added to `UnlockedDoors`, then moves; out-of-bounds move blocked; `Facing` tracks the last successful move; same start state + same move sequence (two runners) → identical final state.

#### T1.4 — Chest + door events, UnlockDoor
- **Depends:** T1.3
- **Files:** `src/LlmRpg.Core/Dungeons/DungeonRunner.cs` (edit), `tests/LlmRpg.Core.Tests/RunnerTests.cs` (append)
- **Spec context:** A.2 (§11.2 table), A.5 (§11.3), D5, D6.
- **Do:** Add the event system + chest/door handling:
  - `TileEvent` / `TileEventKind` / `DrainEvents()` per the API sketch: the runner accumulates events from the last operation into an internal list; `DrainEvents()` returns and clears it. (T1.5–T1.7 append kinds' producers.)
  - **Chest** (D6): after a `Moved` onto a `Chest` tile not in `OpenedChests`: add key, emit `ChestOpened` with the item name — resolve via the floor's `FeatureEntry` (`kind == "chest"`) `ItemId` through `ItemCatalog.ById` (unknown id → raw id, never throws); if a `FlagPlacement` with `purpose == "chest"` sits on this cell and its name is not already in `State.Flags`: add to `Flags`, emit `FlagSet(name)`. Re-stepping an opened chest: nothing.
  - **Locked door** (D5): `Move` into a locked door (blocked) emits `DoorLocked` (Detail mentions the simulated key hand-off). `bool TryUnlockDoor(Direction dir)`: valid only when the target cell in `dir` from the current position is a `LockedDoor` not yet unlocked → add its key to `State.UnlockedDoors`, emit `DoorUnlocked`, return true; else false (no event). Unlocking fires NO flag. Moving onto a cell in `UnlockedDoors` (i.e. crossing it): if a door-purpose `FlagPlacement` sits there and its name is not yet in `State.Flags` → add + `FlagSet` (once — re-crossing does not re-fire).
  - Unlocked `Door` (`+`) tiles: crossing one fires a door-purpose `FlagPlacement` if present (same once-only rule).
- **Verify:** appended `RunnerTests` on a generated dungeon + a synthetic quest bound via `QuestBinder.BindQuest` (one chest flag + one door flag): chest — first step opens (event + item name in Detail + flag set), second step silent; door — move-in blocked + `DoorLocked`, `TryUnlockDoor` toward it → `DoorUnlocked` + no flag yet, move onto it → `FlagSet` once, re-cross → no re-fire; generator chest/door cells without flag placements still open/unlock but fire no flag; `DrainEvents` empties after read.

#### T1.5 — Stairs floor transitions
- **Depends:** T1.4
- **Files:** `src/LlmRpg.Core/Dungeons/DungeonRunner.cs` (edit), `tests/LlmRpg.Core.Tests/RunnerTests.cs` (append)
- **Spec context:** D3.
- **Do:** After a successful move onto a stairs tile (D3): `StairsDown` (`N`) on floor k → `FloorIndex = k + 1`, position = the `U` tile of floor k+1 (row-major scan); `StairsUp` (`U`) on floor k → `FloorIndex = k − 1`, position = the `N` tile of floor k−1. Facing preserved; `FloorChanged(from, to)` event emitted; `StepsTaken` already incremented by the move itself. **Arrival does not re-fire stairs events** (guard: the arrival cell is the stairs tile — event resolution on arrival must skip the stairs kind). Missing partner stairs → throw `InvalidOperationException` naming floor/direction (generation anomaly). Invalidate the `CurrentGrid` cache on floor change.
- **Verify:** appended `RunnerTests` on a generated 4-floor dungeon: stepping onto floor 0's `N` lands exactly on floor 1's `U` tile with `FloorChanged(0→1)`; stepping onto floor 2's `U` lands on floor 1's `N` with `FloorChanged(2→1)`; facing preserved across transitions; arriving on the partner stairs tile emits no further `FloorChanged`; `CurrentGrid` matches the new floor's dimensions/tiles.

#### T1.6 — Teleport warp + seeded pairing
- **Depends:** T1.5
- **Files:** `src/LlmRpg.Core/Dungeons/DungeonRunner.cs` (edit), `tests/LlmRpg.Core.Tests/RunnerTests.cs` (append)
- **Spec context:** D4.
- **Do:** In the constructor, precompute teleport pairs (D4): collect every `T` cell across all floors as `(floor, x, y)`; shuffle with `new SeededRng(SeededRng.Mix(dungeon.Seed, 31))`; pair consecutive entries; if the count is odd, the last one pairs with the floor-0 `E` cell. Store as a lookup `(floor,x,y) → (floor,x,y)`. After a successful move onto a `T` tile: (1) fire a teleport-purpose `FlagPlacement` on the source cell if present (once-only); (2) warp — set `FloorIndex`/`Position` to the partner (may cross floors), facing preserved, mark the partner cell visited, emit `Teleported` with both cells in Detail; do NOT increment `StepsTaken` for the warp. A teleport with no pair entry (shouldn't happen) → `Teleported` event with Detail "no pair — stay" and no position change.
- **Verify:** appended `RunnerTests`: on a generated dungeon with ≥2 teleport tiles, same seed → identical pairings across two runner instances; stepping onto a paired `T` warps to the partner position (same or different floor), emits `Teleported`, steps counter unchanged by the warp, facing preserved; teleport flag placement fires once; warping onto a floor changes `CurrentGrid` to that floor.

#### T1.7 — Monster markers, SimulateVictory, ExitReached
- **Depends:** T1.6
- **Files:** `src/LlmRpg.Core/Dungeons/DungeonRunner.cs` (edit), `tests/LlmRpg.Core.Tests/RunnerTests.cs` (append)
- **Spec context:** A.2 (§11.2 "monster" row), D7.
- **Do:**
  - After a successful move onto an `M` or `Q` cell whose key is NOT in `ClearedCells`: emit `MonsterMarker` — Detail carries the party id (floor `FeatureEntry` with `kind == "monster_party"` at this cell, else the `FlagPlacement`'s `PartyId`, else "unknown") and the text "combat TBD — simulate victory" (the scene/CLI renders it; the runner stays UI-free).
  - `bool SimulateVictory()`: valid only while `Position`'s tile is `M`/`Q` and the cell is not cleared → add key to `ClearedCells`; if a monster-purpose `FlagPlacement` sits on the cell and its name is not in `State.Flags` → add + `FlagSet`; emit `SimulatedVictory`; return true. Else return false (no event). Cleared cells: subsequent moves onto them emit no `MonsterMarker`.
  - After a successful move onto an `X` tile: emit `ExitReached` (no state change beyond the move itself).
- **Verify:** appended `RunnerTests`: `M`/`Q` step emits `MonsterMarker` with the bound party id; `SimulateVictory` fires the monster flag once + marks cleared; stepping onto the cleared cell again emits nothing; `SimulateVictory` off-trigger returns false; generator `M` cells without flag placements clear but fire no flag; `X` step emits `ExitReached` with no flag/position side effects.

#### T1.8 — Session persistence: Load/Save + resume
- **Depends:** T1.7, T1.2
- **Files:** `src/LlmRpg.Core/Dungeons/DungeonRunner.cs` (edit), `tests/LlmRpg.Core.Tests/RunnerTests.cs` (append)
- **Do:** Add the two persistence entry points per the API sketch:
  - `static DungeonRunner Load(SaveRepository repo, string campaignId, string dungeonId)`: `repo.ReadDungeon` for the map; state = `repo.ReadDungeonState` when the file exists, else `DungeonState.Spawn(dungeon)` (first entry); construct the runner.
  - `void Save(SaveRepository repo, string campaignId)`: `repo.WriteDungeonState(campaignId, State)`.
  - Runner stays agnostic of `world.json` — the flag merge into `world.json` (D12) is the caller's job (T2.2 / T3.5).
- **Verify:** appended `RunnerTests` (temp-dir repo): run 30 mixed moves on a generated multi-floor dungeon (incl. one stair transition) → `Save` → fresh `Load` → position/facing/steps/visited/floor identical to pre-save; further moves work after resume; `Load` with no state file → spawns at the entrance (floor-0 `E`); save→load→save produces byte-identical state JSON (`DungeonStateIo.ToJson` equal).

---

### Phase 2 — headless walk harness

#### T2.1 — WalkTour: target collection + BFS pathfinding
- **Depends:** — (∥ phase 1; uses only existing `Grid`/`TileCode`/`DungeonModels`)
- **Files:** `src/LlmRpg.Core/Dungeons/WalkTour.cs` (new), `tests/LlmRpg.Core.Tests/WalkTourTests.cs` (new)
- **Do:** `static class WalkTour` — the pure planning half of the headless walk driver:
  - `IReadOnlyList<(int Floor, int X, int Y)> CollectTargets(DungeonFile dungeon)`: every cell whose tile is one of `C D T M Q U N X` (NOT `E`), plus every `FlagPlacement` cell, deduplicated, ordered by `(Floor, X, Y)` — **except** `N` cells sort last within their floor (D3 tour policy: descending must be the final action on a floor, so all other floor-k targets are visited before the warp down). `U` cells are included only when they are flag/feature cells (arrival on `U` after a descent does not count as visiting it — see T2.2).
  - `IReadOnlyList<Direction>? FindPath(Grid grid, (int X, int Y) from, (int X, int Y) to, bool allowLocked)`: BFS over `IsWalkable` cells (`LockedDoor` passable only when `allowLocked`), neighbor order = `Grid.Neighbors4` (N/E/S/W) → deterministic; returns the absolute-direction sequence from `from` to `to`, or null when unreachable. `from == to` → empty list.
- **Verify:** `WalkTourTests` on a generated 4-floor dungeon: targets include every `C/D/T/M/Q/N/X` cell + every flag cell, deduplicated, sorted, floor-k `N` cells last within floor k; `FindPath` on a reachable pair returns a direction sequence that, applied step-by-step from `from`, lands on `to` without ever targeting a `Wall` (and without `LockedDoor` when `allowLocked == false`); a hand-built walled-off pair → null; `allowLocked == true` finds a path through a planted locked door when one exists; path determinism: two calls → identical sequences.

#### T2.2 — `walk` command
- **Depends:** T1.8, T2.1
- **Files:** `src/LlmRpg.Poc2/Commands/WalkCommand.cs` (new), `src/LlmRpg.Poc2/Program.cs` (edit: dispatch + usage)
- **Do:** `walk --out <root> [--seed <n>] [--create] [--campaign <id>] [--dungeon <id>]` (harness switch style, mirror `src/LlmRpg.Poc1/Commands/CreateCommand.cs`; `--out` required, same semantics as create — campaigns live at `<root>/campaigns/`; never the real XDG dir):
  - **Campaign:** `--create` (or no campaign found at root) → `CampaignFactory.Create` with `--seed` (default: fixed constant for reproducibility, e.g. `0xC0DE`) into the root repo; else load: `--campaign <id>` or `repo.ReadCurrentCampaign()`; none → clean `[poc2] walk failed: …`, exit 1.
  - **Dungeon selection** (D8): `--dungeon <id>` override, else first travelable dungeon from `world.json` (accessible index entry AND no hidden quest referencing it — `ReadWorld`); none → clean failure, exit 1.
  - **Greedy walk:** queue = `WalkTour.CollectTargets`; for each target: BFS `WalkTour.FindPath` (locked blocked) from the runner's current position; if null, retry `allowLocked: true` and remember the locked cells it crosses — when the step sequence reaches a locked cell, first walk adjacent / `TryUnlockDoor` toward it, then continue (simplest correct variant: on `BlockedLockedDoor` from `Move`, immediately `TryUnlockDoor(dir)` and re-issue the move — the blocked-unlock path is exactly what the scene exercises too). After each `Move`: drain events, print `[poc2] floor F (x,y) dir: <event kind> — <detail>` per event; if a teleport warped the position (position differs from the expected step target), **re-path** from the new position to the current target (loop). Skip-and-warn when a target is unreachable (count skips; summary reports them). Tour ends when the queue is exhausted.
  - **Persist (D12):** `runner.Save(repo, campaignId)`; merge `State.Flags` into `world.json` (ReadWorld → union → WriteWorld).
  - **Summary:** steps taken, visited count, opened chests, unlocked doors, cleared cells, flags fired (names), final position/floor, skips; exit 0.
- **Verify:** `poc1 create --name Walk --seed 4242 --out /tmp/opencode/poc2-walk` then `poc2 walk --out /tmp/opencode/poc2-walk` → exit 0; transcript contains chest/door/teleport/stairs/monster events; `dungeons/<id>.state.json` exists; `world.json` flags include the fired names. Re-run → resumes from saved state (few/no moves for already-visited targets), exit 0, state unchanged-or-progressed (no corruption). `--dungeon nosuch` → clean failure exit 1. Same seed + `--create` twice in fresh dirs → identical transcripts (diff clean).

---

### Phase 3 — MonoGame exploration scene (LlmRpg.Game)

Sequential: T3.1→T3.5 all edit `Scenes/DungeonWalkScene.cs`. Read first: `src/LlmRpg.Game/Scenes/PocGridScene.cs`, `GridViewerGame.cs`, `Program.cs`.

#### T3.1 — DungeonWalkGame host + `--explore` hook + dungeon list
- **Depends:** T1.8 (∥ T2.2 — disjoint projects)
- **Files:** `src/LlmRpg.Game/DungeonWalkGame.cs` (new), `src/LlmRpg.Game/Scenes/DungeonWalkScene.cs` (new), `src/LlmRpg.Game/Program.cs` (edit: `--explore` hook)
- **Do:**
  - `Program.cs`: add an `--explore <dir> [--dungeon <id>]` branch mirroring the existing `--grid` block (comment header included): missing/unreadable dir → `[explore] …` on stderr + exit 1 WITHOUT opening a window; load failures throw from the ctor and land in the same handler.
  - `DungeonWalkGame(string campaignDir, string? dungeonOverride)`: `GameBase` host mirroring `GridViewerGame` (ctor creates the scene — all file reads happen there, before the window opens; `LoadContent` → `scene.LoadContent(Content, GraphicsDevice)`; `Update`/`Draw` delegate; ESC/Back exits).
  - `DungeonWalkScene`: ctor loads the campaign via `SaveRepository` (world.json dungeon index + quests) and builds the **travelable list** (D8 rule; `dungeonOverride` picks that id directly); renders a minimal list UI with the monospace Dialogue font (font-fallback pattern from PocGridScene): title line, one row per travelable dungeon (`id — theme, floors, level`), ↑/↓ selection + Enter to start, ESC exits. Enter on a selection → `DungeonRunner.Load(repo, campaignId, dungeonId)` (or fresh `Spawn` when no state file) and switch the scene into walk mode — stub for now: one header line `floor F (x,y) facing <dir> — walk view TODO` (T3.2 replaces it).
- **Verify:** build green; `--explore` without a dir → exit 1, no window; on a POC-1-generated campaign dir: window opens, the list shows the travelable dungeon(s) (quest 1's at minimum; hidden-quest dungeons absent), Enter starts the runner at the entrance (header stub prints), ESC exits cleanly (exit 0).

#### T3.2 — First-person view + movement (keyboard + gamepad)
- **Depends:** T3.1
- **Files:** `src/LlmRpg.Game/Scenes/DungeonWalkScene.cs` (edit)
- **Spec context:** D2, D11; §16 dungeon-crawl line (A.6).
- **Do:**
  - **Input:** arrows + WASD = absolute directions (N/E/S/W — hint line documents the mapping); gamepad: D-pad + left thumbstick (threshold ~0.4, re-arm on neutral). Edge detection per PocGridScene's `_previousKeyboard` pattern (a held key fires once per press); gamepad state read in `Update`.
  - **Move:** each accepted input → `runner.Move(dir)` → `DrainEvents()` (stored for T3.4's toast line — ignore visually for now) → blocked feedback: status-line flash ("blocked — wall" / "blocked — locked door") for ~0.5 s.
  - **View (D11 placeholder colors):** facing-based camera from `Facing`: a large central quad tinted by the **front** cell's tile color (PocGridScene `LegendOrder` palette; wall = dark, floor = light), narrower left/right edge quads tinted by the side cells, top/bottom bands in theme-neutral ceiling/floor colors. Reuse a single 1×1 white `Texture2D` + `SpriteBatch` tinting (no per-frame allocations; pre-build quads in `LoadContent`). A small facing indicator (N/E/S/W letter or arrow) + the front tile's name keep the view legible.
  - **HUD:** floor `k/N`, position `(x,y)`, facing, steps.
- **Verify:** manual on a generated campaign: walls block with visible feedback; every tile type renders its palette color in the view; facing updates on each move and the view re-orients; keyboard AND gamepad both move; no dropped frames on walking (observe; exact fps recorded in T4.2).

#### T3.3 — Minimap
- **Depends:** T3.2
- **Files:** `src/LlmRpg.Game/Scenes/DungeonWalkScene.cs` (edit)
- **Do:** Right-side minimap panel: the current floor's grid at small scale (~8 px/cell → 24×24 floor ≈ 192 px), **fog-of-war** (D11): visited cells drawn with their tile color (same palette), unvisited cells near-black; player marker (bright/white cell or dot); header `floor k/N` + a one-line legend hint. Redraws on floor change (state from `DungeonState.Visited` — the runner is the source of truth).
- **Verify:** manual: walking reveals cells behind the player marker; unvisited stay dark; stairs/teleport floor switches redraw the new floor's minimap; panel readable at the default window size; no per-frame allocations (quads/colors cached).

#### T3.4 — Tile event UI + debug actions (K / V)
- **Depends:** T3.3
- **Files:** `src/LlmRpg.Game/Scenes/DungeonWalkScene.cs` (edit)
- **Spec context:** A.2 (§11.2), A.5 (§11.3), D5–D7.
- **Do:**
  - **Event line:** render the last ~3 drained `TileEvent`s, colored per kind (chest = orange, flag = lime, teleport = magenta, floor change = cyan, monster = red); chest toast shows the item name from the event Detail.
  - **Locked doors (D5):** when facing a locked door cell, status line "Locked — press K to simulate handing over the key"; `K` → `runner.TryUnlockDoor(facingDelta)` → `DoorUnlocked` toast; after unlock + crossing, the `FlagSet` toast appears. Unlocked doors render open (palette `+`/door color) in view + minimap.
  - **Monster triggers (D7):** standing on an `M`/`Q` cell shows "Monster here — combat TBD (party: <id>) — press V to simulate victory"; `V` → `runner.SimulateVictory()` → flag toast; cleared cells render as floor in view + minimap and re-show no marker.
  - **Opened chests** render dimmed (view + minimap). HUD adds: flags-set count, opened count.
- **Verify:** manual on a generated campaign: open a chest (toast + dim), unlock → cross a door (flag toast, once), trigger a monster + V (marker → flag toast, cell clears), teleport warp visibly relocates, floor-change toast on stairs; ESC from the dungeon returns to the list.

#### T3.5 — Save wiring + HUD polish + fps check
- **Depends:** T3.4
- **Files:** `src/LlmRpg.Game/Scenes/DungeonWalkScene.cs` (edit)
- **Do:**
  - **Save triggers (D12):** `runner.Save(repo, campaignId)` on dungeon exit (ESC/back to list) AND on every floor change; merge fired flags into `world.json` on each dungeon save (same union as T2.2 — factor a tiny shared helper if convenient, else duplicate the ~8 lines).
  - **HUD:** controls hint line (move / K unlock / V simulate / ESC), dungeon name + theme in the header.
  - **fps:** a small debug fps counter (frames per second, updated 1×/s) on the HUD line — the §21.2 acceptance criterion "frame rate on target hardware" needs a measured number; T4.2 records it.
- **Verify:** manual: walk 30+ steps across ≥2 floors, ESC to list, re-enter → position/steps/flags restored from the state file; `world.json` flags updated after exit; fps counter stable (no per-frame GC churn — observe with the counter); repeated enter/exit leaves no leftover state (runner recreated per entry).

---

### Phase 4 — acceptance + sign-off

#### T4.1 — Acceptance suite (§21.2 gate, headless)
- **Depends:** phase 2 complete (∥ phase 3 — disjoint files)
- **Files:** `tests/LlmRpg.Core.Tests/Poc2WalkTests.cs` (new)
- **Spec context:** A.1 (§21.2 verbatim), A.2, A.5.
- **Do:** One suite encoding §21.2 over 2–3 seeded campaigns (`CampaignFactory` into temp roots; drive via `DungeonRunner` + `WalkTour` directly — no CLI, no window):
  1. **Movement/collision** — wall + out-of-bounds block with no state change; locked door blocks until `TryUnlockDoor`; `Facing` tracks moves.
  2. **Floor transitions** — `N`→`U` and `U`→`N` arrivals exact (D3), facing preserved, `FloorChanged` events; a full tour visits every floor.
  3. **Tile events** — chest opens once + item name + chest flag; door unlock→cross→flag (once); teleport warps to the seeded partner + teleport flag; `M`/`Q` marker → `SimulateVictory` → monster flag + cleared; `X` → `ExitReached`.
  4. **Persistence** — mid-run `Save` → fresh `Load` resumes position/state/flags/steps exactly; **map file bytes unchanged** after a full walk (§12.4 immutability); state file parses via `DungeonStateIo`.
  5. **Determinism** — same campaign seed + same greedy-walk policy → identical final state and identical event transcript (run twice).
  6. **Travelable rule** (D8) — with the stub arc (quest 1 visible, rest hidden), only quest 1's dungeon is travelable; hidden-quest dungeons excluded.
  7. **world.json merge** (D12) — after save + merge, `ReadWorld().Flags` contains every fired flag name.
- **Verify:** suite green; this task's green run **is** the POC 2 headless sign-off evidence (record output in the phase commit).

#### T4.2 — Manual playtest, README, regression
- **Depends:** all previous
- **Files:** `README.md` (edit); no code
- **Do:**
  1. `dotnet build llm-rpg.slnx -c Release` green.
  2. `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green (all suites incl. `Poc2WalkTests`).
  3. POC 1 regression: `poc1 create` + `poc1 show` on a fresh seed still work (nothing in Core broke).
  4. Manual exploration playtest — walk a generated campaign with `--explore` and record the §21.2 checklist: movement/collision feel, view + minimap readability, floor transitions, tile-event wiring observed end-to-end, placeholder-color legibility, **fps on target hardware** (the T3.5 counter's number).
  5. README: add `src/LlmRpg.Poc2/` to the layout table; add a "POC 2" subsection under Build & run (`poc2 walk …`, `--explore …` commands); note POC 2 status (done / date).
- **Verify:** all commands above pass; commit message `feat(poc2): dungeon walkthrough — POC 2 complete`.

---

## 7. Explicitly deferred (do not build in POC 2)

- Combat, battle screen, random-encounter firing (§12.8 intervals are not even rolled; `StepsTaken` persists per D9) → M5.
- Quest completion / reward / next-quest unlock loop (§11.3 needs combat + dialog) → M4.
- NPC dialog, town hub, shops, guild, Cathedral → M2/M3.
- Theme tileset art + real first-person rendering → M7 (§21.2 allows placeholder colors).
- Loot tables beyond chest item names; inventory changes from chests (the toast is display-only — items are NOT added to `inventory.json`).
- Save-version migrations (the `Version` field exists; no migration logic).
- Turn-relative (Wizardry-style) movement, diagonals, run/hold-to-move repeats.
- Teleport chains / multi-hop warps; cross-floor teleport beyond the D4 pairing.
- Climbing back up after the bottom floor (the headless tour ends at the bottom; the scene lets the player wander freely).

---

## Appendix A — spec excerpts (paste the referenced block into the subagent prompt)

### A.1 — §21.2 POC 2 verbatim (game-spec.md L1100–1125)

> **Goal:** pick a dungeon from a campaign and walk it floor-to-floor, validating exploration before combat exists.
>
> **Scope:**
> - Dungeon selection from the campaign's travelable list (§12.5) — minimal list UI (front-runs the M2 Labyrinth Entrance entry).
> - Grid navigation: cell-by-cell movement (keyboard + gamepad), wall/door collision, first-person view with theme tilesets (placeholder colors if theme packs aren't ready), minimap (§16).
> - Tile interactions, non-lethal: chests open (item toast), locked doors show locked/unlocked state (flag-driven, §11.2), teleport tiles warp, stairs change floors. Quest trigger tiles show a "monster here — combat TBD" marker instead of starting a battle; a "simulate victory" button fires the flag so the flag flow is validated without combat.
> - Persistence: visited tiles / opened chests / unlocked doors / flag state saved per dungeon (§12.5); re-entry resumes.
>
> **Acceptance (what it validates):** movement/collision feel, view + minimap readability, floor transitions, tile-event wiring (QuestBinder ↔ flags ↔ saves), theme-texture legibility, frame rate on target hardware.
>
> **Out of scope:** combat, battle screen, loot tables beyond chest items, NPC dialog.

### A.2 — §11.2 flag purposes + §11.3 worked example (game-spec.md L378–405)

> | Purpose | Engine placement | Flag set when |
> |---|---|---|
> | `chest` | Chest tile on a dead end, holding a theme-pool item | Player opens it |
> | `door` | Locked door tile; unlocked by an NPC (inn people hand over a key via `give_item`, or set the flag in dialog) | Player crosses the unlocked door |
> | `teleport` | Teleport tile (floor-to-floor shortcut) | Player uses it |
> | `monster` | Special trigger tile hosting a themed monster party scaled to dungeon level (or the quest's `boss_id` party) | Battle won |
>
> Free-form `set_flag` (any `snake_case` id) also exists for narrative/lore flags — these feed dialog context only, never geometry.
>
> §11.3 (worked example, condensed): Ruler offers "The Amber Rubies" with flags `rubies_recovered` (chest) + `slain_crypt_warden` (monster); QuestBinder places a chest on a dead end and a warden trigger tile; player wins the battle → flag set; opens the chest → flag set; quest → `ready_to_turn_in`; turn-in fires `[complete_quest, give_item, add_quest]`. **POC 2 validates the flag-fire + persistence half only** — turn-in/rewards are M4.
>
> §12.6 QuestBinder: "Quest-gated locked doors stay locked until the binding flag is set by an NPC (key item or dialog)."

### A.3 — §12.7 tile codes + §12.4 map file (game-spec.md L487–491, L446–468)

> `#` wall · `.` floor · `+` door · `D` locked door · `C` chest · `U`/`N` stairs up/down · `T` teleport · `M` monster spawn · `Q` quest trigger · `E` entrance · `X` exit · `*` decor. Runtime state (visited/cleared/flag-set) is stored alongside, not in the grid.
>
> Map file shape (A.3): `{ id, name, theme, level, seed, encounter_rate, created_day, status, floors: [ { index, width, height, tiles (ONE newline-joined string), features: [ { kind: monster_party|chest|decor, x, y, level?, party_id?, item_id? } ] } ], flags: [ { name, purpose, floor, x, y, party_id? } ] }` — the live C# shape is `src/LlmRpg.Core/Models/DungeonModels.cs` (`DungeonFile` / `FloorFile` / `FeatureEntry` / `FlagPlacement`); read it, don't re-derive.

### A.4 — §12.5 travel list & persistence (game-spec.md L470–478)

> - When **all floors** of a dungeon are generated, it is added to the **dungeons a player can travel to** (Labyrinth Entrance list; story dungeons appear only when their quest is visible).
> - State persists per campaign: visited tiles, cleared monster tiles, opened chests, unlocked doors, flag states, random-encounter step counter (§12.8). Re-entering a dungeon resumes its map file.
> - Defeat (TPK) does not reset the dungeon (§9).

### A.5 — §5.2 save layout (flags) + §16 dungeon-crawl UI (game-spec.md L131–149, L930–945)

> §5.2 (condensed): `campaigns/<campaign_id>/` holds `campaign.json`, `party.json`, `inventory.json`, `world.json` (**flags**, quests with visibility, dungeon index), `story/arc.json`, `dungeons/<dungeon_id>.json`. Atomic write (tmp + rename). Save version field for migrations.
>
> §16 (dungeon-crawl bullet): "first-person grid view (confirmed, sign-off §19.2 #1) textured by theme tilesets + minimap; move cell-by-cell; tile events (chest/door/teleport/trigger/stairs); random-encounter cut-in (§12.8)." — POC 2 substitutes placeholder colors (D11) and has no encounter cut-in (no combat).

### A.6 — §12.8 random encounters (game-spec.md L493–506, context only)

> Random encounters are **on** (sign-off §19.2 #2), alongside tile-triggered parties — both feed the same battle flow (§9): each dungeon carries an **encounter rate** (default 12); on entry, `interval = randInt(4, encounter_rate)`; every `interval` steps a random theme-pool party attacks.
>
> **POC 2 does NOT implement this** (no combat): only `StepsTaken` persists (D9). Interval rolling + firing is M5.
