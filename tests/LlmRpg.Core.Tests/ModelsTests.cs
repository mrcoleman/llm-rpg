using System.Text.Json;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for the §12.4 dungeon file records (T1.3): Appendix A.3 JSON shape
/// (snake_case keys and values), round-trip field equality, nullable member
/// handling, and snake_case enum serialization via the enums'
/// [JsonConverter] attribute. File IO tests come later in IoTests.cs (T3.1).
/// </summary>
public static class ModelsTests
{
    public static void Run()
    {
        SmallDungeonRoundTrips();
        SerializedShapeMatchesAppendixA3();
        NullableMembersRoundTripAsJsonNulls();
        EnumsSerializeAsSnakeCaseStrings();
        RostersRoundTripWithDefaults();
    }

    /// <summary>Phase 1 rosters serialize snake_case under default options,
    /// default AffixIds to null, and round-trip field-wise; FeatureEntry /
    /// FlagPlacement / DungeonFile defaults leave Roster / pool null and
    /// FormatVersion 1.</summary>
    private static void RostersRoundTripWithDefaults()
    {
        PartyRoster roster = new("f0_2_1", "crypt_band0_vermin", 12,
            [new RosterMember("Ratling", false), new RosterMember("Cave Bat", false, ["infernal"])]);
        string json = JsonSerializer.Serialize(roster);
        Checks.True(json.Contains("\"instance_id\":\"f0_2_1\"", StringComparison.Ordinal), "roster instance_id snake_case");
        Checks.True(json.Contains("\"template_id\":\"crypt_band0_vermin\"", StringComparison.Ordinal), "roster template_id snake_case");
        Checks.True(json.Contains("\"affix_ids\":null", StringComparison.Ordinal), "default affix_ids emits null");
        PartyRoster parsed = JsonSerializer.Deserialize<PartyRoster>(json)!;
        Checks.Equal(roster.InstanceId, parsed.InstanceId, "roster instance_id round-trip");
        Checks.Equal(roster.TemplateId, parsed.TemplateId, "roster template_id round-trip");
        Checks.Equal(roster.Level, parsed.Level, "roster level round-trip");
        Checks.Equal(2, parsed.Members.Count, "roster member count round-trip");
        Checks.Equal("infernal", parsed.Members[1].AffixIds![0], "roster member affix_ids round-trip");

        FeatureEntry bare = new("decor", 1, 1, null, null, null);
        Checks.True(bare.Roster is null, "FeatureEntry Roster defaults to null");
        FlagPlacement bareFlag = new("stash", "chest", 0, 1, 1, null);
        Checks.True(bareFlag.Roster is null, "FlagPlacement Roster defaults to null");
        DungeonFile file = SmallDungeon();
        Checks.True(file.EncounterPool is null, "DungeonFile EncounterPool defaults to null");
        Checks.Equal(1, file.FormatVersion, "DungeonFile FormatVersion defaults to 1");
    }

    /// <summary>
    /// A small but valid dungeon: 1 floor, 3-row tile string, one feature,
    /// one flag — mirrors the A.3 example's ids in miniature.
    /// </summary>
    private static DungeonFile SmallDungeon() => new(
        Id: "dg_crypt_01",
        Name: "The Forgotten Crypts",
        ThemeId: "crypt",
        Level: 12,
        Seed: 918273,
        EncounterRate: 12,
        CreatedDay: 1,
        Status: "accessible",
        Floors:
        [
            new FloorFile(
                Index: 0,
                Width: 5,
                Height: 3,
                Tiles: "#####\n#E..#\n#####",
                Features:
                [
                    new FeatureEntry("monster_party", 2, 1, 12, "crypt_skeletons", null),
                ]),
        ],
        Flags:
        [
            new FlagPlacement("slain_crypt_warden", "monster", 0, 3, 1, "crypt_warden_special"),
        ]);

    private static void SmallDungeonRoundTrips()
    {
        DungeonFile original = SmallDungeon();

        string json = JsonSerializer.Serialize(original);
        DungeonFile? roundTripped = JsonSerializer.Deserialize<DungeonFile>(json);

        Checks.NotNull(roundTripped, "deserialize yields a dungeon");

        // NB: whole-record equality is not usable here — the original's
        // Floors/Flags are compiler-generated ReadOnlyCollections while STJ
        // deserializes List<T>, and neither overrides Equals. Re-serializing
        // and comparing JSON covers every value instead.
        Checks.Equal(json, JsonSerializer.Serialize(roundTripped!), "re-serialize after round-trip matches");

        // Spot-check members so a failure points at the field, not just
        // "JSON differs".
        Checks.Equal("dg_crypt_01", roundTripped!.Id, "Id");
        Checks.Equal("crypt", roundTripped.ThemeId, "ThemeId");
        Checks.Equal(918273L, roundTripped.Seed, "Seed");
        Checks.Equal("accessible", roundTripped.Status, "Status");
        Checks.Equal("#####\n#E..#\n#####", roundTripped.Floors[0].Tiles, "Floor Tiles (newline-joined rows)");
        Checks.Equal("crypt_skeletons", roundTripped.Floors[0].Features[0].PartyId, "Feature PartyId");
        Checks.Equal("crypt_warden_special", roundTripped.Flags[0].PartyId, "Flag PartyId");
    }

