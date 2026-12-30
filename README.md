# llm-rpg

A desktop RPG whose campaign state machines, NPC dialogue, side quests and
epilogue are pre-generated when a new campaign is created by a local LLM —
default: Gemma 4 E2B on mainline llama.cpp (via LLamaSharp); legacy path:
[KRAFTON Raon-1 nano](https://huggingface.co/KRAFTON/raon-1-nano-Q4_K_M-GGUF)
(Q4_K_M, Apache-2.0) on a privately-built llama.cpp fork. GPU-agnostic
(CPU or Vulkan). The model is loaded only during campaign creation; gameplay
runs from the generated script (`story/script.json`) with no runtime inference.
Built with MonoGame / C#.

Research record, benchmarks, and integration decisions:
[`docs/research/session1.md`](docs/research/session1.md).

## Layout

| Path | What it is |
|---|---|
| `src/LlmRpg.Game/` | MonoGame DesktopGL game (M2 town hub + M3 LLM dialogue + M4 quests & flags + M5 dungeon crawl + M6 story arc: TownGame host — default run path, `--root <dir>`; scene family: title/town/status/equip/labyrinth/guild/shop/inn/cathedral/tavern/castle + DialogScene (portrait + typewriter + topics + free text) + QuestJournalScene; the tavern/inn/guild/cathedral/castle talk rows push the dialog with the active theme pack’s NPC roster ids, and dialog quest actions (`add_quest` / `create_dungeon` / `complete_quest`) apply to the campaign state + autosave; the journal opens from the status screen's Y key and the guild's `Quest Journal` row (visible quests + detail + pending-flag checklist); the castle Ruler row runs the story-quest turn-in + next-quest flow, the tavern request board accepts posted side quests; M5 dungeon crawl + M13 navigation — the Labyrinth Entrance's Enter pushes `DiveScene` (full-window smooth textured 3D raycast view — walls/floor/ceiling, fog, z-buffered billboards, dust motes, interpolated camera + step bob; floating translucent UI: centered HUD bar, rotating compass pill, `Labyrinth Chart` minimap panel with explored cells/entity dots/directional arrow + M-expanded 512×512 map, facing chip, toasts, shadowed hints; Q/E strafe + Space/Enter interact + M map; per-move save + D12 flag merge into `world.json`), tile-triggered and random-encounter battles push `BattleScene` — the M11 gothic combat presentation (the dungeon raycast navigation view as the backdrop — combat stands in the corridor the encounter triggered in; top bar + TURN/PARTY/FOES/RESULT pills; top-centre encounter banner with boss variant; central enemy arena framed art + affix overlay + nameplate/HP meters; left `Combat` command panel with six colour-coded rows + floating picker submenu incl. the M10 Item consumable picker — ally-targeted heal/TP/cure/guard effects from persisted inventory, counts decremented and consumed items persisted through victory/flee/TPK, `"(no items)"` empty state; framed Chronicle Log tail lines; right turn-order art timeline; full-width Guild Party hero cards with portraits, class, HP/TP gradient meters with HP trail + badges; floating numbers; key hints) → victory clears the cell + fires flags, flee resumes, TPK wakes at the Cathedral (10% gold penalty, dungeon state persists); M6 story-arc game surface — `ChroniclerCallAdapter` + `RaonDialogueEngine.RequestRawAsync` (raw chronicler/epilogue branch; shared schema block + chronicler override), `CampaignLoadingScene` (the §5.1 loading line + per-quest `Quest k of N written…` progress + dim CPU-minutes note behind the title's chronicler path; Task.Run worker; stub fallback on no model/failure), `TitleScene` `LLMRPG_ARC` routing (`auto`/`chronicler`/`stub`; instant stub toast `stub arc — no model`; Continue `· completed`, load-old `· read-only`, read-only toast), `TownGame` host `TryLoadCampaign`/`ReturnToTitle`/read-only `Autosave` guard + epilogue orchestration (final story quest completed → background epilogue call → atomic `completed` write → `ChronicleScene` overlay), `ChronicleScene` (full-screen epilogue overlay: header `{campaignName} — Day {day} · the chronicle ends`, wrapped narration, Ruler placeholder frame — M7 art; Enter/Esc returns to the title); M14 status + equip — the town hub shows the bottom Guild Party hero cards (portraits, class, HP/TP meters — same bottom-row layout as combat/navigation) with a drawn `Character Status [Y]` chip; the status screen's X and the dungeon's X/gamepad X push the shared `EquipScene` (active-party member tabs, step-A slot list, step-B compatible owned stacks + `Unequip {name}`, Enter commits via pure `EquipOps` with autosave + selection restore, Esc walks step B → step A → pop); dungeon keyboard Y opens `StatusScene`; gear chests grant their item to the persisted inventory with a `Found {name} — X: equip` toast and band-aware `ThemeDef.GearPools` add equipment to chest draws; combat has no equip entry; `--scaffold` retired at M3 (exits 1); POC 1 grid viewer via `--grid <campaign-dir>`; POC 2 dungeon exploration scene via `--explore <campaign-dir>` — the interim walk path uses the shared travelable rule and merges fired flags into `world.json`; `--explore`/`--grid` remain dev paths (D13)). |
| `src/LlmRpg.Inference/` | Dialogue engine + backends (headless-testable library): M3 action stack — `RaonActionEngine` (request → parse → validate → repair → fallback), `RaonDialogueEngine.RequestAsync` + the dialog-memory persistence hook, the context builder (system prompt + rolling history + real-state user context); M6 raw branch `RequestRawAsync` (Chronicler/Epilogue modes: one fresh-session raw request, no dialog validator/repair; `RequestAsync` dialog path unchanged). |
| `src/LlmRpg.Core/` | Domain library (zero deps): POC 1 — seeded RNG, dungeon generator (v3 corridor walker) + BFS validator, catalogs, quest binder, save IO, campaign factory; POC 2 — exploration runtime (dungeon state, movement/tile-event runner, headless walk tour); M1 — characters (full Character model — race/class, attributes, derived combat stats, HP/TP, resistances, equipment, alignment, XP curve + cap), the 20-class tree, the deterministic combat engine skeleton + headless campaign-integrated battle (CombatFlow), party + inventory ops; M2 — town domain (TownTime clock, ShopCatalog/ShopOps, BlacksmithOps, TownServices rest/eat/revive, ClassChange, PartyOps roster ops, SaveRepository campaign list); M3 — LLM action domain (Actions/: GameAction wire model, ActionValidator schema + semantic pass + repair prompt, ActionExecutor pure handlers with M4's quest action types wired; DialogMemory/DialogFile §13.5 stores; SaveRepository dialog-memory IO); M4 — quest domain (FlagRegistry snake_case + reserved `castle_variant` + declared/lore derivation; QuestOps pure lifecycle — add/accept/evaluate/turn-in + reward + next-quest unlock, SetFlag, shared IsTravelable; QuestDungeons inline `dg_{theme}_{NN}` creation + existing bind; SideQuestCatalog + CampaignFactory side-quest seeding; QuestActionHandler pure add_quest/create_dungeon/complete_quest handlers; ActionValidator complete_quest active/ready_to_turn_in parity); M5 — dungeon-crawl domain (`DungeonEncounters` §12.8 interval/party/seed recipes; encounter-state fields + `DungeonRunner` step counter + `RandomEncounter` event; `BattleSession` interactive turn driver; `StatusEffects` + 27-row `CombatAbilities` skill/spell table + magic damage axis; `CombatEngine`/`MonsterStats`/`CombatRewards` constants retuned per `docs/design/combat.md`; `CombatFlow.ResolveOutcome`; `DungeonBattleFlow` tile/boss/random battle composition; `TownTime.AfterDungeonTrip` dungeon-trip clock rule); M6 — story domain (`ChroniclerPrompts` + `ChroniclerSchemaOverride`; `IArcCallClient` seam; `ChroniclerArcGenerator` — iterative one-call-per-quest arc authoring, 4–8 quests via the stream-999 draw, call-1 castle pick + lock, per-call seeds, retries/exhaustion, D7 reward band/items, D8 normalization, D10 boss-first alignment, D15 advisory dungeon actions; `EpilogueWriter` — §6.4 single display_dialog + deterministic fallback, never throws; `CampaignCompletion` — IsDue final story quest + complete op). |
| `src/LlmRpg.Poc1/` | POC 1 console harness: `create` / `batch` / `show`, `--chronicler` (real Raon arc authoring), `--selftest`. |
| `src/LlmRpg.Poc2/` | POC 2 console harness: `walk` — headless dungeon walkthrough (target tour + step executor, no combat). |
| `tests/LlmRpg.Inference.Headless/` | Console smoke harness — no display needed. |
| `tests/LlmRpg.Core.Tests/` | Console test harness (65 suites) — generation invariants + §21.1/§21.2 acceptance gates + the M2 acceptance suite (`M2AcceptanceTests`) + the M3 acceptance suite (`M3AcceptanceTests`) + the M4 acceptance suite (`M4AcceptanceTests`) + the M5 acceptance suite (`M5AcceptanceTests`) + the M6 acceptance suite (`M6AcceptanceTests`) + the M7 acceptance suite (`M7AcceptanceTests`) + M13 `StrafeTests` + M10 `ConsumableItemTests` + M14 `EquipOpsTests` + M8–M12 domain suites. |
| `themes/` | **Theme packs** — `manifest.json` (UI name, description, art style, full data) + per-pack `assets/`, `asset-list.json`, `asset-manifest.json`, `generated-assets.json`; built-ins: `high_fantasy`, `anime_jrpg` (shown as “Anime Dungeon Crawl”), `gothic`; user packs install to `<save-root>/themes/`; see [`themes/README.md`](themes/README.md) and the CLI in `src/LlmRpg.ThemeCli/` |
| `docs/research/` | Session research records. |
| `docs/design/game-spec.md` | Full game specification (v0.9 draft) — campaigns, quests/flags, dungeon generation, LLM action protocol. |

## Theme packs (data-driven content + assets)

Campaigns select an installed theme pack (the New Campaign flow lists packs by
their manifest display name). A pack owns races/classes/abilities, items,
consumables, blacksmith recipes, ordered dungeon themes (arbitrary count,
multiple variations per family, each with one or more tilesets mixed by the
generator), bestiary, bosses, NPC roster, castles, town labels/art, side
quests, story copy and all art/audio. Static catalog facades delegate to the
active pack (`ThemePackRegistry`), preserving `high_fantasy` as the default.

```bash
# Theme pack CLI (list / show / validate / assets / reindex / generate / install / scaffold)
dotnet run --project src/LlmRpg.ThemeCli -c Release -- list
dotnet run --project src/LlmRpg.ThemeCli -c Release -- validate gothic --strict
dotnet run --project src/LlmRpg.ThemeCli -c Release -- generate gothic   # resume-safe: skips existing files

# Play with a pack: create a new campaign and pick the pack in the title flow
dotnet run --project src/LlmRpg.Game -c Release
```

Docs: [`themes/README.md`](themes/README.md) (manifest schema, asset layout,
multi-tileset rules, CLI details, art-style prompts).

## Inference architecture

- **In-process mainline LLamaSharp** (primary): NuGet LLamaSharp 1.1.2 with
  the `LLamaSharp.Backend.Vulkan` package's prebuilt mainline llama.cpp
  natives (an explicit `LLMRPG_NATIVE` can still load a custom/legacy lib);
  per-turn `ChatSession` with a custom history transform —
  `Gemma4ChatTransform` for Gemma 4 (the default model), `RaonChatTransform`
  for the legacy Raon-1 nano path; thinking block stripped from stream and
  history.
- **Sidecar `llama-server`** (automatic runtime fallback): loopback HTTP
  server (binary from `LLMRPG_SERVER`, beside the app, or the dev machine's
  `raon-native/` dir); rolling history re-sent per request.
- **Canned lines** (last resort): per-NPC fallback lines when no model is
  available; also served on per-turn runtime failures.

Thinking is always on (§13.1) and bounded in the GRAMMAR (M8 D-M8-1): the
action grammar's think-budget slot chain caps the think body at 255 chars
and forces a transition message + `</think>` at the boundary, so the answer
always gets output-cap headroom on BOTH backends without a native hook
(the sidecar's `--reasoning-budget` flag stays as the token-exact safety
net). The item catalog is enumerated in the grammar too (closed static
set), so `item_id`s cannot leave the catalog.

Inference never runs on the render/update thread (game scene dispatches every
turn to the thread pool).

**Context window (M8 story/dialogue depth):** both backends default to a
**32,768-token** context window (`RaonOptions.ContextSize` +
`RaonRuntimeConfig.GameContextSize`, env override `LLMRPG_CONTEXT`) so the
sidecar `llama-server` has room for the system prompt, the state-colored
story/dialogue context, quest/arc text and the rolling dialog history — the
old 4k window was too small for the richer conversations. The model's
published context length is 262,144.

## Dev machine setup (already done on the build host)

Stable data dir `~/.local/share/llm-rpg/` (override with `XDG_DATA_HOME`):

- `models/raon-1-nano-Q4_K_M.gguf` + `LICENSE`
- `raon-native/linux-x64/` — fork `libllama.so*`, `libggml*.so*`, sidecar
  closure (`llama-server`, `libllama-server-impl.so`, `libllama-common.so*`,
  `libmtmd.so*`), all RUNPATH-patched to `$ORIGIN`

## Build & run

```bash
dotnet build llm-rpg.slnx -c Release

# Headless smoke test (3-turn Maren test; assertions on caps/EOS/leaks)
dotnet run --project tests/LlmRpg.Inference.Headless -c Release            # CPU
dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --gpu   # Vulkan (all layers)

# Game (needs a display)
dotnet run --project src/LlmRpg.Game -c Release
```

### POC 1 — campaign generator + grid-map validator (done 2026-12-20)

Headless-first POC 1: seeded campaign creation (story arc → carved,
quest-bound dungeon saves) + the §21.1 acceptance gate. Combat/town/dialog
are out of scope — see [`docs/plans/poc1.md`](docs/plans/poc1.md) for the plan.

Dungeon carving was rewritten post-plan to the v3 run-based corridor
walker (2026-12-21; supersedes the v2 per-step persistence walk that
measured as blobby caves): beacon-guided straight runs + 90° bends,
cadence branches, 3×3 rooms, capped joins, and a 20% coverage floor in
validation — see
[`docs/research/tunneler-algorithms.md`](docs/research/tunneler-algorithms.md)
for the algorithm research, and the Phase 2 revision note in the plan for
the measured batch stats.

```bash
# New campaign — summary, per-quest lines, per-floor ASCII grids + stats
# (output defaults to a temp dir, never the real save dir)
dotnet run --project src/LlmRpg.Poc1 -c Release -- create --name "My Campaign" --seed 42

# Re-inspect a created campaign without regenerating — campaign/party/inventory/
# quests + per-floor grids (root printed by create; --campaign defaults to campaigns/current)
dotnet run --project src/LlmRpg.Poc1 -c Release -- show --out <root-printed-by-create>

# Batch validation — stats table vs §12.2 targets, duplicate detection, BATCH PASS
dotnet run --project src/LlmRpg.Poc1 -c Release -- batch --count 50

# Grid viewer over a created campaign dir (needs a display)
dotnet run --project src/LlmRpg.Game -c Release -- --grid <campaign-dir>

# Invariants (65 suites: POC 1 + POC 2 + M1 + M2 + M3 + M4 + M5 + M6 + M7 + M13) + Chronicler parser self-test
dotnet run --project tests/LlmRpg.Core.Tests -c Release
dotnet run --project src/LlmRpg.Poc1 -c Release -- --selftest

# Optional: real Raon Chronicler authors the arc (model present; CPU ≈ 3 min;
# falls back to the stub arc with a notice when unavailable)
dotnet run --project src/LlmRpg.Poc1 -c Release -- create --chronicler --name "Chronicler" --seed 1
```

Runtime configuration via environment variables (see
`src/LlmRpg.Game/RaonRuntimeConfig.cs`): `LLMRPG_MODEL`, `LLMRPG_NATIVE`,
`LLMRPG_SERVER`, `LLMRPG_BACKEND` (`auto|inprocess|sidecar|canned`),
`LLMRPG_GPU` (0 = CPU, 99 = all layers), `LLMRPG_VULKAN_DEVICE`,
`LLMRPG_THREADS`, `LLMRPG_ARC` (`auto|chronicler|stub`, default auto — M6 story-arc generation routing).

Old NVIDIA GPUs (1080 Ti class) need `-fa off` equivalents for the MLA
layers (`expected GQA ratio multiple of 8`) — see session1.md.

### POC 2 — dungeon walkthrough (done 2026-12-21)

Headless-first POC 2: pick a dungeon from a campaign's travelable list and
walk it floor-to-floor — movement/collision, tile events (chests, locked
doors, teleports, stairs, monster markers), flag firing, per-dungeon
persistence with re-entry resume — validating exploration before combat
exists. Combat/town/dialog are out of scope — see
[`docs/plans/poc2.md`](docs/plans/poc2.md) for the plan.

```bash
# Headless walk — create a seeded campaign ("POC 2 Walk") and tour its dungeon
dotnet run --project src/LlmRpg.Poc2 -c Release -- walk --create --seed 4242 --out <root>

# Walk an existing campaign again (resumes from the saved state);
# --dungeon <id> picks any accessible dungeon (defaults to the travelable list)
dotnet run --project src/LlmRpg.Poc2 -c Release -- walk --out <root>
dotnet run --project src/LlmRpg.Poc2 -c Release -- walk --out <root> --dungeon <id>

# Exploration scene — first-person placeholder view + fog-of-war minimap
# (needs a display; Esc saves and returns to the dungeon list, then exits)
dotnet run --project src/LlmRpg.Game -c Release -- --explore <campaign-dir>
```

### M1 — characters, class tree, combat skeleton (done 2026-12-21)

M1 is domain-library-only: no new CLI, no new projects. Core ships the
full Character model (race/class, attributes, derived combat stats,
HP/TP, resistances, equipment, alignment, XP curve + cap), the 20-class
tree, the deterministic combat engine skeleton with its headless
campaign-integrated battle flow (CombatFlow), and party + inventory ops.
Verified by the full headless suite run — `M1AcceptanceTests` encodes the
§20 acceptance gate.

```bash
# Full test run (65 suites: POC 1 + POC 2 + M1 + M2 + M3 + M4 + M5 + M6 + M7 + M13 + M14)
dotnet run --project tests/LlmRpg.Core.Tests -c Release
```

### M2 — town hub (done 2026-12-22)

M2 ships the playable town loop — no LLM required. The 8-location town
hub (guild hall, blacksmith's forge, apothecary & shop, sunlit inn, holy
cathedral, castle, labyrinth entrance, bar & tavern) runs on
deterministic shops (ShopCatalog/ShopOps + BlacksmithOps) and town
services (rest/eat/revive); the guild adds roster/party ops + class
change; the status screen shows party/stats/inventory panels; the title
carries the campaign lifecycle with the §20 placeholder arc; and
autosave fires on the §5.2 trigger set + campaign exit. Verified
headless by `M2AcceptanceTests` — the §20 sign-off gate.

```bash
# Town hub (XDG default save root)
dotnet run --project src/LlmRpg.Game -c Release

# Dev/playtest root — experiments NEVER point at the real save dir
dotnet run --project src/LlmRpg.Game -c Release -- --root <dir>

# (the --scaffold flag is retired at M3 — it exits 1 with a retired message;
#  the dialog scene replaced the Maren scaffold)

# POC paths unchanged: --grid <campaign-dir> / --explore <campaign-dir>

# Full test run (65 suites: POC 1 + POC 2 + M1 + M2 + M3 + M4 + M5 + M6 + M7 + M13 + M14)
dotnet run --project tests/LlmRpg.Core.Tests -c Release
```

M2 status: done (2026-12-22) — next milestone: M3, LLM NPC dialogue.

### M3 — LLM NPC dialogue (done 2026-12-24)

M3 makes the town talk: every location scene carries talk rows (tavern,
inn, guild, cathedral, castle) whose Enter pushes the `DialogScene` —
portrait placeholder + mood tints, a scene-owned typewriter, the §7 topic
menu plus free text — against the local Raon model. `TownGame` owns the
engine (`RaonRuntimeConfig`: one temperature constant, dialog-array
grammar when the roster is loaded, castle-hint injection); the action
protocol runs validate → one repair retry → pure execute
(`ActionExecutor`: `display_dialog` streams into the typewriter,
`set_flag` / `give_item` / `take_item` land, the quest types reject with
the M4 milestone reason); dialog memory (§13.5 rolling record +
quest-scoped excerpts) persists per NPC through the save repository.
With no model at all, canned lines serve every turn (pillar 4 — the town
loop stays fully playable).

```bash
# Town hub with the local model (in-process → sidecar → canned fallback chain)
dotnet run --project src/LlmRpg.Game -c Release

# No model at all — canned lines serve every turn
LLMRPG_BACKEND=canned dotnet run --project src/LlmRpg.Game -c Release

# Runtime configuration via environment variables
# (see src/LlmRpg.Game/RaonRuntimeConfig.cs): LLMRPG_MODEL, LLMRPG_NATIVE,
# LLMRPG_SERVER, LLMRPG_BACKEND (auto|inprocess|sidecar|canned), LLMRPG_GPU,
# LLMRPG_VULKAN_DEVICE, LLMRPG_THREADS, LLMRPG_CONTEXT (default 32768)

# Golden harness — canned + synthetic sections (live section model-gated)
dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --mode canned
dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions

# Live golden run (dev machine — the §20 <5% invalid-after-repair measurement)
dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions \
  --mode sidecar --server ~/.local/share/llm-rpg/raon-native/linux-x64/llama-server \
  --gpu --device Vulkan1

# Full test run (65 suites: POC 1 + POC 2 + M1 + M2 + M3 + M4 + M5 + M6 + M7 + M13 + M14)
dotnet run --project tests/LlmRpg.Core.Tests -c Release
```

M3 status: done (2026-12-24) — next milestone: M4, quests & flags.

### M4 — quests & flags (done 2026-12-24)

M4 ships the quest lifecycle and its journal — no LLM required. The Core
quest domain (`FlagRegistry` declared + lore flags, `QuestOps` pure
add/accept/evaluate/turn-in/reward/next-quest-unlock + `SetFlag`,
`QuestDungeons` inline `dg_{theme}_{NN}` creation + existing bind,
`SideQuestCatalog` seeding 3 posted side quests into every new campaign)
lands on the existing five-file campaign layout (`campaign.json`,
`party.json`, `inventory.json`, `world.json`, `story/arc.json` plus
`dungeons/` map + state files and per-NPC `dialog/` memory). Dialog
`add_quest` / `create_dungeon` / `complete_quest` actions execute through
the M3 action stack (`QuestActionHandler`: pure handlers, persistence in
`DialogScene`'s render-thread apply) and autosave on quest state change
(alongside the castle Ruler turn-in and tavern board accept). The
`QuestJournalScene` — Y on the status screen (town `Y: status`, then
status `Y: journal`), or the guild's `Quest Journal` row — lists visible
quests (completed dimmed), with a detail pane (description, giver,
dungeon, reward) and the pending-flag checklist (`[x]` / `[ ]` per
flag); Enter opens the detail, Esc steps back. The castle's
`Ruler — story quests` row runs the story flow (active progress
`{n}/{N} flags`) through turn-in (reward toast, next story quest
unlocked + its dungeon now travelable), and the tavern's
`Request board — {n} posted` row opens the posted side quests: selecting a
request shows its description with Accept/Reject choices; Accept accepts it
and Reject leaves it posted on the board. Quest
readiness refreshes on campaign load (`EvaluateQuests` after the
five-file read), and the `--explore` interim walk path fires tile flags
that union-merge into `world.json` (D12) — `--explore` now lists
travelable dungeons with no `--dungeon` override. Verified headless by
`M4AcceptanceTests` (the §11.3 worked example — the §20 sign-off gate)
and by the manual §11.3 playtest.

```bash
# Town hub — the M4 quest flow works with or without a model
dotnet run --project src/LlmRpg.Game -c Release

# Dev/playtest root — experiments NEVER point at the real save dir
dotnet run --project src/LlmRpg.Game -c Release -- --root <dir>

# Interim walk path — fire dungeon flags in the exploration scene
# (exit merges them into world.json); or headless via the POC 2 CLI
dotnet run --project src/LlmRpg.Game -c Release -- --explore <campaign-dir>
dotnet run --project src/LlmRpg.Poc2 -c Release -- walk --out <root>

# Full test run (65 suites: POC 1 + POC 2 + M1 + M2 + M3 + M4 + M5 + M6 + M7 + M13 + M14)
dotnet run --project tests/LlmRpg.Core.Tests -c Release
```

M4 status: done (2026-12-24) — next milestone: M5, dungeon crawl.

### M5 — dungeon crawl (done 2026-12-24)

M5 ships the dive → fight → flag → return loop — no LLM required (the
milestone has no inference path at all). Core adds the deterministic
dungeon-crawl runtime: `DungeonEncounters` (the §12.8 encounter interval
rolled per dungeon entry from the campaign + dungeon seeds, theme party
draw, battle-seed recipe), encounter state fields + the `DungeonRunner`
step counter and `RandomEncounter` event, `BattleSession` (the interactive
turn driver over the same engine internals as the batch simulator),
`StatusEffects` (Stun/Freeze/Burn/Poison/Curse) + the 27-row
`CombatAbilities` skill/spell table (class/level-gated, TP-costed — Guard
is the only in-battle TP gain), the enlivened magic damage axis and
constants retuned per `docs/design/combat.md`, `CombatFlow.ResolveOutcome`
(the §9 victory/defeat/fled resolution reusable after an interactive
battle), `DungeonBattleFlow` (tile/boss/random battle composition — boss
tiles resolve to one elite `ForBoss` combatant), and
`TownTime.AfterDungeonTrip` (one phase per completed trip —
Morning→Afternoon→Evening→Night, Night wraps to next morning; exit and TPK
both count).

The playable surface: Labyrinth Entrance's Enter pushes `DiveScene` —
M13 full-window smooth 3D raycast view (textured walls/floor/ceiling, fog,
z-buffered billboards, dust motes, interpolated camera + step bob) as the
background, with floating translucent UI over it: centered two-line HUD
(`dungeon(theme) · floor` / `position · facing · steps · encounter ·
flags · chests`), rotating compass pill, `Labyrinth Chart` minimap panel
(explored cells, entity dots, directional arrow, `Expand (M)` → 512×512
full cartography overlay; Esc closes the map first), facing chip,
word-wrapped tile-event toasts, the M12 entrance-notification panel
(standing on the entrance tile offers a leave-the-dungeon option —
Enter/Space/gamepad A runs the normal exit flow), blocked-move flash and
shadowed footer hints. M14: chests now grant their item to the persisted
inventory (autosaved) — gear toasts add `— X: equip`; X (keyboard/gamepad)
opens `EquipScene` and keyboard Y opens `StatusScene` from the dive. Every successful move keeps the live step counter,
persists the dungeon state file and union-merges fired flags into
`world.json` (D12).
The map reveal is the scene-derived 3×3 neighbourhood around the
persisted `Visited` cells (no Core/save-shape change). Monsters/entities
remain the dungeon generator's own random/dynamic placements — no preset
map locations from the prototype are imported. Uncleared monster/quest tiles
(`M`/`Q`) and the step-interval random encounters push `BattleScene` — the
M11 gothic combat presentation (owner-supplied prototype-combat.jpeg +
prototype palette): full-bleed backdrop = the dungeon raycast navigation
view (the `DiveScene` corridor the encounter triggered in — owner feedback:
combat happens INSIDE the dungeon; the gothic UI floats over it like the
navigation HUD); top bar
(brand, `Battle — Round {n}`, TURN/PARTY/FOES/RESULT HUD pills); top-centre
encounter banner (featured enemy name/HP track + centred status/affix badges,
boss variant with the gold `[BOSS]` banner + gold HP track); central enemy
arena (one framed unit per enemy: monster/boss art or the placeholder initial,
M7 affix aura/tint/particles/enlarge preserved, status/affix badges,
nameplate + HP meter, target-picker highlight, dead KO dim); left `Combat`
command panel (six colour-coded rows Attack/Skill/Spell/Guard/Item/Flee) +
floating picker submenu (Skill/Spell class abilities with TP cost, Item
consumable picker from the persisted inventory stock — name ×qty + effect
summary, `"(no items)"` when empty — and enemy/ally/item target pickers);
framed `Chronicle Log` tail lines coloured by log class (damage/heal/spell/
loot/system, CRITICAL gold, MISS silver); right turn-order timeline with
party/enemy art tokens; full-width `Guild Party` hero cards (character
portrait via `PortraitCatalog` or placeholder initial, name/class, HP/TP
gradient meters with delayed HP damage trail, status badges, active-turn and
target rings, hit pulse, KO badge); floating damage/heal/TP/miss numbers; and
the centred key-hint footer. All five catalog consumables have deterministic
effects (herb/potion heal HP, `chalk_of_warding` grants guard, `fire_remedy`
cures Burn + heals, `warming_salve` cures Freeze + restores TP); item use
spends the turn, draws no RNG, and consumed units persist to `inventory.json`
through victory/flee/TPK. Single-target picks open the target picker.
Victory awards XP/gold/loot from the theme pool and persists party/inventory;
victory on a monster tile clears the cell and fires its flag; flee resumes
the walk; a total party wipe (TPK) wakes the party at the Cathedral, takes
10% of the party's gold, persists the dungeon state (nothing resets),
advances the clock, autosaves, and resets the encounter step counter (a
fresh roll on re-entry, same deterministic interval). Esc in the dive
saves + merges, advances the clock one phase, autosaves and pops back to
the Labyrinth list; `--explore`/`--grid` remain dev paths (D13). Autosave
triggers "dungeon exit/defeat" are now wired (alongside M4's quest state
change). Verified headless by `M5AcceptanceTests` (the §20 gate's headless
half — dive → fight → flag → return + random encounter + TPK + boss,
deterministic seeds) and by the manual §20 playtest (all nine checklist
steps PASS).

Dive controls: `W`/`Up` forward, `S`/`Down` backward (facing preserved),
`A`/`Left` and `D`/`Right` turn in place, `Q`/`E` strafe left/right
(facing preserved — `DungeonRunner.StrafeLeft`/`StrafeRight`),
`Space`/`Enter` interact (on the entrance tile with the M12 notification
showing it leaves the dungeon instead; otherwise unlocks the locked door
ahead when present; the action key never moves the party forward), `X` opens the equip screen,
`Y` opens the character status screen, `M` toggles the expanded map,
`Esc` closes the map first else saves and leaves the dungeon (one level —
back to the Labyrinth Entrance list). Gamepad: d-pad + left stick
move/turn, `LB`/`RB` strafe, `A` interact (same entrance-leave), `X` equip,
`Y` map, `Back` closes map / leaves. Battle controls (keyboard only): `Up`/`W` and
`Down`/`S` select, `Enter`/`Space` confirm, `Esc` backs out of a
target/ability picker (there is no battle exit — use Flee); enemy turns
stream automatically. Encounter mechanics: each dungeon carries
`encounter_rate` (default 12); on entry the step interval is rolled
deterministically in `[4, encounter_rate]` from the campaign + dungeon
seeds and holds for the visit (§12.8, D3/D4); every `interval` successful
steps (cells moved — counted across floors/stairs/teleports, persisted
with the dungeon state) fires a random encounter drawn from the theme's
level-band party pool and scaled to the dungeon level, with no tile
consumed. Tile-triggered monster tiles fire their own battle; if both
trigger on the same step, the tile battle takes precedence.

```bash
# Town hub — the M5 dive → fight → flag → return loop works without a model
dotnet run --project src/LlmRpg.Game -c Release

# Dev/playtest root — experiments NEVER point at the real save dir
dotnet run --project src/LlmRpg.Game -c Release -- --root <dir>

# Dev paths kept for POC inspection (D13): --grid / --explore
dotnet run --project src/LlmRpg.Game -c Release -- --grid <campaign-dir>
dotnet run --project src/LlmRpg.Game -c Release -- --explore <campaign-dir>

# Full test run (65 suites: POC 1 + POC 2 + M1 + M2 + M3 + M4 + M5 + M6 + M7 + M13 + M14)
dotnet run --project tests/LlmRpg.Core.Tests -c Release
```

M5 status: done (2026-12-24) — next milestone: M6, story arc.

### M6 — story arc (done 2026-12-24)

M6 ships the real LLM Chronicler behind the §5.1 loading screen: iterative
chained arc generation over the M3 action protocol through the narrow
`IArcCallClient` seam. `ChroniclerArcGenerator` authors 4–8 story quests one
call per quest (the stream-999 draw), locks the castle variant on call 1,
derives per-call seeds, retries and falls back to the deterministic stub on
exhaustion, normalizes to D8, applies the D7 reward band/items, aligns the
final boss from the catalog pool with the theme (D10 boss-first/theme
alignment), and passes D15 advisory dungeon actions. The ending domain adds
`EpilogueWriter` (§6.4 single `display_dialog` + deterministic fallback that
never throws) and `CampaignCompletion` (`IsDue` on the final story quest
reaching `completed` + the completed-status op). No model,
`LLMRPG_BACKEND=canned`, or `LLMRPG_ARC=stub` yields an instant stub arc
with the toast `stub arc — no model`, so campaign creation never fails
without a model; a real model (`LLMRPG_MODEL` etc.) is required for
Chronicler arc generation — Vulkan costs ~1–2 s per call, CPU can take
minutes (one-time, behind the loading screen), with a 512-token cap per call.

The playable surface: `ChroniclerCallAdapter` + `RaonDialogueEngine.RequestRawAsync`
(raw chronicler/epilogue branch: shared schema block + chronicler override,
one fresh-session request, no dialog validator/repair); `CampaignLoadingScene`
shows "The chronicle is written… the castle takes shape" with per-quest
`Quest k of N written…` progress and the dim CPU-minutes note behind the
title's chronicler path (a `Task.Run` worker, stub fallback on no
model/failure); `TitleScene` routes `LLMRPG_ARC` (`auto`/`chronicler`/`stub`),
marks archives `· completed` / `· read-only` and shows the read-only toast;
`TownGame` hosts `TryLoadCampaign`/`ReturnToTitle`, the read-only `Autosave`
guard, and epilogue orchestration (final story quest completed → background
epilogue call → atomic `completed` write → `ChronicleScene` overlay).
`ChronicleScene` is the full-screen epilogue overlay — header
`{campaignName} — Day {day} · the chronicle ends`, wrapped narration, and the
Ruler placeholder frame (M7 art); Enter/Esc returns to the rebuilt title so
a new campaign can start immediately. Completed campaigns stay loadable
read-write until completion, then become a read-only archive. Verified
headless by `M6AcceptanceTests` (the §20 gate's headless half; 56 suites)
and by the full-campaign real-model playtest (start → epilogue;
arc-coherence review PASS; documented fixture-accelerated mid-arc flags).

```bash
# Story arc with a real model (Chronicler behind the loading screen)
LLMRPG_ARC=chronicler LLMRPG_GPU=99 LLMRPG_VULKAN_DEVICE=Vulkan1 \
  dotnet run --project src/LlmRpg.Game -c Release

# Forced no-model stub arc (instant, no loading screen)
LLMRPG_ARC=stub dotnet run --project src/LlmRpg.Game -c Release

# Dev/playtest root — experiments NEVER point at the real save dir
dotnet run --project src/LlmRpg.Game -c Release -- --root <dir>

# Full test run (65 suites: POC 1 + POC 2 + M1 + M2 + M3 + M4 + M5 + M6 + M7 + M13 + M14)
dotnet run --project tests/LlmRpg.Core.Tests -c Release
```

M6 status: done (2026-12-24) — next milestone: M7, content & polish.

### M7 — content & polish (done 2026-12-25)

M7 ships the v1 content surface behind the owner-supplied asset contract
(D1/D2): `themes/high_fantasy/asset-manifest.json` pins the v1 high-fantasy binary paths (116
entries — 106 PNG + 10 WAV) and the Core loader/validator + the Game-side
plain-file `AssetLoader` resolve them at runtime — no MGCB pipeline
(`Content.mgcb` stays fonts-only), and a missing file never fails the
load (tinted quads / silence — the placeholder path stays green; the
drop-in procedure + per-kind format constraints live in
[`themes/README.md`](themes/README.md)). Content data landed headless:
`MonsterArtMap` (species→art-key with the §15.8 shared-family overlap),
the `BossDef` extension + the 9-boss fill (minion composition bands,
loot items + shards, art keys — D5), `PortraitCatalog` (npc / race×path
character / castle-occupant keys — D7), and the §15.9 affix engine
(seeded roll + theme weighting + stacking + combat wiring — the
reconciliation-added T1.5/T2.4 cards).

The balance pass retuned the one-block constants in place (LevelScaling
stat bands + story curve, MonsterStats archetypes + boss bonus, shop/
service pricing, CombatRewards gold/loot bands, boss loot payout +
encounter rates) with `BalanceTests` pinning the invariants (D4).
Latency tuning + the CPU fallback path (§13.1/R3): sampling/caps
retuned (temperature 0.2; caps 256/512/512), the dialog-context
≤600-token cap + over-cap alert (§18), the §13.1 warmup dummy
generation, and the backend-chain verification (in-process → sidecar →
canned); the CPU path is the default (`LLMRPG_GPU=0` — the model lives
at `~/.local/share/llm-rpg/models/`, the fork natives at
`~/.local/share/llm-rpg/raon-native/linux-x64/`; see "Dev machine setup"
above). Bundling attribution (R8): the root `NOTICE` is the canonical
file — bundling is decided at ship-candidate, this milestone.

The art integration (T4.x): theme tilesets + decor → the exploration
scene, ambience/music loops (scene-owned — D3), monster + boss battle
art with the affix presentation (D6), the town fixed theme (backdrop +
8 location arts + the identity line M2 cut), NPC + character portraits
→ Dialog/Status scenes, the 4 v1 castle variant packs + the documented
non-v1 placeholder fallback (D8), and the Settings screen (backend/GPU
pickers + read-only env display — D11). The polish queue (D10) shipped:
the guild double-highlight focus model (`MenuList.Focused`), row/toast
clipping (ellipsize / wrap / truncate), and the rename clear-all
gesture (selection replace-by-default + Ctrl+Backspace).

Verified by `M7AcceptanceTests` (six sections — manifest/catalog
integrity, art-map coverage, boss completeness, portrait key contracts,
sampled balance bounds, determinism; 62 suites — the headless half of
the §20 gate) + the launch pre-check (the ship-candidate binary boots
with the real model — auto backend → in-process CPU, title renders, Esc
exits 0; the early-Esc engine-dispose race the pre-check found is fixed
— `UnloadContent` joins the startup worker before disposing) + the
owner's ship-candidate playtest (T6.2 signed off; its six findings are
tracked as fix milestones M8–M13 — see the M7 status line below;
checklist + evidence in
[`docs/handoffs/m7-phase-6-handoff.md`](docs/handoffs/m7-phase-6-handoff.md)
and [`docs/handoffs/m7-t62-playtest-feedback.md`](docs/handoffs/m7-t62-playtest-feedback.md)).

```bash
# Ship-candidate run — the real model behind the title (auto backend;
# CPU is the default — LLMRPG_GPU=0; Vulkan: LLMRPG_GPU=99)
dotnet run --project src/LlmRpg.Game -c Release

# Dev/playtest root — experiments NEVER point at the real save dir
dotnet run --project src/LlmRpg.Game -c Release -- --root <dir>

# Owner art/audio drop-in: place files under the pack assets dir per its asset-list.json / asset-manifest.json —
# NO rebuild (missing files degrade to placeholders — themes/README.md)

# Full test run (65 suites: POC 1 + POC 2 + M1 + M2 + M3 + M4 + M5 + M6 + M7 + M13 + M14)
dotnet run --project tests/LlmRpg.Core.Tests -c Release

# Golden harness — canned + synthetic sections (live section model-gated)
dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --mode canned
dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions
```

M7 status: done (2026-12-25) — T6.1 acceptance green and T6.2 signed off; the owner's ship-candidate playtest returned six findings (canned ruler dialogue, dungeon visibility, combat item stub + UI, entrance tile prompt, dungeon navigation/minimap) — tracked forward as fix milestones M8–M13 in [`docs/plans/playtest-fixes.md`](docs/plans/playtest-fixes.md) (feedback record: [`docs/handoffs/m7-t62-playtest-feedback.md`](docs/handoffs/m7-t62-playtest-feedback.md)).

M13 status: done (2026-12-25) — smooth textured 3D raycast dungeon view (full-window background with floating translucent UI: HUD bar, compass pill, Labyrinth Chart minimap, facing chip, toasts, shadowed hints), M-expanded 512×512 cartography overlay, Q/E strafe + Space/Enter interact + M map (gamepad parity), placeholder tier green; 62 suites; visual/fps/battle/flee/TPK/exit smoke evidence in [`docs/handoffs/m13-handoff.md`](docs/handoffs/m13-handoff.md). Next: M8–M12 (owner order: M8 → M9 → M10 → M12 → M11).

M8 status: done (2026-12-25) — real-model dialogue on the default backend: the grammar-enforced think budget (D-M8-1, both backends, no native hook) + the grammar item-id enum + the unified 512 dialog cap (D12's 256 ceiling superseded) close the owner's canned-ruler finding; 0% invalid-after-repair across in-process CPU / in-process Vulkan / sidecar (20/20 turns over the castle trio + guildmaster; 1 repair, accepted); real-game turn evidence in [`docs/handoffs/m8-handoff.md`](docs/handoffs/m8-handoff.md).

M8 story/dialogue depth (2026-12-25) — each campaign is one book: a company of heroes from the guild answers the Ruler's call to adventure, each story quest is one chapter played out in its dungeon, and quest descriptions + dungeon-theme selection follow that chapter's perspective (stub + Chronicler prompts; `StoryNarrative`). Dialogue is longer and characterful: the system prompt asks for 4–6 full sentences / 55–110 words with the NPC's own opinion and point of view, the validator cap rose 40 → 160 words, the active pack manifest personas carry explicit viewpoints, and `DialogScene` pages/scrolls long wrapped replies. The per-turn `<story>` context block carries chapter number, story length, completed chapters + dialogue stage, and the system prompt conditions the NPC's stance on that stage: opening/early chapters treat the party as unknown guild members hearing what just happened; late/final chapters recognize proven heroes and point them at the final conflict. The actual player question travels in `<player topic="...">` and a closing question rule + context reminder tell the model to answer that exact topic directly in fresh wording rather than echoing its previous reply; the game-path temperature was raised 0.2 → 0.4 → 0.6 (owner tuning). Both backends now default to a 32,768-token context window (LLMRPG_CONTEXT override); details in [`docs/handoffs/m8-story-dialogue-handoff.md`](docs/handoffs/m8-story-dialogue-handoff.md).

M9 status: done (2026-12-25) — dungeon unlock progression (Rule A): a fresh campaign exposes exactly one travelable dungeon (quest 1); posted side-quest dungeons lock until accepted (story-gate escape keeps quest 1's shared barkeep-bound dungeon travelable); story turn-in unlocks the next story dungeon; locked dungeons are omitted (no hint row); evidence in [`docs/handoffs/m9-handoff.md`](docs/handoffs/m9-handoff.md).

M10 status: done (2026-12-25) — combat item use: Item is live in `BattleScene` (consumable picker from live inventory with counts/effect summaries and `"(no items)"` empty state → ally target picker), every catalog consumable has a deterministic effect row (`ConsumableEffects`: flat/percent heals, TP restore, Burn/Freeze cures, guard grant); item use spends the turn, draws no RNG, and consumed stacks persist to `inventory.json` on victory/flee/TPK via `BattleResult.ConsumedItems` → `CombatFlow.ResolveOutcome`; the stale M5 hint is gone; 64 suites; smoke evidence in [`docs/handoffs/m10-handoff.md`](docs/handoffs/m10-handoff.md).

M11 status: done (2026-12-26) — gothic combat presentation matching the owner's `prototype-combat.jpeg` + prototype palette: full-bleed generated crypt-hall backdrop, top bar + HUD pills, top-centre encounter banner with boss variant, framed enemy arena art with affix overlay/badges, left `Combat` colour-coded command panel + floating picker submenu, framed colour-coded Chronicle Log lines, right turn-order art timeline, full-width Guild Party hero cards (portraits, class, HP/TP gradient meters with delayed HP trail + badges), floating numbers + key hints; new shared `Ui/GothicUi.cs` kit (M13 `DiveChart` chrome delegates); both tiers visual smoke 55/55 + victory/flee/TPK/boss evidence in [`docs/handoffs/m11-handoff.md`](docs/handoffs/m11-handoff.md); 64 suites (unchanged); next: owner re-playtest + sign-off. Post-M14 owner feedback replaced the generated crypt-hall backdrop with the dungeon raycast navigation view — the fight stands in the corridor the encounter triggered in.

M14 status: done (2026-12-26) — status button + equip gear (town, dungeon, not combat): the town hub shows the bottom Guild Party hero cards (owner feedback: characters positioned like the navigation screen; HP/TP moved from the top text band into the bottom cards) plus the drawn `Character Status [Y]` chip; `StatusScene` X and dungeon `DiveScene` X/gamepad X open the shared `EquipScene` (active-party member tabs, step-A slot list, step-B compatible stacks + `Unequip {name}`, Enter commits through pure `EquipOps` with autosave + selection restore, Esc walks step B → step A → pop); dungeon keyboard Y opens `StatusScene`; chests grant their loot to the persisted inventory (`Found {name} — X: equip` toast for gear) and band-aware `GearPools` add equipment to chest draws (one merged pool draw, determinism preserved); combat has no equip entry; 65 suites; smoke 18/18 + plan/decisions in [`docs/handoffs/m14-handoff.md`](docs/handoffs/m14-handoff.md).

## Licensing notes

- Raon-1 nano model: Apache-2.0 (KRAFTON). Model bundling is decided at
  ship-candidate (this milestone, M7) — the root `NOTICE` is the canonical
  bundling attribution file (covers the model, the llama.cpp fork,
  LLamaSharp, and the font).
- LLamaSharp: MIT (SciSharp STACK) — consumed as NuGet packages 1.1.2
  (`LLamaSharp` + `LLamaSharp.Backend.Vulkan`; the latter ships prebuilt
  mainline llama.cpp natives, MIT). Upstream:
  https://github.com/SciSharp/LLamaSharp
- llama.cpp fork: MIT (KRAFTON `raon-1-nano` branch) — bundled native libs
  require attribution when shipped.
- `DejaVuSansMono.ttf` (scaffold test-scene font): DejaVu license
  (Bitstream Vera-derived, freely redistributable).
- `LlmRpgCJKJP.otf` / `LlmRpgCJKSC.otf` (subset fonts for Japanese and
  Simplified Chinese generated campaigns; built from Noto Sans Mono CJK):
  SIL Open Font License 1.1 — see `NOTICE` item 5.

Post-M14 owner feedback: the reusable sliced card-border system (`ui/card_border/` pieces via `GothicUi.DrawCardBorder`) now frames hero cards, status, town menus/shops/conversations, combat panels, and navigation HUD/chart/map/compass; the town screens now draw their unique regenerated location backgrounds (`town/locations/*.png`), framed with the shared card-border image across the town hub menu, location/shop menus, and conversation screens (`Ui/TownChrome.cs`; conversation backdrops follow the source location, Castle uses the variant interior); the town hub now uses the bottom Guild Party hero-card row (shared `Ui/PartyCardPainter.cs` with combat: portraits, name/class, HP/TP meters) instead of the top text party band; all portrait art is RGBA PNG with a transparent background, regenerated with qwen-image 2.1 (`qwen-image`). Hero cards are layered bottom → top: class-based backdrop image (`ui/class_backdrops/{fighter,mage,acolyte,rogue}.png`) → styled border image (`ui/card_border.png`, transparent center) → character portrait drawn larger than the background box (bust overflows the top/side border like the prototype). Asset generation is tracked in [`themes/high_fantasy/generated-assets.json`](themes/high_fantasy/generated-assets.json) and per-pack `generated-assets.json`; the working theme/layered-card checklist is [`docs/design/asset-list.md`](docs/design/asset-list.md) — see also [`themes/README.md`](themes/README.md).
