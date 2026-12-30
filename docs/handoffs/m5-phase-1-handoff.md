# M5 handoff — Phase 1 complete (Core dive runtime: encounters, encounter state + runner counter, BattleSession, ResolveOutcome, DungeonBattleFlow, dungeon-trip clock; 49 suites; Phase 2 next)

**Date:** 2026-12-24 · **Handed off after:** Phase 1 (T1.1–T1.6) · **Commit:** `73ae210`
**Milestone status:** Phase 0 gate CLOSED (owner decision 2026-12-24 → `docs/design/combat.md` landed, `83e2d42`; D1–D14 confirmed with all plan defaults). **Phase 1 COMPLETE; Phase 2 is the next phase** (`docs/plans/m5.md` §2.3: T2.1 → T2.2 → T2.3; **T2.3 SKIPPED per D10**, recorded below).
**Plan:** `docs/plans/m5.md` (§2.1 rules incl. rule 4, §2.2 conventions, §2.3 execution order — suite-count note below, §2.4 tracking checklist T1.1–T1.6 `[x]` / T2.1–T5.2 `[ ]`, §4 D1–D14, §5 API sketch, §6 task cards T1.1–T1.6 + T2.1–T2.3, §7 deferred, Appendix A.1 §20 M5 row). This doc closes the phase-1 checkpoint chain; per the M4 convention it commits on its own right (plan rule 4) and touches NO plan file.
**Sources:** `docs/handoffs/m4-phase-5-handoff.md` + `m4-phase-4-handoff.md` (predecessor format/structure mirrored; M4 sign-off "What M5 builds on" context); `docs/plans/m5.md`; `docs/design/combat.md` (Phase 0 pass, 226 lines); the seven commit bodies `83e2d42` (Phase 0), `455a9d3` (T1.1), `fe147d4` (T1.2), `ad162a4` (T1.3), `36b15e0` (T1.4), `a303bc3` (T1.5), `73ae210` (T1.6) — verbatim deviation/gate authority; the shipped tree at `73ae210` (file:line/API verified 2026-12-24).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performs NO actions itself — every action (builds, gates, probes, smokes, key injection, captures, process kills, file edits, commits, doc writes) is delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. The role fact must be CARRIED INTO EVERY PHASE/MILESTONE HANDOFF.

**Phase 1 ran FULLY DELEGATED** — Phase 0 was the owner-led gate (recorded below), and every card T1.1–T1.6, its gates/tests, the plan ticks, the commits and this handoff were subagent/orchestrator work. No inline orchestrator action in phase 1.

**Delegation conventions carried:** subagents NEVER commit; commits are delegated with an UNKNOWN-WRITER pre-flight — exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift. Sequential card dispatch (shared touch points: `DungeonRunner.cs`, `CombatEngine.cs`, `CombatFlow.cs`). M5 has NO inference path (D1). Phases 1–2 are fully headless; phases 3–4 add window runs delegated to an action subagent (observation-only, Xvfb `:9`, `--root /tmp/opencode/m5-<card>`, never `~/.local/share/llm-rpg`, never `:1`, never port 1234). Plan rule 4: this handoff commits on its own right.

## Phase 0 outcome (record) — gate CLOSED

