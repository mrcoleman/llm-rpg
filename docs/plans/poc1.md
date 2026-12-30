# POC 1 — Implementation plan (campaign generator + grid-map validator)

**Status:** plan, ready to delegate · **Date:** 2026-12-20
**Source:** `docs/design/game-spec.md` v0.10 — §21.1 (POC 1), §20 (milestones), supported by §5, §6, §8.1, §11, §12, §14, §15, §17.
**Baseline:** M0 done — `dotnet build llm-rpg.slnx -c Release` green (0 warnings, 0 errors, verified 2026-12-20); headless inference harness green (see `docs/research/session1.md`). No `LlmRpg.Core` exists yet; POC 1 creates it.

---

## 1. What POC 1 is (spec §21.1)

**Goal:** create a new campaign end-to-end and inspect its dungeons as grid maps, validating the random level generator (§12.2) before combat/town/exploration exist.

**Scope:**

- Campaign-creation path: campaign saves (`campaign.json`, party, inventory — §5.2), the seeded story arc (real Raon Chronicler when a model is available; a deterministic stub arc otherwise — this POC's point is the generator, not LLM quality), story dungeon carving (§12.2–12.4), and QuestBinder placements (§12.6).
- Grid-map viewer: render each floor as a grid — ASCII console output for headless runs, plus an optional simple MonoGame window (tile glyphs per §12.7 codes, legend, coordinates, per-floor paging).
- Batch mode: generate N campaigns × seeds × themes × floor counts × levels for comparison, dumping statistics.

**Out of scope:** LLM quality (stub arc fine), render fidelity, combat, town, exploration/walking (that is POC 2), random-encounter simulation, shop/guild/inventory flows.

## 2. Acceptance (spec §21.1 — the sign-off gate, verified by T5.4)

- **Connectivity:** BFS from the entrance reaches the exit, every dead end, and every quest trigger (the §12.2 step-6 invariant).
- **Dead-end distribution:** ≥3 dead ends per floor (target); features follow the §12.2 weight table (monster/chest/door/teleport/decor).
- **Stairs & entrance:** down-stairs on floors < N, up-stairs on floors > 1, entrance on floor 1.
- **QuestBinder:** flag placements land on valid tiles (chest on a dead end, etc.) and map files round-trip (§12.4).
- **Determinism & variety:** same seed → identical map; different seeds → no duplicate maps across the batch.
- **Scaling:** monster party stats follow the level bands (§12.3).

## 3. How to delegate

One task card = one fresh subagent (`general`). Cards are self-contained so a subagent never needs the 1,127-line spec: paste the card **plus the Appendix A excerpts it references**.

**Common preamble — paste at the top of every subagent prompt:**

```text
Repo: /media/markc/models/projects/games/llm-rpg (.NET 10 SDK, git).
Build:  dotnet build llm-rpg.slnx -c Release
Tests:  dotnet run --project tests/LlmRpg.Core.Tests -c Release   (exit 0 = pass)
POC:    dotnet run --project src/LlmRpg.Poc1 -c Release -- <create|batch|show> …
Conventions:
- File-scoped namespaces; Nullable enable; ImplicitUsings; match existing code style.
- src/LlmRpg.Core has ZERO NuGet dependencies (System.Text.Json ships in the BCL — allowed).
- Tests are a console harness (no xunit): each suite is a public static class in its OWN
  file under tests/LlmRpg.Core.Tests with `public static void Run()`; the runner
  auto-discovers suites by reflection. Never edit Program.cs or another suite's file.
- src/LlmRpg.Poc1 follows the tests/LlmRpg.Inference.Headless harness style:
  switch-based arg parsing, `[poc1]` log prefix, failure counters, exit codes.
- Create/edit ONLY the files listed in your task card. No reformatting of unrelated code.
- Do NOT read docs/design/game-spec.md in full — your card and the quoted spec excerpts
  below contain everything you need.
- Definition of done: build green, your test suite green, only listed files changed,
  no leftover TODOs. Report: files touched, test output tail, any deviation from the card.
```

**Execution order:** phases in order; within a phase, tasks marked `∥` touch disjoint files and may run concurrently. Phase 2 is strictly sequential (one shared generator file). Commit per phase (orchestrator, not subagents).

**Task summary:**

| Phase | Tasks | Theme |
|---|---|---|
| 0 | T0.1 → T0.2 → T0.3 | project scaffolding |
| 1 | T1.1 ∥ T1.2 ∥ T1.3 ∥ T1.4 ∥ T1.5 ∥ T1.6 ∥ T1.7 | Core primitives |
| 2 | T2.1 → T2.2 → T2.3 → T2.4 → T2.5 → T2.6 → T2.7 | carve algorithm (§12.2) |
| 3 | T3.1 ∥ T3.2 (after P2) → T3.3 (after T3.1) | map IO, saves, QuestBinder |
| 4 | T4.1 ∥ T4.2 → T4.3 | story arc + campaign creation |
| 5 | T5.1 ∥ T5.3 (after P2) → T5.2 (after T4.3) → T5.4 → T5.5 (optional) → T5.6 | viewer, batch, acceptance, saved-campaign viewer |
| 6 | T6.1 → T6.2 → T6.3 (OPTIONAL — only if a model is available) | real Chronicler |
| 7 | T7.1 | regression + docs + sign-off |

---

## 4. Reuse map — leverage what the existing code already proves

POC 1 adds no new infrastructure ideas; it extends patterns the scaffold already established:

| Existing code | What it gives us | Where POC 1 uses it |
|---|---|---|
| `src/LlmRpg.Game/RaonRuntimeConfig.cs` | The `LLMRPG_*` env contract (MODEL/NATIVE/SERVER/BACKEND/GPU/VULKAN_DEVICE/THREADS), `XDG_DATA_HOME` data-dir resolution, native-lib resolution order (beside-binary → dev data dir) | T6.3: `src/LlmRpg.Poc1/PocRuntimeConfig.cs` mirrors it 1:1 (same names + defaults) for the Chronicler path; `SaveRepository` (T3.2) uses the same XDG pattern per README |
| `tests/LlmRpg.Inference.Headless/Program.cs` | Console-harness conventions: switch-based arg parsing, `[harness]` log prefix, FAIL counter + exit codes, `--gpu/--device/--mode` flags, XDG snippet | Style for `src/LlmRpg.Poc1` commands/flags (`[poc1]` prefix; `create`/`batch`/`show` subcommands) |
| `src/LlmRpg.Game/Game1.cs` | Threading contract: engine/generation work on `Task.Run`, render thread only reads buffered state under a lock; graceful font fallback | T5.5 viewer: file loads happen in `LoadContent`; **no carving/generation on the render thread** (generation stays in the CLI); same lock pattern if live regen is ever added |
| `src/LlmRpg.Inference/RaonDialogueEngine.cs` | Backend fallback chain (in-process → sidecar → canned), `RegisterNpc`/`AskAsync` streaming, `IsModelActive`, `ActiveBackendName`, `Dispose` | T6.3: Chronicler generation rides the existing engine — **zero new inference code in POC 1** |
| `src/LlmRpg.Inference/ThinkStripper.cs` | Think blocks are already stripped from streamed replies | T6.2: parser may assume no think-token leak (still strips fences/prose defensively) |
| `src/LlmRpg.Inference/NpcProfile.cs` | Persona + canned-fallback-lines record (the Maren pattern) | Chronicler NPC profile: persona from T6.1 + canned fallback lines |
| Inference/Game `.csproj` + `llm-rpg.slnx` | net10.0 / Nullable / ImplicitUsings / RootNamespace conventions; `/src/`, `/tests/` slnx folders; `CopyRaonNative` build-target pattern | Every new csproj + slnx edits; **Poc1 skips `CopyRaonNative`** — its config falls back to the dev data dir for native libs |
| `docs/research/session1.md` (via harness header) | Dev-machine quirks: default Vulkan device choice failed context creation → pin `--device Vulkan1`; CPU ≈ 12 s per 1k-token prompt | T6.3 manual Chronicler runs: default CPU; `LLMRPG_GPU=99` + device pin only for experiments |

---

## 5. Design decisions & assumptions (flag for owner review)

| # | Decision | Rationale |
|---|---|---|
| D1 | Custom `SeededRng` (SplitMix64) in Core instead of `System.Random` | .NET does not guarantee `System.Random` sequence stability across versions/platforms; POC acceptance requires bit-identical maps per seed. |
| D2 | POC catalogs are C# static tables (`ThemeCatalog`, `BossCatalog`, `ItemCatalog`, `CastleCatalog`) | Spec's `assets/*.json` pipeline is M1/M7 work; POC validates generator logic, not the asset pipeline. Migration is mechanical later. |
| D3 | Console test harness with reflection-discovered `Run()` suites, exit codes — no xunit | Matches the existing `tests/LlmRpg.Inference.Headless` convention; suites in separate files let phase-1 tasks run in parallel without merge conflicts. |
| D4 | Projects: `src/LlmRpg.Core` (domain library per spec §17), **`src/LlmRpg.Poc1`** (POC 1 itself — a first-class project added to `llm-rpg.slnx`, headless-first console with `create`/`batch`/`show` subcommands), `tests/LlmRpg.Core.Tests` (CI invariants) | Owner directive: POC 1 is its own solution project, not a `tests/` folder. It doubles as M1's headless validation entry point; Core stays the real shipping code §21 says the POC must validate (no duplicated logic). |
| D5 | Every floor carries an `X` exit tile (the main-path target / BFS anchor); `U`/`N` stairs per §12.2 step 5; BFS root = `E` on floor 1, the `U` tile on floors > 1 | Spec fixes stairs rules but not where `X` lives on multi-floor dungeons; floors are independent grids in POC 1 (cross-floor stair topology is POC 2 territory). |
| D6 | Starting roster: 8 seeded recruits (§8.1); starting active party = first 4, rest guild reserves; starting inventory 100 gold / 0 shards | §5.1 says "party = starting roster" without pinning sizes; constants, tunable. |
| D7 | Default story arc = deterministic `StubArcGenerator`; real Raon Chronicler is optional Phase 6 behind `--chronicler` | §21.1: "stub arc fine", LLM quality out of scope. The `IArcGenerator` seam keeps the real path from contaminating Core (Core stays zero-dep). |
| D8 | `SaveRepository` takes an injectable root; default = XDG data dir per README (`~/.local/share/llm-rpg`); POC harness defaults its output to a temp dir | Tests never touch the real save dir; POC runs must not pollute `~/.local/share`. |
| D9 | Character model is POC-minimal (id, name, race, base class, level, HP, TP); full stats/skills/equipment are M1 | POC 1 needs `party.json` to exist and round-trip, not a status screen. |
| D10 | Quest statuses at creation: quest 1 `active` + visible; quests 2..N `hidden` + invisible (§6.1). No completion flow (needs combat/dialog — M4+) | §21.1 acceptance only checks visibility structure, not progression. |
| D11 | Doors `+`/`D`, teleports, and feature tiles count as walkable for BFS validation | A locked door is a runtime *state*, not a wall; §12.2 step 6 requires dead ends reachable, and dead ends may carry door features. |

---

## 6. Target file map

```
src/LlmRpg.Core/                    NEW — pure domain, net10.0, zero deps
  LlmRpg.Core.csproj
  Rng/SeededRng.cs
  Dungeons/TileCode.cs  Grid.cs  LevelScaling.cs
  Dungeons/ThemeCatalog.cs  ItemCatalog.cs  BossCatalog.cs  CastleCatalog.cs
  Dungeons/DungeonGenerator.cs  QuestBinder.cs  GridAsciiRenderer.cs
  Models/DungeonModels.cs  CampaignModels.cs
  Story/IArcGenerator.cs  StubArcGenerator.cs  StartingRoster.cs
  Save/SaveRepository.cs  DungeonFileIo.cs
  CampaignFactory.cs
tests/LlmRpg.Core.Tests/            NEW — CI invariants (console harness)
  LlmRpg.Core.Tests.csproj  Program.cs  TestFramework.cs
  RngTests.cs  GridTests.cs  ModelsTests.cs  CampaignModelsTests.cs  CatalogTests.cs
  BossCastleTests.cs  ScalingTests.cs  GeneratorTests.cs  IoTests.cs  QuestBinderTests.cs
  ArcTests.cs  RosterTests.cs  CampaignFactoryTests.cs  AcceptanceTests.cs
src/LlmRpg.Poc1/                    NEW — POC 1 project (headless-first console;
                                     added to slnx; references Core, + Inference in phase 6)
  LlmRpg.Poc1.csproj  Program.cs
  Commands/CreateCommand.cs  BatchCommand.cs  ShowCommand.cs
  PocRuntimeConfig.cs               (phase 6 — mirrors Game/RaonRuntimeConfig.cs)
  Chronicler/ChroniclerPrompt.cs  ChroniclerArcParser.cs  ChroniclerArcGenerator.cs
                                     (optional phase 6)
src/LlmRpg.Game/                    EXTEND — optional grid viewer only
  Program.cs (arg hook)  Scenes/PocGridScene.cs + GridViewerGame.cs
llm-rpg.slnx                        EXTEND — add the three new projects
README.md                           EXTEND — layout table + POC run commands (T7.1)
```

---

## 7. Task cards

### Phase 0 — scaffolding

#### T0.1 — Core project skeleton
- **Depends:** —
- **Files:** `src/LlmRpg.Core/LlmRpg.Core.csproj` (new); `llm-rpg.slnx` (edit: add project to `/src/` folder)
- **Do:** Create `LlmRpg.Core.csproj` mirroring `src/LlmRpg.Inference/LlmRpg.Inference.csproj`'s property block (net10.0, `Nullable enable`, `ImplicitUsings enable`, `RootNamespace LlmRpg.Core`) with **no** `ItemGroup` package/project references. Register it in `llm-rpg.slnx` under `<Folder Name="/src/">`. Do not create source files yet.
- **Verify:** `dotnet build llm-rpg.slnx -c Release` green.

#### T0.2 — Core.Tests harness (runner + assert helpers)
- **Depends:** T0.1
- **Files:** `tests/LlmRpg.Core.Tests/LlmRpg.Core.Tests.csproj` (new), `Program.cs` (new), `TestFramework.cs` (new), `SmokeTests.cs` (new); `llm-rpg.slnx` (add to `/tests/` folder)
- **Do:**
  - csproj: `OutputType Exe`, net10.0, nullable+implicit usings, `RootNamespace LlmRpg.Core.Tests`, `ProjectReference` to `src/LlmRpg.Core`.
  - `TestFramework.cs`: static `Checks` class — `Equal<T>(T expected, T actual, string what)`, `True(bool cond, string what)`, `Between(double v, double lo, double hi, string what)`, `NotNull(...)`. Each failure prints `[FAIL] <what>: expected …, got …` and increments a failure counter; **no early abort** (all suites run, summary at end). Static `TestRunner.RunAll()`: reflects over the assembly, invokes every `public static void Run()` on public static classes (sorted by name), prints `[suite] <name> … ok / N failures`, returns exit code (0 iff zero failures).
  - `Program.cs`: `return TestRunner.RunAll();` plus one trivial `SmokeTests` suite asserting `1 + 1 == 2`.
- **Verify:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → exit 0, prints `[suite] SmokeTests … ok`.

#### T0.3 — LlmRpg.Poc1 project skeleton
- **Depends:** T0.1 (∥ T0.2 except for the slnx edit — do after T0.2 to avoid slnx conflicts)
- **Files:** `src/LlmRpg.Poc1/LlmRpg.Poc1.csproj` (new), `Program.cs` (new); `llm-rpg.slnx` (add to `/src/` folder)
- **Do:** Console csproj (Exe, net10.0, nullable+implicit usings, `RootNamespace LlmRpg.Poc1`) referencing `src/LlmRpg.Core` only (the Inference reference is added in phase 6). Follow the harness style of `tests/LlmRpg.Inference.Headless/Program.cs` (see reuse map §4): `Program.cs` does subcommand dispatch on `args[0]` — `create`, `batch`, `show` each print a one-line "not implemented yet" placeholder and exit 0; unknown/missing command prints usage and exits 2. Usage line documents the three commands; log prefix `[poc1]`. No `CopyRaonNative` target (reuse map §4).
- **Verify:** build green; `dotnet run --project src/LlmRpg.Poc1 -c Release` prints usage, exit 2; with `create` prints placeholder, exit 0.

---

### Phase 1 — Core primitives (all ∥ except where noted; each = own file + own test suite)

#### T1.1 — SeededRng
- **Depends:** T0.2
- **Files:** `src/LlmRpg.Core/Rng/SeededRng.cs`, `tests/LlmRpg.Core.Tests/RngTests.cs`
- **Spec context:** Appendix A.1 (rule 6: all RNG from the campaign-scoped seed → deterministic, replayable maps).
- **Do:** `sealed class SeededRng(long seed)` implementing SplitMix64 (public `long Seed`; `ulong _state` advanced per draw). Static helper `static long Mix(long a, long b)` (SplitMix64 finalizer mix) for deriving sub-seeds (quest index, floor index). Instance methods: `int NextInt(int minInclusive, int maxExclusive)`, `double NextDouble()` ∈ [0,1), `bool Chance(double p)`, `T Pick<T>(IReadOnlyList<T> items)`, `void Shuffle<T>(IList<T> items)` (Fisher–Yates). Guard ranges with `ArgumentOutOfRangeException`.
- **Verify:** `RngTests`: two instances with same seed produce 1,000 identical draws; over 10,000 draws `NextInt` stays in range and hits both bounds for a wide range; `Chance(0.5)` lands 40–60% over 1,000 draws; `Pick` only returns list members; `Shuffle` preserves multiset; `Mix` is deterministic and order-sensitive.

#### T1.2 — TileCode + Grid
- **Depends:** T0.2
- **Files:** `src/LlmRpg.Core/Dungeons/TileCode.cs`, `src/LlmRpg.Core/Dungeons/Grid.cs`, `tests/LlmRpg.Core.Tests/GridTests.cs`
- **Spec context:** Appendix A.2 (tile codes).
- **Do:**
  - `enum TileCode` with chars per A.2: `Wall '#'`, `Floor '.'`, `Door '+'`, `LockedDoor 'D'`, `Chest 'C'`, `StairsUp 'U'`, `StairsDown 'N'`, `Teleport 'T'`, `MonsterSpawn 'M'`, `QuestTrigger 'Q'`, `Entrance 'E'`, `Exit 'X'`, `Decor '*'`. `static TileCode FromChar(char)` (unknown → throw), `char ToChar(this TileCode)`.
  - `sealed class Grid(int width, int height, TileCode fill = TileCode.Wall)`: `Width`, `Height`, `TileCode Get(int x, int y)` / `Set(int x, int y, TileCode)` (bounds-check), `bool InBounds(int x, int y)`, `IEnumerable<(int x, int y)> Neighbors4(int x, int y)` (N/E/S/W, in-bounds only), `bool IsWalkable(int x, int y)` (anything but `Wall`), `string[] ToRowStrings()` (y-major rows), `static Grid FromRowStrings(string[] rows)` (ragged rows → throw; width from first row).
- **Verify:** `GridTests`: every code round-trips char↔enum; random 24×24 grid (seeded `SeededRng`) survives ToRowStrings→FromRowStrings round-trip; corner neighbors stay in bounds; `IsWalkable` false for `Wall`, true for `Door`/`LockedDoor`/features.

#### T1.3 — Dungeon file models (§12.4 records)
- **Depends:** T0.2
- **Files:** `src/LlmRpg.Core/Models/DungeonModels.cs`, `tests/LlmRpg.Core.Tests/ModelsTests.cs` (part 1 — T3.1 extends IO tests later in `IoTests.cs`)
- **Spec context:** Appendix A.3 (map file shape).
- **Do:** Records mirroring A.3 with snake_case `JsonPropertyName` attributes:
  - `DungeonFile(string Id, string Name, string ThemeId, int Level, long Seed, int EncounterRate, int CreatedDay, string Status, IReadOnlyList<FloorFile> Floors, IReadOnlyList<FlagPlacement> Flags)`
  - `FloorFile(int Index, int Width, int Height, string Tiles, IReadOnlyList<FeatureEntry> Features)` — `Tiles` is ONE newline-joined string of row strings (as in A.3), not an array.
  - `FeatureEntry(string Kind, int X, int Y, int? Level, string? PartyId, string? ItemId)` — `Kind ∈ {"monster_party","chest","decor"}` (door/teleport are conveyed by tile codes alone).
  - `FlagPlacement(string Name, string Purpose, int Floor, int X, int Y, string? PartyId)` — `Purpose ∈ {"chest","door","teleport","monster"}`.
  - Enums `FlagPurpose`, `FeatureKind` with `JsonStringEnumConverter`-friendly snake_case values; `DungeonFile.Status` is a plain string for now (`"accessible"`).
- **Verify:** `ModelsTests`: construct a small valid `DungeonFile`; serialize/deserialize with default `JsonSerializerOptions` (camelCase-in, snake_case-out via attributes) and assert field equality.

#### T1.4 — Theme + item catalogs (v1 themes)
- **Depends:** T0.2
- **Files:** `src/LlmRpg.Core/Dungeons/ThemeCatalog.cs`, `src/LlmRpg.Core/Dungeons/ItemCatalog.cs`, `tests/LlmRpg.Core.Tests/CatalogTests.cs`
- **Spec context:** Appendix A.7 (theme v1 rows + species pools for crypt/ember/frost).
- **Do:**
  - `record ThemeDef(string Id, string DisplayName, string ElementalHook, IReadOnlyList<string> NameFragments, IReadOnlyList<string> ItemPool, IReadOnlyList<ThemeBand> Bands)`; `record ThemeBand(int LevelBandIndex, IReadOnlyList<PartyDef> Parties)`; `record PartyDef(string Id, string Name, int MinSize, int MaxSize, IReadOnlyList<string> Species)`. 3 bands per theme (§15.1: "3 level bands × 3–4 parties of 2–4 monsters"); party sizes within 2–4.
  - `ThemeCatalog`: static `IReadOnlyList<ThemeDef>` for **crypt / ember / frost only** (v1 per A.7). `NameFragments`: 3–4 per theme (seed e.g. crypt: "The Forgotten Crypts", "Hollow Bones", "the Under-Reliquary" — tune freely). `Species` lists copied from A.7 rows. `ItemPool`: 4–6 theme-appropriate treasure/consumable ids each. Provide `static ThemeDef ById(string)` (throw on unknown) and `static IReadOnlyList<ThemeDef> V1 => …`.
  - `ItemCatalog`: `record ItemDef(string Id, string Name, string Tier, string Type, int Value)`; entries covering every id referenced by the three theme pools **plus** the spec's worked-example items `amber_ruby` (treasure) and `potion_minor_heal` (consumable). `static ItemDef ById(string)`.
- **Verify:** `CatalogTests`: ids unique across catalogs; every `ItemPool` id resolves in `ItemCatalog`; every party has 2–4 size bounds and ≥1 species; exactly 3 bands × 3–4 parties per theme; `V1` == {crypt, ember, frost}.

#### T1.5 — Boss + castle-variant catalogs
- **Depends:** T0.2
- **Files:** `src/LlmRpg.Core/Dungeons/BossCatalog.cs`, `src/LlmRpg.Core/Dungeons/CastleCatalog.cs`, `tests/LlmRpg.Core.Tests/BossCastleTests.cs`
- **Spec context:** Appendix A.7 (boss table, castle variant table).
- **Do:**
  - `record BossDef(string Id, string Name, string ThemeId)`; `BossCatalog.All` = the 9 v1 bosses from A.7 (crypt: Skeleton Warlord/Bone Sovereign/Plague King; ember: Ember Titan/Magma Lord/Cinder Matron; frost: Frost Mother/Glacier Monarch/Hoar Wraith) with snake_case ids (e.g. `skeleton_warlord`). `static IReadOnlyList<BossDef> ForTheme(string themeId)`.
  - `record CastleVariant(string Id, string DisplayName, string Tone)`; `CastleCatalog.All` = the 8 variants from A.7 (`royal`, `fairy`, `witch`, `obsidian`, `sky`, `dragon`, `sunken_palace`, `elfwood`) with display names + one-line tone strings; `static CastleVariant ById(string)`.
- **Verify:** `BossCastleTests`: every v1 theme has ≥2 and ≤3 bosses; ids unique; 8 castle variants with unique ids; `ForTheme("crypt")` count == 3.

#### T1.6 — Level scaling (§12.3)
- **Depends:** T0.2
- **Files:** `src/LlmRpg.Core/Dungeons/LevelScaling.cs`, `tests/LlmRpg.Core.Tests/ScalingTests.cs`
- **Spec context:** Appendix A.4 (level curve + stat-multiplier bands + party size).
- **Do:** `static class LevelScaling`:
  - `int StoryLevel(int questIndex) => Math.Clamp(3 + 6 * questIndex, 3, 100)`
  - `double StatMultiplier(int level)` per A.4 bands (1–9 ×1.0, 10–19 ×1.6, 20–29 ×2.4, 30–49 ×3.4, 50–74 ×4.2, 75–100 ×5.0; ≤0 → 1.0; >100 → 5.0).
  - `int RollPartySize(SeededRng rng)` → 2–4 inclusive (bosses added separately by callers).
  - `double ScaleStat(double baseStat, int level) => baseStat * StatMultiplier(level)`.
- **Verify:** `ScalingTests`: band boundaries exact (1, 9 → 1.0; 10, 19 → 1.6; 20, 29 → 2.4; 30, 49 → 3.4; 50, 74 → 4.2; 75, 100 → 5.0); curve k=0→3, k=1→9, k=2→15, k=16→99, k=17→100, k=50→100; `RollPartySize` stays 2–4 over 1,000 seeded draws and is deterministic per seed.

#### T1.7 — Campaign/save models (§5.2 records)
- **Depends:** T0.2
- **Files:** `src/LlmRpg.Core/Models/CampaignModels.cs`, `tests/LlmRpg.Core.Tests/ModelsTests.cs` (append a second suite section here is NOT allowed — put these in `tests/LlmRpg.Core.Tests/CampaignModelsTests.cs`)
- **Spec context:** Appendix A.5 (save layout), A.6 (quest model + flag purposes).
- **Do:** Records with snake_case JSON attributes:
  - `CampaignMeta(string Name, string? Premise, string CastleVariant, int Day, string Phase, int StoryStep, string Status, long Seed)` — A.5 field set; defaults via constructor defaults: Day=1, Phase="town", StoryStep=0, Status="active".
  - `CharacterRecord(string Id, string Name, string Race, string BaseClass, int Level, int Hp, int Tp)` — POC-minimal (D9); races: human/elf/dwarf/halfling; base classes: fighter/mage/acolyte/rogue.
  - `PartyFile(IReadOnlyList<CharacterRecord> Active, IReadOnlyList<CharacterRecord> Reserves)`
  - `InventoryFile(int Gold, int AmberShards, IReadOnlyList<InventoryItem> Items)`; `record InventoryItem(string ItemId, int Qty)`
  - `Quest(string Id, string Title, string Description, string Kind, string Giver, string Dungeon, IReadOnlyList<FlagDecl> Flags, QuestReward Reward, string? BossId, string Status, bool Visible)` — A.6 field set; `Kind ∈ {story, side}`; `Status ∈ {hidden, active, ready_to_turn_in, completed}`.
  - `FlagDecl(string Name, FlagPurpose Purpose, string Detail)`; `record QuestReward(int Gold, IReadOnlyList<InventoryItem> Items)`
  - `WorldState(IReadOnlyList<string> Flags, IReadOnlyList<QuestEntry> Quests, IReadOnlyList<DungeonIndexEntry> Dungeons)`; `record QuestEntry(string Id, string Status, bool Visible, string Dungeon)`; `record DungeonIndexEntry(string Id, string ThemeId, int Floors, int Level, string Status)`
  - `StoryArcFile(string CastleVariant, IReadOnlyList<Quest> Quests)`
- **Verify:** `CampaignModelsTests`: construct one of each; STJ round-trip per type preserves values (including nullable premise/boss_id).

---

### Phase 2 — carve algorithm (strictly sequential; one shared file)

Shared file: `src/LlmRpg.Core/Dungeons/DungeonGenerator.cs`. Shared test file: `tests/LlmRpg.Core.Tests/GeneratorTests.cs` (each task appends its own test method and registers it — sequential edits, no conflicts).

**Spec context for the whole phase:** Appendix A.1 (all six §12.2 steps) + A.2 + D5/D11.

Constants (tunable, `internal static` in `DungeonGenerator`): `DefaultWidth = 24`, `DefaultHeight = 24`, `DirectionPersistChance = 0.7`, `BranchChance = 0.5`, `BranchStepRange = (3, 10)`, `RoomInterval = (10, 16)` seeded jitter, `MaxValidateRetries = 3`, `MinDeadEnds = 3`.

> **Phase 2 revision — v3 corridor-walk rewrite (2026-12-21, post-plan).** The
> T2.x cards above record the v2 plan; the shipped generator is a run-based
> corridor walker per §12.2 + the research report's recommended algorithm
> ([`docs/research/tunneler-algorithms.md`](../research/tunneler-algorithms.md) §7)
> — the v2 per-step persistence walk measured as blobby caves with ~10–15%
> coverage, below any sane floor.
>
> v3 constants: `MinRunSteps = 4`, `MaxRunSteps = 12`,
> `ContinueStraightChance = 0.4`, `BranchBendChance = 0.5`,
> `DistanceReducingTurnChance = 0.8`, `MinPathCells = 60`, `MaxCarveAttempts = 8`,
> `BranchChance = 0.5`, `MinDeadEnds = 3`, `MinBranchSteps = 3`,
> `MaxBranchSteps = 10`, `MaxForceSpawns = 20`, `MaxValidateRetries = 3`,
> `JoinChance = 0.15`, `MaxJoins = 3`, `JoinLookaheadMin/Max = 3/4`,
> `CoverageFloorPercent = 20`, `MaxConsecutiveFreeRetries = 50`. v3 additions
> beyond the cards: the coverage floor (`GenerateFloorWithRetry` checks it
> before `ValidateFloor`, same derived-seed retry budget), the capped join
> pass (`CarveJoins` — ≤ 3 loops/floor, post-join top-up repair), the
> consecutive-empty-spawn streak cap (bounds the dense-map free-retry spin —
> zero draws), and the deterministic pocket-stub pass (zero-draw repair when
> a top-up loop ends short of the bound).
>
> Test impact: T2.6's retry expectation moved from "0 retries" (a v2
> structural guarantee) to a ≤ 20% smoke bound — the coverage floor rejects
> sparse corridor floors by design (3/100 seeds on 0–99); T2.4's replay
> oracle mirrors the streak cap + stub pass; the strict per-seed ≥ 3
> dead-end assertions in T2.2/T2.4 stay (the stub pass keeps them true —
> 0/100 seeds short in either phase). Measured (`batch --count 50`, 101
> floors): dead ends min 3 / mean 3.5 / 100% ≥ 3; coverage min 20.5% / mean
> 35.1% / max 60.9%, 100% ≥ 20%; loops (cyclomatic) min 47 / mean 112.3 /
> max 213; 0 duplicates, 0 validation misses, mean 3.7 ms/dungeon. Tuning
> decision: ship as-is — the report prescribes 0.20 as a *floor* (not a
> target), corridor width stays 1, every gate passes; plaza-type variance
> (parallel-sweep floors up to ~61% coverage) is recorded as texture
> diversity for a future tuning iteration.

