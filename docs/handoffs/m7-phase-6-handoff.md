# M7 handoff — Phase 6 complete (ship candidate: T6.1 acceptance 61 green + T6.2 prep — README ship notes, launch pre-check PASS, early-Esc dispose-race fix; owner playtest + sign-off pending)

**Date:** 2026-12-25 · **Handed off after:** Phase 6 (T6.1 done; T6.2 prepared — sign-off pending) · **Commit:** `2b3a63d` (full `2b3a63d7c007d00e99dfadada9216abacba581e3`, parent `e30a306`) · **Plan:** `docs/plans/m7.md` (§2.4 — the T6.1 tick rode the phase commit per rule 5). This doc commits on its own right (plan rule 4).

> **M7 CLOSEOUT (2026-12-25 — owner directive):** the owner ran the ship-candidate playtest and called **M7 done** — T6.2 signed off and ticked in `docs/plans/m7.md` §2.4. The playtest produced six findings, recorded verbatim in `docs/handoffs/m7-t62-playtest-feedback.md` and tracked forward as fix milestones **M8–M13** in `docs/plans/playtest-fixes.md` (canned ruler dialogue; dungeon unlock visibility; combat item use; combat UI vs prototype; entrance-tile leave prompt; smooth 3D navigation + minimap/compass). The painted `assets/` tree remains untracked pending the owner's keyfail/WAV call + the milestone asset commit. The "T6.2 stays `[ ]`" lines below are the pre-closeout state text.

## Roles & delegation — phase 6 ran under the takeover continuation

