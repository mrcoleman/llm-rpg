using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Combat;

// Combat flow (T3.4; spec §9 resolution line / §5.2 save layout, design
// decisions D8/D9): the headless campaign-integrated battle — RunBattle is
// the ONE entry point composing the T3.1–T3.3 combat layer with the save
// repository: load the persisted party + inventory, project the ACTIVE
// members (Combatant.FromCharacter — the guild reserves sit out), build the
// enemies from the theme's band archetype (MonsterStats.ForParty), run the
// engine under the PLACEHOLDER always-attack-first-living-enemy policy (M5
// supplies the real one), apply the §9 resolution and persist party.json +
// inventory.json atomically through the repository. Combat NEVER touches a
// dungeon file — the dungeon state persists (cleared tiles stay cleared;
// D8) — and carries NO autosave semantics (M2 owns the triggers).
//
// OUTCOME BRANCHES (§9 resolution line, D8, D9):
//   * VICTORY — the total xp pool (CombatRewards.ForVictory, or
//     ForBossVictory when the FinalState carries an IsBoss enemy — the M7
//     T2.3 boss loot table: base curve + BossDef.LootItemIds stacks +
//     BossDef.LootShards) is split EQUALLY among the active members (D9):
//     every member gains Xp / Active.Count via Progression.GrantExp —
//     INTEGER division, the remainder is DROPPED (every member gets the
//     same floor share; a participation rule is the combat design pass's
//     concern, not this skeleton's) — then InventoryOps.ApplyRewards adds
//     the gold, the amber shards (0 on a regular victory) and the loot.
//     GrantExp leaves Hp/Tp untouched, so
//     the FinalState pools are overlaid AFTER the xp grant (a level-up
//     raises the DERIVED maxes, but the persisted Character carries raw
//     Hp/Tp only — D6; no MaxHp persistence).
//   * DEFEAT — the total-party-wipe penalty is computed HERE by the caller
//     (D8): CombatRewards.TpkPenaltyGold (partyGold / 10, integer division)
//     spent via InventoryOps.SpendGold. The members keep their FinalState
//     pools; a dead member persists Hp 0, NOT the engine's negative
//     overshoot (dead = Hp ≤ 0 — the persisted Hp is clamped with
//     Math.Max(0, Hp)). The Cathedral revive flow is M2.
//   * FLED — no rewards, no penalty; the inventory is UNCHANGED except for
//     any consumed-item delta (M10: BattleResult.ConsumedItems), but the
//     Hp/Tp are still persisted from FinalState. (Not reachable through
//     RunBattle's placeholder policy — it always attacks; the flee path is
//     covered by CombatEngineTests until M5 supplies the real policy.)
//
// REWARD RNG (documented derivation): the payout stream is a FRESH
// SeededRng(battleSeed) — a separate instance from the engine's stream
// (which is ALSO seeded from battleSeed, but two instances consume
// independent SplitMix64 streams), so the reward draws never interfere with
// the battle rolls and the payout is fully determined by battleSeed +
// theme + level. Determinism contract: the same campaign + battleSeed
// always yields the same outcome, the same rewards and byte-identical
// party.json / inventory.json — no wall clock, no System.Random, no GUIDs.
//
// AFFIX BONUS LOOT (M7 T2.4; §15.9): on victory the defeated enemy
// combatants' carried affixes are counted from result.FinalState (enemy
// Combatants with Hp ≤ 0, summing their AffixId1/AffixId2 carriers). When
// that count is > 0, CombatRewards.ApplyAffixBonusLoot extends the payout
// on the SAME fresh reward stream AFTER the base draws, in the extended
// fixed draw order: gold base → item count → item picks → [boss table] →
// bonus item count → shard gate → bonus item picks (theme-pool rng.Pick,
// BonusShards added to the payout). Zero-affix battles (every M5/M7
// headless/raw path included) consume NO extra draws and keep the reward
// stream byte-identical to today.
//
// EMPTY ACTIVE PARTY: the engine's degenerate rule returns Defeat (rounds
// 0); RunBattle propagates it (the victory branch can never divide by
// Active.Count — a victory requires at least one living member).

