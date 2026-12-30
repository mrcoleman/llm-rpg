# Post-M7 playtest feedback — fix milestones (M8–M13)

**Status:** plan — ready to execute (orchestrator inline; no subagents) · **Date:** 2026-12-25
**Base:** M7 ship candidate `2b3a63d` · handoff `60b47ea` · 61 suites green · build 0W/0E · working tree: untracked painted `assets/` only.
**Source:** owner playtest feedback — verbatim in `docs/handoffs/m7-t62-playtest-feedback.md`; prototype reference copy `docs/reference/crypts-of-valoria-prototype.html`.
**Scope:** six milestones, one per feedback item. Each milestone = research card(s) (R*) → fix card(s) (T*) → verify gate → `feat(mN)` commit + `docs(handoff): mN handoff`. M7 is closed (owner directive 2026-12-25 — T6.2 signed off; see `docs/handoffs/m7-t62-playtest-feedback.md`); these milestones are the follow-up work.
**Priority (owner directive, 2026-12-25):** **M13 is the HIGHEST priority** — the gameplay hinges on the smooth 3D dungeon navigation + Labyrinth Chart minimap being done. M13 runs first; the other five follow.

## 1. Milestones (execution order — M13 first)

| # | Priority | Feedback item (owner's words) | Outcome gate |
|---|---|---|---|
| **M13** | **1 — HIGHEST (owner: gameplay hinges on it)** | "navigation was crude … not a 3d dungeon crawler … mini map and navigation" | smooth textured 3D raycast view + prototype-style Labyrinth Chart minimap (explored cells, entities, directional arrow, expandable) + compass |
| M8 | 2 | "all I got was 'Audience granted — state your business, traveler.'" | a real dialogue turn returns a model reply on the default backend (non-canned), verified on in-process CPU, in-process Vulkan, sidecar |
| M9 | 3 | "choice of 3 dungeons … all but one dungeon should be hidden … unlock as the game progresses" | fresh campaign → 1 travelable dungeon; others hidden; unlock on quest accept / story progression |
| M10 | 4 | "item use is not available in M5. We're in M7. What's up with that?" | Item row works in battle — consumables with effects, inventory consumed & persisted; no stale M5 text |
| M12 | 5 | "walked back over the entrance tile nothing happened … notification … option to leave" | stepping onto the entrance tile shows a prompt with a leave option running the normal exit flow |
| M11 | 6 | "None of the ui was even close to the prototype." | BattleScene matches the prototype's gothic combat presentation (panels, hero cards, meters, encounter bar, command grid, log) |

**Execution order (owner priority, 2026-12-25): M13 → M8 → M9 → M10 → M12 → M11.** M13 does not wait on M11's gothic UI kit (if M11 has not landed, M13 uses its own primitives / coordinates with the kit design); M11 can later reuse M13's kit if it lands first. All six are otherwise independent.

## 2. How we work (house rules carried from M7)

0. **Reconciliation at kickoff:** re-read the triage in `docs/handoffs/m7-t62-playtest-feedback.md`, the prototype copy, `docs/design/combat.md`, `docs/design/game-spec.md` §12.5/§12.7/§15.2 + the M7 handoffs; confirm each milestone's Current state against live code and update cards where it differs.
1. **One card at a time; research first.** Each milestone runs the research cards (deliverable: findings recorded in the milestone handoff + decisions pinned), then the fix cards. Inline under the owner's take-over directive — no subagents.
2. **Fix cards small:** one source file (+ one test file); presentation cards are one scene/wiring file (+ the shared UI kit when introduced). Split anything larger.
3. **Rule 9 — placeholder path stays green:** every change degrades cleanly with no binaries (flat-color raycast, initials, tinted quads). Verify at both tiers where relevant; record the tier per card.
4. **Determinism:** Core is seed-deterministic (no wall clock / System.Random / GUID). Tests assert invariants/bounds, never magic outputs. Owner feedback that changes a pinned expectation (`IsTravelable`, `BattleActionKind`) updates tests + is recorded as an owner-approved deviation (m7 rule 10).
5. **Verify every card:** build 0W/0E; full Core suite green; harness canned → `[harness] OK`; `--actions` → 8 sections OK (live model-gated); card-specific live/visual smoke. Suite count grows with new Core tests; the green run is the gate.
6. **Visual smoke:** Xvfb `:9` (1280×800×24); fresh `--root /tmp/opencode/m8..m13-*` per run (copy fixtures; never the real XDG dir); `LLMRPG_BACKEND=canned` for UI smokes, real model for M8; `xhold/xcap` toolkit; pin probes. Port 1234 (krea2) off-limits.
7. **Commits:** `feat(mN): ...` per milestone (checklist ticks ride it) + `docs(handoff): mN handoff` (state, gate evidence incl. visual tier, deviations, new API surface, fixture facts, next steps). Painted `assets/` PNGs stay untracked; milestone asset commit waits for the owner's keyfail/WAV decision + final sign-off.
8. **Owner feedback supersedes the plan** — record deviations in the handoff; tick this doc's checklist as cards land.
9. **Re-gate (after M8–M13):** owner playtest + launch pre-check (now including a real dialog turn — the pre-check gap recorded in M8) → owner sign-off → milestone asset commit (the painted `assets/` tree + the keyfail/WAV call).