    private static void SerializedShapeMatchesAppendixA3()
    {
        string json = JsonSerializer.Serialize(SmallDungeon());

        // Exact snake_case keys from Appendix A.3 — including "theme" for
        // ThemeId (A.3 calls it "theme", not "theme_id").
        foreach (string key in new[]
        {
            "\"id\"", "\"name\"", "\"theme\"", "\"level\"", "\"seed\"",
            "\"encounter_rate\"", "\"created_day\"", "\"status\"", "\"floors\"",
            "\"index\"", "\"width\"", "\"height\"", "\"tiles\"", "\"features\"",
            "\"kind\"", "\"x\"", "\"y\"", "\"party_id\"", "\"item_id\"",
            "\"floor\"", "\"purpose\"", "\"flags\"",
        })
        {
            Checks.True(json.Contains(key, StringComparison.Ordinal), $"JSON contains key {key}");
        }

        // Exact values (default options emit compact JSON — no spaces).
        Checks.True(json.Contains("\"status\":\"accessible\"", StringComparison.Ordinal), "status value \"accessible\"");
        Checks.True(json.Contains("\"kind\":\"monster_party\"", StringComparison.Ordinal), "kind value \"monster_party\"");
        Checks.True(json.Contains("\"purpose\":\"monster\"", StringComparison.Ordinal), "purpose value \"monster\"");
        Checks.True(json.Contains("\"encounter_rate\":12", StringComparison.Ordinal), "encounter_rate value 12");
        Checks.True(json.Contains(@"\n", StringComparison.Ordinal), "tiles rows joined with \\n escape");

        // PascalCase C# member names must not leak into the JSON.
        Checks.True(!json.Contains("ThemeId", StringComparison.Ordinal), "no ThemeId leak");
        Checks.True(!json.Contains("EncounterRate", StringComparison.Ordinal), "no EncounterRate leak");
        Checks.True(!json.Contains("PartyId", StringComparison.Ordinal), "no PartyId leak");
    }

    private static void NullableMembersRoundTripAsJsonNulls()
    {
        // Documented choice: default JsonSerializerOptions EMIT nulls for
        // nullable members (A.3's example omits them; T3.1 may switch to
        // DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull when
        // reproducing the byte-shape — until then nulls are emitted and must
        // round-trip).
        FeatureEntry decor = new("decor", 2, 2, null, null, null);
        FlagPlacement stash = new("hidden_stash", "chest", 0, 4, 1, null);

        string decorJson = JsonSerializer.Serialize(decor);
        string stashJson = JsonSerializer.Serialize(stash);

        Checks.True(decorJson.Contains("\"level\":null", StringComparison.Ordinal), "null Level emitted as JSON null");
        Checks.True(decorJson.Contains("\"party_id\":null", StringComparison.Ordinal), "null feature PartyId emitted as JSON null");
        Checks.True(stashJson.Contains("\"party_id\":null", StringComparison.Ordinal), "null flag PartyId emitted as JSON null");

        // The small dungeon's feature also exercises a null ItemId.
        Checks.True(
            JsonSerializer.Serialize(SmallDungeon()).Contains("\"item_id\":null", StringComparison.Ordinal),
            "null ItemId emitted as JSON null");

        Checks.Equal(decor, JsonSerializer.Deserialize<FeatureEntry>(decorJson)!, "decor feature round-trip");
        Checks.Equal(stash, JsonSerializer.Deserialize<FlagPlacement>(stashJson)!, "stash flag round-trip");
    }

    private static void EnumsSerializeAsSnakeCaseStrings()
    {
        // The enums carry [JsonConverter] attributes, so DEFAULT options
        // serialize them snake_case with no setup — which matters because
        // STJ's JsonStringEnumConverter ignores [EnumMember] and later typed
        // records (FlagDecl in CampaignModels) must serialize snake_case too.
        Checks.Equal("\"monster_party\"", JsonSerializer.Serialize(FeatureKind.MonsterParty), "FeatureKind.MonsterParty");
        Checks.Equal("\"chest\"", JsonSerializer.Serialize(FeatureKind.Chest), "FeatureKind.Chest");
        Checks.Equal("\"decor\"", JsonSerializer.Serialize(FeatureKind.Decor), "FeatureKind.Decor");
        Checks.Equal("\"chest\"", JsonSerializer.Serialize(FlagPurpose.Chest), "FlagPurpose.Chest");
        Checks.Equal("\"door\"", JsonSerializer.Serialize(FlagPurpose.Door), "FlagPurpose.Door");
        Checks.Equal("\"teleport\"", JsonSerializer.Serialize(FlagPurpose.Teleport), "FlagPurpose.Teleport");
        Checks.Equal("\"monster\"", JsonSerializer.Serialize(FlagPurpose.Monster), "FlagPurpose.Monster");

        // Every member round-trips back from its snake_case string.
        foreach ((string raw, FeatureKind kind) in new[]
        {
            ("\"monster_party\"", FeatureKind.MonsterParty),
            ("\"chest\"", FeatureKind.Chest),
            ("\"decor\"", FeatureKind.Decor),
        })
        {
            Checks.Equal(kind, JsonSerializer.Deserialize<FeatureKind>(raw)!, $"FeatureKind round-trip {raw}");
        }

        foreach ((string raw, FlagPurpose purpose) in new[]
        {
            ("\"chest\"", FlagPurpose.Chest),
            ("\"door\"", FlagPurpose.Door),
            ("\"teleport\"", FlagPurpose.Teleport),
            ("\"monster\"", FlagPurpose.Monster),
        })
        {
            Checks.Equal(purpose, JsonSerializer.Deserialize<FlagPurpose>(raw)!, $"FlagPurpose round-trip {raw}");
        }

        // Unknown values must fail loudly, not silently default.
        bool threw = false;
        try
        {
            JsonSerializer.Deserialize<FlagPurpose>("\"banana\"");
        }
        catch (JsonException)
        {
            threw = true;
        }

        Checks.True(threw, "unknown enum string throws JsonException");
    }
}
