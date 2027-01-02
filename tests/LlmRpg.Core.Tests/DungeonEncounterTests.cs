using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for <see cref="DungeonEncounters"/> (M5 T1.1): the §12.8 step
/// interval roll (bounds, constant floor for low rates, determinism, seed
/// variation — D3), the band party draw (party membership, size range,
/// determinism, all bands reachable across levels {3, 15, 30}), the D5
/// battle-seed derivation (deterministic, distinct per trigger step), and
/// the null-argument guards. T1.2 APPENDS the encounter state fields
/// (JSON round-trip + legacy-document 0 defaults), <see
/// cref="DungeonRunner.RollEncounters"/> determinism + persistence, the
/// step-counter fire/reset rule on successful moves only (blocked never
/// counts; stairs/teleport count once; interval 0 never counts or fires),
/// and the promoted <see cref="DungeonRunner.ResolveMonsterPartyId"/> /
/// <see cref="DungeonRunner.FindFlagPlacement"/> helpers.
/// </summary>
public static class DungeonEncounterTests
{
    public static void Run()
    {
        RollIntervalStaysInRangeAndIsDeterministic();
        RollIntervalIsConstantAtOrBelowIntervalMin();
        DrawPartyMatchesBandAndSizeRange();
        DrawPartyIsDeterministic();
        BattleSeedIsDeterministicAndDistinctPerStep();
        GuardsRejectNullArguments();
        EncounterFieldsRoundTripAndLegacyDocumentsDefaultToZero();
        RollEncountersArmsDeterministicallyAndResetsCounter();
        StepCounterCountsSuccessfulMovesAndFiresAtInterval();
        StairsAndTeleportStepsCountExactlyOnce();
        IntervalZeroNeverCountsOrFires();
        PromotedHelpersResolvePartyAndFlagPlacements();
        EncounterPoolAdvancesCyclesAndDefaults();
    }

    private static void RollIntervalStaysInRangeAndIsDeterministic()
    {
        Checks.Equal(4, DungeonEncounters.IntervalMin, "IntervalMin is 4 (§12.8 randInt(4, rate) lower bound)");

        // Rates {5, 12, 40}: inclusive [4, rate]; both endpoints reachable
        // and the roll varies across campaign seeds.
        foreach (int rate in new[] { 5, 12, 40 })
        {
            DungeonFile dungeon = MakeDungeon("crypt", 12, rate, 4242);
            bool sawMin = false;
            bool sawMax = false;
            var seen = new HashSet<int>();
            for (long campaignSeed = 1; campaignSeed <= 500; campaignSeed++)
            {
                int interval = DungeonEncounters.RollInterval(campaignSeed, dungeon);
                Checks.Between(interval, 4, rate, $"RollInterval stays in [4, {rate}] (campaign seed {campaignSeed})");
                sawMin |= interval == 4;
                sawMax |= interval == rate;
                seen.Add(interval);
            }

            Checks.True(sawMin, $"RollInterval hits the lower bound 4 at rate {rate}");
            Checks.True(sawMax, $"RollInterval hits the upper bound {rate} over 500 campaign seeds");
            Checks.True(seen.Count > 1, $"RollInterval varies across campaign seeds at rate {rate}");
        }

        // Deterministic per (campaign seed, dungeon seed): equal inputs → equal.
        DungeonFile deterministic = MakeDungeon("ember", 20, 12, 12345);
        for (long campaignSeed = 1; campaignSeed <= 20; campaignSeed++)
        {
            Checks.Equal(
                DungeonEncounters.RollInterval(campaignSeed, deterministic),
                DungeonEncounters.RollInterval(campaignSeed, deterministic),
                $"RollInterval deterministic for campaign seed {campaignSeed}");
        }

        // D3 recipe: Mix(campaignSeed, Mix(dungeon.Seed, 41)) → NextInt(4, rate + 1).
        {
            DungeonFile dungeon = MakeDungeon("frost", 12, 12, 777);
            int expected = new SeededRng(SeededRng.Mix(99, SeededRng.Mix(dungeon.Seed, 41))).NextInt(4, 13);
            Checks.Equal(expected, DungeonEncounters.RollInterval(99, dungeon),
                "RollInterval follows the D3 recipe Mix(campaignSeed, Mix(dungeon.Seed, 41))");
        }

        // The dungeon seed participates too: same campaign seed, different
        // dungeon seed → roll varies across dungeon seeds at rate 40.
        {
            var acrossDungeons = new HashSet<int>();
            for (long dungeonSeed = 1; dungeonSeed <= 100; dungeonSeed++)
            {
                DungeonFile dungeon = MakeDungeon("crypt", 12, 40, dungeonSeed);
                acrossDungeons.Add(DungeonEncounters.RollInterval(20261224, dungeon));
            }

            Checks.True(acrossDungeons.Count > 1, "RollInterval varies across dungeon seeds at rate 40");
        }
    }

