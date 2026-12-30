# M5 handoff — Phase 2 complete (combat mechanics per combat.md: StatusEffects + 27-row skill/spell table + magic axis + BattleSession abilities; constants retune; T2.3 SKIPPED per D10; 49 suites; Phase 3 next)

**Date:** 2026-12-24 · **Handed off after:** Phase 2 (T2.1, T2.2; **T2.3 SKIPPED per D10**) · **Commit:** `c2f2d95`
**Milestone status:** Phase 0 gate CLOSED (`docs/design/combat.md`, `83e2d42`). Phase 1 COMPLETE (`2c945a6`). **Phase 2 COMPLETE** — T2.1 (`46ab3ce`) + T2.2 (`699aa55`) shipped per `docs/design/combat.md` §2–§5/§7; **T2.3 SKIPPED per D10** (recorded `c2f2d95`; affix engine side deferred to M7). **Phase 3 is the next phase** (T3.1 DiveScene + Labyrinth descend wiring + exit/autosave/clock flows).
**Plan:** `docs/plans/m5.md` (§2.1 rule 4, §2.2, §2.3 execution order, §2.4 checklist — T1.1–T2.3 `[x]` / T3.1–T5.2 `[ ]`, §4 D1–D14, §5 API sketch, §6 Phase 2 cards T2.1–T2.3 + Phase 3 card T3.1, §7 deferred, Appendix A.1 §20 M5 row). This doc closes the phase-2 checkpoint chain; per the M4/M5 convention it commits on its own right (plan rule 4) and touches NO plan file.
**Sources:** `docs/handoffs/m5-phase-1-handoff.md` + `docs/handoffs/m4-phase-5-handoff.md` (predecessor format/structure mirrored); `docs/plans/m5.md`; `docs/design/combat.md` (Phase 0 pass, authoritative; the acceptance list is the card text verbatim); the three commit bodies `46ab3ce` (T2.1), `699aa55` (T2.2), `c2f2d95` (T2.3 skip record) — verbatim deviation/gate authority; the shipped tree at `c2f2d95` (file:line/API verified 2026-12-24).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performs NO actions itself — every action (builds, gates, probes, smokes, key injection, captures, process kills, file edits, commits, doc writes) is delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. The role fact must be CARRIED INTO EVERY PHASE/MILESTONE HANDOFF.

**Phase 2 ran FULLY DELEGATED** — both cards (T2.1, T2.2), their gates/tests, the plan ticks, the commits, the T2.3 skip record and this handoff were subagent/orchestrator work. No inline orchestrator action in phase 2.

**Delegation conventions carried:** subagents NEVER commit; commits are delegated with an UNKNOWN-WRITER pre-flight — exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift. Sequential card dispatch (shared touch points: `CombatEngine.cs`, `BattleSession.cs`). M5 has NO inference path (D1). Phases 1–2 are fully headless; phases 3–4 add window runs delegated to an action subagent (observation-only, Xvfb `:9`, `--root /tmp/opencode/m5-<card>`, never `~/.local/share/llm-rpg`, never `:1`, never port 1234). Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-24. **HEAD:** `c2f2d95` (`docs(m5): phase 2 — T2.3 SKIPPED per D10 (affix engine side deferred to M7; checklist line marked, skip recorded)`). Working tree CLEAN at `c2f2d95` before this handoff doc.
- **Build:** `dotnet build llm-rpg.slnx -c Release` green (**0 Warning / 0 Error**); **tests green — `[runner] 49 suite(s), 0 failure(s). OK`** (re-verified at `c2f2d95`).
- **Inference:** M5 has NO inference path (D1) — no harness change.
- **Commit chain (newest first):** T2.3 skip record `c2f2d95` (`m5.md` tick: 1 file, +1/−1) ← T2.2 `699aa55` (`CombatEngine.cs` 8+/2−, `MonsterStats.cs` 28+/18−, `CombatRewards.cs` 9+/6−, `CombatEngineTests.cs` +195, `MonsterStatsTests.cs` +73, `m5.md` tick: 6 files, +314/−27) ← T2.1 `46ab3ce` (`StatusEffects.cs` new 358, `CombatModels.cs` +19/−10, `CombatEngine.cs` +800/−75, `BattleSession.cs` +168/−85, `CombatEngineTests.cs` +1726, `BattleSessionTests.cs` +461, `m5.md` tick: 7 files, +3533/−171) ← Phase 1 handoff `2c945a6` ← T1.6 `73ae210`. Full hashes: `2c945a662375d83ef8a6643e2c4aba66a9904874`, `46ab3ce8eb7e58912ec5fc470e02ad45311550d7`, `699aa554e1d6a15945a781838cac4ad823dffd5b`, `c2f2d956ff009ab58901d0ab4a7c4b8fd00377c4`.
- **Suite progression (actual, rebased):** 49 (phase-1 handoff/checkpoint) → **49** (T2.1 appends only) → **49** (T2.2 appends only) → **49** (T2.3 skip record — no code/tests). Every phase-2 card was append-only; **T5.1's `M5AcceptanceTests` will be the 50th suite**. The plan/doc pre-rebase count ("39"; "T5.1 stays the 40th") is stale (recorded, plan not edited).
- **§2.4 checklist (`docs/plans/m5.md:118–132`):** **T1.1–T2.3 `[x]`**; **P0 row still `[ ]`** in the plan (outcome recorded in the phase-1 handoff); **T3.1–T5.2 `[ ]`**.
- **Plan metadata convention:** each card's `m5.md | 2 +-` is its tick alone (T2.3's tick records the skip-disposition); no header edit; this handoff touches no plan file.

