using System.Reflection;
using System.Text.Json;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Tests;

// Suite for the combat engine core (T3.2, spec §9 / D1/D5/D7): all three
// outcomes reachable (stacked party wins, weak party loses, big-Agi-gap
// always-flee flees), the seeded initiative (Agi-descending log order,
// documented tie-group shuffles), the determinism contract (same request +
// policy → identical Log + Result), the formula sanity across 50 seeds
// (MISS and CRITICAL! markers both occur), the scripted guard halving (+
// expiry at the actor's next action + Tp gain/cap), the MaxRounds
// stalemate (Defeat), the dead-never-act rule, the stable FinalState
// snapshot (Hp ≤ 0 ⟺ dead), the invalid-target seeded re-pick fallback and
// the degenerate-input / null-guard rules. Fixtures are hand-built
// Combatant records (the MonsterStatsTests fixture idiom) with scripted
// stats; the engine's hit chances clamp to 0.95 (§9/D7), so tests that
// NEED a landing roll scan seeds 1..50 for the first qualifying one (the
// Probe idiom — the card's "choose a seed where…" guidance) and pin their
// assertions on it. Per D7 the assertions are invariants, bounds and
// mechanics — never magic formula outputs.
//
// T3.3 appends the battle-reward coverage (spec §9 resolution / §12.3
// scaling, D8/D9): ForVictory's xp/gold scale with the dungeon level
// (the SAME seed at levels 3/10/30 — the payouts grow strictly with the
// §12.3 multiplier), the loot stays inside every v1 theme's item pool
// (0–2 single-stack picks), the determinism contract (same seed → equal
// BattleRewards triple, run twice / two seeds) and the TPK gold penalty
// (integer division — the card's 1000→100 / 99→9 / 0→0 anchors are the
// explicit Verify, not magic formula outputs).

/// <summary>
/// Suite for <see cref="CombatEngine.Simulate"/> (T3.2): the outcome rules
/// (Victory / Defeat / Fled), the seeded initiative and its tie shuffle,
/// the determinism contract, the guard/flee mechanics, the log markers
/// ("MISS" / "CRITICAL!"), the dead-never-act rule, the stable FinalState
/// snapshot and the degenerate-input / null-guard rules. T3.3 extends the
/// suite with the battle-reward rules: <see cref="CombatRewards.ForVictory"/>
/// (level scaling, theme-pool loot, determinism) and
/// <see cref="CombatRewards.TpkPenaltyGold"/> (the 10% TPK penalty).
/// </summary>
public static class CombatEngineTests
{
    public static void Run()
    {
        StackedPartyWins();
        WeakPartyLoses();
        BigAgiGapWithAlwaysFleePolicyFlees();
        InitiativeOrderRespectsAgi();
        InitiativeTiesShuffleDeterministically();
        SameRequestProducesIdenticalResults();
        MissAndCritOccurAcrossFiftySeeds();
        GuardHalvesAScriptedHit();
        MaxRoundsStalemateCountsAsDefeat();
        DeadActorsNeverAct();
        FinalStateSnapshotsEveryoneStably();
        InvalidTargetsFallBackToASeededRepick();
        DegenerateInputsResolve();
        NullInputsThrow();
        VictoryRewardsScaleWithDungeonLevel();
        VictoryItemsComeFromTheThemePool();
        VictoryRewardsAreDeterministic();
        TpkPenaltyGoldLosesTenPercent();
        AbilityTableMatchesClassTree();
        CombatantProjectionCarriesClassAndLevel();
        ActionVocabularyIsExactAndLegacyCompatible();
        AbilityValidationErrorsAreSpecific();
        ResolveAbilityTargetFailureLeavesStateUntouched();
        PhysicalAndMagicalDamageFormulas();
        TargetingMultiHitAoeAndFallbacks();
        HealingSupportGuardsAndCleanse();
        HealAndGuardLogActualCappedDeltas();
        StatusVocabularyDurationsAndNonStacking();
        TurnOrderDotDeathAndCurseExpiry();
        BurnDeathSkipsPoisonTick();
        FreezeAndStunSemantics();
        StatusApplicationChanceResistanceAndLogs();
        AbilityDeterminismAndFixedDrawOrder();
        DamageModelInvariantsHold();
        CombatRewardsInvariantsAtRetunedXpCurve();
    }

    /// <summary>
    /// (a) The stacked party (Atk 50, deep pools) against two one-hit
    /// enemies: the policy-driven party wins in round 1 — both enemies fall
    /// before the slower one ever acts (dead actors never act), FinalState
    /// snapshots everyone in the stable order and the Hp ≤ 0 ⟺ dead
    /// biconditional holds (every enemy Hp ≤ 0, the untouched party Hp > 0).
    /// </summary>
    private static void StackedPartyWins()
    {
        Combatant fast = MakeCombatant("p1", "Hero Fast", isPlayer: true, agi: 20, hp: 100, atk: 50);
        Combatant second = MakeCombatant("p2", "Hero Second", isPlayer: true, agi: 10, hp: 100, atk: 50);
        Combatant weakOne = MakeCombatant("e1", "Weak One", isPlayer: false, agi: 15, hp: 10, atk: 1, hit: 100);
        Combatant weakTwo = MakeCombatant("e2", "Weak Two", isPlayer: false, agi: 5, hp: 10, atk: 1, hit: 100);

        // The scan pins the seed where both hero attacks land in round 1
        // (the 0.95-clamped hit chance leaves a 5% miss otherwise).
        BattleResult result = Probe(
            seed => CombatEngine.Simulate(new BattleRequest(seed, [fast, second], [weakOne, weakTwo]), AttackFirstEnemy),
            r => r.Outcome == BattleOutcome.Victory && r.Rounds == 1,
            "a stacked-party round-1 victory");

        Checks.Equal(BattleOutcome.Victory, result.Outcome, "the stacked party wins");
        Checks.Equal(1, result.Rounds, "both enemies fell in round 1");
        Checks.Equal(2, result.Log.Count, "only the two living party actors logged");
        Checks.True(result.Log.All(e => e.ActorName is "Hero Fast" or "Hero Second"),
            "Weak One/Weak Two died before their turns — dead actors never act");
        Checks.Equal("p1,p2,e1,e2", string.Join(",", result.FinalState.Select(c => c.Id)),
            "FinalState order: the input Party order then the Enemies order");
        Checks.True(result.FinalState.All(c => c.IsPlayer ? c.Hp > 0 : c.Hp <= 0),
            "Hp ≤ 0 ⟺ dead: every enemy fell (Victory), no party member did");
    }

    /// <summary>
    /// (b) The weak party (Hp 10) against the strong enemy (Atk 50): the
    /// enemy strikes first (Agi 20 &gt; 10) and the party falls in round 1 →
    /// Defeat; the dead actor never acts and the enemy survives untouched.
    /// </summary>
    private static void WeakPartyLoses()
    {
        Combatant fragile = MakeCombatant("p1", "Fragile", isPlayer: true, agi: 10, hp: 10, atk: 1);
        Combatant strong = MakeCombatant("e1", "Strong One", isPlayer: false, agi: 20, hp: 500, atk: 50, hit: 100, def: 100);

        // The scan pins the seed where the enemy's round-1 strike lands
        // (raw 50 ≥ Hp 10 — the fragile member falls before its first turn).
        BattleResult result = Probe(
            seed => CombatEngine.Simulate(new BattleRequest(seed, [fragile], [strong]), AttackFirstEnemy),
            r => r.Outcome == BattleOutcome.Defeat && r.Rounds == 1,
            "a weak-party round-1 defeat");

        Checks.Equal(BattleOutcome.Defeat, result.Outcome, "the weak party loses");
        Checks.Equal(1, result.Rounds, "the party fell in round 1");
        Checks.Equal(1, result.Log.Count, "only the enemy acted — the fragile member died before its turn");
        Checks.Equal("Strong One", result.Log[0].ActorName, "the enemy struck first (Agi 20 > 10)");
        Checks.True(FindById(result.FinalState, "p1").Hp <= 0, "the dead party member snapshots Hp ≤ 0");
        Checks.Equal(500, FindById(result.FinalState, "e1").Hp,
            "the enemy took no damage — it never faced a counterattack");
    }

    /// <summary>
    /// (c) The big Agi gap (party 1000 vs enemy 1 — the flee chance clamps
    /// to the 0.95 ceiling) with an always-Flee policy: the scan finds a
    /// Fled outcome (the harmless enemy cannot stop the attempt), the log
    /// carries the Flee entries and the battle ended on the success.
    /// </summary>
    private static void BigAgiGapWithAlwaysFleePolicyFlees()
    {
        Combatant swift = MakeCombatant("p1", "Swift", isPlayer: true, agi: 1000, hp: 500, atk: 1, def: 50);
        Combatant slow = MakeCombatant("e1", "Slow", isPlayer: false, agi: 1, hp: 500, atk: 1, def: 100, hit: 100);

        BattleResult result = Probe(
            seed => CombatEngine.Simulate(new BattleRequest(seed, [swift], [slow], MaxRounds: 5), FleeAlways),
            r => r.Outcome == BattleOutcome.Fled,
            "a big-Agi-gap flee within 50 seeds");

        Checks.Equal(BattleOutcome.Fled, result.Outcome, "the big-Agi-gap party flees");
        Checks.True(result.Log.Any(e => e.Action == "Flee"), "the log carries the Flee attempt(s)");
        Checks.Equal("Flee", result.Log[^1].Action, "the battle ended on the successful flee");
        Checks.Between(result.Rounds, 1, 5, "the flee happened within the round cap");
    }

    /// <summary>
    /// §9 "AGI nudges order": five combatants with DISTINCT Agi values all
    /// Guard (nobody falls) — the round-1 log order is exactly Agi-
    /// descending, mixing party and enemies.
    /// </summary>
    private static void InitiativeOrderRespectsAgi()
    {
        List<Combatant> party =
        [
            MakeCombatant("p_slow", "Slow Hero", isPlayer: true, agi: 5),
            MakeCombatant("p_mid", "Mid Hero", isPlayer: true, agi: 7),
            MakeCombatant("p_fast", "Fast Hero", isPlayer: true, agi: 10),
        ];
        List<Combatant> enemies =
        [
            MakeCombatant("e_slow", "Slow Enemy", isPlayer: false, agi: 3),
            MakeCombatant("e_fast", "Fast Enemy", isPlayer: false, agi: 8),
        ];

        BattleResult result = CombatEngine.Simulate(
            new BattleRequest(11, party, enemies, MaxRounds: 1), GuardEveryTurn);

        Checks.Equal(1, result.Rounds, "one round played under the cap");
        Checks.Equal(5, result.Log.Count, "all five living combatants acted in round 1");

        string[] expected = ["Fast Hero", "Fast Enemy", "Mid Hero", "Slow Hero", "Slow Enemy"];
        for (int i = 0; i < expected.Length; i++)
        {
            Checks.Equal(expected[i], result.Log[i].ActorName, $"log position {i}: the Agi-descending order");
        }

        Checks.True(result.Log.All(e => e.Round == 1), "every entry is round 1");
    }

    /// <summary>
    /// The documented tie-break: combatants sharing an Agi value form a
    /// shuffled tie GROUP (the distinct Agi-20 leader always leads; the
    /// Agi-1 enemy always trails). The same seed yields the identical tie
    /// order; across seeds 1..20 at least two distinct tie permutations
    /// appear — the shuffle actually randomizes.
    /// </summary>
    private static void InitiativeTiesShuffleDeterministically()
    {
        Combatant leader = MakeCombatant("leader", "Leader", isPlayer: true, agi: 20);
        Combatant tieA = MakeCombatant("ta", "Tie A", isPlayer: true, agi: 10);
        Combatant tieB = MakeCombatant("tb", "Tie B", isPlayer: true, agi: 10);
        Combatant tieC = MakeCombatant("tc", "Tie C", isPlayer: false, agi: 10);
        Combatant trailing = MakeCombatant("e1", "Trailing Enemy", isPlayer: false, agi: 1, hp: 50, atk: 1);

        string TieOrder(long seed)
        {
            BattleResult result = CombatEngine.Simulate(
                new BattleRequest(seed, [leader, tieA, tieB, tieC], [trailing], MaxRounds: 1),
                GuardEveryTurn);

            // Positions 1..3 are the shuffled Agi-10 tie group; position 0
            // the Agi-20 leader, position 4 the Agi-1 trailing enemy.
            return string.Join(",", result.Log.Skip(1).Take(3).Select(e => e.ActorName));
        }

        BattleResult first = CombatEngine.Simulate(
            new BattleRequest(1, [leader, tieA, tieB, tieC], [trailing], MaxRounds: 1), GuardEveryTurn);
        Checks.Equal("Leader", first.Log[0].ActorName, "the distinct Agi-20 leader always acts first");
        Checks.Equal("Trailing Enemy", first.Log[4].ActorName, "the Agi-1 enemy always acts last");

        Checks.Equal(TieOrder(99), TieOrder(99), "the same seed yields the identical tie order");

        HashSet<string> permutations = [];
        for (long seed = 1; seed <= 20; seed++)
        {
            permutations.Add(TieOrder(seed));
        }

        Checks.True(permutations.Count >= 2,
            $"the tie-group shuffle varies across seeds ({permutations.Count} permutation(s) over 20 seeds)");
    }

    /// <summary>
    /// The #1 requirement: the same request + policy yields a byte-
    /// identical BattleResult — outcome, rounds, the log entry by entry
    /// (record equality) and the FinalState record by record — run twice,
    /// across two seeds, with a setup exercising every roll kind (50/50 hit
    /// and crit chances on both sides).
    /// </summary>
    private static void SameRequestProducesIdenticalResults()
    {
        List<Combatant> party =
        [
            MakeCombatant("p1", "Hero Alpha", isPlayer: true, agi: 12, hp: 1000, atk: 10, hit: 50, eva: 50, crt: 50),
            MakeCombatant("p2", "Hero Beta", isPlayer: true, agi: 8, hp: 1000, atk: 10, hit: 50, eva: 50, crt: 50),
        ];
        List<Combatant> enemies =
        [
            MakeCombatant("e1", "Foe One", isPlayer: false, agi: 10, hp: 1000, atk: 10, hit: 50, eva: 50, crt: 50),
            MakeCombatant("e2", "Foe Two", isPlayer: false, agi: 6, hp: 1000, atk: 10, hit: 50, eva: 50, crt: 50),
        ];

        foreach (long seed in new[] { 1234L, 5L })
        {
            BattleRequest request = new(seed, party, enemies, MaxRounds: 20);
            BattleResult first = CombatEngine.Simulate(request, AttackFirstEnemy);
            BattleResult second = CombatEngine.Simulate(request, AttackFirstEnemy);
            CheckSameResult(first, second, $"seed {seed}: the same request + policy");
            Checks.Equal(BattleOutcome.Defeat, first.Outcome,
                $"seed {seed}: the tanky stalemate runs to the cap (Defeat)");
        }
    }

    /// <summary>
    /// Formula sanity across 50 seeds: with 50/50 hit chances (Hit 50 /
    /// Eva 50) and 50/50 crit chances (Crt 50), BOTH the MISS and the
    /// CRITICAL! markers occur somewhere in the scanned logs — tanky pools
    /// keep every battle to the MaxRounds stalemate so plenty of attacks
    /// land (≈ 120 per side per battle).
    /// </summary>
    private static void MissAndCritOccurAcrossFiftySeeds()
    {
        List<Combatant> party =
        [
            MakeCombatant("p1", "Hero Alpha", isPlayer: true, agi: 12, hp: 100000, atk: 10, hit: 50, eva: 50, crt: 50),
            MakeCombatant("p2", "Hero Beta", isPlayer: true, agi: 8, hp: 100000, atk: 10, hit: 50, eva: 50, crt: 50),
        ];
        List<Combatant> enemies =
        [
            MakeCombatant("e1", "Foe One", isPlayer: false, agi: 10, hp: 100000, atk: 10, hit: 50, eva: 50, crt: 50),
            MakeCombatant("e2", "Foe Two", isPlayer: false, agi: 6, hp: 100000, atk: 10, hit: 50, eva: 50, crt: 50),
        ];

        bool sawMiss = false;
        bool sawCrit = false;
        for (long seed = 1; seed <= 50; seed++)
        {
            BattleResult result = CombatEngine.Simulate(
                new BattleRequest(seed, party, enemies, MaxRounds: 30), AttackFirstEnemy);
            sawMiss |= result.Log.Any(e => e.Detail.Contains("MISS", StringComparison.Ordinal));
            sawCrit |= result.Log.Any(e => e.Detail.Contains("CRITICAL!", StringComparison.Ordinal));
        }

        Checks.True(sawMiss, "across 50 seeds the MISS marker occurs at least once");
        Checks.True(sawCrit, "across 50 seeds the CRITICAL! marker occurs at least once");
    }

    /// <summary>
    /// Guard (§9 "damage reduction, TP regen") on a fully scripted setup —
    /// zero crits (Crt 0), no resistances, an EVEN raw damage (Atk 10 −
    /// Def 4 = 6) — so the numbers are deterministic and the assertions
    /// pin the mechanics, never magic constants: the guarded hit deals
    /// exactly HALF the unguarded hit, the guard EXPIRES at the actor's
    /// next action (the round-2 hit is full again) and GuardTpGain Tp is
    /// added (capped at MaxTp). The engine's hit chance clamps to 0.95, so
    /// the scan pins the seed where every enemy strike involved lands.
    /// </summary>
    private static void GuardHalvesAScriptedHit()
    {
        Combatant guardian = MakeCombatant("p1", "Guardian", isPlayer: true, agi: 10, hp: 100, atk: 1, def: 4, maxTp: 10);
        Combatant attacker = MakeCombatant("e1", "Attacker", isPlayer: false, agi: 5, hp: 1000, atk: 10, hit: 100, def: 100);

        // Run 1 — the guardian guards round 1, attacks weakly from round 2.
        // Run 2 — the unguarded baseline: identical combatants, the hero
        // attacks weakly from round 1 (raw 1 vs Def 100 — nobody falls).
        (BattleResult Guarded, BattleResult Unguarded) ProbePair(long seed)
        {
            BattleRequest request = new(seed, [guardian], [attacker], MaxRounds: 2);
            return (
                CombatEngine.Simulate(request, ctx => ctx.Round == 1
                    ? new BattleAction(BattleActionKind.Guard, null)
                    : AttackFirstEnemy(ctx)),
                CombatEngine.Simulate(request, AttackFirstEnemy));
        }

        (BattleResult Guarded, BattleResult Unguarded) pair = Probe(
            ProbePair,
            p => Landed(p.Guarded, "Attacker", 1) && Landed(p.Guarded, "Attacker", 2)
                && Landed(p.Unguarded, "Attacker", 1),
            "a scripted guard setup where every enemy strike lands");

        int guardedDamage = DamageOf(FindEntry(pair.Guarded.Log, "Attacker", 1));
        int unguardedDamage = DamageOf(FindEntry(pair.Unguarded.Log, "Attacker", 1));

        Checks.True(guardedDamage * 2 == unguardedDamage,
            $"the guarded hit halves the incoming damage (guarded {guardedDamage}, unguarded {unguardedDamage})");
        Checks.True(guardedDamage < unguardedDamage, "the guarded hit is strictly weaker");

        // The guard expired at the guardian's round-2 action — the round-2
        // enemy hit is full again.
        Checks.Equal(unguardedDamage, DamageOf(FindEntry(pair.Guarded.Log, "Attacker", 2)),
            "the guard expires at the actor's next action — the round-2 hit is unguarded");

        // Tp regen: 0 + GuardTpGain, and the cap — a hero at MaxTp − 1
        // guards to exactly MaxTp (never above).
        Checks.Equal(2, FindById(pair.Guarded.FinalState, "p1").Tp, "Guard guards: Tp +2 from 0");

        Combatant nearCap = guardian with { Tp = 9 };
        BattleResult capped = CombatEngine.Simulate(
            new BattleRequest(3, [nearCap], [attacker], MaxRounds: 1),
            _ => new BattleAction(BattleActionKind.Guard, null));
        Checks.Equal(10, FindById(capped.FinalState, "p1").Tp, "the Tp regen caps at MaxTp");
    }

    /// <summary>
    /// MaxRounds terminates: a stalemate setup (nobody can kill anybody —
    /// Atk 1 vs Def ≥ 50, deep pools) with MaxRounds 3 ends at the cap: the
    /// documented stalemate placeholder (Defeat), Rounds == MaxRounds and
    /// every living combatant acted in every round.
    /// </summary>
    private static void MaxRoundsStalemateCountsAsDefeat()
    {
        Combatant hero = MakeCombatant("p1", "Stalemater", isPlayer: true, agi: 10, hp: 1000, atk: 1, def: 50, hit: 100);
        Combatant wall = MakeCombatant("e1", "Wall", isPlayer: false, agi: 5, hp: 1000, atk: 1, def: 100, hit: 100);

        BattleResult result = CombatEngine.Simulate(
            new BattleRequest(5, [hero], [wall], MaxRounds: 3), AttackFirstEnemy);

        Checks.Equal(BattleOutcome.Defeat, result.Outcome, "the stalemate counts as defeat (documented placeholder)");
        Checks.Equal(3, result.Rounds, "Rounds == MaxRounds when the cap is hit");
        Checks.Equal(6, result.Log.Count, "3 rounds × 2 actors — every living combatant acted every round");
        Checks.Equal("1,2,3", string.Join(",", result.Log.Select(e => e.Round).Distinct().OrderBy(r => r)),
            "the log spans rounds 1..MaxRounds");
        Checks.True(result.FinalState.All(c => c.Hp > 0), "nobody fell — both pools survived the cap");
    }

