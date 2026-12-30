# M4 handoff — Phase 5 complete (**M4 DONE** — playtest PASS + README + milestone sign-off; 46 suites; M5 dungeon crawl next)

**Date:** 2026-12-24 · **Handed off after:** Phase 5 (T5.1 — the final phase / milestone sign-off) · **Commit:** `b5b8dac`
**Milestone status:** **M4 (quests & flags) COMPLETE — signed off 2026-12-24.** Both halves of the §20 acceptance gate are met: the headless half by `M4AcceptanceTests` (46-suite green run) and the playable half by the manual §11.3 worked-example playtest (PASS, recorded below). **Next milestone: M5 (dungeon crawl)** per `docs/plans/m5.md`.
**Plan:** `docs/plans/m4.md` (§2.1 rules incl. rule 4, §2.2 conventions, §2.3 progression — see the suite-count note in the phase-3/phase-4 handoffs, §2.4 tracking checklist **T1.1–T5.1 ALL `[x]`**, §4 decisions D1–D12, §5 API sketch, §6 task cards, §7 deferred scope, Appendix A.1 §20 M4 row, A.4 §11.3 worked example). This doc closes the M4 milestone and commits on its own right (plan rule 4).
**Sources:** `docs/handoffs/m4-phase-4-handoff.md` (immediate predecessor — structure mirrored); `m4-phase-3-handoff.md`, `m4-phase-2-handoff.md`, `m4-phase-1-handoff.md`; the final-phase conventions of `m2-phase-6-handoff.md` and the M3 final handoff `m3-phase-4-handoff.md`; the phase-5 commit body `b5b8dac` (full playtest record + README changes — verbatim authority; this doc summarizes, not duplicates); the pre-phase-5 follow-up commit body `3e81e21` (F1/F2 closure); the shipped tree at `b5b8dac` (verified 2026-12-24).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performs NO actions itself — every action (builds, gates, probes, smokes, key injection, captures, process kills, file edits, commits, doc writes) is delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. The role fact must be CARRIED INTO EVERY PHASE/MILESTONE HANDOFF.

**Phase 5 ran FULLY DELEGATED** — no inline orchestrator action at any point: the F1/F2 follow-up work, its `:9` smoke, the T5.1 manual playtest (delegated action subagent, observation-only, `:9`, fresh root `/tmp/opencode/m4-playtest`, 6 launches, 60+ captures), the README edit (docs subagent), the plan tick, the gates, the commits and this handoff were all subagent work. The phase-3 session's **one initial inline verification** remains the single recorded deviation (carried below, honest note kept).