## What phase 2 shipped (per card)

### T2.1 `46ab3ce` — StatusEffects + skill/spell tables per `docs/design/combat.md` (suite holds 49)

- **Files (6 + plan tick):** `src/LlmRpg.Core/Combat/StatusEffects.cs` (new, 358 lines, namespace `LlmRpg.Core.Combat`); `Combat/CombatModels.cs` (+19/−10); `Combat/CombatEngine.cs` (+800/−75); `Combat/BattleSession.cs` (+168/−85); `tests/LlmRpg.Core.Tests/CombatEngineTests.cs` (+1726); `tests/LlmRpg.Core.Tests/BattleSessionTests.cs` (+461). `CombatFlow`/`MonsterStats`/`CombatRewards`/`Character`/`Progression`/saves/UI/`DungeonBattleFlow`/`DungeonEncounters`/`DungeonRunner` untouched (T2.2 is the constants retune).
- **Status vocabulary/durations/constants:** `StatusEffectKind { Stun, Freeze, Burn, Poison, Curse }`; `ActiveStatus(StatusEffectKind Kind, int RemainingTurns)`; `StunDuration = 1`, `FreezeDuration = 1`, `BurnDuration = 3`, `PoisonDuration = 4`, `CurseDuration = 3`, `BurnTickPercent = 5`, `PoisonTickPercent = 4`, `CurseStatMultiplier = 0.75`, `StatusResistCapPercent = 90`; helpers `Duration`, `TickDamage`, `ApplicationChance`, `CurseModifier`, `ResistAxis`. Engine-internal per-index `List<ActiveStatus>[]` (never on `Combatant`, never persisted; cleared on death + at battle end).
- **Resolution order:** turn start → guard clears → Burn tick (5% MaxHp, min 1, duration −1, `Status` log) → Poison tick (4%, min 1, duration −1, `Status` log) → tick death clears statuses + returns `Died` with an immediate Victory/Defeat check (no action/end-turn) → Freeze skip (duration −1, log) else Stun skip (duration −1, log) → action → end of turn (living only, acted or skipped): Curse duration −1, remove statuses at 0. Freeze zeros target Eva in hit rolls and is checked before Stun. Skipped actors consume no RNG/policy/target draw.
- **Magic axis + element mitigation:** spells `max(MinDamage, effMDef × power% − target effMDef)`; physical skills `max(MinDamage, effAtk × power% − target effDef)`; `Attack` = power 100%. Physical mitigation = Slash/Blunt/Pierce average (cap 90); spells with element fire/ice/volt/holy/dark mitigate by the matching resistance axis (cap `ElementalResistanceCapPercent = 90`); element null (arcane) unmitigated. Heal = `max(1, round(effMDef × power%, AwayFromZero))` capped at MaxHp, no RNG; heals living allies only. Curse scales Atk/Def/MDef ×0.75 rounded away from zero. Crit formula extended with `bonusPoints` (+25 pts, capped at `CritChanceCeil`); `CritChancePerCrtPoint` left at 0.01 for T2.2.
- **Ability table:** 27-row `CombatAbilities.All` exact to combat.md §5 (arcane rows `Element = null`; names/Ids/MinLevel/TpCost equal `ClassTree.SkillDefs`); `ForClass(classId, level)` returns class skills with `MinLevel <= level` in `ClassDef.Skills` order (unknown class → `KeyNotFoundException`); `Find(id)`. Action model: `BattleActionKind { Attack, Guard, Flee, Skill, Spell }` (no Item — D14); `BattleAction(Kind, TargetId, string? AbilityId = null)`; `Combatant(..., string? ClassId = null, int Level = 0)` with `FromCharacter` populating both (monsters/bosses null/0).
- **Validation/TP/targeting/logging:** null/unknown id → `ArgumentException` naming id; kind mismatch → `ArgumentException`; not in actor's class or below MinLevel → `ArgumentException`; `Tp < TpCost` → `InvalidOperationException` naming actor + cost; `TpCost` deducted before effects; failed `Submit` leaves turn/TP/RNG untouched. Guard (+2 capped) remains the only in-battle TP gain; no passive regen; enemies always Attack. Enemy fallback seeded `rng.Pick`; ally fallback actor itself no RNG; Self/AoE snapshot living targets at action start in input order; multi-hit sequential, stops when target falls; statuses apply non-stackingly (`max(current, duration)`) after damage/heal only while alive, drawing `rng.Chance` for every pair even at 0 or 1. Logs `Skill`/`Spell` with the §5 formats/tokens (`MISS`, `{n} damage`, `CRITICAL!`, `+{n} HP`, status names / `resisted`, `guarded`, `cleansed`); ticks/skips log `Status`.
- **BattleSession:** accepts Skill/Spell via `Submit`; shares `ResolveAbility`/`ResolveTurnStart`/`ResolveTurnEnd`/`EndCondition`; auto-resolves ticks + skipped turns (player/enemy) + enemy turns without pausing; adds `StatusesOf(id)` in enum order (empty for dead/battle end; unknown id → `ArgumentException` naming it). Draw order documented in the `CombatEngine.cs` header (initiative unchanged → target fallback re-pick → per target: hit → crit on hit → damage → statuses in list order; heals/guards/cleanse/ticks/skips consume no RNG). Pre-existing Attack/Guard/Flee battles remain byte-identical.
- **13 acceptance criteria → tests:** AbilityTableMatchesClassTree; CombatantProjectionCarriesClassAndLevel; ActionVocabularyIsExactAndLegacyCompatible; AbilityValidationErrorsAreSpecific + SessionValidationLeavesTurnIntactAndTpDeducts; PhysicalAndMagicalDamageFormulas; TargetingMultiHitAoeAndFallbacks; HealingSupportGuardsAndCleanse; StatusVocabularyDurationsAndNonStacking; TurnOrderDotDeathAndCurseExpiry + SessionTicksAndSkippedTurnsAutoResolve; FreezeAndStunSemantics; StatusApplicationChanceResistanceAndLogs + StatusesOfOrdersDurationsDeadAndUnknown; SkillSpellSessionMatchesSimulate + AbilityDeterminismAndFixedDrawOrder; regression = full 49-suite run green, build 0 warnings, existing assertions unmodified.