    private static void RollIntervalIsConstantAtOrBelowIntervalMin()
    {
        // Rates {4, 3, 0}: the range collapses to the constant IntervalMin (4).
        foreach (int rate in new[] { 4, 3, 0 })
        {
            DungeonFile dungeon = MakeDungeon("ember", 15, rate, 777);
            for (long campaignSeed = 1; campaignSeed <= 50; campaignSeed++)
            {
                Checks.Equal(4, DungeonEncounters.RollInterval(campaignSeed, dungeon),
                    $"RollInterval is constant 4 at rate {rate} (campaign seed {campaignSeed})");
            }
        }
    }

    // Legacy-only: DrawParty is the deprecated v1 fallback; v2 dungeons
    // consume the persisted encounter pool instead.
#pragma warning disable CS0618
    private static void DrawPartyMatchesBandAndSizeRange()
    {
        // Levels {3, 15, 30} map to bands {0, 1, 2}; every theme's band
        // parties are reachable and sizes stay within the party's range.
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            foreach ((int level, int expectedBand) in new[] { (3, 0), (15, 1), (30, 2) })
            {
                DungeonFile dungeon = MakeDungeon(theme.Id, level, 12, 99);
                ThemeBand band = theme.Bands.Single(b => b.LevelBandIndex == expectedBand);
                var partiesById = band.Parties.ToDictionary(p => p.Id);
                var rng = new SeededRng(20261224 + level);
                var seenParties = new HashSet<string>();
                for (int i = 0; i < 200; i++)
                {
                    (string partyId, int size) = DungeonEncounters.DrawParty(rng, dungeon);
                    Checks.True(partiesById.TryGetValue(partyId, out PartyDef? party),
                        $"DrawParty {theme.Id} Lv {level}: party '{partyId}' belongs to band {expectedBand}");
                    if (party is not null)
                    {
                        Checks.Between(size, party.MinSize, party.MaxSize,
                            $"DrawParty {theme.Id} Lv {level}: size {size} in [{party.MinSize}, {party.MaxSize}] for '{partyId}'");
                    }

                    seenParties.Add(partyId);
                }

                Checks.Equal(band.Parties.Count, seenParties.Count,
                    $"DrawParty {theme.Id} Lv {level}: every band {expectedBand} party is reachable");
            }
        }

        // Band mapping clamps at both ends: levels 0/9 → band 0, 10/19 → band 1,
        // 20/100 → band 2 (Math.Clamp(level / 10, 0, 2)).
        foreach ((int level, int expectedBand) in new[] { (0, 0), (9, 0), (10, 1), (19, 1), (20, 2), (100, 2) })
        {
            ThemeDef theme = ThemeCatalog.ById("crypt");
            ThemeBand band = theme.Bands.Single(b => b.LevelBandIndex == expectedBand);
            DungeonFile dungeon = MakeDungeon("crypt", level, 12, 99);
            var rng = new SeededRng(31337 + level);
            for (int i = 0; i < 20; i++)
            {
                (string partyId, _) = DungeonEncounters.DrawParty(rng, dungeon);
                Checks.True(band.Parties.Any(p => p.Id == partyId),
                    $"DrawParty crypt Lv {level}: party '{partyId}' belongs to band {expectedBand}");
            }
        }
    }

    private static void DrawPartyIsDeterministic()
    {
        DungeonFile dungeon = MakeDungeon("frost", 30, 12, 555);
        var a = new SeededRng(4242);
        var b = new SeededRng(4242);
        for (int i = 0; i < 100; i++)
        {
            (string partyA, int sizeA) = DungeonEncounters.DrawParty(a, dungeon);
            (string partyB, int sizeB) = DungeonEncounters.DrawParty(b, dungeon);
            Checks.Equal(partyA, partyB, $"DrawParty draw {i}: same stream seed → same party id");
            Checks.Equal(sizeA, sizeB, $"DrawParty draw {i}: same stream seed → same size");
        }
    }