#### T2.1 — Main path carve
- **Files:** `DungeonGenerator.cs` (new), `GeneratorTests.cs` (new)
- **Do:** `static (Point entrance, Point exit) CarveMainPath(Grid grid, SeededRng rng)`: pick entrance = seeded random **edge** cell (any of the four borders); exit = seeded random cell in the quadrant farthest from entrance. Random walk from entrance: current direction persists with probability `DirectionPersistChance`, else turn 90° (seeded left/right); step onto in-bounds, non-wall cell (never revisit — internal visited set); paint `Floor`. If fully stuck, pick any unvisited in-bounds neighbor deterministically (N/E/S/W order) and continue. Return entrance/exit points; caller paints `E`/`X` (T2.5 does painting of special tiles — leave both cells `Floor` here for now).
- **Verify:** 100 seeds on 24×24: entrance ≠ exit, both on edge/quadrant rules, every visited cell is `Floor`, visited count ≥ 60, no cell visited twice (expose visited count or assert via final floor-cell count).

#### T2.2 — Branches + dead ends
- **Depends:** T2.1
- **Do:** `static IReadOnlyList<Point> CarveBranches(Grid grid, SeededRng rng, IReadOnlySet<Point> visited)`: walk the main path in order; every `rng.NextInt(4, 9)` steps (i.e. 4–8) with probability `BranchChance`, spawn a branch walk from the current cell: seeded direction (not the reverse of entry), length `rng.NextInt(3, 11)`, no revisits (shared visited set), cells painted `Floor`. A branch's final cell is a **dead end** (exactly one walkable neighbor). After all natural branches: if dead ends < `MinDeadEnds`, force-spawn extra branches from seeded random `Floor` cells until ≥3 dead ends (guard: max 20 force-spawns, then accept what we have and let validation fail loudly). Return the dead-end cell list (cells with exactly one walkable neighbor, excluding `E`/`X` candidates — check by neighbor degree at call time).
- **Verify:** 100 seeds: ≥3 dead ends per floor (degree-1 count excluding entrance/exit cells); branch cells never duplicate main-path cells; all branch cells in bounds and `Floor`.

