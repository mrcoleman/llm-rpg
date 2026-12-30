# M6 handoff — Phase 2 complete (Game wiring: adapter, host plumbing, loading scene, title routing, chronicle overlay, epilogue orchestration; 55 suites; Phase 3 next)

**Date:** 2026-12-24 · **Handed off after:** Phase 2 (T2.1–T2.6) · **Commit:** `6c01f4c`
**Milestone status:** **M6 (story arc) IN PROGRESS — Phase 2 COMPLETE, Phase 3 (T3.1–T3.2) next.** `docs/plans/m6.md` §2.4: **T1.1–T2.6 `[x]`; T3.1–T3.2 unchecked.** No plan-header edits.
**Plan:** `docs/plans/m6.md` (§2.4 lines 115–127 tracking, §4 decisions D1–D15, §6 task cards T1.1–T3.2, §7 deferred scope). **D1–D15 confirmed 2026-12-24 as tabled** (all defaults; D1 corrected rationale) — see `docs/handoffs/m6-phase-1-handoff.md` for the full table; **no owner-decision changes occurred in Phase 2.**
**Sources:** `docs/handoffs/m6-phase-1-handoff.md` (format mirror + carried decisions/API); shipped Phase 2 sources `src/LlmRpg.Game/{ChroniclerCallAdapter,RaonRuntimeConfig,TownGame}.cs`, `src/LlmRpg.Game/Scenes/{CampaignLoadingScene,ChronicleScene,TitleScene,TownScene}.cs`, `src/LlmRpg.Inference/RaonDialogueEngine.cs`, `src/LlmRpg.Core/Story/{ChroniclerPrompts,ChroniclerArcGenerator,EpilogueWriter,CampaignCompletion}.cs`; tree at `6c01f4c` (verified 2026-12-24).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performs NO actions itself — every action (builds, gates, smokes, key injection, captures, process kills, file edits, commits, doc writes) is delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. **Carry this fact into every phase/milestone handoff.**

**Phase 2 ran FULLY DELEGATED** — every card (T2.1 → T2.6 strictly sequential), the cross-phase real-model fix (`c608a14`), every build/test gate, every Xvfb `:9` smoke and real-model diagnostic, every file edit, every commit and this handoff were subagent work. The single recorded role deviation remains the M4 phase-3 initial inline verification; M4 phases 1–2, 4–5, all of M5, M6 Phase 1 and M6 Phase 2 were fully delegated.

**Delegation conventions carried:** subagents NEVER commit; commits are delegated with an UNKNOWN-WRITER pre-flight (exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift; `git log --oneline -3` re-checked before every commit); sequential card dispatch; no window by card authors; window runs are delegated to an action subagent (observation-only, Xvfb `:9`, fresh `--root /tmp/opencode/m6-<card>`, never `~/.local/share/llm-rpg`, never `:1`, never port 1234); handoff commits on its own right (plan rule 4).

## State at handoff

