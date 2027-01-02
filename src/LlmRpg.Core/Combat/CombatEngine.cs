using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Combat;

// Deterministic: one SeededRng(request.Seed) stream in a fixed draw order. Hp is not floored at 0 (dead = Hp ≤ 0); guard/status state is engine-internal and never persisted.

/// <summary>The outcome of a finished battle (spec §9): Victory — every enemy fell; Defeat — the whole party fell, or the round cap stalemate-d the battle out (the documented placeholder, D7); Fled — the party's flee roll succeeded and the battle ended immediately.</summary>
public enum BattleOutcome
{
    /// <summary>All enemies are dead — the party wins (the §9 XP/loot resolution lands with the battle screen).</summary>
    Victory,

    /// <summary>The whole party fell, or the battle stalemate-d past MaxRounds (documented placeholder — D7).</summary>
    Defeat,

    /// <summary>The party's AGI-based flee roll succeeded (§9) — the battle ends immediately.</summary>
    Fled,
}

/// <summary>One combat log entry (spec §9 "colored battle log per actor"): one entry per action taken — Round the 1-based round, the acting combatant's name, Action the action kind's name ("Attack" / "Guard" / "Flee") and Detail the human-readable line: attack lines carry the damage number plus the "MISS" / "CRITICAL!" markers (§9 feedback), guard lines the Tp regen and flee lines the attempt's fate. ActorIndex / TargetIndexes carry the IDENTITY of the actor and affected combatant(s) as indices into the battle's stable working order (party then enemies — the FinalState order), so presentation can anchor floaters and turn-order tokens to the exact combatant even when names repeat (e.g. two "giant_rat" enemies); TargetIndexes is parallel to the Detail's per-target segments for multi-target actions and null for actor-only actions (Guard/Flee). Entries built without identity (legacy / synthetic) leave both null — consumers must not fall back to name matching. Equality compares TargetIndexes by sequence, not by reference.</summary>
public record BattleLogEntry(
    int Round,
    string ActorName,
    string Action,
    string Detail,
    int? ActorIndex = null,
    IReadOnlyList<int>? TargetIndexes = null)
{
    /// <summary>Record equality with TargetIndexes compared by sequence (null and empty are equivalent) — Simulate and BattleSession build separate list instances for the same entry.</summary>
    public virtual bool Equals(BattleLogEntry? other) =>
        other is not null
        && Round == other.Round
        && string.Equals(ActorName, other.ActorName, StringComparison.Ordinal)
        && string.Equals(Action, other.Action, StringComparison.Ordinal)
        && string.Equals(Detail, other.Detail, StringComparison.Ordinal)
        && ActorIndex == other.ActorIndex
        && (TargetIndexes ?? []).SequenceEqual(other.TargetIndexes ?? []);

    /// <summary>Hash consistent with <see cref="Equals(BattleLogEntry?)"/> (sequence hash over TargetIndexes).</summary>
    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Round);
        hash.Add(ActorName, StringComparer.Ordinal);
        hash.Add(Action, StringComparer.Ordinal);
        hash.Add(Detail, StringComparer.Ordinal);
        hash.Add(ActorIndex);
        foreach (int target in TargetIndexes ?? [])
        {
            hash.Add(target);
        }

        return hash.ToHashCode();
    }
}

/// <summary>The inputs of one CombatEngine.Simulate battle: the deterministic Seed driving EVERY roll, the party and enemy combatant lists (the engine works on copies and never mutates the inputs) and the round cap MaxRounds (default 100; exceeding it stalemates the battle into a Defeat — the documented placeholder). Combatant Ids are the identity key for every id-based lookup (targeting, StatusesOf, FinalState overlay), so they must be unique across Party ∪ Enemies — Simulate and BattleSession reject duplicates (and null/blank Ids) at battle construction; duplicate names are fine, only Ids must differ.</summary>
public record BattleRequest(
    long Seed,
    IReadOnlyList<Combatant> Party,
    IReadOnlyList<Combatant> Enemies,
    int MaxRounds = 100,
    IReadOnlyList<InventoryItem>? Items = null);

/// <summary>The state handed to the party policy on each player actor's turn: the current Round, the acting combatant's working snapshot (current Hp/Tp) and the LIVING party / enemy snapshots the policy may target. The living lists always contain the acting combatant's side — the engine never calls the policy when its side is empty (the end conditions stop the battle the instant one is met).</summary>
public record BattleContext(
    int Round,
    Combatant Actor,
    IReadOnlyList<Combatant> LivingParty,
    IReadOnlyList<Combatant> LivingEnemies);

