using System.Text.Json;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for the §5.2/§11.1 campaign and save-model records (T1.7): exact
/// snake_case JSON keys (Appendix A.5/A.6), round-trip value preservation
/// for every type, nullable premise/boss_id handling, and FlagDecl.Purpose
/// serializing snake_case via the FlagPurpose enum's type-level converter.
/// </summary>
public static class CampaignModelsTests
{
    public static void Run()
    {
        CampaignMetaRoundTripsWithDefaultsAndNullablePremise();
        PartyAndInventoryRoundTrip();
        QuestRoundTripsWithNullableBossId();
        FlagDeclPurposeSerializesSnakeCase();
        WorldStateAndStoryArcRoundTrip();
        SerializedShapeUsesSnakeCaseKeys();
    }

    private static void CampaignMetaRoundTripsWithDefaultsAndNullablePremise()
    {
        // Constructor defaults mirror a fresh campaign: Day 1, Phase "town",
        // StoryStep 0, Status "active" (Seed 0 = placeholder).
        CampaignMeta minimal = new("The Last Lamp", null, "citadel");
        Checks.Equal(1, minimal.Day, "default Day");
        Checks.Equal("town", minimal.Phase, "default Phase");
        Checks.Equal(0, minimal.StoryStep, "default StoryStep");
        Checks.Equal("active", minimal.Status, "default Status");
        Checks.Equal(0L, minimal.Seed, "default Seed placeholder");

        CampaignMeta original = new(
            "Ashes of Rivenkeep",
            "The duke is dead; the roads are bandit-riddled.",
            "ramparts",
            Day: 3,
            Phase: "dungeon",
            StoryStep: 7,
            Status: "active",
            Seed: 918273645L);

        string json = JsonSerializer.Serialize(original);
        CampaignMeta? roundTripped = JsonSerializer.Deserialize<CampaignMeta>(json);

        Checks.NotNull(roundTripped, "deserialize yields a campaign meta");

        // CampaignMeta is scalar-only, so whole-record equality works.
        Checks.Equal(original, roundTripped!, "CampaignMeta round-trip");

        // Nullable Premise: null is emitted as JSON null (documented choice,
        // same as ModelsTests) and reads back as null.
        string minimalJson = JsonSerializer.Serialize(minimal);
        Checks.True(minimalJson.Contains("\"premise\":null", StringComparison.Ordinal),
            "null Premise emitted as JSON null");
        Checks.Equal(minimal, JsonSerializer.Deserialize<CampaignMeta>(minimalJson)!,
            "null-Premise CampaignMeta round-trip");
        Checks.True(json.Contains("bandit-riddled", StringComparison.Ordinal),
            "non-null Premise preserved verbatim");
    }

