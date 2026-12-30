# M7 handoff — Phase 3 complete (latency tuning: §13.1 sampling/caps + per-turn seed, §18 over-cap alert golden, warmup + fallback matrix; 60 suites; phase 4 next)

**Date:** 2026-12-25 · **Handed off after:** Phase 3 (T3.1–T3.3) · **Commit:** `c775bd7` (full `c775bd7ce468a64cd2e35104f925b97a4cbe640c`, parent `586e832`) · **Plan:** `docs/plans/m7.md` (§2.4 T3.1–T3.3 ticks rode the phase commit per rule 5 — M7 house style). This doc commits on its own right (plan rule 4).

## Roles & delegation — phase 3 ran under an owner-directed takeover

> **Owner directive (2026-12-25):** "Take over." Phase 3 began FULLY DELEGATED (the standing doctrine: the orchestrator performs no actions itself — every action goes to subagents). The T3.1 card was dispatched to a subagent, which completed its code edits (the `DeriveTurnSeed` flag, the engine's per-turn seed wiring, the harness goldens) but then **errored out on the OpenCode Go 5-hour usage limit** before running any gate or reporting. The owner directed the takeover; the orchestrator session then performed ALL remaining actions inline: the T3.1 diff review + every gate run + all owner-machine latency measurements, and the full T3.2/T3.3 implementation, goldens, measurements, the phase commit, and this doc. **The doctrine exception is scoped to phase 3 only** (owner directive); phases 4+ resume the delegation model unless the owner directs otherwise.

**Phase 3 split:** T3.1 code = subagent-authored (verified + completed inline by the orchestrator after the usage-limit error); T3.2 + T3.3 + all verification = orchestrator-authored inline. Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-25. **HEAD:** `c775bd7` (`feat(m7): phase 3 — latency tuning (§13.1 sampling/caps + per-turn seed, §18 over-cap alert golden, warmup + fallback matrix; 60 suites)`); chain `c775bd7` → `586e832` → `5bc2f8f` → `66d2844` → `1e840fa` → `f68f139`. Working tree CLEAN at `c775bd7` before this doc; at handoff the only untracked entries are this handoff doc (commits separately as `docs(handoff)` per rule 4) and the untracked `assets/` PNG dirs from the paused krea2 art run (must NOT be staged until the milestone asset commit).
- **Suite progression:** 60 (unchanged — phase 3 adds NO Core suites, per the plan's progression line "P3–P5: harness/visual only"); the Inference harness grew 7 → **8 sections** (`fallback-matrix` added). Phase 6 target stays 61 (T6.1 `M7AcceptanceTests`).
- **Phase-3 end state:** HEAD `c775bd7`; build `Build succeeded. 0 Warning(s) 0 Error(s)`; `[runner] 60 suite(s), 0 failure(s). OK`; harness `--mode canned` → `[harness] OK`; `--actions` → `8 section(s), 0 failure(s). OK`; no game/harness processes left; port 1234 (owner's llama-swap/krea2 service) untouched — ZERO image POSTs during phase 3; sidecar port 8123 free after each run.
- **No other files touched:** phase 3 edited only the 8 commit files; every Core source/test file, the scaffold, and every pre-existing harness expectation are untouched (rule 10 honored — the only harness edits are ADDITIVE sections/blocks; no existing golden expectation changed).
- **Phase-3 commit numstat (verified via `git show --numstat c775bd7`; 8 files, +481/−9):**
  - `docs/plans/m7.md` +3/−3 (3 checkbox flips T3.1–T3.3)
  - `src/LlmRpg.Inference/RaonOptions.cs` +19/−0 (`DeriveTurnSeed` + the game-path doc paragraph)
  - `src/LlmRpg.Inference/RaonDialogueEngine.cs` +103/−4 (T3.1 seed wiring + T3.3 warmup: constants, pseudo-profile, `WarmupAsync`)
  - `src/LlmRpg.Game/RaonRuntimeConfig.cs` +1/−0 (`DeriveTurnSeed = true` on the game path)
  - `src/LlmRpg.Game/ChroniclerCallAdapter.cs` +17/−0 (`WarmupAsync` passthrough)
  - `src/LlmRpg.Game/Scenes/CampaignLoadingScene.cs` +15/−0 (best-effort warmup behind the loading screen)
  - `src/LlmRpg.Game/TownGame.cs` +16/−0 (warmup on the startup worker BEFORE the EngineReady flip)
  - `tests/LlmRpg.Inference.Headless/ActionGoldens.cs` +307/−2 (seed goldens (10) + budget-alert golden (11) + `fallback-matrix` section + live-section warmup/sampling assertions)

## Gate evidence

- **Build:** `dotnet build llm-rpg.slnx -c Release` → `Build succeeded. 0 Warning(s) 0 Error(s)` (run after every edit batch; final run clean).
- **Core suites:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → `[runner] 60 suite(s), 0 failure(s). OK` (run after T3.1, T3.2, and T3.3 batches).
- **Harness canned:** `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --mode canned` → `[harness] OK`.
- **Harness synthetic:** `... -- --actions` → `[action-goldens] 8 section(s), 0 failure(s). OK` — grammar-structure, context-caps, prompt-render, roster-load, action-engine, request-async (incl. the new seed + budget-alert blocks), **fallback-matrix (new)**, live-model (SKIPPED without explicit model args — R1 opt-in intact).
- **Owner-machine live runs (model present; all logs under `/tmp/opencode/`):**
  - `m7-t31-vulkan-live.log` — in-process Vulkan (pre-warmup), innkeeper × 5 topics.
  - `m7-t31-cpu-live.log` — in-process CPU, innkeeper × 5.
  - `m7-t31-sidecar-live.log` — sidecar Vulkan, innkeeper × 5 (server timings captured).
  - `m7-t31-vulkan-warmup.log` — in-process Vulkan WITH the T3.3 warmup (verification run).
  - `m7-t31-sidecar-cpu.log` — sidecar CPU (the prefill-table run; 7 server timing blocks).
  - All five runs: the §20 gate line reports 40% invalid-after-repair (2 no-text reasoning burns) — the KNOWN owner-deferred think-cap gap (M3 2026-12-23), not a phase-3 regression (see Deviations #3). Every sampling/seed assertion passed in all runs.
- **Failure corpora:** `/tmp/opencode/m3-golden-corpus/20261225-{083427,083743,083811,084336,084544}` (the five live runs; temp-root pattern — never the XDG dir).

## What phase 3 shipped

### T3.1 — Sampling/caps verification + the §13.1 per-turn seed (the one real gap)

**Verification table (each §13.1 item — shipped? value? where?):**

| §13.1 item | Status | Where |
|---|---|---|
| temperature 0.2 | shipped (M3/D12) | `RaonRuntimeConfig.GameTemperature` → game path; harness `LiveTemperature = 0.2`; `RaonOptions.Temperature` 0.1 default INTENTIONALLY stays for the spike/harness (D12 split) |
| presence penalty 1.5 | shipped | `RaonOptions.PresencePenalty` |
| top-p 0.95 | shipped | `RaonOptions.TopP` |
| min-p 0.05 | shipped | `RaonOptions.MinP` |
| caps dialog 256 / quest-heavy 512 / chronicler 512, think-inclusive | shipped | `RaonDialogueEngine.DialogMaxTokens`/`QuestHeavyMaxTokens` (quest-heavy = D12's `QuestFocusTopics`: `ask_quest`/`request_work`); `ChroniclerCallAdapter.ChroniclerMaxTokens`; the `RaonTurnOptions` cap contract includes the think block |
| per-turn seed = campaign seed + turn index | **GAP → wired this phase** | see below |
| reproducible arcs = campaign seed + quest index | verified correct — no change | `ChroniclerArcGenerator`: `Mix(Mix(campaignSeed, questIndex), attempt)` (D6) — matches §13.1; `ChroniclerCallAdapter` masks to a non-negative uint (`SeedMask`) |
| thinking ON always; no mode disables it | no change needed (A.9) | `RaonChatTransform` renders the think tail; `ThinkStripper` keeps reasoning out of streamed text + history — the live runs' leak checks (served/display text carry no think/control text) passed on every turn |
| over-cap 600-token alert | shipped (M3) — T3.2 golden-pins it | `RaonDialogueEngine.ContextTokenBudget = 600` + the `EstimateTokens` log line |

**The gap wired — per-turn dialog seed:** `RaonDialogueEngine.RequestAsync` passed `seed: null` (→ `options.Seed` 1234 fallback) on every dialog turn. Fix: `RaonOptions.DeriveTurnSeed` (default **false** — the direct-option harness/spike keep the D12 null-seed contract, whose goldens pin it; the GAME path `RaonRuntimeConfig.Build` sets **true**). Formula (documented in the engine constants block): `seed = (campaign seed + turn index) & 0x7FFF_FFFF`, where the **turn index = the persisted rolling turn count** in the NPC's dialog record before the request (`DialogFile.Rolling.Count`: 0 on the first exchange, +2 per persisted exchange, saturating at `MaxHistoryTurns·2` = 16) — deterministic from the save, so a reload replays the same seeds. The repair retry's +1 bump (D3, `RaonActionEngine`) is preserved. The engine now logs `cap {N}, seed {S}, topic '{T}'` per turn (the harness asserts against it).

**Verification:** harness golden `request-async` block (10) — turn 1 = campaign seed + 0; turn 2 = +2 (one persisted exchange = 2 stored turns); the repair retry bumps +1; the §13.1 sampling constants asserted. Owner-machine: the live section asserts the engine's cap+seed log line per turn — **passed on all 3 backends × 5 turns** (in-process Vulkan, sidecar Vulkan, in-process CPU; sidecar-CPU covered by the same engine path).

### T3.2 — Dialog-context cap enforcement + the §18 over-cap alert

**Verified (M3-shipped, no code change):** `ContextBuilder`'s §13.4 hard caps — `MaxFlags = 40` (TAIL window: firing order makes the newest survive), `MaxQuests = 8` (FIRST: world order), `MaxDungeons = 12` (FIRST: index order), `MaxRecentDialog = 5` (LAST), `<themes>` NEVER capped — all pinned by the existing `context-caps` section's oversized synthetic inputs (60 flags / 12 quests / 20 dungeons / 9 turns). The engine's §18 alert (`estimate > ContextTokenBudget` → log line, never a crash) existed since M3 but had NO golden.

**Added:** harness golden `request-async` block (11) — the small half (the fixture context, estimate ≈311 ≤ 600): NO alert line, turn accepted; the oversized half (40 flags × 63-char names — §13.4's cap bounds the ROW count, not the name lengths): estimate > 600 → the alert line fires (`over the ~600-token dialog budget (§18)`), names the NPC, and the turn STILL completes (the alert is a log line, not a crash — the canned fallback stays available).

**≤600 steady-state measured (owner machine):** every topic × backend run logged `ctx ≈311–438` heuristic tokens — all under the 600 budget. Note (recorded, not a defect): the engine alert's estimate counts the BUILT CONTEXT only (chars/4 heuristic, §13.4's documented contract); the server-side REAL prompt runs larger (system prompt + chat template + context: 404–548 tokens on turns 2–5; the first post-warmup turn 754 — the slot's prefix-cache reuse pattern for the shared system prompt — observation, not a contract).

### T3.3 — Warmup + fallback matrix + CPU-only verification

**Warmup wired (M6 shipped NO warmup — reconciled absent):**
- `RaonDialogueEngine.WarmupAsync(CancellationToken)` — ONE dummy generation through the active backend: the synthetic `"warmup"` profile (never registered — the `ChroniclerProfile` precedent), history `[System("You are a pipeline warmup probe.")]` + player text `"OK"`, cap `WarmupMaxTokens = 64` (tiny on purpose — the goal is the PIPELINE warmup, not content; the think-inclusive cap may yield zero chunks — fine), fixed `WarmupSeed = 0`. Canned backend → no-op + skip log; not-started → `InvalidOperationException` (the `RequestAsync` precedent); logs `warmup complete ({ms} ms, {chunks} chunk(s))`.
- `ChroniclerCallAdapter.WarmupAsync` — passthrough (the loading screen's hook).
- `TownGame` (first dialog entry): the startup worker warms up **BEFORE flipping `_engineStarted`** — DialogScene's `EngineReady` gate (topic select toasts "engine still starting") therefore keeps the first real turn off the dummy generation (serialized, never concurrent). Best-effort: a warmup failure logs and leaves the engine available.
- `CampaignLoadingScene` (chronicler generation): warmup after the `ModelAvailable` check, BEFORE the generator starts — its own try/catch, so a warmup failure NEVER stubs the campaign (the generator's catch owns the real path's failures). The title→town path is covered by the TownGame worker warmup (window open = the title showing).

**Fallback matrix (harness, headless — new `fallback-matrix` section, 8 of 8):** every `BackendMode` (Auto / InProcessOnly / SidecarOnly / CannedOnly) × `GpuLayerCount` (0 / 99) over MISSING model/server paths (temp-root paths — deterministic on any machine: the in-process model load and the sidecar's `File.Exists` checks fail fast) → the canned terminal state: `IsModelActive` false, `ActiveBackendName` null, a canned turn still serves (§20's no-LLM gate), and the mode's log signature pinned (Auto: the FULL degrade chain — in-process fails → sidecar fails → `all backends unavailable — canned-lines mode`). The GPU dimension is inert without a model (the failure precedes any device use — both columns asserted uniformly). Warmup goldens: injected backend → exactly ONE dummy call (cap ≤ 64, System head, the `"warmup"` session, completion log); canned → no-op skip log; not-started → throws naming `StartAsync`. Sidecar ready-timeout (503 during model load) — the `SidecarRaonBackend` behavior is unchanged from M3 (documented there; the matrix pins the missing-server fast-fail, the 503 poll is a real-server behavior M3 verified).

**Owner-machine measurements (the §18 latency-budget-check table — context-size vs prefill-time; session1 §10.5 as baseline):**

| Path | Prefill | Decode | Warmup (first request) | Steady short ok turn | Notes |
|---|---|---|---|---|---|
| Vulkan sidecar | **1301 tok/s** (447 tok → 343 ms) | **89.2 tok/s** (37 tok → 403 ms) | — (run pre-warmup) | **799–906 ms** wall | M3 baseline 0.6–1.2 s ✓; §13.1's 0.4–0.8 s budget ✓ (upper end) |
| Vulkan in-process | — (no server-side timing) | ~90 tok/s (derived) | **1238 ms** dummy (51 chunks) | **788–819 ms** (pre-warmup) / **804–805 ms** (post-warmup) | first-request ≈ steady-state post-warmup ✓ |
| CPU sidecar | **99–147 tok/s** (404–754 tok prompts; 52 tok/s on the 21-tok warmup — fixed-overhead bound) | **18.6–19.6 tok/s** | **3800 ms** dummy (51 chunks) | **6193 ms** wall (work: prefill 4263 ms/548 tok + eval 1889 ms/38 tok) | session1 baseline 77–81 tok/s — THIS machine's CPU is faster |
| CPU in-process | — | ~19–25 tok/s (derived) | — (run pre-warmup) | **7190–7373 ms** wall | vs sidecar ≈ +1 s — the in-process per-turn context-creation overhead (M3's "unmeasured" note) is now BOUNDED at ≈1 s |

**Burn turns (the no-text pattern — cap consumed by reasoning):** Vulkan ~3.6–4.0 s (256 cap: ~2.8 s decode + prefill); CPU ~16–18 s (256 cap: eval ~13.1 s @19.4 tok/s + prefill 3–5 s). **Quest-heavy 512-cap turn:** Vulkan ~5.8–6.0 s (decode-bound — the spec's own note: "quest authoring may reason more — decode cost is bounded by the caps"); CPU 54.3 s WITH one repair (two attempts: 512 + 342 tok evals @~19.2 tok/s). **First-request ~5.5 s (session1 §10.5) did NOT reproduce:** the Vulkan in-process warmup dummy totaled 1238 ms (session/context creation + the 64-token decode); CPU sidecar 3800 ms. Post-warmup verification: ok turns 804–805 ms (≈ the pre-warmup 788–819 ms steady state); the burn-bound first turn 3786 ms ≈ the pre-warmup 3960 ms.

**CPU-only end-to-end:** dialog turns measured above (in-process + sidecar). Campaign creation on CPU (chronicler): NOT re-run here — M6's chronicler evidence (the full-campaign live run; the m6-phase-3 Xvfb playtest) + the CPU duration arithmetic (4–8 calls × 512 tokens @ ~19 tok/s ≈ 2–7 min — "chronicler tolerates minutes behind the loading screen", §13.1) recorded; a dedicated CPU-only full-campaign run is deferred to phase 6's ship-candidate playtest (owner smoke). See Deviations #5.

## Deviations from the plan (record) — all accepted

1. **The takeover (owner directive "Take over", 2026-12-25):** T3.1's subagent hit the OpenCode Go 5-hour usage limit after its code edits but before gates/report; the orchestrator verified the diff (build/suites/harness + all owner-machine runs) and completed the card, then authored T3.2/T3.3 inline. The no-inline-actions doctrine was suspended for phase 3 by owner directive ONLY — see Roles.
2. **Harness additions landed in `ActionGoldens.cs`, not `Program.cs`:** the plan's file table (L238) names `Program.cs` provisionally for "cap matrix, latency table, fallback matrix"; the house pattern (rule 0 reconciliation — the T2.2 `context-caps` precedent) puts sections in `ActionGoldens.cs` with the runner auto-discovering them. `Program.cs` untouched.
3. **The §20 gate (invalid-after-repair <5%): 40% on every 5-turn opt-in live run** (all 3 backends) — 2 no-text reasoning burns (greet + ask_dungeon_hint, innkeeper; the corpus confirms "no attempt received any chunks" — the cap spent entirely on reasoning). This is the KNOWN owner-deferred think-cap gap (M3 2026-12-23: "DEFER think-cap → proceed to phase 3"; sidecar was production-proven at gate CLOSED 0.0% on M3's 50-turn full-roster run under the OLD null-seed trajectory). The per-turn derived seeds shift trajectories, so burn appearance is seed/persona/topic-dependent — M3's "innkeeper clean" no longer holds under the new seeds. NOT a phase-3 regression; the harness FAIL line is the gate doing its job. Carried to phase 6 / the owner's think-cap decision.
4. **CPU short turn 6.2–7.4 s vs the card's "≤ ~2–4 s" expectation:** reconciled — the current §13.4 contexts (311–438 heuristic ≈ 404–548 real tokens) are PREFILL-dominated on this machine (CPU prefill 99–147 tok/s, decode ~19.2–19.6 tok/s → 4–5.5 s prefill + ~1–2 s decode + ≈1 s in-process context-creation overhead). session1 §10.5's 2–4 s baseline assumed a smaller-context era. The ≤600-token budget keeps the CPU worst case at ~8–9 s. The card's expectation is NOT met at current context sizes — recorded, not "fixed" (the budget lever is the spec's own).
5. **T3.3's "campaign creation (chronicler tolerates minutes)" CPU-only:** not re-run here (a full Xvfb game run is phase-6 ship-candidate territory); M6 chronicler evidence + the CPU arithmetic recorded instead — see the T3.3 section.
6. **The live section gained a warmup call** (game-path parity + the card's "first-request post-warmup ≈ steady-state" verification vehicle): turn 1 now measures post-warmup steady-state latency — M3's recorded numbers included the first-request on turn 1. Semantics change recorded so future runs compare like-for-like.

## Concurrent-writer / operational incidents

- **Art regeneration PAUSED during phase 3** (GPU exclusivity for the latency measurements): the owner's krea2 `sd-server` (PID 54076, SYCL on the Arc) sat idle throughout; ZERO POSTs to port 1234 (llama-swap PID 45876 — untouched, per the standing rule). The sidecar runs spawned/killed their OWN `llama-server` on 8123 (house pattern; the port was free after every run; the final "exited with code 137" line is the harness's own Dispose kill).
- **The subagent usage-limit incident** (OpenCode Go 5-hour cap on the T3.1 dispatch) → the owner's takeover directive → phase 3 ran inline (Roles).
- **Memory pressure:** 26/30 GB resident with `sd-server` loaded — the 2.08 GB model + native libs fit; no OOM in any run.
- No XDG/POC fixture dirs touched; every harness section ran on temp roots (`NewTempRoot`/`CleanupTempRoot`). Failure corpora + run logs listed under Gate evidence.

## Corrections / owner-addition items (record)

- **Owner addition:** the "Take over" directive (2026-12-25) — the phase-3 doctrine exception (Roles).
- **Orchestrator adjudication (T3.1):** the "turn index" for the per-turn seed = the PERSISTED ROLLING turn count (`DialogFile.Rolling.Count` — 0 on the first exchange, +2 per persisted exchange, saturating at `MaxHistoryTurns·2`), chosen because it is deterministic from the save (a reload replays the same seeds — §13.1's reproducibility intent) and needs no new persisted state. Documented in the engine constants block; the repair +1 (D3) preserved.
- **Carried from phase 2:** the handoff heading-count correction (landed in `586e832`); the untracked-`assets/` discipline (never staged until the milestone asset commit).

## New API surface / carried contracts (M7 phase 3)

- **`RaonOptions.DeriveTurnSeed`** (`bool`, default `false`) — the §13.1 per-turn seed derivation switch; the GAME path sets it true (`RaonRuntimeConfig.Build`); the direct-option harness/spike keep the D12 null-seed contract.
- **`RaonDialogueEngine.WarmupAsync(CancellationToken)`** — §13.1's dummy generation. Contract: call AFTER `StartAsync` (throws otherwise); canned backend → no-op (skip log); one dummy call (synthetic `"warmup"` profile, System head + `"OK"`, cap 64, seed 0); logs ms + chunk count. Best-effort at call sites — a failure must never fail campaign creation or town entry.
- **`ChroniclerCallAdapter.WarmupAsync(CancellationToken)`** — the passthrough the campaign loading screen calls after `StartAsync`/`ModelAvailable`.
- **`TownGame` lifecycle change:** `_engineStarted` (the `EngineReady` gate) flips only AFTER the warmup — DialogScene's "engine still starting" toast covers the warmup window; the first real turn can never overlap the dummy generation.
- **`CampaignLoadingScene` lifecycle change:** warmup between the `ModelAvailable` check and the generator start (own try/catch — never stubs the campaign).
- **Harness:** the `fallback-matrix` section (8th of 8 — the mode × GPU degrade matrix + the warmup contract goldens); `request-async` blocks (10) seed + (11) budget alert; the live section's warmup call + per-turn cap/seed log assertions.
- **Carried constants (unchanged):** engine `SeedMask = 0x7FFF_FFFF` (mirrors `ChroniclerCallAdapter`); `ContextTokenBudget = 600`; `DialogMaxTokens = 256` / `QuestHeavyMaxTokens = 512` / `ChroniclerMaxTokens = 512`; `RaonOptions` sampling defaults (presence 1.5 / top-p 0.95 / min-p 0.05 / seed 1234 / MaxTokens 160 / Threads 8). New: `WarmupMaxTokens = 64`, `WarmupSeed = 0`, `WarmupProfileName = "warmup"`.

## Fixture facts

- **Live runs:** the seeded fixture campaign (`FixtureCampaignName`/`FixturePremise`/`FixtureSeed` via `CampaignFactory`), temp-root repo; the live persona **innkeeper** (M3: clean under the old null-seed trajectory; burns greet+hint under the derived seeds — persona/seed-dependent, recorded); `LiveTopics` = 5 (greet / ask_dungeon_hint / ask_quest / request_work / rumors); `LiveTemperature = 0.2`; `LiveContextBudget = 600`.
- **Matrix runs:** missing paths under the temp root (`no-such-model.gguf` / `no-such-server`) — deterministic failure on any machine; the chain NPC (`chain_probe`) carries 2 canned lines for the terminal-state turn check.
- **Warmup dummy:** 51 chunks on both backends (the 64-token cap: think + content mixed — the pipeline ran; content irrelevant).
- **Server-side prompt sizes (CPU sidecar run):** real prompts 404–548 tokens on turns 2–5 vs the 311–438 heuristic estimates (the estimate counts the built context only); the first post-warmup turn 754 (full system prefill; later turns show the slot prefix-cache reuse pattern).

## Environment notes (carried from phase 2 + M7 phase-3 updates)

- **Model/native (this machine):** `~/.local/share/llm-rpg/models/raon-1-nano-Q4_K_M.gguf` (2.08 GB) + `~/.local/share/llm-rpg/raon-native/linux-x64/` (`libllama.so`, `llama-server` — the KRAFTON fork). Harness live opt-in: `--model`/`--native`/`--server`/`--mode`/`--gpu`/`--device Vulkan1`/`--npcs <ids>` (R1 — explicit flags only; plain `--actions` skips).
- **GPU:** Arc B580, `Vulkan1` device works (M6 evidence); `LLMRPG_THREADS` default 8. The krea2 `sd-server` (SYCL) shares the GPU — phase-4+ art regeneration must NOT run concurrently with latency measurements (phase 3 held it exclusively; the measurements are done, the GPU is free again).
- **krea2 service:** llama-swap on :1234 (PID 45876) + `sd-server` (PID 54076) — IDLE at handoff, untouched all phase. Art regeneration state: the chroma pipeline is VALIDATED (hue-window keying + interior-pocket pass + `keyfrom` CLI + the atlas composer; the crypt 512×512 2×2 atlas and the goblin/decor RGBA cutouts passed visual review); entries 1–43 are regeneration targets, 44 (`portraits/npc/guildmaster.png`) KEEP, 45–106 need original illustration prompts; backdrops (70/77/84/91/98) at 1024×600. Tooling: `/tmp/opencode/m7-krea2-gen/` (`chroma.py`, `entries.py`, `entries2.py`, `runner.py`). Requests stay SERIAL; never kill/restart the listener.
- **Env vars (unchanged):** `LLMRPG_MODEL` / `LLMRPG_NATIVE` / `LLMRPG_SERVER` / `LLMRPG_BACKEND` (auto|inprocess|sidecar|canned) / `LLMRPG_GPU` (0 CPU default; 99 all layers) / `LLMRPG_VULKAN_DEVICE` / `LLMRPG_THREADS` / `LLMRPG_ARC` (auto|chronicler|stub); sidecar port 8123; port 1234 OFF-LIMITS.
- **README env docs:** untouched here (T6.2's ship notes consolidate — the card's rule).

## Checklist status / next step

- **§2.4 status:** T0.1–T2.4 + **T3.1–T3.3** ticked (the T3.x flips rode `c775bd7`). Remaining: T4.1–T4.9, T5.1–T5.3, T6.1–T6.2.
- **Next: phase 4 — art integration (MonoGame; sequential — shared scene/host seams):** T4.1 (AssetLoader + csproj assets copy) → T4.2–T4.8 (themes/decor, audio, battle art, town, portraits, castles) → T4.9 (Settings picker — NO assets; the plan allows dispatching it first within the phase if the owner asks). The placeholder path stays green for every card (rule 9) — binaries are NOT required to build/wire; visual verification tiers per §2.5 (orchestrator smoke always; owner visual smoke where binaries are present).
- **Art regeneration should run BEFORE/DURING phase 4** (krea2 serial; ~105 images: 43 regenerations + 62 new illustrations): the phase-4 cards' "when owner binaries are present" verification tiers need them landed under `assets/`. The generated PNGs stay UNTRACKED until the milestone asset commit (the standing discipline).
- **Suite target:** 60 through phase 5; 61 at phase 6 (T6.1 `M7AcceptanceTests`).
- **Pickup protocol (plan §2.2 rule 6):** read this handoff + `docs/plans/m7.md`; re-verify the baseline (`git log --oneline -5` → expect `c775bd7` at HEAD; `git status --porcelain` → only this doc (committed) + the untracked `assets/` dirs; build 0W/0E; `[runner] 60 suite(s)`; harness 8 sections).
