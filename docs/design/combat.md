# Combat design pass — M5 Phase 0 (spec §9 detailed mechanics)

**Version:** 1.0 · **Date:** 2026-12-24 · **Baseline:** M4 complete (`db9d8d6`), 46 suites green — M5 suite count starts at 36 per `docs/plans/m5.md`.
**Status:** authoritative — M5 Phase 0 combat design pass (owner-approved; activates Phase 2 T2.1–T2.2; T2.3 skipped per D10).
**Authority:** settles the eight §6 Phase 0 items of `docs/plans/m5.md` and D11/D12/D14 + D6 boss composition. `docs/plans/m5.md` §6: **"its own acceptance list becomes T2.x's cards verbatim — zero discretion: the doc IS the card."** T2.1/T2.2 implement the acceptance list in §11 verbatim; T2.3 is SKIPPED (record in §8). Owner confirmed plan defaults D1–D14 on 2026-12-24; this doc enriches items 1/2/4/6 within those constraints (no inference — D1; deterministic `SeededRng` only; no wall-clock/`System.Random`/GUID in Core; M5 loop stays playable/headless-testable). Nothing here changes `CombatFlow`, `Character`, saves, `Progression`, `LevelScaling`, or `TownTime`.

---

## 1. Decision summary

| # | Phase 0 item | Decision | Phase 2 consequence |
|---|---|---|---|
| 1 | Damage formulas | M1 physical pipeline stands; **magic axis activated** for spells: MDef as magic power, target MDef as magic defense, element mitigated by the matching resistance axis; arcane spells (no element) unmitigated. | T2.1 (§2) |
| 2 | Status effects | **Activated**: vocabulary Stun / Freeze / Burn / Poison / Curse, battle-scoped, applied only by abilities; no save-schema change. Cathedral "remove curses" row stays disabled (curses never persist; M7 owns persistent curses with the Cursed affix — §3, §8). | T2.1 (§3) |
| 3 | Enemy AI | **Confirmed as shipped**: attack-only, uniform `rng.Pick` over living party. Enemies never use abilities/status. | none |
| 4 | Skills/spells + TP | **Activated**: the 27 existing `ClassTree` `SkillDef`s become real abilities (`Skill` / `Spell` actions), exact table in §5. TP: Guard (+2 TP, existing) is the ONLY in-battle TP gain; no passive dungeon regen; Inn rest refills to MaxTp (M2). TP persists across battles via FinalState overlay. | T2.1 (§5) |
| 5 | Participation XP | **Equal split confirmed** (D12; integer division, remainder dropped, `CombatFlow.ResolveOutcome` unchanged). | none |
| 6 | Difficulty tuning | **Retuned constants** in `DamageModel` (crit rate), `MonsterStats` (bands, boss, resistance magnitude), `CombatRewards` (xp curve). Gold/loot/TPK and `Progression`/`LevelScaling` unchanged. | T2.2 (§7) |
| 7 | Affix activation + placement | **DEFERRED TO M7** (owner-confirmed D10): M7 takes the full §15.9 system (roll + effects + bonus loot + presentation). No `Affixes.cs`, no `MonsterStats`/`CombatRewards` affix hooks in M5. | **T2.3 SKIPPED** (§8) |
| 8 | Flee/guard/TP-regen + battle view | **Confirmed**: flee = party average-Agi roll clamped `[0.05, 0.95]`; Guard ×0.5 incoming damage until the actor's next turn + 2 TP; no passive TP regen; battle view = §9 menu layout (D2). D14 rows: Attack/Skill/Spell/Guard/Flee/Item all enabled (Item enabled at M10 — consumable picker from the live stock, §9A); Skill/Spell open the current actor's ability list. | T4.1 consumes (§9) |
| D6 | Boss composition | **Single elite boss stands** (`ForBoss` = ONE `IsBoss` combatant: band-2 archetype × level multiplier × new `BossHpBonus` / `BossStatBonus`). Minions deferred to M7 D5 (catalog-only unless M7 activates composition). T1.5's pinned Verify is unchanged. | T2.2 constants (§7) |

---

## 2. Damage formulas (item 1)

All formulas live in `DamageModel` (`CombatEngine.cs`). Effective stats = current stats after Curse (§3): `effAtk/effDef/effMDef`. `Attack` is the power-100% physical case of the same pipeline.

**Hit roll (physical and magical, Attack and abilities):** `evasionPool = attacker.Hit + targetEva`; `targetEva = target has Freeze ? 0 : target.Eva`; `hitChance = pool > 0 ? ClampChance(attacker.Hit / pool) : ChanceFloor`; one `rng.Chance(hitChance)` draw. MISS ends the strike (no damage/status; log contains `MISS`).

**Crit roll (only on a hit):** one `rng.Chance(critChance)` draw; `critChance = min(CritChanceCeil, max(0, ClampChance0..CritCeil)(Crt × CritChancePerCrtPoint + bonusPoints/100.0))`. A crit multiplies raw damage by `CritMultiplier` and adds `CRITICAL!` to the log.

**Physical raw:** `max(MinDamage, effAtk × powerPercent/100.0 − effDef)`. Power 100% (`Attack`) is identical to M1's `max(MinDamage, Atk − Def)`.

