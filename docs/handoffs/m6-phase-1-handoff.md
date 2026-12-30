# M6 handoff — Phase 1 complete (chronicler prompts + real arc generator + epilogue writer + campaign completion; 55 suites; Phase 2 next)

**Date:** 2026-12-24 · **Handed off after:** Phase 1 (T1.1–T1.5) · **Commit:** `62f16bb`
**Milestone status:** **M6 (story arc) IN PROGRESS — Phase 1 COMPLETE, Phase 2 (T2.1–T2.6) next.** All Phase 1 work is Core-only, headless and fixture-driven (no model, no window). `docs/plans/m6.md` §2.4: **T1.1–T1.5 `[x]`; T2.1–T3.2 unchecked.** No plan-header edits.
**Plan:** `docs/plans/m6.md` (§2.4 lines 115–127 tracking, §4 decisions D1–D15, §6 task cards T1.1–T3.2, §7 deferred scope). **Decisions D1–D15 owner-confirmed 2026-12-24 (all defaults as tabled)** — see Decisions below.
**Sources:** `docs/handoffs/m5-phase-5-handoff.md` (format mirror); `docs/handoffs/m6-session-handoff.md` (stale-plan reconciliation list); shipped Phase 1 sources `src/LlmRpg.Core/Story/{ChroniclerPrompts,ArcCallClient,ChroniclerArcGenerator,EpilogueWriter,CampaignCompletion}.cs` and their suites; tree at `62f16bb` (verified 2026-12-24).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performs NO actions itself — every action (builds, gates, probes, smokes, key injection, captures, process kills, file edits, commits, doc writes) is delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. **Carry this fact into every phase/milestone handoff.**

**Phase 1 ran FULLY DELEGATED** — no inline orchestrator action at any point: every card (T1.1–T1.5), the IsDue fix (`8322f8d`), every build/test gate, every verification, every file edit, every commit and this handoff were subagent work. The single recorded role deviation remains the M4 phase-3 initial inline verification; M4 phases 1–2, 4–5, all of M5, and M6 Phase 1 were fully delegated.

**Delegation conventions carried:** subagents NEVER commit; commits are delegated with an UNKNOWN-WRITER pre-flight (exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift; `git log --oneline -3` re-checked before every commit); sequential card dispatch (Phase 2 is strictly sequential: T2.1 → T2.2 → T2.3 → T2.4 → T2.5 → T2.6); no window by card authors; window runs are delegated to an action subagent (observation-only, Xvfb `:9`, fresh `--root /tmp/opencode/m6-<card>`, never `~/.local/share/llm-rpg`, never `:1`, never port 1234); handoff commits on its own right (plan rule 4).

## State at handoff

