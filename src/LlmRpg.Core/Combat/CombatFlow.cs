using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Combat;

// Headless battle: load party/inventory, run the engine, apply the §9 outcome (victory XP split / defeat penalty / fled), and persist party + inventory. Reward RNG uses a fresh SeededRng(battleSeed) so it never interferes with battle rolls.

/// <summary>One active party member who gained at least one level during a battle's victory XP resolution. PreviousLevel is the level before Progression.GrantExp and NewLevel is the resulting level (which may exceed PreviousLevel by more than one for a large XP grant).</summary>
public record CharacterLevelUp(
    string CharacterId,
    string Name,
    int PreviousLevel,
    int NewLevel);

/// <summary>The outcome of one CombatFlow.RunBattle battle: the Outcome, the victory payout (Rewards — null on Defeat/Fled; the TOTAL xp pool, D9's equal split is already applied to Party), the gold spent on the total-party-wipe penalty (GoldPenalty — 0 except on Defeat, D8) and the persisted Party / Inventory exactly as written to party.json / inventory.json (the active members' Hp/Tp come from the engine's FinalState — a dead member persists Hp 0).</summary>
public record CombatFlowResult(
    BattleOutcome Outcome,
    BattleRewards? Rewards,
    int GoldPenalty,
    PartyFile Party,
    InventoryFile Inventory)
{
    /// <summary>Active party members who leveled up on this victory, in party order; empty on Defeat/Fled or when nobody crossed a level threshold.</summary>
    public IReadOnlyList<CharacterLevelUp> LevelUps { get; init; } = [];
}

/// <summary>The headless campaign-integrated battle flow (spec §9 resolution line / §5.2 save layout, D8/D9): RunBattle loads the persisted party + inventory, runs the engine over the combatants under the placeholder always-attack-first-living-enemy policy, applies the §9 resolution (victory: D9 equal xp split + gold + loot; defeat: the 10% TPK gold penalty — D8; fled: nothing) and persists party.json + inventory.json atomically. Dungeon files are never written and no autosave trigger fires here.</summary>
public static class CombatFlow
{
    /// <summary>Runs one battle end-to-end: load the persisted party + inventory, project the ACTIVE members into combatants (the guild reserves sit out), build the enemy party via MonsterStats.ForParty, simulate with CombatEngine.Simulate under the placeholder always-attack policy, then delegate the outcome resolution, FinalState overlay and persistence verbatim to (an interactive BattleSession reuses the exact same branch).</summary>
    /// <exception cref="ArgumentNullException">repo is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentException">campaignId is bad (the repository guard), or partyId does not belong to themeId, or size &lt; 1 (the MonsterStats guards — the message names the offending id/value), or a combatant Id repeats across the projected party and the generated enemies (CombatEngine.Simulate's uniqueness invariant — the message names the duplicate).</exception>
    /// <exception cref="KeyNotFoundException">Unknown themeId — ThemeCatalog.ById's exception propagates.</exception>
    /// <exception cref="FileNotFoundException">The campaign's party.json or inventory.json is missing (the repository reader's documented behavior).</exception>
    /// <exception cref="ArgumentOutOfRangeException">dungeonLevel is &lt; 1 on the victory path (CombatRewards.ForVictory's guard).</exception>
    public static CombatFlowResult RunBattle(SaveRepository repo, string campaignId,
        string themeId, string partyId, int dungeonLevel, int size, long battleSeed)
    {
        ArgumentNullException.ThrowIfNull(repo);

        PartyFile party = repo.ReadParty(campaignId);

        List<Combatant> partyCombatants = [.. party.Active.Select(Combatant.FromCharacter)];
        IReadOnlyList<Combatant> enemies =
            MonsterStats.ForParty(themeId, partyId, dungeonLevel, size);

        BattleResult result = CombatEngine.Simulate(
            new BattleRequest(battleSeed, partyCombatants, enemies),
            AlwaysAttackFirstLivingEnemy);

        return ResolveOutcome(repo, campaignId, themeId, dungeonLevel, result, battleSeed);
    }

    /// <summary>Applies the §9 outcome resolution to a finished battle result and persists party.json + inventory.json atomically — the victory/defeat/fled branches, the FinalState Hp/Tp overlay and the writes, shared verbatim by RunBattle and the interactive BattleSession flow so rewards, penalty and persistence are identical.</summary>
    /// <exception cref="ArgumentNullException">repo or result is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentException">campaignId is bad (the repository guard).</exception>
    /// <exception cref="KeyNotFoundException">Unknown themeId on the victory path — ThemeCatalog.ById's exception propagates.</exception>
    /// <exception cref="ArgumentOutOfRangeException">dungeonLevel is &lt; 1 on the victory path (CombatRewards.ForVictory's guard).</exception>
    /// <exception cref="FileNotFoundException">The campaign's party.json or inventory.json is missing (the repository reader's documented behavior).</exception>
    public static CombatFlowResult ResolveOutcome(SaveRepository repo, string campaignId,
        string themeId, int dungeonLevel, BattleResult result, long battleSeed)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(result);

        PartyFile party = repo.ReadParty(campaignId);
        InventoryFile inventory = repo.ReadInventory(campaignId);

        if (result.ConsumedItems is { Count: > 0 } consumedItems)
        {
            foreach (InventoryItem consumed in consumedItems)
            {
                inventory = InventoryOps.RemoveItem(inventory, consumed.ItemId, consumed.Qty);
            }
        }