/// <summary>The battle action vocabulary (docs/design/combat.md §5): Attack (the default physical engagement), Guard (§9 "damage reduction, TP regen"), Flee (§9 "AGI-based chance; failure = lose turn" — party-level, player-only), and Spell (ability-table actions carrying a BattleAction.AbilityId) and Item (a consumable use carrying a BattleAction.ItemId resolved through the ConsumableEffects table). Existing numeric values are unchanged (Item is appended).</summary>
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

    /// <summary>Use a consumable item (carries BattleAction.ItemId).</summary>
    Item,
}

/// <summary>One battle action decision: the Kind plus the target id the action names, the ability id (for BattleActionKind.Skill / BattleActionKind.Spell) and the item id (for BattleActionKind.Item). For Attack and enemy-target abilities a null / unknown / dead TargetId falls back to a seeded re-pick over the living enemies (combatant Ids are unique per battle — enforced at battle construction — so a named id resolves to at most one combatant); for Ally-target abilities it falls back to the actor itself with no RNG draw.</summary>
public record BattleAction(BattleActionKind Kind, string? TargetId, string? AbilityId = null, string? ItemId = null);

/// <summary>The outcome of a finished CombatEngine.Simulate battle: the Outcome, the number of rounds played ( — a cap-hit stalemate reports MaxRounds), the full (one entry per action, in execution order) and the hp/tp snapshot of ALL combatants (living AND dead) in the stable input order — the original Party order then the Enemies order. Deterministic: the same request + policy yields an equal result every run.</summary>
public record BattleResult(
    BattleOutcome Outcome,
    int Rounds,
    IReadOnlyList<BattleLogEntry> Log,
    IReadOnlyList<Combatant> FinalState,
    IReadOnlyList<InventoryItem>? ConsumedItems = null);

/// <summary>The outcome of an actor's turn-start status resolution.</summary>
internal enum TurnStartOutcome
{
    /// <summary>No skip status — the actor acts normally.</summary>
    Act,

    /// <summary>Freeze or Stun skipped the action (guard cleared, DoTs ticked, end of turn still runs).</summary>
    Skipped,

    /// <summary>A Burn/Poison tick killed the actor (statuses cleared, no action, no end of turn).</summary>
    Died,
}

/// <summary>The combat engine (spec §9, D1/D5/D7): Simulate runs the full deterministic battle loop — seeded initiative (§9 "AGI nudges order"), action resolution, the attack-only enemy AI (rng.Pick over the living party) and the outcome rules (Victory / Defeat / Fled; a stalemate counts as Defeat — documented placeholder).</summary>
public static class CombatEngine
{
    /// <summary>Simulates one battle (spec §9): working copies of the request's combatants (the inputs are never mutated), a round loop ordered by seeded initiative (Agi descending, ties shuffled per round), one log entry per action and the end conditions — all enemies dead → Victory, all party dead → Defeat, a successful party flee → Fled, round &gt; MaxRounds → Defeat (the documented stalemate placeholder).</summary>
    /// <exception cref="ArgumentNullException">request, partyPolicy, , BattleRequest.Enemies or the policy's returned action is null.</exception>
    /// <exception cref="ArgumentException">A combatant Id is null/blank, a Party/Enemies entry is null, or an Id repeats across Party ∪ Enemies (the message names the duplicate).</exception>
    /// <exception cref="ArgumentOutOfRangeException">The policy returned an unknown BattleActionKind value.</exception>
    public static BattleResult Simulate(BattleRequest request, Func<BattleContext, BattleAction> partyPolicy)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(partyPolicy);
        ArgumentNullException.ThrowIfNull(request.Party);
        ArgumentNullException.ThrowIfNull(request.Enemies);
        ValidateUniqueCombatantIds(request);

        // ONE generator drives EVERY roll in a FIXED draw order — the
        SeededRng rng = new(request.Seed);

