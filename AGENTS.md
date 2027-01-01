# agent.md — Project Directory Map

Desktop RPG with LLM-pre-generated campaign content (dialogue, quests, epilogue) — default: Gemma 4 E2B via mainline LLamaSharp; legacy Raon-1 nano path on the KRAFTON fork natives. MonoGame / C#, .NET solution `llm-rpg.slnx`.

## Top level

```
llm-rpg/
├── llm-rpg.slnx              # Solution file (folders: /src, /tests)
├── README.md                 # Project overview, layout table, build & run instructions
├── agent.md                  # THIS file — repo map + tooling notes (tracked; commit edits)
├── NOTICE                    # Bundling attribution — model / llama.cpp fork / LLamaSharp / fonts
├── .gitignore                # .NET/MonoGame build outputs, IDE files, content intermediates
├── prototype-*.jpeg          # 4 prototype screenshots (town, dungeon crawl, stat screen, combat)
├── docs/                     # Design docs, plans, research
├── src/                      # 6 C# projects
├── themes/                   # Built-in theme packs (high_fantasy, anime_jrpg, gothic) —
│                             # staged under $(OutDir)themes/ by the Game csproj
└── tests/                    # 2 test harnesses
```

## docs/

Project documentation: the authoritative design spec, milestone implementation plans,
and research records. ~16,400 lines total.

```
docs/
├── design/
│   ├── game-spec.md                  # The single authoritative spec (1163 lines, v0.10 draft)
│   ├── combat.md                     # Combat design pass (M5 phase 0 — engine/balance source)
│   ├── campaign-script-state-machine.md  # Campaign script generation design (states/dialogue)
│   └── asset-list.md                 # Theme/layered-card art working checklist
├── plans/
│   ├── m14-status-equip.md           # M14 plan — status button + equip gear (town/dungeon; combat excluded)
│   ├── playtest-fixes.md             # M8–M13 fix-milestone queue (owner's M7 playtest findings)
│   ├── poc1.md                       # POC 1 plan — campaign generator + grid validator
│   ├── poc2.md                       # POC 2 plan — dungeon walkthrough (no combat)
│   ├── m1.md                         # M1 plan — characters, class tree, combat skeleton
│   ├── m2.md                         # M2 plan — town hub (8 locations, shops, guild, lifecycle)
│   ├── m3.md                         # M3 plan — LLM dialog (action protocol, DialogScene, talk rows)
│   ├── m4.md                         # M4 plan — quests & flags (quest domain, journal, turn-in loop)
│   ├── m5.md                         # M5 plan — dungeon crawl (battles, encounters, travel list)
│   ├── m6.md                         # M6 plan — story arc (chronicler, boss, epilogue)
│   └── m7.md                         # M7 plan — content & polish (theme packs, portraits, balance)
└── research/
    ├── session1.md                   # Runtime research & feasibility spike (LLM hosting)
    └── tunneler-algorithms.md        # Dungeon tunneler algorithm research report
```




## src/

> **POC 1 and POC 2 are REFERENCE implementations only.** They document the original proof-of-concept learnings; do NOT update, extend, or fix them to match newer milestones. All new work and learnings belong in the main application (`src/LlmRpg.Core`, `src/LlmRpg.Inference`, `src/LlmRpg.Game`). They stay in the solution as reference harnesses and compile as-is (the one compile-only type qualification for the Core `ChroniclerArcGenerator` name collision stays); pre-existing POC quirks (e.g. POC1 `create` `PrintQuestLines` with side quests) are not regression gates. (Owner directive 2026-12-24: "Don't update the poc. The poc is for reference and does not need updating. You should be integrating the learnings from the poc into the main application.")

### src/LlmRpg.Core/ — Domain library (zero deps)

