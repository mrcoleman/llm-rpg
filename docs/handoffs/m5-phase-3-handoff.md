# M5 handoff — Phase 3 complete (T3.1 DiveScene + Labyrinth descend wiring + exit/autosave/clock flows; 49 suites; Phase 4 next) — RETROACTIVE

**Date:** 2026-12-24 · **Handed off after:** Phase 3 (single card T3.1) · **Commit:** `2815c4a` (`2815c4a782f9b6e7b842e91f8ee3dfbddc690bca`)
**Retroactive handoff — written 2026-12-24 after phase 4 completed.** The orchestrator went straight from T3.1's commit (`2815c4a`) into phase 4 (T4.1, T4.2) and skipped the standalone phase-3 handoff at that time; this doc records the phase-3 state as of `2815c4a` and is written alongside `docs/handoffs/m5-phase-4-handoff.md` (current HEAD is later: `05c10ca`).
**Milestone status:** Phase 0 gate CLOSED (`docs/design/combat.md`, `83e2d42`). Phase 1 COMPLETE (`73ae210`). Phase 2 COMPLETE (`c2f2d95`; T2.3 SKIPPED per D10). **Phase 3 COMPLETE** — T3.1 (`2815c4a`) shipped the exploration presentation. Phase 4 has since COMPLETED (T4.1 `b579cbe`, T4.2 `05c10ca` — see `m5-phase-4-handoff.md`); **Phase 5 is the next phase** (T5.1 M5 acceptance suite, T5.2 playtest/README/sign-off).
**Plan:** `docs/plans/m5.md` (§2.1 rule 4, §2.2, §2.3 execution order, §2.4 tracking checklist, §4 D1–D14, §5 file map/API sketch, §6 cards T3.1–T5.2, §7 deferred, Appendix A.1 §20 M5 row + A.2 §9 + A.9 §16). This doc commits on its own right (plan rule 4) and touches NO plan file; it is one of two new files in the same doc commit (`m5-phase-3-handoff.md` + `m5-phase-4-handoff.md`).
**Sources:** `docs/handoffs/m5-phase-2-handoff.md`, `m5-phase-1-handoff.md`, `m4-phase-5-handoff.md` (format/structure mirrored); `docs/plans/m5.md`; the phase-3 commit body `2815c4a` (verbatim deviation/smoke authority); the shipped tree at `05c10ca` for the completed T4.2 seam (verified 2026-12-24); `[runner] 49 suite(s), 0 failure(s). OK` re-verified 2026-12-24.

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performs NO actions itself — every action (builds, gates, probes, smokes, key injection, captures, process kills, file edits, commits, doc writes) is delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. The role fact must be CARRIED INTO EVERY PHASE/MILESTONE HANDOFF.

**Phase 3 ran FULLY DELEGATED** — the T3.1 card, the delegated `:9` smokes (initial + re-smoke), the fixes, the gates, the plan tick and the commit were subagent/orchestrator work. No inline orchestrator action in phase 3.
**Delegation conventions carried:** subagents NEVER commit; UNKNOWN-WRITER pre-flight (exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift); sequential card dispatch; no window by card authors (smoke delegated after the card); the phase-3 handoff itself was skipped at the time and written retroactively (recorded above — the one process deviation of the phase checkpoint chain).

## State at handoff (as of `2815c4a`)