    private static void PartyAndInventoryRoundTrip()
    {
        // T2.1/D2: party.json holds full Character records (CharacterRecord
        // retired) — the fixtures are Characters; their exact JSON shape is
        // pinned by CharacterModelTests.
        PartyFile party = new(
            Active:
            [
                new Character("pc_hero", "Bram", "human", "fighter", 4, 120L, 27, 6,
                    new CharacterEquipment(null, null, null, null, null),
                    CharacterResistances.None, "lawful", "holy"),
            ],
            Reserves:
            [
                new Character("npc_mira", "Mira", "elf", "mage", 3, 60L, 18, 9,
                    new CharacterEquipment(null, null, null, null, null),
                    CharacterResistances.None, "neutral", "dark"),
            ]);

        string partyJson = JsonSerializer.Serialize(party);
        PartyFile? partyRoundTripped = JsonSerializer.Deserialize<PartyFile>(partyJson);

        Checks.NotNull(partyRoundTripped, "deserialize yields a party");

        // NB: whole-record equality is not usable for list-holding records —
        // the original's lists are compiler-generated ReadOnlyCollections
        // while STJ deserializes List<T>, and neither overrides Equals (same
        // note as ModelsTests). Re-serializing and comparing JSON covers
        // every value instead; spot-checks below point failures at the field.
        Checks.Equal(partyJson, JsonSerializer.Serialize(partyRoundTripped!),
            "PartyFile re-serialize after round-trip matches");
        Checks.Equal("npc_mira", partyRoundTripped!.Reserves[0].Id, "PartyFile Reserves spot-check");
        Checks.Equal(1, partyRoundTripped.Active.Count, "PartyFile Active count");

        InventoryFile inventory = new(
            Gold: 137,
            AmberShards: 12,
            Items: [new InventoryItem("potion_minor", 3), new InventoryItem("torch", 1)]);

        string inventoryJson = JsonSerializer.Serialize(inventory);
        InventoryFile? inventoryRoundTripped = JsonSerializer.Deserialize<InventoryFile>(inventoryJson);

        Checks.NotNull(inventoryRoundTripped, "deserialize yields an inventory");
        Checks.Equal(inventoryJson, JsonSerializer.Serialize(inventoryRoundTripped!),
            "InventoryFile re-serialize after round-trip matches");
        Checks.Equal(137, inventoryRoundTripped!.Gold, "Gold");
        Checks.Equal(12, inventoryRoundTripped.AmberShards, "AmberShards");
        Checks.Equal("torch", inventoryRoundTripped.Items[1].ItemId, "item ItemId");
        Checks.Equal(1, inventoryRoundTripped.Items[1].Qty, "item Qty");

        // InventoryItem is scalar-only, so whole-record equality works.
        InventoryItem item = new("potion_minor", 3);
        Checks.Equal(item, JsonSerializer.Deserialize<InventoryItem>(JsonSerializer.Serialize(item))!,
            "InventoryItem round-trip (scalar record)");
    }

    private static void QuestRoundTripsWithNullableBossId()
    {
        Quest storyQuest = new(
            Id: "q1_the_signal_fire",
            Title: "The Signal Fire",
            Description: "Rekindle the beacon on Hollow Hill and report to the ruler.",
            Kind: "story",
            Giver: "npc_ruler_aldric",
            Dungeon: "dg_hollow_hill",
            Flags: [new FlagDecl("signal_lit", FlagPurpose.Monster, "slain the hill warden")],
            Reward: new QuestReward(Gold: 60, Items: [new InventoryItem("potion_minor", 2)]),
            BossId: "boss_hill_warden",
            Status: "active",
            Visible: true,
            Floors: 3);

        string json = JsonSerializer.Serialize(storyQuest);
        Quest? roundTripped = JsonSerializer.Deserialize<Quest>(json);

        Checks.NotNull(roundTripped, "deserialize yields a quest");

        // Quest holds lists (Flags, Reward.Items) — compare re-serialized
        // JSON (see the PartyAndInventoryRoundTrip note).
        Checks.Equal(json, JsonSerializer.Serialize(roundTripped!),
            "Quest re-serialize after round-trip matches");

        // Spot-check members so a failure points at the field.
        Checks.Equal("story", roundTripped!.Kind, "Kind");
        Checks.Equal("active", roundTripped.Status, "Status");
        Checks.True(roundTripped.Visible, "Visible");
        Checks.Equal("boss_hill_warden", roundTripped.BossId, "BossId");
        Checks.Equal(FlagPurpose.Monster, roundTripped.Flags[0].Purpose, "Flag Purpose enum value");
        Checks.Equal(60, roundTripped.Reward.Gold, "Reward Gold");

        // Nullable BossId: null is emitted as JSON null and reads back as
        // null — a side quest with no boss round-trips.
        Quest sideQuest = storyQuest with
        {
            Id = "q2_side_lanterns",
            Kind = "side",
            BossId = null,
            Status = "hidden",
            Visible = false,
        };

        string sideJson = JsonSerializer.Serialize(sideQuest);
        Checks.True(sideJson.Contains("\"boss_id\":null", StringComparison.Ordinal),
            "null BossId emitted as JSON null");

        Quest? sideRoundTripped = JsonSerializer.Deserialize<Quest>(sideJson);
        Checks.NotNull(sideRoundTripped, "deserialize yields the side quest");
        Checks.Equal(sideJson, JsonSerializer.Serialize(sideRoundTripped!),
            "side Quest re-serialize after round-trip matches");
        Checks.True(sideRoundTripped!.BossId is null, "null BossId reads back as null");
    }

