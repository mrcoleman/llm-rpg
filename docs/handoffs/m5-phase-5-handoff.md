# M5 handoff — Phase 5 complete (**M5 DONE** — acceptance suite + §20 playtest PASS + README + milestone sign-off; 50 suites; M6 story arc next)

**Date:** 2026-12-24 · **Handed off after:** Phase 5 (T5.1 — the §20 gate's headless half; T5.2 — the final phase / milestone sign-off) · **Commit:** `ccd790f`
**Milestone status:** **M5 (dungeon crawl) COMPLETE — signed off 2026-12-24.** Both halves of the §20 acceptance gate are met: the headless half by `M5AcceptanceTests` (the 50th suite; 50-suite green run) and the playable half by the T5.2 manual §20 playtest (ALL 9 checklist steps PASS, recorded below). **Next milestone: M6 (story arc)** per `docs/plans/m6.md`.
**Plan:** `docs/plans/m5.md` (§2.1 rule 4, §2.2 conventions, §2.3 execution order — suite-count note below, §2.4 tracking checklist **T1.1–T5.2 ALL `[x]`** (T2.3 dispositioned skipped per D10; P0 row still `[ ]` in the plan — see State), §4 decisions D1–D14, §5 API sketch, §6 task cards, §7 deferred scope, Appendix A.1 §20 M5 row). This doc closes the M5 milestone and commits on its own right (plan rule 4); it touches NO plan file.
**Sources:** `docs/handoffs/m5-phase-4-handoff.md` (immediate predecessor — structure mirrored); `m5-phase-1-handoff.md`, `m5-phase-2-handoff.md`, `m5-phase-3-handoff.md` (retroactive); `docs/handoffs/m4-phase-5-handoff.md` (M4 milestone sign-off format); `docs/plans/m5.md`; `docs/design/combat.md` (Phase 0 pass); the T5.1/T5.2 commit bodies `7b36366` and `ccd790f` (verbatim authority for the acceptance suite, playtest record and README changes — this doc summarizes, not duplicates); `README.md` at `ccd790f`; `docs/plans/m6.md` (header/summary + interfaces); `tests/LlmRpg.Core.Tests/M5AcceptanceTests.cs` (1302 lines); the shipped tree at `ccd790f` (verified 2026-12-24).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performs NO actions itself — every action (builds, gates, probes, smokes, key injection, captures, process kills, file edits, commits, doc writes) is delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. The role fact must be CARRIED INTO EVERY PHASE/MILESTONE HANDOFF.

**Phase 5 ran FULLY DELEGATED** — no inline orchestrator action at any point: T5.1 (card subagent + gates), the T5.2 manual playtest (delegated action subagent, observation-only, `:9`, fresh root `/tmp/opencode/m5-playtest`, 3 launches, 92 captures), the README edit (docs subagent), the plan ticks, the `TownGame.cs` comment cleanup, the gates, the commits and this handoff were all subagent work.

**Honest notes carried:** the M4 phase-3 session's **one initial inline verification** remains the single recorded role/delegation deviation (nothing inline after it; M4 phases 1–2, 4, 5 and every M5 phase were fully delegated). The M5 **phase-3 handoff was skipped at the time** (the orchestrator went straight from T3.1's commit into phase 4) and written retroactively as `65a5eb7` alongside the phase-4 handoff `2c73f40` (callout in `m5-phase-3-handoff.md`; recorded, not papered over).
**Delegation conventions carried:** subagents NEVER commit; commits are delegated with an UNKNOWN-WRITER pre-flight (exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift; `git log --oneline -3` re-checked before every commit); sequential card dispatch (phases 1–5 strictly sequential); no window by card authors; window runs are delegated to an action subagent (observation-only, Xvfb `:9`, `--root /tmp/opencode/m5-<card>`, never `~/.local/share/llm-rpg`, never `:1`, never port 1234). Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-24. **HEAD:** `ccd790f` (`feat(m5): phase 5 — T5.2 (manual §20 playtest PASS + README M5 section + M5 done status + Autosave audit cleanup; 50 suites)`). Working tree CLEAN at `ccd790f` before this handoff doc (plan rule 4: this doc commits separately after).
- **Build:** `dotnet build llm-rpg.slnx -c Release` green (**0 Warning / 0 Error**); **tests green — `[runner] 50 suite(s), 0 failure(s). OK`** (re-verified at `7b36366` and `ccd790f`; suite 50 includes `M5AcceptanceTests`).
- **Suite progression (actual, rebased):** 46 (M4 sign-off) → 46 (Phase 0) → **47** (T1.1 `DungeonEncounterTests`) → 47 (T1.2 append) → **48** (T1.3 `BattleSessionTests`) → 48 (T1.4 append) → **49** (T1.5 `DungeonBattleFlowTests`) → 49 (T1.6 append) → 49 (T2.1/T2.2 append-only; T2.3 skip) → 49 (T3.1, Game-only) → 49 (T4.1, Game-only) → 49 (T4.2, Game-only) → **50** (T5.1 `M5AcceptanceTests`) → **50** (T5.2, holds). The plan §2.3's "36 → 37 → … → 40" is the pre-M3/M4 baseline (the plan was NOT edited — fact recorded since phase 1).
- **Inference:** M5 has **NO inference path** (D1) — no model/harness change; M4's `[action-goldens] 7 section(s)` + `[harness] OK` state untouched.
- **Full M5 commit chain (oldest first; base = M4 sign-off `db9d8d6`):**
  - Phase 0: `83e2d42` — combat design pass (`docs/design/combat.md` new 226 lines; 1 file, +226).
  - Phase 1: T1.1 `455a9d3` (47th suite) → T1.2 `fe147d4` → T1.3 `ad162a4` (48th) → T1.4 `36b15e0` → T1.5 `a303bc3` (49th) → T1.6 `73ae210` → handoff `2c945a6`.
  - Phase 2: T2.1 `46ab3ce` → T2.2 `699aa55` → T2.3 skip record `c2f2d95` → handoff `6b45473`.
  - Phase 3: T3.1 `2815c4a` (`DiveScene.cs` new 1083, `LabyrinthScene.cs`, `TownGame.cs`; 4 files incl. tick, +1201/−77) → retroactive handoff `65a5eb7`.
  - Phase 4: T4.1 `b579cbe` (`BattleScene.cs` new 1782) → T4.2 `05c10ca` (`DiveScene.cs` +314/−28) → handoff `2c73f40`.
  - Phase 5: T5.1 `7b36366` (`M5AcceptanceTests.cs` new 1302 + tick; 2 files, +1303/−1) → T5.2 `ccd790f` (README + `m5.md` tick + `TownGame.cs` comment cleanup; 3 files, +95/−16).