**Magical raw (spells with Element = null or element):** `max(MinDamage, effMDef × powerPercent/100.0 − effMDefTarget)`. Caster MDef (`Int+Wis` derived) is the magic power; target MDef is magic defense.

**Mitigation:**
- Physical: `1 − clamp((Slash+Blunt+Pierce)/3, 0, PhysicalResistanceCapPercent)/100` (existing).
- Magical with Element `fire|ice|volt|holy|dark`: `1 − clamp(resist[Element], 0, ElementalResistanceCapPercent)/100`.
- Magical with Element `null` (arcane): `1.0` (no resistance axis).

**Guard:** if the target's guard flag is set, `× GuardMultiplier` (0.5). **Final:** `FinalDamage = max(MinDamage, round(damage, AwayFromZero))`; target `Hp -= finalDamage` (may overshoot below 0 — dead = Hp ≤ 0).

**Heal (spell):** `amount = max(1, round(effMDef × powerPercent/100.0, AwayFromZero))`; `target.Hp = min(target.MaxHp, target.Hp + amount)`. Heals target living allies only (dead targets invalid); never draw RNG.

---

## 3. Status effects (item 2)

**Vocabulary** (`StatusEffectKind`, `StatusEffects.cs`): exactly `Stun, Freeze, Burn, Poison, Curse`. Statuses are engine-internal per-index state (not on `Combatant`, never persisted, cleared at battle end; cleared when a combatant dies). `ActiveStatus` record: `(StatusEffectKind Kind, int RemainingTurns)`.

| Status | Duration (turns of the afflicted actor) | Effect | Resist axis |
|---|---|---|---|
| Stun | 1 | Skips its next turn (loses the action; `partyPolicy` not called; enemies do not act). Log `Status` entry `"{name} is stunned and loses the turn"`. | Volt |
| Freeze | 1 | Skips its next turn (same as Stun) **and** its Eva is treated as 0 in all hit rolls against it while active; log `"{name} is frozen and loses the turn"`. | Ice |
| Burn | 3 | At turn start takes `max(1, round(MaxHp × 0.05, AwayFromZero))` damage, duration −1; log `"{name} suffers {n} burn damage"`. | Fire |
| Poison | 4 | At turn start takes `max(1, round(MaxHp × 0.04, AwayFromZero))` damage, duration −1; log `"{name} suffers {n} poison damage"`. | none (0) |
| Curse | 3 | While active: `effAtk/effDef/effMDef = round(stat × 0.75, AwayFromZero)` in the damage/heal formulas; duration −1 at end of the afflicted actor's turn (acting or skipped). | Dark |

**Application (abilities only):** for each `(target, status)` in the ability's `Statuses` list order, after that target's damage/heal resolved and only if the target is still alive: `chance = baseChance × (1 − clamp(axisResist, 0, 90)/100)` clamped `[0,1]`; **always** draw `rng.Chance(chance)` (even at 0 or 1 — fixed draw order). Success sets remaining = `Math.Max(currentRemaining, duration)` (non-stacking refresh). Log adds the status name (`Stunned` / `Frozen` / `Burned` / `Poisoned` / `Cursed`) or `resisted`.