- **Owner decision 2026-12-24:** write the combat design pass; owner confirmed **D1–D14 with all plan defaults**. Result: **`docs/design/combat.md` landed** — commit `83e2d42` (`docs(m5): phase 0 — combat design pass`, 1 file, +226 lines; full hash `83e2d4242112cffafd7567155d4288ff075d4afa`). Status in the doc: *"authoritative — M5 Phase 0 combat design pass (owner-approved; activates Phase 2 T2.1–T2.2; T2.3 skipped per D10)."* Its acceptance list (§11) **IS the T2.x card text verbatim** (m5.md §6: "zero discretion: the doc IS the card").
- **Flagged decisions confirmed (all plan defaults):** **D2** battle view = the §9/§16 menu-based layout (not first-person); **D3** interval recipe `Mix(campaignSeed, Mix(dungeon.Seed, 41))` re-derived identically on every entry (the per-entry-variance alternative is NOT implemented); **D4** interval holds for the visit (no re-roll); **D7** TPK wake at the Cathedral + 10% gold penalty + dungeon state persists (retry-able, no campaign death); **D8** one phase forward per completed trip (exit OR TPK); **D10** affixes deferred to M7 → **T2.3 SKIPPED** (no `Affixes.cs`, no affix hooks in `MonsterStats`/`DungeonBattleFlow`/`CombatRewards` in M5); **D13** `--explore`/`--grid` stay as dev paths; **D14** six battle menu rows (Attack/Skill/Spell/Guard/Item/Flee) with **Item disabled** in M5 (hint "Item use is not available in M5"); **D6** single elite boss stands (`ForBoss` = ONE `IsBoss` combatant; minions deferred to M7 D5).
- **What the doc settled for the 8 §6 items (one line each):**
  1. **Damage formulas:** M1 physical pipeline stands; **magic axis activated** for spells (MDef power − target MDef, element mitigated by matching resistance axis; arcane unmitigated; heal via MDef).
  2. **Status effects:** **activated** — Stun (1), Freeze (1, also Eva 0), Burn (3, 5% MaxHp/turn), Poison (4, 4% MaxHp/turn), Curse (3, ×0.75 Atk/Def/MDef); battle-scoped, never persisted; fixed turn-start/end order; resist axes Volt/Ice/Fire/none/Dark; Cathedral curse-removal row stays disabled (M7 owns persistent curses).
  3. **Enemy AI:** **confirmed as shipped** — attack-only, uniform `rng.Pick` over living party; no abilities/statuses.
  4. **Skills/spells + TP:** **activated** — all 27 `ClassTree` `SkillDef`s mapped to a concrete `AbilityDef` table (Skill/Spell actions, targets, power, elements, statuses, guards, heals, cleanse); Guard (+2 TP) is the ONLY in-battle TP gain; no passive dungeon regen; Inn rest refills MaxTp; TP persists via `FinalState`.
  5. **Participation XP:** **equal split confirmed** (D12, integer division, `CombatFlow.ResolveOutcome` unchanged).
  6. **Difficulty tuning:** **retuned** — `CritChancePerCrtPoint` 0.01 → 0.005; `MonsterStats` bands 22/9/3 → 46/16/7 → 78/23/12 (+ MDef/Hit/Eva/Crt/Agi); `BossHpBonus` 3.0 / `BossStatBonus` 1.4; `ElementalResistanceMagnitude` 10; `XpBase` 12 / `XpPerLevel` 12; gold/loot/TPK/`Progression`/`LevelScaling` unchanged.
  7. **Affixes:** **deferred to M7** (owner-confirmed D10); M7 T4.4 takes the full §15.9 system; T2.3 SKIPPED.
  8. **Flee/guard/TP-regen + battle view:** **confirmed** — flee party-Agi roll clamped [0.05, 0.95], Guard ×0.5 + 2 TP, no passive regen, §9 menu layout; D14 rows Attack/Skill/Spell/Guard/Flee enabled, Item disabled.
- **Phase 2 activation state:** **T2.1 and T2.2 WILL RUN** (doc §11 acceptance list verbatim); **T2.3 is SKIPPED** (recorded here per m5.md §2.3/§6 and combat.md §8). Phase 0 touched no code; baseline stayed 46 suites green at `db9d8d6` (the doc header notes the stale m5.md "M5 suite count starts at 36" baseline).
- **M4 handoff convention confirmed:** `db9d8d6` and `5e482cc` each touched ONLY the new handoff file (`1 file changed`); this handoff likewise writes only `docs/handoffs/m5-phase-1-handoff.md` (no plan edit).

## State at handoff

- **Date:** 2026-12-24. **HEAD:** `73ae210` (`feat(m5): phase 1 checkpoint — T1.6 (TownTime.AfterDungeonTrip; suite holds 49)`). Working tree CLEAN at `73ae210` before this handoff doc.
- **Build:** `dotnet build llm-rpg.slnx -c Release` green (**0 Warning / 0 Error**); **tests green — `[runner] 49 suite(s), 0 failure(s). OK`** (re-verified at `73ae210`).
- **Inference:** M5 has NO inference path (D1) — no harness change; M4's `[action-goldens] 7 section(s)` + `[harness] OK` state untouched.
- **Commit chain (newest first):** T1.6 `73ae210` (`TownTime.cs`, `TownTimeTests.cs`, `m5.md`: 3 files, +147/−12) ← T1.5 `a303bc3` (`DungeonBattleFlow.cs` new 247, `DungeonBattleFlowTests.cs` new 725, `m5.md`: +973/−1) ← T1.4 `36b15e0` (`CombatFlow.cs` +85/−11, `CombatFlowTests.cs` +329, `m5.md`: +415/−12) ← T1.3 `ad162a4` (`CombatEngine.cs` +9/−9, `BattleSession.cs` new 341, `BattleSessionTests.cs` new 837, `m5.md`: +1188/−10) ← T1.2 `fe147d4` (`DungeonRunner.cs`, `DungeonStateModels.cs`, `DungeonWalkScene.cs`, `DungeonEncounterTests.cs` +490, `m5.md`: +616/−23) ← T1.1 `455a9d3` (`DungeonEncounters.cs` new 111, `DungeonEncounterTests.cs` new 231, `m5.md`: +343/−1) ← Phase 0 `83e2d42` (`docs/design/combat.md` new 226, 1 file +226). Base: M4 sign-off `db9d8d6`. Full hashes: `83e2d4242112cffafd7567155d4288ff075d4afa`, `455a9d3b3c50b02f27a2e1a4274522f4912c82a4`, `fe147d4b26f041b2b4dcdc3fe18842c7f7dc06b0`, `ad162a47e08254aec7dc500b2eeae2667483b297`, `36b15e00006b2dd00fc10bad5cdadcb7c857f965`, `a303bc3d4daa2031721425bc72185f79f802170a`, `73ae210ef77877284cc01c5f1597116169df66a5`.
- **Suite progression (actual, rebased):** 46 (M4 sign-off) → 46 (Phase 0) → **47** (T1.1) → 47 (T1.2 append) → **48** (T1.3) → 48 (T1.4 append) → **49** (T1.5) → 49 (T1.6 append). The plan §2.3 pre-rebase progression (36 → 37 → 37 → 38 → 38 → 39 → 39 → 39) is stale (recorded, plan not edited).
- **§2.4 checklist (`docs/plans/m5.md:116–132`):** **T1.1–T1.6 `[x]`** (each tick rode its card commit); **P0 row still `[ ]`** in the plan (left unticked; outcome recorded here); **T2.1–T5.2 `[ ]`**.
- **Plan metadata convention:** each card's `m5.md | 2 +-` is its tick alone; no header edit; this handoff touches no plan file.