/// <summary>
/// One active party member who gained at least one level during a battle's
/// victory XP resolution. <see cref="PreviousLevel"/> is the level before
/// <see cref="Progression.GrantExp"/> and <see cref="NewLevel"/> is the
/// resulting level (which may exceed PreviousLevel by more than one for a
/// large XP grant).
/// </summary>
public record CharacterLevelUp(
    string CharacterId,
    string Name,
    int PreviousLevel,
    int NewLevel);

/// <summary>
/// The outcome of one <see cref="CombatFlow.RunBattle"/> battle (T3.4): the
/// <see cref="Outcome"/>, the victory payout (<see cref="Rewards"/> — null
/// on Defeat/Fled; the TOTAL xp pool, D9's equal split is already applied
/// to <see cref="Party"/>), the gold spent on the total-party-wipe penalty
/// (<see cref="GoldPenalty"/> — 0 except on Defeat, D8) and the persisted
/// <see cref="Party"/> / <see cref="Inventory"/> exactly as written to
/// party.json / inventory.json (the active members' Hp/Tp come from the
/// engine's FinalState — a dead member persists Hp 0).
/// </summary>
/// <param name="Outcome">How the battle ended (the engine's outcome).</param>
/// <param name="Rewards">The victory payout — null on Defeat/Fled.</param>
/// <param name="GoldPenalty">The TPK gold penalty spent — 0 except on Defeat.</param>
/// <param name="Party">The persisted party file (active members updated, reserves untouched).</param>
/// <param name="Inventory">The persisted inventory file (consumed battle items removed, rewards applied / penalty spent).</param>
public record CombatFlowResult(
    BattleOutcome Outcome,
    BattleRewards? Rewards,
    int GoldPenalty,
    PartyFile Party,
    InventoryFile Inventory)
{
    /// <summary>
    /// Active party members who leveled up on this victory, in party order;
    /// empty on Defeat/Fled or when nobody crossed a level threshold.
    /// </summary>
    public IReadOnlyList<CharacterLevelUp> LevelUps { get; init; } = [];
}

