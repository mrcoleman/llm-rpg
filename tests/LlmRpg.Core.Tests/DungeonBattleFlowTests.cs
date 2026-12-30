using System.Text.Json;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for DungeonBattleFlow (M5 T1.5; spec §9 / §11.2 / §12.3 / §12.8,
// D5/D6): the dive-battle composition bridge between DungeonRunner and
// BattleSession. Tile battles on an M cell compose a MonsterStats.ForParty
// band party (ids {partyId}_{i}, HP/ATK/DEF scaled by LevelScaling's band
// multiplier, size in [2, 4] from LevelScaling.RollPartySize over a fresh
// SeededRng(battleSeed)) with the current cell key as SourceTileKey; boss
// tiles ("boss_" prefix — feature or monster-placement fallback) compose ONE
// elite MonsterStats.ForBoss combatant (IsBoss, name from BossCatalog);
// random battles honor DungeonEncounters.DrawParty's party id + size with a
// null SourceTileKey; the party is always the persisted ACTIVE roster
// projected via Combatant.FromCharacter (reserves sit out); the same seed
// yields an equal plan and equal scripted session play (StartSession wires
// BattleRequest verbatim); an empty active party propagates the engine's
// degenerate Defeat rule; and the null/id guards throw naming the offending
// id. Assertions are invariants, API equality and bounds — never magic
// formula outputs (the CombatEngineTests/MonsterStatsTests precedent). Every
// test uses a Guid-named temp root under Path.GetTempPath()/opencode — the
// real data dir is never touched.

/// <summary>
/// Suite for <see cref="DungeonBattleFlow"/> (M5 T1.5): tile/boss/random
/// battle composition, active-party projection, determinism of the plan and
/// of the scripted session, the empty-active-party Defeat propagation and
/// the guard exceptions.
/// </summary>
public static class DungeonBattleFlowTests
{
    /// <summary>The fixture campaign name (mirrors CombatFlowTests).</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>The fixture premise (mirrors CombatFlowTests).</summary>
    private const string Premise = "The duke is dead; the roads are bandit-riddled.";

    /// <summary>The fixture seed — 12345 = 0x3039, so the id is campaign_00003039.</summary>
    private const long FixtureSeed = 12345;

    public static void Run()
    {
        TileBattleComposesBandPartyAndScalesWithLevel();
        BossTileComposesSingleElite();
        RandomBattleHonorsDrawPartyAndNullKey();
        PartyIsThePersistedActiveRoster();
        DeterminismOfPlanAndScriptedSession();
        EmptyActivePartyPropagatesDefeat();
        GuardsThrowNamingOffendingIds();
    }

    /// <summary>
    /// Tile battle on an M cell with a regular party: enemies equal
    /// <see cref="MonsterStats.ForParty"/> for the dungeon's theme/level with
    /// ids <c>{partyId}_{i}</c>, the size is the pinned
    /// <see cref="LevelScaling.RollPartySize"/> recipe over a fresh
    /// <see cref="SeededRng"/>(battleSeed) stream and lies in [2, 4] (all of
    /// 2/3/4 reachable), SourceTileKey is the current cell key; the same tile
    /// at a higher level band scales HP/ATK/DEF by
    /// <see cref="LevelScaling.StatMultiplier"/> (flat fields unchanged).
    /// </summary>
    private static void TileBattleComposesBandPartyAndScalesWithLevel()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            const long battleSeed = 4242;
            const string partyId = "crypt_band0_vermin";
            DungeonFile lowDungeon = MakeTileDungeon("crypt", 3, partyId);
            DungeonRunner lowRunner = RunnerAt(lowDungeon, 2, 1);

            DungeonBattlePlan plan = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, lowRunner, battleSeed);

            Checks.Equal(battleSeed, plan.BattleSeed, "tile battle: the plan carries the battle seed");
            Checks.Equal(DungeonCells.CellKey(0, 2, 1), plan.SourceTileKey,
                "tile battle: SourceTileKey is the current cell key");
            Checks.Equal("0:2,1", plan.SourceTileKey, "tile battle: the cell-key shape is floor:x,y");

            int expectedSize = LevelScaling.RollPartySize(new SeededRng(battleSeed));
            Checks.Between(expectedSize, 2, 4, "tile battle: the size roll lies in the §12.3 2–4 range");
            Checks.Equal(expectedSize, plan.Enemies.Count,
                "tile battle: the size roll sets the enemy count");

            IReadOnlyList<Combatant> expected = MonsterStats.ForParty("crypt", partyId, 3, expectedSize);
            CheckSameCombatants(expected, plan.Enemies,
                "tile battle: enemies equal MonsterStats.ForParty at the dungeon theme/level/size");
            for (int i = 0; i < plan.Enemies.Count; i++)
            {
                Combatant enemy = plan.Enemies[i];
                Checks.Equal($"{partyId}_{i}", enemy.Id, $"tile battle enemy[{i}]: id is {{partyId}}_{{i}}");
                Checks.True(!enemy.IsPlayer, $"tile battle enemy[{i}]: not a player");
                Checks.True(!enemy.IsBoss, $"tile battle enemy[{i}]: a band party member is not a boss");
            }

            // The size roll spans [2, 4] across seeds and matches the pinned
            // recipe (LevelScaling.RollPartySize over a fresh SeededRng(seed)).
            bool saw2 = false, saw3 = false, saw4 = false;
            for (long seed = 1; seed <= 100; seed++)
            {
                DungeonBattlePlan swept = DungeonBattleFlow.PrepareTileBattle(repo, summary.Id, lowRunner, seed);
                int rolled = LevelScaling.RollPartySize(new SeededRng(seed));
                Checks.Between(rolled, 2, 4, $"seed {seed}: the size roll lies in [2, 4]");
                Checks.Equal(rolled, swept.Enemies.Count,
                    $"seed {seed}: the enemy count equals RollPartySize(new SeededRng(seed))");
                saw2 |= rolled == 2;
                saw3 |= rolled == 3;
                saw4 |= rolled == 4;
            }

            Checks.True(saw2 && saw3 && saw4, "the size roll reaches all of 2, 3 and 4 across 100 seeds");

            // §12.3 band scaling: the same tile at a scaled level has the
            // multiplied Hp/Atk/Def (level 3 ×1.0 → level 12 ×1.6) and the
            // flat fields unchanged — MonsterStats applies StatMultiplier.
            DungeonFile scaledDungeon = MakeTileDungeon("crypt", 12, partyId);
            DungeonBattlePlan scaled = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(scaledDungeon, 2, 1), battleSeed);
            Checks.Equal(expectedSize, scaled.Enemies.Count,
                "scaled tile: the size roll is independent of the dungeon level");
            CheckSameCombatants(
                MonsterStats.ForParty("crypt", partyId, 12, expectedSize),
                scaled.Enemies,
                "scaled tile: enemies equal MonsterStats.ForParty at level 12");

            double multiplier = LevelScaling.StatMultiplier(12);
            Checks.True(multiplier > LevelScaling.StatMultiplier(3),
                "the level-12 band multiplier exceeds the level-3 band");
            for (int i = 0; i < scaled.Enemies.Count; i++)
            {
                Combatant low = plan.Enemies[i];
                Combatant high = scaled.Enemies[i];
                Checks.Equal((int)Math.Round(low.Hp * multiplier, MidpointRounding.AwayFromZero), high.Hp,
                    $"scaled tile enemy[{i}]: Hp scaled by StatMultiplier(12)");
                Checks.Equal((int)Math.Round(low.Atk * multiplier, MidpointRounding.AwayFromZero), high.Atk,
                    $"scaled tile enemy[{i}]: Atk scaled by StatMultiplier(12)");
                Checks.Equal((int)Math.Round(low.Def * multiplier, MidpointRounding.AwayFromZero), high.Def,
                    $"scaled tile enemy[{i}]: Def scaled by StatMultiplier(12)");
                Checks.True(high.Hp > low.Hp && high.Atk > low.Atk && high.Def > low.Def,
                    $"scaled tile enemy[{i}]: Hp/Atk/Def strictly grow with the band");
                Checks.Equal(low.Agi, high.Agi, $"scaled tile enemy[{i}]: flat Agi unchanged across bands");
                Checks.Equal(low.MDef, high.MDef, $"scaled tile enemy[{i}]: flat MDef unchanged across bands");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Boss tile (a <c>"boss_"</c> party): both the monster_party feature
    /// path and the monster-purpose flag-placement fallback strip the prefix
    /// and compose ONE elite <see cref="MonsterStats.ForBoss"/> combatant
    /// (IsBoss, id = the BossCatalog id, name from <see cref="BossCatalog"/>),
    /// SourceTileKey = the current cell key; the boss scales with the dungeon
    /// level and stays a single combatant across seeds (no size roll).
    /// </summary>
    private static void BossTileComposesSingleElite()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            const long battleSeed = 777;
            DungeonFile dungeon = MakeBossDungeon(15);

            // (a) Feature party "boss_skeleton_warlord" at (3,1).
            DungeonBattlePlan fromFeature = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, 3, 1), battleSeed);
            Checks.Equal(1, fromFeature.Enemies.Count, "boss tile (feature): ONE elite combatant (D6)");
            Combatant featureBoss = fromFeature.Enemies[0];
            BossDef skeletonWarlord = BossCatalog.All.First(b => b.Id == "skeleton_warlord");
            Checks.True(featureBoss.IsBoss, "boss tile (feature): IsBoss");
            Checks.True(!featureBoss.IsPlayer, "boss tile (feature): not a player");
            Checks.Equal("skeleton_warlord", featureBoss.Id,
                "boss tile (feature): the id is the stripped BossCatalog id");
            Checks.Equal(skeletonWarlord.Name, featureBoss.Name,
                "boss tile (feature): the name comes from BossCatalog");
            Checks.Equal("0:3,1", fromFeature.SourceTileKey,
                "boss tile (feature): SourceTileKey is the current cell key");
            Checks.Equal(battleSeed, fromFeature.BattleSeed, "boss tile (feature): battle seed propagated");
            CheckSameCombatants(MonsterStats.ForBoss("crypt", "skeleton_warlord", 15), fromFeature.Enemies,
                "boss tile (feature): equals MonsterStats.ForBoss at the dungeon theme/level");

            // (b) Placement fallback: no feature at (5,1), the monster-purpose
            // FlagPlacement carries "boss_bone_sovereign".
            DungeonBattlePlan fromPlacement = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, 5, 1), battleSeed);
            Checks.Equal(1, fromPlacement.Enemies.Count, "boss tile (placement): ONE elite combatant (D6)");
            Combatant placementBoss = fromPlacement.Enemies[0];
            BossDef boneSovereign = BossCatalog.All.First(b => b.Id == "bone_sovereign");
            Checks.True(placementBoss.IsBoss, "boss tile (placement): IsBoss");
            Checks.True(!placementBoss.IsPlayer, "boss tile (placement): not a player");
            Checks.Equal("bone_sovereign", placementBoss.Id,
                "boss tile (placement): the id is the stripped BossCatalog id");
            Checks.Equal(boneSovereign.Name, placementBoss.Name,
                "boss tile (placement): the name comes from BossCatalog");
            Checks.Equal("0:5,1", fromPlacement.SourceTileKey,
                "boss tile (placement): SourceTileKey is the current cell key");
            CheckSameCombatants(MonsterStats.ForBoss("crypt", "bone_sovereign", 15), fromPlacement.Enemies,
                "boss tile (placement): equals MonsterStats.ForBoss at the dungeon theme/level");

            // The boss scales with the dungeon level (§12.3 flows through
            // MonsterStats) and stays ONE combatant for any seed (no size roll).
            DungeonBattlePlan scaled = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(MakeBossDungeon(30), 3, 1), battleSeed);
            Checks.Equal(1, scaled.Enemies.Count, "boss tile (level 30): still ONE combatant");
            Checks.True(scaled.Enemies[0].Hp > featureBoss.Hp
                    && scaled.Enemies[0].Atk > featureBoss.Atk
                    && scaled.Enemies[0].Def > featureBoss.Def,
                "boss tile: the boss scales up with the dungeon level");

            DungeonBattlePlan otherSeed = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, 3, 1), 123456);
            Checks.Equal(1, otherSeed.Enemies.Count,
                "boss tile: still ONE combatant for another seed (no size roll)");
            Checks.Equal(featureBoss, otherSeed.Enemies[0],
                "boss tile: the boss composition is seed-independent");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Random battle: <see cref="DungeonEncounters.DrawParty"/>'s party id +
    /// size are honored (enemies equal <see cref="MonsterStats.ForParty"/> for
    /// the drawn party / dungeon theme / level / size, ids
    /// <c>{partyId}_{i}</c>), SourceTileKey is null (no tile consumed), the
    /// D5 seed becomes the plan's BattleSeed, and the draw varies across seeds.
    /// </summary>
    private static void RandomBattleHonorsDrawPartyAndNullKey()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            DungeonFile dungeon = MakeRandomDungeon("ember", 15);
            DungeonRunner runner = RunnerAt(dungeon, 1, 1);

            HashSet<string> partiesSeen = new(StringComparer.Ordinal);
            for (long seed = 1; seed <= 30; seed++)
            {
                (string partyId, int size) = DungeonEncounters.DrawParty(new SeededRng(seed), dungeon);
                DungeonBattlePlan plan = DungeonBattleFlow.PrepareRandomBattle(
                    repo, summary.Id, runner, seed);

                Checks.True(plan.SourceTileKey is null,
                    $"random seed {seed}: SourceTileKey is null (no tile consumed)");
                Checks.Equal(seed, plan.BattleSeed,
                    $"random seed {seed}: the D5 seed is the plan's BattleSeed");
                Checks.Equal(size, plan.Enemies.Count,
                    $"random seed {seed}: DrawParty's size is honored");
                CheckSameCombatants(
                    MonsterStats.ForParty("ember", partyId, 15, size),
                    plan.Enemies,
                    $"random seed {seed}: enemies equal ForParty(drawn party, theme, level, size)");
                for (int i = 0; i < plan.Enemies.Count; i++)
                {
                    Checks.Equal($"{partyId}_{i}", plan.Enemies[i].Id,
                        $"random seed {seed} enemy[{i}]: id is {{partyId}}_{{i}}");
                    Checks.True(!plan.Enemies[i].IsPlayer && !plan.Enemies[i].IsBoss,
                        $"random seed {seed} enemy[{i}]: a regular band-party monster");
                }

                partiesSeen.Add(partyId);
            }

            Checks.True(partiesSeen.Count > 1,
                "random battles vary the drawn party across seeds (the draw is honored, not constant)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The party is the persisted ACTIVE roster: both tile and random plans
    /// project every active member via <see cref="Combatant.FromCharacter"/>
    /// in roster order (IsPlayer, never IsBoss), no guild reserve fights, and
    /// the projection is recomputed from party.json on each compose (shrinking
    /// the persisted active roster shrinks the next plan's party).
    /// </summary>
    private static void PartyIsThePersistedActiveRoster()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            PartyFile persisted = repo.ReadParty(summary.Id);
            Checks.True(persisted.Active.Count > 0, "fixture: the campaign has active members");
            Checks.True(persisted.Reserves.Count > 0,
                "fixture: the campaign has reserves that must sit out");

            DungeonFile dungeon = MakeTileDungeon("crypt", 3, "crypt_band0_vermin");
            DungeonBattlePlan tilePlan = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1), 99);
            DungeonBattlePlan randomPlan = DungeonBattleFlow.PrepareRandomBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1), 99);

            foreach ((string label, DungeonBattlePlan plan) in
                new[] { ("tile", tilePlan), ("random", randomPlan) })
            {
                Checks.Equal(persisted.Active.Count, plan.Party.Count,
                    $"{label}: one combatant per active member");
                for (int i = 0; i < persisted.Active.Count; i++)
                {
                    Combatant member = plan.Party[i];
                    Character source = persisted.Active[i];
                    Checks.Equal(source.Id, member.Id, $"{label} party[{i}]: id");
                    Checks.Equal(source.Name, member.Name, $"{label} party[{i}]: name");
                    Checks.Equal(Combatant.FromCharacter(source), member,
                        $"{label} party[{i}]: FromCharacter projection");
                    Checks.True(member.IsPlayer, $"{label} party[{i}]: IsPlayer");
                    Checks.True(!member.IsBoss, $"{label} party[{i}]: not a boss");
                    Checks.True(persisted.Reserves.All(r => r.Id != member.Id),
                        $"{label} party[{i}]: no reserve fights");
                }
            }

            // Recomputed from party.json on every compose: after the persisted
            // active roster shrinks, the next plan composes only its members.
            repo.WriteParty(summary.Id, persisted with { Active = [persisted.Active[0]] });
            DungeonBattlePlan shrunkPlan = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1), 99);
            Checks.Equal(1, shrunkPlan.Party.Count,
                "party comes from party.json — the shrunk active roster composes one combatant");
            Checks.Equal(persisted.Active[0].Id, shrunkPlan.Party[0].Id,
                "the surviving active member is projected");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Determinism contract: the same seed yields equal tile and random plans
    /// (party, enemies, seed, key element-wise); a different seed changes the
    /// plan's BattleSeed; and <see cref="DungeonBattleFlow.StartSession"/>'s
    /// scripted all-Attack play is equal across two runs AND equals
    /// <see cref="CombatEngine.Simulate"/> over the plan's request (the
    /// session wires plan.BattleSeed / Party / Enemies verbatim).
    /// </summary>
    private static void DeterminismOfPlanAndScriptedSession()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            const long seed = 4242;
            DungeonFile dungeon = MakeTileDungeon("crypt", 3, "crypt_band0_vermin");

            DungeonBattlePlan first = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1), seed);
            DungeonBattlePlan second = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1), seed);
            CheckSamePlans(first, second, "same seed: equal tile plans");

            DungeonBattlePlan other = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1), seed + 1);
            Checks.True(other.BattleSeed != first.BattleSeed,
                "a different seed changes the plan's BattleSeed");

            DungeonBattlePlan randomFirst = DungeonBattleFlow.PrepareRandomBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1), seed);
            DungeonBattlePlan randomSecond = DungeonBattleFlow.PrepareRandomBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1), seed);
            CheckSamePlans(randomFirst, randomSecond, "same seed: equal random plans");

            BattleResult sessionA = PlayAllAttack(first);
            BattleResult sessionB = PlayAllAttack(second);
            Checks.True(sessionA.Log.Count > 0, "the scripted session logged actions");
            CheckSameResult(sessionA, sessionB, "same plan: equal scripted session play");
            CheckByteIdentical(sessionA, sessionB, "same plan: byte-identical scripted session play");

            BattleResult mirrored = CombatEngine.Simulate(
                new BattleRequest(first.BattleSeed, first.Party, first.Enemies),
                _ => new BattleAction(BattleActionKind.Attack, first.Enemies[0].Id));
            CheckSameResult(mirrored, sessionA,
                "StartSession wires BattleSeed/Party/Enemies into BattleRequest verbatim");
            CheckByteIdentical(mirrored, sessionA,
                "StartSession wires BattleSeed/Party/Enemies into BattleRequest verbatim");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Degenerate input: an empty persisted active party composes an empty
    /// party list (the enemies still compose) and the session's empty-party
    /// Defeat rule propagates — Defeat, 0 rounds, no input awaited, no current
    /// actor, no log entries — for both tile and random plans.
    /// </summary>
    private static void EmptyActivePartyPropagatesDefeat()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            PartyFile party = repo.ReadParty(summary.Id);
            repo.WriteParty(summary.Id, party with { Active = [] });

            DungeonFile dungeon = MakeTileDungeon("crypt", 3, "crypt_band0_vermin");
            DungeonRunner runner = RunnerAt(dungeon, 2, 1);

            DungeonBattlePlan tilePlan = DungeonBattleFlow.PrepareTileBattle(repo, summary.Id, runner, 7);
            Checks.Equal(0, tilePlan.Party.Count, "empty active party: tile plan composes no party combatants");
            Checks.True(tilePlan.Enemies.Count >= 2, "empty active party: the enemies still compose");
            CheckDegenerateDefeat(DungeonBattleFlow.StartSession(tilePlan), "empty active party (tile)");

            DungeonBattlePlan randomPlan = DungeonBattleFlow.PrepareRandomBattle(repo, summary.Id, runner, 7);
            Checks.Equal(0, randomPlan.Party.Count, "empty active party: random plan composes no party combatants");
            Checks.True(randomPlan.Enemies.Count >= 2, "empty active party: the random enemies still compose");
            CheckDegenerateDefeat(DungeonBattleFlow.StartSession(randomPlan), "empty active party (random)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Guards: null repo / runner / plan throw exactly
    /// <see cref="ArgumentNullException"/>; an unplaced cell ("unknown"
    /// party id) throws <see cref="ArgumentException"/> naming "unknown"; a
    /// <c>boss_</c> id naming an unknown or wrong-theme boss throws
    /// <see cref="ArgumentException"/> naming the boss; an unknown theme id
    /// throws <see cref="KeyNotFoundException"/> (the MonsterStats/ThemeCatalog
    /// guards propagate).
    /// </summary>
    private static void GuardsThrowNamingOffendingIds()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            DungeonFile tileDungeon = MakeTileDungeon("crypt", 3, "crypt_band0_vermin");
            DungeonRunner runner = RunnerAt(tileDungeon, 2, 1);

            Checks.NotNull(CatchExact<ArgumentNullException>(() =>
                    DungeonBattleFlow.PrepareTileBattle(null!, summary.Id, runner, 7)),
                "PrepareTileBattle: null repo throws ArgumentNullException");
            Checks.NotNull(CatchExact<ArgumentNullException>(() =>
                    DungeonBattleFlow.PrepareTileBattle(repo, summary.Id, null!, 7)),
                "PrepareTileBattle: null runner throws ArgumentNullException");
            Checks.NotNull(CatchExact<ArgumentNullException>(() =>
                    DungeonBattleFlow.PrepareRandomBattle(null!, summary.Id, runner, 7)),
                "PrepareRandomBattle: null repo throws ArgumentNullException");
            Checks.NotNull(CatchExact<ArgumentNullException>(() =>
                    DungeonBattleFlow.PrepareRandomBattle(repo, summary.Id, null!, 7)),
                "PrepareRandomBattle: null runner throws ArgumentNullException");
            Checks.NotNull(CatchExact<ArgumentNullException>(() =>
                    DungeonBattleFlow.StartSession(null!)),
                "StartSession: null plan throws ArgumentNullException");

            // An unplaced cell resolves the "unknown" party id → the
            // MonsterStats party-id guard throws naming it.
            ArgumentException? unknownCell = CatchExact<ArgumentException>(() =>
                DungeonBattleFlow.PrepareTileBattle(repo, summary.Id, RunnerAt(tileDungeon, 1, 1), 7));
            Checks.NotNull(unknownCell, "an unplaced cell throws ArgumentException");
            Checks.True(unknownCell?.Message.Contains("unknown", StringComparison.Ordinal) == true,
                "the unknown-cell message names 'unknown'");

            // A "boss_" id naming an unknown boss.
            ArgumentException? unknownBoss = CatchExact<ArgumentException>(() =>
                DungeonBattleFlow.PrepareTileBattle(repo, summary.Id,
                    RunnerAt(MakeTileDungeon("crypt", 3, "boss_not_a_boss"), 2, 1), 7));
            Checks.NotNull(unknownBoss, "an unknown boss_ id throws ArgumentException");
            Checks.True(unknownBoss?.Message.Contains("not_a_boss", StringComparison.Ordinal) == true,
                "the unknown-boss message names the stripped boss id");

            // A "boss_" id belonging to another theme (frost boss in a crypt dungeon).
            ArgumentException? wrongThemeBoss = CatchExact<ArgumentException>(() =>
                DungeonBattleFlow.PrepareTileBattle(repo, summary.Id,
                    RunnerAt(MakeTileDungeon("crypt", 3, "boss_frost_mother"), 2, 1), 7));
            Checks.NotNull(wrongThemeBoss, "a wrong-theme boss_ id throws ArgumentException");
            Checks.True(wrongThemeBoss?.Message.Contains("frost_mother", StringComparison.Ordinal) == true,
                "the wrong-theme-boss message names the boss id");

            // An unknown dungeon theme propagates ThemeCatalog's
            // KeyNotFoundException through the random draw and the tile party.
            Checks.NotNull(CatchExact<KeyNotFoundException>(() =>
                    DungeonBattleFlow.PrepareRandomBattle(repo, summary.Id,
                        RunnerAt(MakeRandomDungeon("bogus", 3), 1, 1), 7)),
                "PrepareRandomBattle: unknown theme throws KeyNotFoundException");
            Checks.NotNull(CatchExact<KeyNotFoundException>(() =>
                    DungeonBattleFlow.PrepareTileBattle(repo, summary.Id,
                        RunnerAt(MakeTileDungeon("bogus", 3, "crypt_band0_vermin"), 2, 1), 7)),
                "PrepareTileBattle: unknown theme throws KeyNotFoundException");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Fixtures ----

    /// <summary>
    /// Hand-built 6×3 floor with an entrance 'E' and a monster 'M' cell at
    /// (2,1) carrying a monster_party feature for <paramref name="partyId"/>.
    /// </summary>
    private static DungeonFile MakeTileDungeon(string themeId, int level, string partyId) =>
        new(
            Id: "dg_battleflow_tile",
            Name: "Battle Flow Tile",
            ThemeId: themeId,
            Level: level,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors:
            [
                new FloorFile(0, 6, 3, "######\n#EM..#\n######", [
                    new FeatureEntry("monster_party", 2, 1, level, partyId, null),
                ]),
            ],
            Flags: []);

    /// <summary>
    /// Hand-built crypt boss floor: a monster_party feature at (3,1) carrying
    /// "boss_skeleton_warlord" and a monster-purpose FlagPlacement at (5,1)
    /// carrying "boss_bone_sovereign" (no feature — the placement fallback).
    /// </summary>
    private static DungeonFile MakeBossDungeon(int level) =>
        new(
            Id: "dg_battleflow_boss",
            Name: "Battle Flow Boss",
            ThemeId: "crypt",
            Level: level,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors:
            [
                new FloorFile(0, 8, 3, "########\n#E.M.Q.#\n########", [
                    new FeatureEntry("monster_party", 3, 1, level, "boss_skeleton_warlord", null),
                ]),
            ],
            Flags:
            [
                new FlagPlacement("slain_boss_fixture", "monster", 0, 5, 1, "boss_bone_sovereign"),
            ]);

    /// <summary>Hand-built 4×3 random-encounter floor (theme + level only matter to the draw).</summary>
    private static DungeonFile MakeRandomDungeon(string themeId, int level) =>
        new(
            Id: "dg_battleflow_random",
            Name: "Battle Flow Random",
            ThemeId: themeId,
            Level: level,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors: [new FloorFile(0, 4, 3, "####\n#E.#\n####", [])],
            Flags: []);

    /// <summary>
    /// A runner spawned over <paramref name="dungeon"/> then positioned at
    /// (<paramref name="x"/>, <paramref name="y"/>) on floor 0 (the hand
    /// fixture stands the party on the cell under test).
    /// </summary>
    private static DungeonRunner RunnerAt(DungeonFile dungeon, int x, int y) =>
        new(dungeon, DungeonState.Spawn(dungeon) with { X = x, Y = y });

    // ---- Session + comparison helpers ----

    /// <summary>
    /// Runs <see cref="DungeonBattleFlow.StartSession"/>'s session to
    /// completion under a scripted all-Attack policy naming the first enemy
    /// (the engine's seeded re-pick fallback handles the target once it
    /// falls), draining the log each turn — mirrors the T4.1 scene loop.
    /// </summary>
    private static BattleResult PlayAllAttack(DungeonBattlePlan plan)
    {
        BattleSession session = DungeonBattleFlow.StartSession(plan);
        string targetId = plan.Enemies[0].Id;
        List<BattleLogEntry> drained = [];
        while (true)
        {
            drained.AddRange(session.DrainNewEntries());
            if (session.Outcome is not null)
            {
                return new BattleResult(session.Outcome.Value, session.Round, drained, session.FinalState);
            }

            Checks.True(session.AwaitingPlayerInput,
                "while running, the session either awaits input or has finished");
            session.Submit(new BattleAction(BattleActionKind.Attack, targetId));
        }
    }

    /// <summary>Asserts the empty-active-party degenerate Defeat rule propagated.</summary>
    private static void CheckDegenerateDefeat(BattleSession session, string what)
    {
        Checks.NotNull(session.Outcome, $"{what}: the degenerate battle has an outcome");
        if (session.Outcome is null)
        {
            return;
        }

        Checks.Equal(BattleOutcome.Defeat, session.Outcome.Value,
            $"{what}: the engine's empty-party Defeat rule propagates");
        Checks.Equal(0, session.Round, $"{what}: 0 rounds played");
        Checks.True(!session.AwaitingPlayerInput, $"{what}: never awaits input");
        Checks.True(session.CurrentActor is null, $"{what}: no current actor");
        Checks.Equal(0, session.DrainNewEntries().Count, $"{what}: no log entries");
    }

    /// <summary>Asserts two plans are equal element-wise (seed, key, party, enemies).</summary>
    private static void CheckSamePlans(DungeonBattlePlan expected, DungeonBattlePlan actual, string what)
    {
        Checks.Equal(expected.BattleSeed, actual.BattleSeed, $"{what}: BattleSeed");
        Checks.Equal(expected.SourceTileKey, actual.SourceTileKey, $"{what}: SourceTileKey");
        CheckSameCombatants(expected.Party, actual.Party, $"{what}: Party");
        CheckSameCombatants(expected.Enemies, actual.Enemies, $"{what}: Enemies");
    }

    /// <summary>Asserts two combatant lists are equal record-by-record (Combatant is a record).</summary>
    private static void CheckSameCombatants(
        IReadOnlyList<Combatant> expected, IReadOnlyList<Combatant> actual, string what)
    {
        Checks.Equal(expected.Count, actual.Count, $"{what}: count");
        for (int i = 0; i < Math.Min(expected.Count, actual.Count); i++)
        {
            Checks.Equal(expected[i], actual[i], $"{what}: combatant {i}");
        }
    }

    /// <summary>Asserts two BattleResults are identical — outcome, rounds, log, FinalState.</summary>
    private static void CheckSameResult(BattleResult expected, BattleResult actual, string what)
    {
        Checks.Equal(expected.Outcome, actual.Outcome, $"{what}: outcome");
        Checks.Equal(expected.Rounds, actual.Rounds, $"{what}: rounds");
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

    /// <summary>The literal "byte-identical" check: equal serialized BattleResult JSON.</summary>
    private static void CheckByteIdentical(BattleResult expected, BattleResult actual, string what)
    {
        Checks.Equal(
            JsonSerializer.Serialize(expected),
            JsonSerializer.Serialize(actual),
            $"{what}: byte-identical BattleResult serialization");
    }

    /// <summary>
    /// Runs <paramref name="action"/> and returns the EXACT-type exception it
    /// threw, or null when nothing threw (the CombatFlowTests CatchExact idiom
    /// — a plain ArgumentException must not satisfy an ArgumentNullException
    /// check and vice versa); an unexpected exception propagates.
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

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — CampaignFactory creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode",
            "llm-rpg-dungeonbattleflow-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