## What phase 1 shipped (per card)

### T1.1 `455a9d3` — `DungeonEncounters` (suite 46 → 47)
- `src/LlmRpg.Core/Dungeons/DungeonEncounters.cs` (new, 111 lines, namespace `LlmRpg.Core.Dungeons`; pure/deterministic): `IntervalMin = 4`, `RollInterval(campaignSeed, dungeon)`, `DrawParty(rng, dungeon)`, `BattleSeed(campaignSeed, dungeon, triggerStep)` per the §5 sketch; inclusive `[4, EncounterRate]`; band `Math.Clamp(Level / 10, 0, 2)` copies `DungeonGenerator.cs:1094`; D3/D5 Mix recipes; XML docs.
- `tests/LlmRpg.Core.Tests/DungeonEncounterTests.cs` (new, 231 lines — **47th suite**, reflection-discovered): 6 methods — `RollIntervalStaysInRangeAndIsDeterministic`, `RollIntervalIsConstantAtOrBelowIntervalMin`, `DrawPartyMatchesBandAndSizeRange`, `DrawPartyIsDeterministic`, `BattleSeedIsDeterministicAndDistinctPerStep`, `GuardsRejectNullArguments`.

### T1.2 `fe147d4` — encounter state + runner counter + scene toast arm (suite holds 47)
- `src/LlmRpg.Core/Models/DungeonStateModels.cs`: `DungeonState` gains trailing optional `EncounterInterval` (`encounter_interval`) / `StepsSinceEncounter` (`steps_since_encounter`), default 0; `Spawn` unchanged (both 0); old JSON without keys deserializes to 0.
- `src/LlmRpg.Core/Dungeons/DungeonRunner.cs`: `TileEventKind.RandomEncounter` appended; `public void RollEncounters(long campaignSeed)` (sets interval + resets counter); shared Move/MoveBackward success path increments counter BEFORE the tile hook (only `Moved`; blocked moves never count; stairs/teleport count once via `with`), fires + resets AFTER the hook when `StepsSinceEncounter >= EncounterInterval` (`"random encounter after {interval} steps — from around the corner"`); interval 0 never counts/fires; promotions `public string ResolveMonsterPartyId(int x, int y)` and `public FlagPlacement? FindFlagPlacement(int floor, int x, int y, string purpose)`.
- `src/LlmRpg.Game/Scenes/DungeonWalkScene.cs`: `RandomEncounter` merged into the existing `Color.Red` family arm (MonsterMarker / SimulatedVictory / RandomEncounter); `DrainToasts` unchanged (already generic toast row; only FloorChanged/Teleported set the save flag).
- `DungeonEncounterTests.cs` appended (+490): `EncounterFieldsRoundTripAndLegacyDocumentsDefaultToZero`, `RollEncountersArmsDeterministicallyAndResetsCounter`, `StepCounterCountsSuccessfulMovesAndFiresAtInterval`, `StairsAndTeleportStepsCountExactlyOnce`, `IntervalZeroNeverCountsOrFires`, `PromotedHelpersResolvePartyAndFlagPlacements` (12 methods total in the suite).