#### T2.3 — Dead-end features (weighted table)
- **Depends:** T2.2
- **Spec context:** Appendix A.1 step 3 (weights), A.4 (party scaling reference).
- **Do:** `static IReadOnlyList<FeatureEntry> PlaceDeadEndFeatures(Grid grid, IReadOnlyList<Point> deadEnds, SeededRng rng, ThemeDef theme, int dungeonLevel)`: per dead end roll weighted table — monster 40% · chest 25% · locked door 15% · teleport 10% · decor 10% (cumulative ranges over `rng.NextInt(0,100)`). Effects: monster → tile `MonsterSpawn` + `FeatureEntry("monster_party", …, Level = dungeonLevel, PartyId = <seeded pick from theme band matching dungeonLevel>)`; chest → tile `Chest` + `FeatureEntry("chest", …, ItemId = <seeded theme-pool item>)`; locked door → tile `LockedDoor`; teleport → tile `Teleport`; decor → tile `Decor` + `FeatureEntry("decor", …)`. Band selection: band index = `dungeonLevel / 10` clamped to 0–2 (POC-simple; note it). Return all feature entries.
- **Verify:** 300 dead ends across seeds: each category within ±8 percentage points of its target weight; every `monster_party` feature's `PartyId` resolves in the theme's chosen band; every `chest` `ItemId` ∈ theme `ItemPool`; tile code matches feature kind.

