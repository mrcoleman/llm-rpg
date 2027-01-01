using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Town;

/// <summary>
/// Pure town services: <see cref="Rest"/> (full HP/TP heal for the whole
/// roster + next-morning advance; free, no files), <see cref="Eat"/>
/// (gold cost + capped instant restore for active members), and
/// <see cref="Revive"/> (a fallen active member, shard cost, to half
/// MaxHp rounded up). Every op returns new records; inputs are untouched,
/// including on throwing paths.
/// </summary>
public static class TownServices
{
    // Tunable placeholder costs/percentages (public so callers/tests read
    // the live value instead of pinning magic outputs).

    /// <summary>Eat gold cost (rest itself is free). Public tunable.</summary>
    public const int EatGoldCost = 10;

    /// <summary>
    /// Eat restore: this % of Derive MaxHp/MaxTp per active member, capped
    /// at the maxima, floor rounding. Public tunable.
    /// </summary>
    public const int EatRestorePercent = 20;

    /// <summary>
    /// Revive shard cost. Kept at the cheapest rare-stock price so the
    /// shard sinks stay coverable within the boss-drop shard budget.
    /// Public tunable.
    /// </summary>
    public const int ReviveShardCost = 4;

    /// <summary>Revive heal: Hp := ceil(MaxHp / this) (half, rounded up); Tp untouched. Public tunable.</summary>
    public const int ReviveHealDivisor = 2;

    /// <summary>
    /// Rest: every member (active and reserves) heals to Derive
    /// MaxHp/MaxTp and the clock advances to the next morning. Free and
    /// writes no files. Inputs are not mutated.
    /// </summary>
    /// <param name="meta">The campaign meta — its <see cref="CampaignMeta.Day"/> is the clock input.</param>
    /// <param name="party">The party roster (active + reserves).</param>
    /// <exception cref="KeyNotFoundException">A member's class/equipment id is unknown (<see cref="Progression.Derive"/> propagates).</exception>
    public static (CampaignMeta Meta, PartyFile Party) Rest(CampaignMeta meta, PartyFile party)
    {
        ArgumentNullException.ThrowIfNull(meta);
        ArgumentNullException.ThrowIfNull(party);

        (int day, TimeOfDay time) = TownTime.AfterRest(meta.Day);
        CampaignMeta rested = meta with { Day = day, Time = TownTime.ToJson(time) };

        return (rested, new PartyFile(
            party.Active.Select(HealToFull).ToList(),
            party.Reserves.Select(HealToFull).ToList()));
    }

    /// <summary>
    /// Eat: charges <see cref="EatGoldCost"/> gold and gives every active
    /// member <see cref="EatRestorePercent"/>% of Derive MaxHp/MaxTp,
    /// capped at the maxima. Reserves are untouched; an empty active list
    /// still pays. Inputs are not mutated, including on throwing paths.
    /// </summary>
    /// <param name="party">The party roster — only active members eat.</param>
    /// <param name="inv">The current inventory file — gold is charged here.</param>
    /// <exception cref="KeyNotFoundException">A member's class/equipment id is unknown (<see cref="Progression.Derive"/> propagates).</exception>
    /// <exception cref="InvalidOperationException">Insufficient gold (nothing is charged or healed).</exception>
    public static (PartyFile Party, InventoryFile Inv) Eat(PartyFile party, InventoryFile inv)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(inv);

        // Restore computed first, so a corrupt roster throws before gold is charged.
        PartyFile fed = new(party.Active.Select(RestoreMember).ToList(), party.Reserves);
        return (fed, InventoryOps.SpendGold(inv, EatGoldCost));
    }

    /// <summary>
    /// Revive a fallen (Hp ≤ 0) active member: charges
    /// <see cref="ReviveShardCost"/> shards and restores half of Derive
    /// MaxHp, rounded up; Tp untouched. Reserves are not revivable (a
    /// reserve id is unknown). Inputs are not mutated, including on
    /// throwing paths. Guard order: lookup, fallen-state, then charge.
    /// </summary>
    /// <param name="party">The party roster — the fallen member must be active.</param>
    /// <param name="inv">The current inventory file — shards are charged here.</param>
    /// <param name="characterId">The id of the fallen active member to revive.</param>
    /// <exception cref="KeyNotFoundException">Not an active member, or its class/equipment id is unknown.</exception>
    /// <exception cref="InvalidOperationException">Member is not fallen, or shards are insufficient (nothing is charged or healed).</exception>
    public static (PartyFile Party, InventoryFile Inv) Revive(PartyFile party, InventoryFile inv, string characterId)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(inv);
        ArgumentNullException.ThrowIfNull(characterId);

        // Only an active member can be revived; a reserve id is unknown.
        int index = IndexOfActive(party, characterId);
        if (index < 0)
        {
            throw new KeyNotFoundException(
                $"No active party member with id '{characterId}'.");
        }

        Character fallen = party.Active[index];

        // Fallen members only (Hp ≤ 0).
        if (fallen.Hp > 0)
        {
            throw new InvalidOperationException(
                $"Party member '{characterId}' is not fallen (Hp {fallen.Hp} > 0) — the cathedral revives fallen (Hp ≤ 0) members only.");
        }

        // Derive before the charge, so bad roster data throws first.
        DerivedStats stats = Progression.Derive(fallen);

        // SpendShards throws on insufficient shards before anything is built.
        InventoryFile paid = InventoryOps.SpendShards(inv, ReviveShardCost);

        // Half of MaxHp rounded up; Tp untouched. Only the named member
        // becomes a new record; the rest are shared as-is.
        int healedHp = (stats.MaxHp + ReviveHealDivisor - 1) / ReviveHealDivisor;
        List<Character> active = new(party.Active);
        active[index] = fallen with { Hp = healedHp };
        return (new PartyFile(active, party.Reserves), paid);
    }

    /// <summary>Heals one member to its Derive MaxHp/MaxTp.</summary>
    private static Character HealToFull(Character c)
    {
        DerivedStats stats = Progression.Derive(c);
        return c with { Hp = stats.MaxHp, Tp = stats.MaxTp };
    }

    /// <summary>Eat restore for one active member: <see cref="EatRestorePercent"/>% of Derive MaxHp/MaxTp, capped, floor rounding.</summary>
    private static Character RestoreMember(Character c)
    {
        DerivedStats stats = Progression.Derive(c);
        return c with
        {
            Hp = Math.Min(stats.MaxHp, c.Hp + stats.MaxHp * EatRestorePercent / 100),
            Tp = Math.Min(stats.MaxTp, c.Tp + stats.MaxTp * EatRestorePercent / 100),
        };
    }

    /// <summary>Index of <paramref name="characterId"/> in the active list, or -1.</summary>
    private static int IndexOfActive(PartyFile party, string characterId)
    {
        for (int i = 0; i < party.Active.Count; i++)
        {
            if (party.Active[i].Id == characterId)
            {
                return i;
            }
        }

        return -1;
    }
}