```
LlmRpg.Core/
├── LlmRpg.Core.csproj
├── CampaignFactory.cs                # Seeded campaign creation entry point
├── Actions/                          # M3 — the LLM dialog action protocol (pure domain)
│   ├── ActionExecutor.cs             # Executes validated actions → ExecutionOutcome
│   ├── ActionValidator.cs            # ValidationContext rules (M4 actions rejected w/ reason)
│   ├── GameAction.cs                 # Action types (DisplayDialogAction…), ActionMood
│   └── QuestActionHandler.cs         # M4 — add_quest/create_dungeon/complete_quest handlers
├── Assets/                           # M7 — asset contracts
│   ├── AssetManifest.cs              # asset-manifest contract (§15.1/§15.2 theme + item)
│   └── PortraitCatalog.cs            # npc / race×path / castle-occupant portrait keys
├── Classes/
│   ├── ClassChange.cs                # M2 — class-change ops
│   ├── ClassTree.cs                  # 20-class tree
│   └── Progression.cs                # XP curve + cap
├── Combat/
│   ├── Affixes.cs                    # M7 — §15.9 affix engine (seeded roll + theme weighting)
│   ├── BattleSession.cs              # M5 — interactive turn driver (pause/resume Simulate)
│   ├── CombatEngine.cs               # Deterministic combat engine
│   ├── CombatFlow.cs                 # Headless campaign-integrated battle
│   ├── CombatModels.cs
│   ├── CombatRewards.cs              # gold/loot bands (M7 retune)
│   ├── ConsumableEffects.cs          # M10 — consumable effect table
│   ├── DungeonBattleFlow.cs          # M5 — tile/boss/random battle composition
│   ├── MonsterStats.cs               # archetypes + boss bonus (M7 retune)
│   └── StatusEffects.cs              # M5 — statuses + skill/spell ability table
├── Dungeons/
│   ├── BossCatalog.cs
│   ├── CastleCatalog.cs
│   ├── DungeonEncounters.cs          # M5 — §12.8 interval/party/seed recipes
│   ├── DungeonGenerator.cs           # v3 run-based corridor walker
│   ├── DungeonRunner.cs              # POC 2 movement/tile-event runner
│   ├── DungeonTilesets.cs            # M7 — per-theme tileset surface roles/mixing
│   ├── Grid.cs
│   ├── GridAsciiRenderer.cs
│   ├── ItemCatalog.cs
│   ├── LevelScaling.cs
│   ├── MonsterArtMap.cs              # M7 — species→battle-art key map (pack-owned)
│   ├── QuestBinder.cs
│   ├── ThemeCatalog.cs
│   ├── TileCode.cs
│   ├── TileRules.cs                  # shared tile semantics (generation/collision/render)
│   └── WalkTour.cs                   # Headless walk tour
├── Models/
│   ├── CampaignModels.cs
│   ├── CharacterModels.cs            # Full Character model (race/class, attributes,
│   │                                 # derived stats, HP/TP, resistances, equipment, alignment)
│   ├── DialogModels.cs               # M3 — dialog context/reply models
│   ├── DungeonModels.cs
│   ├── DungeonStateModels.cs
│   ├── EquipOps.cs                   # M14 — pure equip/unequip (slots, Hp/Tp clamp)
│   ├── InventoryOps.cs
│   ├── PartyOps.cs
│   └── ScriptModels.cs               # pre-generated campaign script (story/script.json)
├── Rng/
│   └── SeededRng.cs
├── Save/
│   ├── DungeonFileIo.cs
│   ├── DungeonStateIo.cs
│   └── SaveRepository.cs
├── Settings/
│   ├── GameSettings.cs               # persisted settings (language, resolution, model file, GPU layers + pinned Vulkan device; SettingsScene)
│   │                                 # VulkanDeviceDiscovery.cs — Vulkan physical-device enumeration for the GPU picker (no llama native needed)
│   ├── InferenceType.cs              # persisted inference type (vulkan/cuda12/cuda13/cpu, default Vulkan)
│   ├── InferenceBackendSelection.cs  # pure InferenceType + detection facts → native-load plan (Phase 3)
│   └── ModelCatalog.cs               # <save-root>/models GGUF discovery + selection resolution
├── Story/
│   ├── ArcCallClient.cs              # M6 — arc-call transport seam (raw JSON action text out)
│   ├── CampaignCompletion.cs         # M6 — epilogue trigger + completed-status transition
│   ├── CampaignLanguages.cs          # campaign-content languages (en/de/es/fr/ja/zh-Hans)
│   ├── CampaignScriptGenerator.cs    # multi-phase campaign script generation
│   ├── CharacterRoll.cs
│   ├── ChroniclerArcGenerator.cs     # M6 — iterative one-call-per-quest arc authoring
│   ├── ChroniclerPrompts.cs          # M6 — prompts + schema override
│   ├── EpilogueWriter.cs             # M6 — §6.4 single display_dialog + fallback
│   ├── FlagRegistry.cs               # M4 — snake_case + reserved castle_variant
│   ├── IArcGenerator.cs
│   ├── QuestDungeons.cs              # M4 — inline dg_{theme}_{NN} creation + bind
│   ├── QuestOps.cs                   # M4 — pure quest lifecycle (add/accept/turn-in)
│   ├── ScriptOps.cs                  # campaign script ops (dialogue-selection resolution)
│   ├── ScriptPrompts.cs              # campaign script prompt builders
│   ├── SideQuestCatalog.cs           # M4 — side-quest catalog + campaign seeding
│   ├── StartingRoster.cs
│   ├── StoryNarrative.cs             # M8 — shared narrative frame (creation + conditioning)
│   ├── StubArcGenerator.cs
│   └── StubScriptGenerator.cs        # deterministic stub script (tests + stub campaigns)
├── Themes/
│   ├── ThemeAssetPlanner.cs          # M7 — required-asset slots per pack
│   ├── ThemePackLoader.cs            # manifest + asset-list/manifest loading
│   ├── ThemePackModels.cs            # ThemePack/ThemeDef/manifest models
│   └── ThemePackStore.cs             # discovery + ThemePackRegistry (active pack) + user store
└── Town/
    ├── BlacksmithOps.cs
    ├── ShopCatalog.cs
    ├── ShopOps.cs
    ├── TownServices.cs               # M2 — services (eat/drink gold costs etc.)
    └── TownTime.cs
```

