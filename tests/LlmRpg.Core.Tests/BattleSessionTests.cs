using System.Text.Json;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

// Suite for the interactive battle turn driver BattleSession (M5 T1.3,
// spec §9 / D2 / D11): the scripted all-Attack session is byte-identical to
// CombatEngine.Simulate with the same seed + action policy (outcome, rounds,
// log and FinalState — the session IS the interactive form of the same
// loop), Guard halves incoming damage and grants +2 Tp (capped at MaxTp)
// exactly like the engine, a successful flee ends Fled on the spot, dead
// actors (party or enemy) never act, the end conditions fire the instant
// they are met (including mid-round and during the constructor's leading
// enemy turns), the degenerate-input rules match Simulate (empty / dead
// party → Defeat; empty enemies → Victory; both empty → Defeat; MaxRounds
// ≤ 0 → Defeat), same request + scripted play is deterministic, DrainNewEntries
// follows the DungeonRunner.DrainEvents pending-list pattern and the
// null/state guards throw the codebase's documented exceptions. Fixtures
// are hand-built Combatant records (the CombatEngineTests idiom) plus the
// real MonsterStats crypt party for parity breadth; assertions are
// invariants, equality-with-Simulate and mechanics — never magic formula
// outputs.
//
// Note on the "scripted policy": the all-Attack policy is the constant
// action "Attack the first enemy's id". Both Simulate and the session
// receive the exact same action sequence; once that enemy falls the
// engine's documented seeded re-pick fallback handles the target — so the
// two runs remain directly comparable draw for draw.

/// <summary>
/// Suite for <see cref="BattleSession"/> (M5 T1.3): Simulate parity for a
/// scripted all-Attack playthrough (byte-identical outcome / rounds / log /
/// FinalState), Guard mechanics and Tp regen, successful flee → Fled,
/// dead-never-act, instant end conditions, degenerate inputs, determinism +
/// incremental log draining and the null/state guards.
/// </summary>
public static class BattleSessionTests
{
    public static void Run()
    {
        AllAttackSessionMatchesSimulate();
        GuardHalvesAndGrantsTpLikeEngine();
        SuccessfulFleeEndsFled();
        DeadActorsNeverAct();
        EndConditionsFireImmediately();
        DegenerateInputsMatchSimulate();
        DeterminismAndDrainSemantics();
        EnemyTurnsAutoResolveToFirstPlayerInput();
        NullAndStateGuardsThrow();
        SkillSpellSessionMatchesSimulate();
        StatusesOfOrdersDurationsDeadAndUnknown();
        SessionTicksAndSkippedTurnsAutoResolve();
        SessionValidationLeavesTurnIntactAndTpDeducts();
    }

    /// <summary>
    /// The parity gate: a scripted all-Attack session equals
    /// <see cref="CombatEngine.Simulate"/> with the same seed + action
    /// policy — outcome, rounds, every log entry and every FinalState record
    /// (and the serialized BattleResult bytes) are identical across a
    /// stacked-party Victory fixture, a weak-party Defeat fixture, the real
    /// <see cref="MonsterStats.ForParty"/> crypt band-0 party and a
    /// MaxRounds stalemate fixture.
    /// </summary>
    private static void AllAttackSessionMatchesSimulate()
    {
        Combatant fast = MakeCombatant("p1", "Hero Fast", isPlayer: true, agi: 20, hp: 100, atk: 50);
        Combatant second = MakeCombatant("p2", "Hero Second", isPlayer: true, agi: 10, hp: 100, atk: 50);
        Combatant weakOne = MakeCombatant("e1", "Weak One", isPlayer: false, agi: 15, hp: 10, atk: 1, hit: 100);
        Combatant weakTwo = MakeCombatant("e2", "Weak Two", isPlayer: false, agi: 5, hp: 10, atk: 1, hit: 100);

        Combatant fragile = MakeCombatant("p1", "Fragile", isPlayer: true, agi: 10, hp: 10, atk: 1);
        Combatant strong = MakeCombatant("e1", "Strong One", isPlayer: false, agi: 20, hp: 500, atk: 50, hit: 100, def: 100);

        Combatant heroA = MakeCombatant("pa", "Hero Alpha", isPlayer: true, agi: 12, hp: 120, atk: 18, def: 6);
        Combatant heroB = MakeCombatant("pb", "Hero Beta", isPlayer: true, agi: 9, hp: 110, atk: 16, def: 5);

        Combatant tank = MakeCombatant("p1", "Tank", isPlayer: true, agi: 10, hp: 1000, atk: 1, def: 50, hit: 100);
        Combatant wall = MakeCombatant("e1", "Wall", isPlayer: false, agi: 5, hp: 1000, atk: 1, def: 100, hit: 100);

        bool sawVictory = false;
        bool sawDefeat = false;

        for (long seed = 1; seed <= 20; seed++)
        {
            BattleResult stacked = CheckAllAttackParity(
                "stacked", new BattleRequest(seed, [fast, second], [weakOne, weakTwo]), seed, out BattleOutcome stackedOutcome);
            sawVictory |= stackedOutcome == BattleOutcome.Victory;
            Checks.True(stacked.Outcome is BattleOutcome.Victory or BattleOutcome.Defeat or BattleOutcome.Fled,
                $"seed {seed}: stacked battle has a real outcome");

            BattleResult weak = CheckAllAttackParity(
                "weak", new BattleRequest(seed, [fragile], [strong]), seed, out BattleOutcome weakOutcome);
            sawDefeat |= weakOutcome == BattleOutcome.Defeat;
        }

        for (long seed = 1; seed <= 10; seed++)
        {
            IReadOnlyList<Combatant> crypt = MonsterStats.ForParty("crypt", "crypt_band0_vermin", 3, 3);
            CheckAllAttackParity(
                "crypt-band0", new BattleRequest(seed, [heroA, heroB], crypt), seed, out BattleOutcome cryptOutcome);
            sawVictory |= cryptOutcome == BattleOutcome.Victory;
            sawDefeat |= cryptOutcome == BattleOutcome.Defeat;
        }

        for (long seed = 1; seed <= 5; seed++)
        {
            CheckAllAttackParity(
                "stalemate", new BattleRequest(seed, [tank], [wall], MaxRounds: 5), seed, out _);
        }

        Checks.True(sawVictory, "the parity scan covered a Victory");
        Checks.True(sawDefeat, "the parity scan covered a Defeat");
    }

    /// <summary>
    /// Guard (§9 "damage reduction, TP regen") through the session: with a
    /// fully scripted setup (zero crits, no resistances, even raw damage 10
    /// − 4 = 6) the guarded session equals Simulate, the guarded hit is
    /// exactly half the unguarded hit, the guard expires at the actor's next
    /// action (round-2 hit is full again) and Guard grants +2 Tp capped at
    /// MaxTp.
    /// </summary>
    private static void GuardHalvesAndGrantsTpLikeEngine()
    {
        Combatant guardian = MakeCombatant("p1", "Guardian", isPlayer: true, agi: 10, hp: 100, atk: 1, def: 4, maxTp: 10);
        Combatant attacker = MakeCombatant("e1", "Attacker", isPlayer: false, agi: 5, hp: 1000, atk: 10, hit: 100, def: 100);

        (BattleRequest Request, BattleResult Expected, BattleResult Unguarded, BattleResult Actual)? found = null;
        for (long seed = 1; seed <= 50 && found is null; seed++)
        {
            BattleRequest request = new(seed, [guardian], [attacker], MaxRounds: 2);

            BattleResult unguarded = CombatEngine.Simulate(
                request, _ => new BattleAction(BattleActionKind.Attack, attacker.Id));
            BattleResult expected = CombatEngine.Simulate(
                request, ctx => ctx.Round == 1
                    ? new BattleAction(BattleActionKind.Guard, null)
                    : new BattleAction(BattleActionKind.Attack, attacker.Id));

            List<BattleLogEntry> drained = [];
            BattleSession session = Play(
                request,
                s => s.Round == 1
                    ? new BattleAction(BattleActionKind.Guard, null)
                    : new BattleAction(BattleActionKind.Attack, attacker.Id),
                drained);
            BattleResult actual = ToResult(session, drained);

            if (Landed(expected, "Attacker", 1) && Landed(expected, "Attacker", 2) && Landed(unguarded, "Attacker", 1))
            {
                found = (request, expected, unguarded, actual);
            }
        }

        Checks.NotNull(found, "a scripted guard seed where every enemy strike lands occurs within 50 seeds");
        if (found is null)
        {
            return;
        }

        (BattleRequest guardRequest, BattleResult guardExpected, BattleResult unguardedResult, BattleResult guardActual) = found.Value;
        CheckSameResult(guardExpected, guardActual, "guard scripted session equals Simulate");
        CheckByteIdentical(guardExpected, guardActual, "guard scripted session equals Simulate");

        int guardedDamage = DamageOf(FindEntry(guardActual.Log, "Attacker", 1));
        int unguardedDamage = DamageOf(FindEntry(unguardedResult.Log, "Attacker", 1));

        Checks.True(guardedDamage * 2 == unguardedDamage,
            $"the guarded hit halves the incoming damage (guarded {guardedDamage}, unguarded {unguardedDamage})");
        Checks.True(guardedDamage < unguardedDamage, "the guarded hit is strictly weaker");
        Checks.Equal(unguardedDamage, DamageOf(FindEntry(guardActual.Log, "Attacker", 2)),
            "the guard expires at the actor's next action — the round-2 hit is unguarded");
        Checks.Equal(2, FindById(guardActual.FinalState, "p1").Tp, "Guard grants Tp +2 from 0");

        // Cap check — a hero at MaxTp − 1 guards to exactly MaxTp (never above).
        Combatant nearCap = guardian with { Tp = 9 };
        BattleRequest capRequest = new(3, [nearCap], [attacker], MaxRounds: 1);
        List<BattleLogEntry> capDrained = [];
        BattleSession capSession = Play(
            capRequest, _ => new BattleAction(BattleActionKind.Guard, null), capDrained);
        BattleResult capActual = ToResult(capSession, capDrained);
        BattleResult capExpected = CombatEngine.Simulate(
            capRequest, _ => new BattleAction(BattleActionKind.Guard, null));
        CheckSameResult(capExpected, capActual, "guard cap scripted session equals Simulate");
        CheckByteIdentical(capExpected, capActual, "guard cap scripted session equals Simulate");
        Checks.Equal(10, FindById(capActual.FinalState, "p1").Tp, "the Tp regen caps at MaxTp");
    }