### T1.3 `ad162a4` — `BattleSession` + `CombatEngine` visibility refactor (suite 47 → 48)
- `src/LlmRpg.Core/Combat/CombatEngine.cs` (visibility-only, +9/−9): exactly nine helpers `private static` → `internal static` — `InitiativeOrder`, `ResolveEnemyTarget`, `PartyTargetIndex`, `ResolveAttack`, `ResolveGuard`, `ResolveFlee`, `AnyLiving`, `LivingSnapshot`, `AverageLivingAgi`; `Simulate` loop/draw order/DamageModel untouched.
- `src/LlmRpg.Core/Combat/BattleSession.cs` (new, 341 lines): `BattleSession(BattleRequest)`, `CurrentActor`, `AwaitingPlayerInput`, `Outcome`, `Round`, `FinalState`, `DrainNewEntries()`, `Submit(BattleAction)`; mirrors `Simulate` setup (working copies, one `SeededRng(request.Seed)`, guard state, log); round-level `InitiativeOrder`; dead-skip; constructor auto-advances leading enemy actors to first player pause/end; enemy auto-resolution; end conditions immediate (Fled → Victory → Defeat); degenerate rules match `Simulate` verbatim; Attack/Guard/Flee only (Phase 2 adds Skill/Spell).
- `tests/LlmRpg.Core.Tests/BattleSessionTests.cs` (new, 837 lines — **48th suite**): 9 tests — `AllAttackSessionMatchesSimulate`, `GuardHalvesAndGrantsTpLikeEngine`, `SuccessfulFleeEndsFled`, `DeadActorsNeverAct`, `EndConditionsFireImmediately`, `DegenerateInputsMatchSimulate`, `DeterminismAndDrainSemantics`, `EnemyTurnsAutoResolveToFirstPlayerInput`, `NullAndStateGuardsThrow`.

### T1.4 `36b15e0` — `CombatFlow.ResolveOutcome` extraction (suite holds 48)
- `src/LlmRpg.Core/Combat/CombatFlow.cs` (+85/−11): `public static CombatFlowResult ResolveOutcome(SaveRepository repo, string campaignId, string themeId, int dungeonLevel, BattleResult result, long battleSeed)` — victory/defeat/fled branches + FinalState Hp/Tp overlay + atomic party/inventory writes extracted VERBATIM from `RunBattle`; victory = `CombatRewards.ForVictory` off fresh `SeededRng(battleSeed)` + equal split + `Progression.GrantExp` + `InventoryOps.ApplyRewards`; defeat = `TpkPenaltyGold` + `SpendGold` (dead persists Hp 0); fled = no inventory change; `RunBattle` delegates `return ResolveOutcome(...)` (unchanged behavior); XML notes the M5 interactive consumer + D12 retune point.
- `CombatFlowTests.cs` appended (+329, existing tests unmodified): `ResolveOutcomeVictoryPaysAndPersists`, `ResolveOutcomeDefeatSpendsPenaltyAndPersistsDead`, `ResolveOutcomeFledChangesNothingButPersistsPools`, `ResolveOutcomeDeterminismAndWriteScope`, `ResolveOutcomeGuards`.

### T1.5 `a303bc3` — `DungeonBattleFlow` composition (suite 48 → 49)
- `src/LlmRpg.Core/Combat/DungeonBattleFlow.cs` (new, 247 lines): `DungeonBattlePlan(IReadOnlyList<Combatant> Party, IReadOnlyList<Combatant> Enemies, long BattleSeed, string? SourceTileKey)`; `PrepareTileBattle(repo, campaignId, runner, battleSeed)` (party = persisted ACTIVE roster via `Combatant.FromCharacter`; tile party id via `ResolveMonsterPartyId`; `"boss_"` prefix strip → `BossCatalog` id → `ForBoss` single elite (D6); else `ForParty` with `LevelScaling.RollPartySize(new SeededRng(battleSeed))`; `SourceTileKey = DungeonCells.CellKey(floor, x, y)`); `PrepareRandomBattle(repo, campaignId, runner, drawSeed)` (`DrawParty(new SeededRng(drawSeed), runner.Dungeon)` → `ForParty`; `BattleSeed = drawSeed`; `SourceTileKey = null`); `StartSession(plan)` → `new BattleSession(new BattleRequest(plan.BattleSeed, plan.Party, plan.Enemies))`; theme/level from `runner.Dungeon`.
- `tests/LlmRpg.Core.Tests/DungeonBattleFlowTests.cs` (new, 725 lines — **49th suite**): 7 tests — `TileBattleComposesBandPartyAndScalesWithLevel`, `BossTileComposesSingleElite`, `RandomBattleHonorsDrawPartyAndNullKey`, `PartyIsThePersistedActiveRoster`, `DeterminismOfPlanAndScriptedSession`, `EmptyActivePartyPropagatesDefeat`, `GuardsThrowNamingOffendingIds`.

