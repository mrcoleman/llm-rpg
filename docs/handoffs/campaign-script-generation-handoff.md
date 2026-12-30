# Campaign Script State-Machine + Generation Hardening Handoff

Date: 2026-12-27

## Goal of this work

Replace live per-turn LLM dialogue with pre-generated campaign content:
- LLM is loaded only while creating a new campaign.
- Campaign is an explicit state machine stored in `story/script.json`.
- NPC dialogue is pre-generated for every state and displayed without options.
- Side quests are independent state machines with their own dialogue, dungeons, rewards, and Points of Interest.
- Epilogue is pre-generated at campaign creation.
- PoI tiles trigger scripted dialogue and optional encounters.
- Real-model generation was probed repeatedly and hardened against actual Gemma 4 E2B output failures.
- Detailed generation logging was added.

Design spec: [`docs/design/campaign-script-state-machine.md`](../design/campaign-script-state-machine.md).

## Major implemented pieces

### Data model / saves
- `src/LlmRpg.Core/Models/ScriptModels.cs` — `CampaignScript`, `ScriptState`, `ScriptDialogue`, `ScriptTransition`, `ScriptNpc`, `SideQuestScript`, `SideQuestState`, `SideQuestDungeon`, `PoiDef`.
- `WorldState.current_state` + `QuestEntry.state` added in `CampaignModels.cs`.
- `FlagDecl.encounter` optional field for POI encounters.
- `SaveRepository.WriteScript` / `ReadScript` for `story/script.json`.
- Campaign files now include `story/script.json` on the generated path.
- Old saves were deleted and are unsupported (no migration).

### Runtime state machine
- `src/LlmRpg.Core/Story/ScriptOps.cs`
  - `SelectDialogue`: side-quest dialogue overrides main-state dialogue; flag conditions; hidden offer logic; available-from-state gating.
  - `ApplyDialogue`: starts side quests, advances via `next_state`, completes side quests and grants rewards once, then runs `Advance`.
  - `Advance`: flag-driven transitions for main/side machines; story quest completion/reward and successor activation; `CampaignCompleted` on ending state.
  - `EpilogueText` fills `{day}`; `IsCampaignComplete`.
- `TownGame` no longer owns/starts a dialogue engine or live epilogue worker. It loads `TownState.Script` and completes the campaign from the script ending state.
- `CampaignFactory` generated-script path carves side-quest dungeons, resolves their IDs into `script.json`, builds world entries, writes script/world/arc/pointer. Legacy `Script == null` path preserved for existing tests/stub fixtures.

### Generation pipeline
- `src/LlmRpg.Core/Story/CampaignScriptGenerator.cs`
  - Phases: outline → NPC personalities → story quests (1 call/chapter) → main state machine → per-state main dialogue → side quests (structure + per-state/POI dialogue) → epilogue.
  - Retries each model call once; second failure throws `CampaignGenerationException`.
  - Tolerant parsing/normalization added after real-model probes:
    - NPC ids resolved from display names/roles.
    - JSON extraction/repair: balanced first object extraction, missing closers, missing key quotes, orphan paragraph strings, trailing commentary/tool-call markers.
    - State machine normalization: missing story-quest states inserted, ending appended, unknown targets/flags dropped, state ids cleaned, progression transitions repaired, ending quest ids cleared.
    - Story quest tolerances: hoisted fields, null/unknown theme fallback, unknown flag purpose fallback, missing flags/reward fallback, string reward items, boss fallback.
    - Side quest tolerances: default dungeon/theme/floors, giver/available-state fallbacks, duplicate state ids skipped, undeclared flags synthesized, campaign-wide flag collisions renamed, complete-state fallback, reward item string fallback.
    - Main dialogue: batch call per state; ignores unknown/duplicate NPC entries; **missing NPCs are regenerated individually**.
    - Side quest dialogue: one small call per state and per POI using a single `"text"` field with `\n\n` paragraph separation.
    - Main dialogue token cap reduced to 5000 to curb runaway repetition.