- **Date:** 2026-12-24. **HEAD:** `6c01f4c` (`feat(m6): phase 2 — T2.6 TownGame epilogue orchestration (trigger poll + task + completion write; 55 suites)`). **Working tree CLEAN** at `6c01f4c` before this handoff doc (this doc commits separately after).
- **Build:** `dotnet build llm-rpg.slnx -c Release` → **Build succeeded, 0 Warning(s), 0 Error(s)**. **Tests:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → **`[runner] 55 suite(s), 0 failure(s). OK`**.
- **Suite progression (actual, rebased):** **50** (M5 sign-off) → 51 → 52 → 53 → 54 → 55 (Phase 1). **Phase 2 (Game tier) adds no suites → holds 55.** T3.1 `M6AcceptanceTests` is the **56th** suite (plan's "42nd"/"42" stale; plan NOT edited). Phase 3 README suite count is **50 → 56**.
- **Commit chain after the phase-1 handoff (`b4078b6`), oldest first:** `0d1372f` T2.1 → `2406e31` T2.2 → `07e6c3f` T2.3 → `c608a14` chronicler real-model fix (cross-phase) → `052c77d` T2.4 → `6679bb8` T2.5 → `6c01f4c` T2.6. Base = phase-1 handoff `b4078b6` (itself after `62f16bb` T1.5).
- **Plan metadata convention:** only §2.4 card ticks rode card commits (`m6.md` T2.1–T2.6 were ticked in their respective commits; `c608a14` touched no plan line). This handoff touches **NO plan file** — one new file only: `docs/handoffs/m6-phase-2-handoff.md`.

## What phase 2 shipped

### T2.1 `0d1372f` — ChroniclerCallAdapter + RaonDialogueEngine raw branch

- **Files:** `src/LlmRpg.Game/ChroniclerCallAdapter.cs` (new), `src/LlmRpg.Inference/RaonDialogueEngine.cs` (edit).
- **New public engine method:** `RequestRawAsync(RaonMode mode, string systemPrompt, string userContext, RaonTurnOptions turn, CancellationToken ct = default)` — one fresh backend session, history = single System turn, NO registry lookup/validation/repair/persistence; guards: disposed → `ObjectDisposedException`; mode not `Chronicler|Epilogue` → `ArgumentOutOfRangeException`; not started → `InvalidOperationException`; null args → `ArgumentNullException`; `_backend is null` → `InvalidOperationException("no model")`; backend exceptions propagate; returns `RaonActionReply` with empty Actions, `UsedCannedFallback: false`, `RawText` untrimmed. Pseudo profile `"chronicler"` never registered. Existing `RequestAsync` Dialog path and its non-Dialog `NotSupportedException` message unchanged (ActionGoldens §6 pin).
- **Adapter:** `sealed class ChroniclerCallAdapter : IArcCallClient, IDisposable`; ctor `(RaonDialogueEngine engine)` takes ownership (own `Dispose` disposes engine); `StartAsync(ct)` → engine `StartAsync`; `ModelAvailable => engine.IsModelActive`; `Request(ArcCallRequest)`: disposed/null guards, mode map (`"chronicler"|"epilogue"` else `ArgumentException`), `!ModelAvailable` → `InvalidOperationException("no model")`; chronicler raw system = `request.SystemPrompt + "\n\n" + PromptTemplates.ActionSchemaBlock + "\n\n" + ChroniclerPrompts.ChroniclerSchemaOverride + "\n"` (epilogue = prompt + schema block only); turn `new RaonTurnOptions(512, (uint)(request.Seed & 0x7FFF_FFFF))`; `.GetAwaiter().GetResult()`; `RawText` null/whitespace → `InvalidOperationException`; returns text verbatim. D2 worker-thread XML-doc contract.

### T2.2 `2406e31` — TownGame host plumbing

- **File:** `src/LlmRpg.Game/TownGame.cs`.
- `public bool TryLoadCampaign(string campaignId, out string? error)` — reads five files (campaign/party/inventory/world/arc) + `QuestOps.EvaluateQuests`, all-or-nothing, fills `TownState`; mirrors old TitleScene loader. `_titleScene` stored in ctor; `public void ReturnToTitle()` — pops until title is top, defensively re-pushes if empty, calls `_titleScene.Rebuild()`. `Autosave()` guard no-op when `Meta.Status == "completed"` (`CompletedStatus` const); T2.6 adds `_epilogueRunning` freeze. `TownState.Arc` already existed (M4).

### T2.3 `07e6c3f` — CampaignLoadingScene

- **File:** `src/LlmRpg.Game/Scenes/CampaignLoadingScene.cs` (new).
- Ctor `(TownGame host, string name, string? premise, Action<string>? onError)`; starts one `Task.Run` worker. Worker: `RaonRuntimeConfig.Build(rosterLoaded: true)` (shared `ActionGrammar.DialogArray`; roster irrelevant) → `ChroniclerCallAdapter(new RaonDialogueEngine(options))` + `StartAsync`; `!ModelAvailable` or setup failure → enqueue `"no model — stub arc written"` + stub `Create(Arc: null)`; else `ChroniclerArcGenerator(adapter, progress → ConcurrentQueue)` → `CampaignFactory.Create(Arc: generator)`; any generation exception → enqueue `"chronicler failed — stub arc written"` + stub `Create(Arc: null)`; stub creation failure → real error result. `Update` drains queue into capped 8-line oldest-first list, volatile result once → `host.TryLoadCampaign` → pop self + push `TownScene(host)`, or `onError?.Invoke` + pop. UI §5.1 line `"The chronicle is written… the castle takes shape"`, progress lines, dim `"on CPU this can take minutes"`; Esc inert; `ExitRequested => false`.

### T2.4 `052c77d` (+ `c608a14` fix) — TitleScene routing + archive display

- **Files:** `src/LlmRpg.Game/RaonRuntimeConfig.cs`, `src/LlmRpg.Game/Scenes/TitleScene.cs`, sanctioned extra `src/LlmRpg.Game/Scenes/TownScene.cs`.
- `internal enum ArcMode { Auto, Chronicler, Stub }`; `RaonRuntimeConfig.ResolveArcMode()` (`LLMRPG_ARC` case-insensitive; default/unknown → Auto; unknown logs `[arc] unknown LLMRPG_ARC '<raw>' — using auto`); `RaonRuntimeConfig.IsCannedBackend`; env docs updated (`LLMRPG_ARC`, `LLMRPG_THREADS`).
- TitleScene `WriteChronicle()` D3 routing: `useStub = Stub || (Auto && IsCannedBackend)` → sync stub `Create(Arc: null)` + `PushTown(StubToastText)` (`"stub arc — no model"`); else `SetMode(TopMenu)` + push `new CampaignLoadingScene(host, name, premise, onError: msg => _toasts.Add(msg))`. Private `TryLoadCampaign` deleted; 3 call sites use `_host.TryLoadCampaign`.
- Rebuild Continue row: `Continue — {name} (Day {d})` + `" · completed"` when `meta.Status == "completed"` (row stays enabled). EnterLoadOld rows: `{name} — Day {d} · {status} · Lv ~{avg}` with `" · read-only"` inserted right after status when completed (→ `· completed · read-only · Lv`). `ReadOnlyToastText` `"completed campaign — read-only archive (changes won't be saved)"` passed as TownScene `initialToast` on completed loads (Continue + load-old). `PushTown(string? initialToast = null)`.
- `TownScene(TownGame host, string? initialToast = null)` adds non-blank toast to its `ToastStack` (why: host draws top scene only → TitleScene toasts were hidden behind town).

### `c608a14` — Chronicler real-model fix (cross-phase; found in T2.4 smoke)

- **Files:** `src/LlmRpg.Core/Story/ChroniclerPrompts.cs`, `src/LlmRpg.Core/Story/ChroniclerArcGenerator.cs`, tests (`ChroniclerPromptsTests`, `ChroniclerGeneratorTests`).
- `ChroniclerPrompts.Call1Context` signature extended to `(string campaignName, string? premise, int arcLength, IReadOnlyList<string> castleCatalogLines, IReadOnlyList<string> themeLines, int targetLevel, string rewardBand)` (call 1 carries theme lines/item pools, target level, reward band).
- `ChroniclerSystemPrompt` strengthened (string castle value, two-digit `dg_<theme>_<NN>`, both call-1 actions); new `public const string ChroniclerSchemaOverride` appended by adapter AFTER shared block in chronicler mode only (string example `{"type":"set_flag","flag":"castle_variant","value":"fairy"}`, call-1 set_flag first + add_quest, allowed actions only/NEVER display_dialog/give_item/take_item/create_dungeon/complete_quest, final call MUST include `boss_id` e.g. `skeleton_warlord`); `FinalQuestLine` strengthened; generator call 1 passes themeLines/`StoryLevel(0)`/`ComposeRewardBand(0)`.
- `ChroniclerArcGenerator.NormalizeCatalogId` tolerantly strips over-escaped quote/backslash noise from call-1 castle pick + final `boss_id` (catalog membership still enforced).
- **Evidence:** real-model diagnostic (scratch `/tmp/opencode/m6-diag`, sidecar model) 4/4 seeds (12345, 7, 42, 2024) generated arcs with valid final bosses; game smoke B: 7 raw calls → 7 story quests, `Castle — Fairy Castle`, chronicler arc ≠ stub, final boss `skeleton_warlord`, exit 0.

### T2.5 `6679bb8` — ChronicleScene epilogue overlay

- **File:** `src/LlmRpg.Game/Scenes/ChronicleScene.cs` (new).
- Full-screen overlay: header `"{campaignName} — Day {day} · the chronicle ends"`, full wrapped narration (greedy `MeasureString` word wrap, NO typewriter in M6), Ruler placeholder `Panel` frame + `"{displayName} — the Ruler"` label (`CastleCatalog.ById` guarded catch `ArgumentException` → raw id; M7 art placeholder), `HintStrip` `"Enter/Esc: continue"`. Enter OR Esc edge via `UiKit.JustPressed` (previous keyboard seeded) → `_host.ReturnToTitle()` once; `ExitRequested => false` always; no IO/model.

### T2.6 `6c01f4c` — TownGame epilogue orchestration

- **File:** `src/LlmRpg.Game/TownGame.cs`.
- Update order: `ApplyCastlePersonaHints` → `TryStartEpilogue` → `DrainEpilogueResult` → keyboard/scene.Update. `TryStartEpilogue`: not running + `CampaignId` + `Meta.Status == "active"` + `Arc`/`World` non-null + `CampaignCompletion.IsDue(World, Arc)` → render-thread `EpilogueSnapshot` (campaign id, meta, name, day, castle variant, `EpilogueInput`: Seed=`meta.Seed`, active party names (`Party.Active` → `Character.Name`), story quest titles last `Kind=="story"` filter, final boss via `BossCatalog.All` lookup fallback raw id/`"the final foe"`) → `_epilogueRunning = true` → `Task.Run(RunEpilogueAsync)`.
- Worker `WriteEpilogueNarration`: `RaonRuntimeConfig.IsCannedBackend` → skip engine → `EpilogueWriter.Write(NoModelArcClient throwing, input)` D9 fallback; else fresh `RaonDialogueEngine(RaonRuntimeConfig.Build(rosterLoaded: true))` + `ChroniclerCallAdapter` → `StartAsync` → `ModelAvailable` check → `EpilogueWriter.Write(adapter, input)`; any failure → `NoModelArcClient` fallback; catches all; last volatile write `_epilogueNarration`.
- Drain (render thread, once): `CampaignCompletion.Complete(snapshot.Meta)` → `_repository.WriteCampaignMeta(id, completedMeta)` (try/catch logs while still updating/overlay) → update `_state.Meta` if campaign matches → push `new ChronicleScene(this, narration, name, day, variant)`; pointer unchanged; resets snapshot/narration/`_epilogueRunning`. `Autosave` no-ops when `_epilogueRunning` OR `Meta.Status == "completed"`.

## Deviations from the plan (record)

1. **T2.1 raw branch is a new `RaonDialogueEngine.RequestRawAsync`** instead of delegating to `RaonActionEngine` — shipped `ActionValidator` is dialog-only (rejects string `set_flag`/`castle_variant` and 40-word `display_dialog`) and its nested repair conflicts with D6/D9; no chronicler-scoped `ValidationContext`; `RequestAsync` non-Dialog throw/message retained verbatim (ActionGoldens §6 pin); pseudo profile `"chronicler"` never registered; adapter ctor stays `(RaonDialogueEngine)` and owns/disposes the engine.
2. **T2.2 `TownState.Arc` already existed** (M4) — no duplicate field; TitleScene private loader duplicated until T2.4.
3. **T2.4 sanctioned extra `TownScene.cs` edit** (optional `initialToast` ctor param) — top-scene-only rendering makes TitleScene toasts invisible over TownScene; stub toast shown on both sync-stub env paths (`LLMRPG_ARC=stub` and auto+canned) via TownScene `initialToast`; Continue `· completed`, load-old inserts ` · read-only` after status; `SetMode(TopMenu)` before pushing `CampaignLoadingScene` so failure toast lands on top menu; TitleScene loader deleted → host.
4. **`c608a14` chronicler real-model fix** (Call1Context signature extension, `ChroniclerSchemaOverride` const + adapter append, final `boss_id` / never-action prompt strengthening, `NormalizeCatalogId` tolerance) — discovered by T2.4 real-model smoke; all documented in commit.
5. **T2.5 guarded `CastleCatalog.ById`** (`ArgumentException` → raw id) + null-arg guards/layout hardening.
6. **T2.6 render-thread snapshot before `Task.Run`**; `NoModelArcClient` D9 fallback; `WriteCampaignMeta` try/catch logging; null-coalesced campaign name/variant; no M4 call-site edit needed; final story quest = last `Kind=="story"`; `BossCatalog.All` lookup (no `ById`).
7. **Environment/architecture findings:** `/tmp/opencode/xsend.py` is ABSENT — `/tmp/opencode/xhold.py <winid> focus <keys…>` is the working `:9` input helper (`xcap.py` as documented); fresh-engine chronicler/epilogue tasks create a second `RaonDialogueEngine` while the host engine already loaded the in-process native library → in-process init fails ("The library has already loaded, you can't change the configurations…") and falls back to sidecar llama-server 8123 (works when llama-server binary exists; on a machine with no sidecar binary the chronicler attempt would degrade to stub fallback even with a model — M7/inference follow-up); sidecar logs a non-fatal `common_fit_params: failed to fit params ... n_gpu_layers already set by user to 99` warning with Vulkan; POC1 `create` (stub) exited 1 in `PrintQuestLines` (index out of range at quest 5, after writing correct arc.json) — likely pre-existing M4 side-quest shape issue to reconcile in T3.2 regression expectations.

## New API surface (exact — do NOT re-derive or edit)

```csharp
// src/LlmRpg.Inference/RaonDialogueEngine.cs (T2.1; RaonMode has Dialog, Chronicler, Epilogue)
public async Task<RaonActionReply> RequestRawAsync(
    RaonMode mode, string systemPrompt, string userContext, RaonTurnOptions turn,
    CancellationToken ct = default);
// Guards: disposed -> ObjectDisposedException; mode not Chronicler|Epilogue ->
// ArgumentOutOfRangeException; !_started -> InvalidOperationException; null args ->
// ArgumentNullException; _backend is null -> InvalidOperationException("no model").
// Returns RaonActionReply([], Repaired:false, UsedCannedFallback:false, RawText:untrimmed raw|null).

// src/LlmRpg.Game/ChroniclerCallAdapter.cs (T2.1) — public sealed class : IArcCallClient, IDisposable
public ChroniclerCallAdapter(RaonDialogueEngine engine);   // takes ownership; Dispose disposes engine
public bool ModelAvailable { get; }                         // => engine.IsModelActive
public Task StartAsync(CancellationToken ct = default);
public string Request(ArcCallRequest request);              // blocking; D2 off-render-thread
public void Dispose();

// src/LlmRpg.Game/RaonRuntimeConfig.cs (T2.4) — internal enum + internal static class
internal enum ArcMode { Auto, Chronicler, Stub }
public static ArcMode ResolveArcMode();     // LLMRPG_ARC case-insensitive; default/unknown -> Auto
public static bool IsCannedBackend { get; } // ResolveBackendMode() == CannedOnly
public static RaonOptions Build(bool rosterLoaded); // unchanged signature

// src/LlmRpg.Game/TownGame.cs (T2.2/T2.6)
public bool TryLoadCampaign(string campaignId, out string? error);
public void ReturnToTitle();
public void Autosave();   // no-op when _epilogueRunning || Meta.Status == "completed"
// private orchestration: TryStartEpilogue / BuildEpilogueSnapshot / RunEpilogueAsync /
// WriteEpilogueNarration / DrainEpilogueResult / NoModelArcClient (private nested)

// src/LlmRpg.Game/Scenes/CampaignLoadingScene.cs (T2.3) — public sealed class : ITownScene
public CampaignLoadingScene(TownGame host, string name, string? premise, Action<string>? onError);
public bool ExitRequested => false;

// src/LlmRpg.Game/Scenes/ChronicleScene.cs (T2.5) — public sealed class : ITownScene
public ChronicleScene(TownGame host, string narration, string campaignName, int day,
    string castleVariantId);
public bool ExitRequested => false;

// src/LlmRpg.Game/Scenes/TownScene.cs (T2.4 sanctioned edit)
public TownScene(TownGame host, string? initialToast = null);

// src/LlmRpg.Game/Scenes/TitleScene.cs (T2.4) — markers/copy
// Continue: "Continue — {name} (Day {day})" + " · completed" (enabled)
// Load-old: "{name} — Day {day} · {status} · Lv ~{avg}" (" · read-only" after status when completed)
// ReadOnlyToastText = "completed campaign — read-only archive (changes won't be saved)"
// StubToastText = "stub arc — no model"; PushTown(string? initialToast = null)

// src/LlmRpg.Core/Story/ChroniclerPrompts.cs (T2.1/c608a14)
public const string ChroniclerSchemaOverride; // appended AFTER shared schema block (chronicler only)
public static string Call1Context(string campaignName, string? premise, int arcLength,
    IReadOnlyList<string> castleCatalogLines, IReadOnlyList<string> themeLines,
    int targetLevel, string rewardBand);   // EXTENDED signature (c608a14)

// src/LlmRpg.Core/Story/ChroniclerArcGenerator.cs (c608a14)
// private static string NormalizeCatalogId(string raw) — tolerant quote/backslash strip;
// catalog membership still enforced (castle pick + final boss_id).

// src/LlmRpg.Core/Story/EpilogueWriter.cs (T1.3, carried)
public sealed record EpilogueInput(long Seed, string CampaignName, string CastleVariantId,
    IReadOnlyList<string> PartyNames, int Day, string FinalBossName, IReadOnlyList<string> QuestTitles);
public static class EpilogueWriter { public static string Write(IArcCallClient client, EpilogueInput input); }

// src/LlmRpg.Core/Story/CampaignCompletion.cs (T1.4 + 8322f8d, carried)
public const string CompletedStatus = "completed";
public const string StoryKind = "story";
public static bool IsDue(WorldState world, StoryArcFile arc);
public static CampaignMeta Complete(CampaignMeta meta);
```

**Carried arc-shape fact:** `arc.Quests` = N story quests (`Kind="story"`, q1 visible/active, 2..N hidden/invisible) followed by 3 posted side quests (`Kind="side"`, `Visible=true`, `Status="hidden"`); `world.Quests` echoes the same order. **Final story quest = last `Kind=="story"` — NEVER `arc.Quests[^1]`.** `CampaignFactory` writes `story/arc.json`, `world.json`, etc.

## Smoke evidence (delegated, Xvfb `:9`, fresh temp roots)

- **T2.2 smoke:** title → stub campaign → town → exit 0; 11 JSON files valid.
- **T2.4 smoke matrix A/C/D + B real-model:** loading line, progress `1..7 of 7`, `Castle — Fairy Castle`, chronicler arc ≠ stub, final boss `skeleton_warlord`, exit 0; completed-campaign file hashes identical after read-only load; load-old marker shown.
- **T2.6 smoke (no-model fallback):** overlay header `"epi — Day 1 · the chronicle ends"`; narration `"The tale of epi closes on day 1: Corin Graystone, Hob Brackenhill, Sable Brackenhill, Sable Thistlewood stood before Sunken Palace and felled Plague King. The castle remembers."`; Ruler label `"Sunken Palace — the Ruler"`; Enter → title `Continue — epi (Day 1) · completed`; Continue → town read-only toast; exit 0; only `campaign.json` status changed, other files SHA-identical.
- **Real-model diagnostics** (scratch `/tmp/opencode/m6-diag`, not repo): 4/4 seeds valid arcs (see `c608a14` above).

## Phase 3 planning notes (embed in dispatch prompts for T3.1 / T3.2)

**Phase 3 is strictly sequential: T3.1 → T3.2. T3.1 adds the 56th suite; T3.2 edits README + handoff only (no new suites → holds 56).**

- **T3.1 — `tests/LlmRpg.Core.Tests/M6AcceptanceTests.cs` (56th suite; plan's "42nd"/"41→42" stale; baseline 50 → 56):**
  - Fake `IArcCallClient` fixtures; **write fixture replies against the accepted wire shape** (string castle id, two-digit `dg_<theme>_<NN>`, final `boss_id`; `Call1Context` has the NEW extended signature from `c608a14`).
  - Chronicler arc invariants: N 4–8 via `Mix(seed,999)`; castle ∈ catalog + locked; boss ∈ pool + theme aligned + dg_{boss.ThemeId}_{N:00}; D8 normalization incl. final story quest last `Kind=="story"` due to trailing side quests; retry + exhaustion (`ChroniclerGenerationException`).
  - `CampaignFactory` with fixture chronicler arc: `arc.json`/`world.json` shape — exactly one visible STORY quest (posted side quests visible+hidden), dungeon-index levels == `StoryLevel(k)`, D8 travelable = quest 1 story dungeon + posted side quests (use `QuestOps.IsTravelable`).
  - Ending: `IsDue` transitions (prompt keyed to final story quest; middle/side completions do not trigger), `Complete` + repo round-trip, `EpilogueWriter` happy + fallback (party names + day present both).
  - Determinism: same seed+fixture script → byte-identical `arc.json`; stub deterministic regression.
  - Full-lifecycle headless: create stub → `IsDue` false → simulate final story completion → `IsDue` true → `Complete` → re-read completed persists → pointer resolves.
  - Gate: record output tail (56 suites) as sign-off evidence.
- **T3.2 — playtest / README / sign-off:**
  - Real-model full campaign start→epilogue (chronicler arc; loading scene; turn-in chain; final boss; epilogue overlay; completed title row; read-only load; new campaign immediately). Model env `LLMRPG_ARC=chronicler` + `LLMRPG_GPU=99 LLMRPG_VULKAN_DEVICE=Vulkan1` (sidecar fallback works; allow minutes on CPU). §18/R2 arc-coherence review; no-model fallback run (canned → stub + toast); `LLMRPG_ARC=stub` forced path.
  - README: Layout rows + `"### M6 — story arc (done <date>)"` + env vars + status line — **suites 50→56** (not 36→42); `--scaffold` retired (M3) — `--grid`/`--explore` exist; headless exit-1 paths valid; POC1 `create` `PrintQuestLines` exit-1 observation to reconcile.
  - Final commit `feat(m6): story arc — M6 complete`; handoff `docs/handoffs/m6-phase-3-handoff.md` (M6 done → M7 next).

## Fixture / environment notes

- **Phase 2 adds no Core suites** — 55 holds until T3.1 (`M6AcceptanceTests`, 56th); T3.2 README records 56.
- **Model env:** `LLMRPG_BACKEND=auto|inprocess|sidecar|canned`; `LLMRPG_ARC=auto|chronicler|stub` (T2.4); CPU chronicler runs can take minutes behind the loading screen; 512-token cap includes the think block; `LLMRPG_THREADS` default 8; sidecar port **8123** (port 1234 off-limits).
- **Window/smoke protocol:** Xvfb **`:9` only — never `:1`**; fresh `--root /tmp/opencode/m6-<card>`; **`xhold.py <winid> focus <keys…>`** is the working input helper (`xsend.py` absent); `xcap.py` for captures; `pkill -x LlmRpg.Game`, never `-f`; `set -o pipefail`; never `--noBuild`; settle 8–12 s; no window by card authors; never `~/.local/share/llm-rpg`.
- **In-process native lib + second engine finding:** fresh chronicler/epilogue tasks fall back to sidecar llama-server 8123; if a machine has no sidecar binary, the chronicler attempt would degrade to stub fallback even with a model (M7/inference follow-up). Phase 3 needs a real model for the full playtest. Scratch diag under `/tmp/opencode/m6-diag` (not repo).
- **UNKNOWN-WRITER caution (carried):** re-check `git log --oneline -3` + `git status --porcelain` against the expected chain before EVERY commit. `.pi/` + `agent.md` are gitignored harness artifacts — leave alone.

## Checklist status / next steps

- `docs/plans/m6.md` §2.4 (lines 115–127): **T1.1–T2.6 `[x]`**; **T3.1–T3.2 unchecked** (2 items). No plan-header edit.
- **Suite-count progression line:** 50 baseline → 51 → 52 → 53 → 54 → 55 → 55 (P2 holds 55) → 56 (T3.1) → 56 (T3.2 README).
- **Next:** dispatch **T3.1** (`M6AcceptanceTests`, 56th suite) next; then **T3.2** (real-model full-campaign playtest + README + M6 sign-off); write and commit `docs/handoffs/m6-phase-3-handoff.md` on its own right; M6 done → M7 next.
