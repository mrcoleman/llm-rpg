# POC 2 handoff — start of Phase 1 (Core exploration runtime)

**Date:** 2026-12-21 · **Handed off after:** Phase 0 (T0.1) · **Commit:** `437fa41`
**Plan:** `docs/plans/poc2.md` (the authoritative task cards + Appendix A spec excerpts — read §2 delegation rules, §4 design decisions D1–D12, §5 API sketch, §6 task cards).

## State at handoff

- Baseline POC 1 intact: build `dotnet build llm-rpg.slnx -c Release` green (0 warnings/0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **17 suites, 0 failures**.
- Phase 0 done: `src/LlmRpg.Poc2/` skeleton (csproj: Exe/net10.0/nullable/implicit usings, single `ProjectReference` to Core; `Program.cs`: `[poc2]` prefix, `walk`/`play` placeholders exit 0, unknown/missing → usage + exit 2) + slnx entry. Verified: no-args exit 2, `walk` exit 0, unknown exit 2, tests still 17/0.
- Working tree clean on `main`. Commits so far: `c57be17` (plan) → `437fa41` (phase 0).

## Orchestration conventions (carry forward)

1. One task card = one fresh subagent (`general`). Prompt = plan §2 common preamble + the card + the Appendix A excerpts it references + design decisions (D#) + verified API notes below.
2. Dispatch **strictly sequentially** (plan allows some ∥ pairs, but concurrent subagents race on shared `dotnet build`/test runs).
3. Subagents never commit; the orchestrator commits per phase. Verify each card's Verify section yourself before moving on.
4. After the phase: full test suite → phase commit → write the next handoff doc here (`docs/handoffs/poc2-phase-<N>-handoff.md`).

## Phase 1 task order (T1.1 → T1.8)

| # | Card | Files | Depends |
|---|---|---|---|
| T1.1 | DungeonState record + cell keys + Spawn + IO | `Core/Models/DungeonStateModels.cs` (new), `Core/Save/DungeonStateIo.cs` (new), `tests/.../DungeonStateTests.cs` (new) | — |
| T1.2 | SaveRepository state IO | `Core/Save/SaveRepository.cs` (edit), `tests/.../SaveRepositoryTests.cs` (append) | T1.1 |
| T1.3 | Runner movement + collision | `Core/Dungeons/DungeonRunner.cs` (new), `tests/.../RunnerTests.cs` (new) | T1.1 |
| T1.4 | Chest + door events, TryUnlockDoor | DungeonRunner.cs (edit), RunnerTests.cs (append) | T1.3 |
| T1.5 | Stairs floor transitions | same | T1.4 |
| T1.6 | Teleport warp + seeded pairing | same | T1.5 |
| T1.7 | Monster markers, SimulateVictory, ExitReached | same | T1.6 |
| T1.8 | Load/Save + resume | same | T1.7, T1.2 |

T1.2 ∥ T1.3 touch disjoint files but are still dispatched sequentially (build races). T1.3–T1.7 all edit `DungeonRunner.cs`/`RunnerTests.cs` — strictly sequential, each appends its own test methods.

## Verified API notes (orchestrator, 2026-12-21)

- **Models** (`src/LlmRpg.Core/Models/DungeonModels.cs`): `DungeonFile(Id, Name, ThemeId, Level, Seed, EncounterRate, CreatedDay, Status, Floors, Flags)`; `FloorFile(Index, Width, Height, Tiles, Features)` — Tiles is ONE newline-joined string; `FeatureEntry(Kind, X, Y, Level, PartyId, ItemId)` — Kind ∈ {"monster_party","chest","decor"}; `FlagPlacement(Name, Purpose, Floor, X, Y, PartyId)` — Purpose ∈ {"chest","door","teleport","monster"} (plain strings). Snake_case via `[property: JsonPropertyName(...)]` on record parameters; file-scoped namespaces; heavy XML-doc comment headers per file — match that style.
- **Grid** (`Core/Dungeons/Grid.cs`): y-major 1-D; `Get/Set/InBounds/IsWalkable` (everything but Wall), `Neighbors4` yields N/E/S/W order, `ToRowStrings/FromRowStrings`. `Grid.Get` throws `ArgumentOutOfRangeException` out of bounds — collision code must check `InBounds` first.
- **TileCode** (`Core/Dungeons/TileCode.cs`): enum + `TileCodeChars.FromChar/ToChar`; chars `# . + D C U N T M Q E X *`.
- **SeededRng** (`Core/Rng/SeededRng.cs`): `SeededRng(long seed)`, `NextInt(min,max)`, `Pick`, `Shuffle(IList<T>)` (Fisher–Yates), static `Mix(long a, long b)` — D4 teleport pairing uses `new SeededRng(SeededRng.Mix(dungeon.Seed, 31))`.
- **QuestBinder** (`Core/Dungeons/QuestBinder.cs`): `BindQuest(DungeonFile, Quest, SeededRng)` is PURE — returns a NEW DungeonFile (bound tiles + appended placements); chest purpose paints `Chest` + chest FeatureEntry with ItemId; door purpose paints `LockedDoor` (no feature); monster purpose paints `QuestTrigger` + monster_party FeatureEntry. `Quest` record: `(Id, Title, Description, Kind, Giver, Dungeon, Flags, Reward, BossId, Status, Visible, Floors)`; `FlagDecl(Name, Purpose /*FlagPurpose enum*/, Detail)`.
- **ItemCatalog** (`Core/Dungeons/ItemCatalog.cs`): `ItemDef(ById, Name, Tier, Type, Value)`; `ById` THROWS `KeyNotFoundException` on unknown id — D6 requires "unknown id → raw id, never throws", so wrap in try/catch or FirstOrDefault.
- **SaveRepository** (`Core/Save/SaveRepository.cs`): atomic `WriteAtomically` (tmp + File.Move overwrite, .tmp deleted on failure); `ValidateId` guards (non-empty, no `/` or `\`); readers throw `FileNotFoundException` naming the path; `ReadDungeon(campaignId, dungeonId)` / `WriteDungeon`; `ReadWorld/WriteWorld`; `ReadCurrentCampaign()`; path helper `DungeonFilePath` = `<root>/campaigns/<cid>/dungeons/<did>.json` — T1.2 adds a sibling `<did>.state.json` path (D1). Options: `JsonSerializerOptions { WriteIndented = true }`, otherwise defaults (nulls emitted) — DungeonStateIo follows the same convention (T1.1 card).
- **DungeonGenerator** (`Core/Dungeons/DungeonGenerator.cs`): `Generate(DungeonRequest)` → DungeonFile; `DungeonRequest(Id, ThemeId, Floors, Level, Seed, Name=null, Width=24, Height=24, EncounterRate=12, CreatedDay=1)`; v1 themes: **"crypt", "ember", "frost"**; floors 1..4; floor 0 carries `E`, floors >0 carry `U`, floors <N carry `N` (D3 partner guarantee). Test example: `new DungeonRequest("dg_test_01", "crypt", 3, 12, 918273)`.
- **CampaignFactory** (`Core/CampaignFactory.cs`): `Create(CampaignOptions(Name, Premise, Seed, Repo, Arc))` → `CampaignSummary(Id, Meta, Arc, DungeonIds)`; campaign id `campaign_{seed:x8}`; writes all campaign files + points `campaigns/current` last. Needed by T2.2/T4.1.
- **WorldState** (`Core/Models/CampaignModels.cs`): `WorldState(Flags: IReadOnlyList<string>, Quests: IReadOnlyList<QuestEntry>, Dungeons: IReadOnlyList<DungeonIndexEntry>)`; `QuestEntry(Id, Status, Visible, Dungeon)` — Status ∈ {"hidden","active","ready_to_turn_in","completed"}; `DungeonIndexEntry(Id, ThemeId, Floors, Level, Status)` — D8 travelable rule reads these.
- **Test harness** (`tests/LlmRpg.Core.Tests/TestFramework.cs`): suite = `public static class X { public static void Run() }` in its OWN file, auto-discovered by reflection; `Checks.Equal<T>(expected, actual, what)`, `Checks.True(cond, what)`, `Checks.Between`, `Checks.NotNull`. A throwing suite counts as 1 failure. 17 suites currently green.

## Phase 1 completion gate

- All eight cards done; `dotnet build llm-rpg.slnx -c Release` green; full test suite green with the new suites (expect **19 suites**: 17 + DungeonStateTests + RunnerTests; WalkTourTests/Poc2WalkTests arrive in phases 2/4).
- Phase commit message: `feat(poc2): phase 1 — core exploration runtime (T1.1–T1.8)`.
- Then write `docs/handoffs/poc2-phase-2-handoff.md`.

## Phase 2 preview (for the next handoff)

T2.1 `WalkTour` (targets + BFS, ∥ phase 1 but dispatched after) → T2.2 `poc2 walk` command (campaign create/load, D8 travelable selection, greedy walk with unlock-on-block, per-event transcript, D12 world.json flag merge, resume). T2.2 verify uses `/tmp/opencode/poc2-walk` roots.