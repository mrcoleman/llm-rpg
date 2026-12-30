using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for the save repository (T3.2, spec §5.2 / Appendix A.5): the exact
// A.5 relative-path file set on a full skeleton write (campaigns/current
// only after SetCurrentCampaign; story/ and dungeons/ subdirs; NO .tmp
// files anywhere), reader round-trips for every record type (scalars for
// meta, sequence equality for lists, byte-identical re-serialization for
// dungeons via DungeonFileIo), the current-pointer round-trip (missing →
// null, set/overwrite, exact file content without trailing newline),
// overwrite semantics (the atomic move's overwrite), the id guards
// (empty / path separators → ArgumentException) and missing-file readers
// (FileNotFoundException), and the default root resolution
// (XDG_DATA_HOME → <xdg>/llm-rpg; HOME fallback; both unset →
// InvalidOperationException) — asserted WITHOUT creating any directory.
//
// T1.2 adds the D1 runtime-state file cases (DungeonStateFileRoundTrips):
// the exact campaigns/<campaign_id>/dungeons/<dungeon_id>.state.json path
// (no .tmp left behind), the read-back round-trip (scalars + element-wise
// list fields + byte-identical DungeonStateIo re-serialization), the
// missing-file FileNotFoundException, the id guards (campaignId / the
// record's DungeonId, plus the null-state ArgumentNullException), and the
// overwrite semantics (the second write wins).
//
// T2.1 upgrades party.json to full Character records (D2 — CharacterRecord
// retired): the party fixtures below are Characters, and the appended
// FullCharacterPartyRoundTrips case checks the seeded roster's
// WriteParty→ReadParty round-trip (every persisted field) plus the
// same-seed byte-identical party.json across two independent temp roots.
//
// M2 T2.3 adds the campaign listing (SaveRepository.ListCampaigns /
// CampaignInfo — spec §5.1 "load old campaign"): two CampaignFactory-
// seeded campaigns (different explicit seeds) list with their meta fields
// (name/day/status/castle variant) and the floored ACTIVE-party average
// level computed from the ACTUAL seeded roster (never a magic number), in
// ordinal id order (the creation order is deliberately reversed); a
// missing root / missing or empty campaigns/ directory lists empty; a
// directory with a garbage campaign.json is skipped silently (the healthy
// neighbor still lists its full projection); a campaign without party.json
// — or with a corrupt one — lists with PartyAvgLevel 0; a custom roster
// pins the ACTIVE-only scope + floor rounding; a non-matching directory
// and a FILE named campaign_* are excluded.
//
// Every test runs on a Guid-named temp root under
// Path.GetTempPath()/opencode (created/cleaned per test) — the real data
// dir is NEVER touched.

/// <summary>
/// Suite for <see cref="SaveRepository"/> (T3.2): the §5.2 save layout —
/// A.5 file set, atomic-write cleanliness, reader round-trips, the
/// current-campaign pointer, id guards, and default root resolution. T2.1
/// adds the full-character party round-trip/determinism case (D2). M2
/// T2.3 adds the campaign-listing case (ListCampaigns + CampaignInfo).
/// </summary>
public static class SaveRepositoryTests
{
    public static void Run()
    {
        FullSkeletonWriteProducesA5Layout();
        ReadersReturnWrittenData();
        CurrentPointerRoundTrips();
        SecondWriteOverwrites();
        DungeonStateFileRoundTrips();
        IdGuardsAndMissingFilesThrow();
        DefaultRootResolution();
        FullCharacterPartyRoundTrips(); // T2.1 — full-character party.json
        ListCampaignsProjectsSeededCampaigns(); // M2 T2.3 — the §5.1 listing
        ListCampaignsSkipsUnreadableAndDegradesParty(); // M2 T2.3 — skip/degrade rules
    }

    /// <summary>
    /// The full A.5 skeleton (T3.2's acceptance): EnsureCampaignDir + the
    /// five campaign writers + WriteDungeon (generated via T2.7's
    /// DungeonGenerator) produce EXACTLY the A.5 relative paths — no extra
    /// files, no .tmp anywhere (the atomic rename leaves none behind) — and
    /// campaigns/current appears ONLY after SetCurrentCampaign (with the id
    /// as its exact content).
    /// </summary>
    private static void FullSkeletonWriteProducesA5Layout()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            repo.EnsureCampaignDir("campaign_a");
            repo.WriteCampaignMeta("campaign_a", SampleMeta());
            repo.WriteParty("campaign_a", SampleParty());
            repo.WriteInventory("campaign_a", SampleInventory());
            repo.WriteWorld("campaign_a", SampleWorld());
            repo.WriteArc("campaign_a", SampleArc());
            repo.WriteDungeon("campaign_a", "dg_sr_crypt", SampleDungeon());

            // The EXACT A.5 file set (sorted ordinal; RelativeFiles sorts).
            string[] actual = RelativeFiles(root);
            string[] expected =
            [
                "campaigns/campaign_a/campaign.json",
                "campaigns/campaign_a/dungeons/dg_sr_crypt.json",
                "campaigns/campaign_a/inventory.json",
                "campaigns/campaign_a/party.json",
                "campaigns/campaign_a/story/arc.json",
                "campaigns/campaign_a/world.json",
            ];
            Checks.True(actual.SequenceEqual(expected),
                $"exact A.5 file set — got: {string.Join(", ", actual)}");

            // No .tmp files linger anywhere (atomic tmp + rename).
            Checks.True(!actual.Any(f => f.EndsWith(".tmp", StringComparison.Ordinal)),
                "no .tmp files linger after the skeleton write");

            // The story/ and dungeons/ subdirs exist (A.5 layout).
            Checks.True(Directory.Exists(Path.Combine(root, "campaigns", "campaign_a", "story")),
                "story/ subdir exists");
            Checks.True(Directory.Exists(Path.Combine(root, "campaigns", "campaign_a", "dungeons")),
                "dungeons/ subdir exists");