**Turn-start / turn-end order.** For each living actor in initiative order (after guard clears — guard clears at the start of the actor's turn even if the turn is skipped):
1. Burn tick (damage, duration −1, log).
2. Poison tick (damage, duration −1, log).
3. If `Hp ≤ 0`: the actor dies now; **end conditions are checked immediately** (last enemy dead → `Victory`; last party member dead → `Defeat`); no action and no end-of-turn step for the dead actor.
4. If Freeze active: duration −1, log, skip action. Else if Stun active: duration −1, log, skip action. (Freeze checked first; a skipped actor consumes no other RNG.)
5. Otherwise the actor acts (existing player policy / enemy AI / ability resolution).
6. End of turn (living actors only, acted or skipped): if Curse active, duration −1; remove statuses at 0.

**Cathedral hook:** curses are battle-scoped and never reach the town (no `Character`/save change). The `CathedralScene` "Remove curses" row stays as shipped (M2 D6 disabled row); persistent curses arrive with M7's Cursed affix (D10, §8).

**API (`Combat/StatusEffects.cs`, new):** `public enum StatusEffectKind`; `public record ActiveStatus(StatusEffectKind Kind, int RemainingTurns)`; `public static class StatusEffects` with the constants block (`StunDuration = 1`, `FreezeDuration = 1`, `BurnDuration = 3`, `PoisonDuration = 4`, `CurseDuration = 3`, `BurnTickPercent = 5`, `PoisonTickPercent = 4`, `CurseStatMultiplier = 0.75`, `StatusResistCapPercent = 90`), pure helpers (`TickDamage`, `ApplicationChance`, `CurseModifier`, `ResistAxis`), and the ability table types of §5 in the same file (`AbilityKind`, `AbilityTarget`, `AbilityEffect`, `StatusApplication`, `AbilityDef`, `CombatAbilities`).

---

## 4. Enemy AI (item 3)

Confirmed unchanged: enemies take only the Attack action each turn; the target is `rng.Pick` over living party members (one draw, `PartyTargetIndex`). Enemies have `ClassId = null`, never use Skill/Spell, never apply statuses. No new enemy-AI code.

---

## 5. Skills/spells + TP economy (item 4)

**Action model (`CombatEngine.cs` / `CombatModels.cs` edits):**
- `BattleActionKind` gains `Skill` and `Spell` (Attack/Guard/Flee unchanged; Item was deferred in M5 and appended by M10 — see §9A).
- `BattleAction` gains a trailing optional `string? AbilityId = null` (existing 2-arg constructions compile unchanged) and (M10) a trailing optional `string? ItemId = null`.
- `Combatant` gains trailing optional `string? ClassId = null, int Level = 0`; `Combatant.FromCharacter` populates `ClassId = c.ClassId`, `Level = c.Level`; `MonsterStats` leaves defaults (`null`, `0`).
- `CombatAbilities.All` (27 `AbilityDef`s, exact table below) is the single resolution table, keyed by `Id`; `CombatAbilities.ForClass(classId, level)` returns the `ClassDef.Skills` whose `MinLevel ≤ level`, mapped to `AbilityDef` in `ClassDef.Skills` order. Tests assert `MinLevel`/`TpCost` equal `ClassTree`'s `SkillDef` and every `SkillDef` has an entry.

**Validation (player actor, Skill/Spell):** `AbilityId` null/unknown → `ArgumentException` naming it; ability kind mismatch (Skill action with a Spell ability or vice versa) → `ArgumentException`; ability not in the actor's class skills or `actor.Level < MinLevel` → `ArgumentException`; `actor.Tp < TpCost` → `InvalidOperationException` naming actor + cost. On success deduct Tp (`Tp = Tp − TpCost`, never negative) before effects.

**Ability table** (`Statuses`: base chance, applied in order; `Flags`: `SelfGuard` = actor gains guard state until its next turn (no TP gain); `GrantGuard` = listed targets gain guard (no TP gain); `Cleanse` = removes all active statuses on each target; `+25 crit` = +25 percentage points to crit chance capped at `CritChanceCeil`; `2 hits` = two sequential hit/crit/damage resolutions vs the same target, stop if it falls).

| Id | Class | Kind | MinLv | TP | Target | Effect | Power% | Element | Statuses | Flags |
|---|---|---|---|---|---|---|---|---|---|---|
| power_slash | fighter | Skill | 1 | 3 | Enemy | Damage | 150 | — | — | — |
| arcane_bolt | mage | Spell | 1 | 4 | Enemy | Damage | 110 | arcane | — | — |
| mend | acolyte | Spell | 1 | 3 | Ally | Heal | 100 | — | — | — |
| cheap_shot | rogue | Skill | 1 | 2 | Enemy | Damage | 100 | — | Poison 50% | — |
| riposte | fencer | Skill | 5 | 4 | Enemy | Damage | 130 | — | — | SelfGuard |
| duelist_flurry | fencer | Skill | 8 | 6 | Enemy | Damage | 70 | — | — | 2 hits |
| cover | knight | Skill | 4 | 3 | AllAllies | Support | — | — | — | GrantGuard |
| rune_seal | runemaster | Spell | 5 | 5 | Enemy | Damage | 80 | arcane | Stun 60% | — |
| rune_burst | runemaster | Spell | 9 | 7 | Enemy | Damage | 160 | volt | — | — |
| hex | warlock | Spell | 5 | 4 | Enemy | Support | — | — | Curse 100% | — |
| plague_touch | warlock | Spell | 9 | 6 | Enemy | Damage | 80 | dark | Poison 80% | — |
| holy_aegis | cleric | Spell | 5 | 5 | Ally | Heal | 150 | — | — | GrantGuard |
| bless | cleric | Spell | 8 | 4 | Ally | Heal | 50 | — | — | Cleanse |
| holy_smite | inquisitor | Spell | 5 | 4 | Enemy | Damage | 150 | holy | — | — |
| turn_undead | inquisitor | Spell | 9 | 6 | AllEnemies | Damage | 70 | holy | Stun 40% | — |
| aimed_shot | marksman | Skill | 5 | 4 | Enemy | Damage | 120 | — | — | +25 crit |
| volley | marksman | Skill | 9 | 6 | AllEnemies | Damage | 80 | — | — | — |
| set_trap | thief | Skill | 5 | 3 | Enemy | Damage | 70 | — | Stun 60% | — |
| pick_pocket | thief | Skill | 8 | 1 | Enemy | Damage | 50 | — | Curse 50% | — |
| flawless_riposte | duelist_sovereign | Skill | 12 | 7 | Enemy | Damage | 140 | — | — | SelfGuard |
| divine_guard | paladin | Skill | 12 | 6 | AllAllies | Heal | 50 | — | — | GrantGuard |
| arcane_storm | archmage | Spell | 14 | 10 | AllEnemies | Damage | 140 | volt | — | — |
| soul_rot | grand_warlock | Spell | 14 | 9 | Enemy | Damage | 100 | dark | Burn 80%, Poison 80% | — |
| mass_heal | bishop | Spell | 13 | 8 | AllAllies | Heal | 100 | — | — | — |
| banishment | templar | Spell | 14 | 8 | Enemy | Damage | 190 | holy | — | — |
| true_shot | sharpshooter | Skill | 15 | 7 | Enemy | Damage | 170 | — | — | +25 crit |
| shadow_step | shadowmaster | Skill | 13 | 5 | Enemy | Damage | 110 | — | — | SelfGuard |

`AbilityDef(string Id, string Name, AbilityKind Kind, int MinLevel, int TpCost, AbilityTarget Target, AbilityEffect Effect, int PowerPercent, string? Element, int Hits = 1, int CritBonusPoints = 0, IReadOnlyList<StatusApplication>? Statuses = null, bool GrantGuard = false, bool SelfGuard = false, bool Cleanse = false)`; `StatusApplication(StatusEffectKind Kind, double BaseChance)`.

**Target rules:** `Enemy` = one living enemy named by `TargetId` (null/unknown/dead → seeded `rng.Pick(livingEnemies)`, same fallback as Attack); `Ally` = one living party member named by `TargetId` (null/unknown/dead → the actor itself, **no RNG draw**); `Self` = actor; `AllEnemies` = living enemies at action start in input order; `AllAllies` = living party members at action start in input order. Affected targets are logged in that order; `Cleanse`/`GrantGuard` apply to each target; damaging/status effects apply only to targets still living after each resolution.

**Fixed draw order (document in `CombatEngine.cs` header):** existing initiative draws unchanged → per action: target fallback `rng.Pick` if needed → per target in target order: hit roll (damaging effects only) → on hit, crit roll (damaging only) → on hit, damage applied → per status in `Statuses` order, one `rng.Chance` draw (Support skips hit/crit). Heals, guards, cleanse draw no RNG. Status ticks draw no RNG.

**Log:** Action = `"Skill"` / `"Spell"`; Detail = `"{actor.Name} uses {ability.Name}"` + per target `" on {target.Name}: ..."` (single target) or `": {target1.Name} {result}; {target2.Name} {result}"` (multiple); result tokens: `MISS`, `{damage} damage` (+ ` CRITICAL!` if crit), `+{amount} HP`, status names/`resisted`, `guarded`, `cleansed`. Status ticks/skips: Action = `"Status"`.

**`BattleSession` (T2.1 edits):** shares the new turn-start/end + ability resolution through `internal` engine helpers (no duplicated logic); `Submit` accepts Skill/Spell actions (with `AbilityId`); status ticks and skipped turns (enemy, player, stunned/frozen) auto-resolve without pausing — it pauses only for a living, non-skipped player actor; adds `public IReadOnlyList<ActiveStatus> StatusesOf(string combatantId)` (enum order; empty for dead; unknown id → `ArgumentException` naming it). A scripted Skill/Spell policy run through `Submit` must equal `Simulate` byte-for-byte.

**TP economy:** Guard is the only in-battle TP gain (`+2`, capped at MaxTp; existing). No per-round/per-step passive regen (D11 confirmed; "slow in dungeons" = Guard-driven). TP spent persists through the battle via `FinalState` (`CombatFlow.ResolveOutcome` unchanged); Inn rest refills to MaxTp (M2 shipped). Monsters have `Tp = MaxTp = 0`.

---

## 6. Participation XP (item 5)

Confirmed unchanged (D12): equal split among active members in `CombatFlow.ResolveOutcome`'s victory branch — `rewards.Xp / party.Active.Count`, integer division, remainder dropped. No participation tracking; `CombatFlow` is untouched by Phase 2.

---

## 7. Difficulty tuning (item 6) — exact T2.2 constants

Constants blocks ONLY (`CombatEngine.cs` `DamageModel`, `MonsterStats.cs`, `CombatRewards.cs`); formulas, draw order and signatures unchanged. `Progression`, `LevelScaling`, `CombatFlow` are not retuned in M5.

**`DamageModel` (CombatEngine.cs):** `CritChancePerCrtPoint = 0.005` (was 0.01 — level-10 fencer Crt 48 → 24% rather than the 50% cap; crit stays exciting, not constant). Unchanged: `ChanceFloor = 0.05`, `ChanceCeil = 0.95`, `CritChanceCeil = 0.5`, `CritMultiplier = 2.0`, `PhysicalResistanceCapPercent = 90`, `GuardMultiplier = 0.5`, `GuardTpGain = 2`, `MinDamage = 1`, plus T2.1's `ElementalResistanceCapPercent = 90`.

**`MonsterStats`:**

| Band / constant | Old | New | Rationale |
|---|---|---|---|
| Band0 Hp / Atk / Def | 12 / 4 / 2 | **22 / 9 / 3** | Lv-3 vermin take 2 hits from a Lv-1 fighter (Atk 17) and deal 2–5 damage vs Lv-1 Def 4–7 instead of the 1-damage floor. |
| Band0 MDef / Hit / Eva / Crt / Agi | 1 / 55 / 5 / 2 / 4 | **2 / 60 / 5 / 3 / 5** | Monster Hit 60 keeps ~90% hit vs Lv-1 Eva 7; MDef 2 gives arcane_bolt (MDef 14 → 13 dmg) a 2-cast kill. |
| Band1 (all) | 20 / 7 / 4 / 2 / 60 / 8 / 3 / 6 | **46 / 16 / 7 / 4 / 65 / 8 / 5 / 7** | Lv 10–19 band: survives 2 hits at Lv 10, threatens Lv-10 Def 19 with 7/hit; strict band0 < band1 < band2 ordering. |
| Band2 (all) | 32 / 11 / 7 / 3 / 65 / 10 / 4 / 8 | **78 / 23 / 12 / 6 / 70 / 11 / 7 / 9** | Lv 20+ band: multi-round mobs; Atk 23 ×1.6–3.4 multiplier is dangerous but heal/guard-answerable. |
| `BossHpBonus` (new; Band2.Hp only) | (was shared ×2.0) | **3.0** | Single elite boss has a real multi-round HP pool (Lv 21: ~562 HP) while its damage stays party-survivable. |
| `BossStatBonus` (Atk/Def) | 2.0 | **1.4** | Decouples boss durability from lethality: Lv-21 boss Atk ~77 (not one-shotting a Lv-12 mage), still ≥ band-0 members at levels 5/15/30/60. |
| `ElementalResistanceMagnitude` | 2 | **10** | Theme-hook resistances are a noticeable 10% on casters matching the theme. |

Formula for `ForBoss`: `Hp = round(Scale(Band2.Hp, level) × BossHpBonus)`, `Atk`/`Def` = `round(Scale(Band2.Atk/Def, level) × BossStatBonus)` (constants block + these three lines only).

**`CombatRewards`:** `XpBase = 12` (was 8), `XpPerLevel = 12` (was 4) → total pool `12 + 12 × dungeonLevel` (Lv 3: 48, Lv 30: 372; ~4 early battles per level for a 4-member party). Unchanged: `GoldBaseMin = 10`, `GoldBaseMaxExclusive = 41` (prices unchanged — M7 T2.2 owns the gold band), `ItemCountMaxExclusive = 3`, `ItemStackQty = 1`, `TpkGoldDivisor = 10` (10% TPK, owner-confirmed). Linear xp shape stays (constants only); `m7.md` T2.2 retunes the curve against its balance pass.

**Invariants that MUST stay green:** guard exactly halves (`guarded × 2 == unguarded`); crit/miss both occur across 50 seeds; chance clamp `[0.05, 0.95]`; band0 < band1 < band2 strict at equal level; level 15 → 25 strict Hp/Atk/Def growth, flat fields equal across levels; hook resistances >0 on-axis, 0 off-axis; boss single elite, id/name from `BossDef`, stats ≥ same-level band0 member at levels 5/15/30/60; rewards positive and strictly increasing with level, loot from theme pool, fixed draw order (gold → item count → picks), TPK anchors 1000→100 / 99→9 / 0→0; `CombatFlowTests` scenarios reachable (no-death Victory vs crypt band0 @ Lv 3 within seeds 1–50; total-wipe Defeat vs @ Lv 100 within 1–50; byte-identical same-seed files; maps untouched); M1Acceptance sims all terminate.

---

## 8. Affix activation + placement (item 7) — DEFERRED TO M7 (D10 confirmed)

Per the owner's confirmed default D10: **affixes (§15.9) are deferred to M7.** M7's T4.4 takes the full system: the 12-affix table, seeded roll (campaign seed + spawn index), theme weighting, stat/resistance/behavior effects, bonus loot, and presentation (prefix, tint/particles/aura, log line, status chips). **T2.3 is SKIPPED** — record the skip in the phase-1 handoff; no `Affixes.cs`, no affix hooks in `MonsterStats`/`DungeonBattleFlow`/`CombatRewards` in M5. The M5 status vocabulary (§3: Curse/Burn/Poison/Stun/Freeze) and ability hooks are the extension points M7's behavioral affixes (Infernal/Glacial/Tempest/Venomous/Cursed) will reuse. `m7.md` D5: `BossDef` minion/loot fields land catalog-only (no `MonsterStats.ForBoss` wiring) unless M7 activates its own composition.

---

## 9. Flee / guard / TP-regen confirmation + battle view (item 8)

- **Flee:** party-level `AverageLivingAgi / (partyAgi + enemyAgi)` clamped `[0.05, 0.95]`; success → `Fled` immediately; failure spends the turn. Unchanged (D11).
- **Guard:** ×0.5 incoming damage until the actor's next turn start + `+2 TP` (capped at MaxTp). Unchanged (D11).
- **TP regen:** Guard is the only in-battle gain; no passive dungeon regen; full on Inn rest (M2). Confirmed.
- **Battle view (D2):** §9 menu-based layout (turn-order dots, enemy strip, action menu, per-actor colored log, boss banner with HP bar, status chips). Status chips render from `BattleSession.StatusesOf(id)` when T2.1 has landed (D14).
- **Menu rows (D14, pass outcome; Item enabled at M10 — §9A):** six rows Attack / Skill / Spell / Guard / Item / Flee — all enabled. Skill/Spell open a submenu of `CombatAbilities.ForClass(CurrentActor.ClassId, CurrentActor.Level)` with TP cost shown; entries the actor cannot afford render gray. **Item** opens the consumable picker built from the session's live remaining stock (name, quantity, effect summary; empty state `"(no items)"`), then the ally target picker over the living party — see §9A for the effect table, consumption contract and persistence delta. BattleScene (`T4.1`) consumes this; Esc still never exits battle.

### 9A. Item use (M10 T10.1/T10.2; D-M10-1)

- **Effect schema (D-M10-1):** a separate deterministic Core table `Combat/ConsumableEffects.cs` keyed by catalog item id — `ItemDef`/saves unchanged. One row per `ItemCatalog` `Type == "consumable"` entry:
  | Id | Effect |
  |---|---|
  | `minor_healing_herb` | heal 12 HP (flat) |
  | `potion_minor_heal` | heal 8 HP + 25% MaxHp |
  | `chalk_of_warding` | grant guard (×0.5 incoming until the target's next turn start; no TP gain) |
  | `fire_remedy` | cure Burn + heal 8 HP |
  | `warming_salve` | cure Freeze + restore 4 TP |
- **Resolution (`CombatEngine.ResolveItem`, shared by Simulate and BattleSession):** validate actor (player only), `ItemId` (known catalog consumable with an effect row), held stock and target BEFORE any mutation or RNG draw. A null `TargetId` targets the actor; any provided target id must name a living party member (unknown/dead/enemy → `ArgumentException`). Each use consumes one unit and spends the turn (end-of-turn step + enemy turns follow); items draw **no RNG**. Log entry: Action `"Item"`, Detail `"{actor} uses {item} on {target}: {tokens}"` — tokens `+{n} HP`, `+{n} TP`, `cured {Status}`, `guarded`, or `no effect`.
- **Consumption delta:** `BattleRequest.Items` carries the battle-scoped stock (copied); `BattleSession.RemainingItems`/`ConsumedItems` expose live snapshots; `BattleResult.ConsumedItems` (trailing optional, null when nothing used) aggregates consumed stacks by item id in first-use order. `CombatFlow.ResolveOutcome` removes `ConsumedItems` from the persisted inventory on EVERY outcome (before victory rewards / the defeat TPK penalty / the no-change fled branch), so `inventory.json` reflects consumables used through victory, flee and TPK.
- **BattleScene:** Item enabled; consumable picker from `session.RemainingItems` (live counts; empty state `"(no items)"`, Esc returns to menu); ally target picker over the living party; log line + heal/TP floaters (log-driven); DiveScene passes the persisted `inventory.Items` snapshot into the bullet; consumption persists via `BattleResult.ConsumedItems` → `CombatFlow.ResolveOutcome`. Earlier M5 test pin of the enum updated (owner-approved deviation: M5 D14 "no Item member" superseded).

---

## 10. Scope / non-goals for Phase 2

T2.1 edits: `Combat/StatusEffects.cs` (new), `Combat/CombatModels.cs` (Combatant trailing optional `ClassId`/`Level` + `FromCharacter`), `Combat/CombatEngine.cs`, `Combat/BattleSession.cs`; tests appended to `CombatEngineTests.cs` and `BattleSessionTests.cs` (no new suite file — suite count stays 39; T5.1 stays the 40th). T2.2 edits: the `DamageModel`/`MonsterStats`/`CombatRewards` constants blocks; tests appended to `CombatEngineTests.cs` and `MonsterStatsTests.cs`. No code outside these files; no save-schema change; no UI edits (BattleScene follows in T4.1). Determinism: one `SeededRng(request.Seed)` per battle; fixed draw order documented in `CombatEngine.cs`; existing all-Attack/Guard/Flee battles remain byte-identical to pre-Phase-2 for the same seed.

---

## 11. Acceptance list — verbatim T2.x cards

### T2.1 — Status effects + skill/spell tables (per `docs/design/combat.md`)

- **Files:** `src/LlmRpg.Core/Combat/StatusEffects.cs` (new), `src/LlmRpg.Core/Combat/CombatModels.cs` (edit), `src/LlmRpg.Core/Combat/CombatEngine.cs` (edit), `src/LlmRpg.Core/Combat/BattleSession.cs` (edit), `tests/LlmRpg.Core.Tests/CombatEngineTests.cs` (append), `tests/LlmRpg.Core.Tests/BattleSessionTests.cs` (append). No new suite file.
- **Do:** implement §2–§5 of `docs/design/combat.md` exactly: `StatusEffects.cs` vocabulary/durations/constants/helpers + 27-row ability table + `ForClass`; `Combatant` trailing optional `ClassId`/`Level` populated by `FromCharacter`; `BattleActionKind` + `Skill`/`Spell`; `BattleAction` trailing optional `AbilityId`; status state + turn-start/end hooks + ability resolution shared by `Simulate` and `BattleSession`; `BattleSession.StatusesOf`; `DamageModel.ElementalResistanceCapPercent = 90`; header draw order documented. Do NOT add Item, edit `CombatFlow`, persist statuses, or touch UI.
- **Verify (all must pass; append to existing suites):**
  1. **Ability table consistency:** `CombatAbilities.All.Count == 27`; every `ClassDef.Skills` `SkillDef` across `ClassTree.All` maps to exactly one `AbilityDef` with equal `MinLevel` and `TpCost`; every `AbilityDef` has a known `Kind`/`Target`/`Effect`; `ForClass(classId, level)` returns the class's abilities in `ClassDef.Skills` order (all 20 classes pass, none throws); unknown class id throws `KeyNotFoundException`; `Kind` is `Skill` for fighter/rogue-line abilities and `Spell` for mage/acolyte-line abilities.
  2. **Combatant projection:** `FromCharacter` sets `ClassId = c.ClassId`, `Level = c.Level`; `MonsterStats.ForParty/ForBoss` combatants have `ClassId == null`, `Level == 0`; `FromCharacter` remains deterministic (equal characters → equal combatants); existing `MonsterStatsTests` assertions unchanged.
  3. **Action vocabulary:** `Enum.GetValues<BattleActionKind>` was exactly {Attack, Guard, Flee, Skill, Spell} (no Item) at M5; M10 appends `Item` → {Attack, Guard, Flee, Skill, Spell, Item} (existing values unchanged — superseded pin, §9A); earlier 2-arg `BattleAction` constructions compile and behave identically; all pre-existing `CombatEngineTests`/`BattleSessionTests` pass unchanged (Attack/Guard/Flee all-Attack battles byte-identical to pre-T2.1 for the same seed).
  4. **Validation/errors:** Skill/Spell with null or unknown `AbilityId` → `ArgumentException` naming the id; kind mismatch → `ArgumentException`; ability not in actor's class or `actor.Level < MinLevel` → `ArgumentException`; `Tp < TpCost` → `InvalidOperationException` naming actor and cost; valid ability deducts `TpCost` exactly (never below 0) before effects; enemy actors never resolve abilities.
  5. **Physical/magical formulas:** `Attack` (power 100) reproduces the M1 damage exactly (no-crit/no-resist/no-guard setup); `power_slash` (150%) deals `max(1, round(Atk×1.5 − Def))` then crit/mitigation/guard/floor via the shared pipeline; `arcane_bolt` uses `max(1, round(MDef×1.1 − target.MDef))` and ignores all elemental resistances (element null); `holy_smite` (150% holy) is reduced by target Holy resistance (50 Holy → halves; 90 cap); crit multiplies by `CritMultiplier` and logs `CRITICAL!`; a MISS logs `MISS` and applies no damage/status; guarded ability damage is exactly halved (`guarded × 2 == unguarded` on an even raw hit); `MinDamage = 1` floor holds.
  6. **Targeting/multi-hit/AoE:** `duelist_flurry` resolves 2 hit rolls (per-hit crit) vs the same target and stops if it falls; `volley`/`turn_undead`/`arcane_storm` resolve every living enemy in input order; Enemy-target null/unknown/dead `TargetId` falls back to a seeded living-enemy re-pick; Ally-target null/unknown/dead `TargetId` falls back to the actor itself with no RNG draw; Heal caps at `MaxHp`; dead allies are never healed and dead enemies never take statuses; `AllAllies`/`AllEnemies` snapshot living targets at action start.
  7. **Healing/support/guards:** `mend` heals `max(1, round(effMDef × 1.0))` capped at MaxHp; `mass_heal` heals every living ally; `bless` heals 50% and clears all statuses on the target; `cover` sets guard on every living ally with no TP gain; `holy_aegis` heals 150% and guards the healed ally; `riposte`/`flawless_riposte`/`shadow_step` grant self-guard after damage; `divine_guard` heals all living allies 50% and guards them; `hex` applies Curse only (no damage).
  8. **Status vocabulary/scope:** `StatusEffectKind` is exactly {Stun, Freeze, Burn, Poison, Curse}; durations 1/1/3/4/3; non-stacking refresh (`max` remaining); every pre-existing all-Attack battle produces zero statuses; statuses never appear in `FinalState` or persisted files; no `Character`/save-schema change.
  9. **Turn-start/end order & DoT death:** at a living actor's turn start: guard clears → Burn ticks (5% MaxHp, min 1, duration −1, `Status` log) → Poison ticks (4% MaxHp, min 1, duration −1, `Status` log) → death from tick checks Victory/Defeat immediately and logs no action → Freeze skips (duration −1, log) else Stun skips (duration −1, log) → skipped player actors never invoke `partyPolicy`, skipped enemies never draw `PartyTargetIndex` → end-of-turn Curse duration −1 (acted or skipped). A Curse applied with 3 turns affects exactly 3 of the afflicted actor's turns and reduces effective Atk/Def/MDef by ×0.75 (rounded away from zero) in damage/heal formulas; expiry restores them.
  10. **Freeze/Stun semantics:** while Freeze active, a target's Eva is treated as 0 in hit rolls against it; Stun has no Eva effect; both lose one action and both clear guard + tick DoTs on the skipped turn; Freeze checked before Stun.
  11. **Application chance/resistance:** `chance = base × (1 − clamp(axisResist,0,90)/100)`, axis axes Volt (Stun), Ice (Freeze), Fire (Burn), Dark (Curse), none (Poison); the `rng.Chance` draw is consumed for every (target, status) pair even at 0 or 1; 100% base at 0 resist always applies; 90 resist caps at 10% of base; `BattleSession.StatusesOf(id)` returns active statuses in enum order with remaining turns, empty for dead, throws `ArgumentException` naming unknown ids; logs carry the status names or `resisted`.
  12. **Determinism + session parity:** same request + same scripted Skill/Spell policy → byte-identical `BattleResult` across runs; a scripted Skill/Spell playthrough driven via `BattleSession.Submit` equals `CombatEngine.Simulate` with the same policy (outcome/rounds/log/FinalState identical); the single `SeededRng(request.Seed)` stream and fixed draw order (target re-pick → per target: hit → crit on hit → statuses in list order) are documented in the `CombatEngine.cs` header.
  13. **Regression:** `CombatFlowTests`, `M1AcceptanceTests`, `MonsterStatsTests` and all other suites stay green unchanged; full suite green (**39 suites** — appends only); build green (0 warnings).

### T2.2 — Constants retune (per `docs/design/combat.md`)

- **Files:** `src/LlmRpg.Core/Combat/CombatEngine.cs` (`DamageModel` constants), `src/LlmRpg.Core/Combat/MonsterStats.cs` (band/boss/resistance constants + the `BossHpBonus`/`BossStatBonus` split lines), `src/LlmRpg.Core/Combat/CombatRewards.cs` (xp constants), `tests/LlmRpg.Core.Tests/CombatEngineTests.cs` (append), `tests/LlmRpg.Core.Tests/MonsterStatsTests.cs` (append). Constants ONLY; no signature/formula/draw-order change.
- **Do:** apply §7 exactly: `CritChancePerCrtPoint = 0.005`; Band0 `22/9/3/2/60/5/3/5`, Band1 `46/16/7/4/65/8/5/7`, Band2 `78/23/12/6/70/11/7/9` (Hp/Atk/Def/MDef/Hit/Eva/Crt/Agi); `BossHpBonus = 3.0`, `BossStatBonus = 1.4`; `ElementalResistanceMagnitude = 10`; `XpBase = 12`, `XpPerLevel = 12`. Leave all other constants as listed "unchanged" in §7. Header/constant comments updated with the rationale.
- **Verify (all must pass; append invariants only to existing suites):**
  1. **All existing invariant tests stay green unchanged:** `CombatEngineTests` (outcomes reachable, guard halves exactly, Guard TP +2/cap, chance clamp, crit & miss markers across 50 seeds, initiative order/ties, degenerate inputs, rewards scale/determinism/pool membership, TPK anchors); `MonsterStatsTests` (band0 < band1 < band2 Hp/Atk/Def at equal level, Lv 15→25 strict Hp/Atk/Def growth, flat fields equal across levels, hook resistances positive on-axis/zero off-axis, boss single elite named from `BossDef`, boss ≥ band0 member at levels 5/15/30/60, ids/errors); `CombatFlowTests` (same-seed determinism and byte-identical files, no-death Victory vs crypt band0 @ Lv 3 within seeds 1–50, total-wipe Defeat @ Lv 100 within 1–50, maps untouched); `BattleSessionTests`; `M1AcceptanceTests` (all sims terminate).
  2. **DamageModel invariants:** `CritChance(0) == 0`; `CritChance` strictly increases with Crt until the `CritChanceCeil` cap; `CritChance(500) == CritChanceCeil`; `ClampChance` stays within `[ChanceFloor, ChanceCeil]`; Guard invariant `guarded × 2 == unguarded` on an even scripted hit; `MinDamage ≥ 1` floor on a fully mitigated hit.
  3. **MonsterStats invariants at the new bands:** band ordering at levels {3, 15, 30}; level 15 → 25 strict growth on Hp/Atk/Def for every party; boss Hp/Atk/Def ≥ same-level band0 member at levels {5, 15, 30, 60}; all 3 themes × 9 parties × 9 bosses resolve; `ForParty`/`ForBoss` deterministic (equal inputs → equal combatants); all existing `CheckHookResistances` assertions pass.
  4. **CombatRewards invariants:** xp positive for every dungeon level 1..100 and strictly increasing (Xp(30) > Xp(3), Xp(100) > Xp(30)); gold positive; loot count 0–2 from the theme pool; fixed draw order unchanged (gold base → item count → picks); same seed → equal triple; TPK `gold / 10` anchors (1000→100, 99→9, 0→0, negative throws).
  5. **Determinism:** same request/policy → identical results before/after retune; no wall-clock/`System.Random`/GUIDs; full suite green (**39 suites**); build green (0 warnings).

### T2.3 — Affix engine side (§15.9): **SKIPPED per D10**

- **Status:** SKIPPED (owner-confirmed 2026-12-24). Affixes are deferred to M7 (`m7.md` D6 fallback / T4.4): M7 owns the 12-affix table, seeded roll (campaign seed + spawn index), theme weighting, stat/behavior effects, bonus loot, and presentation. M5 ships no `Combat/Affixes.cs` and no affix hooks in `CombatRewards`, `MonsterStats`, or `DungeonBattleFlow`. Record this skip in `docs/handoffs/m5-phase-1-handoff.md` (per `m5.md` §2.3/§6).
