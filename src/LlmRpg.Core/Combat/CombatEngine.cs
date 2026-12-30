using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Combat;

// Combat engine core (T3.2; design decisions D1/D5/D7, spec §9; M5 T2.1
// combat-pass mechanics per docs/design/combat.md §2–§5). Simulate runs the
// full deterministic round loop from ONE SeededRng(request.Seed) — every
// roll draws from the same stream in a FIXED order, so the same request +
// policy always yields a byte-identical BattleResult (the #1 requirement;
// no wall clock, no System.Random, no GUIDs). The engine ships the seeded
// initiative (§9 "AGI nudges order"), action resolution (Attack / Guard /
// Flee / Skill / Spell / Item; M10 T10.1 — consumable item use per
// ConsumableEffects.cs), the status-effect vocabulary
// (Stun / Freeze / Burn / Poison / Curse), the magic damage axis for
// spells, the 27-row ability table (StatusEffects.cs), the outcome rules
// and the FinalState snapshot. ALL tunables live in the single nested
// DamageModel constants block (T2.2 retuned it per docs/design/combat.md
// §7: CritChancePerCrtPoint = 0.005; the rest unchanged) plus the
// StatusEffects constants block.
//
// FIXED DRAW ORDER (the determinism contract — ONE SeededRng(request.Seed)
// stream): existing initiative draws unchanged (equal-Agi tie groups
// shuffled per round) → per action: target fallback rng.Pick if needed
// (enemy-target Attack/ability whose id is null/unknown/dead; enemy AI
// attack) → per target in target order: hit roll (damaging effects only) →
// on hit, crit roll (damaging only) → on hit, damage applied → M7 T2.4:
// when the attacker carries affix StatusHooks and the hit left the target
// alive, one rng.Chance application draw per hook in carrier-affix order
// then hook-list order → per status in the ability's Statuses list order,
// one rng.Chance draw (Support skips hit/crit). Heals, guards, cleanse and
// item use (M10) draw NO RNG; status ticks and skipped turns draw no RNG.
// Attack/Guard/Flee-only battles with UN-AFFIXED combatants consume exactly
// the pre-T2.1 draws (byte-identical results for the same seed — the affix
// carrier null means zero extra draws).
//
// AFFIX WIRING (M7 T2.4; spec §15.9, D6 — Affixes.cs consumption notes):
// battle prep stores the rolled affix ids in the Combatant AffixId1/
// AffixId2 carrier (max stack 2); the engine resolves them through
// Affixes.Find and consumes the behavioral/passive descriptors on top of
// the unconditional stats/resistances Affixes.Apply already folded in.
// - StatusHooks: on a landed attack hit that leaves the target alive, each
//   hook rolls rng.Chance(StatusEffects.ApplicationChance(BaseChance,
//   StatusEffects.ResistAxis(Status, target.Resistances))) in carrier then
//   list order and applies StatusEffects.Duration(kind) via ApplyStatus.
//   Attacks only (enemies never use abilities; players never carry affixes).
// - Enrage: while Hp < HpThreshold × MaxHp the bearer's effective Atk gains
//   AtkPercent% (rounded away from zero, before Curse) and its effective
//   Agi gains AgiPoints — applied deterministically at attack-damage
//   computation and at every initiative/order evaluation (no RNG).
// - FirstStrike: deterministic effective-Agi nudge
//   (DamageModel.FirstStrikeInitiativeNudge) in initiative/order evaluation
//   — no RNG.
// - DamageReductionPercent: passive incoming-damage reduction applied in the
//   damage-finalization path AFTER physical/elemental resistance mitigation
//   and guard, BEFORE FinalDamage rounding: factor = 1 − clamp(percent, 0,
//   DamageModel.DamageReductionCapPercent)/100 (multiplicative; both attacks
//   and damaging abilities).
// - BonusDamageElement + BonusDamagePercent (elemental affixes): the
//   bearer's outgoing Attack damage gains an ADDITIVE elemental component =
//   BonusDamagePercent% of the pre-mitigation (post-crit) base damage,
//   mitigated by the target's matching resistance axis via
//   DamageModel.ElementalMitigationFactor (combat.md §2); the physical base
//   keeps its normal physical mitigation. Guard and incoming damage
//   reduction then apply to the total. Multiple elemental affixes sum their
//   components.
// - UndeadBonusPercent (Radiant): STRUCTURALLY INERT in v1 — enemies target
//   only the player party (never undead) and Combatant carries no species/
//   creature-type hook to classify a target as undead; no taxonomy is
//   invented here, so the descriptor is consumed as a documented no-op and
//   stays reserved for a future target-typing hook.
// - Un-affixed combatants (AffixId1/2 null) resolve zero affixes and draw
//   ZERO extra values, keeping every pre-wiring seeded result byte-identical.
//
// WORKING COPIES: Combatant is immutable, so the engine keeps the battle
// state as working copies rebound with `with` expressions; dead = Hp ≤ 0
// (Hp is NOT floored at 0 — a lethal blow may overshoot). Guard state is
// ENGINE-INTERNAL (a per-index flag — the record carries no guard field):
// a guarding actor takes ×GuardMultiplier incoming damage until its NEXT
// turn start (guard clears at the start of the actor's turn even if the
// turn is skipped); GuardTpGain Tp is added when the guard is taken
// (capped at MaxTp). Status state is equally ENGINE-INTERNAL: one
// ActiveStatus list per working index (never on Combatant, never
// persisted), cleared when a combatant dies and at battle end.
//
// TURN ORDER (docs/design/combat.md §3): for each living actor in
// initiative order — guard clears at turn start → Burn tick (damage,
// duration −1, Status log) → Poison tick (damage, duration −1, Status log)
// → death from a tick checks Victory/Defeat immediately (no action, no
// end-of-turn step) → Freeze skips (duration −1, log) else Stun skips
// (duration −1, log) → otherwise the actor acts → end of turn (living
// actors only, acted or skipped): Curse duration −1, remove statuses at 0.
//
// INITIATIVE: each round orders the LIVING combatants by Agi DESCENDING (a
// stable sort — the input order breaks equal Agi pre-shuffle); ties are
// broken by shuffling each maximal run of EQUAL Agi IN PLACE with the
// seeded rng (the documented tie-break: the tied GROUP is shuffled, never
// the whole order — Agi-descending always holds). Dead actors are skipped
// every round — they never act.
//
// DEGENERATE INPUTS (documented placeholder rules): an empty — or fully
// dead — party is a total wipe → Defeat; empty enemies → Victory; both
// empty → Defeat (the wipe rule wins); MaxRounds ≤ 0 plays no round →
// Defeat. A stalemate (round > MaxRounds) counts as Defeat — a documented
// placeholder (D7); the §9 resolution (XP/loot, the TPK Cathedral penalty)
// lands with the M5 battle screen, not here.

/// <summary>
/// The outcome of a finished battle (spec §9 / T3.2): <see cref="Victory"/>
/// — every enemy fell; <see cref="Defeat"/> — the whole party fell, or the
/// round cap stalemate-d the battle out (the documented placeholder, D7);
/// <see cref="Fled"/> — the party's flee roll succeeded and the battle ended
/// immediately.
/// </summary>
public enum BattleOutcome
{
    /// <summary>All enemies are dead — the party wins (the §9 XP/loot resolution lands with the M5 battle screen).</summary>
    Victory,

    /// <summary>The whole party fell, or the battle stalemate-d past MaxRounds (documented placeholder — D7).</summary>
    Defeat,

    /// <summary>The party's AGI-based flee roll succeeded (§9) — the battle ends immediately.</summary>
    Fled,
}

/// <summary>
/// One combat log entry (spec §9 "colored battle log per actor", T3.2): one
/// entry per action taken — <see cref="Round"/> the 1-based round, <see
/// cref="ActorName"/> the acting combatant's name, <see cref="Action"/> the
/// action kind's name ("Attack" / "Guard" / "Flee") and <see cref="Detail"/>
/// the human-readable line: attack lines carry the damage number plus the
/// "MISS" / "CRITICAL!" markers (§9 feedback), guard lines the Tp regen and
/// flee lines the attempt's fate.
/// </summary>
/// <param name="Round">The 1-based round the action was taken in.</param>
/// <param name="ActorName">The acting combatant's name.</param>
/// <param name="Action">The action kind's name — "Attack", "Guard" or "Flee".</param>
/// <param name="Detail">The human-readable log line (markers: "MISS", "CRITICAL!").</param>
public record BattleLogEntry(int Round, string ActorName, string Action, string Detail);

/// <summary>
/// The inputs of one <see cref="CombatEngine.Simulate"/> battle (T3.2): the
/// deterministic <see cref="Seed"/> driving EVERY roll, the party and enemy
/// combatant lists (the T3.1 projections — the engine works on copies and
/// never mutates the inputs) and the round cap <see cref="MaxRounds"/>
/// (default 100; exceeding it stalemates the battle into a Defeat — the
/// documented placeholder).
/// </summary>
/// <param name="Seed">The battle seed — one <see cref="SeededRng"/> stream drives every roll.</param>
/// <param name="Party">The player combatants (never null).</param>
/// <param name="Enemies">The enemy combatants (never null).</param>
/// <param name="MaxRounds">The round cap — a battle past it stalemates into a Defeat.</param>
/// <param name="Items">
/// The battle-scoped item stock (M10 T10.1): the inventory stacks the party
/// brings into battle (null = no stock — Item actions then throw
/// <see cref="InvalidOperationException"/>). The engine works on its own
/// copy; the input is never mutated.
/// </param>
public record BattleRequest(
    long Seed,
    IReadOnlyList<Combatant> Party,
    IReadOnlyList<Combatant> Enemies,
    int MaxRounds = 100,
    IReadOnlyList<InventoryItem>? Items = null);

