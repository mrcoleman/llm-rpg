# Campaign Script & State-Machine System

Status: implemented (post-M14 redesign, 2026-12-27).

This document describes the pre-generated campaign state-machine/dialogue system. It supersedes the live per-turn LLM dialogue design and the menu-driven quest acceptance/turn-in flows.

## Core principles

1. **The LLM is loaded only while creating a new campaign.** Gameplay never starts or uses an inference engine.
2. **Everything narrative is pre-generated at campaign creation** into `story/script.json`: plot outline, NPC personalities, story state machine, every NPC dialogue block for every state, side-quest state machines, side dialogue, point-of-interest scenes, rewards and epilogue.
3. **Campaign and side quests are explicit state machines.** `world.json` stores `current_state` for the main campaign and `state` on each quest entry.
4. **Flags drive transitions.** Transitions match when every `when_all` flag is set and no `when_not` flag is set. Dialogue entries also support optional `when_all` / `when_not` conditions.
5. **Dialogue has no options.** Selecting an NPC immediately plays their current scripted dialogue. There is no topic menu, no free-text input and no player-response selection.
6. **Scorched-earth save policy.** This is day-one schema; old saves/campaigns are unsupported and were deleted. No migration code exists.
7. **Model failure is fatal to creation.** Each model call retries once. A second failure displays an error and quits (no stub fallback on the game path).

---

## 1. Generation pipeline

Entry point: `CampaignScriptGenerator` in `src/LlmRpg.Core/Story/CampaignScriptGenerator.cs`.
Prompts live in `src/LlmRpg.Core/Story/ScriptPrompts.cs`.
The game invokes it from `CampaignLoadingScene.RunGenerationAsync` (`src/LlmRpg.Game/Scenes/CampaignLoadingScene.cs`).

### Model-call setup

- Uses the existing `IArcCallClient` seam (`ChroniclerCallAdapter`) with `ArcCallRequest.Mode = "script"`, `AppendActionSchema = false`, per-call `MaxTokens` and a per-phase seed.
- The loading scene builds `RaonOptions` via `RaonRuntimeConfig.Build(rosterLoaded: false, jsonGrammar: false, backendOverride, gpuOverride)`.
- The global JSON-object grammar is **OFF** for script generation: dialogue and epilogue phases return raw prose (dialogue may append optional fenced JSON system events), which a JSON-object grammar would forbid. JSON-only phases (outline, personalities, quests, state machine, side-quest structure) still request JSON and rely on the prompt plus tolerant extraction/repair in `CampaignScriptGenerator`.
- The engine/adapter are created inside a `using` scope in `CampaignLoadingScene`; disposal frees the in-process weights or kills the sidecar process tree before the campaign is handed to the town.
- **GPU reliability / fallback:** the in-process backend (when no specific Vulkan device is configured) tries each available Vulkan device individually instead of splitting the model across all GPUs, then falls back to CPU (`gpuLayers=0`) if every GPU attempt fails (e.g. VRAM pressure from another application). The sidecar launches with one server slot (`-np 1`) and passes the configured thread count; if its process crashes/exits mid-generation (e.g. a GPU segfault), `SidecarRaonBackend` restarts it on CPU, retries the same request, and continues. Requests that still fail are handled by the generator's existing per-call retry/error path.

### Phases

1. **Plot outline**
   - Context: campaign name, premise, world/theme pack, chapter count (same seeded 4–8 draw as the old arc: `SeededRng.Mix(seed, 999).NextInt(4, 9)`), NPC roster.
   - Output: `{"outline": "...", "chapters": [{"title", "summary"}]}` with exactly N chapters.
2. **NPC personalities**
   - Context: outline + pack NPC roster (with explicit required count/ids).
   - Output: `{"npcs": [{"id", "personality"}]}` — one entry for every pack NPC id. Unknown/duplicate/invalid entries are ignored; missing or empty personalities fall back to the pack `NpcDef.Persona` with a log line. A reply with zero usable entries fails the attempt and retries.