    /// <summary>
    /// Dead actors never act: the Killer (Agi 30 — highest) strikes first
    /// every round and the fragile member (Hp 1) falls to the first hit
    /// that targets it. The scan pins the seed where the Killer targets the
    /// fragile member in round 1 — before it ever acts: the dead member
    /// then NEVER appears as a log actor (the engine skips it every round)
    /// while the sturdy survivor acts in every round and the battle
    /// stalemates into a Defeat.
    /// </summary>
    private static void DeadActorsNeverAct()
    {
        Combatant fragile = MakeCombatant("p_fragile", "Fragile One", isPlayer: true, agi: 20, hp: 1, atk: 10, hit: 100);
        Combatant sturdy = MakeCombatant("p_sturdy", "Sturdy One", isPlayer: true, agi: 10, hp: 1000, atk: 10, hit: 100);
        Combatant killer = MakeCombatant("e1", "Killer", isPlayer: false, agi: 30, hp: 1000, atk: 50, hit: 100, def: 100);

        BattleResult result = Probe(
            seed => CombatEngine.Simulate(new BattleRequest(seed, [fragile, sturdy], [killer], MaxRounds: 3), AttackFirstEnemy),
            r => FindById(r.FinalState, "p_fragile").Hp <= 0 && !r.Log.Any(e => e.ActorName == "Fragile One"),
            "a round-1 kill of the fragile member within 50 seeds");

        Checks.True(FindById(result.FinalState, "p_fragile").Hp <= 0, "the fragile member is dead in FinalState");
        Checks.True(!result.Log.Any(e => e.ActorName == "Fragile One"),
            "the dead actor never acts — it fell in round 1, before its first turn");

        List<BattleLogEntry> sturdyEntries = [.. result.Log.Where(e => e.ActorName == "Sturdy One")];
        Checks.Equal(3, sturdyEntries.Count, "the survivor acts in every round");
        Checks.Equal("1,2,3", string.Join(",", sturdyEntries.Select(e => e.Round)),
            "the survivor acts once per round, in order");

        Checks.Equal(BattleOutcome.Defeat, result.Outcome,
            "nobody can kill the Killer (raw 1 vs Def 100) → stalemate defeat");
        Checks.True(FindById(result.FinalState, "p_sturdy").Hp > 0,
            "the sturdy survivor outlived the cap (50 × 3 &lt; 1000)");
    }