### src/LlmRpg.Game/ — MonoGame DesktopGL game (needs display)

```
LlmRpg.Game/
├── LlmRpg.Game.csproj                # stages the WHOLE repo themes/ tree under $(OutDir)themes/
├── app.manifest
├── Program.cs                        # Entry; --grid <campaign-dir>, --explore <campaign-dir>;
│                                     # --scaffold retired at M3 (exits 1)
├── TownGame.cs                       # M2/M3 host: scene stack (PushScene/PopScene), engine
│                                     # ownership, autosave, town routing
├── GridViewerGame.cs                 # POC 1 grid-map viewer
├── DungeonWalkGame.cs                # POC 2 exploration scene host
├── ChroniclerCallAdapter.cs          # M6 — IArcCallClient → RequestRawAsync (owns engine,
│                                     # prompt schema block + grammar)
├── RaonRuntimeConfig.cs              # Env-var config: LLMRPG_MODEL, LLMRPG_NATIVE,
│                                     # LLMRPG_SERVER, LLMRPG_BACKEND, LLMRPG_GPU,
│                                     # LLMRPG_VULKAN_DEVICE, LLMRPG_THREADS, LLMRPG_ARC,
│                                     # LLMRPG_CONTEXT
├── Assets/
│   └── AssetLoader.cs                # the host's ONE theme-pack asset loader (scenes share it)
├── Localization/
│   ├── Loc.cs                        # UI string lookup + culture
│   └── Strings*.resx                 # localized strings — en/de/es/fr/ja/zh-Hans
├── Scenes/                           # ITownScene family under the TownGame host
│   ├── TitleScene.cs                 # Title + campaign lifecycle (New: name → seed → theme
│   │                                 # pack → language → Beat → WriteChronicle; Continue/Load-old)
│   ├── TownScene.cs                  # Town hub (8 location rows + status)
│   ├── TavernScene.cs, CastleScene.cs, InnScene.cs, GuildScene.cs, CathedralScene.cs
│   │                                 # Location screens (talk rows push DialogScene — M3;
│   │                                 # Guild also pushes CharacterCreationScene)
│   ├── ShopScene.cs, StatusScene.cs, LabyrinthScene.cs, QuestJournalScene.cs
│   ├── EquipScene.cs                 # M14 — shared equip flow (town Status X / dive X)
│   ├── DialogScene.cs                # M3 T3.3 — LLM dialog (portrait + typewriter + topics)
│   ├── DiveScene.cs, DiveChart.cs, RaycastView.cs   # M5/M13 dungeon crawl (raycast view,
│   │                                 # Labyrinth Chart, navigation)
│   ├── BattleScene.cs                # M5/M11 combat presentation + turn driver
│   ├── CampaignLoadingScene.cs       # M6 — per-quest generation progress + stub fallback
│   ├── ChronicleScene.cs             # M6 — epilogue overlay
│   ├── CharacterCreationScene.cs     # character creation (hero/party card art)
│   ├── SettingsScene.cs              # M7 D11 — backend/GPU/language pickers + env display
│   ├── PocGridScene.cs               # POC 1 grid viewer scene
│   └── DungeonWalkScene.cs           # POC 2 first-person view + fog-of-war minimap
├── Ui/
│   ├── VirtualScreen.cs              # 1024×576 virtual UI units → 1920×1080 backbuffer scale/letterbox
│   ├── Widgets.cs                    # MenuList/MenuRow/HeaderBar (scenes own batch/font)
│   ├── GothicUi.cs                   # shared gothic kit (M11 — cards/pills/log lines; M13 chart delegates)
│   ├── PartyCardPainter.cs           # hero/party cards (combat + town bottom row)
│   ├── TownChrome.cs                 # town location backdrops + card-border framing (post-M14)
│   └── HeroCardArt.cs                # class-backdrop + card-border art loading
├── Content/
│   ├── Content.mgcb                  # MonoGame content pipeline
│   └── Fonts/ (DejaVuSansMono.ttf + LlmRpgCJKJP/Sc.otf; Dialogue + CJK spritefonts)
├── .config/dotnet-tools.json         # (tracked)
├── .vscode/launch.json               # (untracked — gitignored)
└── Icon.bmp, Icon.ico
```

#### Scene navigation tree (main game only; POC hosts excluded)

