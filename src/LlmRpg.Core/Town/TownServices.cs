using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Town;

// Town services (T2.1, M2 Phase 2 — plan docs/plans/m2.md §6): the pure
// Sunlit Inn and Holy Cathedral ops of the §7 town table (Appendix A.4):
// "Rest (full HP/TP heal, advance to next morning, save), eat (small buff)"
// and "Revive fallen members". PURE FUNCTIONS composing the established
// rules — TownTime.AfterRest (D13's ONE advance rule), Progression.Derive
// (the MaxHp/MaxTp pools) and InventoryOps.SpendGold/SpendShards (the
// currency throw conventions, leaned on, never re-implemented): every op
// returns NEW records built from NEW lists — the inputs survive untouched,
// and every throw fires BEFORE any result is built, so even the rejected
// paths touch nothing. Rest is FREE (§7 lists no cost — D8) and writes NO
// files (the D8 "autosave" half is presentation wiring, T6.1); eat is the
// D6 placeholder for the deferred buff system (small instant restore +
// gold cost — no buff model in M2).
//
// THROW CONVENTIONS (consistent with InventoryOps — "the id lookup runs
// first, then the state guard, then the balance rule"):
//   * null arguments throw ArgumentNullException (the codebase idiom).
//   * Revive: an unknown characterId throws KeyNotFoundException — the
//     codebase's unknown-id idiom — naming the id; a member that is not
//     fallen (Hp > 0) throws InvalidOperationException naming the id and
//     its state (the codebase's state-violation type).
//   * insufficient gold/shards throw InvalidOperationException via
//     SpendGold/SpendShards — the message names the held amount.
//   * Progression.Derive's catalog exceptions (unknown class/equipment id)
//     propagate unchanged — roster data validity is the caller's contract.
// Guard order within Revive: the character lookup, then the fallen-state
// guard, then the shard charge — so a typo'd id is reported as such even
// when the shards would also be short (all-or-nothing).

/// <summary>
/// The pure town services (T2.1; spec A.4 §7 town table, D6/D7/D8/D13):
/// <see cref="Rest"/> (the Sunlit Inn — full HP/TP heal for the whole
/// roster + the next-morning advance; free, no files), <see cref="Eat"/>
/// (the D6 small-restore meal — gold cost + capped instant restore for the
/// active members) and <see cref="Revive"/> (the Holy Cathedral — a fallen
/// active member revived for a shard cost, to half MaxHp rounded up). Every
/// op is pure: NEW records from NEW lists, inputs untouched including on
/// the throwing paths. See the file header for the throw conventions.
/// </summary>
public static class TownServices
{
    // ═══ Tunable placeholder constants (D6/D7/D8 — ONE block) ══════════════
    // Every number in this file lives here — tunable placeholders retuned by
    // the balancing pass (the D6 eat placeholder, the D7 revive cost). They
    // are public so callers and the suite read the live value instead of
    // pinning magic outputs (the ShopCatalog pricing precedent).

    /// <summary>
    /// The eat gold cost (D6/D8 placeholder — §7 "eat (small buff)"; the
    /// rest itself is FREE, §7 lists no cost). M7 T2.2 retune (was 5): raised
    /// to 10 — one T1 consumable's value (potion_minor_heal = 10) and ~1/3
    /// of an early victory's mean gold (30 at Lv 1–9), so a meal is a
    /// meaningful everyday gold sink without competing with the Rest.
    /// Public so the suite tracks the tunable.
    /// </summary>
    public const int EatGoldCost = 10;

    /// <summary>
    /// The eat restore percentage (D6 placeholder): +this % of the Derive
    /// MaxHp/MaxTp per active member, capped at the maxima. M7 T2.2 retune
    /// (was 10): doubled to 20 — a ~1/5-pool instant top-up (e.g. Lv-1
    /// fighter MaxHp 24 → +4 HP) that stays "small" against the free Rest's
    /// full heal. Rounding is FLOOR (integer division — the "small" restore
    /// stays small); the revive half-MaxHp heal is the card-pinned round-UP,
    /// the only pinned rounding in this file. Public so the suite tracks the
    /// tunable.
    /// </summary>
    public const int EatRestorePercent = 20;

    /// <summary>
    /// The revive shard cost (D7 placeholder — §7 "Revive fallen members";
    /// the TPK gold penalty stays with combat, M5). M7 T2.2 retune (was 10):
    /// the nine bosses drop 2–4 LootShards each (24 per campaign), so a
    /// 10-shard revive made the Cathedral sink unreachable alongside the
    /// apothecary rare stock and the blacksmith shard upgrade; 4 equals the
    /// cheapest rare-stock price and keeps every §10 shard sink coverable
    /// within the boss-shard budget (BalanceTests pins the coverage
    /// invariant). Public so the suite tracks the tunable.
    /// </summary>
    public const int ReviveShardCost = 4;