    /// <summary>
    /// A successful flee (§9 "AGI-based chance") ends the session
    /// immediately with Fled — the last log entry is the successful Flee,
    /// no actor remains and the result equals Simulate's always-Flee run.
    /// </summary>
    private static void SuccessfulFleeEndsFled()
    {
        Combatant swift = MakeCombatant("p1", "Swift", isPlayer: true, agi: 1000, hp: 500, atk: 1, def: 50);
        Combatant slow = MakeCombatant("e1", "Slow", isPlayer: false, agi: 1, hp: 500, atk: 1, def: 100, hit: 100);

        BattleSession? fledSession = null;
        List<BattleLogEntry>? fledLog = null;
        for (long seed = 1; seed <= 50 && fledSession is null; seed++)
        {
            BattleRequest request = new(seed, [swift], [slow], MaxRounds: 5);
            List<BattleLogEntry> drained = [];
            BattleSession session = Play(
                request, _ => new BattleAction(BattleActionKind.Flee, null), drained);

            if (session.Outcome == BattleOutcome.Fled)
            {
                BattleResult expected = CombatEngine.Simulate(
                    request, _ => new BattleAction(BattleActionKind.Flee, null));
                BattleResult actual = ToResult(session, drained);
                CheckSameResult(expected, actual, $"seed {seed}: always-Flee session equals Simulate");
                CheckByteIdentical(expected, actual, $"seed {seed}: always-Flee session equals Simulate");
                Checks.Equal(BattleOutcome.Fled, actual.Outcome, "the big-Agi-gap party flees");
                Checks.Between(actual.Rounds, 1, 5, "the flee happened within the round cap");
                Checks.True(drained.Any(e => e.Action == "Flee"), "the log carries the Flee attempt(s)");
                Checks.Equal("Flee", drained[^1].Action, "the battle ended on the successful flee");
                Checks.True(drained[^1].Detail.Contains("succeeds", StringComparison.Ordinal),
                    "the last line reports the successful escape");
                Checks.True(session.CurrentActor is null, "no actor remains after the battle ends");
                Checks.True(!session.AwaitingPlayerInput, "a finished battle is not awaiting input");
                fledSession = session;
                fledLog = drained;
            }
        }

        Checks.NotNull(fledSession, "a successful flee occurs within 50 seeds");
        Checks.NotNull(fledLog, "the fled battle logged the attempt");
    }

    /// <summary>
    /// Dead actors never act (§9 / Simulate rule):
    /// (a) the Killer (Agi 30) fells the fragile party member (Hp 1) before
    /// its first turn — the fragile member never appears in the log and is
    /// never prompted, while the sturdy survivor acts once per round; the
    /// battle matches Simulate.
    /// (b) the stacked heroes fell both weak enemies before their turns —
    /// no enemy appears in the log and the session ends the instant the last
    /// enemy falls (mid-round: the slower Agi-5 enemy never acts).
    /// </summary>
    private static void DeadActorsNeverAct()
    {
        // (a) Dead party member never acts.
        Combatant fragile = MakeCombatant("p_fragile", "Fragile One", isPlayer: true, agi: 20, hp: 1, atk: 10, hit: 100);
        Combatant sturdy = MakeCombatant("p_sturdy", "Sturdy One", isPlayer: true, agi: 10, hp: 1000, atk: 10, hit: 100);
        Combatant killer = MakeCombatant("e1", "Killer", isPlayer: false, agi: 30, hp: 1000, atk: 50, hit: 100, def: 100);

        bool foundPartyCase = false;
        for (long seed = 1; seed <= 50 && !foundPartyCase; seed++)
        {
            BattleRequest request = new(seed, [fragile, sturdy], [killer], MaxRounds: 3);
            List<BattleLogEntry> drained = [];
            int prompts = 0;
            BattleSession session = Play(
                request,
                _ => new BattleAction(BattleActionKind.Attack, killer.Id),
                drained,
                onAwait: _ => prompts++);

            if (FindById(session.FinalState, "p_fragile").Hp > 0
                || drained.Any(e => e.ActorName == "Fragile One"))
            {
                continue; // the fragile member acted or survived on this seed
            }

            BattleResult actual = ToResult(session, drained);
            BattleResult expected = CombatEngine.Simulate(
                request, _ => new BattleAction(BattleActionKind.Attack, killer.Id));
            CheckSameResult(expected, actual, $"seed {seed}: dead-party-member session equals Simulate");
            CheckByteIdentical(expected, actual, $"seed {seed}: dead-party-member session equals Simulate");

            Checks.True(!actual.Log.Any(e => e.ActorName == "Fragile One"),
                "the dead actor never acts — it fell before its first turn");
            Checks.Equal(3, prompts, "only the sturdy survivor was prompted — once per round");
            Checks.Equal(3, actual.Log.Count(e => e.ActorName == "Sturdy One"),
                "the survivor acted in every round");
            Checks.Equal("1,2,3",
                string.Join(",", actual.Log.Where(e => e.ActorName == "Sturdy One").Select(e => e.Round)),
                "the survivor acted once per round, in order");
            Checks.Equal(BattleOutcome.Defeat, actual.Outcome,
                "nobody can kill the Killer (raw 1 vs Def 100) → stalemate defeat");
            foundPartyCase = true;
        }

        Checks.True(foundPartyCase, "a seed where the Killer fells the fragile member in round 1 occurs within 50 seeds");

        // (b) Dead enemy never acts; Victory fires the instant the last enemy falls.
        Combatant fast = MakeCombatant("p1", "Hero Fast", isPlayer: true, agi: 20, hp: 100, atk: 50);
        Combatant second = MakeCombatant("p2", "Hero Second", isPlayer: true, agi: 10, hp: 100, atk: 50);
        Combatant weakOne = MakeCombatant("e1", "Weak One", isPlayer: false, agi: 15, hp: 10, atk: 1, hit: 100);
        Combatant weakTwo = MakeCombatant("e2", "Weak Two", isPlayer: false, agi: 5, hp: 10, atk: 1, hit: 100);

        bool foundEnemyCase = false;
        for (long seed = 1; seed <= 50 && !foundEnemyCase; seed++)
        {
            BattleRequest request = new(seed, [fast, second], [weakOne, weakTwo], MaxRounds: 10);
            List<BattleLogEntry> drained = [];
            int prompts = 0;
            BattleSession session = Play(
                request,
                _ => new BattleAction(BattleActionKind.Attack, weakOne.Id),
                drained,
                onAwait: _ => prompts++);

            if (session.Outcome != BattleOutcome.Victory || session.Round != 1)
            {
                continue;
            }

            BattleResult actual = ToResult(session, drained);
            BattleResult expected = CombatEngine.Simulate(
                request, _ => new BattleAction(BattleActionKind.Attack, weakOne.Id));
            CheckSameResult(expected, actual, $"seed {seed}: dead-enemy session equals Simulate");
            CheckByteIdentical(expected, actual, $"seed {seed}: dead-enemy session equals Simulate");

            Checks.Equal(2, actual.Log.Count, "only the two living party actors logged");
            Checks.True(actual.Log.All(e => e.ActorName is "Hero Fast" or "Hero Second"),
                "Weak One/Weak Two died before their turns — dead actors never act");
            Checks.Equal(2, prompts, "each living hero was prompted exactly once in the round");
            Checks.Equal("p1,p2,e1,e2", string.Join(",", actual.FinalState.Select(c => c.Id)),
                "FinalState order: the input Party order then the Enemies order");
            Checks.True(actual.FinalState.All(c => c.IsPlayer ? c.Hp > 0 : c.Hp <= 0),
                "Hp ≤ 0 ⟺ dead: every enemy fell (Victory), no party member did");
            Checks.True(session.CurrentActor is null, "no actor remains once the last enemy falls");
            Checks.True(!session.AwaitingPlayerInput, "a finished battle never awaits input");
            foundEnemyCase = true;
        }

        Checks.True(foundEnemyCase, "a seed where the stacked heroes win in round 1 occurs within 50 seeds");
    }