```
TownGame — src/LlmRpg.Game/TownGame.cs
└── TitleScene — src/LlmRpg.Game/Scenes/TitleScene.cs
    ├── [TopMenu → LoadOld | NameInput → SeedInput → PackSelect → LanguageSelect → Beat]
    ├── SettingsScene — src/LlmRpg.Game/Scenes/SettingsScene.cs
    └── CampaignLoadingScene — src/LlmRpg.Game/Scenes/CampaignLoadingScene.cs
        └── TownScene — src/LlmRpg.Game/Scenes/TownScene.cs
            ├── GuildScene — src/LlmRpg.Game/Scenes/GuildScene.cs
            │   ├── DialogScene — src/LlmRpg.Game/Scenes/DialogScene.cs
            │   ├── QuestJournalScene — src/LlmRpg.Game/Scenes/QuestJournalScene.cs
            │   └── CharacterCreationScene — src/LlmRpg.Game/Scenes/CharacterCreationScene.cs
            ├── ShopScene (blacksmith) — src/LlmRpg.Game/Scenes/ShopScene.cs
            ├── ShopScene (apothecary) — src/LlmRpg.Game/Scenes/ShopScene.cs
            ├── InnScene — src/LlmRpg.Game/Scenes/InnScene.cs
            │   └── DialogScene — src/LlmRpg.Game/Scenes/DialogScene.cs
            ├── CathedralScene — src/LlmRpg.Game/Scenes/CathedralScene.cs
            │   └── DialogScene — src/LlmRpg.Game/Scenes/DialogScene.cs
            ├── CastleScene — src/LlmRpg.Game/Scenes/CastleScene.cs
            │   └── DialogScene — src/LlmRpg.Game/Scenes/DialogScene.cs
            ├── LabyrinthScene — src/LlmRpg.Game/Scenes/LabyrinthScene.cs
            │   └── DiveScene — src/LlmRpg.Game/Scenes/DiveScene.cs
            │       ├── StatusScene — src/LlmRpg.Game/Scenes/StatusScene.cs
            │       │   ├── QuestJournalScene — src/LlmRpg.Game/Scenes/QuestJournalScene.cs
            │       │   └── EquipScene — src/LlmRpg.Game/Scenes/EquipScene.cs
            │       ├── EquipScene — src/LlmRpg.Game/Scenes/EquipScene.cs
            │       ├── DialogScene — src/LlmRpg.Game/Scenes/DialogScene.cs
            │       ├── BattleScene — src/LlmRpg.Game/Scenes/BattleScene.cs ──► back to DiveScene
            │       └── CathedralScene — src/LlmRpg.Game/Scenes/CathedralScene.cs (party wipes → wake-up)
            ├── TavernScene — src/LlmRpg.Game/Scenes/TavernScene.cs
            │   └── DialogScene — src/LlmRpg.Game/Scenes/DialogScene.cs
            ├── StatusScene (Y) — src/LlmRpg.Game/Scenes/StatusScene.cs → QuestJournalScene / EquipScene
            └── EquipScene (X) — src/LlmRpg.Game/Scenes/EquipScene.cs
```

`ChronicleScene` — `src/LlmRpg.Game/Scenes/ChronicleScene.cs` (epilogue) is host-pushed on campaign completion; dismissing it returns to `TitleScene`.

### src/LlmRpg.Inference/ — Dialogue engine + backends (headless-testable library)

```
LlmRpg.Inference/
├── LlmRpg.Inference.csproj           # NuGet LLamaSharp 1.1.2 + Backend.Cpu/Cuda12/Cuda13/Vulkan (mainline natives)
├── IRaonBackend.cs                   # Backend abstraction
├── InferenceBackendPolicy.cs         # INativeLibrarySelectingPolicy forcing cuda12/ vs cuda13/ from the plan
├── InProcessRaonBackend.cs           # Primary: mainline LLamaSharp (NuGet), in-process session; EnsureNativeLibraryConfigured is the once-per-process backend choke point
├── SidecarRaonBackend.cs             # Fallback: loopback HTTP llama-server
├── RaonDialogueEngine.cs             # Engine: inprocess → sidecar → canned; RequestAsync
├── RaonActionEngine.cs               # M3 — request → parse → validate → repair → fallback
├── ActionGrammar.cs                  # M3 — GBNF grammars (DialogArray when roster loaded)
├── CampaignStage.cs                  # M8 — story-stage enum (dialogue conditioning)
├── ContextBuilder.cs                 # M3 — dialog context (topic/world state; throws on
│                                     # unknown TopicId)
├── Gemma4ChatTransform.cs            # Gemma 4 protocol render (mainline default path)
├── Gemma4Output.cs                   # Gemma 4 output cleaning (tool-call/control tokens,
│                                     # runaway markdown fences)
├── PromptTemplates.cs                # M3 — persona/topic prompt rendering
├── NpcProfile.cs                     # NPC persona, tone, portrait, canned fallback lines
├── NpcRoster.cs                      # NPC roster — the ACTIVE THEME PACK's NPC defs
│                                     # (legacy assets/npcs.json loader remains; Id ?? Name keys)
├── RaonChatTransform.cs              # Renders Raon's ChatML protocol (legacy Raon path)
├── RaonOptions.cs
```

