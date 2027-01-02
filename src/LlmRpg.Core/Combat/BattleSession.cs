using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Combat;

// Pause/resume form of CombatEngine.Simulate: same single SeededRng stream, fixed draw order, and end conditions, so scripted sessions match Simulate byte-for-byte.

/// <summary>The interactive turn driver over the combat engine internals (spec §9, D2/D11; docs/design/combat.md §2–§5): the stepwise form of CombatEngine.Simulate. One battle = one SeededRng(BattleRequest.Seed) stream with the engine's fixed draw order, working copies of the combatants (party then enemies), engine-internal guard and status state and the action log.</summary>
public sealed class BattleSession
{
    private readonly SeededRng _rng;
    private readonly List<Combatant> _working;
    private readonly int _partyCount;
    private readonly int _enemyCount;
    private readonly bool[] _guarding;
    private readonly List<ActiveStatus>[] _statuses;
    private readonly List<BattleLogEntry> _log = [];
    private readonly int _maxRounds;
    private readonly BattleItemStock _stock;

    private int _round;
    private int _roundsPlayed;
    private BattleOutcome? _outcome;
    private List<int>? _initiative;
    private int _orderPosition;
    private int _pendingActorIndex = -1;

    /// <summary>Sets up one interactive battle mirroring CombatEngine.Simulate's setup (working copies — party [0, partyCount), enemies after; SeededRng(BattleRequest.Seed); guard state; empty log), applies the degenerate-input rules (empty / dead party → Defeat; empty enemies → Victory; MaxRounds ≤ 0 → Defeat — all 0 rounds) and advances through any leading enemy actors until the battle either awaits its first living player actor (AwaitingPlayerInput) or has finished.</summary>
    /// <exception cref="ArgumentNullException">request, BattleRequest.Party or BattleRequest.Enemies is null.</exception>
    /// <exception cref="ArgumentException">A combatant Id is null/blank, a Party/Enemies entry is null, or an Id repeats across Party ∪ Enemies (the message names the duplicate — the shared CombatEngine.ValidateUniqueCombatantIds invariant, so StatusesOf and id-based targeting can only ever match one combatant).</exception>
    public BattleSession(BattleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Party);
        ArgumentNullException.ThrowIfNull(request.Enemies);
        CombatEngine.ValidateUniqueCombatantIds(request);

        _rng = new SeededRng(request.Seed);
        _working = [];
        _working.AddRange(request.Party);
        _working.AddRange(request.Enemies);
        _partyCount = request.Party.Count;
        _enemyCount = request.Enemies.Count;
        _guarding = new bool[_working.Count];
        _statuses = CombatEngine.NewStatusState(_working.Count);
        _maxRounds = request.MaxRounds;
        _stock = new BattleItemStock(request.Items);

        if (!CombatEngine.AnyLiving(_working, 0, _partyCount))
        {
            _outcome = BattleOutcome.Defeat;
            return;
        }

        if (!CombatEngine.AnyLiving(_working, _partyCount, _enemyCount))
        {
            _outcome = BattleOutcome.Victory;
            return;
        }