    /// <summary>
    /// End conditions fire the instant they are met (§9 / Simulate rule):
    /// (a) a player's Attack that fells the last enemy ends the battle with
    /// Victory on that Submit — mid-round, so the slower enemy never acts
    /// (one log entry only);
    /// (b) an enemy's strike that fells the last party member ends the
    /// battle with Defeat during the constructor's auto-resolution — no
    /// player prompt ever occurs and Submit is rejected.
    /// </summary>
    private static void EndConditionsFireImmediately()
    {
        // (a) Victory on the player's own action, mid-round.
        Combatant hero = MakeCombatant("p1", "Hero", isPlayer: true, agi: 20, hp: 100, atk: 50, hit: 100);
        Combatant victim = MakeCombatant("e1", "Victim", isPlayer: false, agi: 1, hp: 10, atk: 1, hit: 100);

        BattleSession? victorySession = null;
        for (long seed = 1; seed <= 50 && victorySession is null; seed++)
        {
            BattleSession session = new(new BattleRequest(seed, [hero], [victim], MaxRounds: 5));
            Checks.True(session.AwaitingPlayerInput, "the faster hero is prompted first");
            session.Submit(new BattleAction(BattleActionKind.Attack, victim.Id));
            if (session.Outcome == BattleOutcome.Victory && session.Round == 1)
            {
                victorySession = session;
            }
        }

        Checks.NotNull(victorySession, "a round-1 one-shot Victory occurs within 50 seeds");
        if (victorySession is not null)
        {
            Checks.True(victorySession.CurrentActor is null, "the battle ended — no current actor remains");
            Checks.True(!victorySession.AwaitingPlayerInput, "the battle ended — no input is awaited");
            IReadOnlyList<BattleLogEntry> entries = victorySession.DrainNewEntries();
            Checks.Equal(1, entries.Count, "only the hero's attack logged — the slower enemy never acted");
            Checks.Equal("Hero", entries[0].ActorName, "the hero's action is the only log entry");
            Checks.True(FindById(victorySession.FinalState, "e1").Hp <= 0, "the last enemy fell");
        }

        // (b) Defeat on the enemy's own action during the constructor.
        Combatant fragile = MakeCombatant("p1", "Fragile", isPlayer: true, agi: 10, hp: 10, atk: 1);
        Combatant strong = MakeCombatant("e1", "Strong", isPlayer: false, agi: 20, hp: 500, atk: 50, hit: 100, def: 100);

        BattleSession? defeatSession = null;
        for (long seed = 1; seed <= 50 && defeatSession is null; seed++)
        {
            BattleSession session = new(new BattleRequest(seed, [fragile], [strong]));
            if (session.Outcome == BattleOutcome.Defeat && session.Round == 1)
            {
                defeatSession = session;
            }
        }

        Checks.NotNull(defeatSession, "a round-1 wipe occurs within 50 seeds");
        if (defeatSession is not null)
        {
            Checks.True(defeatSession.CurrentActor is null, "the battle ended — no current actor remains");
            Checks.True(!defeatSession.AwaitingPlayerInput, "the battle ended — no input is awaited");
            IReadOnlyList<BattleLogEntry> entries = defeatSession.DrainNewEntries();
            Checks.Equal(1, entries.Count, "only the enemy's strike logged");
            Checks.Equal("Strong", entries[0].ActorName, "the enemy acted before the fallen party member could");
            Checks.True(FindById(defeatSession.FinalState, "p1").Hp <= 0, "the last party member fell");
            Checks.True(Throws<InvalidOperationException>(
                    () => defeatSession.Submit(new BattleAction(BattleActionKind.Guard, null))),
                "Submit on a finished battle throws InvalidOperationException");
        }
    }

    /// <summary>
    /// The degenerate-input rules match Simulate verbatim: empty — or fully
    /// dead — party → Defeat (rounds 0); empty enemies → Victory (rounds 0);
    /// both empty → Defeat (the wipe rule wins); MaxRounds ≤ 0 → Defeat
    /// (rounds 0). No action is logged, no actor is current, the session is
    /// never awaiting input and the result equals Simulate's.
    /// </summary>
    private static void DegenerateInputsMatchSimulate()
    {
        Combatant hero = MakeCombatant("p1", "Hero", isPlayer: true);
        Combatant enemy = MakeCombatant("e1", "Enemy", isPlayer: false);

        (string Label, BattleRequest Request, BattleOutcome ExpectedOutcome)[] cases =
        [
            ("empty party", new BattleRequest(1, [], [enemy]), BattleOutcome.Defeat),
            ("dead-at-start party", new BattleRequest(2, [hero with { Hp = 0 }], [enemy]), BattleOutcome.Defeat),
            ("empty enemies", new BattleRequest(3, [hero], []), BattleOutcome.Victory),
            ("both empty", new BattleRequest(4, [], []), BattleOutcome.Defeat),
            ("MaxRounds 0", new BattleRequest(5, [hero], [enemy], MaxRounds: 0), BattleOutcome.Defeat),
            ("negative MaxRounds", new BattleRequest(6, [hero], [enemy], MaxRounds: -3), BattleOutcome.Defeat),
        ];

        foreach ((string label, BattleRequest request, BattleOutcome expectedOutcome) in cases)
        {
            BattleSession session = new(request);
            CheckFinished(session, label);
            Checks.NotNull(session.Outcome, $"{label}: the battle has an outcome");
            if (session.Outcome is null)
            {
                continue;
            }

            Checks.Equal(expectedOutcome, session.Outcome.Value, $"{label}: the outcome matches the degenerate rule");
            Checks.Equal(0, session.Round, $"{label}: no round is played");

            IReadOnlyList<BattleLogEntry> log = session.DrainNewEntries();
            Checks.Equal(0, log.Count, $"{label}: no action is logged");
            Checks.Equal(0, session.DrainNewEntries().Count, $"{label}: nothing stays pending after a drain");

            BattleResult actual = new(session.Outcome.Value, session.Round, log, session.FinalState);
            BattleResult expected = CombatEngine.Simulate(
                request, _ => new BattleAction(BattleActionKind.Guard, null));
            CheckSameResult(expected, actual, $"{label}: degenerate session equals Simulate");
            CheckByteIdentical(expected, actual, $"{label}: degenerate session equals Simulate");
        }
    }