> **Owner directive carried (2026-12-25):** the takeover ("Take over" — the orchestrator works inline; do NOT dispatch subagents) continued into phase 6: T6.1's suite was authored, gated, and run inline; T6.2's prep (README ship notes, launch pre-check, the early-Esc race fix) likewise. The owner's eyes remain the pixel/quality channel for T6.2's playtest — sign-off is an owner action, not an orchestrator action. Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-25. **HEAD:** `2b3a63d` (`feat(m7): content & polish — ship candidate`); chain `2b3a63d` → `e30a306` (phase-5 handoff) → `a379b76` (phase 5) → `8c9a87a` (phase-4 addendum) → …. Working tree at handoff: the untracked `assets/` PNG dirs (106/106 painted — must NOT be staged until the milestone asset commit; see Owner items) + this handoff doc (commits separately as `docs(handoff)` per rule 4).
- **Suite progression:** 61 (T6.1 adds `M7AcceptanceTests`; the live runner count supersedes the plan's draft-era "suite 40" — recorded in the suite header). Phase 6 is M7's LAST phase: 36 → … → 60 (phase 5) → **61** complete.
- **Phase-6 end state:** build `Build succeeded. 0 Warning(s) 0 Error(s)`; `[runner] 61 suite(s), 0 failure(s). OK`; harness `--mode canned` → `[harness] OK`; `--actions` → `8 section(s), 0 failure(s). OK` (live-model SKIPPED without explicit model args — R1 opt-in intact). Port 1234 untouched; no krea2 activity during phase 6 (no image requests).
- **Phase-6 commit numstat (verified via `git show --numstat 2b3a63d`; 4 files, +1110/−12):**
  - `README.md` +82/−8 (the M7 ship-notes section + the layout-table count 56→61 + the M7AcceptanceTests entry + 7 run-command suite-count mentions — the M6 body's historical "56 suites" verification claim left as-is)
  - `docs/plans/m7.md` +1/−1 (the §2.4 T6.1 flip)
  - `src/LlmRpg.Game/TownGame.cs` +30/−3 (the early-Esc engine-dispose race fix — Deviations 1)
  - `tests/LlmRpg.Core.Tests/M7AcceptanceTests.cs` +997/−0 (T6.1 — the new suite)

## Gate evidence

- **Build:** `dotnet build llm-rpg.slnx -c Release` → `0 Warning(s) 0 Error(s)` (after the TownGame fix + the full solution).
- **Core suites:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → `[runner] 61 suite(s), 0 failure(s). OK` (~5.2 s; `[suite] M7AcceptanceTests … ok`).
- **Harness canned:** `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --mode canned` → `[harness] OK`.
- **Harness synthetic:** `... -- --actions` → `[action-goldens] 8 section(s), 0 failure(s). OK` (live-model SKIPPED — R1 opt-in intact).
- **Launch pre-check (`/tmp/opencode/m7-t62-launch2.py`, two modes; fresh root `/tmp/opencode/m7-playtest`; NO `LLMRPG_*` env — auto → in-process CPU, real model):**
  - **NORMAL (pre-fix baseline):** window up 0.5 s (MonoGame opens the window immediately; the engine warms up in the background behind the title); warmup COMPLETE @ 6.0 s (warm cache; dummy gen 4051 ms/52 chunks); title renders (1847 non-bg samples, step-4 probe); Esc → **exit 0**. The realistic playtest scenario was clean even pre-fix.
  - **REPRO pre-fix (×2 — the runs that found the race):** Esc at ~1.5–3.5 s (mid-warmup) → **SIGSEGV −11**; the log stopped after `sched_reserve: reserve took …` (the silent dummy-generation window). Deterministic.
  - **REPRO post-fix:** Esc at 1.5 s mid-warmup → the join holds `UnloadContent` until the worker completes (warmup 4279 ms/52 chunks) → **exit 0**.
  - **NORMAL post-fix:** warmup COMPLETE @ 8.0 s (5826 ms/52 chunks); title renders (1847); Esc → **exit 0** — no regression.
  - **Evidence tier: WITH-BINARIES** — the pre-check ran the real binary with the painted asset tree staged in `bin/Release/net10.0/assets` (the title renders with art; no placeholder fallbacks engaged).

## What phase 6 shipped

### T6.1 — M7 acceptance suite (`M7AcceptanceTests`, suite 61)

Six sections matching the card's Do list: **ManifestCatalogIntegrity** (the real manifest read-only via the T1.4 walk-up idiom; catalog id-sets match exactly in both directions — live key sets injected), **ArtMapCoverage** (MonsterArtMap keys == the manifest monster entries), **BossCompleteness** (9 bosses × composition/minion bands/loot/art keys), **PortraitKeyContracts** (npc/character/occupant key derivations vs the manifest), **BalanceBounds** (SAMPLED per the card's word: 16 seeds/band, 9 bosses × 3 levels × 3 seeds, 11 sampled xp levels), **Determinism** (StartingRoster/CharacterRoll/CombatRewards/DungeonEncounters seed reproducibility — the JSON-equality idiom). The 116-entry total pins conditionally on decor==3 (the T1.4 authoring-fact precedent); WAV==10 unconditionally (decor-independent). Draft-era numbers superseded (recorded in the suite header): "≥12 npc slots" → 10 (D7 amendment); "4×7 castle entries" → 4×8=32 (T1.4 arithmetic correction); "suite 40" → the live runner counts 60 → 61 (the gate = the green run itself).

### T6.2 — ship-candidate prep (the playtest itself = the owner's eyes)

- **README ship notes:** the M7 section (the 116-entry asset contract, content data, balance, latency/CPU path, art integration, polish queue, gates, run commands, model/native paths, the NOTICE pointer, the pending sign-off status) + the layout-table count 56→61 + the M7AcceptanceTests entry + 7 run-command suite-count mentions.
- **Launch pre-check:** PASS (evidence above) — the ship-candidate binary boots with the target hardware defaults (auto → in-process CPU), the title renders, Esc exits 0.
- **Early-Esc fix:** `TownGame` (Deviations 1) — the pre-check found the reproducible shutdown race; fixed inside the phase commit.
- **Checklist:** recorded below (the owner runs it; steps + expected results + tiers).

## Deviations from the plan (record) — all accepted

1. **Early-Esc engine-dispose race (found by the T6.2 launch pre-check; fixed inside phase 6).** `TownGame.UnloadContent` disposed the engine unconditionally while the fire-and-forget startup worker (`_ = Task.Run`) could sit inside `StartAsync`/`WarmupAsync`'s native code — Esc at the title during warmup freed the context under the running generation → use-after-free → SIGSEGV (deterministic ×2 pre-fix; the log stops after `sched_reserve` — the silent dummy-generation window). **Fix:** the worker handle lands in `_engineWorker` (new field) and `UnloadContent` JOINS it (`Wait` + an `AggregateException` guard keeping the exit total; a faulted worker is impossible — its body catches everything) before `_engine.Dispose()`. The epilogue worker needs NO join — it builds its OWN engine (`WriteEpilogueNarration`'s `using` disposes it on the worker; UnloadContent never touches it). The rebuild path (T4.9 settings restart) gains the same join. Post-fix evidence: REPRO mid-warmup Esc → exit 0 (the join holds until warmup completes: 4279 ms/52 chunks); NORMAL unchanged → exit 0. **Trade (documented in code):** a cold-cache early Esc can pause the window until the model load finishes (bounded — the race-free choice; a cancellation-token redesign is post-v1 if the owner wants it).
2. **Draft-era plan numbers superseded (T6.1):** the card's "≥12 npc slots" → 10 (D7 amendment), "4×7 castle entries" → 4×8=32 (T1.4 arithmetic correction), "suite count 39 → 40" → the live runner counts 60 → 61 (the gate = the green run itself). Recorded in the `M7AcceptanceTests.cs` header; the m7.md checklist text stays card-era (flip only).
3. **Launch-tooling lessons (recorded for future pre-checks):** (a) the window appears at ~0.5 s — MonoGame opens the window before/while the engine warms up in the background (the v1 script's "window takes ~45 s" conclusion was WRONG — its xwininfo parse never matched: the geometry token is not `toks[3]`; the fixed parse = `'llm' in line and '1024x600' in line`); (b) stale-window hazard — a killed prior run's window lingers briefly in the X tree: clean-slate guard (wait until no llm window exists) before launch; (c) stdout-to-file is block-buffered — the log tail shows the last FLUSHED line, not necessarily the last executed one (the REPRO logs stopping after `sched_reserve` is consistent with a crash inside the silent generation window); (d) the GPU-teardown race theory (kill → relaunch 2 s later → segfault) was tested and REJECTED — the clean-slate post-guard repro also segfaulted pre-fix; the race was Esc-during-warmup all along.
4. **T6.2 execution split (pinned decision):** the orchestrator = launch pre-check + README ship notes + checklist recording + commits; the owner = manual playtest + performance recording + sign-off. The T6.2 checkbox stays `[ ]` until sign-off (honest recording — the milestone is not "done" until the owner says so).

## Concurrent-writer / operational incidents

- None — phase 6 ran with no krea2/llama-swap activity (no image requests; port 1234 untouched). The pre-check runs used the real model in-process CPU (no sidecar, no port conflicts). One orphan-process cleanup (SIGTERM to a stale run-2 process) — no contamination.

## Corrections / owner-addition items (record) — carried, unchanged + one new

- **10 WAV loops never queued:** the manifest's ambience/music/ambient loops (10 entries) need owner supply (or a queued generation pass) — until then every audio path is the silence tier (rule 9 green). Owner-channel item.
- **Monster/boss/frost-decor keyfail:** items 13–43 (monsters/bosses) + 9–12 (frost decor) are RGB painted (dark-mist backgrounds, no alpha cutout) — the chroma-key pipeline did not produce the owner-approved RGBA cutouts; crypt/ember decor (2–8) keyed correctly. Regenerate with working keying or accept the painted backgrounds (the renderer draws them as-is). Owner-channel item.
- **The milestone asset commit (NEW — gated on the owner items):** the painted tree (106/106 PNG) stays untracked until the owner resolves (or accepts as-is) the keyfail items + the WAV supply — then ONE milestone asset commit stages `assets/` (phase commits never staged binaries).

## New API surface / carried contracts (M7 phase 6)

- **`M7AcceptanceTests`** (suite 61): the six sections above; the runner discovers it by reflection (no harness surface change). The suite reads the real manifest read-only (the T1.4 walk-up idiom) — run it from the repo tree (the standard `dotnet run --project` path).
- **`TownGame._engineWorker`** (new private field): the startup/rebuild worker task handle; `UnloadContent` joins it before the disposal (the early-Esc guard contract — any future worker touching `_engine`'s native code must be joined, or own its engine like the epilogue worker does).
- **Launch pre-check tooling:** `/tmp/opencode/m7-t62-launch2.py` — two modes (default NORMAL: wait for the warmup result line → capture → Esc → expect exit 0; `--esc-during-warmup`: REPRO). Clean-slate guard + the fixed xwininfo parse + timeline recording. The v1 script (`m7-t62-launch.py`) is superseded.
- **Boot timing facts (measured):** window ~0.5 s (immediate); warmup COMPLETE 6.0–8.0 s warm-cache (dummy gen 4051–5826 ms / 52 chunks across the three phase-6 runs); the cold-cache run-1 reached its warmup result at ~49 s — and its warmup FAILED with a caught exception (`[town] warmup failed (engine stays available)` — the best-effort contract held: the engine stayed available and the game ran; the message itself was not captured — the log was overwritten by later runs). The Vulkan1 scheduler buffer (822.73 MiB) is reserved even at `LLMRPG_GPU=0` (the fork's Vulkan backend initializes + reserves; the inference layers stay on CPU — owner perf runs set their own vars). The `~llama_context` teardown lines (Vulkan1 822.7314 MiB / Vulkan2 0 / Vulkan_Host 115.0274 MiB — "matches expectation") follow every successful warmup.

## Fixture facts

- **Playtest root:** `/tmp/opencode/m7-playtest` (fresh per pre-check run — the script rmtree+recreates it). The smoke fixture (`/tmp/opencode/m7-t44-fixture-root`) untouched — campaign `campaign_00007432`, "Hob Mirefold" (carried from phase 4/5).
- **Pre-check env:** no `LLMRPG_*` vars (auto → in-process CPU; the default model path `~/.local/share/llm-rpg/models/raon-1-nano-Q4_K_M.gguf` + natives `~/.local/share/llm-rpg/raon-native/linux-x64/`); Xvfb `:9` (1280×800×24) hosts the 1024×600 window; log `/tmp/opencode/m7-playtest-launch.log` (overwritten per run).
- **Title probe:** 1847 non-bg samples (step-4 grid, bg = (24,22,20)) — consistent across every run (the title renders identically pre/post-fix).

## Environment notes (carried from phase 3/4/5)

- **krea2 service:** llama-swap on :1234 + `sd-server` — NEVER killed/disrupted/restarted; image requests strictly SERIAL (none during phase 6). Tooling: `/tmp/opencode/m7-krea2-gen/`.
- **Xvfb:** `:9` (1280×800×24) — the smoke/pre-check display; never `:1`, never env DISPLAY.
- **Model/native:** unchanged (the 2 GB GGUF + the linux-x64 native libs; in-process CPU). Phase 6's pre-check used the REAL model (auto backend); the phase 4/5 smokes used canned.
- **Env vars:** unchanged (`LLMRPG_BACKEND` auto|inprocess|sidecar|canned; sidecar port 8123; port 1234 OFF-LIMITS).

## Ship-candidate playtest checklist (T6.2 — the owner's eyes; steps + expected results)

Run on the owner machine (real display; an owner-chosen playtest root — NEVER the real XDG dir for experiments): `dotnet run --project src/LlmRpg.Game -c Release -- --root <playtest-root>`.

1. **Boot + early Esc** — window within ~1 s; the title renders with the painted art; the engine warms up in the background (~6–8 s warm / ~45–60 s cold — no blocking). Esc at ANY point (even mid-warmup) exits cleanly (code 0 — the early-Esc fix). *Tier: pre-check verified WITH-BINARIES on this host.*
2. **New campaign (Chronicler path)** — `LLMRPG_ARC=auto` with the model → the loading line + per-quest progress; 4–8 quests; the castle variant locks; arc coherence (quests reference theme/dungeon/boss). *Perf: CPU can take minutes (one-time, behind the loading screen).*
3. **Town hub** — the 8 locations with painted art + the identity line; party/status/clock.
4. **Dialog** — the talk rows (tavern/inn/guild/cathedral/castle): speaker portrait (painted), typewriter, topics, free text against the real model; quest actions apply + autosave. *Record dialog latency (s/turn) — CPU default vs `LLMRPG_GPU=99` Vulkan.*
5. **Guild + journal** — recruit/rename (pre-fill opens selected; typing replaces; Ctrl+Backspace clears all)/class change; the Quest Journal row (visible quests + the flag checklist).
6. **Services** — shop buy/sell pricing (rare ≥ 40 → shards), blacksmith craft, inn rest/eat, cathedral revive, tavern request board.
7. **Dungeon dive** — Labyrinth → dive: the theme tileset/decor painted; minimap/HUD; monster battle art (the keyfail items render their RGB painted backgrounds as-is — owner decision: regenerate or accept); affix presentation (name prefix/tint/log line); boss banner; victory rewards (XP/gold/loot/shards); TPK → Cathedral wake (10% gold).
8. **Story-arc endgame** — the castle Ruler turn-ins → the final boss → the epilogue (background call → the ChronicleScene overlay) → the completed archive read-only (`· completed` / `· read-only` on the title).
9. **Settings** — the title Settings row: the backend/GPU pickers + the read-only env display; a confirmed pick applies at the next engine rebuild (the in-session override; env stays the persistent source).
10. **Performance recording (§21.2 precedent)** — the owner records: boot time, warmup time, dialog latency, battle streaming, per backend (CPU default vs Vulkan) — the numbers feed the sign-off judgment.
11. **Sign-off** — the owner confirms: art in character, hints reference real dungeon state, balance feel, no placeholder regressions → flips T6.2 `[x]` + decides the milestone asset commit (keyfail accept/regenerate + the WAV supply).

## Checklist status / next step

- **§2.4 status:** T0.1–T6.1 ticked (the T6.1 flip rode `2b3a63d`). Remaining: **T6.2** — the owner's playtest + performance recording + sign-off (the steps above).
- **Next: OWNER ACTION.** Playtest → sign-off → the T6.2 flip + the milestone asset commit (stages the 106 painted PNGs after the owner resolves or accepts the keyfail/WAV items) → M7 done.
- **Art follow-ups (owner channel, carried from phase 4):** the 10-WAV supply gap + the monster/boss/frost-decor keyfail regeneration.
- **Pickup protocol (plan §2.2 rule 6):** read this handoff + `docs/plans/m7.md`; re-verify the baseline (`git log --oneline -5` → expect THIS handoff doc's commit at HEAD with the phase-6 feat `2b3a63d` directly below; `git status --porcelain` → only the untracked `assets/` dirs; build 0W/0E; `[runner] 61 suite(s)`; harness 8 sections).