### T2.2 `699aa55` — Constants retune per `docs/design/combat.md` §7 (suite holds 49)

- **Files (5 + plan tick):** `src/LlmRpg.Core/Combat/CombatEngine.cs` (8+/2−, `DamageModel` consts + rationale comments); `MonsterStats.cs` (28+/18−, bands / boss split / resistance magnitude); `CombatRewards.cs` (9+/6−, xp constants); `tests/LlmRpg.Core.Tests/CombatEngineTests.cs` (+195 append); `MonsterStatsTests.cs` (+73 append). Constants ONLY; no formula/signature/behavior change.
- **Constants before → after:**

| Constant | Before | After |
|---|---|---|
| `DamageModel.CritChancePerCrtPoint` | 0.01 | **0.005** |
| `MonsterStats` Band0 Hp/Atk/Def/MDef/Hit/Eva/Crt/Agi | 12/4/2/1/55/5/2/4 | **22/9/3/2/60/5/3/5** |
| `MonsterStats` Band1 (same order) | 20/7/4/2/60/8/3/6 | **46/16/7/4/65/8/5/7** |
| `MonsterStats` Band2 (same order) | 32/11/7/3/65/10/4/8 | **78/23/12/6/70/11/7/9** |
| `BossHpBonus` (new, Hp only) | shared ×2.0 | **3.0** |
| `BossStatBonus` (Atk/Def) | 2.0 | **1.4** |
| `ElementalResistanceMagnitude` | 2 | **10** |
| `CombatRewards.XpBase` / `XpPerLevel` | 8 / 4 | **12 / 12** |

