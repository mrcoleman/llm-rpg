using System.Text.Json;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for DungeonBattleFlow (M5 T1.5; spec §9 / §11.2 / §12.3 / §12.8,
// D5/D6, Phase 1 monster parties): the dive-battle composition bridge
// between DungeonRunner and BattleSession. Tile battles on an M cell use
// the persisted PartyRoster (MonsterStats.ForRoster, ids {partyId}_{i},
// HP/ATK/DEF scaled by LevelScaling's band multiplier) — composition is
// independent of battleSeed and StepsTaken; roster-less legacy cells fall
// back to a template lookup with a cell-hash-derived size within the
// template bounds. Boss tiles (roster or "boss_" prefix — feature or
// monster-placement fallback) compose ONE elite MonsterStats.ForBoss
// combatant (IsBoss, name from BossCatalog); random battles on v2
// dungeons consume the encounter pool at NextEncounterPoolIndex
// (ForRoster, null SourceTileKey), legacy dungeons fall back to
// DungeonEncounters.DrawParty;
// the party is always the persisted ACTIVE roster projected via
// Combatant.FromCharacter (reserves sit out); the same seed yields an
// equal plan and equal scripted session play (StartSession wires
// BattleRequest verbatim); an empty active party propagates the engine's
// degenerate Defeat rule; and the null/id guards throw naming the
// offending id. Assertions are invariants, API equality and bounds —
// never magic formula outputs (the CombatEngineTests/MonsterStatsTests
// precedent). Every test uses a Guid-named temp root under
// Path.GetTempPath()/opencode — the real data dir is never touched.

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
        RandomBattleConsumesPoolAtNextIndex();
        RandomBattleLegacyFallbackUsesDrawParty();
        PartyIsThePersistedActiveRoster();
        DeterminismOfPlanAndScriptedSession();
        EmptyActivePartyPropagatesDefeat();
        GuardsThrowNamingOffendingIds();
        PoiEncounterResolvesWithoutPlacement();
        PoiEncounterFallbackAndInvalidIdsAreGuarded();
        StoredAffixesResolveFromRoster();
    }

    /// <summary>
    /// Tile battle on an M cell with a persisted roster: enemies equal
    /// <see cref="MonsterStats.ForRoster"/> for the roster (ids
    /// <c>{partyId}_{i}</c>), SourceTileKey is the current cell key, and
    /// composition is identical for any battleSeed / StepsTaken. A
    /// roster-less legacy cell falls back to a cell-hash size within the
    /// template bounds, also seed/step-independent. The same tile at a
    /// higher level band scales HP/ATK/DEF by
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

            PartyRoster roster = lowRunner.ResolvePartyRoster(2, 1)!;
            Checks.NotNull(roster, "tile battle: the fixture carries a persisted roster");
            Checks.Equal(partyId, roster.TemplateId, "tile battle: roster template is the fixture party");
            int expectedSize = roster.Members.Count;
            Checks.Equal(expectedSize, plan.Enemies.Count,
                "tile battle: the roster size sets the enemy count");

            IReadOnlyList<Combatant> expected = MonsterStats.ForRoster("crypt", roster, 3);
            CheckSameCombatants(expected, plan.Enemies,
                "tile battle: enemies equal MonsterStats.ForRoster at the dungeon theme/level");
            CheckSameCombatants(
                MonsterStats.ForParty("crypt", partyId, 3, expectedSize), plan.Enemies,
                "tile battle: a species-cycled roster composes exactly like ForParty");
            for (int i = 0; i < plan.Enemies.Count; i++)
            {
                Combatant enemy = plan.Enemies[i];
                Checks.Equal($"{partyId}_{i}", enemy.Id, $"tile battle enemy[{i}]: id is {{partyId}}_{{i}}");
                Checks.True(!enemy.IsPlayer, $"tile battle enemy[{i}]: not a player");
                Checks.True(!enemy.IsBoss, $"tile battle enemy[{i}]: a band party member is not a boss");
            }

            // Identity invariant: different battleSeeds and different
            // StepsTaken give identical enemies (composition is roster-
            // derived; the seed only feeds the session).
            for (long seed = 1; seed <= 100; seed++)
            {
                DungeonBattlePlan swept = DungeonBattleFlow.PrepareTileBattle(repo, summary.Id, lowRunner, seed);
                CheckSameCombatants(plan.Enemies, swept.Enemies,
                    $"seed {seed}: roster enemies identical across battleSeeds");
            }
            DungeonBattlePlan stepped = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(lowDungeon, 2, 1, stepsTaken: 42), battleSeed);
            CheckSameCombatants(plan.Enemies, stepped.Enemies,
                "StepsTaken does not change roster-derived enemies");

            // Legacy fallback: a roster-less feature derives a size within
            // the template bounds from the cell hash, also seed/step-stable.
            // Affixes roll keyed on dungeon.Seed + cell hash (Phase 4
            // legacy path), so enemies are base-shaped over ForParty with
            // non-negative bonuses and resolvable carriers, not equal.
            DungeonFile legacyDungeon = MakeLegacyTileDungeon("crypt", 3, partyId);
            DungeonBattlePlan legacy = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(legacyDungeon, 2, 1), battleSeed);
            PartyDef template = ThemeCatalog.ById("crypt").Bands
                .SelectMany(b => b.Parties).Single(p => p.Id == partyId);
            Checks.Between(legacy.Enemies.Count, template.MinSize, template.MaxSize,
                "legacy tile: enemy count lies within the template bounds");
            CheckSameBaseCombatants(
                MonsterStats.ForParty("crypt", partyId, 3, legacy.Enemies.Count), legacy.Enemies,
                "legacy tile: enemies are base-shaped over ForParty at the derived size");
            DungeonBattlePlan legacyStepped = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(legacyDungeon, 2, 1, stepsTaken: 9), 999);
            CheckSameCombatants(legacy.Enemies, legacyStepped.Enemies,
                "legacy tile: enemies identical across battleSeed and StepsTaken");

            // §12.3 band scaling: the same tile at a scaled level has the
            // multiplied Hp/Atk/Def (level 3 ×1.0 → level 12 ×1.6) and the
            // flat fields unchanged — MonsterStats applies StatMultiplier.
            DungeonFile scaledDungeon = MakeTileDungeon("crypt", 12, partyId);
            DungeonBattlePlan scaled = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(scaledDungeon, 2, 1), battleSeed);
            Checks.Equal(expectedSize, scaled.Enemies.Count,
                "scaled tile: the roster size is independent of the dungeon level");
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
            // No roster on the placement: legacy cell-hash affix roll
            // (Phase 4 legacy path) — base-shaped over ForBoss.
            CheckSameBaseCombatants(MonsterStats.ForBoss("crypt", "bone_sovereign", 15), fromPlacement.Enemies,
                "boss tile (placement): base-shaped over MonsterStats.ForBoss at the dungeon theme/level");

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
    /// Phase 3 random battle (v2 pool): enemies are
    /// <see cref="MonsterStats.ForRoster"/> for the pool entry at the
    /// runner's <see cref="DungeonState.NextEncounterPoolIndex"/>,
    /// SourceTileKey is null (no tile consumed), the battleSeed becomes the
    /// plan's BattleSeed, and composition is identical across battleSeeds
    /// (identity invariant — <see cref="DungeonEncounters.DrawParty"/> is
    /// never consulted for a v2 pool, so enemies do not track the seed).
    /// </summary>
    private static void RandomBattleConsumesPoolAtNextIndex()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            DungeonFile dungeon = MakePoolDungeon("crypt", 3);
            PartyRoster first = dungeon.EncounterPool![0];
            PartyRoster second = dungeon.EncounterPool[1];

            for (long seed = 1; seed <= 30; seed++)
            {
                DungeonBattlePlan plan = DungeonBattleFlow.PrepareRandomBattle(
                    repo, summary.Id, RunnerAt(dungeon, 1, 1), seed);
                Checks.True(plan.SourceTileKey is null,
                    $"pool seed {seed}: SourceTileKey is null (no tile consumed)");
                Checks.Equal(seed, plan.BattleSeed,
                    $"pool seed {seed}: the battle seed is the plan's BattleSeed");
                CheckSameCombatants(
                    MonsterStats.ForRoster("crypt", first, 3),
                    plan.Enemies,
                    $"pool seed {seed}: enemies are pool[0] via ForRoster (DrawParty not consulted)");
            }

            DungeonBattlePlan atOne = DungeonBattleFlow.PrepareRandomBattle(
                repo, summary.Id, RunnerAt(dungeon, 1, 1, nextEncounterPoolIndex: 1), 42);
            CheckSameCombatants(
                MonsterStats.ForRoster("crypt", second, 3),
                atOne.Enemies,
                "pool index 1: enemies are pool[1] via ForRoster");
            DungeonBattlePlan atOneOtherSeed = DungeonBattleFlow.PrepareRandomBattle(
                repo, summary.Id, RunnerAt(dungeon, 1, 1, stepsTaken: 9, nextEncounterPoolIndex: 1), 999);
            CheckSameCombatants(atOne.Enemies, atOneOtherSeed.Enemies,
                "pool index 1: enemies identical across battleSeed and StepsTaken");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Phase 3 legacy fallback: a dungeon with no pool (FormatVersion 1)
    /// still honors <see cref="DungeonEncounters.DrawParty"/>'s party id +
    /// size (enemies equal <see cref="MonsterStats.ForParty"/>), and a v2
    /// dungeon with an empty pool falls back the same way.
    /// </summary>
    private static void RandomBattleLegacyFallbackUsesDrawParty()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            DungeonFile legacy = MakeRandomDungeon("ember", 15);
            Checks.Equal(1, legacy.FormatVersion, "legacy fixture: FormatVersion 1");
            Checks.True(legacy.EncounterPool is null, "legacy fixture: no encounter pool");
            HashSet<string> partiesSeen = new(StringComparer.Ordinal);
            for (long seed = 1; seed <= 30; seed++)
            {
#pragma warning disable CS0618 // legacy fallback under test
                (string partyId, int size) = DungeonEncounters.DrawParty(new SeededRng(seed), legacy);
#pragma warning restore CS0618
                DungeonBattlePlan plan = DungeonBattleFlow.PrepareRandomBattle(
                    repo, summary.Id, RunnerAt(legacy, 1, 1), seed);
                Checks.True(plan.SourceTileKey is null,
                    $"legacy seed {seed}: SourceTileKey is null (no tile consumed)");
                Checks.Equal(seed, plan.BattleSeed,
                    $"legacy seed {seed}: the battle seed is the plan's BattleSeed");
                Checks.Equal(size, plan.Enemies.Count,
                    $"legacy seed {seed}: DrawParty's size is honored");
                // Phase 4 legacy path: affixes roll keyed on
                // dungeon.Seed + battleSeed, so enemies are
                // base-shaped over ForParty, not equal.
                CheckSameBaseCombatants(
                    MonsterStats.ForParty("ember", partyId, 15, size),
                    plan.Enemies,
                    $"legacy seed {seed}: enemies are base-shaped over ForParty(drawn party, theme, level, size)");
                partiesSeen.Add(partyId);
            }
            Checks.True(partiesSeen.Count > 1,
                "legacy random battles vary the drawn party across seeds");

            // v2 with an empty pool also falls back to the legacy draw.
            DungeonFile emptyPool = legacy with { EncounterPool = Array.Empty<PartyRoster>(), FormatVersion = 2 };