- `src/LlmRpg.Core/Story/ScriptPrompts.cs` — all phase prompts including no-commentary/exact-NPC-id instructions and single-text side dialogue formats.
- `src/LlmRpg.Core/Story/StubScriptGenerator.cs` — deterministic script builder for tests/stub path.
- `src/LlmRpg.Game/Scenes/CampaignLoadingScene.cs` — runs generation worker, uses JSON grammar, startup retries, error panel + quit on failure, detailed logging to stdout and `<save-root>/logs/campaign-generation.log`.
- `src/LlmRpg.Inference/ActionGrammar.cs` — `JsonObject` / `JsonObjectNoThink` generic JSON grammar for script generation.
- `src/LlmRpg.Game/ChroniclerCallAdapter.cs` / `RaonRuntimeConfig.cs` — optional logging, `jsonGrammar` option, max-token override support.

### Dialogue UI / removed flows
- `DialogScene` rewritten as a presentation-only scene:
  - NPC dialogue selection from script; fallback canned line.
  - Full-height taller text panel; paging with Enter/Space/Right, Left back, Esc close.
  - Applies dialogue outcome on close, persists world/inventory, autosaves.
  - Supports arbitrary/POI dialogue via `(host, title, paragraphs, onClosed)`.
- Removed tavern request board row/flow and castle story-quest turn-in subview; Ruler row directly talks. `QuestJournalScene` joins script side quests.

### Points of Interest
- `TileCode.PointOfInterest` (`P`), `FlagPurpose.Poi` (`poi`), `TileEventKind.PointOfInterest`.
- `QuestBinder` paints `P` and writes placement with optional encounter party.
- `DungeonRunner` emits POI event; `SimulateVictory` clears POI and fires flag; `ResolveMonsterPartyId` handles POI encounter.
- `DiveScene` shows POI dialogue, starts encounter battle when configured, and resolves/clears the POI on close/victory.
- `RaycastView` procedural POI billboard + optional `themes/{theme}/poi_marker.png`; `DiveChart` purple POI markers.
- Asset pipeline updated with `poi_marker` kind/spec for all 3 theme packs; actual PNGs still pending (fallback art is active).

## Real-model probe findings (Gemma 4 E2B via Vulkan)

Probe harness (outside repo, not committed): `/tmp/opencode/genprobe/`.
Logs: `/tmp/opencode/genprobe/out/logs/campaign-generation-{1..13}.log`.
Generated campaigns: `/tmp/opencode/genprobe/out/run*`.

We ran 13 probes. The model was the default `gemma-4-E2B_q4_0-it.gguf` (note: `RaonRuntimeConfig.ResolveModelPath` prefers Gemma when the file exists). Notable observed failures and fixes:

1. **NPC ids emitted as display names** (`Bran`, `The Ruler`) → resolver maps name/role to canonical id.
2. **Malformed/truncated JSON**: missing braces, `"transitions:[]` key quote, `<tool_call|>` + verification essays after JSON, repeated root fragments → extraction/repair logic.
3. **State machine**: missing story states/ending, unknown transition targets, apostrophes in state ids, empty `to`, ending state with quest id → normalization.
4. **Story quests**: flags with purpose `item`, hoisted fields outside `quest`, null theme, string reward items, missing flags/reward → tolerant parsing/fallbacks.
5. **Main dialogue**: omitted NPCs, duplicates, extra `npc_id: "state_1"`/monster entries, occasional runaway repeated outputs → ignore extras/duplicates, per-NPC fallback, token cap 5000.
6. **Side quests**: invalid `available_from_state`, mega-call dialogue collapsing all state objects into one, malformed structure (null dungeon refs, missing theme/floors/flags, duplicate state ids, no complete state, string reward items, colliding flags) → normalization + per-state/per-POI small calls.
7. **Performance**: Gemma probes took ~3–7 minutes per campaign depending on chapter/state count; occasional individual calls took 60–90s due model looping.

### Successful probe
- **Run 11** completed all phases and factory creation: `FACTORY SUCCESS: campaignId=campaign_0000083f`, 7 story quests, 8 states, 3 side quests, in 263.6s.