#pragma warning restore CS0618

    private static void BattleSeedIsDeterministicAndDistinctPerStep()
    {
        DungeonFile dungeon = MakeDungeon("crypt", 12, 12, 4242);
        const long campaignSeed = 20261224;

        // D5 recipe pin: Mix(dungeon.Seed, Mix(campaignSeed, triggerStep)).
        Checks.Equal(
            SeededRng.Mix(dungeon.Seed, SeededRng.Mix(campaignSeed, 7)),
            DungeonEncounters.BattleSeed(campaignSeed, dungeon, 7),
            "BattleSeed follows the D5 Mix(dungeon.Seed, Mix(campaignSeed, triggerStep)) recipe");

        // Deterministic and distinct per trigger step.
        var seen = new HashSet<long>();
        for (int step = 0; step <= 100; step++)
        {
            long seed = DungeonEncounters.BattleSeed(campaignSeed, dungeon, step);
            Checks.Equal(seed, DungeonEncounters.BattleSeed(campaignSeed, dungeon, step),
                $"BattleSeed deterministic at trigger step {step}");
            Checks.True(seen.Add(seed), $"BattleSeed distinct at trigger step {step}");
        }

        // Participates from both campaign seed and dungeon seed.
        Checks.True(
            DungeonEncounters.BattleSeed(1, dungeon, 5) != DungeonEncounters.BattleSeed(2, dungeon, 5),
            "BattleSeed varies across campaign seeds");
        DungeonFile otherDungeon = MakeDungeon("crypt", 12, 12, 4243);
        Checks.True(
            DungeonEncounters.BattleSeed(campaignSeed, dungeon, 5) != DungeonEncounters.BattleSeed(campaignSeed, otherDungeon, 5),
            "BattleSeed varies across dungeon seeds");
    }

    private static void GuardsRejectNullArguments()
    {
        DungeonFile dungeon = MakeDungeon("crypt", 12, 12, 1);
        Checks.True(Throws<ArgumentNullException>(() => DungeonEncounters.RollInterval(1, null!)),
            "RollInterval rejects a null dungeon");
#pragma warning disable CS0618 // legacy guard under test
        Checks.True(Throws<ArgumentNullException>(() => DungeonEncounters.DrawParty(null!, dungeon)),
            "DrawParty rejects a null rng");
        Checks.True(Throws<ArgumentNullException>(() => DungeonEncounters.DrawParty(new SeededRng(1), null!)),
            "DrawParty rejects a null dungeon");
#pragma warning restore CS0618
        Checks.True(Throws<ArgumentNullException>(() => DungeonEncounters.BattleSeed(1, null!, 0)),
            "BattleSeed rejects a null dungeon");
    }

    // ---- T1.2 appends: encounter state fields + DungeonRunner integration ----

    /// <summary>
    /// T1.2: the two encounter fields round-trip through DungeonStateIo
    /// (snake_case keys present when written); an OLD document without them
    /// deserializes to the 0 defaults (the M2 D3 CampaignMeta.time
    /// precedent); a fresh <see cref="DungeonState.Spawn"/> leaves both 0.
    /// </summary>
    private static void EncounterFieldsRoundTripAndLegacyDocumentsDefaultToZero()
    {
        DungeonState original = new(
            Version: 1,
            DungeonId: "dg_encounter_state",
            FloorIndex: 1,
            X: 4,
            Y: 7,
            Facing: 2,
            StepsTaken: 21,
            Visited: ["0:1,1", "1:4,7"],
            OpenedChests: [],
            UnlockedDoors: ["1:5,7"],
            ClearedCells: [],
            Flags: ["slain_crypt_warden"],
            EncounterInterval: 9,
            StepsSinceEncounter: 3,
            NextEncounterPoolIndex: 2);

        string json = DungeonStateIo.ToJson(original);
        Checks.True(json.Contains("\"encounter_interval\": 9", StringComparison.Ordinal),
            "T1.2 JSON carries encounter_interval");
        Checks.True(json.Contains("\"steps_since_encounter\": 3", StringComparison.Ordinal),
            "T1.2 JSON carries steps_since_encounter");
        Checks.True(json.Contains("\"next_encounter_pool_index\": 2", StringComparison.Ordinal),
            "Phase 3 JSON carries next_encounter_pool_index");

        DungeonState roundTripped = DungeonStateIo.FromJson(json);
        Checks.Equal(9, roundTripped.EncounterInterval, "T1.2 round-trip: EncounterInterval");
        Checks.Equal(3, roundTripped.StepsSinceEncounter, "T1.2 round-trip: StepsSinceEncounter");
        Checks.Equal(2, roundTripped.NextEncounterPoolIndex, "Phase 3 round-trip: NextEncounterPoolIndex");
        Checks.Equal(json, DungeonStateIo.ToJson(roundTripped),
            "T1.2 round-trip: re-serialize matches byte-for-byte");

        // Legacy document: the 13 pre-T1.2 keys only, no encounter fields.
        const string legacyJson = """
            {
              "version": 1,
              "dungeon_id": "dg_legacy",
              "floor_index": 0,
              "x": 2,
              "y": 3,
              "facing": 2,
              "steps_taken": 14,
              "visited": ["0:2,3"],
              "opened_chests": [],
              "unlocked_doors": [],
              "cleared_cells": [],
              "flags": ["slain_crypt_warden"]
            }
            """;
        DungeonState legacy = DungeonStateIo.FromJson(legacyJson);
        Checks.Equal(14, legacy.StepsTaken, "T1.2 legacy document: existing fields still load");
        Checks.Equal(0, legacy.EncounterInterval, "T1.2 legacy document: missing encounter_interval defaults to 0");
        Checks.Equal(0, legacy.StepsSinceEncounter, "T1.2 legacy document: missing steps_since_encounter defaults to 0");
        Checks.Equal(0, legacy.NextEncounterPoolIndex, "Phase 3 legacy document: missing next_encounter_pool_index defaults to 0");
        string legacyReserialized = DungeonStateIo.ToJson(legacy);
        Checks.True(legacyReserialized.Contains("\"encounter_interval\": 0", StringComparison.Ordinal),
            "T1.2 legacy re-serialization writes encounter_interval 0");
        Checks.True(legacyReserialized.Contains("\"steps_since_encounter\": 0", StringComparison.Ordinal),
            "T1.2 legacy re-serialization writes steps_since_encounter 0");

        // Fresh Spawn leaves both fields 0 (un-rolled — RollEncounters arms them).
        DungeonFile spawnDungeon = new(
            Id: "dg_encounter_spawn",
            Name: "Encounter Spawn",
            ThemeId: "crypt",
            Level: 3,
            Seed: 77,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors: [new FloorFile(0, 2, 1, "E.", [])],
            Flags: []);
        DungeonState spawn = DungeonState.Spawn(spawnDungeon);
        Checks.Equal(0, spawn.EncounterInterval, "T1.2 Spawn: EncounterInterval is 0 (un-rolled)");
        Checks.Equal(0, spawn.StepsSinceEncounter, "T1.2 Spawn: StepsSinceEncounter is 0");
        Checks.Equal(0, spawn.NextEncounterPoolIndex, "Phase 3 Spawn: NextEncounterPoolIndex is 0");
    }

    /// <summary>
    /// Phase 3: <see cref="DungeonRunner.NextEncounterRoster"/> returns the
    /// pool entry at the persisted index; <see
    /// cref="DungeonRunner.AdvanceEncounterPool"/> increments modulo the
    /// pool length (wraps without throwing or reshuffling); null/empty
    /// pools yield null and advance is a no-op.
    /// </summary>
    private static void EncounterPoolAdvancesCyclesAndDefaults()
    {
        PartyRoster[] pool =
        [
            new("enc_0", "crypt_band0_vermin", 3, [new RosterMember("giant_rat", false)]),
            new("enc_1", "crypt_band0_goblins", 3, [new RosterMember("crypt_goblin", false)]),
            new("enc_2", "crypt_band0_vermin", 3, [new RosterMember("cave_bat", false)]),
        ];
        DungeonFile dungeon = MakeCorridorDungeon("crypt", 3, 12, 4242)
            with { EncounterPool = pool, FormatVersion = 2 };

        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));
        Checks.Equal("enc_0", runner.NextEncounterRoster()?.InstanceId, "pool: starts at index 0");
        runner.AdvanceEncounterPool();
        Checks.Equal(1, runner.State.NextEncounterPoolIndex, "pool: advance increments the index");
        Checks.Equal("enc_1", runner.NextEncounterRoster()?.InstanceId, "pool: next entry after advance");
        runner.AdvanceEncounterPool();
        Checks.Equal("enc_2", runner.NextEncounterRoster()?.InstanceId, "pool: advance again");
        runner.AdvanceEncounterPool();
        Checks.Equal(0, runner.State.NextEncounterPoolIndex, "pool: advance wraps modulo pool length");
        Checks.Equal("enc_0", runner.NextEncounterRoster()?.InstanceId, "pool: cycle repeats as-is");
        // No exhaustion: many advances never throw and stay in range.
        for (int i = 0; i < 10; i++)
        {
            runner.AdvanceEncounterPool();
            Checks.Between(runner.State.NextEncounterPoolIndex, 0, pool.Length - 1,
                $"pool: index stays in range after {i + 1} extra advances");
        }
        Checks.Equal("enc_1", runner.NextEncounterRoster()?.InstanceId,
            "pool: 10 advances from index 0 land on index 1 (10 mod 3)");

        // Persisted index is honored directly (not re-derived).
        var resumed = new DungeonRunner(dungeon,
            DungeonState.Spawn(dungeon) with { NextEncounterPoolIndex = 2 });
        Checks.Equal("enc_2", resumed.NextEncounterRoster()?.InstanceId,
            "pool: persisted index 2 resolves pool[2]");

        // Null / empty pools: null roster, advance is a no-op.
        DungeonFile noPool = MakeCorridorDungeon("crypt", 3, 12, 4242);
        var legacyRunner = new DungeonRunner(noPool, DungeonState.Spawn(noPool));
        Checks.True(legacyRunner.NextEncounterRoster() is null, "pool: null pool yields no roster");
        legacyRunner.AdvanceEncounterPool();
        Checks.Equal(0, legacyRunner.State.NextEncounterPoolIndex, "pool: advance is a no-op on a null pool");

        DungeonFile emptyPool = noPool with { EncounterPool = Array.Empty<PartyRoster>(), FormatVersion = 2 };
        var emptyRunner = new DungeonRunner(emptyPool, DungeonState.Spawn(emptyPool));
        Checks.True(emptyRunner.NextEncounterRoster() is null, "pool: empty pool yields no roster");
        emptyRunner.AdvanceEncounterPool();
        Checks.Equal(0, emptyRunner.State.NextEncounterPoolIndex, "pool: advance is a no-op on an empty pool");
    }

    /// <summary>
    /// T1.2: <see cref="DungeonRunner.RollEncounters"/> arms the interval from
    /// <see cref="DungeonEncounters.RollInterval"/> deterministically
    /// (same campaign seed + dungeon → equal interval), resets the counter to
    /// 0, survives the state JSON round-trip, and a resumed runner fires at
    /// the rolled interval.
    /// </summary>
    private static void RollEncountersArmsDeterministicallyAndResetsCounter()
    {
        DungeonFile dungeon = MakeCorridorDungeon("crypt", 12, 12, 4242);
        const long campaignSeed = 20261224;

        var runnerA = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with { StepsSinceEncounter = 3 });
        var runnerB = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));
        runnerA.RollEncounters(campaignSeed);
        runnerB.RollEncounters(campaignSeed);

        int expected = DungeonEncounters.RollInterval(campaignSeed, dungeon);
        Checks.Equal(expected, runnerA.State.EncounterInterval,
            "T1.2 RollEncounters: interval is RollInterval(campaignSeed, dungeon)");
        Checks.Equal(expected, runnerB.State.EncounterInterval,
            "T1.2 RollEncounters: deterministic for the same campaign seed + dungeon");
        Checks.Between(expected, DungeonEncounters.IntervalMin, dungeon.EncounterRate,
            "T1.2 RollEncounters: interval in [4, EncounterRate]");
        Checks.Equal(0, runnerA.State.StepsSinceEncounter,
            "T1.2 RollEncounters: resets the counter to 0 even from a stale count");
        Checks.Equal(0, runnerB.State.StepsSinceEncounter,
            "T1.2 RollEncounters: a fresh state arms counter 0");

        // Armed state survives JSON; the resumed runner counts from the
        // persisted counter and fires at the rolled interval.
        runnerA.DrainEvents();
        Checks.Equal(StepResult.Moved, runnerA.Move(Direction.East),
            "T1.2 armed runner: first step moves");
        Checks.Equal(1, runnerA.State.StepsSinceEncounter, "T1.2 armed runner: a successful step counts");
        DungeonState resumedState = DungeonStateIo.FromJson(DungeonStateIo.ToJson(runnerA.State));
        Checks.Equal(expected, resumedState.EncounterInterval,
            "T1.2 armed JSON round-trip: interval preserved");
        Checks.Equal(1, resumedState.StepsSinceEncounter,
            "T1.2 armed JSON round-trip: counter preserved");

        var resumed = new DungeonRunner(dungeon, resumedState);
        bool fireSeen = false;
        bool nextEast = false; // runnerA stands at (2,1); next open step is West
        for (int i = 1; i < expected; i++)
        {
            StepResult moved = resumed.Move(nextEast ? Direction.East : Direction.West);
            Checks.Equal(StepResult.Moved, moved, $"T1.2 resumed step {i}: moves");
            nextEast = !nextEast;
            IReadOnlyList<TileEvent> events = resumed.DrainEvents();
            if (i < expected - 1)
            {
                Checks.True(events.All(e => e.Kind != TileEventKind.RandomEncounter),
                    $"T1.2 resumed step {i}: no RandomEncounter below the rolled interval");
            }
            else
            {
                fireSeen = events.Any(e => e.Kind == TileEventKind.RandomEncounter);
            }
        }
        Checks.True(fireSeen, "T1.2 resumed runner fires at the rolled interval after the persisted counter");
        Checks.Equal(0, resumed.State.StepsSinceEncounter,
            "T1.2 resumed runner: counter resets to 0 after firing");
    }

    /// <summary>
    /// T1.2: the step counter increments only on <see
    /// cref="StepResult.Moved"/> (Move and MoveBackward), never on
    /// BlockedWall / BlockedLockedDoor; it fires exactly when it reaches the
    /// interval (pinned detail), resets to 0, and never re-fires below the
    /// interval.
    /// </summary>
    private static void StepCounterCountsSuccessfulMovesAndFiresAtInterval()
    {
        DungeonFile dungeon = MakeCorridorDungeon("crypt", 12, 12, 4242);
        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));
        runner.RollEncounters(20261224);
        int interval = runner.State.EncounterInterval;
        Checks.True(interval >= DungeonEncounters.IntervalMin,
            "T1.2 counter: rolled interval is at least IntervalMin");
        runner.DrainEvents();

        // Blocked wall (forward North; backward from the South-facing spawn
        // is North too) never counts and emits no events.
        Checks.Equal(StepResult.BlockedWall, runner.Move(Direction.North),
            "T1.2 counter: North wall blocks");
        Checks.Equal(0, runner.State.StepsSinceEncounter,
            "T1.2 counter: BlockedWall never counts");
        Checks.Equal(0, runner.State.StepsTaken,
            "T1.2 counter: BlockedWall leaves StepsTaken unchanged");
        Checks.Equal(StepResult.BlockedWall, runner.MoveBackward(),
            "T1.2 counter: backward into the wall blocks");
        Checks.Equal(0, runner.State.StepsSinceEncounter,
            "T1.2 counter: blocked MoveBackward never counts");
        Checks.Equal(0, runner.DrainEvents().Count,
            "T1.2 counter: blocked moves emit no events");

        // Blocked locked door (emits DoorLocked) never counts either.
        DungeonFile lockedDungeon = new(
            Id: "dg_encounter_locked",
            Name: "Encounter Locked Corridor",
            ThemeId: "crypt",
            Level: 12,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors: [new FloorFile(0, 4, 3, "####\n#ED#\n####", [])],
            Flags: []);
        var lockedRunner = new DungeonRunner(lockedDungeon, DungeonState.Spawn(lockedDungeon));
        lockedRunner.RollEncounters(20261224);
        lockedRunner.DrainEvents();
        Checks.Equal(StepResult.BlockedLockedDoor, lockedRunner.Move(Direction.East),
            "T1.2 counter: locked door blocks");
        Checks.Equal(0, lockedRunner.State.StepsSinceEncounter,
            "T1.2 counter: BlockedLockedDoor never counts");
        Checks.Equal(0, lockedRunner.State.StepsTaken,
            "T1.2 counter: BlockedLockedDoor leaves StepsTaken unchanged");
        IReadOnlyList<TileEvent> lockedEvents = lockedRunner.DrainEvents();
        Checks.True(lockedEvents.Any(e => e.Kind == TileEventKind.DoorLocked),
            "T1.2 counter: the blocked locked door still emits DoorLocked");
        Checks.True(lockedEvents.All(e => e.Kind != TileEventKind.RandomEncounter),
            "T1.2 counter: a blocked locked door never fires RandomEncounter");

        // Walk 2·interval + 1 successful steps alternating E/W: the counter
        // tracks successful steps mod interval, fires once at each threshold
        // with the pinned detail, and resets to 0.
        int totalSteps = 0;
        for (int i = 0; i < interval * 2 + 1; i++)
        {
            bool goEast = i % 2 == 0;
            StepResult result = runner.Move(goEast ? Direction.East : Direction.West);
            Checks.Equal(StepResult.Moved, result, $"T1.2 counter walk step {i}: moves");
            totalSteps++;
            int expectedCounter = totalSteps % interval;
            IReadOnlyList<TileEvent> events = runner.DrainEvents();
            if (expectedCounter == 0)
            {
                Checks.Equal(0, runner.State.StepsSinceEncounter,
                    $"T1.2 counter walk step {i}: resets to 0 after firing");
                Checks.Equal(1, events.Count(e => e.Kind == TileEventKind.RandomEncounter),
                    $"T1.2 counter walk step {i}: fires exactly one RandomEncounter at the interval");
                TileEvent fired = events.Single(e => e.Kind == TileEventKind.RandomEncounter);
                Checks.Equal($"random encounter after {interval} steps — from around the corner",
                    fired.Detail, $"T1.2 counter walk step {i}: pinned detail");
            }
            else
            {
                Checks.Equal(expectedCounter, runner.State.StepsSinceEncounter,
                    $"T1.2 counter walk step {i}: increments one and holds below the interval");
                Checks.True(events.All(e => e.Kind != TileEventKind.RandomEncounter),
                    $"T1.2 counter walk step {i}: no RandomEncounter below the interval");
            }
        }
        Checks.Equal(interval * 2 + 1, runner.State.StepsTaken,
            "T1.2 counter walk: StepsTaken counts every successful move");

        // MoveBackward counts a successful backward step and fires at the
        // threshold (facing preserved).
        var backwardRunner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with { EncounterInterval = 3 });
        Checks.Equal(StepResult.Moved, backwardRunner.Move(Direction.East),
            "T1.2 backward: forward step moves");
        Checks.Equal(1, backwardRunner.State.StepsSinceEncounter,
            "T1.2 backward: forward step counts one");
        backwardRunner.DrainEvents();
        Checks.Equal(StepResult.Moved, backwardRunner.MoveBackward(),
            "T1.2 backward: open-cell backward step moves");
        Checks.Equal((int)Direction.East, backwardRunner.State.Facing,
            "T1.2 backward: facing preserved");
        Checks.Equal(2, backwardRunner.State.StepsSinceEncounter,
            "T1.2 backward: MoveBackward counts one step");
        Checks.Equal(2, backwardRunner.State.StepsTaken,
            "T1.2 backward: StepsTaken counts the backward step");

        var backwardFire = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with { EncounterInterval = 2 });
        backwardFire.Move(Direction.East);
        backwardFire.DrainEvents();
        backwardFire.MoveBackward();
        IReadOnlyList<TileEvent> backwardEvents = backwardFire.DrainEvents();
        Checks.Equal(0, backwardFire.State.StepsSinceEncounter,
            "T1.2 backward threshold: resets to 0 on fire");
        Checks.Equal(1, backwardEvents.Count(e => e.Kind == TileEventKind.RandomEncounter),
            "T1.2 backward threshold: fires RandomEncounter when the interval is reached");
        Checks.True(backwardEvents.Any(e => e.Kind == TileEventKind.RandomEncounter
                && e.Detail == "random encounter after 2 steps — from around the corner"),
            "T1.2 backward threshold: pinned detail carries the interval");
    }

    /// <summary>
    /// T1.2: a stairs step and a teleport step each count exactly once toward
    /// the encounter counter (their transitions never re-enter the counter)
    /// and fire the encounter once when they land on the threshold.
    /// </summary>
    private static void StairsAndTeleportStepsCountExactlyOnce()
    {
        DungeonFile stairsDungeon = new(
            Id: "dg_encounter_stairs",
            Name: "Encounter Stairs",
            ThemeId: "crypt",
            Level: 12,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors:
            [
                new FloorFile(0, 3, 3, "###\n#E#\n#N#", []),
                new FloorFile(1, 3, 3, "###\n#U#\n###", []),
            ],
            Flags: []);
        var stairsRunner = new DungeonRunner(stairsDungeon, DungeonState.Spawn(stairsDungeon) with
        {
            EncounterInterval = 3,
            StepsSinceEncounter = 0,
        });
        Checks.Equal(StepResult.Moved, stairsRunner.Move(Direction.South),
            "T1.2 stairs counter: stepping onto 'N' moves");
        Checks.Equal(1, stairsRunner.FloorIndex, "T1.2 stairs counter: transitions to floor 1");
        Checks.Equal(1, stairsRunner.State.StepsTaken, "T1.2 stairs counter: StepsTaken counts the move once");
        Checks.Equal(1, stairsRunner.State.StepsSinceEncounter,
            "T1.2 stairs counter: stairs step counts exactly once");
        IReadOnlyList<TileEvent> stairEvents = stairsRunner.DrainEvents();
        Checks.True(stairEvents.Any(e => e.Kind == TileEventKind.FloorChanged),
            "T1.2 stairs counter: FloorChanged still fires");
        Checks.True(stairEvents.All(e => e.Kind != TileEventKind.RandomEncounter),
            "T1.2 stairs counter: below the interval — no RandomEncounter");

        // Stairs step landing on the threshold: fires exactly once, resets 0.
        var stairsFire = new DungeonRunner(stairsDungeon, DungeonState.Spawn(stairsDungeon) with
        {
            EncounterInterval = 4,
            StepsSinceEncounter = 3,
        });
        Checks.Equal(StepResult.Moved, stairsFire.Move(Direction.South),
            "T1.2 stairs threshold: stepping onto 'N' moves");
        Checks.Equal(0, stairsFire.State.StepsSinceEncounter,
            "T1.2 stairs threshold: resets to 0 on fire");
        IReadOnlyList<TileEvent> stairsFireEvents = stairsFire.DrainEvents();
        Checks.Equal(1, stairsFireEvents.Count(e => e.Kind == TileEventKind.RandomEncounter),
            "T1.2 stairs threshold: fires RandomEncounter exactly once");
        Checks.Equal(1, stairsFireEvents.Count(e => e.Kind == TileEventKind.FloorChanged),
            "T1.2 stairs threshold: one FloorChanged");

        // Single 'T' on floor 0: the odd leftover pairs with floor 0's 'E'
        // (destination-only) — stepping onto (3,1) warps to (1,1).
        DungeonFile teleportDungeon = new(
            Id: "dg_encounter_teleport",
            Name: "Encounter Teleport",
            ThemeId: "crypt",
            Level: 12,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors: [new FloorFile(0, 5, 3, "#####\n#E.T#\n#####", [])],
            Flags: []);
        var teleportRunner = new DungeonRunner(teleportDungeon, DungeonState.Spawn(teleportDungeon) with
        {
            EncounterInterval = 5,
            StepsSinceEncounter = 0,
        });
        Checks.Equal(StepResult.Moved, teleportRunner.Move(Direction.East),
            "T1.2 teleport counter: approach step moves");
        teleportRunner.DrainEvents();
        Checks.Equal(StepResult.Moved, teleportRunner.Move(Direction.East),
            "T1.2 teleport counter: stepping onto 'T' moves");
        Checks.Equal(1, teleportRunner.State.X, "T1.2 teleport counter: warped to the 'E' fallback pair");
        Checks.Equal(1, teleportRunner.State.Y, "T1.2 teleport counter: warped to the 'E' fallback pair");
        Checks.Equal(2, teleportRunner.State.StepsTaken,
            "T1.2 teleport counter: StepsTaken counts the warp step once");
        Checks.Equal(2, teleportRunner.State.StepsSinceEncounter,
            "T1.2 teleport counter: teleport step counts exactly once");
        IReadOnlyList<TileEvent> teleportEvents = teleportRunner.DrainEvents();
        Checks.True(teleportEvents.Any(e => e.Kind == TileEventKind.Teleported),
            "T1.2 teleport counter: Teleported still fires");
        Checks.True(teleportEvents.All(e => e.Kind != TileEventKind.RandomEncounter),
            "T1.2 teleport counter: below the interval — no RandomEncounter");

        // Teleport step landing on the threshold: fires exactly once, resets 0.
        var teleportFire = new DungeonRunner(teleportDungeon, DungeonState.Spawn(teleportDungeon) with
        {
            X = 2,
            Y = 1,
            Facing = (int)Direction.East,
            EncounterInterval = 4,
            StepsSinceEncounter = 3,
        });
        Checks.Equal(StepResult.Moved, teleportFire.Move(Direction.East),
            "T1.2 teleport threshold: stepping onto 'T' moves");
        Checks.Equal(0, teleportFire.State.StepsSinceEncounter,
            "T1.2 teleport threshold: resets to 0 on fire");
        IReadOnlyList<TileEvent> teleportFireEvents = teleportFire.DrainEvents();
        Checks.Equal(1, teleportFireEvents.Count(e => e.Kind == TileEventKind.RandomEncounter),
            "T1.2 teleport threshold: fires RandomEncounter exactly once");
        Checks.Equal(1, teleportFireEvents.Count(e => e.Kind == TileEventKind.Teleported),
            "T1.2 teleport threshold: one Teleported");
    }

    /// <summary>
    /// T1.2 / POC 2 regression: an interval of 0 (a fresh <see
    /// cref="DungeonState.Spawn"/> that was never armed by <see
    /// cref="DungeonRunner.RollEncounters"/>) never counts steps and never
    /// fires — the party walks freely with the existing behavior.
    /// </summary>
    private static void IntervalZeroNeverCountsOrFires()
    {
        DungeonFile dungeon = MakeCorridorDungeon("ember", 15, 12, 4242);
        DungeonState fresh = DungeonState.Spawn(dungeon);
        Checks.Equal(0, fresh.EncounterInterval, "T1.2 interval 0: fresh Spawn is un-rolled");
        Checks.Equal(0, fresh.StepsSinceEncounter, "T1.2 interval 0: fresh Spawn counter is 0");

        var runner = new DungeonRunner(dungeon, fresh);
        for (int i = 0; i < 20; i++)
        {
            Checks.Equal(StepResult.Moved, runner.Move(i % 2 == 0 ? Direction.East : Direction.West),
                $"T1.2 interval 0 walk step {i}: moves");
            Checks.Equal(0, runner.State.StepsSinceEncounter,
                $"T1.2 interval 0 walk step {i}: counter stays 0");
        }
        Checks.Equal(20, runner.State.StepsTaken, "T1.2 interval 0: StepsTaken still counts every move");
        Checks.Equal(0, runner.DrainEvents().Count, "T1.2 interval 0: no event ever fires (POC 2 behavior)");

        // Even a stale counter with a 0 interval neither counts nor fires.
        var stale = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon) with { StepsSinceEncounter = 99 });
        Checks.Equal(StepResult.Moved, stale.Move(Direction.East), "T1.2 interval 0 stale: step moves");
        Checks.Equal(99, stale.State.StepsSinceEncounter, "T1.2 interval 0 stale: counter untouched");
        Checks.Equal(0, stale.DrainEvents().Count, "T1.2 interval 0 stale: no event fires");
    }

    /// <summary>
    /// T1.2: the promoted <see cref="DungeonRunner.ResolveMonsterPartyId"/> and
    /// <see cref="DungeonRunner.FindFlagPlacement"/> helpers are public and
    /// resolve the feature-first / placement-fallback party id and the
    /// floor + cell + purpose flag lookup.
    /// </summary>
    private static void PromotedHelpersResolvePartyAndFlagPlacements()
    {
        DungeonFile dungeon = new(
            Id: "dg_encounter_helpers",
            Name: "Encounter Helpers",
            ThemeId: "crypt",
            Level: 12,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors:
            [
                new FloorFile(0, 5, 3, "#####\n#EMQ#\n#####", [
                    new FeatureEntry("monster_party", 2, 1, 12, "crypt_band0_goblins", null),
                ]),
            ],
            Flags:
            [
                new FlagPlacement("slain_crypt_warden", "monster", 0, 3, 1, "boss_crypt_warden"),
                new FlagPlacement("opened_vault", "chest", 0, 1, 1, null),
            ]);
        var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));

        Checks.Equal("crypt_band0_goblins", runner.ResolveMonsterPartyId(2, 1),
            "T1.2 ResolveMonsterPartyId: monster_party feature party id wins");
        Checks.Equal("boss_crypt_warden", runner.ResolveMonsterPartyId(3, 1),
            "T1.2 ResolveMonsterPartyId: falls back to the monster-purpose flag placement");
        Checks.Equal("unknown", runner.ResolveMonsterPartyId(1, 1),
            "T1.2 ResolveMonsterPartyId: no feature/placement → unknown");

        FlagPlacement? monsterPlacement = runner.FindFlagPlacement(0, 3, 1, "monster");
        Checks.NotNull(monsterPlacement, "T1.2 FindFlagPlacement: finds the monster placement");
        Checks.Equal("slain_crypt_warden", monsterPlacement!.Name,
            "T1.2 FindFlagPlacement: flag name");
        Checks.Equal("boss_crypt_warden", monsterPlacement.PartyId,
            "T1.2 FindFlagPlacement: party id");
        Checks.True(runner.FindFlagPlacement(0, 3, 1, "chest") is null,
            "T1.2 FindFlagPlacement: purpose must match");
        Checks.True(runner.FindFlagPlacement(0, 2, 1, "monster") is null,
            "T1.2 FindFlagPlacement: cell must match");
        Checks.True(runner.FindFlagPlacement(1, 3, 1, "monster") is null,
            "T1.2 FindFlagPlacement: floor must match");
    }

    private static DungeonFile MakeCorridorDungeon(string themeId, int level, int encounterRate, long seed) =>
        new(
            Id: "dg_encounter_corridor",
            Name: "Encounter Corridor",
            ThemeId: themeId,
            Level: level,
            Seed: seed,
            EncounterRate: encounterRate,
            CreatedDay: 1,
            Status: "accessible",
            Floors: [new FloorFile(0, 4, 3, "####\n#E.#\n####", [])],
            Flags: []);

    private static DungeonFile MakeDungeon(string themeId, int level, int encounterRate, long seed) =>
        new(
            Id: "dg_encounter_test",
            Name: "Encounter Test Dungeon",
            ThemeId: themeId,
            Level: level,
            Seed: seed,
            EncounterRate: encounterRate,
            CreatedDay: 1,
            Status: "accessible",
            Floors: [],
            Flags: []);

    private static bool Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (Exception ex)
        {
            return ex is T;
        }
    }
}