        Advance();
    }

    /// <summary>The acting combatant of the paused player turn (AwaitingPlayerInput), or null when the battle is finished. A working snapshot — its Hp/Tp reflect every resolved action so far.</summary>
    public Combatant? CurrentActor => _pendingActorIndex >= 0 ? _working[_pendingActorIndex] : null;

    /// <summary>True when the battle is running and the current actor is a living player combatant waiting for Submit; false once the battle has an Outcome or during an enemy turn (enemy turns resolve automatically before control returns to the caller).</summary>
    public bool AwaitingPlayerInput => _outcome is null && _pendingActorIndex >= 0;

    /// <summary>How the battle ended — null while it is still running.</summary>
    public BattleOutcome? Outcome => _outcome;

    /// <summary>The number of rounds played so far (the 1-based round the battle is currently in; 0 before any round and for degenerate inputs). Matches BattleResult.Rounds once the battle has finished.</summary>
    public int Round => _roundsPlayed;

    /// <summary>The working hp/tp snapshot of ALL combatants (living and dead) in the stable input order — party then enemies (the CombatFlow overlay contract). After the battle finishes this is the final snapshot.</summary>
    public IReadOnlyList<Combatant> FinalState => [.. _working];

    /// <summary>The battle's remaining item stacks — a fresh snapshot in inventory input order (empty when the request carried no items). The BattleScene item picker builds its rows from this live view, so using an item immediately decrements the displayed counts.</summary>
    public IReadOnlyList<InventoryItem> RemainingItems => _stock.Remaining;

    /// <summary>The items consumed during the battle so far — aggregated by item id in first-use order (empty when none was used). The BattleResult.ConsumedItems persistence delta.</summary>
    public IReadOnlyList<InventoryItem> ConsumedItems => _stock.Consumed;

    /// <summary>Returns a snapshot of the battle-log entries accumulated since the last drain (in execution order) and clears the session's pending list. Contract: the session NEVER auto-clears — the caller drains after each operation; entries from earlier turns stay pending until drained (the LlmRpg.Core.Dungeons.DungeonRunner.DrainEvents pattern).</summary>
    public IReadOnlyList<BattleLogEntry> DrainNewEntries()
    {
        BattleLogEntry[] snapshot = [.. _log];
        _log.Clear();
        return snapshot;
    }

    /// <summary>The active statuses of the combatant named combatantId (docs/design/combat.md §3/§5), in enum order with their remaining turns (of the afflicted actor). Empty for a dead combatant and after the battle has ended (statuses are cleared at battle end); unknown ids throw ArgumentException naming the id.</summary>
    /// <exception cref="ArgumentException">The id names no combatant in this battle.</exception>
    public IReadOnlyList<ActiveStatus> StatusesOf(string combatantId)
    {
        int index = -1;
        for (int i = 0; i < _working.Count; i++)
        {
            if (_working[i].Id == combatantId)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            throw new ArgumentException(
                $"Unknown combatant id '{combatantId ?? "<null>"}'.", nameof(combatantId));
        }

        if (_working[index].Hp <= 0)
        {
            return [];
        }

        return [.. _statuses[index]
            .Where(status => status.RemainingTurns > 0)
            .OrderBy(status => status.Kind)];
    }

    /// <summary>Resolves the paused player actor's action through the engine's own resolution helper (Attack: CombatEngine.ResolveAttack with CombatEngine.ResolveEnemyTarget; Guard: CombatEngine.ResolveGuard; Flee: CombatEngine.ResolveFlee; Skill/Spell: CombatEngine.ResolveAbility; Item: CombatEngine.ResolveItem against the battle item stock — identical validation, formulas and draw order to ), runs the end-of-turn step, checks the end conditions the instant the action resolves, and then advances through the remaining actors (enemy turns and status-skipped turns auto-resolve) until the next living, non-skipped player actor awaits input or the battle ends.</summary>
    /// <exception cref="ArgumentNullException">action is null.</exception>
    /// <exception cref="InvalidOperationException">The battle is not awaiting player input (it has already finished or no player actor is due), a Skill/Spell action lacks the TP to pay its ability cost, or an Item action names a consumable with no stock left.</exception>
    /// <exception cref="ArgumentException">A Skill/Spell action carries a null/unknown/mismatched/unavailable ability id (naming the offending id).</exception>
    /// <exception cref="ArgumentOutOfRangeException">action carries an unknown BattleActionKind value.</exception>
    public void Submit(BattleAction action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (!AwaitingPlayerInput)
        {
            throw new InvalidOperationException(
                "BattleSession is not awaiting player input — the battle has finished or no player actor is due.");
        }

        int index = _pendingActorIndex;
        Combatant actor = _working[index];
        bool fled = false;

        switch (action.Kind)
        {
            case BattleActionKind.Attack:
                CombatEngine.ResolveAttack(_rng, _working, _guarding, _statuses, _log, _round, index,
                    CombatEngine.ResolveEnemyTarget(_rng, _working, _partyCount, action.TargetId));
                break;
            case BattleActionKind.Guard:
                CombatEngine.ResolveGuard(_working, _guarding, _log, _round, index);
                break;
            case BattleActionKind.Flee:
                fled = CombatEngine.ResolveFlee(_rng, _working, _partyCount, _log, _round, index);
                break;
            case BattleActionKind.Skill:
            case BattleActionKind.Spell:
                CombatEngine.ResolveAbility(_rng, _working, _guarding, _statuses, _log, _round, index, _partyCount, action);
                break;
            case BattleActionKind.Item:
                CombatEngine.ResolveItem(_working, _guarding, _statuses, _log, _round, index, _partyCount, action, _stock);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action),
                    $"Unknown battle action kind '{action.Kind}' for '{actor.Name}'.");
        }

        CombatEngine.ResolveTurnEnd(_working, _statuses, index);
        _pendingActorIndex = -1;

        if (CheckEndConditions(fled))
        {
            return;
        }

        Advance();
    }

    /// <summary>Advances the battle one actor at a time until a living, non-skipped player actor must decide (the session pauses there — and AwaitingPlayerInput) or an end condition is met.</summary>
    private void Advance()
    {
        while (_outcome is null)
        {
            if (_initiative is null)
            {
                _round++;
                if (_round > _maxRounds)
                {
                    _roundsPlayed = Math.Max(0, _maxRounds);
                    _outcome = BattleOutcome.Defeat;
                    CombatEngine.ClearStatuses(_statuses);
                    return;
                }

                _roundsPlayed = _round;
                _initiative = CombatEngine.InitiativeOrder(_rng, _working);
                _orderPosition = 0;
            }

            if (_orderPosition >= _initiative.Count)
            {
                _initiative = null;
                continue;
            }

            int index = _initiative[_orderPosition++];
            if (_working[index].Hp <= 0)
            {
                continue;
            }

            TurnStartOutcome start = CombatEngine.ResolveTurnStart(_working, _guarding, _statuses, _log, _round, index);
            if (start == TurnStartOutcome.Died)
            {
                if (CheckEndConditions(fled: false))
                {
                    return;
                }

                continue;
            }

            if (start == TurnStartOutcome.Skipped)
            {
                // Freeze/Stun: auto-resolve the lost turn (no pause, no RNG)
                CombatEngine.ResolveTurnEnd(_working, _statuses, index);
                continue;
            }

            if (_working[index].IsPlayer)
            {
                _pendingActorIndex = index;
                return;
            }

            CombatEngine.ResolveAttack(_rng, _working, _guarding, _statuses, _log, _round, index,
                CombatEngine.PartyTargetIndex(_rng, _working, _partyCount));
            CombatEngine.ResolveTurnEnd(_working, _statuses, index);

            if (CheckEndConditions(fled: false))
            {
                return;
            }
        }
    }

    /// <summary>Applies the end conditions in Simulate's exact order through CombatEngine.EndCondition — a successful flee → Fled, all enemies dead → Victory, all party dead → Defeat — setting and returning true the instant the battle is decided. Battle-scoped statuses are cleared at battle end.</summary>
    private bool CheckEndConditions(bool fled)
    {
        BattleOutcome? decided = CombatEngine.EndCondition(_working, _partyCount, _enemyCount, fled);
        if (decided is null)
        {
            return false;
        }

        _outcome = decided.Value;
        CombatEngine.ClearStatuses(_statuses);
        return true;
    }
}