#### T2.4 — Rooms
- **Depends:** T2.3
- **Do:** `static void CarveRooms(Grid grid, SeededRng rng, IReadOnlyList<Point> pathOrder)`: every `rng.NextInt(10, 17)` main-path steps, clear a 3×3 block centered on the current path cell (clip at borders; only overwrite `Wall` → `Floor`; never overwrite feature tiles or `E`/`X`/stairs — those are painted later or already special). Record room centers (for stats/debug).
- **Verify:** for paths longer than 20 steps: ≥1 room; every room center's 3×3 (clipped) block contains no `Wall`; feature tiles preserved (build a grid with a planted feature inside a room candidate → still present after carve).

#### T2.5 — Stairs, entrance/exit painting, multi-floor assembly
- **Depends:** T2.4
- **Spec context:** Appendix A.1 step 5, D5.
- **Do:** `static FloorFile GenerateFloor(int floorIndex, int floorCount, int width, int height, long floorSeed, ThemeDef theme, int dungeonLevel, SeededRng featureRng)` running T2.1→T2.4 then painting special tiles on seeded random path cells (distinct cells, not overlapping features): floor 1 → `E` at entrance point + `StairsDown` if floorCount > 1; floor k>1 → `StairsUp`; floor k < floorCount → `StairsDown`; every floor → `X` at exit point. Assemble `Tiles` as newline-joined rows. Return `FloorFile(floorIndex, width, height, tiles, features)`.
- **Verify:** 50 seeds × floorCount ∈ {1, 2, 4}: floor 1 has exactly one `E`, no `U`; floor k ∈ 2..N-1 has `U` and `N`; floor N has `U`, no `N`; exactly one `X` per floor; all special tiles sit on distinct walkable cells; tiles string row count == height and row length == width.