- **Date:** 2026-12-24. **HEAD:** `2815c4a` (`feat(m5): phase 3 checkpoint — T3.1 (DiveScene + Labyrinth descend wiring + exit/autosave/clock flows; suite holds 49)`). Working tree CLEAN at `2815c4a` before any later commit.
- **Build / tests:** `dotnet build llm-rpg.slnx -c Release` green (**0 Warning / 0 Error**); **`[runner] 49 suite(s), 0 failure(s). OK`** (Game-only card; no Core change; suite holds 49).
- **Inference:** M5 has NO inference path (D1) — no harness change.
- **Commit chain at `2815c4a` (newest first):** T3.1 `2815c4a` (`DiveScene.cs` new 1083, `LabyrinthScene.cs` +107/−70 (the card edit was described as +77/−73 plus the F1 born-gate fix), `TownGame.cs` +10/−6, `m5.md` tick: 4 files, +1201/−77) ← phase-2 handoff `6b45473`. Full hashes: `2815c4a782f9b6e7b842e91f8ee3dfbddc690bca`, `6b45473a9d54e39a6bbbd03ba27122c68847682b`. (Later: T4.1 `b579cbe883d926ac31bdbaa779ef5b38c27c2a68` ← T4.2 `05c10cadc8dc0464dcc9a4f57eb1ebaade19bdc0`.)
- **Suite progression:** 49 (phase-2 handoff) → **49** (T3.1 — Game-only; appends only). T5.1's `M5AcceptanceTests` will be the 50th suite (plan's "40th" is pre-rebase, recorded not edited).
- **§2.4 checklist at `2815c4a`:** **T1.1–T3.1 `[x]`**; **P0 row still `[ ]`** in the plan (outcome in phase-1 handoff); **T4.1–T5.2 `[ ]`** at that moment. **Current HEAD `05c10ca`:** T1.1–T4.2 `[x]`, T5.1–T5.2 `[ ]` (verified 2026-12-24).
- **Plan metadata convention:** each card's `m5.md | 2 +-` is its tick alone; no header edit.

## What phase 3 shipped — T3.1 `2815c4a`

