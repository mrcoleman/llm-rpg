using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Combat;

// Interactive battle turn driver (M5 T1.3 + T2.1; spec §9, D2/D11,
// docs/design/combat.md §2–§5): the stepwise, pause/resume form of the
// CombatEngine.Simulate loop. The session keeps the SAME working copies,
// the SAME single SeededRng(request.Seed) stream, the SAME engine-internal
// guard flags, the SAME engine-internal status lists (per working index),
// the SAME battle log and the SAME battle item stock (M10 T10.1 — built
// from the request's Items stacks) as Simulate — it resolves every action
// through the engine's internal helpers (ResolveAttack / ResolveGuard /
// ResolveFlee / ResolveAbility / ResolveItem / ResolveTurnStart /
// ResolveTurnEnd / ResolveEnemyTarget / PartyTargetIndex / EndCondition) so
// a scripted Attack/Guard/Flee/Skill/Spell/Item session yields a result
// BYTE-IDENTICAL to Simulate with the same request and action sequence.
//
// TURN FLOW: like Simulate, each round increments the round counter (round >
// request.MaxRounds → stalemate Defeat, roundsPlayed = max(0, MaxRounds)) and
// builds the round's initiative order with CombatEngine.InitiativeOrder over
// the living combatants (Agi descending, equal-Agi tie groups shuffled in
// place). Actors are consumed one at a time in that order: dead actors are
// skipped (they never act); the actor's turn start resolves guard clear,
// Burn/Poison ticks (Status log entries) and a tick death (end conditions
// checked at once) through CombatEngine.ResolveTurnStart; a Freeze/Stun
// skipped turn auto-resolves (Status log entry, end-of-turn Curse decrement,
// NO pause and NO RNG); enemy actors auto-resolve (PartyTargetIndex →
// ResolveAttack); and living non-skipped player actors PAUSE — CurrentActor
// names the acting player and AwaitingPlayerInput is true until the caller
// supplies the action through Submit. Submit resolves the paused player
// action through the engine helper (Attack / Guard / Flee / Skill / Spell /
// Item — identical formulas and draw order), runs the end-of-turn step, then
// resumes advancing through the remaining actors (enemy turns and skipped
// turns auto-resolve) until the next living non-skipped player actor needs
// input or the battle ends. The constructor advances through any leading
// enemy/skipped turns the same way, so a freshly constructed session is
// either awaiting its first player actor or already finished.
//
// END CONDITIONS (§9, identical to Simulate): after EVERY action (or DoT
// tick death) the battle stops the instant it is decided — a successful
// flee → Fled, all enemies dead → Victory, all party dead → Defeat (checked
// in that order through CombatEngine.EndCondition). The degenerate rules
// match Simulate verbatim: an empty — or fully dead — party → Defeat
// (rounds 0); empty enemies → Victory (rounds 0); both empty → Defeat (the
// wipe rule wins); MaxRounds ≤ 0 → Defeat (rounds 0). Statuses are battle-
// scoped: never on Combatant, never persisted, cleared when a combatant
// dies and at battle end.
//
// FIXED DRAW ORDER (the determinism contract — ONE SeededRng(request.Seed)
// stream, no wall clock / System.Random / GUIDs): per round, the equal-Agi
// tie groups are shuffled in Agi-descending order; per action: target
// fallback rng.Pick if needed → per target in target order: hit roll
// (damaging effects only) → on hit, crit roll (damaging only) → on hit,
// damage applied → M7 T2.4: an affixed attacker's StatusHooks, one
// rng.Chance application draw per hook (carrier order, then hook-list
// order) when the hit left the target alive → per status in the ability's
// Statuses list order, one rng.Chance draw (Support skips hit/crit). Heals,
// guards, cleanse and status ticks draw no RNG; un-affixed combatants draw
// no affix values; skipped turns consume no other RNG. Because the session
// consumes the stream in exactly this order, no roll differs from
// Simulate's.
//
// LOG: entries accumulate in an internal pending list the caller drains via
// DrainNewEntries (the DungeonRunner.DrainEvents pattern — the session never
// auto-clears; entries from earlier turns stay pending until drained). The
// FinalState snapshot is the working hp/tp view of ALL combatants (living
// and dead) in the stable input order — party then enemies — the CombatFlow
// overlay contract.