/// <summary>
/// The state handed to the party policy on each player actor's turn (T3.2):
/// the current <see cref="Round"/>, the acting combatant's working snapshot
/// (current Hp/Tp) and the LIVING party / enemy snapshots the policy may
/// target. The living lists always contain the acting combatant's side —
/// the engine never calls the policy when its side is empty (the end
/// conditions stop the battle the instant one is met).
/// </summary>
/// <param name="Round">The 1-based round the policy is being consulted in.</param>
/// <param name="Actor">The acting player combatant's working snapshot.</param>
/// <param name="LivingParty">The living party combatants (working snapshots).</param>
/// <param name="LivingEnemies">The living enemy combatants (working snapshots).</param>
public record BattleContext(
    int Round,
    Combatant Actor,
    IReadOnlyList<Combatant> LivingParty,
    IReadOnlyList<Combatant> LivingEnemies);

/// <summary>
/// The battle action vocabulary (M1 D5 + M5 T2.1 docs/design/combat.md §5 +
/// M10 T10.1 item use): <see cref="Attack"/> (the default physical
/// engagement), <see cref="Guard"/> (§9 "damage reduction, TP regen"),
/// <see cref="Flee"/> (§9 "AGI-based chance; failure = lose turn" —
/// party-level, player-only), <see cref="Skill"/> and <see cref="Spell"/>
/// (ability-table actions carrying a <see cref="BattleAction.AbilityId"/>)
/// and <see cref="Item"/> (M10 T10.1 — a consumable use carrying a
/// <see cref="BattleAction.ItemId"/> resolved through the
/// <see cref="ConsumableEffects"/> table). Existing numeric values are
/// unchanged (Item is appended).
/// </summary>
public enum BattleActionKind
{
    /// <summary>A physical attack on a targeted enemy.</summary>
    Attack,

    /// <summary>Brace — incoming damage halved until the actor's next turn, plus Tp regen.</summary>
    Guard,

    /// <summary>Attempt to flee (party-level AGI roll; failure spends the turn).</summary>
    Flee,

    /// <summary>A martial skill resolved through the combat ability table.</summary>
    Skill,

    /// <summary>A spell resolved through the combat ability table.</summary>
    Spell,

    /// <summary>Use a consumable item (M10 T10.1; carries <see cref="BattleAction.ItemId"/>).</summary>
    Item,
}

/// <summary>
/// One battle action decision (T3.2 + M5 T2.1 + M10 T10.1): the
/// <see cref="Kind"/> plus the target id the action names, the ability id
/// (for <see cref="BattleActionKind.Skill"/> / <see cref="BattleActionKind.Spell"/>)
/// and the item id (for <see cref="BattleActionKind.Item"/>). For Attack and
/// enemy-target abilities a null / unknown / dead <see cref="TargetId"/>
/// falls back to a seeded re-pick over the living enemies (equal ids
/// resolve to the first match in input order); for Ally-target abilities it
/// falls back to the actor itself with no RNG draw. For Item actions a null
/// <see cref="TargetId"/> targets the acting actor itself; a provided id
/// must name a living party member (an unknown/dead/enemy id throws
/// <see cref="ArgumentException"/> before state or RNG changes).
/// <see cref="TargetId"/> is null for Guard and Flee. <see cref="AbilityId"/>
/// and <see cref="ItemId"/> are trailing optional so every earlier
/// two-/three-argument construction compiles unchanged.
/// </summary>
/// <param name="Kind">The action to take.</param>
/// <param name="TargetId">The targeted combatant's id (null for Guard/Flee/Self and for the fallback).</param>
/// <param name="AbilityId">The ability id for Skill/Spell actions (null for Attack/Guard/Flee/Item).</param>
/// <param name="ItemId">The catalog consumable id for Item actions (null for all other kinds).</param>
public record BattleAction(BattleActionKind Kind, string? TargetId, string? AbilityId = null, string? ItemId = null);

/// <summary>
/// The outcome of a finished <see cref="CombatEngine.Simulate"/> battle
/// (T3.2): the <see cref="Outcome"/>, the number of rounds played (<see
/// cref="Rounds"/> — a cap-hit stalemate reports MaxRounds), the full <see
/// cref="Log"/> (one entry per action, in execution order) and the <see
/// cref="FinalState"/> hp/tp snapshot of ALL combatants (living AND dead) in
/// the stable input order — the original Party order then the Enemies
/// order. Deterministic: the same request + policy yields an equal result
/// every run.
/// </summary>
/// <param name="Outcome">How the battle ended.</param>
/// <param name="Rounds">The number of rounds played when the battle ended.</param>
/// <param name="Log">One entry per action taken, in execution order.</param>
/// <param name="FinalState">The hp/tp snapshot of every combatant (living and dead), Party order then Enemies order.</param>
/// <param name="ConsumedItems">
/// The items consumed during the battle (M10 T10.1), aggregated by item id
/// in first-use order; null when nothing was consumed (earlier four-argument
/// constructions stay valid and compare equal to no-consumption battles).
/// <see cref="CombatFlow.ResolveOutcome"/> subtracts this delta from the
/// persisted inventory on every outcome.
/// </param>
public record BattleResult(
    BattleOutcome Outcome,
    int Rounds,
    IReadOnlyList<BattleLogEntry> Log,
    IReadOnlyList<Combatant> FinalState,
    IReadOnlyList<InventoryItem>? ConsumedItems = null);

/// <summary>The outcome of an actor's turn-start status resolution (M5 T2.1).</summary>
internal enum TurnStartOutcome
{
    /// <summary>No skip status — the actor acts normally.</summary>
    Act,

    /// <summary>Freeze or Stun skipped the action (guard cleared, DoTs ticked, end of turn still runs).</summary>
    Skipped,

    /// <summary>A Burn/Poison tick killed the actor (statuses cleared, no action, no end of turn).</summary>
    Died,
}

/// <summary>
/// The M1 combat engine skeleton (T3.2; spec §9, D1/D5/D7): <see
/// cref="Simulate"/> runs the full deterministic battle loop over the T3.1
/// combatant layer — seeded initiative (§9 "AGI nudges order"), action
/// resolution (Attack / Guard / Flee only, D5), the attack-only enemy AI
/// (rng.Pick over the living party) and the outcome rules (Victory / Defeat
/// / Fled; the stalemate counts as Defeat — documented placeholder). ONE
/// <see cref="SeededRng"/> drives every roll in a fixed draw order, so the
/// same request + policy always yields a byte-identical <see
/// cref="BattleResult"/>; every formula lives in the nested <see
/// cref="DamageModel"/> constants block — the single retuning target for
/// the combat design pass (D1/D7).
/// </summary>
public static class CombatEngine
{
    /// <summary>
    /// Simulates one battle (T3.2, spec §9): working copies of the request's
    /// combatants (the inputs are never mutated), a round loop ordered by
    /// seeded initiative (Agi descending, ties shuffled per round), one log
    /// entry per action and the end conditions — all enemies dead → <see
    /// cref="BattleOutcome.Victory"/>, all party dead → <see
    /// cref="BattleOutcome.Defeat"/>, a successful party flee → <see
    /// cref="BattleOutcome.Fled"/>, round &gt; <see
    /// cref="BattleRequest.MaxRounds"/> → Defeat (the documented stalemate
    /// placeholder). The policy drives the player actors (called once per
    /// living player actor, per round, in initiative order); enemies act
    /// through the attack-only AI. Degenerate inputs: an empty — or fully
    /// dead — party → Defeat (rounds 0); empty enemies → Victory (rounds
    /// 0); MaxRounds ≤ 0 → Defeat (rounds 0).
    /// </summary>
    /// <param name="request">The battle inputs — seed, combatants, round cap (the lists are never null).</param>
    /// <param name="partyPolicy">The policy driving the player actors — it must return a non-null action.</param>
    /// <returns>
    /// The finished battle: outcome, rounds played, the full log and the
    /// stable FinalState snapshot.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="request"/>, <paramref name="partyPolicy"/>, <see
    /// cref="BattleRequest.Party"/>, <see cref="BattleRequest.Enemies"/> or
    /// the policy's returned action is null.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The policy returned an unknown <see cref="BattleActionKind"/> value.
    /// </exception>
    public static BattleResult Simulate(BattleRequest request, Func<BattleContext, BattleAction> partyPolicy)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(partyPolicy);
        ArgumentNullException.ThrowIfNull(request.Party);
        ArgumentNullException.ThrowIfNull(request.Enemies);

        // ONE generator drives EVERY roll in a FIXED draw order — the
        // determinism contract: the same request + policy yields a
        // byte-identical BattleResult, every run.
        SeededRng rng = new(request.Seed);