    /// <summary>
    /// The revive heal divisor (D7): Hp := ceil(MaxHp / this) — "half of
    /// MaxHp, rounded up" (the card-pinned rounding; Tp untouched). M7 T2.2
    /// re-verified: kept at 2 (the pinned half-MaxHp semantic). Public so
    /// the suite tracks the tunable.
    /// </summary>
    public const int ReviveHealDivisor = 2;

    /// <summary>
    /// The Sunlit Inn rest (§7: "Rest (full HP/TP heal, advance to next
    /// morning, save)", D8/D13): EVERY member — active AND guild reserves —
    /// heals to their <see cref="Progression.Derive"/> MaxHp/MaxTp, and the
    /// clock advances to the NEXT morning (Day + 1 — <see
    /// cref="TownTime.AfterRest"/>, D13's ONE advance rule; any input clock
    /// state lands on morning). Rest is FREE (§7 lists no cost — D8, no
    /// inventory is involved) and PURE: the D8 "autosave" half is
    /// presentation wiring (T6.1), so this op writes NO files. An empty
    /// active list is fine (the reserves still heal). The input
    /// <paramref name="meta"/> and <paramref name="party"/> are not mutated.
    /// </summary>
    /// <param name="meta">The campaign meta — its <see cref="CampaignMeta.Day"/> is the clock input.</param>
    /// <param name="party">The party roster (active + reserves).</param>
    /// <returns>The advanced meta (Day + 1, time "morning") and a new party with every member at full HP/TP.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="meta"/> or <paramref name="party"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">
    /// A member's class/equipment id is unknown — <see cref="Progression.Derive"/>'s
    /// catalog exception propagates (the message names the id).
    /// </exception>
    public static (CampaignMeta Meta, PartyFile Party) Rest(CampaignMeta meta, PartyFile party)
    {
        ArgumentNullException.ThrowIfNull(meta);
        ArgumentNullException.ThrowIfNull(party);

        // D13's ONE advance rule: rest → the NEXT morning (Day + 1), from
        // ANY input clock state.
        (int day, TimeOfDay time) = TownTime.AfterRest(meta.Day);
        CampaignMeta rested = meta with { Day = day, Time = TownTime.ToJson(time) };

        // Full HP/TP heal for the WHOLE roster — active AND reserves (the
        // guild rest covers everyone): each member is a NEW record at its
        // Progression.Derive maxima, placed in NEW lists.
        return (rested, new PartyFile(
            party.Active.Select(HealToFull).ToList(),
            party.Reserves.Select(HealToFull).ToList()));
    }

    /// <summary>
    /// The Sunlit Inn meal (§7: "eat (small buff)", D6 placeholder — the
    /// buff system is deferred): charges <see cref="EatGoldCost"/> gold and
    /// gives EVERY ACTIVE member the small instant restore — <see
    /// cref="EatRestorePercent"/>% of their Derive MaxHp/MaxTp, capped at
    /// the maxima (floor rounding — see the constant). The reserves are
    /// untouched (the inn rest is where the whole roster heals); an empty
    /// active list still pays the gold — the meal is bought. The input
    /// <paramref name="party"/> and <paramref name="inv"/> are not mutated,
    /// including on the throwing paths.
    /// </summary>
    /// <param name="party">The party roster — only the active members eat.</param>
    /// <param name="inv">The current inventory file — the gold cost is charged here.</param>
    /// <returns>A new party with the active members restored and a new inventory with the gold spent.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="party"/> or <paramref name="inv"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">
    /// A member's class/equipment id is unknown — <see cref="Progression.Derive"/>'s
    /// catalog exception propagates (the message names the id).
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The gold is insufficient — <see cref="InventoryOps.SpendGold"/>'s
    /// rule (the message names the held amount; nothing is charged or healed).
    /// </exception>
    public static (PartyFile Party, InventoryFile Inv) Eat(PartyFile party, InventoryFile inv)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(inv);