/// <summary>
/// The interactive turn driver over the combat engine internals (M5 T1.3 +
/// T2.1; spec §9, D2/D11, docs/design/combat.md §2–§5): the stepwise form of
/// <see cref="CombatEngine.Simulate"/>. One battle = one
/// <see cref="SeededRng"/>(<see cref="BattleRequest.Seed"/>) stream with the
/// engine's fixed draw order, working copies of the combatants (party then
/// enemies), engine-internal guard and status state and the action log.
/// Enemy actors and status-skipped actors auto-resolve; living, non-skipped
/// player actors pause at <see cref="AwaitingPlayerInput"/>
/// (<see cref="CurrentActor"/>) until <see cref="Submit"/> supplies their
/// <see cref="BattleAction"/> (Attack / Guard / Flee / Skill / Spell / Item
/// — resolved through the engine's own helpers with identical formulas and
/// draw order). The end conditions fire the instant they are met, and the
/// degenerate-input rules match <see cref="CombatEngine.Simulate"/>.
/// Deterministic: the same request + scripted action sequence yields an
/// equal outcome, round count, log and final state.
/// </summary>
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

    /// <summary>
    /// Sets up one interactive battle mirroring <see cref="CombatEngine.Simulate"/>'s
    /// setup (working copies — party [0, partyCount), enemies after;
    /// <see cref="SeededRng"/>(<see cref="BattleRequest.Seed"/>); guard
    /// state; empty log), applies the degenerate-input rules (empty / dead
    /// party → Defeat; empty enemies → Victory; MaxRounds ≤ 0 → Defeat — all
    /// 0 rounds) and advances through any leading enemy actors until the
    /// battle either awaits its first living player actor
    /// (<see cref="AwaitingPlayerInput"/>) or has finished.
    /// </summary>
    /// <param name="request">The battle inputs — seed, party, enemies, round cap (never null; the lists are never null).</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="request"/>, <see cref="BattleRequest.Party"/> or
    /// <see cref="BattleRequest.Enemies"/> is null.
    /// </exception>
    public BattleSession(BattleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Party);
        ArgumentNullException.ThrowIfNull(request.Enemies);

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

        // Degenerate inputs — verbatim the Simulate rules (documented in
        // CombatEngine.cs): empty / fully dead party → Defeat, empty enemies
        // → Victory, both empty → Defeat (the wipe rule wins). No round is
        // played in any of these cases.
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

    /// <summary>
    /// The acting combatant of the paused player turn (<see
    /// cref="AwaitingPlayerInput"/>), or null when the battle is finished.
    /// A working snapshot — its Hp/Tp reflect every resolved action so far.
    /// </summary>
    public Combatant? CurrentActor => _pendingActorIndex >= 0 ? _working[_pendingActorIndex] : null;

    /// <summary>
    /// True when the battle is running and the current actor is a living
    /// player combatant waiting for <see cref="Submit"/>; false once the
    /// battle has an <see cref="Outcome"/> or during an enemy turn (enemy
    /// turns resolve automatically before control returns to the caller).
    /// </summary>
    public bool AwaitingPlayerInput => _outcome is null && _pendingActorIndex >= 0;

    /// <summary>
    /// How the battle ended — null while it is still running.
    /// </summary>
    public BattleOutcome? Outcome => _outcome;

    /// <summary>
    /// The number of rounds played so far (the 1-based round the battle is
    /// currently in; 0 before any round and for degenerate inputs). Matches
    /// <see cref="BattleResult.Rounds"/> once the battle has finished.
    /// </summary>
    public int Round => _roundsPlayed;

    /// <summary>
    /// The working hp/tp snapshot of ALL combatants (living and dead) in the
    /// stable input order — party then enemies (the CombatFlow overlay
    /// contract). After the battle finishes this is the final snapshot.
    /// </summary>
    public IReadOnlyList<Combatant> FinalState => [.. _working];

    /// <summary>
    /// The battle's remaining item stacks (M10 T10.1) — a fresh snapshot in
    /// inventory input order (empty when the request carried no items). The
    /// BattleScene item picker builds its rows from this live view, so using
    /// an item immediately decrements the displayed counts.
    /// </summary>
    public IReadOnlyList<InventoryItem> RemainingItems => _stock.Remaining;

    /// <summary>
    /// The items consumed during the battle so far (M10 T10.1) — aggregated
    /// by item id in first-use order (empty when none was used). The
    /// <see cref="BattleResult.ConsumedItems"/> persistence delta.
    /// </summary>
    public IReadOnlyList<InventoryItem> ConsumedItems => _stock.Consumed;

    /// <summary>
    /// Returns a snapshot of the battle-log entries accumulated since the
    /// last drain (in execution order) and clears the session's pending
    /// list. Contract: the session NEVER auto-clears — the caller drains
    /// after each operation; entries from earlier turns stay pending until
    /// drained (the <see cref="LlmRpg.Core.Dungeons.DungeonRunner.DrainEvents"/>
    /// pattern).
    /// </summary>
    /// <returns>A copy of the pending log entries (empty when none are pending).</returns>
    public IReadOnlyList<BattleLogEntry> DrainNewEntries()
    {
        BattleLogEntry[] snapshot = [.. _log];
        _log.Clear();
        return snapshot;
    }

    /// <summary>
    /// The active statuses of the combatant named <paramref name="combatantId"/>
    /// (M5 T2.1; docs/design/combat.md §3/§5), in <see
    /// cref="StatusEffectKind"/> enum order with their remaining turns (of
    /// the afflicted actor). Empty for a dead combatant and after the battle
    /// has ended (statuses are cleared at battle end); unknown ids throw
    /// <see cref="ArgumentException"/> naming the id.
    /// </summary>
    /// <param name="combatantId">The working combatant id (party or enemy).</param>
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

    /// <summary>
    /// Resolves the paused player actor's action through the engine's own
    /// resolution helper (Attack: <see cref="CombatEngine.ResolveAttack"/>
    /// with <see cref="CombatEngine.ResolveEnemyTarget"/>; Guard:
    /// <see cref="CombatEngine.ResolveGuard"/>; Flee:
    /// <see cref="CombatEngine.ResolveFlee"/>; Skill/Spell:
    /// <see cref="CombatEngine.ResolveAbility"/>; Item:
    /// <see cref="CombatEngine.ResolveItem"/> against the battle item stock —
    /// identical validation, formulas and draw order to <see
    /// cref="CombatEngine.Simulate"/>), runs the end-of-turn step, checks
    /// the end conditions the instant the action resolves, and then advances
    /// through the remaining actors (enemy turns and status-skipped turns
    /// auto-resolve) until the next living, non-skipped player actor awaits
    /// input or the battle ends.
    /// Invalid Skill/Spell/Item actions (unknown/mismatched ability id,
    /// non-consumable/unknown item id, dead or non-ally target) throw before
    /// mutating state or drawing RNG; an unaffordable ability or empty item
    /// stock throws before mutating state — leaving the paused turn intact.
    /// </summary>
    /// <param name="action">The paused player actor's action (never null).</param>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The battle is not awaiting player input (it has already finished or
    /// no player actor is due), a Skill/Spell action lacks the TP to pay
    /// its ability cost, or an Item action names a consumable with no stock
    /// left.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A Skill/Spell action carries a null/unknown/mismatched/unavailable
    /// ability id (naming the offending id).
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="action"/> carries an unknown <see cref="BattleActionKind"/> value.
    /// </exception>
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

        // End of turn (living actors only): Curse duration −1, remove
        // statuses at 0 — identical to Simulate.
        CombatEngine.ResolveTurnEnd(_working, _statuses, index);
        _pendingActorIndex = -1; // the player's turn is consumed — advance resumes the round

        if (CheckEndConditions(fled))
        {
            return;
        }

        Advance();
    }

    /// <summary>
    /// Advances the battle one actor at a time until a living, non-skipped
    /// player actor must decide (the session pauses there — <see
    /// cref="CurrentActor"/> and <see cref="AwaitingPlayerInput"/>) or an
    /// end condition is met. The loop mirrors <see
    /// cref="CombatEngine.Simulate"/>'s round loop verbatim: round increment
    /// / MaxRounds stalemate check, per-round <see
    /// cref="CombatEngine.InitiativeOrder"/>, dead-actor skip, turn-start
    /// status resolution (guard clear, DoT ticks, Freeze/Stun skips — all
    /// auto-resolved without pausing), enemy auto-resolution
    /// (PartyTargetIndex → ResolveAttack), end-of-turn status step and the
    /// instant end-condition checks.
    /// </summary>
    private void Advance()
    {
        while (_outcome is null)
        {
            if (_initiative is null)
            {
                _round++;
                if (_round > _maxRounds)
                {
                    // Stalemate counted as defeat — the documented placeholder
                    // (D7), identical to Simulate. MaxRounds ≤ 0 plays no round.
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
                _initiative = null; // round finished — the next turn starts the next round
                continue;
            }

            int index = _initiative[_orderPosition++];
            if (_working[index].Hp <= 0)
            {
                continue; // dead actors never act (§9)
            }

            TurnStartOutcome start = CombatEngine.ResolveTurnStart(_working, _guarding, _statuses, _log, _round, index);
            if (start == TurnStartOutcome.Died)
            {
                // Death from a DoT tick: end conditions fire at once, no
                // action and no end-of-turn step for the dead actor (§3).
                if (CheckEndConditions(fled: false))
                {
                    return;
                }

                continue;
            }

            if (start == TurnStartOutcome.Skipped)
            {
                // Freeze/Stun: auto-resolve the lost turn (no pause, no RNG)
                // and still run the end-of-turn step (§3 step 6).
                CombatEngine.ResolveTurnEnd(_working, _statuses, index);
                continue;
            }

            if (_working[index].IsPlayer)
            {
                _pendingActorIndex = index;
                return; // pause — Submit supplies this player actor's action
            }

            // Enemy AI (D1): attack ONLY — the target is rng.Pick over the
            // LIVING party members. Enemies never use abilities or statuses.
            // The living party is never empty here: the wipe check ends the
            // battle the instant the last member falls.
            CombatEngine.ResolveAttack(_rng, _working, _guarding, _statuses, _log, _round, index,
                CombatEngine.PartyTargetIndex(_rng, _working, _partyCount));
            CombatEngine.ResolveTurnEnd(_working, _statuses, index);

            if (CheckEndConditions(fled: false))
            {
                return;
            }
        }
    }

    /// <summary>
    /// Applies the end conditions in Simulate's exact order through
    /// <see cref="CombatEngine.EndCondition"/> — a successful flee → Fled,
    /// all enemies dead → Victory, all party dead → Defeat — setting <see
    /// cref="Outcome"/> and returning true the instant the battle is
    /// decided. Battle-scoped statuses are cleared at battle end.
    /// </summary>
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