- **Unchanged (verified untouched):** `ChanceFloor` 0.05, `ChanceCeil` 0.95, `CritChanceCeil` 0.5, `CritMultiplier` 2.0, `PhysicalResistanceCapPercent` 90, `ElementalResistanceCapPercent` 90, `GuardMultiplier` 0.5, `GuardTpGain` 2, `MinDamage` 1, `GoldBaseMin` 10, `GoldBaseMaxExclusive` 41, `ItemCountMaxExclusive` 3, `ItemStackQty` 1, `TpkGoldDivisor` 10, `StatusEffects`/`Progression`/`LevelScaling` blocks. `ForBoss` uses `Scaled(Band2.Hp, level, BossHpBonus)` and `Scaled(Band2.Atk/Def, level, BossStatBonus)`.
- **Tests (appends only — ZERO existing assertions modified; no existing test pinned pre-retune constants; `DungeonBattleFlowTests` relational scaling survived by design):** `CombatEngineTests.DamageModelInvariantsHold` (CritChance(0)==0; strict monotonic scan 1..500 until `CritChanceCeil`; CritChance(500)==ceil; ClampChance bounds; guarded ×2 == unguarded even scripted hit; MinDamage floor on a fully mitigated hit) and `CombatRewardsInvariantsAtRetunedXpCurve` (xp positive + strictly increasing 1..100, Xp(100) > Xp(30) > Xp(3); gold positive; loot count 0–2 from theme pool; fixed draw order verified by stream position 2 + items.Count draws; same seed → equal triple); `MonsterStatsTests.BandOrderingHoldsAtRetunedLevels` (strict band0 < band1 < band2 at levels 3/15/30) and `AllThemesPartiesAndBossesResolve` (3 themes × 9 parties, 9 bosses, deterministic equality). Existing `ForPartyStatsGrowWithDungeonLevel` / `BossStatsOutclassABand0Member` / `ForPartyResistancesFollowTheElementalHook` / `TpkPenaltyGoldLosesTenPercent` stay green.
- **5 acceptance criteria mapping:** (1) all existing invariant tests stay green unchanged (listed above incl. `CombatFlowTests`/`BattleSessionTests`/`M1AcceptanceTests`); (2) `DamageModelInvariantsHold`; (3) the two appended `MonsterStatsTests`; (4) `CombatRewardsInvariantsAtRetunedXpCurve`; (5) determinism + full 49-suite green.

### T2.3 `c2f2d95` — Affix engine side §15.9: **SKIPPED per D10** (no code/tests/suite change)

- **Record:** the owner's Phase 0 decision (2026-12-24) confirmed all plan defaults including **D10 — affixes DEFERRED TO M7**; `docs/design/combat.md` §8 records the deferral ("M7 T4.4 takes the full system: the 12-affix table, seeded roll (campaign seed + spawn index), theme weighting, stat/resistance/behavior effects, bonus loot, and presentation"). M5 ships no `Combat/Affixes.cs` and no affix hooks in `CombatRewards`, `MonsterStats` or `DungeonBattleFlow`.
- **Checklist line marked `[x]`** (dispositioned — skipped, not pending) in `docs/plans/m5.md` §2.4 (1 file, 1 line); the skip recorded in the commit body, combat.md §8, and here. No code, no tests, suite holds 49. M7's plan takes the full affix system.

## Deviations from the plan (record — ALL kept, none papered over)

- **Suite-count rebase (recorded fact):** combat.md §10/§11 and m5.md §2.3 quote the pre-rebase "39 suites / T5.1 is the 40th"; actual = **49 suites at phase-2 start**, appends only → **49** at phase-2 end; **T5.1 will be the 50th**. Doc/plan not edited.
- **T2.1 — 6 deviations:** (1) suite count 49 per the phase-1 handoff rebase (appends only); (2) **test-only reflection bridge** in `CombatEngineTests` for pre-states unreachable through M5's public battle surface (guarded ability damage; bless cleansing a statused ally / cursed-caster heal; Freeze — no ability in the 27-row table applies it; skipped-player turn start): production API unchanged; the bridge calls the actual internal helpers (`ResolveAbility`, `ResolveAttack`, `ResolveTurnStart`, `ResolveTurnEnd`, `EndCondition`, `ApplyStatus`, `ApplyAbilityStatuses`); (3) arcane element = `null` matching §2/criterion 5; (4) log token joining: space-separated result tokens per target (multi-hit adds one token per hit); multi-target uses the documented `": {name} {result}; {name} {result}"` form; `SelfGuard` appends `"guarded"` to the target result line and applies unconditionally after the action (incl. on MISS) since §5 defines SelfGuard as actor guard-state without an on-hit condition; (5) extra public helpers beyond the doc's named list: `StatusEffects.Duration`, `CombatAbilities.Find`; internal `ResolveAttack` gained a `statuses`-array parameter; added internal helpers `NewStatusState`, `ClearStatuses`, `ApplyStatus`, `ResolveTurnStart`, `ResolveTurnEnd`, `EndCondition`, `ResolveAbility` shared by `Simulate` and `BattleSession`; (6) no existing test assertions modified; no T2.2 constants retuned (`CritChancePerCrtPoint` stays 0.01; `MonsterStats`/`CombatRewards` untouched).
- **T2.2 — 4 judgment calls:** (1) pass case-2 via **reflection** (`DamageModel` is internal without `InternalsVisibleTo`; tests access `CritChance`/`ClampChance`/constants via `GetNestedType("DamageModel", NonPublic)` rather than widening visibility — constants-only constraint); (2) `CombatRewards` draw-order check verifies consumed draw count + triple equality rather than re-deriving gold/item picks from private constants (invariant-based); (3) new tests appended only (`Run()` calls added; no new suite file — suite stays 49); (4) header/constant comments updated with the §7 rationale in the three source files (no behavior change). No `CombatRewardsTests.cs` exists — reward invariants appended to `CombatEngineTests.cs`.
- **T2.3 — skip note:** card contingent on D10; owner decision deferred affixes to M7; `m5.md` §2.4 T2.3 ticked `[x]` (dispositioned); no code/tests/suite change.
- **Count check:** T2.1 6 + T2.2 4 + T2.3 skip note.

