using LlmRpg.Core.Combat;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for issue #3 (adversarial combat review): duplicate combatant Ids
// silently collapsed every id-based lookup (ResolveEnemyTarget, ability /
// item targets, BattleSession.StatusesOf, CombatFlow's FinalState overlay)
// to the first match. The invariant is now enforced ONCE at battle
// construction — CombatEngine.ValidateUniqueCombatantIds, called by both
// CombatEngine.Simulate and the BattleSession constructor — so a BattleRequest
// with a repeated Id (within or across Party / Enemies) fails fast with an
// ArgumentException naming the duplicate, before any roll or turn. Null /
// blank Ids are rejected the same way (they are not usable identities, cf.
// PartyOps' blank-id rejection); duplicate NAMES with distinct Ids remain
// legal and still run.

/// <summary>
/// Suite for the combatant-Id uniqueness invariant (issue #3): duplicate
/// enemy / party / cross-side Ids throw <see cref="ArgumentException"/>
/// naming the duplicate from both <see cref="BattleSession"/> construction
/// and <see cref="CombatEngine.Simulate"/>, null / blank Ids are rejected,
/// a unique-Id battle still runs, and a hand-built duplicate-Id
/// <see cref="BattleResult"/> is rejected by
/// <see cref="CombatFlow.ResolveOutcome"/>'s FinalState overlay.
/// </summary>
public static class BattleIdUniquenessTests
{
    public static void Run()
    {
        BattleSessionDuplicateEnemyIdsThrows();
        SimulateDuplicateEnemyIdsThrows();
        DuplicateAcrossPartyAndEnemiesThrows();
        DuplicatePartyIdsThrows();
        NullAndBlankIdsThrow();
        UniqueIdsBattleStillRuns();
        ResolveOutcomeDuplicateFinalStateThrows();
    }

    private static void BattleSessionDuplicateEnemyIdsThrows()
    {
        Combatant hero = MakeCombatant("p1", "Hero", true, agi: 30, hp: 100, atk: 50, hit: 100);
        Combatant first = MakeCombatant("dup", "First", false, agi: 5, hp: 100, atk: 1, hit: 0);
        Combatant second = MakeCombatant("dup", "Second", false, agi: 4, hp: 100, atk: 1, hit: 0);

        ArgumentException? thrown = CatchExact<ArgumentException>(() =>
            _ = new BattleSession(new BattleRequest(1, [hero], [first, second], MaxRounds: 5)));
        Checks.NotNull(thrown, "BattleSession with duplicate enemy Ids throws ArgumentException");
        Checks.True(thrown?.Message.Contains("dup", StringComparison.Ordinal) == true,
            "the BattleSession duplicate exception names the duplicate id 'dup'");
        Checks.True(thrown?.Message.Contains("Duplicate", StringComparison.Ordinal) == true,
            "the BattleSession duplicate exception says the id is a duplicate");
    }

    private static void SimulateDuplicateEnemyIdsThrows()
    {
        Combatant hero = MakeCombatant("p1", "Hero", true, agi: 30, hp: 100, atk: 50, hit: 100);
        Combatant first = MakeCombatant("dup", "First", false, agi: 5, hp: 100, atk: 1, hit: 0);
        Combatant second = MakeCombatant("dup", "Second", false, agi: 4, hp: 100, atk: 1, hit: 0);

        bool policyCalled = false;
        ArgumentException? thrown = CatchExact<ArgumentException>(() =>
            CombatEngine.Simulate(new BattleRequest(1, [hero], [first, second], MaxRounds: 5),
                context =>
                {
                    policyCalled = true;
                    return new BattleAction(BattleActionKind.Attack, context.LivingEnemies[0].Id);
                }));
        Checks.NotNull(thrown, "Simulate with duplicate enemy Ids throws ArgumentException");
        Checks.True(thrown?.Message.Contains("dup", StringComparison.Ordinal) == true,
            "the Simulate duplicate exception names the duplicate id 'dup'");
        Checks.True(!policyCalled, "Simulate rejects duplicate Ids before invoking the party policy");
    }

    private static void DuplicateAcrossPartyAndEnemiesThrows()
    {
        Combatant hero = MakeCombatant("shared", "Hero", true, agi: 30, hp: 100, atk: 50, hit: 100);
        Combatant foe = MakeCombatant("shared", "Foe", false, agi: 5, hp: 100, atk: 1, hit: 0);

        ArgumentException? sessionThrown = CatchExact<ArgumentException>(() =>
            _ = new BattleSession(new BattleRequest(1, [hero], [foe], MaxRounds: 5)));
        Checks.NotNull(sessionThrown,
            "BattleSession with an Id shared by party and enemies throws ArgumentException");
        Checks.True(sessionThrown?.Message.Contains("shared", StringComparison.Ordinal) == true,
            "the cross-side BattleSession exception names the duplicate id 'shared'");

        ArgumentException? simulateThrown = CatchExact<ArgumentException>(() =>
            CombatEngine.Simulate(new BattleRequest(1, [hero], [foe], MaxRounds: 5),
                context => new BattleAction(BattleActionKind.Attack, context.LivingEnemies[0].Id)));
        Checks.NotNull(simulateThrown,
            "Simulate with an Id shared by party and enemies throws ArgumentException");
        Checks.True(simulateThrown?.Message.Contains("shared", StringComparison.Ordinal) == true,
            "the cross-side Simulate exception names the duplicate id 'shared'");
    }