    /// <summary>
    /// Determinism (same request + scripted play → equal outcome / rounds /
    /// log / FinalState, entry by entry, across two seeds) and the
    /// DrainNewEntries contract: entries accumulate until drained (the
    /// session never auto-clears), draining each turn yields the same
    /// sequence as draining once at the end, and a drained session returns
    /// no entries on a second drain.
    /// </summary>
    private static void DeterminismAndDrainSemantics()
    {
        Combatant[] party =
        [
            MakeCombatant("p1", "Hero Alpha", isPlayer: true, agi: 12, hp: 1000, atk: 10, hit: 50, eva: 50, crt: 50),
            MakeCombatant("p2", "Hero Beta", isPlayer: true, agi: 8, hp: 1000, atk: 10, hit: 50, eva: 50, crt: 50),
        ];
        Combatant[] enemies =
        [
            MakeCombatant("e1", "Foe One", isPlayer: false, agi: 10, hp: 1000, atk: 10, hit: 50, eva: 50, crt: 50),
            MakeCombatant("e2", "Foe Two", isPlayer: false, agi: 6, hp: 1000, atk: 10, hit: 50, eva: 50, crt: 50),
        ];

        foreach (long seed in new[] { 1234L, 5L })
        {
            BattleRequest request = new(seed, party, enemies, MaxRounds: 20);

            List<BattleLogEntry> firstLog = [];
            List<IReadOnlyList<BattleLogEntry>> firstSteps = [];
            int firstPrompts = 0;
            BattleSession first = Play(
                request,
                _ => new BattleAction(BattleActionKind.Attack, enemies[0].Id),
                firstLog,
                onAwait: _ => firstPrompts++,
                stepDrains: firstSteps);

            List<BattleLogEntry> secondLog = [];
            List<IReadOnlyList<BattleLogEntry>> secondSteps = [];
            int secondPrompts = 0;
            BattleSession second = Play(
                request,
                _ => new BattleAction(BattleActionKind.Attack, enemies[0].Id),
                secondLog,
                onAwait: _ => secondPrompts++,
                stepDrains: secondSteps);

            BattleResult firstResult = ToResult(first, firstLog);
            BattleResult secondResult = ToResult(second, secondLog);
            CheckSameResult(firstResult, secondResult,
                $"seed {seed}: the same request + scripted play yields equal play");
            CheckByteIdentical(firstResult, secondResult,
                $"seed {seed}: the same request + scripted play yields equal play");
            Checks.Equal(BattleOutcome.Defeat, firstResult.Outcome,
                $"seed {seed}: the tanky stalemate runs to the cap (Defeat)");
            Checks.Equal(firstPrompts, secondPrompts, $"seed {seed}: the same player prompts");
            Checks.Equal(firstSteps.Count, secondSteps.Count, $"seed {seed}: the same drain step count");
            for (int i = 0; i < Math.Min(firstSteps.Count, secondSteps.Count); i++)
            {
                CheckSameLog(firstSteps[i], secondSteps[i], $"seed {seed}: drain step {i}");
            }
        }

        // Drain semantics on one fixed request: incremental draining versus
        // one drain at the end — equal full sequences, no auto-clearing.
        BattleRequest probeRequest = new(1234, party, enemies, MaxRounds: 20);
        List<BattleLogEntry> incremental = [];
        BattleSession incrementalSession = Play(
            probeRequest,
            _ => new BattleAction(BattleActionKind.Attack, enemies[0].Id),
            incremental);
        Checks.Equal(0, incrementalSession.DrainNewEntries().Count,
            "a session drained at end has nothing left pending");

        BattleSession pendingSession = new(probeRequest);
        while (pendingSession.Outcome is null)
        {
            Checks.True(pendingSession.AwaitingPlayerInput,
                "while running, the session either awaits input or has finished");
            pendingSession.Submit(new BattleAction(BattleActionKind.Attack, enemies[0].Id));
        }

        IReadOnlyList<BattleLogEntry> allAtOnce = pendingSession.DrainNewEntries();
        CheckSameLog(incremental, allAtOnce,
            "draining each turn vs draining once at the end yields the same entries");
        Checks.True(allAtOnce.Count > 0, "the battle produced log entries");
        Checks.Equal(0, pendingSession.DrainNewEntries().Count,
            "drained entries never repeat on a second drain");
    }

    /// <summary>
    /// Enemy actors auto-resolve: with an enemy faster than every party
    /// member the constructor resolves the leading enemy turn(s) and pauses
    /// only when the first living player actor is due — CurrentActor names
    /// that player, AwaitingPlayerInput is true, Round is still 1 and the
    /// enemy entry is already pending in the log.
    /// </summary>
    private static void EnemyTurnsAutoResolveToFirstPlayerInput()
    {
        Combatant hero = MakeCombatant("p1", "Hero", isPlayer: true, agi: 10, hp: 1000, atk: 10);
        Combatant enemy = MakeCombatant("e1", "Enemy", isPlayer: false, agi: 20, hp: 1000, atk: 1, hit: 100);

        BattleSession session = new(new BattleRequest(1, [hero], [enemy]));
        Checks.True(session.AwaitingPlayerInput, "after the enemy's turn the session pauses at the player");
        Checks.Equal(1, session.Round, "the pause is still round 1");
        Checks.NotNull(session.CurrentActor, "the paused player is exposed");
        if (session.CurrentActor is not null)
        {
            Checks.Equal("p1", session.CurrentActor.Id, "CurrentActor is the living player actor");
            Checks.True(session.CurrentActor.IsPlayer, "CurrentActor is a player combatant");
        }

        IReadOnlyList<BattleLogEntry> entries = session.DrainNewEntries();
        Checks.Equal(1, entries.Count, "the leading enemy turn already logged");
        Checks.Equal("Enemy", entries[0].ActorName, "the enemy acted before the player was prompted");
        Checks.Equal(0, session.DrainNewEntries().Count, "entries stay drained until the next action");
    }

    /// <summary>
    /// The null / state guards (the codebase's ThrowIfNull + state-violation
    /// idiom): null request / party / enemies throw ArgumentNullException,
    /// Submit(null) throws ArgumentNullException and leaves the paused turn
    /// intact, an unknown BattleActionKind throws ArgumentOutOfRangeException,
    /// and Submit on a finished session throws InvalidOperationException.
    /// </summary>
    private static void NullAndStateGuardsThrow()
    {
        Combatant hero = MakeCombatant("p1", "Hero", isPlayer: true, agi: 20, hp: 100, atk: 10);
        Combatant enemy = MakeCombatant("e1", "Enemy", isPlayer: false, agi: 5, hp: 100, atk: 1);

        Checks.True(Throws<ArgumentNullException>(() => new BattleSession(null!)),
            "a null request throws ArgumentNullException");
        Checks.True(Throws<ArgumentNullException>(() => new BattleSession(new BattleRequest(1, null!, [enemy]))),
            "a null party list throws ArgumentNullException");
        Checks.True(Throws<ArgumentNullException>(() => new BattleSession(new BattleRequest(1, [hero], null!))),
            "a null enemies list throws ArgumentNullException");

        BattleSession awaiting = new(new BattleRequest(1, [hero], [enemy]));
        Checks.True(awaiting.AwaitingPlayerInput, "the faster hero (Agi 20 > 5) is prompted first");
        Checks.True(Throws<ArgumentNullException>(() => awaiting.Submit(null!)),
            "a null action throws ArgumentNullException");
        Checks.True(awaiting.AwaitingPlayerInput, "a rejected null action leaves the session awaiting input");
        Checks.True(Throws<ArgumentOutOfRangeException>(
                () => awaiting.Submit(new BattleAction((BattleActionKind)99, null))),
            "an unknown action kind throws ArgumentOutOfRangeException");
        Checks.True(awaiting.AwaitingPlayerInput,
            "a rejected unknown action leaves the paused turn intact");

        BattleSession finished = new(new BattleRequest(1, [hero], []));
        Checks.NotNull(finished.Outcome, "empty enemies → Victory immediately");
        CheckFinished(finished, "empty enemies");
        Checks.True(Throws<InvalidOperationException>(
                () => finished.Submit(new BattleAction(BattleActionKind.Guard, null))),
            "Submit on a finished session throws InvalidOperationException");
        Checks.True(Throws<InvalidOperationException>(
                () => finished.Submit(new BattleAction(BattleActionKind.Attack, "e1"))),
            "Submit on a finished session throws even for a valid action");
    }

    // ---- T2.1 acceptance (docs/design/combat.md §11) ----