## New API surface (phase 3/4/5 consumers must reference, not re-derive)

```csharp
// Core/Combat/StatusEffects.cs (T2.1) — namespace LlmRpg.Core.Combat:
public enum StatusEffectKind { Stun, Freeze, Burn, Poison, Curse }
public record ActiveStatus(StatusEffectKind Kind, int RemainingTurns);
public static class StatusEffects {
    public const int StunDuration = 1, FreezeDuration = 1, BurnDuration = 3,
        PoisonDuration = 4, CurseDuration = 3;
    public const int BurnTickPercent = 5, PoisonTickPercent = 4;
    public const double CurseStatMultiplier = 0.75;
    public const int StatusResistCapPercent = 90;
    public static int Duration(StatusEffectKind kind);
    public static int TickDamage(int maxHp, StatusEffectKind kind);
    public static double ApplicationChance(double baseChance, int axisResist);
    public static int CurseModifier(int stat);
    public static int ResistAxis(StatusEffectKind kind, CharacterResistances resistances);
}
public enum AbilityKind { Skill, Spell }
public enum AbilityTarget { Enemy, Ally, Self, AllEnemies, AllAllies }
public enum AbilityEffect { Damage, Heal, Support }
public record StatusApplication(StatusEffectKind Kind, double BaseChance);
public record AbilityDef(string Id, string Name, AbilityKind Kind, int MinLevel, int TpCost,
    AbilityTarget Target, AbilityEffect Effect, int PowerPercent, string? Element,
    int Hits = 1, int CritBonusPoints = 0, IReadOnlyList<StatusApplication>? Statuses = null,
    bool GrantGuard = false, bool SelfGuard = false, bool Cleanse = false);
public static class CombatAbilities {
    public static IReadOnlyList<AbilityDef> All { get; }       // 27 rows, combat.md §5 order
    public static AbilityDef? Find(string? id);                 // null-safe lookup
    public static IReadOnlyList<AbilityDef> ForClass(string classId, int level); // ClassDef.Skills order; unknown → KeyNotFoundException
}

// Core/Combat/CombatModels.cs (T2.1):
public record Combatant( ..., CharacterResistances Resistances,
    string? ClassId = null, int Level = 0);   // FromCharacter sets ClassId = c.ClassId, Level = c.Level; monsters null/0

// Core/Combat/CombatEngine.cs (T2.1):
public enum BattleActionKind { Attack, Guard, Flee, Skill, Spell }   // no Item (D14)
public record BattleAction(BattleActionKind Kind, string? TargetId, string? AbilityId = null);
// internal helpers shared by Simulate + BattleSession:
//   NewStatusState(int count), ClearStatuses(List<ActiveStatus>[]), ApplyStatus(List<ActiveStatus>, StatusEffectKind, int duration),
//   ResolveTurnStart(working, guarding, statuses, log, round, index) -> TurnStartOutcome { Act, Skipped, Died },
//   ResolveTurnEnd(working, statuses, index), EndCondition(working, partyCount, enemyCount, fled),
//   ResolveAttack(rng, working, guarding, statuses, log, round, actorIndex, targetIndex),
//   ResolveAbility(rng, working, guarding, statuses, log, round, actorIndex, partyCount, action),
//   ResolveGuard, ResolveFlee, ResolveEnemyTarget, PartyTargetIndex, InitiativeOrder, AnyLiving, LivingSnapshot, AverageLivingAgi.
// DamageModel (internal, T2.2 retuned): CritChance(crt, bonusPoints = 0),
//   RawPhysicalDamage(attacker, target, powerPercent = 100, attackerCursed = false, targetCursed = false),
//   RawMagicalDamage(attacker, target, powerPercent, attackerCursed = false, targetCursed = false),
//   HealAmount(caster, powerPercent, casterCursed = false),
//   MitigationFactor(resistances), ElementalMitigationFactor(resistances, element),
//   FinalDamage(damage), ClampChance(chance).
// Retuned constants (T2.2): CritChancePerCrtPoint 0.005; ElementalResistanceCapPercent 90;
//   MonsterStats bands 22/9/3/2/60/5/3/5 → 46/16/7/4/65/8/5/7 → 78/23/12/6/70/11/7/9;
//   BossHpBonus 3.0, BossStatBonus 1.4, ElementalResistanceMagnitude 10; CombatRewards XpBase 12, XpPerLevel 12.

// Core/Combat/BattleSession.cs (T2.1 additions on top of T1.3):
public void Submit(BattleAction action);   // now Attack / Guard / Flee / Skill / Spell
public IReadOnlyList<ActiveStatus> StatusesOf(string combatantId);  // enum order; [] for dead/ended; unknown → ArgumentException
// Auto-resolves status ticks + skipped turns (player/enemy) + enemy turns; pauses only for a living non-skipped player actor.
```