### src/LlmRpg.ThemeCli/ — Theme pack CLI (`llm-rpg-themes`)

```
LlmRpg.ThemeCli/
├── LlmRpg.ThemeCli.csproj            # AssemblyName llm-rpg-themes; refs Core
├── Program.cs                        # list / show / validate / assets / reindex / generate
│                                     # (resume-safe) / install / scaffold — themes/README.md
└── ImageProcessing.cs                # PNG alpha/RGBA statistics for generated pack art
```

## tests/

### tests/LlmRpg.Core.Tests/ — Console test harness (71 suites)

```
LlmRpg.Core.Tests/
├── LlmRpg.Core.Tests.csproj
├── Program.cs                        # Test runner entry
├── TestFramework.cs                  # Minimal test framework
├── AcceptanceTests.cs                # §21.1/§21.2 acceptance gates
├── M1AcceptanceTests.cs … M7AcceptanceTests.cs   # §20 per-milestone gates (7 files)
├── SmokeTests.cs, RunnerTests.cs, ModelsTests.cs, CharacterModelTests.cs
├── GeneratorTests.cs, GridTests.cs, DungeonStateTests.cs, WalkTourTests.cs, TerrainTests.cs
├── QuestBinderTests.cs, RngTests.cs, CampaignFactoryTests.cs, CampaignModelsTests.cs
├── ClassTreeTests.cs, ClassChangeTests.cs, RosterTests.cs, ProgressionTests.cs,
│   CharacterCreationTests.cs
├── CombatEngineTests.cs, CombatFlowTests.cs, BattleSessionTests.cs, DungeonBattleFlowTests.cs,
│   MonsterStatsTests.cs, ScalingTests.cs, AffixesTests.cs, ConsumableItemTests.cs
├── PartyTests.cs, InventoryOpsTests.cs, IoTests.cs, SaveRepositoryTests.cs, SettingsTests.cs
├── InferenceBackendSelectionTests.cs # Phase 3 pure backend-plan mapping (all four types + fallbacks)
├── BlacksmithTests.cs, ShopTests.cs, TownTimeTests.cs, TownServicesTests.cs, CatalogTests.cs
├── ArcTests.cs, ArcLifecycleTests.cs, AsciiTests.cs, Poc2WalkTests.cs, BossCastleTests.cs
├── FlagRegistryTests.cs, QuestOpsTests.cs, QuestDungeonsTests.cs, SideQuestCatalogTests.cs,
│   QuestActionHandlerTests.cs, DungeonEncounterTests.cs, DungeonUnlockTests.cs
├── ChroniclerGeneratorTests.cs, ChroniclerPromptsTests.cs, EpilogueWriterTests.cs,
│   CampaignCompletionTests.cs, CampaignScriptTests.cs
├── ThemePackTests.cs, AssetManifestTests.cs, MonsterArtMapTests.cs, BalanceTests.cs
├── ActionExecutorTests.cs, ActionValidatorTests.cs, DialogMemoryTests.cs
├── StrafeTests.cs                    # M13 strafe/navigation
└── EquipOpsTests.cs                  # M14 equip/unequip ops
```

### tests/LlmRpg.Inference.Headless/ — Console golden harness (no display needed)

```
LlmRpg.Inference.Headless/
├── LlmRpg.Inference.Headless.csproj
├── Program.cs                        # --mode canned smoke ([harness] OK); --actions golden
│                                     # sections (7 + model-gated live section, SKIPPED
│                                     # without a model); --mode sidecar (--server/--gpu/--device);
│                                     # --backend-selection policy checks; --inference-type vulkan|cuda12|cuda13|cpu
├── ActionGoldens.cs                  # M3 action-protocol goldens (canonical RequestAsync
│                                     # call patterns; synthetic sections)
└── BackendSelectionChecks.cs         # Phase 3 selecting-policy candidate/path checks (no native load)
```

## Display & control tools (window protocol)

The game needs a display. Two paths: **Xvfb `:9`** — the deterministic agent-side harness
(key injection + capture + liveness checks); **`:1`** — the owner's XWayland screen (GL windows
can't be screenshotted with X11 tools; the owner's eyes are the pixel channel there).
Authoritative protocol: `docs/plans/m3.md` §2.5.

### Video / window size (current, 2026-12-26)

- **Window (actual backbuffer): 1920×1080 — standard HD, 16:9**
  (`VirtualScreen.WindowWidth` / `WindowHeight` in `src/LlmRpg.Game/Ui/VirtualScreen.cs`;
  `TownGame` opens at this size with `Window.AllowUserResizing = true`).