    /// <summary>
    /// Criterion 12 — session parity: a scripted Skill/Spell playthrough
    /// (rune_seal Stun, cheap_shot Poison, mend) driven via
    /// BattleSession.Submit equals CombatEngine.Simulate with the same
    /// policy — outcome, rounds, log and FinalState byte-identical — across
    /// seeds, exercising ticks and skipped turns.
    /// </summary>
    private static void SkillSpellSessionMatchesSimulate()
    {
        Combatant runemaster = MakeAbilityCombatant("p_rm", "Rune Caster", true, classId: "runemaster", level: 5,
            agi: 30, hp: 100, tp: 60, maxTp: 60, mdef: 20, atk: 5, def: 5, hit: 100, crt: 10);
        Combatant acolyte = MakeAbilityCombatant("p_ac", "Acolyte", true, classId: "acolyte", level: 3,
            agi: 20, hp: 100, tp: 40, maxTp: 40, mdef: 15, atk: 5, def: 5, hit: 100, crt: 5);
        Combatant rogue = MakeAbilityCombatant("p_rg", "Rogue", true, classId: "rogue", level: 3,
            agi: 15, hp: 100, tp: 40, maxTp: 40, atk: 15, def: 5, hit: 80, eva: 5, crt: 20);
        Combatant foeOne = MakeAbilityCombatant("e1", "Foe One", false, agi: 12, hp: 150, maxHp: 150,
            atk: 8, def: 4, mdef: 4, hit: 60, eva: 5, crt: 5);
        Combatant foeTwo = MakeAbilityCombatant("e2", "Foe Two", false, agi: 8, hp: 120, maxHp: 120,
            atk: 8, def: 4, mdef: 4, hit: 60, eva: 5, crt: 5);
        Combatant foeThree = MakeAbilityCombatant("e3", "Foe Three", false, agi: 5, hp: 100, maxHp: 100,
            atk: 8, def: 4, mdef: 4, hit: 60, eva: 5, crt: 5);

        BattleAction Script(int round, Combatant actor) => actor.Id switch
        {
            "p_rm" => new BattleAction(BattleActionKind.Spell, "e1", "rune_seal"),
            "p_ac" => new BattleAction(BattleActionKind.Spell, "p_rm", "mend"),
            _ => new BattleAction(BattleActionKind.Skill, "e1", "cheap_shot"),
        };

        bool sawSkill = false;
        bool sawSpell = false;
        bool sawStatus = false;
        for (long seed = 1; seed <= 10; seed++)
        {
            BattleRequest request = new(seed, [runemaster, acolyte, rogue], [foeOne, foeTwo, foeThree], MaxRounds: 8);
            BattleResult expected = CombatEngine.Simulate(request, ctx => Script(ctx.Round, ctx.Actor));
            List<BattleLogEntry> drained = [];
            BattleSession session = Play(request, s => Script(s.Round, s.CurrentActor!), drained);
            BattleResult actual = ToResult(session, drained);

            string what = $"seed {seed}: scripted Skill/Spell session equals Simulate";
            CheckSameResult(expected, actual, what);
            CheckByteIdentical(expected, actual, what);
            Checks.Equal(session.Round, actual.Rounds, $"seed {seed}: Round matches BattleResult.Rounds");

            sawSkill |= actual.Log.Any(e => e.Action == "Skill");
            sawSpell |= actual.Log.Any(e => e.Action == "Spell");
            sawStatus |= actual.Log.Any(e => e.Action == "Status");
        }

        Checks.True(sawSkill, "the scripted parity sweep used Skills");
        Checks.True(sawSpell, "the scripted parity sweep used Spells");
        Checks.True(sawStatus, "the scripted parity sweep exercised status ticks/skips");
    }

    /// <summary>
    /// Criterion 11 — BattleSession.StatusesOf: active statuses in enum
    /// order with remaining turns; durations decrement at turn start/end
    /// (Poison tick, Curse end-of-turn); empty for dead combatants and at
    /// battle end; unknown ids throw ArgumentException naming the id.
    /// </summary>
    private static void StatusesOfOrdersDurationsDeadAndUnknown()
    {
        Combatant warlock = MakeAbilityCombatant("p_w", "Warlock", true, classId: "warlock", level: 5,
            agi: 30, hp: 100, tp: 60, maxTp: 60, mdef: 10, atk: 5, def: 5, hit: 100, crt: 0);
        Combatant rogue = MakeAbilityCombatant("p_r", "Rogue", true, classId: "rogue", level: 5,
            agi: 20, hp: 100, tp: 60, maxTp: 60, atk: 1, def: 5, hit: 100, crt: 0);
        Combatant enemy = MakeAbilityCombatant("e1", "Enemy", false, agi: 1, hp: 1000, maxHp: 1000,
            atk: 1, def: 100, mdef: 0, hit: 100, eva: 0);

        bool established = false;
        for (long seed = 1; seed <= 50 && !established; seed++)
        {
            BattleRequest request = new(seed, [warlock, rogue], [enemy], MaxRounds: 5);
            BattleSession session = new(request);
            Checks.True(session.AwaitingPlayerInput, "the faster Warlock is prompted first");
            Checks.Equal("p_w", session.CurrentActor!.Id, "CurrentActor is the Warlock");
            Checks.Equal(0, session.StatusesOf("e1").Count, "the enemy starts with no statuses");

            session.Submit(new BattleAction(BattleActionKind.Spell, "e1", "hex"));
            IReadOnlyList<BattleLogEntry> firstEntries = session.DrainNewEntries();
            Checks.Equal("p_r", session.CurrentActor?.Id, "the Rogue is prompted next (same round)");
            IReadOnlyList<ActiveStatus> afterHex = session.StatusesOf("e1");
            Checks.Equal("Curse:3", string.Join(",", afterHex.Select(s => $"{s.Kind}:{s.RemainingTurns}")),
                "hex applies Curse with CurseDuration 3 turns");

            session.Submit(new BattleAction(BattleActionKind.Skill, "e1", "cheap_shot"));
            IReadOnlyList<BattleLogEntry> secondEntries = session.DrainNewEntries();
            if (!secondEntries.Any(e => e.Detail.Contains("Poisoned", StringComparison.Ordinal)))
            {
                continue; // seed's cheap_shot status roll resisted — scan on
            }

            established = true;
            Checks.Equal(2, session.Round, "the enemy acted and round 2 paused at the Warlock");
            Checks.Equal("p_w", session.CurrentActor?.Id, "round 2 pauses at the Warlock");
            IReadOnlyList<ActiveStatus> afterEnemyTurn = session.StatusesOf("e1");
            Checks.Equal("Poison:3,Curse:2",
                string.Join(",", afterEnemyTurn.Select(s => $"{s.Kind}:{s.RemainingTurns}")),
                "StatusesOf returns enum order (Poison before Curse) with ticked/end-of-turn durations");
            Checks.True(secondEntries.Any(e => e.Action == "Status"
                && e.Detail == "Enemy suffers 40 poison damage"),
                "the poison tick auto-resolved during Advance");
            Checks.Equal(1, firstEntries.Count(e => e.Action == "Spell"), "hex logged one Spell entry");
        }

        Checks.True(established, "a cheap_shot applied Poison within 50 seeds");

        // Dead combatant → empty; unknown id → ArgumentException naming it.
        Combatant hexer = warlock with { Id = "p_hex", Name = "Hexer", Agi = 30 };
        Combatant killer = MakeAbilityCombatant("p_kill", "Killer", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 0, maxTp: 10, atk: 50, hit: 100, crt: 0, def: 100);
        Combatant witness = MakeAbilityCombatant("p_wit", "Witness", true, classId: "fighter", level: 1,
            agi: 10, hp: 100, tp: 0, maxTp: 10, atk: 1, hit: 100, crt: 0, def: 100);
        Combatant fragile = MakeAbilityCombatant("d1", "Fragile", false, agi: 3, hp: 1, maxHp: 100,
            atk: 1, def: 0, hit: 100);
        Combatant tough = MakeAbilityCombatant("d2", "Tough", false, agi: 1, hp: 1000, maxHp: 1000,
            atk: 1, def: 0, hit: 100);

        bool sawDeathWhileRunning = false;
        for (long seed = 1; seed <= 50 && !sawDeathWhileRunning; seed++)
        {
            BattleRequest request = new(seed, [hexer, killer, witness], [fragile, tough], MaxRounds: 5);
            BattleSession session = new(request);
            session.Submit(new BattleAction(BattleActionKind.Spell, "d1", "hex"));
            Checks.True(session.StatusesOf("d1").Any(s => s.Kind == StatusEffectKind.Curse),
                "Curse is active on the fragile enemy before the kill");
            Checks.Equal("p_kill", session.CurrentActor?.Id, "Killer is prompted next");
            session.Submit(new BattleAction(BattleActionKind.Attack, "d1", null));
            session.DrainNewEntries();
            if (FindById(session.FinalState, "d1").Hp > 0)
            {
                continue; // miss — scan on
            }

            sawDeathWhileRunning = true;
            Checks.True(session.Outcome is null, "the battle continues (Tough still lives)");
            Checks.True(session.AwaitingPlayerInput, "Witness is prompted next");
            Checks.Equal("p_wit", session.CurrentActor?.Id, "Witness is the current actor");
            Checks.Equal(0, session.StatusesOf("d1").Count, "StatusesOf is empty for a dead combatant");
            Checks.Equal(0, session.StatusesOf("d2").Count, "untouched enemy has no statuses");
            Checks.True(ThrowsNaming<ArgumentException>(() => session.StatusesOf("ghost_id"), "ghost_id"),
                "unknown combatant id throws ArgumentException naming it");
            Checks.True(Throws<ArgumentException>(() => session.StatusesOf(null!)),
                "null combatant id throws ArgumentException");
        }

        Checks.True(sawDeathWhileRunning, "a round-1 kill occurred within 50 seeds");

        // Statuses clear at battle end (Victory).
        bool sawBattleEnd = false;
        for (long seed = 1; seed <= 50 && !sawBattleEnd; seed++)
        {
            Combatant loneVictim = MakeAbilityCombatant("e1", "Victim", false, agi: 1, hp: 1, maxHp: 100,
                atk: 1, def: 0, hit: 100);
            BattleRequest request = new(seed, [hexer, killer], [loneVictim], MaxRounds: 5);
            BattleSession session = new(request);
            session.Submit(new BattleAction(BattleActionKind.Spell, "e1", "hex"));
            if (!session.StatusesOf("e1").Any(s => s.Kind == StatusEffectKind.Curse))
            {
                continue;
            }

            session.Submit(new BattleAction(BattleActionKind.Attack, "e1", null));
            if (session.Outcome != BattleOutcome.Victory)
            {
                continue;
            }

            sawBattleEnd = true;
            Checks.Equal(0, session.StatusesOf("e1").Count, "dead enemy has no statuses at battle end");
            Checks.Equal(0, session.StatusesOf("p_hex").Count, "party statuses clear at battle end");
            Checks.Equal(0, session.StatusesOf("p_kill").Count, "living party statuses clear at battle end");
        }

        Checks.True(sawBattleEnd, "a hex-then-kill Victory occurred within 50 seeds");
    }