## 3. Milestone M8 — Real-model dialogue on the default backend

**Status:** done (2026-12-25) — R8.1–R8.4 / T8.1–T8.4 shipped; D-M8-1 pinned (grammar-enforced think budget, both backends, no native hook) + evidence in [`docs/handoffs/m8-handoff.md`](../handoffs/m8-handoff.md). The residual `request_work` burn (unknown item ids) closed by a grammar item-id enum (the closed `ItemCatalog` set) + a `new_dungeon` IFF Rules sentence; the cap-pressure truncation class (full quest array on a cap-256 topic) closed by the unified 512 dialog cap (D12's 256 ceiling superseded — recorded deviation 6).

### Problem
Owner: "When asking the ruler in the castle anything, all I got was 'Audience granted - state your business, traveler.'"

### Current state (triage — confirm in R8.1)
- Observed string is `castle_ruler.canned_lines[0]` (`assets/npcs.json` L101) — emitted by `RaonActionEngine.Canned` (`CannedLines[0]`, L331–335). Canned fallback fires on backend failure, empty reply (`ThinkStripper` emitted nothing — `</think` never closed), invalid after repair, or `_backend is null` (canned mode / chain exhausted).
- Strongest lead: `RaonRuntimeConfig.SidecarReasoningBudget = 64` (L71) is **sidecar-only**; `InProcessRaonBackend` ignores `ReasoningBudget` (the comment: "its think-cap is a deferred follow-up"). Default `auto` → **in-process CPU** (`LLMRPG_GPU=0`). The same comment records un-capped thinking leaves `</think` unclosed → empty reply → per-turn canned fallback. The T6.2 launch pre-check exercised warmup only (no action grammar, no real turn).
- Code refs: `RaonActionEngine.cs` L189–204 / L267–271; `ThinkStripper.cs` L45–54 / L77–87; `RaonDialogueEngine.cs` L559–567; `RaonRuntimeConfig.cs` L60–71; `InProcessRaonBackend.cs` L179–194 (no reasoning budget field in BuildInferenceParams).

### Research tasks
- **R8.1 — Reproduce the canned fallback (default + matrix).** Live harness runs: `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions --mode inprocess --npcs castle_ruler`; same with `--gpu --device Vulkan1`; sidecar (`--mode sidecar --server ~/.local/share/llm-rpg/raon-native/linux-x64/llama-server --gpu --device Vulkan1 --npcs castle_ruler`); all four NPCs (`--npcs castle_ruler,castle_warden,castle_sage,guildmaster`). Capture `[engine]`/`[actions]` lines (failure, empty reply, invalid-after-repair, caps, seed) + raw output where reachable. Also drive ONE real game turn (default launch, fresh root, real display/Xvfb) and capture the log + DialogScene status line (`ActiveBackendName ?? "canned lines"`). Deliverable: which branch produced the canned line, root cause, raw sample, per-backend matrix.
- **R8.2 — Audit backend selection + fallback chain.** `RaonDialogueEngine.StartAsync`, `RaonRuntimeConfig.Build`/`ResolveBackendMode`, `IRaonBackend`, `RaonBackendMode.Auto`: does Auto fall back in-process → sidecar on a per-turn failure or only on startup failure? Is `_backend is null` reachable (canned env, missing model/native)? Timeouts? Record.
- **R8.3 — Find the in-process think-cap lever (pin D-M8-1).** Inspect the KRAFTON fork + vendored LLamaSharp (`third_party/llamasharp/`, patches README) + `RaonOptions.ReasoningBudget`/`SidecarReasoningBudget` + `ActionGrammar.DialogArray` for a way to cap/close thinking in-process. Options: (a) native/fork reasoning-budget sampler/grammar; (b) token-budgeted think + forced close/retry; (c) per-turn auto fallback to sidecar; (d) combination. Decide with latency/determinism/complexity trade-offs; record.
- **R8.4 — Validation-side check.** With thinking closed, do real replies validate/repair cleanly for the castle trio + guildmaster? Any `castle_ruler`-specific context/grammar issue? Check context size vs ~600-token budget and 256/512 caps (cap includes thinking).

### Fix tasks
- **T8.1 — Implement the fix** in `src/LlmRpg.Inference` (per R8.3; `InProcessRaonBackend`/`ThinkStripper`/`RaonOptions`/`RaonRuntimeConfig` as needed). Canned remains the last resort; sidecar parity; update stale comments/docs. A normal turn must emit a non-empty answer + valid action array.
- **T8.2 — Deterministic tests + harness.** Unit-test the new logic where deterministic (think-budget/cap/stripper/fallback selection). Keep the live section model-gated (R1 opt-in); record the live command + output tail; verify `--mode inprocess --npcs castle_ruler` returns a valid non-canned reply.
- **T8.3 — End-to-end verification.** Real model, fresh root: castle → Talk to the Ruler → Greet + free-text + Ask about a quest → generated replies (≠ `canned_lines[0]`), status line shows the backend name, dialog memory persists. Repeat Warden/Sage. Verify in-process CPU, in-process Vulkan, sidecar; canned mode unchanged. Record timings.
- **T8.4 — Docs/handoff.** `docs/handoffs/m8-handoff.md`: root cause, fix, evidence, rates. README runtime notes if a knob/default changed. Add "a real dialog turn" to the T6.2 launch pre-check checklist (record the warmup-only gap).

### Acceptance
Default launch returns model text for the ruler (not the canned line); same across the castle trio; status line shows the active backend; in-process Vulkan + sidecar also return model replies; canned mode still canned; suites green.

## 4. Milestone M9 — Dungeon unlock progression

**Status:** done (2026-12-25) — R9.1–R9.4 / T9.1–T9.3 shipped; D-M9-1 pinned (Rule A) + evidence in [`docs/handoffs/m9-handoff.md`](../handoffs/m9-handoff.md). Fresh campaign shows exactly one travelable dungeon (quest 1); posted side-quest dungeons lock until accepted (the story-gate escape keeps quest 1's shared barkeep-bound dungeon travelable); story turn-in unlocks the next story dungeon; locked dungeons are omitted (no hint row, no "???" rows).

### Problem
Owner: "When I go to the labyrinth entrance, it gives me a choice of 3 dungeons. The initial states of all but one dungeon should be hidden. They should unlock as the game progresses."

### Current state (triage — confirm in R9.1)
- `QuestOps.IsTravelable` (`QuestOps.cs` ~L524): index `Status == "accessible"` AND no quest entry referencing the dungeon with `!Visible`.
- `LabyrinthScene.BuildTravelableList` (L380–394) lists every `IsTravelable` entry → 3 rows at start: story quest 1's dungeon + 2 inline side-quest dungeons (the barkeep side quest binds onto quest 1's dungeon — no extra entry).
- `CampaignFactory` story loop (L243–277) → index `bound.Status`; stub arc quest 1 `active`+visible, later story quests `hidden`+not visible (`StubArcGenerator.cs` L124–125; chronicler shape to confirm). Side-quest seeding (L280–380): posted side quests `Visible: true, Status: "hidden"`; inline defs add `accessible` dungeons.
- `QuestOps.TurnIn` promotes the successor story quest to `visible + active` (M4 D1 auto-offer) → its dungeon unlocks. Tavern request-board accept (`TavernScene`/`QuestOps`) turns a posted side quest active — verify.

### Research tasks
- **R9.1 — Audit initial visibility.** New stub-arc + chronicler-shape campaign: every dungeon index entry (id/status), every quest (id/kind/status/visible/dungeon), `IsTravelable` per dungeon, the Labyrinth rows. Confirm the 3 rows and sources. Also the completed/archive path.
- **R9.2 — Pin the unlock rule (D-M9-1, confirm with owner).** Read spec §12.5 ("story dungeons appear only when their quest is visible"), §11 lifecycle, M4 D1/D2 (posted side quests visible+hidden; D2 dropped the status-hidden conjunct), `TavernScene` accept, `QuestOps.TurnIn`/`AddQuest`. Decide: story dungeons travelable iff their visible story quest is current/unlocked (active / ready_to_turn_in / completed) — later story quests hidden until predecessor completes; side dungeons travelable only once the side quest is accepted (active), not while merely posted/hidden (the D2 change); hidden entries omitted from the list (vs locked "???"), optional hint line ("more dungeons unlock as quests progress", count only); completed & visible quests keep their dungeon re-enterable (§12.5 resume). Record; flag any divergence from spec §12.5.
- **R9.3 — Find every dependency of `IsTravelable`.** `WalkCommand.SelectTravelableDungeon`/POC 2, M4/M5/M6/M7 acceptance tests, `QuestJournalScene` visibility, smoke scripts, the `ExistingQuest1` bind (consistency: a posted hidden side quest must not block the story dungeon — the !Visible conjunct only blocks when a quest is NOT visible). Plan test updates (owner-approved, rule 10).
- **R9.4 — Check the chronicler path.** `ChroniclerArcGenerator` + `CampaignLoadingScene` + `CampaignFactory` for the same initial shapes (quest 1 visible/active, later hidden, side-quest seeding identical).

### Fix tasks
- **T9.1 — Core rule + tests.** Implement the decided rule in `QuestOps` (single source; helper as needed); tavern accept unlocks the side dungeon; story `TurnIn` unlocks the next story dungeon. Add Core tests (new suite or append as appropriate): fresh campaign → exactly 1 travelable; hidden remain hidden; side accept unlocks; story turn-in unlocks next; completed re-enterable; idempotent; determinism. Update pinned expectations where owner-approved.
- **T9.2 — LabyrinthScene UI.** Uses the rule; fresh campaign shows one row; re-entering after accept/turn-in shows new rows; optional progress hint; empty-list line unchanged; placeholder tier fine.
- **T9.3 — Verify.** Suites green; POC 2 walk regression; canned smoke fresh root: list = 1 → accept posted side quest at tavern board → back to labyrinth → 2 → story turn-in (fixture/accelerated) → next story row appears; grep no hidden dungeon listed.

### Acceptance
Fresh campaign: one travelable dungeon; hidden omitted; side accept + story turn-in reveal their dungeons; no hidden dungeon reachable; suites green.

## 5. Milestone M10 — Combat item use

**Status:** done (2026-12-25) — R10.1–R10.4 / T10.1–T10.3 shipped; D-M10-1 pinned (separate `ConsumableEffects` table keyed by item id + battle-only ally-targeted effects; consumption persisted via `BattleResult.ConsumedItems` → `CombatFlow.ResolveOutcome` on every outcome) + evidence in [`docs/handoffs/m10-handoff.md`](../handoffs/m10-handoff.md). Combat.md §9 updated (D14 Item-enabled addendum §9A; M5 enum pin superseded — owner-approved deviation).

### Problem
Owner: "In combat, it says that item use is not available in M5. We're in M7. What's up with that?"

### Current state (triage — confirm in R10.1)
- `BattleScene.ItemDisabledHint = "Item use is not available in M5"` (L159); `(MenuChoice.Item, "Item", ItemDisabledHint, false)` (L220–243) — Item permanently disabled.
- `docs/design/combat.md` §9 D14 deferred item use ("consumables have no effect schema in ItemCatalog; deferred to a later milestone"); M7 never landed it. `ItemCatalog` has `Type == "consumable"` entries (e.g. `minor_healing_herb`, `chalk_of_warding`) with `Bonus == null` — no effect schema. `BattleActionKind` has no `Item` member; `BattleSession`/`CombatEngine` resolve Attack/Guard/Flee/Skill/Spell only.
- `BattleScene` gets party/inventory through the host; battle outcome persistence runs in `DiveScene.OnBattleComplete` → `CombatFlow.ResolveOutcome` (party/inventory writes).

### Research tasks
- **R10.1 — Consumables + effect schema (D-M10-1).** List every `ItemCatalog` entry with `Type == "consumable"` (id/name/tier/value) + spec §15.2/§9 intended uses. Design ONE deterministic Core effect table (heal HP fixed/percent, restore TP, cure statuses, buffs; exact numbers vs `CombatRewards`/`LevelScaling` bands). Decide data shape: trailing optional on `ItemDef` (source-compatible) vs a separate `ConsumableEffects` table keyed by id (least invasive; keep tests/save compat). Decide out-of-combat use (battle-only unless cheap + carded).
- **R10.2 — Battle flow + persistence.** BattleScene Item row → consumable picker (inventory counts/names; empty state "no items") → target picker where needed (ally/self/enemy) → apply in `BattleSession` (`BattleActionKind.Item` + `BattleAction` item id trailing optional, or dedicated path; turn consumed → enemy turn follows) → log + floating number; consume on use; how consumption persists across victory/flee/TPK (BattleScene working inventory copy; outcome callback/`CombatFlow.ResolveOutcome`; check what `BattleResult` carries — define a clean delta channel).
- **R10.3 — Guardrails/invariants.** Dead targets; last item; non-consumables excluded; zero consumables; status cures; determinism (no RNG or seeded?); enum members + 2-arg `BattleAction` compatibility; M5 tests pinning the enum (`BattleSessionTests`, `CombatEngineTests`, `M5AcceptanceTests`); update `docs/design/combat.md` §9 D14 note or record the deviation.
- **R10.4 — Stale-text audit.** grep the M5 hint + "not available in M5" in source/tests/docs/smoke scripts; list every place to update.

### Fix tasks
- **T10.1 — Core: consumable effects + battle item resolution + tests.** Effect table; `BattleActionKind.Item` (or decided path) + resolution in `CombatEngine`/`BattleSession`; inventory consumption contract; tests: each effect, turn order, targeting, no-stock, determinism, backward compat (other actions unchanged), enum/action pins.
- **T10.2 — Game: BattleScene item flow.** Enable Item row; remove the M5 hint; consumable picker from live inventory; target picker as needed; apply/log/floats; consume + persist via outcome flow; empty state; update comments/hints; keep the keyboard/picker contracts.
- **T10.3 — Verify.** Core suites green; canned smoke (fixture with consumables, fresh root): battle → Item → pick → target → HP/TP change + inventory decremented + persisted after victory/flee; empty state; grep confirms stale string gone; record evidence + tiers.

### Acceptance
Item row works for every consumable; inventory decremented + persisted through victory/flee/TPK as decided; no stale M5 hint; combat flows unchanged; suites green.

## 6. Milestone M11 — Combat UI prototype fidelity

**Status:** done (2026-12-26) — R11.1–R11.4 / T11.1–T11.3 shipped; D-M11-1 pinned (combat-only + shared `Ui/GothicUi.cs` gothic kit, adapted to the owner-supplied `prototype-combat.jpeg` full-bleed crypt layout; M13 DiveChart chrome delegates to the same kit) + evidence in [`docs/handoffs/m11-handoff.md`](../handoffs/m11-handoff.md). 64 suites unchanged (presentation-only; no Core change); visual smoke 55/55 at both tiers + TPK regression + victory/flee/boss evidence.

### Problem
Owner: "Combat played fine. None of the ui was even close to the prototype."

### Current state (triage — confirm in R11.1)
- `BattleScene` has functional panels (party/enemy/log/action, pickers, turn-order dots, floating damage numbers) with M5 layout constants (L121–166) but plain rectangle/text rendering.
- Prototype combat presentation (`docs/reference/crypts-of-valoria-prototype.html`): gothic dark panels with gold/bronze double borders + gradients; header bar (brand, floor subtitle, HUD pills); encounter bar (enemy name + HP track) over the viewport; party panel "Guild Party" with hero cards (portrait frame, name/class, HP/TP meter tracks with HP trail + status badge, active-turn highlight ring); command panel ("Combat" header + turn badge; 2×2 grid Attack danger / Skill arcane / Defend / Flee with glyphs); chronicle log with colour-coded lines; key hints; muted note; expanded map modal; screen flash/shake + particles.
- Game drawing constraints: MonoGame SpriteBatch + `_host.Font` (DejaVu Sans Mono 18px, white texture for rects) — no SVG/web fonts; adapt with drawn rects/borders/text/art. Art: `assets/monsters/*.png`, `assets/bosses/*.png`, character portraits via `PortraitCatalog` keys (`assets/portraits/characters`); confirm current BattleScene art loading (M7 T4.4 monster/boss art + affix presentation exist).

### Research tasks
- **R11.1 — Prototype visual spec.** Extract palette, panel chrome (borders/corners/headers), typography roles, combat elements (encounter bar, hero cards, meter tracks/trails, active-turn highlight, status badges, command grid 2×2 colour-coded, turn badge, log line colours, party hint), spacing/dimensions from the prototype CSS/HTML.
- **R11.2 — 1024×600 layout mapping + UI kit.** Map the prototype grid onto our 1024×600 battle screen; inventory `Ui/Widgets.cs`/`UiKit` primitives; design new reusable gothic primitives (`Ui/GothicUi.cs` or additions: gothic panel border/header, meter track/fill/trail, button/chip, portrait frame, status badge) so M13 (dive HUD/chart/compass) reuses the kit.
- **R11.3 — Art wiring check.** How BattleScene resolves monster/boss art today (T4.4); hero portrait resolution (`PortraitCatalog.CharacterPortraitKey` → `assets/portraits/characters`), nameplate/initials fallback; 1024×600 sizes; placeholder tier must stay green.
- **R11.4 — Scope confirmation (D-M11-1).** Owner's "none of the ui was even close to the prototype" — confirm whether this milestone is combat-only (with a shared gothic kit reused by M13 and later screens) or a broader reskin; record; split any extra screen work into follow-up milestones.

### Fix tasks
- **T11.1 — Gothic combat UI.** Apply the shared gothic primitives to `BattleScene`: panel chrome, header/turn badge, hero cards (portrait frame + name/class + HP/TP meter tracks with trail + status badges + active-turn highlight), enemy encounter bar with HP track + boss banner, command grid colour-coded rows, log styling, floaters, hints. Keyboard navigation unchanged; 1024×600; no clipping; placeholder tier green.
- **T11.2 — Visual smoke + iteration.** Xvfb `:9` canned smoke: layout/colour/meter probes + side-by-side vs the prototype at both tiers (with-binaries + placeholder); iterate until match; verify all battle interactions (Attack/Skill/Spell/Guard/Item/Flee, pickers, statuses, turn order, log, victory/flee/TPK).
- **T11.3 — Handoff + reuse notes.** Record evidence, deviations (font/SVG limits), and the gothic kit API for M13/future screens.

### Acceptance
Combat screen matches the prototype's gothic combat presentation (panels, hero cards with meters, encounter bar, command grid, log); battle input/flows unchanged; both tiers verified; suites green.

## 7. Milestone M12 — Dungeon entrance tile: notification + leave option

**Status:** done (2026-12-26) — R12.1–R12.4 / T12.1–T12.3 shipped; D-M12-1 pinned (scene-derived entrance prompt — no Core change, R12.4: the runner is the source of truth, the check is a pure read; arm-on-step-off re-arm + born-mid-flow spawn gate so no phantom prompt; Space/Enter/gamepad A on the armed entrance cell runs the exact Esc `ExitDive` flow — save/merge/clock/autosave/pop, clock advances exactly once; Esc unchanged while the prompt shows; floating one-line gothic panel above the footer hint, toast/flash stack above it) + evidence in [`docs/handoffs/m12-handoff.md`](../handoffs/m12-handoff.md).

### Problem
Owner: "When I walled back over the entrance tile nothing happened. There was no notification about being at the entrance with an option to leave."

### Current state (triage — confirm in R12.1)
- `DungeonRunner`: `TileCode.Exit` ('X') → `TileEventKind.ExitReached` (L534–540); `TileCode.Entrance` ('E') has no event handling. `DiveScene` shows only drained tile-event toasts; no prompt for the entrance cell.
- Leaving the dive today = Esc only (`DiveScene.ExitDive` L757–765: `PersistDungeonState` + `AdvanceDungeonTripClock` + `Autosave` + `StopThemeLoops` + `PopScene`). No exit-confirmation dialog.
- Entrance placement: `DungeonRunner.FindEntranceCell` (L1103–1115); `TileCode.Entrance` in `TileCode.cs`.

### Research tasks
- **R12.1 — Entrance/exit semantics + tests.** Read spec §12.5/§12.7/§16, M5 plan/handoff for entrance/exit intent; `TileEventKind` set (tests pin it?), `WalkTour`, `DungeonWalkScene`, POC 2 behavior, `DiveScene` toast formatting; what `ExitReached` does today.
- **R12.2 — Pin the UX (D-M12-1).** Owner wants "a notification about being at the entrance with an option to leave". Design/decide: trigger (stepping onto the entrance cell, and/or standing on it); presentation (persistent prompt line + hint vs modal choice; e.g. "At the entrance — Enter: leave the dungeon · Esc: stay"); what Enter runs (the exact `ExitDive` flow — save/merge/clock/autosave/pop); Esc behavior while the prompt is visible (leave as today vs stay — propose clearly); re-arm when re-entering the cell; gamepad parity; whether Exit ('X') tiles get a similar notice; leaving advances the trip clock exactly once like Esc (same flow).
- **R12.3 — Input/resume safety.** Edge detection with `_previousKeyboard`/`_resumeResync`; a held Enter after a battle resume must not phantom-leave; born-mid-flow gate (the Enter that pushed DiveScene from LabyrinthScene — dive starts on the entrance cell, so no prompt on spawn/first frame); interaction with the hint strip/toast layout.
- **R12.4 — Core event vs scene-derived.** Decide whether to add a Core `TileEventKind` (e.g. `EntranceReached`/`AtEntrance`) in `DungeonRunner` (tests updated) or derive the prompt in `DiveScene` from `runner.Position` + `grid.Get` + `TileCode.Entrance` (no Core change). Prefer the smaller surface if it satisfies the UX; note determinism/no state mutation.

### Fix tasks
- **T12.1 — Core (if decided in R12.4).** Add the entrance event/helper in `DungeonRunner` (emit when stepping onto an Entrance cell, not on spawn) + tests; no mutation; update pinned event-set tests.
- **T12.2 — DiveScene prompt + leave action.** Entrance notification + prompt; Enter (and gamepad confirm) runs `ExitDive`; clear/hide when moving away; gate the spawn frame; hints updated; no interference with battle triggers.
- **T12.3 — Verify.** Canned smoke: enter dungeon → move off the entrance → move back onto it → prompt visible → Enter → Labyrinth list (state saved, clock advanced, same as Esc); walk away hides the prompt; spawn frame shows no phantom prompt; gamepad/keyboard; suites green.

### Acceptance
Stepping onto the entrance tile displays a clear entrance notification with a leave option; choosing leave runs the normal exit flow; no spawn/resume phantom prompt; suites green.

## 8. Milestone M13 — Smooth 3D dungeon view, Labyrinth Chart minimap, compass (HIGHEST PRIORITY — owner directive 2026-12-25: gameplay hinges on it)

**Status:** done (2026-12-25) — R13.1–R13.5 / T13.1–T13.4 shipped; D-M13-1 pinned + evidence in [`docs/handoffs/m13-handoff.md`](../handoffs/m13-handoff.md). The owner refined the layout during the run: the raycast scene is the **full-window background** and every UI panel floats translucently over it (not reserved left/top/bottom blocks).

### Problem
Owner: "The navigation was crude at best. It was not a 3d dungeon crawler. It was the same as the crude poc2 we did. It did not match the prototype. Attached is an example of how I was expecting the mini map and navigation to work."

### Current state (triage — confirm in R13.1)
- `DiveScene.DrawFirstPersonView` (L1334–1372): 3 flat quads (left/front/right) + ceiling/floor bands; `DrawMinimapPanel` (L1383–1441): visited-cell grid, white inner square marker, "visited only" legend; `DrawWalkMode` (L1149–1210) HUD + view + minimap + toasts + flash + hint. No compass, no expandable map, no smooth motion, no raycast/fog/billboards. Controls: W/S/Up/Down forward/back, A/D/Left/Right turn, gamepad d-pad/stick — edge-triggered only; no strafe, no interact key.
- Prototype (`docs/reference/crypts-of-valoria-prototype.html`): smooth DDA raycast (`renderFrame` L1870–2025) — textured wall columns, distance fog, side shading, z-buffered billboard sprites (entities/stairs/chests), dust motes, particles, screen flash/shake; camera interpolation (pos/angle lerp 0.18) + head-bob; "Labyrinth Chart" minimap (`drawMapTo` L1556–1626) — explored cells with tile styling, entity dots, player directional arrow; `Expand (M)` 512×512 modal; rotating compass overlay (floor name + N/E/S/W active); command grid (turn/fwd/turn, strafe left/back/strafe right, interact) + key hints (W/S step, A/D turn, Q/E strafe, Space/Enter interact, M expand map); full gothic layout (top bar, viewport panel, map panel, command panel, party cards, chronicle log).
- Our data/art: `Grid`/`TileCode` (wall/floor/door/locked/chest/stairs up/down/teleport/monster/quest/entrance/exit/decor; state overrides opened chests, unlocked doors, cleared M/Q, `runner.State.Visited`); theme art `assets/themes/<id>/tileset.png` 512×512 2×2 atlas (TL wall, TR floor, BL ceiling, BR door; 256×256 cells), `decor_01..03.png`; monster/boss art `assets/monsters`, `assets/bosses`; `DiveScene` already loads theme art via `_themeArtCache` + ambience/music loops.

### Research tasks
- **R13.1 — Prototype renderer → MonoGame design.** Extract the raycast math (DDA traversal, column projection `h/dist`, texture slice mapping, side shading/fog, z-buffer billboards, camera lerp/bob, particles), floor/ceiling approach (prototype gradients; ours: atlas floor/ceiling cells — design floor/ceiling casting or perspective-band tiling), implementation notes for SpriteBatch (wall columns as 1–2 px quads, floor/ceiling columns, fog overlay/tints, z-buffer sprite clipping). Measure our grid dimensions (check `DungeonGenerator`) and estimate per-frame draw count at 1024×600 vs 60 fps; decide column step, culling, clipping.
- **R13.2 — Tile → visual mapping + fog-of-war.** Map every `TileCode` (+ state overrides) to renderer output: atlas cells wall/floor/door/ceiling; locked door = door art + goldenrod tint; cleared M/Q = floor; opened chest dimmed; event tiles without atlas cells (chest, stairs up/down, teleport, monster, quest, entrance, exit) → tinted placeholders/billboards (monster art via `MonsterArtMap`/`assets/monsters` where present; chests/stairs simple billboards); decor billboards; minimap chart styling per prototype palette adapted to our legend; explore reveal rule (prototype reveals 3×3 around player; ours `runner.State.Visited` — decide keep visited = stepped cells vs extend radius/LOS; any Core change deterministic + tested; prefer no Core change).
- **R13.3 — Input contract + smooth camera.** Keep `DungeonRunner` as source of truth (logical position/facing via `Move`/`MoveBackward`/`TurnLeft`/`TurnRight`); camera pose interpolates toward it (position x/y, angle, optional step bob; smooth 90° turn). Decide controls: keep W/S/A/D; add Q/E strafe (facing-relative sideways move — check `DungeonRunner.Move`/`Direction`), Space/Enter interact, M expand map; gamepad parity; edge-triggered logical moves (deterministic) vs held repeat — decide + record; blocked-move bump feedback; resume/born-frame gating; battle trigger/persistence/exit flow untouched.
- **R13.4 — Layout/UI scope (with M11's gothic kit; D-M13-1).** Map the prototype's full gothic layout to 1024×600 (top bar, viewport panel + compass overlay, Labyrinth Chart panel + Expand, command panel, party cards + chronicle log). Decide M13 scope: at minimum smooth 3D viewport + compass overlay + Labyrinth Chart minimap (explored cells/entities/directional arrow) + expandable map (M, 512×512 or window-fit) + updated hints; decide whether to adopt the prototype's party/log/command panels now or in a follow-up using the gothic kit. Decide whether exploration shows entity billboards and an encounter/monster bar.
- **R13.5 — Performance, constraints, existing smokes.** 60 fps target, column count, SpriteBatch batching (one Begin/End per frame, no per-frame texture creation, caches in `LoadContent`/`_themeArtCache`), no file IO in Update/Draw, placeholder tier (no tileset → flat-colour raycast with fog; still smooth), existing smoke probes that assume the old layout/colors (phase-4/5 scripts, FloorBand pixel probes etc.) — list updates; audio loops untouched; battle trigger/outcome regression.

### Fix tasks
- **T13.1 — Raycast 3D renderer.** In `DiveScene` (+ helper `Scenes/RaycastView.cs` if size demands): smooth camera interpolation, textured raycast walls (atlas wall/door cells, locked tint), textured floor/ceiling from atlas cells (floor-casting columns or equivalent), distance fog + side shading, z-buffered billboard sprites (decor/chest/stairs/monsters with monster art where present), optional particles/motes + head-bob/step animation; placeholder-fallback flat-color renderer when no tileset. One SpriteBatch Begin/End per frame.
- **T13.2 — Labyrinth Chart minimap + compass + expandable map.** Prototype-style minimap (explored cells, tile styling, entity dots, player directional arrow), chart panel/header, M-key expanded map overlay (Esc closes), rotating compass overlay with floor name + active N/E/S/W, HUD/footer hints updated.
- **T13.3 — Input parity.** Q/E strafe, Space/Enter interact, M map; gamepad equivalents; smooth turn/step camera animation; blocked feedback; keep every `DungeonRunner` call/trigger/persistence/exit flow identical; update file-header contract comments.
- **T13.4 — Verify.** Visual smoke at both tiers (with-binaries: tileset walls/floor/ceiling, fog, sprites, chart, compass, expand; placeholder: flat-color raycast, smooth, chart/compass); fps/perf record; regression: movement, tile events, battle triggers/outcomes, TPK wake, exit flow, M12 entrance prompt; update old dive smoke probes; suites green.

### Acceptance
Smooth textured 3D raycast dungeon view (walls/floor/ceiling, fog, billboards) matching the prototype's feel; prototype-style Labyrinth Chart minimap with directional arrow + expandable map; compass overlay; smooth turning/movement; input parity (W/S/A/D + Q/E strafe + Space interact + M map + Esc); placeholder tier green; all dungeon logic/triggers/persistence intact; suites green; acceptable fps.

## 9. Checklist (tick as cards land — execution order)

- [x] **M13 (HIGHEST PRIORITY)** — R13.1–R13.5 / T13.1–T13.4
- [x] M8 — R8.1–R8.4 / T8.1–T8.4
- [x] M9 — R9.1–R9.4 / T9.1–T9.3
- [x] M10 — R10.1–R10.4 / T10.1–T10.3
- [x] M12 — R12.1–R12.4 / T12.1–T12.3
- [x] M11 — R11.1–R11.4 / T11.1–T11.3
- [ ] Re-gate: owner playtest after M8–M13 → owner sign-off → milestone asset commit

## 10. Open decisions (pin at research time)

| ID | Milestone | Decision | Record |
|---|---|---|---|
| D-M8-1 | M8 | in-process think-cap fix shape (native cap / forced close / auto-fallback to sidecar) | R8.3 |
| D-M9-1 | M9 | dungeon unlock rule (story gating; posted side-quest accept; hidden omitted vs locked) | confirm with owner R9.2 |
| D-M10-1 | M10 | consumable effect schema + data shape | R10.1 |
| D-M11-1 | M11 | UI scope: combat-only + shared gothic kit vs broader reskin | pinned R11.4: combat-only + shared `Ui/GothicUi.cs` kit (owner supplied `prototype-combat.jpeg`; M13 chrome delegates; broader reskin a follow-up) |
| D-M12-1 | M12 | entrance prompt UX (trigger, Enter/Esc, re-arm) | R12.2 |
| D-M13-1 | M13 | dive layout scope + reveal rule + input set | R13.3/R13.4 |

## 11. Verification gates (per milestone)

- Build `dotnet build llm-rpg.slnx -c Release` → `0 Warning(s) 0 Error(s)`.
- Core suites `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → all green (suite count grows with new Core tests).
- Harness: `--mode canned` → `[harness] OK`; `--actions` → `8 section(s), 0 failure(s). OK` (live model-gated).
- Card-specific live/visual smoke; record the visual-evidence tier (placeholder vs with-binaries) per card in the handoff.
- Commits: `feat(mN): ...` (checklist ticks ride it) + `docs(handoff): mN handoff`. The painted `assets/` tree stays untracked.
- After M8–M13: owner re-playtest + owner sign-off + milestone asset commit.
