# M7 handoff — Phase 2 complete (balance pass: stat bands, economy, boss loot, encounter rates, affix combat wiring; 60 suites; phase 3 next)

**Date:** 2026-12-25 · **Handed off after:** Phase 2 (T2.1–T2.4) · **Commit:** `5bc2f8f` (full `5bc2f8ff231dd490f808e76d2c6a0c0a8238ed15`, parent `66d2844`) · **Plan:** `docs/plans/m7.md` (§2.4 T2.1–T2.3 ticks rode the phase commit per rule 5 — M7 house style; the T2.4 checklist line was APPENDED at the commit, at L133, exact text: ``- [x] T2.4 — Affix combat wiring: battle-prep roll + Apply + on-hit hooks + Enraged + bonus loot (+ `BalanceTests` append — reconciliation-added card)`` — the D10 append precedent; T2.4 had no original §2.4 line because it was reconciliation-added). This doc commits on its own right (plan rule 4).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performed NO actions itself — every action (baseline verification run, the T0.1 card, the T0.2 card + its citation fix, gate runs, the plan ticks, both commits, this doc) was delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating deviations, and composing the next delegation. **Carried into every future phase/milestone handoff.**

**Phase 2 ran FULLY DELEGATED** — the baseline checks, the T2.1–T2.4 card dispatches, every gate run, the phase-2 commit (with its hardened UNKNOWN-WRITER pre-flight), the background krea2 art-regeneration dispatches, and this doc — all delegated to subagents; the orchestrator's own work was reviewing reports, adjudicating deviations, and composing dispatches. Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-25. **HEAD:** `5bc2f8f` (`feat(m7): phase 2 — balance pass (stat bands, economy, boss loot, encounter rates, affix combat wiring; 60 suites)`); chain `5bc2f8f` → `66d2844` → `1e840fa` → `f68f139` → `0103dd7` → `8932364`. Working tree CLEAN at `5bc2f8f` before this doc; at handoff the only untracked entries are this handoff doc and the untracked `assets/` PNG dirs generated under the D1 owner decision (this doc commits separately as `docs(handoff)` per rule 4).
- **Suite progression:** 59 (T1.5 `AffixesTests`) → **60** (T2.1 `BalanceTests`, appended by T2.2/T2.3/T2.4 — no further new suites); phase 3 = no Core suites (Inference only); phase 6 target 61 (T6.1 `M7AcceptanceTests`).
- **Phase-2 end state:** HEAD `5bc2f8f`; build `Build succeeded. 0 Warning(s) 0 Error(s)`; `[runner] 60 suite(s), 0 failure(s). OK`; tree state above; no game processes; port 1234 (owner's llama-swap/krea2 service — only owner-directed krea2 image POSTs) / real XDG dir / POC fixture dirs untouched.
- **No other files touched:** phase 2 edited only the 14 commit files; `Affixes.cs`, `StatusEffects.cs`, `ItemCatalog.cs`, `BossCatalog.cs`, the manifest/README, and every pre-existing test suite file are untouched (rule 10 honored).
- **Phase-2 commit numstat (verified via `git show --numstat 5bc2f8f`; 14 files, +2224/−128):**
  - `docs/plans/m7.md` +4/−3 (3 checkbox flips T2.1–T2.3 + the appended T2.4 line at L133)
  - `src/LlmRpg.Core/Combat/BattleSession.cs` +7/−4 (doc-only draw-order comment)
  - `src/LlmRpg.Core/Combat/CombatEngine.cs` +240/−17
  - `src/LlmRpg.Core/Combat/CombatFlow.cs` +92/−16
  - `src/LlmRpg.Core/Combat/CombatModels.cs` +12/−1
  - `src/LlmRpg.Core/Combat/CombatRewards.cs` +194/−34
  - `src/LlmRpg.Core/Combat/DungeonBattleFlow.cs` +95/−4
  - `src/LlmRpg.Core/Combat/MonsterStats.cs` +36/−17
  - `src/LlmRpg.Core/Dungeons/DungeonEncounters.cs` +18/−1
  - `src/LlmRpg.Core/Dungeons/LevelScaling.cs` +38/−10
  - `src/LlmRpg.Core/Town/ShopCatalog.cs` +14/−6
  - `src/LlmRpg.Core/Town/TownServices.cs` +25/−13
  - `src/LlmRpg.Game/Scenes/DiveScene.cs` +2/−2
  - `tests/LlmRpg.Core.Tests/BalanceTests.cs` +1447/−0 (new, 1447 lines)

## Gate evidence

(Delegated runs at the commit pre-flight, working tree at `5bc2f8f`'s parent; logs `/tmp/opencode/m7p2-build.log` and `/tmp/opencode/m7p2-tests.log`)

- Build → `Build succeeded. 0 Warning(s) 0 Error(s)`; suite run → exit 0, every suite `[suite] <Name> … ok`, tail `[runner] 60 suite(s), 0 failure(s). OK`.
- The 14 named suites directly covering phase-2 surface confirmed ok: `AffixesTests`, `AssetManifestTests`, `BalanceTests`, `BlacksmithTests`, `CombatEngineTests`, `CombatFlowTests`, `DungeonBattleFlowTests`, `M1AcceptanceTests`, `M5AcceptanceTests`, `MonsterArtMapTests`, `MonsterStatsTests`, `ScalingTests`, `ShopTests`, `TownServicesTests`. (All 60 suites ok in the full run log.)
- Content checks (the concurrent-writer safeguard): staged list exact = the 14 files above (`/tmp/opencode/m7p2-expected-staged.txt` == `/tmp/opencode/m7p2-actual-staged.txt`); plan diff = the 3 `[ ]`→`[x]` flips (line text byte-identical) + the appended T2.4 line only; `BalanceTests.cs` new and 1447 lines; no binaries in the commit; nothing staged pre-flight.
- Commit pre-flight (UNKNOWN-WRITER): HEAD + branch + exact 14-entry status + empty staged diff — all exact; post-commit status shows only the expected untracked `assets/` PNG dirs.

## What phase 2 shipped

Phase 2 was four strictly sequential cards — T2.1 → T2.2 → T2.3 → T2.4 — all headless Core work plus one unconcealable 2-line Game activation (T2.4's `DiveScene.cs`). `BalanceTests.cs` was created by T2.1 as suite 60 and appended by T2.2, T2.3 and T2.4; no other test file changed. The T2.4 card was reconciliation-added (D6 fallback = M7 takes the full §15.9 system: engine wiring now lives in Core, T4.4 shrinks to presentation).

| Card | Files (numstat) | BalanceTests checks | Suite count |
|---|---|---|---|
| T2.1 | `LevelScaling.cs` +38/−10, `MonsterStats.cs` +36/−17, `BalanceTests.cs` +1447/−0 (new) | 6 | 59 → **60** |
| T2.2 | `CombatRewards.cs`, `TownServices.cs`, `ShopCatalog.cs`, `BalanceTests.cs` append | 6 | 60 |
| T2.3 | `CombatRewards.cs`, `CombatFlow.cs`, `DungeonEncounters.cs` (doc/rationale only), `BalanceTests.cs` append | 3 | 60 |
| T2.4 | `CombatModels.cs`, `DungeonBattleFlow.cs`, `CombatEngine.cs`, `CombatFlow.cs`, `CombatRewards.cs`, `BattleSession.cs` (doc-only), `DiveScene.cs` +2/−2, `BalanceTests.cs` append | 6 | 60 |

**`BalanceTests` total = 21 checks** (Run() order): six T2.1 (`BandOrderingHoldsPerField`, `BossOutclassesSameLevelBand0Member`, `StatMultiplierIsMonotoneNonDecreasing`, `StoryCurveIsMonotoneAndClamped`, `MonsterThreatGrowsWithLevel`, `HookResistancesStaySane`) → six T2.2 (`EquipmentTierPricesAreNonDecreasing`, `SellPriceStaysBelowBuyPrice`, `GoldDropBandsAreMonotoneAcrossLevelRanges`, `XpCurveIsPositiveAndStrictlyIncreasing`, `ShardEarnsCoverShardSinks`, `RewardDeterminismAndDrawOrderHold`) → three T2.3 (`BossLootPayoutSupersetOfBaseCurve`, `BossLootPayoutIsDeterministic`, `EncounterIntervalStaysInDocumentedBand`) → six T2.4 (`AffixRollAndApplyInvariantsHold`, `AffixWiringAppliesStatusHooksWithinChanceBounds`, `AffixWiringEnrageFirstStrikeAndMitigationHold`, `AffixBonusLootPayoutInvariantsHold`, `AffixBattlePrepSeamIsDeterministicAndUnique`, `AffixBonusLootPayoutWiringHolds`). The suite is invariants-only (D4): exact output values are never pinned; live tunables are read via `PrivateConstInt` reflection or public constants.

### T2.1 — Stat bands: LevelScaling + MonsterStats retune (suite 59 → 60)

**Files:** `src/LlmRpg.Core/Dungeons/LevelScaling.cs` (+38/−10), `src/LlmRpg.Core/Combat/MonsterStats.cs` (+36/−17), `tests/LlmRpg.Core.Tests/BalanceTests.cs` (new, +1447 — suite 60).

**`LevelScaling.cs`:** constants extracted into named constants with **VALUES UNCHANGED** — `StoryLevelBase = 3L` (`3`), `StoryLevelStep = 6L` (`6`), `StoryLevelMin = 3L` (`3`), `StoryLevelMax = 100L` (`100`); `BandZeroMultiplier = 1.0` … `BandFiveMultiplier = 5.0` (1.0 / 1.6 / 2.4 / 3.4 / 4.2 / 5.0). **Deviation (accepted):** `ScalingTests` pins the exact boundaries/outputs (rule 10 — adjust constants, never test expectations), so the balance pass re-verified rather than changed the values and `BalanceTests` pins monotonicity/clamping instead.

Rationale recorded in the constants block: `DungeonGenerator` uses `Math.Clamp(dungeonLevel / 10, 0, 2)`, so band 0 fights Lv 1–9, band 1 Lv 10–19 and band 2 Lv 20–100; the ×1.0 → ×5.0 span intentionally trails the ~20–40× linear player ATK/HP growth at the top so late game is carried by the elite band-2 archetype rather than a runaway multiplier; the curve stays monotone non-decreasing.

**`MonsterStats.cs`:**

| Band | Shipped vector (Hp/Atk/Def, MDef, Hit, Eva, Crt, Agi) | Change |
|---|---|---|
| Band0 | 22 / 9 / 3 — MDef 2, Hit 60, Eva 5, Crt 3, Agi 5 | KEPT (M5 values) |
| Band1 | **52 / 19 / 8** — MDef 4, Hit 65, Eva 9, Crt 5, Agi 8 | lifted from 46/16/7 (MDef 4, Hit 65, Eva 8, Crt 5, Agi 7) |
| Band2 | **92 / 27 / 15** — MDef 6, Hit 70, Eva 12, Crt 7, Agi 10 | lifted from 78/23/12 (MDef 6, Hit 70, Eva 11, Crt 7, Agi 9) |

- Rationale: Band0 is the Lv 1–9 (×1.0) entry band — already matches the Lv-1–3 party (fighter Atk 17–31, Def 7–12) and anchors the pinned early-band scenarios. Band1 keeps the Lv 10–19 (×1.6) band threatening the Lv-10–15 party (Atk ~30 vs Lv-10 Def 21; the M5 band fell to the 1-damage floor by Lv 15). Band2 keeps the Lv 20+ band multi-round so its ×2.4/×3.4/×4.2/×5.0 scaling tracks the late player curve (Lv 50 party Def ~91: Atk 92×4.2 ≈ 113 still lands; Lv 100: Hp 460/Atk 135/Def 75 vs a Lv 100 party Atk ~357). All eight fields stay strictly ordered band0 < band1 < band2.
- `BossHpBonus = 3.0`, `BossStatBonus = 1.4`, `ElementalResistanceMagnitude = 10` **KEPT** — the M5 combat-pass values (`docs/design/combat.md` §7); the pre-combat-pass card text "BossStatBonus 2.0 + ElementalResistanceMagnitude 2" was a stale snapshot and is recorded here as a reconcile note (rule 0). Re-verified: boss stays the strongest single combatant on Hp while its ×1.4 Atk/Def stays party-survivable (Lv-45 boss Atk ~129 vs a Lv-30 strong party); 10% hook-axis resistance is noticeable but bounded against the §8.3 eight-axis vocabulary and the 90% elemental cap (well below the 50% half-damage point).

**BalanceTests T2.1 checks (6):** `BandOrderingHoldsPerField`, `BossOutclassesSameLevelBand0Member`, `StatMultiplierIsMonotoneNonDecreasing`, `StoryCurveIsMonotoneAndClamped`, `MonsterThreatGrowsWithLevel`, `HookResistancesStaySane`.

### T2.2 — Economy: shop/service pricing + reward bands

**Files:** `src/LlmRpg.Core/Combat/CombatRewards.cs`, `src/LlmRpg.Core/Town/TownServices.cs`, `src/LlmRpg.Core/Town/ShopCatalog.cs` (constants blocks + rationale comments), `tests/LlmRpg.Core.Tests/BalanceTests.cs` append.

**`CombatRewards.cs`:** `XpBase = 12` kept; `XpPerLevel` 12 → **20** (pool `12 + 20·level`; Lv 3 pool 72 → D9 share 18, `2×18=36 < 40` keeps the pinned no-level-up early-victory scenarios in `CombatFlowTests`/`M1AcceptanceTests`; Lv 30 612, Lv 100 2012); `GoldBaseMin` 10 → **12**, `GoldBaseMaxExclusive` 41 → **49** (base 12–48, mean 30); `ItemCountMaxExclusive = 3` (0–2 items), `ItemStackQty = 1`, `TpkGoldDivisor = 10` (10% TPK anchors 1000→100 / 99→9 / 0→0 stay pinned) **kept**.

**`TownServices.cs`:** `EatGoldCost` 5 → **10**; `EatRestorePercent` 10 → **20** (floor rounding, capped at maxima); `ReviveShardCost` 10 → **4** (nine bosses' `LootShards` = 24 total per campaign; revive 4 equals the cheapest rare-stock price and makes all §10 sinks coverable within the boss-shard budget); `ReviveHealDivisor = 2` **kept** (pinned ceil half-MaxHp semantic).

**`ShopCatalog.cs`:** `SellDivisor = 2`, `RareValueThreshold = 40`, `ShardDivisor = 10` **KEPT** (re-verified against the live `ItemCatalog` and the T2.1 curve; `ShopTests` pins the D4 shape — buy = Value, sell = floor(Value/2), rare = Value ≥ 40, shards = ceil(Value/10); rationale comment added). `ItemCatalog.cs` untouched.

| Tunable | Before (M5/M2) | After (T2.2) | Rationale (from the constants-block comments) |
|---|---|---|---|
| `CombatRewards.XpBase` | 12 | 12 (kept) | xp pool `12 + 20·level` |
| `CombatRewards.XpPerLevel` | 12 | **20** | steeper slope keeps late-band battles meaningful; Lv-3 share 18 keeps 2×18=36 < 40 (pinned no-level-up early-victory scenarios); positive + strictly increasing for level ≥ 1 |
| `CombatRewards.GoldBaseMin` / `GoldBaseMaxExclusive` | 10 / 41 | **12 / 49** | base 12–48, mean 30: T1 equipment 10–25 gold, eat meal 10 gold, T2 crafted gear 30–38 + 16–24 gold materials → an early battle ≈ one T1 item, scaling to mean ~150 at Lv 75–100 |
| `CombatRewards.ItemCountMaxExclusive` / `ItemStackQty` | 3 / 1 | 3 / 1 (kept) | 0–2 single-stack picks; matches quest-reward band; pinned by `CombatEngineTests` |
| `CombatRewards.TpkGoldDivisor` | 10 | 10 (kept) | 10% anchors pinned |
| `TownServices.EatGoldCost` | 5 | **10** | one T1 consumable value (`potion_minor_heal` = 10), ~1/3 of an early victory's mean gold (30 at Lv 1–9) |
| `TownServices.EatRestorePercent` | 10 | **20** | ~1/5-pool instant top-up (Lv-1 fighter MaxHp 24 → +4 HP), stays "small" against the free Rest; floor rounding |
| `TownServices.ReviveShardCost` | 10 | **4** | nine bosses drop 24 `LootShards` total; 4 = cheapest rare-stock price; every §10 shard sink coverable |
| `TownServices.ReviveHealDivisor` | 2 | 2 (kept) | card-pinned ceil half-MaxHp |
| `ShopCatalog.SellDivisor` / `RareValueThreshold` / `ShardDivisor` | 2 / 40 / 10 | kept | rare gate 40 selects exactly the three T3 gems (values 40/45/60 → shards 4/5/6, all ≥ 1); `ShopTests` pins the D4 shape |

**BalanceTests T2.2 checks (6):** `EquipmentTierPricesAreNonDecreasing`, `SellPriceStaysBelowBuyPrice`, `GoldDropBandsAreMonotoneAcrossLevelRanges`, `XpCurveIsPositiveAndStrictlyIncreasing`, `ShardEarnsCoverShardSinks` (24 boss shards covers rare stock 15 [magma_pearl 4 + rime_pearl 5 + amber_ruby 6] + cheapest shard upgrade 5 [`upgrade_steel_sword`] + revive 4 = 24), `RewardDeterminismAndDrawOrderHold`.

### T2.3 — Boss loot payout + encounter rates (+ TP economy verify/record)

**Files:** `src/LlmRpg.Core/Combat/CombatRewards.cs`, `src/LlmRpg.Core/Combat/CombatFlow.cs`, `src/LlmRpg.Core/Dungeons/DungeonEncounters.cs` (doc/rationale only), `tests/LlmRpg.Core.Tests/BalanceTests.cs` append.

**`CombatRewards.cs`:** `BattleRewards` record gains trailing `int Shards = 0` (source-compatible); new `ForBossVictory(string themeId, string bossId, int dungeonLevel, SeededRng rng)` — runs `ForVictory` FIRST (base draws byte-identical) then appends every `BossDef.LootItemIds` entry as one `ItemStackQty` (1) stack in catalog order and sets `Shards = BossDef.LootShards`; **NO extra RNG draws**; unknown-boss and cross-theme-boss guards throw `ArgumentException` naming the id (the `MonsterStats.ForBoss` idiom).

**`CombatFlow.cs`:** `ResolveOutcome` victory branch detects the boss from `result.FinalState` (`!IsPlayer && IsBoss` → its `Id`), routes to `ForBossVictory`, and passes `rewards.Shards` into `InventoryOps.ApplyRewards` (previously the hard-coded 0). No signature change; regular victories remain byte-identical (`ForVictory`, `Shards` 0).

**`DungeonEncounters.cs`:** **NO constant change** — the band `[4, 12]` is documented in the file header/XML docs: `IntervalMin = 4` (the §12.8 literal `randInt(4, rate)` floor, pinned by `DungeonEncounterTests`), upper bound = default `EncounterRate` 12 (`DungeonGeneratorRequest.EncounterRate = 12` at `DungeonGenerator.cs:132`, pinned by `IoTests`/`M5AcceptanceTests`); rationale: mean interval 8 steps → ~4–7 encounters per 24×24 floor (30–60 moves) — real attrition while the floor stays clearable before a TPK.

**TP economy: VERIFIED + RECORDED (no code).** `docs/design/combat.md` §5 defined it: Guard is the only in-battle TP gain — `CombatEngine.cs` `DamageModel` `internal const int GuardTpGain = 2;`, consumed in `ResolveGuard` (`working[actorIndex] = actor with { Tp = Math.Min(actor.Tp + DamageModel.GuardTpGain, actor.MaxTp) };`); no passive regen; monsters/bosses spawn `Tp: 0, MaxTp: 0` in `MonsterStats.ForParty`/`ForBoss`; Inn rest refills (`TownServices.HealToFull`: `return c with { Hp = stats.MaxHp, Tp = stats.MaxTp };`, called from `Rest` for active + reserves). No monster/boss TP constants to retune.

Key facts: `ForBossVictory` guards run before any draw (null `rng` → `ArgumentNullException`; unknown `themeId` → `KeyNotFoundException` from `ThemeCatalog.ById`; unknown boss or boss of another theme → `ArgumentException` naming the id — the `MonsterStats.ForBoss` idiom); the base curve runs FIRST so boss payouts keep the `ForVictory` xp, gold and item prefix for the same seed; the boss table is deterministic (no RNG draws) so the stream ends in the exact state `ForVictory` leaves it; `BattleRewards.Shards` defaults to 0 so every pre-existing construction site still compiles (regular victories stay at 0).

**BalanceTests T2.3 checks (3):** `BossLootPayoutSupersetOfBaseCurve`, `BossLootPayoutIsDeterministic`, `EncounterIntervalStaysInDocumentedBand`.

### T2.4 — Affix combat wiring (reconciliation-added; D6 fallback = M7 takes the full §15.9 system)

**Files:** `src/LlmRpg.Core/Combat/CombatModels.cs`, `src/LlmRpg.Core/Combat/DungeonBattleFlow.cs`, `src/LlmRpg.Core/Combat/CombatEngine.cs`, `src/LlmRpg.Core/Combat/CombatFlow.cs`, `src/LlmRpg.Core/Combat/CombatRewards.cs`, `src/LlmRpg.Core/Combat/BattleSession.cs` (doc-only), `src/LlmRpg.Game/Scenes/DiveScene.cs` (+2/−2), `tests/LlmRpg.Core.Tests/BalanceTests.cs` append.

**`CombatModels.cs`:** `Combatant` gains trailing-optional `string? AffixId1 = null, string? AffixId2 = null` (max stack 2; value-comparable strings; never persisted).

**`DungeonBattleFlow.cs`:** `PrepareTileBattle(..., bool applyAffixes = false)` and `PrepareRandomBattle(..., bool applyAffixes = false)` trailing-optional opt-in; private const `SpawnIndexStride = 1024`; opt-in path: `campaignSeed = repo.ReadCampaignMeta(campaignId).Seed`, `spawnIndex = runner.State.StepsTaken × SpawnIndexStride + enemy ordinal` (unchecked), spawn class `Normal` for band-party monsters / `Boss` for the single elite boss (`Elite` unused in v1 — no elite spawn exists), `Affixes.Roll(theme, campaignSeed, spawnIndex, spawnClass)` → `Affixes.Apply(enemy, affixes)` → rolled ids stored on the carrier (`AffixId1`/`AffixId2`). The plan keeps the affixed enemies; `StartSession` wires `plan.Enemies` verbatim.

**`DiveScene.cs`:** both `Prepare*` call sites pass `applyAffixes: true` (minimal real-path activation).

**`CombatEngine.cs`:** full affix consumption with updated fixed-draw-order docs; un-affixed combatants consume **ZERO** extra RNG draws (pre-existing seeded results byte-identical):
- **StatusHooks:** on a landed Attack hit that left the target alive, one `rng.Chance(StatusEffects.ApplicationChance(hook.BaseChance, StatusEffects.ResistAxis(hook.Status, target.Resistances)))` per hook (carrier-affix order then hook-list order) → `ApplyStatus(..., StatusEffects.Duration(kind))`; dead targets clear statuses and draw no hook rolls.
- **Enrage:** while `Hp < HpThreshold × MaxHp` → effective Atk `+AtkPercent%` (`AwayFromZero` rounding, before Curse) and effective Agi `+AgiPoints`, applied to attack damage and all initiative/order evaluations (incl. the flee-average Agi), no RNG.
- **FirstStrike:** deterministic effective-Agi nudge `DamageModel.FirstStrikeInitiativeNudge = 5` in initiative/order evaluation, no RNG.
- **DamageReductionPercent:** multiplicative incoming factor after physical/elemental resistance mitigation and guard, before `FinalDamage`, cap `DamageModel.DamageReductionCapPercent = 90` (summed percents clamped then `1 − pct/100`); applies to attacks and damaging abilities.
- **BonusDamageElement/Percent:** additive elemental component = percent of pre-mitigation (post-crit) base damage, mitigated via `DamageModel.ElementalMitigationFactor` on the target's matching resistance axis; the physical base keeps physical mitigation; guard + incoming reduction apply to the total.
- **UndeadBonusPercent (Radiant):** documented structurally inert in v1 — enemies target only the player party; `Combatant` carries no species/undead taxonomy; consumed as a documented no-op and reserved for a future target-typing hook (no taxonomy invented).

**Affix consumption map (12 affixes → engine behavior):**

| Affix descriptor (data from `Affixes.cs`, untouched) | Engine consumption (T2.4) |
|---|---|
| Unconditional `Stats` / `ResistanceAxis` / `ResistanceMagnitude` | Folded in at prep by `Affixes.Apply`; engine reads the affix descriptors via `AffixesOf` (id carrier `AffixId1` then `AffixId2`) |
| `StatusHooks` (Infernal→Burn, Glacial→Freeze, Tempest→Stun, Venomous→Poison, Cursed→Curse) | `ApplyAffixStatusHooks`: landed Attack hit + target alive → one `rng.Chance(ApplicationChance(BaseChance, ResistAxis(Status, target.Resistances)))` per hook → `ApplyStatus(Duration(kind))`; attacks only; carrier order then hook-list order |
| `Enrage` (Enraged: threshold 0.5, Atk +25%, Agi +3) | `EffectiveAtk` (below threshold → Atk +AtkPercent%, `AwayFromZero`, before Curse; applied to attack damage) and `EffectiveAgi` (below threshold → Agi +AgiPoints; initiative/order incl. flee average); no RNG |
| `FirstStrike` (Swift) | `EffectiveAgi` + `DamageModel.FirstStrikeInitiativeNudge` (5) in initiative/order; no RNG |
| `DamageReductionPercent` (Armored: 15%) | `DamageReductionFactor`: summed percents capped at `DamageReductionCapPercent` (90) → multiplicative `1 − pct/100` after mitigation + guard, before `FinalDamage`; attacks + damaging abilities |
| `BonusDamageElement`/`BonusDamagePercent` (elemental affixes: 15% fire/ice/volt/holy/dark) | Additive component = % of pre-mitigation post-crit base damage, mitigated via `ElementalMitigationFactor(target.Resistances, element)`; physical base keeps physical mitigation; guard + reduction apply to total; multiple elemental affixes sum |
| `UndeadBonusPercent` (Radiant: 25%) | Structurally inert in v1 (documented no-op — no species/undead taxonomy on `Combatant`) |

**`CombatFlow.cs`:** victory branch counts affixes on DEFEATED enemy combatants (`AffixId1`/`AffixId2` on `!IsPlayer && Hp <= 0` in `FinalState`) → `CombatRewards.ApplyAffixBonusLoot(themeId, rewards, rewardRng, defeatedAffixCount)` on the SAME fresh `SeededRng(battleSeed)` after the base draws; extended fixed draw order: gold base → item count → item picks → [boss table] → bonus item count → shard gate → bonus item picks (`rng.Pick(theme.ItemPool)` qty 1); `BonusShards` added to `rewards.Shards`; zero-affix battles draw nothing and stay byte-identical.

**`CombatRewards.cs`:** new `ApplyAffixBonusLoot(string themeId, BattleRewards rewards, SeededRng rng, int affixCount)` (exact declaration quoted in the contract section) — `affixCount == 0` returns `rewards` unchanged with no draws; `affixCount < 0` throws `ArgumentOutOfRangeException`; calls `Affixes.RollBonusLoot(rng, affixCount)` then appends the extra theme-pool stacks and adds `BonusShards`.

**`BattleSession.cs`:** doc-only draw-order comment update (+7/−4) — no code change. The updated comment states the session's fixed order (from the diff, verbatim): "... on hit, damage applied → M7 T2.4: an affixed attacker's StatusHooks, one rng.Chance application draw per hook (carrier order, then hook-list order) when the hit left the target alive → per status in the ability's Statuses list order, one rng.Chance draw (Support skips hit/crit). Heals, guards, cleanse and status ticks draw no RNG; un-affixed combatants draw no affix values; skipped turns consume no other RNG. Because the session consumes the stream in exactly this order, no roll differs from Simulate's."

**BalanceTests T2.4 checks (6):** `AffixRollAndApplyInvariantsHold` (carry-tier bias Normal < Elite/Boss; `Apply` stats ≥ base; resistance deltas exact on-axis, physical axes untouched), `AffixWiringAppliesStatusHooksWithinChanceBounds` (guaranteed Venomous hook applies on landed hits; resisted Infernal Burn bounded; un-affixed never applies), `AffixWiringEnrageFirstStrikeAndMitigationHold` (Enraged raises damage below 50% Hp; Swift nudge beats Agi 12 from Agi 10 while non-Swift keeps raw order; Armored reduces damage; Infernal component raised and fire-resist-mitigated; descriptor-less carrier consumes zero extra draws — identical outcome/rounds/log/FinalState), `AffixBonusLootPayoutInvariantsHold` (0 affix → unchanged, no draws; > 0 → documented stream order, theme-pool picks, Shards ≥ 0, deterministic), `AffixBattlePrepSeamIsDeterministicAndUnique` (`SpawnIndexStride` > 1 via `PrivateConstInt`; indices unique/stable; default plan raw = `MonsterStats.ForParty`; opt-in roll = `Roll(theme, campaignSeed, step×stride+ordinal, Normal)` + `Apply` + carrier; Boss spawn class for the single elite boss), `AffixBonusLootPayoutWiringHolds` (victory with a defeated affixed enemy = base payout + `ApplyAffixBonusLoot` on the same replay stream; a living affixed enemy adds nothing; zero-affix unchanged).

## Deviations from the plan (record) — all accepted by the orchestrator

1. **T2.1 LevelScaling values NOT changed** — only extracted into named constants; `ScalingTests` pins the exact boundaries/outputs (rule 10); `BalanceTests` pins monotonicity/clamping instead.
2. **T2.1 M5 boss/resistance values KEPT** — `BossHpBonus 3.0`, `BossStatBonus 1.4`, `ElementalResistanceMagnitude 10` (combat.md §7); the card text "BossStatBonus 2.0 + ElementalResistanceMagnitude 2" was a pre-combat-pass stale snapshot (reconcile note).
3. **T2.2 ShopCatalog constants KEPT** — `SellDivisor 2`, `RareValueThreshold 40`, `ShardDivisor 10` re-verified; `ShopTests` pins the D4 shape; rationale comment added; `ItemCatalog.cs` untouched.
4. **T2.2 loot band + TPK divisor KEPT** — `ItemCountMaxExclusive 3`, `ItemStackQty 1`, `TpkGoldDivisor 10`; only the XP slope (12 → 20) and gold base range (10–40 → 12–48) were retuned.
5. **T2.3 `CombatFlow.cs` edited beyond the card's nominal files** — reconciled call-site plumbing (boss detection → `ForBossVictory`, shards passed to `ApplyRewards`); permitted by the card's "extend there (reconcile)"; no signature change.
6. **T2.3 encounter constants KEPT** — `IntervalMin = 4` pinned by `DungeonEncounterTests`; default `EncounterRate 12` pinned by `IoTests`/`M5AcceptanceTests`; band documented and invariant pinned.
7. **T2.3 TP economy = VERIFY + RECORD only (no code)** — combat.md §5 defined it; no monster/boss TP constants exist to retune.
8. **T2.4 opt-in `applyAffixes` seam (candidate b)** — trailing-optional default `false` keeps the raw `MonsterStats` composition contract and all pinned M5 `DungeonBattleFlowTests` green unmodified; the real game path (`DiveScene`) opts in.
9. **T2.4 `DiveScene.cs` 2-line Game edit** — both `Prepare*` call sites pass `applyAffixes: true` (unavoidable minimal real-path activation).
10. **T2.4 `BattleSession.cs` doc-only** — draw-order comment updated to include the affix hook draws (+7/−4).
11. **T2.4 `UndeadBonusPercent` documented inert** — no species/undead taxonomy invented; consumed as a documented no-op in v1.
12. **T2.4 spawnIndex formula + FirstStrike nudge tunable** — `StepsTaken × 1024 + ordinal` (`SpawnIndexStride = 1024`) and `FirstStrikeInitiativeNudge = 5` are engine-side tunables.
13. **No existing test expectations modified** — `BalanceTests.cs` is a new file appended per card; every pre-existing suite file untouched.
14. **`Affixes.cs` / `StatusEffects.cs` untouched** — the T1.5 engine and M5 status vocabulary are consumed exactly as shipped.

## Concurrent-writer / operational incidents

- **NO concurrent-writer events in phase 2** (unlike phase 1's two events). Tree state was intact at every checkpoint; the commit pre-flight observed the exact HEAD/status/staged expectations; post-commit status shows only the expected untracked `assets/` PNG dirs.
- **Incident 1 (T2.1, operational):** the first T2.1 dispatch was cancelled after ~25 min with **ZERO edits** (`git diff` clean, no `BalanceTests.cs`). It was re-dispatched fresh with the `docs/design/combat.md` §7 reconcile facts folded into the prompt. A mid-run follow-up attempt coincided with a cancellation. **Lesson:** self-contained prompts, no mid-run follow-ups, keep subagent work ≤ ~20 min (the harness appears to cap subagent runtime around ~25 min).
- **Incident 2 (krea2 art generation, operational):** the 106-image krea2 generation subagent was cancelled after entry 24; resumed via a second dispatch (entries 25–44 completed, 0 failures). Neither incident was a concurrent-writer event; tree state was intact both times.

## Corrections / owner-addition items (record)

- **Art pipeline — owner directives (2026-12-25, this session):**
  - The designated image backend is **krea2** (`krea2-sycl`) — owner directive in `agent.md` (gitignored, not committed).
  - Harness channel (a) `generate_image` with model `ai-server/krea2-sycl` **FAILED**: "ai-server/krea2-sycl has no image API opencode can call (package @opencode/ai/providers/openai-compatible)". Fell back to channel (b), the owner-verified raw HTTP endpoint `http://localhost:1234/v1` (`POST /v1/images/generations`, `{"model":"krea2-sycl","prompt":...,"n":1}`, response `data[0].b64_json` → PNG 512×512 RGB, ~38 s; serial one-in-flight; the `size` param is **HONORED** — `1024x600` probed OK for the 5 backdrop entries 70/77/84/91/98; **never kill/disrupt/restart the listener**).
  - **Owner decisions, (i)–(iv):** (i) tilesets = **512×512 2×2 atlas** — TL wall, TR floor, BL ceiling, BR door (256×256 cells) composed deterministically from 4 separately generated flat seamless leaf textures; (ii) monsters/bosses/decor = **chroma-key RGB→RGBA cutouts** on a flat chroma background (magenta `#FF00FF` default, green `#00FF00` fallback), border-connected keying + despill; (iii) portraits/characters/castles/town stay painted-with-background illustrations; (iv) the manifest and `assets/README.md` pin the **file list only** — the 2×2 atlas layout + cutout convention must be recorded for T4.2/T4.4 (recorded here and in the T4.2/T4.4 dispatch facts).
  - **Current asset status:** 44/106 PNGs exist (manifest entries 1–44: the 12 theme entries + 22 monsters + 9 bosses generated with the ORIGINAL prompts → to be regenerated [themes as atlases, creatures as chroma cutouts]; `portraits/npc/guildmaster.png` entry 44 is keep-able); entries 45–106 still to generate with the original illustration prompts.
  - **Tooling:** `/tmp/opencode/m7-krea2-gen/{runner.py,entries.py,chroma.py,entries2.py}` (plus `raw/`, `tiles/`, `log.txt`, `chroma-log.txt`, `chroma-failures.txt`). The chroma probe attempt 1 **failed the key gate** because krea2 renders a magenta gradient/vignette (measured hue ~299–307°, S 0.79–1.0, V 0.76–0.93, corners ~(200,25,179)) + soft shadow rather than flat `#FF00FF` → the keying criterion is being upgraded to a hue-window + dominance + border-connected-BFS + spill-despill algorithm. State at write: `chroma-log.txt` shows magenta + green keyfail for `monsters/goblin.png` (corner alpha nonzero `[89, 26, 55, 34]` / `[255, 255, 255, 255]`) and `themes/crypt/decor_01.png` (both `[255, 255, 255, 255]`) — 0 ok so far; `tiles/` still empty; check `/tmp/opencode/m7-krea2-gen/chroma-log.txt` for the latest state.
  - **All generated PNGs are UNTRACKED** (never committed in phase 2; D1 owner-confirmed: agent-generated krea2 art lands in `assets/` and is committed WITH the milestone — i.e. not until the final milestone/phase commit; future commit pre-flights must ignore untracked `assets/` entries, and untracked `assets/` is expected noise in every phase-3 dispatch).
- **Carried deferrals (unchanged from phase 1):** persistent curses + Cathedral enablement stay DEFERRED (save-schema change; not in the §20 M7 row; the Cursed affix's curse is BATTLE-SCOPED only); boss minion composition stays CATALOG-ONLY for v1 (`MonsterStats.ForBoss` is NOT wired in any M7 card — owner-addition item like the gear model).
- **TP economy:** verified + recorded in T2.3 above (no code) — combat.md §5 defined it.

## New API surface / carried contracts (M7 phase 2)

**Quote verbatim into phase-3/4 subagent prompts; do NOT re-derive or edit:**

**1. T2.1 LevelScaling + MonsterStats** — signatures unchanged; the retuned/KEPT constants and vectors as committed:

```csharp
// src/LlmRpg.Core/Dungeons/LevelScaling.cs — namespace LlmRpg.Core.Dungeons (M7 T2.1)
private const long StoryLevelBase = 3L;
private const long StoryLevelStep = 6L;
private const long StoryLevelMin = 3L;
private const long StoryLevelMax = 100L;
private const double BandZeroMultiplier = 1.0;  // Lv ≤ 0..9 (base band)
private const double BandOneMultiplier = 1.6;   // Lv 10–19
private const double BandTwoMultiplier = 2.4;   // Lv 20–29
private const double BandThreeMultiplier = 3.4; // Lv 30–49
private const double BandFourMultiplier = 4.2;  // Lv 50–74
private const double BandFiveMultiplier = 5.0;  // Lv 75–100 (top band)
public static int StoryLevel(int questIndex)
public static double StatMultiplier(int level)
public static int RollPartySize(SeededRng rng)
public static double ScaleStat(double baseStat, int level)
```

```csharp
// src/LlmRpg.Core/Combat/MonsterStats.cs — namespace LlmRpg.Core.Combat (M7 T2.1 retune)
private static readonly BandArchetype Band0 =
    new(Hp: 22, Atk: 9, Def: 3, MDef: 2, Hit: 60, Eva: 5, Crt: 3, Agi: 5);
private static readonly BandArchetype Band1 =
    new(Hp: 52, Atk: 19, Def: 8, MDef: 4, Hit: 65, Eva: 9, Crt: 5, Agi: 8);
private static readonly BandArchetype Band2 =
    new(Hp: 92, Atk: 27, Def: 15, MDef: 6, Hit: 70, Eva: 12, Crt: 7, Agi: 10);
private const double BossHpBonus = 3.0;
private const double BossStatBonus = 1.4;
private const int ElementalResistanceMagnitude = 10;
public static IReadOnlyList<Combatant> ForParty(string themeId, string partyId, int dungeonLevel, int size)
public static IReadOnlyList<Combatant> ForBoss(string themeId, string bossId, int dungeonLevel)
```

**2. T2.2 economy constants** — exact committed declarations (private consts read by `BalanceTests` via reflection; public consts are live tunables):

```csharp
// src/LlmRpg.Core/Combat/CombatRewards.cs (M7 T2.2)
private const int XpBase = 12;
private const int XpPerLevel = 20;
private const int GoldBaseMin = 12;
private const int GoldBaseMaxExclusive = 49;
private const int ItemCountMaxExclusive = 3;
private const int ItemStackQty = 1;
private const int TpkGoldDivisor = 10;
```

```csharp
// src/LlmRpg.Core/Town/TownServices.cs (M7 T2.2)
public const int EatGoldCost = 10;
public const int EatRestorePercent = 20;
public const int ReviveShardCost = 4;
public const int ReviveHealDivisor = 2;
```

```csharp
// src/LlmRpg.Core/Town/ShopCatalog.cs (M7 T2.2 — KEPT unchanged, re-verified)
private const int SellDivisor = 2;
private const int RareValueThreshold = 40;
private const int ShardDivisor = 10;
```

**3. T2.3 CombatRewards + DungeonEncounters** — public surface as committed:

```csharp
// src/LlmRpg.Core/Combat/CombatRewards.cs — namespace LlmRpg.Core.Combat (M7 T2.3)
public record BattleRewards(int Xp, int Gold, IReadOnlyList<InventoryItem> Items, int Shards = 0);

public static BattleRewards ForVictory(string themeId, int dungeonLevel, SeededRng rng)
public static BattleRewards ForBossVictory(string themeId, string bossId, int dungeonLevel, SeededRng rng)
public static int TpkPenaltyGold(int partyGold)
```

`ForBossVictory` order: guards (`rng` null → `ArgumentNullException`; unknown theme → `KeyNotFoundException` via `ThemeCatalog.ById`; unknown/wrong-theme boss → `ArgumentException` naming the id) → `ForVictory(themeId, dungeonLevel, rng)` (gold base draw → item count draw → item picks) → deterministic boss-table append (each `LootItemIds` entry one `ItemStackQty` stack in catalog order, `Shards = BossDef.LootShards`, NO extra draws).

```csharp
// src/LlmRpg.Core/Dungeons/DungeonEncounters.cs — namespace LlmRpg.Core.Dungeons (M7 T2.3 — band documented, no constant change)
public const int IntervalMin = 4;
public static int RollInterval(long campaignSeed, DungeonFile dungeon)
public static (string PartyId, int Size) DrawParty(SeededRng rng, DungeonFile dungeon)
public static long BattleSeed(long campaignSeed, DungeonFile dungeon, int triggerStep)
```

Upper bound of the documented band = the §12.1 default `int EncounterRate = 12,` on `DungeonGeneratorRequest` (`src/LlmRpg.Core/Dungeons/DungeonGenerator.cs:132`, persisted per dungeon in `DungeonFile.EncounterRate`).

TP (verified, unchanged): `internal const int GuardTpGain = 2;` in `CombatEngine.DamageModel`.

**4. T2.4 affix combat wiring** — exact committed surface:

```csharp
// src/LlmRpg.Core/Combat/CombatModels.cs — namespace LlmRpg.Core.Combat (M7 T2.4)
public record Combatant(
    string Id,
    string Name,
    bool IsPlayer,
    bool IsBoss,
    int Hp,
    int Tp,
    int MaxHp,
    int MaxTp,
    int Agi,
    int Atk,
    int Def,
    int MDef,
    int Hit,
    int Eva,
    int Crt,
    CharacterResistances Resistances,
    string? ClassId = null,
    int Level = 0,
    string? AffixId1 = null,
    string? AffixId2 = null)
```

```csharp
// src/LlmRpg.Core/Combat/DungeonBattleFlow.cs — namespace LlmRpg.Core.Combat (M7 T2.4)
private const int SpawnIndexStride = 1024;
public static DungeonBattlePlan PrepareTileBattle(SaveRepository repo, string campaignId,
    DungeonRunner runner, long battleSeed, bool applyAffixes = false)
public static DungeonBattlePlan PrepareRandomBattle(SaveRepository repo, string campaignId,
    DungeonRunner runner, long drawSeed, bool applyAffixes = false)
public static BattleSession StartSession(DungeonBattlePlan plan)
```

Prep seam: `applyAffixes` default `false` = raw `MonsterStats` enemies (M5 composition contract, pinned tests untouched); `true` = `campaignSeed = repo.ReadCampaignMeta(campaignId).Seed`, per enemy ordinal `i`: `spawnIndex = unchecked(triggerStep * SpawnIndexStride + i)`, `spawnClass = enemy.IsBoss ? AffixSpawnClass.Boss : AffixSpawnClass.Normal`, `Affixes.Roll(themeId, campaignSeed, spawnIndex, spawnClass)` → `Affixes.Apply(enemy, rolled)` → carrier `AffixId1 = rolled.Count > 0 ? rolled[0].Id : null`, `AffixId2 = rolled.Count > 1 ? rolled[1].Id : null`. The affix roll uses its own derived stream (`Affixes.RollSeed`) and never touches battle/reward streams. `DiveScene.cs` passes `applyAffixes: true` at both call sites.

```csharp
// src/LlmRpg.Core/Combat/CombatRewards.cs (M7 T2.4)
public static BattleRewards ApplyAffixBonusLoot(
    string themeId, BattleRewards rewards, SeededRng rng, int affixCount)
```

`ApplyAffixBonusLoot`: `rewards`/`rng` null → `ArgumentNullException`; `affixCount < 0` → `ArgumentOutOfRangeException`; `affixCount == 0` returns `rewards` unchanged with NO draws; otherwise `Affixes.RollBonusLoot(rng, affixCount)` (bonus item-count draw → shard-gate draw) then `bonus.ExtraItemCount` × `rng.Pick(theme.ItemPool)` qty `ItemStackQty`, appending after base/boss stacks and adding `bonus.BonusShards` to `rewards.Shards`. Extended fixed draw order (CombatRewards.cs header): gold base → item count → item picks → [boss table] → bonus item count → shard gate → bonus item picks.

```csharp
// src/LlmRpg.Core/Combat/CombatEngine.cs — M7 T2.4 engine-side additions (internal)
public static BattleResult Simulate(BattleRequest request, Func<BattleContext, BattleAction> partyPolicy)
internal static IEnumerable<AffixDef> AffixesOf(Combatant combatant)
internal static int EffectiveAtk(Combatant combatant)
internal static int EffectiveAgi(Combatant combatant)
internal static double DamageReductionFactor(Combatant target)
private static void ApplyAffixStatusHooks(
    SeededRng rng,
    List<ActiveStatus>[] statuses,
    int actorIndex,
    int targetIndex,
    List<Combatant> working)
```

`DamageModel` (nested internal static class) new/tunable constants (exact):

```csharp
// src/LlmRpg.Core/Combat/CombatEngine.cs — DamageModel (M7 T2.4; GuardTpGain carried from M5)
internal const int GuardTpGain = 2;
internal const int FirstStrikeInitiativeNudge = 5;
internal const int DamageReductionCapPercent = 90;
```

Existing mitigation helper reused unchanged: `internal static double ElementalMitigationFactor(CharacterResistances resistances, string? element)`.

`CombatFlow` signature unchanged; `ResolveOutcome` counts defeated enemy affixes (`!IsPlayer && Hp <= 0`, summing non-null `AffixId1`/`AffixId2` in `FinalState`):

```csharp
// src/LlmRpg.Core/Combat/CombatFlow.cs (unchanged signature; M7 T2.3/T2.4 behavior)
public static CombatFlowResult ResolveOutcome(SaveRepository repo, string campaignId,
    string themeId, int dungeonLevel, BattleResult result, long battleSeed)
```

**5. Carried phase-1 contracts (reference only — do NOT re-quote/re-derive; source = `docs/handoffs/m7-phase-1-handoff.md` §"New API surface / carried contracts"):** `MonsterArtMap` (T1.1), `BossDef` extension + 9-boss data (T1.2), `PortraitCatalog` (T1.3), `assets/asset-manifest.json` + `assets/README.md` + `AssetManifest` loader (T1.4/T0.1), and the T1.5 `Affixes` full public surface + ONE tunable block + 12-affix table. None was edited by phase 2. **T1.5 `Affixes` is now CONSUMED by T2.4** (record of consumption): `Affixes.Find` at engine resolution (`AffixesOf`), `Affixes.Roll` + `Affixes.Apply` at battle prep (`DungeonBattleFlow.RollAndApplyAffixes`), `Affixes.RollBonusLoot` inside `CombatRewards.ApplyAffixBonusLoot`, `Affixes.RollSeed` inside `Roll`, and `Affixes.BattleLogLine` remains for T4.4 presentation; status hooks reuse M5's `StatusEffects.ApplicationChance(baseChance, axisResist)` / `StatusEffects.ResistAxis(kind, resistances)` / `StatusEffects.Duration(kind)`. T4.4 remains presentation-only: name prefix = `AffixDef.Name`, chip = `Visual.StatusChipLabel`, cues = `Visual.Tint/Particle/Aura/Enlarged` (strings/flags — Game maps to Colors/particles), battle-log line = `Affixes.BattleLogLine(affix, monsterName)`, plus the owner's 2×2 atlas + chroma-cutout conventions recorded above.

## Fixture facts

- Commit message file `/tmp/opencode/m7-phase2-commit-msg.txt` (subject = `feat(m7): phase 2 — balance pass (stat bands, economy, boss loot, encounter rates, affix combat wiring; 60 suites)`); gate logs `/tmp/opencode/m7p2-{build,tests}.log`; staged-list check `/tmp/opencode/m7p2-{expected,actual}-staged.txt`.
- `BalanceTests` T2.4 temp roots: `Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-balance-affix-<guid>")` and `"llm-rpg-balance-affixloot-<guid>"` (created+deleted per section via finally-blocks; 0 leftovers). T2.1–T2.3 checks are pure in-memory seed sweeps; no other fixtures written.
- `BalanceTests` reads live tunables via reflection (`PrivateConstInt`) rather than duplicating magic numbers (`GoldBaseMin`, `GoldBaseMaxExclusive`, `ItemCountMaxExclusive`, `SpawnIndexStride`).
- No POC fixture dirs touched; real XDG dir untouched; port 1234 untouched except owner-directed krea2 image POSTs (never kill/disrupt/restart).
- krea2 generation artifacts live in `/tmp/opencode/m7-krea2-gen/` (`log.txt`, `chroma-log.txt`, `chroma-failures.txt`, `probe.txt` = `honored`, `raw/`, `tiles/`); 44 PNGs under untracked repo `assets/` dirs (themes 12, monsters 22, bosses 9, portraits 1), 0 audio files.
- **Working-tree state at handoff:** tracked tree = HEAD `5bc2f8f` clean (no modified tracked files, nothing staged); untracked = this doc + `assets/{bosses,monsters,portraits,themes}/` (45 untracked entries with `--untracked-files=all`: 44 PNGs + this doc).
- **Test runner shape (verified in `tests/LlmRpg.Core.Tests/TestFramework.cs`):** reflection-discovered suites sorted by name; per suite `[suite] <Name> … ok`; failure summary `[FAIL] <what>: expected …, got …`; tail `[runner] {suites.Length} suite(s), 0 failure(s). OK`; exit 0 iff zero failures. `BalanceTests` is public static class `BalanceTests` with `public static void Run()` (the 21 check calls listed under "What phase 2 shipped").
- **BalanceTests fixture discipline:** the T2.1–T2.3 checks are pure in-memory seed sweeps over live catalogs (`ThemeCatalog.V1`, `BossCatalog.All`, `ItemCatalog.All`, `ShopCatalog`, `BlacksmithOps.Recipes`); only the two T2.4 sections create temp save roots (cleaned in finally-blocks).

## Environment notes (carried from phase 1 + M7 phase-2 updates)

- **Repo:** `.NET 10 SDK`; suite count **60**. HEAD chain: `5bc2f8f` → `66d2844` → `1e840fa` → `f68f139` → `0103dd7` → `8932364`.
- **Gates:** `dotnet build llm-rpg.slnx -c Release` 0W/0E + `dotnet run --project tests/LlmRpg.Core.Tests -c Release` exit 0 + tail; inference harness `--mode canned` → `[harness] OK`, `--actions` → 7 sections OK (live SKIPPED without model).
- **Commit practice:** subagents NEVER commit; every commit delegated with UNKNOWN-WRITER pre-flight (exact expected HEAD + exact `git status --porcelain` + nothing staged; `git log --oneline -3` re-checked; STOP on drift) — PLUS the standing phase-1 safeguards (content-level pre-flight checks + session-start baseline status check). **Phase-2 update:** ignore untracked `assets/` PNG entries in commit pre-flights (D1: agent-generated krea2 art sits untracked under `assets/{themes,monsters,bosses,portraits}/` until the final milestone/phase commit; expected noise in every phase-3 dispatch; stage only the phase's named files).
- **Subagent runtime cap:** appears to be ~25 min (observed twice — T2.1 initial dispatch cancelled at ~25 min with zero edits; krea2 generation cancelled after entry 24 and resumed). Keep cards ≤ ~20 min of work; prompts self-contained; no mid-run follow-ups.
- **Sequential card dispatch** (rule 2 — `∥` never means auto-parallel).
- **Window/smoke protocol:** Xvfb `:9` ONLY (never `:1`; `xhold.py` is the input helper — `xsend.py` absent; `xcap.py` captures; every X tool grep-verified `:9`); fresh roots `--root /tmp/opencode/m7-<card>`; never `~/.local/share/llm-rpg`; `pkill -x LlmRpg.Game` never `-f`; resolve the game window BY NAME (`xwininfo -root -tree | grep -i llm | head -1`); `set -o pipefail`; never `--noBuild`; settle 8–12 s; card authors never open windows; window runs delegated to action subagents.
- **Ports:** port 8123 = game sidecar; port **1234** = owner's llama-swap/krea2 service — krea2 image-generation calls (`http://localhost:1234/v1`) are owner-directed; off-limits as a game/smoke target; never kill/disrupt/restart the listener.
- **Model:** IS present on this machine (M6 playtest evidence: in-process → sidecar 8123 fallback observed; Vulkan1 device works; `LLMRPG_GPU=99 LLMRPG_VULKAN_DEVICE=Vulkan1` dev pairing; CPU path `LLMRPG_GPU=0` default).
- **Harness artifacts:** `.pi/` + `agent.md` gitignored — never commit.
- **POC:** POC1/POC2 reference-only — never update.
- **Process hygiene:** `set -o pipefail` in shell chains; never `--noBuild`; kill only session-started processes; never open a game window from card authors.

## Checklist status / next step

- `docs/plans/m7.md` §2.4: **T0.1–T0.2, T1.1–T1.5, T2.1–T2.4 all `[x]`** at `5bc2f8f`; all others `[ ]`. The 11 ticked lines: T0.1 (AssetManifest loader), T0.2 (NOTICE), T1.1 (MonsterArtMap), T1.2 (BossDef extension), T1.3 (PortraitCatalog), T1.4 (manifest + README), T1.5 (Affix engine), T2.1 (stat bands), T2.2 (economy), T2.3 (boss loot + encounters + TP record), T2.4 (affix combat wiring — appended at `5bc2f8f`, L133). (House convention: the plan's stale suite numbers — the T2.1 line's "suite 39", the §2.3 header progression — were never edited; the rebased progression is in State at handoff: 59 → 60 → phase 3 adds no Core suites → phase-6 target 61.)
- **Next: phase 3 — latency tuning + CPU fallback (Inference; owner-machine runs).** Dispatch order strictly sequential:
  1. **T3.1** — Sampling/caps verification + retune (§13.1: temperature 0.2; caps 256/512/512; reconcile M3-owned files at dispatch — `docs/plans/m3.md` + m3 handoffs).
  2. **T3.2** — Dialog-context ≤600-token cap enforcement + over-cap alert (§18).
  3. **T3.3** — Warmup + fallback-chain + CPU-only path verification (harness; owner-machine runs).
  - Reconcile the M3-owned sampling/caps config files at dispatch (`src/LlmRpg.Inference/RaonOptions.cs` + M3's config files, `src/LlmRpg.Game/RaonRuntimeConfig.cs` if the env surface changes).
  - Continue the krea2 art regeneration in the background during phase 3 (headless): fix the chroma-keying criterion (hue-window + dominance + border-connected-BFS + spill-despill), regenerate entries 1–43 (themes as 512×512 2×2 atlases from 4 leaves; monsters/bosses/decor as chroma cutouts), keep `portraits/npc/guildmaster.png` (entry 44), then generate entries 45–106 with the original illustration prompts (backdrop entries 70/77/84/91/98 at 1024×600; portraits/castles/town painted-with-background). All PNGs stay untracked until the final milestone commit.
- **Then phase 4 — art integration** (T4.1–T4.9; uses the manifest + the owner's 2×2 atlas / chroma-cutout contracts recorded above; affix presentation per D6/m5 D10).
- **Carry the role fact + all conventions above into every next handoff.**