        // Working copies — Combatant is immutable, so the engine rebinds
        // records with `with` expressions. The party occupies [0, partyCount)
        // and the enemies [partyCount, count) of `working`; the guard state
        // is ENGINE-INTERNAL (a per-index flag — the record has no guard
        // field). Hp is NOT floored at 0: dead = Hp ≤ 0, a lethal blow may
        // overshoot.
        List<Combatant> working = [];
        working.AddRange(request.Party);
        working.AddRange(request.Enemies);
        int partyCount = request.Party.Count;
        int enemyCount = request.Enemies.Count;
        bool[] guarding = new bool[working.Count];
        List<ActiveStatus>[] statuses = NewStatusState(working.Count);
        List<BattleLogEntry> log = [];
        BattleItemStock stock = new(request.Items);

        // Degenerate inputs (documented placeholder rules): an empty — or
        // fully dead — party is a total wipe → Defeat; empty enemies →
        // Victory; both empty → Defeat (the wipe rule wins). No round is
        // played in any of these cases.
        if (!AnyLiving(working, 0, partyCount))
        {
            return new BattleResult(BattleOutcome.Defeat, 0, [.. log], [.. working]);
        }

        if (!AnyLiving(working, partyCount, enemyCount))
        {
            return new BattleResult(BattleOutcome.Victory, 0, [.. log], [.. working]);
        }

        int roundsPlayed = 0;
        BattleOutcome? outcome = null;
        int round = 0;

