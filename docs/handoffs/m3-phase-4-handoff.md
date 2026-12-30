# M3 handoff — Phase 4 complete (M3 DONE — LLM NPC dialogue shipped; acceptance suite + live gate + model-ON playtest sign-off; M4 next)

**Date:** 2026-12-24 · **Handed off after:** Phase 4 (T4.1–T4.2) · **Commit:** `c214c35`
**Plan:** `docs/plans/m3.md` (§2 delegation rules, §2.4 tracking checklist, §4 decisions D1–D15, §6 task cards — T4.1/T4.2 at ~L554–576). Phase 4 ran in order T4.1 → T4.2 per the §2 phase table; this doc closes the M3 milestone.

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules", ~L456–465):** the orchestrator session performed NO actions itself — every action (builds, test/gate runs, game launches, key injection, captures, process kills, file edits, commits, doc writes) was delegated to subagents with exact instructions; the orchestrator's own work was reviewing reports, adjudicating, and composing the next delegation. This covers ALL of phase 4 and the M3 close-out: the builds, the suite/harness/gate runs, both live golden runs, the model-ON playtest on Xvfb `:9` (launches, injection, captures, teardown kills), every commit in the chain below, and every doc write. The "window runs are orchestrator-only" rule means: window runs are delegated to an action subagent on the orchestrator's instruction — the orchestrator session itself never launches a window.

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **40 suites, 0 failures** (suite progression 39 → 40; `M3AcceptanceTests` is the 40th — §2.3's progression ends here).
- Post-teardown gates, ALL exit 0: `[runner] 40 suite(s), 0 failure(s). OK`; `[harness] OK` (canned); `[action-goldens] 7 section(s), 0 failure(s). OK` (live section SKIPPED in the gate run — the live measurement is recorded below from the two T4.2 runs).
- Commits (M3 phase-4 chain, newest first): `c214c35` (`feat(m3): LLM dialog — M3 complete` — README) → `a48c3da` (`fix(m3): wire sidecar reasoning budget (64) into the game path`) → `f48dc9d` (T4.1 checkpoint — M3 acceptance suite; the headless sign-off tail is recorded in the commit body) → `29b8468` (phase-3 handoff) → `0e36f62` (T3.5) → `6201907` (T3.4) → `43c20cc` (phase-3 SESSION handoff) → `691fb81` (T3.3) → … Working tree clean on `main` at handoff (this handoff doc + the §2.4 T4.1/T4.2 ticks committed on their own right after — plan rule 4).
- §2.4 tracking checklist: T1.1–T3.5 were ticked across the phase commits; **T4.1 / T4.2 were ticked at handoff** (the phase-4 commits shipped the cards but left the boxes — ticked here in the same house style as T3.1–T3.5, riding this handoff's commit).
- **M3 IS COMPLETE — DONE 2026-12-24.** Both §20 gate halves closed: the headless half by `M3AcceptanceTests` (40-suite green; the tail is recorded in `f48dc9d`'s commit body) and the playable/live half by the T4.2 runs below (live golden **0.0% invalid-after-repair** < 5%; model-ON playtest 13/13 turns live, zero burns). **Next milestone: M4 (quests & flags)** per `docs/plans/m4.md`.
- No game processes running at handoff; teardown verified clean (game + sidecar gone, port 8123 free, the owner's port-1234 llama-swap service untouched). Xvfb `:9` still up.
- `agent.md` (gitignored — deliberately NOT committed) is the operational reference; its **"Operating rules"** section (~L444–465) is authoritative — including the orchestrator-delegation rule quoted above, which must be carried into every future phase/milestone handoff.

## What phase 4 shipped

### T4.1 — M3 acceptance suite (`f48dc9d`) — the 40th suite

- `tests/LlmRpg.Core.Tests/M3AcceptanceTests.cs` (new, **945 lines**) — the four card sections over the seeded `CampaignFactory` fixture on Guid-named temp roots: **action-protocol loop** (D1's mixed-array rule + the M4-milestone rejections — the M4-reason strings matched against `src/LlmRpg.Core/Actions/ActionExecutor.cs`), **real-state semantics** (the R6 hallucination corpus vs the fixture's real dungeon/quest/flag/theme/item sets — the "hints reference real dungeon state" guarantee on the validation side), **dialog-memory loop** (§13.5 rolling + quest-scoped excerpts, repo round-trip, reload continuation), **determinism + purity**.
- **The green run IS the M3 headless sign-off evidence** (the card's Verify clause) — the output tail is recorded in the `f48dc9d` commit body: `[suite] M3AcceptanceTests … ok` / `[runner] 40 suite(s), 0 failure(s). OK`. Suite count 39 → **40**.

### T4.2 — regressions + live golden runs + model-ON playtest + sign-off (`a48c3da` addendum, `c214c35` README)

- **Regressions (all green):** `--actions` → 7 sections OK (live section SKIPPED — no model in the gate run); `poc1` create/show exit 0; `poc2` walk exit 0; `--scaffold` exit 1 (the retired message); `--grid` / `--explore` launch on `:9`.
- **Live golden runs** — both recorded below (unconfigured reproduction + the gate-closed 0.0% measurement).
- **Model-ON playtest (run 4)** — 13/13 turns live, zero burns, Warden hint matches the real seeded dungeon, farewell closes (checklist below).
- **Wiring addendum (`a48c3da`):** the in-game sidecar path never passed the think-block cap; the fix wires `SidecarReasoningBudget = 64` into the game path (the burn that motivated it + the audit verdict are recorded below).
- **README (`c214c35`):** new "### M3 — LLM NPC dialogue (done 2026-12-24)" subsection + status line (M3 status: done 2026-12-24 — next milestone: M4, quests & flags), Layout rows (Game/Inference/Core/tests), suite count 36→40 (4 places), `--scaffold` retired note.
- **Sign-off:** M3 complete recorded in this doc + the `c214c35` commit; the §2.4 checklist is now fully ticked (T1.1–T4.2).

## §20 live measurement — recorded 2026-12-24 (T4.2, BOTH runs)

Same 50-turn budget (10 NPCs × 5 topics), same model/binaries, sidecar + Vulkan1.

### Run 2 — WITHOUT `--reasoning-budget` (unconfigured) → 34.0% invalid-after-repair

- **34.0% invalid-after-repair** (parse-fail 2, validation-fail 0, no-text 15) — an **exact reproduction of the phase-2 "Run 2"** measurement (`m3-phase-2-handoff.md` L42–44): the unconfigured sidecar reproduces the reasoning-burn failure mode bit-for-bit. Artifact: `/tmp/opencode/t42-live-run2.log`.
- This is the baseline that proves the burn mechanism is CONFIG, not regression — which is what the game path must carry (→ the `a48c3da` wiring addendum below).

### Run 3 — WITH `--reasoning-budget 64` (the §20 gate-CLOSED T2.9 config, commit `782b079`) → 0.0%, exit 0

- **0.0% invalid-after-repair, exit 0** — the §20 gate (<5%) closed on the re-measure. Think-on evidence: the server init line "chat template supports preserving reasoning, it is enabled by default". Artifact: `/tmp/opencode/t42-live-run3.log`.
- Gate-closed command (verbatim): `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions --mode sidecar --server ~/.local/share/llm-rpg/raon-native/linux-x64/llama-server --gpu --device Vulkan1 --reasoning-budget 64`

## Model-ON playtest (run 4) — the §20 gate's other half

Root `/tmp/opencode/m3-playtest4`, sidecar + Vulkan1, budget wired (the `a48c3da` build); log `/tmp/opencode/t42-play4-game.log`; captures `/tmp/opencode/t42p4-*`. Run via the Xvfb `:9` deterministic harness (injection + capture — the phase-3 verdict channel).

1. **13/13 turns LIVE, zero burns** — no `empty reply — canned fallback` lines in the log. Turn map: Barkeep (Greet, Rumors, Request work, free text) → Drunkard (Greet) → Veteran (Greet) → Innkeeper (Greet) → Inn patron (Greet) → Warden (Greet + Ask-about-current-dungeon) → Guildmaster (Greet) → Priest (Greet) → Barkeep (Farewell). Latencies ~650–2900 ms.
2. **Warden hint MATCHES the real seeded dungeon (D13's gate half, visually):** `dg_crypt_01`, crypt theme, `holy_dark` ElementalHook (ThemeCatalog: Crypt → holy_dark), beacon flag `kindled_crypt_beacon`, quest "Ossuary of the Forgotten Crypts", 3 floors / level 3. No contradictions with the seeded state.
3. **Farewell CLOSES mechanically** — a single Enter returns to the location scene, the topic menu is skipped. **Content caveat:** the farewell reply repeated the quest pitch ("Your quest awaits: carve a way through the Ossuary…") rather than a farewell line — recorded as an observation (quest-motif bleed, below), not a gate failure.
4. **Schema-repair retries ×2** (Drunkard/Pell, Inn patron/Tam): "new_dungeon must be absent when dungeon is not 'new'" → repair accepted (seed bump 1234→1235). Both recovered — the §13.7 repair chain live-proven in-game. These are the ONLY 2 `error|exception|fail` matches in the log.
5. **Quest-motif bleed (observation, not a gate failure):** once the story quest was active, every NPC — even on Greet/Farewell — repeated the "carve a way through the (Forgotten Crypts/Ossuary)" phrasing; turns 3, 4, 13 returned byte-identical replies. Suggests quest context dominates persona tone; farewell semantics ignored in content. → prompt-tuning candidate for M4+.
6. **Harness artifacts (NOT game bugs):** topic-menu selection persists across turns; the dialog is exactly 1 Esc deep; location scenes reset selection to row 0 on entry; the typewriter needs ≥5–6 s before a clean capture.
7. **Teardown clean:** game + sidecar gone, port 8123 free, the owner's port-1234 llama-swap service untouched.

## The burns that motivated the wiring addendum (instance 1)

Pre-wiring instance 1 (root `/tmp/opencode/m3-playtest`): 2× `[actions] 'Gorm': empty reply — canned fallback.` (`/tmp/opencode/t42-play-game.log:21,30`), then the sidecar segfaulted (exit 139). This in-game burn is exactly what the wiring fix addresses — §13.1's thinking-ON plus an unclosed `</think>` made ThinkStripper emit nothing → an empty reply → the per-turn canned fallback.

## Wiring addendum — `a48c3da` (sidecar reasoning budget in the game path)

- `src/LlmRpg.Game/RaonRuntimeConfig.cs:49`: `private const int SidecarReasoningBudget = 64;` — consumed in `Build` at `:79` (`ReasoningBudget = SidecarReasoningBudget,`).
- **Read-only research audit verdict (2026-12-24): correct as-is, no fix needed.** Sidecar-only — `SidecarRaonBackend.cs:123-131` (the `is int >= 0` gate appends `--reasoning-budget N` + `--reasoning-budget-message`); the in-process (`InProcessRaonBackend`) and canned (`RaonBackendMode.CannedOnly`) paths provably ignore the value. Sole game-path call site: `TownGame.cs:258` (`RaonRuntimeConfig.Build`).
- Post-wiring, the in-game sidecar served 13/13 live turns with zero burns (run 4 above).

## Fork flag support — the vendored server accepts the budget flags

The vendored `llama-server` accepts `--reasoning-budget` / `--reasoning-budget-message` — empirical: the live sidecar's `/proc/<pid>/cmdline` carried both flags; `docs/handoffs/m3-phase-2-handoff.md:81` confirms via `--help`.

## Forensics — the misaimed-keys incident (resolved; no repo/save damage)

- **What happened:** a misaimed key batch targeted window `0x3a7`, which is the **Xvfb `:9` ROOT window** (stable since Dec 22 09:18), NOT a game window — XSendEvent keys sent to the root reach no MonoGame child window. **The misaimed keys hit NO live game.**
- **The dirty forge state** (Gold 40, 3× training_sword) was in **`/tmp/opencode/m3-playtest2`** (instance 2's throwaway root), written by a **correctly-aimed** batch while that instance was already in the Forge (after its title→town→forge flow). It is a disposable `/tmp/opencode` root, NOT a real save dir. **No real-user state touched.**
- **Safe window-id recipe (record this — supersedes the generic grep):** `DISPLAY=:9 xwininfo -root -tree | grep -i llm | head -1 | grep -o '0x[0-9a-f]*' | head -1` — resolve the game window BY NAME, then parse the id from that line only. The generic `xwininfo | grep -o '0x[0-9a-f]*' | head -1` grabs the root-window header id and is unsafe.
- **Residual uncertainty:** the injection commands themselves are not recorded under `/tmp/opencode` (they live in the session transcript); file mtimes only bound them.

## Dialog-memory persistence (T2.7 hook) — confirmed in-game

- The game path persists DialogMemory per successful turn: `src/LlmRpg.Game/Scenes/DialogScene.cs:787` (`ReadDialog` on entry), `:873` (`SetDialogContext` → the `WriteDialog` hook, on the worker thread), `src/LlmRpg.Inference/RaonDialogueEngine.cs:483-486` (`PersistSuccessfulTurn` gated on `!UsedCannedFallback` — a canned/fallback turn persists NOTHING).
- The run-4 root has `dialog/barkeep.json` with model-generated (non-canned) persisted turns; the run-4 log shows 14 `dialog persisted` lines and zero empty-reply lines.

## Deviations / observations from the plan (record)

1. **T4.2 playtest channel:** the card's playtest item named `DISPLAY=:1` + owner eyes; the run went through the deterministic Xvfb `:9` harness (injection + `t42p4-*` captures) — the same equivalent-pixel-channel precedent as the phase-3 verdicts.
2. **§2.4 ticks landed at handoff, not on the phase commits:** the phase-4 commits shipped T4.1/T4.2 but left the boxes unticked; they are ticked here (house style, identical to the T3.1–T3.5 ticks) riding this handoff's commit.
3. **Harness artifacts (not game bugs):** topic-menu selection persists across turns; the dialog is exactly 1 Esc deep; location scenes reset selection to row 0 on entry; the typewriter needs ≥5–6 s before a clean capture.
4. **Quest-motif bleed + farewell content (observations, not gate failures):** once the story quest was active, every NPC — even on Greet/Farewell — repeated the "carve a way through the (Forgotten Crypts/Ossuary)" phrasing (turns 3, 4, 13 byte-identical); the farewell reply repeated the quest pitch instead of a farewell line. Prompt-tuning candidates for M4+.
5. **Misaimed-keys incident** (forensics section above) — no damage; the safe window-id recipe is recorded there.
6. **Schema-repair retries ×2** (Drunkard/Pell, Inn patron/Tam) — recovered by the engine's seed-bump repair; the only log error matches.

## Follow-ups routed (not fixed here)

- **Drink-staleness (DD-T34-6) — STILL OPEN (the cache half).** Carried from the phase-3 handoff: `TavernScene`'s cached `_inventory` is the Drink op's input; after a LIVE-model dialog turn mutating Inventory (give_item/take_item), a later Drink writes the stale cache back over `TownState`, silently losing the turn's gold/item change. Canned mode never hits it. The Esc/resync half is fixed (`_resumeResync`); the cache half is not. → M4.
- **In-process think-cap DEFERRED (T2.10; owner decision 2026-12-23: DEFER).** The sidecar path is production-proven (0.0% invalid-after-repair); the in-process residual (reasoning burns) stays deferred.
- **Phase-2 carryovers** (per `m3-phase-3-handoff.md`): stale `RaonDialogueEngine.cs` comments (L272–274, L572–574); `AskAsync` turn-2 staleness; sidecar payload `seed` honoring.
- **Quest-motif bleed** as a prompt-tuning candidate (quest context vs persona tone; farewell semantics) — M4+.

## Fixture facts

- Playtest roots (all temp under `/tmp/opencode`, never the real XDG dir): `m3-playtest` (instance 1 — pre-wiring; the Gorm burns at log :21/:30 + the sidecar segfault exit 139), `m3-playtest2` (instance 2 — the correctly-aimed batch's dirty Forge state, Gold 40 + 3× training_sword; throwaway root), `m3-playtest4` (run 4 — the sign-off run; 13 turns; `dialog/barkeep.json` persisted model turns).
- Logs: `t42-play-game.log` (instance 1), `t42-live-run2.log` (unconfigured golden — 34.0%), `t42-live-run3.log` (budget-64 golden — 0.0%), `t42-play4-game.log` (run 4 — 14 `dialog persisted` lines, 2 repair errors, zero empty-reply lines). Captures: `/tmp/opencode/t42p4-*`.
- Repair seed bump observed 1234→1235 (the §13.7 seed-bump chain, live in-game).
- No POC fixture dirs touched; no real XDG dir touched; the owner's port-1234 service untouched.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. Suite count **40** (M3 complete).
- **UNKNOWN-WRITER CAUTION (carried):** the phase-4-era unidentified writer has NOT reappeared during M3 (git chain verified at every card + every commit) — but re-check `git log --oneline -3` + `git status --porcelain` against the expected chain before EVERY future commit.
- Gates: never pass `--noBuild`; `$?` after a pipe captures `tail`'s code (use `set -o pipefail`); subagents never commit, never open a window; cards dispatched strictly sequentially.
- **Window-id safety (recorded from the forensics):** resolve the game window BY NAME on `:9` — `DISPLAY=:9 xwininfo -root -tree | grep -i llm | head -1 | grep -o '0x[0-9a-f]*' | head -1`; never the generic root-header grep (it grabs the Xvfb root window id, `0x3a7`).
- Port 8123 is the game's; the owner's port-1234 llama-swap service — never kill it. Server exit 137 at Dispose-kill is expected.
- `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone.

## Next steps for the next session (M4 — quests & flags)

1. Re-verify baseline: `git log --oneline -3` (expect this handoff → `c214c35` → `a48c3da` → `f48dc9d`), `git status --porcelain` clean, build green, **40 suites green**, `[harness] OK`, `[action-goldens] 7 section(s) OK` + live SKIPPED.
2. **M4 = quests & flags** per `docs/plans/m4.md`. The seam: the action executor's `add_quest` / `create_dungeon` / `complete_quest` pass validation but are currently REJECTED at execution with the M3-milestone reason ("{type} arrives in M4", D1) — M4 swaps real handlers onto the same executor API and the seam becomes active.
3. Carry the follow-ups above: the drink-staleness cache half (DD-T34-6), the quest-motif bleed prompt-tuning, the phase-2 carryovers.
4. Hand M3 back to the owner for review/sign-off (this doc is the record); M4 starts from a fresh plan document.