    private static void FlagDeclPurposeSerializesSnakeCase()
    {
        // FlagPurpose carries the type-level SnakeCaseEnumConverter
        // attribute, so DEFAULT options serialize it snake_case — FlagDecl
        // needs no options setup (T1.3 finding).
        foreach ((FlagPurpose purpose, string raw) in new[]
        {
            (FlagPurpose.Chest, "\"chest\""),
            (FlagPurpose.Door, "\"door\""),
            (FlagPurpose.Teleport, "\"teleport\""),
            (FlagPurpose.Monster, "\"monster\""),
        })
        {
            FlagDecl decl = new("slain_crypt_warden", purpose, "warden defeated");
            string json = JsonSerializer.Serialize(decl);

            Checks.True(json.Contains($"\"purpose\":{raw}", StringComparison.Ordinal),
                $"FlagDecl purpose serializes as {raw}");

            // FlagDecl is scalar-only (string + enum), so whole-record
            // equality works and the enum reads back from its snake_case
            // string.
            Checks.Equal(decl, JsonSerializer.Deserialize<FlagDecl>(json)!,
                $"FlagDecl round-trip with purpose {raw}");
        }
    }

    private static void WorldStateAndStoryArcRoundTrip()
    {
        WorldState world = new(
            Flags: ["signal_lit", "lanterns_relit"],
            Quests:
            [
                new QuestEntry("q1_the_signal_fire", "completed", true, "dg_hollow_hill"),
                new QuestEntry("q2_side_lanterns", "hidden", false, "dg_wayshrine"),
            ],
            Dungeons:
            [
                new DungeonIndexEntry("dg_hollow_hill", "crypt", 3, 12, "cleared"),
            ]);

        string worldJson = JsonSerializer.Serialize(world);
        WorldState? worldRoundTripped = JsonSerializer.Deserialize<WorldState>(worldJson);

        Checks.NotNull(worldRoundTripped, "deserialize yields a world state");
        Checks.Equal(worldJson, JsonSerializer.Serialize(worldRoundTripped!),
            "WorldState re-serialize after round-trip matches");

        // QuestEntry and DungeonIndexEntry are scalar-only records, so
        // whole-record equality works on the nested rows too.
        Checks.Equal(world.Quests[1], JsonSerializer.Deserialize<QuestEntry>(JsonSerializer.Serialize(world.Quests[1]))!,
            "QuestEntry round-trip (scalar record)");
        Checks.Equal(world.Dungeons[0], JsonSerializer.Deserialize<DungeonIndexEntry>(JsonSerializer.Serialize(world.Dungeons[0]))!,
            "DungeonIndexEntry round-trip (scalar record)");
        Checks.True(!worldRoundTripped!.Quests[1].Visible, "hidden QuestEntry stays invisible");
        Checks.Equal("crypt", worldRoundTripped.Dungeons[0].ThemeId, "DungeonIndexEntry ThemeId");
        Checks.Equal(3, worldRoundTripped.Dungeons[0].Floors, "DungeonIndexEntry Floors");

        StoryArcFile arc = new(
            "ramparts",
            [
                new Quest(
                    "q1_the_signal_fire",
                    "The Signal Fire",
                    "Rekindle the beacon on Hollow Hill and report to the ruler.",
                    "story",
                    "npc_ruler_aldric",
                    "dg_hollow_hill",
                    [new FlagDecl("signal_lit", FlagPurpose.Monster, "slain the hill warden")],
                    new QuestReward(60, [new InventoryItem("potion_minor", 2)]),
                    null,
                    "ready_to_turn_in",
                    true,
                    3),
                new Quest(
                    "q2_side_lanterns",
                    "Lanterns of the Wayshrine",
                    "Relight the shrine lanterns before nightfall.",
                    "side",
                    "npc_warden",
                    "dg_wayshrine",
                    [new FlagDecl("lanterns_relit", FlagPurpose.Chest, "hidden stash behind the shrine")],
                    new QuestReward(25, []),
                    null,
                    "hidden",
                    false,
                    1),
            ]);

        string arcJson = JsonSerializer.Serialize(arc);
        StoryArcFile? arcRoundTripped = JsonSerializer.Deserialize<StoryArcFile>(arcJson);

        Checks.NotNull(arcRoundTripped, "deserialize yields a story arc");

        // StoryArcFile holds a list of quests — compare re-serialized JSON.
        Checks.Equal(arcJson, JsonSerializer.Serialize(arcRoundTripped!),
            "StoryArcFile re-serialize after round-trip matches");
        Checks.Equal("ramparts", arcRoundTripped!.CastleVariant, "CastleVariant");
        Checks.Equal(2, arcRoundTripped.Quests.Count, "quest count");
        Checks.True(arcRoundTripped.Quests[0].Visible, "quest 1 visible");
        Checks.True(!arcRoundTripped.Quests[1].Visible, "locked quest (2..N) starts invisible");
    }