        while (outcome is null)
        {
            round++;
            if (round > request.MaxRounds)
            {
                // Stalemate counted as defeat — a documented placeholder
                // (D7). MaxRounds ≤ 0 plays no round at all.
                roundsPlayed = Math.Max(0, request.MaxRounds);
                outcome = BattleOutcome.Defeat;
                break;
            }

            roundsPlayed = round;

            foreach (int index in InitiativeOrder(rng, working))
            {
                if (working[index].Hp <= 0)
                {
                    continue; // dead actors never act (§9 / T3.2 Verify)
                }

                TurnStartOutcome start = ResolveTurnStart(working, guarding, statuses, log, round, index);

                if (start == TurnStartOutcome.Died)
                {
                    // Death from a DoT tick ends the turn immediately:
                    // Victory/Defeat are checked at once and no action or
                    // end-of-turn step runs for the dead actor (§3 step 3).
                    outcome = EndCondition(working, partyCount, enemyCount, fled: false);
                    if (outcome is not null)
                    {
                        break;
                    }

                    continue;
                }

                if (start == TurnStartOutcome.Skipped)
                {
                    // Freeze/Stun lost the action — no policy/AI call, no
                    // RNG; the end-of-turn step (Curse −1, expiry) still
                    // runs (living actors, acted or skipped — §3 step 6).
                    ResolveTurnEnd(working, statuses, index);
                    continue;
                }

                Combatant actor = working[index];
                bool fled = false;

                if (actor.IsPlayer)
                {
                    BattleAction action = partyPolicy(new BattleContext(
                        round,
                        actor,
                        LivingSnapshot(working, 0, partyCount),
                        LivingSnapshot(working, partyCount, enemyCount)));
                    if (action is null)
                    {
                        throw new ArgumentNullException(nameof(partyPolicy),
                            $"The party policy returned a null action for '{actor.Name}'.");
                    }

                    switch (action.Kind)
                    {
                        case BattleActionKind.Attack:
                            ResolveAttack(rng, working, guarding, statuses, log, round, index,
                                ResolveEnemyTarget(rng, working, partyCount, action.TargetId));
                            break;
                        case BattleActionKind.Guard:
                            ResolveGuard(working, guarding, log, round, index);
                            break;
                        case BattleActionKind.Flee:
                            fled = ResolveFlee(rng, working, partyCount, log, round, index);
                            break;
                        case BattleActionKind.Skill:
                        case BattleActionKind.Spell:
                            ResolveAbility(rng, working, guarding, statuses, log, round, index, partyCount, action);
                            break;
                        case BattleActionKind.Item:
                            ResolveItem(working, guarding, statuses, log, round, index, partyCount, action, stock);
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(partyPolicy),
                                $"Unknown battle action kind '{action.Kind}' returned by the party policy.");
                    }
                }
                else
                {
                    // Enemy AI (D1): attack ONLY — the target is rng.Pick
                    // over the LIVING party members. Enemies never use
                    // abilities or statuses. The living party is never
                    // empty here: the wipe check ends the battle the instant
                    // the last member falls.
                    ResolveAttack(rng, working, guarding, statuses, log, round, index,
                        PartyTargetIndex(rng, working, partyCount));
                }

                // End of turn (living actors only, acted or skipped): Curse
                // duration −1, remove statuses at 0 (§3 step 6).
                ResolveTurnEnd(working, statuses, index);

                // End conditions — the battle stops the INSTANT one is met.
                outcome = EndCondition(working, partyCount, enemyCount, fled);
                if (outcome is not null)
                {
                    break;
                }
            }
        }

        // Statuses are battle-scoped and cleared at battle end (§3).
        ClearStatuses(statuses);

        // FinalState: the hp/tp snapshot of ALL combatants (living AND
        // dead) in the STABLE input order — the original Party order then
        // the Enemies order (documented). No status state is ever carried
        // on a Combatant. M10: the consumed item delta is null when nothing
        // was used (the four-argument legacy shape stays equal).
        IReadOnlyList<InventoryItem> consumed = stock.Consumed;
        return new BattleResult(outcome.Value, roundsPlayed, [.. log], [.. working],
            consumed.Count > 0 ? consumed : null);
    }

    // ---- engine internals (the draw order above is FIXED — keep it) ----

    /// <summary>
    /// Builds the round's initiative order (§9 "AGI nudges order"): the
    /// LIVING combatants ordered by EFFECTIVE Agi DESCENDING (a stable sort
    /// — the input order breaks equal effective Agi pre-shuffle), then each
    /// maximal run of EQUAL effective Agi is shuffled IN PLACE with the
    /// seeded rng. Effective Agi folds in the M7 T2.4 affix nudges (Enraged
    /// AgiPoints while below its threshold, Swift's FirstStrike nudge); an
    /// un-affixed combatant's effective Agi is its raw Agi, so the order
    /// and draws are unchanged. Documented tie-break: the tied GROUP is
    /// shuffled, never the whole order — so Agi-descending always holds and
    /// only equal-Agi neighbours swap.
    /// </summary>
    internal static List<int> InitiativeOrder(SeededRng rng, List<Combatant> working)
    {
        List<int> order = [];
        for (int i = 0; i < working.Count; i++)
        {
            if (working[i].Hp > 0)
            {
                order.Add(i);
            }
        }

        order = order
            .OrderByDescending(i => EffectiveAgi(working[i])) // Enumerable's sort is stable
            .ToList();

        for (int start = 0; start < order.Count;)
        {
            int end = start + 1;
            while (end < order.Count && EffectiveAgi(working[order[end]]) == EffectiveAgi(working[order[start]]))
            {
                end++;
            }

            if (end - start > 1)
            {
                List<int> tie = order.GetRange(start, end - start);
                rng.Shuffle(tie);
                for (int k = 0; k < tie.Count; k++)
                {
                    order[start + k] = tie[k];
                }
            }

            start = end;
        }

        return order;
    }

    /// <summary>
    /// Resolves the working index a player Attack targets: <paramref
    /// name="targetId"/> must name a LIVING enemy. A null / unknown / dead
    /// id falls back to a SEEDED re-pick over the living enemies — one
    /// deterministic draw keeps the stream fixed (the documented
    /// invalid-target fallback; equal ids resolve to the first match in
    /// input order). The living-enemy list is never empty here: the
    /// victory check ends the battle the instant the last enemy falls.
    /// </summary>
    internal static int ResolveEnemyTarget(SeededRng rng, List<Combatant> working, int partyCount, string? targetId)
    {
        if (targetId is not null)
        {
            for (int i = partyCount; i < working.Count; i++)
            {
                if (working[i].Id == targetId && working[i].Hp > 0)
                {
                    return i;
                }
            }
        }

        List<int> living = [];
        for (int i = partyCount; i < working.Count; i++)
        {
            if (working[i].Hp > 0)
            {
                living.Add(i);
            }
        }

        return rng.Pick(living);
    }

    /// <summary>
    /// The enemy-AI target (D1 placeholder): rng.Pick over the LIVING party
    /// members (uniform, one draw). The living party is never empty when an
    /// enemy acts — the wipe check ends the battle the instant the last
    /// member falls.
    /// </summary>
    internal static int PartyTargetIndex(SeededRng rng, List<Combatant> working, int partyCount)
    {
        List<int> living = [];
        for (int i = 0; i < partyCount; i++)
        {
            if (working[i].Hp > 0)
            {
                living.Add(i);
            }
        }

        return rng.Pick(living);
    }

    /// <summary>
    /// Allocates the engine-internal status state: one EMPTY ActiveStatus
    /// list per working index (party then enemies). Statuses live nowhere on
    /// Combatant and are never persisted.
    /// </summary>
    internal static List<ActiveStatus>[] NewStatusState(int count)
    {
        List<ActiveStatus>[] statuses = new List<ActiveStatus>[count];
        for (int i = 0; i < count; i++)
        {
            statuses[i] = [];
        }

        return statuses;
    }

    /// <summary>Clears every index's active statuses (battle end).</summary>
    internal static void ClearStatuses(List<ActiveStatus>[] statuses)
    {
        for (int i = 0; i < statuses.Length; i++)
        {
            statuses[i].Clear();
        }
    }

    /// <summary>True when the list carries an unexpired status of <paramref name="kind"/>.</summary>
    private static bool HasStatus(List<ActiveStatus> statuses, StatusEffectKind kind)
    {
        for (int i = 0; i < statuses.Count; i++)
        {
            if (statuses[i].Kind == kind && statuses[i].RemainingTurns > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Decrements the remaining turns of the first matching status (floored at 0).</summary>
    private static void DecrementStatus(List<ActiveStatus> statuses, StatusEffectKind kind)
    {
        for (int i = 0; i < statuses.Count; i++)
        {
            if (statuses[i].Kind == kind)
            {
                statuses[i] = statuses[i] with { RemainingTurns = Math.Max(0, statuses[i].RemainingTurns - 1) };
                return;
            }
        }
    }

    /// <summary>
    /// Applies a status non-stackingly: an active entry is refreshed to
    /// <c>max(currentRemaining, duration)</c>; otherwise the status is added
    /// with the full duration.
    /// </summary>
    internal static void ApplyStatus(List<ActiveStatus> statuses, StatusEffectKind kind, int duration)
    {
        for (int i = 0; i < statuses.Count; i++)
        {
            if (statuses[i].Kind == kind)
            {
                statuses[i] = statuses[i] with { RemainingTurns = Math.Max(statuses[i].RemainingTurns, duration) };
                return;
            }
        }

        statuses.Add(new ActiveStatus(kind, duration));
    }

    /// <summary>Removes every status whose remaining turns reached 0.</summary>
    private static void RemoveExpired(List<ActiveStatus> statuses)
    {
        for (int i = statuses.Count - 1; i >= 0; i--)
        {
            if (statuses[i].RemainingTurns <= 0)
            {
                statuses.RemoveAt(i);
            }
        }
    }

    /// <summary>The display name a successful status application adds to the log.</summary>
    private static string StatusDisplayName(StatusEffectKind kind) => kind switch
    {
        StatusEffectKind.Stun => "Stunned",
        StatusEffectKind.Freeze => "Frozen",
        StatusEffectKind.Burn => "Burned",
        StatusEffectKind.Poison => "Poisoned",
        StatusEffectKind.Curse => "Cursed",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), $"Unknown status effect kind '{kind}'."),
    };

    /// <summary>
    /// Resolves an actor's turn start (docs/design/combat.md §3 steps
    /// 1–4): guard clears at the start of the turn even if the turn is
    /// skipped → Burn ticks (5% MaxHp, min 1, duration −1, Status log) →
    /// Poison ticks (4% MaxHp, min 1, duration −1, Status log) → a tick
    /// death clears the actor's statuses and returns <see
    /// cref="TurnStartOutcome.Died"/> (the caller checks end conditions at
    /// once) → Freeze skips (duration −1, log) else Stun skips (duration
    /// −1, log) → otherwise <see cref="TurnStartOutcome.Act"/>. Status
    /// ticks and skips draw NO RNG.
    /// </summary>
    internal static TurnStartOutcome ResolveTurnStart(
        List<Combatant> working,
        bool[] guarding,
        List<ActiveStatus>[] statuses,
        List<BattleLogEntry> log,
        int round,
        int index)
    {
        guarding[index] = false; // guard clears at turn start even if the turn is skipped
        List<ActiveStatus> actorStatuses = statuses[index];
        Combatant actor = working[index];

        if (HasStatus(actorStatuses, StatusEffectKind.Burn))
        {
            int damage = StatusEffects.TickDamage(actor.MaxHp, StatusEffectKind.Burn);
            working[index] = actor with { Hp = actor.Hp - damage };
            actor = working[index];
            DecrementStatus(actorStatuses, StatusEffectKind.Burn);
            log.Add(new BattleLogEntry(round, actor.Name, "Status",
                $"{actor.Name} suffers {damage} burn damage"));
        }

        if (HasStatus(actorStatuses, StatusEffectKind.Poison))
        {
            int damage = StatusEffects.TickDamage(actor.MaxHp, StatusEffectKind.Poison);
            working[index] = actor with { Hp = actor.Hp - damage };
            actor = working[index];
            DecrementStatus(actorStatuses, StatusEffectKind.Poison);
            log.Add(new BattleLogEntry(round, actor.Name, "Status",
                $"{actor.Name} suffers {damage} poison damage"));
        }

        if (actor.Hp <= 0)
        {
            actorStatuses.Clear(); // cleared when a combatant dies
            return TurnStartOutcome.Died;
        }

        if (HasStatus(actorStatuses, StatusEffectKind.Freeze))
        {
            DecrementStatus(actorStatuses, StatusEffectKind.Freeze);
            log.Add(new BattleLogEntry(round, actor.Name, "Status",
                $"{actor.Name} is frozen and loses the turn"));
            return TurnStartOutcome.Skipped;
        }

        if (HasStatus(actorStatuses, StatusEffectKind.Stun))
        {
            DecrementStatus(actorStatuses, StatusEffectKind.Stun);
            log.Add(new BattleLogEntry(round, actor.Name, "Status",
                $"{actor.Name} is stunned and loses the turn"));
            return TurnStartOutcome.Skipped;
        }

        return TurnStartOutcome.Act;
    }

    /// <summary>
    /// Resolves an actor's turn end (docs/design/combat.md §3 step 6):
    /// living actors only (acted or skipped) — an active Curse's duration
    /// decrements by 1 and every status at 0 is removed. A dead actor's
    /// statuses stay cleared. Draws no RNG.
    /// </summary>
    internal static void ResolveTurnEnd(List<Combatant> working, List<ActiveStatus>[] statuses, int index)
    {
        if (working[index].Hp <= 0)
        {
            statuses[index].Clear();
            return;
        }

        List<ActiveStatus> list = statuses[index];
        if (HasStatus(list, StatusEffectKind.Curse))
        {
            DecrementStatus(list, StatusEffectKind.Curse);
        }

        RemoveExpired(list);
    }

    /// <summary>
    /// The single end-condition check shared by Simulate and BattleSession,
    /// in the documented order: a successful flee → Fled, every enemy dead
    /// → Victory, every party member dead → Defeat; null while the battle
    /// is undecided.
    /// </summary>
    internal static BattleOutcome? EndCondition(
        List<Combatant> working,
        int partyCount,
        int enemyCount,
        bool fled)
    {
        if (fled)
        {
            return BattleOutcome.Fled;
        }

        if (!AnyLiving(working, partyCount, enemyCount))
        {
            return BattleOutcome.Victory;
        }

        if (!AnyLiving(working, 0, partyCount))
        {
            return BattleOutcome.Defeat;
        }

        return null;
    }

    /// <summary>
    /// Resolves one Attack action and logs it (§9; docs/design/combat.md §2
    /// power-100% physical case): the hit roll (evasionPool = Hit + Eva,
    /// target Eva treated as 0 while Frozen; chance clamped to [ChanceFloor,
    /// ChanceCeil]; a degenerate Hit+Eva ≤ 0 falls to the floor) — a MISS
    /// ends the action; the damage pipeline runs through <see
    /// cref="DamageModel"/>: raw physical damage (max MinDamage, effAtk −
    /// effDef; Curse scales effAtk/effDef by 0.75) → crit ×CritMultiplier
    /// (rolled ONLY on a hit) → the target's physical-resistance mitigation
    /// → the guard halving → the final damage (rounded half away from zero,
    /// clamped up to MinDamage). The working target Hp rebinds with the
    /// landed damage (it may overshoot below 0 — dead = Hp ≤ 0); a dead
    /// target's statuses are cleared.
    /// </summary>
    internal static void ResolveAttack(
        SeededRng rng,
        List<Combatant> working,
        bool[] guarding,
        List<ActiveStatus>[] statuses,
        List<BattleLogEntry> log,
        int round,
        int actorIndex,
        int targetIndex)
    {
        Combatant attacker = working[actorIndex];
        Combatant target = working[targetIndex];

        // Hit roll — ONE seeded draw; the log's MISS marker is the
        // recognizable detail the formula-sanity test scans for.
        int targetEva = HasStatus(statuses[targetIndex], StatusEffectKind.Freeze) ? 0 : target.Eva;
        int evasionPool = attacker.Hit + targetEva;
        double hitChance = evasionPool > 0
            ? DamageModel.ClampChance(attacker.Hit / (double)evasionPool)
            : DamageModel.ChanceFloor;
        if (!rng.Chance(hitChance))
        {
            log.Add(new BattleLogEntry(round, attacker.Name, BattleActionKind.Attack.ToString(),
                $"{attacker.Name} attacks {target.Name}: MISS"));
            return;
        }

        // M7 T2.4: Enraged folds into the attacker's effective Atk before
        // the physical formula (Curse still scales the effective Atk inside
        // RawPhysicalDamage). Un-affixed attackers are unchanged.
        Combatant effectiveAttacker = EffectiveAtk(attacker) == attacker.Atk
            ? attacker
            : attacker with { Atk = EffectiveAtk(attacker) };
        double rawDamage = DamageModel.RawPhysicalDamage(
            effectiveAttacker,
            target,
            powerPercent: 100,
            attackerCursed: HasStatus(statuses[actorIndex], StatusEffectKind.Curse),
            targetCursed: HasStatus(statuses[targetIndex], StatusEffectKind.Curse));
        bool critical = rng.Chance(DamageModel.CritChance(attacker.Crt));
        if (critical)
        {
            rawDamage *= DamageModel.CritMultiplier; // §9 "CRITICAL!" feedback
        }

        // M7 T2.4 damage pipeline: physical base × physical mitigation, plus
        // each carried Elemental affix's additive elemental component
        // (BonusDamagePercent% of the pre-mitigation base, mitigated by the
        // target's matching resistance axis) → guard → incoming
        // DamageReductionPercent → FinalDamage. Un-affixed combatants skip
        // every affix branch (identical arithmetic to the pre-wiring path).
        double damage = rawDamage * DamageModel.MitigationFactor(target.Resistances);
        foreach (AffixDef affix in AffixesOf(attacker))
        {
            if (affix.BonusDamageElement is not null && affix.BonusDamagePercent > 0)
            {
                damage += rawDamage * (affix.BonusDamagePercent / 100.0)
                    * DamageModel.ElementalMitigationFactor(target.Resistances, affix.BonusDamageElement);
            }
        }

        if (guarding[targetIndex])
        {
            damage *= DamageModel.GuardMultiplier;
        }

        double reduction = DamageReductionFactor(target);
        if (reduction != 1.0)
        {
            damage *= reduction;
        }

        int finalDamage = DamageModel.FinalDamage(damage);
        working[targetIndex] = target with { Hp = target.Hp - finalDamage };
        if (working[targetIndex].Hp <= 0)
        {
            statuses[targetIndex].Clear(); // cleared when a combatant dies
        }
        else
        {
            ApplyAffixStatusHooks(rng, statuses, actorIndex, targetIndex, working);
        }

        string detail = $"{attacker.Name} attacks {target.Name}: {finalDamage} damage";
        if (critical)
        {
            detail += " CRITICAL!";
        }

        log.Add(new BattleLogEntry(round, attacker.Name, BattleActionKind.Attack.ToString(), detail));
    }

    /// <summary>
    /// Enumerates the affixes carried by <paramref name="combatant"/> from
    /// its value-comparable id carrier (AffixId1 then AffixId2 — stack
    /// order); an un-affixed combatant yields nothing (empty — zero work,
    /// zero RNG).
    /// </summary>
    internal static IEnumerable<AffixDef> AffixesOf(Combatant combatant)
    {
        AffixDef? first = Affixes.Find(combatant.AffixId1);
        if (first is not null)
        {
            yield return first;
        }

        AffixDef? second = Affixes.Find(combatant.AffixId2);
        if (second is not null)
        {
            yield return second;
        }
    }

    /// <summary>
    /// The combatant's effective Atk for outgoing physical damage (M7 T2.4):
    /// while below any carried Enrage hook's HpThreshold × MaxHp the Enraged
    /// percent bonuses sum and scale the raw Atk (rounded away from zero);
    /// otherwise the raw Atk. Deterministic, no RNG; un-affixed = raw Atk.
    /// </summary>
    internal static int EffectiveAtk(Combatant combatant)
    {
        int atkPercent = 0;
        foreach (AffixDef affix in AffixesOf(combatant))
        {
            AffixEnrageHook? enrage = affix.Enrage;
            if (enrage is not null && combatant.Hp < enrage.HpThreshold * combatant.MaxHp)
            {
                atkPercent += enrage.AtkPercent;
            }
        }

        if (atkPercent == 0)
        {
            return combatant.Atk;
        }

        return Math.Max(0, (int)Math.Round(
            combatant.Atk * (1.0 + atkPercent / 100.0), MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// The combatant's effective Agi for initiative/order evaluation (M7
    /// T2.4): raw Agi + Enraged AgiPoints while below the hook's threshold +
    /// the deterministic FirstStrike nudge for Swift. No RNG; un-affixed =
    /// raw Agi.
    /// </summary>
    internal static int EffectiveAgi(Combatant combatant)
    {
        int agi = combatant.Agi;
        foreach (AffixDef affix in AffixesOf(combatant))
        {
            AffixEnrageHook? enrage = affix.Enrage;
            if (enrage is not null && combatant.Hp < enrage.HpThreshold * combatant.MaxHp)
            {
                agi += enrage.AgiPoints;
            }

            if (affix.FirstStrike)
            {
                agi += DamageModel.FirstStrikeInitiativeNudge;
            }
        }

        return Math.Max(0, agi);
    }

    /// <summary>
    /// The incoming-damage multiplier of a target's carried
    /// DamageReductionPercent affixes (M7 T2.4, Armored): 1 −
    /// clamp(summed percent, 0, DamageReductionCapPercent)/100; 1.0 when
    /// un-affixed (no draw, no effect).
    /// </summary>
    internal static double DamageReductionFactor(Combatant target)
    {
        int percent = 0;
        foreach (AffixDef affix in AffixesOf(target))
        {
            percent += affix.DamageReductionPercent;
        }

        if (percent <= 0)
        {
            return 1.0;
        }

        int capped = Math.Min(percent, DamageModel.DamageReductionCapPercent);
        return 1.0 - capped / 100.0;
    }

    /// <summary>
    /// Applies the affixed attacker's on-hit StatusHooks (M7 T2.4): for each
    /// carried affix in carrier order and each hook in list order, ONE
    /// rng.Chance draw at StatusEffects.ApplicationChance(BaseChance,
    /// StatusEffects.ResistAxis(Status, target.Resistances)) → ApplyStatus
    /// with StatusEffects.Duration(kind). Only called when the hit left the
    /// target alive; an un-affixed attacker (or one with no hooks) draws
    /// nothing.
    /// </summary>
    private static void ApplyAffixStatusHooks(
        SeededRng rng,
        List<ActiveStatus>[] statuses,
        int actorIndex,
        int targetIndex,
        List<Combatant> working)
    {
        Combatant attacker = working[actorIndex];
        Combatant target = working[targetIndex];
        foreach (AffixDef affix in AffixesOf(attacker))
        {
            foreach (AffixStatusHook hook in affix.StatusHooks)
            {
                int resist = StatusEffects.ResistAxis(hook.Status, target.Resistances);
                double chance = StatusEffects.ApplicationChance(hook.BaseChance, resist);
                if (rng.Chance(chance))
                {
                    ApplyStatus(statuses[targetIndex], hook.Status, StatusEffects.Duration(hook.Status));
                }
            }
        }
    }

    /// <summary>
    /// Validates a player Skill/Spell action against the ability table
    /// (docs/design/combat.md §5): null/unknown AbilityId → ArgumentException
    /// naming the id; kind mismatch → ArgumentException; ability not in the
    /// actor's class skills or actor.Level below MinLevel → ArgumentException;
    /// insufficient TP → InvalidOperationException naming the actor and cost.
    /// No state is modified and no RNG is drawn before validation passes.
    /// </summary>
    private static AbilityDef ValidateAbility(Combatant actor, BattleAction action)
    {
        if (string.IsNullOrEmpty(action.AbilityId))
        {
            throw new ArgumentException(
                $"Ability id '{action.AbilityId ?? "<null>"}' is not a known ability for '{actor.Name}'.",
                nameof(action));
        }

        AbilityDef? ability = CombatAbilities.Find(action.AbilityId);
        if (ability is null)
        {
            throw new ArgumentException(
                $"Unknown ability id '{action.AbilityId}' for '{actor.Name}'.",
                nameof(action));
        }

        AbilityKind expectedKind = action.Kind == BattleActionKind.Skill ? AbilityKind.Skill : AbilityKind.Spell;
        if (ability.Kind != expectedKind)
        {
            throw new ArgumentException(
                $"Ability '{ability.Id}' is a {ability.Kind}, not a {expectedKind} action.",
                nameof(action));
        }

        bool available = false;
        if (actor.ClassId is not null)
        {
            ClassDef? classDef = ClassTree.All.FirstOrDefault(c => c.Id == actor.ClassId);
            if (classDef is not null)
            {
                available = classDef.Skills.Any(skill =>
                    skill.Id == ability.Id && actor.Level >= skill.MinLevel && actor.Level >= ability.MinLevel);
            }
        }

        if (!available)
        {
            throw new ArgumentException(
                $"Ability '{ability.Id}' is not available to '{actor.Name}' (class '{actor.ClassId ?? "<null>"}', level {actor.Level}).",
                nameof(action));
        }

        if (actor.Tp < ability.TpCost)
        {
            throw new InvalidOperationException(
                $"'{actor.Name}' does not have enough TP for '{ability.Id}': requires {ability.TpCost}, has {actor.Tp}.");
        }

        return ability;
    }

    /// <summary>
    /// Resolves the working target indices of an ability at action start
    /// (docs/design/combat.md §5 target rules): Enemy = one living enemy
    /// named by TargetId or one seeded rng.Pick fallback; Ally = one living
    /// party member named by TargetId or the actor itself with NO RNG draw;
    /// Self = the actor; AllEnemies / AllAllies = living targets at action
    /// start in input order.
    /// </summary>
    private static List<int> ResolveAbilityTargets(
        SeededRng rng,
        List<Combatant> working,
        int actorIndex,
        int partyCount,
        AbilityTarget target,
        string? targetId)
    {
        List<int> targets = [];
        switch (target)
        {
            case AbilityTarget.Enemy:
                targets.Add(ResolveEnemyTarget(rng, working, partyCount, targetId));
                break;
            case AbilityTarget.Ally:
                int chosen = -1;
                if (targetId is not null)
                {
                    for (int i = 0; i < partyCount; i++)
                    {
                        if (working[i].Id == targetId && working[i].Hp > 0)
                        {
                            chosen = i;
                            break;
                        }
                    }
                }

                targets.Add(chosen >= 0 ? chosen : actorIndex);
                break;
            case AbilityTarget.Self:
                targets.Add(actorIndex);
                break;
            case AbilityTarget.AllEnemies:
                for (int i = partyCount; i < working.Count; i++)
                {
                    if (working[i].Hp > 0)
                    {
                        targets.Add(i);
                    }
                }

                break;
            case AbilityTarget.AllAllies:
                for (int i = 0; i < partyCount; i++)
                {
                    if (working[i].Hp > 0)
                    {
                        targets.Add(i);
                    }
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(target), $"Unknown ability target '{target}'.");
        }

        return targets;
    }

    /// <summary>
    /// Applies an ability's Statuses list to a living target in list order
    /// (docs/design/combat.md §3): chance = base × (1 − clamp(axisResist, 0,
    /// 90)/100) clamped [0, 1]; ONE rng.Chance draw is consumed for every
    /// (target, status) pair even at 0 or 1. Success refreshes to
    /// max(currentRemaining, duration) and logs the status display name;
    /// failure logs "resisted".
    /// </summary>
    private static void ApplyAbilityStatuses(
        SeededRng rng,
        List<Combatant> working,
        List<ActiveStatus>[] statuses,
        int targetIndex,
        AbilityDef ability,
        List<string> tokens)
    {
        if (ability.Statuses is null)
        {
            return;
        }

        Combatant target = working[targetIndex];
        foreach (StatusApplication application in ability.Statuses)
        {
            int resist = StatusEffects.ResistAxis(application.Kind, target.Resistances);
            double chance = StatusEffects.ApplicationChance(application.BaseChance, resist);
            if (rng.Chance(chance))
            {
                ApplyStatus(statuses[targetIndex], application.Kind, StatusEffects.Duration(application.Kind));
                tokens.Add(StatusDisplayName(application.Kind));
            }
            else
            {
                tokens.Add("resisted");
            }
        }
    }

    /// <summary>
    /// Resolves one Skill/Spell action (docs/design/combat.md §5) shared by
    /// Simulate and BattleSession: validate the ability → deduct TpCost
    /// before effects (never negative) → resolve targets → per target:
    /// damaging effects roll hit (Freeze zeros Eva) → crit on hit →
    /// physical or magical damage (spell = MDef power vs target MDef;
    /// element mitigated by the matching resistance axis; arcane element
    /// null unmitigated) → guard ×0.5 → FinalDamage floor → status
    /// applications in list order; heals scale MDef and cap at MaxHp with
    /// no RNG; Support applies statuses/guards/cleanse with no hit/crit.
    /// Logs ONE Skill/Spell entry in the documented single-/multi-target
    /// formats. Draw order: target fallback pick → per target hit → crit →
    /// status rolls.
    /// </summary>
    internal static void ResolveAbility(
        SeededRng rng,
        List<Combatant> working,
        bool[] guarding,
        List<ActiveStatus>[] statuses,
        List<BattleLogEntry> log,
        int round,
        int actorIndex,
        int partyCount,
        BattleAction action)
    {
        Combatant actor = working[actorIndex];
        if (!actor.IsPlayer)
        {
            throw new ArgumentException("Enemy actors never resolve abilities.", nameof(action));
        }

        if (action.Kind is not (BattleActionKind.Skill or BattleActionKind.Spell))
        {
            throw new ArgumentException($"Action kind '{action.Kind}' is not a Skill or Spell action.", nameof(action));
        }

        AbilityDef ability = ValidateAbility(actor, action);

        // Deduct TP before any effect or draw (never negative — validated).
        working[actorIndex] = actor with { Tp = actor.Tp - ability.TpCost };

        List<int> targets = ResolveAbilityTargets(rng, working, actorIndex, partyCount, ability.Target, action.TargetId);
        List<(string Name, string Result)> results = new(targets.Count);

        foreach (int targetIndex in targets)
        {
            Combatant target = working[targetIndex];
            string targetName = target.Name;
            List<string> tokens = [];
            bool landed = false;

            switch (ability.Effect)
            {
                case AbilityEffect.Damage:
                    for (int hit = 0; hit < ability.Hits; hit++)
                    {
                        if (working[targetIndex].Hp <= 0)
                        {
                            break; // stop if the target falls
                        }

                        Combatant currentAttacker = working[actorIndex];
                        Combatant currentTarget = working[targetIndex];
                        int targetEva = HasStatus(statuses[targetIndex], StatusEffectKind.Freeze) ? 0 : currentTarget.Eva;
                        int evasionPool = currentAttacker.Hit + targetEva;
                        double hitChance = evasionPool > 0
                            ? DamageModel.ClampChance(currentAttacker.Hit / (double)evasionPool)
                            : DamageModel.ChanceFloor;
                        if (!rng.Chance(hitChance))
                        {
                            tokens.Add("MISS");
                            continue;
                        }

                        bool critical = rng.Chance(
                            DamageModel.CritChance(currentAttacker.Crt, ability.CritBonusPoints));
                        bool attackerCursed = HasStatus(statuses[actorIndex], StatusEffectKind.Curse);
                        bool targetCursed = HasStatus(statuses[targetIndex], StatusEffectKind.Curse);
                        double damage = ability.Kind == AbilityKind.Spell
                            ? DamageModel.RawMagicalDamage(
                                currentAttacker, currentTarget, ability.PowerPercent, attackerCursed, targetCursed)
                            : DamageModel.RawPhysicalDamage(
                                currentAttacker, currentTarget, ability.PowerPercent, attackerCursed, targetCursed);
                        if (critical)
                        {
                            damage *= DamageModel.CritMultiplier;
                        }

                        damage *= ability.Kind == AbilityKind.Spell
                            ? DamageModel.ElementalMitigationFactor(currentTarget.Resistances, ability.Element)
                            : DamageModel.MitigationFactor(currentTarget.Resistances);
                        if (guarding[targetIndex])
                        {
                            damage *= DamageModel.GuardMultiplier;
                        }

                        // M7 T2.4: the target's Armored passive reduction
                        // applies after resistance mitigation and guard.
                        double targetReduction = DamageReductionFactor(currentTarget);
                        if (targetReduction != 1.0)
                        {
                            damage *= targetReduction;
                        }

                        int finalDamage = DamageModel.FinalDamage(damage);
                        working[targetIndex] = currentTarget with { Hp = currentTarget.Hp - finalDamage };
                        landed = true;
                        tokens.Add(critical ? $"{finalDamage} damage CRITICAL!" : $"{finalDamage} damage");
                        if (working[targetIndex].Hp <= 0)
                        {
                            statuses[targetIndex].Clear();
                            break;
                        }
                    }

                    if (working[targetIndex].Hp > 0 && landed)
                    {
                        ApplyAbilityStatuses(rng, working, statuses, targetIndex, ability, tokens);
                    }

                    break;

                case AbilityEffect.Heal:
                {
                    bool casterCursed = HasStatus(statuses[actorIndex], StatusEffectKind.Curse);
                    int amount = DamageModel.HealAmount(working[actorIndex], ability.PowerPercent, casterCursed);
                    Combatant healTarget = working[targetIndex];
                    working[targetIndex] = healTarget with
                    {
                        Hp = Math.Min(healTarget.MaxHp, healTarget.Hp + amount),
                    };
                    tokens.Add($"+{amount} HP");
                    if (working[targetIndex].Hp > 0)
                    {
                        ApplyAbilityStatuses(rng, working, statuses, targetIndex, ability, tokens);
                    }

                    break;
                }

                case AbilityEffect.Support:
                    if (working[targetIndex].Hp > 0)
                    {
                        ApplyAbilityStatuses(rng, working, statuses, targetIndex, ability, tokens);
                    }

                    break;
            }

            if (ability.GrantGuard && working[targetIndex].Hp > 0)
            {
                guarding[targetIndex] = true;
                tokens.Add("guarded");
            }

            if (ability.Cleanse && working[targetIndex].Hp > 0)
            {
                statuses[targetIndex].Clear();
                tokens.Add("cleansed");
            }

            results.Add((targetName, string.Join(" ", tokens)));
        }

        if (ability.SelfGuard && working[actorIndex].Hp > 0)
        {
            guarding[actorIndex] = true;
            if (results.Count > 0)
            {
                (string name, string result) = results[^1];
                results[^1] = (name, result.Length > 0 ? result + " guarded" : "guarded");
            }
        }

        string detail;
        if (results.Count == 1)
        {
            detail = $"{actor.Name} uses {ability.Name} on {results[0].Name}: {results[0].Result}";
        }
        else if (results.Count == 0)
        {
            detail = $"{actor.Name} uses {ability.Name}";
        }
        else
        {
            detail = $"{actor.Name} uses {ability.Name}: " +
                string.Join("; ", results.Select(r => $"{r.Name} {r.Result}"));
        }

        log.Add(new BattleLogEntry(round, actor.Name, ability.Kind.ToString(), detail));
    }

    /// <summary>
    /// Resolves one Item action (M10 T10.1; D-M10-1) shared by Simulate and
    /// BattleSession: validates the actor (player only), the item id (known
    /// catalog consumable with a <see cref="ConsumableEffects"/> row), the
    /// held stock and the ally target — all BEFORE mutating state, so an
    /// invalid use throws and leaves the paused turn and stock intact. Then
    /// consumes one unit (one rng-free operation), applies the effect row to
    /// the target (heal flat + percent capped at MaxHp, TP restore capped at
    /// MaxTp, specific status cures, guard grant), and logs ONE "Item" entry
    /// in the single-target ability format: <c>"{actor} uses {item} on
    /// {target}: {tokens}"</c> — tokens: <c>+{n} HP</c>, <c>+{n} TP</c>,
    /// <c>cured {Status}</c>, <c>guarded</c>, or <c>no effect</c> when
    /// nothing changed. Draws NO RNG at all (the session's single stream is
    /// untouched). A null TargetId targets the actor itself; any provided id
    /// must name a living party member (unknown/dead/enemy →
    /// <see cref="ArgumentException"/>).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The actor is not a player, the kind is not Item, ItemId is null /
    /// unknown / non-consumable / has no effect row, or TargetId does not
    /// name a living party member.
    /// </exception>
    /// <exception cref="InvalidOperationException">The actor's side holds no unit of the item.</exception>
    internal static void ResolveItem(
        List<Combatant> working,
        bool[] guarding,
        List<ActiveStatus>[] statuses,
        List<BattleLogEntry> log,
        int round,
        int actorIndex,
        int partyCount,
        BattleAction action,
        BattleItemStock stock)
    {
        Combatant actor = working[actorIndex];
        if (!actor.IsPlayer)
        {
            throw new ArgumentException("Enemy actors never use items.", nameof(action));
        }

        if (action.Kind != BattleActionKind.Item)
        {
            throw new ArgumentException($"Action kind '{action.Kind}' is not an Item action.", nameof(action));
        }

        string itemId = action.ItemId ?? string.Empty;
        ItemDef? def;
        try
        {
            def = ItemCatalog.ById(itemId);
        }
        catch (KeyNotFoundException)
        {
            throw new ArgumentException(
                $"Item id '{action.ItemId ?? "<null>"}' is not a known item for '{actor.Name}'.",
                nameof(action));
        }

        if (def.Type != "consumable")
        {
            throw new ArgumentException(
                $"Item '{def.Id}' is not a consumable for '{actor.Name}'.",
                nameof(action));
        }

        ConsumableEffect? effect = ConsumableEffects.Find(def.Id);
        if (effect is null)
        {
            throw new ArgumentException(
                $"Consumable '{def.Id}' has no battle effect for '{actor.Name}'.",
                nameof(action));
        }

        if (stock.CountOf(def.Id) <= 0)
        {
            throw new InvalidOperationException(
                $"'{actor.Name}' has no '{def.Id}' left to use.");
        }

        int targetIndex = ResolveItemTarget(working, partyCount, actorIndex, action.TargetId, def.Id);

        // All validation passed — consume one unit, then apply the effect.
        stock.Consume(def.Id);

        Combatant target = working[targetIndex];
        List<string> tokens = [];

        if (effect.HealsHp)
        {
            int amount = effect.HealAmount(target.MaxHp);
            working[targetIndex] = target with
            {
                Hp = Math.Min(target.MaxHp, target.Hp + amount),
            };
            tokens.Add($"+{amount} HP");
        }

        if (effect.RestoreTp > 0)
        {
            Combatant current = working[targetIndex];
            working[targetIndex] = current with
            {
                Tp = Math.Min(current.MaxTp, current.Tp + effect.RestoreTp),
            };
            tokens.Add($"+{effect.RestoreTp} TP");
        }

        if (effect.CureStatuses is not null)
        {
            foreach (StatusEffectKind kind in effect.CureStatuses)
            {
                if (CureStatus(statuses[targetIndex], kind))
                {
                    tokens.Add($"cured {CureDisplayName(kind)}");
                }
            }
        }

        if (effect.GrantsGuard)
        {
            guarding[targetIndex] = true;
            tokens.Add("guarded");
        }

        if (tokens.Count == 0)
        {
            tokens.Add("no effect");
        }

        log.Add(new BattleLogEntry(round, actor.Name, BattleActionKind.Item.ToString(),
            $"{actor.Name} uses {def.Name} on {target.Name}: {string.Join(" ", tokens)}"));
    }

    /// <summary>
    /// Resolves the working index an Item action targets (M10 T10.1): a
    /// null TargetId targets the acting actor itself; otherwise the id must
    /// name a LIVING party member — an unknown, enemy or fallen id throws
    /// <see cref="ArgumentException"/> naming the id. Draws no RNG.
    /// </summary>
    private static int ResolveItemTarget(
        List<Combatant> working, int partyCount, int actorIndex, string? targetId, string itemId)
    {
        if (targetId is null)
        {
            return actorIndex;
        }

        for (int i = 0; i < partyCount; i++)
        {
            if (working[i].Id == targetId)
            {
                if (working[i].Hp <= 0)
                {
                    throw new ArgumentException(
                        $"Target '{targetId}' is fallen and cannot use '{itemId}'.",
                        nameof(targetId));
                }

                return i;
            }
        }

        throw new ArgumentException(
            $"Target '{targetId}' is not a party member for '{itemId}'.",
            nameof(targetId));
    }

    /// <summary>Removes every active entry of <paramref name="kind"/>; true when one was cured.</summary>
    private static bool CureStatus(List<ActiveStatus> statuses, StatusEffectKind kind)
    {
        bool removed = false;
        for (int i = statuses.Count - 1; i >= 0; i--)
        {
            if (statuses[i].Kind == kind)
            {
                statuses.RemoveAt(i);
                removed = true;
            }
        }

        return removed;
    }

    /// <summary>The log token name for a cured status ("cured Burn" etc.).</summary>
    private static string CureDisplayName(StatusEffectKind kind) => kind switch
    {
        StatusEffectKind.Stun => "Stun",
        StatusEffectKind.Freeze => "Freeze",
        StatusEffectKind.Burn => "Burn",
        StatusEffectKind.Poison => "Poison",
        StatusEffectKind.Curse => "Curse",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), $"Unknown status effect kind '{kind}'."),
    };

    /// <summary>
    /// Resolves one Guard action (§9 "damage reduction, TP regen"): the
    /// actor's engine-internal guard flag goes up — incoming damage ×
    /// GuardMultiplier until the actor's NEXT action — and GuardTpGain Tp
    /// is added to the working copy, capped at MaxTp (placeholders, D7).
    /// </summary>
    internal static void ResolveGuard(
        List<Combatant> working,
        bool[] guarding,
        List<BattleLogEntry> log,
        int round,
        int actorIndex)
    {
        Combatant actor = working[actorIndex];
        guarding[actorIndex] = true;
        working[actorIndex] = actor with { Tp = Math.Min(actor.Tp + DamageModel.GuardTpGain, actor.MaxTp) };
        log.Add(new BattleLogEntry(round, actor.Name, BattleActionKind.Guard.ToString(),
            $"{actor.Name} guards: incoming damage halved, Tp +{DamageModel.GuardTpGain}"));
    }

    /// <summary>
    /// Resolves one Flee attempt (§9 "AGI-based chance; failure = lose
    /// turn"): a PARTY-LEVEL roll — the living party's average Agi against
    /// the living enemies' (chance clamped to [ChanceFloor, ChanceCeil]; a
    /// degenerate Agi pool ≤ 0 falls to the floor). Success returns true —
    /// the caller ends the battle with outcome Fled immediately; failure
    /// logs the spent turn (no other action this turn).
    /// </summary>
    internal static bool ResolveFlee(
        SeededRng rng,
        List<Combatant> working,
        int partyCount,
        List<BattleLogEntry> log,
        int round,
        int actorIndex)
    {
        Combatant actor = working[actorIndex];
        double partyAgi = AverageLivingAgi(working, 0, partyCount);
        double enemyAgi = AverageLivingAgi(working, partyCount, working.Count - partyCount);
        double pool = partyAgi + enemyAgi;
        double chance = pool > 0
            ? DamageModel.ClampChance(partyAgi / pool)
            : DamageModel.ChanceFloor;

        if (rng.Chance(chance))
        {
            log.Add(new BattleLogEntry(round, actor.Name, BattleActionKind.Flee.ToString(),
                $"{actor.Name}'s flee succeeds: the party escapes"));
            return true;
        }

        log.Add(new BattleLogEntry(round, actor.Name, BattleActionKind.Flee.ToString(),
            $"{actor.Name}'s flee fails: the turn is spent"));
        return false;
    }

    /// <summary>True when at least one combatant of [start, start+count) has Hp &gt; 0.</summary>
    internal static bool AnyLiving(List<Combatant> working, int start, int count)
    {
        for (int i = start; i < start + count; i++)
        {
            if (working[i].Hp > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A fresh snapshot list of the living combatants of [start, start+count)
    /// (the working records — immutable, so sharing is safe).
    /// </summary>
    internal static List<Combatant> LivingSnapshot(List<Combatant> working, int start, int count)
    {
        List<Combatant> living = [];
        for (int i = start; i < start + count; i++)
        {
            if (working[i].Hp > 0)
            {
                living.Add(working[i]);
            }
        }

        return living;
    }

    /// <summary>
    /// The average Agi of the LIVING combatants of [start, start+count)
    /// (0 when none live — the flee chance then falls to its floor).
    /// </summary>
    internal static double AverageLivingAgi(List<Combatant> working, int start, int count)
    {
        double total = 0;
        int living = 0;
        for (int i = start; i < start + count; i++)
        {
            if (working[i].Hp > 0)
            {
                total += EffectiveAgi(working[i]); // M7 T2.4 affix nudges (no RNG)
                living++;
            }
        }

        return living > 0 ? total / living : 0;
    }

    // ═══ Tunable placeholder constants (D7) ═══════════════════════════════
    // The ONE static block the combat design pass (docs/design/combat.md,
    // before M5) retunes: §9's note defers the detailed mechanics — damage
    // formulas, status effects, skill/spell tables, the TP economy, tuning —
    // to that pass. Every number the engine uses lives here; the tests
    // assert invariants, bounds and determinism, never these outputs.

    /// <summary>
    /// The placeholder damage formulas of the M1 combat skeleton (D1/D7):
    /// the single constants + formula block the combat design pass retunes —
    /// see the tunable-constants banner above.
    /// </summary>
    internal static class DamageModel
    {
        // Chance clamps shared by the hit and flee rolls (§9): a roll never
        // drops below ChanceFloor nor rises above ChanceCeil — combat stays
        // possible but never certain.
        internal const double ChanceFloor = 0.05;
        internal const double ChanceCeil = 0.95;

        // Crit: Crt × CritChancePerCrtPoint → the crit chance (≥ 0, capped
        // at CritChanceCeil); a crit multiplies the damage by
        // CritMultiplier and marks the log's "CRITICAL!" feedback (§9).
        // T2.2 retune (docs/design/combat.md §7): 0.01 → 0.005 — a level-10
        // fencer (Crt 48) crits 24% of the time rather than hitting the 50%
        // cap; crit stays exciting, not constant. Unchanged: ChanceFloor/
        // ChanceCeil, CritChanceCeil, CritMultiplier, resistance caps,
        // GuardMultiplier/GuardTpGain, MinDamage.
        internal const double CritChancePerCrtPoint = 0.005;
        internal const double CritChanceCeil = 0.5;
        internal const double CritMultiplier = 2.0;

        // Physical mitigation: the target's average Slash/Blunt/Pierce
        // resistance (clamped to [0, PhysicalResistanceCapPercent]) reduces
        // the incoming damage by that percent.
        internal const int PhysicalResistanceCapPercent = 90;

        // Elemental mitigation (M5 T2.1, docs/design/combat.md §2): a spell
        // with Element fire/ice/volt/holy/dark is reduced by the target's
        // matching resistance axis, clamped to [0,
        // ElementalResistanceCapPercent]; an arcane spell (Element null)
        // has no resistance axis (mitigation ×1.0).
        internal const int ElementalResistanceCapPercent = 90;

        // Guard (§9 "damage reduction, TP regen"): incoming damage ×
        // GuardMultiplier until the actor's next turn start; the actor also
        // regenerates GuardTpGain Tp (capped at its MaxTp) — placeholders.
        internal const double GuardMultiplier = 0.5;
        internal const int GuardTpGain = 2;

        // Every landed hit deals at least MinDamage — mitigation AND guard
        // can drive the raw product below 1, so FinalDamage clamps up (the
        // documented mitigation floor).
        internal const int MinDamage = 1;

        // M7 T2.4 affix wiring (the AffixDef descriptors carry their own
        // magnitudes from Affixes.cs; these two engine-side knobs cap/scale
        // them): FirstStrikeInitiativeNudge is the deterministic effective-
        // Agi nudge for Swift's "earlier initiative" (plus the affix's +Agi
        // stat), and DamageReductionCapPercent caps Armored's incoming-
        // damage reduction so damage can never fall to zero.
        internal const int FirstStrikeInitiativeNudge = 5;
        internal const int DamageReductionCapPercent = 90;

        /// <summary>Clamps a roll chance into [ChanceFloor, ChanceCeil].</summary>
        internal static double ClampChance(double chance) => Math.Clamp(chance, ChanceFloor, ChanceCeil);

        /// <summary>
        /// The crit chance: <c>min(CritChanceCeil, max(0, clamp(crt ×
        /// CritChancePerCrtPoint + bonusPoints/100.0, 0..CritChanceCeil)))</c>
        /// — the ability +25 crit bonus adds 25 percentage points, capped at
        /// CritChanceCeil (docs/design/combat.md §2/§5).
        /// </summary>
        internal static double CritChance(int crt, int bonusPoints = 0) =>
            Math.Max(0.0, Math.Min(CritChanceCeil,
                Math.Clamp(crt * CritChancePerCrtPoint + bonusPoints / 100.0, 0.0, CritChanceCeil)));

        /// <summary>
        /// The raw physical damage of an attack (docs/design/combat.md §2):
        /// <c>max(MinDamage, effAtk × powerPercent/100.0 − effDef)</c>,
        /// BEFORE the crit multiplier, mitigation and guard. Curse scales
        /// effAtk/effDef by <see cref="StatusEffects.CurseStatMultiplier"/>
        /// (rounded away from zero). Power 100% is the M1 Attack formula.
        /// </summary>
        internal static double RawPhysicalDamage(
            Combatant attacker,
            Combatant target,
            int powerPercent = 100,
            bool attackerCursed = false,
            bool targetCursed = false)
        {
            int atk = attackerCursed ? StatusEffects.CurseModifier(attacker.Atk) : attacker.Atk;
            int def = targetCursed ? StatusEffects.CurseModifier(target.Def) : target.Def;
            return Math.Max(MinDamage, atk * (powerPercent / 100.0) - def);
        }

        /// <summary>
        /// The raw magical damage of a spell (docs/design/combat.md §2):
        /// <c>max(MinDamage, effMDef × powerPercent/100.0 − effMDefTarget)</c>
        /// — caster MDef is magic power, target MDef magic defense; Curse
        /// scales both by 0.75 (rounded away from zero).
        /// </summary>
        internal static double RawMagicalDamage(
            Combatant attacker,
            Combatant target,
            int powerPercent,
            bool attackerCursed = false,
            bool targetCursed = false)
        {
            int power = attackerCursed ? StatusEffects.CurseModifier(attacker.MDef) : attacker.MDef;
            int defense = targetCursed ? StatusEffects.CurseModifier(target.MDef) : target.MDef;
            return Math.Max(MinDamage, power * (powerPercent / 100.0) - defense);
        }

        /// <summary>
        /// The heal amount of a healing spell (docs/design/combat.md §2):
        /// <c>max(1, round(effMDef × powerPercent/100.0, AwayFromZero))</c>.
        /// </summary>
        internal static int HealAmount(Combatant caster, int powerPercent, bool casterCursed = false)
        {
            int mdef = casterCursed ? StatusEffects.CurseModifier(caster.MDef) : caster.MDef;
            return Math.Max(1, (int)Math.Round(mdef * (powerPercent / 100.0), MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// The mitigation factor of a target's physical resistances: the
        /// average Slash/Blunt/Pierce (clamped to [0,
        /// PhysicalResistanceCapPercent]) taken away from 1 — an average of
        /// 60 leaves 0.4 of the damage.
        /// </summary>
        internal static double MitigationFactor(CharacterResistances resistances) =>
            1.0 - Math.Clamp((resistances.Slash + resistances.Blunt + resistances.Pierce) / 3.0,
                0, PhysicalResistanceCapPercent) / 100.0;

        /// <summary>
        /// The mitigation factor of a spell's element against the target's
        /// matching resistance axis (docs/design/combat.md §2): Element null
        /// (arcane) is unmitigated (1.0); fire/ice/volt/holy/dark is reduced
        /// by clamp(resist[Element], 0, ElementalResistanceCapPercent) / 100.
        /// </summary>
        internal static double ElementalMitigationFactor(CharacterResistances resistances, string? element)
        {
            if (element is null)
            {
                return 1.0; // arcane — no resistance axis
            }

            int resistance = element switch
            {
                "fire" => resistances.Fire,
                "ice" => resistances.Ice,
                "volt" => resistances.Volt,
                "holy" => resistances.Holy,
                "dark" => resistances.Dark,
                _ => throw new ArgumentException(
                    $"Unknown damage element '{element}' (spec §8.3 axes).", nameof(element)),
            };

            return 1.0 - Math.Clamp(resistance, 0, ElementalResistanceCapPercent) / 100.0;
        }

        /// <summary>
        /// The final landed damage: rounded half away from zero and clamped
        /// up to MinDamage (mitigation/guard CAN push the raw product below
        /// 1 — the clamp is the documented floor).
        /// </summary>
        internal static int FinalDamage(double damage) =>
            Math.Max(MinDamage, (int)Math.Round(damage, MidpointRounding.AwayFromZero));
    }
}
