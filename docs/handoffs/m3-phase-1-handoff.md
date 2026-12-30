# M3 handoff — Phase 1 complete (core action protocol shipped; phase 2 next)

**Date:** 2026-12-22 · **Handed off after:** Phase 1 (T1.1–T1.4) · **Commit:** `97a6e0a`
**Plan:** `docs/plans/m3.md` (§2 delegation rules, §4 decisions D1–D15, §5 API sketch, §6 task cards, §7 deferred scope, Appendix A). **Decisions D1–D15 owner-confirmed 2026-12-22** via the owner's "start developing m3 and m4" instruction (= go-ahead to delegate; no owner amendments recorded — M4's D1–D12 confirm the same way when M4 opens).

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (**0 warnings / 0 errors**); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **39 suites, 0 failures** (suite progression 36 → 39 across phase 1: T1.1 → 37, T1.2 append → 37, T1.3 → 38, T1.4 → 39 — exactly the plan §2.3 progression). Canned harness `--mode canned` green.
- Commits (M3 chain): `9e47f5d` (`docs(plans): M3–M7 milestone plans` — the five untracked plan docs landed first) → `97a6e0a` (`feat(m3): phase 1 — core action protocol`; 9 files, +3729) → this handoff committed on its own right after (rule 4). Working tree clean on `main`; baseline chain below it: `df55c22` (M2 phase-6 handoff) → `4e4919b` → …
- §2.4 tracking checklist: **T1.1–T1.4 ticked `[x]`** (rode the phase commit, rule 5); T2.x–T4.x unticked.
- Phase 1 shipped M3's **headless Core half**: the §13.2 action protocol records, the §13.7 validator, the §13.2 executor (with the D1 M4 seam), and §13.5's dialog memory + its §5.2 persistence path. No Inference/Game files touched.

## What phase 1 shipped

