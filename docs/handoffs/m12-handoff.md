# M12 handoff — Dungeon entrance tile: notification + leave option (done 2026-12-26)

**Date:** 2026-12-26 · **Handed off after:** M12 (R12.1–R12.4 / T12.1–T12.3) · **Feat commit:** `5a48b0b` (`feat(m12): dungeon entrance notification + leave option`; parent `1cb7e10` — the M10 handoff) · **Plan:** `docs/plans/playtest-fixes.md` §7 (checklist ticked in the feat commit). This doc commits on its own right (plan rule 4).

## Roles & delegation

> M12 ran inline under the owner take-over directive (`docs/plans/playtest-fixes.md` §2: "Inline under the owner's take-over directive — no subagents"): all research, source edits, Xvfb smoke driving/analysis, docs and commits were performed inline across the two sessions that carried this milestone.

## State at handoff

- **Date:** 2026-12-26. **HEAD:** `5a48b0b` (feat); chain `5a48b0b` → `1cb7e10` (m10 handoff) → `35ad66c` (m10 feat) → `0c963cc` (m9 handoff) → … .
- **Working tree:** only the pre-existing untracked painted `assets/` dirs (`bosses/`, `castles/`, `monsters/`, `portraits/`, `themes/`, `town/`). No modified tracked sources/tests/docs outside this handoff.
- **Build:** `dotnet build llm-rpg.slnx -c Release` → `0 Warning(s) 0 Error(s)`.
- **Suites:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → `[runner] 64 suite(s), 0 failure(s). OK` (unchanged — R12.4 chose no Core change, so no new Core tests and no `TileEventKind` pin churn).
- **Harness:** `--mode canned` → `[harness] OK`; `--actions` → `[action-goldens] 8 section(s), 0 failure(s). OK` (live-model SKIPPED, no model — gated as designed).

## Research findings (R12.1–R12.4)

- **R12.1 — Entrance/exit semantics + tests.** `DungeonRunner.Step` fires `TileEventKind.ExitReached` only on `TileCode.Exit` ('X'); `TileCode.Entrance` ('E') has NO event handling (the tile-event hook has no Entrance branch). `DungeonState.Spawn` places the party on floor 0's first 'E' facing South (`SpawnFacing = 2`), so a fresh dive is born standing ON the entrance cell. `DungeonStateTests.SpawnLandsOnGeneratedEntrance` pins the spawn-on-'E' convention. `TileEventKind` is pinned by `AsciiTests`/`Poc2WalkTests` — adding a new kind would churn those pins (a reason to prefer the scene-derived route).
- **R12.2 — UX pinned (D-M12-1, below).** The owner's ask: "a notification about being at the entrance with an option to leave." Trigger = standing on the entrance cell while armed; presentation = a persistent floating one-line gothic notification (not a modal — M13 made the raycast view a full-window background with translucent floating panels, so a modal would occlude the 3D view); the leave option runs the exact existing `ExitDive` flow; Esc stays unchanged while the prompt shows; the prompt re-arms on re-entry; gamepad parity via A.
- **R12.3 — Input/resume safety.** Edge detection uses `UiKit.JustPressed` against `_previousKeyboard` (and per-button previous for the gamepad); `MenuList` keeps a per-instance `_previousKeyboard`, so the Enter that pushed DiveScene cannot phantom-activate a Labyrinth row on pop. The ctor raises `_resumeResync` (the StatusScene/LabyrinthScene pop-frame precedent) so the first fed frame resyncs the keyboard/gamepad bookkeeping BEFORE any edge detection — the held Enter that pushed the dive can never phantom-interact (step/unlock) or phantom-leave through the entrance prompt. The born-mid-flow arm gate (below) additionally suppresses a prompt on the spawn/first frame.
- **R12.4 — Core event vs scene-derived: SCENE-DERIVED (no Core change).** The runner is already the source of truth; the entrance check is a pure read (`runner.FloorIndex == 0 && grid.InBounds && grid.Get(x,y) == TileCode.Entrance` — no mutation, no RNG, determinism preserved). This avoids churning the `TileEventKind` pins (`AsciiTests`, `Poc2WalkTests`) and keeps the smaller surface, per the plan's "prefer the smaller surface if it satisfies the UX." T12.1 (a Core entrance event) was therefore NOT implemented.

## The fix (T12.2 — DiveScene prompt + leave action; T12.1 skipped per R12.4)

