# M6 handoff — Phase 3 complete (**M6 DONE** — acceptance suite + §20 full-campaign playtest PASS + README + milestone sign-off; 56 suites; M7 content & polish next)

**Date:** 2026-12-24 · **Handed off after:** Phase 3 (T3.1 — the §20 gate's headless half; T3.2 — the final phase / milestone sign-off) · **Commit:** `073dd0b` (HEAD; M6 final content commit `c059dc0`, POC1 revert `073dd0b`)
**Milestone status:** **M6 (story arc) COMPLETE — signed off 2026-12-24.** Both halves of the §20 acceptance gate are met: the headless half by `M6AcceptanceTests` (the 56th suite; 56-suite green run) and the playable half by the T3.2 delegated real-model full-campaign playtest (start → epilogue PASS; owner verdicts recorded below). **Next milestone: M7 (content & polish)** per `docs/plans/m7.md`.
**Plan:** `docs/plans/m6.md` (§2.1 rule 4, §2.4 tracking checklist **T1.1–T3.2 ALL `[x]`**, §4 decisions D1–D15, §6 task cards, §7 deferred scope). This doc closes the M6 milestone and commits on its own right (plan rule 4); it touches NO plan file and NO plan-header edit.
**Sources:** `docs/handoffs/m6-phase-1-handoff.md` and `m6-phase-2-handoff.md` (complete API signatures, decisions, deviation detail — summarized here, not duplicated); `docs/handoffs/m5-phase-5-handoff.md` (milestone sign-off format mirror); `README.md` at `c059dc0` (M6 section L351–405); `docs/plans/m7.md` (header/summary); `tests/LlmRpg.Core.Tests/M6AcceptanceTests.cs` (1174 lines); commit chain below (verified 2026-12-24).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performs NO actions itself — every action (builds, gates, probes, smokes, key injection, captures, process kills, file edits, commits, doc writes) is delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. **Carry this fact into every phase/milestone handoff.**

**Phase 3 ran FULLY DELEGATED** — no inline orchestrator action at any point: T3.1 (card subagent + gates), the T3.2 regression runner, the POC1 fix (`2f9be4a`) and its later revert (`073dd0b`), the full-campaign playtest Parts A/B/C (action subagents, observation-only, Xvfb `:9`, fresh root `/tmp/opencode/m6-playtest`, 64+ captures), the README edit, the final gate, the commits and this handoff were all subagent work.

**Honest notes carried:** the M4 phase-3 session's **one initial inline verification** remains the single recorded role/delegation deviation (nothing inline after it; M4 phases 1–2, 4–5, all of M5, and all M6 phases 1–3 were fully delegated). **Delegation conventions carried:** subagents NEVER commit; commits are delegated with an UNKNOWN-WRITER pre-flight (exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift; `git log --oneline -3` re-checked before every commit); sequential card dispatch; no window by card authors; window runs are delegated to an action subagent (observation-only, Xvfb `:9`, fresh `--root /tmp/opencode/m6-<card>`, never `~/.local/share/llm-rpg`, never `:1`, never port 1234). Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-24. **HEAD:** `073dd0b` (`revert(m6): leave POC1 untouched — POC is reference only (owner directive)`). Working tree CLEAN at `073dd0b` before this handoff doc (this doc commits separately after as `docs(handoff)` per plan rule 4; `c059dc0` is the M6 final content commit).
- **Owner directive (2026-12-24):** POC is reference only and is NOT updated; learnings are integrated in the main application. The POC1 functional fix `2f9be4a` was reverted by `073dd0b`. The earlier T1.2 3-line compile-only type qualification in POC1 remains solely so the solution compiles.
- **Build:** `dotnet build llm-rpg.slnx -c Release` → **Build succeeded, 0 Warning(s), 0 Error(s)**. **Tests:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → **`[suite] M6AcceptanceTests … ok` / `[runner] 56 suite(s), 0 failure(s). OK`** (exit 0).
- **Suite progression (actual, rebased):** 50 (M5 sign-off) → **51** (T1.1) → **52** (T1.2) → **53** (T1.3) → **54** (T1.4) → **55** (T1.5) → 55 (Phase 2 holds) → **56** (T3.1 `M6AcceptanceTests`) → 56 (T3.2, README records 56). The plan's "36 → 42" / "42nd suite" is stale (plan NOT edited beyond §2.4 ticks).
- **Plan metadata:** `docs/plans/m6.md` §2.4 **T1.1–T3.2 ALL `[x]`** (verified: no `- [ ]` remains). Every tick rode its card commit; no plan-header edit.
- **Full M6 commit chain (oldest first; base = M5 sign-off `51f0581`):**
  - `84f9db0` M6 session handoff → `db88e76` T1.1 → `98c2d1f` T1.2 → `59f5f0c` T1.3 → `96b09b2` T1.4 → `8322f8d` IsDue reconciliation fix → `62f16bb` T1.5 → `b4078b6` phase-1 handoff.
  - `0d1372f` T2.1 → `2406e31` T2.2 → `07e6c3f` T2.3 → `c608a14` chronicler real-model fix → `052c77d` T2.4 → `6679bb8` T2.5 → `6c01f4c` T2.6 → `81d1dbc` phase-2 handoff.
  - `cd70485` T3.1 (`M6AcceptanceTests`, 56th suite) → `2f9be4a` POC1 fix (reverted by `073dd0b`) → `c059dc0` T3.2 final commit (`feat(m6): story arc — M6 complete`; README + §2.4 T3.2 tick; no code) → `073dd0b` revert (HEAD before this handoff doc; `src/LlmRpg.Poc1/Commands/CreateCommand.cs` restored to its pre-fix state — POC is reference only, untouched apart from the earlier T1.2 3-line compile-only type qualification for the `Core.Story.ChroniclerArcGenerator` name collision, which remains solely so the solution compiles).
- **README M6 done state (`README.md` at `c059dc0`):** Layout rows updated (Game/Core/Inference/tests, M6 story-arc surface); all suite counts 50 → **56** (incl. `M6AcceptanceTests`); `LLMRPG_ARC` env documented (L390–402 bash block); new "### M6 — story arc (done 2026-12-24)" subsection (L351–405: model/no-model behavior, playable surface, bash block); status line "M6 status: done (2026-12-24) — next milestone: M7, content & polish." (L405).
- **Environment / teardown:** no game processes running at handoff; all smokes/playtest tore down clean (exit 0/0/0; no pkill needed; `:1` never connected — all X tools hardcoded `:9`, grep-verified; real XDG untouched; port 1234 untouched; smoke/playtest evidence lives under `/tmp/opencode` — NOT in the repo).
- **Plan metadata convention:** this handoff write touches NO plan file — one new file only: `docs/handoffs/m6-phase-3-handoff.md`.

## §20 M6 acceptance gate evidence (the sign-off)

**Spec §20 M6 row (plan Appendix A.1; spec `docs/design/game-spec.md` L1052):**

> | **M6** | Story arc: chronicler generation, boss selection, final confrontation, epilogue; campaign continue/old/new | Full campaign playable start → epilogue |

**Acceptance:** the full campaign is playable start → epilogue. Both halves evidenced below.

### (a) Headless sign-off — full-suite green run

`dotnet build llm-rpg.slnx -c Release` → 0 Warning / 0 Error; `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → **`[suite] M6AcceptanceTests … ok`** / **`[runner] 56 suite(s), 0 failure(s). OK`** (exit 0). Suite chain: 55 → **56** at T3.1 (`M6AcceptanceTests` is the 56th suite; reflection-discovered, no `Program.cs` edit); holds 56 through T3.2.

### (b) `M6AcceptanceTests` (`tests/LlmRpg.Core.Tests/M6AcceptanceTests.cs`, new 1174 lines at `cd70485`) — the headless half of the gate

Fixture-driven (scripted fake `IArcCallClient`; no model, no window, no wall clock); five sections:

1. **Chronicler arc generation fixtures:** scripted fake `IArcCallClient` over 3 seeds; N via stream-999 draw; castle ∈ catalog + locked after call 1; final boss ∈ pool + theme aligned + `dg_<theme>_<NN>`; D8 normalization incl. duplicate/invalid quest-id fallbacks, floors clamp/default, D11 non-final boss strip, D7 band/items, D15 advisory tolerance, D14 progress; retry + exhaustion → `ChroniclerGenerationException`.
2. **Visibility + scaling end-to-end:** `CampaignFactory` with fixture chronicler arc → exactly one visible STORY quest, 3 posted side quests trailing, world echo order, `StoryLevel` levels + themes/floors/carved, `QuestOps.IsTravelable` full set = quest 1 story dungeon + side dungeons.
3. **Ending:** `IsDue` fresh false, middle/side negative, final STORY quest completion true after round-trip; `Complete` `"completed"` + repo round-trip preserving fields; `EpilogueWriter` happy + garbage/empty/throw fallbacks both carrying party names + day.
4. **Determinism:** same seed + fixture script two roots → byte-identical `arc.json`/`world.json`; stub regression byte-identical `arc.json`.
5. **Full-lifecycle headless:** create stub → `IsDue` false → final story completion → `IsDue` true → `Complete` → re-read completed persists → pointer resolves + archive readers load + `Complete` idempotent.

### (c) Real-model full-campaign playtest — PASS (the gate's playable half, T3.2 `c059dc0`)

Delegated action subagents (observation-only), Xvfb `:9`, fresh root `/tmp/opencode/m6-playtest`, 64+ captures under `/tmp/opencode/m6-playtest-captures/`; model env `LLMRPG_ARC=chronicler LLMRPG_GPU=99 LLMRPG_VULKAN_DEVICE=Vulkan1`; expected in-process → sidecar 8123 fallback observed.

- **Campaign:** `campaign_02310dcb` name `playtest`, premise `amber plague`, seed `36769227`, castle `royal` (town label `Castle — Royal Castle`); party Rook Ashdown / Thorn Nettleback / Ivy Emberlyn / Tamsin Mirefold.
- **Start → loading:** Beat → loading line "The chronicle is written… the castle takes shape" + dim "on CPU this can take minutes" + progress `Quest 1..5 of 5 written…` → town; 5 raw Chronicler calls → N = 5. Arc ≠ stub (POC1 stub check: castle royal vs stub witch; different ids/titles).
- **Arc sample (5 story + 3 side):** `q_1` "Quest of the First Plague" (`dg_crypt_01`, 2 floors, flags door/monster/chest, reward `crypt_coin_pouch` ×1), `q_2` "Quest of the Second Plague" (`dg_crypt_02`, door/monster/chest, `crypt_coin_pouch`), `q_3` "Quest of the Third Plague" (`dg_crypt_03`, door/monster, `bone_dust`), `q_4` "Quest of the Fourth Plague" (`dg_crypt_04`, door/monster/chest, `tomb_relic`), `q_5` "Quest of the Fifth Plague" (`dg_crypt_05`, door/monster, `tomb_relic`, boss_id `skeleton_warlord`); dungeon-index levels 3/9/15/21/27 (final 27 = `StoryLevel(4)`); side quests The Barkeep's Lost Locket, The Ember Road Courier, Whispers at the Sunlit Inn. **Descriptions formulaic** (e.g. q_1 mentions raw `dg_crypt_01`) — owner accepted for M6 (M7 prompt-polish candidate).
- **M5 surface intact:** Labyrinth list (3 travelable rows, Hollow Bones — crypt 2 floors Lv 3 selected) → `DiveScene` floor 0/2 (23,20) walk step w → Esc back → Esc town → Esc exit 0.
- **Fixture deviation:** all story flags (`door`,`monster`,`chest`) unioned into `world.flags` in the test root (M5 dive/boss loop is M5's gate; this playtest targets the M6 story layer; natural play fires flags via `DiveScene`).
- **Ruler turn-in chain:** Castle `Castle — Royal Castle` → `Ruler — story quests` subview; q_1..q_5 turned in via UI (toasts "Quest complete — …" + "The Ruler has new work."; successor unlock verified; mid-arc Labyrinth list grows to 7 travelable rows incl. final `the Ossuary Warrens — crypt · Lv 27`); with pre-fired fixture flags each next quest required a relaunch/Continue for the load-time `EvaluateQuests` promotion to `ready_to_turn_in` — natural play promotes via `DiveScene`'s per-move `EvaluateQuests` (playtest note, no product defect).
- **Final turn-in → epilogue:** D12 poll flips campaign `completed` → real-model epilogue (`[engine] raw Epilogue call via sidecar llama-server (HTTP)`, ~1916 ms) → `ChronicleScene` overlay: header `playtest — Day 1 · the chronicle ends`; narration (REAL model, not fallback): "The castle gates hush as I gather the remnants. Rook Ashdown, Thorn Nettleback, Ivy Emberlyn, and Tamsin Mirefold stand before us on the day of 1. The campaign 'playtest' closes with solemn duty."; Ruler placeholder frame `Royal Castle — the Ruler`; hint `Enter/Esc: continue`.
- **Post-ending / archive:** Enter → title `Continue — playtest (Day 1) · completed` → Continue → town read-only toast `completed campaign — read-only archive (changes won't be saved)` → Esc exit 0. `campaign.json` status `completed`; all 5 story quests completed; inventory rewards persisted (gold 100, `crypt_coin_pouch` ×2, `bone_dust` ×1, `tomb_relic` ×2); party unchanged. Read-only check (canned relaunch): title `· completed` → Continue → toast → exit 0; all 14 files SHA-256 identical (`m6-playtest-post2.sha256`).
- **New campaign + no-model path:** title still lists completed Playtest; New campaign `fresh` → instant sync stub (no loading scene) + toast `stub arc — no model` → town (Sunken Palace); fresh `campaign_023745e8` active stub 7 story + 3 side; original Playtest campaign 13/13 files hash-identical; exit 0. Forced `LLMRPG_ARC=stub` with model env: fresh root; down model started in-process in background; beat → town rendered at 0.35 s (no loading scene), toast `stub arc — no model`, castle Obsidian Tower; stub arc 5 story + 3 side; exit 0.
- **Other regressions:** `--grid` / `--explore` launches on a POC1 campaign dir both rendered/captured, CPU alive, Esc exit 0, logs clean; `poc1 show` seed 4242 exit 0, POC2 `walk --create --seed 4242` exit 0 (357 steps etc.); headless exit-1 paths (`--root`, `--root "  "`, `--root --scaffold` → exit 1 + stderr messages). **POC1 `create --seed 4242` still fails in `PrintQuestLines`** (pre-existing M4 side-quest arc shape vs story-only `DungeonIds`); per owner directive the POC is reference only and was NOT updated — NOT a regression gate; the fix commit `2f9be4a` was reverted by `073dd0b`.
- **Owner verdicts (2026-12-24, via owner question):** §18/R2 arc-coherence review **PASS** ("accept for M6"); T3.2 playtest evidence **accepted for M6 sign-off**.

#### Playtest parts

- **Part A — chronicler arc + loading:** Beat → loading line/progress → 5 raw Chronicler calls → N = 5 → town; arc ≠ stub (castle royal vs stub witch; different ids/titles); 5 story quests + 3 side quests; levels 3/9/15/21/27; final boss `skeleton_warlord` on `dg_<theme>_<NN>`; M5 surface (Labyrinth → DiveScene → Esc ×3) intact; exit 0.
- **Part B — turn-in chain → epilogue → archive → new campaign/fallback:** Ruler `story quests` subview turn-ins q_1..q_5 with toasts and successor unlocks (mid-arc Labyrinth 7 travelable rows incl. `the Ossuary Warrens — crypt · Lv 27`); final turn-in → D12 completed poll → real-model epilogue (~1916 ms, real narration not fallback) → `ChronicleScene` overlay → Enter → title `· completed` → Continue read-only toast → exit 0; 14 files SHA-256 identical on read-only reload; new campaign `fresh` instant stub + `stub arc — no model` → Sunken Palace (original Playtest campaign hash-identical); forced `LLMRPG_ARC=stub` + model env → town at 0.35 s (no loading scene), Obsidian Tower, stub arc 5+3; `--grid`/`--explore` launches clean; `poc1 show`, POC2, and headless exit-1 regressions pass (`poc1 create` remains the known pre-existing M4 POC-only failure, not a gate).
- **Part C — §18/R2 arc-coherence review:** owner **PASS** ("accept for M6"); formulaic ordinal titles/descriptions with raw dungeon id noted as M7 prompt-polish candidate; T3.2 playtest evidence **accepted for M6 sign-off**.

### (d) Model-optional note

M6 ships a live-model path (Chronicler + epilogue) WITH a deterministic no-model fallback: `LLMRPG_BACKEND=canned`, `LLMRPG_ARC=stub`, or no resolvable model → instant stub arc + toast (`stub arc — no model`), and epilogue failure never blocks completion (D4). The T3.2 playtest evidenced both the live-model chronicler/epilogue path and the canned/stub fallback + read-only archive paths.

## What phase 3 shipped

### T3.1 `cd70485` — M6 acceptance suite (the §20 gate's headless half) — suite 55 → **56**

- **Files (1 + plan tick):** `tests/LlmRpg.Core.Tests/M6AcceptanceTests.cs` (new, 1174 lines — the **56th** suite; reflection-discovered, no `Program.cs`/Core edits); `docs/plans/m6.md` T3.1 tick. No Core/source files modified.
- **Content:** the five sections summarized above (§(b)).
- **Gates:** build 0 Warning / 0 Error; `[runner] 56 suite(s), 0 failure(s). OK` incl. `[suite] M6AcceptanceTests … ok`.

### T3.2 `c059dc0` (+ `073dd0b` POC1 revert) — full-campaign playtest PASS + README + M6 sign-off — suite HOLDS **56**

- **POC1 `PrintQuestLines` (owner directive 2026-12-24 — "Don't update the poc. The poc is for reference and does not need updating. You should be integrating the learnings from the poc into the main application."):** the T3.2 regression runner surfaced a pre-existing M4 limitation — `poc1 create` crashed in `PrintQuestLines` indexing `dungeons[k]` past N story dungeons because M4 appends 3 side quests to `arc.Quests`. A fix (`2f9be4a`) was committed, then **reverted by `073dd0b`** (`revert(m6): leave POC1 untouched — POC is reference only (owner directive)`): `src/LlmRpg.Poc1/Commands/CreateCommand.cs` is restored to its pre-fix state. POC1 is reference-only and untouched (apart from the earlier T1.2 3-line compile-only type qualification for the `Core.Story.ChroniclerArcGenerator` name collision, which remains solely so the solution compiles). **Consequence:** `poc1 create --seed 4242` still fails in `PrintQuestLines` (pre-existing M4 side-quest arc shape vs story-only `DungeonIds`; reference POC not updated; **NOT a regression gate**). `poc1 show`, `poc2 walk --create --seed 4242`, `--grid`/`--explore` launches, headless exit-1 paths and the 56-suite / 0W-0E gate all pass. Main-app integration (Core Chronicler/generator/epilogue/completion + Game adapter/loading/title/epilogue) carries the learnings.
- **`c059dc0` final commit (README + §2.4 T3.2 tick; no code):** Layout rows updated (Game/Core/Inference/tests, M6 story-arc surface); all suite counts 50 → **56** incl. `M6AcceptanceTests`; `LLMRPG_ARC` env documented; new "### M6 — story arc (done 2026-12-24)" subsection (model/no-model behavior, game surface, bash block); "M6 status: done (2026-12-24) — next milestone: M7, content & polish." (L405).
- **Playtest:** Part A (chronicler arc + loading), Part B (Ruler turn-in chain → epilogue → archive read-only → new campaign/no-model/stub/grid/explore/regressions), Part C (owner §18/R2 arc-coherence review + evidence acceptance) — ALL recorded in §(c).
- **Gates:** build 0 Warning / 0 Error; `[runner] 56 suite(s), 0 failure(s). OK` (holds 56).

## Milestone summary — what M6 shipped across all phases

Detail authority: the phase handoffs (`m6-phase-1-handoff.md`, `m6-phase-2-handoff.md`) + commit bodies; this is the roll-up.

- **Phase 1 — Core chronicler + ending domain (`62f16bb`; suite 50 → 55):**
  - `ChroniclerPrompts` (T1.1 `db88e76`, 51st suite; system prompts + `Call1Context`/`QuestContext`/`EpilogueContext`).
  - `IArcCallClient` seam + `ChroniclerArcGenerator` (T1.2 `98c2d1f`, 52nd; stream-999 N draw, per-call seeds, retry/exhaustion, D8 normalization, D7 band/items, D10 final-boss alignment, D15 advisory ignore).
  - `EpilogueWriter` (T1.3 `59f5f0c`, 53rd; never throws, single `display_dialog` else deterministic fallback).
  - `CampaignCompletion` + `IsDue` final-story fix `8322f8d` (T1.4 `96b09b2`, 54th; final `Kind=="story"` quest, not `arc.Quests[^1]`).
  - `ArcLifecycleTests` (T1.5 `62f16bb`, 55th; visibility + scaling + completion integration + determinism).
- **Phase 2 — Game wiring (`6c01f4c`; suite holds 55):**
  - `ChroniclerCallAdapter` + `RaonDialogueEngine.RequestRawAsync` (T2.1 `0d1372f`; raw chronicler/epilogue branch, schema override, 512-token cap, seed passthrough, off-render-thread contract).
  - `TownGame` plumbing `TryLoadCampaign`/`ReturnToTitle`/Autosave guard (T2.2 `2406e31`).
  - `CampaignLoadingScene` (T2.3 `07e6c3f`; §5.1 line, per-quest progress, dim CPU note, stub fallback on no-model/failure).
  - Chronicler real-model prompt/context/parser fix (`c608a14`, cross-phase; `Call1Context` extended, `ChroniclerSchemaOverride`, tolerant `NormalizeCatalogId`; 4/4 seeds valid arcs).
  - `RaonRuntimeConfig` `LLMRPG_ARC` + `TitleScene` routing/archive markers + `TownScene` `initialToast` (T2.4 `052c77d`).
  - `ChronicleScene` overlay (T2.5 `6679bb8`; header, wrapped narration, Ruler placeholder frame, Enter/Esc → title).
  - `TownGame` epilogue orchestration (T2.6 `6c01f4c`; D12 trigger poll, background task, `completed` write, overlay push, autosave freeze).
  - Xvfb `:9` smoke matrix A/B/C/D + real-model loading smoke + epilogue smoke + 4/4 seeds real-model diagnostic.
- **Phase 3 — acceptance + sign-off (this doc; suite 55 → 56):** `M6AcceptanceTests` (T3.1 `cd70485` — the 56th suite, §20 headless gate); delegated real-model full-campaign playtest PASS + no-model/stub/grid/explore/regressions + README M6 section + plan tick + M6 done status (`c059dc0`); POC1 fix `2f9be4a` reverted by `073dd0b` per owner directive (POC reference-only); owner R2 PASS; this milestone sign-off.

## Deviations from the plan (cumulative pointer)

- **Phase 3 deviations:** **owner directive 2026-12-24 — POC1 is reference-only and must not be updated** (learnings are integrated into the main application): the POC1 `PrintQuestLines` fix (`2f9be4a`) was reverted by `073dd0b`; `poc1 create --seed 4242` still fails in `PrintQuestLines` (pre-existing M4 side-quest arc shape vs story-only `DungeonIds`; reference POC not updated; **NOT a regression gate**); `poc1 show`, `poc2 walk --create --seed 4242`, `--grid`/`--explore` launches, headless exit-1 paths and the 56-suite/0W-0E gate all pass; playtest fixture-accelerated story flags (all `door`/`monster`/`chest` unioned into `world.flags`) + relaunch-per-turn-in with pre-fired flags (natural play promotes via `DiveScene`'s per-move `EvaluateQuests`; recorded as playtest note, no product defect); M5 dive/boss mechanics not replayed across the whole arc (M5 gate); delegated `:9` playtest accepted by owner (owner did not use `:1`); README updated 50→56 and actual date; plan stale suite counts/"42nd" not edited beyond ticks; owner R2 PASS with formulaic wording (ordinal titles/descriptions with raw dungeon id) noted as M7 prompt-polish candidate. **No plan header edit.**
- **Cumulative deviation record (authority = each phase handoff + commit bodies):**
  - **Phase 1 (`m6-phase-1-handoff.md`):** **8 items** — (1) T1.2 type qualification in POC1 `CreateCommand.cs`; (2) in-generator chronicler parse because shipped `ActionValidator` is dialog-only; (3) floors clamp-vs-default adjudication per D8; (4) `EpilogueWriter` guarded castle lookup (no throw, D9); (5) `Complete(null)` → null defensively; (6) `IsDue` final-story selection fix (`8322f8d`); (7) T1.5 card wording reconciled to shipped M4 arc shape (one visible STORY quest; side quests travelable); (8) stale-plan corrections applied in dispatch (baseline 50, `--scaffold` retired, etc.).
  - **Phase 2 (`m6-phase-2-handoff.md`):** **7 items** — (1) `RequestRawAsync` raw branch instead of `RaonActionEngine` (dialog-only validator; ActionGoldens §6 pinned); (2) `TownState.Arc` already existed — no duplicate field; (3) sanctioned `TownScene.initialToast` edit; (4) `c608a14` real-model prompt/context/parser fix; (5) T2.5 guarded `ById` + null-arg hardening; (6) T2.6 render-thread snapshot + `NoModelArcClient` D9 fallback + `WriteCampaignMeta` try/catch; (7) environment findings (`xsend.py` absent → `xhold.py`; in-process native lib second-engine → sidecar 8123 fallback — a machine without the sidecar binary would degrade chronicler to stub even with a model, M7/inference follow-up; sidecar `common_fit_params` non-fatal Vulkan warning; POC1 `PrintQuestLines` bug).
  - **Phase 3 (this doc):** owner directive — POC1 reference-only, `2f9be4a` fix reverted by `073dd0b` (`poc1 create` still fails in `PrintQuestLines`, pre-existing M4, not a gate); fixture-accelerated story flags + relaunch-per-turn-in; M5 dive/boss not replayed across the arc; delegated `:9` playtest accepted; README 50→56 + actual date; stale plan counts not edited; owner R2 PASS with formulaic-wording note.
  - All kept, none papered over.
- **Closed during the milestone:** Phase 0 decisions D1–D15 confirmed; T1.1–T1.5 core chronicler + ending domain; T2.1–T2.6 Game wiring + real-model fix; T3.1 acceptance suite; T3.2 full-campaign playtest + README + sign-off; owner §18/R2 arc-coherence PASS.

## New API surface / carried contracts (M6 final)

Compact index — complete signatures live in the phase handoffs' "New API surface" sections (`m6-phase-1-handoff.md` for T1.1–T1.5; `m6-phase-2-handoff.md` for T2.1–T2.6). **Phase 3 added NO production APIs and NO POC changes** (the temporary POC1 fix was reverted by `073dd0b`; POC is reference-only).

```csharp
// Core/Story/ChroniclerPrompts.cs (T1.1, c608a14): ChroniclerSystemPrompt, EpilogueSystemPrompt,
//   Call1Context(name, premise, arcLength, castleCatalogLines, themeLines, targetLevel, rewardBand) [extended],
//   QuestContext(...), EpilogueContext(...), ChroniclerSchemaOverride (appended by adapter, chronicler only)
// Core/Story/ArcCallClient.cs (T1.2): ArcCallRequest(Mode, SystemPrompt, Context, Seed); IArcCallClient.Request
// Core/Story/ChroniclerArcGenerator.cs (T1.2, c608a14): ctor(IArcCallClient, Action<string>? progress);
//   Generate(ArcRequest); ChroniclerGenerationException(QuestIndex, Attempts, reason);
//   NormalizeCatalogId tolerant strip; D5 stream-999 N draw; D6 seeds/MaxAttempts=3; D7/D8/D10/D15
// Core/Story/EpilogueWriter.cs (T1.3): EpilogueInput(Seed, CampaignName, CastleVariantId, PartyNames,
//   Day, FinalBossName, QuestTitles); Write(client, input) — never throws, single display_dialog else fallback
// Core/Story/CampaignCompletion.cs (T1.4 + 8322f8d): CompletedStatus="completed"; StoryKind="story";
//   IsDue(world, arc) (final Kind=="story" quest Status=="completed"); Complete(meta) pure copy
// Inference/RaonDialogueEngine.cs (T2.1): RequestRawAsync(RaonMode, systemPrompt, userContext, RaonTurnOptions, ct)
// Game/ChroniclerCallAdapter.cs (T2.1): : IArcCallClient, IDisposable; StartAsync, ModelAvailable, Request, Dispose
// Game/RaonRuntimeConfig.cs (T2.4): internal ArcMode {Auto, Chronicler, Stub}; ResolveArcMode();
//   IsCannedBackend; Build(bool rosterLoaded)
// Game/TownGame.cs (T2.2/T2.6): TryLoadCampaign(campaignId, out error); ReturnToTitle();
//   Autosave() no-op when _epilogueRunning || Meta.Status == "completed"; private epilogue orchestration
// Game/Scenes/CampaignLoadingScene.cs (T2.3): ctor(host, name, premise, onError); ExitRequested => false
// Game/Scenes/ChronicleScene.cs (T2.5): ctor(host, narration, campaignName, day, castleVariantId);
//   ExitRequested => false
// Game/Scenes/TownScene.cs (T2.4): ctor(host, string? initialToast = null)
// Game/Scenes/TitleScene.cs (T2.4): "Continue — {name} (Day {day})" + " · completed"; load-old + " · read-only";
//   ReadOnlyToastText; StubToastText "stub arc — no model"; PushTown(string? initialToast = null)
// Tests: M6AcceptanceTests (56th suite; 5 sections; fixture chronicler arc; seed-script determinism)
```

**Carried arc-shape fact:** `arc.Quests` = N story quests (`Kind="story"`, q1 visible/active, 2..N hidden) followed by **3 posted side quests** (`Kind="side"`, `Visible=true`, `Status="hidden"`); `world.Quests` echoes the same order. **Final story quest = last `Kind=="story"` — NEVER use `arc.Quests[^1]` for story-final logic.** `CampaignFactory` writes `story/arc.json`, `world.json`, etc. `QuestOps.IsTravelable` is the D8 rule.
**Carried README/docs facts:** **56 suites**; M6 done & signed off 2026-12-24; `LLMRPG_ARC=auto|chronicler|stub`; `LLMRPG_GPU=99 LLMRPG_VULKAN_DEVICE=Vulkan1` dev pairing; sidecar 8123 fallback.

## Follow-ups / future-work candidates still open

- **Carried M5 cosmetic observations (8; M7 queue):** chests HUD segment never visible at 1024×600 (drop order); stale "MonsterMarker — … combat TBD — simulate victory" toast copy; journal 2-line overlap; duplicate identical `RandomEncounter` toasts stacking to the 3-toast cap; saturated exit-tile placeholder color (solid lime); same-step event collisions (stacked toasts); natural TPK from accumulated flee-failure damage at interval 4 (tuning look); locked door `D` not unlockable from `DiveScene` UI (expected design).
- **Earlier carried candidates (from M4 / M3):** raw giver `npc_id` rendering in journal kind detail + tavern board row detail; `MenuList` width-budget trade; per-NPC giver for dialog `add_quest`; copy-fix strings (no-travelable failure message text); quest-motif bleed (every NPC repeats quest phrasing); M3 carryovers (stale `RaonDialogueEngine.cs` comments, `AskAsync` turn-2 staleness, sidecar payload `seed` honoring, optional model-backed dialog quest-action observation).
- **New M6 observations for M7:** chronicler prompt wording — formulaic ordinal titles/descriptions (e.g. "Quest of the First Plague", q_1 description mentions raw `dg_crypt_01`) — owner accepted for M6, M7 prompt-polish candidate; second-engine in-process double-load → sidecar 8123 fallback limitation (a machine without the sidecar binary would degrade chronicler to stub even with a model) — M7/inference follow-up; Ruler turn-in UX with pre-fired flags only fixture (natural play promotes via `DiveScene`, no product defect). POC1 reference-only per owner directive: `2f9be4a` fix reverted by `073dd0b`; `poc1 create` still fails in `PrintQuestLines` (pre-existing M4 side-quest arc shape vs story-only `DungeonIds`; reference POC not updated; NOT a regression gate).
- **M7 scope pointers (`docs/plans/m7.md` header/summary; spec §20 M7 row "Content & polish: 3 theme packs, portrait set, balance pass, latency tuning, CPU fallback path | Ship-candidate playtest"):** asset manifest + Core loader/validator + Game plain-file loader with placeholder degradation; 3 v1 theme packs (tileset/ambience/music/decor, species→art-key map, item pools/name fragments); 9 v1 bosses (composition/minions, resistance overrides, loot, art key); portrait set (town NPCs, castle occupants, race×class paths, `display_dialog` portrait slot); 4 v1 castle variant packs; town fixed theme (Valoria backdrop + 8 location arts + identity line); balance pass (prices, drops vs curve, stat bands, TP economy, encounter rates + `BalanceTests`); latency tuning + CPU fallback (dialog ≤600-token cap enforcement, warmup, sampling/caps, sidecar/in-process/canned verification); license/attribution NOTICE; polish queue (incl. M3–M6 observations); ship-candidate playtest + README notes; **affix system T4.4 full §15.9 (12-affix table, seeded roll, theme weighting, effects, bonus loot, presentation — D10 M5 deferral)**; `--explore`/`--grid` deprecation (D13); read-only op-level mutation refusal (D13 deferred); theme/portrait/castle/Ruler art; typewriter chronicle optional polish; reward band tuning; settings UI (env config only). **None of these gates M7.**

## What M7 builds on (handoff to M7)

**M7 = content & polish** per `docs/plans/m7.md` (spec §20 M7 row: "Content & polish: 3 theme packs, portrait set, balance pass, latency tuning, CPU fallback path | Ship-candidate playtest"; plan decisions D1–D11). Its scope: asset manifest + loader, 3 v1 theme packs, 9 v1 bosses (composition/loot/art), portrait set, 4 v1 castle packs, town fixed theme, balance pass, latency tuning + CPU fallback path, NOTICE, polish queue, ship-candidate playtest.

- **M6 → M7 interfaces M7 consumes:**
  - **Story/ending domain (complete):** `ChroniclerPrompts`/`ChroniclerArcGenerator`/`EpilogueWriter`/`CampaignCompletion`; `LLMRPG_ARC` routing; `CampaignLoadingScene`/`ChronicleScene`; `TownGame.TryLoadCampaign`/`ReturnToTitle`/epilogue orchestration; `TitleScene` archive markers; `TownScene.initialToast`.
  - **Chronicler prompt polish:** formulaic ordinal titles/descriptions with raw dungeon id are the named M7 prompt-polish candidate (owner accepted for M6).
  - **Inference fallback limitation:** fresh chronicler/epilogue tasks fall back to sidecar 8123 because a second in-process native engine double-load fails; a machine without the sidecar binary would degrade chronicler to stub even with a model — M7/inference follow-up (latency/CPU fallback card).
  - **Art placeholders:** `ChronicleScene` Ruler frame is a placeholder for M7 portrait/art work; theme/castle/portrait art all M7.
  - **Carried cosmetic + earlier follow-ups:** M5 8 observations + M4/M3 items (above) feed M7's polish queue (D10).
  - **Affix placement:** M5 D10 deferred the full §15.9 affix system to M7 (`m7.md` T4.4).
  - **Read-only archive:** host-level guard only (D13); op-level mutation refusal deferred to M7.
  - **Role fact + conventions carried into M7:** orchestrator delegates every action; subagents never commit (UNKNOWN-WRITER pre-flight); sequential card dispatch; handoff after each phase; suite-count baseline re-verified at M7 start (**56**; M7's header 36 is stale). M7 §2.1 rule 0 reconciliation at kickoff (M3–M6 final handoffs + combat.md status, real shipped file names, D6 vs M5 D10, roster size, observation collection → `m7-phase-0-handoff.md`).

## Environment notes (carried)

- **Model env:** `LLMRPG_BACKEND=auto|inprocess|sidecar|canned`; `LLMRPG_ARC=auto|chronicler|stub` (D3); `LLMRPG_GPU=99 LLMRPG_VULKAN_DEVICE=Vulkan1` dev pairing; CPU chronicler runs can take minutes behind the loading screen; 512-token cap includes the think block; `LLMRPG_THREADS` default 8; sidecar port **8123** (port **1234 off-limits** — owner's llama-swap service).
- **Window/smoke protocol:** Xvfb **`:9` only — never `:1`** (`xhold.py <winid> focus <keys…>` is the working input helper; `xsend.py` absent; `xcap.py` for captures); fresh roots `/tmp/opencode/m6-<card>`; **never `~/.local/share/llm-rpg`**; `pkill -x LlmRpg.Game`, never `-f`; `set -o pipefail`; never `--noBuild`; settle 8–12 s; no window by card authors.
- **UNKNOWN-WRITER caution (carried):** re-check `git log --oneline -3` + `git status --porcelain` against the expected chain before EVERY commit. `.pi/` + `agent.md` are gitignored harness artifacts — leave alone. Real XDG untouched; smoke/playtest evidence under `/tmp/opencode` (not repo).

## Checklist status / next step

- `docs/plans/m6.md` §2.4: **T1.1–T3.2 ALL `[x]`** (no `- [ ]` remains; no plan-header edit).
- **M6 (story arc) is COMPLETE and signed off (2026-12-24)** — headless green run `[runner] 56 suite(s), 0 failure(s). OK` + `M6AcceptanceTests` (56th suite) + delegated real-model full-campaign playtest PASS (start → epilogue) + owner §18/R2 arc-coherence PASS.
- **Next: M7 (content & polish)** per `docs/plans/m7.md` (background: 3 theme packs, portrait set, balance pass, latency tuning, CPU fallback path). Start from M7's own rules: (1) re-verify baseline against this handoff (`git log --oneline -5`, clean tree, build 0W/0E, **56 suites** green — M7's header 36 is stale); (2) confirm M7 decisions D1–D11; (3) M7 §2.1 rule 0 reconciliation at kickoff (read M3–M6 final handoffs + `docs/design/combat.md` status, substitute real shipped file names, confirm D6 vs M5 D10, roster size for ≥12 NPC portrait slots, collect M3–M6 observations into the polish queue → record in `m7-phase-0-handoff.md`). All M6 follow-ups are recorded above (M7 queue); none gates M7.