#### T2.6 — BFS validation + retry
- **Depends:** T2.5
- **Spec context:** Appendix A.1 step 6, D11.
- **Do:** `static bool ValidateFloor(FloorFile floor, Point root)`: parse rows → grid; BFS over walkable cells (D11: everything but `Wall`) from `root` (caller: `E` cell on floor 1, `U` cell on floors > 1); assert reachability of: the `X` cell, every degree-1 dead-end cell (excluding root/E/X per T2.2 rule), every feature tile (`M`/`C`/`D`/`T` cells from `Features` + tile scan). Return false on any miss. Also `static FloorFile GenerateFloorWithRetry(...)` wrapping T2.5: on validation failure, regenerate with derived sub-seed (`SeededRng.Mix`) up to `MaxValidateRetries` (3), then throw `MapGenerationException` (new small exception type in the same file).
- **Verify:** 100 generated floors all pass `ValidateFloor` with root from their own entrance rule; hand-built walled-off-exit grid → `ValidateFloor` false; unreachable dead end (sealed branch) → false.

#### T2.7 — Generator orchestrator + determinism
- **Depends:** T2.6
- **Spec context:** Appendix A.3 (file fields), §12.1 (encounter rate default 12, floors 1–4).
- **Do:** `record DungeonRequest(string Id, string? Name, string ThemeId, int Floors, int Level, long Seed, int Width = 24, int Height = 24, int EncounterRate = 12, int CreatedDay = 1)` and `static DungeonFile Generate(DungeonRequest req)`: resolve `ThemeDef`; per floor i: `floorSeed = SeededRng.Mix(req.Seed, i + 1)`, `featureRng = new SeededRng(SeededRng.Mix(floorSeed, 7777))`; call `GenerateFloorWithRetry`; name default = seeded pick from theme `NameFragments`; status `"accessible"`; assemble `DungeonFile` (floors indexed 0..N-1). Validate `Floors ∈ 1..4` and theme id known (throw otherwise).
- **Verify:** same request twice → byte-identical `DungeonFile` (compare via `DungeonFileIo`-style serialization once T3.1 exists — until then compare `Tiles` strings + feature lists); 50 distinct seeds → pairwise-different floor-0 tile strings; `Width/Height/Floors/EncounterRate/CreatedDay/Status` echoed correctly; `Floors = 0` or unknown theme throws.

---

### Phase 3 — map IO, saves, QuestBinder

#### T3.1 — DungeonFile JSON serializer (§12.4)
- **Depends:** T2.7 (∥ T3.2)
- **Spec context:** Appendix A.3.
- **Files:** `src/LlmRpg.Core/Save/DungeonFileIo.cs`, `tests/LlmRpg.Core.Tests/IoTests.cs`
- **Do:** `static class DungeonFileIo`: `string ToJson(DungeonFile)` (indented; snake_case per A.3 — `tiles` is the newline-joined string), `DungeonFile FromJson(string json)` (STJ; tolerate unknown fields). Preserve field order/naming of the A.3 example exactly.
- **Verify:** `IoTests`: round-trip on a generated dungeon (T2.7) → re-serialize equals original string; parse the A.3 example JSON verbatim (embed it in the test) → id `dg_crypt_01`, level 12, seed 918273, 1 floor 24×24, features/flags fields intact; `FromJson` with an extra unknown field does not throw.

#### T3.2 — SaveRepository (§5.2)
- **Depends:** T1.7 (∥ T3.1)
- **Spec context:** Appendix A.5.
- **Files:** `src/LlmRpg.Core/Save/SaveRepository.cs`, `tests/LlmRpg.Core.Tests/SaveRepositoryTests.cs`
- **Do:** `sealed class SaveRepository(string? root = null)`: default root = `$XDG_DATA_HOME/llm-rpg` else `$HOME/.local/share/llm-rpg` (mirror the headless harness convention). Methods: `void EnsureCampaignDir(string campaignId)`; atomic writes (write `<file>.tmp` then `File.Move(..., overwrite: true)`) for `WriteCampaignMeta`, `WriteParty`, `WriteInventory`, `WriteWorld`, `WriteArc` (into `story/arc.json`), `WriteDungeon(campaignId, dungeonId, DungeonFile)` (into `dungeons/<id>.json`); readers `ReadCampaignMeta`, `ReadParty`, `ReadInventory`, `ReadWorld`, `ReadArc`, `ReadDungeon`; `void SetCurrentCampaign(string id)` / `string? ReadCurrentCampaign()` via `campaigns/current` text file. All serialization via `System.Text.Json` (reuse model attributes; `DungeonFileIo` for dungeons).
- **Verify:** `SaveRepositoryTests` with a temp-dir root: full skeleton write produces exactly the A.5 relative paths (`campaigns/current`, `campaigns/<id>/campaign.json`, `party.json`, `inventory.json`, `world.json`, `story/arc.json`, `dungeons/<id>.json`); no `.tmp` files linger; current-pointer round-trip; every reader returns data equal to what was written.

#### T3.3 — QuestBinder (§12.6, §11.2)
- **Depends:** T2.7, T3.1, T1.4
- **Spec context:** Appendix A.6 (flag purposes table + quest model).
- **Files:** `src/LlmRpg.Core/Dungeons/QuestBinder.cs`, `tests/LlmRpg.Core.Tests/QuestBinderTests.cs`
- **Do:** `static void BindQuest(DungeonFile dungeon, Quest quest, SeededRng rng)`. For each `FlagDecl` in `quest.Flags`, per purpose (A.6):
  - `chest` → seeded pick of an **unused dead-end cell** (degree-1 walkable cell, no feature tile yet) → tile `Chest` + `FeatureEntry("chest", ItemId = seeded theme-pool item)`.
  - `door` → seeded pick of a corridor cell (`Floor` tile, not dead end, no feature) → tile `LockedDoor` (stays locked; no key logic in POC).
  - `teleport` → seeded pick of any plain `Floor` cell → tile `Teleport`.
  - `monster` → seeded pick of a corridor cell → tile `QuestTrigger` + `FeatureEntry("monster_party", Level = dungeon.Level, PartyId = quest.BossId != null ? "boss_" + quest.BossId : <seeded theme party id>)`.
  - Append `FlagPlacement{Name, Purpose, Floor, X, Y, PartyId?}` to `dungeon.Flags`. No cell reused across placements in the same quest.
- **Verify:** `QuestBinderTests` on a generated 2-floor dungeon + synthetic quest with one flag of each purpose: chest lands on a dead-end cell with `Chest` tile; door cell is `LockedDoor`; teleport cell is `Teleport`; monster cell is `QuestTrigger` with a `monster_party` feature whose level == dungeon level; all placements unique; `dungeon.Flags` has 4 entries; same seed → identical placements; running `ValidateFloor` still passes after binding.

---

### Phase 4 — story arc + campaign creation

#### T4.1 — IArcGenerator + StubArcGenerator
- **Depends:** T1.4, T1.5, T1.6, T1.7 (∥ T4.2)
- **Spec context:** Appendix A.6 (quest model), A.7 (arc shape §6.1–6.3 excerpts).
- **Files:** `src/LlmRpg.Core/Story/IArcGenerator.cs`, `src/LlmRpg.Core/Story/StubArcGenerator.cs`, `tests/LlmRpg.Core.Tests/ArcTests.cs`
- **Do:**
  - `record ArcRequest(string CampaignName, long Seed, string? Premise)`; `interface IArcGenerator { StoryArcFile Generate(ArcRequest request); }`.
  - `StubArcGenerator`: deterministic, seeded entirely from `Mix(request.Seed, …)`:
    - Arc length `rng.NextInt(4, 9)` (4–8, §6.1).
    - Castle variant: seeded pick from `CastleCatalog.All`.
    - Quest k (0-based): `Id = $"q_{slug(title)}_{k + 1}"`; title from seeded templates (e.g. `"The {adj} {noun}"`, `"{Noun} of the {Theme}"` with small trope word pools + theme name fragments); description 1–2 seeded sentences referencing the dungeon theme; `Kind = "story"`, `Giver = "castle_ruler"`; `ThemeId` seeded from v1 themes with crypt favored for quest 0 and the **final** quest's theme aligned to its boss (pick boss first from a seeded theme's pool, then theme = boss's theme, §6.2 step 3); `Dungeon = $"dg_{themeId}_{k + 1:00}"`; floors seeded 1–4; `Flags`: 1–4 seeded `FlagDecl`s (snake_case names like `slain_{theme}_warden`, `recovered_{noun}`, purposes seeded from all four); `Reward.Gold` = seeded base × `LevelScaling.StatMultiplier(StoryLevel(k))` (±20%), `Items` 0–2 picks from theme pool; `BossId` only on the final quest (from that theme's pool); `Status`/`Visible`: quest 0 → `active`/true, rest → `hidden`/false (D10).
    - Per-quest sub-seed = `Mix(request.Seed, k)` (§6.2: reproducible retries).
- **Verify:** `ArcTests`: same request twice → identical arc (re-serialized); length ∈ [4, 8]; quest levels match `StoryLevel(k)` curve; final quest `BossId` ∈ final theme's boss pool and final theme == boss theme; all quests `Giver == "castle_ruler"`, `Kind == "story"`; flag counts 1–4 with valid purposes and snake_case names; quest 0 visible, rest hidden; dungeon ids unique.

