# POC 2 handoff — start of Phase 4 (acceptance + sign-off)

**Date:** 2026-12-21 · **Handed off after:** Phase 3 (T3.1–T3.5 + the owner-feedback controls rework) · **Commit:** `6abd637`
**Plan:** `docs/plans/poc2.md` (authoritative — §2 delegation rules, §4 design decisions, §6 task cards T4.1/T4.2 + §7 deferred scope).

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **20 suites, 0 failures**.
- Commits: `c57be17` (plan) → `437fa41` (phase 0) → `53e085b` (phase 1) → `c2b6201` (phase 2) → `6abd637` (phase 3). Working tree clean on `main`.
- Phase 3 shipped: the `DungeonWalkGame` host + `--explore <dir> [--dungeon <id>]` hook + D8 travelable list (T3.1); the D11 placeholder first-person view + 3D-style controls (T3.2 + rework, below); the fog-of-war minimap (T3.3); tile-event toasts + K/V debug actions + state-aware rendering + mode-aware Esc (T3.4); save wiring (exit + floor-change triggers, D12 world-flag merge) + HUD name/theme + fps counter (T3.5).
- Owner verification (§21.2 manual checklist, all observed on the seed-4242 fixture): controls "correct"; fog-of-war reveal works; monster marker + `ExitReached` toast; stairs AND teleport floor transitions; BOTH teleport flags fired and merged into `world.json`; K unlock used (`2:6,14`); 326 steps across 3 floors; resume-on-re-enter from the state file; clean exits (0) every session; fps counter stable over a 35+ minute session (the exact number is T4.2's to record on target hardware).

## Deviations from the plan (record)

1. **Controls rework — owner feedback supersedes §7's deferral.** Plan §7 defers "Turn-relative (Wizardry-style) movement"; during T3.2's playtest the owner required it ("left and right to turn the player and forward and back to move in that direction. 3d controls not overhead"). Landed AFTER T3.4 (same file, avoid conflicting edits): W/S = forward/backward step along/away from the facing, A/D = in-place 90° turns; keyboard + D-pad + left stick all map the same way (stick-Y+ = forward per the XNA convention). **Backward preserves Facing** (the camera does not spin when walking backward — the 3D contract). Core: `DungeonRunner` gains `MoveBackward()` (shared `Step(dir, turnTo)` core; Facing preserved), `TurnLeft()`/`TurnRight()` (in-place rotation; no events, no position/steps/visited change); `Move` refactored to delegate to `Step(dir, turnTo: true)`. Tests: 3 scenarios appended to `RunnerTests` (turns cycle/inverse/no-side-effects; backward step preserves facing + steps/visited; backward-into-wall blocks) — suite count stays 20 (no new suite file).
2. T3.4's dimmed-chest color is `(128, 83, 0)` — the exact ~0.5× of Orange (the pin's `(128, 64, 0)` was illustrative).
3. Phase 3 adds no new test SUITE (per the plan's note); the controls coverage went into the existing `RunnerTests` file.

## New runner API (phase 3 — reference for T4.x prompts)

```csharp
// DungeonRunner (additions on top of the phase-2 surface — which is FINAL):
public StepResult Move(Direction dir);        // unchanged contract: Facing becomes dir
public StepResult MoveBackward();             // steps Opposite(Facing), Facing PRESERVED
public void TurnLeft();                       // in-place 90° CCW (N→W→S→E→N)
public void TurnRight();                      // in-place 90° CW  (N→E→S→W→N)
// Everything else (Load/Save/State/FloorIndex/Position/Facing/CurrentGrid/
// TryUnlockDoor/SimulateVictory/DrainEvents/Opposite/Delta) unchanged.
```

Phase-1/2 semantics are unchanged (blocked moves change no state; stairs arrival never re-fires; teleport arrival fires nothing; chest/door/monster flags fire once; map files never mutated). Full detail: `docs/handoffs/poc2-phase-2-handoff.md` §"Implemented runner API" + "Semantics established in phase 1".

## Scene architecture (T4.2's manual playtest uses it — read `Scenes/DungeonWalkScene.cs` first)

- **Modes:** list (D8 travelable rows, Up/Down + Enter) ↔ walk (Enter starts `DungeonRunner.Load`; **Esc in walk mode saves + returns to the list; Esc from the list exits** — the scene owns all escape semantics via `ExitRequested`).
- **Controls (final):** W/↑/D-pad↑/stick-Y+ = forward; S/↓/D-pad↓/stick-Y− = backward (facing preserved); A/←/D-pad←/stick-X− = turn left; D/→/D-pad→/stick-X+ = turn right; K = simulated key hand-off (`TryUnlockDoor`); V = simulated victory (`SimulateVictory`).
- **Render:** facing-based quads (left 3/4 of the window) + minimap panel (right quarter, fog-of-war via `State.Visited`, white player marker); toasts = last 3 drained events over the view's floor band, colored per kind; status priority: blocked flash → monster prompt → locked-door prompt; state-aware rendering (unlocked door → Gold, cleared M/Q → floor, opened chest → dimmed) in view + minimap; HUD = `floor k/N · {name} ({theme}) · (x,y) · facing L · steps N · flags F · chests C · fps {fps}` (width fallback drops the name segment).
- **Save (D12):** `SaveDungeonState` fires on dungeon exit (Esc → list) AND on every `FloorChanged`/`Teleported` drain — `runner.Save` (state file only) + the world-flag union merge (WalkCommand's pattern, duplicated in the scene per the card's file pin).

## Phase 4 tasks (plan §6)

| # | Card | Files | Depends |
|---|---|---|---|
| T4.1 | `Poc2WalkTests` — headless §21.2 acceptance suite over 2–3 seeded campaigns | `tests/LlmRpg.Core.Tests/Poc2WalkTests.cs` (new) | phase 2 (∥ phase 3 — disjoint; unblocked now) |
| T4.2 | Manual playtest + README + regression | `README.md` (edit); no code | T4.1 + phase 3 |

### T4.1 planning notes (orchestrator)

- One suite encoding §21.2's 7 items (drive `DungeonRunner` + `WalkTour` directly — no CLI, no window; `CampaignFactory` into temp roots): movement/collision (wall + out-of-bounds blocks, locked-door block, Facing tracks moves); floor transitions (N→U / U→N exact arrivals, facing preserved, full tour visits every floor); tile events (chest once + item name + flag; door unlock→cross→flag once; teleport warp + flag; M/Q marker → SimulateVictory → flag + cleared; X → ExitReached); persistence (mid-run Save → fresh Load resumes exactly; **map file bytes unchanged** after a full walk; state parses via `DungeonStateIo`); determinism (same seed + same policy → identical final state + transcript); travelable rule (D8 — stub arc lists only quest 1's dungeon); world.json merge (D12 — `ReadWorld().Flags` contains every fired name).
- **Suite count goes 20 → 21.** The green run IS the POC 2 headless sign-off evidence — record the output in the phase commit.
- The phase-2 handoff's "Probe facts for T4.1" section still holds (seed 5153 = same-floor T pair + odd-leftover-to-`E` pairing; seed 4242 facts below).