    private static void DuplicatePartyIdsThrows()
    {
        Combatant first = MakeCombatant("p1", "First Hero", true, agi: 30, hp: 100, atk: 50, hit: 100);
        Combatant second = MakeCombatant("p1", "Second Hero", true, agi: 10, hp: 100, atk: 50, hit: 100);
        Combatant foe = MakeCombatant("e1", "Foe", false, agi: 5, hp: 100, atk: 1, hit: 0);

        ArgumentException? thrown = CatchExact<ArgumentException>(() =>
            _ = new BattleSession(new BattleRequest(1, [first, second], [foe], MaxRounds: 5)));
        Checks.NotNull(thrown, "BattleSession with duplicate party Ids throws ArgumentException");
        Checks.True(thrown?.Message.Contains("p1", StringComparison.Ordinal) == true,
            "the duplicate-party exception names the duplicate id 'p1'");
    }

    private static void NullAndBlankIdsThrow()
    {
        Combatant hero = MakeCombatant("p1", "Hero", true, agi: 30, hp: 100, atk: 50, hit: 100);
        Combatant foe = MakeCombatant("e1", "Foe", false, agi: 5, hp: 100, atk: 1, hit: 0);

        Checks.NotNull(CatchExact<ArgumentException>(() =>
                _ = new BattleSession(new BattleRequest(1, [hero], [foe with { Id = "" }], MaxRounds: 5))),
            "BattleSession with a blank enemy Id throws ArgumentException");
        Checks.NotNull(CatchExact<ArgumentException>(() =>
                _ = new BattleSession(new BattleRequest(1, [hero], [foe with { Id = null! }], MaxRounds: 5))),
            "BattleSession with a null enemy Id throws ArgumentException");
        Checks.NotNull(CatchExact<ArgumentException>(() =>
                CombatEngine.Simulate(new BattleRequest(1, [hero with { Id = "  " }], [foe], MaxRounds: 5),
                    context => new BattleAction(BattleActionKind.Attack, context.LivingEnemies[0].Id))),
            "Simulate with a whitespace party Id throws ArgumentException");
    }

    private static void UniqueIdsBattleStillRuns()
    {
        // Positive control: duplicate NAMES with distinct Ids are legal —
        // only Ids must be unique. The stacked hero kills both rats.
        Combatant hero = MakeCombatant("p1", "Hero", true, agi: 30, hp: 100, atk: 50, hit: 100);
        Combatant first = MakeCombatant("e1", "giant_rat", false, agi: 5, hp: 10, atk: 1, hit: 0);
        Combatant second = MakeCombatant("e2", "giant_rat", false, agi: 4, hp: 10, atk: 1, hit: 0);

        BattleResult result = CombatEngine.Simulate(
            new BattleRequest(1, [hero], [first, second], MaxRounds: 20),
            context => new BattleAction(BattleActionKind.Attack, context.LivingEnemies[0].Id));

        Checks.Equal(BattleOutcome.Victory, result.Outcome,
            "a unique-Id battle with duplicate enemy names still runs to Victory");
        Checks.Equal(3, result.FinalState.Count, "the unique-Id battle snapshots all three combatants");
        Checks.True(result.FinalState[1].Hp <= 0 && result.FinalState[2].Hp <= 0,
            "both distinct-Id giant_rats fell");

        BattleSession session = new(new BattleRequest(1, [hero], [first, second], MaxRounds: 20));
        Checks.True(session.AwaitingPlayerInput,
            "a unique-Id BattleSession still awaits player input");
    }

    private static void ResolveOutcomeDuplicateFinalStateThrows()
    {
        string root = Path.Combine(Path.GetTempPath(), "opencode",
            "llm-rpg-battleids-" + Guid.NewGuid().ToString("N"));
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Test Campaign", "The duke is dead; the roads are bandit-riddled.", 12345, repo, null));
            PartyFile party = repo.ReadParty(summary.Id);
            Combatant first = Combatant.FromCharacter(party.Active[0]);

            // Two FinalState snapshots for the same member Id — bypassing
            // battle construction, which would have rejected this.
            BattleResult result = new(BattleOutcome.Defeat, 1, [],
                [first, first with { Hp = 1 }]);

            InvalidOperationException? thrown = CatchExact<InvalidOperationException>(() =>
                CombatFlow.ResolveOutcome(repo, summary.Id, "crypt", 3, result, 7));
            Checks.NotNull(thrown,
                "ResolveOutcome with a duplicate FinalState Id throws InvalidOperationException");
            Checks.True(thrown?.Message.Contains(first.Id, StringComparison.Ordinal) == true,
                "the overlay duplicate exception names the duplicated member id");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> and returns the EXACT-type exception
    /// it threw (the CombatFlowTests CatchExact idiom — a plain
    /// ArgumentException must not satisfy an ArgumentNullException check),
    /// or null when nothing threw; an unexpected exception type propagates.
    /// </summary>
    private static TException? CatchExact<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return null;
        }
        catch (Exception ex) when (ex.GetType() == typeof(TException))
        {
            return (TException)ex;
        }
    }

    private static Combatant MakeCombatant(
        string id,
        string name,
        bool isPlayer,
        int agi = 10,
        int hp = 100,
        int maxHp = 0,
        int tp = 0,
        int maxTp = 10,
        int atk = 10,
        int def = 0,
        int mdef = 0,
        int hit = 50,
        int eva = 0,
        int crt = 0) => new(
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
        Resistances: CharacterResistances.None);
}
