# POC 2 handoff — start of Phase 3 (MonoGame exploration scene)

**Date:** 2026-12-21 · **Handed off after:** Phase 2 (T2.1–T2.2) · **Commit:** `c2b6201`
**Plan:** `docs/plans/poc2.md` (authoritative — §2 delegation rules, §4 design decisions, §6 task cards T3.1–T3.5 + phase 4).

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **20 suites, 0 failures**.
- Commits: `c57be17` (plan) → `437fa41` (phase 0) → `53e085b` (phase 1) → `c2b6201` (phase 2). Working tree clean on `main`.
- Phase 2 shipped: `WalkTour` (target collection + BFS pathfinding, T2.1) and the `poc2 walk` headless driver (`src/LlmRpg.Poc2/Commands/WalkCommand.cs`, T2.2) — end-to-end verified on seed 4242: every tile-event class in the transcript, both teleport flags merged into `world.json`, resume with zero moves, byte-identical determinism across roots, `--dungeon nosuch` clean exit 1, 0xC0DE auto-create tour with `skips: 0`.

## Orchestration conventions (carry forward)

1. One task card = one fresh subagent (`general`). Prompt = plan §2 common preamble + the card + referenced Appendix A excerpts + design decisions (D#) + the verified API notes below.
2. Dispatch strictly sequentially (shared `dotnet build`/test races; the owner said "one by one"). Subagents never commit; the orchestrator commits per phase. Verify each card's Verify section yourself.
3. After the phase: full test suite → phase commit → next handoff doc (`docs/handoffs/poc2-phase-4-handoff.md`).

## Verified APIs (final shape — reference for T3.x/T4.x prompts)

The phase-1/2 runner surface is FINAL — do not re-derive or edit it in phase 3 (full detail in `docs/handoffs/poc2-phase-2-handoff.md` §"Implemented runner API" + "Pinned event Detail formats"; the essentials):

```csharp
namespace LlmRpg.Core.Dungeons;

public enum Direction { North = 0, East = 1, South = 2, West = 3 }   // D2 facing ints
public enum StepResult { Moved, BlockedWall, BlockedLockedDoor }
public enum TileEventKind { ChestOpened, FlagSet, DoorLocked, DoorUnlocked,
                            Teleported, FloorChanged, MonsterMarker,
                            SimulatedVictory, ExitReached }
public readonly record struct TileEvent(TileEventKind Kind, string Detail);

public sealed class DungeonRunner   // Load/Save/Move/TryUnlockDoor/SimulateVictory/DrainEvents
{ /* DungeonState State; int FloorIndex; (int X, int Y) Position; Direction Facing; Grid CurrentGrid */ }

public static class WalkTour       // CollectTargets(DungeonFile) + FindPath(Grid, from, to, allowLocked)
```

`DungeonState` (snake_case JSON): Version, DungeonId, FloorIndex, X, Y, Facing (int 0–3), StepsTaken, Visited/OpenedChests/UnlockedDoors/ClearedCells/Flags (cell keys `"floor:x,y"` via `DungeonCells.CellKey`). `SaveRepository`: `ReadWorld`/`WriteWorld`/`ReadCurrentCampaign` (null when the pointer is missing/empty)/`WriteDungeonState`/`ReadDungeonState` (`.state.json` alongside the immutable map file).

**Pinned event Detail formats** (T3.4 toasts render these verbatim): DoorLocked `locked door {key} — simulated key hand-off (TryUnlockDoor)`; DoorUnlocked `unlocked door {key}`; FloorChanged `floor {from} -> floor {to}`; Teleported `teleport {src} -> {dst}` / exactly `no pair — stay`; MonsterMarker `party {partyId} — combat TBD — simulate victory`; SimulatedVictory `simulated victory at {key}`; ExitReached `exit reached at {key}`; ChestOpened = item display name; FlagSet = the flag name.

**Phase-1 semantics (do not re-derive):** blocked moves change no state; stairs arrival never re-fires; teleport arrival fires nothing (partner joins Visited; source-cell teleport flag fires once); chest/door/monster flags fire once; `Load` without a state file spawns at floor-0 `E`; the map file is never mutated (§12.4).

## T2.2 walk-driver conventions (reference for T3.x + T4.1)

- **Event line format** (T2.2 transcript): `[poc2] floor {F} ({x},{y}) dir {N/E/S/W}: {Kind} — {Detail}` — post-op runner position; SimulateVictory ops use the Facing letter. T3.4's toast lines may adapt, but keep Kind + Detail verbatim.
- **Warp rule (position-based):** after a step, `expected = posBefore + Delta(dir)` on the pre-move floor; floor/position differing from expected ⇒ the step warped — stepped-on cell == target ⇒ done, else re-path. (T3.x is free-roam — no tour — but the same runner events drive the toasts.)
- **Monster check:** the driver calls `SimulateVictory()` after EVERY move landing on an uncleared `M`/`Q` cell. T3.4 makes this the manual `V` key instead.
- **D12 merge pattern** (T3.5 reuses): `repo.ReadWorld` → union fired flags (existing order kept, new appended) → `repo.WriteWorld`; `runner.Save` writes the state file ONLY.
- **Probe facts for T4.1** (seed 4242 → `campaign_00001092`, travelable dungeon `dg_crypt_01`, 3 floors): floor 0 `E=1 M=2 N=1 X=1`; floor 1 `C=1 D=1 N=1 T=1 U=1 X=1`; floor 2 `C=1 D=1 M=1 T=1 U=1 X=1`; the single T pair is CROSS-FLOOR (1,6,17)↔(2,23,12); the dungeon's only flags are `slain_crypt_warden` + `opened_crypt_vault` (both teleport-purpose, on the T cells). Seed 5153 → 2-floor crypt with a same-floor T pair + odd-leftover-to-`E` pairing.

## Phase 3 tasks (plan §6 — all edit `Scenes/DungeonWalkScene.cs`; strictly sequential)

| # | Card | Files | Depends |
|---|---|---|---|
| T3.1 | `DungeonWalkGame` host + `--explore` hook + travelable list | `src/LlmRpg.Game/DungeonWalkGame.cs` (new), `src/LlmRpg.Game/Scenes/DungeonWalkScene.cs` (new), `src/LlmRpg.Game/Program.cs` (edit: `--explore` hook) | T1.8 |
| T3.2 | First-person view + movement (keyboard + gamepad) | `Scenes/DungeonWalkScene.cs` (edit) | T3.1 |
| T3.3 | Minimap (fog-of-war) | `Scenes/DungeonWalkScene.cs` (edit) | T3.2 |
| T3.4 | Tile event UI + debug actions (K unlock / V simulate) | `Scenes/DungeonWalkScene.cs` (edit) | T3.3 |
| T3.5 | Save wiring + HUD polish + fps counter | `Scenes/DungeonWalkScene.cs` (edit) | T3.4 |

### T3.x planning notes (orchestrator)

- **DISPLAY REQUIRED:** phase 3 is the first visual phase — MonoGame needs a window. Check `echo $DISPLAY` at session start. If the machine is headless, cards still implement + build green, but the manual Verify steps cannot run — record that and hand the owner the §21.2 manual checklist (movement/collision feel, view + minimap readability, floor transitions, tile-event wiring, placeholder-color legibility, fps number from the T3.5 counter). Never open a window in a headless shell — the `--explore` hook must fail cleanly without one (the `--grid` precedent: stderr + exit 1 when the window cannot open).
- **Reuse map (plan §3):** `PocGridScene.cs` — `LegendOrder` tile palette, font-fallback degradation, `_previousKeyboard` edge detection, load-before-window pattern; `GridViewerGame.cs` + `Program.cs` `--grid` block — GameBase host + arg-hook + exit-without-window pattern; `Game1.cs` threading contract — the scene does NO background work (all file reads in the ctor before the window opens; no locks).
- **D8 travelable list** in the scene: same rule as T2.2 (`status == "accessible"` AND no hidden/invisible quest referencing it); `--dungeon <id>` picks that id directly. Stub arc ⇒ only quest 1's dungeon lists.
- **D11 placeholder colors** (§21.2 allows it — theme packs are M7); fog-of-war draws only visited cells (minimap source of truth = `DungeonState.Visited` via the runner).
- **D12 save triggers (T3.5):** `runner.Save` on floor change AND on dungeon exit (ESC/back to list) + the world.json union merge (T2.2 pattern — factor a tiny shared helper or duplicate the ~8 lines).
- **Suite count stays 20 through phase 3** (no new test files — the scene is manual-verified). T4.1 (`tests/LlmRpg.Core.Tests/Poc2WalkTests.cs`) brings it to 21.
- Suggested phase-3 commit message: `feat(poc2): phase 3 — MonoGame exploration scene (T3.1–T3.5)`.

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -5` (expect `c2b6201` → `53e085b` → `437fa41` → `c57be17` → `1cd374d`), `git status --porcelain` (expect ONLY this untracked handoff doc), build green, 20 suites green.
2. Read this doc + plan §6 phase-3 cards + Appendix A; check `echo $DISPLAY`.
3. Dispatch T3.1 (sequential), then T3.2 → T3.5 (all edit `DungeonWalkScene.cs`).
4. Then phase 4: T4.1 (`Poc2WalkTests` — headless §21.2 acceptance suite over 2–3 seeded campaigns; depends only on phase 2, may be pulled forward if the owner prefers) → T4.2 (manual playtest + README + POC-1 regression; final commit `feat(poc2): dungeon walkthrough — POC 2 complete`).

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK; use `--out` temp roots under `/tmp/opencode` (never the real XDG dir).
- Leftover verify artifacts from phase 2 (harmless, in /tmp): `poc2-walk*`, `poc2-auto*`, `probe-tiles` probe project + `probe-campaign-*` dirs.
- POC 2 scope reminder: NO combat (M5), no quest loop (M4), no dialog (M2/M3), theme art is M7 — placeholder colors only.
