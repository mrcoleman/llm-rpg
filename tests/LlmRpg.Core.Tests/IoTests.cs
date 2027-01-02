using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for the DungeonFile JSON serializer (T3.1, spec §12.4 / Appendix
// A.3): byte-identical write → read → write round-trips on GENERATED
// dungeons (the T5.4 acceptance invariant), verbatim parsing of a COMPLETE
// A.3-shaped example JSON (the plan's A.3 excerpt truncates the tiles
// string with "...", so the test embeds a hand-built complete 24×24 tiles
// string instead), unknown-field tolerance on read, and the A.3
// null-OMITTING output style (the WhenWritingNull switch T1.3's finding
// pointed at).

/// <summary>
/// Suite for <see cref="DungeonFileIo"/> (T3.1): the §12.4 map-file
/// serializer — round-trip byte identity, A.3 parsing, unknown-field
/// tolerance, null omission.
/// </summary>
public static class IoTests
{
    public static void Run()
    {
        GeneratedDungeonsRoundTripByteIdentically(); // T5.4 invariant + echoes
        AppendixA3ExampleParsesVerbatim();            // complete A.3 shape
        UnknownFieldsAreTolerated();                  // forward-compatible reads
        NullMembersAreOmittedPerA3Style();            // WhenWritingNull switch
        RosterDungeonsRoundTrip();                    // Phase 1 rosters
    }

    /// <summary>
    /// The T5.4 acceptance invariant over GENERATED dungeons (T2.7): four
    /// fixed-seed requests spanning the three v1 themes (crypt/ember/frost),
    /// floor counts 1–4 and levels 3/12/25/45 — 10 floors, 21 features in
    /// total (deterministic; verified non-vacuous). Per dungeon:
    /// ToJson → FromJson → ToJson again must be BYTE-IDENTICAL; the scalars
    /// must echo; every floor's Index/Width/Height and its Tiles string
    /// must survive (the newlines inside the tiles value are escaped as \n
    /// by System.Text.Json — the round-trip un-escapes them); features
    /// compare element-wise (the records hold scalars only, so record
    /// equality is deep). The generated files carry no flags yet (T3.3's
    /// QuestBinder appends them), so Flags must round-trip empty.
    /// </summary>
    private static void GeneratedDungeonsRoundTripByteIdentically()
    {
        DungeonRequest[] requests =
        [
            new("dg_io_crypt", "crypt", 2, 12, 918273),
            new("dg_io_ember", "ember", 1, 3, 424242, Name: "Cinderfall Gullies"),
            new("dg_io_frost", "frost", 3, 25, 77),
            new("dg_io_crypt_deep", "crypt", 4, 45, 1234567),
        ];

        int totalFeatures = 0;
        foreach (DungeonRequest req in requests)
        {
            DungeonFile original = DungeonGenerator.Generate(req);
            string ctx = req.Id;

            string json = DungeonFileIo.ToJson(original);
            DungeonFile parsed = DungeonFileIo.FromJson(json);
            string jsonAgain = DungeonFileIo.ToJson(parsed);

            // The T5.4 invariant: write → read → write is byte-identical.
            // (Checked with True — the strings are kilobytes each; Equal
            // would dump both on a failure.)
            Checks.True(json == jsonAgain, $"{ctx}: re-serialized JSON is byte-identical");

            // The scalars echo through the round-trip.
            Checks.Equal(original.Id, parsed.Id, $"{ctx}: id");
            Checks.Equal(original.Name, parsed.Name, $"{ctx}: name");
            Checks.Equal(original.ThemeId, parsed.ThemeId, $"{ctx}: theme");
            Checks.Equal(original.Level, parsed.Level, $"{ctx}: level");
            Checks.Equal(original.Seed, parsed.Seed, $"{ctx}: seed");
            Checks.Equal(original.EncounterRate, parsed.EncounterRate, $"{ctx}: encounter_rate");
            Checks.Equal(original.CreatedDay, parsed.CreatedDay, $"{ctx}: created_day");
            Checks.Equal(original.Status, parsed.Status, $"{ctx}: status");

            // Floors + features, element-wise (the newline-joined tiles
            // string survives the JSON \n escape round-trip).
            Checks.Equal(original.Floors.Count, parsed.Floors.Count, $"{ctx}: floor count");
            for (int i = 0; i < original.Floors.Count; i++)
            {
                FloorFile before = original.Floors[i];
                FloorFile after = parsed.Floors[i];
                string floorCtx = $"{ctx}: floor {i}";
                Checks.Equal(before.Index, after.Index, $"{floorCtx}: index");
                Checks.Equal(before.Width, after.Width, $"{floorCtx}: width");
                Checks.Equal(before.Height, after.Height, $"{floorCtx}: height");
                Checks.True(before.Tiles == after.Tiles, $"{floorCtx}: Tiles string (\\n escapes round-trip)");
                Checks.Equal(before.Features.Count, after.Features.Count, $"{floorCtx}: feature count");
                for (int f = 0; f < before.Features.Count; f++)
                {
                    Checks.Equal(before.Features[f], after.Features[f], $"{floorCtx}: feature {f}");
                }

                totalFeatures += before.Features.Count;
            }

            // The generated files carry no flags until T3.3 — empty must
            // round-trip empty.
            Checks.Equal(0, parsed.Flags.Count, $"{ctx}: flags round-trip empty");

            // Output shape: indented (the A.3 style), and the tiles
            // newlines are escaped as \n inside the JSON string value
            // (never raw control characters).
            Checks.True(json.StartsWith("{\n", StringComparison.Ordinal), $"{ctx}: output is indented JSON");
            Checks.True(json.Contains("\\n", StringComparison.Ordinal), $"{ctx}: tiles newlines escaped as \\n");
        }

        // Non-vacuity: the fixed seeds produce features to compare
        // (4 + 1 + 7 + 9 = 21 across the four dungeons).
        Checks.True(totalFeatures > 0, $"generated round-trips cover features (got {totalFeatures})");
    }

    /// <summary>
    /// Verbatim parsing of the Appendix A.3 example (spec §12.4 map file).
    /// The plan's A.3 excerpt TRUNCATES the tiles string with "...", so it
    /// cannot be parsed literally — the test embeds a COMPLETE valid JSON
    /// mirroring A.3 exactly in structure/fields/values instead: the same
    /// id/name/theme/level/seed/encounter_rate/created_day/status; one
    /// floor (index 0, 24×24) with a complete 24-row × 24-char tiles string
    /// (hand-built — see <see cref="HandBuiltTiles"/>); the two A.3
    /// features verbatim (monster_party (5,9) party crypt_skeletons level
    /// 12; chest (19,3) item amber_ruby — the x/y values need not sit on
    /// sensible tiles in the hand-built grid; this test is about PARSING,
    /// not validation); and the A.3 flag verbatim (slain_crypt_warden /
    /// monster / floor 1 / (12,14) / crypt_warden_special).
    /// </summary>
    /// <remarks>
    /// Floor-index interpretation (orchestrator clarification): the A.3
    /// example shows <c>"floor": 1</c> on a single-floor dungeon whose
    /// floor index is 0 — an inconsistency in the example. For the POC,
    /// <see cref="FlagPlacement.Floor"/> is the 0-BASED floor index
    /// (matching <see cref="FloorFile.Index"/>); T3.3's QuestBinder follows
    /// the 0-based convention. The serializer is a faithful pass-through —
    /// the example's <c>"floor": 1</c> parses to <c>Floor = 1</c>,
    /// untouched.
    /// </remarks>
    private static void AppendixA3ExampleParsesVerbatim()
    {
        DungeonFile parsed = DungeonFileIo.FromJson(A3ExampleJson(withUnknownFields: false));

        // The A.3 scalars.
        Checks.Equal("dg_crypt_01", parsed.Id, "A.3: id");
        Checks.Equal("The Forgotten Crypts", parsed.Name, "A.3: name");
        Checks.Equal("crypt", parsed.ThemeId, "A.3: theme");
        Checks.Equal(12, parsed.Level, "A.3: level");
        Checks.Equal(918273L, parsed.Seed, "A.3: seed");
        Checks.Equal(12, parsed.EncounterRate, "A.3: encounter_rate");
        Checks.Equal(1, parsed.CreatedDay, "A.3: created_day");
        Checks.Equal("accessible", parsed.Status, "A.3: status");

        // The single 24×24 floor + its tiles string.
        Checks.Equal(1, parsed.Floors.Count, "A.3: one floor");
        FloorFile floor = parsed.Floors[0];
        Checks.Equal(0, floor.Index, "A.3: floor index");
        Checks.Equal(24, floor.Width, "A.3: floor width");
        Checks.Equal(24, floor.Height, "A.3: floor height");
        string[] rows = floor.Tiles.Split('\n');
        Checks.Equal(24, rows.Length, "A.3: tiles row count");
        Checks.True(rows.All(row => row.Length == 24), "A.3: every tiles row is 24 chars");
        Checks.True(floor.Tiles.Contains('E'), "A.3: tiles carry the entrance char 'E'");

        // The two A.3 features, verbatim.
        Checks.Equal(2, floor.Features.Count, "A.3: feature count");
        FeatureEntry monster = floor.Features[0];
        Checks.Equal("monster_party", monster.Kind, "A.3: feature 0 kind");
        Checks.Equal(5, monster.X, "A.3: feature 0 x");
        Checks.Equal(9, monster.Y, "A.3: feature 0 y");
        Checks.Equal((int?)12, monster.Level, "A.3: feature 0 level");
        Checks.Equal("crypt_skeletons", monster.PartyId, "A.3: feature 0 party_id");
        Checks.True(monster.ItemId is null, "A.3: feature 0 has no item_id");

        FeatureEntry chest = floor.Features[1];
        Checks.Equal("chest", chest.Kind, "A.3: feature 1 kind");
        Checks.Equal(19, chest.X, "A.3: feature 1 x");
        Checks.Equal(3, chest.Y, "A.3: feature 1 y");
        Checks.Equal("amber_ruby", chest.ItemId, "A.3: feature 1 item_id");
        Checks.True(chest.Level is null && chest.PartyId is null, "A.3: feature 1 has no level/party_id");

        // The A.3 flag, verbatim (purpose is the "monster" STRING).
        Checks.Equal(1, parsed.Flags.Count, "A.3: flag count");
        FlagPlacement flag = parsed.Flags[0];
        Checks.Equal("slain_crypt_warden", flag.Name, "A.3: flag name");
        Checks.Equal("monster", flag.Purpose, "A.3: flag purpose");
        Checks.Equal(1, flag.Floor, "A.3: flag floor (the example's 1 parses through — 0-based convention documented above)");
        Checks.Equal(12, flag.X, "A.3: flag x");
        Checks.Equal(14, flag.Y, "A.3: flag y");
        Checks.Equal("crypt_warden_special", flag.PartyId, "A.3: flag party_id");
    }

    /// <summary>
    /// Unknown-field tolerance (the card's "FromJson with an extra unknown
    /// field does not throw"): System.Text.Json's default skips properties
    /// it does not know, so files written by a future format (extra
    /// top-level or per-floor fields) keep parsing. The A.3 example gains
    /// <c>"dialog_version": 3</c> at the top level and
    /// <c>"notes": "unknown floor field"</c> inside the floor object — the
    /// parse must succeed and every known value must survive. (If
    /// FromJson threw, the runner would fail the suite here.)
    /// </summary>
    private static void UnknownFieldsAreTolerated()
    {
        DungeonFile parsed = DungeonFileIo.FromJson(A3ExampleJson(withUnknownFields: true));

        Checks.Equal("dg_crypt_01", parsed.Id, "unknown top-level field: id parses");
        Checks.Equal(12, parsed.Level, "unknown top-level field: level parses");
        Checks.Equal(918273L, parsed.Seed, "unknown top-level field: seed parses");
        Checks.Equal("accessible", parsed.Status, "unknown top-level field: status parses");
        Checks.Equal(1, parsed.Floors.Count, "unknown fields: floor count");
        Checks.Equal(0, parsed.Floors[0].Index, "unknown floor field: floor index parses");
        Checks.Equal(24, parsed.Floors[0].Width, "unknown floor field: floor width parses");
        Checks.Equal(24, parsed.Floors[0].Height, "unknown floor field: floor height parses");
        Checks.Equal(2, parsed.Floors[0].Features.Count, "unknown fields: feature count");
        Checks.Equal("crypt_skeletons", parsed.Floors[0].Features[0].PartyId, "unknown fields: feature party_id parses");
        Checks.Equal(1, parsed.Flags.Count, "unknown fields: flag count");
        Checks.Equal("crypt_warden_special", parsed.Flags[0].PartyId, "unknown fields: flag party_id parses");
    }

    /// <summary>
    /// The A.3 null-OMITTING output style (T1.3's finding: the DEFAULT
    /// System.Text.Json options EMIT nulls — <c>"party_id":null</c> etc. —
    /// while A.3's example omits null keys entirely; the intended switch
    /// for byte-shape fidelity is
    /// <c>JsonIgnoreCondition.WhenWritingNull</c>). A hand-built dungeon
    /// whose decor feature carries null level/party_id/item_id and whose
    /// flag carries a null party_id must serialize with those keys ABSENT —
    /// and nulls in the INPUT still deserialize to null properties (the
    /// switch only affects writing).
    /// </summary>
    private static void NullMembersAreOmittedPerA3Style()
    {
        DungeonFile dungeon = new(
            Id: "dg_io_nulls",
            Name: "Null Omission",
            ThemeId: "crypt",
            Level: 7,
            Seed: 3,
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
                        new FeatureEntry("decor", 2, 1, null, null, null),
                    ]),
            ],
            Flags:
            [
                new FlagPlacement("hidden_stash", "chest", 0, 3, 1, null),
            ]);

        string json = DungeonFileIo.ToJson(dungeon);

        // party_id / item_id appear NOWHERE (every occurrence in this
        // dungeon is null → omitted); "level" appears exactly ONCE — the
        // dungeon's own non-null level (the decor feature's null level is
        // omitted). The count walk is formatter-agnostic (no spacing
        // assumptions on the indented output).
        Checks.True(!json.Contains("\"party_id\"", StringComparison.Ordinal), "null party_id key omitted");
        Checks.True(!json.Contains("\"item_id\"", StringComparison.Ordinal), "null item_id key omitted");
        int levelKeyCount = 0;
        for (int pos = json.IndexOf("\"level\"", StringComparison.Ordinal); pos >= 0;
             pos = json.IndexOf("\"level\"", pos + "\"level\"".Length, StringComparison.Ordinal))
        {
            levelKeyCount++;
        }

        Checks.Equal(1, levelKeyCount, "only the dungeon-level \"level\" key is emitted");

        // The omitted nulls parse back as null properties.
        DungeonFile parsed = DungeonFileIo.FromJson(json);
        FeatureEntry decor = parsed.Floors[0].Features[0];
        Checks.True(decor.Level is null && decor.PartyId is null && decor.ItemId is null,
            "omitted feature nulls parse back as null");
        Checks.True(parsed.Flags[0].PartyId is null, "omitted flag party_id parses back as null");
        Checks.Equal("dg_io_nulls", parsed.Id, "the null-omitted dungeon round-trips");
    }

    /// <summary>Phase 1: a dungeon with a feature roster, a POI placement
    /// roster, an encounter pool and FormatVersion round-trips byte
    /// identically, with roster fields preserved and snake_case keys
    /// emitted.</summary>
    private static void RosterDungeonsRoundTrip()
    {
        PartyRoster tileRoster = new("f0_2_1", "crypt_band0_vermin", 12,
            [new RosterMember("Ratling", false), new RosterMember("Cave Bat", false, ["infernal"])]);
        PartyRoster poiRoster = new("flag:poi_vermin", "boss_skeleton_warlord", 12,
            [new RosterMember("Skeleton Warlord", true)]);
        DungeonFile dungeon = new(
            Id: "dg_io_roster", Name: "Roster IO", ThemeId: "crypt", Level: 12, Seed: 5,
            EncounterRate: 12, CreatedDay: 1, Status: "accessible",
            Floors: [new FloorFile(0, 5, 3, "#####\n#E..#\n#####",
                [new FeatureEntry("monster_party", 2, 1, 12, "crypt_band0_vermin", null, Roster: tileRoster)])],
            Flags: [new FlagPlacement("poi_vermin", "poi", 0, 3, 1, "boss_skeleton_warlord", Roster: poiRoster)],
            EncounterPool: [tileRoster], FormatVersion: 2);

        string json = DungeonFileIo.ToJson(dungeon);
        Checks.True(json.Contains("\"party_roster\"", StringComparison.Ordinal), "roster key emitted");
        Checks.True(json.Contains("\"instance_id\": \"f0_2_1\"", StringComparison.Ordinal), "instance_id emitted");
        Checks.True(json.Contains("\"template_id\"", StringComparison.Ordinal), "template_id emitted");
        Checks.True(json.Contains("\"affix_ids\"", StringComparison.Ordinal), "affix_ids emitted");
        Checks.True(json.Contains("\"encounter_pool\"", StringComparison.Ordinal), "encounter_pool emitted");
        Checks.True(json.Contains("\"format_version\": 2", StringComparison.Ordinal), "format_version emitted");

        DungeonFile parsed = DungeonFileIo.FromJson(json);
        Checks.True(DungeonFileIo.ToJson(parsed) == json, "roster dungeon re-serializes byte-identically");
        Checks.Equal(2, parsed.FormatVersion, "format_version round-trips");
        Checks.Equal(1, parsed.EncounterPool!.Count, "encounter_pool round-trips");
        // Records compare IReadOnlyList members by reference, so roster
        // round-trips are asserted field-wise (plus the byte identity above).
        PartyRoster poolRoster = parsed.EncounterPool[0];
        Checks.Equal(tileRoster.InstanceId, poolRoster.InstanceId, "encounter_pool instance_id round-trips");
        Checks.Equal(tileRoster.TemplateId, poolRoster.TemplateId, "encounter_pool template_id round-trips");
        Checks.Equal(tileRoster.Members.Count, poolRoster.Members.Count, "encounter_pool member count round-trips");
        PartyRoster featureRoster = parsed.Floors[0].Features[0].Roster!;
        Checks.Equal(tileRoster.InstanceId, featureRoster.InstanceId, "feature roster instance_id round-trips");
        Checks.Equal(tileRoster.Members[0].Name, featureRoster.Members[0].Name, "feature roster member round-trips");
        PartyRoster placementRoster = parsed.Flags[0].Roster!;
        Checks.Equal(poiRoster.InstanceId, placementRoster.InstanceId, "placement roster instance_id round-trips");
        Checks.True(placementRoster.Members[0].IsBoss, "placement roster boss flag round-trips");
        Checks.Equal("infernal", parsed.Floors[0].Features[0].Roster!.Members[1].AffixIds![0],
            "member affix_ids round-trip");

        // Legacy files without the new fields still parse (defaults).
        DungeonFile legacy = DungeonFileIo.FromJson(A3ExampleJson(withUnknownFields: false));
        Checks.Equal(1, legacy.FormatVersion, "legacy file defaults FormatVersion to 1");
        Checks.True(legacy.EncounterPool is null, "legacy file has no encounter pool");
        Checks.True(legacy.Floors[0].Features[0].Roster is null, "legacy feature has no roster");
        Checks.True(legacy.Flags[0].Roster is null, "legacy placement has no roster");
    }

    /// <summary>
    /// The A.3 example JSON as a COMPLETE valid document (see
    /// <see cref="AppendixA3ExampleParsesVerbatim"/> for why the plan's
    /// truncated excerpt cannot be used): the hand-built 24×24 tiles string
    /// is embedded with its newlines JSON-escaped (<c>\n</c>), so the
    /// document parses verbatim.
    /// </summary>
    /// <param name="withUnknownFields">
    /// When true, injects the unknown fields a future format might carry —
    /// <c>"dialog_version": 3</c> at the top level and
    /// <c>"notes": "unknown floor field"</c> inside the floor object — for
    /// the tolerance check (<see cref="UnknownFieldsAreTolerated"/>).
    /// </param>
    private static string A3ExampleJson(bool withUnknownFields)
    {
        string tiles = HandBuiltTiles();
        string tilesEscaped = tiles.Replace("\n", "\\n"); // the JSON string escape

        string dialogLine = withUnknownFields ? "  \"dialog_version\": 3,\n" : string.Empty;
        string notesLine = withUnknownFields ? "      \"notes\": \"unknown floor field\",\n" : string.Empty;

        return $$"""
        {
          "id": "dg_crypt_01",
          "name": "The Forgotten Crypts",
          "theme": "crypt",
          "level": 12,
          "seed": 918273,
          "encounter_rate": 12,
          "created_day": 1,
          "status": "accessible",
        {{dialogLine}}  "floors": [
            {
              "index": 0,
              "width": 24,
              "height": 24,
              "tiles": "{{tilesEscaped}}",
        {{notesLine}}      "features": [
                { "kind": "monster_party", "x": 5, "y": 9, "party_id": "crypt_skeletons", "level": 12 },
                { "kind": "chest", "x": 19, "y": 3, "item_id": "amber_ruby" }
              ]
            }
          ],
          "flags": [
            { "name": "slain_crypt_warden", "purpose": "monster", "floor": 1, "x": 12, "y": 14, "party_id": "crypt_warden_special" }
          ]
        }
        """;
    }

    /// <summary>
    /// The hand-built COMPLETE 24×24 tiles string for the A.3 example: a
    /// '#' border ring, '.' interior, and the entrance 'E' at (1,1) (§12.7
    /// chars; rows newline-joined — the A.3 FloorFile.Tiles shape). Kept
    /// simple and valid; the A.3 features' coordinates need not sit on
    /// sensible tiles.
    /// </summary>
    private static string HandBuiltTiles()
    {
        var rows = new List<string>(24) { new string('#', 24) }; // top border
        for (int y = 1; y <= 22; y++)
        {
            char[] row = new char[24];
            Array.Fill(row, '.');
            row[0] = '#';
            row[23] = '#';
            if (y == 1)
            {
                row[1] = 'E'; // the entrance — a plausible interior cell
            }

            rows.Add(new string(row));
        }

        rows.Add(new string('#', 24)); // bottom border
        return string.Join("\n", rows);
    }
}