### T4.2 planning notes (orchestrator)

1. `dotnet build llm-rpg.slnx -c Release` green; `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green (21 suites incl. `Poc2WalkTests`).
2. POC 1 regression: `poc1 create` + `poc1 show` on a fresh seed (nothing in Core broke).
3. Manual exploration playtest (`--explore`, DISPLAY required — see environment notes) recording the §21.2 checklist: movement/collision feel, view + minimap readability, floor transitions, tile-event wiring end-to-end, placeholder-color legibility, **fps number from the T3.5 counter** (the owner's target hardware; the counter proved stable in phase 3 but the number was never reported).
4. README: add `src/LlmRpg.Poc2/` to the layout table; add a "POC 2" subsection under Build & run (`poc2 walk …`, `--explore …`); note POC 2 status (done / date).
5. Final commit: `feat(poc2): dungeon walkthrough — POC 2 complete`.

## Fixture facts (seed 4242 → `campaign_00001092`, dungeon `dg_crypt_01` "the Ossuary Warrens", crypt, level 3, 3 floors 24×24)

- Floor 0: `E` (23,10) = spawn, facing S (wall south); `M` (13,14) party `crypt_band0_skeletons` (+ a second `M` tile); `N` (4,18) → floor 1's first `U` = (18,21); `X` (1,21).
- Floor 1: `C` (13,9) item `chalk_of_warding`; `D` (16,14); `T` (6,17); `U` (18,21); `N`; `X`.
- Floor 2: `M` (17,0) party `crypt_band0_goblins`; `C` (22,6) item `bone_dust`; `T` (23,12); `D` (6,14); `U`; `X`.
- The single T pair is CROSS-FLOOR: (1,6,17) ↔ (2,23,12). Flags: `slain_crypt_warden` (teleport purpose, floor 1 (6,17)) + `opened_crypt_vault` (teleport purpose, floor 2 (23,12)).
- **The fixture carries phase-3 playtest state** (`dg_crypt_01.state.json`: floor 2, 326 steps, both flags fired, `2:6,14` unlocked) — delete the state file (or copy the campaign dir) for a fresh-entry run.

## Orchestration conventions (carry forward)

1. One task card = one fresh subagent (`general`). Prompt = plan §2 common preamble + the card + referenced Appendix A excerpts + design decisions (D#) + the verified API notes above.
2. Dispatch strictly sequentially. Subagents never commit; the orchestrator commits per phase. Verify each card's Verify section yourself.
3. T4.1 is headless (normal protocol). T4.2's manual playtest needs DISPLAY — see environment notes.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK; `--out` temp roots under `/tmp/opencode` (never the real XDG dir).
- **Window protocol:** Xwayland `:1` (under cosmic-comp); `DISPLAY=:1` required for every `--explore` window run — a VALID campaign run without it hangs indefinitely (SDL blocks at window init; `timeout 30` + exit 124 = hung). Deterministic exit-1 paths (`--explore` no value, `--dungeon nosuch`) work headless.
- **Key injection:** `/tmp/opencode/xtest-venv/bin/python /tmp/opencode/xclick-send.py :1 --pid <gamePid> <key>` (click-to-focus + XTest; the compositor reverts bare `set_input_focus`, and name-based window matching catches orphans — always target by `_NET_WM_PID`). Helper listing: `/tmp/opencode/xkey.py`.
- **Visual verification:** GL windows can't be screenshotted (no scrot/import/xdotool) — the owner's eyes are the pixel channel; the orchestrator injects keys, the owner reports.
- Fixture campaign: `/tmp/opencode/poc2-explore/campaigns/campaign_00001092` (shared — never delete its map files; the state file is disposable).
- POC 2 scope reminder: NO combat (M5), no quest loop (M4), no dialog (M2/M3), theme art is M7 — placeholder colors only.

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -5` (expect `6abd637` → `c2b6201` → `53e085b` → `437fa41` → `c57be17`), `git status --porcelain` (expect ONLY this untracked handoff doc), build green, 20 suites green.
2. Read this doc + plan §6 phase-4 cards + Appendix A (§21.2 verbatim).
3. Dispatch T4.1 (new `Poc2WalkTests` — the 21st suite), then T4.2 (README + manual playtest + POC-1 regression; final commit `feat(poc2): dungeon walkthrough — POC 2 complete`).