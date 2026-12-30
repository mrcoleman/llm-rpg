# M3 handoff — Phase 2 complete (inference action stack shipped; §20 gate CLOSED for sidecar via the tuning round; T2.10 in-process fix shipped — bug 1/2/3 fixed, 100%→30%, think-cap follow-up open)

**Date:** 2026-12-23 · **Handed off after:** Phase 2 (T2.1–T2.8) · **Chain head:** `28e6753` (per-card checkpoints `b60904c` → `4714cb7` → `7474bd2` → `7e7653b` → `28e6753` — deviation #1) · this handoff commits separately right after (rule 4).
**Plan:** `docs/plans/m3.md` (§2 delegation rules, §4 decisions D1–D15, §6 task cards, Appendix A). T2.9/T2.10 below are emergent fix cards born from the live measurement — NOT yet in the plan's §6; m3.md stays unamended (handoff convention: owner feedback recorded here).

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (**0 warnings / 0 errors**); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **39 suites, 0 failures**; canned harness `--mode canned` green (`[harness] OK`).
- `--actions` harness: **7 sections — 6 synthetic green** (grammar-structure, context-caps, prompt-render, roster-load, action-engine, request-async) **+ live-model RED** (the only failing gate; model-gated, owner channel). Bare `--actions` (no model flags) → all sections pass, live SKIPPED (R1 opt-in).
- **§20 gate (<5% invalid-after-repair) is OPEN** — measured 100% in-process / 34% sidecar (2026-12-23, both runs recorded below). The §2.4 checklist ticks T2.1–T2.8 because the CARDS shipped (harness section + measurement implemented); the gate RESULT is not yet green — T2.9/T2.10 carry it.
- Commits (M3 chain, newest first): `28e6753` (T2.8) → `7e7653b` (T2.7) → `7474bd2` (T2.6) → `4714cb7` (T2.5) → `b60904c` (T2.4) → `88f3d6e` (T2.1–T2.3) → `57df4bf` (phase-1 handoff) → `97a6e0a` (phase 1) → `9e47f5d` (plans). Working tree clean on `main`; chain re-verified before this commit (no UNKNOWN-WRITER recurrence).
- §2.4 tracking checklist: **T1.1–T2.8 all ticked `[x]`**; T3.x/T4.x unticked.

## What phase 2 shipped

- **T2.1 — ActionGrammar** (`src/LlmRpg.Inference/ActionGrammar.cs` new, 334 lines): the §13.6 think-aware GBNF as an eager DFA (character-class encoding — GBNF has no negated classes; `<` excluded from think-body classes), `GrammarSpec(Gbnf, Root)` record, `ActionGrammar.DialogArray` spec + `Root = "root"` const. Plus the `--actions` harness skeleton (section runner, exit codes).
- **T2.2 — ContextBuilder** (`ContextBuilder.cs` new, 598 lines + Inference→Core `ProjectReference` finally wired per §17): §13.4 XML blocks (`<world/> <flags> <quests> <dungeons> <themes> <quest_focus> <recent_dialog> <player> <progress/>`), deterministic LF/two-space format, self-closing leaves, truncation caps (flags tail-window, quests/dungeons head, recent-dialog tail, themes NEVER capped), XML escaping, `EstimateTokens` (caller-side ~600-budget alert is the engine's job — T2.7).
- **T2.3 — PromptTemplates + NpcProfile growth** (`PromptTemplates.cs` new, 104 lines; `NpcProfile.cs` edit): §13.3 dialog system prompt render (role/tone/flavor), the SHARED `ActionSchemaBlock` (chronicler/epilogue reuse — D8), `TownName = "Valoria"`; `NpcProfile` grew trailing optionals `Id/Role/ToneHint/ThinkingFlavor` (D5 — source-compatible).
- **T2.4 — NPC roster** (`assets/npcs.json` new + `NpcRoster.cs` new, 199 lines): the §7 10 NPCs (D6 ids: `guildmaster, innkeeper, inn_patron, barkeep, drunkard, veteran_patron, priest, castle_ruler, castle_warden, castle_sage`), beside-binary → dev walk-up resolution, private snake_case DTO, file entry order preserved.
- **T2.5 — Backend wiring** (ATOMIC interface growth — `IRaonBackend.cs`, `RaonOptions.cs`, both backends edited): `RaonTurnOptions(int? MaxTokens, uint? Seed)` optional trailing param on `ReplyAsync`; `RaonOptions.Grammar (GrammarSpec?)`; in-process → `DefaultSamplingPipeline` grammar handle + per-request sampling rebuild; sidecar → `--grammar <gbnf>` launch flag (D2 — one global grammar; per-request `seed` payload field shipped per D3).
- **T2.6 — RaonActionEngine** (`RaonActionEngine.cs` new, 351 lines): the §13.7 chain end-to-end — history build (system prompt heads) → fresh session per turn (D4) → buffered reply → parse AFTER think-strip → `ActionValidator.Validate` → ONE repair retry (RepairPrompt as a User turn + seed +1 + SAME session + SAME playerText) → D1 fallback (parse failure / zero sound actions → canned = profile's FIRST line; mixed array → sound subset survives). `RaonActionReply` record pins the six outcome fields. Empty/unclosed reply → immediate canned (NO repair — nothing to repair).
- **T2.7 — RequestAsync growth + D11 persistence hook** (`RaonDialogueEngine.cs` edit, 709 lines): `RequestAsync(mode, npcId, DialogContextInput, playerText, ValidationContext, ct)` over the shared backend; `SetDialogContext(day, save)` / `LoadDialog(npcId, file?)` hooks; successful turns append player+npc pair + invoke save (quest topics tag `QuestId` = first visible active quest — §13.5); failed/canned turns persist NOTHING; D12 caps 256 dialog / 512 quest-heavy (`QuestFocusTopics = ask_quest, request_work`); §18 budget alert at 600 tok. PLUS the backend-injection seam (deviation #2).
- **T2.8 — Golden harness live section** (`tests/LlmRpg.Inference.Headless/Program.cs` + `ActionGoldens.cs` edits): R1 structural opt-in (live section runs ONLY with explicit `--gpu/--device/--model/--native/--server/--mode`; bare `--actions` → `live-model: SKIPPED (no model)`), temp 0.2, 5 topics (farewell excluded), char bounds 1600/3200, `--npcs` subset (unknown id → exit 2), corpus under `GetTempPath()/opencode/m3-golden-corpus/<timestamp>/`, measurement basis = `UsedCannedFallback` turns / total, §20 <5% gate line + breakdown (parse-fail / validation-fail / no-text).

## §20 live measurement — recorded 2026-12-23 (BOTH runs, verbatim)

Owner directed the orchestrator to run the live checks this phase (card authors never run live turns). Two runs, same 50-turn budget (10 NPCs × 5 topics), same model/binaries.

### Run 1 — in-process (`--actions --gpu --device Vulkan1`) → exit 1, gate FAILED

```
[live] turns: 50 | parse-success: 2.0% | validate-success: 0.0% | repairs: 0 (0.0%) | INVALID-AFTER-REPAIR: 100.0% (§20 gate: <5%)
[live] invalid-after-repair breakdown: parse-fail 0, validation-fail 1, no-text 49
[live] failure corpus: /tmp/opencode/m3-golden-corpus/20261223-080529 (50 file(s))
```

Log: `/tmp/opencode/m3-live-run.log` (2436 lines). Turn 1 decoded (7658 ms) producing `[{"type":"take_item","item_id":"none","qty":0}]` + ~241 newline tokens; turns 2–50 died instantly (0–1 ms) with `LLamaDecodeError: InvalidInputBatch` — `init: the tokens of sequence 0 … X = 629 … Y = 0 … the sequence positions remain consecutive`.

### Run 2 — sidecar (`--actions --mode sidecar --server ~/.local/share/llm-rpg/raon-native/linux-x64/llama-server --gpu --device Vulkan1`) → exit 1, gate FAILED

```
[live] turns: 50 | parse-success: 66.0% | validate-success: 66.0% | repairs: 2 (4.0%) | INVALID-AFTER-REPAIR: 34.0% (§20 gate: <5%)
[live] invalid-after-repair breakdown: parse-fail 2, validation-fail 0, no-text 15
[live] failure corpus: /tmp/opencode/m3-golden-corpus/20261223-083159 (17 file(s))
```

Log: `/tmp/opencode/m3-sidecar-run.log` (570 lines). Server exited 137 at shutdown (the harness's Dispose kill — expected).

### What the sidecar run PROVED (mechanically sound end-to-end — first live sidecar run in the repo)

- Server healthy; `--grammar` flag accepted and the run executed with it; 4 slots with LCP prefix reuse (`f_sim_best` up to 0.963).
- **Latency inside §13.1's budget:** ok turns 0.6–1.2 s (prefill 1150–2400 tok/s; generation 80–95 tok/s); contexts 271–412 tok vs the ~600 budget.
- **D11 persistence live-proven:** `dialog persisted (day 1, quest 'q_thorn_of_the_forgotten_crypts_1')` on quest turns; `(unscoped)` on rumors.
- **The §13.7 repair chain live-proven:** 2 repairs accepted (`repair accepted (1 sound action(s), 0 dropped)`) — schema error → RepairPrompt → seed bump → sound action.

### Sidecar failure breakdown (34% = 17/50)

- **15 no-text (30%) = reasoning burn.** Engine log: `empty reply — canned fallback`; corpus: `(no raw text — no attempt received any chunks)`. Server timings confirm the cap was consumed: `eval time = 2690 ms / 256 tokens` on a burn turn. Burn turns took ~3.0 s (256 dialog cap) / ~5.9 s (512 quest cap) vs 0.6–1.2 s for ok turns (30–54 generated tokens). The fork server splits `reasoning_content` from `content`; the backend yields content only — on those turns the model spent the ENTIRE cap on reasoning and never emitted an answer. Persona-dependent: `castle_ruler` fails all 5 topics; Bran/Tam/Gorm/Pell/Hesta/warden fail greet+hint; innkeeper/priest/sage clean.
- **2 parse-fail (4%) = mid-string truncation:** `[{"type":"display_` and `[{"type":"display_dialog` — generation stopped mid-string. **A properly-enforced grammar should make this impossible** → grammar-enforcement suspicion (inline `--grammar` + reasoning interaction). Probe pending (T2.9).
- **0 validation failures** — every reply that parsed was schema-sound. Protocol discipline is solid; the failures are *reasoning discipline* and *grammar enforcement*, not action-protocol quality.
- **Projection:** `--reasoning-budget` cuts the 15 burns → residual 2/50 = **4% < 5% gate**, IF the truncation/grammar question resolves.

## Diagnosis — in-process failure (corrected with POC-1/session1 evidence)

The initial "cannot complete any multi-turn conversation" claim was OVER-stated; consulting `docs/plans/poc1.md` (Phase 6), `src/LlmRpg.Poc1/Chronicler/ChroniclerArcGenerator.cs`, `src/LlmRpg.Poc1/PocRuntimeConfig.cs` and `docs/research/session1.md` (§10–§11) corrects it. The real matrix:

| Shape | Status | Evidence |
|---|---|---|
| **Same-session continuation** (short follow-ups) | ✅ proven | spike §11.6 (3 turns, 348–395 ms/turn Vulkan) + POC-1 chronicler (5-call accumulating run, repairs included, in-process CPU) |
| **Fresh-session-per-turn on the shared context** (D4 / `RaonActionEngine` shape — what the live run used) | ❌ broken | turns 2–50: pos-0 batch vs accumulated memory module → `InvalidInputBatch`. Also breaks `AskAsync` **on NPC switch** (new executor on the dirty shared context — the town loop would die talking to a second NPC) |
| **Same-session repair with a large continuation** | ❌ broken | Blocker B forces the full §13.4 XML re-send as the "continuation" → ~295 tokens subtracted from the 256 cap → negative `RemainedTokens` → silent empty. The chronicler's SHORT repair instructions never went negative — that's why it survived |

Root mechanics: shared native `LLamaContext`/memory module in `InProcessRaonBackend`; stale `_isPromptRun`/`_pastTokensCount`/`_consumedTokensCount` in the vendored `InteractiveExecutor` (`third_party/llamasharp/LLama/LLamaInteractExecutor.cs` — never reset between calls) → the silent empty repair. Secondary: the in-process backend IGNORES `history` (IRaonBackend contract) — the §13.3 system prompt never reaches the model (`RaonActionEngine.cs:23-34` documents this); turn-1's unconditioned garbage (`take_item/none/qty 0`) vs the conditioned sidecar's 66% clean validates proves the conditioning gap's cost.

POC-1 empirical records to carry into the fix cards (`PocRuntimeConfig.cs`, commit `f540fda`):

- At cap 160 "the reply truncates to nothing … ~15 s of decoding wasted"; at **1024 the model emits a valid JSON action array** (verified, ~55 s/call CPU) — the chronicler cap was raised for thinking-heavy JSON authoring. §13.1's "9–17 chars reasoning" observation is dialog tasks with tiny prompts; JSON authoring reasons heavily.
- A seed-1 5-quest run hit `ContextOverflowException` on the final call at 4096 → chronicler context raised to 16384 (accumulating session).
- **Known model quirk since POC-1:** "Raon-1 nano RELIABLY mis-closes the FINAL quest's action array on this machine" (deterministic tails `..."}]]` / `..."}]` — repair can't self-correct). POC-1 built a bracket-balance text-surgery repair (`ChroniclerArcGenerator.RepairActionArrayTail`, ~L349–364) — **the proven fallback precedent if grammar enforcement proves broken**. Our 2 sidecar truncations are a different manifestation (stopped mid-string WITH grammar ON).
- session1 §11.8 caveats for the fix card: **recurrent-state memory** (`llama_memory_recurrent`, 19.27 MiB — any reset must cover it, not just KV); **warmup** (~5.5 s first Vulkan request → dummy generation on the loading screen — a T3.2 note); think strip-vs-preserve (scaffold strips; fork server defaults to `preserve_reasoning`).
- Fork `llama-server --help` (verified this session) confirms the tuning levers: `--reasoning-budget N` (-1 unrestricted, 0 immediate end, N>0 budget), `--reasoning-budget-message` (injected before the end-of-thinking tag when the budget runs out), `--reasoning-format`, `--reasoning-effort`, `--grammar-file`. The spike never used `--reasoning-budget`; our run used the default (unrestricted).

## Tuning round (T2.9 + transport retry) — §20 gate CLOSED for sidecar (post-handoff, 2026-12-23)

Owner-directed ("Tuning round first" — avoids edit conflicts with T2.10 on the backend files). The orchestrator ran EVERY live re-measure (owner channel — card authors ran no live turns). Two commits (`ad8e5ee` T2.9 → `d34f55c` retry) and four live runs close the §20 gate for the sidecar path. Chain now: `d34f55c` → `ad8e5ee` → `d17feca` (this handoff) → `28e6753` → …

### T2.9 — reasoning-budget wiring (committed `ad8e5ee`, 4 files, +48/−1)

`RaonOptions.ReasoningBudget (int?)` (null = unrestricted = byte-identical launch args) → `SidecarRaonBackend` launch flags `--reasoning-budget N` + a built-in `--reasoning-budget-message` constant ("Reasoning budget reached — stop thinking and write the answer now." — format-agnostic, deliberately NOT a CLI arg) → harness `--reasoning-budget N` arg → `LiveConfig` → the live section's `RaonOptions`. The budget VALUE is not pinned in code — the orchestrator tunes it via `--reasoning-budget N`. Verified: all four gates green; null adds zero args (byte-identical).

### Budget-64 re-measures (sidecar, 50 turns)

| Run | Command delta | INVALID-AFTER-REPAIR | Breakdown | Verdict |
|---|---|---|---|---|
| Probe (castle_ruler only) | `--npcs castle_ruler --reasoning-budget 64` | 0.0% (5/5 topics served) | — | budget fixed all 5 no-text burns |
| Run 1 (full) | `--reasoning-budget 64` | 14.0% | no-text 7, parse-fail 0 | 7× transient `HttpRequestException` |
| Run 2 (full, re-run) | `--reasoning-budget 64` | **4.0% ✓** | no-text 1, validation-fail 1 | 2× transient `HttpRequestException` |

Logs: `/tmp/opencode/m3-t29-probe.log`, `m3-t29-budget64.log`, `m3-t29-budget64-rerun.log` (corpus `20261223-160958`, 2 files). **Budget 64 fixed the actual model problem**: reasoning burns (15 → 0) AND mid-string truncations (2 → 0; parse-fail 0 in BOTH budget runs — the think-pressure was rushing the answer past the cap). The residual is entirely `HttpRequestException` — sporadic transport-level stale-pooled-connection failures (.NET won't auto-retry a non-idempotent POST). Server healthy throughout; failed requests never reached it (49 of 56 tasks processed); adjacent turns succeeded. The model-quality errors (`new_dungeon` schema quirk, a `shard_token` hallucination) are all repaired.

### T2.9 follow-up — transport retry (committed `d34f55c`, 1 file, +59/−10)

Owner-approved ("Add retry now"). `SidecarRaonBackend.ReplyAsync`'s send routes through a new `SendWithTransportRetryAsync(json, ct)`: a fresh `HttpRequestMessage` per attempt, catches **send-phase `HttpRequestException` only** (`when attempt < MaxTransportRetries && !ct.IsCancellationRequested`), logs `[sidecar] transient send failure (attempt N/3)`, 100 ms delay. Tunables `MaxTransportRetries = 2` + `TransportRetryDelayMs = 100` added to the T2.9 constants block. HTTP error STATUS is NOT retried (the caller surfaces it). Safe: the failed request never reached the server → no double-processing. Covers both the first-reply and repair-reply paths (both go through `ReplyAsync`).

### Retry re-measure (sidecar, budget 64, 50 turns) → §20 gate CLOSED

```
[live] turns: 50 | parse-success: 100.0% | validate-success: 100.0% | repairs: 8 (16.0%) | INVALID-AFTER-REPAIR: 0.0% (§20 gate: <5%)
[action-goldens] 7 section(s), 0 failure(s). OK
```

Log: `/tmp/opencode/m3-retry-budget64.log` (exit 0). **Retry fired 3× — all `attempt 1/3`** (the first retry succeeded every time; a second attempt was never needed). **Zero canned fallbacks, zero leaked `HttpRequestException`.** Repairs 6 → 8 (+2): the two turns that previously died on transport (sage/ask_quest no-text; ruler/request_work repair-reply-failed) now complete, and their first replies hit the same frequent `new_dungeon` quirk → they land as SUCCESSFUL repairs instead of invalid turns. All 8 repairs are `new_dungeon must be absent when dungeon is not 'new'` (the known model quirk, repaired every time).

**§20 gate result: CLOSED for sidecar — decisive pass (0.0% vs the <5% gate), stable across the retry.** parse-success 100% / validate-success 100%: at budget 64 the model's action-protocol discipline is perfect; the only recurring error is the `new_dungeon` schema quirk (16%), which repair always fixes. The number no longer swings on infrastructure luck.

### Grammar enforcement (deferred — optional robustness, not gate-blocking)

The 2 mid-string truncations (no-budget run) are gone at budget 64 (parse-fail 0), so the `--grammar-file` vs inline `--grammar` A/B probe is no longer gate-blocking — purely optional robustness. POC-1's `RepairActionArrayTail` bracket-balance text surgery remains the proven fallback if enforcement ever proves broken. Deferred to an orchestrator-side manual probe (not a card).

### In-process parity (T2.10) — RESOLVED post-handoff (see the T2.10 section below)

T2.10 shipped (committed `9b4d57b`): fork a1 + history honoring fixed all three bugs (bug 1 `InvalidInputBatch` eliminated, §13.3 conditioning works, repair reaches the model). In-process improved 100% → 30.0% invalid-after-repair. The residual is reasoning burns — in-process has no think-cap — a separate-axis follow-up. Full record in the "T2.10" section below.

## T2.10 — In-process backend §20 parity fix (committed `9b4d57b`, post-tuning-round, 2026-12-23)

Owner-confirmed design fork **a1** (fresh context per session). The original card subagent (`ses_d5c124f13ffec54PvniFZuFvaJ`) was **cancelled during recon** — the harness left the tree clean and auto-handed-off to a continuation (`ses_d5c0c8d0affesHA6HjG9gRCPcn`), which completed the card (the T2.7 cancellation precedent, deviation #3, recurred). The orchestrator verified it (full diff review + a no-leak check + all four gates re-run independently) and ran the live parity re-measure (owner channel). 3 files, +161/−100, all inside `src/LlmRpg.Inference/`. Chain now: `9b4d57b` (T2.10) → `782b079` (tuning record) → `d34f55c` (retry) → `ad8e5ee` (T2.9) → `d17feca` (this handoff) → `28e6753` (T2.8) → …

### What the fix does (fork a1 + history honoring)

- **Session-owned context:** `CreateSessionAsync` builds a fresh `LLamaContext` from shared `_weights`; `InProcessSession.Dispose()` disposes it; the backend `Dispose()` disposes weights only. Weights load once in `InitializeAsync`, followed by a transient create/dispose **load probe** that preserves init-time fail-fast (the Auto fallback chain). The old shared `_context` field is gone.
- **Per-turn reset:** `ReplyAsync` does `MemoryClear()` (KV **+** recurrent — the fork's `llama_memory_hybrid::clear` clears both `mem_attn` and `mem_recr`, so the 19.27 MiB recurrent state is covered) + a fresh `InteractiveExecutor`/`ChatSession` per call, so the §13.7 repair retry re-renders `repairHistory` from scratch on a clean context (bug 3 fixed). **No-leak verified:** `InteractiveExecutor`/`ChatSession`/`StatefulExecutorBase` are NOT `IDisposable`; only `LLamaContext` is a native handle, session-owned and disposed.
- **History honored (§13.3 delivery):** `history[0]` (System = the §13.3 prompt) replaces `npc.Persona`; the rolling record + `playerText` (§13.4) reach the model — sidecar parity. New `SeedHistory` helper. **Supersedes D4's "rolling record NOT re-sent in-process"** (deviation #11 below); `AskAsync` in-process moves to stateless-per-turn (scaffold retired T3.1).
- `BuildInferenceParams` unchanged (D3/D12 invariants intact). `IRaonBackend.cs` / `RaonActionEngine.cs` are doc-only updates (the "KNOWN LIMITATION" block → "HISTORY CONDITIONING").

### Live §20 parity re-measure (in-process, 50 turns, Vulkan1) → 100% → 30.0%

```
[live] turns: 50 | parse-success: 72.0% | validate-success: 70.0% | repairs: 1 (2.0%) | INVALID-AFTER-REPAIR: 30.0% (§20 gate: <5%)
[live] invalid-after-repair breakdown: parse-fail 0, validation-fail 1, no-text 14
[live] failure corpus: /tmp/opencode/m3-golden-corpus/20261223-175209 (15 file(s))
```

Log: `/tmp/opencode/m3-t210-parity.log` (exit 1 — the in-process gate is still open). Command: `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions --mode inprocess --gpu --device Vulkan1`. Backend confirmed in-process; **zero `InvalidInputBatch`, zero `ContextOverflow`, zero decode exceptions.**

**T2.10's fix scope DELIVERED (all three bugs):**
- **Bug 1 (shared-context collision) ELIMINATED** — zero `InvalidInputBatch` across all 50 turns (the original run died instantly on turns 2–50). Fork a1's per-session context + `MemoryClear` resolved it.
- **Bug 2 (§13.3 under-conditioning) FIXED** — parse-fail 0; the conditioned prompt reaches the model (the original unconditioned turn 1 emitted garbage `take_item/none/qty 0`).
- **Bug 3 (broken repair path) FIXED** — the repair prompt reaches the model and the retry re-renders on a clean context; 1 repair ran (2.0%).

**Residual 30% = reasoning burns (a SEPARATE axis — think-cap follow-up needed):**
- **no-text 14 (28%)** = the model burns the ENTIRE output cap on reasoning and never closes `</think>` → `ThinkStripper.Flush()` emits nothing → "empty reply — canned fallback" (14×). Corpus confirms `(no raw text — no attempt received any chunks)`. Burn turns ~3.4 s (256 dialog cap) / ~6.7–8.5 s (512 quest cap) vs ~0.6 s for ok turns — the cap-consumed signature.
- **validation-fail 1 (2%)** = one parsed-but-invalid turn.
- This mirrors the sidecar's NO-budget run (34% = 15 burns + 2 truncations) almost exactly. **In-process has NO `--reasoning-budget` equivalent** (T2.9's budget is a llama-server launch flag — sidecar-only). The sidecar needed budget 64 to kill its 15 burns; in-process has no such lever yet.

**Verdict:** T2.10 is scope-delivered + committed (bug 1/2/3 fixed, 100% → 30%). In-process parity **<5% is NOT yet met** — the residual is the think-cap axis, a follow-up (investigate the fork's in-process reasoning-budget API vs prompt/template-level reasoning control; the sidecar parity target is 0.0% at budget 64). The sidecar path remains the production-proven path (gate CLOSED 0.0%).

## Deviations / observations from the plan (record)

Kept deliberately, not papered over (the handoff convention):

1. **Per-card checkpoint commits** (`b60904c` T2.4 → `4714cb7` T2.5 → `7474bd2` T2.6 → `7e7653b` T2.7 → `28e6753` T2.8) instead of one phase commit — the orchestrator's flow decision this phase (owner-accepted); §2.4 ticks rode each checkpoint.
2. **T2.7 backend-injection seam:** public `RaonDialogueEngine(RaonOptions, IRaonBackend)` ctor — `_ownsBackend = false`, `StartAsync` adopts the injected backend. Exists for the harness's `SyntheticBackend` double; D11's TownGame-owns-one-engine still holds (the game path uses the 1-arg ctor).
3. **T2.7 subagent cancellation/auto-handoff** (the T2.7 card's subagent was cancelled mid-run; the orchestrator completed the card's remainder by hand — recorded when it happened).
4. **T2.8 judgment calls** (all implemented, all owner-visible): corpus under `GetTempPath()/opencode/m3-golden-corpus/<timestamp>/`; R1 opt-in = explicit flags ONLY (bare `--actions` never runs the live section); `--npcs <unknown-id>` → exit 2; `--npcs ""` → exit 2; temperature 0.2; 5 topics (farewell excluded — it closes the conversation); char bounds 1600 (dialog) / 3200 (quest-heavy); measurement basis = `UsedCannedFallback` turns / total.
5. **Sidecar grammar flag:** verified ACCEPTED + running in the live run (supersedes the earlier `--help`-only check) — but enforcement is SUSPECT (2 mid-string truncations with grammar ON); the `--grammar-file` probe is T2.9's item #2.
6. **Payload `seed`:** the engine sends the +1 bump on repair (log-verified: `repair retry (seed 1234 → 1235)`); server-side HONORING is unconfirmed — D3's recorded-deviation clause stays open.
7. **In-process §13.3-prompt limitation:** documented in `RaonActionEngine.cs:23-34` — `ReplyAsync` carries no systemPrompt parameter and `IRaonSession` is opaque, so the §13.3 prompt and the §13.7 repair prompt CANNOT reach the in-process model; the sidecar is the fully-conditioned path. **RESOLVED by T2.10 (`9b4d57b`):** in-process now honors `history` (sidecar parity); the doc block was rewritten to "HISTORY CONDITIONING".
8. **In-process multi-turn decode failure:** full diagnosis above — T2.10's scope (state lifecycle + repair path + §13.3 delivery). **FIXED by T2.10:** bug 1 (`InvalidInputBatch` turns 2–50) eliminated — zero occurrences in the parity re-measure; see the T2.10 section.
9. **`AskAsync` turn-2 staleness:** the same stale-counter issue likely affects the scaffold chat path on turn 2 — UNCONFIRMED (needs a live run; owner channel). Do not assume fixed.
10. **Harness `--noBuild` gotcha re-confirmed** (carried from phase 1): never pass `--noBuild` to the headless harness — it leaks into program args. `$?` after a pipe captures `tail`'s code, not the harness's.
11. **D4 supersession (T2.10):** the D4 invariant "rolling record is NOT re-sent per turn in-process" is **superseded** — fork a1 makes the in-process action path stateless-per-turn (full history re-rendered each call), for sidecar parity. Recorded per the handoff convention; `IRaonBackend.cs`/`RaonActionEngine.cs` doc comments updated to match.
12. **T2.10 by-products (follow-ups, not gate-blocking):** (a) `AskAsync` in-process moves from stateful accumulation to stateless-per-turn (scaffold retired T3.1); (b) `RaonDialogueEngine.cs` L272–274 + L572–574 describe the pre-T2.10 stateful behavior and are now inaccurate — left as-is (the file was on T2.10's don't-touch list); a follow-up card should correct them.
13. **In-process think-cap gap (T2.10 follow-up — the 30% residual):** the in-process backend has NO `--reasoning-budget` equivalent (T2.9's budget is a llama-server launch flag, sidecar-only), so 14 reasoning burns dominate the 30% residual. A think-cap mechanism is needed for in-process <5% parity; the sidecar parity target is 0.0% at budget 64. **Owner decision (2026-12-23): DEFER — proceed to phase 3** (sidecar is production-proven, gate CLOSED 0.0%; in-process 30% recorded as a known best-effort-fallback limitation). The owner also green-lit **turning `ContextSize` up to 32k** as a headroom/overflow lever for richer phase-3/M4 context — noted: raising context does **NOT** fix the burn residual (burns are the output-cap / reasoning-discipline axis; the context window is not the binding constraint in these runs — 271–412 tok vs the 4096 ceiling). If in-process parity is pursued later, the proven mechanism is the fork's reasoning-budget sampler (`common_reasoning_budget_init`, **exported from `libllama-common.so`**, no fork rebuild needed) P/Invoke'd into the vendored LLamaSharp sampler chain (`DefaultSamplingPipeline.CreateChain`); the grammar-optimization interaction is the tricky part.

## New API surface (reference for phase 3's prompts — do not re-derive or edit)

```csharp
// Inference/ActionGrammar.cs (T2.1)
public sealed record GrammarSpec(string Gbnf, string Root);
public static class ActionGrammar
{
    public const string Root = "root";
    public static GrammarSpec DialogArray { get; }   // eager think-aware DFA GBNF (§13.6)
}

// Inference/ContextBuilder.cs (T2.2) — §13.4 render; LF, two-space indent, trailing newline.
public sealed record DialogContextInput(
    CampaignMeta Meta, PartyFile Party, InventoryFile Inventory, WorldState World,
    StoryArcFile? Arc, IReadOnlyList<DialogTurn> RecentQuestDialog,
    string TopicId, string? FreeText, string? FocusDungeonId, DungeonState? FocusDungeonState);
public static class ContextBuilder
{
    public static string Build(DialogContextInput input);
    public static int EstimateTokens(string context);   // caller compares vs ~600 budget (§18 alert)
}

// Inference/PromptTemplates.cs (T2.3)
public static class PromptTemplates
{
    public const string TownName = "Valoria";
    public static string ActionSchemaBlock { get; }           // §13.3 shared schema rows
    public static string DialogSystemPrompt(NpcProfile npc);  // §13.3 render (role/tone/flavor)
}

// Inference/NpcProfile.cs (T2.3 growth — D5; trailing optionals keep old call sites compiling)
public sealed record NpcProfile(string Name, string Persona, IReadOnlyList<string> CannedLines,
    string? Id = null, string? Role = null, string? ToneHint = null, string? ThinkingFlavor = null);

// Inference/NpcRoster.cs (T2.4 — D6)
public static class NpcRoster
{
    public static IReadOnlyList<NpcProfile> Load(string path);   // malformed JSON throws
    public static IReadOnlyList<NpcProfile>? LoadDefault();     // beside-binary → dev walk-up; null when absent
}

// Inference/RaonOptions.cs (T2.5 addition; defaults UNCHANGED for the spike harness)
public GrammarSpec? Grammar { get; init; }   // null = unconstrained

// Inference/IRaonBackend.cs (T2.5 atomic growth — D3)
public sealed record RaonTurnOptions(int? MaxTokens = null, uint? Seed = null);
// ReplyAsync gained the optional trailing param: RaonTurnOptions? turn = null.
// Contract (T2.10 `9b4d57b`): BOTH backends honor `history` — in-process
// re-renders it per turn (session-owned context, stateless-per-turn); sidecar
// sends it verbatim. (Superseded the T2.5 "in-process IGNORES history" clause.)
// Streams yield ANSWER text only (reasoning stripped upstream — §13.1).

// Inference/RaonActionEngine.cs (T2.6)
public sealed record RaonActionReply(
    IReadOnlyList<GameAction> Actions,                        // SOUND subset to execute; EMPTY on fallback/parse-fail (D1)
    bool Repaired,                                            // repair retry ran AND was accepted
    bool UsedCannedFallback,                                  // parse-fail / backend-fail / empty / still-invalid-zero-sound
    string? FallbackText,                                     // profile's FIRST canned line (deterministic); null when no fallback
    string? RawText,                                          // LAST raw model text across attempts (corpus/debug artifact)
    IReadOnlyList<ActionValidationError>? Errors);            // null when accepted / no validation ran
public sealed class RaonActionEngine   // NOT disposable — shares backend+options, never owns them
{
    public RaonActionEngine(IRaonBackend backend, RaonOptions options);
    public Task<RaonActionReply> RequestAsync(NpcProfile npc, string systemPrompt, string userContext,
        IReadOnlyList<ChatTurn> history, ValidationContext validation, RaonTurnOptions turn,
        CancellationToken ct = default);
}
// Repair: RepairPrompt appended as a User turn + seed +1 (unchecked wrap at uint.MaxValue) + SAME session + SAME playerText.
// D4 shape: one turn = one FRESH session (CreateSessionAsync per call, disposed in finally).

// Inference/RaonDialogueEngine.cs (T2.7 growth)
public RaonDialogueEngine(RaonOptions options);                        // owns the backend (auto fallback chain)
public RaonDialogueEngine(RaonOptions options, IRaonBackend backend);  // injection seam (deviation #2; _ownsBackend=false)
public string? ActiveBackendName { get; }
public bool IsModelActive { get; }
public void RegisterNpc(NpcProfile npc);                                 // registry key = Id ?? Name (D5)
public Task StartAsync(CancellationToken cancellationToken = default);   // adopts an injected backend
public void SetDialogContext(int day, Action<DialogFile>? save);         // D11 — scene calls when the conversation opens
public void LoadDialog(string npcId, DialogFile? file);                  // null = fresh (D11; scene pre-reads ReadDialog)
public Task<RaonActionReply> RequestAsync(RaonMode mode, string npcId, DialogContextInput context,
    string playerText, ValidationContext validation, CancellationToken ct = default);
// mode != Dialog → NotSupportedException (M6, D8). Canned mode → registry-keyed cursor, persists NOTHING.
// Caps: DialogMaxTokens=256, QuestHeavyMaxTokens=512 (QuestFocusTopics = ask_quest, request_work — D12).
// §18 budget alert at ContextTokenBudget=600. Successful turns append player+npc pair + save (D11);
// quest topics tag QuestId = first visible active quest (§13.5). Failed turns persist nothing.

// Game-side config (pre-existing, T3.2 consumes): src/LlmRpg.Game/RaonRuntimeConfig.cs —
// LLMRPG_MODEL / LLMRPG_NATIVE / LLMRPG_SERVER / LLMRPG_BACKEND (auto|inprocess|sidecar|canned) /
// LLMRPG_GPU / LLMRPG_VULKAN_DEVICE / LLMRPG_THREADS. 1:1 mirror of PocRuntimeConfig.cs.
// NOTE: the game path sets Temperature 0.2 (D12 — RaonRuntimeConfig constant); RaonOptions' 0.1 default stays.

// tests/LlmRpg.Inference.Headless (T2.8) — live section invocation (owner/orchestrator channel only):
//   dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions --mode sidecar \
//     --server ~/.local/share/llm-rpg/raon-native/linux-x64/llama-server --gpu --device Vulkan1 [--npcs a,b]
```

## Orchestration conventions (carried from M2 + the plan §2)

One task card = one fresh `general` subagent (preamble + card verbatim + excerpts + decisions + these API notes); strictly sequential dispatch; subagents never commit — the orchestrator runs each card's Verify, ticks the §2.4 checklist as the card lands, commits per checkpoint, then writes this handoff and commits it separately. Owner feedback supersedes the plan (recorded here as deviations). **Live-model runs are the orchestrator's channel this phase** (owner decision 2026-12-23: "I run re-measures") — card authors never run live turns; each live run is logged (command, log path, corpus path, exit code, verbatim metrics).

## Fixture facts

- ActionValidatorTests: CampaignFactory temp-root pattern, fixed seed **12345**, default stub arc; target quest = index 0; all campaign-state ids DERIVED (never pinned).
- DialogMemoryTests + ActionExecutorTests: hand-built records / Guid-named temp roots under `GetTempPath()/opencode`, cleaned per section; zero `.tmp` assertions after writes.
- Golden harness synthetic sections run over `SyntheticBackend : IRaonBackend` (recorded Raon outputs + synthetic edge cases) — no model, no display.
- Live-run artifacts (throwaway, `/tmp/opencode`): in-process corpus `m3-golden-corpus/20261223-080529` (50 files), sidecar corpus `m3-golden-corpus/20261223-083159` (17 files); logs `m3-live-run.log`, `m3-sidecar-run.log`.
- No POC fixture dirs touched; no real XDG dir touched.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK (10.0.116). Suite count **39** (harness sections are not Core suites — §2.3).
- **Model paths (dev machine):** `~/.local/share/llm-rpg/models/raon-1-nano-Q4_K_M.gguf` (2.08 GB) + `~/.local/share/llm-rpg/raon-native/linux-x64/` (`libllama.so`, `llama-server` — KRAFTON fork, shallow-clone build per session1 §10.1).
- **3 Vulkan devices present** (Intel ARL, Intel Arc B580, NVIDIA RTX 5060 Ti); the owner's working pin is `--device Vulkan1` (default choice fails context creation).
- Sidecar spawn flags observed: `-m/--host/--port/-c/-ngl/--device/--temp/--presence-penalty/--seed/--grammar`; health-poll 503 while loading (`SidecarReadyTimeoutSeconds` 180); server exit 137 at Dispose-kill is EXPECTED.
- An unrelated `llama-server` (Qwen3.5-9B, port 1234) runs on this machine — port 8123 is the game's; never kill the other process.
- Phase 3 adds window runs (Xvfb `:9` protocol per §2.5); phases 1–2 and T2.9/T2.10 are fully headless.

## Next steps for the next session (phase 3 → phase 4 → M4)

1. Re-verify baseline: `git log --oneline -5` (expect `d34f55c` retry → `ad8e5ee` T2.9 → `d17feca` this handoff → `28e6753` T2.8 → `7e7653b` T2.7), `git status --porcelain` (clean), build green, **39 suites green**, `--mode canned` + bare `--actions` green.
2. ~~**T2.9 — §20 tuning round**~~ — **DONE** (committed `ad8e5ee` wiring + `d34f55c` transport retry; full record in the "Tuning round" section above). §20 gate **CLOSED for sidecar: 0.0% invalid-after-repair** (budget 64 + retry; parse/validate 100%, 8 repairs all the `new_dungeon` quirk). The grammar-enforcement probe is DEFERRED (optional robustness — parse-fail is 0 at budget 64). The empty→repair pin change was **NOT** needed — the residual was transport noise, not empty replies, so the pin stayed untouched (budget 64 + retry closed the gate without it).
3. ~~**T2.10 — in-process backend fix**~~ — **DONE** (committed `9b4d57b`, fork a1: session-owned context + per-turn `MemoryClear` + history honoring; full record in the "T2.10" section above). All three bugs fixed (bug 1 `InvalidInputBatch` eliminated — zero occurrences; §13.3 conditioning works — parse-fail 0; repair reaches the model); in-process 100% → 30.0% invalid-after-repair. **In-process <5% parity NOT met** — the residual is 14 reasoning burns (no in-process think-cap; deviation #13). **Owner decision (2026-12-23): DEFER think-cap → proceed to phase 3** (sidecar is production-proven, gate CLOSED 0.0%); the owner is ok with turning `ContextSize` up to 32k as a headroom/overflow lever (does NOT fix the burns). Carried caveats: warmup ~5.5 s first Vulkan request (T3.2 loading-screen note); per-turn context-creation latency vs the sidecar's ~0.6 s/turn (unmeasured).
4. Phase 3 (T3.1 scaffold retirement → T3.2 TownGame engine ownership + `RaonRuntimeConfig` wiring → T3.3 DialogScene → T3.4/T3.5 talk rows) — D10/D11/D12/D13/D15 + the API surface above; window protocol per §2.5. Then phase 4 (T4.1 40th suite, T4.2 playtest/live golden run/sign-off — the §20 number gets recorded at sign-off). Then M4 per `docs/plans/m4.md`.
5. Phase-2 cards reference: the API surface above (Inference signatures are FINAL for M3 — the T2.10 fix scope has landed, `9b4d57b`), D1–D15, and `src/LlmRpg.Inference/`'s stack (read `RaonActionEngine.cs` + `InProcessRaonBackend.cs` + `SidecarRaonBackend.cs` before dispatching anything that touches them).