using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Combat;

// Composes dive battles from DungeonRunner tile triggers or random
// encounters into a deterministic DungeonBattlePlan. Each RNG consumer
// gets its own fresh SeededRng (never the session's BattleSeed stream);
// affixes roll on a separate stream keyed by a stable spawn index.
// A "boss_" tile party id denotes a single elite boss; random encounters
// consume no tile.

/// <summary>One composed dive battle: active party, enemies (band party or single boss), battle seed, and triggering tile key (null for random encounters).</summary>
public sealed record DungeonBattlePlan(
    IReadOnlyList<Combatant> Party,
    IReadOnlyList<Combatant> Enemies,
    long BattleSeed,
    string? SourceTileKey);

/// <summary>Composes dive battles from tile triggers or random encounters and starts sessions over them. Deterministic; only IO is the party read.</summary>
public static class DungeonBattleFlow
{
    private const string BossPartyPrefix = "boss_";

    // spawnIndex = StepsTaken * stride + enemy ordinal; party sizes < stride keep it unique per (step, ordinal).
    private const int SpawnIndexStride = 1024;

    /// <summary>Tile battle for the runner's current cell: active party vs. a boss (boss_ prefix) or a band party with a rolled size. applyAffixes rolls affixes on a separate stream.</summary>
    public static DungeonBattlePlan PrepareTileBattle(SaveRepository repo, string campaignId,
        DungeonRunner runner, long battleSeed, bool applyAffixes = false)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(runner);

        List<Combatant> party = LoadActiveParty(repo, campaignId);

        DungeonFile dungeon = runner.Dungeon;
        int floor = runner.FloorIndex;
        (int x, int y) = runner.Position;
        string partyId = runner.ResolveMonsterPartyId(x, y);

        IReadOnlyList<Combatant> enemies;
        if (partyId.StartsWith(BossPartyPrefix, StringComparison.Ordinal))
        {
            string bossId = partyId[BossPartyPrefix.Length..];
            enemies = MonsterStats.ForBoss(dungeon.ThemeId, bossId, dungeon.Level);
        }
        else
        {
            // Floor features carry no size; roll from a fresh stream so the session's stream is untouched.
            int size = LevelScaling.RollPartySize(new SeededRng(battleSeed));
            enemies = MonsterStats.ForParty(dungeon.ThemeId, partyId, dungeon.Level, size);
        }

        if (applyAffixes)
        {
            long campaignSeed = repo.ReadCampaignMeta(campaignId).Seed;
            enemies = RollAndApplyAffixes(enemies, dungeon.ThemeId, campaignSeed, runner.State.StepsTaken);
        }

        return new DungeonBattlePlan(
            Party: party,
            Enemies: enemies,
            BattleSeed: battleSeed,
            SourceTileKey: DungeonCells.CellKey(floor, x, y));
    }

    /// <summary>Random-encounter battle: draws a band party on a fresh stream seeded by drawSeed (which also becomes BattleSeed); consumes no tile.</summary>
    public static DungeonBattlePlan PrepareRandomBattle(SaveRepository repo, string campaignId,
        DungeonRunner runner, long drawSeed, bool applyAffixes = false)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(runner);

        List<Combatant> party = LoadActiveParty(repo, campaignId);

        DungeonFile dungeon = runner.Dungeon;
        (string partyId, int size) = DungeonEncounters.DrawParty(new SeededRng(drawSeed), dungeon);
        IReadOnlyList<Combatant> enemies =
            MonsterStats.ForParty(dungeon.ThemeId, partyId, dungeon.Level, size);

        if (applyAffixes)
        {
            long campaignSeed = repo.ReadCampaignMeta(campaignId).Seed;
            enemies = RollAndApplyAffixes(enemies, dungeon.ThemeId, campaignSeed, runner.State.StepsTaken);
        }

        return new DungeonBattlePlan(
            Party: party,
            Enemies: enemies,
            BattleSeed: drawSeed,
            SourceTileKey: null);
    }

    /// <summary>Starts a BattleSession over the plan (seed, party, enemies, optional item stock).</summary>
    public static BattleSession StartSession(DungeonBattlePlan plan, IReadOnlyList<InventoryItem>? items = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new BattleSession(new BattleRequest(plan.BattleSeed, plan.Party, plan.Enemies, Items: items));
    }

    /// <summary>Rolls and applies each enemy's affix stack (spawn index = triggerStep * stride + ordinal; Boss class only for bosses), storing up to two affix ids.</summary>
    private static IReadOnlyList<Combatant> RollAndApplyAffixes(
        IReadOnlyList<Combatant> enemies, string themeId, long campaignSeed, int triggerStep)
    {
        var affixed = new List<Combatant>(enemies.Count);
        for (int i = 0; i < enemies.Count; i++)
        {
            Combatant enemy = enemies[i];
            int spawnIndex = unchecked(triggerStep * SpawnIndexStride + i);
            AffixSpawnClass spawnClass = enemy.IsBoss ? AffixSpawnClass.Boss : AffixSpawnClass.Normal;
            IReadOnlyList<AffixDef> rolled = Affixes.Roll(themeId, campaignSeed, spawnIndex, spawnClass);
            Combatant applied = Affixes.Apply(enemy, rolled);
            affixed.Add(applied with
            {
                AffixId1 = rolled.Count > 0 ? rolled[0].Id : null,
                AffixId2 = rolled.Count > 1 ? rolled[1].Id : null,
            });
        }

        return affixed;
    }

    /// <summary>Projects the persisted active party (reserves sit out) into combatants, in roster order.</summary>
    private static List<Combatant> LoadActiveParty(SaveRepository repo, string campaignId)
    {
        PartyFile party = repo.ReadParty(campaignId);
        return [.. party.Active.Select(Combatant.FromCharacter)];
    }
}