- **Tests pinning what:** `CombatEngineTests` (32 tests; T2.1 appended 12 — table/class parity, combatant projection, action vocabulary, validation errors, physical/magical formulas, targeting/multi-hit/AoE/fallbacks, healing/support/guards/cleanse, status vocabulary/durations/non-stacking, turn order/DoT death/Curse expiry, Freeze/Stun, application chance/resists/logs, determinism/fixed draw order; T2.2 appended 2 — `DamageModelInvariantsHold`, `CombatRewardsInvariantsAtRetunedXpCurve`). `BattleSessionTests` (13 tests; T2.1 appended 4 — `SkillSpellSessionMatchesSimulate`, `StatusesOfOrdersDurationsDeadAndUnknown`, `SessionTicksAndSkippedTurnsAutoResolve`, `SessionValidationLeavesTurnIntactAndTpDeducts`). `MonsterStatsTests` (14 tests; T2.2 appended 2 — `BandOrderingHoldsAtRetunedLevels`, `AllThemesPartiesAndBossesResolve`). `DungeonBattleFlowTests` scaling assertions are relational (survived the retune by design).
- **Boss/TP/enemy-AI facts:** `ForBoss` = ONE `IsBoss` band-2 elite × level multiplier × `BossHpBonus` (Hp) / `BossStatBonus` (Atk/Def); monsters `Tp = MaxTp = 0`; enemies attack-only, never abilities/statuses. `CombatFlow.ResolveOutcome` untouched by Phase 2 (D12 equal split; `CombatFlow` is the retune point later).

## Phase 3 pickup (T3.1 — DiveScene + Labyrinth descend wiring + exit/autosave/clock flows)