- **`src/LlmRpg.Game/Scenes/DiveScene.cs`** (the only changed source):
  - `EntrancePromptText` — the one-line notification copy (67 chars): `"You stand at the dungeon entrance — Space/Enter: leave the dungeon"` (keys named by WORD — the HintText region rule; the gamepad A parity is silent, matching the footer). `EntrancePromptColor` = the HUD gold family `(236, 210, 154)` (a notification/affordance, not the OrangeRed blocked flash).
  - `_entrancePromptArmed` — the arm state. Seeded in the ctor as `resumedEntry && IsOnEntranceCell()` (the D3 fresh/resumed discriminator is `EncounterInterval > 0`): a RESUMED entry standing on the entrance arms immediately (honest state readout); a FRESH spawn stays UNARMED (the born-mid-flow gate — no prompt on the spawn/first frame).
  - Arm-on-step-off — in `ExecuteStep`'s `StepResult.Moved` branch, after a successful move `if (!IsOnEntranceCell()) _entrancePromptArmed = true;` (re-arm on re-entry — the owner's "walked back over" scenario, and any teleport leftover warp to 'E').
  - Interact precedence — in `ExecuteInteract`, `if (_entrancePromptArmed && IsOnEntranceCell()) { ExitDive(); return; }` runs BEFORE the door-unlock/step-forward path (while the prompt shows, Space/Enter/gamepad A LEAVES; a locked door ahead is unlocked by stepping off the entrance first).
  - `IsOnEntranceCell()` — the pure scene-derived position check (floor 0 + in-bounds + `TileCode.Entrance`), mirroring `IsCurrentCellUnclearedMonsterTile`'s guard style.
  - `Draw` computes the prompt rect (a floating centred one-line gothic panel above the footer hint, hidden while the expanded map modal owns the screen) and passes it to `DrawWalkMode`; `DrawWalkMode` stacks the toast bottom and blocked flash above the prompt (`toastBottom = entrancePrompt.Width > 0 ? entrancePrompt.Y - 6f : hintY - 6f`) and draws the panel topmost via `DrawEntrancePrompt` (shared `DiveChart.DrawPanelChrome` + gold text with a drop-shadow pass, shrink-to-fit font-metric guard).
  - `ExitDive` doc updated (the leave option shares the exact Esc flow). No Core change; no new scene; `HintText` unchanged.
- **Docs:** `docs/plans/playtest-fixes.md` (§7 status line + checklist tick, riding the feat commit); `README.md` (the dive surface description gains the entrance-notification panel; the dive-controls line notes Space/Enter/gamepad-A leave on the entrance tile).

## D-M12-1 pin (the UX, decided in R12.2)

- **Trigger:** standing on floor 0's entrance cell ('E') while `_entrancePromptArmed`.
- **Arm state:** FALSE on a fresh spawn (born-mid-flow gate); arms on every successful step OFF the cell (re-arm on re-entry); arms immediately on a resumed entry already standing on the cell (ctor).
- **Presentation:** a persistent floating one-line gothic notification centred above the footer hint (gold on dark chrome + shadow), NOT a modal choice; the toast stack and blocked flash move above it while it shows.
- **Leave option:** Space/Enter (keyboard) and A (gamepad) on the armed entrance cell run the exact `ExitDive` flow (`PersistDungeonState` + `AdvanceDungeonTripClock` + `Autosave` + `StopThemeLoops` + `PopScene`) — the trip clock advances exactly once, same as Esc.
- **Esc while the prompt shows:** unchanged (Esc leaves the dive as today; the prompt is additive, not a confirmation gate).
- **No Exit ('X') notice added:** the 'X' tile already fires `ExitReached` (a toast); M12 scopes to the entrance cell only.

## Verification (T12.3)