#### T4.2 — Starting roster (§8.1)
- **Depends:** T1.7 (∥ T4.1)
- **Spec context:** Appendix A.8.
- **Files:** `src/LlmRpg.Core/Story/StartingRoster.cs`, `tests/LlmRpg.Core.Tests/RosterTests.cs`
- **Do:** `static PartyFile Generate(long seed)`: 8 recruits — names from small seeded pools (≥20 first names + ≥12 surnames, placeholder fantasy names), race seeded from {human, elf, dwarf, halfling}, base class from {fighter, mage, acolyte, rogue}, `Level = 1`, HP/TP from small seeded per-class base values (e.g. fighter 24/6 … tunable constants). Active party = first 4 recruits; reserves = remaining 4 (D6). Ids `char_01`..`char_08`.
- **Verify:** `RosterTests`: deterministic per seed; 8 characters, unique ids/names; races/classes within the allowed sets; all level 1; `Active.Count == 4`, `Reserves.Count == 4`.

#### T4.3 — CampaignFactory (end-to-end creation)
- **Depends:** T3.2, T3.3, T4.1, T4.2
- **Spec context:** Appendix A.5 (save layout), A.7 (arc steps 1–4: all story dungeons carved at creation, §6.2).
- **Files:** `src/LlmRpg.Core/CampaignFactory.cs`, `tests/LlmRpg.Core.Tests/CampaignFactoryTests.cs`
- **Do:** `record CampaignOptions(string Name, string? Premise, long? Seed, SaveRepository? Repo, IArcGenerator? Arc)` and `sealed class CampaignFactory`: `CampaignSummary Create(CampaignOptions opts)` where `CampaignSummary(string Id, CampaignMeta Meta, StoryArcFile Arc, IReadOnlyList<string> DungeonIds)`:
  - `seed = opts.Seed ?? Environment.TickCount` cast to long hex-safe range; `campaignId = $"campaign_{seed:x8}"` (D4 note: deterministic given seed).
  - Arc via `IArcGenerator` (default `StubArcGenerator`); meta with `CastleVariant` from the arc, Day 1, Phase "town", StoryStep 0, Status "active".
  - `party.json` from `StartingRoster(seed)`; `inventory.json` = 100 gold / 0 shards / no items (D6).
  - Per quest k: `DungeonRequest(Id = quest.Dungeon, ThemeId, Floors = quest-floors, Level = StoryLevel(k), Seed = Mix(seed, 1000 + k), CreatedDay = 1)` → `DungeonGenerator.Generate` → `QuestBinder.BindQuest(dungeon, quest, rng derived from Mix(seed, 2000 + k))` → `repo.WriteDungeon`. (Quest floors live in the arc: store per-quest floors on `Quest` — add `int Floors` to the Quest record in T4.1 if missing; keep T1.7 shape otherwise.)
  - `world.json`: flags empty; quest entries from arc (status/visible/dungeon); dungeon index from generated dungeons.
  - `story/arc.json` = full arc; `campaign.json` = meta; `SetCurrentCampaign(campaignId)`.
- **Verify:** `CampaignFactoryTests` (temp root): all A.5 files exist with dungeon count == arc length; every dungeon passes `ValidateFloor` and has ≥1 `FlagPlacement` per quest flag; world quest 0 visible / rest hidden; `ReadCurrentCampaign` == id; re-reading meta/arc/party/inventory returns equal data; same seed twice → identical dungeon JSON bytes.

---

### Phase 5 — viewer, batch, acceptance

#### T5.1 — GridAsciiRenderer
- **Depends:** T1.2 (∥ T5.3 after T2.7)
- **Files:** `src/LlmRpg.Core/Dungeons/GridAsciiRenderer.cs`, `tests/LlmRpg.Core.Tests/AsciiTests.cs`
- **Do:** `static IReadOnlyList<string> Render(FloorFile floor)`: header line `floor {index} ({width}×{height}) — {dungeon-relevant info passed by caller? no: keep pure}` → rows: column ruler (`0123456789…` with tens row optional for >20 wide), grid rows drawn with `TileCode` chars (A.2), trailing legend line mapping the glyphs present to names (`# wall · . floor · + door · D locked · C chest · U up · N down · T teleport · M monster · Q quest · E entrance · X exit · * decor` — only glyphs present). Unknown char → `?`.
- **Verify:** `AsciiTests`: golden-string test on a hand-built 8×8 floor (expected lines embedded in the test); grid width matches ruler; every glyph in output is a known tile char.

#### T5.2 — Poc1 `create` command
- **Depends:** T4.3, T5.1
- **Files:** `src/LlmRpg.Poc1/Commands/CreateCommand.cs` (new), `Program.cs` (edit dispatch)
- **Do:** `--name <name> [--seed <n>] [--premise <text>] [--out <dir>]` (default out = `Path.Combine(Path.GetTempPath(), "llm-rpg-poc1", campaignId)`; never the real save dir — D8). Run `CampaignFactory.Create`, then print: campaign summary (id, name, seed, castle variant, arc length), per-quest line (id, title, theme, floors, level, flags), then **for every dungeon, every floor**: the ASCII grid + a stats line (dead-end count, feature counts by kind, validation result). Exit 0 on success; nonzero + message on failure. Arg parsing in the headless-harness switch style (reuse map §4).
- **Verify:** `dotnet run --project src/LlmRpg.Poc1 -c Release -- create --name "Test Run" --seed 12345` prints grids; run twice with same seed → identical output (diff clean).

#### T5.3 — Poc1 `batch` command
- **Depends:** T2.7 (∥ T5.2)
- **Files:** `src/LlmRpg.Poc1/Commands/BatchCommand.cs` (new), `Program.cs` (edit dispatch)
- **Do:** `--count N` (default 20) `--themes <csv>` (default all v1) `--floors <min>-<max>` (default 1-4): loop i = 0..N-1, seed = `Mix(0xBATCH, i)` (any fixed base), theme/floors seeded per iteration, level from the story curve (k = i % 8 → `StoryLevel(k)`), generate via `DungeonGenerator.Generate` (dungeon-level batch — full campaigns are slower; note in usage). Accumulate and print a stats table: dead ends per floor (min/mean/max, % floors ≥3); feature distribution observed % vs §12.2 targets (monster 40/chest 25/door 15/teleport 10/decor 10) within ±8pp; validation failures (expect 0); **duplicate detection**: SHA-256 over concatenated floor tile strings — collisions across distinct seeds (expect 0); party-size distribution (2–4); mean generation ms. Final line: `BATCH PASS` / `BATCH FAIL (<reason>)` against those thresholds.
- **Verify:** `--count 50` → stats table + `BATCH PASS`; duplicate count 0.

#### T5.4 — Acceptance suite (§21.1 gate)
- **Depends:** phase 4 complete
- **Files:** `tests/LlmRpg.Core.Tests/AcceptanceTests.cs`
- **Spec context:** Appendix A.9 (acceptance list verbatim).
- **Do:** One suite `AcceptanceTests.Run()` encoding §21.1 over a seeded batch (≥24 campaigns via `CampaignFactory` into temp roots, plus ≥100 raw dungeons):
  1. **Connectivity** — BFS from entrance rule (D5) reaches `X`, every dead end, every `Q` quest-trigger tile, on every floor of every generated dungeon.
  2. **Dead ends** — ≥3 per floor (report the minimum observed).
  3. **Feature weights** — distribution within ±8pp of §12.2 table.
  4. **Stairs/entrance** — `N` only on floors < N_count, `U` only on floors > 1, `E` only on floor 1 (per dungeon).
  5. **QuestBinder + round-trip** — every `FlagPlacement` sits on a tile matching its purpose; `DungeonFileIo` write→read→write is byte-identical for every saved dungeon.
  6. **Determinism & variety** — same seed → identical dungeon JSON; no two distinct seeds produce identical tile strings in the batch.
  7. **Scaling** — every `monster_party` feature's `Level` == its dungeon's level; party sizes 2–4; scaled HP/ATK/DEF spot-check via `LevelScaling.ScaleStat` at band boundaries.
- **Verify:** suite green; this task's green run **is** the POC 1 sign-off evidence (record output in the phase commit).

#### T5.5 — (Optional) MonoGame grid viewer
- **Depends:** T5.1, T4.3 — **skip if no display available; ASCII path (T5.2) is the primary viewer**
- **Files:** `src/LlmRpg.Game/Scenes/PocGridScene.cs` + `src/LlmRpg.Game/GridViewerGame.cs` (new), `src/LlmRpg.Game/LlmRpg.Game.csproj` (add `ProjectReference` to `src/LlmRpg.Core`), `src/LlmRpg.Game/Program.cs` (edit: if `args` contains `--grid <dir>`, run `GridViewerGame` instead of `Game1`)
- **Do:** Minimal `Game` subclass inheriting Game1's threading contract (reuse map §4): all file loading happens in `LoadContent` (no carving/generation on the render thread — the CLI generates first, the viewer only renders saved files); render the current dungeon/floor with the existing `Content/Fonts/Dialogue` font via `SpriteBatch.DrawString` (monospace), legend + coordinate ruler, header (campaign name, dungeon id, floor i/N), with Game1's font-fallback degradation pattern. Keys: `Tab` cycles dungeon, `Left`/`Right` or `PageUp`/`PageDown` page floors, `Escape` exits.
- **Verify:** manual: `dotnet run --project src/LlmRpg.Game -c Release -- --grid <dir-from-T5.2>` renders grids and pages; screenshot optional.

#### T5.6 — Poc1 `show` command (saved-campaign viewer) — ADDED POST-SIGN-OFF 2026-12-21