/// <summary>
/// The headless campaign-integrated battle flow (T3.4; spec §9 resolution
/// line / §5.2 save layout, D8/D9): <see cref="RunBattle"/> loads the
/// persisted party + inventory, runs the T3.2 engine over the T3.1
/// combatants under the placeholder always-attack-first-living-enemy
/// policy, applies the §9 resolution (victory: D9 equal xp split + gold +
/// loot; defeat: the 10% TPK gold penalty — D8; fled: nothing) and persists
/// party.json + inventory.json atomically. Dungeon files are never written
/// and no autosave trigger fires here (M2 owns both).
/// </summary>
public static class CombatFlow
{
    /// <summary>
    /// Runs one battle end-to-end (T3.4): load the persisted party +
    /// inventory (the repository's campaignId guard applies on both reads),
    /// project the ACTIVE members into combatants (<see
    /// cref="Combatant.FromCharacter"/>; the guild reserves sit out), build
    /// the enemy party via <see cref="MonsterStats.ForParty"/>, simulate
    /// with <see cref="CombatEngine.Simulate"/> under the placeholder
    /// always-attack policy (ONE <see cref="SeededRng"/>(battleSeed) stream
    /// drives every roll), branch on the outcome (victory: <see
    /// cref="CombatRewards.ForVictory"/> (boss fights: <see
    /// cref="CombatRewards.ForBossVictory"/>, detected from the result's
    /// IsBoss enemy) off a FRESH <see
    /// cref="SeededRng"/>(battleSeed) stream, the D9 integer equal split —
    /// the remainder dropped — via <see cref="Progression.GrantExp"/>, then
    /// <see cref="InventoryOps.ApplyRewards"/>; defeat: <see
    /// cref="CombatRewards.TpkPenaltyGold"/> + <see
    /// cref="InventoryOps.SpendGold"/>; fled: nothing), overlay the
    /// FinalState Hp/Tp on the active members (persisted Hp clamped to ≥ 0
    /// — dead = 0), and write party.json + inventory.json atomically on
    /// EVERY outcome (M5 T1.4: the outcome branches, overlay and writes are
    /// delegated verbatim to <see cref="ResolveOutcome"/>). Deterministic:
    /// the same campaign + battleSeed yields the same outcome, rewards and
    /// written files.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Order within the victory branch: GrantExp first (it never touches
    /// Hp/Tp), then ApplyRewards, then the FinalState Hp/Tp overlay — a
    /// level-up raises the derived maxes but the persisted Character stores
    /// raw Hp/Tp only (D6). The FinalState→member mapping is by Id (the
    /// engine snapshots Party-then-Enemies in the stable input order, so
    /// the Id lookup always resolves; the roster ids are unique).
    /// </para>
    /// <para>
    /// An empty active party reaches the engine's degenerate wipe rule →
    /// Defeat (rounds 0) — propagated, not special-cased. An unknown theme
    /// id throws <see cref="KeyNotFoundException"/>, an unknown/mismatched
    /// monster party id or a size &lt; 1 throws <see cref="ArgumentException"/>
    /// naming it (the MonsterStats guards), and a dungeonLevel &lt; 1
    /// surfaces as <see cref="ArgumentOutOfRangeException"/> from <see
    /// cref="CombatRewards.ForVictory"/> on the victory path (MonsterStats
    /// clamps non-positive levels for the enemy stats — the composition-only
    /// guard set of this flow).
    /// </para>
    /// </remarks>
    /// <param name="repo">The save repository holding the campaign (null → <see cref="ArgumentNullException"/>).</param>
    /// <param name="campaignId">The campaign to battle in — the repository's id guard applies on the reads/writes.</param>
    /// <param name="themeId">The dungeon theme id (crypt / ember / frost) — the enemy band archetype and the loot pool come from it.</param>
    /// <param name="partyId">The monster party id within the theme — unknown or mismatched ids throw <see cref="ArgumentException"/> naming it.</param>
    /// <param name="dungeonLevel">The dungeon level the §12.3 stat multiplier scales the enemies' HP/ATK/DEF with — and the victory payout scales with.</param>
    /// <param name="size">The enemy party size — exactly this many combatants (≥ 1).</param>
    /// <param name="battleSeed">The battle seed — the engine's roll stream AND (via a fresh same-seed stream) the reward payout.</param>
    /// <returns>
    /// The result: outcome, victory payout, TPK penalty spent and the
    /// persisted party/inventory exactly as written.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="repo"/> is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="campaignId"/> is bad (the repository guard), or
    /// <paramref name="partyId"/> does not belong to <paramref name="themeId"/>,
    /// or <paramref name="size"/> &lt; 1 (the MonsterStats guards — the
    /// message names the offending id/value).
    /// </exception>
    /// <exception cref="KeyNotFoundException">Unknown <paramref name="themeId"/> — ThemeCatalog.ById's exception propagates.</exception>
    /// <exception cref="FileNotFoundException">The campaign's party.json or inventory.json is missing (the repository reader's documented behavior).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dungeonLevel"/> is &lt; 1 on the victory path (CombatRewards.ForVictory's guard).</exception>
    public static CombatFlowResult RunBattle(SaveRepository repo, string campaignId,
        string themeId, string partyId, int dungeonLevel, int size, long battleSeed)
    {
        ArgumentNullException.ThrowIfNull(repo);

        // Step 1 — the persisted party (the repository's campaignId guard
        // applies on the read; a missing file throws FileNotFoundException —
        // the reader's documented behavior). The inventory is read by
        // ResolveOutcome, which owns the resolution writes.
        PartyFile party = repo.ReadParty(campaignId);

        // Step 2 — the combatants: ONLY the active members fight (the guild
        // reserves sit out); the enemies come from the theme's band
        // archetype (an unknown partyId / size < 1 throws ArgumentException
        // naming it — propagated, that IS the unknown-party-id guard).
        List<Combatant> partyCombatants = [.. party.Active.Select(Combatant.FromCharacter)];
        IReadOnlyList<Combatant> enemies =
            MonsterStats.ForParty(themeId, partyId, dungeonLevel, size);

        // Step 3 — the engine under the PLACEHOLDER policy (M5 supplies the
        // real one): always attack the first living enemy. The living-enemy
        // list is never empty when the policy runs — the victory check ends
        // the battle the instant the last enemy falls. ONE SeededRng
        // (battleSeed) drives every roll (the engine's contract).
        BattleResult result = CombatEngine.Simulate(
            new BattleRequest(battleSeed, partyCombatants, enemies),
            AlwaysAttackFirstLivingEnemy);

        // Step 4 — the outcome resolution (§9 resolution line, D8/D9) and the
        // atomic persistence, delegated verbatim to ResolveOutcome (M5 T1.4)
        // so an interactive BattleSession can reuse the exact same branch.
        return ResolveOutcome(repo, campaignId, themeId, dungeonLevel, result, battleSeed);
    }