            // campaigns/current exists ONLY after SetCurrentCampaign.
            Checks.True(!File.Exists(Path.Combine(root, "campaigns", "current")),
                "no campaigns/current before SetCurrentCampaign");
            repo.SetCurrentCampaign("campaign_a");
            Checks.True(File.Exists(Path.Combine(root, "campaigns", "current")),
                "campaigns/current exists after SetCurrentCampaign");
            Checks.Equal("campaign_a",
                File.ReadAllText(Path.Combine(root, "campaigns", "current")),
                "campaigns/current content is the campaign id (verbatim)");

            // With the pointer set, the file set is the A.5 set + current.
            string[] withCurrent = RelativeFiles(root);
            string[] expectedWithCurrent = [.. expected, "campaigns/current"];
            Checks.True(withCurrent.SequenceEqual(expectedWithCurrent),
                $"A.5 file set + current — got: {string.Join(", ", withCurrent)}");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Every reader returns data equal to what was written: whole-record
    /// equality for the scalar-only CampaignMeta; element-wise sequence
    /// equality for the list-holding records (party, inventory, world — the
    /// list equality note from CampaignModelsTests); field-wise comparison
    /// for the arc's quests (Quest holds lists, so record equality is not
    /// usable — flags/reward items compared element-wise); and byte-identical
    /// DungeonFileIo re-serialization for the dungeon (the T5.4 invariant
    /// through the repository) plus scalar spot-checks.
    /// </summary>
    private static void ReadersReturnWrittenData()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            const string id = "campaign_b";

            CampaignMeta meta = SampleMeta();
            PartyFile party = SampleParty();
            InventoryFile inventory = SampleInventory();
            WorldState world = SampleWorld();
            StoryArcFile arc = SampleArc();
            DungeonFile dungeon = SampleDungeon();

            repo.EnsureCampaignDir(id);
            repo.WriteCampaignMeta(id, meta);
            repo.WriteParty(id, party);
            repo.WriteInventory(id, inventory);
            repo.WriteWorld(id, world);
            repo.WriteArc(id, arc);
            repo.WriteDungeon(id, dungeon.Id, dungeon);

            // campaign.json — scalars only, so whole-record equality works.
            Checks.Equal(meta, repo.ReadCampaignMeta(id), "ReadCampaignMeta round-trip");
            Checks.Equal("The duke is dead; the roads are bandit-riddled.",
                repo.ReadCampaignMeta(id).Premise, "campaign.json premise survives");

            // party.json — sequence equality (Character holds only scalar and
            // nested scalar records, so record equality works element-wise).
            PartyFile readParty = repo.ReadParty(id);
            Checks.Equal(party.Active.Count, readParty.Active.Count, "party Active count");
            Checks.Equal(party.Reserves.Count, readParty.Reserves.Count, "party Reserves count");
            for (int i = 0; i < party.Active.Count; i++)
            {
                Checks.Equal(party.Active[i], readParty.Active[i], $"party Active[{i}]");
            }

            for (int i = 0; i < party.Reserves.Count; i++)
            {
                Checks.Equal(party.Reserves[i], readParty.Reserves[i], $"party Reserves[{i}]");
            }

            // inventory.json — scalars + item sequence.
            InventoryFile readInventory = repo.ReadInventory(id);
            Checks.Equal(inventory.Gold, readInventory.Gold, "inventory gold");
            Checks.Equal(inventory.AmberShards, readInventory.AmberShards, "inventory amber shards");
            Checks.Equal(inventory.Items.Count, readInventory.Items.Count, "inventory item count");
            for (int i = 0; i < inventory.Items.Count; i++)
            {
                Checks.Equal(inventory.Items[i], readInventory.Items[i], $"inventory items[{i}]");
            }

            // world.json — flags + quest entries + dungeon index, sequences.
            WorldState readWorld = repo.ReadWorld(id);
            Checks.Equal(world.Flags.Count, readWorld.Flags.Count, "world flags count");
            for (int i = 0; i < world.Flags.Count; i++)
            {
                Checks.Equal(world.Flags[i], readWorld.Flags[i], $"world flags[{i}]");
            }

            Checks.Equal(world.Quests.Count, readWorld.Quests.Count, "world quests count");
            for (int i = 0; i < world.Quests.Count; i++)
            {
                Checks.Equal(world.Quests[i], readWorld.Quests[i], $"world quests[{i}]");
            }

            Checks.Equal(world.Dungeons.Count, readWorld.Dungeons.Count, "world dungeon index count");
            for (int i = 0; i < world.Dungeons.Count; i++)
            {
                Checks.Equal(world.Dungeons[i], readWorld.Dungeons[i], $"world dungeons[{i}]");
            }

            // story/arc.json — field-wise per quest (Quest holds lists, so
            // record equality is not usable); flags/reward items element-wise.
            StoryArcFile readArc = repo.ReadArc(id);
            Checks.Equal(arc.CastleVariant, readArc.CastleVariant, "arc castle_variant");
            Checks.Equal(arc.Quests.Count, readArc.Quests.Count, "arc quest count");
            for (int i = 0; i < arc.Quests.Count; i++)
            {
                Quest before = arc.Quests[i];
                Quest after = readArc.Quests[i];
                string ctx = $"arc quest {i}";
                Checks.Equal(before.Id, after.Id, $"{ctx}: id");
                Checks.Equal(before.Title, after.Title, $"{ctx}: title");
                Checks.Equal(before.Description, after.Description, $"{ctx}: description");
                Checks.Equal(before.Kind, after.Kind, $"{ctx}: kind");
                Checks.Equal(before.Giver, after.Giver, $"{ctx}: giver");
                Checks.Equal(before.Dungeon, after.Dungeon, $"{ctx}: dungeon");
                Checks.True(before.BossId == after.BossId, $"{ctx}: boss_id");
                Checks.Equal(before.Status, after.Status, $"{ctx}: status");
                Checks.Equal(before.Visible, after.Visible, $"{ctx}: visible");
                Checks.Equal(before.Flags.Count, after.Flags.Count, $"{ctx}: flags count");
                for (int f = 0; f < before.Flags.Count; f++)
                {
                    Checks.Equal(before.Flags[f], after.Flags[f], $"{ctx}: flags[{f}]");
                }

                Checks.Equal(before.Reward.Gold, after.Reward.Gold, $"{ctx}: reward gold");
                Checks.Equal(before.Reward.Items.Count, after.Reward.Items.Count, $"{ctx}: reward items count");
                for (int f = 0; f < before.Reward.Items.Count; f++)
                {
                    Checks.Equal(before.Reward.Items[f], after.Reward.Items[f], $"{ctx}: reward items[{f}]");
                }
            }