3. **Story quests**
   - One call per chapter. Context includes outline, chapter summary, prior quests, target level, reward band, themes, item ids and (final chapter only) boss pool.
   - Output: `{"quest": {"title", "description", "theme_id", "floors", "flags": [{"name", "purpose", "detail"}], "reward": {"gold", "items": [{"item_id", "qty"}]}, "boss_id"}}`.
   - Validation/normalization:
     - Story quests are Ruler-given, `Kind="story"`.
     - Flag/title/description data is normalized; `theme_id`, `floors`, `flags`, `reward`, `boss_id` and other quest fields are also read if the model hoists them outside `quest` to the root object. Missing/unknown themes fall back to the first pack theme (final quest still forced to its boss theme); unknown flag purposes fall back to `chest`; missing/empty flags get a synthesized progress flag.
     - Flags: 1–4, snake_case, unique campaign-wide. Story flag purposes are `chest | door | teleport | monster` (POIs are a side-quest feature).
     - Themes must exist in the active pack; floors clamp 1–4; reward items must exist in the pack catalog (item strings or `{item_id, qty}` objects accepted); gold clamps to `[0, 40 × StatMultiplier(StoryLevel(k))]`; missing/non-object reward becomes 0 gold.
     - Only the final quest carries a boss id from the pack; missing/unknown boss falls back to a boss matching the theme; its dungeon theme is forced to the boss's theme.
     - Dungeon ids are canonically `dg_{theme}_{k+1:00}`.
     - Quest 1 is `active` + `visible`; later quests are `hidden` + invisible.
4. **Main state machine**
   - Context: outline + generated story quests with their ids, flags and descriptions.
   - Output: `{"states": [{"id", "title", "quest_id", "is_ending", "transitions": [{"to", "when_all", "when_not"}]}]}`.
   - Structural validation:
     - States must be a non-empty array containing at least one state object with a non-empty `id`. Titles, ending flags, transition targets (`to` may be missing/empty and is dropped), duplicate state ids and missing story states are normalized/repaired rather than rejected.
   - Normalization / repair (`NormalizeStateMachine`):
     - Model state ids are normalized to snake_case and transition targets are remapped through the raw→normalized id map; duplicates are skipped. Transition targets to unknown states, unknown `when_all` flags, and unconditional or condition-less transitions are dropped.
     - `quest_id` values are resolved tolerantly: exact id, normalized key, or the quest id with its trailing `_<index>` suffix stripped (e.g. model emits `q_foo` for `q_foo_1`) when the match is unique; unknown ids are cleared.
     - Every story quest must have a state. If the model omitted one, the generator inserts a repaired state in story order, wires it into the chain using that quest's flags, and redirects skipped predecessor transitions to it. Missing ending state, wrong first state, unknown story flags, unconditional jumps, or states with no progress transition are repaired rather than aborting generation.
     - An ending state that incorrectly carries a story `quest_id` has the quest id cleared so that quest gets its own preceding state; ending states are terminal.
     - Missing ending state is appended; first state is forced to story quest 1; each story-quest state gets a canonical flag transition to the next chapter/ending if it lacks one.
     - A previous fatal error (`not every story quest is referenced by a state`) is therefore no longer surfaced to the player.
5. **Dialogue for every state and every NPC (raw text + fenced JSON events)**
   - One call per main state **per NPC** (including the ending state). Dialogue is NOT wrapped in JSON.
   - Prompt input: the list of previous states in the main state machine, the current state (title, quest, transition flags), the target character's persona (name, role, location, tone, generated personality), allowed flag names and allowed item ids.
   - Output: raw dialogue prose with paragraphs separated by blank lines, plus optional JSON **system events** wrapped in a markdown code fence (```` ```json ... ``` ````). Event JSON may be a single object or an array of objects; supported events are `set_flag` (`flag`, `value`), `give_item` / `take_item` (`item_id`, `qty`), with gold/shards pseudo-ids and a few aliases accepted. Event code blocks are stripped from the prose and parsed into `GameAction` events on the dialogue entry.
   - Validation: 1–5 non-empty prose paragraphs (extra paragraphs truncated to 5). Malformed or unsupported event blocks are logged and ignored rather than failing the dialogue; a reply with no usable prose fails the attempt and retries. Dialogue paragraphs are rendered verbatim by the presentation scene.