### T1.6 `73ae210` — `TownTime.AfterDungeonTrip` (suite holds 49)
- `src/LlmRpg.Core/Town/TownTime.cs` (+63/−11): `public static (int Day, TimeOfDay Time) AfterDungeonTrip(int day, TimeOfDay time)` — one phase forward Morning → Afternoon → Evening → Night; Night wraps → `(day + 1, Morning)`; day untouched otherwise; pure/deterministic; constants block gains `DungeonTripPhaseStep = 1` (D8 tunable) + `PhasesPerDay = 4` (`RestDayAdvance = 1` unchanged); invalid `TimeOfDay` casts throw `ArgumentOutOfRangeException`; file header reservation updated; `AfterRest` untouched.
- `TownTimeTests.cs` appended (+83, existing tests unmodified): `AfterDungeonTripAdvancesOnePhase`, `AfterDungeonTripIsPureAndDeterministic`.

## Deviations from the plan (record — ALL kept, none papered over)

- **Phase 0 note:** the doc was written within owner-confirmed D1–D14 defaults (enriches items 1/2/4/6; confirms 3/5/8; defers 7 to M7); no code touched; its header records the actual baseline (`db9d8d6`, 46 suites) beside the stale plan baseline ("starts at 36"); **T2.3 skipped** per D10 recorded in the doc §8 and here. Suite-count rebase: plan 36/37/38/39/40 vs actual 46/47/48/49/50.
- **T1.1 — 4 judgment calls:** (1) `DrawParty` reuses internal `DungeonGenerator.ResolveBand(theme, bandIndex)` for the band lookup (single source of the missing-band `InvalidOperationException`) while writing the `Math.Clamp` formula locally + cross-referencing `DungeonGenerator.cs:1094`; (2) null-argument guards added to all three API methods (`ArgumentNullException.ThrowIfNull`, consistent with `LevelScaling.RollPartySize`; covered by extra test); (3) tests pin the D3/D5 Mix recipes (recipe contract, not magic outputs) with bounds/variation invariants; (4) suite count quoted 47 (rebased).
- **T1.2 — 5 judgment calls:** (1) fire/reset check runs AFTER the tile-event hook (increment stays before the hook per §5; destination tile events land before `RandomEncounter` on a threshold step; state identical either way); (2) `RandomEncounter` merged into the existing `Color.Red` family switch arm rather than a standalone arm; (3) `DrainToasts` needed no code change (documented only); (4) `EncounterInterval`/`StepsSinceEncounter` set directly via `with` in some threshold scenarios to isolate step counting (full rolled-interval path covered in tests 2/3); (5) stale `StepsTaken` doc text updated + XML param docs added on the new public API.
- **T1.3 — 9 judgment calls:** (1) suite count quoted 48 (rebased, not the plan's 38th); (2) `CurrentActor` is `Combatant?` under Nullable; (3) `FinalState` returns a fresh stable-order `[.. _working]` snapshot per access; (4) `DrainNewEntries` mirrors `DrainEvents` literally (snapshot + clear, no auto-clear — verified by incremental vs one-shot equality); (5) constructor auto-advance resolves leading enemy actors (no extra Advance/Begin API); (6) `Submit` rejects invalid calls without consuming the turn; (7) `Round` exposes rounds played == `BattleResult.Rounds` on finish; (8) parity policy = constant Attack naming the first enemy id for both sides (seeded re-pick fallback identical); (9) Phase 2 scope respected (no statuses/skills/spells/items/retuning).
- **T1.4 — 3 judgment calls:** (1) `ResolveOutcome` reads party + inventory itself (needed for branch math); `RunBattle` keeps its party read for combatant construction but drops its direct inventory read (resolution owns it) — a missing `inventory.json` surfaces after `Simulate` instead of before, no writes in either ordering and persisted results identical; (2) `ArgumentNullException` guards for `repo` + `result` added (house `ThrowIfNull` idiom) — pinned by `ResolveOutcomeGuards`; (3) test-file `using LlmRpg.Core.Rng;` added for `SeededRng` in the payout assertion.
- **T1.5 — 5 judgment calls:** (1) `PrepareRandomBattle`'s `DungeonBattlePlan.BattleSeed = drawSeed` (the §5 sketch doesn't name it; caller passes the D5 `DungeonEncounters.BattleSeed`; party draw and session each run on independent fresh `SeededRng` instances seeded from it — documented in `<remarks>`); (2) private `BossPartyPrefix` const in `DungeonBattleFlow` rather than reusing a shared const (none exists; `QuestBinder` builds the literal; outside this card's files); (3) no `RollPartySize` draw on the boss path (D6 one elite; size roll only for non-boss tile parties; pinned by the seed-independence check); (4) scaling assertions avoid `MonsterStats` base constants (relational level 3 → 12 + `ForParty` equality) so the upcoming T2.2 constants retune won't invalidate the suite; (5) extra guard coverage beyond the card's Verify bullets (null args, unknown cell/boss/theme, wrong-theme boss) — no API surface added.
- **T1.6 — 4 judgment calls:** (1) suite count quoted 49 (rebased, not the plan's stale 39); (2) constants block gained two constants (`DungeonTripPhaseStep` tunable + fixed `PhasesPerDay`) using index arithmetic so the D8 re-tune is a single-constant edit; (3) `AfterDungeonTrip` rejects invalid `TimeOfDay` casts with `ArgumentOutOfRangeException` (mirrors `ToJson`); (4) header/class/`AfterRest` XML comments touched for accuracy only — no logic changed in `AfterRest` and no existing test lines altered.
- **Count check:** Phase 0 note + T1.1 4 + T1.2 5 + T1.3 9 + T1.4 3 + T1.5 5 + T1.6 4.

## New API surface (phase 2/3/4 consumers must reference, not re-derive)

```csharp
// Core/Dungeons/DungeonEncounters.cs (T1.1) — namespace LlmRpg.Core.Dungeons; pure:
public const int IntervalMin = 4;
public static int RollInterval(long campaignSeed, DungeonFile dungeon);
public static (string PartyId, int Size) DrawParty(SeededRng rng, DungeonFile dungeon);
public static long BattleSeed(long campaignSeed, DungeonFile dungeon, int triggerStep);

// Core/Models/DungeonStateModels.cs (T1.2) — trailing optional params, default 0:
//   [property: JsonPropertyName("encounter_interval")] int EncounterInterval = 0,
//   [property: JsonPropertyName("steps_since_encounter")] int StepsSinceEncounter = 0
// Core/Dungeons/DungeonRunner.cs (T1.2):
//   enum TileEventKind { …existing…, RandomEncounter }
public void RollEncounters(long campaignSeed);              // interval = RollInterval; counter = 0
public string ResolveMonsterPartyId(int x, int y);          // promoted public
public FlagPlacement? FindFlagPlacement(int floor, int x, int y, string purpose); // promoted public
// Move/MoveBackward success path (Moved only): counter++ BEFORE tile hook when interval > 0;
// AFTER hook: if interval > 0 && counter >= interval -> RandomEncounter + reset to 0.
// Stairs/teleport count once; blocked never counts; interval 0 never counts/fires.

// Core/Combat/BattleSession.cs (T1.3):
public sealed class BattleSession {
    public BattleSession(BattleRequest request);
    public Combatant? CurrentActor { get; }
    public bool AwaitingPlayerInput { get; }
    public BattleOutcome? Outcome { get; }
    public int Round { get; }
    public IReadOnlyList<Combatant> FinalState { get; }
    public IReadOnlyList<BattleLogEntry> DrainNewEntries();
    public void Submit(BattleAction action);
}
// Core/Combat/CombatEngine.cs (T1.3) — nine helpers private static -> internal static:
//   InitiativeOrder, ResolveEnemyTarget, PartyTargetIndex, ResolveAttack, ResolveGuard,
//   ResolveFlee, AnyLiving, LivingSnapshot, AverageLivingAgi (DamageModel already internal).

// Core/Combat/CombatFlow.cs (T1.4):
public static CombatFlowResult ResolveOutcome(SaveRepository repo, string campaignId,
    string themeId, int dungeonLevel, BattleResult result, long battleSeed);
// CombatFlowResult(Outcome, Rewards, GoldPenalty, Party, Inventory); RunBattle delegates
//   `return ResolveOutcome(repo, campaignId, themeId, dungeonLevel, result, battleSeed);`
//   (:184). D12 retune point = victory branch's equal split.

// Core/Combat/DungeonBattleFlow.cs (T1.5):
public sealed record DungeonBattlePlan(IReadOnlyList<Combatant> Party,
    IReadOnlyList<Combatant> Enemies, long BattleSeed, string? SourceTileKey);
public static class DungeonBattleFlow {
    public static DungeonBattlePlan PrepareTileBattle(SaveRepository repo, string campaignId,
        DungeonRunner runner, long battleSeed);
    public static DungeonBattlePlan PrepareRandomBattle(SaveRepository repo, string campaignId,
        DungeonRunner runner, long drawSeed);   // plan.BattleSeed = drawSeed; SourceTileKey = null
    public static BattleSession StartSession(DungeonBattlePlan plan);
}
// boss path: "boss_" prefix stripped -> BossCatalog id -> MonsterStats.ForBoss (single elite, D6);
// non-boss tile size via LevelScaling.RollPartySize(new SeededRng(battleSeed));
// party = persisted Active roster (reserves sit out); theme/level via runner.Dungeon.

// Core/Town/TownTime.cs (T1.6):
private const int DungeonTripPhaseStep = 1;   // D8 tunable
private const int PhasesPerDay = 4;
private const int RestDayAdvance = 1;         // unchanged
public static (int Day, TimeOfDay Time) AfterDungeonTrip(int day, TimeOfDay time);
```

- **Tests pinning what:** `DungeonEncounterTests` (47th; 12 methods) — interval recipe/bounds/determinism, party draw band/size/determinism, battle-seed recipe, null guards, state JSON round-trip/legacy defaults, `RollEncounters`, step counter/fire/reset incl. blocked/stairs/teleport, interval-0 silence, promoted helpers. `BattleSessionTests` (48th; 9 tests) — session == `Simulate` (attack/guard/flee/JSON), dead actors, immediate end conditions, degenerate inputs, deterministic drains, enemy auto-resolve, guards. `CombatFlowTests` (appended 5) — `ResolveOutcome` branches/determinism/write scope/guards. `DungeonBattleFlowTests` (49th; 7 tests) — tile/boss/random composition, active-roster party, determinism + session parity, empty-party defeat, guards. `TownTimeTests` (appended 2) — all four transitions + wrap + day sweep + purity/determinism + invalid cast.

## Phase 2 pickup (T2.1 / T2.2 / T2.3-skip)

- **Card text = `docs/design/combat.md` §11 verbatim** (no plan rewriting needed; read the doc at dispatch).
- **T2.1 — Status effects + skill/spell tables** (13 acceptance criteria in combat.md §11: table consistency 27 rows / `ForClass`; `Combatant` `ClassId`/`Level` projection; action vocabulary `{Attack, Guard, Flee, Skill, Spell}` no Item; validation/errors; physical/magical formulas; targeting/multi-hit/AoE; healing/support/guards; status vocabulary/scope; turn-start/end order + DoT death; Freeze/Stun semantics; application chance/resistance + `StatusesOf`; determinism + session parity; regression). Files per doc §10/§11: `src/LlmRpg.Core/Combat/StatusEffects.cs` (new — vocabulary, durations, constants, helpers, `AbilityDef`/`CombatAbilities` 27-row table/`ForClass`), `Combat/CombatModels.cs` (edit — `Combatant` trailing optional `ClassId`/`Level`, `FromCharacter`), `Combat/CombatEngine.cs` (edit — `BattleActionKind` Skill/Spell, `BattleAction.AbilityId`, status state, turn-start/end hooks, shared ability resolution, `ElementalResistanceCapPercent = 90`, header draw order), `Combat/BattleSession.cs` (edit — Skill/Spell Submit, auto-resolve ticks/skips, `StatusesOf`), tests appended to `CombatEngineTests.cs` and `BattleSessionTests.cs` (no new suite file).
- **T2.2 — Constants retune** (5 acceptance criteria: all existing invariants stay green; `DamageModel` invariants; `MonsterStats` invariants at new bands; `CombatRewards` invariants; determinism). Files: `CombatEngine.cs` `DamageModel` block, `MonsterStats.cs` band/boss/resistance constants + `BossHpBonus`/`BossStatBonus` split lines, `CombatRewards.cs` xp constants; tests appended to `CombatEngineTests.cs` and `MonsterStatsTests.cs`. Constants only.
- **T2.3 — SKIPPED per D10** (affixes deferred to M7; no `Affixes.cs`, no affix hooks). Recorded here and in combat.md §8; phase-2 handoff records the skip too.
- **Suite-count note:** combat.md §10/§11 still says "suite count stays 39; T5.1 stays the 40th" (pre-rebase). Actual: **49 suites at phase-1 handoff**; Phase 2 appends only → **suite holds 49**; **T5.1's `M5AcceptanceTests` will be the 50th suite**. Quote 49, not 39/40.
- **Phase-2-relevant facts from Phase 1:** `DungeonBattleFlowTests` deliberately asserts scaling relationally (no `MonsterStats` base constants) so T2.2 won't break it; `BattleSession` currently supports Attack/Guard/Flee only and its parity tests compare against `CombatEngine.Simulate` byte-for-byte — T2.1 must preserve all-Attack/Guard/Flee parity; `CombatFlow.ResolveOutcome` is untouched by Phase 2 (D12 equal split confirmed); T2.1 must not add an Item action member (D14 Item disabled in M5; no consumables schema).

## Operational conventions + harness facts carried

- **Role fact:** orchestrator performs no actions itself; every action delegated to subagents; subagents NEVER commit; UNKNOWN-WRITER pre-flight (exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift); sequential card dispatch.
- **Window protocol (phases 3–4; none used in phase 1):** Xvfb `:9` only (`xhold.py` hardcoded `Display(':9')`, `xcap.py` `:9`-only guard; every X tool grep-verified for `:9`; **never `:1`** — M4 T3.4's `:1` XTEST incident is the cautionary precedent); `--root /tmp/opencode/m5-<card>` — never `~/.local/share/llm-rpg`; **port 1234 off-limits**; `pkill -x LlmRpg.Game`, never `-f`; `set -o pipefail` in every shell chain; never pass `--noBuild`; settle 8–12 s per launch; game window resolved by name on `:9`; no window by card authors.
- **M5 has NO inference (D1):** no model paths; no `--actions`/`[harness]` gate needed; the canned harness stays untouched for regression. Determinism: one `SeededRng` stream per subsystem, no wall clock / `System.Random` / GUIDs.
- **Gates:** `dotnet build llm-rpg.slnx -c Release` 0 Warning / 0 Error + `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green (`[runner] 49 suite(s), 0 failure(s). OK`). Core has zero NuGet deps; Core tests are console-harness suites auto-discovered by reflection (no `Program.cs` edits); tunables in ONE constants block per file.

## Fixture facts for phase 2+

- **Baseline:** HEAD after this handoff = this handoff's commit; prior tip `73ae210`; **49 suites green**; clean tree; Phase 0 doc `docs/design/combat.md` at `83e2d42`.
- **Default tuning constants locations (T2.2 targets):** `CombatEngine.cs` `internal static class DamageModel` (~`:636`: `CritChancePerCrtPoint = 0.01` pre-retune, `ChanceFloor = 0.05`, `ChanceCeil = 0.95`, `CritChanceCeil = 0.5`, `CritMultiplier = 2.0`, `PhysicalResistanceCapPercent = 90`, `GuardMultiplier = 0.5`, `GuardTpGain = 2`, `MinDamage = 1`); `MonsterStats.cs` band/boss/resistance constants (`BossHpBonus`, `BossStatBonus`, `ElementalResistanceMagnitude`); `CombatRewards.cs` (`XpBase`, `XpPerLevel`, gold/loot/TPK constants).
- **M4 layout carried:** five-file campaign (`campaign.json`, `party.json`, `inventory.json`, `world.json`, `story/arc.json`) + `dungeons/<id>.json` maps + `dungeons/<id>.state.json` runner state + `dialog/<npc_id>.json` (model-persisted turns only). `TownGame.Autosave` writes four files (reminder: the "dungeon exit/defeat" trigger stays DEFERRED to M5's DiveScene — T3.1/T4.2; "quest state change" WIRED at 3 sites).
- **For phases 3/4 pickup:** `LabyrinthScene` still shows the D9 placeholder toast `"Exploration arrives in M5 — meanwhile: --explore {root}"` (`LabyrinthScene.cs:409`; doc at `:71–72/:389`) and its travel list uses `QuestOps.IsTravelable` (D8); `TownState` fields = `CampaignId`, `Meta`, `Party`, `Inventory`, `World`, `Arc`; `TownGame.Autosave()` audit at `TownGame.cs:424–442` still lists "dungeon exit/defeat" DEFERRED; `DungeonWalkScene` is the POC 2 pattern for `DiveScene` (view/minimap/tile glyphs/toasts/blocked-flash/save-on-move/flag union-merge); `DungeonRunner` tile events drive battle triggers (`MonsterMarker` / `RandomEncounter`), `SimulateVictory` clears the cell + fires the monster flag.

## Checklist status (§2.4) / next step

- `docs/plans/m5.md` §2.4: **T1.1–T1.6 `[x]`**; P0 row still `[ ]` (outcome recorded above); **T2.1–T5.2 `[ ]`**.
- **Phase 0 gate CLOSED** (`docs/design/combat.md` landed `83e2d42`; D1–D14 confirmed with defaults; T2.3 SKIPPED per D10).
- **Next: Phase 2 — T2.1 (StatusEffects + skill/spell tables; 13 criteria) → T2.2 (constants retune; 5 criteria) → T2.3 SKIPPED.** Re-verify baseline first (`git log --oneline -5`, clean tree, build 0W/0E, 49 suites green), read `docs/design/combat.md` + this handoff, append-only tests (suite holds 49), then write `docs/handoffs/m5-phase-2-handoff.md` after the phase-2 commit. Phase 3 (T3.1 DiveScene) follows once Phase 2 lands.
