using System.Text.Json;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite encoding the M1 acceptance gate (T4.1 — the FINAL card of M1; spec
// §20 milestone row "class tree, characters, dungeon generator + QuestBinder,
// combat, saves — headless tests green; seeded maps deterministic &
// connected" + §18 Core testing, Appendix A.1): the HEADLESS SIGN-OFF
// EVIDENCE. Every check drives Core DIRECTLY — no CLI, no window — on
// Guid-named temp roots under Path.GetTempPath()/opencode (created/cleaned
// per test) — the real data dir is NEVER touched.
//
// The seven checks (the card's Do list):
//   1. MapRegression — the same campaign seed in TWO roots carves
//      byte-identical dungeon files; a different seed produces different
//      maps; a direct DungeonGenerator.Generate determinism re-check; and a
//      LIGHT BFS entrance→exit reachability spot-check on one campaign
//      dungeon's floor 0 (connectivity is proven thoroughly by
//      GeneratorTests — this is a light re-check, not a proof).
//   2. CharacterDeterminism — the same seed in two roots writes
//      byte-identical party.json; the rosters are equal record-wise and
//      Progression.Attributes / Progression.Derive agree per character.
//   3. ClassTreeInvariants — 20 classes (4 base / 8 branch / 8 elite);
//      every base line carries exactly 2 branches (MinLevel 10) and each
//      branch exactly ONE elite (MinLevel 20) — the §8.2 shape.
//   4. ProgressionInvariants — the §8.3 anchor ExpToNext(24) ∈
//      [43500..44000]; the level-100 cap (ExpToNext 0 + exp frozen past
//      it); a multi-level GrantExp jumps ≥ 2 levels and leaves Hp/Tp
//      untouched.
//   5. CombatDeterminismAndSims — the same BattleRequest simulates to an
//      identical Outcome/Rounds/Log twice; and N=20 battles across the
//      3 themes × 3 dungeon levels (5/15/25 — spanning the §12.3
//      multiplier bands) × 2 party compositions (the level-1 starting
//      roster + a level-12 stacked roster), rotating over the 18 grid
//      cells — EVERY sim terminates (Victory/Defeat/Fled; no exception;
//      rounds ≤ MaxRounds).
//   6. SaveRoundTrip — campaign create → CombatFlow battle (a
//      scan-pinned victory) → party.json/inventory.json re-read equal what
//      was written, world.json re-serializes unchanged, the D9 equal share
//      lands on every active member, and the dungeons/ map files are
//      byte-identical after the battle (combat never writes dungeons).
//   7. PartyRulesEndToEnd — the 6/2 starting roster is already AT the §8.1
//      cap of 6 active members (a recruit attempt throws
//      InvalidOperationException), dismissing one member and recruiting it
//      back proves the fill path (the count never exceeds the cap), and
//      the capped party persists and reads back whole through the
//      repository.
//
// Per D7 the assertions are invariants, bounds, counts and determinism —
// the card's explicit anchors (the ExpToNext Lv-24 range, the 20-class
// count, the 10/20 thresholds, the N=20 sims) are the card-specified
// Verify requirements, asserted as counts/ranges, never as magic formula
// outputs. Fixed seeds only — no wall clock, no System.Random, no GUIDs in
// the tested paths (CI-safe). THIS GREEN RUN IS THE M1 HEADLESS SIGN-OFF
// EVIDENCE (suite count 29 → 30); the output tail is recorded in the
// phase-4 commit.

/// <summary>
/// Suite encoding the §20 M1 acceptance gate (T4.1 — the final card of M1,
/// the headless sign-off evidence): map regression, character determinism,
/// the class-tree invariants, the progression invariants, combat
/// determinism + the N=20 battle sims, the save round-trip through
/// <see cref="CombatFlow"/>, and the ≤6 active party rule — all driven
/// headlessly through Core directly (no CLI, no window).
/// </summary>
public static class M1AcceptanceTests
{
    /// <summary>The fixture campaign name (mirrors CampaignFactoryTests).</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>The fixture premise (mirrors CampaignFactoryTests).</summary>
    private const string Premise = "The duke is dead; the roads are bandit-riddled.";

    /// <summary>The fixture seed — 12345 = 0x3039, so the id is campaign_00003039.</summary>
    private const long FixtureSeed = 12345;

    /// <summary>The §8.1 active-party cap ("up to 6" — a structural rule, not a formula output).</summary>
    private const int MaxActiveParty = 6;

    /// <summary>The three v1 themes the sim grid spans (§15.7).</summary>
    private static readonly string[] SimThemeIds = ["crypt", "ember", "frost"];

    /// <summary>
    /// The three sim dungeon levels — spanning the §12.3 multiplier bands
    /// (5 → band 0 ×1.0, 15 → band 1 ×1.6, 25 → band 2 ×2.4).
    /// </summary>
    private static readonly int[] SimDungeonLevels = [5, 15, 25];

    /// <summary>The number of battle sims (the card's Verify: N=20).</summary>
    private const int SimCount = 20;

    /// <summary>The fixed battle-seed base of the sim scan (no flaky seeds — CI-safe).</summary>
    private const long SimSeedBase = 7000;

    /// <summary>The save round-trip scenario's theme (the card's crypt band0 scenario).</summary>
    private const string RoundTripThemeId = "crypt";

    /// <summary>The save round-trip scenario's monster party (Vermin Nest — §12.3 weak band).</summary>
    private const string RoundTripMonsterPartyId = "crypt_band0_vermin";

    /// <summary>The save round-trip scenario's low dungeon level (the ×1.0 band).</summary>
    private const int RoundTripLevel = 3;

    /// <summary>The save round-trip scenario's enemy party size (the §12.3 2–4 range).</summary>
    private const int RoundTripEnemySize = 2;

    public static void Run()
    {
        MapRegression();              // 1 — seeded maps deterministic & connected (light)
        CharacterDeterminism();       // 2 — same seed → identical roster + derived stats
        ClassTreeInvariants();        // 3 — 20 classes; 2 branches + 2 elites per base line; 10/20
        ProgressionInvariants();      // 4 — Lv-24 anchor, cap 100, multi-level GrantExp
        CombatDeterminismAndSims();   // 5 — identical Log/Result twice + N=20 terminating sims
        SaveRoundTrip();              // 6 — CombatFlow battle → files re-read equal; maps untouched
        PartyRulesEndToEnd();         // 7 — ≤6 active enforced end-to-end via PartyOps
    }

    // ═══ 1 — map regression (§20: "seeded maps deterministic & connected") ═══

    /// <summary>
    /// The map-regression half of the gate: the SAME campaign seed in TWO
    /// temp roots carves BYTE-IDENTICAL dungeon files (the raw
    /// dungeons/&lt;id&gt;.json bytes, every dungeon id); a DIFFERENT seed
    /// produces different maps (at least one dungeon's content differs —
    /// quest 0 is always the crypt starter, so the two campaigns always
    /// share at least dg_crypt_01); a direct <see
    /// cref="DungeonGenerator.Generate"/> determinism re-check (the same
    /// request twice → identical serialization); and a LIGHT BFS
    /// entrance→exit reachability spot-check on one campaign dungeon's
    /// floor 0 (connectivity is proven thoroughly by GeneratorTests — this
    /// is a light re-check: flood-fill the walkable cells from the
    /// entrance tile, the exit must be reached).
    /// </summary>
    private static void MapRegression()
    {
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        string rootC = NewTempRoot();
        try
        {
            // Same seed → same campaign id + byte-identical dungeon files.
            CampaignSummary a = CreateCampaign(rootA, FixtureSeed);
            CampaignSummary b = CreateCampaign(rootB, FixtureSeed);
            Checks.Equal(a.Id, b.Id, "map regression: the same seed produces the same campaign id");
            Checks.True(a.DungeonIds.Count > 0,
                "map regression: the campaign carves dungeons to compare");

            foreach (string dungeonId in a.DungeonIds)
            {
                string textA = File.ReadAllText(DungeonPath(rootA, a.Id, dungeonId));
                string textB = File.ReadAllText(DungeonPath(rootB, b.Id, dungeonId));
                Checks.True(textA == textB,
                    $"map regression: dungeon '{dungeonId}' is byte-identical across same-seed campaigns");
            }

            // Different seeds → different maps (robust: a shared id whose
            // content differs, or differing id sets).
            CampaignSummary other = CreateCampaign(rootC, FixtureSeed + 1);
            Dictionary<string, string> mapsA = DungeonMapSnapshot(rootA, a.Id);
            Dictionary<string, string> mapsOther = DungeonMapSnapshot(rootC, other.Id);
            bool anyDungeonDiffers = false;
            foreach ((string dungeonId, string contentA) in mapsA)
            {
                if (mapsOther.TryGetValue(dungeonId, out string? contentOther)
                    && contentA != contentOther)
                {
                    anyDungeonDiffers = true;
                    break;
                }
            }

            Checks.True(anyDungeonDiffers
                    || !new HashSet<string>(mapsA.Keys, StringComparer.Ordinal).SetEquals(mapsOther.Keys),
                "map regression: different campaign seeds produce different maps");

            // The lighter direct check: the generator itself is deterministic
            // per seed (True — the strings are kilobytes each, the
            // CampaignFactoryTests idiom).
            DungeonRequest request = new("dg_sr_crypt", "crypt", 2, 12, 918273);
            string jsonFirst = JsonSerializer.Serialize(DungeonGenerator.Generate(request));
            string jsonSecond = JsonSerializer.Serialize(DungeonGenerator.Generate(request));
            Checks.True(jsonFirst == jsonSecond,
                "map regression: DungeonGenerator.Generate is deterministic per seed");

            // The LIGHT connectivity spot-check: campaign A's first dungeon,
            // floor 0 — flood-fill the walkable cells from the entrance
            // tile; the exit tile must be reached.
            DungeonFile dungeon = new SaveRepository(rootA).ReadDungeon(a.Id, a.DungeonIds[0]);
            FloorFile floor = dungeon.Floors[0];
            Grid grid = Grid.FromRowStrings(floor.Tiles.Split('\n'));
            string ctx = $"map regression: '{a.DungeonIds[0]}' floor 0";
            Point? entrance = FindFirstTile(grid, TileCode.Entrance);
            Point? exit = FindFirstTile(grid, TileCode.Exit);
            Checks.NotNull(entrance, $"{ctx}: the floor carries an entrance tile");
            Checks.NotNull(exit, $"{ctx}: the floor carries an exit tile");
            if (entrance is not null && exit is not null)
            {
                Checks.True(FloodFillReaches(grid, entrance.Value, exit.Value),
                    $"{ctx}: the exit is reachable from the entrance over walkable cells");
            }
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
            CleanupTempRoot(rootC);
        }
    }

    // ═══ 2 — character determinism ═══════════════════════════════════════════

    /// <summary>
    /// Character determinism: the same campaign seed in two temp roots
    /// writes BYTE-IDENTICAL party.json files; the read-back rosters are
    /// equal record-wise (Character is a record — value equality covers
    /// every persisted field) and <see cref="Progression.Attributes"/> /
    /// <see cref="Progression.Derive"/> agree per character (same seed →
    /// same roster + same derived stats).
    /// </summary>
    private static void CharacterDeterminism()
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

            // The party.json bytes are identical across the two roots.
            string partyTextA = File.ReadAllText(Path.Combine(rootA, "campaigns", a.Id, "party.json"));
            string partyTextB = File.ReadAllText(Path.Combine(rootB, "campaigns", b.Id, "party.json"));
            Checks.True(partyTextA == partyTextB,
                "character determinism: party.json is byte-identical across same-seed campaigns");

            // The rosters + the derived stats per character.
            PartyFile pa = repoA.ReadParty(a.Id);
            PartyFile pb = repoB.ReadParty(b.Id);
            Checks.Equal(6, pa.Active.Count, "character determinism: Active count");
            Checks.Equal(2, pa.Reserves.Count, "character determinism: Reserves count");
            for (int i = 0; i < pa.Active.Count; i++)
            {
                string ctx = $"character determinism: Active[{i}]";
                Checks.Equal(pa.Active[i], pb.Active[i], $"{ctx}: the roster record");
                Checks.Equal(Progression.Attributes(pa.Active[i]), Progression.Attributes(pb.Active[i]),
                    $"{ctx}: the attributes");
                Checks.Equal(Progression.Derive(pa.Active[i]), Progression.Derive(pb.Active[i]),
                    $"{ctx}: the derived stats");
            }

            for (int i = 0; i < pa.Reserves.Count; i++)
            {
                string ctx = $"character determinism: Reserves[{i}]";
                Checks.Equal(pa.Reserves[i], pb.Reserves[i], $"{ctx}: the roster record");
                Checks.Equal(Progression.Attributes(pa.Reserves[i]), Progression.Attributes(pb.Reserves[i]),
                    $"{ctx}: the attributes");
                Checks.Equal(Progression.Derive(pa.Reserves[i]), Progression.Derive(pb.Reserves[i]),
                    $"{ctx}: the derived stats");
            }
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
        }
    }

    // ═══ 3 — class-tree invariants (§8.2 / Appendix A.3) ═════════════════════

    /// <summary>
    /// The class-tree shape: 20 classes (4 base / 8 branch / 8 elite);
    /// every base line carries EXACTLY 2 branches (MinLevel 10 — the §8.2
    /// threshold) and each branch EXACTLY ONE elite child (MinLevel 20 —
    /// the §8.2 threshold) hanging off it; bases are level 1 with no
    /// parent. Structure only (ids/tiers/thresholds/parentage) — every
    /// attribute vector is a tunable placeholder (D7).
    /// </summary>
    private static void ClassTreeInvariants()
    {
        Checks.Equal(20, ClassTree.All.Count, "class tree: 20 classes (§8.2)");
        Checks.Equal(4, ClassTree.All.Count(c => c.Tier == "base"),
            "class tree: 4 base classes");
        Checks.Equal(8, ClassTree.All.Count(c => c.Tier == "branch"),
            "class tree: 8 branch classes");
        Checks.Equal(8, ClassTree.All.Count(c => c.Tier == "elite"),
            "class tree: 8 elite classes");

        foreach (ClassDef baseClass in ClassTree.All.Where(c => c.Tier == "base"))
        {
            string ctx = $"class tree: base '{baseClass.Id}'";
            Checks.Equal(1, baseClass.MinLevel, $"{ctx}: the base unlocks at level 1");
            Checks.True(baseClass.ParentId is null, $"{ctx}: the base has no parent");

            // Every base line has exactly 2 branches (Appendix A.3).
            IReadOnlyList<ClassDef> branches = ClassTree.BranchesOf(baseClass.Id);
            Checks.Equal(2, branches.Count, $"{ctx}: exactly 2 branches");
            foreach (ClassDef branch in branches)
            {
                Checks.Equal(10, branch.MinLevel,
                    $"{ctx}: branch '{branch.Id}' unlocks at level 10 (§8.2)");
                Checks.Equal(baseClass.Id, branch.ParentId,
                    $"{ctx}: branch '{branch.Id}' hangs off the base");

                // Each branch has exactly ONE elite child at level 20.
                Checks.Equal(1, ClassTree.All.Count(c => c.Tier == "elite" && c.ParentId == branch.Id),
                    $"{ctx}: branch '{branch.Id}' has exactly ONE elite child");
                ClassDef? elite = ClassTree.EliteOf(branch.Id);
                Checks.NotNull(elite, $"{ctx}: branch '{branch.Id}' carries an elite");
                if (elite is not null)
                {
                    Checks.Equal(20, elite.MinLevel,
                        $"{ctx}: elite '{elite.Id}' unlocks at level 20 (§8.2)");
                }
            }
        }
    }

    // ═══ 4 — progression invariants (§8.3 / §6.3) ════════════════════════════

    /// <summary>
    /// The progression invariants: the §8.3 anchor — ExpToNext(24) lies in
    /// the card's [43500..44000] range (≈ round(40·24^2.2)); the level-100
    /// hard cap — ExpToNext(100) is 0 and GrantExp past the cap leaves the
    /// character unchanged (exp frozen); and the multi-level GrantExp —
    /// granting the sum of the first three thresholds (the API's own
    /// thresholds — no magic numbers, D7) jumps ≥ 2 levels, leaves exp
    /// below the new threshold, and never touches Hp/Tp.
    /// </summary>
    private static void ProgressionInvariants()
    {
        // The §8.3 anchor: Lv 24 → ~43.5k–44k (the card's range).
        Checks.Between(Progression.ExpToNext(24), 43_500, 44_000,
            "progression: ExpToNext(24) lies in the [43500..44000] anchor range");

        // The level-100 hard cap (§6.3): nothing more to earn; exp frozen.
        Checks.Equal(0L, Progression.ExpToNext(100),
            "progression: ExpToNext(100) is 0 (the cap)");
        Character capped = new("char_cap", "Capped", "human", "fighter", 100, 0, 24, 6,
            new CharacterEquipment(null, null, null, null, null),
            CharacterResistances.None, "lawful", "holy");
        Character afterCap = Progression.GrantExp(capped, 1_000);
        Checks.Equal(100, afterCap.Level,
            "progression: GrantExp past the cap leaves Level at 100");
        Checks.Equal(capped.Exp, afterCap.Exp,
            "progression: exp is frozen at the cap (the record comes back unchanged)");

        // The multi-level GrantExp: the first three thresholds' sum (the
        // API's own thresholds) jumps the level-1 recruit ≥ 2 levels.
        PartyFile roster = StartingRoster.Generate(FixtureSeed);
        Character recruit = roster.Active[0];
        Checks.Equal(1, recruit.Level,
            "progression: the fixture recruit starts at level 1");

        long threeThresholds = Progression.ExpToNext(1)
            + Progression.ExpToNext(2)
            + Progression.ExpToNext(3);
        Character leveled = Progression.GrantExp(recruit, threeThresholds);
        Checks.True(leveled.Level >= 3,
            $"progression: a three-threshold grant jumps ≥ 2 levels (got level {leveled.Level})");
        Checks.True(leveled.Exp < Progression.ExpToNext(leveled.Level),
            "progression: exp stays below the new level's threshold after the jump");
        Checks.Equal(recruit.Hp, leveled.Hp,
            "progression: GrantExp leaves Hp untouched");
        Checks.Equal(recruit.Tp, leveled.Tp,
            "progression: GrantExp leaves Tp untouched");
    }

    // ═══ 5 — combat determinism + sims (§9 / §12.3) ══════════════════════════

    /// <summary>
    /// Combat determinism + the sim sweep: ONE BattleRequest (the starting
    /// roster vs the band-0 vermin) simulates twice to an identical
    /// Outcome/Rounds/Log/FinalState (the engine's determinism contract);
    /// then the N=20 scan — 20 fixed seeds rotating over the 18 grid cells
    /// (3 themes × 3 dungeon levels × 2 party compositions: the level-1
    /// starting roster + a level-12 stacked roster built via GrantExp) —
    /// where EVERY battle must terminate: outcome ∈ {Victory, Defeat,
    /// Fled}, no exception, rounds ≤ MaxRounds (the placeholder
    /// always-attack policy; the enemies come from the theme band's first
    /// party at a size within its §12.3 range).
    /// </summary>
    private static void CombatDeterminismAndSims()
    {
        // The determinism pair: the same request → identical result twice.
        PartyFile roster = StartingRoster.Generate(FixtureSeed);
        List<Combatant> startingCombatants = [.. roster.Active.Select(Combatant.FromCharacter)];
        List<Combatant> stackedCombatants = [.. LeveledRoster().Select(Combatant.FromCharacter)];

        BattleRequest request = new(4242, startingCombatants,
            MonsterStats.ForParty("crypt", RoundTripMonsterPartyId, RoundTripLevel, RoundTripEnemySize));
        BattleResult first = CombatEngine.Simulate(request, AlwaysAttack);
        BattleResult second = CombatEngine.Simulate(request, AlwaysAttack);

        Checks.Equal(first.Outcome, second.Outcome,
            "combat determinism: the same outcome");
        Checks.Equal(first.Rounds, second.Rounds,
            "combat determinism: the same round count");
        Checks.Equal(first.Log.Count, second.Log.Count,
            "combat determinism: the same log length");
        for (int i = 0; i < Math.Min(first.Log.Count, second.Log.Count); i++)
        {
            Checks.Equal(first.Log[i], second.Log[i],
                $"combat determinism: log entry {i}");
        }

        Checks.Equal(first.FinalState.Count, second.FinalState.Count,
            "combat determinism: the same FinalState length");
        for (int i = 0; i < Math.Min(first.FinalState.Count, second.FinalState.Count); i++)
        {
            Checks.Equal(first.FinalState[i], second.FinalState[i],
                $"combat determinism: FinalState[{i}]");
        }

        // The N=20 sim sweep: the 20-seed scan rotates over the 18 grid
        // cells (every cell covered at least once — cells 0 and 1 twice).
        int cellsPerTheme = SimDungeonLevels.Length * 2; // 3 levels × 2 compositions
        int cellCount = SimThemeIds.Length * cellsPerTheme;
        for (int i = 0; i < SimCount; i++)
        {
            int cell = i % cellCount;
            int composition = cell % 2; // 0 = starting roster, 1 = stacked roster
            int levelIndex = (cell / 2) % SimDungeonLevels.Length;
            int themeIndex = cell / cellsPerTheme;
            string themeId = SimThemeIds[themeIndex];
            int dungeonLevel = SimDungeonLevels[levelIndex];
            long battleSeed = SimSeedBase + i; // fixed seeds — CI-safe, no flaky draws
            string ctx = $"combat sim {i}: {themeId} @ level {dungeonLevel}, "
                + (composition == 0 ? "starting roster" : "stacked roster");

            try
            {
                List<Combatant> combatants = composition == 0 ? startingCombatants : stackedCombatants;
                IReadOnlyList<Combatant> enemies = EnemyPartyFor(themeId, dungeonLevel);
                BattleRequest simRequest = new(battleSeed, combatants, enemies);
                BattleResult result = CombatEngine.Simulate(simRequest, AlwaysAttack);

                // Every battle terminates: a defined outcome, within the round cap.
                Checks.True(result.Outcome is BattleOutcome.Victory or BattleOutcome.Defeat or BattleOutcome.Fled,
                    $"{ctx}: the outcome is Victory/Defeat/Fled");
                Checks.True(result.Rounds >= 0 && result.Rounds <= simRequest.MaxRounds,
                    $"{ctx}: rounds {result.Rounds} lie in [0..{simRequest.MaxRounds}]");
            }
            catch (Exception ex)
            {
                // No exception may escape a sim — recorded as a failure with
                // the cell context (the suite keeps running).
                Checks.Fail($"{ctx}: the simulation threw",
                    $"{ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    // ═══ 6 — save round-trip (§5.2 / §9 resolution) ══════════════════════════

    /// <summary>
    /// The save round-trip: a seeded campaign → one <see
    /// cref="CombatFlow.RunBattle"/> battle (a scan-pinned VICTORY seed —
    /// the CombatFlowTests FindSeed idiom; the stacked vermin scenario at
    /// the ×1.0 level) → after the writes, ReadParty/ReadInventory equal
    /// what was written (element-wise), ReadWorld re-serializes UNCHANGED
    /// (combat never touches the world), the D9 equal share lands on every
    /// active member (gold increased by exactly rewards.Gold; no level-up —
    /// the share stays below the threshold), and every dungeons/ map file
    /// is byte-identical after the battle (combat never writes dungeons).
    /// </summary>
    private static void SaveRoundTrip()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            // The pre-battle state: the dungeon-file bytes, the party, the
            // inventory and the world.
            Dictionary<string, string> dungeonsBefore = DungeonMapSnapshot(root, summary.Id);
            Checks.True(dungeonsBefore.Count > 0,
                "save round-trip: the campaign holds dungeon files to compare");

            PartyFile before = repo.ReadParty(summary.Id);
            InventoryFile inventoryBefore = repo.ReadInventory(summary.Id);
            string worldBefore = JsonSerializer.Serialize(repo.ReadWorld(summary.Id));

            // The scan pins a Victory seed (the engine's hit chances clamp
            // to 0.95, so a scripted setup cannot GUARANTEE a landing roll —
            // the scan picks the seed deterministically); RunBattle then
            // replays that exact seed.
            long seed = FindSeed(
                s => MirrorBattle(before, s),
                r => r.Outcome == BattleOutcome.Victory,
                "a victory within 50 seeds");

            CombatFlowResult result = CombatFlow.RunBattle(
                repo, summary.Id, RoundTripThemeId, RoundTripMonsterPartyId,
                RoundTripLevel, RoundTripEnemySize, seed);

            Checks.Equal(BattleOutcome.Victory, result.Outcome,
                "save round-trip: the pinned scenario wins");
            Checks.NotNull(result.Rewards, "save round-trip: victory pays rewards");
            Checks.Equal(0, result.GoldPenalty, "save round-trip: victory carries no penalty");
            BattleRewards rewards = result.Rewards!;

            // The round-trip: the re-read files equal what was written.
            CheckSameParty(repo.ReadParty(summary.Id), result.Party,
                "save round-trip: ReadParty == result.Party");
            CheckSameInventory(repo.ReadInventory(summary.Id), result.Inventory,
                "save round-trip: ReadInventory == result.Inventory");
            Checks.Equal(worldBefore, JsonSerializer.Serialize(repo.ReadWorld(summary.Id)),
                "save round-trip: world.json is unchanged by combat");

            // D9 (light): gold increased by exactly rewards.Gold; every
            // active member's exp grew by the equal share — the share stays
            // below the level-up threshold, so no level-up occurs (the
            // scenario premise, computed from the API — no magic numbers).
            Checks.Equal(inventoryBefore.Gold + rewards.Gold, result.Inventory.Gold,
                "save round-trip: gold increased by exactly rewards.Gold");
            int share = rewards.Xp / before.Active.Count;
            Checks.True(share < Progression.ExpToNext(before.Active[0].Level),
                "save round-trip: the D9 share stays below the level-up threshold");
            for (int i = 0; i < before.Active.Count; i++)
            {
                Checks.Equal(before.Active[i].Exp + share, result.Party.Active[i].Exp,
                    $"save round-trip: Active[{i}] exp grew by the D9 equal share");
            }

            // The map files: byte-identical after the battle (combat never
            // writes dungeons — the card's Verify).
            Dictionary<string, string> dungeonsAfter = DungeonMapSnapshot(root, summary.Id);
            Checks.True(dungeonsBefore.Keys.OrderBy(k => k, StringComparer.Ordinal)
                    .SequenceEqual(dungeonsAfter.Keys.OrderBy(k => k, StringComparer.Ordinal)),
                "save round-trip: combat creates and deletes no dungeon files");
            foreach ((string dungeonId, string content) in dungeonsBefore)
            {
                Checks.Equal(content, dungeonsAfter[dungeonId],
                    $"save round-trip: dungeon '{dungeonId}' is byte-identical after the battle");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 7 — party rules (§8.1 "up to 6") ════════════════════════════════════

    /// <summary>
    /// The ≤6 active rule, end-to-end through <see cref="PartyOps"/>: the
    /// campaign's 6/2 starting roster is already AT the cap of 6 (a recruit
    /// attempt throws <see cref="InvalidOperationException"/> immediately
    /// and changes nothing); dismissing one active member and recruiting it
    /// back proves the fill path (the count never exceeds the cap), a
    /// recruit at the cap throws again, and the capped party persists
    /// through the repository and reads back whole (6 active + 2 reserves,
    /// records intact).
    /// </summary>
    private static void PartyRulesEndToEnd()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            // The campaign's 6/2 starting roster (owner decision 2026-12-26,
            // superseding D6's 4/4).
            PartyFile party = repo.ReadParty(summary.Id);
            Checks.Equal(6, party.Active.Count,
                "party rules: the campaign starts with 6 active members");
            Checks.Equal(2, party.Reserves.Count,
                "party rules: the campaign starts with 2 reserves");

            // The starting party is already AT the cap — a recruit attempt
            // throws right away and changes nothing.
            Checks.True(Throws<InvalidOperationException>(
                () => PartyOps.RecruitToActive(party, party.Reserves[0].Id)),
                $"party rules: recruiting with {MaxActiveParty} active members throws InvalidOperationException");
            Checks.Equal(MaxActiveParty, party.Active.Count,
                "party rules: the rejected recruit changed nothing");
            Checks.Equal(2, party.Reserves.Count,
                "party rules: the rejected recruit changed nothing");

            // Dismiss one active member (→ 5 active / 3 reserves), then
            // recruit it back — the fill path (the count never exceeds
            // the cap)...
            string displacedId = party.Active[0].Id;
            PartyFile dismissed = PartyOps.Dismiss(party, displacedId);
            Checks.Equal(MaxActiveParty - 1, dismissed.Active.Count,
                "party rules: the dismiss drops the active count by one");
            Checks.Equal(3, dismissed.Reserves.Count,
                "party rules: the dismissed member joined the reserves");

            PartyFile current = PartyOps.RecruitToActive(dismissed, displacedId);
            Checks.Equal(MaxActiveParty, current.Active.Count,
                $"party rules: the active party reaches the cap of {MaxActiveParty}");
            Checks.Equal(2, current.Reserves.Count,
                "party rules: the recruit back restores the 2 reserves");

            // ...and a recruit at the cap throws again — the cap is
            // enforced.
            Checks.True(Throws<InvalidOperationException>(
                () => PartyOps.RecruitToActive(current, current.Reserves[0].Id)),
                $"party rules: recruiting with {MaxActiveParty} active members throws InvalidOperationException");

            // End-to-end: the capped party persists and reads back whole.
            repo.WriteParty(summary.Id, current);
            PartyFile readBack = repo.ReadParty(summary.Id);
            Checks.Equal(MaxActiveParty, readBack.Active.Count,
                "party rules: the persisted party holds 6 active members");
            Checks.Equal(2, readBack.Reserves.Count,
                "party rules: the persisted party holds 2 reserves");
            for (int i = 0; i < current.Active.Count; i++)
            {
                Checks.Equal(current.Active[i], readBack.Active[i],
                    $"party rules: Active[{i}] persists whole");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Helpers ----

    /// <summary>
    /// Creates a campaign on a fresh repository over <paramref name="root"/>
    /// (the CampaignFactoryTests fixture idiom — the stub arc, the seeded
    /// roster + inventory).
    /// </summary>
    private static CampaignSummary CreateCampaign(string root, long seed) =>
        new CampaignFactory().Create(new CampaignOptions(
            CampaignName, Premise, seed, new SaveRepository(root), null));

    /// <summary>The on-disk path of one campaign dungeon file.</summary>
    private static string DungeonPath(string root, string campaignId, string dungeonId) =>
        Path.Combine(root, "campaigns", campaignId, "dungeons", dungeonId + ".json");

    /// <summary>
    /// Every dungeon file of one campaign, keyed by dungeon id → file
    /// content (the byte-identity snapshot; the CombatFlowTests
    /// FileSnapshot idiom scoped to the dungeons/ directory).
    /// </summary>
    private static Dictionary<string, string> DungeonMapSnapshot(string root, string campaignId)
    {
        var snapshot = new Dictionary<string, string>(StringComparer.Ordinal);
        string directory = Path.Combine(root, "campaigns", campaignId, "dungeons");
        if (!Directory.Exists(directory))
        {
            return snapshot;
        }

        foreach (string file in Directory.GetFiles(directory, "*.json"))
        {
            snapshot[Path.GetFileNameWithoutExtension(file)] = File.ReadAllText(file);
        }

        return snapshot;
    }

    /// <summary>
    /// The first cell (row-major scan) carrying <paramref name="code"/>, or
    /// null when the grid holds none.
    /// </summary>
    private static Point? FindFirstTile(Grid grid, TileCode code)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == code)
                {
                    return new Point(x, y);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Flood-fills the walkable cells from <paramref name="from"/> and
    /// reports whether <paramref name="to"/> is reached (the light
    /// connectivity spot-check — GeneratorTests proves connectivity
    /// thoroughly).
    /// </summary>
    private static bool FloodFillReaches(Grid grid, Point from, Point to)
    {
        var visited = new HashSet<Point>();
        var queue = new Queue<Point>();
        queue.Enqueue(from);
        visited.Add(from);
        while (queue.Count > 0)
        {
            Point cell = queue.Dequeue();
            foreach ((int x, int y) in grid.Neighbors4(cell.X, cell.Y))
            {
                if (grid.IsWalkable(x, y) && visited.Add(new Point(x, y)))
                {
                    queue.Enqueue(new Point(x, y));
                }
            }
        }

        return visited.Contains(to);
    }

    /// <summary>
    /// The enemy party of one sim cell: the theme band containing the
    /// dungeon level's first party (the §12.3 band clamp —
    /// <c>clamp(level / 10, 0, 2)</c>, the GeneratorTests idiom), at a size
    /// within the party's §12.3 2–4 range.
    /// </summary>
    private static IReadOnlyList<Combatant> EnemyPartyFor(string themeId, int dungeonLevel)
    {
        ThemeDef theme = ThemeCatalog.ById(themeId);
        int bandIndex = Math.Clamp(dungeonLevel / 10, 0, 2);
        ThemeBand band = theme.Bands.First(b => b.LevelBandIndex == bandIndex);
        PartyDef party = band.Parties[0];
        int size = Math.Clamp(3, party.MinSize, party.MaxSize); // the §12.3 2–4 range
        return MonsterStats.ForParty(themeId, party.Id, dungeonLevel, size);
    }

    /// <summary>
    /// The stacked roster: the fixture roster's active members leveled to
    /// 12 — the sum of the level 1..11 thresholds granted in one shot (the
    /// API's own thresholds — no magic numbers, D7).
    /// </summary>
    private static List<Character> LeveledRoster()
    {
        PartyFile roster = StartingRoster.Generate(FixtureSeed);
        long toLevel12 = 0;
        for (int level = 1; level <= 11; level++)
        {
            toLevel12 += Progression.ExpToNext(level);
        }

        return [.. roster.Active.Select(c => Progression.GrantExp(c, toLevel12))];
    }

    /// <summary>
    /// The placeholder party policy (the CombatFlowTests idiom): always
    /// attack the first living enemy.
    /// </summary>
    private static BattleAction AlwaysAttack(BattleContext context) =>
        new(BattleActionKind.Attack, context.LivingEnemies[0].Id);

    /// <summary>
    /// The engine mirror of <see cref="CombatFlow.RunBattle"/>'s battle
    /// step (the CombatFlowTests idiom): the same combatant projections,
    /// the same MonsterStats enemies and the same placeholder policy —
    /// deterministic, so RunBattle replays the pinned seed identically.
    /// </summary>
    private static BattleResult MirrorBattle(PartyFile party, long battleSeed) =>
        CombatEngine.Simulate(
            new BattleRequest(battleSeed,
                [.. party.Active.Select(Combatant.FromCharacter)],
                MonsterStats.ForParty(RoundTripThemeId, RoundTripMonsterPartyId,
                    RoundTripLevel, RoundTripEnemySize)),
            AlwaysAttack);

    /// <summary>
    /// Scans seeds 1..50 and returns the FIRST seed whose mirrored battle
    /// satisfies <paramref name="qualifies"/> (the CombatFlowTests
    /// FindSeed idiom — the engine's hit chances clamp to 0.95, so a
    /// scripted setup cannot GUARANTEE a landing roll; the scan picks the
    /// seed deterministically); a setup that never qualifies within the
    /// scan throws (the suite runner records it as a failure).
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
    /// Asserts two PartyFiles are equal — counts first, then the characters
    /// element by element (Character is a record — value equality; the
    /// CombatFlowTests idiom).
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
    /// then the item stacks element by element (the CombatFlowTests idiom).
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

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-m1acceptance-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}