The `show` subcommand shipped in the T0.3 skeleton as a placeholder
("not implemented yet", exit 0) and no card ever implemented it — the last
unimplemented surface of the signed-off POC. T5.6 closes it: re-inspect a
created campaign (no regeneration).

- **Depends:** T5.1 (GridAsciiRenderer), T3.2 (SaveRepository readers), T5.2 (output-idiom reference)
- **Files:** `src/LlmRpg.Poc1/Commands/ShowCommand.cs` (new); `src/LlmRpg.Poc1/Program.cs` (edit: dispatch + usage); `README.md` (edit: one `show` example in the POC 1 bash block)
- **Do:**
  - **Args (harness switch style, mirror CreateCommand):** `--out <root>` — the repository root (same semantics as create's `--out`: the campaign lives at `<root>/campaigns/<id>/`); **required** (D8 — no implicit default, never the real XDG dir; blank/missing → error). `--campaign <id>` — optional; default = `repo.ReadCurrentCampaign()` (the `campaigns/current` pointer). Unknown flag → usage error.
  - **Resolution:** `repo = new SaveRepository(outRoot)`; `campaignId = --campaign ?? repo.ReadCurrentCampaign()`; null → clean `[poc1] show failed: ...` message, exit 1.
  - **Read back** (exercises the save round-trip, like create): `ReadCampaignMeta`, `ReadParty`, `ReadInventory`, `ReadWorld`, `ReadArc`; dungeons: for each `world.Dungeons` index entry (world.json is the authoritative saved-dungeon list), `ReadDungeon(campaignId, entry.Id)`.
  - **Print** (all `[poc1]`-prefixed, mirroring CreateCommand's output idioms — separator lines + aligned label lines; exact layout is the implementer's, content and order are not):
    1. **campaign** — id, name, seed, castle variant, day, phase, story_step, status, premise (or "(none)"), out root, campaign dir.
    2. **party** — active/reserve split header, then one line per member: `id name (race class, Lv N, HP h, TP t)`.
    3. **inventory** — gold, amber shards, items (`item_id ×qty` per line, or "(empty)").
    4. **quests** — from the arc (`story/arc.json`; world.Quests mirrors these rows — the arc is the richer source): per quest `k/total`: id, title, status, visible, dungeon, flags (count + `name [purpose]` list).
    5. **world** — flags (count + names, or "(none)"); dungeon index rows (`id, theme_id, floors, level, status`).
    6. **dungeon k/N** — per dungeon (world-index order): header (id, name, theme, level, floors), then per floor the `GridAsciiRenderer.Render` lines VERBATIM + a stats line with **identical semantics/format to CreateCommand's per-floor stats** (dead ends: plain `Grid.IsWalkable` degree-1 count, E/X NOT excluded; feature counts by kind, fixed order monster_party/chest/decor; validation: D5 root rule — floor 0 → `E` cell, floors > 0 → `U` cell, row-major scan — → `DungeonGenerator.ValidateFloor`; missing rule tile = fail). Read CreateCommand.cs for the exact idiom (`FindValidationRoot` is internal — do a local scan like `ValidateFloorResult`).
  - **Exit codes:** 0 on success; **1 on every failure path** (missing `--out`, unknown campaign id, missing/corrupt files — CreateCommand's convention, not BatchCommand's exit-2 usage convention). Usage text to stderr on failure (the `Fail` pattern).
  - **Program.cs:** replace the `show` placeholder case with `return ShowCommand.Run(args[1..]);`; update the `show` usage line (flags) and the file-header comment (drop "show is still a placeholder").
  - **Self-contained:** no changes to Core or CreateCommand — ShowCommand owns its private stats helpers.
- **Verify:**
  1. `dotnet build llm-rpg.slnx -c Release` green.
  2. `create --name "Show Test" --seed 777 --out /tmp/opencode/poc1-show` (exit 0), then `show --out /tmp/opencode/poc1-show` → exit 0, all six sections print, grids render, every floor's validation line says `pass`.
  3. `show --out /tmp/opencode/poc1-show --campaign campaign_deadbeef` → clean failure, exit 1; `show` without `--out` → usage error, exit 1.
  4. Two consecutive `show` runs → byte-identical output (diff clean).
  5. `dotnet run --project tests/LlmRpg.Core.Tests -c Release` still green (17 suites, 0 failures — nothing in Core changed).

---

### Phase 6 — (Optional) real Raon Chronicler — only if a model is available

D7: the stub arc is the default and is explicitly sufficient per §21.1 ("stub arc fine"). Do this phase only when a Raon model is present on the machine (`~/.local/share/llm-rpg/models/raon-1-nano-Q4_K_M.gguf`).

#### T6.1 — Chronicler prompt + NPC profile
- **Depends:** T5.2
- **Files:** `src/LlmRpg.Poc1/Chronicler/ChroniclerPrompt.cs` (new), `src/LlmRpg.Poc1/LlmRpg.Poc1.csproj` (add `ProjectReference` to `src/LlmRpg.Inference`)
- **Spec context:** Appendix A.7 (§6.2 generation steps + reserved `castle_variant` flag example).
- **Do:** Build the Chronicler system prompt string: persona ("you are the Chronicler…"), the castle variant catalog (ids + display names + tone), the boss pool per v1 theme, requested arc length, premise placeholder; reply contract = JSON array of actions, subset: `set_flag` (reserved `castle_variant` with catalog id as string value), `add_quest` (with `new_dungeon {theme_id, floors}` when dungeon is `"new"`), `create_dungeon`; rules: ids only from the lists, floors 1–4, 1–4 flags with purposes, final quest `boss_id` from the final theme's pool. Export `NpcProfile ChroniclerProfile(string premise, int arcLength)` following the Maren registration pattern (persona + canned fallback lines — reuse map §4).
- **Verify:** build green; prompt contains all 8 variant ids and all 9 boss ids; compiles against the existing `NpcProfile` record signature.

#### T6.2 — Action-array parser + validator (chronicler subset)
- **Depends:** T6.1
- **Files:** `src/LlmRpg.Poc1/Chronicler/ChroniclerArcParser.cs` (new), `src/LlmRpg.Poc1/Chronicler/ChroniclerParserSelfTest.cs` (new — plain assert block run via a `--selftest` flag on the harness; keep exit codes)
- **Do:** `ChroniclerArcParser`: (1) extract the JSON array from reply text (strip code fences, leading prose — first `[` to last `]`; ThinkStripper already guarantees no think-token leak, reuse map §4, but strip defensively); (2) deserialize the subset records; (3) validate: `castle_variant` ∈ `CastleCatalog`; title/description non-empty; `theme_id` ∈ `ThemeCatalog.V1`; floors 1–4; 1–4 flags with valid purposes; reward gold ≥ 0; final `boss_id` ∈ final theme's pool (align final theme to boss theme). On invalid → return a validation-error message for one repair retry; caller falls back to `StubArcGenerator` if the retry also fails.
- **Verify:** self-test on a recorded-valid sample + malformed corpus (prose-wrapped array, unknown theme id, floors 0, zero flags, missing description, fence-wrapped JSON) → each classified correctly; garbage input → fallback signal, never an exception; `--selftest` exits 0.

#### T6.3 — `create --chronicler` wiring
- **Depends:** T6.2
- **Files:** `src/LlmRpg.Poc1/Commands/CreateCommand.cs` (edit), `src/LlmRpg.Poc1/PocRuntimeConfig.cs` (new), `src/LlmRpg.Poc1/Chronicler/ChroniclerArcGenerator.cs` (new — implements `IArcGenerator` using the engine)
- **Do:** `PocRuntimeConfig.Build()` mirrors `src/LlmRpg.Game/RaonRuntimeConfig.cs` 1:1 (same `LLMRPG_*` env names, same XDG/data-dir and native-lib resolution — reuse map §4). `--chronicler` flag: build options via `PocRuntimeConfig`, start `RaonDialogueEngine` with the chronicler `NpcProfile`; if `engine.IsModelActive` → iterative chronicler calls (§6.2: call 1 = castle pick + quest 1; calls 2..N-1 = prior-quest summaries as follow-up messages in the same session; final call carries the `boss_id` requirement), parse + validate + one repair retry, else fall back to stub with a printed notice. POC simplification: one accumulating chronicler session per campaign (no §13.5 memory curation). Save everything exactly as T4.3 does. Dev-machine note from session1.md: default CPU; Vulkan experiments via `LLMRPG_GPU=99` + `LLMRPG_VULKAN_DEVICE=Vulkan1`.
- **Verify:** with model present: `create --chronicler --name X --seed 1` produces a campaign whose arc came from the model (print source: chronicler|stub); acceptance invariants still hold (run T5.4-style checks on the output). Without model: clean notice + stub output, exit 0.

---

### Phase 7 — sign-off

#### T7.1 — Regression, docs, commit
- **Depends:** all previous
- **Files:** `README.md` (edit); no code
- **Do:**
  1. `dotnet build llm-rpg.slnx -c Release` green.
  2. `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --mode canned` still green (regression: nothing in POC 1 touched Inference).
  3. `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green (all suites incl. `AcceptanceTests`).
  4. `dotnet run --project src/LlmRpg.Poc1 -c Release -- create --name "Sign-off" --seed 4242` and `-- batch --count 50` → `BATCH PASS`.
  5. README: add `src/LlmRpg.Core/`, `src/LlmRpg.Poc1/`, `tests/LlmRpg.Core.Tests/` rows to the layout table; add a "POC 1" subsection under Build & run with the three commands above; note POC 1 status (done / date).
- **Verify:** all commands above pass; commit message `feat(poc1): campaign generator + grid-map validator — POC 1 complete`.

---

## 8. Explicitly deferred (do not build in POC 1)

- Combat, battles, TPK, random-encounter simulation (§12.8 rolls are stored but never fired).
- Exploration/walking, tile interactions, minimap, persistence of visited state → **POC 2** (§21.2).
- Town, shops, guild UI, status screen, dialog scenes, NPC conversation → M2/M3.
- Quest completion/reward loop → M4 (§11.3 needs combat + dialog).
- `assets/*.json` catalog files, theme art, portraits → M1/M7 (D2).
- Action grammar, dialog memory, context builder (§13) → M3 (Phase 6 is a minimal parser only).
- Cross-floor stair topology, encounter stepping, save migrations.

---

## Appendix A — spec excerpts (paste the referenced block into the subagent prompt)

### A.1 — §12.2 path-crawling carve algorithm (game-spec.md L419–433)

> Per floor (grid, default 24×24, tunable):
> 1. **Main path**: random walk from the entrance cell toward an exit region. Direction persists (~70%) with 90° turns otherwise → corridor-like, never revisiting cells.
> 2. **Branches**: every 4–8 steps, with probability *p*, spawn a branch walk from the current cell; branches terminate in **dead ends** (multiple per floor — the ask).
> 3. **Dead-end features** (weighted table): monster spawn 40% · chest 25% · locked door 15% · teleport 10% · decor/loot 10%. Quest-bound features are placed later by `QuestBinder` (§12.6), overriding or adding to these.
> 4. **Rooms**: at intervals the walk clears a 3×3 room (set-piece battles, boss arenas).
> 5. **Stairs**: down-stairs on floors < N, up-stairs on floors > 1, entrance on floor 1.
> 6. **Validation**: BFS from entrance must reach exit + every dead end; retry (≤3) on failure. All RNG from the campaign-scoped seed → deterministic, replayable maps.

Also §12.1: floors 1–4; encounter rate default 12, engine-side, never LLM-chosen.

### A.2 — §12.7 tile codes (L487–491)

> `#` wall · `.` floor · `+` door · `D` locked door · `C` chest · `U`/`N` stairs up/down · `T` teleport · `M` monster spawn · `Q` quest trigger · `E` entrance · `X` exit · `*` decor. Runtime state (visited/cleared/flag-set) is stored alongside, not in the grid.

### A.3 — §12.4 map file (L446–468)

> ```jsonc
> // dungeons/dg_crypt_01.json
> {
>   "id": "dg_crypt_01", "name": "The Forgotten Crypts", "theme": "crypt",
>   "level": 12, "seed": 918273, "encounter_rate": 12, "created_day": 1, "status": "accessible",
>   "floors": [
>     { "index": 0, "width": 24, "height": 24,
>       "tiles": "########################\n#E....#........#\n...",   // row strings, §12.7 codes
>       "features": [
>         { "kind": "monster_party", "x": 5, "y": 9, "party_id": "crypt_skeletons", "level": 12 },
>         { "kind": "chest", "x": 19, "y": 3, "item_id": "amber_ruby" }
>       ] }
>   ],
>   "flags": [
>     { "name": "slain_crypt_warden", "purpose": "monster", "floor": 1, "x": 12, "y": 14,
>       "party_id": "crypt_warden_special" }
>   ]
> }
> ```

### A.4 — §12.3 level scaling (L435–444)

> - Story dungeon *k*: `level = clamp(3 + 6·k, 3, 100)` — consecutive story dungeons sit ~6 levels apart …; side/expedition dungeons: party average + 1.
> - **Monster parties scale to the dungeon level**: theme party pool filtered by level band; stat multiplier bands (tunable placeholders): Lv 1–9 ×1.0, 10–19 ×1.6, 20–29 ×2.4, 30–49 ×3.4, 50–74 ×4.2, 75–100 ×5.0 applied to HP/ATK/DEF; party size 2–4 (+boss).

### A.5 — §5.2 save layout (L131–149)

> Data dir: `~/.local/share/llm-rpg/` (override `XDG_DATA_HOME`).
> ```
> campaigns/
>   current                     # text file: active campaign id
>   <campaign_id>/
>     campaign.json             # meta: name, premise, castle_variant, day, phase, story_step, status, seed
>     party.json                # characters (active + guild reserves)
>     inventory.json            # items, gold, amber shards
>     world.json                # flags, quests (all, with visibility), dungeon index
>     story/arc.json            # full generated arc (quests 2..N hidden until unlocked)
>     dialog/<npc_id>.json      # rolling NPC history (NOT needed for POC 1)
>     dungeons/<dungeon_id>.json # carved map files (§12.4) — unique per campaign
> ```
> Atomic write (tmp + rename). Save version field for migrations.

### A.6 — §11.1 quest model + §11.2 flag purposes (L362–392)

> Quest { id, title, description (REQUIRED, 1–2 sentences), kind: story|side, giver: npc_id (story quests: always the castle Ruler), dungeon: dungeon_id, flags: [Flag] (1–4), reward { gold, items[] }, boss_id?, status: hidden|active|ready_to_turn_in|completed, visibility: only quest 1 visible until predecessor completes }
>
> | Purpose | Engine placement | Flag set when |
> |---|---|---|
> | `chest` | Chest tile on a dead end, holding a theme-pool item | Player opens it |
> | `door` | Locked door tile; unlocked by an NPC | Player crosses the unlocked door |
> | `teleport` | Teleport tile (floor-to-floor shortcut) | Player uses it |
> | `monster` | Special trigger tile hosting a themed monster party scaled to dungeon level (or the quest's `boss_id` party) | Battle won |
>
> Free-form `set_flag` (any snake_case id) = lore flags, never geometry. §12.6 QuestBinder: on `add_quest` → resolve/create dungeon → place each declared flag's event tile → write placements into the map file's `flags` array → bind runtime triggers.

### A.7 — story arc, catalogs, roster (selected)

> **§6.1:** chain of 4–8 quests, each covering one dungeon; all story quests given by the castle Ruler (`castle_ruler`); only quest 1 visible; quests chain by narrative consequence.
> **§6.2:** iterative Chronicler calls; call 1 picks castle variant via reserved `set_flag` (`castle_variant`, value = catalog id) + writes quest 1; final call's quest carries `boss_id` from the final dungeon theme's boss pool, theme aligned to the boss; all story dungeons carved immediately at campaign creation (seeded) and saved; seed = campaign seed + quest index (reproducible retries).
> **§6.3:** story dungeon k targets level `clamp(3 + 6·k, 3, 100)`.
>
> **Themes (v1, §15.7):** Forgotten Crypts `crypt` (starter/early undead; Holy/Dark; bosses Skeleton Warlord +2) · Ember Depths `ember` (mid volcanic; Fire; Ember Titan +2) · Frost Hollows `frost` (mid frozen; Ice; Frost Mother +2). (Post-v1: gloomwood, sunken, arcane, iron, storm.)
>
> **Bosses (§15.3):** crypt → Skeleton Warlord, Bone Sovereign, Plague King · ember → Ember Titan, Magma Lord, Cinder Matron · frost → Frost Mother, Glacier Monarch, Hoar Wraith.
>
> **Species pools (§15.8):** crypt → skeleton warriors/archers, zombies, ghouls, ghosts & wraiths, mummies, giant rats, cave bats, cave spiders, crypt goblins, crypt oozes · ember → fire imps, salamanders, magma worms, fire elementals, low demons, lava crabs, fire bats, ash zombies, magma oozes, phoenix (rare elite) · frost → ice skeletons, frost trolls, ice wraiths, winter wolves, ice elementals, yetis, ice spiders, frost giant-kin, snow bats, frozen oozes.
>
> **Castle variants (§15.6):** Royal Castle `royal` · Fairy Castle `fairy` · Witch's Hut `witch` · Obsidian Tower `obsidian` · Sky Citadel `sky` · Dragon Roost `dragon` · Sunken Palace `sunken_palace` · Elfwood Court `elfwood`. Role slots stable across variants: Ruler (`castle_ruler`, gives all story quests), Warden (`castle_warden`), Sage (`castle_sage`).
>
> **§8.1 roster:** at campaign start, a seeded roster of 8 recruits (name, race, base class, rolled stats); player assigns up to 6 to the active party; races: Human (balanced), Elf (INT/AGI), Dwarf (VIT), Halfling (AGI/LUC); base classes (§8.2): Fighter, Mage, Acolyte, Rogue.

### A.8 — §21.1 acceptance (L1084–1098)

> - Connectivity: BFS from the entrance reaches the exit, every dead end, and every quest trigger (the §12.2 step-6 invariant).
> - Dead-end distribution: ≥3 dead ends per floor (target); features follow the §12.2 weight table (monster/chest/door/teleport/decor).
> - Stairs & entrance: down-stairs on floors < N, up-stairs on floors > 1, entrance on floor 1.
> - QuestBinder: flag placements land on valid tiles (chest on a dead end, etc.) and map files round-trip (§12.4).
> - Determinism & variety: same seed → identical map; different seeds → no duplicate maps across the batch.
> - Scaling: monster party stats follow the level bands (§12.3).
>
> Out of scope: LLM quality (stub arc fine), render fidelity, combat, town.