        List<Character> updatedActive;
        BattleRewards? rewards = null;
        int goldPenalty = 0;
        var levelUps = new List<CharacterLevelUp>();

        if (result.Outcome == BattleOutcome.Victory)
        {
            string? bossId = result.FinalState
                .FirstOrDefault(c => !c.IsPlayer && c.IsBoss)?.Id;
            var rewardRng = new SeededRng(battleSeed);
            rewards = bossId is null
                ? CombatRewards.ForVictory(themeId, dungeonLevel, rewardRng)
                : CombatRewards.ForBossVictory(themeId, bossId, dungeonLevel, rewardRng);

            // Affix bonus loot on the SAME reward stream AFTER the
            int defeatedAffixCount = CountDefeatedEnemyAffixes(result.FinalState);
            if (defeatedAffixCount > 0)
            {
                rewards = CombatRewards.ApplyAffixBonusLoot(themeId, rewards, rewardRng, defeatedAffixCount);
            }

            int perMember = rewards.Xp / party.Active.Count;
            var leveled = new List<Character>(party.Active.Count);
            foreach (Character member in party.Active)
            {
                Character afterXp = Progression.GrantExp(member, perMember);
                if (afterXp.Level > member.Level)
                {
                    levelUps.Add(new CharacterLevelUp(
                        member.Id, member.Name, member.Level, afterXp.Level));
                }
                leveled.Add(afterXp);
            }

            inventory = InventoryOps.ApplyRewards(inventory, rewards.Gold, rewards.Shards, rewards.Items);
            updatedActive = OverlayFinalStatePools(leveled, result.FinalState);
        }
        else if (result.Outcome == BattleOutcome.Defeat)
        {
            goldPenalty = CombatRewards.TpkPenaltyGold(inventory.Gold);
            inventory = InventoryOps.SpendGold(inventory, goldPenalty);
            updatedActive = OverlayFinalStatePools(party.Active, result.FinalState);
        }
        else
        {
            updatedActive = OverlayFinalStatePools(party.Active, result.FinalState);
        }

        PartyFile updatedParty = party with { Active = updatedActive };
        repo.WriteParty(campaignId, updatedParty);
        repo.WriteInventory(campaignId, inventory);

        return new CombatFlowResult(result.Outcome, rewards, goldPenalty, updatedParty, inventory)
        {
            LevelUps = levelUps,
        };
    }

    /// <summary>The PLACEHOLDER party policy: always attack the FIRST living enemy. The engine never calls the policy when its side is empty (the end conditions stop the battle the instant one is met), so LivingEnemies[0] is always safe here.</summary>
    private static BattleAction AlwaysAttackFirstLivingEnemy(BattleContext context) =>
        new(BattleActionKind.Attack, context.LivingEnemies[0].Id);

    /// <summary>Counts the affixes carried by the DEFEATED enemy combatants in finalState: enemy (non-player) records with Hp ≤ 0, summing their AffixId1/AffixId2 carriers. 0 when no defeated enemy carried an affix (the zero-draw path).</summary>
    private static int CountDefeatedEnemyAffixes(IReadOnlyList<Combatant> finalState)
    {
        int count = 0;
        foreach (Combatant combatant in finalState)
        {
            if (combatant.IsPlayer || combatant.Hp > 0)
            {
                continue;
            }

            if (combatant.AffixId1 is not null)
            {
                count++;
            }

            if (combatant.AffixId2 is not null)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Overlays the engine's FinalState Hp/Tp onto the active members: each member is mapped to its combatant snapshot BY Id (robust — the FinalState order is Party-then-Enemies, so the first active.Count entries correspond to the members in order, and the roster ids are unique). The persisted Hp is CLAMPED to Math.Max(0, Hp) — the engine's dead = Hp ≤ 0 may overshoot below 0 and a fallen member persists Hp 0 (the card's defeat note; D8); Tp persists as-is. Production FinalStates come from Simulate / BattleSession, which enforce unique Ids at battle construction; ResolveOutcome is also public, so a hand-built FinalState carrying two snapshots for one member's Id is rejected here rather than silently overlaying the first match.</summary>
    /// <exception cref="InvalidOperationException">The snapshot carries no combatant for a member's Id — impossible in practice (the engine snapshots EVERY combatant), thrown loudly if it ever happens (the codebase's state-violation idiom) — or it carries more than one combatant for a member's Id (a duplicate-Id FinalState bypassing battle construction).</exception>
    private static List<Character> OverlayFinalStatePools(
        IReadOnlyList<Character> active, IReadOnlyList<Combatant> finalState)
    {
        var updated = new List<Character>(active.Count);
        foreach (Character member in active)
        {
            List<Combatant> matches = [.. finalState.Where(c => c.Id == member.Id)];
            if (matches.Count > 1)
            {
                throw new InvalidOperationException(
                    $"The FinalState snapshot carries {matches.Count} combatants for '{member.Id}' — "
                    + "combatant Ids must be unique, so this is a bug (or a hand-built result bypassing battle construction).");
            }

            Combatant? snapshot = matches.Count == 1 ? matches[0] : null;
            if (snapshot is null)
            {
                throw new InvalidOperationException(
                    $"The FinalState snapshot carries no combatant for '{member.Id}' — "
                    + "the engine snapshots every combatant, so this is a bug.");
            }

            updated.Add(member with
            {
                Hp = Math.Max(0, snapshot.Hp),
                Tp = snapshot.Tp,
            });
        }

        return updated;
    }
}