**Delegation conventions carried:** subagents NEVER commit; commits are delegated with an UNKNOWN-WRITER pre-flight — exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift. Sequential card dispatch (phases 1–5 strictly sequential). Window runs are delegated to an action subagent (observation-only, Xvfb `:9`, `--root /tmp/opencode/m4-<...>`, never `~/.local/share/llm-rpg`, never `:1`, never port 1234). Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-24. **HEAD:** `b5b8dac` (`feat(m4): phase 5 — T5.1 (manual §11.3 playtest PASS + README M4 section + M4 done status; suite holds 46)`). Working tree CLEAN at `b5b8dac` before this handoff doc (plan rule 4: this doc commits separately after).
- **Build:** `dotnet build llm-rpg.slnx -c Release` green (**0 Warning / 0 Error**); **tests green — `[runner] 46 suite(s), 0 failure(s). OK`** (re-verified in `b5b8dac` and `3e81e21`; suite 46 incl. `M4AcceptanceTests`). **Suite progression (actual, rebased):** 40 (M3 baseline) → 41 (T1.1) → 42 (T1.2) → 42 (T1.3 append) → 43 (T1.4) → 43 (T2.1) → 44 (T2.2) → 45 (T2.3) → 45 (T3.1–T3.5, holds) → 45 (T4.1) → 45 (T4.2 append) → 46 (T4.3) → 46 (F1/F2, holds) → **46 (T5.1, sign-off)**. (Plan §2.3's "36 → … → 42" is the pre-M3 baseline; the plan was NOT edited — fact recorded since phase 1.)
- **Inference headless harness:** `--actions` → `[action-goldens] 7 section(s), 0 failure(s). OK` (live-model section SKIPPED without a model) + `[harness] OK` (holds since T4.2).
- **M4 commit chain (newest first):**
  - Phase 5: `b5b8dac` T5.1 (README + `m4.md` §2.4 T5.1 tick; 2 files, +56/−8).
  - Pre-phase-5 follow-ups: `3e81e21` F1 (`ActionValidator.cs` +74/…) + F2 (`DungeonWalkScene.cs`) + `ActionValidatorTests.cs` (+117); 3 files, +201/−46; suite holds 46.
  - Phase 4: `5e482cc` phase-4 handoff ← `c5daa98` T4.3 (`M4AcceptanceTests.cs` new 1373 + `m4.md`) ← `4ba5c7c` T4.2 (`DialogScene.cs`, `ContextBuilder.cs`, `RaonDialogueEngine.cs`, `DialogMemoryTests.cs`, `QuestActionHandlerTests.cs`, `ActionGoldens.cs`, `m4.md`) ← `dcf1a59` T4.1 (`DialogScene.cs`, `m4.md`). Handoff: **`5e482cc`**.
  - Phase 3: `a567d55` handoff ← `81abea6` T3.5 (`TavernScene.cs`) ← `284b31b` T3.4 (`CastleScene.cs`, `TownGame.cs`) ← `c32d303` T3.3 (`GuildScene.cs`, `StatusScene.cs`) ← `d09ab53` T3.2 (`QuestJournalScene.cs` new 721) ← `96c8031` T3.1 (`TitleScene.cs`, `TownGame.cs`). Handoff: **`a567d55`**.
  - Phase 2: `cdd3327` handoff (mid-phase `523eb7a`) ← `2ca21ce` T2.3 (`QuestActionHandler.cs` new 402, `ActionExecutor.cs`, `QuestDungeons.cs`, `ActionValidator.cs`, `QuestActionHandlerTests.cs` new 624 = 45th suite, `ActionExecutorTests.cs`, `M3AcceptanceTests.cs`) ← `2683a9f` T2.2 (`SideQuestCatalog.cs` new 182, `CampaignFactory.cs`, `SideQuestCatalogTests.cs` new 296 = 44th suite, `CampaignFactoryTests.cs`) ← `3e46cbd` T2.1 (`QuestOps.IsTravelable` consumers `WalkCommand.cs` + `LabyrinthScene.cs`, `Poc2WalkTests.cs`). Handoff: **`cdd3327`**.
  - Phase 1: `c1b7dd6` handoff ← `c0f348b` T1.4 (`QuestDungeons.cs` new 328, `QuestDungeonsTests.cs` new 694 = 43rd suite) ← `52ed466` T1.3 (`QuestOps.cs` TurnIn/SetFlag, `QuestOpsTests.cs` append) ← `c41d565` T1.2 (`QuestOps.cs` new, `QuestOpsTests.cs` new 615 = 42nd suite) ← `e694be1` T1.1 (`FlagRegistry.cs` new 225, `FlagRegistryTests.cs` new 293 = 41st suite). Handoff: **`c1b7dd6`**. M4 base: M3 complete `c214c35` / M3 phase-4 handoff `9768aec` (plans commit `9e47f5d`).
- **§2.4 tracking checklist (`docs/plans/m4.md:120–137`):** **T1.1–T5.1 ALL `[x]`** — verified at `b5b8dac`. Every tick rode its card's checkpoint commit (the M4 house choice; phase-1 handoff decision 2). `m4.md | 2 +-` in each card stat is its tick alone.
- **README M4 done state (`README.md` at `b5b8dac`):** Layout rows updated (Game row: M4 quests & flags, `QuestJournalScene`, dialog quest actions + autosave, journal entry points, castle Ruler flow, tavern request board, `--explore` shared travelable rule + `world.json` flag merge; Core row: M4 quest domain — FlagRegistry/QuestOps/QuestDungeons/SideQuestCatalog + CampaignFactory seeding/QuestActionHandler/ActionValidator parity; tests row: **46 suites** incl. `M3AcceptanceTests` + `M4AcceptanceTests`); all suite-count mentions **46**; new "### M4 — quests & flags (done 2026-12-24)" subsection under Build & run (gameplay surface, five-file layout incl. `story/arc.json`, run bash block); status line "**M4 status: done (2026-12-24) — next milestone: M5, dungeon crawl.**" (M3 status line still says M4 next — history line, untouched).
- **Plan metadata convention:** the phase-3/phase-4 handoff commits touched ONLY the new handoff file (no `docs/plans/m4.md` edit beyond the card ticks). Following the same convention, this handoff write touches NO plan file — one new file only: `docs/handoffs/m4-phase-5-handoff.md`.
- No game processes running at handoff; all smokes/playtest torn down clean (all clean Esc exits / no pkill needed; `:1` never connected — all X tools hardcoded `:9`, grep-verified; real XDG untouched; port 1234 untouched; tree unmoved).

## §20 M4 acceptance gate evidence (the sign-off)

**Spec §20 M4 row (plan Appendix A.1, `m4.md:477`; spec L1050):**

> | **M4** | Quests & flags: add_quest + inline dungeon creation, flag binding, give/take/complete, reward + next-quest loop, journal visibility | Worked example (§11.3) playable end-to-end |

**Acceptance:** the §11.3 worked example is playable end-to-end. Both halves evidenced below.

### (a) Headless sign-off — full-suite green run

`dotnet build llm-rpg.slnx -c Release` → 0 Warning / 0 Error; `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → **`[runner] 46 suite(s), 0 failure(s). OK`** (re-verified at `3e81e21` and `b5b8dac`). Suite chain: 45 → **46** at T4.3 (`M4AcceptanceTests` is the 46th suite; reflection-discovered, no `Program.cs` edit); holds 46 through F1/F2 and T5.1. Inference headless harness: `[action-goldens] 7 section(s), 0 failure(s). OK` (live section SKIPPED without model) + `[harness] OK`.

### (b) `M4AcceptanceTests` (`tests/LlmRpg.Core.Tests/M4AcceptanceTests.cs`, new 1373 lines at `c5daa98`) — the headless half of the gate

Four sections driving Core directly (no CLI, no window, no model; Guid temp roots under `Path.GetTempPath()/opencode`; real data dir untouched) plus a `DiveTo` helper (`DungeonRunner.Spawn` + `WalkTour.FindPath` per floor + WalkCommand stairs/leave-and-reenter/`TryUnlockDoor`/teleport-warp handling):

1. **`WorkedExampleEndToEnd` (§11.3 verbatim):** 2-floor crypt (fixed seed 4242) + "The Amber Rubies" (description "Recover three amber rubies from the chest in the Forgotten Crypts.", flags `rubies_recovered`/chest + `slain_crypt_warden`/monster, 800 gold + `amber_ruby` ×1) via `QuestDungeons.BindExisting` + `QuestOps.AddQuest` (story birth visible+active) + hand-appended second story quest hidden+invisible. D8 before flags: crypt travelable, quest 2's dungeon not. Dive: chest step fires `ChestOpened` → `FlagSet(rubies_recovered)`; Q step emits `MonsterMarker` → `SimulateVictory()` fires `FlagSet(slain_crypt_warden)` + `SimulatedVictory`, clears the cell; `runner.Save` → `dungeons/dg_crypt_01.state.json`; D12 union merge → `world.json` (idempotent); reload → `EvaluateQuests` → `ready_to_turn_in` → `TurnIn` → completed + reward (800 gold + amber ruby granted, shards untouched), next story quest visible+active, `IsTravelable(next dungeon)` true, crypt still travelable, 2 visible quests; persisted world/inventory survive reload.
2. **`StubArcLifecycle` (seeded campaign):** fixed-seed `CampaignFactory` — story search count 2–8; quest 1 active+visible, story 2..N hidden+invisible; 3 D9 side quests posted visible+hidden with catalog givers/ids; accept a posted side quest (non-quest-1 dungeon) → active; fires quest 1's seeded flags through a spawned runner handling ANY declared purpose (chest / door / monster / teleport); asserts every quest-1 flag fired; D12 merge → `EvaluateQuests` → ready → quest 2 hidden+invisible + its dungeon not travelable → `TurnIn` → completed + reward, quest 2 visible+active + `IsTravelable` true, accepted side quest stays active; `WriteWorld`/`WriteArc` round-trip; no `.tmp`.
3. **`ExecutorSeam` (`ActionExecutor.Execute` with `QuestActionContext`):** one mixed array — `display_dialog` + `set_flag` (lore) + `give_item`/`take_item` (gold) + `add_quest` existing-bind + `add_quest` inline "new" (D6 `dg_crypt_02`) + `create_dungeon` standalone (`dg_frost_01`, unbound) + `complete_quest` happy + rejected `complete_quest` (unknown id) + sound trailing `display_dialog`. Asserts `Applied=9` / `Rejected=1`, dialogs in order, gold 100+15−5+250=360, `amber_ruby`, evolved arc, 3 index entries, 3 `DungeonWrites`, pinned Detail lines, rejection reason prefix/id, input purity. Separate precondition-reject case: active quest with missing flags → `complete_quest` rejected naming unset flags while neighbouring dialogs still apply; state/reward untouched.
4. **`DeterminismAndPurity`:** same seed → byte-identical campaign files across two roots (every file incl. side-quest dungeons + `story/arc.json`); JSON-snapshot purity + same-input determinism across `BindExisting`, `CreateForQuest`, `CreateStandalone`, `AddQuest`, `EvaluateQuests`, `AcceptQuest`, `SetFlag` (idempotent union), `TurnIn` (reward + successor unlock).

**Recorded observation:** the suite does not call `ActionValidator` (Section 3 drives hand-built arrays straight through `ActionExecutor.Execute`; validator semantics belong to M3's suite) — the T4.2-flagged F1 validator tension was not surfaced here; F1 closed it separately (below).

### (c) Manual §11.3 playtest — PASS (the gate's playable half)

Delegated action subagent, observation-only, Xvfb `:9`, fresh root `/tmp/opencode/m4-playtest`, campaign **`campaign_0077ea66` "Playtest"** (obsidian variant, seed 7858790), 6 launches, 60+ captures; all X tools hardcoded `:9` + grep-verified; teardown clean (all clean Esc exits; no pkill needed; `:1` never connected; real XDG + port 1234 untouched; tree unmoved). Captures `/tmp/opencode/`-rooted (disposable root outside repo).

| # | Playtest step | Result |
|---|---|---|
| 1 | New campaign (title → name → premise skip → Beat → town) | **PASS** |
| 2 | Journal via guild "Quest Journal" row: 1 row ("Beacon of the Forgotten Crypts — In progress" + "story · castle_ruler"); detail pane (description / giver / dungeon `dg_crypt_01` / reward 29 gold / checklist `[ ] recovered_relic, [ ] recovered_ward` = 0/2) | **PASS** |
| 3 | Journal via town Y → status → Y: same 1 row; single-level Esc pops both paths | **PASS** |
| 4 | Castle Ruler: "Beacon of the Forgotten Crypts — 0/2 flags" + "Talk to the Ruler"; Enter on active row no-op (no turn-in yet) | **PASS** |
| 5 | Esc at town → autosave + exit 0; five core files + `story/arc.json` + 9 dungeon maps; `world.json` quest 1 active/visible, flags `[]` | **PASS** |
| 6 | `--explore <campaign dir>` **with NO `--dungeon` override (F2 fix):** travelable list = 3 (`dg_crypt_01`, `dg_ember_06`, `dg_frost_08`); enter `dg_crypt_01` (4 floors, Lv 3, 24×24); walked a computed path with W/A/S/D (+ K unlock / V simulate) firing **both seeded quest-1 door flags** (`recovered_ward` @1 (13,3), `recovered_relic` @2 (17,17): `DoorUnlocked` + `FlagSet` toasts); plain chest `ChestOpened` (Tomb Relic, no flag); V on an M cell → `MonsterMarker` → `SimulatedVictory` (no flag bound); deliberately did NOT open the posted side quest's chest (`barkeeps_lost_locket` @1 (10,23)); exit wrote `dg_crypt_01.state.json` + **D12 union merge** → `world.json` flags `["recovered_ward","recovered_relic"]`; `arc.json` + 9 dungeon maps sha256-unchanged; exit 0 | **PASS** |
| 7 | Restart → Continue ("Continue — Playtest (Day 1)") → town (T3.1 `EvaluateQuests` load refresh) → journal: "Beacon of the Forgotten Crypts — Ready to turn in — return to castle_ruler", checklist both `[x]` | **PASS** |
| 8 | Castle Ruler turn-in: toast "Quest complete — 29 gold" + "The Ruler has new work."; gold 100 → 129; quest 1 dim "Completed"; successor "The Gilded Beacon 0/3 flags" appears; **immediate autosave verified on disk** (`world.json` q1 completed, q2 active+visible; inventory gold 129; campaign/party unchanged) | **PASS** |
| 9 | Journal after turn-in: Completed (dim) + "The Gilded Beacon — In progress"; quest 2 detail (`dg_frost_02`, 14 gold + Rime Pearl ×1, 0/3 flags) | **PASS** |
| 10 | Travel list (D8): Labyrinth Entrance list 4 rows incl. `dg_frost_02` ("the Glacial Deep — frost · 3 floors · Lv 9", newly appeared); `--explore` list also 4 ("loaded 4 travelable dungeon(s)") | **PASS** |
| 11 | Tavern board: "Request board — 3 posted" → subview (Barkeep's Lost Locket / Ember Road Courier / Whispers at the Sunlit Inn) → accept row 0: row leaves (2 left) + toast "Quest accepted — check your journal"; disk immediately `q_barkeep` active+visible, others hidden | **PASS** |
| 12 | Journal: 3 rows — Completed (dim), Gilded Beacon — In progress, "The Barkeep's Lost Locket — In progress" + "side · barkeep"; side detail (60 gold, `[ ] barkeeps_lost_locket — chest`) | **PASS** |
| 13 | Esc at town → autosave + exit 0 | **PASS** |
| 14 | Restart → Continue: statuses/flags persist (identical 3-row journal; gold 129; Ruler subview re-verified: Beacon dim Completed + Gilded Beacon 0/3 flags; exit 0) | **PASS** |
| 15 | Final invariants: `arc.json` + 9 dungeon maps hash-unchanged; party/campaign unchanged; inventory only gold 100 → 129; only new file `dg_crypt_01.state.json`; no `.tmp` leftovers; ALL 6 logs 0 error/exception/fail matches; teardown clean | **PASS** |

**Recorded observations (non-blocking, from `b5b8dac`):** (1) this seed's quest 1 declares 2 **door** flags (no Q tile / no chest / no monster / no teleport quest-1 flag) — door mechanics exercised; plain-chest + M-simulate-victory mechanics covered separately without flags; (2) cosmetic: the long "Ready to turn in — return to castle_ruler" journal label overlaps the right-aligned "story · castle_ruler" detail on a 2-line wrap (known M7 polish candidate); (3) a mis-navigated Inn detour produced one misnamed capture (no state change; corrected captures used); (4) a launch-4 navigation slip triggered town's clean autosave+exit; a short launch 5 re-verified the persisted Ruler subview; (5) optional model conversation NOT run (model/port 1234 off-limits; no gate dependency); (6) an extra `--explore` confirmation post-turn-in (4 travelable).

**Regressions (T5.1 card step 2, temp roots under `/tmp/opencode`):** `poc1 create` / `poc1 show`; `poc2 walk --create --seed 4242` (new campaign shape — side quests; exit 0); `--grid`/`--explore`/`--scaffold` launch paths (window protocol; exit-1 paths headless) — all green (`b5b8dac`).

### (d) Model-optional limitation — recorded honestly

The optional model-backed conversation observation (M3 stack; §11.3 step 4 context showing the fired flags) was **NOT run** — the model / port 1234 are off-limits per the project rules and it is not a gate dependency. The canned backend exercises no quest actions; the quest-action path is compile-verified + Core-pure, covered by `M4AcceptanceTests` (`ExecutorSeam` + sections 1–4) and by the playtest's deterministic Ruler/board flows.

## What phase 5 shipped

### T5.1 `b5b8dac` — manual §11.3 playtest + README + M4 sign-off — suite HOLDS 46

- **Manual §11.3 playtest:** ALL checklist steps PASS — table + observations above (the §20 gate's playable half). Campaign `campaign_0077ea66` "Playtest" (obsidian, seed 7858790).
- **README (`README.md`, 62 lines changed):** Layout table updates (Game / Core / tests rows — 46 suites incl. `M3AcceptanceTests` + `M4AcceptanceTests`); new "### M4 — quests & flags (done 2026-12-24)" subsection (gameplay surface, five-file layout sentence, run bash block); all suite-count mentions updated 40 → 46; M4 status line "done (2026-12-24) — next milestone: M5, dungeon crawl."
- **Plan tick:** `docs/plans/m4.md` §2.4 T5.1 `[x]` (one line; in the same commit). No plan header edit.
- **Gates:** build 0 Warning / 0 Error; `[runner] 46 suite(s), 0 failure(s). OK`.

### Pre-phase-5 follow-up commit `3e81e21` — F1/F2 CLOSED — suite HOLDS 46

- **F1 — `ActionValidator.ValidateCompleteQuest` reconciled with the M4 lifecycle (`src/LlmRpg.Core/Actions/ActionValidator.cs`, +74/…):** the validator required status `active` (the §13.2 literal reading), but T3.1's load-time `QuestOps.EvaluateQuests` promotes a quest with all flags fired to `ready_to_turn_in` before any dialog — a model-emitted `complete_quest` would be validator-rejected while `QuestOps.TurnIn` / `QuestActionHandler` accept both. The validator now mirrors `TurnIn`'s actual precondition: `visible && (status == "ready_to_turn_in" || (status == "active" && all declared arc flags fired))`; new `ReadyToTurnInQuestStatus` const beside `ActiveQuestStatus`; added the `!Visible` guard; status reject message "quest '<id>' is not active or ready to turn in (status '<status>')"; XML docs updated (the T2.3 consistency-note premise superseded; plan text not edited). Tests appended (`ActionValidatorTests.cs`, +117): `CompleteQuestReadyToTurnInValidates()` + direct `QuestOps.TurnIn` parity check; all existing validator cases stay green unmodified.
- **F2 — `DungeonWalkScene.BuildTravelableList` → `QuestOps.IsTravelable` (`src/LlmRpg.Game/Scenes/DungeonWalkScene.cs`):** the legacy two-field rule (accessible && no referencing quest `!Visible` || `status == "hidden"`) replaced by the shared D8 helper — mirroring T2.1's `LabyrinthScene` / `WalkCommand` consumers; the shipped `status == "hidden"` conjunct dropped per D2, so posted visible+hidden side quests no longer lock a dungeon. List order / `TravelableDungeon` shape preserved; `DungeonWalkScene` is the **third and last** `IsTravelable` consumer; the no-travelable failure message left byte-identical (deliberate copy-fix decision — stays an open candidate).
- **F2 smoke (`:9`, fresh root `/tmp/opencode/m4-f12`, campaign `campaign_00748e84` "F12Probe", seed 7638660, 7 captures):** `--explore <campaign dir>` with NO `--dungeon` override renders **3** travelable dungeons (`dg_crypt_01` crypt 4 floors Lv 3; `dg_ember_07` ember 2 floors Lv 1; `dg_frost_09` frost 1 floor Lv 1) — old "[explore] error: no travelable dungeon" exit 1 GONE; the **7 hidden story-quest dungeons stay excluded** per D2; `--dungeon dg_crypt_01` override path intact (1 row); logs 0 matches; teardown clean. F1 is covered by the 46-suite green run.
- **Gate:** build 0W/0E; `[runner] 46 suite(s), 0 failure(s). OK` (suite holds 46 — F2 is smoke-verified; `DungeonWalkScene` is a Game type outside the Core harness; `IsTravelable` semantics pinned by T2.1's tests). `[action-goldens] 7 section(s), 0 failure(s). OK` (live SKIPPED).
- **Deviations recorded (5 judgment calls, in-file/commit body):** (1) `visible` guard added to the validator (mirrors `TurnIn`; unreachable-state-only; pinned by the new invisible-row reject case); (2) `ready_to_turn_in` skips the flag-set re-check (exact mirror of `TurnIn` — `EvaluateQuests` only promotes when all flags fired); (3) status reject message wording changed (existing `Contains("not active")` assertion still passes); (4) F2 not unit-tested (Game type outside the Core harness; smoke-verified); (5) F2 no-travelable message text left unchanged (stale wording — deliberate copy-fix decision). No plan/handoff edits (follow-up card, not a §2.4 checklist item).

## Milestone summary — what M4 shipped across all phases

Detail authority: the four phase handoffs (`c1b7dd6`, `cdd3327`, `a567d55`, `5e482cc`) + commit bodies; this is the roll-up.

- **Phase 1 — quest domain I (`c1b7dd6`; suite 40 → 43):** `FlagRegistry` (snake_case rule, reserved `castle_variant`, declared/lore derivation, cross-quest uniqueness); `QuestOps` I (AssignQuestId/AddQuest/AcceptQuest/EvaluateQuests/VisibleQuests/IsTravelable — refined D2/D8 rule; D1 birth states); `QuestOps` II (`TurnIn` — reward via `InventoryOps.ApplyRewards` + story successor unlock; `SetFlag` — idempotent union); `QuestDungeons` (inline `dg_{theme}_{NN}` per-theme creation + `BindExisting`; pure). Cards: `e694be1` T1.1, `c41d565` T1.2, `52ed466` T1.3, `c0f348b` T1.4.
- **Phase 2 — quest domain II (`cdd3327`; suite 43 → 45):** D8 refinement — shared `IsTravelable` swapped into `WalkCommand` + `LabyrinthScene` (`3e46cbd` T2.1); `SideQuestCatalog` (3 defs) + `CampaignFactory` seeding every stub campaign with 3 posted side quests (`2683a9f` T2.2; plus the sanctioned T2.2 test-drift fix to `AcceptanceTests`/`Poc2WalkTests` — suite 44); `QuestActionHandler` (pure add_quest/create_dungeon/complete_quest handlers) swapped into M3's `ActionExecutor` seam with trailing `QuestActionContext` + `ExecutionOutcome.Arc`/`DungeonWrites`, `QuestDungeons.CreateStandalone`, `ActionValidator` reserved-constant dedup (`2ca21ce` T2.3 — 45th suite). Mid-phase doc `523eb7a`.
- **Phase 3 — presentation (`a567d55`; suite holds 45):** `TownState.Arc` + five-file `TryLoadCampaign` + `EvaluateQuests` load refresh (`96c8031` T3.1); `QuestJournalScene` — visible quests, detail pane, pending-flag checklist (`d09ab53` T3.2); journal entry points — Y on status screen + guild "Quest Journal" row + `_resumeResync` fixes (`c32d303` T3.3); CastleScene Ruler story-quest subview + `QuestOps.TurnIn` + autosave + `TownGame.Autosave` trigger-audit doc reconciliation (`284b31b` T3.4); TavernScene request board + `QuestOps.AcceptQuest` + autosave (`81abea6` T3.5).
- **Phase 4 — integration + acceptance (`5e482cc`; suite 45 → 46):** `DialogScene` quest-result application — `QuestActionContext` from render-thread snapshots, `BufferedTurn` carries `Arc`/`DungeonWrites`, render-thread apply + `WriteDungeon`/`WriteArc` + `Autosave` on applied mutating actions, cached `_arc` (`dcf1a59` T4.1); dialog-memory quest-tagging seam verification + focus extension to `active` OR `ready_to_turn_in` across the three mirrored sites (`4ba5c7c` T4.2; pre-existing harness drift fixed); `M4AcceptanceTests` — the §20 headless gate (`c5daa98` T4.3 — 46th suite).
- **F1/F2 (`3e81e21`; suite holds 46):** `ActionValidator` `complete_quest` parity with the M4 lifecycle; `DungeonWalkScene` third `IsTravelable` consumer (closed). **Phase 5 (`b5b8dac`; suite holds 46):** manual §11.3 playtest PASS + README M4 section + plan tick + this sign-off.

## Deviations / interpretations / plan-drift (cumulative record pointer)

- **Phase 5 deviations (`b5b8dac`):** (1) README suite count **46**, not the card's pre-rebase 42; (2) date **2026-12-24** (card's literal "done 2026-12-22" not used); (3) five-file layout sentence added in the M4 subsection; (4) M3 Core-row wording refreshed (M4 handlers wired); (5) playtest verification line included. **No plan header edit.** **Commit-subject note:** the phase-5 commit used the per-card house style `feat(m4): phase 5 — T5.1 (…)` rather than the card's literal `feat(m4): quests & flags — M4 complete` string (consistent with the M4 per-card checkpoint convention from phase 1; recorded, not papered over). **Playtest observations (6):** block-above (door-purpose seed; 2-line journal overlap cosmetic; misnamed Inn capture no state change; launch-4 navigation slip + launch-5 re-verify; optional model conversation not run; extra `--explore` confirmation post-turn-in).
- **Cumulative deviation records (authority = each phase handoff + commit bodies):** **Phase 1 (`m4-phase-1-handoff.md`):** 5 entries — Phase 0 reconciliation drift (`M3AcceptanceTests.cs:248/250/252` pins; `ActionValidator` const candidate), T1.1 (a)/(b), T1.2 (a)–(d), T1.3 (a)–(c), T1.4 (a)–(d); plus orchestrator decisions (per-card checkpoint commits; §2.4 tick as its card lands — differs from M3's handoff-time ticks). **Phase 2 (`m4-phase-2-handoff.md`):** T2.2 scope extension (sanctioned test-drift fix — 8 sub-deviations), T2.3 file-map extensions (2: `M3AcceptanceTests.cs`, `ActionValidator.cs`), **T2.3 7 recorded deviations**, harness event (T2.3 subagent auto-handed-off mid-work), commit practice. **Phase 3 (`m4-phase-3-handoff.md`):** T3.1 routing/audit refinement + labeling correction, **T3.2 11 recorded deviations**, **T3.3 8**, **T3.4 8** (incl. the **`:1` XTEST incident** — first `xhold.py` connected to `DISPLAY=:1` before being pinned to `:9`; no windows created on `:1`; all evidence from `:9`; subsequent tools grep-verified `Display(':9')` + xcap guard), **T3.5 7**; housekeeping. **Phase 4 (`m4-phase-4-handoff.md`):** **T4.1 5**, **T4.2 5**, **T4.3 5** + housekeeping. **F1/F2 (`3e81e21`):** 5 judgment calls (above). **Housekeeping:** per-card ticks ride card commits; handoff docs commit on their own right; no plan-file edit in handoff commits.
- **Role-fact honest note (carried from phase 3):** the phase-3 session ran one initial inline verification before the owner's restatement of the delegation rule; nothing inline after it. Phases 1–2, 4 and 5 were fully delegated.
- **Closed during the milestone:** T2.3 `ActionValidator` reserved-constant dedup; T3.4 drink-staleness cache half (`RefreshHeader` live sync); T4.1 seam; T4.2 focus gap; T4.3 acceptance suite; **F1/F2 (`3e81e21`)**.

## New API surface / carried contracts (M4 final)

Complete surface lives in `m4-phase-3-handoff.md` and `m4-phase-4-handoff.md` ("New API surface" sections) and `m4-phase-2-handoff.md`; compact index + the facts M5 needs:

```csharp
// Core/Story (phase-1/phase-2 handoffs) — pure, no IO:
// FlagRegistry: IsValidName, IsReserved, Declared(arc), Lore(world, arc), IsDeclared, DuplicateNames,
//   ReservedCastleVariant const ("castle_variant")
// QuestOps: AssignQuestId, AddQuest, AcceptQuest, EvaluateQuests, VisibleQuests, IsTravelable,
//   TurnIn(arc, world, inv, questId) -> (World, Inv)  [arc not mutated], SetFlag, Slug
// QuestDungeons: CreateForQuest, BindExisting, CreateStandalone (D6 per-theme NN + bind stream)
// SideQuestCatalog: All (3 defs: barkeep/existing, veteran_patron/ember, inn_patron/frost)
// Core/Actions (phase-2 handoff):
// QuestActionHandler.ExecuteQuestAction(QuestActionContext, GameAction) -> QuestActionResult  // PURE
// QuestActionContext(Seed, PartyAvgLevel, Arc, World, Inv, DungeonFiles = null)  // trailing param optional
// ActionExecutor.Execute(actions, world, inventory, onDisplayDialog = null, questContext = null)
//   -> ExecutionOutcome(World, Inventory, Applied, Rejected, Arc = null, DungeonWrites = null)
// ActionValidator.ValidateCompleteQuest (3e81e21 F1): visible &&
//   (status == "ready_to_turn_in" || (status == "active" && all declared flags fired))
//   ReadyToTurnInQuestStatus const; reject "not active or ready to turn in"
// Game (phase-3/phase-4 handoffs):
// TownState.Arc (StoryArcFile?; non-null after any successful TitleScene.TryLoadCampaign — five-file load
//   + EvaluateQuests load refresh; in-memory only, no autosave on load)
// QuestJournalScene(TownGame host)      // IO-free, read-only, mode-aware Esc
// CastleScene Ruler "Ruler — story quests" subview; "Talk to the Ruler" last row ->
//   PushTalk("castle_ruler"); turn-in -> QuestOps.TurnIn -> TownState + host.Autosave()
// TavernScene "Request board — {n} posted" subview -> QuestOps.AcceptQuest -> TownState + Autosave
// DialogScene T4.1: renders QuestActionContext from snapshots (CampaignSeed, PartyAvgLevel,
//   Arc: _arc, World, Inv, DungeonFiles via Repository.ReadDungeon); render-thread apply order:
//   World/Inv -> Arc -> WriteDungeon(DungeonWrites) -> WriteArc if Arc != null -> Autosave if
//   MutatesState(Applied) (SetFlag/GiveItem/TakeItem/AddQuest/CreateDungeon/CompleteQuest)
// ContextBuilder.FocusStatuses = ["active","ready_to_turn_in"]; MaxRecentDialog = 5;
//   RaonDialogueEngine.FocusedQuestId; DialogScene.FindFocusQuest (same predicate)
// TownGame.Autosave trigger audit: "quest state change" WIRED at 3 call sites (CastleScene T3.4,
//   TavernScene T3.5, DialogScene T4.1); "dungeon exit/defeat" DEFERRED to M5 (DiveScene owns it);
//   Autosave writes exactly four files (campaign/party/inventory/world) — Arc not guarded/written
// Tests: M4AcceptanceTests.Run (46th suite, 4 sections + DiveTo; uses DungeonRunner + WalkTour.FindPath)
```

- **`QuestOps.IsTravelable` consumers (final, 3):** `LabyrinthScene.BuildTravelableList` (T2.1), `WalkCommand.SelectTravelableDungeon` (T2.1), `DungeonWalkScene.BuildTravelableList` (F2 `3e81e21`).
- **D12 union merge:** `WalkCommand` / `DungeonWalkScene` persist fired flags by idempotent union into `world.json` (the `QuestOps.SetFlag` pattern); exit writes `dungeons/<id>.state.json` + world merge. `--explore` remains the interim walk path (M5 replaces it with the dive scene).
- **Five-file layout + `dungeons/`:** `campaign.json`, `party.json`, `inventory.json`, `world.json`, `story/arc.json` + `dungeons/<id>.json` maps + `dungeons/<id>.state.json` runner state + per-NPC `dialog/<npc_id>.json` (model-persisted turns only; canned persists nothing).

## Follow-ups / future-work candidates still open

- **Raw giver `npc_id` rendering** in the journal kind detail and tavern board row detail (roster display-name resolution unpinned — M7 polish candidate).
- **`MenuList` width-budget trade** — journal full-width worst-case row label / detail collision; **confirmed cosmetic in the T5.1 playtest** ("Ready to turn in — return to castle_ruler" overlapping "story · castle_ruler" on a 2-line wrap) — M7 art pass owns.
- **Per-NPC giver for dialog `add_quest`** (T2.3 tunable: Kind "side" / Giver "barkeep" fixed; refinement when dialog context knows the speaker; M4+/M6).
- **Copy-fix candidates:** the `WalkCommand`/`DungeonWalkScene` no-travelable failure message text still describes the old rule (left byte-identical at T2.1 and F2 — deliberate, separate copy decision); a copy-fix candidate.
- **Quest-motif bleed** (M3 phase-4 observation: every NPC repeats quest phrasing even on Greet/Farewell) — prompt-tuning candidate.
- **M3 carryovers:** stale `RaonDialogueEngine.cs` comments (L272–274, L572–574); `AskAsync` turn-2 staleness; sidecar payload `seed` honoring.
- **Optional model-backed dialog quest-action observation never run** (model/port 1234 off-limits; canned exercises no quest actions) — not a gate dependency; a future manual observation when a model run is sanctioned.
- **CLOSED:** F1 (`complete_quest` validator parity) and F2 (`DungeonWalkScene` `IsTravelable` consumer) — `3e81e21`; earlier milestone-internal items (dedup, drink-staleness, focus gap, seam, gate) closed as recorded above.

## What M5 builds on (handoff to M5)

**M5 = dungeon crawl** per `docs/plans/m5.md` (header: "Dungeon crawl: exploration integration, battles, random encounters, scaling, persistence, travel list"; spec §20 M5 row: "Dungeon crawl: exploration scene, battles, random encounters (§12.8), scaling, persistence, travel list | Dive → fight → flag → return loop playable"). Plan decisions **D1–D14**; M5 has **NO inference path** (D1); M5 scope: encounter state/rolls (`DungeonEncounters`), `DungeonRunner` encounter counter/event, `BattleSession`, `CombatFlow.ResolveOutcome`, `DungeonBattleFlow`, `TownTime.AfterDungeonTrip`, `DiveScene` (exploration in TownGame + labyrinth descend wiring + per-move saves/D12 merge), `BattleScene` (menu-based §9 layout + dive↔battle wiring + TPK wake), combat-mechanic enrichment contingent on the Phase 0 pass.

- **Phase 0 prerequisite gate:** `docs/design/combat.md` does NOT exist yet (verified 2026-12-24: `docs/design/` holds only `game-spec.md`) — M5 starts only once the owner-led combat design pass lands OR the owner confirms the plan's pinned defaults (m5.md D1 / §6 Phase 0); D1–D14 owner confirmation required.
- **Stale m5.md baseline (fact for M5 pickup):** the m5 plan header still records `HEAD df55c22` and **36 suites** (written 2026-12-22, before M3/M4); M5 actually starts at **HEAD = this handoff commit** with **46 suites**. M5's §2.3 progression is also pre-M4 ("36 → 37 → … → 40"); M5's T5.1 must count from the actual baseline (recorded, plan not edited).
- **M4→M5 interfaces M5 consumes:**
  - `QuestOps.IsTravelable` (3 consumers incl. `DungeonWalkScene` after F2) — travel list + labyrinth descend; `QuestOps.SetFlag` union pattern for D12 merge into `world.json`; quest flag declarations (`arc`) drive M5's tile/battle flag firing.
  - `TownState.Arc` + five-file `TitleScene.TryLoadCampaign` load path + `EvaluateQuests` load refresh; `dungeons/<id>.json` maps (`encounter_rate` already persisted) + `dungeons/<id>.state.json` runner state; `DungeonFile`/`DungeonState`/`DungeonRunner` — M5 extends these (M4's `M4AcceptanceTests` `DiveTo` drives `DungeonRunner.Spawn`/`WalkTour.FindPath`, so M5 changes must keep the 46-suite green).
  - `TownGame.Autosave` trigger audit: "quest state change" WIRED at 3 call sites (CastleScene, TavernScene, DialogScene); **"dungeon exit/defeat" stays M5-deferred** — M5's `DiveScene` owns per-move state saves + D12 union merge (m5.md D9) and the exit/defeat autosave trigger; `Autosave` itself writes four files (no arc).
  - `QuestActionHandler` / `ActionExecutor.Execute` / `QuestActionContext` (pure; quest results applied in the render-thread layer — M5's dive/battle persistence follows the same pattern; no file IO in handlers); `QuestOps.TurnIn`/reward/successor loop already shipped (M5 only fires flags → `EvaluateQuests` → turn-in).
  - `DungeonRunner` / `WalkTour` (Core, headless) — reused by M5's dive runtime and acceptance suite; `CombatEngine`/`CombatFlow`/`MonsterStats`/`LevelScaling` (M1) are the combat base M5 extends.
- **Follow-ups above** (raw giver ids, MenuList width, per-NPC giver, copy-fix, quest-motif bleed, M3 carryovers) are NOT M5 blockers — route only if a card touches them.
- **Role fact + conventions carried into M5:** orchestrator delegates every action; subagents never commit (UNKNOWN-WRITER pre-flight: exact HEAD + clean `git status --porcelain`, nothing staged, STOP on drift); sequential card dispatch; handoff after each phase (M5's plan rule 4: `docs/handoffs/m5-phase-N-handoff.md`); suite-count baseline re-verified at M5 start (**46**).

## Orchestration conventions + role fact (carried)

- **Role fact:** the orchestrator session performs NO actions itself — every action is delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. Carry into every phase/milestone handoff.
- **Commit practice:** subagents NEVER commit; commits are delegated with an **UNKNOWN-WRITER pre-flight** — exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift (re-check `git log --oneline -3` against the expected chain before every commit). Sequential dispatch only. Handoff doc written after each phase and committed on its own right (plan rule 4); no plan-header edits.
- **Window / smoke protocol:** Xvfb **`:9` only** (`xhold.py` with hardcoded `Display(':9')`, `xcap.py` `:9`-only guard; **never `:1`** — the phase-3 `:1` XTEST incident is the cautionary precedent; every X tool must be grep-verified for `:9`); `--root /tmp/opencode/<…>` — **never `~/.local/share/llm-rpg`**; **port 1234 off-limits** (owner's llama-swap service); `pkill -x LlmRpg.Game`, **never `-f`**; resolve the game window by name on `:9`; `set -o pipefail` in every shell chain (never trust `tail`'s exit code from a pipe); never pass `--noBuild`; settle 8–12 s per launch.
- **Gates:** build 0 Warning / 0 Error + full suite green + inference headless harness 7/7 + `[harness] OK`; commit bodies carry the verified gate tail + deviations + smoke evidence verbatim.

## Checklist status (§2.4) / next step

- `docs/plans/m4.md` §2.4: **ALL M4 items `[x]`** — T1.1–T1.4, T2.1–T2.3, T3.1–T3.5, T4.1–T4.3, T5.1 (verified at `b5b8dac`).
- **M4 (quests & flags) is COMPLETE and signed off (2026-12-24)** — headless green run `[runner] 46 suite(s), 0 failure(s). OK` + `M4AcceptanceTests` + manual §11.3 playtest PASS.
- **Next: M5 — dungeon crawl.** Start from `docs/plans/m5.md`'s own rules: (1) re-verify baseline against this handoff (`git log --oneline -5`, clean tree, build 0W/0E, **46 suites** green, `[action-goldens]` 7/7 + `[harness] OK`); (2) confirm M5 D1–D14 and the Phase 0 gate (owner-led `docs/design/combat.md` pass or pinned defaults); (3) dispatch phase-1 cards sequentially per M5 §2.3; carry the role fact + conventions above. M4's open follow-ups remain recorded (above), none gating M5.