#pragma warning disable CS0618 // legacy fallback under test
            (string emptyPartyId, int emptySize) = DungeonEncounters.DrawParty(new SeededRng(7), emptyPool);
#pragma warning restore CS0618
            DungeonBattlePlan emptyPlan = DungeonBattleFlow.PrepareRandomBattle(
                repo, summary.Id, RunnerAt(emptyPool, 1, 1), 7);
            CheckSameBaseCombatants(
                MonsterStats.ForParty("ember", emptyPartyId, 15, emptySize),
                emptyPlan.Enemies,
                "v2 empty pool: falls back to the DrawParty draw (legacy affix roll)");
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

    /// <summary>
    /// Issue #9: a POI ('P') cell with an encounter but NO monster_party
    /// feature and NO flag placement — <see cref="DungeonRunner.ResolveMonsterPartyId"/>
    /// returns "unknown" there, so <see cref="DungeonBattleFlow.PrepareTileBattle"/>
    /// would throw. <see cref="DungeonBattleFlow.ResolvePoiPartyId"/> must
    /// use <c>poi.Encounter</c> instead, and
    /// <see cref="DungeonBattleFlow.PreparePoiBattle"/> must compose the
    /// same band party / boss <see cref="MonsterStats"/> would.
    /// </summary>
    private static void PoiEncounterResolvesWithoutPlacement()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            DungeonFile dungeon = MakePoiDungeon("crypt", 3);
            DungeonRunner runner = RunnerAt(dungeon, 2, 1);
            Checks.Equal("unknown", runner.ResolveMonsterPartyId(2, 1),
                "poi fixture: no feature/placement → ResolveMonsterPartyId is \"unknown\"");

            const string partyId = "crypt_band0_vermin";
            Checks.Equal(partyId, DungeonBattleFlow.ResolvePoiPartyId(runner, partyId),
                "poi: the encounter id is used even with no placement");

            DungeonBattlePlan plan = DungeonBattleFlow.PreparePoiBattle(
                repo, summary.Id, runner, 4242, partyId);
            Checks.Equal("0:2,1", plan.SourceTileKey,
                "poi battle: SourceTileKey is the POI cell key");
            // No placement roster: legacy cell-hash fallback — size within
            // the template bounds, identical across battleSeeds/StepsTaken.
            // Phase 4 legacy path rolls affixes keyed on dungeon.Seed +
            // cell hash, so enemies are base-shaped over ForParty.
            PartyDef template = ThemeCatalog.ById("crypt").Bands
                .SelectMany(b => b.Parties).Single(p => p.Id == partyId);
            Checks.Between(plan.Enemies.Count, template.MinSize, template.MaxSize,
                "poi battle: enemy count lies within the template bounds");
            CheckSameBaseCombatants(MonsterStats.ForParty("crypt", partyId, 3, plan.Enemies.Count), plan.Enemies,
                "poi battle: enemies are base-shaped over MonsterStats.ForParty for the encounter id");
            DungeonBattlePlan poiStepped = DungeonBattleFlow.PreparePoiBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1, stepsTaken: 17), 999, partyId);
            CheckSameCombatants(plan.Enemies, poiStepped.Enemies,
                "poi battle: enemies identical across battleSeed and StepsTaken");

            // A boss encounter likewise resolves without a placement.
            Checks.Equal("boss_skeleton_warlord",
                DungeonBattleFlow.ResolvePoiPartyId(runner, "boss_skeleton_warlord"),
                "poi: a boss_ encounter id is used without a placement");
            DungeonBattlePlan bossPlan = DungeonBattleFlow.PreparePoiBattle(
                repo, summary.Id, runner, 4242, "boss_skeleton_warlord");
            Checks.Equal(1, bossPlan.Enemies.Count, "poi boss battle: ONE elite combatant");
            CheckSameBaseCombatants(MonsterStats.ForBoss("crypt", "skeleton_warlord", 3), bossPlan.Enemies,
                "poi boss battle: enemies are base-shaped over MonsterStats.ForBoss for the encounter id");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Issue #9 guards: a null/empty POI encounter falls back to the cell's
    /// feature/placement id (and "unknown" there yields null, not a battle);
    /// a present-but-invalid encounter (unknown party, unknown boss,
    /// wrong-theme boss, unknown theme) yields null and does NOT fall back
    /// to a valid placement; <see cref="DungeonBattleFlow.PreparePoiBattle"/>
    /// rejects a null/empty party id.
    /// </summary>
    private static void PoiEncounterFallbackAndInvalidIdsAreGuarded()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            // No placement at all: null/empty encounter → "unknown" → null.
            DungeonRunner unplaced = RunnerAt(MakePoiDungeon("crypt", 3), 2, 1);
            Checks.True(DungeonBattleFlow.ResolvePoiPartyId(unplaced, null) is null,
                "poi guard: null encounter + no placement → null (no battle)");
            Checks.True(DungeonBattleFlow.ResolvePoiPartyId(unplaced, "") is null,
                "poi guard: empty encounter + no placement → null (no battle)");
            Checks.True(DungeonBattleFlow.ResolvePoiPartyId(unplaced, "  ") is null,
                "poi guard: whitespace encounter + no placement → null (no battle)");

            // Placement fallback when the encounter is null/empty.
            DungeonFile placed = MakePoiDungeon("crypt", 3,
                new FlagPlacement("poi_fixture", "poi", 0, 2, 1, "crypt_band0_vermin"));
            DungeonRunner placedRunner = RunnerAt(placed, 2, 1);
            Checks.Equal("crypt_band0_vermin",
                DungeonBattleFlow.ResolvePoiPartyId(placedRunner, null),
                "poi fallback: null encounter uses the poi placement's party id");
            Checks.Equal("crypt_band0_vermin",
                DungeonBattleFlow.ResolvePoiPartyId(placedRunner, ""),
                "poi fallback: empty encounter uses the poi placement's party id");

            // The encounter is authoritative over a differing placement.
            Checks.Equal("crypt_band0_goblins",
                DungeonBattleFlow.ResolvePoiPartyId(placedRunner, "crypt_band0_goblins"),
                "poi: a valid encounter wins over the placement's party id");

            // Invalid encounters yield null and never fall back.
            Checks.True(DungeonBattleFlow.ResolvePoiPartyId(placedRunner, "not_a_party") is null,
                "poi guard: unknown party encounter → null, no placement fallback");
            Checks.True(DungeonBattleFlow.ResolvePoiPartyId(placedRunner, "boss_not_a_boss") is null,
                "poi guard: unknown boss encounter → null, no placement fallback");
            Checks.True(DungeonBattleFlow.ResolvePoiPartyId(placedRunner, "boss_frost_mother") is null,
                "poi guard: wrong-theme boss encounter → null, no placement fallback");
            Checks.True(DungeonBattleFlow.ResolvePoiPartyId(placedRunner, "unknown") is null,
                "poi guard: literal \"unknown\" encounter → null");

            // Unknown dungeon theme: resolution degrades to null instead of
            // propagating ThemeCatalog's KeyNotFoundException.
            DungeonRunner bogusTheme = RunnerAt(MakePoiDungeon("bogus", 3), 2, 1);
            Checks.True(DungeonBattleFlow.ResolvePoiPartyId(bogusTheme, "crypt_band0_vermin") is null,
                "poi guard: unknown theme → null, no throw");

            Checks.NotNull(CatchExact<ArgumentException>(() =>
                    DungeonBattleFlow.PreparePoiBattle(repo, summary.Id, unplaced, 7, "")),
                "PreparePoiBattle: empty party id throws ArgumentException");
            Checks.NotNull(CatchExact<ArgumentNullException>(() =>
                    DungeonBattleFlow.PreparePoiBattle(repo, summary.Id, unplaced, 7, null!)),
                "PreparePoiBattle: null party id throws ArgumentNullException");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Phase 4 stored-affix resolution: a roster carrying explicit
    /// AffixIds composes enemies equal to
    /// <see cref="Affixes.ApplyByIds"/> over <see cref="MonsterStats.ForRoster"/>
    /// with each member's stored ids (empty list = unmodified, carriers
    /// cleared), identical across battleSeed and StepsTaken — no
    /// battle-time roll and no <c>applyAffixes</c> switch.
    /// </summary>
    private static void StoredAffixesResolveFromRoster()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            const string partyId = "crypt_band0_vermin";
            PartyDef template = ThemeCatalog.ById("crypt").Bands
                .SelectMany(b => b.Parties).Single(p => p.Id == partyId);
            PartyRoster roster = new("f0_2_1", partyId, 3,
            [
                new RosterMember(template.Species[0], false, ["infernal"]),
                new RosterMember(template.Species[1 % template.Species.Count], false, []),
                new RosterMember(template.Species[2 % template.Species.Count], false, ["brute", "swift"]),
            ]);
            DungeonFile dungeon = new(
                Id: "dg_battleflow_stored_affixes",
                Name: "Stored Affixes",
                ThemeId: "crypt",
                Level: 3,
                Seed: 4242,
                EncounterRate: 12,
                CreatedDay: 1,
                Status: "accessible",
                Floors:
                [
                    new FloorFile(0, 6, 3, "######\n#EM..#\n######", [
                        new FeatureEntry("monster_party", 2, 1, 3, partyId, null, Roster: roster),
                    ]),
                ],
                Flags: []);

            DungeonBattlePlan plan = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1), 111);
            IReadOnlyList<Combatant> baseEnemies = MonsterStats.ForRoster("crypt", roster, 3);
            Checks.Equal(roster.Members.Count, plan.Enemies.Count, "stored affixes: one enemy per member");
            for (int i = 0; i < plan.Enemies.Count; i++)
            {
                Checks.Equal(Affixes.ApplyByIds(baseEnemies[i], roster.Members[i].AffixIds),
                    plan.Enemies[i],
                    $"stored affixes: enemy {i} equals ApplyByIds(base, stored AffixIds)");
            }
            Checks.Equal("infernal", plan.Enemies[0].AffixId1, "stored affixes: enemy 0 carries infernal");
            Checks.True(plan.Enemies[1].AffixId1 is null && plan.Enemies[1].AffixId2 is null,
                "stored affixes: empty-list member stays unmodified");
            Checks.Equal("brute", plan.Enemies[2].AffixId1, "stored affixes: enemy 2 first id is brute");
            Checks.Equal("swift", plan.Enemies[2].AffixId2, "stored affixes: enemy 2 second id is swift");

            DungeonBattlePlan stepped = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, 2, 1, stepsTaken: 99), 999);
            CheckSameCombatants(plan.Enemies, stepped.Enemies,
                "stored affixes: enemies identical across battleSeed and StepsTaken");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Fixtures ----

    /// <summary>
    /// Hand-built 6×3 floor with an entrance 'E' and a point-of-interest
    /// 'P' cell at (2,1), carrying NO feature — optionally a
    /// <paramref name="placement"/> flag placement for that cell.
    /// </summary>
    private static DungeonFile MakePoiDungeon(string themeId, int level, FlagPlacement? placement = null) =>
        new(
            Id: "dg_battleflow_poi",
            Name: "Battle Flow POI",
            ThemeId: themeId,
            Level: level,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors:
            [
                new FloorFile(0, 6, 3, "######\n#EP..#\n######", []),
            ],
            Flags: placement is null ? [] : [placement]);

    /// <summary>
    /// Hand-built 6×3 floor with an entrance 'E' and a monster 'M' cell at
    /// (2,1) carrying a monster_party feature for <paramref name="partyId"/>.
    /// Real normal-party templates get a persisted 3-member species-cycled
    /// roster (instance <c>f0_2_1</c>); <c>boss_</c> / unknown ids stay
    /// roster-less legacy fixtures.
    /// </summary>
    private static DungeonFile MakeTileDungeon(string themeId, int level, string partyId)
    {
        PartyRoster? roster = null;
        try
        {
            PartyDef? template = ThemeCatalog.ById(themeId).Bands
                .SelectMany(b => b.Parties).FirstOrDefault(p => p.Id == partyId);
            if (template is not null)
            {
                roster = new PartyRoster($"f0_2_1", partyId, level,
                    Enumerable.Range(0, 3).Select(i =>
                        new RosterMember(template.Species[i % template.Species.Count], IsBoss: false)).ToArray());
            }
        }
        catch (KeyNotFoundException)
        {
            // Unknown theme fixture: legacy feature only.
        }
        return new(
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
                    new FeatureEntry("monster_party", 2, 1, level, partyId, null, Roster: roster),
                ]),
            ],
            Flags: []);
    }

    /// <summary>Same shape as <see cref="MakeTileDungeon"/> but with NO
    /// roster — the legacy fallback fixture.</summary>
    private static DungeonFile MakeLegacyTileDungeon(string themeId, int level, string partyId) =>
        new(
            Id: "dg_battleflow_legacy",
            Name: "Battle Flow Legacy Tile",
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
                    new FeatureEntry("monster_party", 3, 1, level, "boss_skeleton_warlord", null,
                        Roster: new PartyRoster("f0_3_1", "boss_skeleton_warlord", level,
                            [new RosterMember("Skeleton Warlord", IsBoss: true)])),
                ]),
            ],
            Flags:
            [
                new FlagPlacement("slain_boss_fixture", "monster", 0, 5, 1, "boss_bone_sovereign"),
            ]);

    /// <summary>Hand-built v2 random-encounter dungeon with a two-entry
    /// encounter pool (vermin ×3, goblins ×2) — pool consumption fixtures.</summary>
    private static DungeonFile MakePoolDungeon(string themeId, int level) =>
        new(
            Id: "dg_battleflow_pool",
            Name: "Battle Flow Pool",
            ThemeId: themeId,
            Level: level,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors: [new FloorFile(0, 4, 3, "####\n#E.#\n####", [])],
            Flags: [],
            EncounterPool:
            [
                new PartyRoster("enc_0", "crypt_band0_vermin", level,
                    [
                        new RosterMember("giant_rat", false),
                        new RosterMember("cave_bat", false),
                        new RosterMember("giant_rat", false),
                    ]),
                new PartyRoster("enc_1", "crypt_band0_goblins", level,
                    [
                        new RosterMember("crypt_goblin", false),
                        new RosterMember("cave_spider", false),
                    ]),
            ],
            FormatVersion: 2);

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
    private static DungeonRunner RunnerAt(DungeonFile dungeon, int x, int y, int stepsTaken = 0,
        int nextEncounterPoolIndex = 0) =>
        new(dungeon, DungeonState.Spawn(dungeon) with
        {
            X = x, Y = y, StepsTaken = stepsTaken,
            NextEncounterPoolIndex = nextEncounterPoolIndex,
        });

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

    /// <summary>Legacy-affix shape check: the affixed enemies keep the
    /// base <paramref name="expected"/> combatants' identity (id, name,
    /// flags), carry only non-negative affix bonuses (stats and the
    /// fire/ice/volt/holy/dark resistances never drop below base), and
    /// any AffixId1/AffixId2 carrier resolves via <see cref="Affixes.Find"/>.
    /// Used for roster-less legacy composition, where the affix roll is
    /// keyed on dungeon.Seed + cell hash, not stored.</summary>
    private static void CheckSameBaseCombatants(
        IReadOnlyList<Combatant> expected, IReadOnlyList<Combatant> actual, string what)
    {
        Checks.Equal(expected.Count, actual.Count, $"{what}: count");
        for (int i = 0; i < Math.Min(expected.Count, actual.Count); i++)
        {
            Checks.Equal(expected[i].Id, actual[i].Id, $"{what}: combatant {i} id");
            Checks.Equal(expected[i].Name, actual[i].Name, $"{what}: combatant {i} name");
            Checks.Equal(expected[i].IsPlayer, actual[i].IsPlayer, $"{what}: combatant {i} IsPlayer");
            Checks.Equal(expected[i].IsBoss, actual[i].IsBoss, $"{what}: combatant {i} IsBoss");
            Checks.True(actual[i].Hp >= expected[i].Hp && actual[i].MaxHp >= expected[i].MaxHp
                    && actual[i].Atk >= expected[i].Atk && actual[i].Def >= expected[i].Def
                    && actual[i].Crt >= expected[i].Crt && actual[i].Eva >= expected[i].Eva
                    && actual[i].Agi >= expected[i].Agi,
                $"{what}: combatant {i} affix bonuses are non-negative over base");
            Checks.True(actual[i].Resistances.Fire >= expected[i].Resistances.Fire
                    && actual[i].Resistances.Ice >= expected[i].Resistances.Ice
                    && actual[i].Resistances.Volt >= expected[i].Resistances.Volt
                    && actual[i].Resistances.Holy >= expected[i].Resistances.Holy
                    && actual[i].Resistances.Dark >= expected[i].Resistances.Dark,
                $"{what}: combatant {i} affix resistances are non-negative over base");
            if (actual[i].AffixId1 is not null)
            {
                Checks.NotNull(Affixes.Find(actual[i].AffixId1),
                    $"{what}: combatant {i} AffixId1 '{actual[i].AffixId1}' resolves");
            }
            if (actual[i].AffixId2 is not null)
            {
                Checks.NotNull(Affixes.Find(actual[i].AffixId2),
                    $"{what}: combatant {i} AffixId2 '{actual[i].AffixId2}' resolves");
            }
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