    /// <summary>
    /// FinalState: the hp/tp snapshot of ALL combatants (living AND dead)
    /// in the stable input order — the original Party order then the
    /// Enemies order. A guard + a kill setup: the guardian's +2 Tp is
    /// snapshotted, the fallen enemy is included with Hp ≤ 0 (dead ≠
    /// dropped) and the untouched survivors keep Hp &gt; 0 — the Hp ≤ 0 ⟺
    /// dead biconditional (Victory ⇒ every enemy dead; no party member
    /// fell).
    /// </summary>
    private static void FinalStateSnapshotsEveryoneStably()
    {
        Combatant guardian = MakeCombatant("p1", "Guardian", isPlayer: true, agi: 12, hp: 100, def: 4);
        Combatant striker = MakeCombatant("p2", "Striker", isPlayer: true, agi: 8, hp: 100, atk: 50);
        Combatant target = MakeCombatant("e1", "Target", isPlayer: false, agi: 10, hp: 20, atk: 1, hit: 100);

        // The scan pins a Victory seed (the striker's hit chance clamps to
        // 0.95 — a miss would stretch the battle past the round cap).
        BattleResult result = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [guardian, striker], [target], MaxRounds: 2),
                ctx => ctx.Round == 1
                    ? new BattleAction(BattleActionKind.Guard, null)
                    : AttackFirstEnemy(ctx)),
            r => r.Outcome == BattleOutcome.Victory,
            "a Victory within 50 seeds");

        Checks.Equal(BattleOutcome.Victory, result.Outcome, "the striker fells the target");
        Checks.Equal("p1,p2,e1", string.Join(",", result.FinalState.Select(c => c.Id)),
            "FinalState order: the input Party order then the Enemies order");
        Checks.Equal(3, result.FinalState.Count, "ALL combatants are snapshotted — living and dead");

        Combatant guardSnapshot = FindById(result.FinalState, "p1");
        Checks.True(guardSnapshot.Hp > 0, "the living guardian snapshots Hp > 0");
        Checks.Equal(2, guardSnapshot.Tp, "the guard's Tp regen is snapshotted");
        Checks.True(FindById(result.FinalState, "p2").Hp > 0, "the living striker snapshots Hp > 0");
        Checks.True(FindById(result.FinalState, "e1").Hp <= 0,
            "the DEAD enemy is included with Hp ≤ 0 — dead ≠ dropped");
        Checks.True(result.FinalState.All(c => c.IsPlayer ? c.Hp > 0 : c.Hp <= 0),
            "Hp ≤ 0 ⟺ dead: every enemy fell (Victory), no party member did");
    }

    /// <summary>
    /// The documented targeting fallback: an Attack whose TargetId is null,
    /// unknown or dead re-picks a LIVING enemy with a seeded draw — the
    /// battle proceeds normally and the stacked hero still wins (the
    /// damage always lands on a living enemy).
    /// </summary>
    private static void InvalidTargetsFallBackToASeededRepick()
    {
        Combatant hero = MakeCombatant("p1", "Hero", isPlayer: true, agi: 20, hp: 100, atk: 50);
        Combatant enemyOne = MakeCombatant("e1", "Enemy One", isPlayer: false, agi: 15, hp: 30, atk: 1, hit: 100);
        Combatant enemyTwo = MakeCombatant("e2", "Enemy Two", isPlayer: false, agi: 5, hp: 30, atk: 1, hit: 100);

        // Unknown id → seeded re-pick over the living enemies.
        BattleResult unknown = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [hero], [enemyOne, enemyTwo], MaxRounds: 10),
                _ => new BattleAction(BattleActionKind.Attack, "no_such_enemy")),
            r => r.Outcome == BattleOutcome.Victory && r.Rounds == 2,
            "an unknown-target victory within 50 seeds");
        Checks.Equal(BattleOutcome.Victory, unknown.Outcome, "an unknown target id falls back to the living enemies");
        Checks.Equal(2, unknown.Rounds, "the fallback still fells both enemies by round 2");

        // Null id → the same fallback.
        BattleResult nullTarget = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [hero], [enemyOne, enemyTwo], MaxRounds: 10),
                _ => new BattleAction(BattleActionKind.Attack, null)),
            r => r.Outcome == BattleOutcome.Victory && r.Rounds == 2,
            "a null-target victory within 50 seeds");
        Checks.Equal(BattleOutcome.Victory, nullTarget.Outcome, "a null target id falls back too");

        // Dead target → re-pick over the LIVING enemies only (round 1 fells
        // e1; from round 2 on the "e1" id is dead → the re-pick names e2).
        BattleResult deadTarget = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [hero], [enemyOne, enemyTwo], MaxRounds: 10),
                _ => new BattleAction(BattleActionKind.Attack, "e1")),
            r => r.Outcome == BattleOutcome.Victory && r.Rounds == 2,
            "a dead-target victory within 50 seeds");
        Checks.Equal(BattleOutcome.Victory, deadTarget.Outcome, "a dead target id falls back to the living enemies");
        Checks.Equal(2, deadTarget.Rounds, "round 1 fells e1, round 2 re-picks and fells e2");
        Checks.True(deadTarget.Log.Any(e => e.Round == 2 && e.Detail.Contains("Enemy Two", StringComparison.Ordinal)),
            "the dead-target fallback re-picked the living enemy");
    }

    /// <summary>
    /// The documented degenerate-input rules: an empty — or fully dead —
    /// party is a total wipe → Defeat (rounds 0); empty enemies → Victory
    /// (rounds 0); both empty → Defeat (the wipe rule wins); MaxRounds ≤ 0
    /// plays no round → Defeat (rounds 0).
    /// </summary>
    private static void DegenerateInputsResolve()
    {
        Combatant hero = MakeCombatant("p1", "Hero", isPlayer: true);
        Combatant enemy = MakeCombatant("e1", "Enemy", isPlayer: false);

        BattleResult emptyParty = CombatEngine.Simulate(new BattleRequest(1, [], [enemy]), GuardEveryTurn);
        Checks.Equal(BattleOutcome.Defeat, emptyParty.Outcome, "an empty party is a total wipe → Defeat");
        Checks.Equal(0, emptyParty.Rounds, "no round is played");
        Checks.Equal(0, emptyParty.Log.Count, "no action is logged");

        BattleResult deadAtStart = CombatEngine.Simulate(new BattleRequest(2, [hero with { Hp = 0 }], [enemy]), GuardEveryTurn);
        Checks.Equal(BattleOutcome.Defeat, deadAtStart.Outcome, "a party entering at Hp ≤ 0 is a total wipe → Defeat");
        Checks.Equal(0, deadAtStart.Rounds, "no round is played");

        BattleResult emptyEnemies = CombatEngine.Simulate(new BattleRequest(3, [hero], []), GuardEveryTurn);
        Checks.Equal(BattleOutcome.Victory, emptyEnemies.Outcome, "empty enemies → Victory");
        Checks.Equal(0, emptyEnemies.Rounds, "no round is played");
        Checks.Equal(0, emptyEnemies.Log.Count, "no action is logged");

        BattleResult bothEmpty = CombatEngine.Simulate(new BattleRequest(4, [], []), GuardEveryTurn);
        Checks.Equal(BattleOutcome.Defeat, bothEmpty.Outcome, "both empty → Defeat (the wipe rule wins)");
        Checks.Equal(0, bothEmpty.Rounds, "no round is played");

        BattleResult noRounds = CombatEngine.Simulate(new BattleRequest(5, [hero], [enemy], MaxRounds: 0), GuardEveryTurn);
        Checks.Equal(BattleOutcome.Defeat, noRounds.Outcome, "MaxRounds 0 → Defeat");
        Checks.Equal(0, noRounds.Rounds, "MaxRounds 0 plays no round");

        BattleResult negativeRounds = CombatEngine.Simulate(new BattleRequest(6, [hero], [enemy], MaxRounds: -3), GuardEveryTurn);
        Checks.Equal(BattleOutcome.Defeat, negativeRounds.Outcome, "a negative MaxRounds → Defeat");
        Checks.Equal(0, negativeRounds.Rounds, "a negative MaxRounds plays no round");
    }

    /// <summary>
    /// The null guards (the ThrowIfNull idiom used across the codebase): a
    /// null request / policy / party / enemies list throws
    /// ArgumentNullException; a policy returning a null action throws too;
    /// an unknown BattleActionKind value throws ArgumentOutOfRangeException.
    /// </summary>
    private static void NullInputsThrow()
    {
        Combatant hero = MakeCombatant("p1", "Hero", isPlayer: true);
        Combatant enemy = MakeCombatant("e1", "Enemy", isPlayer: false);

        Checks.True(Throws<ArgumentNullException>(
            () => CombatEngine.Simulate(null!, GuardEveryTurn)),
            "a null request throws ArgumentNullException");
        Checks.True(Throws<ArgumentNullException>(
            () => CombatEngine.Simulate(new BattleRequest(1, [hero], [enemy]), null!)),
            "a null policy throws ArgumentNullException");
        Checks.True(Throws<ArgumentNullException>(
            () => CombatEngine.Simulate(new BattleRequest(1, null!, [enemy]), GuardEveryTurn)),
            "a null party list throws ArgumentNullException");
        Checks.True(Throws<ArgumentNullException>(
            () => CombatEngine.Simulate(new BattleRequest(1, [hero], null!), GuardEveryTurn)),
            "a null enemies list throws ArgumentNullException");
        Checks.True(Throws<ArgumentNullException>(
            () => CombatEngine.Simulate(new BattleRequest(1, [hero], [enemy], MaxRounds: 1), _ => null!)),
            "a policy returning a null action throws ArgumentNullException");
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => CombatEngine.Simulate(new BattleRequest(1, [hero], [enemy], MaxRounds: 1),
                _ => new BattleAction((BattleActionKind)99, null))),
            "an unknown action kind throws ArgumentOutOfRangeException");
    }

    /// <summary>
    /// T3.3 — <see cref="CombatRewards.ForVictory"/> (spec §9 resolution /
    /// §12.3 scaling): the xp pool and the gold scale with the dungeon
    /// level — at the SAME seed (the gold base draw is level-independent,
    /// so the payouts must grow strictly with the §12.3 multiplier: Lv 3
    /// ×1.0 → Lv 10 ×1.6 → Lv 30 ×2.4) and both stay positive across a
    /// seed scan. Per D7 the assertions are invariants and bounds — never
    /// the formula outputs.
    /// </summary>
    private static void VictoryRewardsScaleWithDungeonLevel()
    {
        int[] levels = [3, 10, 30];
        for (long seed = 1; seed <= 20; seed++)
        {
            BattleRewards[] payouts = [.. levels.Select(level =>
                CombatRewards.ForVictory("crypt", level, new SeededRng(seed)))];

            for (int i = 0; i < levels.Length; i++)
            {
                Checks.True(payouts[i].Xp > 0,
                    $"seed {seed}, level {levels[i]}: the xp pool is positive");
                Checks.True(payouts[i].Gold > 0,
                    $"seed {seed}, level {levels[i]}: the gold is positive");

                if (i > 0)
                {
                    Checks.True(payouts[i].Xp > payouts[i - 1].Xp,
                        $"seed {seed}: the level-{levels[i]} xp pool beats the level-{levels[i - 1]} pool");
                    Checks.True(payouts[i].Gold > payouts[i - 1].Gold,
                        $"seed {seed}: the level-{levels[i]} gold beats the level-{levels[i - 1]} gold");
                }
            }
        }
    }

    /// <summary>
    /// T3.3 — the victory loot: 0–2 seeded picks from the theme's item
    /// pool across all three v1 themes and a seed scan — every picked id
    /// is a member of the theme's <see cref="ThemeDef.ItemPool"/>, every
    /// stack is a single item (qty 1 — the documented choice) and the
    /// count stays inside 0–2.
    /// </summary>
    private static void VictoryItemsComeFromTheThemePool()
    {
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            for (long seed = 1; seed <= 20; seed++)
            {
                BattleRewards rewards = CombatRewards.ForVictory(theme.Id, 5, new SeededRng(seed));

                Checks.Between(rewards.Items.Count, 0, 2,
                    $"theme '{theme.Id}', seed {seed}: the loot count is 0–2");
                Checks.True(rewards.Items.All(item =>
                        theme.ItemPool.Contains(item.ItemId, StringComparer.Ordinal)),
                    $"theme '{theme.Id}', seed {seed}: every picked id is in the theme's ItemPool");
                Checks.True(rewards.Items.All(item => item.Qty == 1),
                    $"theme '{theme.Id}', seed {seed}: every loot stack is a single item (qty 1)");
            }
        }
    }

    /// <summary>
    /// T3.3 — the determinism contract: the same theme + level + seed
    /// yields an EQUAL <see cref="BattleRewards"/> triple — run twice,
    /// across two seeds — and a null rng stream throws (the ThrowIfNull
    /// idiom — the stream IS the contract).
    /// </summary>
    private static void VictoryRewardsAreDeterministic()
    {
        foreach (long seed in new[] { 7L, 1234L })
        {
            BattleRewards first = CombatRewards.ForVictory("ember", 12, new SeededRng(seed));
            BattleRewards second = CombatRewards.ForVictory("ember", 12, new SeededRng(seed));

            CheckSameRewards(first, second, $"seed {seed}: the same theme + level + seed");
        }

        Checks.True(Throws<ArgumentNullException>(
            () => CombatRewards.ForVictory("ember", 12, null!)),
            "a null rng stream throws ArgumentNullException");
    }

    /// <summary>
    /// T3.3 — the TPK gold penalty (§9 "lose 10% gold"; D8): integer
    /// division by 10 — the card's anchors 1000→100, 99→9, 0→0 (the only
    /// exact numbers in this suite — they pin the integer-division
    /// semantics, an explicit card Verify, not tunable formula outputs) —
    /// and a negative party gold throws (the InventoryOps negative-amount
    /// idiom).
    /// </summary>
    private static void TpkPenaltyGoldLosesTenPercent()
    {
        Checks.Equal(100, CombatRewards.TpkPenaltyGold(1000), "10% of 1000 is 100");
        Checks.Equal(9, CombatRewards.TpkPenaltyGold(99), "integer division truncates: 99 / 10 is 9");
        Checks.Equal(0, CombatRewards.TpkPenaltyGold(0), "0 gold carries no penalty");
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => CombatRewards.TpkPenaltyGold(-1)),
            "a negative party gold throws ArgumentOutOfRangeException");
    }

    // ---- T2.1 acceptance (docs/design/combat.md §11) ----

    /// <summary>
    /// Criterion 1 — ability table consistency: 27 rows; every ClassTree
    /// SkillDef maps to exactly one AbilityDef with equal MinLevel/TpCost;
    /// known enum values; ForClass follows ClassDef.Skills order and the
    /// MinLevel gate for all 20 classes; unknown class id throws
    /// KeyNotFoundException; martial lines are Skill and caster lines Spell.
    /// </summary>
    private static void AbilityTableMatchesClassTree()
    {
        Checks.Equal(27, CombatAbilities.All.Count, "the ability table has exactly 27 rows");
        Checks.Equal(27, CombatAbilities.All.Select(a => a.Id).Distinct(StringComparer.Ordinal).Count(),
            "every ability id is unique");
        Dictionary<string, AbilityDef> byId = CombatAbilities.All.ToDictionary(a => a.Id, StringComparer.Ordinal);

        int skillCount = 0;
        HashSet<string> classSkillIds = new(StringComparer.Ordinal);
        foreach (ClassDef classDef in ClassTree.All)
        {
            foreach (SkillDef skill in classDef.Skills)
            {
                skillCount++;
                classSkillIds.Add(skill.Id);
                Checks.True(byId.TryGetValue(skill.Id, out AbilityDef? ability),
                    $"ClassTree skill '{skill.Id}' has an AbilityDef");
                if (ability is not null)
                {
                    Checks.Equal(skill.Id, ability.Id, $"{skill.Id}: id");
                    Checks.Equal(skill.Name, ability.Name, $"{skill.Id}: name");
                    Checks.Equal(skill.MinLevel, ability.MinLevel, $"{skill.Id}: MinLevel equals ClassTree");
                    Checks.Equal(skill.TpCost, ability.TpCost, $"{skill.Id}: TpCost equals ClassTree");
                    Checks.True(Enum.IsDefined(ability.Kind), $"{skill.Id}: known Kind");
                    Checks.True(Enum.IsDefined(ability.Target), $"{skill.Id}: known Target");
                    Checks.True(Enum.IsDefined(ability.Effect), $"{skill.Id}: known Effect");
                }
            }

            foreach (int level in new[] { 0, 1, 5, 10, 20, 100 })
            {
                IReadOnlyList<AbilityDef> forClass = CombatAbilities.ForClass(classDef.Id, level);
                string expected = string.Join(",", classDef.Skills
                    .Where(skill => skill.MinLevel <= level)
                    .Select(skill => skill.Id));
                string actual = string.Join(",", forClass.Select(a => a.Id));
                Checks.Equal(expected, actual,
                    $"ForClass('{classDef.Id}', {level}) follows ClassDef.Skills order and MinLevel gate");
            }
        }

        Checks.Equal(27, skillCount, "ClassTree's 20 classes define 27 skills");
        Checks.Equal(skillCount, byId.Count, "every ability is reachable from a ClassTree skill");
        foreach (string id in byId.Keys)
        {
            Checks.True(classSkillIds.Contains(id), $"ability '{id}' maps back to a ClassTree SkillDef");
        }

        string[] skillLines =
        [
            "fighter", "fencer", "knight", "rogue", "marksman", "thief",
            "duelist_sovereign", "paladin", "sharpshooter", "shadowmaster",
        ];
        string[] spellLines =
        [
            "mage", "acolyte", "runemaster", "warlock", "cleric", "inquisitor",
            "archmage", "grand_warlock", "bishop", "templar",
        ];
        foreach (string classId in skillLines)
        {
            foreach (AbilityDef ability in CombatAbilities.ForClass(classId, 100))
            {
                Checks.Equal(AbilityKind.Skill, ability.Kind, $"{classId}/{ability.Id}: martial line is Skill");
            }
        }

        foreach (string classId in spellLines)
        {
            foreach (AbilityDef ability in CombatAbilities.ForClass(classId, 100))
            {
                Checks.Equal(AbilityKind.Spell, ability.Kind, $"{classId}/{ability.Id}: caster line is Spell");
            }
        }

        Checks.True(Throws<KeyNotFoundException>(() => CombatAbilities.ForClass("no_such_class", 1)),
            "unknown class id throws KeyNotFoundException");
        Checks.True(CombatAbilities.Find("no_such_ability") is null, "Find returns null for unknown ids");
        Checks.True(CombatAbilities.Find(null) is null, "Find returns null for null ids");
    }

    /// <summary>
    /// Criterion 2 — Combatant projection: FromCharacter carries ClassId/
    /// Level; MonsterStats ForParty/ForBoss leave them at null / 0;
    /// projection stays deterministic.
    /// </summary>
    private static void CombatantProjectionCarriesClassAndLevel()
    {
        Character c = MakeTestCharacter(classId: "fencer", level: 12);
        Combatant projected = Combatant.FromCharacter(c);
        Checks.Equal("fencer", projected.ClassId, "FromCharacter carries ClassId");
        Checks.Equal(12, projected.Level, "FromCharacter carries Level");
        Checks.Equal(projected, Combatant.FromCharacter(c), "FromCharacter remains deterministic");
        Checks.Equal(projected, Combatant.FromCharacter(MakeTestCharacter(classId: "fencer", level: 12)),
            "equal characters project to equal combatants");

        foreach (Combatant monster in MonsterStats.ForParty("crypt", "crypt_band0_vermin", 3, 3))
        {
            Checks.True(monster.ClassId is null, "MonsterStats.ForParty leaves ClassId null");
            Checks.Equal(0, monster.Level, "MonsterStats.ForParty leaves Level 0");
        }

        foreach (Combatant boss in MonsterStats.ForBoss("crypt", "skeleton_warlord", 3))
        {
            Checks.True(boss.ClassId is null, "MonsterStats.ForBoss leaves ClassId null");
            Checks.Equal(0, boss.Level, "MonsterStats.ForBoss leaves Level 0");
        }

        Combatant handBuilt = new(
            "h", "Hand Built", true, false, 100, 0, 100, 10, 10, 10, 0, 0, 100, 0, 0, CharacterResistances.None);
        Checks.True(handBuilt.ClassId is null, "hand-built Combatant defaults ClassId null");
        Checks.Equal(0, handBuilt.Level, "hand-built Combatant defaults Level 0");
    }

    /// <summary>
    /// Criterion 3 — action vocabulary is exactly Attack/Guard/Flee/Skill/
    /// Spell/Item (M10 T10.1 appended Item); the 2-arg BattleAction
    /// construction compiles and behaves identically to the explicit-null
    /// trailing-argument forms, and an Item action carries its ItemId.
    /// </summary>
    private static void ActionVocabularyIsExactAndLegacyCompatible()
    {
        BattleActionKind[] values = Enum.GetValues<BattleActionKind>();
        Checks.Equal("Attack,Guard,Flee,Skill,Spell,Item", string.Join(",", values.Select(v => v.ToString())),
            "BattleActionKind is exactly {Attack, Guard, Flee, Skill, Spell, Item}");
        Checks.True(Enum.GetNames<BattleActionKind>().Contains("Item", StringComparer.Ordinal),
            "the M10 Item member exists");

        BattleAction legacyAttack = new(BattleActionKind.Attack, "e1");
        BattleAction legacyGuard = new(BattleActionKind.Guard, null);
        BattleAction legacyFlee = new(BattleActionKind.Flee, null);
        BattleAction explicitNull = new(BattleActionKind.Attack, "e1", null);
        Checks.True(legacyAttack.AbilityId is null, "2-arg BattleAction leaves AbilityId null");
        Checks.True(legacyAttack.ItemId is null, "2-arg BattleAction leaves ItemId null");
        Checks.True(legacyGuard.AbilityId is null, "2-arg Guard leaves AbilityId null");
        Checks.True(legacyFlee.AbilityId is null, "2-arg Flee leaves AbilityId null");
        Checks.Equal(legacyAttack, explicitNull, "2-arg and explicit-null 3-arg actions are equal");
        Checks.Equal("power_slash",
            new BattleAction(BattleActionKind.Skill, "e1", "power_slash").AbilityId,
            "Skill action carries its AbilityId");
        BattleAction itemAction = new(BattleActionKind.Item, "p1", ItemId: "potion_minor_heal");
        Checks.Equal("potion_minor_heal", itemAction.ItemId, "Item action carries its ItemId");
        Checks.True(itemAction.AbilityId is null, "Item action leaves AbilityId null");

        Combatant hero = MakeAbilityCombatant("p1", "Hero", true, classId: "fighter", level: 1,
            tp: 20, agi: 20, hp: 100, atk: 50);
        Combatant enemy = MakeAbilityCombatant("e1", "Enemy", false, agi: 1, hp: 10, atk: 1);
        BattleRequest request = new(3, [hero], [enemy], MaxRounds: 5);
        BattleResult twoArg = CombatEngine.Simulate(request, _ => new BattleAction(BattleActionKind.Attack, "e1"));
        BattleResult threeArg = CombatEngine.Simulate(request, _ => new BattleAction(BattleActionKind.Attack, "e1", null));
        CheckSameResult(twoArg, threeArg, "2-arg Attack behaves identically to nullable 3-arg Attack");
    }

    /// <summary>
    /// Criterion 4 — Skill/Spell validation: null/unknown id → ArgumentException
    /// naming the id; kind mismatch → ArgumentException; not in class or
    /// below MinLevel → ArgumentException; insufficient TP →
    /// InvalidOperationException naming the actor and cost; valid ability
    /// deducts TpCost exactly (never negative); enemy actors never resolve
    /// abilities.
    /// </summary>
    private static void AbilityValidationErrorsAreSpecific()
    {
        Combatant enemy = MakeAbilityCombatant("e1", "Enemy", false, agi: 1, hp: 1000, atk: 1, def: 100);

        BattleRequest RequestFor(Combatant hero) => new(1, [hero], [enemy], MaxRounds: 1);

        Exception? nullId = CaptureException(() => CombatEngine.Simulate(
            RequestFor(MakeAbilityCombatant("p1", "Fighter", true, classId: "fighter", level: 1, tp: 10, agi: 20)),
            _ => new BattleAction(BattleActionKind.Skill, "e1", null)));
        Checks.True(nullId is ArgumentException, "null AbilityId throws ArgumentException");
        Checks.True(nullId?.Message.Contains("<null>", StringComparison.Ordinal) == true,
            "null AbilityId error names the id");

        Exception? unknownId = CaptureException(() => CombatEngine.Simulate(
            RequestFor(MakeAbilityCombatant("p1", "Fighter", true, classId: "fighter", level: 1, tp: 10, agi: 20)),
            _ => new BattleAction(BattleActionKind.Skill, "e1", "no_such_skill")));
        Checks.True(unknownId is ArgumentException, "unknown AbilityId throws ArgumentException");
        Checks.True(unknownId?.Message.Contains("no_such_skill", StringComparison.Ordinal) == true,
            "unknown AbilityId error names the id");

        Exception? mismatch = CaptureException(() => CombatEngine.Simulate(
            RequestFor(MakeAbilityCombatant("p1", "Mage", true, classId: "mage", level: 1, tp: 10, agi: 20)),
            _ => new BattleAction(BattleActionKind.Skill, "e1", "arcane_bolt")));
        Checks.True(mismatch is ArgumentException, "kind mismatch throws ArgumentException");
        Checks.True(mismatch?.Message.Contains("arcane_bolt", StringComparison.Ordinal) == true,
            "kind mismatch error names the ability id");

        Exception? notInClass = CaptureException(() => CombatEngine.Simulate(
            RequestFor(MakeAbilityCombatant("p1", "Fighter", true, classId: "fighter", level: 10, tp: 10, agi: 20)),
            _ => new BattleAction(BattleActionKind.Spell, "e1", "arcane_bolt")));
        Checks.True(notInClass is ArgumentException, "ability outside the actor's class throws ArgumentException");
        Checks.True(notInClass?.Message.Contains("arcane_bolt", StringComparison.Ordinal) == true,
            "class error names the ability id");

        Exception? belowLevel = CaptureException(() => CombatEngine.Simulate(
            RequestFor(MakeAbilityCombatant("p1", "Fencer", true, classId: "fencer", level: 4, tp: 10, agi: 20)),
            _ => new BattleAction(BattleActionKind.Skill, "e1", "riposte")));
        Checks.True(belowLevel is ArgumentException, "actor.Level below MinLevel throws ArgumentException");
        Checks.True(belowLevel?.Message.Contains("riposte", StringComparison.Ordinal) == true,
            "level-gate error names the ability id");

        Exception? noTp = CaptureException(() => CombatEngine.Simulate(
            RequestFor(MakeAbilityCombatant("p1", "Mage Apprentice", true, classId: "mage", level: 1, tp: 0, agi: 20)),
            _ => new BattleAction(BattleActionKind.Spell, "e1", "arcane_bolt")));
        Checks.True(noTp is InvalidOperationException, "insufficient TP throws InvalidOperationException");
        Checks.True(noTp?.Message.Contains("Mage Apprentice", StringComparison.Ordinal) == true,
            "TP error names the actor");
        Checks.True(noTp?.Message.Contains("4", StringComparison.Ordinal) == true,
            "TP error names the cost");

        // Valid ability deducts exactly TpCost, never below 0 (Tp 10 → 7, Tp 3 → 0).
        Combatant fighter = MakeAbilityCombatant("p1", "Fighter", true, classId: "fighter", level: 1,
            tp: 10, maxTp: 100, agi: 20, hp: 100, atk: 1, hit: 100);
        BattleResult spent = CombatEngine.Simulate(
            RequestFor(fighter),
            _ => new BattleAction(BattleActionKind.Skill, "e1", "power_slash"));
        Checks.Equal(7, FindById(spent.FinalState, "p1").Tp, "valid ability deducts TpCost exactly (10 − 3 = 7)");

        Combatant exactTp = fighter with { Tp = 3, MaxTp = 3 };
        BattleResult zeroed = CombatEngine.Simulate(
            new BattleRequest(1, [exactTp], [enemy], MaxRounds: 1),
            _ => new BattleAction(BattleActionKind.Skill, "e1", "power_slash"));
        Checks.Equal(0, FindById(zeroed.FinalState, "p1").Tp, "TpCost equal to Tp deducts to exactly 0");

        // Enemy actors never resolve abilities (even with a ClassId, level and TP).
        Combatant heroGuard = MakeAbilityCombatant("p1", "Hero", true, classId: "fighter", level: 1,
            tp: 10, agi: 1, hp: 100, def: 100);
        Combatant enemyCaster = MakeAbilityCombatant("e1", "Enemy Caster", false, classId: "fighter", level: 5,
            tp: 10, maxTp: 100, agi: 20, hp: 1000, atk: 1, hit: 100);
        BattleResult enemyTurn = CombatEngine.Simulate(
            new BattleRequest(1, [heroGuard], [enemyCaster], MaxRounds: 1), GuardEveryTurn);
        foreach (BattleLogEntry entry in enemyTurn.Log.Where(e => e.ActorName == "Enemy Caster"))
        {
            Checks.Equal("Attack", entry.Action, "enemy actors only Attack — never Skill/Spell");
        }

        Checks.Equal(10, FindById(enemyTurn.FinalState, "e1").Tp, "enemy TP is never spent on abilities");
    }

    /// <summary>
    /// Issue #7 — ResolveAbility is atomic with respect to target
    /// resolution: an Enemy-target ability whose target resolution throws
    /// (the named enemy is dead and the seeded re-pick has no living
    /// enemies to pick from) leaves the actor's TP, both combatants' HP,
    /// their pre-existing statuses, the guard flags and the log untouched.
    /// Exercised through the reflection seam (InvokeResolveAbility): a
    /// public Simulate/BattleSession battle ends the instant the last
    /// enemy falls, so the all-dead working state is only reachable
    /// directly. An unknown AbilityTarget is likewise unreachable
    /// headlessly — ValidateAbility resolves definitions from the active
    /// theme pack, never from a caller-supplied def. A normal ability
    /// still deducts TpCost exactly and applies.
    /// </summary>
    private static void ResolveAbilityTargetFailureLeavesStateUntouched()
    {
        Combatant fighter = MakeAbilityCombatant("p1", "Hero", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 10, maxTp: 100, atk: 20, hit: 100, crt: 0);
        Combatant deadEnemy = MakeAbilityCombatant("e1", "Fallen Foe", false, agi: 1, hp: 0, atk: 1);
        List<Combatant> working = [fighter, deadEnemy];
        bool[] guarding = [true, false];
        List<ActiveStatus>[] statuses =
            [new() { new ActiveStatus(StatusEffectKind.Burn, 2) },
             new() { new ActiveStatus(StatusEffectKind.Poison, 3) }];
        List<BattleLogEntry> log = [];

        Exception? failure = CaptureException(() => InvokeResolveAbility(
            new SeededRng(1), working, guarding, statuses, log, 1, 0, 1,
            new BattleAction(BattleActionKind.Skill, "e1", "power_slash")));

        Checks.True(failure is ArgumentOutOfRangeException,
            "an Enemy ability with no living enemies throws ArgumentOutOfRangeException");
        Checks.Equal(10, working[0].Tp, "failed target resolution does not deduct TP");
        Checks.Equal(100, working[0].Hp, "failed target resolution does not change the actor's HP");
        Checks.Equal(0, working[1].Hp, "failed target resolution does not change the enemy's HP");
        Checks.Equal(1, statuses[0].Count, "failed target resolution leaves the actor's statuses untouched");
        Checks.Equal(new ActiveStatus(StatusEffectKind.Burn, 2), statuses[0][0],
            "failed target resolution leaves the actor's status entries untouched");
        Checks.Equal(1, statuses[1].Count, "failed target resolution leaves the enemy's statuses untouched");
        Checks.True(guarding[0] && !guarding[1], "failed target resolution leaves the guard flags untouched");
        Checks.Equal(0, log.Count, "failed target resolution appends no log entry");

        // Normal path: a living explicit target still deducts exactly the
        // 3 TP cost and lands damage (hit chances clamp to 0.95, so scan
        // seeds for a landed hit, the Probe idiom).
        bool landed = false;
        for (long seed = 1; seed <= 50 && !landed; seed++)
        {
            Combatant livingEnemy = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000, def: 0, hit: 100);
            List<Combatant> normalWorking = [fighter, livingEnemy];
            List<BattleLogEntry> normalLog = [];
            InvokeResolveAbility(new SeededRng(seed), normalWorking, [false, false],
                [new(), new()], normalLog, 1, 0, 1,
                new BattleAction(BattleActionKind.Skill, "e1", "power_slash"));
            if (normalLog[0].Detail.Contains(" damage", StringComparison.Ordinal)
                && !normalLog[0].Detail.Contains("MISS", StringComparison.Ordinal))
            {
                landed = true;
                Checks.Equal(7, normalWorking[0].Tp, "a normal ability still deducts TpCost exactly (10 − 3 = 7)");
                Checks.Equal(1000 - 30, normalWorking[1].Hp, "a normal ability still applies its damage (20 × 1.5 − 0 = 30)");
                Checks.Equal(1, normalLog.Count, "a normal ability appends exactly one log entry");
                Checks.Equal(0, normalLog[0].ActorIndex, "a normal ability stamps ActorIndex");
                Checks.Equal("1", string.Join(",", normalLog[0].TargetIndexes ?? []),
                    "a normal ability stamps TargetIndexes parallel to the target");
            }
        }

        Checks.True(landed, "a landed power_slash occurs within 50 seeds");
    }

    /// <summary>
    /// Criterion 5 — physical/magical formulas: Attack power 100 reproduces
    /// M1; power_slash 150%; arcane_bolt MDef power vs target MDef ignores
    /// elemental resistances (element null); holy_smite 150% holy is halved
    /// by 50 Holy and capped at 90; crit ×CritMultiplier logs CRITICAL!; a
    /// MISS logs MISS with no damage/status; guarded ability damage is
    /// exactly halved on an even raw hit; MinDamage floor holds.
    /// </summary>
    private static void PhysicalAndMagicalDamageFormulas()
    {
        // Attack (power 100) = max(1, Atk − Def) = 17 − 5 = 12.
        Combatant hero = MakeAbilityCombatant("p1", "Hero", true, agi: 20, hp: 100, atk: 17, hit: 100, crt: 0);
        Combatant foe = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000, atk: 1, def: 5, hit: 100);
        BattleResult attack = Probe(
            seed => CombatEngine.Simulate(new BattleRequest(seed, [hero], [foe], MaxRounds: 1), AttackFirstEnemy),
            r => Landed(r, "Hero", 1),
            "an Attack landing within 50 seeds");
        Checks.Equal(12, DamageOf(FindEntry(attack.Log, "Hero", 1)),
            "Attack power 100 matches max(1, Atk 17 − Def 5)");

        // power_slash 150%: max(1, round(17 × 1.5 − 5)) = round(20.5) = 21.
        Combatant fighter = MakeAbilityCombatant("p1", "Hero", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 10, maxTp: 100, atk: 17, hit: 100, crt: 0);
        BattleResult slash = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [fighter], [foe], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Skill, "e1", "power_slash")),
            r => r.Log.Any(e => e.Action == "Skill" && e.Detail.Contains(" damage", StringComparison.Ordinal)
                && !e.Detail.Contains("MISS", StringComparison.Ordinal)),
            "a landed power_slash within 50 seeds");
        BattleLogEntry slashEntry = slash.Log.First(e => e.Action == "Skill");
        Checks.Equal(21, DamageOf(slashEntry), "power_slash 150% deals max(1, round(Atk×1.5 − Def))");
        Checks.True(slashEntry.Detail.Contains("uses Power Slash on Foe", StringComparison.Ordinal),
            "Skill log calls out the ability and target");
        Checks.Equal(7, FindById(slash.FinalState, "p1").Tp, "power_slash deducts 3 TP");

        // arcane_bolt: max(1, round(14 × 1.1 − 3)) = round(12.4) = 12, ignoring all resistances.
        Combatant mage = MakeAbilityCombatant("p1", "Mage", true, classId: "mage", level: 1,
            agi: 20, hp: 100, tp: 10, maxTp: 100, mdef: 14, hit: 100, crt: 0);
        Combatant plainTarget = MakeAbilityCombatant("e1", "Target", false, agi: 1, hp: 1000, mdef: 3, hit: 100);
        Combatant allResist = plainTarget with { Resistances = MakeResistances(90, 90, 90, 90, 90, 90, 90, 90) };
        BattleResult bolt = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [mage], [plainTarget], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Spell, "e1", "arcane_bolt")),
            r => r.Log.Any(e => e.Action == "Spell" && e.Detail.Contains(" damage", StringComparison.Ordinal)
                && !e.Detail.Contains("MISS", StringComparison.Ordinal)),
            "a landed arcane_bolt within 50 seeds");
        long boltSeed = -1;
        for (long seed = 1; seed <= 50; seed++)
        {
            BattleResult probe = CombatEngine.Simulate(
                new BattleRequest(seed, [mage], [plainTarget], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Spell, "e1", "arcane_bolt"));
            if (probe.Log.Any(e => e.Action == "Spell" && e.Detail.Contains(" damage", StringComparison.Ordinal)
                && !e.Detail.Contains("MISS", StringComparison.Ordinal)))
            {
                boltSeed = seed;
                break;
            }
        }

        BattleLogEntry boltEntry = bolt.Log.First(e => e.Action == "Spell");
        Checks.Equal(12, DamageOf(boltEntry), "arcane_bolt deals max(1, round(MDef×1.1 − target MDef))");
        Checks.True(CombatAbilities.Find("arcane_bolt")?.Element is null, "arcane_bolt carries element null");
        BattleResult boltResisted = CombatEngine.Simulate(
            new BattleRequest(boltSeed, [mage], [allResist], MaxRounds: 1),
            _ => new BattleAction(BattleActionKind.Spell, "e1", "arcane_bolt"));
        Checks.Equal(12, DamageOf(boltResisted.Log.First(e => e.Action == "Spell")),
            "arcane_bolt ignores all elemental resistances");

        // holy_smite 150% holy: 20 × 1.5 − 4 = 26; 50 Holy halves → 13; 90 cap → 3.
        Combatant inquisitor = MakeAbilityCombatant("p1", "Inquisitor", true, classId: "inquisitor", level: 5,
            agi: 20, hp: 100, tp: 10, maxTp: 100, mdef: 20, hit: 100, crt: 0);
        Combatant holyTarget = MakeAbilityCombatant("e1", "Target", false, agi: 1, hp: 1000, mdef: 4, hit: 100);
        long holySeed = -1;
        for (long seed = 1; seed <= 50; seed++)
        {
            BattleResult probe = CombatEngine.Simulate(
                new BattleRequest(seed, [inquisitor], [holyTarget], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Spell, "e1", "holy_smite"));
            if (probe.Log.Any(e => e.Action == "Spell" && e.Detail.Contains(" damage", StringComparison.Ordinal)
                && !e.Detail.Contains("MISS", StringComparison.Ordinal)))
            {
                holySeed = seed;
                break;
            }
        }

        Checks.True(holySeed > 0, "a landed holy_smite seed exists within 50 seeds");
        int HolyDamage(int holyResist)
        {
            BattleResult r = CombatEngine.Simulate(
                new BattleRequest(holySeed, [inquisitor],
                    [holyTarget with { Resistances = MakeResistances(holy: holyResist) }], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Spell, "e1", "holy_smite"));
            return DamageOf(r.Log.First(e => e.Action == "Spell"));
        }

        Checks.Equal(26, HolyDamage(0), "holy_smite 150% deals 26 at 0 Holy");
        Checks.Equal(13, HolyDamage(50), "50 Holy halves holy_smite (26 → 13)");
        Checks.Equal(3, HolyDamage(90), "90 Holy reduces holy_smite to 10% (2.6 → 3)");
        Checks.Equal(3, HolyDamage(150), "Holy resistance caps at 90 (150 → same as 90)");

        // Crit multiplies raw by CritMultiplier (×2) and logs CRITICAL!.
        Combatant critter = MakeAbilityCombatant("p1", "Hero", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 10, maxTp: 100, atk: 20, hit: 100, crt: 50);
        Combatant critTarget = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000, def: 5, hit: 100);
        long critSeed = -1;
        BattleLogEntry? critEntry = null;
        for (long seed = 1; seed <= 50; seed++)
        {
            BattleResult probe = CombatEngine.Simulate(
                new BattleRequest(seed, [critter], [critTarget], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Skill, "e1", "power_slash"));
            BattleLogEntry? entry = probe.Log.FirstOrDefault(e => e.Action == "Skill");
            if (entry is not null && entry.Detail.Contains("CRITICAL!", StringComparison.Ordinal)
                && entry.Detail.Contains(" damage", StringComparison.Ordinal))
            {
                critSeed = seed;
                critEntry = entry;
                break;
            }
        }

        Checks.NotNull(critEntry, "a critical power_slash occurs within 50 seeds");
        int critDamage = DamageOf(critEntry!);
        BattleResult nonCrit = CombatEngine.Simulate(
            new BattleRequest(critSeed, [critter with { Crt = 0 }], [critTarget], MaxRounds: 1),
            _ => new BattleAction(BattleActionKind.Skill, "e1", "power_slash"));
        int nonCritDamage = DamageOf(nonCrit.Log.First(e => e.Action == "Skill"));
        Checks.Equal(25, nonCritDamage, "power_slash non-crit raw 20×1.5 − 5 = 25");
        Checks.Equal(50, critDamage, "a critical multiplies raw by CritMultiplier (25 → 50)");
        Checks.True(critEntry!.Detail.Contains("CRITICAL!", StringComparison.Ordinal),
            "a critical logs CRITICAL!");

        // MISS logs MISS and applies no damage or status.
        Combatant rogue = MakeAbilityCombatant("p1", "Rogue", true, classId: "rogue", level: 1,
            agi: 20, hp: 100, tp: 10, maxTp: 100, atk: 10, def: 100, hit: 50, crt: 0);
        Combatant missTarget = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000, eva: 50, hit: 100);
        BattleResult miss = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [rogue], [missTarget], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Skill, "e1", "cheap_shot")),
            r => r.Log.Any(e => e.Action == "Skill" && e.Detail.Contains("MISS", StringComparison.Ordinal)),
            "a missed cheap_shot within 50 seeds");
        BattleLogEntry missEntry = miss.Log.First(e => e.Action == "Skill" && e.Detail.Contains("MISS", StringComparison.Ordinal));
        Checks.True(missEntry.Detail.Contains("MISS", StringComparison.Ordinal), "a MISS logs MISS");
        Checks.True(!missEntry.Detail.Contains(" damage", StringComparison.Ordinal), "a MISS deals no damage");
        Checks.True(!missEntry.Detail.Contains("Poisoned", StringComparison.Ordinal)
            && !missEntry.Detail.Contains("resisted", StringComparison.Ordinal),
            "a MISS applies no status and draws no status roll");
        Checks.Equal(1000, FindById(miss.FinalState, "e1").Hp, "a MISS leaves the target Hp untouched");

        // Guarded ability damage is exactly halved on an even raw hit (30 → 15).
        Combatant guardAttacker = MakeAbilityCombatant("p1", "Attacker", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 10, maxTp: 100, atk: 20, hit: 100, crt: 0);
        Combatant guardedTarget = MakeAbilityCombatant("e1", "Target", false, agi: 1, hp: 1000, def: 0, eva: 0);
        BattleLogEntry ProbeAbility(bool guarded, string what)
        {
            return Probe(
                seed =>
                {
                    List<Combatant> working = [guardAttacker, guardedTarget];
                    bool[] guarding = [false, guarded];
                    List<ActiveStatus>[] statuses = [new(), new()];
                    List<BattleLogEntry> log = [];
                    InvokeResolveAbility(new SeededRng(seed), working, guarding, statuses, log, 1, 0, 1,
                        new BattleAction(BattleActionKind.Skill, "e1", "power_slash"));
                    return log[0];
                },
                entry => entry.Detail.Contains(" damage", StringComparison.Ordinal)
                    && !entry.Detail.Contains("MISS", StringComparison.Ordinal),
                what);
        }

        int guardedDamage = DamageOf(ProbeAbility(true, "a guarded ability hit"));
        int unguardedDamage = DamageOf(ProbeAbility(false, "an unguarded ability hit"));
        Checks.Equal(15, guardedDamage, "guarded ability damage is halved (30 → 15)");
        Checks.Equal(30, unguardedDamage, "unguarded ability damage is the full raw hit (30)");
        Checks.True(guardedDamage * 2 == unguardedDamage, "guarded × 2 == unguarded on an even raw hit");

        // MinDamage floor: raw below 1 lands as 1.
        Combatant weakFighter = MakeAbilityCombatant("p1", "Hero", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 10, maxTp: 100, atk: 1, hit: 100, crt: 0);
        Combatant wall = MakeAbilityCombatant("e1", "Wall", false, agi: 1, hp: 1000, def: 100, hit: 100);
        BattleResult floor = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [weakFighter], [wall], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Skill, "e1", "power_slash")),
            r => r.Log.Any(e => e.Action == "Skill" && e.Detail.Contains(" damage", StringComparison.Ordinal)
                && !e.Detail.Contains("MISS", StringComparison.Ordinal)),
            "a landed floor-damage power_slash within 50 seeds");
        Checks.Equal(1, DamageOf(floor.Log.First(e => e.Action == "Skill")), "MinDamage = 1 floor holds");
    }

    /// <summary>
    /// Criterion 6 — targeting/multi-hit/AoE: duelist_flurry resolves two
    /// sequential hit/crit/damage rolls and stops when the target falls;
    /// volley/turn_undead/arcane_storm resolve every living enemy in input
    /// order (dead enemies excluded); enemy-target null/unknown/dead falls
    /// back to a seeded living-enemy re-pick; ally-target null/unknown/dead
    /// falls back to the actor itself with no RNG draw; dead enemies never
    /// take statuses (dead-ally healing covered by mass_heal/heal tests).
    /// </summary>
    private static void TargetingMultiHitAoeAndFallbacks()
    {
        // duelist_flurry: two sequential hits with per-hit crit (14 / 28).
        Combatant fencer = MakeAbilityCombatant("p1", "Flurry", true, classId: "fencer", level: 8,
            agi: 20, hp: 100, tp: 20, maxTp: 100, atk: 20, hit: 100, crt: 50);
        Combatant flurryTarget = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000, def: 0);
        BattleResult flurry = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [fencer], [flurryTarget], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Skill, "e1", "duelist_flurry")),
            r =>
            {
                BattleLogEntry? entry = r.Log.FirstOrDefault(e => e.Action == "Skill");
                return entry is not null
                    && CountOccurrences(entry.Detail, " damage") == 2
                    && CountOccurrences(entry.Detail, "CRITICAL!") == 1;
            },
            "a flurry with one crit and one normal hit within 50 seeds");
        BattleLogEntry flurryEntry = flurry.Log.First(e => e.Action == "Skill");
        Checks.Equal(2, CountOccurrences(flurryEntry.Detail, " damage"), "flurry resolves two hits");
        Checks.Equal(1, CountOccurrences(flurryEntry.Detail, "CRITICAL!"), "flurry crits per hit");
        Checks.True(flurryEntry.Detail.Contains("14 damage", StringComparison.Ordinal),
            "flurry non-crit hit deals 14");
        Checks.True(flurryEntry.Detail.Contains("28 damage CRITICAL!", StringComparison.Ordinal),
            "flurry crit hit deals 28 (14 × 2)");
        Checks.Equal(958, FindById(flurry.FinalState, "e1").Hp, "both flurry hits landed (1000 − 14 − 28)");

        // duelist_flurry stops when the target falls after the first hit.
        Combatant fragileFoe = MakeAbilityCombatant("e1", "Fragile", false, agi: 1, hp: 1, def: 0);
        Combatant stopFencer = fencer with { Crt = 0 };
        BattleResult stops = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [stopFencer], [fragileFoe], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Skill, "e1", "duelist_flurry")),
            r => r.Log.Any(e => e.Action == "Skill" && e.Detail.Contains(" damage", StringComparison.Ordinal)
                && !e.Detail.Contains("MISS", StringComparison.Ordinal)),
            "a flurry landing on a fragile target within 50 seeds");
        BattleLogEntry stopEntry = stops.Log.First(e => e.Action == "Skill");
        Checks.Equal(1, CountOccurrences(stopEntry.Detail, " damage"),
            "flurry stops after the target falls (one damage token)");
        Checks.True(FindById(stops.FinalState, "e1").Hp <= 0, "the fragile target fell");

        // AoEs resolve every living enemy in input order, dead enemies excluded.
        (string ClassId, int Level, string AbilityId, BattleActionKind Kind, string Name)[] aoeCases =
        [
            ("marksman", 9, "volley", BattleActionKind.Skill, "Volley"),
            ("inquisitor", 9, "turn_undead", BattleActionKind.Spell, "Turn Undead"),
            ("archmage", 14, "arcane_storm", BattleActionKind.Spell, "Arcane Storm"),
        ];
        foreach ((string classId, int level, string abilityId, BattleActionKind kind, string abilityName) in aoeCases)
        {
            Combatant caster = MakeAbilityCombatant("p1", "Caster", true, classId: classId, level: level,
                agi: 20, hp: 100, tp: 20, maxTp: 100, atk: 20, mdef: 10, hit: 100, crt: 0, def: 100);
            Combatant e1 = MakeAbilityCombatant("e1", "Enemy One", false, agi: 3, hp: 1000, atk: 1, hit: 100);
            Combatant dead = MakeAbilityCombatant("e2", "Dead Two", false, agi: 2, hp: 0, atk: 1, hit: 100);
            Combatant e3 = MakeAbilityCombatant("e3", "Enemy Three", false, agi: 1, hp: 1000, atk: 1, hit: 100);
            BattleResult aoe = CombatEngine.Simulate(
                new BattleRequest(5, [caster], [e1, dead, e3], MaxRounds: 1),
                _ => new BattleAction(kind, null, abilityId));
            BattleLogEntry entry = aoe.Log.First(e => e.Action == kind.ToString());
            int one = entry.Detail.IndexOf("Enemy One", StringComparison.Ordinal);
            int three = entry.Detail.IndexOf("Enemy Three", StringComparison.Ordinal);
            Checks.True(one >= 0 && three >= 0 && one < three,
                $"{abilityName}: living enemies are logged in input order");
            Checks.True(!entry.Detail.Contains("Dead Two", StringComparison.Ordinal),
                $"{abilityName}: dead enemies are excluded from the snapshot");
            Checks.True(entry.Detail.Contains($"uses {abilityName}:", StringComparison.Ordinal),
                $"{abilityName}: multi-target log uses the ': name result;' format");
        }

        // Enemy-target dead id re-picks a living enemy (seeded).
        Combatant fallbackHero = MakeAbilityCombatant("p1", "Hero", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 20, maxTp: 100, atk: 50, hit: 100, crt: 0, def: 100);
        Combatant lowOne = MakeAbilityCombatant("e1", "Enemy One", false, agi: 3, hp: 10, atk: 1, hit: 100);
        Combatant lowTwo = MakeAbilityCombatant("e2", "Enemy Two", false, agi: 2, hp: 10, atk: 1, hit: 100);
        BattleResult deadRepick = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [fallbackHero], [lowOne, lowTwo], MaxRounds: 5),
                _ => new BattleAction(BattleActionKind.Skill, "e1", "power_slash")),
            r => r.Outcome == BattleOutcome.Victory && r.Rounds == 2,
            "a dead-target ability re-pick victory in 2 rounds within 50 seeds");
        BattleLogEntry round2 = deadRepick.Log.First(e => e.Round == 2 && e.Action == "Skill");
        Checks.True(round2.Detail.Contains("Enemy Two", StringComparison.Ordinal),
            "a dead enemy TargetId falls back to the seeded living-enemy re-pick");

        // Unknown / null TargetId re-pick deterministically and vary by seed.
        Combatant bigOne = lowOne with { Hp = 1000 };
        Combatant bigTwo = lowTwo with { Hp = 1000 };
        HashSet<string> pickedNames = new(StringComparer.Ordinal);
        for (long seed = 1; seed <= 50; seed++)
        {
            BattleResult probe = CombatEngine.Simulate(
                new BattleRequest(seed, [fallbackHero], [bigOne, bigTwo], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Skill, "ghost_enemy", "power_slash"));
            BattleLogEntry entry = probe.Log.First(e => e.Action == "Skill");
            bool oneNamed = entry.Detail.Contains("Enemy One", StringComparison.Ordinal);
            bool twoNamed = entry.Detail.Contains("Enemy Two", StringComparison.Ordinal);
            Checks.True(oneNamed ^ twoNamed, "an unknown enemy target falls back to one living enemy");
            pickedNames.Add(oneNamed ? "Enemy One" : "Enemy Two");
        }

        Checks.True(pickedNames.Count >= 2, "the seeded living-enemy re-pick varies across seeds");
        BattleResult unknownRepeat = CombatEngine.Simulate(
            new BattleRequest(11, [fallbackHero], [bigOne, bigTwo], MaxRounds: 1),
            _ => new BattleAction(BattleActionKind.Skill, "ghost_enemy", "power_slash"));
        BattleResult unknownRepeatAgain = CombatEngine.Simulate(
            new BattleRequest(11, [fallbackHero], [bigOne, bigTwo], MaxRounds: 1),
            _ => new BattleAction(BattleActionKind.Skill, "ghost_enemy", "power_slash"));
        CheckSameResult(unknownRepeat, unknownRepeatAgain, "unknown-target fallback is deterministic");
        BattleResult nullTarget = CombatEngine.Simulate(
            new BattleRequest(11, [fallbackHero], [bigOne, bigTwo], MaxRounds: 1),
            _ => new BattleAction(BattleActionKind.Skill, null, "power_slash"));
        BattleLogEntry nullEntry = nullTarget.Log.First(e => e.Action == "Skill");
        Checks.True(nullEntry.Detail.Contains("Enemy One", StringComparison.Ordinal)
            || nullEntry.Detail.Contains("Enemy Two", StringComparison.Ordinal),
            "a null enemy target falls back to a living enemy");

        // Ally-target fallback: null / unknown / dead id → the actor itself, no RNG draw.
        Combatant healer = MakeAbilityCombatant("p_h", "Healer", true, classId: "acolyte", level: 1,
            agi: 20, hp: 50, maxHp: 100, tp: 20, maxTp: 100, mdef: 10, hit: 100, def: 100);
        Combatant ally = MakeAbilityCombatant("p_a", "Ally", true, classId: "fighter", level: 1,
            agi: 15, hp: 50, maxHp: 100, tp: 0, maxTp: 100, hit: 100, def: 100);
        Combatant allyFoe = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000, atk: 1, hit: 100);
        Func<BattleContext, BattleAction> MendPolicy(string? targetId) => ctx => ctx.Actor.Id == "p_h"
            ? new BattleAction(BattleActionKind.Spell, targetId, "mend")
            : new BattleAction(BattleActionKind.Guard, null);
        BattleResult allyNull = CombatEngine.Simulate(
            new BattleRequest(7, [healer, ally], [allyFoe], MaxRounds: 1), MendPolicy(null));
        BattleResult allyUnknown = CombatEngine.Simulate(
            new BattleRequest(7, [healer, ally], [allyFoe], MaxRounds: 1), MendPolicy("ghost_ally"));
        BattleResult allySelf = CombatEngine.Simulate(
            new BattleRequest(7, [healer, ally], [allyFoe], MaxRounds: 1), MendPolicy("p_h"));
        CheckSameResult(allySelf, allyNull, "null ally target falls back to the actor itself (no RNG draw)");
        CheckSameResult(allySelf, allyUnknown, "unknown ally target falls back to the actor itself (no RNG draw)");
        BattleLogEntry allyEntry = allyNull.Log.First(e => e.Action == "Spell");
        Checks.True(allyEntry.Detail.Contains("uses Mend on Healer", StringComparison.Ordinal),
            "ally fallback logs the actor as the target");
        Checks.True(allyEntry.Detail.Contains("+10 HP", StringComparison.Ordinal), "mend heals the actor 10 HP");
        Checks.True(FindById(allyNull.FinalState, "p_a").Hp <= 50, "the ally was not healed");

        Combatant deadAlly = MakeAbilityCombatant("p_dead", "Dead Ally", true, classId: "fighter", level: 1,
            agi: 5, hp: 0, maxHp: 100, hit: 100, def: 100);
        BattleResult deadAllyFallback = CombatEngine.Simulate(
            new BattleRequest(7, [healer, deadAlly], [allyFoe], MaxRounds: 1), MendPolicy("p_dead"));
        Checks.True(deadAllyFallback.Log.First(e => e.Action == "Spell").Detail
            .Contains("uses Mend on Healer", StringComparison.Ordinal),
            "a dead ally target falls back to the actor itself");
        Checks.Equal(0, FindById(deadAllyFallback.FinalState, "p_dead").Hp, "dead allies are never healed");

        // Dead enemies never take statuses (cheap_shot kills on the hit).
        Combatant killerRogue = MakeAbilityCombatant("p1", "Rogue", true, classId: "rogue", level: 1,
            agi: 20, hp: 100, tp: 20, maxTp: 100, atk: 50, hit: 100, crt: 0, def: 100);
        Combatant fragileEnemy = MakeAbilityCombatant("e1", "Fragile", false, agi: 1, hp: 1, def: 0);
        BattleResult deadStatus = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [killerRogue], [fragileEnemy], MaxRounds: 1),
                _ => new BattleAction(BattleActionKind.Skill, "e1", "cheap_shot")),
            r => r.Log.Any(e => e.Action == "Skill" && e.Detail.Contains(" damage", StringComparison.Ordinal)
                && !e.Detail.Contains("MISS", StringComparison.Ordinal)),
            "a lethal cheap_shot within 50 seeds");
        BattleLogEntry deadStatusEntry = deadStatus.Log.First(e => e.Action == "Skill");
        Checks.True(!deadStatusEntry.Detail.Contains("Poisoned", StringComparison.Ordinal)
            && !deadStatusEntry.Detail.Contains("resisted", StringComparison.Ordinal),
            "a target killed by the damage never takes the ability's status");
        Checks.True(FindById(deadStatus.FinalState, "e1").Hp <= 0, "the enemy died on the hit");
    }

    /// <summary>
    /// Criterion 7 — healing/support/guards/cleanse through the shared
    /// ability resolver: mend (100% MDef, min 1, capped at MaxHp);
    /// mass_heal (all living allies); bless (50% heal + cleanse statuses);
    /// cover (guards all living allies, no TP gain); holy_aegis (150% heal +
    /// guard); riposte/flawless_riposte/shadow_step (self-guard after
    /// damage, no TP gain); divine_guard (50% heal + guard all living
    /// allies); hex (Curse only, no damage).
    /// </summary>
    private static void HealingSupportGuardsAndCleanse()
    {
        // mend heals max(1, round(effMDef × 1.0)) capped at MaxHp.
        Combatant mendCaster = MakeAbilityCombatant("p_c", "Caster", true, classId: "acolyte", level: 1,
            agi: 20, hp: 100, tp: 20, maxTp: 100, mdef: 14);
        Combatant allyHurt = MakeAbilityCombatant("p_a", "Ally", true, classId: "fighter", level: 1,
            agi: 10, hp: 95, maxHp: 100);
        Combatant dummyFoe = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000);
        List<Combatant> mendWorking = [mendCaster, allyHurt, dummyFoe];
        bool[] mendGuarding = [false, false, false];
        List<ActiveStatus>[] mendStatuses = [new(), new(), new()];
        List<BattleLogEntry> mendLog = [];
        InvokeResolveAbility(new SeededRng(1), mendWorking, mendGuarding, mendStatuses, mendLog, 1, 0, 2,
            new BattleAction(BattleActionKind.Spell, "p_a", "mend"));
        Checks.Equal(100, mendWorking[1].Hp, "mend caps the heal at target MaxHp (95 + 14 → 100)");
        Checks.True(mendLog[0].Detail.Contains("+5 HP", StringComparison.Ordinal),
            "mend logs the ACTUAL capped delta (95 → 100 = +5 HP, not the uncapped +14)");
        Checks.Equal(17, mendWorking[0].Tp, "mend deducts 3 TP");

        Combatant zeroMdefCaster = mendCaster with { MDef = 0 };
        List<Combatant> minWorking = [zeroMdefCaster, allyHurt with { Hp = 10 }, dummyFoe];
        List<BattleLogEntry> minLog = [];
        InvokeResolveAbility(new SeededRng(1), minWorking, [false, false, false], [new(), new(), new()], minLog,
            1, 0, 2, new BattleAction(BattleActionKind.Spell, "p_a", "mend"));
        Checks.Equal(11, minWorking[1].Hp, "mend heals at least 1 HP (MDef 0)");
        Checks.True(minLog[0].Detail.Contains("+1 HP", StringComparison.Ordinal), "min heal logs +1 HP");

        // mass_heal heals every living ally (dead ally untouched), in input order.
        Combatant bishop = MakeAbilityCombatant("p_b", "Bishop", true, classId: "bishop", level: 13,
            agi: 20, hp: 20, maxHp: 100, tp: 20, maxTp: 100, mdef: 10);
        Combatant allyOne = allyHurt with { Id = "p_a1", Name = "Ally One", Hp = 30 };
        Combatant allyTwo = allyHurt with { Id = "p_a2", Name = "Ally Two", Hp = 40 };
        Combatant deadAlly = allyHurt with { Id = "p_dead", Name = "Dead Ally", Hp = 0 };
        Combatant massFoe = dummyFoe with { Name = "Mass Foe" };
        List<Combatant> massWorking = [bishop, allyOne, allyTwo, deadAlly, massFoe];
        bool[] massGuarding = [false, false, false, false, false];
        List<ActiveStatus>[] massStatuses = [new(), new(), new(), new(), new()];
        List<BattleLogEntry> massLog = [];
        InvokeResolveAbility(new SeededRng(1), massWorking, massGuarding, massStatuses, massLog, 1, 0, 4,
            new BattleAction(BattleActionKind.Spell, null, "mass_heal"));
        Checks.Equal(30, massWorking[0].Hp, "mass_heal heals the caster (20 + 10)");
        Checks.Equal(40, massWorking[1].Hp, "mass_heal heals Ally One (30 + 10)");
        Checks.Equal(50, massWorking[2].Hp, "mass_heal heals Ally Two (40 + 10)");
        Checks.Equal(0, massWorking[3].Hp, "mass_heal never heals a dead ally");
        Checks.Equal(12, massWorking[0].Tp, "mass_heal deducts 8 TP");
        string massDetail = massLog[0].Detail;
        Checks.True(!massDetail.Contains("Dead Ally", StringComparison.Ordinal),
            "mass_heal logs only living allies");
        Checks.True(massDetail.IndexOf("Bishop", StringComparison.Ordinal)
            < massDetail.IndexOf("Ally One", StringComparison.Ordinal)
            && massDetail.IndexOf("Ally One", StringComparison.Ordinal)
            < massDetail.IndexOf("Ally Two", StringComparison.Ordinal),
            "mass_heal logs living allies in input order");

        // bless heals 50% and clears all active statuses on the target.
        Combatant cleric = MakeAbilityCombatant("p_c", "Cleric", true, classId: "cleric", level: 8,
            agi: 20, hp: 100, tp: 20, maxTp: 100, mdef: 20);
        Combatant blessedAlly = MakeAbilityCombatant("p_a", "Blessed", true, classId: "fighter", level: 1,
            agi: 10, hp: 50, maxHp: 100);
        List<Combatant> blessWorking = [cleric, blessedAlly, dummyFoe];
        bool[] blessGuarding = [false, false, false];
        List<ActiveStatus>[] blessStatuses =
        [
            new(),
            [new ActiveStatus(StatusEffectKind.Poison, 3), new ActiveStatus(StatusEffectKind.Curse, 2)],
            new(),
        ];
        List<BattleLogEntry> blessLog = [];
        InvokeResolveAbility(new SeededRng(1), blessWorking, blessGuarding, blessStatuses, blessLog, 1, 0, 2,
            new BattleAction(BattleActionKind.Spell, "p_a", "bless"));
        Checks.Equal(60, blessWorking[1].Hp, "bless heals 50% MDef (50 + 10)");
        Checks.Equal(0, blessStatuses[1].Count, "bless clears every active status on the target");
        Checks.True(blessLog[0].Detail.Contains("+10 HP cleansed", StringComparison.Ordinal),
            "bless logs heal + cleansed");
        Checks.Equal(16, blessWorking[0].Tp, "bless deducts 4 TP");

        // cover guards every living ally with NO TP gain.
        Combatant knight = MakeAbilityCombatant("p_k", "Knight", true, classId: "knight", level: 4,
            agi: 20, hp: 100, tp: 10, maxTp: 100);
        Combatant coverOne = MakeAbilityCombatant("p_a1", "Ally One", true, classId: "fighter", level: 1, agi: 10);
        Combatant coverTwo = MakeAbilityCombatant("p_a2", "Ally Two", true, classId: "fighter", level: 1, agi: 9);
        Combatant coverDead = MakeAbilityCombatant("p_dead", "Dead Ally", true, classId: "fighter", level: 1, agi: 8, hp: 0);
        List<Combatant> coverWorking = [knight, coverOne, coverTwo, coverDead, dummyFoe];
        bool[] coverGuarding = [false, false, false, false, false];
        List<BattleLogEntry> coverLog = [];
        InvokeResolveAbility(new SeededRng(1), coverWorking, coverGuarding, [new(), new(), new(), new(), new()],
            coverLog, 1, 0, 4, new BattleAction(BattleActionKind.Skill, null, "cover"));
        Checks.True(coverGuarding[0] && coverGuarding[1] && coverGuarding[2],
            "cover guards every living ally");
        Checks.True(!coverGuarding[3] && !coverGuarding[4], "cover never guards the dead ally or enemies");
        Checks.Equal(7, coverWorking[0].Tp, "cover deducts 3 TP and grants no Guard TP gain");
        Checks.True(coverLog[0].Detail.Contains("Knight guarded", StringComparison.Ordinal)
            && coverLog[0].Detail.Contains("Ally One guarded", StringComparison.Ordinal)
            && coverLog[0].Detail.Contains("Ally Two guarded", StringComparison.Ordinal)
            && !coverLog[0].Detail.Contains("Dead Ally", StringComparison.Ordinal),
            "cover logs guarded living allies in order");

        // holy_aegis heals 150% and guards the healed ally.
        Combatant aegisCleric = MakeAbilityCombatant("p_c", "Cleric", true, classId: "cleric", level: 5,
            agi: 20, hp: 100, tp: 10, maxTp: 100, mdef: 20);
        Combatant aegisAlly = MakeAbilityCombatant("p_a", "Ally", true, classId: "fighter", level: 1,
            agi: 10, hp: 50, maxHp: 100);
        List<Combatant> aegisWorking = [aegisCleric, aegisAlly, dummyFoe];
        bool[] aegisGuarding = [false, false, false];
        List<BattleLogEntry> aegisLog = [];
        InvokeResolveAbility(new SeededRng(1), aegisWorking, aegisGuarding, [new(), new(), new()], aegisLog,
            1, 0, 2, new BattleAction(BattleActionKind.Spell, "p_a", "holy_aegis"));
        Checks.Equal(80, aegisWorking[1].Hp, "holy_aegis heals 150% MDef (50 + 30)");
        Checks.True(aegisGuarding[1], "holy_aegis guards the healed ally");
        Checks.True(!aegisGuarding[0], "holy_aegis does not guard the caster");
        Checks.True(aegisLog[0].Detail.Contains("+30 HP guarded", StringComparison.Ordinal),
            "holy_aegis logs heal + guarded");
        Checks.Equal(5, aegisWorking[0].Tp, "holy_aegis deducts 5 TP");

        // riposte / flawless_riposte / shadow_step grant self-guard after damage.
        (string AbilityId, string ClassId, int Level, int Cost, int ExpectedDamage)[] selfGuardAbilities =
        [
            ("riposte", "fencer", 5, 4, 26),
            ("flawless_riposte", "duelist_sovereign", 12, 7, 28),
            ("shadow_step", "shadowmaster", 13, 5, 22),
        ];
        foreach ((string abilityId, string classId, int level, int cost, int expectedDamage) in selfGuardAbilities)
        {
            Combatant actor = MakeAbilityCombatant("p_s", "Actor", true, classId: classId, level: level,
                agi: 20, hp: 100, tp: 20, maxTp: 100, atk: 20, hit: 100, crt: 0);
            Combatant target = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000, def: 0);
            bool found = false;
            for (long seed = 1; seed <= 50 && !found; seed++)
            {
                List<Combatant> working = [actor, target];
                bool[] guarding = [false, false];
                List<ActiveStatus>[] statuses = [new(), new()];
                List<BattleLogEntry> log = [];
                InvokeResolveAbility(new SeededRng(seed), working, guarding, statuses, log, 1, 0, 1,
                    new BattleAction(BattleActionKind.Skill, "e1", abilityId));
                BattleLogEntry entry = log[0];
                if (!entry.Detail.Contains(" damage", StringComparison.Ordinal)
                    || entry.Detail.Contains("MISS", StringComparison.Ordinal))
                {
                    continue;
                }

                found = true;
                Checks.Equal(expectedDamage, DamageOf(entry), $"{abilityId} lands its expected raw damage");
                Checks.True(guarding[0], $"{abilityId} grants self-guard after damage");
                Checks.True(!guarding[1], $"{abilityId} does not guard the target");
                Checks.Equal(0, entry.ActorIndex, $"{abilityId} entry actor identity is the actor (slot 0)");
                Checks.Equal("1", string.Join(",", entry.TargetIndexes ?? []),
                    $"{abilityId} entry target identity is the foe (slot 1)");
                // The guarded indication belongs to the ACTOR, not the
                // target: an actor-named parenthetical suffix, with no
                // "guarded" token in the per-target segment before it.
                Checks.True(entry.Detail.EndsWith("(Actor guarded)", StringComparison.Ordinal),
                    $"{abilityId} logs the guard as an actor-side suffix naming the actor: {entry.Detail}");
                int suffixStart = entry.Detail.LastIndexOf(" (", StringComparison.Ordinal);
                Checks.True(suffixStart > 0
                    && !entry.Detail[..suffixStart].Contains("guarded", StringComparison.Ordinal),
                    $"{abilityId} appends no guarded token to the target's damage segment: {entry.Detail}");
                Checks.Equal(20 - cost, working[0].Tp, $"{abilityId} deducts only its TP cost (no Guard gain)");
            }

            Checks.True(found, $"{abilityId} landed within 50 seeds");
        }

        // The self-guard riposte grants still halve the ACTOR's next
        // incoming hit: foe Atk 10 vs actor Def 4 is an even raw 6, so the
        // guarded reply is exactly 3 against the unguarded 6. The guarded
        // run takes its guard from riposte itself (not a preset flag); the
        // baseline uses a fresh attack with the same seed and no guard.
        Combatant halvingActor = MakeAbilityCombatant("p_s", "Actor", true, classId: "fencer", level: 5,
            agi: 20, hp: 100, tp: 20, maxTp: 100, atk: 20, def: 4, hit: 100, crt: 0);
        Combatant halvingFoe = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000,
            atk: 10, def: 0, hit: 100, crt: 0, eva: 0);
        bool halvingFound = false;
        for (long seed = 1; seed <= 50 && !halvingFound; seed++)
        {
            List<Combatant> guardedWorking = [halvingActor, halvingFoe];
            bool[] guardedGuarding = [false, false];
            List<ActiveStatus>[] guardedStatuses = [new(), new()];
            List<BattleLogEntry> riposteLog = [];
            InvokeResolveAbility(new SeededRng(seed), guardedWorking, guardedGuarding, guardedStatuses,
                riposteLog, 1, 0, 1, new BattleAction(BattleActionKind.Skill, "e1", "riposte"));
            if (!guardedGuarding[0] || !riposteLog[0].Detail.Contains(" damage", StringComparison.Ordinal)
                || riposteLog[0].Detail.Contains("MISS", StringComparison.Ordinal))
            {
                continue;
            }

            List<BattleLogEntry> guardedAttackLog = [];
            InvokeResolveAttack(new SeededRng(seed), guardedWorking, guardedGuarding, guardedStatuses,
                guardedAttackLog, 1, 1, 0);
            if (!guardedAttackLog[0].Detail.Contains(" damage", StringComparison.Ordinal)
                || guardedAttackLog[0].Detail.Contains("MISS", StringComparison.Ordinal))
            {
                continue;
            }

            List<Combatant> plainWorking = [halvingActor, halvingFoe];
            List<BattleLogEntry> plainAttackLog = [];
            InvokeResolveAttack(new SeededRng(seed), plainWorking, [false, false], [new(), new()],
                plainAttackLog, 1, 1, 0);
            if (!plainAttackLog[0].Detail.Contains(" damage", StringComparison.Ordinal)
                || plainAttackLog[0].Detail.Contains("MISS", StringComparison.Ordinal))
            {
                continue;
            }

            int guardedDamage = DamageOf(guardedAttackLog[0]);
            int plainDamage = DamageOf(plainAttackLog[0]);
            Checks.Equal(6, plainDamage, "the unguarded foe reply is the even raw hit (10 - 4)");
            Checks.Equal(3, guardedDamage, "riposte's self-guard halves the actor's next incoming hit (6 -> 3)");
            Checks.True(guardedDamage * 2 == plainDamage,
                "the self-guarded hit is exactly half the unguarded hit");
            halvingFound = true;
        }

        Checks.True(halvingFound, "a landed riposte + landed foe reply within 50 seeds");

        // divine_guard heals + guards all living allies.
        Combatant paladin = MakeAbilityCombatant("p_p", "Paladin", true, classId: "paladin", level: 12,
            agi: 20, hp: 50, maxHp: 100, tp: 20, maxTp: 100, mdef: 20);
        Combatant divineOne = allyHurt with { Id = "p_a1", Name = "Ally One", Hp = 60 };
        Combatant divineTwo = allyHurt with { Id = "p_a2", Name = "Ally Two", Hp = 70 };
        List<Combatant> divineWorking = [paladin, divineOne, divineTwo, deadAlly, dummyFoe];
        bool[] divineGuarding = [false, false, false, false, false];
        List<BattleLogEntry> divineLog = [];
        InvokeResolveAbility(new SeededRng(1), divineWorking, divineGuarding, [new(), new(), new(), new(), new()],
            divineLog, 1, 0, 4, new BattleAction(BattleActionKind.Skill, null, "divine_guard"));
        Checks.Equal(60, divineWorking[0].Hp, "divine_guard heals the paladin 50% (50 + 10)");
        Checks.Equal(70, divineWorking[1].Hp, "divine_guard heals Ally One (60 + 10)");
        Checks.Equal(80, divineWorking[2].Hp, "divine_guard heals Ally Two (70 + 10)");
        Checks.Equal(0, divineWorking[3].Hp, "divine_guard never heals the dead ally");
        Checks.True(divineGuarding[0] && divineGuarding[1] && divineGuarding[2],
            "divine_guard guards every living ally");
        Checks.True(!divineGuarding[3] && !divineGuarding[4], "divine_guard never guards the dead ally or enemies");
        Checks.True(divineLog[0].Detail.Contains("Ally One +10 HP guarded", StringComparison.Ordinal)
            && divineLog[0].Detail.Contains("Ally Two +10 HP guarded", StringComparison.Ordinal)
            && !divineLog[0].Detail.Contains("Dead Ally", StringComparison.Ordinal),
            "divine_guard logs heal + guarded for each living ally");
        Checks.Equal(14, divineWorking[0].Tp, "divine_guard deducts 6 TP");

        // hex applies Curse only (no damage).
        Combatant warlock = MakeAbilityCombatant("p_w", "Warlock", true, classId: "warlock", level: 5,
            agi: 20, hp: 100, tp: 20, maxTp: 100, mdef: 10);
        Combatant hexed = MakeAbilityCombatant("e1", "Enemy", false, agi: 1, hp: 100);
        List<Combatant> hexWorking = [warlock, hexed];
        List<ActiveStatus>[] hexStatuses = [new(), new()];
        List<BattleLogEntry> hexLog = [];
        InvokeResolveAbility(new SeededRng(1), hexWorking, [false, false], hexStatuses, hexLog, 1, 0, 1,
            new BattleAction(BattleActionKind.Spell, "e1", "hex"));
        Checks.Equal(100, hexWorking[1].Hp, "hex deals no damage");
        Checks.Equal(1, hexStatuses[1].Count, "hex applies exactly one status");
        Checks.Equal(new ActiveStatus(StatusEffectKind.Curse, 3), hexStatuses[1][0], "hex applies Curse for 3 turns");
        Checks.True(hexLog[0].Detail.Contains("Cursed", StringComparison.Ordinal)
            && !hexLog[0].Detail.Contains(" damage", StringComparison.Ordinal),
            "hex logs Cursed with no damage token");
        Checks.Equal(16, hexWorking[0].Tp, "hex deducts 4 TP");
    }

    /// <summary>
    /// Issue #6 — heal/TP tokens report the ACTUAL capped delta, not the
    /// uncapped amount: mend (MDef 10 → uncapped 10) on an ally at
    /// MaxHp−1 logs "+1 HP" and ends at MaxHp; a full-HP ally still logs
    /// "+0 HP" (zero-delta tokens are kept) with the TP cost still
    /// deducted. Guard's TP regen follows the same rule (MaxTp−1 → "Tp
    /// +1", full TP → "Tp +0", guard still raised).
    /// </summary>
    private static void HealAndGuardLogActualCappedDeltas()
    {
        Combatant caster = MakeAbilityCombatant("p_c", "Caster", true, classId: "acolyte", level: 1,
            agi: 20, hp: 100, tp: 20, maxTp: 100, mdef: 10);
        Combatant dummyFoe = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000);

        Combatant nearlyFull = MakeAbilityCombatant("p_a", "Ally", true, classId: "fighter", level: 1,
            agi: 10, hp: 99, maxHp: 100);
        List<Combatant> nearlyWorking = [caster, nearlyFull, dummyFoe];
        List<BattleLogEntry> nearlyLog = [];
        InvokeResolveAbility(new SeededRng(1), nearlyWorking, [false, false, false],
            [new(), new(), new()], nearlyLog, 1, 0, 2,
            new BattleAction(BattleActionKind.Spell, "p_a", "mend"));
        Checks.Equal(100, nearlyWorking[1].Hp, "mend at MaxHp-1 ends at MaxHp");
        Checks.True(nearlyLog[0].Detail.Contains("+1 HP", StringComparison.Ordinal)
            && !nearlyLog[0].Detail.Contains("+10 HP", StringComparison.Ordinal),
            "mend at MaxHp-1 logs the actual delta (+1 HP), not the uncapped amount");
        Checks.Equal(17, nearlyWorking[0].Tp, "mend at MaxHp-1 still deducts its 3 TP cost");

        Combatant full = MakeAbilityCombatant("p_a", "Ally", true, classId: "fighter", level: 1,
            agi: 10, hp: 100, maxHp: 100);
        List<Combatant> fullWorking = [caster, full, dummyFoe];
        List<BattleLogEntry> fullLog = [];
        InvokeResolveAbility(new SeededRng(1), fullWorking, [false, false, false],
            [new(), new(), new()], fullLog, 1, 0, 2,
            new BattleAction(BattleActionKind.Spell, "p_a", "mend"));
        Checks.Equal(100, fullWorking[1].Hp, "mend on a full-HP ally leaves HP at MaxHp");
        Checks.True(fullLog[0].Detail.Contains("+0 HP", StringComparison.Ordinal),
            "mend on a full-HP ally logs the zero-delta token (+0 HP)");
        Checks.Equal(17, fullWorking[0].Tp, "mend on a full-HP ally still deducts its 3 TP cost");

        Combatant guardNear = MakeAbilityCombatant("p1", "Hero", true, agi: 20, hp: 100, tp: 9, maxTp: 10);
        List<Combatant> guardWorking = [guardNear, dummyFoe];
        bool[] guardGuarding = [false, false];
        List<BattleLogEntry> guardLog = [];
        InvokeResolveGuard(guardWorking, guardGuarding, guardLog, 1, 0);
        Checks.Equal(10, guardWorking[0].Tp, "Guard at MaxTp-1 ends at MaxTp");
        Checks.True(guardGuarding[0], "Guard at MaxTp-1 still raises the guard flag");
        Checks.True(guardLog[0].Detail.EndsWith("Tp +1", StringComparison.Ordinal),
            "Guard at MaxTp-1 logs the actual delta (Tp +1), not the uncapped gain");

        Combatant guardFull = MakeAbilityCombatant("p1", "Hero", true, agi: 20, hp: 100, tp: 10, maxTp: 10);
        List<Combatant> guardFullWorking = [guardFull, dummyFoe];
        bool[] guardFullGuarding = [false, false];
        List<BattleLogEntry> guardFullLog = [];
        InvokeResolveGuard(guardFullWorking, guardFullGuarding, guardFullLog, 1, 0);
        Checks.Equal(10, guardFullWorking[0].Tp, "Guard at full TP leaves TP at MaxTp");
        Checks.True(guardFullGuarding[0], "Guard at full TP still raises the guard flag");
        Checks.True(guardFullLog[0].Detail.EndsWith("Tp +0", StringComparison.Ordinal),
            "Guard at full TP logs the zero-delta token (Tp +0)");
    }

    /// <summary>
    /// Criterion 8 — status vocabulary/scope: exactly {Stun, Freeze, Burn,
    /// Poison, Curse}; durations 1/1/3/4/3; non-stacking max refresh; an
    /// all-Attack battle produces zero statuses; statuses never appear on
    /// Combatant/FinalState or Character saves.
    /// </summary>
    private static void StatusVocabularyDurationsAndNonStacking()
    {
        StatusEffectKind[] kinds = Enum.GetValues<StatusEffectKind>();
        Checks.Equal("Stun,Freeze,Burn,Poison,Curse", string.Join(",", kinds.Select(k => k.ToString())),
            "StatusEffectKind is exactly {Stun, Freeze, Burn, Poison, Curse}");
        Checks.Equal(5, kinds.Length, "five status kinds");
        Checks.Equal(1, StatusEffects.Duration(StatusEffectKind.Stun), "Stun duration 1");
        Checks.Equal(1, StatusEffects.Duration(StatusEffectKind.Freeze), "Freeze duration 1");
        Checks.Equal(3, StatusEffects.Duration(StatusEffectKind.Burn), "Burn duration 3");
        Checks.Equal(4, StatusEffects.Duration(StatusEffectKind.Poison), "Poison duration 4");
        Checks.Equal(3, StatusEffects.Duration(StatusEffectKind.Curse), "Curse duration 3");
        Checks.Equal(1, StatusEffects.StunDuration, "StunDuration constant");
        Checks.Equal(1, StatusEffects.FreezeDuration, "FreezeDuration constant");
        Checks.Equal(3, StatusEffects.BurnDuration, "BurnDuration constant");
        Checks.Equal(4, StatusEffects.PoisonDuration, "PoisonDuration constant");
        Checks.Equal(3, StatusEffects.CurseDuration, "CurseDuration constant");
        Checks.Equal(5, StatusEffects.BurnTickPercent, "BurnTickPercent 5");
        Checks.Equal(4, StatusEffects.PoisonTickPercent, "PoisonTickPercent 4");
        Checks.True(Math.Abs(StatusEffects.CurseStatMultiplier - 0.75) < 1e-12, "CurseStatMultiplier 0.75");
        Checks.Equal(90, StatusEffects.StatusResistCapPercent, "StatusResistCapPercent 90");

        // Non-stacking refresh: remaining = max(current, duration).
        List<ActiveStatus> list = [];
        InvokeApplyStatus(list, StatusEffectKind.Poison, 4);
        Checks.Equal(1, list.Count, "applying a new status adds one entry");
        InvokeApplyStatus(list, StatusEffectKind.Poison, 4);
        Checks.Equal(1, list.Count, "re-applying does not stack");
        Checks.Equal(4, list[0].RemainingTurns, "re-applying at equal duration stays at 4");
        InvokeApplyStatus(list, StatusEffectKind.Poison, 3);
        Checks.Equal(4, list[0].RemainingTurns, "a shorter refresh keeps max(current, duration)");
        list[0] = new ActiveStatus(StatusEffectKind.Poison, 2);
        InvokeApplyStatus(list, StatusEffectKind.Poison, 4);
        Checks.Equal(4, list[0].RemainingTurns, "a longer refresh raises remaining to max(2, 4)");
        InvokeApplyStatus(list, StatusEffectKind.Burn, 3);
        Checks.Equal(2, list.Count, "different status kinds coexist");

        // A pre-existing all-Attack battle produces zero statuses.
        Combatant hero = MakeAbilityCombatant("p1", "Hero", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, atk: 50, hit: 100, crt: 0);
        Combatant foe = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 10, atk: 1, hit: 100);
        BattleRequest request = new(9, [hero], [foe], MaxRounds: 5);
        BattleResult allAttack = CombatEngine.Simulate(request, AttackFirstEnemy);
        Checks.True(allAttack.Log.All(e => e.Action != "Status"), "all-Attack log contains no Status entries");

        // The session exposes no statuses for an all-Attack fight either.
        BattleSession attackSession = new(request);
        while (attackSession.Outcome is null)
        {
            Checks.True(attackSession.AwaitingPlayerInput, "all-Attack session awaits the hero");
            Checks.Equal(0, attackSession.StatusesOf("p1").Count, "all-Attack party member has no statuses");
            Checks.Equal(0, attackSession.StatusesOf("e1").Count, "all-Attack enemy has no statuses");
            attackSession.Submit(new BattleAction(BattleActionKind.Attack, request.Enemies[0].Id));
        }

        Checks.Equal(0, attackSession.StatusesOf("p1").Count, "finished all-Attack party member has no statuses");
        Checks.Equal(0, attackSession.StatusesOf("e1").Count, "finished all-Attack enemy has no statuses");

        // Statuses live nowhere on Combatant/Character and never in serialized state.
        Checks.True(!typeof(Combatant).GetProperties()
            .Any(p => p.Name.Contains("Status", StringComparison.OrdinalIgnoreCase)),
            "Combatant carries no status field");
        Checks.True(!typeof(Character).GetProperties()
            .Any(p => p.Name.Contains("Status", StringComparison.OrdinalIgnoreCase)),
            "Character carries no status field");
        string combatantJson = JsonSerializer.Serialize(Combatant.FromCharacter(MakeTestCharacter()));
        Checks.True(!combatantJson.Contains("status", StringComparison.OrdinalIgnoreCase),
            "serialized Combatant/FinalState carries no status state");
        string characterJson = JsonSerializer.Serialize(MakeTestCharacter());
        Checks.True(!characterJson.Contains("status", StringComparison.OrdinalIgnoreCase),
            "serialized Character carries no status state");
    }

    /// <summary>
    /// Criterion 9 — turn-start/end order and DoT death: guard clears →
    /// Burn tick (5% MaxHp, min 1, duration −1, Status log) → Poison tick
    /// (4% MaxHp, duration −1, Status log) → tick death checks Victory/
    /// Defeat immediately with no action → Freeze/Stun skip → end-of-turn
    /// Curse −1 (acted or skipped). Covers burn/poison log order and
    /// durations; a public poison-tick Victory with no enemy action; a
    /// reflected tick Defeat; Curse's 3-turn duration, ×0.75 rounded
    /// Atk/Def/MDef/heal effects, and expiry restore; and skipped player
    /// actors never invoking partyPolicy.
    /// </summary>
    private static void TurnOrderDotDeathAndCurseExpiry()
    {
        // Burn then Poison tick order, amounts (5% / 4% of 1000 = 50 / 40),
        // duration −1, guard cleared at turn start.
        Combatant grandWarlock = MakeAbilityCombatant("p_w", "Grand Warlock", true, classId: "grand_warlock", level: 14,
            agi: 20, hp: 100, tp: 20, maxTp: 100, mdef: 20, hit: 100, crt: 0, def: 100);
        Combatant dotFoe = MakeAbilityCombatant("e1", "Doomed Foe", false, agi: 1, hp: 1000, maxHp: 1000,
            mdef: 0, def: 0, hit: 100);
        bool appliedBoth = false;
        for (long seed = 1; seed <= 50 && !appliedBoth; seed++)
        {
            List<Combatant> working = [grandWarlock, dotFoe];
            bool[] guarding = [false, true]; // enemy guard set before its turn start
            List<ActiveStatus>[] statuses = [new(), new()];
            List<BattleLogEntry> log = [];
            InvokeResolveAbility(new SeededRng(seed), working, guarding, statuses, log, 1, 0, 1,
                new BattleAction(BattleActionKind.Spell, "e1", "soul_rot"));
            bool hasBurn = statuses[1].Any(s => s.Kind == StatusEffectKind.Burn && s.RemainingTurns == 3);
            bool hasPoison = statuses[1].Any(s => s.Kind == StatusEffectKind.Poison && s.RemainingTurns == 4);
            if (!hasBurn || !hasPoison)
            {
                continue;
            }

            appliedBoth = true;
            Checks.True(log[0].Detail.IndexOf("Burned", StringComparison.Ordinal)
                < log[0].Detail.IndexOf("Poisoned", StringComparison.Ordinal),
                "soul_rot applies Burn then Poison in list order");
            int hpBeforeTick = working[1].Hp;
            string startResult = InvokeResolveTurnStart(working, guarding, statuses, log, 2, 1);
            Checks.Equal("Act", startResult, "the enemy is not skipped by DoTs");
            Checks.True(!guarding[1], "guard clears at the actor's turn start");
            Checks.Equal(hpBeforeTick - 90, working[1].Hp, "Burn 50 then Poison 40 tick in order");
            BattleLogEntry burnEntry = log[^2];
            BattleLogEntry poisonEntry = log[^1];
            Checks.Equal("Status", burnEntry.Action, "Burn tick logs Action Status");
            Checks.Equal("Doomed Foe suffers 50 burn damage", burnEntry.Detail, "Burn tick detail");
            Checks.Equal("Status", poisonEntry.Action, "Poison tick logs Action Status");
            Checks.Equal("Doomed Foe suffers 40 poison damage", poisonEntry.Detail, "Poison tick detail");
            Checks.True(statuses[1].Any(s => s.Kind == StatusEffectKind.Burn && s.RemainingTurns == 2),
                "Burn duration −1 (3 → 2)");
            Checks.True(statuses[1].Any(s => s.Kind == StatusEffectKind.Poison && s.RemainingTurns == 3),
                "Poison duration −1 (4 → 3)");
            InvokeResolveTurnEnd(working, statuses, 1);
            Checks.True(statuses[1].Any(s => s.Kind == StatusEffectKind.Burn && s.RemainingTurns == 2),
                "end of turn does not decrement Burn again");
        }

        Checks.True(appliedBoth, "soul_rot applied Burn and Poison within 50 seeds");
        Checks.Equal(1, StatusEffects.TickDamage(10, StatusEffectKind.Burn), "Burn tick min 1");
        Checks.Equal(1, StatusEffects.TickDamage(10, StatusEffectKind.Poison), "Poison tick min 1");
        Checks.Equal(50, StatusEffects.TickDamage(1000, StatusEffectKind.Burn), "Burn tick 5% of 1000");
        Checks.Equal(40, StatusEffects.TickDamage(1000, StatusEffectKind.Poison), "Poison tick 4% of 1000");
        Checks.Equal(2, StatusEffects.TickDamage(30, StatusEffectKind.Burn), "Burn tick rounds 1.5 away from zero → 2");

        // DoT tick death checks Victory immediately and logs no action (public).
        // The slower enemy is poisoned in round 1 before its turn starts, so
        // its own turn-start Poison tick kills it that same round.
        Combatant poisonRogue = MakeAbilityCombatant("p_r", "Rogue", true, classId: "rogue", level: 1,
            agi: 20, hp: 100, maxHp: 100, tp: 20, maxTp: 100, atk: 1, def: 100, hit: 100, crt: 0);
        Combatant dyingFoe = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 2, maxHp: 100,
            def: 100, atk: 1, hit: 100);
        BattleResult dotVictory = Probe(
            seed => CombatEngine.Simulate(
                new BattleRequest(seed, [poisonRogue], [dyingFoe], MaxRounds: 4),
                _ => new BattleAction(BattleActionKind.Skill, "e1", "cheap_shot")),
            r => r.Outcome == BattleOutcome.Victory && r.Rounds == 1
                && r.Log.Any(e => e.Action == "Skill" && e.Detail.Contains("Poisoned", StringComparison.Ordinal))
                && r.Log.Any(e => e.Action == "Status"
                    && e.Detail == "Foe suffers 4 poison damage"),
            "a poison-tick victory within 50 seeds");
        Checks.Equal(BattleOutcome.Victory, dotVictory.Outcome, "poison tick death yields Victory immediately");
        Checks.Equal(1, dotVictory.Rounds, "Victory fires on the enemy's turn-start tick in round 1");
        Checks.Equal(2, dotVictory.Log.Count, "only the Skill and the poison tick logged — no enemy action");
        Checks.Equal("Status", dotVictory.Log[1].Action, "the tick logs Action Status");
        Checks.Equal("Foe suffers 4 poison damage", dotVictory.Log[1].Detail, "poison tick detail");
        Checks.True(!dotVictory.Log.Any(e => e.Action == "Attack" && e.ActorName == "Foe"),
            "the dead actor logs no action");

        // DoT tick Defeat check via the shared turn-start/end-condition helpers.
        Combatant doomedAlly = MakeAbilityCombatant("p1", "Doomed Ally", true, classId: "fighter", level: 1,
            agi: 10, hp: 1, maxHp: 100);
        Combatant sturdyEnemy = MakeAbilityCombatant("e1", "Enemy", false, agi: 5, hp: 100);
        List<Combatant> soloWorking = [doomedAlly, sturdyEnemy];
        bool[] soloGuarding = [false, false];
        List<ActiveStatus>[] soloStatuses = [new() { new ActiveStatus(StatusEffectKind.Poison, 4) }, new()];
        List<BattleLogEntry> soloLog = [];
        string died = InvokeResolveTurnStart(soloWorking, soloGuarding, soloStatuses, soloLog, 1, 0);
        Checks.Equal("Died", died, "Poison tick returns Died when it kills the actor");
        Checks.Equal(0, soloStatuses[0].Count, "a dead combatant's statuses are cleared");
        Checks.Equal(BattleOutcome.Defeat,
            InvokeEndCondition(soloWorking, partyCount: 1, enemyCount: 1, fled: false),
            "last party member dead → Defeat checked immediately");

        // Curse: rounded-away ×0.75 on effAtk/effDef/effMDef/heal; 3 turns; expiry restores.
        Checks.Equal(13, StatusEffects.CurseModifier(17), "Curse 17 × 0.75 = 12.75 → 13 (away from zero)");
        Checks.Equal(15, StatusEffects.CurseModifier(20), "Curse 20 × 0.75 = 15");
        Checks.Equal(8, StatusEffects.CurseModifier(10), "Curse 10 × 0.75 = 7.5 → 8 (away from zero)");
        Checks.Equal(0, StatusEffects.CurseModifier(0), "Curse 0 stays 0");

        Combatant hexer = MakeAbilityCombatant("p_hex", "Hexer", true, classId: "warlock", level: 5,
            agi: 20, hp: 100, maxHp: 100, tp: 100, maxTp: 100, atk: 20, def: 5, mdef: 20, hit: 100, crt: 0);
        Combatant cursedFoe = MakeAbilityCombatant("e1", "Cursed Foe", false, agi: 1, hp: 1000,
            atk: 17, def: 20, mdef: 20, hit: 100, crt: 0);

        // Atk: enemy attack raw 13 (17×0.75) − 5 = 8 vs uncursed 17 − 5 = 12.
        BattleLogEntry EnemyAttackLog(bool cursed)
        {
            return Probe(
                seed =>
                {
                    List<Combatant> working = [hexer, cursedFoe];
                    bool[] guarding = [false, false];
                    List<ActiveStatus>[] statuses =
                    [
                        new(),
                        cursed ? [new ActiveStatus(StatusEffectKind.Curse, 3)] : new(),
                    ];
                    List<BattleLogEntry> log = [];
                    InvokeResolveAttack(new SeededRng(seed), working, guarding, statuses, log, 1, 1, 0);
                    return log[0];
                },
                entry => entry.Detail.Contains(" damage", StringComparison.Ordinal)
                    && !entry.Detail.Contains("MISS", StringComparison.Ordinal),
                "an enemy attack landing");
        }

        Checks.Equal(8, DamageOf(EnemyAttackLog(true)), "Curse reduces enemy effAtk to 13 → 13 − 5 = 8");
        Checks.Equal(12, DamageOf(EnemyAttackLog(false)), "uncursed enemy attack is 17 − 5 = 12");

        // Def/MDef cursed target: reflect a player skill/arcane spell directly.
        Combatant cursedTargetWithStatus = cursedFoe;
        Combatant slashHero = MakeAbilityCombatant("p_f", "Fighter", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 100, maxTp: 100, atk: 20, hit: 100, crt: 0);
        Combatant boltMage = MakeAbilityCombatant("p_m", "Mage", true, classId: "mage", level: 1,
            agi: 20, hp: 100, tp: 100, maxTp: 100, mdef: 20, hit: 100, crt: 0);

        BattleLogEntry AbilityLogAgainstCursed(Combatant actor, BattleActionKind kind, string abilityId, bool cursed)
        {
            return Probe(
                seed =>
                {
                    List<Combatant> working = [actor, cursedTargetWithStatus];
                    bool[] guarding = [false, false];
                    List<ActiveStatus>[] statuses =
                    [
                        new(),
                        cursed ? [new ActiveStatus(StatusEffectKind.Curse, 3)] : new(),
                    ];
                    List<BattleLogEntry> log = [];
                    InvokeResolveAbility(new SeededRng(seed), working, guarding, statuses, log, 1, 0, 1,
                        new BattleAction(kind, "e1", abilityId));
                    return log[0];
                },
                entry => entry.Detail.Contains(" damage", StringComparison.Ordinal)
                    && !entry.Detail.Contains("MISS", StringComparison.Ordinal),
                "an ability landing against the cursed target");
        }

        Checks.Equal(15, DamageOf(AbilityLogAgainstCursed(slashHero, BattleActionKind.Skill, "power_slash", true)),
            "Curse reduces effDef 20 → 15: power_slash 30 − 15 = 15");
        Checks.Equal(10, DamageOf(AbilityLogAgainstCursed(slashHero, BattleActionKind.Skill, "power_slash", false)),
            "uncursed power_slash 30 − 20 = 10");
        Checks.Equal(7, DamageOf(AbilityLogAgainstCursed(boltMage, BattleActionKind.Spell, "arcane_bolt", true)),
            "Curse reduces effMDef 20 → 15: arcane_bolt round(22 − 15) = 7");
        Checks.Equal(2, DamageOf(AbilityLogAgainstCursed(boltMage, BattleActionKind.Spell, "arcane_bolt", false)),
            "uncursed arcane_bolt round(22 − 20) = 2");

        // Heal uses cursed effMDef (20 → 15).
        Combatant healCaster = MakeAbilityCombatant("p_h", "Healer", true, classId: "acolyte", level: 1,
            agi: 20, hp: 100, tp: 100, maxTp: 100, mdef: 20);
        Combatant healTarget = MakeAbilityCombatant("p_a", "Ally", true, classId: "fighter", level: 1,
            agi: 10, hp: 50, maxHp: 100);
        Combatant healFoe = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000);
        int HealedBy(bool cursedCaster)
        {
            List<Combatant> working = [healCaster, healTarget, healFoe];
            List<ActiveStatus>[] statuses =
            [
                cursedCaster ? [new ActiveStatus(StatusEffectKind.Curse, 3)] : new(),
                new(),
                new(),
            ];
            InvokeResolveAbility(new SeededRng(1), working, [false, false, false], statuses, [], 1, 0, 2,
                new BattleAction(BattleActionKind.Spell, "p_a", "mend"));
            return working[1].Hp - 50;
        }

        Checks.Equal(15, HealedBy(true), "Curse reduces caster effMDef 20 → 15 in mend");
        Checks.Equal(20, HealedBy(false), "uncursed mend heals 20");

        // Curse applied with 3 turns affects exactly 3 of the target's turns, then expires.
        List<Combatant> curseWorking = [hexer, cursedFoe];
        bool[] curseGuarding = [false, false];
        List<ActiveStatus>[] curseStatuses = [new(), new()];
        List<BattleLogEntry> curseLog = [];
        InvokeResolveAbility(new SeededRng(1), curseWorking, curseGuarding, curseStatuses, curseLog, 1, 0, 1,
            new BattleAction(BattleActionKind.Spell, "e1", "hex"));
        Checks.Equal(1, curseStatuses[1].Count, "hex applied Curse");
        Checks.Equal(3, curseStatuses[1][0].RemainingTurns, "Curse starts at 3 turns");
        int[] expectedRemaining = [2, 1, 0];
        for (int turn = 1; turn <= 3; turn++)
        {
            string turnStart = InvokeResolveTurnStart(curseWorking, curseGuarding, curseStatuses, curseLog, turn, 1);
            Checks.Equal("Act", turnStart, $"turn {turn}: cursed actor still acts");
            Checks.Equal(1, curseStatuses[1].Count(s => s.Kind == StatusEffectKind.Curse),
                $"turn {turn}: Curse active during the turn");
            InvokeResolveTurnEnd(curseWorking, curseStatuses, 1);
            int remaining = curseStatuses[1].Where(s => s.Kind == StatusEffectKind.Curse)
                .Select(s => s.RemainingTurns).DefaultIfEmpty(0).First();
            Checks.Equal(expectedRemaining[turn - 1], remaining, $"turn {turn}: end-of-turn Curse remaining");
        }

        Checks.Equal(0, curseStatuses[1].Count, "Curse expired after exactly 3 afflicted turns");
        string fourthStart = InvokeResolveTurnStart(curseWorking, curseGuarding, curseStatuses, curseLog, 4, 1);
        Checks.Equal("Act", fourthStart, "turn 4: actor acts uncursed");
        InvokeResolveTurnEnd(curseWorking, curseStatuses, 1);
        Checks.Equal(0, curseStatuses[1].Count, "statuses stay empty after expiry");

        // Skipped player actors never invoke partyPolicy (public Simulate with a
        // player-flagged stun target in the enemy region, since M5 abilities
        // only status enemies; the stun lands before its turn in round 1).
        Combatant dummy = MakeAbilityCombatant("dummy", "Dummy", false, agi: 1, hp: 1000, atk: 1, def: 100, hit: 100);
        Combatant stunCaster = MakeAbilityCombatant("p_caster", "Stun Caster", true, classId: "runemaster", level: 5,
            agi: 20, hp: 100, def: 100, tp: 20, maxTp: 100, mdef: 20, hit: 100, crt: 0);
        Combatant stunTarget = MakeAbilityCombatant("p_target", "Stun Target", true, classId: "fighter", level: 1,
            agi: 10, hp: 1000, def: 100, tp: 20, maxTp: 100, atk: 1, hit: 100);
        bool sawSkippedPlayer = false;
        for (long seed = 1; seed <= 50 && !sawSkippedPlayer; seed++)
        {
            List<(string Id, int Round)> calls = [];
            BattleResult skipped = CombatEngine.Simulate(
                new BattleRequest(seed, [dummy], [stunCaster, stunTarget], MaxRounds: 2),
                ctx =>
                {
                    calls.Add((ctx.Actor.Id, ctx.Round));
                    return ctx.Actor.Id == "p_caster" && ctx.Round == 1
                        ? new BattleAction(BattleActionKind.Spell, "p_target", "rune_seal")
                        : new BattleAction(BattleActionKind.Guard, null);
                });
            BattleLogEntry? stunEntry = skipped.Log.FirstOrDefault(e =>
                e.Round == 1 && e.Action == "Status"
                && e.Detail.Contains("Stun Target is stunned and loses the turn", StringComparison.Ordinal));
            if (stunEntry is null)
            {
                continue;
            }

            sawSkippedPlayer = true;
            Checks.True(!calls.Any(c => c.Id == "p_target" && c.Round == 1),
                "a stunned player actor never invokes partyPolicy on the skipped turn");
            Checks.True(calls.Any(c => c.Id == "p_target" && c.Round == 2),
                "the stun expires after one skipped turn — the actor is consulted next round");
            Checks.True(calls.Any(c => c.Id == "p_caster" && c.Round == 1),
                "the caster was consulted on round 1");
            Checks.True(skipped.Log.Any(e => e.Round == 1 && e.Action == "Status"
                && e.ActorName == "Stun Target"), "the skip logs a Status entry");
        }

        Checks.True(sawSkippedPlayer, "rune_seal stunned a player actor within 50 seeds");
    }

    /// <summary>
    /// Issue #5 — a Burn tick that kills must stop turn-start resolution:
    /// Poison (and Freeze/Stun) must not tick on a corpse, so the actor
    /// takes Burn-only damage and returns Died. Burn not killing still
    /// lets Poison tick (both durations decrement), a Poison tick after a
    /// surviving Burn can still kill, and a Poison-only death still works.
    /// MaxHp 100 throughout: Burn = 5, Poison = 4.
    /// </summary>
    private static void BurnDeathSkipsPoisonTick()
    {
        // (a) HP 4 <= Burn 5, with Poison and Freeze also active: Burn only.
        Combatant burnDoomed = MakeAbilityCombatant("p1", "Burn Doomed", true, classId: "fighter", level: 1,
            agi: 10, hp: 4, maxHp: 100);
        List<Combatant> burnWorking = [burnDoomed];
        bool[] burnGuarding = [true];
        List<ActiveStatus>[] burnStatuses =
        [
            [
                new ActiveStatus(StatusEffectKind.Burn, 3),
                new ActiveStatus(StatusEffectKind.Poison, 4),
                new ActiveStatus(StatusEffectKind.Freeze, 1),
            ],
        ];
        List<BattleLogEntry> burnLog = [];
        string burnResult = InvokeResolveTurnStart(burnWorking, burnGuarding, burnStatuses, burnLog, 1, 0);
        Checks.Equal("Died", burnResult, "Burn killing the actor returns Died, not Skipped");
        Checks.Equal(-1, burnWorking[0].Hp, "Burn-only damage: 4 - 5 = -1, no Poison overshoot to -5");
        Checks.Equal(1, burnLog.Count, "only the Burn tick is logged on a Burn death");
        Checks.Equal("Burn Doomed suffers 5 burn damage", burnLog[0].Detail, "Burn tick detail");
        Checks.True(burnLog[0].ActorIndex == 0 && burnLog[0].TargetIndexes?.SequenceEqual([0]) == true,
            "Burn death tick keeps ActorIndex/TargetIndexes identity");
        Checks.True(!burnLog.Any(e => e.Detail.Contains("poison damage", StringComparison.Ordinal)),
            "no Poison tick after a Burn death");
        Checks.True(!burnLog.Any(e => e.Detail.Contains("frozen", StringComparison.Ordinal)),
            "no Freeze skip after a Burn death");
        Checks.Equal(0, burnStatuses[0].Count, "a Burn death clears the actor's statuses");
        Checks.True(!burnGuarding[0], "guard still clears at turn start on a Burn death");

        // (b) HP 100 > Burn 5: both ticks land and both durations decrement.
        Combatant bothTicked = MakeAbilityCombatant("p1", "Both Ticked", true, classId: "fighter", level: 1,
            agi: 10, hp: 100, maxHp: 100);
        List<Combatant> bothWorking = [bothTicked];
        List<ActiveStatus>[] bothStatuses =
        [
            [new ActiveStatus(StatusEffectKind.Burn, 3), new ActiveStatus(StatusEffectKind.Poison, 4)],
        ];
        List<BattleLogEntry> bothLog = [];
        string bothResult = InvokeResolveTurnStart(bothWorking, [false], bothStatuses, bothLog, 1, 0);
        Checks.Equal("Act", bothResult, "surviving both DoT ticks acts normally");
        Checks.Equal(91, bothWorking[0].Hp, "Burn 5 + Poison 4 tick when Burn does not kill");
        Checks.Equal(2, bothLog.Count, "both DoT ticks are logged when Burn does not kill");
        Checks.Equal("Both Ticked suffers 5 burn damage", bothLog[0].Detail, "Burn ticks first");
        Checks.Equal("Both Ticked suffers 4 poison damage", bothLog[1].Detail, "Poison ticks second");
        Checks.True(bothStatuses[0].Any(s => s.Kind == StatusEffectKind.Burn && s.RemainingTurns == 2),
            "Burn duration decrements when its tick lands (3 -> 2)");
        Checks.True(bothStatuses[0].Any(s => s.Kind == StatusEffectKind.Poison && s.RemainingTurns == 3),
            "Poison duration decrements when its tick lands (4 -> 3)");

        // (c) Poison-only death still works.
        Combatant poisonDoomed = MakeAbilityCombatant("p1", "Poison Doomed", true, classId: "fighter", level: 1,
            agi: 10, hp: 3, maxHp: 100);
        List<Combatant> poisonWorking = [poisonDoomed];
        List<ActiveStatus>[] poisonStatuses = [[new ActiveStatus(StatusEffectKind.Poison, 4)]];
        List<BattleLogEntry> poisonLog = [];
        string poisonResult = InvokeResolveTurnStart(poisonWorking, [false], poisonStatuses, poisonLog, 1, 0);
        Checks.Equal("Died", poisonResult, "Poison-only tick death returns Died");
        Checks.Equal(-1, poisonWorking[0].Hp, "Poison-only damage: 3 - 4 = -1");
        Checks.Equal(1, poisonLog.Count, "only the Poison tick is logged");
        Checks.Equal("Poison Doomed suffers 4 poison damage", poisonLog[0].Detail, "Poison tick detail");
        Checks.Equal(0, poisonStatuses[0].Count, "a Poison death clears the actor's statuses");

        // (d) Burn survives, Poison kills: both ticks land, then Died.
        Combatant poisonFinisher = MakeAbilityCombatant("p1", "Poison Finisher", true, classId: "fighter", level: 1,
            agi: 10, hp: 8, maxHp: 100);
        List<Combatant> finisherWorking = [poisonFinisher];
        List<ActiveStatus>[] finisherStatuses =
        [
            [new ActiveStatus(StatusEffectKind.Burn, 3), new ActiveStatus(StatusEffectKind.Poison, 4)],
        ];
        List<BattleLogEntry> finisherLog = [];
        string finisherResult = InvokeResolveTurnStart(finisherWorking, [false], finisherStatuses, finisherLog, 1, 0);
        Checks.Equal("Died", finisherResult, "Poison killing after a surviving Burn returns Died");
        Checks.Equal(-1, finisherWorking[0].Hp, "both ticks land: 8 - 5 - 4 = -1");
        Checks.Equal(2, finisherLog.Count, "both ticks are logged when Poison is the killing tick");
        Checks.Equal(0, finisherStatuses[0].Count, "a Poison death after Burn clears the actor's statuses");
    }

    /// <summary>
    /// Criterion 10 — Freeze/Stun: Freeze zeros Eva in hit rolls while Stun
    /// has no Eva effect (deterministically across 100 seeds: Stun hit rate
    /// equals no-status, Freeze includes every no-status hit and more); both
    /// lose one action, clear guard and tick DoTs on the skipped turn;
    /// Freeze is checked before Stun.
    /// </summary>
    private static void FreezeAndStunSemantics()
    {
        Combatant attacker = MakeAbilityCombatant("p1", "Attacker", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, atk: 10, hit: 50, crt: 0);
        Combatant evasive = MakeAbilityCombatant("e1", "Evasive", false, agi: 1, hp: 1000, eva: 50, def: 0, hit: 100);

        bool HitWith(IReadOnlyList<ActiveStatus> targetStatuses, long seed)
        {
            List<Combatant> working = [attacker, evasive];
            bool[] guarding = [false, false];
            List<ActiveStatus>[] statuses = [new(), [.. targetStatuses]];
            List<BattleLogEntry> log = [];
            InvokeResolveAttack(new SeededRng(seed), working, guarding, statuses, log, 1, 0, 1);
            return log[0].Detail.Contains(" damage", StringComparison.Ordinal)
                && !log[0].Detail.Contains("MISS", StringComparison.Ordinal);
        }

        int noneHits = 0;
        int stunHits = 0;
        int freezeHits = 0;
        for (long seed = 1; seed <= 100; seed++)
        {
            bool none = HitWith([], seed);
            bool stunned = HitWith([new ActiveStatus(StatusEffectKind.Stun, 1)], seed);
            bool frozen = HitWith([new ActiveStatus(StatusEffectKind.Freeze, 1)], seed);
            Checks.Equal(none, stunned, $"seed {seed}: Stun leaves Eva unchanged (hit chance 50/100)");
            Checks.True(frozen || !none, $"seed {seed}: Freeze's 95% hit chance includes every 50% hit");
            if (none) noneHits++;
            if (stunned) stunHits++;
            if (frozen) freezeHits++;
        }

        Checks.Equal(noneHits, stunHits, "Stun has no Eva effect");
        Checks.True(freezeHits > stunHits, $"Freeze zeros Eva ({freezeHits} hits vs {stunHits} without Freeze)");
        Checks.True(freezeHits >= 85, $"Freeze hit rate near the 95% clamp ({freezeHits}/100)");

        // Freeze + Stun + Burn + Poison: guard clears, DoTs tick Burn then
        // Poison, Freeze is checked first and skips, Stun stays untouched
        // until the next turn.
        Combatant skipTarget = MakeAbilityCombatant("p1", "Frozen One", true, classId: "fighter", level: 1,
            agi: 10, hp: 100, maxHp: 100);
        List<Combatant> frozenWorking = [skipTarget];
        bool[] frozenGuarding = [true];
        List<ActiveStatus>[] frozenStatuses =
        [
            [
                new ActiveStatus(StatusEffectKind.Stun, 1),
                new ActiveStatus(StatusEffectKind.Freeze, 1),
                new ActiveStatus(StatusEffectKind.Burn, 3),
                new ActiveStatus(StatusEffectKind.Poison, 4),
            ],
        ];
        List<BattleLogEntry> frozenLog = [];
        string frozenResult = InvokeResolveTurnStart(frozenWorking, frozenGuarding, frozenStatuses, frozenLog, 1, 0);
        Checks.Equal("Skipped", frozenResult, "Freeze skips the turn");
        Checks.True(!frozenGuarding[0], "guard clears even when the turn is skipped");
        Checks.Equal(91, frozenWorking[0].Hp, "Burn 5 + Poison 4 tick on the skipped turn");
        Checks.Equal(3, frozenLog.Count, "Burn tick + Poison tick + Freeze skip log entries");
        Checks.True(frozenLog[0].Detail.Contains("suffers 5 burn damage", StringComparison.Ordinal),
            "Burn ticks before the skip");
        Checks.True(frozenLog[1].Detail.Contains("suffers 4 poison damage", StringComparison.Ordinal),
            "Poison ticks before the skip");
        Checks.Equal("Frozen One is frozen and loses the turn", frozenLog[2].Detail, "Freeze skip log");
        Checks.True(frozenLog[2].Action == "Status", "skip log Action is Status");
        InvokeResolveTurnEnd(frozenWorking, frozenStatuses, 0);
        Checks.True(frozenStatuses[0].Any(s => s.Kind == StatusEffectKind.Stun && s.RemainingTurns == 1),
            "Freeze checked before Stun: Stun is not decremented on the frozen turn");
        Checks.True(!frozenStatuses[0].Any(s => s.Kind == StatusEffectKind.Freeze),
            "Freeze expires at end of its skipped turn");
        Checks.True(frozenStatuses[0].Any(s => s.Kind == StatusEffectKind.Burn && s.RemainingTurns == 2),
            "Burn duration decremented by its tick");
        Checks.True(frozenStatuses[0].Any(s => s.Kind == StatusEffectKind.Poison && s.RemainingTurns == 3),
            "Poison duration decremented by its tick");

        // Stun alone: guard clears, DoT ticks, Stun skips and expires at end of turn.
        Combatant stunnedOne = MakeAbilityCombatant("p1", "Stunned One", true, classId: "fighter", level: 1,
            agi: 10, hp: 100, maxHp: 100);
        List<Combatant> stunnedWorking = [stunnedOne];
        bool[] stunnedGuarding = [true];
        List<ActiveStatus>[] stunnedStatuses =
        [
            [new ActiveStatus(StatusEffectKind.Stun, 1), new ActiveStatus(StatusEffectKind.Burn, 3)],
        ];
        List<BattleLogEntry> stunnedLog = [];
        string stunnedResult = InvokeResolveTurnStart(stunnedWorking, stunnedGuarding, stunnedStatuses, stunnedLog, 1, 0);
        Checks.Equal("Skipped", stunnedResult, "Stun skips the turn");
        Checks.True(!stunnedGuarding[0], "Stun skipped turn clears guard too");
        Checks.Equal(95, stunnedWorking[0].Hp, "Burn ticks on the stunned turn");
        Checks.True(stunnedLog[^1].Detail.Contains("is stunned and loses the turn", StringComparison.Ordinal),
            "Stun skip log matches the documented text");
        InvokeResolveTurnEnd(stunnedWorking, stunnedStatuses, 0);
        Checks.True(!stunnedStatuses[0].Any(s => s.Kind == StatusEffectKind.Stun),
            "Stun expires after its one skipped turn");
        Checks.True(stunnedStatuses[0].Any(s => s.Kind == StatusEffectKind.Burn && s.RemainingTurns == 2),
            "Burn persists after the skipped turn");
    }

    /// <summary>
    /// Criterion 11 — application chance/resistance + logs: chance = base ×
    /// (1 − clamp(resist, 0, 90)/100); axis mapping Volt/Ice/Fire/none/Dark;
    /// rng.Chance is consumed for every (target, status) pair even at 0 or
    /// 1; 100% base at 0 resist always applies; 90 resist caps at 10% of
    /// base; logs carry the five status names or "resisted".
    /// </summary>
    private static void StatusApplicationChanceResistanceAndLogs()
    {
        Checks.True(Approx(StatusEffects.ApplicationChance(0.6, 0), 0.6), "ApplicationChance base at 0 resist");
        Checks.True(Approx(StatusEffects.ApplicationChance(0.6, 50), 0.3), "ApplicationChance halves at 50 resist");
        Checks.True(Approx(StatusEffects.ApplicationChance(0.6, 90), 0.06), "ApplicationChance 90 resist → 10% of base");
        Checks.True(Approx(StatusEffects.ApplicationChance(0.6, 200), 0.06), "ApplicationChance caps resist at 90");
        Checks.True(Approx(StatusEffects.ApplicationChance(0.6, -30), 0.6), "ApplicationChance clamps negative resist to 0");
        Checks.True(Approx(StatusEffects.ApplicationChance(1.0, 90), 0.1), "100% base at 90 resist → 10%");
        Checks.True(Approx(StatusEffects.ApplicationChance(0.5, 90), 0.05), "50% base at 90 resist → 5%");
        Checks.True(Approx(StatusEffects.ApplicationChance(2.0, 0), 1.0), "ApplicationChance clamps above 1");
        Checks.True(Approx(StatusEffects.ApplicationChance(-1.0, 0), 0.0), "ApplicationChance clamps below 0");

        CharacterResistances axes = new(Slash: 0, Blunt: 0, Pierce: 0,
            Fire: 33, Ice: 22, Volt: 11, Holy: 55, Dark: 44);
        Checks.Equal(11, StatusEffects.ResistAxis(StatusEffectKind.Stun, axes), "Stun resist axis = Volt");
        Checks.Equal(22, StatusEffects.ResistAxis(StatusEffectKind.Freeze, axes), "Freeze resist axis = Ice");
        Checks.Equal(33, StatusEffects.ResistAxis(StatusEffectKind.Burn, axes), "Burn resist axis = Fire");
        Checks.Equal(0, StatusEffects.ResistAxis(StatusEffectKind.Poison, axes), "Poison has no resist axis");
        Checks.Equal(44, StatusEffects.ResistAxis(StatusEffectKind.Curse, axes), "Curse resist axis = Dark");

        // 100% base at 0 resist always applies AND consumes one rng.Chance draw.
        Combatant warlock = MakeAbilityCombatant("p_w", "Warlock", true, classId: "warlock", level: 5,
            agi: 20, hp: 100, tp: 100, maxTp: 100, mdef: 10);
        Combatant hexTarget = MakeAbilityCombatant("e1", "Enemy", false, agi: 1, hp: 1000);
        SeededRng guaranteedRng = new(123);
        List<Combatant> guaranteeWorking = [warlock, hexTarget];
        List<ActiveStatus>[] guaranteeStatuses = [new(), new()];
        List<BattleLogEntry> guaranteeLog = [];
        InvokeResolveAbility(guaranteedRng, guaranteeWorking, [false, false], guaranteeStatuses, guaranteeLog,
            1, 0, 1, new BattleAction(BattleActionKind.Spell, "e1", "hex"));
        Checks.Equal(1, guaranteeStatuses[1].Count(s => s.Kind == StatusEffectKind.Curse),
            "100% base at 0 Dark always applies");
        Checks.True(guaranteeLog[0].Detail.Contains("Cursed", StringComparison.Ordinal),
            "a successful application logs Cursed");
        Checks.Equal(NextAfterDraws(123, 1), guaranteedRng.NextDouble(),
            "the status rng.Chance draw is consumed even at chance 1");

        // 0% base: draw still consumed, status not applied, log says resisted.
        List<string> zeroTokens = [];
        List<ActiveStatus>[] zeroStatuses = [new()];
        AbilityDef zeroAbility = new("zero_ability", "Zero Ability", AbilityKind.Spell, 1, 0,
            AbilityTarget.Enemy, AbilityEffect.Support, 0, null,
            Statuses: [new StatusApplication(StatusEffectKind.Poison, 0.0)]);
        SeededRng zeroRng = new(123);
        InvokeApplyAbilityStatuses(zeroRng, [hexTarget], zeroStatuses, 0, zeroAbility, zeroTokens);
        Checks.Equal(1, zeroTokens.Count, "one token per status pair");
        Checks.Equal("resisted", zeroTokens[0], "0% base logs resisted");
        Checks.Equal(0, zeroStatuses[0].Count, "0% base applies nothing");
        Checks.Equal(NextAfterDraws(123, 1), zeroRng.NextDouble(),
            "the status rng.Chance draw is consumed even at chance 0");

        // Two statuses in list order: two draws, token names in order.
        List<string> multiTokens = [];
        List<ActiveStatus>[] multiStatuses = [new()];
        AbilityDef multiAbility = new("multi_ability", "Multi Ability", AbilityKind.Spell, 1, 0,
            AbilityTarget.Enemy, AbilityEffect.Support, 0, null,
            Statuses:
            [
                new StatusApplication(StatusEffectKind.Burn, 1.0),
                new StatusApplication(StatusEffectKind.Freeze, 1.0),
                new StatusApplication(StatusEffectKind.Poison, 1.0),
            ]);
        SeededRng multiRng = new(321);
        InvokeApplyAbilityStatuses(multiRng, [hexTarget], multiStatuses, 0, multiAbility, multiTokens);
        Checks.Equal("Burned,Frozen,Poisoned", string.Join(",", multiTokens),
            "status tokens follow list order and the five documented display names");
        Checks.Equal(3, multiStatuses[0].Count, "all three statuses applied");
        Checks.Equal(NextAfterDraws(321, 3), multiRng.NextDouble(),
            "one rng.Chance draw per (target, status) pair");

        // 90 Dark resist caps at 10% of base: across 200 seeds both Cursed and
        // resisted logs occur; the applied count stays well below the base rate.
        Combatant darkResistant = hexTarget with { Resistances = MakeResistances(dark: 90) };
        int applied = 0;
        int resisted = 0;
        for (long seed = 1; seed <= 200; seed++)
        {
            List<Combatant> working = [warlock, darkResistant];
            List<ActiveStatus>[] statuses = [new(), new()];
            List<BattleLogEntry> log = [];
            InvokeResolveAbility(new SeededRng(seed), working, [false, false], statuses, log,
                1, 0, 1, new BattleAction(BattleActionKind.Spell, "e1", "hex"));
            if (statuses[1].Any(s => s.Kind == StatusEffectKind.Curse))
            {
                applied++;
                Checks.True(log[0].Detail.Contains("Cursed", StringComparison.Ordinal),
                    $"seed {seed}: applied log carries Cursed");
            }
            else
            {
                resisted++;
                Checks.True(log[0].Detail.Contains("resisted", StringComparison.Ordinal),
                    $"seed {seed}: failed log carries resisted");
            }
        }

        Checks.True(applied >= 1, $"90 resist still allows some applications ({applied}/200)");
        Checks.True(resisted > applied, $"90 resist caps chance at 10% (applied {applied}, resisted {resisted}/200)");
    }

    /// <summary>
    /// Criterion 12 — determinism + fixed draw order: same request +
    /// scripted Skill/Spell policy → byte-identical BattleResult; the fixed
    /// draw order (target re-pick → per target hit → crit on hit → statuses
    /// in list order) is exercised through exact SeededRng stream advances;
    /// MISS consumes no crit/status draw.
    /// </summary>
    private static void AbilityDeterminismAndFixedDrawOrder()
    {
        Combatant fighter = MakeAbilityCombatant("p_f", "Fighter", true, classId: "fighter", level: 3,
            agi: 20, hp: 100, tp: 40, maxTp: 40, atk: 20, hit: 80, eva: 0, crt: 10, def: 5);
        Combatant rogue = MakeAbilityCombatant("p_r", "Rogue", true, classId: "rogue", level: 3,
            agi: 15, hp: 100, tp: 40, maxTp: 40, atk: 15, hit: 80, eva: 0, crt: 10, def: 5);
        Combatant foeOne = MakeAbilityCombatant("e1", "Foe One", false, agi: 12, hp: 100, maxHp: 100,
            atk: 10, def: 3, mdef: 3, hit: 60, eva: 5, crt: 5);
        Combatant foeTwo = MakeAbilityCombatant("e2", "Foe Two", false, agi: 8, hp: 100, maxHp: 100,
            atk: 10, def: 3, mdef: 3, hit: 60, eva: 5, crt: 5);

        BattleAction Script(int round, string actorId) => actorId switch
        {
            "p_f" => new BattleAction(BattleActionKind.Skill, round % 2 == 0 ? "e2" : "e1", "power_slash"),
            _ => new BattleAction(BattleActionKind.Skill, round % 3 == 0 ? "e2" : "e1", "cheap_shot"),
        };

        foreach (long seed in new[] { 3L, 7L })
        {
            BattleRequest request = new(seed, [fighter, rogue], [foeOne, foeTwo], MaxRounds: 10);
            BattleResult first = CombatEngine.Simulate(request, ctx => Script(ctx.Round, ctx.Actor.Id));
            BattleResult second = CombatEngine.Simulate(request, ctx => Script(ctx.Round, ctx.Actor.Id));
            CheckSameResult(first, second, $"seed {seed}: same Skill/Spell policy yields equal results");
            Checks.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(second),
                $"seed {seed}: same Skill/Spell policy yields byte-identical BattleResult");
            Checks.True(first.Log.Any(e => e.Action == "Skill"), $"seed {seed}: the scripted policy used Skills");
        }

        // MISS consumes ONE draw (the hit roll) — no crit or status draw.
        Combatant missRogue = MakeAbilityCombatant("p1", "Rogue", true, classId: "rogue", level: 1,
            agi: 20, hp: 100, tp: 100, maxTp: 100, atk: 10, hit: 50, crt: 0);
        Combatant missFoe = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000, eva: 50);
        bool sawMissDraw = false;
        for (long seed = 1; seed <= 50 && !sawMissDraw; seed++)
        {
            SeededRng rng = new(seed);
            List<Combatant> working = [missRogue, missFoe];
            List<ActiveStatus>[] statuses = [new(), new()];
            List<BattleLogEntry> log = [];
            InvokeResolveAbility(rng, working, [false, false], statuses, log, 1, 0, 1,
                new BattleAction(BattleActionKind.Skill, "e1", "cheap_shot"));
            if (!log[0].Detail.Contains("MISS", StringComparison.Ordinal))
            {
                continue;
            }

            sawMissDraw = true;
            Checks.Equal(0, statuses[1].Count, "a MISS applied no status");
            Checks.Equal(NextAfterDraws(seed, 1), rng.NextDouble(),
                "a MISS consumes exactly the hit-roll draw (no crit/status draw)");
        }

        Checks.True(sawMissDraw, "a cheap_shot MISS occurred within 50 seeds");

        // Hit consumes hit → crit (on hit) → status rolls in order (3 draws).
        bool sawHitDraw = false;
        for (long seed = 1; seed <= 50 && !sawHitDraw; seed++)
        {
            SeededRng rng = new(seed);
            List<Combatant> working = [missRogue with { Hit = 100 }, missFoe with { Eva = 0 }];
            List<ActiveStatus>[] statuses = [new(), new()];
            List<BattleLogEntry> log = [];
            InvokeResolveAbility(rng, working, [false, false], statuses, log, 1, 0, 1,
                new BattleAction(BattleActionKind.Skill, "e1", "cheap_shot"));
            if (log[0].Detail.Contains("MISS", StringComparison.Ordinal))
            {
                continue;
            }

            sawHitDraw = true;
            Checks.True(log[0].Detail.Contains("Poisoned", StringComparison.Ordinal)
                || log[0].Detail.Contains("resisted", StringComparison.Ordinal),
                "a hit logs the status outcome token");
            Checks.Equal(NextAfterDraws(seed, 3), rng.NextDouble(),
                "a hit with one status consumes hit → crit → status draws in order");
        }

        Checks.True(sawHitDraw, "a cheap_shot hit occurred within 50 seeds");

        // Target fallback re-pick draws BEFORE the hit roll (2 draws on a
        // miss, 3 on a hit with Power Slash's hit+crit and no statuses).
        Combatant fallbackFighter = MakeAbilityCombatant("p1", "Fighter", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 100, maxTp: 100, atk: 20, hit: 100, crt: 0);
        Combatant fallbackOne = MakeAbilityCombatant("e1", "Enemy One", false, agi: 3, hp: 1000, eva: 0);
        Combatant fallbackTwo = MakeAbilityCombatant("e2", "Enemy Two", false, agi: 2, hp: 1000, eva: 0);
        bool sawFallbackHit = false;
        for (long seed = 1; seed <= 50 && !sawFallbackHit; seed++)
        {
            SeededRng rng = new(seed);
            List<Combatant> working = [fallbackFighter, fallbackOne, fallbackTwo];
            List<ActiveStatus>[] statuses = [new(), new(), new()];
            List<BattleLogEntry> log = [];
            InvokeResolveAbility(rng, working, [false, false, false], statuses, log, 1, 0, 1,
                new BattleAction(BattleActionKind.Skill, "ghost_target", "power_slash"));
            if (log[0].Detail.Contains("MISS", StringComparison.Ordinal))
            {
                continue;
            }

            sawFallbackHit = true;
            Checks.True(log[0].Detail.Contains("Enemy One", StringComparison.Ordinal)
                || log[0].Detail.Contains("Enemy Two", StringComparison.Ordinal),
                "the re-picked target is a living enemy");
            Checks.Equal(NextAfterDraws(seed, 3), rng.NextDouble(),
                "target fallback draw precedes hit → crit (3 draws)");
        }

        Checks.True(sawFallbackHit, "a fallback-target power_slash hit occurred within 50 seeds");
    }

    // ---- T2.2 acceptance (docs/design/combat.md §11) ----

    /// <summary>
    /// Criterion 2 — DamageModel invariants at the retuned constants:
    /// CritChance(0) == 0; CritChance strictly increases with Crt until the
    /// CritChanceCeil cap; CritChance(500) == CritChanceCeil; ClampChance
    /// stays within [ChanceFloor, ChanceCeil]; the guard invariant
    /// guarded × 2 == unguarded holds on an even scripted hit; MinDamage ≥ 1
    /// floors a fully mitigated hit. (DamageModel is internal, so the
    /// constants/methods are reached by reflection — the suite's existing
    /// Invoke idiom.)
    /// </summary>
    private static void DamageModelInvariantsHold()
    {
        double chanceFloor = DamageModelConst("ChanceFloor");
        double chanceCeil = DamageModelConst("ChanceCeil");
        double critCeil = DamageModelConst("CritChanceCeil");
        int minDamage = (int)DamageModelConst("MinDamage");

        Checks.True(chanceFloor > 0 && chanceFloor < chanceCeil && chanceCeil < 1.0,
            "ChanceFloor < ChanceCeil inside (0, 1)");
        Checks.True(critCeil > 0 && critCeil <= 1.0, "CritChanceCeil lies in (0, 1]");
        Checks.True(minDamage >= 1, "MinDamage ≥ 1");

        // CritChance(0) == 0; strictly increasing with Crt until the cap.
        Checks.Equal(0.0, CallCritChance(0), "CritChance(0) is 0");
        double previous = CallCritChance(0);
        for (int crt = 1; crt <= 500; crt++)
        {
            double current = CallCritChance(crt);
            Checks.True(current >= previous, $"CritChance({crt}) never decreases");
            if (previous < critCeil)
            {
                Checks.True(current > previous,
                    $"CritChance strictly increases at Crt {crt} while below the cap");
            }

            Checks.True(current <= critCeil, $"CritChance({crt}) stays at or below CritChanceCeil");
            previous = current;
        }

        Checks.Equal(critCeil, CallCritChance(500), "CritChance(500) reaches CritChanceCeil");
        double withBonus = CallCritChance(0, 25);
        Checks.True(withBonus > 0 && withBonus <= critCeil,
            "a +25 crit bonus raises the Crt-0 crit chance within the cap");
        Checks.Equal(critCeil, CallCritChance(500, 25), "a bonus never exceeds CritChanceCeil");

        // ClampChance stays within [ChanceFloor, ChanceCeil].
        Checks.Equal(chanceFloor, CallClampChance(-5.0), "ClampChance clamps below to ChanceFloor");
        Checks.Equal(chanceFloor, CallClampChance(0.0), "ClampChance(0) is ChanceFloor");
        Checks.Equal(chanceCeil, CallClampChance(1.0), "ClampChance(1) is ChanceCeil");
        Checks.Equal(chanceCeil, CallClampChance(5.0), "ClampChance clamps above to ChanceCeil");
        double midpoint = (chanceFloor + chanceCeil) / 2.0;
        Checks.Equal(midpoint, CallClampChance(midpoint), "ClampChance leaves an in-range value alone");
        foreach (double raw in new[] { -1.0, 0.0, 0.02, 0.5, 0.99, 1.0, 2.0 })
        {
            double clamped = CallClampChance(raw);
            Checks.True(clamped >= chanceFloor && clamped <= chanceCeil,
                $"ClampChance({raw}) lies in [ChanceFloor, ChanceCeil]");
        }

        // Guard invariant guarded × 2 == unguarded on an even scripted hit.
        Combatant attacker = MakeAbilityCombatant("p1", "Attacker", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 10, maxTp: 100, atk: 20, hit: 100, crt: 0);
        Combatant target = MakeAbilityCombatant("e1", "Target", false, agi: 1, hp: 1000, def: 0, eva: 0);
        BattleLogEntry ProbeHit(bool guarded, string what) => Probe(
            seed =>
            {
                List<Combatant> working = [attacker, target];
                bool[] guarding = [false, guarded];
                List<ActiveStatus>[] statuses = [new(), new()];
                List<BattleLogEntry> log = [];
                InvokeResolveAbility(new SeededRng(seed), working, guarding, statuses, log, 1, 0, 1,
                    new BattleAction(BattleActionKind.Skill, "e1", "power_slash"));
                return log[0];
            },
            entry => entry.Detail.Contains(" damage", StringComparison.Ordinal)
                && !entry.Detail.Contains("MISS", StringComparison.Ordinal),
            what);

        int guardedDamage = DamageOf(ProbeHit(true, "a guarded scripted T2.2 hit"));
        int unguardedDamage = DamageOf(ProbeHit(false, "an unguarded scripted T2.2 hit"));
        Checks.True(unguardedDamage % 2 == 0, "the scripted raw hit is even");
        Checks.Equal(unguardedDamage, guardedDamage * 2,
            "guarded × 2 == unguarded on an even scripted hit");

        // MinDamage floor on a fully mitigated hit.
        Combatant weak = MakeAbilityCombatant("p1", "Weak", true, classId: "fighter", level: 1,
            agi: 20, hp: 100, tp: 10, maxTp: 100, atk: 1, hit: 100, crt: 0);
        Combatant wall = MakeAbilityCombatant("e1", "Wall", false, agi: 1, hp: 1000, def: 100, hit: 100,
            resistances: MakeResistances(slash: 90, blunt: 90, pierce: 90));
        BattleLogEntry floorEntry = Probe(
            seed =>
            {
                List<Combatant> working = [weak, wall];
                bool[] guarding = [false, false];
                List<ActiveStatus>[] statuses = [new(), new()];
                List<BattleLogEntry> log = [];
                InvokeResolveAbility(new SeededRng(seed), working, guarding, statuses, log, 1, 0, 1,
                    new BattleAction(BattleActionKind.Skill, "e1", "power_slash"));
                return log[0];
            },
            entry => entry.Detail.Contains(" damage", StringComparison.Ordinal)
                && !entry.Detail.Contains("MISS", StringComparison.Ordinal),
            "a landed fully mitigated hit within 50 seeds");
        Checks.Equal(minDamage, DamageOf(floorEntry),
            "a fully mitigated hit lands at MinDamage (≥ 1)");
    }

    /// <summary>
    /// Criterion 4 — CombatRewards invariants at the retuned xp curve:
    /// xp positive for every dungeon level 1..100 and strictly increasing
    /// (Xp(100) &gt; Xp(30) &gt; Xp(3)); gold positive; loot 0–2 from the
    /// theme's item pool; the fixed draw order (gold base → item count →
    /// picks, 2 + itemCount draws) is unchanged; same seed → equal triple.
    /// (The TPK anchors 1000→100 / 99→9 / 0→0 stay in the existing test.)
    /// </summary>
    private static void CombatRewardsInvariantsAtRetunedXpCurve()
    {
        int previousXp = 0;
        for (int level = 1; level <= 100; level++)
        {
            BattleRewards rewards = CombatRewards.ForVictory("crypt", level, new SeededRng(20261224));
            Checks.True(rewards.Xp > 0, $"level {level}: xp is positive");
            Checks.True(rewards.Gold > 0, $"level {level}: gold is positive");
            Checks.Between(rewards.Items.Count, 0, 2, $"level {level}: loot count is 0–2");
            if (level > 1)
            {
                Checks.True(rewards.Xp > previousXp, $"level {level}: xp strictly increases with level");
            }

            previousXp = rewards.Xp;
        }

        int xp3 = CombatRewards.ForVictory("crypt", 3, new SeededRng(1)).Xp;
        int xp30 = CombatRewards.ForVictory("crypt", 30, new SeededRng(1)).Xp;
        int xp100 = CombatRewards.ForVictory("crypt", 100, new SeededRng(1)).Xp;
        Checks.True(xp30 > xp3, "Xp(30) > Xp(3)");
        Checks.True(xp100 > xp30, "Xp(100) > Xp(30)");

        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            for (long seed = 1; seed <= 10; seed++)
            {
                SeededRng rng = new(seed);
                BattleRewards rewards = CombatRewards.ForVictory(theme.Id, 12, rng);

                Checks.True(rewards.Items.All(item =>
                        theme.ItemPool.Contains(item.ItemId, StringComparer.Ordinal)),
                    $"{theme.Id}/{seed}: every picked item is in the theme pool");
                Checks.Equal(NextAfterDraws(seed, 2 + rewards.Items.Count), rng.NextDouble(),
                    $"{theme.Id}/{seed}: fixed draw order gold base → item count → picks " +
                    $"consumes exactly 2 + {rewards.Items.Count} draws");
                CheckSameRewards(rewards,
                    CombatRewards.ForVictory(theme.Id, 12, new SeededRng(seed)),
                    $"{theme.Id}/{seed}: same seed → equal reward triple");
            }
        }
    }

    // ---- helpers ----

    /// <summary>
    /// Reflection access to the internal nested <c>CombatEngine.DamageModel</c>
    /// (T2.2 invariants reach its constants/helpers without widening visibility).
    /// </summary>
    private static Type DamageModelType() =>
        typeof(CombatEngine).GetNestedType("DamageModel", BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("CombatEngine.DamageModel nested type not found.");

    private static double DamageModelConst(string name)
    {
        FieldInfo field = DamageModelType().GetField(name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException($"DamageModel.{name} not found.");
        return Convert.ToDouble(field.GetValue(null),
            System.Globalization.CultureInfo.InvariantCulture);
    }

    private static double CallCritChance(int crt, int bonusPoints = 0)
    {
        MethodInfo method = DamageModelType().GetMethod("CritChance",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("DamageModel.CritChance not found.");
        return (double)Invoke(method, [crt, bonusPoints])!;
    }

    private static double CallClampChance(double chance)
    {
        MethodInfo method = DamageModelType().GetMethod("ClampChance",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("DamageModel.ClampChance not found.");
        return (double)Invoke(method, [chance])!;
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

    private static CharacterResistances MakeResistances(
        int slash = 0, int blunt = 0, int pierce = 0, int fire = 0,
        int ice = 0, int volt = 0, int holy = 0, int dark = 0) =>
        new(slash, blunt, pierce, fire, ice, volt, holy, dark);

    private static Character MakeTestCharacter(
        string race = "human",
        string classId = "fighter",
        int level = 1,
        long exp = 0,
        int hp = 20,
        int tp = 5,
        CharacterEquipment? equipment = null) => new(
        Id: "char_test",
        Name: "Tester",
        Race: race,
        ClassId: classId,
        Level: level,
        Exp: exp,
        Hp: hp,
        Tp: tp,
        Equipment: equipment ?? new CharacterEquipment(null, null, null, null, null),
        Resistances: CharacterResistances.None,
        Duty: "neutral",
        Faith: "neutral");

    private static Exception? CaptureException(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private static bool Approx(double actual, double expected) => Math.Abs(actual - expected) < 1e-9;

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static double NextAfterDraws(long seed, int draws)
    {
        SeededRng rng = new(seed);
        for (int i = 0; i < draws; i++)
        {
            rng.NextDouble();
        }

        return rng.NextDouble();
    }

    /// <summary>
    /// Reflection bridge to the engine-internal ResolveAbility helper — the
    /// T2.1 tests exercise pre-set guard/status states that M5's public
    /// battle surface cannot reach (enemies have no abilities; no ability
    /// applies Freeze or targets party members with statuses).
    /// </summary>
    private static void InvokeResolveAbility(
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
        MethodInfo method = typeof(CombatEngine).GetMethod("ResolveAbility",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("CombatEngine.ResolveAbility not found.");
        Invoke(method, [rng, working, guarding, statuses, log, round, actorIndex, partyCount, action]);
    }

    private static void InvokeResolveGuard(
        List<Combatant> working,
        bool[] guarding,
        List<BattleLogEntry> log,
        int round,
        int actorIndex)
    {
        MethodInfo method = typeof(CombatEngine).GetMethod("ResolveGuard",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("CombatEngine.ResolveGuard not found.");
        Invoke(method, [working, guarding, log, round, actorIndex]);
    }

    private static void InvokeResolveAttack(
        SeededRng rng,
        List<Combatant> working,
        bool[] guarding,
        List<ActiveStatus>[] statuses,
        List<BattleLogEntry> log,
        int round,
        int actorIndex,
        int targetIndex)
    {
        MethodInfo method = typeof(CombatEngine).GetMethod("ResolveAttack",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("CombatEngine.ResolveAttack not found.");
        Invoke(method, [rng, working, guarding, statuses, log, round, actorIndex, targetIndex]);
    }

    private static string InvokeResolveTurnStart(
        List<Combatant> working,
        bool[] guarding,
        List<ActiveStatus>[] statuses,
        List<BattleLogEntry> log,
        int round,
        int index)
    {
        MethodInfo method = typeof(CombatEngine).GetMethod("ResolveTurnStart",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("CombatEngine.ResolveTurnStart not found.");
        object? result = Invoke(method, [working, guarding, statuses, log, round, index]);
        return result?.ToString() ?? string.Empty;
    }

    private static void InvokeResolveTurnEnd(
        List<Combatant> working,
        List<ActiveStatus>[] statuses,
        int index)
    {
        MethodInfo method = typeof(CombatEngine).GetMethod("ResolveTurnEnd",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("CombatEngine.ResolveTurnEnd not found.");
        Invoke(method, [working, statuses, index]);
    }

    private static BattleOutcome? InvokeEndCondition(
        List<Combatant> working,
        int partyCount,
        int enemyCount,
        bool fled)
    {
        MethodInfo method = typeof(CombatEngine).GetMethod("EndCondition",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("CombatEngine.EndCondition not found.");
        object? result = Invoke(method, [working, partyCount, enemyCount, fled]);
        return result is null ? null : (BattleOutcome)result;
    }

    private static void InvokeApplyStatus(List<ActiveStatus> statuses, StatusEffectKind kind, int duration)
    {
        MethodInfo method = typeof(CombatEngine).GetMethod("ApplyStatus",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("CombatEngine.ApplyStatus not found.");
        Invoke(method, [statuses, kind, duration]);
    }

    private static void InvokeApplyAbilityStatuses(
        SeededRng rng,
        List<Combatant> working,
        List<ActiveStatus>[] statuses,
        int targetIndex,
        AbilityDef ability,
        List<string> tokens)
    {
        MethodInfo method = typeof(CombatEngine).GetMethod("ApplyAbilityStatuses",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("CombatEngine.ApplyAbilityStatuses not found.");
        Invoke(method, [rng, working, statuses, targetIndex, ability, tokens]);
    }

    private static object? Invoke(MethodInfo method, object?[] args)
    {
        try
        {
            return method.Invoke(null, args);
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            throw tie.InnerException;
        }
    }

    /// <summary>The default policy: attack the first living enemy.</summary>
    private static BattleAction AttackFirstEnemy(BattleContext context) =>
        new(BattleActionKind.Attack, context.LivingEnemies[0].Id);

    /// <summary>The passive policy: guard every turn (nobody falls).</summary>
    private static BattleAction GuardEveryTurn(BattleContext context) =>
        new(BattleActionKind.Guard, null);

    /// <summary>The flee policy: attempt to flee every turn (§9).</summary>
    private static BattleAction FleeAlways(BattleContext context) =>
        new(BattleActionKind.Flee, null);

    /// <summary>
    /// A hand-built combatant fixture (the MonsterStatsTests MakeCharacter
    /// idiom): full Hp pool, no resistances unless given, MDef 0 (the M1
    /// engine is physical-only — D5).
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
    /// Scans seeds 1..50 for the first probe result satisfying <paramref
    /// name="qualifies"/> and returns it. The engine's hit chances clamp to
    /// 0.95 (§9/D7), so a scripted setup cannot GUARANTEE a landing roll —
    /// the scan picks the seed deterministically instead (the T3.2 card's
    /// "choose a seed where…" idiom); a setup that never qualifies within
    /// the scan throws (the suite runner records it as a failure).
    /// </summary>
    private static T Probe<T>(Func<long, T> probe, Func<T, bool> qualifies, string what)
    {
        for (long seed = 1; seed <= 50; seed++)
        {
            T result = probe(seed);
            if (qualifies(result))
            {
                return result;
            }
        }

        throw new InvalidOperationException($"No seed within 1..50 qualified: {what}");
    }

    /// <summary>
    /// Asserts two BattleResults are identical — outcome, rounds, the log
    /// entry by entry (record equality) and the FinalState record by record
    /// (the #1 determinism requirement, T3.2).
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
    /// Asserts two BattleRewards are equal — xp, gold and the loot stacks
    /// element by element (the #1 determinism requirement applied to the
    /// T3.3 reward triple; InventoryItem is a record — value equality).
    /// </summary>
    private static void CheckSameRewards(BattleRewards expected, BattleRewards actual, string what)
    {
        Checks.Equal(expected.Xp, actual.Xp, what);
        Checks.Equal(expected.Gold, actual.Gold, what);
        Checks.Equal(expected.Items.Count, actual.Items.Count, $"{what}: loot count");
        for (int i = 0; i < Math.Min(expected.Items.Count, actual.Items.Count); i++)
        {
            Checks.Equal(expected.Items[i], actual.Items[i], $"{what}: loot stack {i}");
        }
    }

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
    /// (the engine's own marker format; the formula-sanity test scans the
    /// same markers).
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
}