    /// <summary>
    /// Applies the §9 outcome resolution to a finished battle
    /// <paramref name="result"/> and persists party.json + inventory.json
    /// atomically (M5 T1.4 extraction — the victory/defeat/fled branches,
    /// the FinalState Hp/Tp overlay and the writes moved VERBATIM out of
    /// <see cref="RunBattle"/>; behavior unchanged). The M5 interactive
    /// battles drive a <see cref="BattleSession"/>, then call this method
    /// with the finished <see cref="BattleResult"/> so the rewards, penalty
    /// and persistence are identical to the headless flow.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Victory: <see cref="CombatRewards.ForVictory"/> (or
    /// <see cref="CombatRewards.ForBossVictory"/> when the
    /// <paramref name="result"/> FinalState carries an <see
    /// cref="Combatant.IsBoss"/> enemy — M7 T2.3 boss loot: the base curve
    /// plus the boss's LootItemIds stacks + LootShards) off a FRESH
    /// <see cref="SeededRng"/>(<paramref name="battleSeed"/>) stream (a
    /// separate instance from the engine's) — then, when the defeated enemy
    /// combatants carry any §15.9 affixes (M7 T2.4), the bonus loot rolled
    /// on that SAME stream after the base draws via
    /// <see cref="CombatRewards.ApplyAffixBonusLoot"/> (extended fixed draw
    /// order: base draws → bonus item count → shard gate → theme-pool bonus
    /// picks; zero-affix battles draw nothing extra) — then the D9 INTEGER
    /// equal split (<c>rewards.Xp / party.Active.Count</c>, remainder
    /// dropped) via <see cref="Progression.GrantExp"/>, then <see
    /// cref="InventoryOps.ApplyRewards"/> (gold, <c>rewards.Shards</c> —
    /// 0 on a regular un-affixed victory — and the loot stacks). Defeat:
    /// <see cref="CombatRewards.TpkPenaltyGold"/> (gold / 10) + <see
    /// cref="InventoryOps.SpendGold"/>. Fled: nothing — the inventory is
    /// unchanged apart from any <see cref="BattleResult.ConsumedItems"/>
    /// delta. Every branch overlays the FinalState Hp/Tp onto the active
    /// members (persisted Hp clamped to ≥ 0 — dead = 0; reserves untouched)
    /// and writes party.json + inventory.json atomically on EVERY outcome.
    /// M10: when <see cref="BattleResult.ConsumedItems"/> is non-empty,
    /// those stacks are removed from the inventory FIRST (on every outcome)
    /// before the victory rewards / defeat penalty apply.
    /// </para>
    /// <para>
    /// D12 RETUNE POINT: the victory branch's D9 equal split above is THE
    /// retune point if a combat design pass replaces the equal split with a
    /// participation-based distribution (§8.3 "distributed by participation").
    /// This extraction is pure code motion — no tuning or formula changed
    /// (the combat design pass confirmed the equal split stands).
    /// </para>
    /// <para>
    /// Determinism: the same campaign state + battle result + battleSeed
    /// yields the same outcome, rewards, penalty and byte-identical
    /// party.json / inventory.json — no wall clock, no System.Random, no
    /// GUIDs. The repository is the only write path; this method never
    /// touches a dungeon file and carries no autosave semantics (M2 owns the
    /// triggers).
    /// </para>
    /// </remarks>
    /// <param name="repo">The save repository holding the campaign (null → <see cref="ArgumentNullException"/>).</param>
    /// <param name="campaignId">The campaign to resolve in — the repository's id guard applies on the reads/writes.</param>
    /// <param name="themeId">The dungeon theme id (crypt / ember / frost) — the victory loot pool comes from it.</param>
    /// <param name="dungeonLevel">The dungeon level the victory payout scales with (must be ≥ 1 on the victory path).</param>
    /// <param name="result">The finished battle result whose Outcome + FinalState drive the resolution (null → <see cref="ArgumentNullException"/>).</param>
    /// <param name="battleSeed">The battle seed — the reward payout's fresh SeededRng stream is seeded from it.</param>
    /// <returns>
    /// The result: outcome, victory payout, TPK penalty spent and the
    /// persisted party/inventory exactly as written.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="repo"/> or <paramref name="result"/> is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentException"><paramref name="campaignId"/> is bad (the repository guard).</exception>
    /// <exception cref="KeyNotFoundException">Unknown <paramref name="themeId"/> on the victory path — ThemeCatalog.ById's exception propagates.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dungeonLevel"/> is &lt; 1 on the victory path (CombatRewards.ForVictory's guard).</exception>
    /// <exception cref="FileNotFoundException">The campaign's party.json or inventory.json is missing (the repository reader's documented behavior).</exception>
    public static CombatFlowResult ResolveOutcome(SaveRepository repo, string campaignId,
        string themeId, int dungeonLevel, BattleResult result, long battleSeed)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(result);