    private static void SerializedShapeUsesSnakeCaseKeys()
    {
        // Build one instance of every type and assert each A.5/A.6
        // snake_case key appears in its JSON (exact key strings).
        CampaignMeta meta = new("n", "p", "v");
        Character hero = new("i", "N", "human", "fighter", 1, 0L, 10, 2,
            new CharacterEquipment(null, null, null, null, null),
            CharacterResistances.None, "lawful", "holy");
        PartyFile party = new([hero], []);
        InventoryFile inventory = new(10, 5, [new InventoryItem("sword", 1)]);
        Quest quest = new(
            "q", "T", "D", "story", "g", "d",
            [new FlagDecl("f", FlagPurpose.Door, "detail")],
            new QuestReward(1, []),
            null,
            "active",
            true,
            2);
        WorldState world = new(
            ["flag"],
            [new QuestEntry("q", "active", true, "d")],
            [new DungeonIndexEntry("d", "crypt", 2, 5, "accessible")]);
        StoryArcFile arc = new("v", [quest]);

        var samples = new (object Value, string[] Keys)[]
        {
            (meta, ["\"name\"", "\"premise\"", "\"castle_variant\"", "\"day\"", "\"phase\"",
                "\"story_step\"", "\"status\"", "\"seed\""]),
            (hero, ["\"id\"", "\"name\"", "\"race\"", "\"class_id\"", "\"level\"", "\"exp\"",
                "\"hp\"", "\"tp\"", "\"equipment\"", "\"resistances\"", "\"duty\"", "\"faith\""]),
            (party, ["\"active\"", "\"reserves\""]),
            (inventory, ["\"gold\"", "\"amber_shards\"", "\"items\"", "\"item_id\"", "\"qty\""]),
            (quest, ["\"id\"", "\"title\"", "\"description\"", "\"kind\"", "\"giver\"", "\"dungeon\"",
                "\"flags\"", "\"purpose\"", "\"detail\"", "\"reward\"", "\"boss_id\"", "\"status\"", "\"visible\"",
                "\"floors\""]),
            (world, ["\"flags\"", "\"quests\"", "\"dungeons\"", "\"id\"", "\"theme_id\"", "\"floors\"", "\"level\""]),
            (arc, ["\"castle_variant\"", "\"quests\""]),
        };

        var jsons = new List<string>(samples.Length);
        foreach ((object value, string[] keys) in samples)
        {
            string json = JsonSerializer.Serialize(value);
            jsons.Add(json);
            foreach (string key in keys)
            {
                Checks.True(json.Contains(key, StringComparison.Ordinal),
                    $"{value.GetType().Name} JSON contains key {key}");
            }
        }

        // PascalCase C# member names must not leak into any of the JSON.
        string everything = string.Concat(jsons);
        foreach (string pascal in new[]
        {
            "CastleVariant", "StoryStep", "AmberShards", "ClassId", "BossId", "ThemeId",
        })
        {
            Checks.True(!everything.Contains(pascal, StringComparison.Ordinal), $"no {pascal} leak");
        }
    }
}