- **§2.4 tracking checklist (`docs/plans/m5.md:118–132`):** **T1.1–T5.2 ALL `[x]`** — verified at `ccd790f`. **T2.3 is `[x]` as a dispositioned skip** (owner-confirmed D10: affixes deferred to M7; `c2f2d95`). **P0 row is still `[ ]` in the plan** (the Phase 0 gate was owner-led with no subagent card — the plan's §2.1 rule 4 / §2.3 put the outcome in `m5-phase-1-handoff.md`; it was left unticked, fact recorded since phase 1; the doc landed as `83e2d42`). Every card tick rode its card's checkpoint commit; `m5.md | 2 +-` in each card stat is its tick alone; no plan-header edit.
- **README M5 done state (`README.md` at `ccd790f`):** Layout rows updated (Game row: M5 dungeon crawl — Labyrinth Enter → `DiveScene`, tile/random battles → `BattleScene`, victory clears + flags, flee resumes, TPK Cathedral wake + 10% gold + persistent state, `--explore`/`--grid` dev paths; Core row: M5 domain `DungeonEncounters`/encounter state/`BattleSession`/`StatusEffects`/`CombatAbilities`/magic axis/retuned constants/`ResolveOutcome`/`DungeonBattleFlow`/`AfterDungeonTrip`; tests row: **50 suites** incl. `M5AcceptanceTests`); all suite-count mentions updated to **50** (no "46 suite" mention remains); new "### M5 — dungeon crawl (done 2026-12-24)" subsection (lines 271–349: gameplay surface, dive + battle controls — the routed T4.2 note — encounter mechanics D3/D4 summary, run bash block); status line "**M5 status: done (2026-12-24) — next milestone: M6, story arc.**" (line 349; M2/M3/M4 history status lines untouched).
- **Plan metadata convention:** the handoff commits touched ONLY the new handoff file (no `docs/plans/m5.md` edit beyond card ticks). Following the same convention, this handoff write touches NO plan file — one new file only: `docs/handoffs/m5-phase-5-handoff.md`.
- No game processes running at handoff; all smokes/playtest torn down clean (all clean exits; no pkill needed; `:1` never connected — all X tools hardcoded `:9`, grep-verified; real XDG untouched; port 1234 untouched; tree unmoved).

## §20 M5 acceptance gate evidence (the sign-off)

**Spec §20 M5 row (plan Appendix A.1, `m5.md` L562; spec `docs/design/game-spec.md` L1051):**

> | **M5** | Dungeon crawl: exploration scene, battles, random encounters (§12.8), scaling, persistence, travel list | Dive → fight → flag → return loop playable |

**Acceptance:** the dive → fight → flag → return loop is playable. Both halves evidenced below.

### (a) Headless sign-off — full-suite green run

`dotnet build llm-rpg.slnx -c Release` → 0 Warning / 0 Error; `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → **`[runner] 50 suite(s), 0 failure(s). OK`** (re-verified at `7b36366` and `ccd790f`). Suite chain: 49 → **50** at T5.1 (`M5AcceptanceTests` is the 50th suite; reflection-discovered, no `Program.cs` edit); holds 50 through T5.2. M5 has no inference gate (D1).

### (b) `M5AcceptanceTests` (`tests/LlmRpg.Core.Tests/M5AcceptanceTests.cs`, new 1302 lines at `7b36366`) — the headless half of the gate

ONE deterministic script over a `CampaignFactory` fixture (seed **2633**, `campaign_00000a49`; 8 story quests with starter `q_the_forgotten_vault_1` on `dg_crypt_01` carrying one Monster flag `opened_crypt_vault` at 0:(7,19) (`crypt_band0_vermin`), final quest `q_the_hollow_lantern_8` on `dg_ember_08` Lv 45 carrying boss `magma_lord`), run twice over two temp roots (`Path.GetTempPath()/opencode`; real data dir untouched) with equal transcript + byte-identical campaign files. No CLI, no window, no model, no wall clock.

1. **Dive:** `DungeonRunner.Load` fresh spawn 0:(0,20), 0 steps, interval 0; `RollEncounters` arms pinned interval **10** (`DungeonEncounters.RollInterval` recipe, in `[4,12]`), counter 0, repeated roll identical; `FindFlagPlacement`/`ResolveMonsterPartyId` resolve `opened_crypt_vault` / `crypt_band0_vermin` at 0:(7,19).
2. **Fight:** hand-crafted `WalkTour.FindPath` tour (8 steps, no random before the tile) → `MonsterMarker` with the pinned detail → `PrepareTileBattle` (persisted active roster; 3 `crypt_band0_vermin` via `ForParty` at Lv 3; `SourceTileKey "0:7,19"`) → scripted all-Attack `BattleSession` → Victory → `CombatFlow.ResolveOutcome` (equal xp split, gold, loot applied, `party.json`/`inventory.json` persisted, reserves untouched) → `SimulateVictory` fires `FlagSet(opened_crypt_vault)` then `SimulatedVictory`, clears 0:7,19 → D12 union merge into `world.json` (idempotent) → `EvaluateQuests` promotes quest 1 to `ready_to_turn_in` → state saved.
3. **Random:** steps 9 silent, step **10** fires `RandomEncounter` with pinned detail, counter resets, interval holds (D4), cleared Q cell silent; `PrepareRandomBattle` (`SourceTileKey` null, `DrawParty` draw honored) → all-Attack Victory → `ResolveOutcome` persists rewards, no tile mutation; extra step 11 counter 1.
4. **Return:** `TownTime.AfterDungeonTrip(1, Morning)` → `(1, Afternoon)` written/re-read from `campaign.json`; state-file round-trip equal; `DungeonRunner.Load` resumes position (6,19), steps 11, counter 1, interval 10, visited/cleared/flags intact; stepping onto the cleared Q cell is silent.
5. **TPK:** final story dungeon `dg_ember_08` (Lv 45, interval 12); random encounter fires at exactly step 12 (`ember_band2_demons` ×4) → Defeat → `ResolveOutcome` spends `TpkPenaltyGold` = gold/10 (**15 of 159**), persists active at Hp 0 / reserves untouched → `RollEncounters` re-derives interval 12 + counter 0, state saved (no dungeon reset), clock advances to Evening; re-entry resumes step 12 / visited 2 / interval 12 / counter 0 and walks again; starter dungeon state/cleared cell survives.
6. **Boss:** final-quest boss placement `kindled_ember_beacon` at 2:(6,11) with `boss_magma_lord`; `PrepareTileBattle` → `MonsterStats.ForBoss(ember, magma_lord, Lv 45)` one `IsBoss` elite (`magma_lord` / "Magma Lord"); hand-built strong roster (level 30, full derived HP/TP) scripted all-Attack Victory → `ResolveOutcome` + `SimulateVictory` fires `kindled_ember_beacon` and clears 2:6,11 → D12 merge yields world flags `[opened_crypt_vault, kindled_ember_beacon]`; state persisted.
- Extra check: `EvaluateQuests` → `ready_to_turn_in` after the flag merge (no turn-in — M4 owns that).

### (c) Manual §20 playtest — PASS (the gate's playable half, T5.2 `ccd790f`)

Delegated action subagent, observation-only, Xvfb `:9`, fresh root `/tmp/opencode/m5-playtest`, campaign **`campaign_011d578d` "Playtest"** (seed 18700173, royal variant), 3 launches, 92 captures; all X tools hardcoded `:9` + grep-verified; teardown clean (no pkill needed; `:1` never connected; real XDG + port 1234 untouched; tree unmoved). Dungeon: `dg_crypt_01` "Ossuary of the Forgotten Crypts" (crypt, 4 floors, interval 4). **ALL 9 PLAYABLE-HALF STEPS PASS:**

| # | Playtest step | Result |
|---|---|---|
| 1 | Continue campaign → Labyrinth list (3 travelable rows) → Enter → `DiveScene` (resume: floor 3/4, (21,13), facing E, steps 138, encounter 2/4, flags 3) | **PASS** |
| 2 | Walk (view/minimap/toasts) + chest (`ChestOpened` — Chalk of Warding, Minor Healing Herb; `opened_chests ["0:4,14","2:0,16"]`) + stairs (`FloorChanged` floor 0→1→2→3) + teleport (`Teleported` 0:22,5 → 2:18,3 + `FlagSet` `slain_crypt_warden`) | **PASS** |
| 3 | Tile battle (Q 3:21,13 skeletons) → `BattleScene` (six rows, gray Item "Item use is not available in M5", target picker, floating numbers, streamed log) → **VICTORY** → back in `DiveScene`: cell cleared (`cleared_cells ["3:21,13"]`), `FlagSet` `opened_crypt_vault`, `SimulatedVictory` toast, flags 3, gold 90→107, `tomb_relic` ×1, exp 12 each, world flags 3, quest 1 `ready_to_turn_in`; re-step silent | **PASS** |
| 4 | Random encounters every 4th step (interval 4; 34 triggers; HUD counter progression + red `RandomEncounter` toast) | **PASS** |
| 5 | Flee → FLED → same position, no tile mutation, state persisted per move, walk resumes (32 fled battles) | **PASS** |
| 6 | TPK → Cathedral wake: natural TPK at step 40 (Day 1 afternoon, gold 100→90, all HP 0 FALLEN, Revive — 10 shards / Priest / dim Remove curses/Blessings) + fixture TPK launch 2 (`party.json` active HP 1; Day 5 evening, gold 107→97); state persists (no dungeon reset: position/visited/cleared/flags intact, counter 0, interval 4); re-enter resumes + cleared cell silent; free Inn rest recovery exercised (Day 1 afternoon → Day 2 morning etc.) | **PASS** |
| 7 | Exit → Labyrinth → town, time advanced (morning → afternoon → evening → night → Day 6 morning wrap), autosave verified on disk | **PASS** |
| 8 | Flag visible in town state: journal "Ossuary of the Forgotten Crypts — Ready to turn in — return to castle_ruler" with all 3 flags `[x]` (`opened_crypt_vault` — monster, `kindled_crypt_beacon` — chest, `slain_crypt_warden` — teleport), Ruler subview "Turn in quest"; persisted across restart | **PASS** |
| 9 | No-model path: all 3 launches `LLMRPG_BACKEND=canned`, logs the 2-line canned chatter, 0 error/exception/fail matches; exit codes 0/0/0; no `.tmp`; teardown clean | **PASS** |

**Cosmetic observations recorded (8; the M7 queue):** (1) chests HUD segment never visible at 1024×600 (drop order); (2) stale "MonsterMarker — … combat TBD — simulate victory" toast copy; (3) journal 2-line overlap (known M4 item re-confirmed); (4) duplicate identical `RandomEncounter` toasts stacking to the 3-toast cap; (5) saturated exit-tile placeholder color (solid lime); (6) same-step event collisions work (stacked toasts); (7) natural TPK from accumulated flee-failure damage at interval 4 (tuning look in M7); (8) locked door `D` not unlockable from `DiveScene` UI (side-pocket only, no quest-1 door purpose — expected design).

**Playtest deviations:** the unplanned natural TPK (captured + recovered via a free Inn rest), two accidental Inn rests, mid-run exits to rest (extra D8 evidence), one flee-detection probe fix (two misnamed captures), turn-in not executed (card step 8 = visibility only; M4 covered turn-in), side-quest chest deliberately not opened.

### (d) Model-optional note — M5 is inference-free by design (D1)

M5 ships NO LLM path anywhere: encounters are engine-side per §12.8, combat is deterministic, quest/dialog is M3/M4. The T5.2 playtest ran with `LLMRPG_BACKEND=canned` (the no-model path) and **that canned path IS the full M5 gate path** — there is no model-dependent gate leg and no optional-model observation outstanding for M5.

## What phase 5 shipped

### T5.1 `7b36366` — M5 acceptance suite (the §20 gate's headless half) — suite 49 → **50**

- **Files (1 + plan tick):** `tests/LlmRpg.Core.Tests/M5AcceptanceTests.cs` (new, 1302 lines — the **50th** suite; reflection-discovered, no `Program.cs`/Core edits); `docs/plans/m5.md` T5.1 tick (one line). No Core/source files modified; no Core bugs found.
- **Content:** the six-leg deterministic script summarized above (§(b)); determinism proven by running the script twice over two temp roots with equal transcript + byte-identical files.
- **Gates:** build 0 Warning / 0 Error; `[runner] 50 suite(s), 0 failure(s). OK` incl. `[suite] M5AcceptanceTests … ok`.
- **Deviations (7 judgment calls, documented in the file):** (1) fixture seed 2633 (card pins none) — starter quest declares one Monster flag on the travelable single-floor starter crypt with an 8-step path < interval 10, and the final quest carries a boss; (2) boss victory fixture: a hand-built strong roster (level 30, full derived HP/TP) written into the temp campaign's `party.json` (the fresh roster loses to the Lv-45 boss by design — the TPK leg); (3) TPK leg uses the final dungeon's step-12 random encounter against the low-level roster, then mirrors the T4.2 TPK domain flow (penalty, fresh roll, save, clock advance, resume); (4) boss runner starts directly on the boss tile state to isolate `ForBoss` composition + victory path (`RollEncounters` still called); (5) payout assertions are invariants (gold delta, equal xp split, loot landed, penalty formula), not magic retuneable outputs — pinned fixture values are intervals, steps, coordinates, flags, outcomes; (6) bonus check `EvaluateQuests` → `ready_to_turn_in` after the flag merge (no turn-in; M4 owns that); (7) suite runs the same script twice over two roots to prove determinism.

### T5.2 `ccd790f` — manual §20 playtest PASS + README + M5 sign-off + Autosave audit cleanup — suite HOLDS **50**

- **Manual §20 playtest:** ALL 9 checklist steps PASS — table + observations above (the §20 gate's playable half). Campaign `campaign_011d578d` "Playtest", seed 18700173, royal variant, 3 launches, 92 captures.
- **README (`README.md`):** Layout table updates (Game / Core / tests rows — 50 suites incl. `M5AcceptanceTests`); all remaining "46 suite" mentions updated 46 → 50 (+ M5); new "### M5 — dungeon crawl (done 2026-12-24)" subsection — gameplay surface, dive + battle controls (the routed T4.2 controls note), encounter mechanics D3/D4 summary, run bash block; M5 status line "done (2026-12-24) — next milestone: M6, story arc." **Git's stat: `README.md | 88 + 8 −`** (the commit body's phrase "+80/-9" is a cosmetic mismatch; git's numbers are authoritative).
- **Plan tick:** `docs/plans/m5.md` §2.4 T5.2 `[x]` (one line; in the same commit). No plan header edit.
- **Autosave audit cleanup — `src/LlmRpg.Game/TownGame.cs` (pure comment cleanup, git `6 + / 7 −`; commit body says "+7/-6" — cosmetic mismatch):** the Autosave XML audit now names both "dungeon exit/defeat" call sites (`ExitDive` — M5 T3.1; `OnBattleComplete` defeat branch — M5 T4.2: save + flag merge + `AfterDungeonTrip` + this Autosave — D7/D9) and the "no §5.2 trigger remains DEFERRED (D9)" wording; **no code change in `Autosave()`**; no §5.2 trigger remains DEFERRED.
- **Gates:** build 0 Warning / 0 Error; `[runner] 50 suite(s), 0 failure(s). OK` (suite holds 50).
- **Phase-5 deviations:** (1) the optional `TownGame.cs` Autosave audit comment cleanup (T4.2 deviation 7) was included in T5.2; (2) suite count **50** (rebased from the plan's pre-M3/M4 "40th"); README updated in the M5 done state with the M5 subsection/controls/mechanics. (Plus the 6 playtest deviations recorded above.)

## Milestone summary — what M5 shipped across all phases

Detail authority: the phase handoffs (`2c945a6`, `6b45473`, `65a5eb7`, `2c73f40`) + commit bodies; this is the roll-up.

- **Phase 0 — combat design pass (`83e2d42`):** owner-led `docs/design/combat.md` (D1–D14 confirmed with plan defaults; magic damage axis activated; 5 battle-scoped statuses Stun/Freeze/Burn/Poison/Curse; 27-row `CombatAbilities` skill/spell table with TP costs; attack-only enemy AI confirmed; equal participation XP confirmed; retuned constants; affixes DEFERRED to M7 per D10 → **T2.3 SKIPPED**; flee/guard/TP-regen and §9 menu battle view confirmed).
- **Phase 1 — core dive runtime (`2c945a6`; suite 46 → 49):** `DungeonEncounters` (T1.1, 47th suite); encounter state fields + `DungeonRunner` step counter / `RandomEncounter` event / toast arm (T1.2); `BattleSession` + `CombatEngine` visibility refactor (T1.3, 48th); `CombatFlow.ResolveOutcome` extraction (T1.4); `DungeonBattleFlow` (T1.5, 49th); `TownTime.AfterDungeonTrip` (T1.6).
- **Phase 2 — combat enrichment (`6b45473`; suite holds 49):** `StatusEffects` + skill/spell tables + magic axis + session abilities (T2.1 `46ab3ce`; 13 acceptance criteria → appended tests); constants retune per combat.md §7 (T2.2 `699aa55`; 5 acceptance criteria); T2.3 SKIPPED per D10 (`c2f2d95`).
- **Phase 3 — exploration presentation (`65a5eb7` retroactive; suite holds 49):** `DiveScene` (walk view/minimap/HUD/toasts, per-move save + D12 flag union-merge + `EvaluateQuests`, Esc exit save + `AfterDungeonTrip` + autosave + one-level pop), `LabyrinthScene` Enter → dive + retired D9 toast + `_resumeResync` + born-mid-flow gate, `TownGame` Autosave audit (T3.1 `2815c4a`); smoke F1/F2 found + fixed + re-smoked ALL PASS.
- **Phase 4 — battle presentation (`2c73f40`; suite holds 49):** `BattleScene` (§9 menu screen, six rows with Item disabled, Skill/Spell submenus, picker, 250/650 ms pacing, chips/banner/floating numbers/turn dots, pop-first-then-callback-once contract — T4.1 `b579cbe`); `DiveScene` battle triggers + outcomes + TPK wake at Cathedral with fresh encounter roll and state persistence (T4.2 `05c10ca`); delegated `:9` smoke ALL EXECUTED PATHS PASS.
- **Phase 5 — acceptance + sign-off (this doc; suite 49 → 50):** `M5AcceptanceTests` (T5.1 `7b36366` — the 50th suite, §20 headless gate); manual §20 playtest PASS + README M5 section + plan tick + Autosave audit cleanup + M5 done status (T5.2 `ccd790f`); this milestone sign-off.

## Deviations from the plan (cumulative pointer)

- **Phase 5 deviations:** T5.1 — **7 judgment calls** (above: fixture seed 2633; strong-roster boss fixture; TPK leg on final dungeon's step-12 random encounter; direct boss-tile runner state; invariant payout assertions; `ready_to_turn_in` bonus check; double-run determinism proof). T5.2 — **2** (optional `TownGame.cs` Autosave audit comment cleanup included; suite count 50 rebased / README in M5 done state). Plus the 6 playtest deviations (natural TPK; two accidental Inn rests; mid-run exits; one probe fix/two misnamed captures; turn-in not executed; side-quest chest not opened). Cosmetic: commit-body stat phrases vs git's actual numstat (README, TownGame.cs). **No plan header edit.**
- **Cumulative deviation record (authority = each phase handoff + commit bodies):** **Phase 0 (`m5-phase-1-handoff.md`):** doc written within owner-confirmed D1–D14 defaults; no code touched; T2.3 skipped per D10; stale plan baseline/suite counts recorded (plan not edited). **Phase 1 (`m5-phase-1-handoff.md`):** T1.1 **4**, T1.2 **5**, T1.3 **9**, T1.4 **3**, T1.5 **5**, T1.6 **4** judgment calls. **Phase 2 (`m5-phase-2-handoff.md`):** T2.1 **6**, T2.2 **4**, T2.3 skip note. **Phase 3 (`m5-phase-3-handoff.md`):** T3.1 **8** card deviations + **4** fix judgment calls; smoke F1/F2 found + fixed + re-smoked ALL PASS. **Phase 4 (`m5-phase-4-handoff.md`):** T4.1 **8** + T4.2 **8** judgment calls; T4.2 smoke limitation (flag on floor-1 Q not exercised in smoke; optional random-Victory leg skipped). **Phase 5 (this doc):** T5.1 **7**, T5.2 **2**. Total across phases 1–5: **73** card-level judgment calls (phase 1: 30 = 4+5+9+3+5+4; phase 2: 10 = 6+4; phase 3: 8; phase 4: 16 = 8+8; phase 5: 9 = 7+2) + 4 T3.1 fix calls + the phase-0 note + the T2.3 skip note + 6 playtest deviations, all kept, none papered over.
- **Notable cross-phase ones:** suite-count rebase **46 → 50** actual vs the plan's "36 → 40" (recorded every phase; plan not edited); the **retroactive phase-3 handoff** (skipped at the time, written alongside phase 4); the **T3.1 smoke-found fixes** F1 (born-mid-flow gate) + F2 (HUD/legend/toast layout); the M4 **`:1` XTEST incident** carried as the cautionary precedent (`:9`-only, grep-verified); T3.1's conditional `RollEncounters` (arms only when `EncounterInterval <= 0`; T4.2's TPK flow calls `RollEncounters` for §12.8's fresh roll).
- **Closed during the milestone:** Phase 0 gate; T1.1–T1.6 core dive runtime; T2.1/T2.2 combat enrichment; T2.3 dispositioned skip; T3.1 DiveScene + Labyrinth wiring; T4.1/T4.2 BattleScene + wiring + TPK wake; T5.1 acceptance suite; T5.2 playtest + README + sign-off; TownGame Autosave audit wording cleanup (T4.2 deviation 7).

## New API surface / carried contracts (M5 final)

Compact index — complete signatures live in the phase handoffs' "New API surface" sections (`m5-phase-1-handoff.md` for T1.1–T1.6; `m5-phase-2-handoff.md` for T2.1/T2.2; `m5-phase-3-handoff.md` + `m5-phase-4-handoff.md` for `DiveScene`/`BattleScene`/`LabyrinthScene`/`TownGame`).

```csharp
// Core/Dungeons/DungeonEncounters.cs (T1.1): IntervalMin = 4; RollInterval(campaignSeed, dungeon);
//   DrawParty(rng, dungeon); BattleSeed(campaignSeed, dungeon, triggerStep) (D3/D5 Mix recipes)
// Core/Models/DungeonStateModels.cs (T1.2): DungeonState trailing optional EncounterInterval
//   ("encounter_interval"), StepsSinceEncounter ("steps_since_encounter") (default 0)
// Core/Dungeons/DungeonRunner.cs (T1.2): TileEventKind.RandomEncounter; RollEncounters(campaignSeed);
//   ResolveMonsterPartyId(x, y); FindFlagPlacement(floor, x, y, purpose); step counter on Moved
// Core/Combat/BattleSession.cs (T1.3 + T2.1): ctor(BattleRequest), CurrentActor, AwaitingPlayerInput,
//   Outcome, Round, FinalState, DrainNewEntries(), Submit(BattleAction),
//   StatusesOf(combatantId) -> IReadOnlyList<ActiveStatus> (enum order; [] dead/ended; unknown throws)
// Core/Combat/StatusEffects.cs (T2.1): StatusEffectKind {Stun, Freeze, Burn, Poison, Curse};
//   ActiveStatus(Kind, RemainingTurns); StatusEffects constants/helpers; AbilityKind/AbilityTarget/
//   AbilityEffect/StatusApplication/AbilityDef; CombatAbilities.All (27) / Find(id) / ForClass(classId, level)
// Core/Combat/CombatModels.cs (T2.1): Combatant trailing optional ClassId, Level (FromCharacter populates)
// Core/Combat/CombatEngine.cs (T2.1/T2.2): BattleActionKind {Attack, Guard, Flee, Skill, Spell} (no Item);
//   BattleAction(Kind, TargetId, AbilityId = null); documented fixed draw order; retuned constants
//   (CritChancePerCrtPoint 0.005; bands 22/9/3/2/60/5/3/5 -> 46/16/7/4/65/8/5/7 -> 78/23/12/6/70/11/7/9;
//   BossHpBonus 3.0, BossStatBonus 1.4, ElementalResistanceMagnitude 10; XpBase 12, XpPerLevel 12)
// Core/Combat/CombatFlow.cs (T1.4): ResolveOutcome(repo, campaignId, themeId, dungeonLevel, result,
//   battleSeed) -> CombatFlowResult; RunBattle delegates
// Core/Combat/DungeonBattleFlow.cs (T1.5): DungeonBattlePlan(Party, Enemies, BattleSeed, SourceTileKey);
//   PrepareTileBattle(repo, campaignId, runner, battleSeed); PrepareRandomBattle(repo, campaignId,
//   runner, drawSeed) (plan.BattleSeed = drawSeed; SourceTileKey null); StartSession(plan)
// Core/Town/TownTime.cs (T1.6): AfterDungeonTrip(day, time) (DungeonTripPhaseStep = 1; PhasesPerDay = 4)
// Game (T3.1/T4.1/T4.2; see phase-3/phase-4 handoffs for the full behavior contracts):
//   DiveScene(TownGame host, string dungeonId)  // ExitRequested => false; per-move PersistDungeonState +
//     D12 union merge + EvaluateQuests; battle triggers; OnBattleComplete (ResolveOutcome FIRST every
//     outcome; Victory tile -> SimulateVictory; Defeat -> roll + save + resync + AfterDungeonTrip +
//     Autosave + pop -> CathedralScene); Esc -> ExitDive (save + clock + Autosave + one-level pop)
//   BattleScene(TownGame host, DungeonBattlePlan plan, Action<BattleOutcome, BattleResult> onComplete)
//     // ExitRequested => false; FinishedResult set once; pop BEFORE onComplete exactly once
//   LabyrinthScene Enter -> new DiveScene(host, _rowDungeonIds[i]); _resumeResync; _acceptActivations
//   TownGame.Autosave() audit: ALL §5.2 triggers WIRED — "dungeon exit/defeat" wired at DiveScene
//     ExitDive (T3.1) + OnBattleComplete defeat branch (T4.2); "quest state change" M4 (3 sites);
//     no §5.2 trigger remains DEFERRED; Autosave writes four files (arc not written)
// Tests: M5AcceptanceTests (50th suite; 6 legs + double-run determinism; seed 2633 fixture)
```

- **Determinism / no-inference carried:** one `SeededRng` stream per subsystem, no wall clock/`System.Random`/GUIDs in game logic (scene display pacing via `Environment.TickCount64` only); M5 has no model path (D1).
- **Layout:** five-file campaign (`campaign.json`, `party.json`, `inventory.json`, `world.json`, `story/arc.json`) + `dungeons/<id>.json` maps + `dungeons/<id>.state.json` runner state (now carrying `encounter_interval`/`steps_since_encounter`) + `dialog/<npc_id>.json`; TPK leaves `cleared_cells`/`visited`/position intact and resets the counter.

## Follow-ups / future-work candidates still open

- **T5.2 cosmetic observations (8; the M7 queue):** chests HUD segment never visible at 1024×600 (drop order); stale "MonsterMarker — … combat TBD — simulate victory" toast copy; journal 2-line overlap (re-confirmed M4 item); duplicate identical `RandomEncounter` toasts stacking to the 3-toast cap; saturated exit-tile placeholder color (solid lime); same-step event collisions work (stacked toasts); natural TPK from accumulated flee-failure damage at interval 4 (tuning look in M7); locked door `D` not unlockable from `DiveScene` UI (side-pocket only, no quest-1 door purpose — expected design).
- **Earlier carried candidates (from M4 / M3):** raw giver `npc_id` rendering in the journal kind detail and tavern board row detail; `MenuList` width-budget trade; per-NPC giver for dialog `add_quest`; copy-fix strings (no-travelable failure message text); quest-motif bleed (every NPC repeats quest phrasing); M3 carryovers (stale `RaonDialogueEngine.cs` comments, `AskAsync` turn-2 staleness, sidecar payload `seed` honoring); the optional model-backed dialog quest-action observation never run (not a gate dependency).
- **M7's affix system (D10 deferral):** `m7.md` T4.4 takes the full §15.9 system (12-affix table, seeded roll campaign seed + spawn index, theme weighting, stat/resistance/behavior effects, bonus loot, presentation); M5 ships no `Affixes.cs` and no affix hooks. The M5 status vocabulary (Curse/Burn/Poison/Stun/Freeze) and ability hooks are the extension points.
- **M7 balance:** encounter-rate D3/D4 tuning (interval hold per visit; re-roll option), flee-damage/encounter-interval tuning (`m7.md` T2.x), economy curve against M5's retuned constants; `--explore`/`--grid` deprecation (D13) still a one-card cleanup if the owner asks.
- **None of these gates M6.** M6 builds on the shipped surface as-is.

## What M6 builds on (handoff to M6)

**M6 = story arc** per `docs/plans/m6.md` (header: "Story arc: chronicler generation, boss selection, final confrontation, epilogue; campaign continue/old/new"; spec §20 M6 row: "Full campaign playable start → epilogue"; plan decisions **D1–D15**). M6's own scope: Chronicler generation (the real `IArcGenerator` over M3's action protocol via `IArcCallClient`), ending domain (EpilogueWriter, CampaignCompletion), Game wiring (ChroniclerCallAdapter, CampaignLoadingScene, TitleScene switching/archive display, TownGame plumbing + read-only guard + epilogue orchestration, ChronicleScene), and acceptance + full-campaign playtest.

- **M5→M6 interfaces M6 consumes:**
  - **Quest domain (M4, complete):** `QuestOps` lifecycle (AddQuest/AcceptQuest/EvaluateQuests/TurnIn/SetFlag/IsTravelable — 3 consumers), `QuestDungeon`s, `QuestBinder` ("boss_" + BossId placement convention), `BossCatalog` boss ids + `MonsterStats.ForBoss` (one elite `IsBoss` combatant), `FlagRegistry.ReservedCastleVariant` = `"castle_variant"` (M4 D2/D4 reserved for M6's chronicler flow), `Story/IArcGenerator` + deterministic `StubArcGenerator` (stays as no-model fallback D3/D4 + test arc source; M6 swaps `CampaignFactory`'s injected `IArcGenerator` — no factory change), `StoryArcFile`/`TownState.Arc` (non-null after any successful `TitleScene.TryLoadCampaign`), the five-file layout (incl. `story/arc.json`).
  - **Chronicler precedent in `src/LlmRpg.Poc1/Chronicler/`** (`ChroniclerArcGenerator`/`ChroniclerPrompt`/`ChroniclerArcParser`/`ChroniclerParserSelfTest`; Poc1 `create --chronicler`) + `docs/plans/m6.md` D1 (generator lives in Core behind `IArcCallClient`, not Inference) — reference; M6 writes the real Core Chronicler.
  - **M5 dungeon crawl (complete):** `DungeonRunner`/`DiveScene`/`BattleScene`/`CombatFlow.ResolveOutcome`/`DungeonBattleFlow`/`BattleSession`, `StatusEffects`/`CombatAbilities` (magic axis, skills/spells, statuses), `BossCatalog` bosses (final confrontation mechanics), `DungeonEncounters`, `TownTime.AfterDungeonTrip`; M6 owns the story layer above the fight, not the fight.
  - **Autosave:** ALL §5.2 triggers now WIRED (dungeon exit/defeat at T3.1+T4.2; quest state change M4; no DEFERRED trigger) — M6 extends `TownGame.Autosave` with the completed-status read-only guard (D13).
  - **Carried M5 cosmetic follow-ups** (above) are M7 queue, not M6 blockers; M6's plan baseline is **stale** — M6's header says 36 suites / `df55c22` and its T3.1 card says "42nd suite"; **actual M5 end = 50 suites at `ccd790f`** — re-verify and rebase at M6 dispatch (recorded, plan not edited).
  - **Role fact + conventions carried into M6:** orchestrator delegates every action; subagents never commit (UNKNOWN-WRITER pre-flight: exact HEAD + clean `git status --porcelain`, nothing staged, STOP on drift); sequential card dispatch; handoff after each phase (`docs/handoffs/m6-phase-N-handoff.md`, plan rule 4); suite-count baseline re-verified at M6 start (**50**). M6 introduces a live-model path for the chronicler (new `LLMRPG_ARC` env, D3) — model/port 1234 rules still apply per M6's own §2.5.

## Orchestration conventions + role fact (carried)

- **Role fact:** the orchestrator session performs NO actions itself — every action is delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. Carry into every phase/milestone handoff.
- **Commit practice:** subagents NEVER commit; commits are delegated with an **UNKNOWN-WRITER pre-flight** — exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift (re-check `git log --oneline -3` against the expected chain before every commit). Sequential dispatch only. Handoff doc written after each phase and committed on its own right (plan rule 4); no plan-header edits.
- **Window / smoke protocol:** Xvfb **`:9` only** (`xhold.py` with hardcoded `Display(':9')`, `xcap.py` `:9`-only guard; **never `:1`** — the M4 phase-3 `:1` XTEST incident is the cautionary precedent; every X tool must be grep-verified for `:9`); `--root /tmp/opencode/m5-<card>` — **never `~/.local/share/llm-rpg`**; **port 1234 off-limits** (owner's llama-swap service); `pkill -x LlmRpg.Game`, **never `-f`**; resolve the game window by name on `:9`; `set -o pipefail` in every shell chain (never trust `tail`'s exit code from a pipe); never pass `--noBuild`; settle 8–12 s per launch; no window by card authors.
- **Gates:** `dotnet build llm-rpg.slnx -c Release` 0 Warning / 0 Error + full suite green (`[runner] 50 suite(s), 0 failure(s). OK`); commit bodies carry the verified gate tail + deviations + smoke evidence verbatim. M5 has NO inference gate (D1).

## Checklist status (§2.4) / next step

- `docs/plans/m5.md` §2.4: **T1.1–T5.2 ALL `[x]`** (T2.3 `[x]` dispositioned skip per D10; P0 row `[ ]` in the plan — owner-led gate with no card/checkbox, outcome recorded in `m5-phase-1-handoff.md`, doc `83e2d42`).
- **M5 (dungeon crawl) is COMPLETE and signed off (2026-12-24)** — headless green run `[runner] 50 suite(s), 0 failure(s). OK` + `M5AcceptanceTests` (50th suite) + manual §20 playtest PASS (9/9 steps).
- **Next: M6 (story arc).** Start from `docs/plans/m6.md`'s own rules: (1) re-verify baseline against this handoff (`git log --oneline -5`, clean tree, build 0W/0E, **50 suites** green — M6's header 36 is stale); (2) confirm M6 decisions D1–D15; (3) dispatch Phase 1 cards sequentially per M6 §2.3 (`m6-phase-1-handoff.md` after). All M5 follow-ups are recorded above (M7 queue); none gates M6.