        // The persisted party + inventory (the repository's campaignId guard
        // applies on both reads; a missing file throws FileNotFoundException —
        // the reader's documented behavior).
        PartyFile party = repo.ReadParty(campaignId);
        InventoryFile inventory = repo.ReadInventory(campaignId);

        // M10 T10.1: apply the battle's consumed-item delta first (every
        // outcome — victory, defeat and fled) so the persisted inventory
        // reflects every consumable used during the fight before rewards /
        // the TPK penalty are applied below. Null/empty = no-op (earlier
        // four-argument BattleResults are unchanged).
        if (result.ConsumedItems is { Count: > 0 } consumedItems)
        {
            foreach (InventoryItem consumed in consumedItems)
            {
                inventory = InventoryOps.RemoveItem(inventory, consumed.ItemId, consumed.Qty);
            }
        }

        // The outcome branch (§9 resolution line, D8/D9).
        List<Character> updatedActive;
        BattleRewards? rewards = null;
        int goldPenalty = 0;
        var levelUps = new List<CharacterLevelUp>();

        if (result.Outcome == BattleOutcome.Victory)
        {
            // The reward payout off a FRESH SeededRng(battleSeed) — a
            // separate stream instance from the engine's (file header).
            // M7 T2.3: a boss victory (the single IsBoss enemy in the
            // FinalState, id == BossDef.Id) pays the same base curve PLUS
            // the T1.2 boss loot table; a regular victory stays byte-
            // identical (ForVictory, Shards 0).
            string? bossId = result.FinalState
                .FirstOrDefault(c => !c.IsPlayer && c.IsBoss)?.Id;
            var rewardRng = new SeededRng(battleSeed);
            rewards = bossId is null
                ? CombatRewards.ForVictory(themeId, dungeonLevel, rewardRng)
                : CombatRewards.ForBossVictory(themeId, bossId, dungeonLevel, rewardRng);

            // M7 T2.4: affix bonus loot on the SAME reward stream AFTER the
            // base draws — §15.9 "Affixed spawns roll bonus loot". The
            // count sums the carried affixes of the DEFEATED enemy
            // combatants in the FinalState; 0 draws nothing and leaves the
            // payout byte-identical.
            int defeatedAffixCount = CountDefeatedEnemyAffixes(result.FinalState);
            if (defeatedAffixCount > 0)
            {
                rewards = CombatRewards.ApplyAffixBonusLoot(themeId, rewards, rewardRng, defeatedAffixCount);
            }

            // D9 equal split: INTEGER division — the remainder is DROPPED
            // (every active member gains the same floor share; a victory
            // implies at least one living member, so the divisor is ≥ 1).
            int perMember = rewards.Xp / party.Active.Count;
            var leveled = new List<Character>(party.Active.Count);
            foreach (Character member in party.Active)
            {
                Character afterXp = Progression.GrantExp(member, perMember); // Hp/Tp untouched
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
            // D8: the TPK penalty is the CALLER's job — 10% gold (integer
            // division) spent through InventoryOps; the Cathedral revive
            // flow is M2 and the dungeon state persists.
            goldPenalty = CombatRewards.TpkPenaltyGold(inventory.Gold);
            inventory = InventoryOps.SpendGold(inventory, goldPenalty);
            updatedActive = OverlayFinalStatePools(party.Active, result.FinalState);
        }
        else
        {
            // Fled — no rewards, no penalty; the inventory is UNCHANGED,
            // but the Hp/Tp are still persisted from FinalState. (Unreachable
            // through RunBattle's placeholder policy — it always attacks.)
            updatedActive = OverlayFinalStatePools(party.Active, result.FinalState);
        }

        // Persist BOTH files atomically on EVERY outcome (the reserves are
        // untouched — only the active members fought). Combat never writes a
        // dungeon file; no autosave semantics here (M2 owns the triggers).
        PartyFile updatedParty = party with { Active = updatedActive };
        repo.WriteParty(campaignId, updatedParty);
        repo.WriteInventory(campaignId, inventory);

        return new CombatFlowResult(result.Outcome, rewards, goldPenalty, updatedParty, inventory)
        {
            LevelUps = levelUps,
        };
    }