6. **Side quests** (default: each story quest gets a seeded random 2–8 side quests tied to that story quest's main state)
   - Per side quest:
     - **Structure call** output `{"side_quest": {...}}` containing title, description, giver, `available_from_state`, reward, 1 dungeon (`ref`, `theme_id`, `floors`, flags), and 3–4 states (offer, objective, resolution). Validation only requires the `side_quest` object with non-empty title/description; everything else is normalized/repaired. Fields hoisted to the root object are also read.
       - Giver/speaker names resolve through the same NPC fallback; unknown/missing giver/speaker falls back to the first pack NPC. `available_from_state` that is not a main state falls back to the first main state.
       - Missing/bad dungeons get a default dungeon; unknown `dungeon_ref` is cleared; `states` may be an array or an object map keyed by state id. Duplicate state ids are skipped; state ids/targets are normalized and remapped; missing/empty states get default offer/objective/complete states (reusing the first declared dungeon flag for progress when one exists); a lone complete state gets a unique offer state inserted before it; if no active state is marked complete the last one is marked complete.
       - First state is the offer state (no transitions).
       - At least one reachable active state has `complete: true`. If an active state has no path to a completion state (missing/unknown transitions or next_state), dead transitions are pruned and a fallback progress transition to the next reachable state is wired using a declared dungeon flag (synthesizing one only when needed). If no state references a dungeon at all (for example only offer + complete), an objective state bound to the first dungeon and its first flag is inserted after the offer so the dungeon is actually required.
       - `next_state` on a state means "showing this state's dialogue advances the quest there" (for return-to-giver/next-objective beats).
       - Side flags are unique campaign-wide (referenced-but-undeclared transition flags are synthesized into the first dungeon); purposes `chest | door | teleport | monster | poi`.
       - A `poi` flag may carry `encounter` chosen from the dungeon theme's own band parties or `boss_<bossId>` from the same theme (single elite mini-boss); invalid encounters are ignored.
       - Transitions may only use flags declared by that side quest after synthesis; unconditional/unknown-state transitions are dropped. Reward item strings or `{item_id, qty}` objects are accepted; unknown items are dropped.
     - **Dialogue calls** are raw-text calls: one per side-quest state and one per POI flag.
       - Side-quest state input: previous side-quest states, current side state (objective, dungeon ref, transitions, completion), the speaker's persona, allowed flag names and allowed item ids. Output: raw prose paragraphs plus optional fenced JSON system events (same event parser as main dialogue).
       - POI input: side-quest context/states, POI flag/detail/encounter, allowed flags and item ids, narrator instruction. Output: raw scene prose plus optional fenced JSON system events. The POI title is the flag detail.
       - One dialogue block per state (spoken by that state's `speaker`, with its parsed events) and one scene per POI flag (with its parsed events).
7. **Epilogue**
   - Context: outline, party names (from `StartingRoster.Generate(seed)`), final boss name, chapter titles, setting.
   - Output: raw prose paragraphs separated by blank lines (no JSON wrapper); prompts require Ruler's voice, party names, final boss, and literal `{day}` where the day count belongs.

### Tolerant JSON parsing

Before validation, each JSON-phase model reply is cleaned up by the generator:

- The first balanced top-level `{...}` object is extracted, so markdown fences, `<tool_call|>` markers, verification notes and trailing prose containing braces do not corrupt a valid reply.
- Unclosed objects/arrays/strings are closed (`CloseBalancedJson`).
- Common small-model slips are repaired: missing quote after a property name (e.g. `"transitions":[]`), and an orphan paragraph string after a `paragraphs` array being folded into the array.
- Gemma 4 control tokens including `<tool_call|>` and `<tool_response|>` are stripped by `Gemma4Output.Clean`; dialogue paragraphs are cut at runaway repeated markdown fences.
- Unknown/invalid structural values are then normalized/dropped per phase as listed above. Validation remains strict about required semantic content (non-empty story titles/descriptions, side-quest title/description, state ids, dialogue prose present) and a second failed attempt remains fatal.

### Dialogue response parsing

- Dialogue calls are unconstrained prose. The parser scans the reply for markdown code fences, parses each fenced block as JSON system events (object/array or `events`/`actions` wrapper), and removes the fence from the dialogue prose.
- Event objects are parsed tolerantly: `set_flag`/`toggle_flag`, `give_item`/`give`/`add_item`, `take_item`/`remove_item`/`take`, plus gold/shards aliases. Unknown item ids and unsupported event types are logged and dropped. `set_flag` with `value: false` is ignored because the world model stores flags as a set of names (no clearing).
- Malformed fenced JSON is logged and ignored; the prose still succeeds. Prose with no remaining non-empty paragraphs fails the attempt and retries.
- Events are persisted on `ScriptDialogue.Events` / `PoiDef.Events` and executed at runtime when the dialogue/scene is shown (see §3).

### Grammar behavior (probed with Gemma 4 E2B)

Earlier probes ran with the generic `ActionGrammar.JsonObject` / `JsonObjectNoThink` sampler grammar, which guaranteed syntactic JSON but forced every reply (including dialogue) into a JSON wrapper. The current script pipeline disables the global grammar so dialogue can be raw prose; JSON-only phases rely on their explicit JSON prompts and the tolerant extractor/repair above. Special control tokens are still stripped by `Gemma4Output.Clean`.

### Logging

Campaign generation writes timestamped diagnostics to both stdout and:

```
<save-root>/logs/campaign-generation.log
```

Logged by `CampaignLoadingScene`, `ChroniclerCallAdapter`, `RaonRuntimeConfig`/engine `Log`, and `CampaignScriptGenerator`:

- Campaign name, premise, pack, seed, resolved options (model path/existence, backend, GPU layers, context, grammar, sidecar path).
- Engine startup/warmup attempts, adapter raw requests (mode, seed, max tokens, prompt/context sizes) and reply sizes.
- Each generator phase and side-quest/story-quest/dialogue call with attempt number, seed, token cap and context size.
- Raw reply snippets (first 8000 chars) when a reply fails JSON parsing or validation.
- NPC id fallback resolutions, ignored unknown/duplicate dialogue entries, and normalization repairs (missing story states, ending state with cleared quest id, inserted ending, dropped transitions, canonical progress transitions, side-quest fallback/synthesized flags).
- Full exception stack traces on model startup, generator, factory and campaign-load failures.
- Final generation/load result. The error screen note points to `logs/campaign-generation.log`.

### Progress and failure behavior

- `CampaignScriptGenerator.Generate(request, progress)` emits phase progress lines (outline, personalities, quests, state machine, main dialogue, each side quest, epilogue) into the loading screen.
- Every model call gets **2 attempts** (retry once on transport, parse or validation failure with `seed + attempt`). Exhaustion throws `CampaignGenerationException(phase, attempts, reason)`.
- `CampaignLoadingScene` retries engine/model startup once. If the model is unavailable or generation fails, the loading screen switches to an error panel showing the message and `Enter / Esc: quit`; confirming sets `ExitRequested` and exits the game.
- There is no game-path stub fallback.

---

## 2. Script data model (`story/script.json`)

Models: `src/LlmRpg.Core/Models/ScriptModels.cs`. JSON is snake_case via `[JsonPropertyName]` on primary-constructor parameters.

### Root

```json
{
  "version": 1,
  "outline": "string",
  "npcs": [{ "id": "npc_id", "personality": "string" }],
  "states": [ScriptState],
  "side_quests": [SideQuestScript],
  "epilogue": "string with optional {day}"
}
```

### Main story state

```json
{
  "id": "state_1",
  "title": "Chapter title",
  "quest_id": "q_...",
  "is_ending": false,
  "transitions": [
    { "to": "state_2", "when_all": ["flag_a"], "when_not": [] }
  ],
  "dialogues": [
    {
      "npc_id": "castle_ruler",
      "paragraphs": ["...", "..."],
      "when_all": [],
      "when_not": []
    }
  ]
}
```

- `ScriptState.QuestId` links the state to a story quest in `story/arc.json` (empty string for ending states).
- `ScriptTransition` matches when every `WhenAll` flag is in `WorldState.Flags` and no `WhenNot` flag is.
- `ScriptDialogue` conditions are optional; `[]`/null means unconditional.
- `ScriptDialogue.events` (and `PoiDef.events`) is an optional list of system events (`set_flag`, `give_item`, `take_item`) parsed from fenced JSON blocks in the dialogue reply; run when the dialogue/scene closes.

### Side quest

```json
{
  "id": "sq_...",
  "title": "...",
  "description": "...",
  "giver": "npc_id",
  "reward": { "gold": 40, "items": [{ "item_id": "...", "qty": 1 }] },
  "available_from_state": "state_1",
  "initial_state": "available",
  "states": [
    {
      "id": "available",
      "title": "Offer",
      "objective": "...",
      "dungeon_ref": null,
      "speaker": "npc_id",
      "transitions": [],
      "dialogues": [{ "npc_id": "npc_id", "paragraphs": ["..."] }],
      "complete": false,
      "next_state": null
    }
  ],
  "dungeons": [
    {
      "ref": "crypt",
      "theme_id": "crypt",
      "floors": 1,
      "dungeon_id": "dg_crypt_03",
      "flags": [
        {
          "name": "sq_..._flag",
          "purpose": "poi",
          "detail": "...",
          "encounter": "boss_skeleton_warlord"
        }
      ]
    }
  ],
  "pois": [
    {
      "flag": "sq_..._flag",
      "title": "Scene title",
      "paragraphs": ["..."],
      "encounter": "boss_skeleton_warlord"
    }
  ]
}
```

- `available_from_state`: side quest is only offered once the main state is at or after this state in the script state order.
- `initial_state` (index 0) is the hidden offer state. Showing its dialogue starts the quest and moves to the next state.
- `complete: true`: showing that state's dialogue completes the quest and grants its reward once.
- `next_state`: showing that state's dialogue moves an active side quest to the named state (intermediate dialogue-driven transitions, e.g. return to giver before next dungeon).
- `dungeons[].dungeon_id` is assigned by `CampaignFactory` when carving; it is persisted in the final `script.json`.
- `pois[].encounter` is `null` for a dialogue-only POI, or a themed `boss_<bossId>` / themed band party id for a battle POI.

### World/quest state additions (`src/LlmRpg.Core/Models/CampaignModels.cs`)

- `WorldState.current_state` — explicit current main state id.
- `QuestEntry.state` — explicit current state id for each quest (side quests; story entries may remain empty).
- `FlagDecl.encounter` — optional POI encounter id.

### Save layout changes

A generated campaign writes:

```
campaigns/<campaign_id>/
  campaign.json
  party.json
  inventory.json
  world.json              # includes current_state + per-quest state
  story/arc.json          # story quests only (generated path)
  story/script.json       # new pre-generated script
  dungeons/<id>.json      # story + side-quest dungeons
  dungeons/<id>.state.json
```

`SaveRepository.WriteScript` / `ReadScript` handle `story/script.json`. `TownGame.TryLoadCampaign` reads it as part of the all-or-nothing load and stores it on `TownState.Script`.

---

## 3. Runtime state machine (`ScriptOps`)

File: `src/LlmRpg.Core/Story/ScriptOps.cs`. Pure operations, no IO, no RNG, no model.

### `SelectDialogue(script, world, npcId)`

Returns `DialogueSelection` or null:

1. **Side quests first** (they override the main-state line for their speaker):
   - Skip entries that are completed.
   - Hidden entry (`Status == "hidden"` or `!Visible`) is offered only when its `available_from_state` is null/empty or its index in `States` is `<=` the current main-state index.
   - Uses the entry's current `State` (or the side quest's `initial_state`); only the initial state is eligible while hidden.
   - Finds the first dialogue for `npcId` whose `WhenAll`/`WhenNot` conditions match `world.Flags`.
   - Produces flags: `StartsSideQuest` for hidden offers, `CompletesSideQuest` for `complete: true` active states.
2. **Main state**: finds the first matching dialogue for `npcId` in the current main state.
3. Returns null if none; `DialogScene` then falls back to the NPC profile's first canned line.

### `ApplyDialogue(script, arc, world, inventory, selection)`

- Dialogue `Events` are applied first through `ActionExecutor` (set_flag / give_item / take_item), updating world flags and inventory. `ScriptOps.ApplyEvents` provides the same event application for POI scenes.
- Hidden offer → quest becomes `active` + `visible`, `State` becomes the state after `initial_state`, `QuestEntry.Dungeon` is set to that state's resolved `dungeon_ref` dungeon id.
- Active state with `next_state` → moves to that state and updates `QuestEntry.Dungeon`.
- `complete: true` → status `completed`, reward gold/items granted once via `InventoryOps.ApplyRewards`.
- Then always runs `Advance`.

### `Advance(script, arc, world, inventory)`

Loops up to 128 transitions:

- **Main machine:** checks current state's transitions in order against `world.Flags`; on a match moves to target state. Story quest lifecycle is automatic:
  - Leaving a state with `quest_id` for a different/empty `quest_id` completes that story quest and grants its arc reward.
  - Entering a state with a new `quest_id` makes that story quest `active` + `visible`.
  - Entering an `is_ending` state sets `CampaignCompleted = true`.
- **Side machines:** for every `active` side quest, checks its current state's transitions and moves on match, updating `QuestEntry.Dungeon` from the new state's `dungeon_ref`.
- Returns `ScriptOutcome(World, Inventory, Changed, CampaignCompleted)`.

### Completion, epilogue, travelability

- `ScriptOps.IsCampaignComplete(script, world)` is true when the current main state has `is_ending`.
- `TownGame.TryCompleteCampaign` runs each frame: when complete, writes campaign status `completed` and pushes `ChronicleScene` using `ScriptOps.EpilogueText(script, meta)` (fills `{day}`; falls back to pack epilogue fallback if empty).
- Dungeon travelability still uses `QuestOps.IsTravelable(world, dungeonId)`, but on the script path the side-quest lock lives in the dungeon INDEX status (Option C, 2026-12-28): `CampaignFactory` carves every side-quest dungeon with index status `"locked"` (the world quest entry is seeded with an empty `Dungeon` reference, so `IsTravelable`'s quest-reference rules alone cannot lock it — and any status != `"accessible"` is non-travelable per `IsTravelable`). `ScriptOps` flips a dungeon to `"accessible"` when the quest starts (`ApplyDialogue` offer) or advances into a stage referencing it (`ApplyDialogue` `next_state` + the `Advance` side machines). **Prior stages are NEVER re-locked** — a deliberate decision superseding the earlier "hides prior stages" wording: earlier dungeons stay re-enterable (§12.5 resume spirit). Quest-entry seeding is unchanged. Known edge: a side quest that completes without any state ever referencing a dungeon keeps its dungeons locked (the generator's repair guarantees an objective state bound to a dungeon, so this is unreachable for generated scripts).

---

## 4. Points of Interest (POI)

### Data and dungeon generation

- `TileCode.PointOfInterest` serializes as map char **`P`**.
- `FlagPurpose.Poi` serializes as **`poi`**.
- `QuestBinder` handles `FlagPurpose.Poi`:
  - Picks a plain `Floor` cell with no feature entry.
  - Paints `TileCode.PointOfInterest` (`P`).
  - Records `FlagPlacement` with purpose `"poi"` and `PartyId = decl.Encounter` (null for dialogue-only).
  - No `FeatureEntry` is written.
- `DungeonGenerator.ValidateFloor` includes POI tiles in reachability checks.

### Runtime (`DungeonRunner`)

- Stepping on an uncleared `P` tile emits `TileEventKind.PointOfInterest` with detail = POI flag name (or `"poi"` if no placement).
- `ResolveMonsterPartyId` checks monster features, monster placements, then POI placements (so `DungeonBattleFlow.PrepareTileBattle` works on a POI cell).
- `SimulateVictory` now accepts `P` cells: clears the cell, fires the `poi`-purpose flag once, emits `SimulatedVictory`.

### Gameplay (`DiveScene`)

On `PointOfInterest` event:

1. Show `DialogScene` with the POI's title/paragraphs.
2. On close callback:
   - If `poi.Encounter` is non-empty → compose a tile battle with `DungeonBattleFlow.PrepareTileBattle` at the current cell and push `BattleScene`.
   - Otherwise → `SimulateVictory()` + `PersistDungeonState()` + resync.
3. Battle victory on the POI tile → `OnBattleComplete` calls `SimulateVictory()`, clears the tile, fires the POI flag, merges flags, advances the script state machine.
4. Flee/defeat on a POI battle leaves the POI uncleared; re-stepping later retriggers it.

### Rendering and assets

- `RaycastView`: renders `P` as a breathing billboard. It loads `themes/{themeId}/poi_marker.png` when present, otherwise uses a generated procedural diamond/exclamation marker. Cleared POIs render as floor.
- `DiveChart`: POI minimap cells use a purple fill/dot; cleared POIs render as floor.
- `DiveScene`: loads the POI marker texture in `LoadContent` (`ThemeArt.PoiMarker`).
- Asset pipeline:
  - Added asset kind `poi_marker` (`.png`) to `AssetManifest` validation.
  - `ThemeAssetPlanner.Enumerate` emits `themes/<theme>/poi_marker.png` (512×512 RGBA) per dungeon theme and `ToManifest` includes it. The prompt leads with an explicit "isolated game UI marker icon on a fully transparent background / no environment, no room, no torches" anchor and includes the pack art-style description (scene words like crypt + torchlit base prefix otherwise pull in a full room backdrop).
  - `PngAssetProcessor` requires `poi_marker` assets to keep at least 25% low-alpha pixels so dark-but-opaque backdrop squares are retried.
  - Updated `asset-list.json` and `asset-manifest.json` for `high_fantasy`, `gothic`, `anime_jrpg`.

---

## 5. Dialogue UI (`DialogScene`)

File: `src/LlmRpg.Game/Scenes/DialogScene.cs` (rewritten).

- **Presentation-only scene.** No topic menu, no free-text input, no engine calls, no async worker.
- Two constructors:
  - `DialogScene(host, npcId, backdropPath?)` — resolves the roster profile, calls `ScriptOps.SelectDialogue`, falls back to the profile's first canned line if no selection.
  - `DialogScene(host, title, paragraphs, onClosed, backdropPath?, events?)` — arbitrary scripted/POI dialogue with optional scripted system events.
- Layout: header band, left portrait column (full body height), large right text panel filling the remaining height above the hint strip. The old topic menu area is gone, making the text area substantially taller.
- Text: paragraphs are wrapped and paginated at the panel's line capacity. `Enter`/`Space`/`Right` advances a page then closes after the last page; `Left` goes back a page; `Esc` closes. Multi-page dialogues show `page N/M` in the hint strip. The first `Update` frame resyncs the edge bookkeeping with the live keyboard so the `Enter`/`Space` used to open the dialogue cannot skip page 1 or close a one-page dialogue.
- On close:
  - For NPC dialogue, calls `ScriptOps.ApplyDialogue`, updates `TownState.World`/`Inventory`, writes `world.json` and `inventory.json`, calls `TownGame.Autosave()`, then pops the scene.
  - For POI dialogue, applies any `PoiDef.Events` via `ScriptOps.ApplyEvents` (persisting world/inventory when changed), pops the scene, then invokes the `onClosed` callback.

### Removed flows

- `TavernScene`: request-board row and `EnterRequestBoard` activation are removed; rows are Drink + Barkeep + Drunkard + Veteran Patron. (Legacy board code/fields remain unreachable for now.)
- `CastleScene`: Ruler row label is `Talk to the Ruler` and pushes `DialogScene("castle_ruler")` directly; the story-quest turn-in subview is unreachable/removed from the active flow.
- `QuestJournalScene`: now also renders visible script side quests (title, giver, stage/objective, current dungeon, reward, flag checklist) joined from `TownState.Script`.

---

## 6. Engine lifecycle, settings, and loading

- `TownGame` no longer constructs, starts, or owns a `RaonDialogueEngine`; it has no `Engine`/`EngineReady`, no engine startup worker, and no live epilogue worker.
- `TownGame.TryApplySettings` only stores the session backend/GPU overrides used later by campaign generation.
- Campaign loading flow (`CampaignLoadingScene`):
  1. Worker sets `ThemePackRegistry.Set(pack)`.
  2. Builds options (`jsonGrammar: true`, overrides), starts engine with one startup retry.
  3. Warmup (best-effort).
  4. Runs `CampaignScriptGenerator` (two attempts per call).
  5. Runs `CampaignFactory.Create(..., Script: generated.Script, ArcFile: generated.Arc)`.
  6. `using` disposes adapter → engine → backend (frees model weights or kills sidecar).
  7. On success, `TryLoadCampaign` loads the campaign and pushes `TownScene`.
  8. On failure, shows the error panel; Enter/Esc quits.

---

## 7. Factory behavior and stub/legacy path

File: `src/LlmRpg.Core/CampaignFactory.cs`.

- `CampaignOptions` additions:
  - `string? ThemePackId = null`
  - `CampaignScript? Script = null`
  - `StoryArcFile? ArcFile = null`
- **Script path (game):**
  - Uses `ArcFile` + `Script`.
  - Carves/binds story dungeons as before.
  - For each side quest dungeon, builds a probe `Quest`, calls `QuestDungeons.CreateForQuest` (level 1, seed streams continue), writes dungeon, appends the index entry with status `"locked"` (Option C — the quest-gated unlock lives in the index status; `ScriptOps` flips it to `"accessible"` when the quest starts or advances into the stage referencing that dungeon; a def with a pre-assigned `dungeon_id` — e.g. the stub barkeep def's ExistingQuest1 target — skips the carve and never touches the index, so quest 1's dungeon stays `"accessible"`), and writes the resolved `dungeon_id` back into the script.
  - World entries: story entries from arc; side entries hidden/invisible with `state = initial_state`; initial main state's story quest forced active/visible; `current_state = states[0].id`.
  - Writes `story/script.json`, `world.json`, `story/arc.json`, then sets current-campaign pointer last.
- **Legacy/stub path (`Script == null`):**
  - Preserved for existing unit tests/fixture campaigns: old side-quest catalog seeding into `arc.Quests` and posted world entries; no `script.json` is written.
  - `StubScriptGenerator` builds a deterministic script from `StoryArcFile` + active pack (canned-line main dialogues, three-state side quests from pack `side_quests`) for tests.
  - This path is not used by the game's New Campaign flow.

---

## 8. Theme packs

- Theme packs are unchanged as content packs and remain loaded by the pack store.
- LLM generation is driven by the active pack: NPC roster/personas, town/world name, dungeon themes, item catalog, bosses, band parties, art style.
- Pack `side_quests` remain as the deterministic stub fallback definitions; generated campaigns create their side quests from the LLM script.

---

## 9. Key code map

| Area | Files |
|---|---|
| Script models | `src/LlmRpg.Core/Models/ScriptModels.cs` |
| Script runtime ops | `src/LlmRpg.Core/Story/ScriptOps.cs` |
| Generation prompts | `src/LlmRpg.Core/Story/ScriptPrompts.cs` |
| Generation pipeline | `src/LlmRpg.Core/Story/CampaignScriptGenerator.cs` |
| Stub script generator | `src/LlmRpg.Core/Story/StubScriptGenerator.cs` |
| Factory integration | `src/LlmRpg.Core/CampaignFactory.cs` |
| Save IO | `src/LlmRpg.Core/Save/SaveRepository.cs` (`WriteScript`/`ReadScript`) |
| Models (world/quest) | `src/LlmRpg.Core/Models/CampaignModels.cs`, `DungeonModels.cs` |
| POI dungeon runtime | `src/LlmRpg.Core/Dungeons/TileCode.cs`, `QuestBinder.cs`, `DungeonRunner.cs`, `DungeonGenerator.cs` |
| JSON grammar | `src/LlmRpg.Inference/ActionGrammar.cs` (`JsonObject`, `JsonObjectNoThink`) |
| Adapter / call request | `src/LlmRpg.Core/Story/ArcCallClient.cs`, `src/LlmRpg.Game/ChroniclerCallAdapter.cs` |
| Loading/error UI | `src/LlmRpg.Game/Scenes/CampaignLoadingScene.cs` |
| Dialogue UI | `src/LlmRpg.Game/Scenes/DialogScene.cs` |
| Runtime host | `src/LlmRpg.Game/TownGame.cs` |
| POI gameplay/rendering | `src/LlmRpg.Game/Scenes/DiveScene.cs`, `RaycastView.cs`, `DiveChart.cs` |
| Removed/adapted UI | `src/LlmRpg.Game/Scenes/TavernScene.cs`, `CastleScene.cs`, `QuestJournalScene.cs` |
| Assets | `src/LlmRpg.Core/Assets/AssetManifest.cs`, `src/LlmRpg.Core/Themes/ThemeAssetPlanner.cs`, `themes/*/asset-list.json`, `themes/*/asset-manifest.json` |
| Tests | `tests/LlmRpg.Core.Tests/CampaignScriptTests.cs` |

---

## 10. Verification

```bash
dotnet build llm-rpg.slnx -c Release
dotnet run --project tests/LlmRpg.Core.Tests -c Release
dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions
```

Current expected:
- Build: 0 warnings, 0 errors.
- Core tests: 68 suites, 0 failures (includes `CampaignScriptTests` covering generation phases, persistence, story advancement/rewards, side-quest offer/advance/complete, POI placement, malformed JSON/state-machine/story-quest/side-quest repair, quest-id suffix resolution, hoisted/object-map side-quest inputs, objective-state/flag-isolation/personality fallbacks, and retry/second-failure behavior).
- Inference action goldens: 8 sections, 0 failures (live-model section skipped without model).

---

## 11. Known limitations / future work

- **Real-model tuning:** the multi-phase prompts and validators are exercised with a scripted fake client in tests, and real-model probes reached factory success on both Gemma 4 E2B (runs 11, 14, 15, 16; 262–865s) and Raon-1 nano sidecar (run 18; 380s). Earlier runs needed tolerant parsing/normalization and per-NPC fallback; run 16 (Gemma) completed 0 failed attempts and 0 per-NPC fallbacks. A second failed attempt still remains a user-visible error + quit; future models may surface additional output variants.
- **POI marker assets:** transparent RGBA `poi_marker.png` files are generated for every dungeon theme (11 total). Missing files still fall back to the procedural marker.
- **Legacy live-dialog code still present:** `RaonActionEngine`, `ActionValidator`, `ChroniclerArcGenerator`, `EpilogueWriter`, old dialog memory files/tests remain for old milestone tests/utilities, but the game runtime no longer uses live dialog turns or live epilogues.
- **Dialogue flag conditions:** model supports `when_all`/`when_not` on each dialogue entry, but the generator currently emits state-level transitions only.
- **Multiple endings:** main state machine already supports arbitrary branches and multiple `is_ending` states; generator prompt allows extra branching states but does not yet explicitly require one.
- **Old saves unsupported:** `TownState.Script` / `ReadScript` are required; legacy stub campaigns lack `script.json` and cannot be loaded in the game.