- **Offline gates (post-commit):** build 0W/0E; `[runner] 64 suite(s), 0 failure(s). OK`; `[harness] OK`; `[action-goldens] 8 section(s), 0 failure(s). OK`.
- **Walk-sequence probe (pre-flight):** a standalone Core probe replayed the exact smoke walk against the real `DungeonRunner` + the m7-t42 fixture: spawn (23,8) South on 'E'; encounter interval = 11 (8 moves < 11 → no random encounter mid-walk); the D/W/W/Return/S/S/S/W/S sequence reproduces positions (22,8)→(21,8)→(20,8)→(23,8)→(22,8)→(23,8) with steps 1–8, zero tile events on the path (the door-purpose flag sits at (7,23), off-path), final pose (23,8) steps 8 on 'E' floor 0.
- **In-game canned smoke** (`/tmp/opencode/m12-smoke.py`; Xvfb `:9` 1280×800×24, 1024×600 window, `LLMRPG_BACKEND=canned`; fresh roots `/tmp/opencode/m12-smoke/{art-root,ph-root}` copied from `/tmp/opencode/m7-t42-fixture-root`; captures `/tmp/opencode/m12-smoke/caps/`; **44 assertions, 0 failures** at BOTH tiers):
  - **Visit 1 (fresh):** spawn shows NO prompt (born gate; gold-pixel count in the footer band = 16 < 300); walk off the entrance to (21,8) arms; Enter off the entrance interacts (forward step to (20,8)), not leave; walk back over the entrance (23,8) → prompt VISIBLE (gold = 3023 > 800; band differs 98.9% from the spawn frame); step off (22,8) → prompt HIDDEN (gold 73, < on/3); re-enter (23,8) → prompt VISIBLE again (gold 3023); Esc → Labyrinth list (0.00% differ from the list reference), no re-push/phantom, state saved at (23,8) steps 8, clock morning→afternoon.
  - **Visit 2 (resume onto the entrance):** a held Enter (600 ms) re-activates the row and spans the dive birth frame — the born-mid-flow resync swallows it (NO phantom leave; window alive, prompt visible); the resumed entry standing on the entrance arms the prompt immediately (gold 3023); a fresh Enter tap → leave #2 via the prompt's option → Labyrinth list (0.00% differ), no re-push/phantom, state unchanged (23,8) steps 8, clock afternoon→evening (exactly once per trip).
  - **Visual tier:** captured at BOTH tiers — with-binaries (art; painted `assets/themes/crypt/tileset.png` present, the 3D view shows textured walls/door) and placeholder (ph; flat-colour raycast). The prompt/notification UI is text + gothic chrome only, so it renders identically at both tiers (rule 9: no new art/binaries dependency); painted `assets/` stayed untracked.
  - **Key captures:** `art-02-spawn` (no prompt, HUD `encounter 0/11`, facing S), `art-03-entrance-prompt` (the panel "You stand at the dungeon entrance — Space/Enter: leave the dungeon" above the footer, HUD `(23,8) · facing W · steps 6 · encounter 6/11`, facing chip `facing W — door`), `art-04-walked-away` (no prompt, `(22,8) · steps 7`), `art-07-resume-prompt` (prompt on resume), `ph-03-entrance-prompt` (placeholder tier prompt).
  - No exception/`[dive] failed` lines in either game log.

## Deviations recorded

- **T12.1 (Core entrance event) NOT implemented:** R12.4 chose the scene-derived route (no Core change) — the smaller surface, no `TileEventKind` pin churn, determinism preserved. The suite count stays 64 (no new Core tests).
- **Persistent notification, not a modal choice:** the M13 full-window floating-UI layout makes a modal occlude the 3D view; the prompt is a floating one-line panel and the leave option binds to the EXISTING interact key (Space/Enter/gamepad A) — one-key leave, no modal, no new key.
- **Resume-on-entrance arms immediately vs fresh spawn un-armed:** the D3 fresh/resumed discriminator (`EncounterInterval > 0`) drives the ctor seed; a resumed party standing on the entrance sees the honest readout, a fresh spawn sees nothing (born-mid-flow gate).
- **Toast/flash re-stack:** while the prompt shows, the toast bottom and blocked flash move above the panel (no overlap); the M13 stack is unchanged when the prompt is hidden.
- **No Exit ('X') notice:** 'X' already toasts `ExitReached`; M12 scopes to the entrance cell.

## New API surface / fixture facts

- **Core:** none (R12.4 scene-derived; `TileEventKind`, `DungeonRunner`, `DungeonState` unchanged).
- **Game (`DiveScene` only):** `EntrancePromptText` / `EntrancePromptColor` constants; `_entrancePromptArmed` field; `IsOnEntranceCell()`; `DrawEntrancePrompt(SpriteBatch, SpriteFont, Rectangle)`; `DrawWalkMode(…, Rectangle entrancePrompt)` param; `ExitDive` doc. No new scene, no host/API change.
- **Fixture facts (m7-t42, campaign `campaign_00007432`, seed 29746):** `dg_crypt_01` floor 0 entrance 'E' at (23,8), spawn faces South; row 8 is `....+E` (door '+' at (22,8), floor (21,8)/(20,8)); the only door-purpose flag is at (7,23) (off the walk path); chests at (9,6)/(10,14) (off-path); `encounter_rate = 12` → rolled interval 11 for this seed (> the 8-step walk → no random encounter).
- **Test suites:** 64 (unchanged).

## Next steps

- **M11 — Combat UI prototype fidelity** is the remaining milestone (last in execution order, M13 → M8 → M9 → M10 → M12 → **M11**); `docs/plans/playtest-fixes.md` §6 holds its R11/T11 cards (pin D-M11-1 at research — combat-only + shared gothic kit vs broader reskin).
- After M8–M13: owner re-playtest + launch pre-check (including a real dialog turn) → owner sign-off → milestone asset commit (painted `assets/` tree stays untracked until then).