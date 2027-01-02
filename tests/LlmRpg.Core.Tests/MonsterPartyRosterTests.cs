using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Phase 1 monster parties: persisted rosters at creation time (dead ends,
// quest Q tiles, POI placements), lookup identity, persistence round-trip,
// and no combat-time rolls (composition independent of battleSeed /
// StepsTaken, including affix prep).

/// <summary>
/// Phase 1 suite for <see cref="PartyRoster"/> plumbing: generation and
/// binding determinism, <see cref="DungeonRunner.ResolvePartyRoster"/>
/// precedence, JSON persistence, and the identity invariant of
/// <see cref="DungeonBattleFlow.PrepareTileBattle"/>.
/// </summary>
public static class MonsterPartyRosterTests
{
    public static void Run()
    {
        GeneratedRostersAreDeterministicAndBounded();
        QuestBinderRostersUseFeatureOnlyForMonsterAndPlacementForPoi();
        ResolvePartyRosterPrefersFeatureThenPlacement();
        RosterRoundTripsThroughDungeonFileIo();
        TileBattleIdentityInvariantHoldsWithAndWithoutAffixes();
        BossRosterComposesBossPlusMinions();
        EncounterPoolConsumptionCyclesWithoutExhaustion();
        PreRolledAffixesAreDeterministicAndResolve();
        QuestAndPoolAffixesArePreRolled();
        EveryGeneratedDungeonHasAtLeastEightMonsterParties();
        DepthScalingHardensWithFloor();
        QuestBinderMonsterUsesFloorBand();
        DeficitFillIsDeterministicAndBandAware();
        SingleFloorGenerationIsDeterministicIncludingFill();
        BoundChestBindsRetainRostersAndGuarantee();
    }

    /// <summary>Structural guarantee sweep: every generated dungeon (seeds
    /// 0..19 × floor counts 1, 2, 3, 4, levels 3/12/25, crypt; plus every
    /// V1 theme at level 12 over floors 1..4 × seeds 0..3) holds ≥ 8
    /// monster_party features, every floor meets its per-floor minimum
    /// (ceil(8/floors)), and every filled/natural party sits on a
    /// MonsterSpawn tile with a roster. A direct GenerateFloor with
    /// floorCount 5 (beyond Generate's 1..4 cap) also meets its minimum.</summary>
    private static void EveryGeneratedDungeonHasAtLeastEightMonsterParties()
    {
        foreach (int floors in new[] { 1, 2, 3, 4 })
        {
            foreach (int seed in Enumerable.Range(0, 20))
            {
                int[] levels = [3, 12, 25];
                int level = levels[seed % 3];
                DungeonFile dungeon = DungeonGenerator.Generate(
                    new DungeonRequest($"dg_guarantee_{floors}_{seed}", "crypt", floors, level, seed));
                int total = 0;
                foreach (FloorFile floor in dungeon.Floors)
                {
                    int floorCount = floor.Features.Count(f => f.Kind == "monster_party");
                    Checks.True(floorCount >= DungeonGenerator.MinimumMonsterPartiesForFloor(floors),
                        $"guarantee: floors={floors} seed={seed} floor {floor.Index} holds ≥ "
                        + $"{DungeonGenerator.MinimumMonsterPartiesForFloor(floors)} parties (got {floorCount})");
                    total += floorCount;
                    Grid grid = Grid.FromRowStrings(floor.Tiles.Split('\n'));
                    foreach (FeatureEntry feature in floor.Features.Where(f => f.Kind == "monster_party"))
                    {
                        Checks.Equal(TileCode.MonsterSpawn, grid.Get(feature.X, feature.Y),
                            $"guarantee: floors={floors} seed={seed} party at ({feature.X},{feature.Y}) is on 'M'");
                        Checks.NotNull(feature.Roster, $"guarantee: party at ({feature.X},{feature.Y}) carries a roster");
                    }
                }
                Checks.True(total >= DungeonGenerator.MinimumMonsterPartiesPerDungeon,
                    $"guarantee: floors={floors} seed={seed} holds ≥ 8 parties (got {total})");
            }
        }

        // All pack themes: the guarantee is theme-independent (fill picks
        // from the effective band's parties), so sweep every V1 theme at
        // level 12 over floors 1..4 × seeds 0..3.
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            foreach (int floors in new[] { 1, 2, 3, 4 })
            {
                foreach (int seed in Enumerable.Range(0, 4))
                {
                    DungeonFile dungeon = DungeonGenerator.Generate(
                        new DungeonRequest($"dg_guarantee_{theme.Id}_{floors}_{seed}", theme.Id, floors, 12, seed));
                    int total = dungeon.Floors.Sum(f => f.Features.Count(x => x.Kind == "monster_party"));
                    Checks.True(total >= DungeonGenerator.MinimumMonsterPartiesPerDungeon,
                        $"guarantee: theme '{theme.Id}' floors={floors} seed={seed} holds ≥ 8 parties (got {total})");
                    foreach (FloorFile floor in dungeon.Floors)
                    {
                        Checks.True(floor.Features.Count(x => x.Kind == "monster_party")
                                >= DungeonGenerator.MinimumMonsterPartiesForFloor(floors),
                            $"guarantee: theme '{theme.Id}' floors={floors} seed={seed} floor {floor.Index} meets its minimum");
                    }
                }
            }
        }

        // floorCount 5 via GenerateFloor directly (Generate caps at 4).
        for (int seed = 0; seed < 10; seed++)
        {
            long floorSeed = SeededRng.Mix(seed, 2);
            FloorFile floor = DungeonGenerator.GenerateFloor(
                1, 5, 24, 24, floorSeed, ThemeCatalog.ById("crypt"), 12,
                new SeededRng(SeededRng.Mix(floorSeed, 7777)));
            Checks.True(floor.Features.Count(f => f.Kind == "monster_party")
                    >= DungeonGenerator.MinimumMonsterPartiesForFloor(5),
                $"guarantee: direct floorCount-5 floor (seed {seed}) meets its per-floor minimum");
        }
    }

    /// <summary>Depth scaling: the effective band steps 0→1→2 over floors
    /// 0..2 at level 3, so every party on a deeper floor belongs to a band
    /// ≥ every party on a lower floor, and <see cref="MonsterStats.ForRoster"/>
    /// (which resolves the archetype from the roster's template band) makes
    /// deeper-floor combatants strictly harder (Hp/Atk/Def).</summary>
    private static void DepthScalingHardensWithFloor()
    {
        Checks.Equal(0, DungeonGenerator.EffectiveBandIndex(3, 0), "band: level 3 floor 0 → 0");
        Checks.Equal(1, DungeonGenerator.EffectiveBandIndex(3, 1), "band: level 3 floor 1 → 1");
        Checks.Equal(2, DungeonGenerator.EffectiveBandIndex(3, 2), "band: level 3 floor 2 → 2");
        Checks.Equal(2, DungeonGenerator.EffectiveBandIndex(3, 3), "band: level 3 floor 3 → capped 2");
        Checks.Equal(1, DungeonGenerator.EffectiveBandIndex(12, 0), "band: level 12 floor 0 → 1 (legacy base)");
        Checks.Equal(2, DungeonGenerator.EffectiveBandIndex(12, 1), "band: level 12 floor 1 → 2");
        Checks.Equal(2, DungeonGenerator.EffectiveBandIndex(45, 0), "band: level 45 floor 0 → capped 2");

        DungeonFile dungeon = DungeonGenerator.Generate(
            new DungeonRequest("dg_depth", "crypt", 3, 3, 4242));
        ThemeDef theme = ThemeCatalog.ById("crypt");
        var floorBands = new List<int[]>();
        var floorFirstCombatant = new List<Combatant>();
        for (int f = 0; f < dungeon.Floors.Count; f++)
        {
            var bands = new List<int>();
            foreach (FeatureEntry feature in dungeon.Floors[f].Features.Where(x => x.Kind == "monster_party"))
            {
                int band = theme.Bands.First(b => b.Parties.Any(p => p.Id == feature.PartyId)).LevelBandIndex;
                Checks.Equal(DungeonGenerator.EffectiveBandIndex(3, f), band,
                    $"depth: floor {f} party '{feature.PartyId}' is in the effective band");
                bands.Add(band);
            }
            floorBands.Add([.. bands]);
            FeatureEntry first = dungeon.Floors[f].Features.First(x => x.Kind == "monster_party");
            floorFirstCombatant.Add(MonsterStats.ForRoster("crypt", first.Roster!, dungeon.Level)[0]);
        }
        Checks.True(floorBands[1].Min() >= floorBands[0].Max(), "depth: floor 1 band ≥ floor 0 band");
        Checks.True(floorBands[2].Min() >= floorBands[1].Max(), "depth: floor 2 band ≥ floor 1 band");
        Checks.True(floorFirstCombatant[1].Hp > floorFirstCombatant[0].Hp
                && floorFirstCombatant[1].Atk > floorFirstCombatant[0].Atk,
            "depth: floor 1 combatant is harder than floor 0");
        Checks.True(floorFirstCombatant[2].Hp > floorFirstCombatant[1].Hp
                && floorFirstCombatant[2].Atk > floorFirstCombatant[1].Atk,
            "depth: floor 2 combatant is harder than floor 1");
    }

    /// <summary>QuestBinder Q-tile rosters use the floor-aware effective
    /// band of the floor the flag lands on (non-boss), not the flat
    /// dungeon band; binding the same dungeon twice with the same rng
    /// seed is byte-identical (fill + bind determinism).</summary>
    private static void QuestBinderMonsterUsesFloorBand()
    {
        DungeonFile dungeon = DungeonGenerator.Generate(
            new DungeonRequest("dg_bind_depth", "crypt", 3, 12, 99));
        Quest quest = new("q_bind_depth", "Depth Quest", "desc", "story", "castle_ruler",
            "dg_bind_depth",
            [new FlagDecl("slain_warden", FlagPurpose.Monster, "slay")],
            new QuestReward(10, []), null, "active", true, 1);
        DungeonFile bound = QuestBinder.BindQuest(dungeon, quest, new SeededRng(7));
        DungeonFile boundAgain = QuestBinder.BindQuest(dungeon, quest, new SeededRng(7));
        Checks.True(DungeonFileIo.ToJson(bound) == DungeonFileIo.ToJson(boundAgain),
            "bind depth: same (dungeon, quest, rng) → byte-identical bound file");
        FlagPlacement placement = bound.Flags.Single(f => f.Purpose == "monster");
        ThemeDef theme = ThemeCatalog.ById("crypt");
        int expectedBand = DungeonGenerator.EffectiveBandIndex(12, placement.Floor);
        Checks.True(theme.Bands.First(b => b.LevelBandIndex == expectedBand).Parties
                .Any(p => p.Id == placement.PartyId),
            $"bind depth: Q-tile party '{placement.PartyId}' is in floor {placement.Floor}'s effective band {expectedBand}");
    }

    /// <summary>Deficit fill (EnsureMinimumMonsterParties) in isolation on a
    /// synthetic all-Floor grid with no natural parties: floorCount 1 tops
    /// up to exactly 8, twice from the same (floorSeed, dungeonSeed) gives
    /// identical tiles + features (fill stream determinism), filled parties
    /// use the floor-aware effective band (floor 0 → band 0, floor 1 → band
    /// 1 at level 3) with roster Level = dungeon level, and a floor already
    /// at its minimum is returned untouched (same list instance).</summary>
    private static void DeficitFillIsDeterministicAndBandAware()
    {
        ThemeDef theme = ThemeCatalog.ById("crypt");
        string[] rows =
        [
            "########",
            "#E....X#",
            "#......#",
            "#......#",
            "#......#",
            "#......#",
            "#......#",
            "########",
        ];

        (Grid grid, IReadOnlyList<FeatureEntry> filled) RunFill(int floorIndex)
        {
            Grid g = Grid.FromRowStrings(rows);
            IReadOnlyList<FeatureEntry> result = DungeonGenerator.EnsureMinimumMonsterParties(
                g, [], floorIndex, floorCount: 1, theme, dungeonLevel: 3, floorSeed: 4242, dungeonSeed: 99);
            return (g, result);
        }

        (Grid gridA, IReadOnlyList<FeatureEntry> filledA) = RunFill(0);
        (Grid gridB, IReadOnlyList<FeatureEntry> filledB) = RunFill(0);
        Checks.Equal(8, filledA.Count(f => f.Kind == "monster_party"),
            "fill: a 1-floor grid with no natural parties is topped up to exactly 8");
        Checks.True(gridA.ToRowStrings().SequenceEqual(gridB.ToRowStrings()),
            "fill: same (floorSeed, dungeonSeed) → identical filled tiles");
        Checks.True(filledA.Select(f => $"{f.X},{f.Y}:{f.PartyId}:{f.Roster!.InstanceId}:{f.Roster.Members.Count}")
                .SequenceEqual(filledB.Select(f => $"{f.X},{f.Y}:{f.PartyId}:{f.Roster!.InstanceId}:{f.Roster.Members.Count}")),
            "fill: same (floorSeed, dungeonSeed) → identical filled features/rosters");
        foreach (FeatureEntry feature in filledA)
        {
            Checks.Equal(TileCode.MonsterSpawn, gridA.Get(feature.X, feature.Y),
                "fill: every filled party is painted 'M'");
            Checks.Equal(3, feature.Roster!.Level, "fill: filled roster Level is the dungeon level");
            Checks.True(theme.Bands.First(b => b.LevelBandIndex == 0).Parties.Any(p => p.Id == feature.PartyId),
                $"fill: floor 0 party '{feature.PartyId}' is in band 0 (EffectiveBandIndex(3, 0))");
        }

        (_, IReadOnlyList<FeatureEntry> filledFloor1) = RunFill(1);
        Checks.Equal(8, filledFloor1.Count(f => f.Kind == "monster_party"),
            "fill: floor 1 tops up to 8 as well");
        foreach (FeatureEntry feature in filledFloor1)
        {
            Checks.True(theme.Bands.First(b => b.LevelBandIndex == 1).Parties.Any(p => p.Id == feature.PartyId),
                $"fill: floor 1 party '{feature.PartyId}' is in band 1 (EffectiveBandIndex(3, 1))");
        }

        // Already at minimum: untouched, same instance, no draws consumed.
        Grid already = Grid.FromRowStrings(rows);
        IReadOnlyList<FeatureEntry> existing = Enumerable.Range(0, 8)
            .Select(i => new FeatureEntry("monster_party", 1 + i, 1, 3, "crypt_band0_vermin", null))
            .ToList();
        IReadOnlyList<FeatureEntry> unchanged = DungeonGenerator.EnsureMinimumMonsterParties(
            already, existing, 0, 1, theme, 3, 4242, 99);
        Checks.True(ReferenceEquals(existing, unchanged),
            "fill: a floor already at its minimum returns the input list untouched");
    }

    /// <summary>A 1-floor dungeon (per-floor minimum 8 — the fill's heaviest
    /// case) generated twice from the same DungeonRequest is byte-identical,
    /// including every filled party's roster and affixes.</summary>
    private static void SingleFloorGenerationIsDeterministicIncludingFill()
    {
        var request = new DungeonRequest("dg_fill_determinism", "crypt", 1, 3, 7);
        DungeonFile first = DungeonGenerator.Generate(request);
        DungeonFile second = DungeonGenerator.Generate(request);
        Checks.True(DungeonFileIo.ToJson(first) == DungeonFileIo.ToJson(second),
            "fill determinism: same 1-floor request → byte-identical files (fill included)");
        Checks.True(first.Floors[0].Features.Count(f => f.Kind == "monster_party") >= 8,
            "fill determinism: the 1-floor dungeon holds ≥ 8 monster parties");
        Checks.True(first.Floors[0].Features.Where(f => f.Kind == "monster_party").All(f => f.Roster is not null),
            "fill determinism: every party (natural or filled) carries a roster");
    }

    /// <summary>Bound-file guarantee + roster integrity for chest binds:
    /// a 1-floor dungeon (per-floor minimum 8, the heaviest case) bound
    /// with three chest flags — the chest override must not drop the
    /// floor below 8, and every surviving monster_party feature keeps
    /// its pre-rolled roster (template = party id, level = dungeon
    /// level, AffixIds non-null). Dungeon seed 5153 (the reported
    /// campaign seed) at level 12.</summary>
    private static void BoundChestBindsRetainRostersAndGuarantee()
    {
        DungeonFile dungeon = DungeonGenerator.Generate(
            new DungeonRequest("dg_bound_chests", "crypt", 1, 12, 5153));
        Quest quest = new("q_bound_chests", "Chest Guarantee Quest", "desc", "story", "castle_ruler",
            "dg_bound_chests",
            [
                new FlagDecl("bound_chest_1", FlagPurpose.Chest, "the first chest"),
                new FlagDecl("bound_chest_2", FlagPurpose.Chest, "the second chest"),
                new FlagDecl("bound_chest_3", FlagPurpose.Chest, "the third chest"),
            ],
            new QuestReward(10, []), null, "active", true, 1);
        DungeonFile bound = QuestBinder.BindQuest(dungeon, quest, new SeededRng(5153));

        Checks.Equal(3, bound.Flags.Count, "bound chests: 3 placements appended");
        int monsters = bound.Floors[0].Features.Count(f => f.Kind == "monster_party");
        Checks.True(monsters >= DungeonGenerator.MinimumMonsterPartiesForFloor(1),
            $"bound chests: the 1-floor bound file holds ≥ 8 monster parties (got {monsters})");
        Checks.True(monsters >= DungeonGenerator.MinimumMonsterPartiesPerDungeon,
            $"bound chests: total ≥ {DungeonGenerator.MinimumMonsterPartiesPerDungeon} (got {monsters})");
        foreach (FeatureEntry feature in bound.Floors[0].Features.Where(f => f.Kind == "monster_party"))
        {
            Checks.NotNull(feature.Roster, $"bound chests: party at ({feature.X},{feature.Y}) keeps its roster");
            Checks.Equal(feature.PartyId, feature.Roster!.TemplateId,
                $"bound chests: party roster template is the party id");
            Checks.Equal(bound.Level, feature.Roster.Level, "bound chests: roster level is the dungeon level");
            AssertPreRolled(feature.Roster, "bound chest party");
        }
    }

    private static void GeneratedRostersAreDeterministicAndBounded()
    {
        DungeonFile dungeon = DungeonGenerator.Generate(
            new DungeonRequest("dg_party_roster", "crypt", 2, 12, 4242));
        DungeonFile again = DungeonGenerator.Generate(
            new DungeonRequest("dg_party_roster", "crypt", 2, 12, 4242));
        Checks.True(DungeonFileIo.ToJson(dungeon) == DungeonFileIo.ToJson(again),
            "generated rosters are deterministic (byte-identical files)");

        ThemeDef theme = ThemeCatalog.ById("crypt");
        int seen = 0;
        foreach (FloorFile floor in dungeon.Floors)
        {
            foreach (FeatureEntry feature in floor.Features.Where(f => f.Kind == "monster_party"))
            {
                seen++;
                PartyRoster roster = feature.Roster!;
                Checks.Equal($"f{floor.Index}_{feature.X}_{feature.Y}", roster.InstanceId,
                    "generated roster instance id is f{floor}_{x}_{y}");
                Checks.Equal(feature.PartyId, roster.TemplateId, "generated roster template matches party id");
                PartyDef template = theme.Bands.SelectMany(b => b.Parties)
                    .Single(p => p.Id == feature.PartyId);
                Checks.Between(roster.Members.Count, template.MinSize, template.MaxSize,
                    "generated roster size within template bounds");
                Checks.True(roster.Members.All(m => !m.IsBoss),
                    "generated roster members are non-boss");
                AssertPreRolled(roster, "generated roster");
            }
        }
        Checks.True(seen > 0, "generated dungeon has monster_party rosters");
    }

    private static void QuestBinderRostersUseFeatureOnlyForMonsterAndPlacementForPoi()
    {
        DungeonFile dungeon = DungeonGenerator.Generate(
            new DungeonRequest("dg_party_bind", "crypt", 1, 12, 99));
        Quest quest = new("q_party", "Party Quest", "desc", "story", "castle_ruler",
            "dg_party_bind",
            [
                new FlagDecl("slain_warden", FlagPurpose.Monster, "slay"),
                new FlagDecl("poi_vermin", FlagPurpose.Poi, "vermin", Encounter: "crypt_band0_vermin"),
            ],
            new QuestReward(10, []), null, "active", true, 1);
        DungeonFile bound = QuestBinder.BindQuest(dungeon, quest, new SeededRng(7));

        FlagPlacement monster = bound.Flags.Single(f => f.Purpose == "monster");
        Checks.True(monster.Roster is null, "quest Monster placement has no roster");
        FeatureEntry feature = bound.Floors[monster.Floor].Features
            .Single(f => f.X == monster.X && f.Y == monster.Y);
        Checks.NotNull(feature.Roster, "quest Monster feature has a roster");
        Checks.Equal($"f{monster.Floor}_{monster.X}_{monster.Y}", feature.Roster!.InstanceId,
            "quest Monster roster instance id");
        Checks.Equal(monster.PartyId, feature.Roster.TemplateId, "quest Monster roster template");

        FlagPlacement poi = bound.Flags.Single(f => f.Name == "poi_vermin");
        Checks.NotNull(poi.Roster, "POI placement has a roster");
        Checks.Equal("flag:poi_vermin", poi.Roster!.InstanceId, "POI roster instance id");
        Checks.Equal("crypt_band0_vermin", poi.Roster.TemplateId, "POI roster template");
        // No feature entry is created for a POI.
        Checks.True(!bound.Floors[poi.Floor].Features.Any(f => f.X == poi.X && f.Y == poi.Y),
            "POI carries no feature entry");
    }

    private static void ResolvePartyRosterPrefersFeatureThenPlacement()
    {
        PartyRoster featureRoster = new("f0_2_1", "crypt_band0_vermin", 3,
            [new RosterMember("Ratling", false), new RosterMember("Ratling", false)]);
        PartyRoster placementRoster = new("flag:poi", "crypt_band0_goblins", 3,
            [new RosterMember("Goblin", false), new RosterMember("Goblin", false)]);
        DungeonFile dungeon = new("dg_lookup", "Lookup", "crypt", 3, 4242, 12, 1, "accessible",
            [new FloorFile(0, 6, 3, "######\n#EM.P#\n######",
                [new FeatureEntry("monster_party", 2, 1, 3, "crypt_band0_vermin", null, Roster: featureRoster)])],
            [new FlagPlacement("poi", "poi", 0, 4, 1, "crypt_band0_goblins", Roster: placementRoster)]);
        DungeonRunner runner = new(dungeon, DungeonState.Spawn(dungeon));

        PartyRoster? atFeature = runner.ResolvePartyRoster(2, 1);
        Checks.NotNull(atFeature, "feature cell resolves a roster");
        Checks.Equal("f0_2_1", atFeature!.InstanceId, "feature roster wins at the feature cell");
        Checks.Equal("crypt_band0_vermin", runner.ResolveMonsterPartyId(2, 1),
            "ResolveMonsterPartyId returns the roster template id");

        PartyRoster? atPoi = runner.ResolvePartyRoster(4, 1);
        Checks.NotNull(atPoi, "POI cell resolves a roster");
        Checks.Equal("flag:poi", atPoi!.InstanceId, "placement roster resolves at the POI cell");

        Checks.True(runner.ResolvePartyRoster(3, 1) is null, "empty cell resolves no roster");
        Checks.Equal("unknown", runner.ResolveMonsterPartyId(3, 1), "empty cell is unknown");
    }

    private static void RosterRoundTripsThroughDungeonFileIo()
    {
        DungeonFile dungeon = DungeonGenerator.Generate(
            new DungeonRequest("dg_party_io", "ember", 2, 15, 31337));
        string json = DungeonFileIo.ToJson(dungeon);
        DungeonFile parsed = DungeonFileIo.FromJson(json);
        Checks.True(DungeonFileIo.ToJson(parsed) == json, "roster dungeon round-trips byte-identically");
        Checks.Equal(2, parsed.FormatVersion, "Phase 3 generated files are FormatVersion 2");
        Checks.NotNull(parsed.EncounterPool, "Phase 3 generated files carry an encounter pool");
        Checks.Equal(12 + 4 * 2, parsed.EncounterPool!.Count, "Phase 3 encounter pool size is 12 + 4 * Floors");
        Checks.Equal(dungeon.EncounterPool!.Count, parsed.EncounterPool.Count, "encounter pool count survives the round-trip");
        for (int i = 0; i < dungeon.EncounterPool.Count; i++)
        {
            Checks.Equal(dungeon.EncounterPool[i].InstanceId, parsed.EncounterPool[i].InstanceId,
                $"encounter pool[{i}] instance_id survives the round-trip");
            Checks.Equal(dungeon.EncounterPool[i].TemplateId, parsed.EncounterPool[i].TemplateId,
                $"encounter pool[{i}] template_id survives the round-trip");
        }

        int checkedFeatures = 0;
        for (int f = 0; f < dungeon.Floors.Count; f++)
        {
            foreach (FeatureEntry feature in dungeon.Floors[f].Features)
            {
                FeatureEntry after = parsed.Floors[f].Features
                    .Single(x => x.Kind == feature.Kind && x.X == feature.X && x.Y == feature.Y);
                if (feature.Roster is null)
                {
                    Checks.True(after.Roster is null, "roster-less feature stays roster-less");
                    continue;
                }
                checkedFeatures++;
                Checks.NotNull(after.Roster, "roster survives the round-trip");
                Checks.Equal(feature.Roster.InstanceId, after.Roster!.InstanceId, "roster instance_id survives");
                Checks.Equal(feature.Roster.TemplateId, after.Roster.TemplateId, "roster template_id survives");
                Checks.Equal(feature.Roster.Level, after.Roster.Level, "roster level survives");
                Checks.Equal(feature.Roster.Members.Count, after.Roster.Members.Count, "roster member count survives");
                for (int i = 0; i < feature.Roster.Members.Count; i++)
                {
                    Checks.Equal(feature.Roster.Members[i].Name, after.Roster.Members[i].Name,
                        $"roster member {i} name survives");
                    Checks.Equal(feature.Roster.Members[i].IsBoss, after.Roster.Members[i].IsBoss,
                        $"roster member {i} is_boss survives");
                }
            }
        }
        Checks.True(checkedFeatures > 0, "round-trip covers at least one roster");
    }

    private static void TileBattleIdentityInvariantHoldsWithAndWithoutAffixes()
    {
        string root = Path.Combine(Path.GetTempPath(), "opencode",
            "llm-rpg-party-roster-" + Guid.NewGuid().ToString("N"));
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Roster Campaign", "The roads are quiet.", 12345, repo, null));
            DungeonFile dungeon = DungeonGenerator.Generate(
                new DungeonRequest("dg_party_identity", "crypt", 1, 12, 4242));
            FeatureEntry feature = dungeon.Floors[0].Features.First(f => f.Kind == "monster_party");
            int x = feature.X, y = feature.Y;

            // Phase 4: there is no applyAffixes switch — both calls
            // resolve the roster's pre-rolled stored AffixIds, so the
            // affixed enemies are identical across battleSeed/StepsTaken.
            DungeonBattlePlan first = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, x, y, stepsTaken: 3), 111);
            DungeonBattlePlan second = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, RunnerAt(dungeon, x, y, stepsTaken: 99), 222);
            Checks.Equal(first.Enemies.Count, second.Enemies.Count, "affixed identity: same enemy count");
            for (int i = 0; i < first.Enemies.Count; i++)
            {
                Checks.Equal(first.Enemies[i], second.Enemies[i],
                    $"affixed identity: enemy {i} identical across battleSeed and StepsTaken");
            }

            // Stored-affix resolution: each enemy equals ApplyByIds over
            // the base ForRoster combatant with its member's stored ids,
            // and its carriers carry exactly those ids.
            PartyRoster roster = dungeon.Floors[0].Features
                .First(f => f.Kind == "monster_party" && f.X == x && f.Y == y).Roster!;
            IReadOnlyList<Combatant> baseEnemies = MonsterStats.ForRoster("crypt", roster, dungeon.Level);
            Checks.Equal(roster.Members.Count, first.Enemies.Count, "stored affixes: one enemy per roster member");
            for (int i = 0; i < first.Enemies.Count; i++)
            {
                Checks.Equal(Affixes.ApplyByIds(baseEnemies[i], roster.Members[i].AffixIds),
                    first.Enemies[i],
                    $"stored affixes: enemy {i} equals ApplyByIds(base, stored AffixIds)");
                IReadOnlyList<string> storedIds = roster.Members[i].AffixIds!;
                Checks.Equal(
                    storedIds.Count > 0 ? storedIds[0] : null,
                    first.Enemies[i].AffixId1, $"stored affixes: enemy {i} AffixId1 is the stored first id");
                Checks.Equal(
                    storedIds.Count > 1 ? storedIds[1] : null,
                    first.Enemies[i].AffixId2, $"stored affixes: enemy {i} AffixId2 is the stored second id");
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>Phase 2: a quest-bound boss roster composes through
    /// <see cref="MonsterStats.ForRoster"/> as boss (slot 0, band-2 + boss
    /// bonus) plus minions (band-2 without bonus, IsBoss=false, names per
    /// roster member), with the minion count/species from the BossDef.</summary>
    private static void BossRosterComposesBossPlusMinions()
    {
        DungeonFile dungeon = DungeonGenerator.Generate(
            new DungeonRequest("dg_boss_minions", "crypt", 1, 12, 99));
        Quest quest = new("q_boss_minions", "Boss Minion Quest", "desc", "story", "castle_ruler",
            "dg_boss_minions",
            [new FlagDecl("slain_warlord", FlagPurpose.Monster, "slay")],
            new QuestReward(10, []), "skeleton_warlord", "active", true, 1);
        DungeonFile bound = QuestBinder.BindQuest(dungeon, quest, new SeededRng(7));
        FlagPlacement placement = bound.Flags.Single(f => f.Purpose == "monster");
        FeatureEntry feature = bound.Floors[placement.Floor].Features
            .Single(f => f.X == placement.X && f.Y == placement.Y);
        PartyRoster roster = feature.Roster!;
        BossDef boss = BossCatalog.All.Single(b => b.Id == "skeleton_warlord");
        Checks.Between(roster.Members.Count - 1, boss.MinionCountMin, boss.MinionCountMax,
            "boss roster: minion count within the BossDef band");

        IReadOnlyList<Combatant> enemies = MonsterStats.ForRoster("crypt", roster, bound.Level);
        Checks.Equal(roster.Members.Count, enemies.Count, "boss roster: one combatant per member");
        Checks.Equal(MonsterStats.ForBoss("crypt", "skeleton_warlord", bound.Level)[0], enemies[0],
            "boss roster: slot 0 is the ForBoss elite");
        for (int i = 1; i < enemies.Count; i++)
        {
            Checks.True(!enemies[i].IsBoss, $"boss roster: minion {i} is not a boss");
            Checks.Equal(roster.Members[i].Name, enemies[i].Name, $"boss roster: minion {i} name per roster member");
            Checks.True(boss.MinionSpecies!.Contains(enemies[i].Name),
                $"boss roster: minion {i} species is in MinionSpecies");
            Checks.True(enemies[i].Hp < enemies[0].Hp && enemies[i].Atk < enemies[0].Atk,
                $"boss roster: minion {i} is weaker than the bonus-carrying boss");
        }
    }

    /// <summary>Phase 3: consuming a generated dungeon's encounter pool
    /// through NextEncounterRoster/AdvanceEncounterPool yields pool
    /// entries in order, wraps modulo the pool length, and never
    /// exhausts — the second cycle repeats the first exactly.</summary>
    private static void EncounterPoolConsumptionCyclesWithoutExhaustion()
    {
        DungeonFile dungeon = DungeonGenerator.Generate(
            new DungeonRequest("dg_pool_cycle", "crypt", 1, 12, 4242));
        IReadOnlyList<PartyRoster> pool = dungeon.EncounterPool!;
        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));

        var firstCycle = new List<string>();
        for (int i = 0; i < pool.Count; i++)
        {
            PartyRoster? next = runner.NextEncounterRoster();
            Checks.NotNull(next, $"pool cycle: entry {i} resolves");
            Checks.Equal(pool[i].InstanceId, next!.InstanceId, $"pool cycle: consumption order matches pool[{i}]");
            firstCycle.Add(next.InstanceId);
            runner.AdvanceEncounterPool();
        }
        Checks.Equal(0, runner.State.NextEncounterPoolIndex, "pool cycle: index wraps to 0 after a full cycle");

        var secondCycle = new List<string>();
        for (int i = 0; i < pool.Count; i++)
        {
            secondCycle.Add(runner.NextEncounterRoster()!.InstanceId);
            runner.AdvanceEncounterPool();
        }
        Checks.True(firstCycle.SequenceEqual(secondCycle),
            "pool cycle: the second cycle repeats the first exactly (no reshuffle)");
    }

    /// <summary>Phase 4: every member of a creation-time roster carries a
    /// non-null <see cref="RosterMember.AffixIds"/> (empty for unmodified
    /// spawns, never null), every stored id resolves via
    /// <see cref="Affixes.Find"/>, non-boss members carry at most one
    /// affix and boss slots at most two, and regenerating the same
    /// request yields byte-identical AffixIds (the two-seed identity
    /// extended to affix identity).</summary>
    private static void PreRolledAffixesAreDeterministicAndResolve()
    {
        DungeonFile dungeon = DungeonGenerator.Generate(
            new DungeonRequest("dg_affix_preroll", "crypt", 2, 12, 4242));
        DungeonFile again = DungeonGenerator.Generate(
            new DungeonRequest("dg_affix_preroll", "crypt", 2, 12, 4242));
        Checks.True(DungeonFileIo.ToJson(dungeon) == DungeonFileIo.ToJson(again),
            "pre-rolled affixes: same request → byte-identical files (affix identity)");

        int checkedMembers = 0;
        int affixed = 0;
        foreach (FloorFile floor in dungeon.Floors)
        {
            foreach (FeatureEntry feature in floor.Features.Where(f => f.Roster is not null))
            {
                AssertPreRolled(feature.Roster!, "generated feature roster");
                checkedMembers += feature.Roster!.Members.Count;
                affixed += feature.Roster.Members.Count(m => m.AffixIds!.Count > 0);
            }
        }
        foreach (PartyRoster roster in dungeon.EncounterPool!)
        {
            AssertPreRolled(roster, "encounter pool roster");
            checkedMembers += roster.Members.Count;
            affixed += roster.Members.Count(m => m.AffixIds!.Count > 0);
        }
        Checks.True(checkedMembers > 0, "pre-rolled affixes: covers at least one member");
        Checks.True(affixed > 0, "pre-rolled affixes: at least one spawn across the dungeon carries an affix");
        Checks.True(checkedMembers - affixed > 0,
            "pre-rolled affixes: unmodified spawns exist (empty-list, not null)");
    }

    /// <summary>Phase 4: quest-bound Q-tile and POI rosters are
    /// pre-rolled too (seeded from dungeon.Seed, not the bind rng —
    /// binding twice with the same rng seed is byte-identical, and the
    /// same dungeon bound with a different rng seed still pre-rolls
    /// from the dungeon seed), and a boss roster's slot 0 rolls with
    /// the Boss class (at most two affixes).</summary>
    private static void QuestAndPoolAffixesArePreRolled()
    {
        DungeonFile dungeon = DungeonGenerator.Generate(
            new DungeonRequest("dg_affix_bind", "crypt", 1, 12, 99));
        Quest quest = new("q_affix_bind", "Affix Quest", "desc", "story", "castle_ruler",
            "dg_affix_bind",
            [
                new FlagDecl("slain_warden", FlagPurpose.Monster, "slay"),
                new FlagDecl("poi_vermin", FlagPurpose.Poi, "vermin", Encounter: "crypt_band0_vermin"),
                new FlagDecl("poi_boss", FlagPurpose.Poi, "boss", Encounter: "boss_skeleton_warlord"),
            ],
            new QuestReward(10, []), null, "active", true, 1);
        DungeonFile bound = QuestBinder.BindQuest(dungeon, quest, new SeededRng(7));
        DungeonFile boundAgain = QuestBinder.BindQuest(dungeon, quest, new SeededRng(7));
        Checks.True(DungeonFileIo.ToJson(bound) == DungeonFileIo.ToJson(boundAgain),
            "quest affixes: same (dungeon, quest, rng) → byte-identical bound file");

        FlagPlacement monster = bound.Flags.Single(f => f.Purpose == "monster");
        FeatureEntry feature = bound.Floors[monster.Floor].Features
            .Single(f => f.X == monster.X && f.Y == monster.Y);
        AssertPreRolled(feature.Roster!, "quest Q-tile roster");

        string[] poiNames = ["poi_vermin", "poi_boss"];
        foreach (string name in poiNames)
        {
            FlagPlacement poi = bound.Flags.Single(f => f.Name == name);
            AssertPreRolled(poi.Roster!, $"POI {name} roster");
        }

        // The bind rng only picks cells/parties; affix ids derive from
        // dungeon.Seed + instance id, so a different bind seed that
        // lands a POI on the same instance id pre-rolls the same ids.
        // (Instance ids are flag:{name} — seed-independent.)
        DungeonFile otherSeed = QuestBinder.BindQuest(dungeon, quest, new SeededRng(8));
        FlagPlacement verminA = bound.Flags.Single(f => f.Name == "poi_vermin");
        FlagPlacement verminB = otherSeed.Flags.Single(f => f.Name == "poi_vermin");
        // Roster size depends on the bind rng, but per-ordinal affix
        // ids do not (dungeon.Seed + instance id only) — compare the
        // shared prefix.
        int shared = Math.Min(verminA.Roster!.Members.Count, verminB.Roster!.Members.Count);
        for (int i = 0; i < shared; i++)
        {
            Checks.True(verminA.Roster.Members[i].AffixIds!.SequenceEqual(
                    verminB.Roster.Members[i].AffixIds!),
                $"quest affixes: POI member {i} affix ids depend on dungeon.Seed + instance id, not the bind rng seed");
        }
    }

    /// <summary>Asserts the Phase 4 pre-roll invariants for one roster:
    /// AffixIds non-null on every member, every id resolves, at most
    /// one affix on non-boss members, at most two on the boss slot.</summary>
    private static void AssertPreRolled(PartyRoster roster, string what)
    {
        foreach (RosterMember member in roster.Members)
        {
            Checks.NotNull(member.AffixIds, $"{what} {roster.InstanceId}: member '{member.Name}' AffixIds is non-null (empty = unmodified)");
            foreach (string id in member.AffixIds!)
            {
                Checks.NotNull(Affixes.Find(id), $"{what} {roster.InstanceId}: stored affix id '{id}' resolves");
            }
            Checks.True(member.AffixIds!.Count <= (member.IsBoss ? 2 : 1),
                $"{what} {roster.InstanceId}: member '{member.Name}' carries ≤ {(member.IsBoss ? 2 : 1)} affix(es)");
        }
    }

    private static DungeonRunner RunnerAt(DungeonFile dungeon, int x, int y, int stepsTaken) =>
        new(dungeon, DungeonState.Spawn(dungeon) with { X = x, Y = y, StepsTaken = stepsTaken });
}