        // The restore is computed FIRST — so a corrupt roster (an unknown
        // class/equipment id) throws before any gold is charged (the
        // validation-before-mutation order of the T1.3 conventions); the
        // spend is the mutation, and its throw simply discards the healed
        // party (all-or-nothing — nothing is built until the spend succeeds).
        PartyFile fed = new(party.Active.Select(RestoreMember).ToList(), party.Reserves);
        return (fed, InventoryOps.SpendGold(inv, EatGoldCost));
    }

    /// <summary>
    /// The Holy Cathedral revive (§7: "Revive fallen members", D7): selects
    /// a FALLEN (Hp ≤ 0) member of the ACTIVE list, charges <see
    /// cref="ReviveShardCost"/> amber shards and restores the member to
    /// HALF of its Derive MaxHp, rounded UP (the card-pinned rounding); Tp
    /// is untouched. Reserves are not revived here — the id must be in the
    /// active list (a reserve id is reported as unknown). The input
    /// <paramref name="party"/> and <paramref name="inv"/> are not mutated,
    /// including on the throwing paths.
    /// </summary>
    /// <param name="party">The party roster — the fallen member must be active.</param>
    /// <param name="inv">The current inventory file — the shard cost is charged here.</param>
    /// <param name="characterId">The id of the fallen active member to revive.</param>
    /// <returns>A new party with the member revived and a new inventory with the shards spent.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="party"/>, <paramref name="inv"/> or <paramref name="characterId"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">
    /// <paramref name="characterId"/> is not an active member (the message
    /// names the id); OR the member's class/equipment id is unknown —
    /// <see cref="Progression.Derive"/>'s catalog exception propagates.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The member is not fallen (Hp &gt; 0 — the message names the id and
    /// its state); OR the amber shards are insufficient — <see
    /// cref="InventoryOps.SpendShards"/>'s rule (the message names the held
    /// amount; nothing is charged or healed).
    /// </exception>
    public static (PartyFile Party, InventoryFile Inv) Revive(PartyFile party, InventoryFile inv, string characterId)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(inv);
        ArgumentNullException.ThrowIfNull(characterId);

        // The id lookup runs first (KeyNotFoundException — the codebase's
        // unknown-id idiom): only an ACTIVE member can be revived; a
        // reserve id is reported as unknown here.
        int index = IndexOfActive(party, characterId);
        if (index < 0)
        {
            throw new KeyNotFoundException(
                $"No active party member with id '{characterId}'.");
        }

        Character fallen = party.Active[index];

        // Then the state guard (D7): the cathedral revives FALLEN members
        // only — Hp ≤ 0 (the message names the id and its state).
        if (fallen.Hp > 0)
        {
            throw new InvalidOperationException(
                $"Party member '{characterId}' is not fallen (Hp {fallen.Hp} > 0) — the cathedral revives fallen (Hp ≤ 0) members only.");
        }

        // Derive runs before the charge — the roster data is validated
        // before any balance rule (the T1.3 order); its catalog exceptions
        // propagate unchanged.
        DerivedStats stats = Progression.Derive(fallen);

        // Then the shard charge (D7 placeholder) — SpendShards throws
        // InvalidOperationException on insufficient shards (naming the held
        // amount), so the revive is all-or-nothing: nothing is built until
        // the spend succeeds.
        InventoryFile paid = InventoryOps.SpendShards(inv, ReviveShardCost);

        // Heal to HALF of MaxHp, rounded UP (integer ceil — exact for the
        // positive pools Derive produces); Tp is untouched. Only the named
        // member becomes a NEW record — every other record is shared
        // as-is (records are immutable), placed in NEW lists.
        int healedHp = (stats.MaxHp + ReviveHealDivisor - 1) / ReviveHealDivisor;
        List<Character> active = new(party.Active);
        active[index] = fallen with { Hp = healedHp };
        return (new PartyFile(active, party.Reserves), paid);
    }

    /// <summary>
    /// Heals one member to its Derive MaxHp/MaxTp — the whole-roster rest
    /// heal (§7 "full HP/TP heal"; active AND reserves).
    /// </summary>
    private static Character HealToFull(Character c)
    {
        DerivedStats stats = Progression.Derive(c);
        return c with { Hp = stats.MaxHp, Tp = stats.MaxTp };
    }

    /// <summary>
    /// The eat restore for one ACTIVE member (D6 placeholder): +
    /// <see cref="EatRestorePercent"/>% of the Derive MaxHp/MaxTp (floor —
    /// integer division), capped at the maxima.
    /// </summary>
    private static Character RestoreMember(Character c)
    {
        DerivedStats stats = Progression.Derive(c);
        return c with
        {
            Hp = Math.Min(stats.MaxHp, c.Hp + stats.MaxHp * EatRestorePercent / 100),
            Tp = Math.Min(stats.MaxTp, c.Tp + stats.MaxTp * EatRestorePercent / 100),
        };
    }

    /// <summary>
    /// The index of <paramref name="characterId"/> in the active list, or
    /// -1 when no member carries that id (the InventoryOps.IndexOfId idiom).
    /// </summary>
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