            // dungeons/<id>.json — byte-identical re-serialization through
            // DungeonFileIo (checked with True — the strings are kilobytes;
            // Equal would dump both on a failure, as in IoTests) + scalars.
            DungeonFile readDungeon = repo.ReadDungeon(id, dungeon.Id);
            Checks.True(DungeonFileIo.ToJson(dungeon) == DungeonFileIo.ToJson(readDungeon),
                "dungeon byte-identical re-serialization");
            Checks.Equal(dungeon.Id, readDungeon.Id, "dungeon id");
            Checks.Equal(dungeon.Name, readDungeon.Name, "dungeon name");
            Checks.Equal(dungeon.ThemeId, readDungeon.ThemeId, "dungeon theme");
            Checks.Equal(dungeon.Level, readDungeon.Level, "dungeon level");
            Checks.Equal(dungeon.Seed, readDungeon.Seed, "dungeon seed");
            Checks.Equal(dungeon.Floors.Count, readDungeon.Floors.Count, "dungeon floor count");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The current-campaign pointer (campaigns/current): a fresh repo reads
    /// null (missing file); SetCurrentCampaign + ReadCurrentCampaign
    /// round-trip; overwriting with a second id wins; the file content is
    /// exact (verbatim id, NO trailing newline); whitespace-only content
    /// reads back as null (the documented trimmed-empty rule).
    /// </summary>
    private static void CurrentPointerRoundTrips()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            string currentPath = Path.Combine(root, "campaigns", "current");

            // Fresh repo: no pointer file → null.
            Checks.True(repo.ReadCurrentCampaign() is null, "fresh repo: ReadCurrentCampaign is null");

            // Set → read back; the file content is the exact id (no newline).
            repo.SetCurrentCampaign("campaign_a");
            Checks.Equal("campaign_a", repo.ReadCurrentCampaign(), "set/read round-trip");
            Checks.Equal("campaign_a", File.ReadAllText(currentPath),
                "current file content is exact (no trailing newline)");

            // Overwrite → the new value wins.
            repo.SetCurrentCampaign("campaign_b");
            Checks.Equal("campaign_b", repo.ReadCurrentCampaign(), "overwrite round-trip");
            Checks.Equal("campaign_b", File.ReadAllText(currentPath),
                "overwritten current file content is exact");

