# M8 story/dialogue depth handoff — campaign book + state-colored, longer NPC dialogue (done 2026-12-25)

**Date:** 2026-12-25 · **Scope:** owner directive — each campaign is one book; story quests are chapters set in their dungeons; the story frame is a company of heroes from the guild answering the Ruler's call to adventure; dialogue is longer than one line and voices the NPC's personality and point of view; dialogue is colored by the campaign's current state (unknown guild company early → proven heroes pointed at the final conflict late); sidecar context is at least 32k (was 4k).

## What shipped

### Campaign creation / story arc
- **`src/LlmRpg.Core/Story/StoryNarrative.cs`** (new): the shared frame `CampaignTheme` ("a company of heroes from the adventurers' guild answers the Ruler's call... each story quest is one chapter played out in its dungeon"), `ChapterRole` (Opening/Middle/Final), `ThemeRole` (why crypt/ember/frost fits a chapter), `ChapterGuidance` (book-position guidance for the Chronicler context), and `SelectMiddleThemeId` (chapter-aware middle-theme progression: early order ember→frost→crypt, late order frost→crypt→ember, never repeating the previous chapter's theme, consuming the same one RNG draw as before).
- **`src/LlmRpg.Core/Story/StubArcGenerator.cs`**: descriptions rewritten from the chapter perspective — opening = unknown guild company answering the Ruler's call and the events that have just happened; middle = `Chapter k of N`, follows the trail from the previous chapter's theme, guild company earning renown; final = final chapter / final conflict / proven guild heroes / boss name. Theme selection now uses `SelectMiddleThemeId` for middle chapters; the opening remains crypt; the final theme draw is unchanged (boss alignment preserved), as is the RNG draw order in the description builder so each quest's flags/reward/floors remain reproducible. M5's final fixture stays byte-identical in its pinned fields; Poc2's side-dungeon ids shifted to the new per-theme maxima (expected values updated in `Poc2WalkTests`).
- **`src/LlmRpg.Core/Story/ChroniclerPrompts.cs` + `ChroniclerArcGenerator.cs`**: the Chronicler system prompt now states the campaign-book frame, asks for 2–3 sentence chapter-perspective descriptions and theme selection from that perspective; call-1/quest contexts prepend `Story theme:` / `StoryNarrative.ChapterGuidance`; generated theme lines carry a `suits:` note explaining the theme's chapter role.

### Longer, characterful, state-colored dialogue
- **`src/LlmRpg.Inference/PromptTemplates.cs`**: the old "At most two sentences, under 40 words." rule is replaced by `DialogLengthRule` — "Answer in character in 3 to 6 sentences (under 120 words), giving your own opinion and point of view on the topic — do not answer with a single line." A third clause renders `PromptTemplates.StageInstruction(stage)`: opening/early = unknown guild newcomers learning what has just happened; late = recognized heroes hinting at the final conflict; final = proven heroes pointed toward resolving the final conflict; complete = the realm's heroes.
- **`src/LlmRpg.Inference/CampaignStage.cs`** (new) + **`ContextBuilder.cs`**: the context now starts `world → story → flags → ...`. The `<story chapter="…" chapters="…" completed="…" stage="…">` block carries the current chapter number, total story chapters, completed chapter count, stage (`opening`/`early`/`late`/`final`/`complete`), `<done n="…" title="…"/>` rows for completed chapters and `<current n="…" title="…"/>`. `ContextBuilder.ResolveStage` is the single pure derivation; `RaonDialogueEngine.RequestAsync` passes the live stage into the system prompt.
- **`src/LlmRpg.Core/Actions/ActionValidator.cs`**: dialog word cap raised 40 → 160 (prompt asks under 120; 160 leaves headroom) so multi-sentence replies validate instead of forcing repair/canned fallback.
- **`assets/npcs.json`**: every NPC persona now states their viewpoint — how they see the Ruler's call, the guild company, the unrest, and their own role (canned lines and ids unchanged).
- **`src/LlmRpg.Game/Scenes/DialogScene.cs`**: long wrapped replies page/scroll in the transcript panel (Enter advances pages then dismisses; Up/Down scroll one wrapped line; while typing the view follows the newest text).

### Actual-question routing + temperature (owner follow-up)
- **Question routing:** the actual question was already passed (the scene hands each topic's fixed player message, or the typed free text, into `DialogContextInput.FreeText` → `ContextBuilder`'s `<player topic="...">…</player>`, which `RaonDialogueEngine` sends as the turn's user context). The small model still echoed its previous assistant reply across topic changes; the fix is explicit conditioning: `PromptTemplates.DialogQuestionRule` (after the reply rule) states that the `<player>` element is the ACTUAL question, forbids repeating/continuing the previous answer, and maps each topic id (`ask_dungeon_hint`, `request_work`, `ask_quest`, `rumors`, `greet`, `farewell`, `free`) to its intent; `ContextBuilder.Build` also ends with a plain-language reminder line after the XML to answer the `<player>` question in fresh wording. `DialogScene`'s fixed topic messages were sharpened into direct questions (`What can you tell me about the dungeon I'm headed into?`, `What work or quests can you offer me?`, etc.).
- **Temperature:** the game path started at **0.2** (`RaonRuntimeConfig.GameTemperature`) — too low for varied topic-specific dialogue; raised 0.2 → 0.4 → **0.6** (owner tuning; LiveTemperature in the golden harness mirrors it). `RaonOptions.Temperature` stays 0.1 for the spike/harness defaults.

### Context window (owner directive: at least 32k)
- **`src/LlmRpg.Inference/RaonOptions.cs`**: `ContextSize` default 4096 → **32768** (applies to the sidecar `-c` launch flag and the in-process `ModelParams.ContextSize`).
- **`src/LlmRpg.Game/RaonRuntimeConfig.cs`**: `GameContextSize = 32768` set in `Build` with optional `LLMRPG_CONTEXT` env override (documented in the env table).
- README updated (32k context note + env var).

## Verification

- `dotnet build llm-rpg.slnx -c Release` → `0 Warning(s) 0 Error(s)`.
- `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → `62 suite(s), 0 failure(s). OK`.
- `--actions` offline → `8 section(s), 0 failure(s). OK`; `--mode canned` → `[harness] OK`.
- Deterministic tests added/updated: `ArcTests` (chapter-perspective description markers + no-repeat middle themes), `ChroniclerPromptsTests` (guild-company frame + chapter guidance), `ActionValidatorTests` (160/161-word boundary), `ActionGoldens` context-caps `<story>` + stage transitions, prompt-render longer-dialogue rule + stage clause + reply reminder + default context ≥ 32k.
- **Live evidence (real Raon model):**
  - Sidecar (`--mode sidecar --gpu --device Vulkan1 --npcs castle_ruler`): server log shows `n_ctx_slot = 32768`; 5/5 turns `ok`, **0 repairs**, served **450–469 chars** per turn (multi-sentence answers), 1.7–3.4 s/turn (temp 0.2, grammar on).
  - In-process CPU probe (32k context, opening vs final stage): opening reply 60 words / 344 chars — unknown guild company + what they face; final-stage reply 59 words / 333 chars — proven heroes pointed at the final conflict and the boss; both valid, 0 repairs.
  - In-process CPU topic probe (same conversation, temperature 0.6, `ask_dungeon_hint` then `request_work`): dungeon-hint reply warned about traps and pacing in the crypt; work reply offered a quest to recover the ward and guide the heroes — distinct, coherent, valid outputs, no repetition.
  - Sidecar at 0.6 (`--npcs castle_ruler`): `temperature=0.6`, `n_ctx_slot=32768`, 5/5 turns ok, 0 repairs, 289–377 chars per turn.

## Deviations recorded
- `StoryNarrative` middle-theme progression changes the stub arc's middle themes (and therefore side-quest dungeon ids for fixed seeds); Poc2WalkTests' pinned side-dungeon expectations were updated from probes. Stub final quest fields are preserved because the final theme draw and per-quest draw order are unchanged.
- Dialog validator cap raised from §13.2's 40 words to 160 (owner directive supersedes; prompt suggests under 120 words / 3–6 sentences).
- `docs/design/game-spec.md` §6.1/§13.2/§13.3/§13.4 updated to match.