    /// <summary>
    /// The PLACEHOLDER party policy (M1 — M5 supplies the real one): always
    /// attack the FIRST living enemy. The engine never calls the policy when
    /// its side is empty (the end conditions stop the battle the instant one
    /// is met), so <c>LivingEnemies[0]</c> is always safe here.
    /// </summary>
    private static BattleAction AlwaysAttackFirstLivingEnemy(BattleContext context) =>
        new(BattleActionKind.Attack, context.LivingEnemies[0].Id);

    /// <summary>
    /// Counts the affixes carried by the DEFEATED enemy combatants in
    /// <paramref name="finalState"/> (M7 T2.4): enemy (non-player) records
    /// with Hp ≤ 0, summing their AffixId1/AffixId2 carriers. 0 when no
    /// defeated enemy carried an affix (the zero-draw path).
    /// </summary>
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

    /// <summary>
    /// Overlays the engine's FinalState Hp/Tp onto the active members: each
    /// member is mapped to its combatant snapshot BY Id (robust — the
    /// FinalState order is Party-then-Enemies, so the first <c>active.Count</c>
    /// entries correspond to the members in order, and the roster ids are
    /// unique). The persisted Hp is CLAMPED to <c>Math.Max(0, Hp)</c> — the
    /// engine's dead = Hp ≤ 0 may overshoot below 0 and a fallen member
    /// persists Hp 0 (the card's defeat note; D8); Tp persists as-is. The
    /// members' other fields (level/exp from the xp grant, equipment, ...)
    /// survive untouched.
    /// </summary>
    /// <param name="active">The active members to update (post-GrantExp on the victory path).</param>
    /// <param name="finalState">The engine's FinalState snapshot (every combatant, stable order).</param>
    /// <returns>The updated member list, in input order.</returns>
    /// <exception cref="InvalidOperationException">
    /// The snapshot carries no combatant for a member's Id — impossible in
    /// practice (the engine snapshots EVERY combatant), thrown loudly if it
    /// ever happens (the codebase's state-violation idiom).
    /// </exception>
    private static List<Character> OverlayFinalStatePools(
        IReadOnlyList<Character> active, IReadOnlyList<Combatant> finalState)
    {
        var updated = new List<Character>(active.Count);
        foreach (Character member in active)
        {
            Combatant? snapshot = finalState.FirstOrDefault(c => c.Id == member.Id);
            if (snapshot is null)
            {
                throw new InvalidOperationException(
                    $"The FinalState snapshot carries no combatant for '{member.Id}' — "
                    + "the engine snapshots every combatant, so this is a bug.");
            }

            updated.Add(member with
            {
                Hp = Math.Max(0, snapshot.Hp), // dead = Hp ≤ 0 persists as 0 (D8)
                Tp = snapshot.Tp,
            });
        }

        return updated;
    }
}