        // Working copies — Combatant is immutable, so the engine rebinds
        List<Combatant> working = [];
        working.AddRange(request.Party);
        working.AddRange(request.Enemies);
        int partyCount = request.Party.Count;
        int enemyCount = request.Enemies.Count;
        bool[] guarding = new bool[working.Count];
        List<ActiveStatus>[] statuses = NewStatusState(working.Count);
        List<BattleLogEntry> log = [];
        BattleItemStock stock = new(request.Items);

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
                roundsPlayed = Math.Max(0, request.MaxRounds);
                outcome = BattleOutcome.Defeat;
                break;
            }

            roundsPlayed = round;

            foreach (int index in InitiativeOrder(rng, working))
            {
                if (working[index].Hp <= 0)
                {
                    continue;
                }

                TurnStartOutcome start = ResolveTurnStart(working, guarding, statuses, log, round, index);

                if (start == TurnStartOutcome.Died)
                {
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
                    ResolveAttack(rng, working, guarding, statuses, log, round, index,
                        PartyTargetIndex(rng, working, partyCount));
                }

                ResolveTurnEnd(working, statuses, index);

                outcome = EndCondition(working, partyCount, enemyCount, fled);
                if (outcome is not null)
                {
                    break;
                }
            }
        }

        ClearStatuses(statuses);

        IReadOnlyList<InventoryItem> consumed = stock.Consumed;
        return new BattleResult(outcome.Value, roundsPlayed, [.. log], [.. working],
            consumed.Count > 0 ? consumed : null);
    }

    /// <summary>Enforces the battle's Id-uniqueness invariant once, at battle construction, shared by <see cref="Simulate"/> and <see cref="BattleSession"/>: every combatant in Party ∪ Enemies must carry a distinct, non-blank Id (ordinal comparison, party scanned before enemies so the first repeat in working order is reported). Id is the identity key for every id-based lookup (ResolveEnemyTarget / ability and item targets, BattleSession.StatusesOf, CombatFlow's FinalState overlay), so a duplicate would silently collapse explicit targeting to the first match; null/blank Ids are rejected too (they are not usable identities — cf. PartyOps' blank-id rejection — and two of them would be duplicates in any case). Duplicate <em>names</em> remain legal. Callers must have null-checked request / Party / Enemies first.</summary>
    /// <exception cref="ArgumentException">A Party/Enemies entry is null, a combatant Id is null/blank, or an Id repeats across Party ∪ Enemies (the message names the duplicate Id).</exception>
    internal static void ValidateUniqueCombatantIds(BattleRequest request)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ValidateSide(request.Party, "Party");
        ValidateSide(request.Enemies, "Enemies");

        void ValidateSide(IReadOnlyList<Combatant> side, string sideName)
        {
            for (int i = 0; i < side.Count; i++)
            {
                Combatant combatant = side[i];
                if (combatant is null)
                {
                    throw new ArgumentException(
                        $"BattleRequest.{sideName}[{i}] is a null combatant.", nameof(request));
                }

                if (string.IsNullOrWhiteSpace(combatant.Id))
                {
                    throw new ArgumentException(
                        $"Combatant '{combatant.Name}' in BattleRequest.{sideName}[{i}] has a null or blank Id — combatant Ids must be non-blank and unique across Party and Enemies.",
                        nameof(request));
                }

                if (!seen.Add(combatant.Id))
                {
                    throw new ArgumentException(
                        $"Duplicate combatant id '{combatant.Id}' in BattleRequest.{sideName}[{i}] — combatant Ids must be unique across Party and Enemies (id-based targeting resolves to the first match, so duplicates silently collapse explicit targeting).",
                        nameof(request));
                }
            }
        }
    }

    // Engine internals — the draw order above is FIXED; keep it.

    /// <summary>Builds the round's initiative order (§9 "AGI nudges order"): the LIVING combatants ordered by EFFECTIVE Agi DESCENDING (a stable sort — the input order breaks equal effective Agi pre-shuffle), then each maximal run of EQUAL effective Agi is shuffled IN PLACE with the seeded rng. Effective Agi folds in the affix nudges (Enraged AgiPoints while below its threshold, Swift's FirstStrike nudge); an un-affixed combatant's effective Agi is its raw Agi, so the order and draws are unchanged.</summary>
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

    /// <summary>Resolves the working index a player Attack targets: must name a LIVING enemy. A null / unknown / dead id falls back to a SEEDED re-pick over the living enemies — one deterministic draw keeps the stream fixed (the documented invalid-target fallback). A named id resolves to at most one combatant because battle construction enforces unique Ids across Party ∪ Enemies.</summary>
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

    /// <summary>The enemy-AI target (D1 placeholder): rng.Pick over the LIVING party members (uniform, one draw). The living party is never empty when an enemy acts — the wipe check ends the battle the instant the last member falls.</summary>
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

    /// <summary>Allocates the engine-internal status state: one EMPTY ActiveStatus list per working index (party then enemies). Statuses live nowhere on Combatant and are never persisted.</summary>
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

    /// <summary>True when the list carries an unexpired status of kind.</summary>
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

    /// <summary>Applies a status non-stackingly: an active entry is refreshed to max(currentRemaining, duration); otherwise the status is added with the full duration.</summary>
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

    /// <summary>Resolves an actor's turn start (docs/design/combat.md §3 steps 1–4): guard clears at the start of the turn even if the turn is skipped → Burn ticks (5% MaxHp, min 1, duration −1, Status log) → a Burn death clears the actor's statuses and returns at once (Poison / Freeze / Stun never tick on a corpse) → Poison ticks (4% MaxHp, min 1, duration −1, Status log) → a tick death clears the actor's statuses and returns (the caller checks end conditions at once) → Freeze skips (duration −1, log) else Stun skips (duration −1, log) → otherwise TurnStartOutcome.Act. Status ticks and skips draw NO RNG.</summary>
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
                $"{actor.Name} suffers {damage} burn damage", ActorIndex: index, TargetIndexes: [index]));
            if (actor.Hp <= 0)
            {
                actorStatuses.Clear();
                return TurnStartOutcome.Died;
            }
        }

        if (HasStatus(actorStatuses, StatusEffectKind.Poison))
        {
            int damage = StatusEffects.TickDamage(actor.MaxHp, StatusEffectKind.Poison);
            working[index] = actor with { Hp = actor.Hp - damage };
            actor = working[index];
            DecrementStatus(actorStatuses, StatusEffectKind.Poison);
            log.Add(new BattleLogEntry(round, actor.Name, "Status",
                $"{actor.Name} suffers {damage} poison damage", ActorIndex: index, TargetIndexes: [index]));
        }

        if (actor.Hp <= 0)
        {
            actorStatuses.Clear();
            return TurnStartOutcome.Died;
        }

        if (HasStatus(actorStatuses, StatusEffectKind.Freeze))
        {
            DecrementStatus(actorStatuses, StatusEffectKind.Freeze);
            log.Add(new BattleLogEntry(round, actor.Name, "Status",
                $"{actor.Name} is frozen and loses the turn", ActorIndex: index, TargetIndexes: [index]));
            return TurnStartOutcome.Skipped;
        }

        if (HasStatus(actorStatuses, StatusEffectKind.Stun))
        {
            DecrementStatus(actorStatuses, StatusEffectKind.Stun);
            log.Add(new BattleLogEntry(round, actor.Name, "Status",
                $"{actor.Name} is stunned and loses the turn", ActorIndex: index, TargetIndexes: [index]));
            return TurnStartOutcome.Skipped;
        }

        return TurnStartOutcome.Act;
    }

    /// <summary>Resolves an actor's turn end (docs/design/combat.md §3 step 6): living actors only (acted or skipped) — an active Curse's duration decrements by 1 and every status at 0 is removed. A dead actor's statuses stay cleared.</summary>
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

    /// <summary>The single end-condition check shared by Simulate and BattleSession, in the documented order: a successful flee → Fled, every enemy dead → Victory, every party member dead → Defeat; null while the battle is undecided.</summary>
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

    /// <summary>Resolves one Attack action and logs it (§9; docs/design/combat.md §2 power-100% physical case): the hit roll (evasionPool = Hit + Eva, target Eva treated as 0 while Frozen; chance clamped to [ChanceFloor, ChanceCeil]; a degenerate Hit+Eva ≤ 0 falls to the floor) — a MISS ends the action; the damage pipeline runs through : raw physical damage (max MinDamage, effAtk − effDef; Curse scales effAtk/effDef by 0.75) → crit ×CritMultiplier (rolled ONLY on a hit) → the target's physical-resistance mitigation → the guard halving → the final damage (rounded half away from zero, clamped up to MinDamage).</summary>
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

        int targetEva = HasStatus(statuses[targetIndex], StatusEffectKind.Freeze) ? 0 : target.Eva;
        int evasionPool = attacker.Hit + targetEva;
        double hitChance = evasionPool > 0
            ? DamageModel.ClampChance(attacker.Hit / (double)evasionPool)
            : DamageModel.ChanceFloor;
        if (!rng.Chance(hitChance))
        {
            log.Add(new BattleLogEntry(round, attacker.Name, BattleActionKind.Attack.ToString(),
                $"{attacker.Name} attacks {target.Name}: MISS", ActorIndex: actorIndex, TargetIndexes: [targetIndex]));
            return;
        }

        // Enraged folds into the attacker's effective Atk before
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
            rawDamage *= DamageModel.CritMultiplier;
        }

        // Damage pipeline: physical base × physical mitigation, plus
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
            statuses[targetIndex].Clear();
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

        log.Add(new BattleLogEntry(round, attacker.Name, BattleActionKind.Attack.ToString(), detail,
            ActorIndex: actorIndex, TargetIndexes: [targetIndex]));
    }

    /// <summary>Enumerates the affixes carried by combatant from its value-comparable id carrier (AffixId1 then AffixId2 — stack order); an un-affixed combatant yields nothing (empty — zero work, zero RNG).</summary>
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

    /// <summary>The combatant's effective Atk for outgoing physical damage: while below any carried Enrage hook's HpThreshold × MaxHp the Enraged percent bonuses sum and scale the raw Atk (rounded away from zero); otherwise the raw Atk. Deterministic, no RNG; un-affixed = raw Atk.</summary>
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

    /// <summary>The combatant's effective Agi for initiative/order evaluation: raw Agi + Enraged AgiPoints while below the hook's threshold + the deterministic FirstStrike nudge for Swift. No RNG; un-affixed = raw Agi.</summary>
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

    /// <summary>The incoming-damage multiplier of a target's carried DamageReductionPercent affixes (Armored): 1 − clamp(summed percent, 0, DamageReductionCapPercent)/100; 1.0 when un-affixed (no draw, no effect).</summary>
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

    /// <summary>Applies the affixed attacker's on-hit StatusHooks: for each carried affix in carrier order and each hook in list order, ONE rng.Chance draw at StatusEffects.ApplicationChance(BaseChance, StatusEffects.ResistAxis(Status, target.Resistances)) → ApplyStatus with StatusEffects.Duration(kind). Only called when the hit left the target alive; an un-affixed attacker (or one with no hooks) draws nothing.</summary>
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

    /// <summary>Validates a player Skill/Spell action against the ability table (docs/design/combat.md §5): null/unknown AbilityId → ArgumentException naming the id; kind mismatch → ArgumentException; ability not in the actor's class skills or actor.Level below MinLevel → ArgumentException; insufficient TP → InvalidOperationException naming the actor and cost. No state is modified and no RNG is drawn before validation passes.</summary>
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

    /// <summary>Validates the effect-side preconditions that the per-target loop would otherwise only discover mid-resolution — an unknown Target/Effect kind, a spell-Damage element with no resistance axis, or an unknown status kind in Statuses. All are checked before ResolveAbilityTargets and before any TP deduction or working-state mutation, so a corrupt ability definition fails atomically (the loop's own ElementalMitigationFactor / ResistAxis / Duration / StatusDisplayName throws are then unreachable). Draws no RNG.</summary>
    private static void ValidateAbilityEffectPreconditions(AbilityDef ability)
    {
        if (!Enum.IsDefined(ability.Target))
        {
            throw new ArgumentOutOfRangeException(nameof(ability), $"Unknown ability target '{ability.Target}'.");
        }

        if (!Enum.IsDefined(ability.Effect))
        {
            throw new ArgumentOutOfRangeException(nameof(ability), $"Unknown ability effect '{ability.Effect}'.");
        }

        if (ability.Kind == AbilityKind.Spell
            && ability.Effect == AbilityEffect.Damage
            && ability.Element is not null
            && ability.Element is not ("fire" or "ice" or "volt" or "holy" or "dark"))
        {
            throw new ArgumentException(
                $"Unknown damage element '{ability.Element}' (spec §8.3 axes).", nameof(ability));
        }

        if (ability.Statuses is not null)
        {
            foreach (StatusApplication application in ability.Statuses)
            {
                if (!Enum.IsDefined(application.Kind))
                {
                    throw new ArgumentOutOfRangeException(nameof(ability),
                        $"Unknown status effect kind '{application.Kind}'.");
                }
            }
        }
    }

    /// <summary>Resolves the working target indices of an ability at action start (docs/design/combat.md §5 target rules): Enemy = one living enemy named by TargetId or one seeded rng.Pick fallback; Ally = one living party member named by TargetId or the actor itself with NO RNG draw; Self = the actor; AllEnemies / AllAllies = living targets at action start in input order.</summary>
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

    /// <summary>Applies an ability's Statuses list to a living target in list order (docs/design/combat.md §3): chance = base × (1 − clamp(axisResist, 0, 90)/100) clamped [0, 1]; ONE rng.Chance draw is consumed for every (target, status) pair even at 0 or 1. Success refreshes to max(currentRemaining, duration) and logs the status display name; failure logs "resisted".</summary>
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

    /// <summary>Resolves one Skill/Spell action (docs/design/combat.md §5) shared by Simulate and BattleSession: validate the ability, its effect preconditions and its targets BEFORE any mutation (mirroring ResolveItem — a target-resolution throw, e.g. an Enemy pick over no living enemies, or an unknown target/effect/element/status kind, leaves Tp, Hp, statuses, guard flags and the log untouched) → deduct TpCost (never negative) → per target: damaging effects roll hit (Freeze zeros Eva) → crit on hit → physical or magical damage (spell = MDef power vs target MDef; element mitigated by the matching resistance axis; arcane element null unmitigated) → guard ×0.5 → FinalDamage floor → status applications in list order; heals scale MDef and cap at MaxHp with no RNG and log the ACTUAL capped delta (newHp − oldHp, "+0 HP" at full HP); Support applies statuses/guards/cleanse with no hit/crit.</summary>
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
        ValidateAbilityEffectPreconditions(ability);

        // Resolve targets BEFORE deducting TP or mutating anything: a throw
        // here (unknown target kind, or an Enemy re-pick over no living
        // enemies) must leave the paused turn exactly as it was, so a
        // BattleSession caller can retry. Target resolution is the only
        // RNG draw before the effects, and the TP deduction draws none, so
        // reordering it after resolution does not change the draw order.
        List<int> targets = ResolveAbilityTargets(rng, working, actorIndex, partyCount, ability.Target, action.TargetId);

        working[actorIndex] = actor with { Tp = actor.Tp - ability.TpCost };
        List<(string Name, string Result, int TargetIndex)> results = new(targets.Count);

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
                            break;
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
                    int newHp = Math.Min(healTarget.MaxHp, healTarget.Hp + amount);
                    working[targetIndex] = healTarget with { Hp = newHp };
                    // Log the ACTUAL capped delta (newHp - oldHp), not the
                    // uncapped amount: a target at MaxHp-1 logs "+1 HP" and
                    // a full-HP target still logs "+0 HP" (zero-delta
                    // tokens are kept — see ResolveItem/ResolveGuard).
                    tokens.Add($"+{newHp - healTarget.Hp} HP");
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

            results.Add((targetName, string.Join(" ", tokens), targetIndex));
        }

        bool selfGuarded = false;
        if (ability.SelfGuard && working[actorIndex].Hp > 0)
        {
            guarding[actorIndex] = true;
            selfGuarded = true;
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

        if (selfGuarded)
        {
            // Actor-side indication only: the guard belongs to the actor
            // (guarding[actorIndex] above), not to the last target. Name the
            // actor explicitly in a parenthetical suffix so the token cannot
            // be read as part of a target's result segment; TargetIndexes
            // stays parallel to the per-target segments, and the entry's
            // ActorIndex carries the actor's identity.
            detail += $" ({actor.Name} guarded)";
        }

        // TargetIndexes stays parallel to the Detail's per-target segments
        // (results order == targets order), so a multi-target entry's segment
        // k belongs to targets[k] even when target names repeat.
        log.Add(new BattleLogEntry(round, actor.Name, ability.Kind.ToString(), detail,
            ActorIndex: actorIndex, TargetIndexes: [.. targets]));
    }

    /// <summary>Resolves one Item action shared by Simulate and BattleSession: validates the actor (player only), the item id (known catalog consumable with a ConsumableEffects row), the held stock and the ally target — all BEFORE mutating state, so an invalid use throws and leaves the paused turn and stock intact. HP/TP restores log the ACTUAL capped delta (new − old, "+0 HP"/"+0 TP" at full) while consumption is unchanged.</summary>
    /// <exception cref="ArgumentException">The actor is not a player, the kind is not Item, ItemId is null / unknown / non-consumable / has no effect row, or TargetId does not name a living party member.</exception>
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

        stock.Consume(def.Id);

        Combatant target = working[targetIndex];
        List<string> tokens = [];

        if (effect.HealsHp)
        {
            int amount = effect.HealAmount(target.MaxHp);
            int newHp = Math.Min(target.MaxHp, target.Hp + amount);
            working[targetIndex] = target with { Hp = newHp };
            // Log the ACTUAL capped delta, not the uncapped amount; a
            // full-HP target still logs "+0 HP" (zero-delta tokens are
            // kept so the token shape and consumption stay unchanged).
            tokens.Add($"+{newHp - target.Hp} HP");
        }

        if (effect.RestoreTp > 0)
        {
            Combatant current = working[targetIndex];
            int newTp = Math.Min(current.MaxTp, current.Tp + effect.RestoreTp);
            working[targetIndex] = current with { Tp = newTp };
            // Log the ACTUAL capped delta; a full-TP target still logs
            // "+0 TP".
            tokens.Add($"+{newTp - current.Tp} TP");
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
            $"{actor.Name} uses {def.Name} on {target.Name}: {string.Join(" ", tokens)}",
            ActorIndex: actorIndex, TargetIndexes: [targetIndex]));
    }

    /// <summary>Resolves the working index an Item action targets: a null TargetId targets the acting actor itself; otherwise the id must name a LIVING party member — an unknown, enemy or fallen id throws ArgumentException naming the id. Draws no RNG.</summary>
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

    /// <summary>Removes every active entry of kind; true when one was cured.</summary>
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

    /// <summary>Resolves one Guard action (§9 "damage reduction, TP regen"): the actor's engine-internal guard flag goes up — incoming damage × GuardMultiplier until the actor's NEXT action — and GuardTpGain Tp is added to the working copy, capped at MaxTp (placeholders, D7); the log reports the ACTUAL capped delta (newTp − oldTp, "Tp +0" at full TP).</summary>
    internal static void ResolveGuard(
        List<Combatant> working,
        bool[] guarding,
        List<BattleLogEntry> log,
        int round,
        int actorIndex)
    {
        Combatant actor = working[actorIndex];
        guarding[actorIndex] = true;
        int newTp = Math.Min(actor.Tp + DamageModel.GuardTpGain, actor.MaxTp);
        working[actorIndex] = actor with { Tp = newTp };
        // Log the ACTUAL capped delta (newTp - oldTp), not GuardTpGain: an
        // actor at MaxTp-1 logs "Tp +1" and a full-TP actor still logs
        // "Tp +0".
        log.Add(new BattleLogEntry(round, actor.Name, BattleActionKind.Guard.ToString(),
            $"{actor.Name} guards: incoming damage halved, Tp +{newTp - actor.Tp}",
            ActorIndex: actorIndex));
    }

    /// <summary>Resolves one Flee attempt (§9 "AGI-based chance; failure = lose turn"): a PARTY-LEVEL roll — the living party's average Agi against the living enemies' (chance clamped to [ChanceFloor, ChanceCeil]; a degenerate Agi pool ≤ 0 falls to the floor). Success returns true — the caller ends the battle with outcome Fled immediately; failure logs the spent turn (no other action this turn).</summary>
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
                $"{actor.Name}'s flee succeeds: the party escapes", ActorIndex: actorIndex));
            return true;
        }

        log.Add(new BattleLogEntry(round, actor.Name, BattleActionKind.Flee.ToString(),
            $"{actor.Name}'s flee fails: the turn is spent", ActorIndex: actorIndex));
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

    /// <summary>A fresh snapshot list of the living combatants of [start, start+count) (the working records — immutable, so sharing is safe).</summary>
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

    /// <summary>The average Agi of the LIVING combatants of [start, start+count) (0 when none live — the flee chance then falls to its floor).</summary>
    internal static double AverageLivingAgi(List<Combatant> working, int start, int count)
    {
        double total = 0;
        int living = 0;
        for (int i = start; i < start + count; i++)
        {
            if (working[i].Hp > 0)
            {
                total += EffectiveAgi(working[i]);
                living++;
            }
        }

        return living > 0 ? total / living : 0;
    }

    /// <summary>The placeholder damage formulas (D1/D7): the single constants + formula block the combat design pass retunes (see the note above).</summary>
    internal static class DamageModel
    {
        // Chance clamps shared by the hit and flee rolls (§9): a roll never
        internal const double ChanceFloor = 0.05;
        internal const double ChanceCeil = 0.95;

        internal const double CritChancePerCrtPoint = 0.005;
        internal const double CritChanceCeil = 0.5;
        internal const double CritMultiplier = 2.0;

        // Physical mitigation: the target's average Slash/Blunt/Pierce
        internal const int PhysicalResistanceCapPercent = 90;

        // Elemental mitigation (docs/design/combat.md §2): a spell
        internal const int ElementalResistanceCapPercent = 90;

        internal const double GuardMultiplier = 0.5;
        internal const int GuardTpGain = 2;

        // Every landed hit deals at least MinDamage — mitigation AND guard
        internal const int MinDamage = 1;

        // Affix wiring (the AffixDef descriptors carry their own
        internal const int FirstStrikeInitiativeNudge = 5;
        internal const int DamageReductionCapPercent = 90;

        /// <summary>Clamps a roll chance into [ChanceFloor, ChanceCeil].</summary>
        internal static double ClampChance(double chance) => Math.Clamp(chance, ChanceFloor, ChanceCeil);

        /// <summary>The crit chance: min(CritChanceCeil, max(0, clamp(crt × CritChancePerCrtPoint + bonusPoints/100.0, 0..CritChanceCeil))) — the ability +25 crit bonus adds 25 percentage points, capped at CritChanceCeil (docs/design/combat.md §2/§5).</summary>
        internal static double CritChance(int crt, int bonusPoints = 0) =>
            Math.Max(0.0, Math.Min(CritChanceCeil,
                Math.Clamp(crt * CritChancePerCrtPoint + bonusPoints / 100.0, 0.0, CritChanceCeil)));

        /// <summary>The raw physical damage of an attack (docs/design/combat.md §2): max(MinDamage, effAtk × powerPercent/100.0 − effDef), BEFORE the crit multiplier, mitigation and guard. Curse scales effAtk/effDef by StatusEffects.CurseStatMultiplier (rounded away from zero).</summary>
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

        /// <summary>The raw magical damage of a spell (docs/design/combat.md §2): max(MinDamage, effMDef × powerPercent/100.0 − effMDefTarget) — caster MDef is magic power, target MDef magic defense; Curse scales both by 0.75 (rounded away from zero).</summary>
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

        /// <summary>The heal amount of a healing spell (docs/design/combat.md §2): max(1, round(effMDef × powerPercent/100.0, AwayFromZero)).</summary>
        internal static int HealAmount(Combatant caster, int powerPercent, bool casterCursed = false)
        {
            int mdef = casterCursed ? StatusEffects.CurseModifier(caster.MDef) : caster.MDef;
            return Math.Max(1, (int)Math.Round(mdef * (powerPercent / 100.0), MidpointRounding.AwayFromZero));
        }

        /// <summary>The mitigation factor of a target's physical resistances: the average Slash/Blunt/Pierce (clamped to [0, PhysicalResistanceCapPercent]) taken away from 1 — an average of 60 leaves 0.4 of the damage.</summary>
        internal static double MitigationFactor(CharacterResistances resistances) =>
            1.0 - Math.Clamp((resistances.Slash + resistances.Blunt + resistances.Pierce) / 3.0,
                0, PhysicalResistanceCapPercent) / 100.0;

        /// <summary>The mitigation factor of a spell's element against the target's matching resistance axis (docs/design/combat.md §2): Element null (arcane) is unmitigated (1.0); fire/ice/volt/holy/dark is reduced by clamp(resist[Element], 0, ElementalResistanceCapPercent) / 100.</summary>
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

        /// <summary>The final landed damage: rounded half away from zero and clamped up to MinDamage (mitigation/guard CAN push the raw product below 1 — the clamp is the documented floor).</summary>
        internal static int FinalDamage(double damage) =>
            Math.Max(MinDamage, (int)Math.Round(damage, MidpointRounding.AwayFromZero));
    }
}