    /// <summary>
    /// Criteria 9/10 — session auto-resolution: a stunned enemy skips its
    /// turn without pausing (Status log, no enemy Attack); a stunned player
    /// actor skips without pausing (CurrentActor moves on — never paused at
    /// the stunned actor); a poison tick death ends the battle immediately
    /// with Victory and clears statuses. Frozen skips share the same
    /// ResolveTurnStart path (covered in CombatEngineTests).
    /// </summary>
    private static void SessionTicksAndSkippedTurnsAutoResolve()
    {
        // Stunned enemy skips without pausing and without acting.
        Combatant runemaster = MakeAbilityCombatant("p_c", "Rune Caster", true, classId: "runemaster", level: 5,
            agi: 30, hp: 100, tp: 20, maxTp: 100, mdef: 20, atk: 5, def: 100, hit: 100, crt: 0);
        Combatant witness = MakeAbilityCombatant("p_w", "Witness", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, def: 100, hit: 100, crt: 0);
        Combatant enemy = MakeAbilityCombatant("e1", "Enemy", false, agi: 1, hp: 1000, maxHp: 1000,
            atk: 10, def: 0, mdef: 0, eva: 0, hit: 100);

        bool sawStunnedEnemy = false;
        for (long seed = 1; seed <= 50 && !sawStunnedEnemy; seed++)
        {
            BattleRequest request = new(seed, [runemaster, witness], [enemy], MaxRounds: 5);
            BattleSession session = new(request);
            Checks.Equal("p_c", session.CurrentActor?.Id, "the Runemaster is prompted first");
            session.Submit(new BattleAction(BattleActionKind.Spell, "e1", "rune_seal"));
            IReadOnlyList<BattleLogEntry> firstEntries = session.DrainNewEntries();
            if (!firstEntries.Any(e => e.Detail.Contains("Stunned", StringComparison.Ordinal)))
            {
                continue;
            }

            sawStunnedEnemy = true;
            Checks.Equal("p_w", session.CurrentActor?.Id, "the Witness is prompted (enemy not yet due)");
            Checks.True(session.StatusesOf("e1").Any(s => s.Kind == StatusEffectKind.Stun && s.RemainingTurns == 1),
                "Stun is active with 1 turn on the enemy before its turn");

            session.Submit(new BattleAction(BattleActionKind.Guard, null));
            IReadOnlyList<BattleLogEntry> secondEntries = session.DrainNewEntries();
            Checks.True(secondEntries.Any(e => e.Action == "Status"
                && e.Detail == "Enemy is stunned and loses the turn"),
                "the enemy's stun skip auto-resolved during Advance");
            Checks.True(!secondEntries.Any(e => e.ActorName == "Enemy" && e.Action == "Attack"),
                "the stunned enemy never acted / never drew a target");
            Checks.True(session.Outcome is null && session.Round == 2,
                "the session advanced to round 2 without pausing on the skipped enemy");
            Checks.Equal("p_c", session.CurrentActor?.Id, "round 2 pauses at the Runemaster");
            Checks.Equal(0, session.StatusesOf("e1").Count, "Stun expired after the skipped turn");
        }

        Checks.True(sawStunnedEnemy, "rune_seal stunned the enemy within 50 seeds");

        // Skipped player actor auto-resolves without pausing (player-flagged
        // enemy-region fixture supplies a statused player actor: M5 abilities
        // status only enemies).
        Combatant dummy = MakeAbilityCombatant("dummy", "Dummy", false, agi: 1, hp: 1000, atk: 1, def: 100, hit: 100);
        Combatant caster = MakeAbilityCombatant("p_caster", "Stun Caster", true, classId: "runemaster", level: 5,
            agi: 20, hp: 100, tp: 20, maxTp: 100, mdef: 20, def: 100, hit: 100, crt: 0);
        Combatant stunTarget = MakeAbilityCombatant("p_target", "Stun Target", true, classId: "fighter", level: 1,
            agi: 10, hp: 1000, def: 100, tp: 20, maxTp: 100, atk: 1, hit: 100);

        bool sawStunnedPlayer = false;
        for (long seed = 1; seed <= 50 && !sawStunnedPlayer; seed++)
        {
            BattleRequest request = new(seed, [dummy], [caster, stunTarget], MaxRounds: 2);
            BattleSession session = new(request);
            Checks.Equal("p_caster", session.CurrentActor?.Id, "the caster is prompted first");
            session.Submit(new BattleAction(BattleActionKind.Spell, "p_target", "rune_seal"));
            IReadOnlyList<BattleLogEntry> entries = session.DrainNewEntries();
            if (!entries.Any(e => e.Action == "Status"
                && e.Detail == "Stun Target is stunned and loses the turn"))
            {
                continue;
            }

            sawStunnedPlayer = true;
            Checks.True(session.AwaitingPlayerInput, "the session pauses at the next non-skipped player actor");
            Checks.Equal(2, session.Round, "the skipped player turn did not pause — round 2 reached");
            Checks.Equal("p_caster", session.CurrentActor?.Id,
                "the skipped Stun Target was never CurrentActor");
            Checks.Equal(0, session.StatusesOf("p_target").Count, "Stun expired after the skipped turn");
        }

        Checks.True(sawStunnedPlayer, "rune_seal stunned the player-flagged target within 50 seeds");

        // Poison tick death ends the session immediately with Victory.
        Combatant poisonRogue = MakeAbilityCombatant("p_r", "Rogue", true, classId: "rogue", level: 1,
            agi: 20, hp: 100, tp: 20, maxTp: 100, atk: 1, def: 100, hit: 100, crt: 0);
        Combatant fragile = MakeAbilityCombatant("e1", "Fragile", false, agi: 1, hp: 2, maxHp: 100,
            atk: 1, def: 100, hit: 100);

        bool sawTickVictory = false;
        for (long seed = 1; seed <= 50 && !sawTickVictory; seed++)
        {
            BattleRequest request = new(seed, [poisonRogue], [fragile], MaxRounds: 4);
            BattleSession session = new(request);
            session.Submit(new BattleAction(BattleActionKind.Skill, "e1", "cheap_shot"));
            IReadOnlyList<BattleLogEntry> entries = session.DrainNewEntries();
            if (session.Outcome != BattleOutcome.Victory)
            {
                continue;
            }

            sawTickVictory = true;
            Checks.Equal(1, session.Round, "Victory fired on the enemy's turn-start tick in round 1");
            Checks.True(!session.AwaitingPlayerInput && session.CurrentActor is null,
                "the tick death ended the session immediately");
            Checks.True(entries.Any(e => e.Action == "Skill"
                && e.Detail.Contains("Poisoned", StringComparison.Ordinal)), "cheap_shot applied Poison");
            Checks.True(entries.Any(e => e.Action == "Status"
                && e.Detail == "Fragile suffers 4 poison damage"), "the poison tick auto-resolved");
            Checks.True(!entries.Any(e => e.Action == "Attack" && e.ActorName == "Fragile"),
                "the dead enemy logged no action");
            Checks.Equal(0, session.StatusesOf("e1").Count, "statuses clear at battle end");
        }

        Checks.True(sawTickVictory, "a poison-tick Victory occurred within 50 seeds");
    }