- **Card (`docs/plans/m5.md` §6 T3.1 + §5 API sketch):** `DiveScene : ITownScene` with `DiveScene(TownGame host, string dungeonId)`. Files: `src/LlmRpg.Game/Scenes/DiveScene.cs` (new), `src/LlmRpg.Game/Scenes/LabyrinthScene.cs` (edit — Enter → dive push; unavoidable routing edit), `src/LlmRpg.Game/TownGame.cs` (edit — the autosave-trigger audit comment). Game-only changes → **suite holds 49** (no Core changes expected).
- **Requirements:** ctor loads the campaign files + `DungeonRunner.Load` BEFORE the window opens (POC 2 pattern — loud named-field `InvalidOperationException` guards, `LabyrinthScene` precedent); `runner.RollEncounters(campaignSeed)` on entry (D3 — resume keeps the persisted counter); TownState resync on entry/resume (party/inventory/world from the repo — M2 push/pop precedent). Walk view + minimap mirroring `DungeonWalkScene`'s rendering contract (first-person grid view, tinted-quad placeholders + LegendOrder palette, fog-of-war visited-only minimap, tile-event toasts via `DrainEvents`, blocked-move flash, key edge-detection + POC 2 control set walk/turn/back, gamepad parity). HUD status line: floor/position/facing + steps + encounter counter state (§12.8 visible). Save on every successful move (POC 2 `SaveDungeonState` precedent — explicit action, never per frame) + union-merge fired flags into `world.json` (D9/D12: existing flags keep order, new append in `State.Flags` order, idempotent). Exit flow (Esc edge-detected, scene owns it): `runner.Save` + merge + `TownTime.AfterDungeonTrip` applied to `TownState.Meta` (D8) + `host.Autosave()` → pop; no exit-confirmation dialog (M2 precedent — document the choice). Tile events render as POC 2 (`MonsterMarker` → marker toast — battles wire in T4.2). `LabyrinthScene`: Enter on a row pushes `DiveScene(host, rowDungeonId)` — the D9 toast + its born-mid-flow gate logic retire (menu keeps Up/Down/Esc; town Enter path unchanged). `TownGame.Autosave` audit: "dungeon exit/defeat" moves DEFERRED → WIRED (T4.2 wires the defeat half).
- **What to read at dispatch:**
  - `src/LlmRpg.Game/Scenes/DungeonWalkScene.cs` (1379 L — the POC 2 pattern): `SaveDungeonState` :553–570 (`runner.Save` + union-merge into `world.json`), `DrainToasts` :517–541 (toast queue, max 3; saves on `FloorChanged`/`Teleported` only), `ReturnToList` :480 (save on mode exit), `UpdateWalkMode` :408 (facing-relative Up/W forward `Move`, Down/S `MoveBackward`, Left/A `TurnLeft`, Right/D `TurnRight`, gamepad parity; debug K `TryUnlockDoor` / V `SimulateVictory` at :452/:463). **Note:** the shipped POC 2 scene saves on exit + floor change, NOT per move (T3.5 pin 3) — T3.1's card explicitly mandates save-on-every-successful-move for `DiveScene` (reconcile in the card, not a Core change).
  - `src/LlmRpg.Game/Scenes/LabyrinthScene.cs`: D8 travelable list via `QuestOps.IsTravelable` (:224–238 ctor rows, `BuildTravelableList` :345–359; row format `"{name} — {theme} · {floors} floors · Lv {level}"`); D9 placeholder toast `"Exploration arrives in M5 — meanwhile: --explore {root}"` at **:409** in `OnDungeonActivated` (:402–410; born-mid-flow `_acceptActivations` gate); header doc :70–73. **Pointer:** the ctor keeps only `_rows` (display `MenuRow`s) and discards the `travelable` list — Enter wiring needs the row→dungeon-id mapping stored beside the rows.
  - `src/LlmRpg.Game/TownGame.cs`: `TownState` fields `CampaignId`, `Meta`, `Party`, `Inventory`, `World`, `Arc` (:96–143); `PushScene` :383 / `PopScene` :401 (touch top-scene only: DiveScene's Esc = save+merge+clock+Autosave → pop); `Autosave()` :444–462 writes four files (campaign/party/inventory/world; Arc deliberately not guarded/written); trigger audit :424–442 — WIRED: shop transaction, inn rest, campaign-exit (TownScene Esc + host guards), quest state change (CastleScene, TavernScene, DialogScene); additive: inn eat, tavern drink, cathedral revive, guild ops; **DEFERRED: "dungeon exit/defeat" (:438–440)** — T3.1's edit target.
  - `src/LlmRpg.Game/Scenes/TitleScene.cs` `TryLoadCampaign` :711–753 — five-file load (`campaign.json`, `party.json`, `inventory.json`, `world.json`, `story/arc.json`) + `QuestOps.EvaluateQuests` refresh; in-memory only (no autosave on load).
  - **M4 scene conventions:** `ITownScene` (`ExitRequested`, `LoadContent`, `Update(KeyboardState)`, `Draw(GraphicsDevice)`); `PushScene`/`PopScene` (scenes never exit the game unless that's the intended flow); `_resumeResync` fields on TownScene/CastleScene/GuildScene/StatusScene (pop-frame held-key guard — check the resuming scene on push/pop); born-mid-flow Enter activation gates (`_acceptActivations`); loud named-field ctor guards for host-bug nulls; no file IO in `Update`/`Draw` (explicit-action synchronous saves only); window 1024×600, Dialogue font + '?' fallback; widgets never `Begin/End`.
- **Key contracts it consumes:** `DungeonRunner.Load/Save` (`Dungeons/DungeonRunner.cs:236/:270`), `RollEncounters` (:306), `DrainEvents` (:691), `SimulateVictory` (:655), `TryUnlockDoor` (:615), `TileEventKind.RandomEncounter` (T1.2), `DungeonEncounters` / `DungeonBattleFlow` (T1.5, for T4.2), `TownTime.ToJson`/`FromJson` and `AfterDungeonTrip` (`Town/TownTime.cs:79/:100/:149`; `CampaignMeta.Day` int / `.Time` string — `Models/CampaignModels.cs:31/:36`), D9/D12 union merge via the flag-union pattern (`QuestOps.SetFlag` semantics) + `host.Autosave()`; `DungeonRunner` tile events (`MonsterMarker`/`RandomEncounter`) drive battle triggers in T4.2 only.
- **Verify / smoke:** build green + full suite green (**49**); headless exit paths (ctor validation: unknown dungeon id → loud named throw); orchestrator visual smoke **delegated after the card** (`:9` only, fresh root e.g. `/tmp/opencode/m5-t31`): title → continue → Labyrinth → Enter → dive renders (view + minimap + HUD), walk steps (toasts fire), Esc → town (time advanced per D8 — header shows it), re-enter → state resumes (position/visited persist), Labyrinth rows still honor D8. **The card author NEVER opens a window.** M5 has no inference (D1). After T3.1: **Phase 4** — T4.1 `BattleScene` (§9 menu layout; `BattleSession` + `StatusesOf` chips + Skill/Spell submenus via `CombatAbilities.ForClass`) then T4.2 dive↔battle wiring + TPK wake (D7); **Phase 5** — T5.1 `M5AcceptanceTests` (**50th suite**) then T5.2 playtest + README + sign-off.

## Operational conventions + harness facts carried

- **Role fact:** orchestrator performs no actions itself; every action delegated to subagents; subagents NEVER commit; UNKNOWN-WRITER pre-flight (exact expected HEAD + exact `git status --porcelain` + nothing staged, STOP on drift); sequential card dispatch.
- **Window protocol (phases 3–4; first used in phase 3):** Xvfb `:9` only (`xhold.py` hardcoded `Display(':9')`, `xcap.py` `:9`-only guard; every X tool grep-verified for `:9`; **never `:1`** — M4 T3.4's `:1` XTEST incident is the cautionary precedent); `--root /tmp/opencode/m5-<card>` — never `~/.local/share/llm-rpg`; **port 1234 off-limits**; `pkill -x LlmRpg.Game`, never `-f`; `set -o pipefail` in every shell chain; never pass `--noBuild`; settle 8–12 s per launch; game window resolved by name on `:9`; **no window by card authors** (delegated smoke after the card).
- **M5 has NO inference (D1):** no model paths; no `--actions`/`[harness]` gate needed. Determinism: one `SeededRng` stream per battle, no wall clock / `System.Random` / GUIDs; fixed draw order documented in `CombatEngine.cs`/`BattleSession.cs` headers.
- **Gates:** `dotnet build llm-rpg.slnx -c Release` 0 Warning / 0 Error + `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green (`[runner] 49 suite(s), 0 failure(s). OK`). Core has zero NuGet deps; Core tests auto-discovered by reflection (no `Program.cs` edits); tunables in ONE constants block per file; tests assert invariants/bounds, never magic outputs.

## Fixture facts for phase 3+

- **Baseline:** HEAD after this handoff = this handoff's commit; prior tip `c2f2d95`; **49 suites green**; clean tree; `docs/design/combat.md` at `83e2d42`.
- **Tuning constants now live at (retuned T2.2):** `CombatEngine.cs` `internal static class DamageModel` (~`:1281`); `MonsterStats.cs` band vectors `Band0/1/2` (~`:61–66`), `BossHpBonus`/`BossStatBonus`/`ElementalResistanceMagnitude` (~`:75–82`); `CombatRewards.cs` `XpBase`/`XpPerLevel` (~`:74–75`); `StatusEffects.cs` constants block (~`:64–89`). `m7.md` T2.x retunes encounter rates/economy against these.
- **M4 layout carried:** five-file campaign (`campaign.json`, `party.json`, `inventory.json`, `world.json`, `story/arc.json`) + `dungeons/<id>.json` maps + `dungeons/<id>.state.json` runner state + `dialog/<npc_id>.json` (model-persisted turns only). `TownGame.Autosave` writes four files (arc not written; Arc non-null after any successful load). `TownState` fields = `CampaignId`, `Meta`, `Party`, `Inventory`, `World`, `Arc`. Town/tavern/castle/guild rows and the M4 quest lifecycle (accept/turn-in/next-quest loop) are shipped and untouched; `Autosave` "dungeon exit/defeat" stays DEFERRED until T3.1.
- **Carried APIs M5 consumes:** `DungeonBattleFlow` (`PrepareTileBattle`/`PrepareRandomBattle`/`StartSession`), `DungeonEncounters` (`RollInterval`/`DrawParty`/`BattleSeed`), `CombatFlow.ResolveOutcome`, `TownTime.AfterDungeonTrip`, `BattleSession` (+ `StatusesOf`), `CombatAbilities.ForClass`/`Find`/`All`, `DungeonRunner` (`Load`/`Save`/`RollEncounters`/`DrainEvents`/`SimulateVictory`/`ResolveMonsterPartyId`/`FindFlagPlacement`), `QuestOps.IsTravelable` (3 consumers), `QuestOps.SetFlag` union pattern.

## Checklist status (§2.4) / next step

- `docs/plans/m5.md` §2.4: **T1.1–T2.3 `[x]`**; P0 row still `[ ]` (outcome recorded in the phase-1 handoff); **T3.1–T5.2 `[ ]`**.
- **Phase 2 COMPLETE** — T2.1 `46ab3ce`, T2.2 `699aa55`, T2.3 SKIPPED record `c2f2d95`; suite holds 49; build 0W/0E; tree clean.
- **Next: Phase 3 — T3.1 (DiveScene + Labyrinth descend wiring + exit/autosave/clock flows).** Re-verify baseline first (`git log --oneline -5`, clean tree, build 0W/0E, 49 suites green), read `docs/plans/m5.md` T3.1 + D2/D8/D9/D12/D13 + this handoff, dispatch the card (Game-only; suite holds 49), then the delegated `:9` smoke (root `/tmp/opencode/m5-t31`). Then Phase 4 (T4.1 BattleScene → T4.2 dive↔battle + TPK wake) and Phase 5 (T5.1 50th suite → T5.2 playtest/sign-off).