### Latest state caveat
- Run 13 initially failed at main state-machine due empty transition `to`; fixed.
- Re-run 13 then failed in per-NPC main dialogue when Gemma emitted `{"text":"para1","\n\npara2"}` (orphan string after `text`). The parser now folds orphan text strings into `text` and a regression test covers it.
- The final live probe after that orphan-text fix was interrupted by the user; it is unit-tested but not yet re-confirmed end-to-end with the real model.

## Verification status

- `dotnet build llm-rpg.slnx -c Release` → 0 warnings / 0 errors.
- `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → 68 suites, 0 failures.
- `tests/LlmRpg.Core.Tests/CampaignScriptTests.cs` includes tests for:
  - generation phases + persistence,
  - story state advancement/rewards,
  - side-quest state flow/reward,
  - POI dungeon placement,
  - missing story-state repair,
  - malformed state-machine JSON repair,
  - flattened story quests/null theme/noisy dialogues/minimal side quests/orphan side paragraphs,
  - missing NPC dialogue regenerated individually,
  - retry/second-failure behavior.

## Key gotchas for next session

- **Gemma output is not reliably grammar-constrained in practice.** Despite `ActionGrammar.JsonObjectNoThink`, probes produced commentary, tool-call markers, and invalid JSON. Keep tolerant parsing/repair; consider investigating why grammar isn't enforced for Gemma or whether using Raon/sidecar is preferable for generation.
- **Memory/context**: main state dialogue batch calls can be very long/slow; per-state batch + per-NPC fallback is current strategy. Side quests with many states produce many calls; prompt could be simplified to cap side states at ~4.
- **The `CampaignScriptGenerator` code has many fallbacks.** If continuing, prefer cleaning up/simplifying prompts and adding a small contract test for each repair path rather than adding more ad-hoc fallbacks.
- **Legacy live-dialogue code still exists** (`RaonActionEngine`, `ActionValidator`, old `ChroniclerArcGenerator`, `EpilogueWriter`, dialog memory) and is still used by old unit tests; gameplay no longer calls it.
- **Stub path**: `CampaignFactory` with `Script == null` preserves the old side-quest seeding behavior and does not write `script.json`; Game loading requires `script.json` now.
- **POI marker PNGs are not generated yet**; fallback procedurally renders. Run theme CLI `generate` when ready (asset lists/manifests already contain `poi_marker`).
- **Settings overrides** are stored on `TownGame` and passed to the one-shot generation engine; there is no persistent settings file.
- **Logging**: game generation logs go to `<save-root>/logs/campaign-generation.log`; error screen mentions `logs/campaign-generation.log`. Probe logs live under `/tmp/opencode/genprobe/out/logs/` and may be cleared on reboot.
- **No commits were made** in this session. The workspace already had many uncommitted changes from prior work; do not revert them.

## Suggested next steps

1. Run one or two fresh real-model probes after the latest orphan-text repair to confirm success and measure time/reliability on both Gemma and Raon (Raon needs native/sidecar path configured; probe failed to resolve sidecar because its local options didn't replicate `RaonRuntimeConfig.ResolveSidecarPath`).
2. Consider simplifying side-quest structure output (fewer states, simpler schema) to reduce generation time and repair frequency.
3. Investigate Gemma grammar enforcement and why the model emits reasoning/tool-call markers outside the JSON grammar.
4. Generate `poi_marker.png` assets for all theme packs.
5. Optional cleanup: remove dead legacy live-dialogue paths/tests once no longer wanted, and update README/design docs for any prompt changes.

---

## Follow-up session — verification + hardening (2026-12-27 evening)

### Real-model probes

All probes used `/tmp/opencode/genprobe` (harness outside repo) with `high_fantasy`, 3 side quests, seed `1000 + run*101`. Logs under `/tmp/opencode/genprobe/out/logs/campaign-generation-{n}.log`.

| Run | Model / backend | Result | Time | Notes |
|---|---|---|---|---|
| 14 | Gemma 4 E2B in-process Vulkan1 | SUCCESS | 437.1s | Confirmed orphan-text repair works; 6 story quests, 7 states, 3 side quests. Exposed state-machine parse failure when missing key quote precedes trailing `<tool_call|>`/prose; side quest 3 ended with only 2 states (no objective). |
| 15 | Gemma 4 E2B in-process Vulkan1 | SUCCESS | 864.9s | 4 story quests produced 9 states because model emitted quest ids without `_<index>` suffix (all cleared/inserted); many per-NPC fallbacks; side quest 1 had no usable states; side quest 3 had 2 states and duplicate `done` after default-state repair. |
| 16 | Gemma 4 E2B in-process Vulkan1 | SUCCESS | 246.7s | After suffix quest-id resolution, objective-state insertion, NPC-count prompt, states-as-object-map support: 7 story quests, 8 states, 3 side quests, **0 per-NPC fallbacks, 0 failed attempts**. Side quest 1 logged `no state referenced a dungeon — inserted objective state`. Side quest 1 still exposed duplicate `done` from single-complete-state repair (fixed after probe). |
| 17 | Raon-1 nano sidecar Vulkan1 | FAILED | 40.3s | Sidecar path resolution fixed in probe. Failed in `npcs`: model returned one NPC with duplicate `personality` keys; validation required all NPCs. |
| 18 | Raon-1 nano sidecar Vulkan1 | SUCCESS | 379.6s | After partial-personality fallback: 5 story quests, 6 states, 3 side quests, epilogue 468 chars. 27 per-NPC dialogue fallbacks (expected for the smaller model). Side quest 3 had missing `states` and used default states; exposed side-quest transition reusing a story flag (`sealed_door`) instead of declaring its own flag (fixed after probe). |

### Additional fixes after the original handoff

- **Grammar investigation result:** `ActionGrammar.JsonObjectNoThink` / `JsonObject` *is* enforced for Gemma in-process. Every raw reply begins with `{` and is prefix-valid JSON. The observed failures are semantic: duplicate keys, wrong/missing fields, orphan string members (e.g. text paragraph as a property name), degenerate runaway strings (` ```json```json… ` inside an open string), and special control tokens (`<tool_call|>`) that grammar does not mask. `Gemma4Output.Clean` now also strips `<tool_call|>`/`<tool_response|>`; dialogue text is cut at runaway markdown fences.
- **Missing-key-quote repair before balanced extraction:** `ParseJsonObject` applies the `"key:"` quote repair to the source *before* scanning for the first balanced object, so trailing markers/commentary no longer hide the object end. Covered by `StateMachineMissingKeyQuoteWithTrailingCommentaryIsRepaired`.
- **Story quest-id resolution:** state machine `quest_id` values resolve exact, normalized, or trailing-`_<index>`-stripped (unique match) before clearing. Covered by `StoryQuestIdsWithoutSuffixAreResolved`.
- **Side quest structure repairs:**
  - Prompt asks for exactly 1 dungeon and 3–4 states.
  - Hoisted fields (root-level `states`/`dungeons`/`giver`/`reward`/etc.) are accepted; `states` may be an array or an object map keyed by state id.
  - A side quest with no usable states reuses the first declared dungeon flag instead of always synthesizing; a lone complete state gets a unique offer state; no active complete state marks the last state complete; duplicate state ids are avoided.
  - States with no path to completion prune dead transitions/next_state and get a fallback transition to the next reachable state on a declared flag. States that never reference a dungeon get an inserted `objective` state bound to the first dungeon/flag.
  - Side-quest transitions may only use flags declared by *that* side quest; referenced story/other flags are synthesized into the quest's first dungeon (no cross-quest dependency).
  - Diagnostics log the `side_quest`/root key sets when `states` is missing or produces no entries.
- **NPC personalities:** prompt lists exact required count/ids; partial replies are accepted and missing/empty personalities fall back to `NpcDef.Persona` with a log line (zero usable entries still retries/fails).
- **Main dialogue batch:** prompt now requests a single `"text"` field per NPC and explicitly states the required entry count/ids (run 16 dropped per-NPC fallbacks to 0).
- **POI marker assets:** prompt now leads with an isolated-on-fully-transparent-background anchor avoiding room/torchlight/scene cues; `PngAssetProcessor` requires `>= 25%` low-alpha pixels for `poi_marker` so dark-but-opaque backdrop squares retry. `ThemePackTests` includes `poi_marker` in the alpha-required kind contract.
- **Design spec updated:** `docs/design/campaign-script-state-machine.md` documents the grammar findings, repairs, and prompt/asset changes.

### Expanded tests (`tests/LlmRpg.Core.Tests/CampaignScriptTests.cs`)

Added cases for: missing-key-quote state machine with trailing commentary; suffix-stripped story quest IDs; side-quest object-map states; hoisted side-quest fields + unreachable-state transition repair; two-state side quest gaining a dungeon objective; single complete side-quest state; partial NPC personalities; side-quest transition flag isolation; plus existing orphan-text/code-fence repair assertions.

### Verification

- `dotnet build llm-rpg.slnx -c Release` → 0 warnings / 0 errors.
- `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → 68 suites, 0 failures.
- `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions` → 8 sections, 0 failures.
- Raon probe requires sidecar path `~/.local/share/llm-rpg/raon-native/linux-x64/llama-server` and `LLMRPG_MODEL` pointing at `raon-1-nano-Q4_K_M.gguf`; sidecar Vulkan ran ~60 tok/s in probe 18.

### POI marker status

All 11 theme markers are generated, 512×512 RGBA, and pass the `>= 25%` low-alpha threshold:

- `high_fantasy`: crypt 72.0%, ember 73.7%, frost 67.0%
- `gothic`: forgotten_crypt 59.3%, drowned_crypt 82.7%, ashen_cathedral 71.2%, blood_mire 75.7%
- `anime_jrpg`: crystal_vale 75.9%, sky_ruins 75.8%, clockwork_keep 77.9%, void_rift 76.2%

The first Ember pass produced a dark opaque backdrop (7.2% transparent) and was rejected/regenerated after the threshold was added. `themes/*/asset-list.json` and `asset-manifest.json` were reindexed with the new POI prompt.

### Final verification

- `dotnet build llm-rpg.slnx -c Release` → 0 warnings / 0 errors.
- `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → 68 suites, 0 failures.
- `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions` → 8 sections, 0 failures.
- No commits were made; all changes remain uncommitted alongside the prior session's work.

---

## Follow-up session — side-quest dungeon unlock fix (2026-12-28)

### The bug

Fresh generated-script campaigns (TitleScene → CampaignLoadingScene → CampaignScriptGenerator → `CampaignFactory.Create(..., Script, ArcFile)`) showed ALL side-quest dungeons travelable at the labyrinth entrance from day one (empirically: legacy path → 1 travelable dungeon; script path → 3). Two causes combined:

1. The factory seeds each side-quest world entry as `new QuestEntry(side.Id, "hidden", false, "", side.InitialState)` — an EMPTY `Dungeon` reference (filled only later when the giver's dialogue starts the quest via `ResolveDungeonId`).
2. `QuestOps.IsTravelable` locks a dungeon ONLY when a quest entry REFERENCES it in a locked state (!Visible story gate, or posted visible+"hidden"); a dungeon with NO quest reference falls through to the "standalone dungeon" case and is travelable. The factory meanwhile appended every carved side dungeon to the index with the generator's inherited `"accessible"` status.

Story dungeons were unaffected (quest 1 visible+active = unlocked by design; quests 2..N !Visible = story gate locks them).

### The fix — "Option C": index-status lock + ScriptOps flip

The lock lives in the dungeon INDEX status, not in quest references — this also supports multidungeon side quests (each stage's dungeon unlocks only when the quest reaches that stage).

- `src/LlmRpg.Core/CampaignFactory.cs` (generated-script branch only): the per-side-quest carve loop now appends the index entry as `created.NewIndexEntry! with { Status = "locked" }` instead of the generator's `"accessible"`. The sibling pre-assigned-id `continue` path (e.g. `StubScriptGenerator`'s barkeep def whose `SideQuestDungeon.DungeonId` presets quest 1's dungeon) never touches the index, so quest 1's dungeon stays `"accessible"`. The quest-entry seeding is unchanged. Story-dungeon carving and the legacy (`Script == null`) path are unchanged.
- `src/LlmRpg.Core/Story/ScriptOps.cs`: new private `UnlockDungeon(world, dungeonId)` helper flips a dungeon index entry to `"accessible"` (no-op for null/unknown/already-accessible ids; NEVER re-locks). It is called at every point where a side quest's `QuestEntry.Dungeon` is (re)set to a state-resolved dungeon: the `ApplyDialogue` quest-start branch, the `ApplyDialogue` `next_state` branch, and the `Advance` side-quest machine loop — composed with the existing `world with { Quests = entries }` assignments so both updates land. `SelectDialogue` and the main-story machine (`TransitionStoryQuest`) are unchanged; the completion branch needs no flip (the final stage's dungeon was already unlocked when reached).

### Decisions

- **Never re-lock prior stages** — earlier dungeons stay re-enterable once unlocked (§12.5 resume spirit). This deliberately supersedes the old design-doc wording "accepting/advancing a side quest ... hides prior stages".
- **Quest-entry seeding unchanged** — side entries still start hidden/invisible with an empty `Dungeon` reference; the lock rides the index status alone.
- **`QuestOps.IsTravelable` untouched** — its "any status != accessible → non-travelable" rule already does the work; the standalone-dungeon escape stays for legacy/questless dungeons.
- **Legacy path + tavern request-board/quest-journal UI untouched.**
- **No save migration** — old saves are unsupported per the existing handoff note ("Old saves were deleted and are unsupported").
- Known edge (documented in `UnlockDungeon`): a side quest that completes without any state ever referencing a dungeon keeps its dungeons locked — unreachable for generated scripts because the generator's repair guarantees an objective state bound to a dungeon.

### Tests added (`tests/LlmRpg.Core.Tests/CampaignScriptTests.cs`)

- `FreshScriptCampaignLocksSideDungeonsUntilOffered` — a fresh 3-side-quest script campaign has EXACTLY one travelable dungeon (story quest 1's); every carved side dungeon is index-"locked"/non-travelable; story 2..N stay locked by the story gate; starting one side quest (offer dialogue → `ApplyDialogue`) flips its dungeon to `"accessible"`/travelable while the others stay locked.
- `MultiDungeonSideQuestUnlocksStageByStage` — new `FakeScriptClient.MultiDungeonSideQuest` mode emits a side quest with TWO dungeons (distinct refs/themes/flags, 1 floor each) and states available → objective_a (ref A) → objective_b (ref B) → done; the parser keeps both dungeons and their refs. Pinned: both locked at creation; starting the quest unlocks only A; firing A's flag → `Advance` into B's state flips B to `"accessible"`/travelable; A is never re-locked.
- `StubScriptExistingDungeonDefStaysTravelable` — `StubScriptGenerator.Generate(arc, pack)` + factory: quest 1's dungeon stays `"accessible"` AND travelable (the continue-path must not lock it), the inline side dungeons are `"locked"`, and the barkeep quest is still offered via `SelectDialogue` and startable via `ApplyDialogue` without throwing (its start re-references quest 1's dungeon — the flip is a no-op there). Note: the test reads the script back from the repo — the factory resolves carved ids into the PERSISTED script, the in-memory stub script carries null ids on inline defs.
- Existing pins unchanged and still passing — notably `SideQuestStateMachineAndDialogueFlow`'s "active side dungeon is travelable" (now satisfied via the new flip) and `GeneratedCampaignGeneratesAndPersists`.

### Verification

- `dotnet build llm-rpg.slnx -c Release` → 0 warnings / 0 errors.
- `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → 68 suites, 0 failures (suite count unchanged — the new tests are methods inside the existing `CampaignScriptTests` suite; baseline before the change was also 68 suites / 0 failures).
- No commits were made; all changes remain uncommitted alongside the prior sessions' work.