- **T1.1 — GameAction records** (`src/LlmRpg.Core/Actions/GameAction.cs` new, `tests/…/ActionValidatorTests.cs` new — 37th suite): the §13.2 schema exactly per the §5 sketch — `ActionMood` enum (lowercase wire strings via the `SnakeCaseEnumConverter` precedent), abstract `GameAction` with `[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]` + 7 snake_case `[JsonDerivedType]` discriminators, the 7 sealed records, `FlagValue` (bare-token wire form via internal `FlagValueJsonConverter`; exactly-one-non-null enforced both directions), `QuestSpec`/`NewDungeonSpec`/`QuestFlagSpec` (reusing the persisted `QuestReward` + `FlagPurpose`). Suite: the A.3 jsonc example (comments stripped) round-trips — record values, mood mapping, FlagValue exclusivity, `new_dungeon` iff `dungeon == "new"`; malformed documents throw (per-case pinned).
- **T1.2 — ActionValidator** (`src/LlmRpg.Core/Actions/ActionValidator.cs` new — 725 lines, suite appended): `Validate(rawJsonArray, ValidationContext)` per §13.7 steps 1–4, dialog mode only. Document-level parse rejection (one `"parse"` error, `ActionIndex -1`, empty Actions); per-action schema + semantic collection with the sound actions surviving in `ActionResult.Actions` (D1's mixed-array rule); `RepairPrompt` = §13.7 step 4's exact wording from the first error (empty when Accepted). Full §13.2 table coverage (40-word cap via whitespace tokenizer, fence check, snake_case flag regex, `castle_variant` + string-value rejection, add_quest dungeon/flags/reward/boss rules, gold 0–2000, give/take catalog∪{gold,shards} + ownership bound, floors 1–4, complete_quest active+flags-fired precondition incl. the `Arc == null` rejection). One tunables block; pure; deterministic. Suite: every table row happy path + rejection, the corpus from the card's Verify list, adapted-A.3 clean validation against a CampaignFactory fixture, purity + determinism.
- **T1.3 — ActionExecutor** (`src/LlmRpg.Core/Actions/ActionExecutor.cs` new, `tests/…/ActionExecutorTests.cs` new — 38th suite): `Execute(actions, world, inventory, onDisplayDialog?)` — ordered, per-action isolation (every input action lands in exactly one of Applied/Rejected; order kept; `Applied.Count + Rejected.Count == actions.Count`). D1 M3 handlers: display_dialog (callback in array order), set_flag (append-if-absent, idempotent), give_item/take_item (compose `InventoryOps`; defensive ownership re-check), the three quest types → `RejectedAction("{type} arrives in M4")` — the grep-able seam M4's T2.3 swaps. Purity: Flags copied up front (Quests/Dungeons pass through); inventory composes into fresh instances. Threading + M4-hook XML docs carried (§13.2/§17).
- **T1.4 — Dialog memory** (`src/LlmRpg.Core/Models/DialogModels.cs` new, `src/LlmRpg.Core/Save/SaveRepository.cs` additive edit, `tests/…/DialogMemoryTests.cs` new — 39th suite): `DialogTurn(Who, Text, Day, QuestId?)` (Who = "player" | npc_id per §13.4's `<turn who>` contract), `QuestExcerpt`, `DialogFile` (`CurrentVersion = 1` const + `Fresh(npcId)` factory) + pure `DialogMemory.Append(file, turn, maxRolling, maxPerQuest)` (§13.5's two stores; oldest-out trims; unscoped turns touch Rolling only; caps THROW on ≤ 0 — the documented choice). Repo: `WriteDialog(campaignId, DialogFile)` (atomic via `WriteAtomically`; `dialog/` created lazily; file name = `file.NpcId` behind the existing id guard) + `ReadDialog(campaignId, npcId)` (**null on missing** — the documented deviation for D11's fresh NPC; corrupt throws `JsonException`, caller degrades).

## Deviations / observations from the plan (record)

Kept deliberately, not papered over (the handoff convention):

1. **T1.1 — BCL exception split:** the card said malformed documents "throw `JsonException`"; .NET 10 actually raises `NotSupportedException` for a MISSING `type` discriminator and `JsonException` for an UNKNOWN value (also bad FlagValue tokens / malformed enums). The suite pins the real per-case behavior; T1.2's validator catches both → one "parse" error. (Probed on .NET 10 before writing.)
2. **T1.1 — FlagValue wire shape:** the A.3 `value` is a BARE token (`true` / `"ramparts"`), not an object — internal converter owns (de)serialization; the `[property: JsonPropertyName]` attrs on its params are inert house-convention placeholders. Omitted `mood` serializes back as `"mood":null`; list-holding records compare by re-serialized JSON (CampaignModelsTests precedent).
3. **T1.2 — `castle_variant` coded `"semantic"`:** the card's Do bullet lists it under "Schema checks" but cites §13.7 step 3 — the step-3 citation won (§13.7 places the reserved-flag rejection in step 3); it short-circuits the value rules (one clear error). The string set_flag VALUE is `"schema"` (§13.6 grammar rule).
4. **T1.2 — `complete_quest` with `Arc == null` → rejected** ("flags cannot be verified without the story arc" — the §13.2 "else rejected" reading, orchestrator-sanctioned); a World quest id absent from the arc is rejected too (defensive — the factory echoes arc↔world 1:1).
5. **T1.2 — quest flag names are NOT snake_case-checked** (card-faithful: §13.2's table carries snake_case only on set_flag's flag row; add_quest's flag rule = count 1–4 + uniqueness). **set_flag does not enforce declared/quest-bound flags** (the card's Do list omits it; §13.2 lets free flags become lore flags — the declared-flag rule is M4's QuestOps domain). NB documented: STJ defaults a missing `purpose` key to `FlagPurpose.Chest` and a missing `gold` to 0 (undetectable per-action; the grammar guarantees both keys).
6. **T1.2 — conventions pinned:** parse `ActionIndex = -1`; `RepairPrompt = string.Empty` when Accepted; word count = whitespace-split (`Split((char[]?)null, RemoveEmptyEntries)`); "no markdown" = literal ` ``` ` substring absent (Ordinal); theme membership via `ThemeCatalog.V1` (Item/Boss catalogs use `All`); `ArgumentNullException` on null programmer input (house guard pattern).
7. **T1.2 — fixture adaptation:** the A.3 example's literal ids don't all exist in the stub campaign, so the clean-validation fixture adapts the id literals to the derived universe (`take_item sealed_letter → gold`; reward `ring_of_vigor → amber_ruby`; quest/dungeon ids derived from the factory fixture, seed 12345, target = quest 0 — the stub's deterministic crypt starter). Shape + dialog text stay verbatim. The clean ctx flips the target quest's declared flags into `World.Flags` (the A.3 narrative presupposes them — §13.2 precondition); both world shapes ship (`World` clean / `PlainWorld` for the flags-unset rejection). `sealed_letter` doubles as the unknown-id rejection fixture.
8. **T1.3 — zero-inventory-action pass-through:** the outcome's inventory is the INPUT instance when no give/take ran (records immutable — purity holds by construction; `ReferenceEquals` assertion pins it). A copy without any op would be waste (InventoryOps precedent).
9. **T1.3 — null `onDisplayDialog`:** dialog is Applied as a no-op ("dialog delivered") — the executor's contract ends at the callback boundary; the engine always supplies one. **set_flag value not persisted:** `WorldState.Flags` is names-only (§5.2), so the bool form records the name regardless; a null `FlagValue` (impossible from the wire) is a defensive throw → Rejected. **Defensive qty ≤ 0** throws → isolated Rejected (needed for currency consistency — `InventoryOps.AddGold/AddShards` treat 0 as a silent no-op). **Unknown catalog id on take_item** reports "exceeds the 0 owned" (mirrors the validator's `OwnedQuantity`; hand-built-array-only path). Expected rejections never take the exception path — only thrown handlers/callbacks/bounds produce `"{Type}: {message}"`.
10. **T1.4 — comment-only edits in `SaveRepository.cs`** beyond the additive methods: the file header's layout block gained the `dialog/<npc_id>.json` line, the stale "(… NOT needed for POC 1.)" parenthetical was replaced, and the SERIALIZATION/READERS/ID-GUARDS paragraphs + readers banner mention dialog/ReadDialog. `git diff` verified: all 8 deletions are comments, zero existing-method changes (74 insertions / 8 deletions).
11. **T1.4 — `DialogFile.Fresh(npcId)` factory + `CurrentVersion = 1` const** shipped (guidance: "the record ctor suffices, but document it" + "a convenience creation path" — both, `DungeonState.Spawn` precedent). **Append bounds THROW, not clamp** (caps ≥ 1 validated on EVERY call; a ≤ 0 cap would silently drop every turn — data-loss bug; house qty-guard precedent; cap == 1 boundary tested). **`ReadDialog` is the one reader returning null on missing** (D11 fresh NPC — documented deviation from the FileNotFoundException convention). Tests beyond the card's list (repo precedent): corrupt-file → `JsonException`, `"null"` document → `JsonException`, overwrite semantics, null guards, `CurrentVersion` pin.

## New API surface (reference for phase 2's prompts — do not re-derive or edit)

```csharp
// Core/Actions/GameAction.cs (T1.1) — the §13.2 records; ALL snake_case wire names.
public enum ActionMood { Neutral, Warm, Grim, Urgent, Amused, Fearful }   // lowercase wire strings
public abstract record GameAction;   // [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")] + 7 [JsonDerivedType]
public sealed record DisplayDialogAction(string Text, ActionMood? Mood = null) : GameAction;
public sealed record SetFlagAction(string Flag, FlagValue Value) : GameAction;
public sealed record FlagValue(bool? Bool, string? Str);   // bare-token wire form; exactly one non-null
public sealed record GiveItemAction(string ItemId, int Qty) : GameAction;      // "gold"/"shards" pseudo-ids
public sealed record TakeItemAction(string ItemId, int Qty) : GameAction;
public sealed record CreateDungeonAction(string ThemeId, int Floors, string? Name) : GameAction;
public sealed record AddQuestAction(QuestSpec Quest) : GameAction;
public sealed record CompleteQuestAction(string QuestId) : GameAction;
public sealed record QuestSpec(string Title, string Description, string Dungeon,
    NewDungeonSpec? NewDungeon, IReadOnlyList<QuestFlagSpec> Flags, QuestReward Reward, string? BossId);
public sealed record NewDungeonSpec(string ThemeId, int Floors);
public sealed record QuestFlagSpec(string Name, FlagPurpose Purpose, string Detail);
// Parse: JsonSerializer.Deserialize<GameAction[]>(json) — DEFAULT options (type-level converters).
// Malformed: NotSupportedException (missing "type") / JsonException (unknown type, bad tokens).

// Core/Actions/ActionValidator.cs (T1.2) — dialog mode only; NEVER throws on model input.
public sealed record ActionValidationError(string Code, string Message, int ActionIndex); // -1 = parse
public sealed record ActionResult(bool Accepted, IReadOnlyList<GameAction> Actions,
    IReadOnlyList<ActionValidationError> Errors, string RepairPrompt);
public sealed record ValidationContext(WorldState World, InventoryFile Inventory, StoryArcFile? Arc);
public static ActionResult Validate(string rawJsonArray, ValidationContext ctx);
// Accepted = zero errors; RepairPrompt empty when Accepted. Actions = the SOUND subset (mixed
// arrays: invalid dropped, sound kept in order — execute exactly ActionResult.Actions). Parse
// failure → Accepted false, empty Actions, one "parse" error. Errors[0] drives RepairPrompt:
// "Your last reply was invalid: {first error}. Reply with the JSON array only."

// Core/Actions/ActionExecutor.cs (T1.3) — PURE + ordered; the CALLER runs it on a worker task.
public sealed record AppliedAction(GameAction Action, string Detail);
public sealed record RejectedAction(GameAction Action, string Reason);
public sealed record ExecutionOutcome(WorldState World, InventoryFile Inventory,
    IReadOnlyList<AppliedAction> Applied, IReadOnlyList<RejectedAction> Rejected);
public static ExecutionOutcome Execute(IReadOnlyList<GameAction> actions, WorldState world,
    InventoryFile inventory, Action<DisplayDialogAction>? onDisplayDialog = null);
// Detail formats: "dialog delivered" | "flag '{name}' set" / "flag '{name}' already set" |
//   "gold +{qty}" / "shards +{qty}" / "item '{id}' ×{qty} added" | "gold -{qty}" / "shards -{qty}" /
//   "item '{id}' ×{qty} taken". Reason formats: "{type} arrives in M4" (add_quest/create_dungeon/
//   complete_quest — THE M4 seam, grep-able) | "take_item qty {qty} exceeds the {owned} owned" |
//   "{ExceptionTypeName}: {message}". Invariant: Applied.Count + Rejected.Count == actions.Count,
//   both lists keep input order, Action refs reference-identical. onDisplayDialog fires SYNCHRONOUSLY
//   on the calling (worker) task — buffer, never touch MonoGame objects.

// Core/Models/DialogModels.cs (T1.4) + Save/SaveRepository.cs (T1.4 edit).
public sealed record DialogTurn(string Who, string Text, int Day, string? QuestId = null); // Who = "player" | npc_id
public sealed record QuestExcerpt(string QuestId, IReadOnlyList<DialogTurn> Turns);        // first-use order
public sealed record DialogFile(int Version, string NpcId,
    IReadOnlyList<DialogTurn> Rolling, IReadOnlyList<QuestExcerpt> QuestExcerpts)
{ public const int CurrentVersion = 1; public static DialogFile Fresh(string npcId); }
public static class DialogMemory
{ public static DialogFile Append(DialogFile file, DialogTurn turn, int maxRolling, int maxPerQuest); }
    // PURE; oldest-out trims on BOTH stores; unscoped → Rolling only; caps THROW on ≤ 0.
// SaveRepository (instance methods, existing atomic writers):
public void WriteDialog(string campaignId, DialogFile dialog);    // file name = dialog.NpcId; dialog/ lazy
public DialogFile? ReadDialog(string campaignId, string npcId);   // null = missing (fresh NPC); corrupt THROWS
```

## Orchestration conventions (carried from M2 + the plan §2)

One task card = one fresh `general` subagent (preamble + card verbatim + excerpts + decisions + these API notes); strictly sequential dispatch; subagents never commit — the orchestrator runs each card's Verify, ticks the §2.4 checklist as the card lands, commits per phase (`feat(m3): phase N — <theme>`), then writes this handoff and commits it separately. Owner feedback supersedes the plan (recorded here as deviations).

## Fixture facts

- ActionValidatorTests: CampaignFactory temp-root pattern, fixed seed **12345**, default stub arc; target quest = index 0 (the stub's deterministic D10-active starter — a crypt-theme quest per the fixture derivation); all campaign-state ids DERIVED (never pinned). Adapted A.3 fixture: gold take (fixture owns 100 gold), `amber_ruby` reward item; `sealed_letter` = the unknown-id rejection case.
- DialogMemoryTests + ActionExecutorTests: hand-built records / Guid-named temp roots under `GetTempPath()/opencode`, cleaned per section; zero `.tmp` assertions after writes.
- No POC fixture dirs touched; no real XDG dir touched.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK (10.0.116). Suite count now **39**.
- **Harness arg gotcha (orchestrator-observed):** `dotnet run --project tests/LlmRpg.Inference.Headless … --noBuild -- <args>` leaks `--noBuild` into the program's args ("unknown arg") — run the headless harness WITHOUT `--noBuild` (`dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --mode canned`). The Core.Tests runner tolerates `--noBuild`.
- Phase 2 is fully headless (no DISPLAY, no model — the golden harness's synthetic sections; the live section is model-gated and the OWNER's channel). Playtest roots stay `/tmp/opencode/m3-<card>`.
- **UNKNOWN-WRITER caution (carried):** re-check `git log --oneline -3` + `git status --porcelain` against the expected chain before EVERY commit (chain verified at every card + every commit this phase — no recurrence).
- `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone.

## Next steps for the next session (phase 2 — inference action stack)

1. Re-verify baseline: `git log --oneline -5` (expect this handoff → `97a6e0a` → `9e47f5d` → `df55c22`), `git status --porcelain` (clean), build green, **39 suites green**, `--mode canned` harness green.
2. Dispatch phase 2 strictly sequential: T2.1 (ActionGrammar + `--actions` harness skeleton) → T2.2 (ContextBuilder + the Inference→Core project reference) → T2.3 (PromptTemplates + NpcProfile growth) → T2.4 (assets/npcs.json + NpcRoster) → T2.5 (backend wiring — ATOMIC interface growth) → T2.6 (RaonActionEngine) → T2.7 (RequestAsync growth + persistence hook) → T2.8 (live-model golden section — model-gated, owner runs it). Suite count stays **39** (harness sections are not Core suites — plan §2.3).
3. Phase-2 cards reference: the API surface above (records/validator/executor/dialog-memory signatures are FINAL for M3), D2/D3/D4/D5/D6/D12/D14 decisions, and `src/LlmRpg.Inference/`'s existing stack (IRaonBackend, both backends, RaonDialogueEngine, ThinkStripper, RaonChatTransform, RaonOptions — read before dispatching T2.5).