- **Date:** 2026-12-24. **HEAD:** `62f16bb` (`feat(m6): phase 1 — T1.5 ArcLifecycleTests (visibility + scaling + completion integration; 55 suites)`). **Working tree CLEAN** at `62f16bb` before this handoff doc (this doc commits separately after).
- **Build:** `dotnet build llm-rpg.slnx -c Release` → **Build succeeded, 0 Warning(s), 0 Error(s)**. **Tests:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → **`[runner] 55 suite(s), 0 failure(s). OK`**.
- **Suite progression (actual, rebased):** **50** (M5 sign-off) → **51** (T1.1 `ChroniclerPromptsTests`) → **52** (T1.2 `ChroniclerGeneratorTests`) → **53** (T1.3 `EpilogueWriterTests`) → **54** (T1.4 `CampaignCompletionTests`) → **55** (T1.5 `ArcLifecycleTests`). The IsDue fix (`8322f8d`) added no suite. Phase 2 (Game tier) adds no suites → holds **55**; T3.1 `M6AcceptanceTests` is the **56th** suite. The plan's "36 → 37 → … → 42" and T3.1's "42nd suite" are stale (plan NOT edited).
- **Inference:** Phase 1 has NO inference/model change; no window/GPU. M3/M4's `[action-goldens] 7 section(s)` + `[harness] OK` state untouched.
- **Commit chain this phase (oldest first):** `84f9db0` (M6 session handoff) → `db88e76` T1.1 → `98c2d1f` T1.2 → `59f5f0c` T1.3 → `96b09b2` T1.4 → `8322f8d` IsDue reconciliation fix (targets final story quest; no suite count change) → `62f16bb` T1.5. Base = M5 sign-off handoff `51f0581`.
- **Owner decisions D1–D15 CONFIRMED as tabled on 2026-12-24 (all defaults):**
  - **D1** (on corrected rationale: `LlmRpg.Inference` DOES reference `LlmRpg.Core` since M3 T2.2; generator/prompts/epilogue writer stay in `Core/Story` behind sync `IArcCallClient` because Core stays zero-dep + `Core.Tests` is Core-only + fixture suites).
  - **D2** sync seam; model-backed calls MUST run off the render thread.
  - **D3** new env `LLMRPG_ARC` = `auto` (default) | `chronicler` | `stub`; `auto`: canned/no resolvable model → instant stub else Chronicler behind loading screen; loading task re-checks `IsModelActive` after `StartAsync`.
  - **D4** creation never fails on the LLM path → stub fallback + toasts ("chronicler failed — stub arc written" / "no model — stub arc written"); epilogue failure never blocks completion.
  - **D5** arc length by game `SeedMix(seed, 999).NextInt(4, 9)` (written `SeededRng.Mix(seed, 999)`).
  - **D6** `MaxAttempts = 3`; attempt seed `Mix(Mix(seed, k), attempt)`; retry-before-lock; exhaustion → `ChroniclerGenerationException`.
  - **D7** reward gold `[0, 40·StatMultiplier(StoryLevel(k))]`; items from theme pool; retry then clamp/strip on final attempt.
  - **D8** normalization: `Giver = castle_ruler`, `Kind = story`, q1 visible/"active" vs 2..N hidden/"hidden", dungeon id `dg_{theme}_{k+1:00}`, quest id `^[a-z0-9_]{1,64}$` + unique else `q_{k+1}`, floors clamp 1..4 default 2, non-final `boss_id` null.
  - **D9** `EpilogueWriter` NEVER throws, single attempt, exactly one non-empty `display_dialog` else fallback referencing campaign name + party names + day + castle display name + final boss.
  - **D10** boss-first theme alignment + dungeon id rewrite `dg_{boss.ThemeId}_{N:00}`; final level `StoryLevel(N-1)`.
  - **D11** mid-arc "champion" bosses OUT of M6 (deferred M7+).
  - **D12** trigger = final STORY quest reaching status `"completed"` (Ruler turn-in), polled once per run in `TownGame.Update`; `_epilogueRunning` freezes autosave.
  - **D13** host-level read-only archive only (`Autosave` no-op when `Meta.Status == "completed"` or epilogue running; no repo guard; title markers + one-shot toast; op-level refusal deferred M7).
  - **D14** `CampaignLoadingScene` §5.1 line + per-quest progress lines "Quest {k} of {N} written…" + dim CPU note + inert Esc + stub fast path skips scene.
  - **D15** `create_dungeon`/`new_dungeon` parsed but ignored (factory carves).
- **Plan metadata convention:** only §2.4 card ticks rode card commits (`m6.md` T1.1 `db88e76`, T1.2 `98c2d1f`, T1.3 `59f5f0c`, T1.4 `96b09b2`, T1.5 `62f16bb`; `8322f8d` touched no plan line). This handoff touches NO plan file — one new file only: `docs/handoffs/m6-phase-1-handoff.md`.

## What phase 1 shipped

### T1.1 `db88e76` — ChroniclerPrompts (suite 50 → 51)

- **Files:** `src/LlmRpg.Core/Story/ChroniclerPrompts.cs` (new), `tests/LlmRpg.Core.Tests/ChroniclerPromptsTests.cs` (new); plan tick.
- Static class, ONE constants block: `ChroniclerSystemPrompt`, `EpilogueSystemPrompt`. Pure builders `Call1Context`, `QuestContext`, `EpilogueContext`; no catalog/IO/model imports; deterministic; empty-list safe; no full action-schema duplication (the T2.1 adapter composes the shared M3 `PromptTemplates.ActionSchemaBlock`; the system prompt carries the keywords `set_flag`/`add_quest`/`boss_id` and `display_dialog`).

### T1.2 `98c2d1f` — IArcCallClient seam + ChroniclerArcGenerator (suite 51 → 52)