- **Files (3 + plan tick):** `src/LlmRpg.Game/Scenes/DiveScene.cs` (new, 1083 lines at T3.1; 1369 at HEAD after T4.2); `src/LlmRpg.Game/Scenes/LabyrinthScene.cs` (+107/−70 incl. the born-mid-flow fix); `src/LlmRpg.Game/TownGame.cs` (+10/−6, Autosave audit comment only — no code change in `Autosave()`); `docs/plans/m5.md` (tick).
- **DiveScene ctor (`DiveScene(TownGame host, string dungeonId)`, explicit Enter action — all IO before the first fed frame):** `ArgumentNullException` on null host, `ArgumentException` on null/empty dungeon id; loud named-field `InvalidOperationException` guards on `TownState` CampaignId/Arc/Meta/Party/Inventory/World; `ResyncTownStateFromRepo()` reads campaign.json/party.json/inventory.json/world.json + `QuestOps.EvaluateQuests` load refresh (M4 D11); `DungeonRunner.Load` (missing map → `InvalidOperationException` "Unknown dungeon id ..."); **D3 arming:** `RollEncounters(campaignSeed)` ONLY when `EncounterInterval <= 0` (fresh Spawn/un-rolled state) — a resumed state keeps its persisted interval + counter.
- **Walk input (edge-detected, POC 2 set):** Up/W forward, Down/S backward (facing preserved), Left/A + Right/D turn (facing only, no save) + d-pad/left-stick parity (hysteresis). No K/V debug keys, no monster/locked-door debug prompts (T4.2 owns real battles). Blocked moves drain toasts, flash `"blocked — wall"` / `"blocked — locked door"` (~500 ms), never save.
- **Per-move save (Moved only, explicit action, never per frame):** drain events → rolling toasts (last 3, no expiry, `{Kind} — {Detail}`, color map incl. `RandomEncounter` red) → `PersistDungeonState()` = `runner.Save` + D12 union-merge of `State.Flags` into world.json (existing order, new appended in `State.Flags` order, ordinal, idempotent) + `EvaluateQuests` refresh + `WriteWorld` + `TownState.World` resync.
- **HUD / view / minimap / toasts:** `floor k/N · name(theme) · (x,y) · facing · steps · encounter since/interval · flags · chests` with progressive drop order name/theme → chests → flags (required core always fits 1024×600, pixel-verified); first-person tinted-quad view + fog-of-war minimap right quarter (`LegendOrder` palette; legend `"visited only"` centered in the panel); toasts greedy-wrapped to the view width (M4 wrap pattern + char-level hard-split guard, clipped above `view.Top` — never crosses the minimap gutter); hint `"W/S: forward/back · A/D: turn · Esc: leave dungeon"`.
- **Esc exit flow (edge-detected; scene owns Esc; `ExitRequested => false`):** `PersistDungeonState()` → `TownTime.AfterDungeonTrip(Meta.Day, FromJson(Meta.Time))` written back to `TownState.Meta` (Morning→Afternoon→Evening→Night; Night wraps next day, D8) → `host.Autosave()` (§5.2 "dungeon exit", D9) → `host.PopScene()` (one level → Labyrinth list). No exit-confirmation dialog (M2 precedent). Corrupt time string degrades (logged, advance skipped; save/autosave/pop still run). `ResyncTownStateFromRepo()` also runs on a `_resumeResync` frame.
- **LabyrinthScene:** `_rowDungeonIds` kept parallel to `_rows`; Enter on a row pushes `new DiveScene(_host, _rowDungeonIds[index])`; D9 placeholder toast string + `ToastStack`/toast band removed (no producer remains; menu viewport extends to the hint line); `_resumeResync` raised on push + consumed at the top of `Update` (the held Esc from DiveScene's pop cannot double-pop the list to town); born-mid-flow `_acceptActivations` gate (F1 fix — frame 1's menu feed still updates `MenuList` bookkeeping, activation dropped); menu/D8 rows/empty/hint unchanged.
- **TownGame.cs:** Autosave audit comment only — §5.2-LISTED gains "dungeon exit (DiveScene.ExitDive — M5 T3.1: save + flag merge + AfterDungeonTrip + this Autosave; defeat/TPK half wired by T4.2's TPK flow — D7/D9)"; the M4 "DEFERRED to M5" paragraph replaced by "no §5.2 trigger remains DEFERRED — the former 'dungeon exit/defeat' deferral shrank to the T4.2 defeat-half pointer" (quest-state-change stays M4's WIRED three call sites).
- **T4.2 seams left in place at T3.1:** `DrainToasts()` returns the drained events (for the trigger check); a private `_resumeResync` raised before a future battle push; `PersistDungeonState()`/`ResyncTownStateFromRepo()`/evaluable per-outcome hooks (T4.2 later extracted `AdvanceDungeonTripClock()` from `ExitDive` so exit and TPK share the D8 rule). **RollEncounters / TPK note:** because T3.1 arms conditionally, T4.2's TPK flow calls `RollEncounters(_campaignSeed)` before its save/merge for §12.8's fresh-roll rule (counter reset; D3 re-derives the identical interval).

## Deviations (T3.1 `2815c4a` — ALL kept, none papered over)

**Card deviations (8):** (1) conditional `RollEncounters` (arms only when `EncounterInterval <= 0`; resumed states keep persisted interval + counter — T4.2's TPK flow must call `RollEncounters` before its save/merge for §12.8's fresh-roll rule); (2) `PersistDungeonState` also runs `EvaluateQuests` before `WriteWorld` + resync (a quest whose flags fire during a dive reaches `ready_to_turn_in` in-session); (3) no K/V debug keys and no monster/locked-door debug prompts (T4.2 owns real battles; the `MonsterMarker` toast still renders); (4) Labyrinth `_resumeResync` added (required to stop the DiveScene pop Esc double-popping to town); (5) Labyrinth toast band removed; (6) corrupt campaign time degrades on exit; (7) Arc not re-read from repo (guarded from `TownState`; never Autosave-written); (8) Esc stack semantics: DiveScene Esc pops to Labyrinth, Labyrinth Esc to town.
**Fix judgment calls (4):** legend chosen `"visited only"` (the longer form exceeds the 224 px panel); `WrapLine` adds a char-level hard split for over-long single words; HUD drop order name/theme → chests → flags; gamepad gate N/A (scene reads keyboard only).
**Smoke FAIL → fixes → re-smoke PASS record (delegated, observation-only, `:9`):**
- **Initial smoke `/tmp/opencode/m5-t31-2`** — campaign `campaign_00e92da7` "T31Probe": core flow PASSED (entry HUD/minimap, turn/move/backward, blocked flash, encounter counter + red `RandomEncounter` toast at step 10, `MonsterMarker` toast, Esc one-level pop, clock morning→afternoon→evening, state save/resume with counter preserved, world rewrite, clean exit 0, no D9 toast) — and FOUND 2 defects: **F1** town→Labyrinth skipped the list (held Return phantom-activated row 0); **F2** at 1024×600 the HUD clipped "chests", the minimap legend clipped, toasts overflowed.
- **Fixes** in `DiveScene.cs`/`LabyrinthScene.cs`: born-mid-flow `_acceptActivations` gate; progressive HUD drop order (worst required 64 chars = 896 px <= 992); legend centered; wrapped toasts.
- **Re-smoke `/tmp/opencode/m5-t31-3`** — campaign `campaign_00ef6d85` "T31Fix": **ALL PASS** — held-120 ms and held-250 ms town→Labyrinth both show the list (3 rows, no D9 toast), fresh Return descends; HUD `"floor 0/1 · (23,8) · facing S · steps 0 · encounter 0/9 · flags 0"` (pixel-verified x 18..924, chests legitimately dropped; step-10 line x 18..952 <= 1008), legend "visited only" fully visible centered (x 813..978 inside column 784..1008), encounter toast wrapped 2 lines within the view (x <= 707, view edge 768); Esc pops one level; clock morning→afternoon→evening; resume state intact (pos/facing/steps/counter/visited); exit code 0; 0 log matches; no `.tmp`; teardown clean; `:1` never connected (all X tools hardcoded `:9`, grep-verified); real XDG/port 1234 untouched; tree unmoved.

## Deferred to T4.2 at T3.1 (recorded, not gaps)

- Real battle triggers + outcome handling + TPK wake: `MonsterMarker`/`RandomEncounter` only toast at T3.1 (`TryStartBattle`/`OnBattleComplete` absent); no K/V debug keys (POC-2 stand-ins dropped); the `_resumeResync` frame is primed but unused until the BattleScene push arrives. All delivered in T4.2 (`05c10ca`; see `m5-phase-4-handoff.md`).
- Gate tail at `2815c4a`: build 0 Warning / 0 Error; `[runner] 49 suite(s), 0 failure(s). OK`; only the 4 listed files touched; suite holds 49.

## New API surface (phase-4/5 consumers must reference)

```csharp
// src/LlmRpg.Game/Scenes/DiveScene.cs (T3.1; T4.2 final state adds battle wiring + AdvanceDungeonTripClock)
public sealed class DiveScene : ITownScene
{
    public DiveScene(TownGame host, string dungeonId);  // ctor guards: ArgumentNullException host,
        // ArgumentException dungeonId; InvalidOperationException TownState fields + unknown dungeon id
    public bool ExitRequested => false;                 // always false
    // private behavior contract: ResyncTownStateFromRepo() (meta/party/inventory/world +
    //   EvaluateQuests); PersistDungeonState() (runner.Save + D12 flag union-merge +
    //   EvaluateQuests + WriteWorld + TownState.World); AdvanceDungeonTripClock()
    //   (AfterDungeonTrip on TownState.Meta; corrupt-time degrade); DrainToasts() ->
    //   IReadOnlyList<TileEvent> (toast cap 3, no expiry); AddToasts(events);
    //   _resumeResync (raised before BattleScene push + after Victory/Fled outcome);
    //   fields _campaignSeed/_campaignId/_arc/_runner; Esc -> ExitDive() (save + clock +
    //   Autosave + PopScene one level)
}
// LabyrinthScene (T3.1): Enter on row -> PushScene(new DiveScene(host, _rowDungeonIds[i]));
//   _resumeResync on push; born-mid-flow _acceptActivations gate; D9 toast + ToastStack removed.
// TownGame.Autosave() (T3.1/T4.2 audit comment, TownGame.cs:424-446): §5.2-LISTED gains
//   "dungeon exit (DiveScene.ExitDive — M5 T3.1: save + flag merge + AfterDungeonTrip + this
//   Autosave; the defeat/TPK half of "dungeon exit/defeat" is wired by T4.2's TPK flow —
//   D7/D9)"; "no §5.2 trigger remains DEFERRED — the former "dungeon exit/defeat" deferral
//   note shrank to the T4.2 defeat-half pointer above (D9)."
```

## Phase-4 pickup (as recorded at T3.1 — later delivered)

- **T4.1 — `BattleScene` (§9 menu layout; `BattleSession` + `StatusesOf` chips + Skill/Spell submenus via `CombatAbilities.ForClass`)** — DELIVERED in phase 4 (`b579cbe`); the contract (`BattleScene(host, plan, Action<BattleOutcome, BattleResult> onComplete)`, `FinishedResult`, pops itself first, `ExitRequested` always false) and deviations are in `m5-phase-4-handoff.md`.
- **T4.2 — dive↔battle wiring + TPK wake (triggers `MonsterMarker`/`RandomEncounter` → `DungeonBattleFlow` → `BattleScene`; Victory → `SimulateVictory` + `ResolveOutcome` + merge; Defeat → D7 TPK wake at Cathedral; resync after every outcome)** — DELIVERED in phase 4 (`05c10ca`); outcomes, deviations (8) and the `:9` smoke record are in `m5-phase-4-handoff.md`.
- **Then Phase 5:** T5.1 `M5AcceptanceTests` (the 50th suite; §20 gate headless half) → T5.2 manual playtest + README + `m5-phase-5-handoff.md` sign-off.

## Operational conventions + harness facts carried

- **Role fact:** orchestrator performs no actions itself; every action delegated to subagents; subagents NEVER commit; UNKNOWN-WRITER pre-flight; sequential card dispatch.
- **Window protocol (phases 3–4):** Xvfb `:9` only (`xhold.py` hardcoded `Display(':9')`, `xcap.py` `:9`-only guard; every X tool grep-verified for `:9`; **never `:1`**); `--root /tmp/opencode/m5-<card>` — never `~/.local/share/llm-rpg`; **port 1234 off-limits**; `pkill -x LlmRpg.Game`, never `-f`; `set -o pipefail` in every shell chain; never pass `--noBuild`; settle 8–12 s per launch; game window resolved by name on `:9`; no window by card authors.
- **M5 has NO inference (D1):** no model paths; determinism contract (seeded streams, no wall clock/System.Random/GUIDs; scene display pacing via `Environment.TickCount64` only).
- **Gates:** `dotnet build llm-rpg.slnx -c Release` 0 Warning / 0 Error + `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green (`[runner] 49 suite(s), 0 failure(s). OK` at T3.1/phase-4 end; 50 after T5.1). Core has zero NuGet deps; suites auto-discovered by reflection; tests assert invariants/bounds.

## Fixture facts for phase 4/5

- **Baseline at T3.1:** HEAD `2815c4a`, 49 suites, clean tree; `DiveScene.cs` 1083 lines (1369 at HEAD); phase-3 smoke roots: `/tmp/opencode/m5-t31-2` (`campaign_00e92da7` "T31Probe") and `/tmp/opencode/m5-t31-3` (`campaign_00ef6d85` "T31Fix").
- **Layout carried:** five-file campaign (campaign/party/inventory/world/story arc) + `dungeons/<id>.json` maps + `dungeons/<id>.state.json` runner state; `DungeonState` gains `encounter_interval`/`steps_since_encounter` (T1.2); `TownState` fields = CampaignId, Meta, Party, Inventory, World, Arc; `Autosave()` writes four files (arc not written).
- **Tuning/display constants:** `DungeonEncounters.IntervalMin = 4`; `TownTime.DungeonTripPhaseStep = 1`; `CombatRewards.TpkGoldDivisor = 10`; DiveScene toast cap 3, blocked flash ~500 ms, HUD drop order/wrap in `DiveScene.cs`; `DamageModel`/`MonsterStats`/`CombatRewards` retuned at T2.2.

## Checklist status (§2.4) / next step

- `docs/plans/m5.md` §2.4 at `2815c4a`: **T1.1–T3.1 `[x]`**; P0 row `[ ]` in plan (outcome in phase-1 handoff); **T4.1–T5.2 `[ ]`** at that moment.
- **Current HEAD `05c10ca`:** **T1.1–T4.2 `[x]`** (P0 still `[ ]` in plan); **T5.1–T5.2 `[ ]`**.
- **Next at T3.1:** Phase 4 — T4.1 BattleScene then T4.2 dive↔battle wiring + TPK wake (both now shipped; see `m5-phase-4-handoff.md`), then Phase 5 (T5.1 50th suite → T5.2 playtest/README/sign-off).