    /// <summary>
    /// Criterion 4 — session Submit validation: null/unknown/mismatched/
    /// unavailable ability ids and insufficient TP throw the documented
    /// exceptions, leave the paused turn intact (same CurrentActor, same
    /// TP, no log entries), and consume no RNG (a failed Submit followed by
    /// a valid one equals a fresh valid Submit byte-for-byte); a valid
    /// ability deducts exactly TpCost (never below 0).
    /// </summary>
    private static void SessionValidationLeavesTurnIntactAndTpDeducts()
    {
        Combatant hero = MakeAbilityCombatant("p1", "Fighter", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 10, maxTp: 100, atk: 10, def: 100, hit: 100, crt: 0);
        Combatant enemy = MakeAbilityCombatant("e1", "Enemy", false, agi: 1, hp: 1000, maxHp: 1000,
            atk: 1, def: 100, hit: 100);
        BattleRequest request = new(11, [hero], [enemy], MaxRounds: 1);

        BattleSession session = new(request);
        Checks.True(session.AwaitingPlayerInput, "the Fighter is prompted first");
        Checks.Equal("p1", session.CurrentActor!.Id, "CurrentActor is the Fighter");

        Checks.True(ThrowsNaming<ArgumentException>(
                () => session.Submit(new BattleAction(BattleActionKind.Skill, "e1", null)), "<null>"),
            "null AbilityId throws ArgumentException naming the id");
        Checks.True(session.AwaitingPlayerInput && session.CurrentActor!.Id == "p1",
            "a rejected null ability leaves the paused turn intact");
        Checks.Equal(10, FindById(session.FinalState, "p1").Tp, "a rejected action never deducts TP");
        Checks.Equal(0, session.DrainNewEntries().Count, "a rejected action logs nothing");

        Checks.True(ThrowsNaming<ArgumentException>(
                () => session.Submit(new BattleAction(BattleActionKind.Skill, "e1", "no_such_skill")), "no_such_skill"),
            "unknown AbilityId throws ArgumentException naming the id");
        Checks.True(session.AwaitingPlayerInput && session.CurrentActor!.Id == "p1",
            "a rejected unknown ability leaves the paused turn intact");
        Checks.Equal(10, FindById(session.FinalState, "p1").Tp, "unknown ability never deducts TP");

        Checks.True(ThrowsNaming<ArgumentException>(
                () => session.Submit(new BattleAction(BattleActionKind.Skill, "e1", "arcane_bolt")), "arcane_bolt"),
            "kind mismatch throws ArgumentException");
        Checks.True(ThrowsNaming<ArgumentException>(
                () => session.Submit(new BattleAction(BattleActionKind.Skill, "e1", "riposte")), "riposte"),
            "ability not in the actor's class throws ArgumentException");
        Checks.True(session.AwaitingPlayerInput && session.CurrentActor!.Id == "p1",
            "rejected abilities keep the paused turn intact");
        Checks.Equal(0, session.DrainNewEntries().Count, "rejected abilities log nothing");

        // Level gate: fencer level 4 cannot use riposte (MinLevel 5).
        Combatant underLevel = MakeAbilityCombatant("p2", "Fencer", true, classId: "fencer", level: 4,
            agi: 20, hp: 100, tp: 4, maxTp: 100, atk: 10, def: 100, hit: 100, crt: 0);
        BattleSession gateSession = new(new BattleRequest(11, [underLevel], [enemy], MaxRounds: 1));
        Checks.True(ThrowsNaming<ArgumentException>(
                () => gateSession.Submit(new BattleAction(BattleActionKind.Skill, "e1", "riposte")), "riposte"),
            "actor.Level below MinLevel throws ArgumentException");
        Checks.True(gateSession.AwaitingPlayerInput && FindById(gateSession.FinalState, "p2").Tp == 4,
            "the level-gated rejection leaves the turn and TP intact");

        // Insufficient TP names the actor and cost, and leaves the turn intact.
        Combatant poor = MakeAbilityCombatant("p3", "Poor Fighter", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 2, maxTp: 10, atk: 10, def: 100, hit: 100, crt: 0);
        BattleSession poorSession = new(new BattleRequest(11, [poor], [enemy], MaxRounds: 1));
        Checks.True(ThrowsNaming<InvalidOperationException>(
                () => poorSession.Submit(new BattleAction(BattleActionKind.Skill, "e1", "power_slash")), "3"),
            "insufficient TP throws InvalidOperationException naming the cost");
        Checks.True(ThrowsNaming<InvalidOperationException>(
                () => poorSession.Submit(new BattleAction(BattleActionKind.Skill, "e1", "power_slash")), "Poor Fighter"),
            "insufficient TP error names the actor");
        Checks.True(poorSession.AwaitingPlayerInput && FindById(poorSession.FinalState, "p3").Tp == 2,
            "the TP rejection leaves the turn and TP intact");

        // Failed Submit consumes no RNG/state: equals a fresh valid Submit.
        List<BattleLogEntry> cleanLog = [];
        List<BattleLogEntry> failureLog = [];
        BattleAction valid = new(BattleActionKind.Skill, "e1", "power_slash");

        BattleSession failed = new(request);
        for (int i = 0; i < 3; i++)
        {
            Checks.True(Throws<ArgumentException>(
                    () => failed.Submit(new BattleAction(BattleActionKind.Skill, "e1", "no_such_skill"))),
                "repeated invalid Submit throws");
        }

        failed.Submit(valid);
        failureLog.AddRange(failed.DrainNewEntries());
        BattleResult failedResult = ToResult(failed, failureLog);

        BattleSession fresh = new(request);
        fresh.Submit(valid);
        cleanLog.AddRange(fresh.DrainNewEntries());
        BattleResult freshResult = ToResult(fresh, cleanLog);

        CheckSameResult(freshResult, failedResult, "failed Submits consume no RNG/state — same result as fresh");
        CheckByteIdentical(freshResult, failedResult, "failed Submits consume no RNG/state — same bytes");
        Checks.Equal(7, FindById(failedResult.FinalState, "p1").Tp, "valid power_slash deducts 3 TP (10 → 7)");
        Checks.True(Throws<InvalidOperationException>(
                () => failed.Submit(new BattleAction(BattleActionKind.Guard, null))),
            "Submit on a finished session throws InvalidOperationException");

        // Tp exactly equal to the cost deducts to 0 (never below 0).
        Combatant exactTp = hero with { Tp = 3, MaxTp = 3 };
        BattleSession exactSession = new(new BattleRequest(11, [exactTp], [enemy], MaxRounds: 1));
        exactSession.Submit(valid);
        Checks.Equal(0, FindById(exactSession.FinalState, "p1").Tp, "TpCost equal to Tp deducts to exactly 0");
    }

    // ---- helpers ----

    /// <summary>
    /// Runs a scripted session to completion: constructs the session then
    /// loops — drains pending entries (recording them in <paramref
    /// name="drained"/> and optionally in <paramref name="stepDrains"/>),
    /// stops when an outcome exists, otherwise asserts the session awaits
    /// player input, fires <paramref name="onAwait"/> and submits
    /// <paramref name="chooseAction"/>'s action. Mirrors the T4.1 scene's
    /// drain + submit loop.
    /// </summary>
    private static BattleSession Play(
        BattleRequest request,
        Func<BattleSession, BattleAction> chooseAction,
        List<BattleLogEntry> drained,
        Action<BattleSession>? onAwait = null,
        List<IReadOnlyList<BattleLogEntry>>? stepDrains = null)
    {
        BattleSession session = new(request);
        while (true)
        {
            IReadOnlyList<BattleLogEntry> entries = session.DrainNewEntries();
            drained.AddRange(entries);
            stepDrains?.Add(entries);
            if (session.Outcome is not null)
            {
                return session;
            }

            Checks.True(session.AwaitingPlayerInput,
                "while running, the session either awaits input or has finished");
            onAwait?.Invoke(session);
            session.Submit(chooseAction(session));
        }
    }

    /// <summary>
    /// Builds the finished <see cref="BattleResult"/> a session exposes:
    /// outcome, rounds played, the accumulated drained log and FinalState.
    /// </summary>
    private static BattleResult ToResult(BattleSession session, IReadOnlyList<BattleLogEntry> drained)
    {
        Checks.NotNull(session.Outcome, "a finished session has an outcome");
        return new BattleResult(session.Outcome!.Value, session.Round, drained, session.FinalState);
    }