- **Virtual UI canvas: 1024×576 (16:9) UI units** — every TownGame scene lays out in
  these units (`VirtualScreen.Width` / `Height`, not raw `GraphicsDevice.Viewport`).
  `VirtualScreen.Begin(batch, graphicsDevice)` applies a uniform scale + centered
  offset and scissor-clips to the virtual canvas, so non-16:9 windows and non-HD
  resolutions letterbox/pillarbox instead of stretching or clipping. At 1920×1080
  the scale is 1.875 with no bars.
- POC/dev hosts (`DungeonWalkGame` 1024×760, `GridViewerGame` 1024×760) are unchanged
  reference harnesses and do not use `VirtualScreen`.
- Note for the `:9` harness: the scratch Xvfb must be at least 1920×1080 or the
  HD-pass window overflows it and captures clip — `:9` was restarted at
  `Xvfb :9 -screen 0 1920x1080x24` (2026-12-26). An older 1280×800 `:9` is too
  small; for anything larger use a bigger scratch display
  (e.g. `Xvfb :10 -screen 0 2560x1440x24`).

### Session topology (verified 2026-12-23)

- COSMIC desktop, Ubuntu 24.04; compositor **cosmic-comp** (Smithay-based — NOT wlroots).
- The agent shell REACHES the session: `XDG_SESSION_TYPE=wayland`, `WAYLAND_DISPLAY=wayland-1`,
  `XDG_RUNTIME_DIR=/run/user/1000`, `DISPLAY=:1` (`:0` is the login screen).
- `:1` is **XWayland** (rootless child of the session: `Xwayland :1 -rootless …`); the game runs
  as an XWayland (X11/GLX) client.
- `:9` is a standalone **Xvfb** (`Xvfb :9 -screen 0 1920x1080x24` — the 2026-12-26 restart;
  see the video note above) — restart if dead.
- No passwordless sudo → cannot `apt install` unattended (the owner types the password).
- `/dev/uinput` is ACL-writable by the user (`getfacl` → `user:markc:rw-`) → kernel-level input
  injection works WITHOUT sudo and without `input` group membership.

### Xvfb `:9` — deterministic harness

Fresh run dir per launch — NEVER `rm -rf` a running game's run dir (it SIGTERM-killed a live
instance once):

```
cd src/LlmRpg.Game/bin/Release/net10.0
DISPLAY=:9 LLMRPG_BACKEND=canned ./LlmRpg.Game --root /tmp/opencode/m3-<card> \
  > /tmp/opencode/<card>-game.log 2>&1 &
```

- Theme packs are staged next to the binary under `themes/` by the csproj — required at
  runtime (catalogs + the NPC roster resolve from the active pack).
- **Settle ~8 s** before the first key — keys sent before the window is ready are dropped; a
  dropped Esc lands on TopMenu = clean exit 0 (reads as "the game died mysteriously").
- Liveness = CPU ticks: `awk '{print $14+$15}' /proc/<pid>/stat` rising over ~3 s = rendering.
- Window ids change per launch — re-resolve: `DISPLAY=:9 xwininfo -root -tree | grep LlmRpg.Game`
  (a stale id yields BadDrawable on capture).
- Fresh-root title→town flow (current — the seed/pack/language steps replaced the old premise
  skip): `Down Return` (New campaign — FirstSelectable skips the dim Continue row) → type name
  `Return` (the seed field pre-fills a fresh roll) → `Return` (keep seed → theme-pack picker,
  current pack pre-selected) → `Return` (pack → language picker) → `Return` (language → Beat
  mode) → `Return` (Beat → WriteChronicle → town; `LLMRPG_BACKEND=canned` → the synchronous
  stub + "stub arc — no model" toast, a model backend → CampaignLoadingScene generation).
  The Beat step is easy to miss.
- Kill: `pkill -x LlmRpg.Game` — NEVER `pkill -f`.

### Input injection

- **Xvfb `:9` — XTest WORKS:** `/usr/bin/python3.12 /tmp/opencode/xsend.py :9 <winid> focus <keys…>`
  (default `python3` lacks Xlib; `/tmp/opencode/xtest-venv/bin/python` also works). Keys:
  `Escape Return Down Up Left Right Tab space a b c …` — keysym map Left 0xFF51, Up 0xFF52,
  Right 0xFF53, Down 0xFF54, space 0x20; Shift auto-held for uppercase. `focus` sets input focus
  explicitly — no compositor focus logic to fight.
- **`:1` XWayland — XTest DOES NOT WORK:** SDL's XI2 path ignores XTEST/XSendEvent synthetic keys
  (verified — an Escape injection never reached the game). The owner's real keyboard is the input
  channel there. `:1` also goes DORMANT while the owner is away (KVM switch): the process stays
  alive but burns zero CPU and never redraws — captures look stale but are not. (M2-era `:1`
  experiments — `xclick-send.py`, `xfocus-send.py` — are superseded by this finding.)