- **Files:** `src/LlmRpg.Core/Story/ArcCallClient.cs` (new), `src/LlmRpg.Core/Story/ChroniclerArcGenerator.cs` (new), `tests/LlmRpg.Core.Tests/ChroniclerGeneratorTests.cs` (new), `src/LlmRpg.Poc1/Commands/CreateCommand.cs` (3-line type qualification only — see Deviations #1); plan tick.
- Seam record + interface; real `IArcGenerator`, ctor `(IArcCallClient, Action<string>? progress = null)`; `ChroniclerGenerationException` in the same file; stream-999 N draw; per-call seeds D6; call-1 castle pick + lock; middle/final quest contexts; final boss validation + D10 alignment; D8 normalization; D7 retry/clamp-strip; D15 ignore; progress lines; determinism. In-generator System.Text.Json parse/validate because shipped `ActionValidator` is dialog-mode only; accepted wire shape documented in the generator file header. Fake-client-only tests (no live model).

### T1.3 `59f5f0c` — EpilogueWriter (suite 52 → 53)

- **Files:** `src/LlmRpg.Core/Story/EpilogueWriter.cs` (new), `tests/LlmRpg.Core.Tests/EpilogueWriterTests.cs` (new); plan tick.
- `EpilogueInput` record; `Write` never throws; mode `"epilogue"`; seed `Mix(seed, 888)`; exactly one non-empty `display_dialog` else fallback template; guarded `CastleCatalog.All` lookup instead of throwing `ById` (unknown id → raw id string, still non-throwing); single attempt.

### T1.4 `96b09b2` + fix `8322f8d` — CampaignCompletion (suite 53 → 54)

- **Files:** `src/LlmRpg.Core/Story/CampaignCompletion.cs` (new), `tests/LlmRpg.Core.Tests/CampaignCompletionTests.cs` (new); plan tick in `96b09b2`.
- `IsDue`/`Complete`; `Complete` pure copy `Status = "completed"`, null → null. Initial committed version used literal `arc.Quests[^1]`; fixed in `8322f8d` to select the last `Kind == "story"` quest (see Deviations #6).

### T1.5 `62f16bb` — ArcLifecycleTests (suite 54 → 55)

- **Files:** `tests/LlmRpg.Core.Tests/ArcLifecycleTests.cs` (new); plan tick.
- Five sections: visibility; scaling (`StoryLevel`/`ThemeCatalog.V1`/floors); D8 via `QuestOps.IsTravelable`; completion integration (final story quest + trailing-side negative + persist/re-read + `Complete` round-trip); determinism (byte-identical `story/arc.json` + `world.json` across two Guid roots under `GetTempPath()/opencode`, no root-path leak, cleanup in `finally`).

## Deviations from the plan (record)

1. **T1.2 touched `src/LlmRpg.Poc1/Commands/CreateCommand.cs`** (3-line type qualification only, no behavior change) because the new `LlmRpg.Core.Story.ChroniclerArcGenerator` collided with the existing `LlmRpg.Poc1.Chronicler.ChroniclerArcGenerator` where both namespaces are imported. The session handoff's "no name clash" was wrong.
2. **T1.2 parse step implemented in-generator** via `System.Text.Json` against the `CampaignModels` field shape (`id`, `title`, `description`, `dungeon`, `floors`, `flags`, `reward`, `boss_id`; advisory `create_dungeon`/`new_dungeon` ignored) because shipped `ActionValidator` is dialog-mode only (rejects string-form `set_flag` and reserved `castle_variant`); `ActionValidator`/`ActionGrammar` untouched. Defensive extras: quest-id fallback appends `_2` suffix only if `q_{k+1}` collides with an already-used id; strict attempts also reject `qty < 1`.
3. **T1.2 floors adjudication:** D8 says clamp 1..4 / missing-invalid default 2 while the card test bullet said "out-of-band floors → default 2"; adjudicated per D8 — out-of-range integer clamps to 1..4; missing/non-integer → default 2; both tested.
4. **T1.3 unknown castle variant id** uses guarded `CastleCatalog.All` match (raw id as display fallback) instead of throwing `ById`, to satisfy D9 never-throw.
5. **T1.4 `Complete(null)` returns null defensively** (documented; not in the verify matrix).
6. **T1.4 IsDue reconciliation (`8322f8d`):** shipped M4 D5 arc shape appends 3 posted side quests (`Kind="side"`, `Visible=true`, `Status="hidden"`) AFTER the N story quests, so `arc.Quests[^1]` is always side quest `q_whispers_at_the_sunlit_inn` → false negative on final-story completion, false positive on side-quest completion. Fixed `IsDue` to select the last `Kind == "story"` quest; tests updated (`CampaignCompletionTests` + `ArcLifecycleTests` §4 with trailing-side negative). D12 intent = final story quest.
7. **T1.5 card wording reconciled to shipped M4:** "exactly ONE visible quest" → one visible STORY quest (posted side quests are `Visible=true`/`Status="hidden"`); "exactly quest 1's dungeon travelable" → only travelable STORY dungeon; posted side-quest inline dungeons are also travelable per refined D8/D2 (`QuestOps.IsTravelable` remains the single rule).
8. **Stale-plan corrections applied in dispatch (recorded):** baseline 50 suites not 36; M3/M4/M5 final handoffs are phase-4/5/5 not phase-6; `LlmRpg.Inference` references Core; `RaonRuntimeConfig.Build(bool)`; `BossCatalog` has no `ById`; `ActionValidator` dialog-only; suite rebased 51..55; `--scaffold` retired (M3 T3.1, exits 1) — `--grid`/`--explore` still exist.

## New API surface (exact — do NOT re-derive or edit)

```csharp
// src/LlmRpg.Core/Story/ChroniclerPrompts.cs (T1.1) — public static class ChroniclerPrompts
public const string ChroniclerSystemPrompt;   // keywords: set_flag / add_quest / boss_id
public const string EpilogueSystemPrompt;     // keyword: display_dialog
public static string Call1Context(string campaignName, string? premise, int arcLength,
    IReadOnlyList<string> castleCatalogLines);
public static string QuestContext(string campaignName, string? premise, string castleVariantLine,
    int questIndex, int arcLength, IReadOnlyList<string> priorQuestSummaries, int targetLevel,
    IReadOnlyList<string> themeLines, IReadOnlyList<string>? bossPoolLines, string rewardBand);
public static string EpilogueContext(string campaignName, string castleVariantLine,
    IReadOnlyList<string> partyNames, int day, string finalBossName,
    IReadOnlyList<string> questTitles);

// src/LlmRpg.Core/Story/ArcCallClient.cs (T1.2) — public sealed record + public interface
public sealed record ArcCallRequest(string Mode, string SystemPrompt, string Context, long Seed);
public interface IArcCallClient { string Request(ArcCallRequest request); }
// Mode = "chronicler" | "epilogue"; Request is synchronous, MAY block for the full model turn,
// MUST be called off the render thread (D2); returns raw JSON action-array text; throws on
// transport failure (generator retries within MaxAttempts = 3).

// src/LlmRpg.Core/Story/ChroniclerArcGenerator.cs (T1.2)
public sealed class ChroniclerGenerationException : Exception
{
    public int QuestIndex { get; }   // 0-based quest index whose call exhausted attempts
    public int Attempts { get; }     // attempts spent (MaxAttempts = 3)
    public ChroniclerGenerationException(int questIndex, int attempts, string reason);
}
public sealed class ChroniclerArcGenerator : IArcGenerator
{
    public ChroniclerArcGenerator(IArcCallClient client, Action<string>? progress = null);
    public StoryArcFile Generate(ArcRequest request);
}
// - Arc length N = new SeededRng(SeededRng.Mix(request.Seed, 999)).NextInt(4, 9) (D5).
// - Exactly N calls; call seed = SeededRng.Mix(SeededRng.Mix(request.Seed, k), attempt),
//   attempt 0..2; call 1 first action must be set_flag "castle_variant" (CastleCatalog id)
//   + exactly one add_quest; final call requires catalog boss_id (D10 alignment).
// - Progress callback fires after each successful call with "Quest {k+1} of {N} written…"
//   (U+2026 ellipsis; format "Quest {0} of {1} written…").
// - Accepted wire shape: array of objects with "type":
//     set_flag { "flag": string, "value": bool|string }  (advisory except call-1 castle pick)
//     add_quest { "quest": { id?, title, description, dungeon "dg_<theme>_<NN>", floors?,
//                           flags[1..4]{name,purpose(chest|door|teleport|monster),detail?},
//                           reward{gold,items[{item_id,qty}]?}, boss_id?, new_dungeon? } }
//     create_dungeon { ... }  (advisory, IGNORED — D15)
//   Unknown extra JSON fields tolerated; unknown action types / malformed JSON fail the attempt.
// - Exhaustion throws ChroniclerGenerationException (after MaxAttempts per call).

// src/LlmRpg.Core/Story/EpilogueWriter.cs (T1.3) — public sealed record + public static class
public sealed record EpilogueInput(long Seed, string CampaignName, string CastleVariantId,
    IReadOnlyList<string> PartyNames, int Day, string FinalBossName, IReadOnlyList<string> QuestTitles);
public static class EpilogueWriter
{
    public static string Write(IArcCallClient client, EpilogueInput input);
}
// Mode "epilogue"; seed SeededRng.Mix(input.Seed, 888); single attempt; NEVER throws;
// accepts exactly one action {"type":"display_dialog","text":"..."} (non-empty text),
// else deterministic fallback:
// "The tale of {campaign} closes on day {day}: {party} stood before {castle} and felled {boss}. The castle remembers."

// src/LlmRpg.Core/Story/CampaignCompletion.cs (T1.4 + 8322f8d) — public static class
public const string CompletedStatus = "completed";
public const string StoryKind = "story";
public static bool IsDue(WorldState world, StoryArcFile arc);   // final Kind=="story" quest's world entry Status=="completed"
public static CampaignMeta Complete(CampaignMeta meta);         // pure copy, Status="completed"; null -> null
```

**Carried shipped arc-shape fact (Phase 2/3):** `arc.Quests` = N story quests (`Kind="story"`, q1 visible/active, 2..N hidden/invisible, canonical `dg_{theme}_{k+1:00}`, final story quest carries `BossId`) followed by **3 posted side quests** (`Kind="side"`, `Visible=true`, `Status="hidden"`); `world.Quests` echoes the same order. **Final story quest = last `Kind=="story"` — NEVER use `arc.Quests[^1]` for story-final logic.** `CampaignFactory` writes `story/arc.json`, `world.json`, etc.; `QuestOps.IsTravelable` is the D8 rule.

## Phase 2 planning notes / corrected facts (embed in dispatch prompts)

**Phase 2 is strictly sequential: T2.1 → T2.2 → T2.3 → T2.4 → T2.5 → T2.6. Game tier adds no suites — suite count holds 55 until T3.1 (56th).**

- **T2.1 — `ChroniclerCallAdapter` + `RaonDialogueEngine` Chronicler/Epilogue branch:**
  - `RaonRuntimeConfig.Build(bool rosterLoaded)` — required bool (no zero-arg overload). `Grammar = rosterLoaded ? ActionGrammar.DialogArray : null` — a chronicler engine must NOT inherit the dialog array grammar unless intended.
  - `RaonDialogueEngine.RequestAsync(RaonMode mode, string npcId, DialogContextInput context, string playerText, ValidationContext validation, CancellationToken ct = default)` currently guards unregistered `npcId` (KeyNotFoundException) and empty `playerText` (ArgumentException) BEFORE the mode check, and non-`Dialog` modes throw `NotSupportedException` — grow the Chronicler/Epilogue branch BEFORE those guards or register a pseudo-NPC.
  - `RaonActionEngine.RequestAsync(NpcProfile npc, string systemPrompt, string userContext, IReadOnlyList<ChatTurn> history, ValidationContext validation, RaonTurnOptions turn, CancellationToken ct)` exists.
  - `RaonTurnOptions(int? MaxTokens = null, uint? Seed = null)`.
  - Adapter composes raw system = `request.SystemPrompt` + `PromptTemplates.ActionSchemaBlock` (single schema source; Game references Inference); raw context = `request.Context`; `RaonTurnOptions(MaxTokens: 512, Seed: (uint)(request.Seed & 0x7FFF_FFFF))`; `.GetAwaiter().GetResult()`; return `RaonActionReply.RawText` verbatim; empty/whitespace → throw `InvalidOperationException` (generator retries); no-model guard `!ModelAvailable` → `InvalidOperationException("no model")` immediately. `IsModelActive` at `RaonDialogueEngine.cs:136`.
  - Note: generator T1.2 does its own chronicler parse/validate, so the adapter's chronicler branch does not need the dialog validator; reconcile the chronicler-scoped `ValidationContext` / guard-before-mode details in the shipped engine.
- **T2.2 — `TownGame` plumbing:** `TownState.Arc` ALREADY EXISTS (`TownGame.cs:142`) and `TitleScene.TryLoadCampaign` already reads the five files all-or-nothing + `EvaluateQuests` — T2.2 should move/reuse that loader for the loading scene; `TownGame` ctor pushes `new TitleScene(this)` without storing a reference → add a field for `ReturnToTitle()`; `Autosave()` no-op when `Meta.Status == "completed"` or `_epilogueRunning`; correct stale `SaveRepository` note line refs (M6 note is **L437–439**, not L376–381).
- **T2.3 — `CampaignLoadingScene`:** consumes `ChroniclerArcGenerator` + `CampaignFactory.Create(Arc: generator)`; stub fallback `Arc: null` on `!ModelAvailable`/any exception (`ChroniclerGenerationException`) → status lines; progress callback from generator queues "Quest {k+1} of {N} written…"; Esc inert; `ExitRequested` false.
- **T2.4 — `TitleScene`:** `RaonRuntimeConfig` has no `ArcMode`/`LLMRPG_ARC` yet; `TitleScene` Continue row currently has NO status (`Continue — {name} (Day {day})`) — add `· completed`; load-old row shows `{status}` — append ` · read-only`; one-shot toast on loading completed campaign; beat Enter routing per D3; delegate loading to `_host.TryLoadCampaign`.
- **T2.5 — `ChronicleScene` overlay:** wrapped Dialogue-font full text (no typewriter), header "{campaignName} — Day {day} · the chronicle ends", Ruler placeholder frame + "{CastleCatalog.ById(castleVariantId).DisplayName} — the Ruler"; Enter/Esc → `host.ReturnToTitle()`; NEVER sets `ExitRequested`; no IO/model.
- **T2.6 — `TownGame` epilogue orchestration:** trigger poll in `Update()` once per run: loaded + `Meta.Status == "active"` + `Arc != null` + `CampaignCompletion.IsDue(World, Arc)`; `_epilogueRunning` freezes `Autosave`; background task builds `EpilogueInput` (final boss display name via `BossCatalog.All` lookup — **NO `BossCatalog.ById`**; final story quest = last `Kind=="story"`); fresh engine+adapter or D9 fallback if `!ModelAvailable`; drain: `Complete(meta)` → `WriteCampaignMeta` → update in-memory `Meta` → push `ChronicleScene`; pointer stays on completed campaign. Verified: M4 turn-in DOES update in-memory `TownState.World` (`CastleScene.TurnInQuest`: `QuestOps.TurnIn` → `state.World = world` + `Autosave`) — no M4 call-site edit needed. Smoke note: hand-set the FINAL STORY quest's world entry (last `Kind=="story"`, not `world.Quests[^1]`) to `"completed"`.
- **T3.1 — `M6AcceptanceTests`:** **56th** suite (plan's "42nd" is stale; baseline 50 → 56); full-lifecycle headless run must use the final story quest entry (trailing side quests trail).
- **T3.2 — playtest/README:** README suite count **50 → 56**, actual completion date; `--scaffold` launch is stale (retired M3; exits 1) — `--grid`/`--explore` exist; headless exit-1 paths valid.

## Fixture / environment notes

- **Phase 1 suites** are fixture-driven with fake `IArcCallClient`s (no live model, no DISPLAY/GPU): recorded requests assert Mode/SystemPrompt/Context/Seed; test workspaces use Guid-named temp roots under `Path.GetTempPath()/opencode`, cleaned per section.
- **Window/smoke protocol carried (Phase 2/3):** Xvfb **`:9` only — never `:1`**; fresh `--root /tmp/opencode/m6-<card>`; **port 1234 off-limits** (game sidecar 8123); `pkill -x LlmRpg.Game`, **never `-f`**; `set -o pipefail` in every shell chain; never pass `--noBuild`; settle 8–12 s; no window by card authors.
- **Model env (T2.x/T3.2):** `LLMRPG_BACKEND=auto|inprocess|sidecar|canned`; `LLMRPG_ARC=auto|chronicler|stub` is introduced by T2.4; CPU chronicler runs can take minutes behind the loading screen; 512-token cap includes the think block.

## Checklist status / next steps

- `docs/plans/m6.md` §2.4 (lines 115–127): **T1.1–T1.5 `[x]`**; **T2.1–T3.2 unchecked** (8 items). No plan-header edit.
- **Suite-count progression line:** 50 baseline → 51 → 52 → 53 → 54 → 55 (P2 holds 55) → 56 (T3.1).
- **Next:** dispatch **T2.1** (`ChroniclerCallAdapter` + `RaonDialogueEngine` branch) next; Phase 2 strictly sequential; after the Phase 2 completion commit, write and commit `docs/handoffs/m6-phase-2-handoff.md` on its own right. Phase 3 follows (`M6AcceptanceTests`, full-campaign real-model playtest, README, M6 sign-off → M7 next).