    /// <summary>
    /// Runs one scripted all-Attack session against <see cref="CombatEngine.Simulate"/>
    /// with the same request and the same constant Attack action (naming the
    /// first enemy — the engine's seeded re-pick fallback handles it once
    /// that enemy falls), asserting outcome, rounds, log and FinalState are
    /// byte-identical.
    /// </summary>
    private static BattleResult CheckAllAttackParity(
        string label, BattleRequest request, long seed, out BattleOutcome outcome)
    {
        string targetId = request.Enemies[0].Id;
        List<BattleLogEntry> drained = [];
        BattleSession session = Play(
            request, _ => new BattleAction(BattleActionKind.Attack, targetId), drained);
        BattleResult actual = ToResult(session, drained);
        BattleResult expected = CombatEngine.Simulate(
            request, _ => new BattleAction(BattleActionKind.Attack, targetId));

        string what = $"{label} seed {seed}: all-Attack session equals Simulate";
        CheckSameResult(expected, actual, what);
        CheckByteIdentical(expected, actual, what);
        outcome = actual.Outcome;
        return actual;
    }

    /// <summary>
    /// Asserts a finished session exposes no outcome-less state: an outcome
    /// exists, no player input is awaited and CurrentActor is null.
    /// </summary>
    private static void CheckFinished(BattleSession session, string what)
    {
        Checks.NotNull(session.Outcome, $"{what}: the battle has an outcome");
        Checks.True(!session.AwaitingPlayerInput, $"{what}: a finished battle never awaits input");
        Checks.True(session.CurrentActor is null, $"{what}: a finished battle has no current actor");
    }

    /// <summary>
    /// Asserts two BattleResults are identical — outcome, rounds, the log
    /// entry by entry (record equality) and the FinalState record by record
    /// (the CombatEngineTests determinism comparison).
    /// </summary>
    private static void CheckSameResult(BattleResult expected, BattleResult actual, string what)
    {
        Checks.Equal(expected.Outcome, actual.Outcome, what);
        Checks.Equal(expected.Rounds, actual.Rounds, what);
        Checks.Equal(expected.Log.Count, actual.Log.Count, $"{what}: log length");
        for (int i = 0; i < Math.Min(expected.Log.Count, actual.Log.Count); i++)
        {
            Checks.Equal(expected.Log[i], actual.Log[i], $"{what}: log entry {i}");
        }

        Checks.Equal(expected.FinalState.Count, actual.FinalState.Count, $"{what}: FinalState length");
        for (int i = 0; i < Math.Min(expected.FinalState.Count, actual.FinalState.Count); i++)
        {
            Checks.Equal(expected.FinalState[i], actual.FinalState[i], $"{what}: FinalState entry {i}");
        }
    }

    /// <summary>
    /// The literal "byte-identical" check: both <see cref="BattleResult"/>
    /// records serialize to the same JSON bytes (outcome, rounds, full log
    /// and every FinalState combatant field).
    /// </summary>
    private static void CheckByteIdentical(BattleResult expected, BattleResult actual, string what)
    {
        Checks.Equal(
            JsonSerializer.Serialize(expected),
            JsonSerializer.Serialize(actual),
            $"{what}: byte-identical BattleResult serialization");
    }

    /// <summary>
    /// Asserts two log sequences are identical entry by entry (record
    /// equality).
    /// </summary>
    private static void CheckSameLog(
        IReadOnlyList<BattleLogEntry> expected, IReadOnlyList<BattleLogEntry> actual, string what)
    {
        Checks.Equal(expected.Count, actual.Count, $"{what}: log length");
        for (int i = 0; i < Math.Min(expected.Count, actual.Count); i++)
        {
            Checks.Equal(expected[i], actual[i], $"{what}: log entry {i}");
        }
    }

    /// <summary>
    /// A hand-built combatant fixture (the CombatEngineTests MakeCombatant
    /// idiom): full Hp pool, no resistances, MDef 0 (the M1 engine is
    /// physical-only — D5).
    /// </summary>
    private static Combatant MakeCombatant(
        string id,
        string name,
        bool isPlayer,
        int agi = 10,
        int hp = 100,
        int tp = 0,
        int maxTp = 10,
        int atk = 10,
        int def = 0,
        int hit = 50,
        int eva = 0,
        int crt = 0,
        CharacterResistances? resistances = null) => new(
        Id: id,
        Name: name,
        IsPlayer: isPlayer,
        IsBoss: false,
        Hp: hp,
        Tp: tp,
        MaxHp: hp,
        MaxTp: maxTp,
        Agi: agi,
        Atk: atk,
        Def: def,
        MDef: 0,
        Hit: hit,
        Eva: eva,
        Crt: crt,
        Resistances: resistances ?? CharacterResistances.None);

    /// <summary>
    /// Finds the combatant with <paramref name="id"/> in a snapshot list (a
    /// missing id is recorded as a failure — the suite keeps running).
    /// </summary>
    private static Combatant FindById(IReadOnlyList<Combatant> combatants, string id)
    {
        Combatant? found = combatants.FirstOrDefault(c => c.Id == id);
        Checks.NotNull(found, $"the snapshot carries '{id}'");
        return found!;
    }

    /// <summary>
    /// Finds the single log entry of <paramref name="actorName"/> in
    /// <paramref name="round"/> (one action per turn, one turn per round —
    /// the entry is unique); a missing entry is recorded as a failure.
    /// </summary>
    private static BattleLogEntry FindEntry(IReadOnlyList<BattleLogEntry> log, string actorName, int round)
    {
        BattleLogEntry? entry = log.FirstOrDefault(e => e.ActorName == actorName && e.Round == round);
        Checks.NotNull(entry, $"the log carries {actorName}'s round-{round} action");
        return entry!;
    }

    /// <summary>
    /// True when <paramref name="actorName"/>'s round-<paramref
    /// name="round"/> attack landed — the Detail carries the damage marker,
    /// not MISS (the scripted-setup qualification).
    /// </summary>
    private static bool Landed(BattleResult result, string actorName, int round)
    {
        BattleLogEntry? entry = result.Log.FirstOrDefault(e => e.ActorName == actorName && e.Round == round);
        return entry is not null
            && entry.Detail.Contains(" damage", StringComparison.Ordinal)
            && !entry.Detail.Contains("MISS", StringComparison.Ordinal);
    }

    /// <summary>
    /// Parses the landed damage out of an attack log line — the Detail
    /// contract "&lt;actor&gt; attacks &lt;target&gt;: &lt;N&gt; damage[ CRITICAL!]"
    /// (the engine's own marker format).
    /// </summary>
    private static int DamageOf(BattleLogEntry entry)
    {
        string detail = entry.Detail;
        int marker = detail.LastIndexOf(" damage", StringComparison.Ordinal);
        Checks.True(marker > 0, $"the attack Detail carries the ' damage' marker: {detail}");
        if (marker <= 0)
        {
            return 0; // the check above already recorded the failure — keep parsing safe
        }

        int start = detail.LastIndexOf(' ', marker - 1) + 1;
        return int.Parse(detail[start..marker]);
    }

    /// <summary>True when <paramref name="action"/> throws <typeparamref name="TException"/>.</summary>
    private static bool Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }

    /// <summary>
    /// True when <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message carries <paramref name="fragment"/>.
    /// </summary>
    private static bool ThrowsNaming<TException>(Action action, string fragment) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException ex)
        {
            return ex.Message.Contains(fragment, StringComparison.Ordinal);
        }
    }

    /// <summary>Adds a fresh T2.1 ability combatant fixture (MDef + ClassId/Level aware).</summary>
    private static Combatant MakeAbilityCombatant(
        string id,
        string name,
        bool isPlayer,
        string? classId = null,
        int level = 1,
        int agi = 10,
        int hp = 100,
        int maxHp = 0,
        int tp = 0,
        int maxTp = 10,
        int atk = 10,
        int def = 0,
        int mdef = 0,
        int hit = 100,
        int eva = 0,
        int crt = 0,
        CharacterResistances? resistances = null) => new(
        Id: id,
        Name: name,
        IsPlayer: isPlayer,
        IsBoss: false,
        Hp: hp,
        Tp: tp,
        MaxHp: maxHp > 0 ? maxHp : hp,
        MaxTp: maxTp,
        Agi: agi,
        Atk: atk,
        Def: def,
        MDef: mdef,
        Hit: hit,
        Eva: eva,
        Crt: crt,
        Resistances: resistances ?? CharacterResistances.None,
        ClassId: classId,
        Level: level);
}