- **Kernel-level uinput — reaches ANY client incl. XWayland:** `/tmp/opencode/uinput-ctl.py`
  (M2-built; no sudo needed — uinput ACL):
  - `uinput-ctl.py key ESC [ESC …]` — press keys in order (0.15 s apart)
  - `uinput-ctl.py type "abc"` — type letters (a-z 0-9 space)
  - `uinput-ctl.py click X Y` / `uinput-ctl.py move X Y` — absolute mouse
  - `uinput-ctl.py combo ESC RETURN` — mixed sequence
  Events land on whatever surface HOLDS FOCUS — never inject during an owner-driven smoke;
  coordinate timing. Packaged alternative: `ydotool` (apt candidate 0.1.8; needs the owner's sudo
  + a running `ydotoold` daemon). Historical: libei-based `waytool` (`~/.local/bin/waytool`) also
  reaches `:1` but needs an owner consent click (M2).

### Screen capture

- **Xvfb `:9`:** `/usr/bin/python3.12 /tmp/opencode/xcap.py :9 <winid> out.ppm` — writes
  **PPM** (the docstring says PNG; it is P6 Netpbm). Convert before reading:
  `~/miniforge3/bin/python -c "from PIL import Image; Image.open('out.ppm').save('out.png')"`
  (`python3.12` lacks PIL; miniforge has it).
- **Wayland toplevels (`:1` session):** `/tmp/opencode/wscreencap/wlcap out.ppm [title-substring]`
  (ext-foreign-toplevel-list + ext-image-copy-capture — M2-verified working on cosmic-comp; lists
  all toplevels when the substring matches none). Its sibling `wscap` (workspace capture) dies
  immediately on this compositor — avoid. Whether it grabs live GL pixels of a game window is
  UNTESTED — verify before relying on it.
- **Dead ends — do not retry:** the grim/wf-recorder/swaymsg ecosystem (cosmic-comp does NOT
  implement `zwlr_screencopy_v1` — Smithay ≠ wlroots); `xwd`/`scrot`/`import` (cannot read
  GLX-rendered content — BadMatch/black on GL windows); `cosmic-screenshot`/xdg-desktop-portal
  capture (prompts the owner's screen every time — not an automation channel). System tools
  xdotool/ydotool/wtype/grim/slurp are NOT installed.
- **Future best path (not built):** in-app capture — MonoGame backbuffer → PNG under `--root`;
  bypasses compositor permissions/portals entirely.

### Operating rules

- Playtest roots: `--root /tmp/opencode/m3-<card>` — NEVER the real XDG dir
  (`~/.local/share/llm-rpg/`). POC fixture dirs untouched.
- **POC 1/POC 2 are reference only — never update/fix them; integrate learnings into the main
  app** (`src/LlmRpg.Core`, `src/LlmRpg.Inference`, `src/LlmRpg.Game`). They stay in the
  solution as reference harnesses and compile as-is.
- Card authors NEVER open a window; window runs are orchestrator-only. If a subagent command
  unexpectedly opens a window: `pkill -x LlmRpg.Game` and report.
- During an owner-driven `:1` smoke: no injection, no process disruption — the owner reports
  what they see; check `/tmp/opencode/<card>-game*.log` for errors.
- Headless exit-path regressions (`--scaffold` retired; bad `--root`/`--grid`/`--explore` args)
  run without any DISPLAY — exit 1 + the stderr message is the evidence.
- This file is TRACKED (committed with the repo) — edits show up in `git status`; commit them
  with the work they describe.
- **The orchestrator session performs NO actions:** every action — builds, test/gate runs, game
  launches, key injection, captures, process kills, file edits, commits, doc writes — is delegated
  to a subagent with exact instructions; the orchestrator's own work is reviewing reports,
  adjudicating, and composing the next delegation. (Owner directive 2026-12-24; supersedes the
  inline-action habits of earlier sessions. The "window runs are orchestrator-only" rule above
  therefore means: window runs are delegated to an action subagent on the orchestrator's
  instruction — the orchestrator session itself never launches a window.)

## Image generation — qwen-image 2.1 (owner-hosted)

Owner directive (2026-12-26): "I'm changing the model we're using for image generation to
qwen-image 2.1. The model id we'll use is named qwen-image." — **qwen-image 2.1 (`qwen-image`)
is the project's designated image-generation backend** for ART ASSETS (M7 portraits, theme
packs, castle/Ruler art). Historical note: the original 2026-12-24 art run used krea2
(`krea2-sycl`) on the same owner-hosted endpoint; committed milestone docs that mention krea2
are historical records.

