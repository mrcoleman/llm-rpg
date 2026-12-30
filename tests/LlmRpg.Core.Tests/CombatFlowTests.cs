using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for the campaign-integrated combat flow (T3.4, spec §9 resolution
// line / §5.2 save layout, D8/D9): the determinism contract (the same
// campaign + battleSeed → the same outcome, rewards and BYTE-IDENTICAL
// party.json/inventory.json — compared across two roots holding the SAME
// campaign seed, the CampaignFactoryTests cross-root idiom, because
// RunBattle mutates the persisted party/inventory and byte-identical FILES
// can only be compared across identical starting states), the victory path
// (a stacked level-1 party vs the band-0 vermin at a low level — the Probe
// idiom pins a no-death Victory seed; gold increased by exactly rewards.Gold,
// every active member's Exp increased by the D9 equal share, the persisted
// Hp/Tp match the engine's FinalState — no deaths, so the persistence clamp
// is a no-op), the defeat path (the card's scenario: the level-1 party vs
// dungeonLevel 100 — outcome Defeat, gold dropped by exactly gold/10, the
// fallen members persist Hp 0 — dead = 0, D8), the guards (an unknown
// monster party id throws ArgumentException naming it BEFORE any write; a
// null repository throws ArgumentNullException) and the map-file invariant
// (every campaign file except party.json/inventory.json — the dungeons/
// files included — is byte-identical after the battle; combat never writes
// dungeons).
//
// Fled is NOT reachable through RunBattle — its placeholder policy always
// attacks (M5 supplies the real one) — so the flee path is covered by
// CombatEngineTests instead (the card's guidance).
//
// Every test runs on a Guid-named temp root under
// Path.GetTempPath()/opencode (created/cleaned per test) — the real data
// dir is NEVER touched. Per D7 the assertions are invariants and bounds
// computed from the APIs under test — never magic formula outputs.

/// <summary>
/// Suite for <see cref="CombatFlow.RunBattle"/> (T3.4): the determinism
/// contract (same campaign + battleSeed → same outcome/rewards/files), the
/// victory payout path (gold/exp/loot + FinalState Hp/Tp persistence), the
/// defeat TPK path (the 10% gold penalty + dead = 0), the guards and the
/// map-file invariant (combat never writes dungeons).
/// </summary>
public static class CombatFlowTests
{
    /// <summary>The fixture campaign name.</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>The fixture premise (mirrors CampaignFactoryTests).</summary>
    private const string Premise = "The duke is dead; the roads are bandit-riddled.";

    /// <summary>The fixture seed — 12345 = 0x3039, so the id is campaign_00003039.</summary>
    private const long FixtureSeed = 12345;

    /// <summary>The battle theme (the card's crypt band0 scenario).</summary>
    private const string ThemeId = "crypt";

    /// <summary>The band-0 monster party (Vermin Nest — §12.3 weak band).</summary>
    private const string MonsterPartyId = "crypt_band0_vermin";

    /// <summary>The enemy party size for every scenario (the §12.3 2–4 range).</summary>
    private const int EnemySize = 2;

    /// <summary>
    /// The low dungeon level for the stacked scenarios — the ×1.0 band: the
    /// vermin are trivial against a level-1 party (the victory scenario).
    /// </summary>
    private const int LowLevel = 3;

    /// <summary>
    /// The defeat scenario's dungeon level — the ×5.0 band: the level-1
    /// party is wiped (the card's Verify scenario).
    /// </summary>
    private const int StrongLevel = 100;

    /// <summary>The fixed battle seed for the determinism / map-file scenarios.</summary>
    private const long DeterminismBattleSeed = 4242;

    public static void Run()
    {
        Determinism();                          // same campaign + battleSeed → same outcome/rewards/files
        VictoryPathPaysRewardsAndPersists();    // gold/exp/loot + FinalState Hp/Tp
        DefeatPathCostsGoldAndPersistsDeadAtZero(); // TPK penalty + dead = 0
        UnknownPartyIdThrowsNamingIt();         // the guard + no partial write
        CombatNeverTouchesMapFiles();           // only party/inventory are written
        ResolveOutcomeVictoryPaysAndPersists();             // direct ResolveOutcome — victory branch
        ResolveOutcomeReportsLevelUps();                    // victory level-up follow-up data
        ResolveOutcomeDefeatSpendsPenaltyAndPersistsDead(); // direct ResolveOutcome — defeat branch
        ResolveOutcomeFledChangesNothingButPersistsPools(); // direct ResolveOutcome — fled branch
        ResolveOutcomeDeterminismAndWriteScope();           // same inputs → equal result + files; repo-only writes
        ResolveOutcomeGuards();                             // null repo / null result guards
    }

    /// <summary>
    /// The determinism contract: the same campaign + battleSeed yields the
    /// same outcome, the same reward payout and BYTE-IDENTICAL
    /// party.json/inventory.json. RunBattle mutates the persisted
    /// party/inventory, so the byte comparison runs across TWO roots
    /// holding the SAME campaign seed (two identical starting states — the
    /// CampaignFactoryTests cross-root idiom). A second consecutive run on
    /// root A (the party/inventory carry the first run's accumulated
    /// xp/gold) keeps the same outcome and the state-independent reward
    /// payout — the scenario stays a stacked win.
    /// </summary>
    private static void Determinism()
    {
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        try
        {
            SaveRepository repoA = new(rootA);
            SaveRepository repoB = new(rootB);
            CampaignSummary a = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repoA, null));
            CampaignSummary b = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repoB, null));

            CombatFlowResult first = CombatFlow.RunBattle(
                repoA, a.Id, ThemeId, MonsterPartyId, LowLevel, EnemySize, DeterminismBattleSeed);
            CombatFlowResult second = CombatFlow.RunBattle(
                repoB, b.Id, ThemeId, MonsterPartyId, LowLevel, EnemySize, DeterminismBattleSeed);

            Checks.Equal(first.Outcome, second.Outcome,
                "the same campaign + battleSeed: the same outcome");
            Checks.Equal(first.GoldPenalty, second.GoldPenalty,
                "the same campaign + battleSeed: the same penalty");
            CheckSameRewardsOrBothNull(first.Rewards, second.Rewards,
                "the same campaign + battleSeed: the same rewards");
            CheckSameParty(first.Party, second.Party,
                "the same campaign + battleSeed: the same party result");
            CheckSameInventory(first.Inventory, second.Inventory,
                "the same campaign + battleSeed: the same inventory result");

            // The written files are byte-identical across the two roots.
            string partyA = File.ReadAllText(Path.Combine(rootA, "campaigns", a.Id, "party.json"));
            string partyB = File.ReadAllText(Path.Combine(rootB, "campaigns", b.Id, "party.json"));
            string inventoryA = File.ReadAllText(Path.Combine(rootA, "campaigns", a.Id, "inventory.json"));
            string inventoryB = File.ReadAllText(Path.Combine(rootB, "campaigns", b.Id, "inventory.json"));
            Checks.True(partyA == partyB,
                "party.json is byte-identical for the same campaign + battleSeed");
            Checks.True(inventoryA == inventoryB,
                "inventory.json is byte-identical for the same campaign + battleSeed");

            // The consecutive run on the PROGRESSED party (root A after the
            // first battle): same outcome, same rewards (the payout is
            // state-independent — theme + level + battleSeed only).
            CombatFlowResult third = CombatFlow.RunBattle(
                repoA, a.Id, ThemeId, MonsterPartyId, LowLevel, EnemySize, DeterminismBattleSeed);
            Checks.Equal(first.Outcome, third.Outcome,
                "the consecutive run on the progressed party: the same outcome");
            CheckSameRewardsOrBothNull(first.Rewards, third.Rewards,
                "the consecutive run: the same rewards");
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
        }
    }

    /// <summary>
    /// The victory path (spec §9 resolution / D9): a stacked scenario — the
    /// seeded level-1 party vs the band-0 vermin at a low level — with the
    /// Probe idiom pinning a seed where the party wins WITHOUT any member
    /// dying (the "hp/tp match FinalState" assertion holds cleanly — the
    /// persistence clamp is a no-op). Asserts: outcome Victory with a
    /// non-null payout and zero penalty; gold increased by exactly
    /// rewards.Gold (the loot merges in, amber shards unchanged); every
    /// active member's Exp increased by the D9 equal share (no level-up in
    /// this scenario); the reserves untouched; the persisted Hp/Tp match
    /// the engine's FinalState (the deterministic mirror re-runs the battle
    /// step with the same pristine inputs); and after the writes,
    /// ReadParty/ReadInventory equal the result.
    /// </summary>
    private static void VictoryPathPaysRewardsAndPersists()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            PartyFile before = repo.ReadParty(summary.Id);
            InventoryFile inventoryBefore = repo.ReadInventory(summary.Id);

            // The scan pins a Victory seed where NO party member died (the
            // 0.95-clamped hit chance leaves a miss otherwise; the card's
            // "no deaths → the clamp is a no-op" design).
            long seed = FindSeed(
                s => MirrorBattle(before, LowLevel, EnemySize, s),
                r => r.Outcome == BattleOutcome.Victory
                    && r.FinalState.Take(before.Active.Count).All(c => c.Hp > 0),
                "a no-death victory within 50 seeds");

            CombatFlowResult result = CombatFlow.RunBattle(
                repo, summary.Id, ThemeId, MonsterPartyId, LowLevel, EnemySize, seed);

            Checks.Equal(BattleOutcome.Victory, result.Outcome, "the stacked party wins");
            Checks.NotNull(result.Rewards, "victory pays rewards");
            Checks.Equal(0, result.GoldPenalty, "victory carries no penalty");
            BattleRewards rewards = result.Rewards!;

            // Gold increased by exactly rewards.Gold; the loot merged in
            // (the starting inventory holds no items — the total qty equals
            // the payout's stack count); amber shards unchanged.
            Checks.Equal(inventoryBefore.Gold + rewards.Gold, result.Inventory.Gold,
                "gold increased by exactly rewards.Gold");
            Checks.Equal(rewards.Items.Sum(i => i.Qty), result.Inventory.Items.Sum(i => i.Qty),
                "the loot merged into the inventory");
            Checks.Equal(inventoryBefore.AmberShards, result.Inventory.AmberShards,
                "amber shards unchanged");

            // D9 equal split — every active member gained the SAME share
            // (rewards.Xp / Active.Count, integer division — the remainder
            // dropped). The scenario pins no level-up (the share stays
            // below the level-2 threshold — the starting exp is 0).
            int share = rewards.Xp / before.Active.Count;
            for (int i = 0; i < before.Active.Count; i++)
            {
                Checks.Equal(before.Active[i].Exp + share, result.Party.Active[i].Exp,
                    $"Active[{i}]: exp increased by the equal share");
                Checks.Equal(before.Active[i].Level, result.Party.Active[i].Level,
                    $"Active[{i}]: no level-up in this scenario");
            }

            // The reserves sit out — untouched.
            for (int i = 0; i < before.Reserves.Count; i++)
            {
                Checks.Equal(before.Reserves[i], result.Party.Reserves[i],
                    $"Reserves[{i}]: untouched");
            }

            // Hp/Tp match FinalState — the mirror re-runs the engine with
            // the same pristine inputs (deterministic → the same snapshot);
            // no member died, so the persisted-Hp clamp is a no-op.
            BattleResult mirror = MirrorBattle(before, LowLevel, EnemySize, seed);
            Checks.True(mirror.FinalState.Take(before.Active.Count).All(c => c.Hp > 0),
                "no member died — the persisted-Hp clamp is a no-op");
            for (int i = 0; i < before.Active.Count; i++)
            {
                Checks.Equal(mirror.FinalState[i].Hp, result.Party.Active[i].Hp,
                    $"Active[{i}]: hp matches FinalState");
                Checks.Equal(mirror.FinalState[i].Tp, result.Party.Active[i].Tp,
                    $"Active[{i}]: tp matches FinalState");
            }

            // After the writes: the reads equal the result (element-wise —
            // the lists are freshly deserialized, so whole-record equality
            // on the file records is not usable).
            CheckSameParty(repo.ReadParty(summary.Id), result.Party, "ReadParty == result.Party");
            CheckSameInventory(repo.ReadInventory(summary.Id), result.Inventory,
                "ReadInventory == result.Inventory");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The defeat path (the card's scenario — D8): the LEVEL-1 party vs
    /// dungeonLevel 100 (the ×5.0 band), the Probe idiom pinning a seed
    /// where the party is TOTALLY WIPED (every FinalState Hp ≤ 0 — the
    /// "dead = 0" persistence assertion). Asserts: outcome Defeat with no
    /// rewards; gold dropped by exactly <see
    /// cref="CombatRewards.TpkPenaltyGold"/>(beforeGold) (= beforeGold /
    /// 10); the members keep their FinalState Hp/Tp — a fallen member
    /// persists Hp 0, never the engine's negative overshoot — with exp/level
    /// unchanged (defeat grants nothing); the reserves untouched; and after
    /// the writes, ReadParty/ReadInventory equal the result.
    /// </summary>
    private static void DefeatPathCostsGoldAndPersistsDeadAtZero()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            PartyFile before = repo.ReadParty(summary.Id);
            InventoryFile inventoryBefore = repo.ReadInventory(summary.Id);

            // The scan pins a total-wipe Defeat seed (the card's scenario:
            // the level-1 party vs the ×5.0 band — the wipe, not the
            // stalemate, is what pins the dead = 0 clamp).
            long seed = FindSeed(
                s => MirrorBattle(before, StrongLevel, EnemySize, s),
                r => r.Outcome == BattleOutcome.Defeat
                    && r.FinalState.Take(before.Active.Count).All(c => c.Hp <= 0),
                "a total-wipe defeat within 50 seeds");

            CombatFlowResult result = CombatFlow.RunBattle(
                repo, summary.Id, ThemeId, MonsterPartyId, StrongLevel, EnemySize, seed);

            Checks.Equal(BattleOutcome.Defeat, result.Outcome,
                "the level-1 party loses at dungeon level 100");
            Checks.True(result.Rewards is null, "defeat pays no rewards");

            // Gold dropped by exactly TpkPenaltyGold(beforeGold) (= gold/10).
            int expectedPenalty = CombatRewards.TpkPenaltyGold(inventoryBefore.Gold);
            Checks.Equal(expectedPenalty, result.GoldPenalty, "the penalty is gold/10");
            Checks.Equal(inventoryBefore.Gold - expectedPenalty, result.Inventory.Gold,
                "gold dropped by exactly the penalty");
            Checks.Equal(inventoryBefore.AmberShards, result.Inventory.AmberShards,
                "amber shards unchanged");
            Checks.Equal(inventoryBefore.Items.Count, result.Inventory.Items.Count,
                "the items are unchanged");

            // The members keep FinalState hp (dead = 0 — the clamp; D8: the
            // Cathedral revive flow is M2); tp persists; exp/level unchanged.
            BattleResult mirror = MirrorBattle(before, StrongLevel, EnemySize, seed);
            for (int i = 0; i < before.Active.Count; i++)
            {
                Character after = result.Party.Active[i];
                Checks.Equal(Math.Max(0, mirror.FinalState[i].Hp), after.Hp,
                    $"Active[{i}]: hp = FinalState hp clamped to ≥ 0");
                Checks.Equal(mirror.FinalState[i].Tp, after.Tp,
                    $"Active[{i}]: tp matches FinalState");
                Checks.Equal(before.Active[i].Exp, after.Exp,
                    $"Active[{i}]: exp unchanged (defeat grants nothing)");
                Checks.Equal(before.Active[i].Level, after.Level,
                    $"Active[{i}]: level unchanged (defeat grants nothing)");
            }

            // The total wipe pins the clamp: every fallen member persists
            // exactly Hp 0 — never a negative overshoot.
            Checks.True(result.Party.Active.All(c => c.Hp == 0),
                "every fallen member persists Hp 0 (dead = 0, D8)");
            Checks.True(result.Party.Active.All(c => c.Hp >= 0),
                "no persisted Hp is negative");

            // The reserves sit out — untouched.
            for (int i = 0; i < before.Reserves.Count; i++)
            {
                Checks.Equal(before.Reserves[i], result.Party.Reserves[i],
                    $"Reserves[{i}]: untouched");
            }

            // After the writes: the reads equal the result.
            CheckSameParty(repo.ReadParty(summary.Id), result.Party, "ReadParty == result.Party");
            CheckSameInventory(repo.ReadInventory(summary.Id), result.Inventory,
                "ReadInventory == result.Inventory");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The guards: an unknown monster party id throws EXACTLY
    /// <see cref="ArgumentException"/> (the MonsterStats guard — not a
    /// subclass) naming the id, and the guard fires BEFORE any write (the
    /// party.json/inventory.json bytes are unchanged). A null repository
    /// throws <see cref="ArgumentNullException"/> (the ThrowIfNull idiom).
    /// </summary>
    private static void UnknownPartyIdThrowsNamingIt()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            string partyPath = Path.Combine(root, "campaigns", summary.Id, "party.json");
            string inventoryPath = Path.Combine(root, "campaigns", summary.Id, "inventory.json");
            string partyBefore = File.ReadAllText(partyPath);
            string inventoryBefore = File.ReadAllText(inventoryPath);

            const string bogus = "not_a_monster_party";
            ArgumentException? thrown = CatchExact<ArgumentException>(() => CombatFlow.RunBattle(
                repo, summary.Id, ThemeId, bogus, LowLevel, EnemySize, 7));
            Checks.NotNull(thrown, "the unknown party id throws ArgumentException");
            if (thrown is not null)
            {
                Checks.True(thrown.Message.Contains(bogus, StringComparison.Ordinal),
                    "the message names the offending id");
            }

            // The guard fires before any write — the failed battle touched nothing.
            Checks.Equal(partyBefore, File.ReadAllText(partyPath),
                "the failed battle wrote no party.json");
            Checks.Equal(inventoryBefore, File.ReadAllText(inventoryPath),
                "the failed battle wrote no inventory.json");

            // The null-repository guard (the ThrowIfNull idiom).
            Checks.NotNull(CatchExact<ArgumentNullException>(() => CombatFlow.RunBattle(
                null!, summary.Id, ThemeId, MonsterPartyId, LowLevel, EnemySize, 7)),
                "a null repository throws ArgumentNullException");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The map-file invariant: combat writes ONLY party.json +
    /// inventory.json — every other campaign file (the dungeons/ map files
    /// and state files included, plus campaign.json / world.json /
    /// story/arc.json and the current pointer) is byte-identical after
    /// RunBattle, and no file is created or deleted (the card's Verify:
    /// "map files untouched — combat never writes dungeons").
    /// </summary>
    private static void CombatNeverTouchesMapFiles()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            Dictionary<string, string> before = FileSnapshot(root);
            Checks.True(before.Keys.Any(k => k.Contains("/dungeons/", StringComparison.Ordinal)),
                "the campaign holds dungeon files to compare");

            CombatFlow.RunBattle(repo, summary.Id, ThemeId, MonsterPartyId,
                LowLevel, EnemySize, DeterminismBattleSeed);

            Dictionary<string, string> after = FileSnapshot(root);

            // The same file set — combat creates and deletes nothing.
            Checks.True(before.Keys.OrderBy(k => k, StringComparer.Ordinal)
                    .SequenceEqual(after.Keys.OrderBy(k => k, StringComparer.Ordinal)),
                "RunBattle creates and deletes no files");

            // Everything except the two files RunBattle owns is
            // byte-identical.
            string ownedParty = $"campaigns/{summary.Id}/party.json";
            string ownedInventory = $"campaigns/{summary.Id}/inventory.json";
            foreach ((string relative, string content) in before)
            {
                if (relative == ownedParty || relative == ownedInventory)
                {
                    continue; // the two files RunBattle owns
                }

                Checks.True(after.TryGetValue(relative, out string? afterContent) && afterContent == content,
                    $"the file '{relative}' is byte-identical after the battle");
            }

            // The explicit card Verify: every dungeons/ map file is
            // byte-identical.
            foreach (string relative in before.Keys
                .Where(k => k.Contains("/dungeons/", StringComparison.Ordinal)))
            {
                Checks.Equal(before[relative], after[relative],
                    $"the dungeon file '{relative}' is byte-identical");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Helpers ----

    /// <summary>
    /// Scans seeds 1..50 and returns the FIRST seed whose mirrored battle
    /// satisfies <paramref name="qualifies"/> (the CombatEngineTests Probe
    /// idiom, seed-returning: the engine's hit chances clamp to 0.95, so a
    /// scripted setup cannot GUARANTEE a landing roll — the scan picks the
    /// seed deterministically instead, and RunBattle then replays that exact
    /// seed); a setup that never qualifies within the scan throws (the suite
    /// runner records it as a failure).
    /// </summary>
    private static long FindSeed(
        Func<long, BattleResult> probe, Func<BattleResult, bool> qualifies, string what)
    {
        for (long seed = 1; seed <= 50; seed++)
        {
            if (qualifies(probe(seed)))
            {
                return seed;
            }
        }

        throw new InvalidOperationException($"No seed within 1..50 qualified: {what}");
    }

    /// <summary>
    /// The engine mirror of RunBattle's battle step: the same combatant
    /// projections (the pristine party), the same MonsterStats enemies and
    /// the same placeholder policy — deterministic, so RunBattle's engine
    /// call yields the identical BattleResult (the test's FinalState oracle).
    /// </summary>
    private static BattleResult MirrorBattle(PartyFile party, int dungeonLevel, int size, long battleSeed) =>
        CombatEngine.Simulate(
            new BattleRequest(battleSeed,
                [.. party.Active.Select(Combatant.FromCharacter)],
                MonsterStats.ForParty(ThemeId, MonsterPartyId, dungeonLevel, size)),
            ctx => new BattleAction(BattleActionKind.Attack, ctx.LivingEnemies[0].Id));

    /// <summary>
    /// Asserts two BattleRewards are equal — xp, gold and the loot stacks
    /// element by element (the CombatEngineTests idiom — whole-record
    /// equality is NOT usable: the Items lists are freshly allocated per
    /// payout; InventoryItem records compare by value).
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
    /// Asserts two payouts agree on presence AND content (both null, or
    /// both non-null and equal — <see cref="CheckSameRewards"/>).
    /// </summary>
    private static void CheckSameRewardsOrBothNull(BattleRewards? expected, BattleRewards? actual, string what)
    {
        if (expected is null || actual is null)
        {
            Checks.True(expected is null && actual is null,
                $"{what}: the payout presence matches");
            return;
        }

        CheckSameRewards(expected, actual, what);
    }

    /// <summary>
    /// Asserts two PartyFiles are equal — counts first, then the characters
    /// element by element (Character is a record — value equality;
    /// whole-record equality is NOT usable: the Active/Reserves lists are
    /// freshly deserialized per read — the CampaignFactoryTests note).
    /// </summary>
    private static void CheckSameParty(PartyFile expected, PartyFile actual, string what)
    {
        Checks.Equal(expected.Active.Count, actual.Active.Count, $"{what}: Active count");
        for (int i = 0; i < Math.Min(expected.Active.Count, actual.Active.Count); i++)
        {
            Checks.Equal(expected.Active[i], actual.Active[i], $"{what}: Active[{i}]");
        }

        Checks.Equal(expected.Reserves.Count, actual.Reserves.Count, $"{what}: Reserves count");
        for (int i = 0; i < Math.Min(expected.Reserves.Count, actual.Reserves.Count); i++)
        {
            Checks.Equal(expected.Reserves[i], actual.Reserves[i], $"{what}: Reserves[{i}]");
        }
    }

    /// <summary>
    /// Asserts two InventoryFiles are equal — the gold/shard scalars first,
    /// then the item stacks element by element (InventoryItem is a record —
    /// value equality; the Items lists are freshly allocated, so
    /// whole-record equality is not usable).
    /// </summary>
    private static void CheckSameInventory(InventoryFile expected, InventoryFile actual, string what)
    {
        Checks.Equal(expected.Gold, actual.Gold, $"{what}: gold");
        Checks.Equal(expected.AmberShards, actual.AmberShards, $"{what}: amber shards");
        Checks.Equal(expected.Items.Count, actual.Items.Count, $"{what}: item stack count");
        for (int i = 0; i < Math.Min(expected.Items.Count, actual.Items.Count); i++)
        {
            Checks.Equal(expected.Items[i], actual.Items[i], $"{what}: item stack {i}");
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> and returns the EXACT-type exception
    /// it threw (the CampaignFactoryTests ThrowsExact idiom — a plain
    /// ArgumentException must not satisfy an ArgumentNullException check and
    /// vice versa), or null when nothing threw; an unexpected exception type
    /// propagates.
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

    /// <summary>
    /// Every file under <paramref name="root"/> recursively, keyed by
    /// ordinal '/'-separated relative path → file content (the
    /// byte-identity snapshot; the CampaignFactoryTests RelativeFiles idiom).
    /// </summary>
    private static Dictionary<string, string> FileSnapshot(string root)
    {
        var snapshot = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            snapshot[relative] = File.ReadAllText(file);
        }

        return snapshot;
    }

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-combatflow-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ---- T1.4: CombatFlow.ResolveOutcome direct-branch tests ----

    /// <summary>
    /// Direct <see cref="CombatFlow.ResolveOutcome"/> — the victory branch
    /// over a hand-built <see cref="BattleResult"/>: pays the same rewards as
    /// a fresh SeededRng(battleSeed) payout (gold/loot/amber shards + the D9
    /// integer equal exp split), overlays the FinalState Hp/Tp on the active
    /// members (reserves untouched) and persists party.json + inventory.json
    /// atomically (reads equal the result, no .tmp leftovers).
    /// </summary>
    private static void ResolveOutcomeVictoryPaysAndPersists()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            PartyFile before = repo.ReadParty(summary.Id);
            InventoryFile inventoryBefore = repo.ReadInventory(summary.Id);
            const long seed = 777;

            BattleResult result = HandBuiltResult(BattleOutcome.Victory, before, hp: 2, tp: 1);

            CombatFlowResult resolved = CombatFlow.ResolveOutcome(
                repo, summary.Id, ThemeId, LowLevel, result, seed);

            Checks.Equal(BattleOutcome.Victory, resolved.Outcome, "victory: outcome propagated");
            Checks.NotNull(resolved.Rewards, "victory: rewards paid");
            Checks.Equal(0, resolved.GoldPenalty, "victory: no penalty");

            BattleRewards expectedRewards = CombatRewards.ForVictory(
                ThemeId, LowLevel, new SeededRng(seed));
            CheckSameRewards(expectedRewards, resolved.Rewards!,
                "victory: rewards match a fresh same-seed stream");

            Checks.Equal(inventoryBefore.Gold + expectedRewards.Gold, resolved.Inventory.Gold,
                "victory: gold increased by exactly rewards.Gold");
            Checks.Equal(expectedRewards.Items.Sum(i => i.Qty), resolved.Inventory.Items.Sum(i => i.Qty),
                "victory: loot merged into the inventory");
            Checks.Equal(inventoryBefore.AmberShards, resolved.Inventory.AmberShards,
                "victory: amber shards unchanged");

            int share = expectedRewards.Xp / before.Active.Count;
            for (int i = 0; i < before.Active.Count; i++)
            {
                Checks.Equal(before.Active[i].Exp + share, resolved.Party.Active[i].Exp,
                    $"victory Active[{i}]: exp increased by the D9 equal share");
                Checks.Equal(before.Active[i].Level, resolved.Party.Active[i].Level,
                    $"victory Active[{i}]: no level-up in this scenario");
                Checks.Equal(2, resolved.Party.Active[i].Hp,
                    $"victory Active[{i}]: hp overlaid from FinalState");
                Checks.Equal(1, resolved.Party.Active[i].Tp,
                    $"victory Active[{i}]: tp overlaid from FinalState");
            }

            for (int i = 0; i < before.Reserves.Count; i++)
            {
                Checks.Equal(before.Reserves[i], resolved.Party.Reserves[i],
                    $"victory Reserves[{i}]: untouched");
            }

            CheckSameParty(repo.ReadParty(summary.Id), resolved.Party,
                "victory: ReadParty == result.Party");
            CheckSameInventory(repo.ReadInventory(summary.Id), resolved.Inventory,
                "victory: ReadInventory == result.Inventory");
            Checks.True(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Length == 0,
                "victory: no .tmp leftovers");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Direct <see cref="CombatFlow.ResolveOutcome"/> — reports exactly the
    /// active members who gained a level on a victory: seed one member just
    /// below the next threshold, resolve, and assert <see
    /// cref="CombatFlowResult.LevelUps"/> names that member with the
    /// before/after levels (and only that member).
    /// </summary>
    private static void ResolveOutcomeReportsLevelUps()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            PartyFile before = repo.ReadParty(summary.Id);
            Character first = before.Active[0];
            Character seededFirst = first with { Exp = Progression.ExpToNext(first.Level) - 1 };
            var seededActive = before.Active.ToArray();
            seededActive[0] = seededFirst;
            PartyFile seeded = before with { Active = seededActive };
            repo.WriteParty(summary.Id, seeded);

            BattleResult result = HandBuiltResult(BattleOutcome.Victory, seeded, hp: 2, tp: 1);
            CombatFlowResult resolved = CombatFlow.ResolveOutcome(
                repo, summary.Id, ThemeId, LowLevel, result, 777);

            Checks.Equal(1, resolved.LevelUps.Count, "level-up report: exactly one member leveled up");
            CharacterLevelUp levelUp = resolved.LevelUps[0];
            Checks.Equal(seededFirst.Id, levelUp.CharacterId, "level-up report: character id matches");
            Checks.Equal(seededFirst.Name, levelUp.Name, "level-up report: character name matches");
            Checks.Equal(seededFirst.Level, levelUp.PreviousLevel, "level-up report: previous level matches");
            Checks.Equal(resolved.Party.Active[0].Level, levelUp.NewLevel,
                "level-up report: new level matches the persisted member");
            Checks.True(levelUp.NewLevel > levelUp.PreviousLevel,
                "level-up report: new level is higher than previous level");
            for (int i = 1; i < before.Active.Count; i++)
            {
                Checks.Equal(before.Active[i].Level, resolved.Party.Active[i].Level,
                    $"level-up report: Active[{i}] did not level up");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Direct <see cref="CombatFlow.ResolveOutcome"/> — the defeat branch
    /// over a hand-built <see cref="BattleResult"/>: spends exactly
    /// <see cref="CombatRewards.TpkPenaltyGold"/>(gold), grants no rewards,
    /// clamps the negative FinalState overshoot to Hp 0 (dead = 0), overlays
    /// the Tp, leaves exp/level/reserves untouched and persists both files.
    /// </summary>
    private static void ResolveOutcomeDefeatSpendsPenaltyAndPersistsDead()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            PartyFile before = repo.ReadParty(summary.Id);
            InventoryFile inventoryBefore = repo.ReadInventory(summary.Id);

            BattleResult result = HandBuiltResult(BattleOutcome.Defeat, before, hp: -5, tp: 1);

            CombatFlowResult resolved = CombatFlow.ResolveOutcome(
                repo, summary.Id, ThemeId, StrongLevel, result, 99);

            Checks.Equal(BattleOutcome.Defeat, resolved.Outcome, "defeat: outcome propagated");
            Checks.True(resolved.Rewards is null, "defeat: no rewards");

            int expectedPenalty = CombatRewards.TpkPenaltyGold(inventoryBefore.Gold);
            Checks.Equal(expectedPenalty, resolved.GoldPenalty, "defeat: penalty is gold/10");
            Checks.Equal(inventoryBefore.Gold - expectedPenalty, resolved.Inventory.Gold,
                "defeat: gold reduced by exactly the penalty");
            Checks.Equal(inventoryBefore.AmberShards, resolved.Inventory.AmberShards,
                "defeat: amber shards unchanged");
            Checks.Equal(inventoryBefore.Items.Count, resolved.Inventory.Items.Count,
                "defeat: items unchanged");

            for (int i = 0; i < before.Active.Count; i++)
            {
                Checks.Equal(0, resolved.Party.Active[i].Hp,
                    $"defeat Active[{i}]: dead persists Hp 0 (clamped)");
                Checks.Equal(1, resolved.Party.Active[i].Tp,
                    $"defeat Active[{i}]: tp overlaid from FinalState");
                Checks.Equal(before.Active[i].Exp, resolved.Party.Active[i].Exp,
                    $"defeat Active[{i}]: exp unchanged");
                Checks.Equal(before.Active[i].Level, resolved.Party.Active[i].Level,
                    $"defeat Active[{i}]: level unchanged");
            }

            for (int i = 0; i < before.Reserves.Count; i++)
            {
                Checks.Equal(before.Reserves[i], resolved.Party.Reserves[i],
                    $"defeat Reserves[{i}]: untouched");
            }

            CheckSameParty(repo.ReadParty(summary.Id), resolved.Party,
                "defeat: ReadParty == result.Party");
            CheckSameInventory(repo.ReadInventory(summary.Id), resolved.Inventory,
                "defeat: ReadInventory == result.Inventory");
            Checks.True(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Length == 0,
                "defeat: no .tmp leftovers");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Direct <see cref="CombatFlow.ResolveOutcome"/> — the fled branch over
    /// a hand-built <see cref="BattleResult"/>: no rewards, no penalty, the
    /// inventory is unchanged, but the FinalState Hp/Tp are still overlaid
    /// and persisted (exp/level/reserves untouched, reads equal the result).
    /// </summary>
    private static void ResolveOutcomeFledChangesNothingButPersistsPools()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            PartyFile before = repo.ReadParty(summary.Id);
            InventoryFile inventoryBefore = repo.ReadInventory(summary.Id);

            BattleResult result = HandBuiltResult(BattleOutcome.Fled, before, hp: 1, tp: 0);

            CombatFlowResult resolved = CombatFlow.ResolveOutcome(
                repo, summary.Id, ThemeId, LowLevel, result, 123);

            Checks.Equal(BattleOutcome.Fled, resolved.Outcome, "fled: outcome propagated");
            Checks.True(resolved.Rewards is null, "fled: no rewards");
            Checks.Equal(0, resolved.GoldPenalty, "fled: no penalty");
            CheckSameInventory(inventoryBefore, resolved.Inventory, "fled: inventory unchanged");

            for (int i = 0; i < before.Active.Count; i++)
            {
                Checks.Equal(1, resolved.Party.Active[i].Hp,
                    $"fled Active[{i}]: hp overlaid from FinalState");
                Checks.Equal(0, resolved.Party.Active[i].Tp,
                    $"fled Active[{i}]: tp overlaid from FinalState");
                Checks.Equal(before.Active[i].Exp, resolved.Party.Active[i].Exp,
                    $"fled Active[{i}]: exp unchanged");
                Checks.Equal(before.Active[i].Level, resolved.Party.Active[i].Level,
                    $"fled Active[{i}]: level unchanged");
            }

            for (int i = 0; i < before.Reserves.Count; i++)
            {
                Checks.Equal(before.Reserves[i], resolved.Party.Reserves[i],
                    $"fled Reserves[{i}]: untouched");
            }

            CheckSameParty(repo.ReadParty(summary.Id), resolved.Party,
                "fled: ReadParty == result.Party");
            CheckSameInventory(repo.ReadInventory(summary.Id), resolved.Inventory,
                "fled: ReadInventory == result.Inventory");
            Checks.True(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Length == 0,
                "fled: no .tmp leftovers");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Direct <see cref="CombatFlow.ResolveOutcome"/> determinism + write
    /// scope: the same campaign + hand-built result + seed across two roots
    /// yields equal results and byte-identical party.json/inventory.json; the
    /// repository is the only write path (same file set, every other file
    /// byte-identical, no .tmp leftovers).
    /// </summary>
    private static void ResolveOutcomeDeterminismAndWriteScope()
    {
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        try
        {
            SaveRepository repoA = new(rootA);
            SaveRepository repoB = new(rootB);
            CampaignSummary a = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repoA, null));
            CampaignSummary b = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repoB, null));

            PartyFile beforeA = repoA.ReadParty(a.Id);
            BattleResult resultA = HandBuiltResult(BattleOutcome.Victory, beforeA, hp: 2, tp: 1);

            Dictionary<string, string> snapshotBefore = FileSnapshot(rootA);

            CombatFlowResult first = CombatFlow.ResolveOutcome(
                repoA, a.Id, ThemeId, LowLevel, resultA, DeterminismBattleSeed);
            CombatFlowResult second = CombatFlow.ResolveOutcome(
                repoB, b.Id, ThemeId, LowLevel, resultA, DeterminismBattleSeed);

            Checks.Equal(first.Outcome, second.Outcome, "determinism: same outcome");
            Checks.Equal(first.GoldPenalty, second.GoldPenalty, "determinism: same penalty");
            CheckSameRewardsOrBothNull(first.Rewards, second.Rewards, "determinism: same rewards");
            CheckSameParty(first.Party, second.Party, "determinism: same party result");
            CheckSameInventory(first.Inventory, second.Inventory, "determinism: same inventory result");

            string partyA = File.ReadAllText(Path.Combine(rootA, "campaigns", a.Id, "party.json"));
            string partyB = File.ReadAllText(Path.Combine(rootB, "campaigns", b.Id, "party.json"));
            string inventoryA = File.ReadAllText(Path.Combine(rootA, "campaigns", a.Id, "inventory.json"));
            string inventoryB = File.ReadAllText(Path.Combine(rootB, "campaigns", b.Id, "inventory.json"));
            Checks.True(partyA == partyB,
                "determinism: party.json is byte-identical across roots");
            Checks.True(inventoryA == inventoryB,
                "determinism: inventory.json is byte-identical across roots");

            Dictionary<string, string> snapshotAfter = FileSnapshot(rootA);
            Checks.True(snapshotBefore.Keys.OrderBy(k => k, StringComparer.Ordinal)
                    .SequenceEqual(snapshotAfter.Keys.OrderBy(k => k, StringComparer.Ordinal)),
                "write scope: ResolveOutcome creates and deletes no files");

            string ownedParty = $"campaigns/{a.Id}/party.json";
            string ownedInventory = $"campaigns/{a.Id}/inventory.json";
            foreach ((string relative, string content) in snapshotBefore)
            {
                if (relative == ownedParty || relative == ownedInventory)
                {
                    continue; // the two files ResolveOutcome owns
                }

                Checks.True(snapshotAfter.TryGetValue(relative, out string? afterContent)
                        && afterContent == content,
                    $"write scope: the file '{relative}' is byte-identical");
            }

            Checks.True(Directory.GetFiles(rootA, "*.tmp", SearchOption.AllDirectories).Length == 0,
                "write scope: no .tmp leftovers");
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
        }
    }

    /// <summary>
    /// Direct <see cref="CombatFlow.ResolveOutcome"/> argument guards: a null
    /// repository and a null result each throw exactly
    /// <see cref="ArgumentNullException"/> before any write.
    /// </summary>
    private static void ResolveOutcomeGuards()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));
            PartyFile before = repo.ReadParty(summary.Id);
            BattleResult result = HandBuiltResult(BattleOutcome.Victory, before, hp: 2, tp: 1);

            Checks.NotNull(CatchExact<ArgumentNullException>(() => CombatFlow.ResolveOutcome(
                null!, summary.Id, ThemeId, LowLevel, result, 7)),
                "ResolveOutcome: null repository throws ArgumentNullException");
            Checks.NotNull(CatchExact<ArgumentNullException>(() => CombatFlow.ResolveOutcome(
                repo, summary.Id, ThemeId, LowLevel, null!, 7)),
                "ResolveOutcome: null result throws ArgumentNullException");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Hand-builds a finished <see cref="BattleResult"/> for a direct
    /// <see cref="CombatFlow.ResolveOutcome"/> call: one FinalState entry per
    /// active member (projected via <see cref="Combatant.FromCharacter"/>)
    /// carrying the given Hp/Tp, no enemies, no log.
    /// </summary>
    private static BattleResult HandBuiltResult(
        BattleOutcome outcome, PartyFile party, int hp, int tp)
    {
        var finalState = new List<Combatant>(party.Active.Count);
        foreach (Character member in party.Active)
        {
            finalState.Add(Combatant.FromCharacter(member) with { Hp = hp, Tp = tp });
        }

        return new BattleResult(outcome, 1, [], finalState);
    }
}