            // Whitespace-only content → null (trimmed-empty rule, documented).
            File.WriteAllText(currentPath, "   \n");
            Checks.True(repo.ReadCurrentCampaign() is null, "whitespace-only content reads as null");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Overwrite semantics (the atomic move's overwrite: true): writing the
    /// same target twice leaves the SECOND content — campaign.json (scalars)
    /// and party.json (lists) overwritten in place.
    /// </summary>
    private static void SecondWriteOverwrites()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            const string id = "campaign_c";
            repo.EnsureCampaignDir(id);

            // campaign.json: first write, then a second write wins.
            repo.WriteCampaignMeta(id, new CampaignMeta("First", null, "citadel", Day: 1, Seed: 1L));
            CampaignMeta second = new(
                "Second", "Updated premise.", "keep",
                Day: 9, Phase: "dungeon", StoryStep: 4, Status: "active", Seed: 2L);
            repo.WriteCampaignMeta(id, second);
            Checks.Equal(second, repo.ReadCampaignMeta(id), "second WriteCampaignMeta wins");

            // party.json: overwrite changes both lists (full Characters —
            // T2.1/D2).
            PartyFile first = new(
                Active: [SampleCharacter("pc_hero", "Bram", "human", "fighter", 4, 120, 27, 6)],
                Reserves: []);
            PartyFile updated = new(
                Active: [SampleCharacter("pc_hero", "Bram", "human", "fighter", 7, 400, 35, 9)],
                Reserves: [SampleCharacter("npc_mira", "Mira", "elf", "mage", 3, 90, 18, 9)]);
            repo.WriteParty(id, first);
            repo.WriteParty(id, updated);
            PartyFile readParty = repo.ReadParty(id);
            Checks.Equal(1, readParty.Reserves.Count, "party overwrite: reserves count");
            Checks.Equal(updated.Active[0], readParty.Active[0], "party overwrite: active record");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// T1.2 / D1 — the runtime-state file: WriteDungeonState lands at
    /// exactly <c>campaigns/&lt;campaign_id&gt;/dungeons/&lt;dungeon_id&gt;.state.json</c>
    /// (no .tmp anywhere), ReadDungeonState round-trips it (scalars,
    /// element-wise list fields, byte-identical DungeonStateIo
    /// re-serialization), a missing state file throws FileNotFoundException,
    /// the id guards (campaignId / the record's DungeonId) and the null
    /// state throw before any IO, and a second write overwrites in place.
    /// </summary>
    private static void DungeonStateFileRoundTrips()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            const string campaignId = "campaign_a";
            const string dungeonId = "dg_sr_crypt";

            // A spawn-style state with non-empty list fields.
            DungeonState written = DungeonState.Spawn(SampleDungeon()) with
            {
                Visited = [DungeonCells.CellKey(0, 3, 4), DungeonCells.CellKey(0, 3, 5)],
                OpenedChests = [DungeonCells.CellKey(0, 5, 6)],
                UnlockedDoors = [DungeonCells.CellKey(1, 2, 2)],
                ClearedCells = [DungeonCells.CellKey(0, 7, 8)],
                Flags = ["duke_dead"],
                StepsTaken = 12,
            };

            // The write lands at the exact D1 path — and nothing else.
            repo.WriteDungeonState(campaignId, written);
            string[] afterWrite = RelativeFiles(root);
            string[] expected = [$"campaigns/{campaignId}/dungeons/{dungeonId}.state.json"];
            Checks.True(afterWrite.SequenceEqual(expected),
                $"exact state-file path — got: {string.Join(", ", afterWrite)}");
            Checks.True(!afterWrite.Any(f => f.EndsWith(".tmp", StringComparison.Ordinal)),
                "no .tmp files linger after the state write");

            // Read-back: scalars via Equal, list fields element-wise (record
            // equality on lists is reference-based), byte-identical
            // re-serialization via DungeonStateIo.
            DungeonState read = repo.ReadDungeonState(campaignId, dungeonId);
            Checks.Equal(written.Version, read.Version, "state version");
            Checks.Equal(written.DungeonId, read.DungeonId, "state dungeon_id");
            Checks.Equal(written.FloorIndex, read.FloorIndex, "state floor_index");
            Checks.Equal(written.X, read.X, "state x");
            Checks.Equal(written.Y, read.Y, "state y");
            Checks.Equal(written.Facing, read.Facing, "state facing");
            Checks.Equal(written.StepsTaken, read.StepsTaken, "state steps_taken");

            Checks.Equal(written.Visited.Count, read.Visited.Count, "state visited count");
            for (int i = 0; i < written.Visited.Count; i++)
            {
                Checks.Equal(written.Visited[i], read.Visited[i], $"state visited[{i}]");
            }

            Checks.Equal(written.OpenedChests.Count, read.OpenedChests.Count, "state opened_chests count");
            for (int i = 0; i < written.OpenedChests.Count; i++)
            {
                Checks.Equal(written.OpenedChests[i], read.OpenedChests[i], $"state opened_chests[{i}]");
            }

            Checks.Equal(written.UnlockedDoors.Count, read.UnlockedDoors.Count, "state unlocked_doors count");
            for (int i = 0; i < written.UnlockedDoors.Count; i++)
            {
                Checks.Equal(written.UnlockedDoors[i], read.UnlockedDoors[i], $"state unlocked_doors[{i}]");
            }

            Checks.Equal(written.ClearedCells.Count, read.ClearedCells.Count, "state cleared_cells count");
            for (int i = 0; i < written.ClearedCells.Count; i++)
            {
                Checks.Equal(written.ClearedCells[i], read.ClearedCells[i], $"state cleared_cells[{i}]");
            }

            Checks.Equal(written.Flags.Count, read.Flags.Count, "state flags count");
            for (int i = 0; i < written.Flags.Count; i++)
            {
                Checks.Equal(written.Flags[i], read.Flags[i], $"state flags[{i}]");
            }

            Checks.True(DungeonStateIo.ToJson(written) == DungeonStateIo.ToJson(read),
                "state byte-identical re-serialization");

            // Missing state file → FileNotFoundException (the documented choice).
            Checks.True(Throws<FileNotFoundException>(() => repo.ReadDungeonState(campaignId, "dg_nosuch")),
                "ReadDungeonState on a missing state file: FileNotFoundException");

            // Id guards + null state (the guards fire before any IO — the
            // root still holds exactly the one state file).
            Checks.True(Throws<ArgumentException>(() => repo.WriteDungeonState("", written)),
                "empty campaignId: WriteDungeonState throws ArgumentException");
            Checks.True(Throws<ArgumentException>(() => repo.WriteDungeonState("bad/id", written)),
                "campaignId with '/': WriteDungeonState throws ArgumentException");
            Checks.True(Throws<ArgumentException>(
                () => repo.WriteDungeonState(campaignId, written with { DungeonId = "" })),
                "empty DungeonId: WriteDungeonState throws ArgumentException");
            Checks.True(Throws<ArgumentException>(
                () => repo.WriteDungeonState(campaignId, written with { DungeonId = "dg\\evil" })),
                "DungeonId with '\\': WriteDungeonState throws ArgumentException");
            Checks.True(Throws<ArgumentNullException>(() => repo.WriteDungeonState(campaignId, null!)),
                "null state: WriteDungeonState throws ArgumentNullException");
            Checks.True(Throws<ArgumentException>(() => repo.ReadDungeonState("", dungeonId)),
                "empty campaignId: ReadDungeonState throws ArgumentException");
            Checks.True(Throws<ArgumentException>(() => repo.ReadDungeonState(campaignId, "dg\\evil")),
                "dungeonId with '\\': ReadDungeonState throws ArgumentException");
            Checks.True(RelativeFiles(root).SequenceEqual(expected),
                "rejected state operations left no files behind");

            // Overwrite: a second write to the same (campaign, dungeon) wins.
            DungeonState second = written with { StepsTaken = 40, X = 5, Y = 6 };
            repo.WriteDungeonState(campaignId, second);
            DungeonState readSecond = repo.ReadDungeonState(campaignId, dungeonId);
            Checks.Equal(40, readSecond.StepsTaken, "second WriteDungeonState wins: steps_taken");
            Checks.Equal(5, readSecond.X, "second WriteDungeonState wins: x");
            Checks.Equal(6, readSecond.Y, "second WriteDungeonState wins: y");
            Checks.True(RelativeFiles(root).SequenceEqual(expected),
                "the overwrite replaced the file in place (still exactly one state file)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The guards (T3.2 clarification 5): empty ids and ids with path
    /// separators throw ArgumentException (before any IO — the rejected
    /// operations leave no files behind); readers on a missing campaign /
    /// dungeon throw FileNotFoundException (the documented reader behavior).
    /// </summary>
    private static void IdGuardsAndMissingFilesThrow()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignMeta meta = SampleMeta();
            DungeonFile dungeon = SampleDungeon();

            // Empty ids → ArgumentException.
            Checks.True(Throws<ArgumentException>(() => repo.WriteCampaignMeta("", meta)),
                "empty campaignId: WriteCampaignMeta throws ArgumentException");
            Checks.True(Throws<ArgumentException>(() => repo.WriteParty("", SampleParty())),
                "empty campaignId: WriteParty throws ArgumentException");
            Checks.True(Throws<ArgumentException>(() => repo.WriteDungeon("campaign_a", "", dungeon)),
                "empty dungeonId: WriteDungeon throws ArgumentException");
            Checks.True(Throws<ArgumentException>(() => repo.EnsureCampaignDir("")),
                "empty campaignId: EnsureCampaignDir throws ArgumentException");
            Checks.True(Throws<ArgumentException>(() => repo.SetCurrentCampaign("")),
                "empty id: SetCurrentCampaign throws ArgumentException");
            Checks.True(Throws<ArgumentException>(() => repo.ReadWorld("")),
                "empty campaignId: ReadWorld throws ArgumentException");

            // Path separators in ids → ArgumentException (traversal defense).
            Checks.True(Throws<ArgumentException>(() => repo.WriteCampaignMeta("bad/id", meta)),
                "campaignId with '/': throws ArgumentException");
            Checks.True(Throws<ArgumentException>(() => repo.WriteArc("bad\\arc", SampleArc())),
                "campaignId with '\\': throws ArgumentException");
            Checks.True(Throws<ArgumentException>(() => repo.WriteDungeon("campaign_a", "dg\\evil", dungeon)),
                "dungeonId with '\\': throws ArgumentException");

            // Missing files → FileNotFoundException (the documented choice).
            Checks.True(Throws<FileNotFoundException>(() => repo.ReadCampaignMeta("no_such_campaign")),
                "ReadCampaignMeta on a missing campaign: FileNotFoundException");
            Checks.True(Throws<FileNotFoundException>(() => repo.ReadParty("no_such_campaign")),
                "ReadParty on a missing campaign: FileNotFoundException");
            Checks.True(Throws<FileNotFoundException>(() => repo.ReadInventory("no_such_campaign")),
                "ReadInventory on a missing campaign: FileNotFoundException");
            Checks.True(Throws<FileNotFoundException>(() => repo.ReadWorld("no_such_campaign")),
                "ReadWorld on a missing campaign: FileNotFoundException");
            Checks.True(Throws<FileNotFoundException>(() => repo.ReadArc("no_such_campaign")),
                "ReadArc on a missing campaign: FileNotFoundException");
            Checks.True(Throws<FileNotFoundException>(() => repo.ReadDungeon("campaign_a", "dg_missing")),
                "ReadDungeon on a missing dungeon: FileNotFoundException");

            // The rejected operations created nothing (guards fire before IO).
            Checks.Equal(0, RelativeFiles(root).Length, "rejected operations left no files");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The default root resolution (T3.2 clarification 8f — SAFE: asserts
    /// only, never creates directories): XDG_DATA_HOME set and non-empty →
    /// <c>&lt;xdg&gt;/llm-rpg</c>; XDG unset (or EMPTY — treated as unset)
    /// with HOME set → <c>&lt;home&gt;/.local/share/llm-rpg</c>; neither
    /// available → InvalidOperationException. Env vars are saved/restored
    /// with try/finally; the suites run sequentially, so the manipulation
    /// cannot leak into other suites.
    /// </summary>
    private static void DefaultRootResolution()
    {
        string? savedXdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string? savedHome = Environment.GetEnvironmentVariable("HOME");
        try
        {
            // XDG_DATA_HOME set and non-empty → <xdg>/llm-rpg.
            string xdgRoot = Path.Combine(Path.GetTempPath(), "llm-rpg-xdg-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", xdgRoot);
            SaveRepository repo = new();
            Checks.Equal(Path.Combine(xdgRoot, "llm-rpg"), repo.Root,
                "XDG_DATA_HOME set → <xdg>/llm-rpg");
            Checks.True(!Directory.Exists(xdgRoot),
                "default root resolution creates no directories");

            // XDG unset, HOME set → <home>/.local/share/llm-rpg.
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", null);
            string homeRoot = Path.Combine(Path.GetTempPath(), "llm-rpg-home-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("HOME", homeRoot);
            repo = new SaveRepository();
            Checks.Equal(Path.Combine(homeRoot, ".local", "share", "llm-rpg"), repo.Root,
                "XDG unset, HOME set → <home>/.local/share/llm-rpg");
            Checks.True(!Directory.Exists(homeRoot),
                "HOME fallback creates no directories");

            // EMPTY XDG_DATA_HOME is treated as unset (falls through to HOME).
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", "");
            repo = new SaveRepository();
            Checks.Equal(Path.Combine(homeRoot, ".local", "share", "llm-rpg"), repo.Root,
                "empty XDG_DATA_HOME falls through to HOME");

            // Neither env available → InvalidOperationException (documented).
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", null);
            Environment.SetEnvironmentVariable("HOME", null);
            Checks.True(Throws<InvalidOperationException>(() => new SaveRepository()),
                "neither XDG_DATA_HOME nor HOME → InvalidOperationException");
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", savedXdg);
            Environment.SetEnvironmentVariable("HOME", savedHome);
        }
    }

    /// <summary>
    /// T2.1 (D2) — party.json holds FULL <see cref="Character"/> records:
    /// the seeded roster (<see cref="StartingRoster.Generate"/>) written via
    /// <see cref="SaveRepository.WriteParty"/> and read back via
    /// <see cref="SaveRepository.ReadParty"/> round-trips every persisted
    /// field (whole-record equality — Character holds only scalar and nested
    /// scalar records), and the SAME seed written in two independent temp
    /// roots yields BYTE-IDENTICAL party.json files (determinism: same seed
    /// → WriteParty → ReadParty → identical JSON).
    /// </summary>
    private static void FullCharacterPartyRoundTrips()
    {
        foreach (long seed in new[] { 0L, 7L, 918273L, long.MinValue, long.MaxValue })
        {
            string rootA = NewTempRoot();
            string rootB = NewTempRoot();
            try
            {
                const string id = "campaign_t21";

                // Two independent same-seed pipelines: generate → write → read.
                PartyFile generated = StartingRoster.Generate(seed);
                new SaveRepository(rootA).WriteParty(id, generated);
                PartyFile readA = new SaveRepository(rootA).ReadParty(id);

                PartyFile generatedB = StartingRoster.Generate(seed);
                new SaveRepository(rootB).WriteParty(id, generatedB);
                PartyFile readB = new SaveRepository(rootB).ReadParty(id);

                string at = $"seed {seed}";

                // The two party.json files are byte-identical — same seed →
                // same JSON bytes everywhere (the determinism contract).
                string textA = File.ReadAllText(Path.Combine(rootA, "campaigns", id, "party.json"));
                string textB = File.ReadAllText(Path.Combine(rootB, "campaigns", id, "party.json"));
                Checks.True(textA == textB, $"{at}: party.json is byte-identical across roots");

                // Read-back equals the generated roster element-wise — every
                // persisted field (id/name/race/class_id/level/exp/hp/tp/
                // equipment/resistances/duty/faith) survives the round-trip.
                Checks.Equal(generated.Active.Count, readA.Active.Count, $"{at}: Active count");
                Checks.Equal(generated.Reserves.Count, readA.Reserves.Count, $"{at}: Reserves count");
                for (int i = 0; i < generated.Active.Count; i++)
                {
                    Checks.Equal(generated.Active[i], readA.Active[i],
                        $"{at}: Active[{i}] full-character round-trip");
                }

                for (int i = 0; i < generated.Reserves.Count; i++)
                {
                    Checks.Equal(generated.Reserves[i], readA.Reserves[i],
                        $"{at}: Reserves[{i}] full-character round-trip");
                }

                // The two independent pipelines converge (readB == readA).
                Checks.True(readA.Active.SequenceEqual(readB.Active),
                    $"{at}: both pipelines read equal active members");
                Checks.True(readA.Reserves.SequenceEqual(readB.Reserves),
                    $"{at}: both pipelines read equal reserves");
            }
            finally
            {
                CleanupTempRoot(rootA);
                CleanupTempRoot(rootB);
            }
        }
    }

    /// <summary>
    /// M2 T2.3 — the §5.1 "load old campaign" listing on real
    /// <see cref="CampaignFactory"/> output: two campaigns with different
    /// explicit seeds list with their meta fields (name/day/status/castle
    /// variant — the factory's fresh-campaign meta) and the floored
    /// ACTIVE-party average level computed from the ACTUAL seeded roster
    /// (never a magic number), in ORDINAL id order — the creation order
    /// is deliberately the REVERSE (the ordinal-larger id is created
    /// first), so an enumeration-order leak would fail. Light re-check:
    /// the pointer still round-trips (the factory sets it LAST, so it
    /// names the second create).
    /// </summary>
    private static void ListCampaignsProjectsSeededCampaigns()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);

            // Create in the REVERSE of the expected ordinal order: seed 2
            // (campaign_00000002) first, then seed 1 (campaign_00000001).
            // Explicit non-negative seeds — never the TickCount fallback.
            CampaignSummary largerIdFirst = new CampaignFactory().Create(new CampaignOptions(
                "Second Created", "Created first, listed second.", 2L, repo, null));
            CampaignSummary smallerIdLast = new CampaignFactory().Create(new CampaignOptions(
                "First Created", "Created second, listed first.", 1L, repo, null));

            IReadOnlyList<CampaignInfo> listed = repo.ListCampaigns();
            Checks.Equal(2, listed.Count, "both seeded campaigns list");

            // The ids (campaign_<seed:x8>) and the ordinal order.
            Checks.Equal($"campaign_{2L:x8}", largerIdFirst.Id, "the first create's id");
            Checks.Equal($"campaign_{1L:x8}", smallerIdLast.Id, "the second create's id");
            Checks.Equal(smallerIdLast.Id, listed[0].Id, "listed[0] is the ordinal-smaller id");
            Checks.Equal(largerIdFirst.Id, listed[1].Id, "listed[1] is the ordinal-larger id");

            // The projection carries the factory's fresh-campaign meta
            // (name/day/status/castle variant), and the party average is
            // the floored average of the ACTIVE roster — computed from the
            // actual seeded roster (reserves excluded, §8.1).
            foreach (CampaignInfo info in listed)
            {
                CampaignSummary summary = info.Id == largerIdFirst.Id ? largerIdFirst : smallerIdLast;
                PartyFile roster = StartingRoster.Generate(summary.Meta.Seed);
                int expectedAvg = roster.Active.Sum(c => c.Level) / roster.Active.Count;

                Checks.Equal(summary.Meta.Name, info.Name, $"{info.Id}: name");
                Checks.Equal(summary.Meta.Day, info.Day, $"{info.Id}: day");
                Checks.Equal(summary.Meta.Status, info.Status, $"{info.Id}: status");
                Checks.Equal(summary.Arc.CastleVariant, info.CastleVariant, $"{info.Id}: castle variant");
                Checks.Equal(expectedAvg, info.PartyAvgLevel, $"{info.Id}: floored active average");
            }

            // Light re-check — the pointer still round-trips and names the
            // LAST create (the factory sets it last).
            Checks.Equal(smallerIdLast.Id, repo.ReadCurrentCampaign(),
                "the pointer names the last-created campaign");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// M2 T2.3 — the listing's skip/degrade rules: a missing root (or a
    /// missing/empty campaigns/ directory) lists EMPTY; a directory with
    /// a garbage campaign.json is SKIPPED SILENTLY (the healthy neighbor
    /// still lists its full projection); a campaign without party.json
    /// lists with PartyAvgLevel 0; a CORRUPT party.json degrades the
    /// average to 0 (the documented choice — the list never throws); a
    /// custom roster pins the ACTIVE-only scope + floor rounding (active
    /// 4/5 → 4 — the reserves' 10/10 would drag the combined average to
    /// 7); and the enumeration edge cases — a non-matching directory
    /// ("other") and a FILE named campaign_x are excluded.
    /// </summary>
    private static void ListCampaignsSkipsUnreadableAndDegradesParty()
    {
        // Empty roots → empty list (never throws, never creates).
        string emptyRoot = NewTempRoot();
        try
        {
            Checks.Equal(0, new SaveRepository(emptyRoot).ListCampaigns().Count,
                "missing root: empty list");
            Directory.CreateDirectory(emptyRoot); // root exists, campaigns/ does not.
            Checks.Equal(0, new SaveRepository(emptyRoot).ListCampaigns().Count,
                "missing campaigns/ directory: empty list");
            Directory.CreateDirectory(Path.Combine(emptyRoot, "campaigns")); // empty campaigns/.
            Checks.Equal(0, new SaveRepository(emptyRoot).ListCampaigns().Count,
                "empty campaigns/ directory: empty list");
        }
        finally
        {
            CleanupTempRoot(emptyRoot);
        }

        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);

            // The healthy campaign — SampleMeta + SampleParty.
            repo.EnsureCampaignDir("campaign_healthy");
            CampaignMeta healthyMeta = SampleMeta();
            PartyFile healthyParty = SampleParty();
            repo.WriteCampaignMeta("campaign_healthy", healthyMeta);
            repo.WriteParty("campaign_healthy", healthyParty);

            // A garbage campaign.json → the directory is skipped silently.
            repo.EnsureCampaignDir("campaign_garbage");
            File.WriteAllText(
                Path.Combine(root, "campaigns", "campaign_garbage", "campaign.json"),
                "{ not json at all");

            // A campaign without party.json → PartyAvgLevel 0.
            repo.EnsureCampaignDir("campaign_noparty");
            repo.WriteCampaignMeta("campaign_noparty",
                new CampaignMeta("No Party", null, "royal", Day: 2, Status: "active"));

            // A corrupt party.json → the average degrades to 0 (documented
            // choice — the list never throws); the meta still lists.
            repo.EnsureCampaignDir("campaign_corruptparty");
            repo.WriteCampaignMeta("campaign_corruptparty",
                new CampaignMeta("Corrupt Party", null, "royal", Day: 5, Status: "active"));
            File.WriteAllText(
                Path.Combine(root, "campaigns", "campaign_corruptparty", "party.json"),
                "{{{ broken");

            // A custom roster pinning the ACTIVE-only scope + floor:
            // active 4/5 → floor(9/2) = 4; the reserves' 10/10 would drag
            // the combined average to floor(29/4) = 7.
            repo.EnsureCampaignDir("campaign_custom");
            repo.WriteCampaignMeta("campaign_custom",
                new CampaignMeta("Custom Roster", null, "obsidian", Day: 9, Status: "active"));
            repo.WriteParty("campaign_custom", new PartyFile(
                Active:
                [
                    SampleCharacter("pc_a", "A", "human", "fighter", 4, 0, 0, 0),
                    SampleCharacter("pc_b", "B", "elf", "mage", 5, 0, 0, 0),
                ],
                Reserves:
                [
                    SampleCharacter("npc_x", "X", "dwarf", "acolyte", 10, 0, 0, 0),
                    SampleCharacter("npc_y", "Y", "halfling", "rogue", 10, 0, 0, 0),
                ]));

            // Enumeration edge cases: a non-matching directory and a FILE
            // named campaign_x never list (pattern + directory filter);
            // the pointer file (campaigns/current) is excluded too.
            Directory.CreateDirectory(Path.Combine(root, "campaigns", "other"));
            File.WriteAllText(Path.Combine(root, "campaigns", "campaign_x"), "not a directory");
            repo.SetCurrentCampaign("campaign_healthy");

            IReadOnlyList<CampaignInfo> listed = repo.ListCampaigns();

            // Only the four readable campaign_* directories list, in
            // ordinal order — campaign_garbage skipped; "other",
            // campaign_x (a FILE) and current excluded.
            Checks.Equal(4, listed.Count, "only the four readable campaign_* directories list");
            string[] expectedIds =
            [
                "campaign_corruptparty", "campaign_custom", "campaign_healthy", "campaign_noparty",
            ];
            Checks.True(
                listed.Select(i => i.Id).SequenceEqual(expectedIds),
                $"ordinal id order / skip set — got: {string.Join(", ", listed.Select(i => i.Id))}");

            // The healthy neighbor kept its full projection.
            CampaignInfo healthy = listed.Single(i => i.Id == "campaign_healthy");
            Checks.Equal(healthyMeta.Name, healthy.Name, "healthy: name");
            Checks.Equal(healthyMeta.Day, healthy.Day, "healthy: day");
            Checks.Equal(healthyMeta.Status, healthy.Status, "healthy: status");
            Checks.Equal(healthyMeta.CastleVariant, healthy.CastleVariant, "healthy: castle variant");
            Checks.Equal(
                healthyParty.Active.Sum(c => c.Level) / healthyParty.Active.Count,
                healthy.PartyAvgLevel,
                "healthy: floored active average");

            // Missing party.json → 0; corrupt party.json → 0 (degrade).
            Checks.Equal(0, listed.Single(i => i.Id == "campaign_noparty").PartyAvgLevel,
                "missing party.json: PartyAvgLevel 0");
            CampaignInfo corrupt = listed.Single(i => i.Id == "campaign_corruptparty");
            Checks.Equal(0, corrupt.PartyAvgLevel, "corrupt party.json: PartyAvgLevel 0");
            Checks.Equal("Corrupt Party", corrupt.Name, "corrupt-party campaign still lists its meta");

            // ACTIVE-only scope + floor rounding (the custom roster).
            Checks.Equal(4, listed.Single(i => i.Id == "campaign_custom").PartyAvgLevel,
                "custom roster: floored ACTIVE-only average (reserves excluded)");

            // Light re-check — the pointer still round-trips.
            Checks.Equal("campaign_healthy", repo.ReadCurrentCampaign(),
                "SetCurrentCampaign + ReadCurrentCampaign round-trip");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Sample data (A.5 skeleton) ----

    private static CampaignMeta SampleMeta() => new(
        "Ashes of Rivenkeep",
        "The duke is dead; the roads are bandit-riddled.",
        "ramparts",
        Day: 3,
        Phase: "dungeon",
        StoryStep: 7,
        Status: "active",
        Seed: 918273645L);

    /// <summary>4 active members + 4 guild reserves — full Characters (T2.1/D2).</summary>
    private static PartyFile SampleParty() => new(
        Active:
        [
            SampleCharacter("pc_hero", "Bram", "human", "fighter", 4, 120, 27, 6),
            SampleCharacter("pc_lyra", "Lyra", "elf", "mage", 3, 60, 18, 9),
            SampleCharacter("pc_brom", "Brom", "dwarf", "acolyte", 5, 200, 31, 4),
            SampleCharacter("pc_vex", "Vex", "halfling", "rogue", 4, 150, 24, 8),
        ],
        Reserves:
        [
            SampleCharacter("npc_mira", "Mira", "elf", "mage", 3, 60, 18, 9),
            SampleCharacter("npc_tarn", "Tarn", "human", "fighter", 6, 300, 38, 7),
            SampleCharacter("npc_olorin", "Olorin", "dwarf", "acolyte", 2, 20, 15, 3),
            SampleCharacter("npc_syl", "Syl", "halfling", "rogue", 5, 210, 26, 10),
        ]);

    /// <summary>
    /// A full-character fixture (T2.1/D2): the given raw scalars, all-empty
    /// equipment, <see cref="CharacterResistances.None"/> resistances and
    /// lawful/holy alignments (the vocabularies live elsewhere — the model
    /// stays dumb).
    /// </summary>
    private static Character SampleCharacter(
        string id, string name, string race, string classId, int level, int exp, int hp, int tp) =>
        new(id, name, race, classId, level, exp, hp, tp,
            new CharacterEquipment(null, null, null, null, null),
            CharacterResistances.None, "lawful", "holy");

    private static InventoryFile SampleInventory() => new(
        Gold: 137,
        AmberShards: 12,
        Items:
        [
            new InventoryItem("potion_minor", 3),
            new InventoryItem("torch", 1),
            new InventoryItem("rope", 2),
        ]);

    /// <summary>Flags + quest summaries (visibility rule) + the dungeon index.</summary>
    private static WorldState SampleWorld() => new(
        Flags: ["duke_dead", "bandits_scattered"],
        Quests:
        [
            new QuestEntry("q1", "active", true, "dg_sr_crypt"),
            new QuestEntry("q2", "hidden", false, "dg_sr_ember"),
        ],
        Dungeons:
        [
            new DungeonIndexEntry("dg_sr_crypt", "crypt", 2, 12, "accessible"),
        ]);

    /// <summary>2 quests — q1 visible/active, q2 hidden (quests 2..N rule).</summary>
    private static StoryArcFile SampleArc() => new(
        CastleVariant: "ramparts",
        Quests:
        [
            new Quest(
                Id: "q1",
                Title: "The Duke Is Dead",
                Description: "Investigate the assassination and secure the ramparts.",
                Kind: "story",
                Giver: "npc_ruler",
                Dungeon: "dg_sr_crypt",
                Flags: [new FlagDecl("duke_dead", FlagPurpose.Monster, "the warden of the crypt")],
                Reward: new QuestReward(50, [new InventoryItem("amber_shard", 2)]),
                BossId: "crypt_warden_special",
                Status: "active",
                Visible: true,
                Floors: 2),
            new Quest(
                Id: "q2",
                Title: "Ember in the Deep",
                Description: "Cool the ember veins feeding the war effort.",
                Kind: "story",
                Giver: "npc_ruler",
                Dungeon: "dg_sr_ember",
                Flags: [new FlagDecl("ember_veins_cooled", FlagPurpose.Chest, "the cooled vein cache")],
                Reward: new QuestReward(80, []),
                BossId: null,
                Status: "hidden",
                Visible: false,
                Floors: 2),
        ]);

    /// <summary>A generated sample dungeon (T2.7) for the dungeons/ write.</summary>
    private static DungeonFile SampleDungeon() =>
        DungeonGenerator.Generate(new DungeonRequest("dg_sr_crypt", "crypt", 2, 12, 918273));

    // ---- Helpers ----

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-saverepo-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Removes the temp root if it exists — the guard test rejects every
    /// operation BEFORE any IO, so its root is never created (a bare
    /// Directory.Delete would throw DirectoryNotFoundException there).
    /// </summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Every file under <paramref name="root"/> recursively, as sorted
    /// ordinal '/'-separated relative paths (empty when the root does not
    /// exist — the guard test relies on that).
    /// </summary>
    private static string[] RelativeFiles(string root)
    {
        var files = new List<string>();
        if (Directory.Exists(root))
        {
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                files.Add(Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'));
            }
        }

        files.Sort(StringComparer.Ordinal);
        return [.. files];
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
}