- **DIRECT — raw OpenAI-compatible HTTP endpoint**: base URL `http://localhost:1234/v1`,
  model id `qwen-image`. Images via `POST /v1/images/generations` with body
  `{"model":"qwen-image","prompt":"...","n":1,"size":"512x512"}`. Response top-level keys
  `created`, `data`, `output_format`; `data[0].b64_json` is the PNG payload and
  `data[0].generation_info` carries the server metadata (metadata confirms
  `Model: qwen-image-2.1-Q4_K_M.gguf`, `VAE: qwen_image_2.1_vae_bf16.safetensors`,
  16 steps, Euler/Simple). Observed wall time ~62–155 s per 512×512 image depending on prompt
  length/warmup. Requests stay **strictly SERIAL (one in flight)** — never parallelize or
  disrupt/restart the listener. `GET /v1/models` lists `qwen-image` with
  `owned_by: llama-swap`, `meta.llamaswap.type: model`.
- **ALPHA CHANNEL (portraits)**: qwen-image natively returns **RGBA PNGs with a transparent
  background** when the prompt asks for an isolated character on a fully transparent
  background / alpha channel. **All portrait art (character, NPC, castle occupant) must be
  RGBA PNG with a real alpha channel (transparent background)** — the UI composites portraits
  over the gothic hero-card/nameplate frames. Prompt anchor verified 2026-12-26:
  "Anime-style JRPG character portrait, bust shot, detailed anime illustration, clean
  composition, single character centered, isolated on a fully transparent background, alpha
  channel, no background scenery, no frame. <subject>. no text, no watermark." Validate the
  saved PNG has mode RGBA and a meaningful transparent fraction (e.g. > 5% alpha < 128) before
  accepting it.
- **OPAQUE ART (theme generator)**: `llm-rpg-themes generate` routes non-alpha
  assets (tilesets, backdrops, doors, town art) to `moss-sycl`
  (`MOSS-Image-SFT-Q8_0.gguf`, Qwen3.5-9B text encoder, flux2 VAE; verified
  2026-12-30, ~133 s per 512×512, returns RGB PNGs) via `--model` /
  `LLMRPG_IMAGE_MODEL` (default `moss-sycl`, replacing `krea2-sycl`). Alpha-required
  assets stay on `qwen-image`: moss returned RGB with no alpha channel for a
  transparent-background portrait prompt, and the CLI validates native alpha
  (no chroma-key fallback).
- **harness-native `generate_image` tool**: the harness model registry currently lists only
  `ai-server/krea2-sycl` (no `qwen-image` entry) — use channel (b) direct HTTP for `qwen-image`
  until the harness registry exposes it.
- **Caution:** whatever listens on 1234 is the OWNER's service (llama-swap fronting the model
  runners; committed milestone docs still say "port 1234 off-limits" for game/smoke runs —
  historical records, not edited) — agent-side image requests to port 1234 are owner-directed,
  but never kill/disrupt/restart the listener.

Usage rules:

- This is the designated image-generation backend whenever the project needs art assets.
  Game-spec §15's "LLM selects, never generates art" still governs IN-GAME catalog selection —
  this service produces the art files themselves.
- Host: localhost — the llama-swap image service runs on this machine.
- Generated artifacts default to `/tmp/opencode`; committed art lands in theme-pack assets
  (`themes/<pack>/assets/`) per each pack's asset-list/manifest attestation contract (M7
  owner decision; the old root `assets/` dir is gone).
- This section lives in the tracked agent.md — commit edits with the work.

## Notes

- POC 1 (`src/LlmRpg.Poc1/`) and POC 2 (`src/LlmRpg.Poc2/`) are reference implementations only —
  never update, extend, or fix them to match newer milestones; integrate their learnings into the
  main application instead.
- `bin/`, `obj/`, `out/`, `.vs/`, `.vscode/` are gitignored build/IDE artifacts (the Game's
  `.config/dotnet-tools.json` IS tracked; its `.vscode/launch.json` is not).
- `.pi/` holds local agent/swarm scratch state: `.pi/swarms/` is ignored via a nested
  `.pi/swarms/.gitignore` (`*`); the tracked `.pi/.gitignore` covers `swarm/state/`.
- Inference never runs on the render/update thread; game scenes dispatch turns to the thread pool.
- Runtime model/native paths default to the save root (`$XDG_DATA_HOME/llm-rpg` or
  `~/.local/share/llm-rpg`; Windows `%LOCALAPPDATA%\llm-rpg` when `HOME`/`XDG_DATA_HOME` are
  unset; `--root <dir>` overrides):
  `models/` holds `.gguf` files directly (default `gemma-4-E2B_q4_0-it.gguf`, legacy
  `raon-1-nano-Q4_K_M.gguf`); Settings → Campaign model cycles the discovered `.gguf` files
  and persists `"model_file"` in `<save-root>/settings.json`, with fallback to Gemma then Raon
  and `LLMRPG_MODEL` overriding the setting;
  `raon-native/<os>-x64/` holds the KRAFTON fork natives for the sidecar/legacy path.
- Build: `dotnet build llm-rpg.slnx -c Release`; see README.md for run commands.