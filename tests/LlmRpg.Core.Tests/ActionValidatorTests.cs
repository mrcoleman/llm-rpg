using System.Text.Json;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for the §13.2 action-protocol records (T1.1 — the RECORD section
// only; the validator's semantic checks are APPENDED here in T1.2). The A.3
// jsonc example (comments stripped) is the fixture: it must deserialize to
// the pinned record shapes — mood enum maps, FlagValue.Bool/Str
// exclusivity, new_dungeon present iff dungeon == "new" — reserialize, and
// re-deserialize to the same values. Malformed documents (missing/unknown
// "type") throw — NB (probed on .NET 10, a deviation the card should know):
// plain JsonSerializer raises NotSupportedException for a MISSING
// discriminator and JsonException for an UNKNOWN discriminator value, so
// T1.2's validator must catch both (or Exception) to reject the action
// gracefully (§13.7).

/// <summary>
/// Suite for the §13.2 action-protocol records (T1.1): the A.3 example
/// round-trips through the polymorphic GameAction hierarchy (mood enum
/// maps, FlagValue.Bool/Str exclusivity, new_dungeon present iff dungeon ==
/// "new"), and malformed documents (missing/unknown "type") throw. The
/// validator's semantic checks are appended here in T1.2.
/// </summary>
public static class ActionValidatorTests
{
    public static void Run()
    {
        A3ExampleRoundTrips();
        MoodEnumMapsToLowercaseStrings();
        FlagValueBoolStrExclusivity();
        NewDungeonBlockParsesWhenDungeonIsNew();
        MalformedDocumentsThrow();

        // ---- T1.2 — the validator (§13.7 steps 1–4, DIALOG mode) ----
        A3ExampleValidatesCleanAgainstSeededCampaign();
        MixedArrayDropsTheBadActionKeepsTheSound();
        MalformedDocumentsDegradeToParseErrors();
        DialogTextRules();
        SetFlagRules();
        AddQuestRules();
        ItemTransferRules();
        CreateDungeonRules();
        CompleteQuestRules();
        CompleteQuestReadyToTurnInValidates();
        MissingRequiredFieldsAreSchemaErrors();
        InputsNeverMutatedAndDeterministic();
    }

    // The §13.2 A.3 example verbatim (jsonc comments stripped) — the
    // fixture. Whitespace is JSON-insignificant.
    private const string A3Example =
        """
        [
          { "type": "display_dialog",
            "text": "Aye, the crypts stir at night — the warden fears cold iron. Take this salve.",
            "mood": "grim" },
          { "type": "set_flag", "flag": "bran_gave_frost_salve", "value": true },
          { "type": "give_item", "item_id": "potion_minor_heal", "qty": 2 },
          { "type": "take_item", "item_id": "sealed_letter", "qty": 1 },
          { "type": "create_dungeon", "theme_id": "crypt", "floors": 2, "name": "The Sunken Catacombs" },
          { "type": "add_quest", "quest": {
              "title": "The Amber Rubies",
              "description": "Recover three amber rubies from the chest in the Forgotten Crypts.",
              "dungeon": "dg_crypt_01",
              "flags": [
                { "name": "rubies_recovered", "purpose": "chest", "detail": "dead-end chest, floor 2" },
                { "name": "slain_crypt_warden", "purpose": "monster", "detail": "special warden, floor 1" }
              ],
              "reward": { "gold": 800, "items": [ { "item_id": "ring_of_vigor", "qty": 1 } ] },
              "boss_id": null
          } },
          { "type": "complete_quest", "quest_id": "q_amber_rubies" }
        ]
        """;

    // A.3's quest block with the dungeon flipped to "new" — the one shape
    // that carries the new_dungeon carve spec ("only when dungeon ==
    // \"new\""). Same values as A.3.
    private const string A3NewDungeonQuest =
        """
        { "type": "add_quest", "quest": {
            "title": "The Amber Rubies",
            "description": "Recover three amber rubies from the chest in the Forgotten Crypts.",
            "dungeon": "new",
            "new_dungeon": { "theme_id": "crypt", "floors": 2 },
            "flags": [
              { "name": "rubies_recovered", "purpose": "chest", "detail": "dead-end chest, floor 2" },
              { "name": "slain_crypt_warden", "purpose": "monster", "detail": "special warden, floor 1" }
            ],
            "reward": { "gold": 800, "items": [ { "item_id": "ring_of_vigor", "qty": 1 } ] },
            "boss_id": null
        } }
        """;

    private static void A3ExampleRoundTrips()
    {
        GameAction[]? actions = JsonSerializer.Deserialize<GameAction[]>(A3Example);
        Checks.NotNull(actions, "the A.3 example deserializes");
        Checks.Equal(7, actions!.Length, "A.3 example action count");

        // 1. display_dialog — text verbatim, mood maps "grim" → Grim.
        DisplayDialogAction? dialog = actions[0] as DisplayDialogAction;
        Checks.NotNull(dialog, "action 0 is display_dialog");
        Checks.Equal(
            "Aye, the crypts stir at night — the warden fears cold iron. Take this salve.",
            dialog!.Text, "dialog Text");
        Checks.Equal(ActionMood.Grim, dialog.Mood, "dialog Mood maps 'grim'");

        // 2. set_flag — the bare true token maps to Bool; Str stays null.
        SetFlagAction? flag = actions[1] as SetFlagAction;
        Checks.NotNull(flag, "action 1 is set_flag");
        Checks.Equal("bran_gave_frost_salve", flag!.Flag, "set_flag Flag");
        Checks.Equal(true, flag.Value.Bool, "set_flag bare 'true' token maps to Bool");
        Checks.True(flag.Value.Str is null, "set_flag Str stays null (exclusivity)");

        // 3. give_item.
        GiveItemAction? give = actions[2] as GiveItemAction;
        Checks.NotNull(give, "action 2 is give_item");
        Checks.Equal("potion_minor_heal", give!.ItemId, "give_item ItemId");
        Checks.Equal(2, give.Qty, "give_item Qty");

        // 4. take_item.
        TakeItemAction? take = actions[3] as TakeItemAction;
        Checks.NotNull(take, "action 3 is take_item");
        Checks.Equal("sealed_letter", take!.ItemId, "take_item ItemId");
        Checks.Equal(1, take.Qty, "take_item Qty");

        // 5. create_dungeon.
        CreateDungeonAction? create = actions[4] as CreateDungeonAction;
        Checks.NotNull(create, "action 4 is create_dungeon");
        Checks.Equal("crypt", create!.ThemeId, "create_dungeon ThemeId");
        Checks.Equal(2, create.Floors, "create_dungeon Floors");
        Checks.Equal("The Sunken Catacombs", create.Name, "create_dungeon Name");

        // 6. add_quest — the whole A.3 quest block.
        AddQuestAction? addQuest = actions[5] as AddQuestAction;
        Checks.NotNull(addQuest, "action 5 is add_quest");
        QuestSpec quest = addQuest!.Quest;
        Checks.Equal("The Amber Rubies", quest.Title, "quest Title");
        Checks.Equal(
            "Recover three amber rubies from the chest in the Forgotten Crypts.",
            quest.Description, "quest Description");
        Checks.Equal("dg_crypt_01", quest.Dungeon, "quest Dungeon (existing id)");
        Checks.True(quest.NewDungeon is null, "quest NewDungeon absent when Dungeon is a known id");
        Checks.Equal(2, quest.Flags.Count, "quest Flags count");
        Checks.Equal("rubies_recovered", quest.Flags[0].Name, "flag 0 Name");
        Checks.Equal(FlagPurpose.Chest, quest.Flags[0].Purpose, "flag 0 Purpose maps 'chest'");
        Checks.Equal("dead-end chest, floor 2", quest.Flags[0].Detail, "flag 0 Detail");
        Checks.Equal("slain_crypt_warden", quest.Flags[1].Name, "flag 1 Name");
        Checks.Equal(FlagPurpose.Monster, quest.Flags[1].Purpose, "flag 1 Purpose maps 'monster'");
        Checks.Equal("special warden, floor 1", quest.Flags[1].Detail, "flag 1 Detail");
        Checks.Equal(800, quest.Reward.Gold, "reward Gold");
        Checks.Equal(1, quest.Reward.Items.Count, "reward Items count");
        Checks.Equal("ring_of_vigor", quest.Reward.Items[0].ItemId, "reward item ItemId");
        Checks.Equal(1, quest.Reward.Items[0].Qty, "reward item Qty");
        Checks.True(quest.BossId is null, "quest BossId null (no boss involved)");

        // 7. complete_quest.
        CompleteQuestAction? complete = actions[6] as CompleteQuestAction;
        Checks.NotNull(complete, "action 6 is complete_quest");
        Checks.Equal("q_amber_rubies", complete!.QuestId, "complete_quest QuestId");

        // Reserialize → re-deserialize equals. QuestSpec holds lists
        // (Flags, Reward.Items), so whole-record equality is not usable
        // for the add_quest row (the CampaignModelsTests note) — compare
        // the re-serialized JSON instead; the scalar-only rows also
        // round-trip by value equality.
        string reserialized = JsonSerializer.Serialize(actions);
        GameAction[]? again = JsonSerializer.Deserialize<GameAction[]>(reserialized);
        Checks.NotNull(again, "re-deserialize yields the action array");
        Checks.Equal(reserialized, JsonSerializer.Serialize(again!), "re-serialize after re-deserialize matches");

        Checks.True(again![0] is DisplayDialogAction dialog2 && dialog == dialog2,
            "display_dialog record equality after round-trip");
        Checks.True(again[1] is SetFlagAction flag2 && flag == flag2,
            "set_flag record equality after round-trip");
        Checks.True(again[2] is GiveItemAction give2 && give == give2,
            "give_item record equality after round-trip");
        Checks.True(again[3] is TakeItemAction take2 && take == take2,
            "take_item record equality after round-trip");
        Checks.True(again[4] is CreateDungeonAction create2 && create == create2,
            "create_dungeon record equality after round-trip");
        Checks.True(again[6] is CompleteQuestAction complete2 && complete == complete2,
            "complete_quest record equality after round-trip");
    }

    private static void MoodEnumMapsToLowercaseStrings()
    {
        // The §13.2 mood enum — all six lowercase wire strings (the
        // orchestrator pins neutral|warm|grim|urgent|amused|fearful).
        foreach ((string raw, ActionMood mood) in new[]
        {
            ("neutral", ActionMood.Neutral),
            ("warm", ActionMood.Warm),
            ("grim", ActionMood.Grim),
            ("urgent", ActionMood.Urgent),
            ("amused", ActionMood.Amused),
            ("fearful", ActionMood.Fearful),
        })
        {
            DisplayDialogAction dialog = new("The crypts stir at night.", mood);
            string json = JsonSerializer.Serialize(dialog);

            Checks.True(json.Contains($"\"mood\":\"{raw}\"", StringComparison.Ordinal),
                $"mood serializes as \"{raw}\"");
            Checks.Equal(mood, JsonSerializer.Deserialize<DisplayDialogAction>(json)!.Mood,
                $"mood maps back from \"{raw}\"");
        }

        // The mood key is optional (A.3): omitted → null, and null
        // serializes back as JSON null.
        DisplayDialogAction moodless = new("The crypts stir at night.");
        string moodlessJson = JsonSerializer.Serialize(moodless);
        Checks.True(moodlessJson.Contains("\"mood\":null", StringComparison.Ordinal),
            "omitted Mood serializes as JSON null");
        Checks.True(JsonSerializer.Deserialize<DisplayDialogAction>(moodlessJson)!.Mood is null,
            "JSON null Mood reads back as null");
    }

    private static void FlagValueBoolStrExclusivity()
    {
        // A.3's set_flag — the bare true token maps to Bool; Str stays null.
        SetFlagAction? boolFlag = JsonSerializer.Deserialize<SetFlagAction>(
            """{ "type": "set_flag", "flag": "bran_gave_frost_salve", "value": true }""");
        Checks.NotNull(boolFlag, "the bare-true set_flag deserializes");
        Checks.Equal(true, boolFlag!.Value.Bool, "bare 'true' maps to Bool");
        Checks.True(boolFlag.Value.Str is null, "Bool form leaves Str null (exclusivity)");

        // A false Bool is a distinct value, still exclusive.
        SetFlagAction falseFlag = new("bran_took_the_salve", new FlagValue(false, null));
        Checks.Equal(falseFlag, JsonSerializer.Deserialize<SetFlagAction>(JsonSerializer.Serialize(falseFlag)),
            "false Bool round-trips (scalar record)");

        // The Chronicler castle_variant (§6.2) — the string token maps to
        // Str; Bool stays null.
        SetFlagAction? variantFlag = JsonSerializer.Deserialize<SetFlagAction>(
            """{ "type": "set_flag", "flag": "castle_variant", "value": "ramparts" }""");
        Checks.NotNull(variantFlag, "the chronicler set_flag deserializes");
        Checks.True(variantFlag!.Value.Bool is null, "string form leaves Bool null (exclusivity)");
        Checks.Equal("ramparts", variantFlag.Value.Str, "bare string maps to Str");

        // Both forms round-trip as bare tokens (never an object).
        string boolJson = JsonSerializer.Serialize(boolFlag);
        Checks.True(boolJson.Contains("\"value\":true", StringComparison.Ordinal),
            "Bool value serializes as a bare true token");
        Checks.Equal(boolFlag, JsonSerializer.Deserialize<SetFlagAction>(boolJson),
            "bool-flag round-trip (scalar record)");

        string variantJson = JsonSerializer.Serialize(variantFlag);
        Checks.True(variantJson.Contains("\"value\":\"ramparts\"", StringComparison.Ordinal),
            "Str value serializes as a bare string token");
        Checks.Equal(variantFlag, JsonSerializer.Deserialize<SetFlagAction>(variantJson),
            "string-flag round-trip (scalar record)");
    }

    private static void NewDungeonBlockParsesWhenDungeonIsNew()
    {
        // A.3's quest block with the dungeon flipped to "new" — the one
        // shape that carries the new_dungeon carve spec ("only when
        // dungeon == \"new\""; the validator enforces the iff in T1.2).
        GameAction? action = JsonSerializer.Deserialize<GameAction>(A3NewDungeonQuest);
        AddQuestAction? addQuest = action as AddQuestAction;
        Checks.NotNull(addQuest, "the new-dungeon fixture is add_quest");

        QuestSpec quest = addQuest!.Quest;
        Checks.Equal("new", quest.Dungeon, "Dungeon == \"new\"");
        Checks.NotNull(quest.NewDungeon, "new_dungeon block present when Dungeon is \"new\"");
        Checks.Equal("crypt", quest.NewDungeon!.ThemeId, "new_dungeon ThemeId");
        Checks.Equal(2, quest.NewDungeon!.Floors, "new_dungeon Floors");

        // The quest spec round-trips with the block intact.
        string json = JsonSerializer.Serialize(quest);
        Checks.True(json.Contains("\"new_dungeon\":{\"theme_id\":\"crypt\",\"floors\":2}", StringComparison.Ordinal),
            "new_dungeon block serializes with snake_case keys");
        QuestSpec? roundTripped = JsonSerializer.Deserialize<QuestSpec>(json);
        Checks.NotNull(roundTripped, "re-deserialize yields the quest spec");
        Checks.Equal(json, JsonSerializer.Serialize(roundTripped!), "QuestSpec re-serialize after round-trip matches");
        Checks.Equal("crypt", roundTripped!.NewDungeon!.ThemeId, "new_dungeon ThemeId after round-trip");
        Checks.Equal(2, roundTripped.NewDungeon!.Floors, "new_dungeon Floors after round-trip");
    }

    private static void MalformedDocumentsThrow()
    {
        // NB (probed on .NET 10 — a deviation the card should know): plain
        // JsonSerializer raises NotSupportedException for a MISSING "type"
        // discriminator, and JsonException for an UNKNOWN discriminator
        // value. T1.2's validator must catch both (or Exception) to reject
        // the action gracefully (§13.7).
        Throws<NotSupportedException>(
            () => JsonSerializer.Deserialize<GameAction[]>("""[ { "text": "no type key here" } ]"""),
            "missing \"type\" discriminator");
        Throws<JsonException>(
            () => JsonSerializer.Deserialize<GameAction[]>("""[ { "type": "launch_missiles" } ]"""),
            "unknown action type");
    }

    /// <summary>
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// (the TownServicesTests pattern — a missing throw or a different type
    /// is recorded as a failure, never crashes the suite run).
    /// </summary>
    private static void Throws<TException>(Action action, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
        }
        catch (TException)
        {
            // Expected — nothing to assert.
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---- T1.2 — the validator (§13.7 steps 1–4, DIALOG mode) ----
    //
    // The validator appends to the record suite: every §13.2 table row gets
    // a happy path (the adapted A.3 example — shape + dialog text verbatim,
    // id literals swapped for the seeded fixture's real ones) and the
    // card's rejection list; malformed documents degrade to ONE "parse"
    // error (ActionIndex -1, empty Actions); the mixed-array rule (D1) keeps
    // the sound actions; inputs are never mutated; the result is
    // deterministic.
    //
    // Fixture pattern: the CampaignFactoryTests one — Guid-named temp root,
    // fixed seed, default stub arc. The ids are DERIVED from the fixture
    // (never hardcoded): quest 0 is the stub's deterministic crypt starter
    // quest (D10 — active; its dungeon the first world index row). The
    // clean ctx flips the target quest's declared flags into World.Flags —
    // the fresh factory world starts with empty flags, and the A.3
    // narrative presupposes the party flipped them (§13.2's complete_quest
    // precondition "all flags set").

    /// <summary>The fixture campaign seed — the same fixed-seed pattern as CampaignFactoryTests.</summary>
    private const long FixtureSeed = 12345;

    /// <summary>
    /// The seeded-campaign fixture (the CampaignFactoryTests pattern): the
    /// campaign's real world/arc/inventory, the target quest's real ids, and
    /// the two world shapes — <see cref="World"/> (the clean ctx's: the
    /// target quest's flags flipped in) and <see cref="PlainWorld"/> (the
    /// factory's world as written — flags empty, the "flags unset"
    /// rejection's ctx).
    /// </summary>
    private sealed record Fixture(
        WorldState World,
        WorldState PlainWorld,
        InventoryFile Inventory,
        StoryArcFile Arc,
        string DungeonId,
        string QuestId,
        string Root);

    /// <summary>
    /// Builds the fixture on a Guid-named temp root (the caller's finally
    /// cleans it) and derives the target ids: quest 0 (D10 — active) and its
    /// dungeon. Asserts the fixture's own preconditions (the quest is
    /// active, it declares flags, the inventory owns gold — the A.3
    /// adaptation's take_item references gold).
    /// </summary>
    private static Fixture NewSeededFixture()
    {
        string root = NewValidatorTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Validator Fixture", "The crypts stir; the Ruler wants proof.", FixtureSeed, repo, null));

            WorldState plainWorld = repo.ReadWorld(summary.Id);
            StoryArcFile arc = repo.ReadArc(summary.Id);
            InventoryFile inventory = repo.ReadInventory(summary.Id);

            // The target: the stub's deterministic quest 0 (D10 — active,
            // visible; the crypt starter theme). Derived, never hardcoded.
            QuestEntry target = plainWorld.Quests[0];
            Checks.Equal("active", target.Status, "fixture: quest 0 is active (D10)");
            Quest targetArcQuest = arc.Quests[0];
            Checks.Equal(target.Id, targetArcQuest.Id, "fixture: the world entry echoes the arc quest");
            Checks.True(targetArcQuest.Flags.Count > 0, "fixture: the target quest declares flags");
            Checks.True(inventory.Gold > 0, "fixture: the inventory owns gold (the take_item adaptation)");

            // The clean ctx's world: the target quest's declared flags
            // flipped in (§13.2's complete_quest precondition).
            WorldState world = new(
                [.. plainWorld.Flags, .. targetArcQuest.Flags.Select(flag => flag.Name)],
                plainWorld.Quests,
                plainWorld.Dungeons);

            return new Fixture(world, plainWorld, inventory, arc, target.Dungeon, target.Id, root);
        }
        catch
        {
            CleanupValidatorTempRoot(root);
            throw;
        }
    }

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — NewSeededFixture creates it).</summary>
    private static string NewValidatorTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-actionvalidator-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupValidatorTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The A.3 example adapted to the fixture's REAL ids — the §13.2 shape
    /// and the dialog text verbatim, the id literals swapped per the
    /// orchestrator's fixture guidance: take_item sealed_letter → gold (the
    /// fixture inventory owns 100 gold; sealed_letter is not an ItemCatalog
    /// id), reward ring_of_vigor → amber_ruby (an ItemCatalog treasure —
    /// thematically the quest's own rubies), the quest dungeon + the
    /// complete_quest id derived from the fixture's world/arc.
    /// </summary>
    private static string AdaptedA3Example(string dungeonId, string questId) => $$"""
        [
          { "type": "display_dialog",
            "text": "Aye, the crypts stir at night — the warden fears cold iron. Take this salve.",
            "mood": "grim" },
          { "type": "set_flag", "flag": "bran_gave_frost_salve", "value": true },
          { "type": "give_item", "item_id": "potion_minor_heal", "qty": 2 },
          { "type": "take_item", "item_id": "gold", "qty": 1 },
          { "type": "create_dungeon", "theme_id": "crypt", "floors": 2, "name": "The Sunken Catacombs" },
          { "type": "add_quest", "quest": {
              "title": "The Amber Rubies",
              "description": "Recover three amber rubies from the chest in the Forgotten Crypts.",
              "dungeon": "{{dungeonId}}",
              "flags": [
                { "name": "rubies_recovered", "purpose": "chest", "detail": "dead-end chest, floor 2" },
                { "name": "slain_crypt_warden", "purpose": "monster", "detail": "special warden, floor 1" }
              ],
              "reward": { "gold": 800, "items": [ { "item_id": "amber_ruby", "qty": 1 } ] },
              "boss_id": null
          } },
          { "type": "complete_quest", "quest_id": "{{questId}}" }
        ]
        """;

    // The A.3 quest skeleton — the AddQuestArray helper's defaults (the
    // rejection/boundary cases vary ONE field at a time against them).
    private const string QuestTitle = "The Amber Rubies";
    private const string QuestDescription = "Recover three amber rubies from the chest in the Forgotten Crypts.";
    private const string QuestFlags =
        """
        [
          { "name": "rubies_recovered", "purpose": "chest", "detail": "dead-end chest, floor 2" },
          { "name": "slain_crypt_warden", "purpose": "monster", "detail": "special warden, floor 1" }
        ]
        """;
    private const string QuestRewardItems = """[ { "item_id": "amber_ruby", "qty": 1 } ]""";
    private const string OneQuestFlag =
        """[ { "name": "rubies_recovered", "purpose": "chest", "detail": "dead-end chest, floor 2" } ]""";
    private const string FourQuestFlags =
        """
        [
          { "name": "rubies_recovered", "purpose": "chest", "detail": "dead-end chest, floor 2" },
          { "name": "slain_crypt_warden", "purpose": "monster", "detail": "special warden, floor 1" },
          { "name": "opened_crypt_vault", "purpose": "door", "detail": "the sealed door" },
          { "name": "kindled_crypt_beacon", "purpose": "teleport", "detail": "the beacon glow" }
        ]
        """;
    private const string FiveQuestFlags =
        """
        [
          { "name": "rubies_recovered", "purpose": "chest", "detail": "dead-end chest, floor 2" },
          { "name": "slain_crypt_warden", "purpose": "monster", "detail": "special warden, floor 1" },
          { "name": "opened_crypt_vault", "purpose": "door", "detail": "the sealed door" },
          { "name": "kindled_crypt_beacon", "purpose": "teleport", "detail": "the beacon glow" },
          { "name": "fifth_crypt_flag", "purpose": "chest", "detail": "one flag over the cap" }
        ]
        """;
    private const string DuplicateQuestFlags =
        """
        [
          { "name": "rubies_recovered", "purpose": "chest", "detail": "dead-end chest, floor 2" },
          { "name": "rubies_recovered", "purpose": "door", "detail": "the same name twice" }
        ]
        """;
    private const string NewCryptDungeon = """{ "theme_id": "crypt", "floors": 2 }""";
    private const string UnknownThemeDungeon = """{ "theme_id": "dungeon", "floors": 2 }""";

    /// <summary>
    /// A one-action add_quest array — the A.3 quest skeleton with the given
    /// overrides (each rejection/boundary case varies ONE field at a time;
    /// the raw fragments swap the flags/reward-items/new_dungeon blocks
    /// whole). <paramref name="bossId"/> null → the A.3's null boss_id.
    /// </summary>
    private static string AddQuestArray(
        string dungeon,
        string title = QuestTitle,
        string description = QuestDescription,
        string flags = QuestFlags,
        int rewardGold = 800,
        string rewardItems = QuestRewardItems,
        string? newDungeon = null,
        string? bossId = null)
    {
        string bossJson = bossId is null ? "null" : $"\"{bossId}\"";
        string newDungeonJson = newDungeon ?? "null";
        return $$"""
        [
          { "type": "add_quest", "quest": {
              "title": "{{title}}",
              "description": "{{description}}",
              "dungeon": "{{dungeon}}",
              "new_dungeon": {{newDungeonJson}},
              "flags": {{flags}},
              "reward": { "gold": {{rewardGold}}, "items": {{rewardItems}} },
              "boss_id": {{bossJson}}
          } }
        ]
        """;
    }

    /// <summary>
    /// <paramref name="count"/> whitespace-separated words ("word1 word2 …")
    /// — the ≤160-words boundary fixture (the tokenizer is whitespace-split,
    /// so the count IS the token count; M8 raised the dialog cap from 40).
    /// </summary>
    private static string Words(int count) =>
        string.Join(' ', Enumerable.Range(1, count).Select(i => $"word{i}"));

    /// <summary>
    /// The card's headline check — the adapted A.3 example validates CLEAN
    /// against the seeded-campaign ctx: Accepted, zero errors, all 7 actions
    /// sound (every §13.2 row's happy path lives here), empty repair prompt.
    /// </summary>
    private static void A3ExampleValidatesCleanAgainstSeededCampaign()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);
            ActionResult result = ActionValidator.Validate(AdaptedA3Example(fixture.DungeonId, fixture.QuestId), ctx);

            Checks.True(result.Accepted, "the adapted A.3 example is Accepted");
            Checks.Equal(0, result.Errors.Count, "the adapted A.3 example has zero errors");
            Checks.Equal(7, result.Actions.Count, "the adapted A.3 example keeps all 7 actions");
            Checks.Equal(string.Empty, result.RepairPrompt, "an Accepted result carries no repair prompt");
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// D1's mixed-array rule: the bad take_item (the fixture inventory owns
    /// no bone_dust) is dropped, the sound display_dialog beside it survives
    /// — Accepted false, one semantic error at the bad action's index, the
    /// repair prompt built from it (§13.7 step 4's exact shape).
    /// </summary>
    private static void MixedArrayDropsTheBadActionKeepsTheSound()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);
            const string mixed =
                """
                [
                  { "type": "display_dialog", "text": "The salve is yours — use it well.", "mood": "warm" },
                  { "type": "take_item", "item_id": "bone_dust", "qty": 1 }
                ]
                """;

            ActionResult result = ActionValidator.Validate(mixed, ctx);

            Checks.True(!result.Accepted, "the mixed array is not Accepted");
            Checks.Equal(1, result.Errors.Count, "the mixed array has exactly one error");
            ActionValidationError error = result.Errors[0];
            Checks.Equal("semantic", error.Code, "the bad take_item is a semantic error");
            Checks.Equal(1, error.ActionIndex, "the error points at action 1 (the bad one)");
            Checks.Equal(1, result.Actions.Count, "the sound display_dialog survives");
            Checks.True(result.Actions[0] is DisplayDialogAction, "the survivor is the display_dialog");
            Checks.Equal(
                $"Your last reply was invalid: {error.Message}. Reply with the JSON array only.",
                result.RepairPrompt,
                "the repair prompt is the §13.7 step-4 wording from the first error");
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// Malformed documents degrade to ONE "parse" error (Accepted false,
    /// empty Actions, ActionIndex -1 — the documented convention) — every
    /// shape .NET 10 raises mid-array (probed): the missing "type"
    /// discriminator (NotSupportedException), the unknown discriminator /
    /// bad enum token / object-form FlagValue / non-array payload / empty
    /// input (JsonException), and the "null" document (a null array result).
    /// </summary>
    private static void MalformedDocumentsDegradeToParseErrors()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);
            string[] malformed =
            [
                """[ { "text": "no type key here" } ]""",
                """[ { "type": "launch_missiles" } ]""",
                """[ { "type": "display_dialog", "text": "hi", "mood": "furious" } ]""",
                """[ { "type": "set_flag", "flag": "x_flag", "value": {"bool": true} } ]""",
                """{ "type": "display_dialog", "text": "hi" }""",
                "",
                "null",
            ];

            foreach (string json in malformed)
            {
                ActionResult result = ActionValidator.Validate(json, ctx);
                string what = $"malformed ({json})";
                Checks.True(!result.Accepted, $"{what}: not Accepted");
                Checks.Equal(1, result.Errors.Count, $"{what}: exactly one parse error");
                Checks.Equal("parse", result.Errors[0].Code, $"{what}: the code is 'parse'");
                Checks.Equal(-1, result.Errors[0].ActionIndex, $"{what}: ActionIndex is -1");
                Checks.Equal(0, result.Actions.Count, $"{what}: no sound actions");
                Checks.True(result.RepairPrompt.StartsWith("Your last reply was invalid: ", StringComparison.Ordinal)
                    && result.RepairPrompt.EndsWith(". Reply with the JSON array only.", StringComparison.Ordinal),
                    $"{what}: the repair prompt keeps the §13.7 step-4 shape");
            }
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// display_dialog (§13.2; M8 story/dialogue depth raised the cap from 40
    /// to 160 words so answers can be 3–6 sentences with personality and
    /// point of view): the ≤160-words boundary (160 accepted, 161 rejected —
    /// the whitespace-split tokenizer), the empty-text rejection, and the
    /// ``` fence rejection ("no markdown").
    /// </summary>
    private static void DialogTextRules()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);

            // The boundary: exactly 160 words is accepted.
            ActionResult atCap = ActionValidator.Validate(
                $$"""[ { "type": "display_dialog", "text": "{{Words(160)}}" } ]""", ctx);
            Checks.True(atCap.Accepted, "a 160-word dialog line is accepted");

            // One word over the cap → schema.
            ActionResult overCap = ActionValidator.Validate(
                $$"""[ { "type": "display_dialog", "text": "{{Words(161)}}" } ]""", ctx);
            Checks.True(!overCap.Accepted, "a 161-word dialog line is rejected");
            Checks.Equal(1, overCap.Errors.Count, "the 161-word line has exactly one error");
            Checks.Equal("schema", overCap.Errors[0].Code, "the word-cap violation is schema");
            Checks.Equal(0, overCap.Errors[0].ActionIndex, "the error points at action 0");
            Checks.True(overCap.Errors[0].Message.Contains("160 words", StringComparison.Ordinal),
                $"the word-cap message names the cap ('{overCap.Errors[0].Message}')");

            // Empty text → schema.
            ActionResult empty = ActionValidator.Validate(
                """[ { "type": "display_dialog", "text": "   " } ]""", ctx);
            Checks.True(!empty.Accepted, "a whitespace-only dialog line is rejected");
            Checks.Equal("schema", empty.Errors[0].Code, "the empty-text violation is schema");

            // The ``` fence → schema (the literal substring absent, §13.2).
            ActionResult fenced = ActionValidator.Validate(
                """[ { "type": "display_dialog", "text": "Use the ```iron key``` carefully." } ]""", ctx);
            Checks.True(!fenced.Accepted, "fenced dialog text is rejected");
            Checks.Equal(1, fenced.Errors.Count, "the fenced line has exactly one error");
            Checks.Equal("schema", fenced.Errors[0].Code, "the fence violation is schema");
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// set_flag (§13.2 / §13.6 — DIALOG mode): the snake_case pattern
    /// (uppercase / dash / leading-underscore / digit-start / space
    /// rejections), the boolean value accepted both ways (the happy path's
    /// true + a false), the string value rejected (Chronicler-only, §13.6),
    /// and the reserved "castle_variant" name rejected outright (§13.7 step
    /// 3 — any value).
    /// </summary>
    private static void SetFlagRules()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);

            // The happy shapes: a false Bool is as valid as the A.3's true.
            ActionResult falseFlag = ActionValidator.Validate(
                """[ { "type": "set_flag", "flag": "bran_took_the_salve", "value": false } ]""", ctx);
            Checks.True(falseFlag.Accepted, "a false boolean flag is accepted");

            // snake_case rejections — each shape the compiled pattern excludes.
            foreach (string badFlag in new[] { "Bad_Flag", "has-dash", "_leading", "1start", "with space" })
            {
                ActionResult result = ActionValidator.Validate(
                    $$"""[ { "type": "set_flag", "flag": "{{badFlag}}", "value": true } ]""", ctx);
                string what = $"set_flag '{badFlag}'";
                Checks.True(!result.Accepted, $"{what}: rejected");
                Checks.Equal(1, result.Errors.Count, $"{what}: exactly one error");
                Checks.Equal("schema", result.Errors[0].Code, $"{what}: schema");
                Checks.True(result.Errors[0].Message.Contains("snake_case", StringComparison.Ordinal),
                    $"{what}: the message names snake_case ('{result.Errors[0].Message}')");
            }

            // The string value — Chronicler-only (§13.6): rejected in dialog
            // mode even for a well-formed free flag.
            ActionResult stringFlag = ActionValidator.Validate(
                """[ { "type": "set_flag", "flag": "some_flag", "value": "ramparts" } ]""", ctx);
            Checks.True(!stringFlag.Accepted, "a string flag value is rejected in dialog mode");
            Checks.Equal("schema", stringFlag.Errors[0].Code, "the string-value violation is schema");
            Checks.True(stringFlag.Errors[0].Message.Contains("Chronicler-mode only", StringComparison.Ordinal),
                $"the string-value message cites the mode ('{stringFlag.Errors[0].Message}')");

            // The reserved name — rejected outright (any value; §13.7 step 3).
            ActionResult variant = ActionValidator.Validate(
                """[ { "type": "set_flag", "flag": "castle_variant", "value": true } ]""", ctx);
            Checks.True(!variant.Accepted, "castle_variant is rejected in dialog mode");
            Checks.Equal(1, variant.Errors.Count, "castle_variant short-circuits the value rules");
            Checks.Equal("semantic", variant.Errors[0].Code, "the reserved-name violation is semantic");
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// add_quest (§13.2 quest row): every card-listed rejection — unknown
    /// dungeon, the new_dungeon iff (missing block, unknown carve theme,
    /// floors 0/5, block present under a known id), empty title, 301-char
    /// description, 5 flags / duplicate names, gold 2001 / -1, unknown
    /// reward item, reward qty 0, unknown boss — plus the accepted
    /// boundaries (1 and 4 flags, gold 0 and 2000, a 300-char description, a
    /// catalog boss). The happy path lives in the adapted A.3 example.
    /// </summary>
    private static void AddQuestRules()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);
            string dungeon = fixture.DungeonId;

            // The rejections — each ONE field varied against the A.3 skeleton.
            AssertAddQuestRejected(AddQuestArray("dg_nowhere_99"), "semantic", "unknown dungeon", ctx);
            AssertAddQuestRejected(AddQuestArray("new"), "schema", "new_dungeon is required", ctx);
            AssertAddQuestRejected(AddQuestArray("new", newDungeon: UnknownThemeDungeon), "semantic", "unknown theme", ctx);
            AssertAddQuestRejected(AddQuestArray("new", newDungeon: """{ "theme_id": "crypt", "floors": 0 }"""), "schema", "floors", ctx);
            AssertAddQuestRejected(AddQuestArray("new", newDungeon: """{ "theme_id": "crypt", "floors": 5 }"""), "schema", "floors", ctx);
            AssertAddQuestRejected(AddQuestArray(dungeon, newDungeon: NewCryptDungeon), "schema", "new_dungeon must be absent", ctx);
            AssertAddQuestRejected(AddQuestArray(dungeon, title: ""), "schema", "title", ctx);
            AssertAddQuestRejected(AddQuestArray(dungeon, description: new string('a', 301)), "schema", "300 characters", ctx);
            AssertAddQuestRejected(AddQuestArray(dungeon, flags: FiveQuestFlags), "schema", "flags", ctx);
            AssertAddQuestRejected(AddQuestArray(dungeon, flags: DuplicateQuestFlags), "semantic", "duplicate flag name", ctx);
            AssertAddQuestRejected(AddQuestArray(dungeon, rewardGold: 2001), "schema", "gold", ctx);
            AssertAddQuestRejected(AddQuestArray(dungeon, rewardGold: -1), "schema", "gold", ctx);
            AssertAddQuestRejected(AddQuestArray(dungeon, rewardItems: """[ { "item_id": "sealed_letter", "qty": 1 } ]"""), "semantic", "unknown item", ctx);
            AssertAddQuestRejected(AddQuestArray(dungeon, rewardItems: """[ { "item_id": "amber_ruby", "qty": 0 } ]"""), "schema", "qty", ctx);
            AssertAddQuestRejected(AddQuestArray(dungeon, bossId: "not_a_boss"), "semantic", "unknown boss", ctx);

            // The accepted boundaries — the bounds themselves, not magic outputs.
            ActionResult minQuest = ActionValidator.Validate(
                AddQuestArray(dungeon, flags: OneQuestFlag, rewardGold: 0, rewardItems: "[]"), ctx);
            Checks.True(minQuest.Accepted, "1 flag / gold 0 / no reward items is accepted");

            ActionResult maxQuest = ActionValidator.Validate(
                AddQuestArray(dungeon, description: new string('a', 300), flags: FourQuestFlags,
                    rewardGold: 2000, rewardItems: "[]", bossId: "skeleton_warlord"), ctx);
            Checks.True(maxQuest.Accepted, "300-char description / 4 flags / gold 2000 / a catalog boss is accepted");
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// Asserts an add_quest array is rejected with exactly one error of the
    /// given code whose message contains <paramref name="phrase"/> (the
    /// error-message style: lowercase fragments that slot into the §13.7
    /// step-4 sentence), at action index 0.
    /// </summary>
    private static void AssertAddQuestRejected(string json, string code, string phrase, ValidationContext ctx)
    {
        ActionResult result = ActionValidator.Validate(json, ctx);
        Checks.True(!result.Accepted, $"add_quest ({phrase}): rejected");
        Checks.Equal(1, result.Errors.Count, $"add_quest ({phrase}): exactly one error");
        Checks.Equal(code, result.Errors[0].Code, $"add_quest ({phrase}): code '{code}'");
        Checks.Equal(0, result.Errors[0].ActionIndex, $"add_quest ({phrase}): action index 0");
        Checks.True(result.Errors[0].Message.Contains(phrase, StringComparison.Ordinal),
            $"add_quest ({phrase}): the message contains '{phrase}' ('{result.Errors[0].Message}')");
    }

    /// <summary>
    /// give_item/take_item (§13.2): the pseudo-id + catalog acceptance
    /// (gold/shards/catalog items, give needs no ownership), the unknown-id
    /// rejection (the A.3's own sealed_letter literal — not an ItemCatalog
    /// id), the qty ≥ 1 bound, and the take_item ownership bound (the
    /// fixture owns 100 gold / 0 shards / no items).
    /// </summary>
    private static void ItemTransferRules()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);

            // The happy shapes — give needs no ownership; take within bounds.
            ActionResult giving = ActionValidator.Validate(
                """
                [
                  { "type": "give_item", "item_id": "gold", "qty": 50 },
                  { "type": "give_item", "item_id": "shards", "qty": 1 },
                  { "type": "give_item", "item_id": "potion_minor_heal", "qty": 2 },
                  { "type": "take_item", "item_id": "gold", "qty": 100 }
                ]
                """, ctx);
            Checks.True(giving.Accepted, "gold/shards/catalog gives + an in-bounds take are accepted");

            // The unknown id — the A.3's own literal, NOT in ItemCatalog.
            ActionResult unknown = ActionValidator.Validate(
                """[ { "type": "take_item", "item_id": "sealed_letter", "qty": 1 } ]""", ctx);
            Checks.True(!unknown.Accepted, "an unknown item id is rejected");
            Checks.Equal("semantic", unknown.Errors[0].Code, "the unknown-id violation is semantic");
            Checks.True(unknown.Errors[0].Message.Contains("unknown item 'sealed_letter'", StringComparison.Ordinal),
                $"the message names the id ('{unknown.Errors[0].Message}')");

            // qty ≥ 1 — schema.
            ActionResult zeroQty = ActionValidator.Validate(
                """[ { "type": "give_item", "item_id": "amber_ruby", "qty": 0 } ]""", ctx);
            Checks.True(!zeroQty.Accepted, "qty 0 is rejected");
            Checks.Equal("schema", zeroQty.Errors[0].Code, "the qty violation is schema");

            // The ownership bound — gold 101 > the 100 owned; shards (0 owned)
            // and an unowned catalog item likewise.
            foreach ((string id, int qty) in new[] { ("gold", 101), ("shards", 1), ("bone_dust", 1) })
            {
                ActionResult take = ActionValidator.Validate(
                    $$"""[ { "type": "take_item", "item_id": "{{id}}", "qty": {{qty}} } ]""", ctx);
                string what = $"take_item {id} x{qty}";
                Checks.True(!take.Accepted, $"{what}: rejected");
                Checks.Equal("semantic", take.Errors[0].Code, $"{what}: semantic");
                Checks.True(take.Errors[0].Message.Contains("exceeds", StringComparison.Ordinal),
                    $"{what}: the message names the bound ('{take.Errors[0].Message}')");
            }
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// create_dungeon (§13.2): the unknown-theme rejection — §13.7 step 4's
    /// own example word ('dungeon') and its exact repair sentence — and the
    /// floors bounds (0/5 rejected; 1/4 accepted). The happy path (crypt,
    /// floors 2) lives in the adapted A.3 example.
    /// </summary>
    private static void CreateDungeonRules()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);

            // §13.7 step 4's example, word for word.
            ActionResult unknownTheme = ActionValidator.Validate(
                """[ { "type": "create_dungeon", "theme_id": "dungeon", "floors": 2 } ]""", ctx);
            Checks.True(!unknownTheme.Accepted, "an unknown theme is rejected");
            Checks.Equal("semantic", unknownTheme.Errors[0].Code, "the unknown-theme violation is semantic");
            Checks.Equal(0, unknownTheme.Errors[0].ActionIndex, "the error points at action 0");
            Checks.Equal(
                "Your last reply was invalid: unknown theme 'dungeon'. Reply with the JSON array only.",
                unknownTheme.RepairPrompt,
                "the repair prompt is §13.7 step 4's example sentence");

            // The floors bounds.
            foreach (int floors in new[] { 0, 5 })
            {
                ActionResult result = ActionValidator.Validate(
                    $$"""[ { "type": "create_dungeon", "theme_id": "crypt", "floors": {{floors}} } ]""", ctx);
                Checks.True(!result.Accepted, $"floors {floors} is rejected");
                Checks.Equal("schema", result.Errors[0].Code, $"floors {floors}: schema");
            }

            // The accepted bounds — 1 and 4 floors.
            foreach (int floors in new[] { 1, 4 })
            {
                ActionResult result = ActionValidator.Validate(
                    $$"""[ { "type": "create_dungeon", "theme_id": "crypt", "floors": {{floors}} } ]""", ctx);
                Checks.True(result.Accepted, $"floors {floors} is accepted");
            }
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// complete_quest (§13.2 preconditions): the non-active rejection (the
    /// fixture's hidden quest — D10), the unknown-id rejection, the "flags
    /// not all set" rejection (the active target against the plain factory
    /// world — flags empty), the Arc-null rejection (the documented choice —
    /// the precondition is unverifiable), and the happy path (the adapted
    /// A.3 example: active + flags flipped in).
    /// </summary>
    private static void CompleteQuestRules()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            // The non-active target: the first quest whose status is not
            // "active" (D10 — quests 2..N start hidden). Derived.
            QuestEntry hidden = fixture.PlainWorld.Quests.First(quest => quest.Status != "active");
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);

            ActionResult wrongStatus = ActionValidator.Validate(
                $$"""[ { "type": "complete_quest", "quest_id": "{{hidden.Id}}" } ]""", ctx);
            Checks.True(!wrongStatus.Accepted, "completing a non-active quest is rejected");
            Checks.Equal("semantic", wrongStatus.Errors[0].Code, "the status violation is semantic");
            Checks.True(wrongStatus.Errors[0].Message.Contains("not active", StringComparison.Ordinal),
                $"the message names the status ('{wrongStatus.Errors[0].Message}')");

            // The unknown id.
            ActionResult unknown = ActionValidator.Validate(
                """[ { "type": "complete_quest", "quest_id": "q_not_a_quest" } ]""", ctx);
            Checks.True(!unknown.Accepted, "an unknown quest id is rejected");
            Checks.Equal("semantic", unknown.Errors[0].Code, "the unknown-id violation is semantic");

            // The active target with the flags NOT flipped (the plain
            // factory world — flags empty) → "flags not all set".
            ValidationContext plainCtx = new(fixture.PlainWorld, fixture.Inventory, fixture.Arc);
            ActionResult unset = ActionValidator.Validate(
                $$"""[ { "type": "complete_quest", "quest_id": "{{fixture.QuestId}}" } ]""", plainCtx);
            Checks.True(!unset.Accepted, "completing with unset flags is rejected");
            Checks.Equal("semantic", unset.Errors[0].Code, "the flag-precondition violation is semantic");
            Checks.True(unset.Errors[0].Message.Contains("unset flags", StringComparison.Ordinal),
                $"the message names the unset flags ('{unset.Errors[0].Message}')");

            // The Arc-null case — the documented rejection (the precondition
            // cannot be verified without the arc).
            ValidationContext noArc = new(fixture.World, fixture.Inventory, Arc: null);
            ActionResult noArcResult = ActionValidator.Validate(
                $$"""[ { "type": "complete_quest", "quest_id": "{{fixture.QuestId}}" } ]""", noArc);
            Checks.True(!noArcResult.Accepted, "complete_quest is rejected without the story arc");
            Checks.Equal("semantic", noArcResult.Errors[0].Code, "the arc-null violation is semantic");
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// complete_quest — the M4 T3.1/F1 reconciliation (<c>ready_to_turn_in</c>):
    /// a visible quest the load-time <see cref="QuestOps.EvaluateQuests"/>
    /// promotion turned <c>ready_to_turn_in</c> with every declared flag fired
    /// validates (mirrors <see cref="QuestOps.TurnIn"/>'s actual precondition
    /// so validator and handler stay in step), and the existing rejects still
    /// reject — completed status, invisible row, active with missing flags,
    /// hidden status, unknown id, null arc. Pins the TurnIn parity directly:
    /// the same promoted world the validator accepts is accepted by TurnIn.
    /// </summary>
    private static void CompleteQuestReadyToTurnInValidates()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext cleanCtx = new(fixture.World, fixture.Inventory, fixture.Arc);

            // The T3.1 lifecycle state: EvaluateQuests promotes the visible
            // active quest whose declared flags all fired to ready_to_turn_in.
            WorldState readyWorld = fixture.World with
            {
                Quests =
                [
                    .. fixture.World.Quests.Select(quest => quest.Id == fixture.QuestId
                        ? quest with { Status = "ready_to_turn_in" }
                        : quest),
                ],
            };
            QuestEntry readyEntry = readyWorld.Quests.First(q => q.Id == fixture.QuestId);
            Checks.Equal("ready_to_turn_in", readyEntry.Status, "fixture: target flipped to ready_to_turn_in");
            Checks.True(readyEntry.Visible, "fixture: ready_to_turn_in target stays visible");

            ValidationContext readyCtx = new(readyWorld, fixture.Inventory, fixture.Arc);
            ActionResult ready = ActionValidator.Validate(
                $$"""[ { "type": "complete_quest", "quest_id": "{{fixture.QuestId}}" } ]""", readyCtx);
            Checks.True(ready.Accepted, "complete_quest validates for a ready_to_turn_in quest with all flags fired");
            Checks.Equal(0, ready.Errors.Count, "ready_to_turn_in: zero errors");
            Checks.Equal(1, ready.Actions.Count, "ready_to_turn_in: the qualified action is sound");
            Checks.Equal(string.Empty, ready.RepairPrompt, "ready_to_turn_in: no repair prompt");
            Checks.True(ready.Actions[0] is CompleteQuestAction complete
                && complete.QuestId == fixture.QuestId, "ready_to_turn_in: the sound action is the complete_quest");

            // Parity with the handler: QuestOps.TurnIn accepts the same
            // promoted world (validator and handler in step again).
            (WorldState turnedIn, _) = QuestOps.TurnIn(fixture.Arc, readyWorld, fixture.Inventory, fixture.QuestId);
            Checks.Equal("completed",
                turnedIn.Quests.First(q => q.Id == fixture.QuestId).Status,
                "handler parity: QuestOps.TurnIn accepts the ready_to_turn_in quest the validator admits");

            // The existing rejects still reject: completed status.
            WorldState completedWorld = fixture.World with
            {
                Quests =
                [
                    .. fixture.World.Quests.Select(quest => quest.Id == fixture.QuestId
                        ? quest with { Status = "completed" }
                        : quest),
                ],
            };
            ActionResult completed = ActionValidator.Validate(
                $$"""[ { "type": "complete_quest", "quest_id": "{{fixture.QuestId}}" } ]""",
                new(completedWorld, fixture.Inventory, fixture.Arc));
            Checks.True(!completed.Accepted, "completing an already completed quest is rejected");
            Checks.Equal("semantic", completed.Errors[0].Code, "completed: semantic");
            Checks.True(completed.Errors[0].Message.Contains("not active or ready to turn in", StringComparison.Ordinal),
                $"completed: the message names the status precondition ('{completed.Errors[0].Message}')");

            // Invisible active rows reject too (mirrors TurnIn's Visible guard).
            WorldState invisibleWorld = fixture.World with
            {
                Quests =
                [
                    .. fixture.World.Quests.Select(quest => quest.Id == fixture.QuestId
                        ? quest with { Visible = false }
                        : quest),
                ],
            };
            ActionResult invisible = ActionValidator.Validate(
                $$"""[ { "type": "complete_quest", "quest_id": "{{fixture.QuestId}}" } ]""",
                new(invisibleWorld, fixture.Inventory, fixture.Arc));
            Checks.True(!invisible.Accepted, "completing an invisible quest is rejected");
            Checks.Equal("semantic", invisible.Errors[0].Code, "invisible: semantic");
            Checks.True(invisible.Errors[0].Message.Contains("not visible", StringComparison.Ordinal),
                $"invisible: the message names visibility ('{invisible.Errors[0].Message}')");

            // The existing rejects unchanged: active + missing flags, hidden
            // status, unknown id, null arc (also for ready_to_turn_in).
            ActionResult unset = ActionValidator.Validate(
                $$"""[ { "type": "complete_quest", "quest_id": "{{fixture.QuestId}}" } ]""",
                new(fixture.PlainWorld, fixture.Inventory, fixture.Arc));
            Checks.True(!unset.Accepted, "active with missing flags is still rejected");
            Checks.True(unset.Errors[0].Message.Contains("unset flags", StringComparison.Ordinal),
                "missing flags: the message names the unset flags");

            QuestEntry hidden = fixture.PlainWorld.Quests.First(quest => quest.Status != "active");
            ActionResult hiddenResult = ActionValidator.Validate(
                $$"""[ { "type": "complete_quest", "quest_id": "{{hidden.Id}}" } ]""", cleanCtx);
            Checks.True(!hiddenResult.Accepted, "a hidden-status quest is still rejected");
            Checks.Equal("semantic", hiddenResult.Errors[0].Code, "hidden: semantic");

            ActionResult unknown = ActionValidator.Validate(
                """[ { "type": "complete_quest", "quest_id": "q_not_a_quest" } ]""", cleanCtx);
            Checks.True(!unknown.Accepted, "an unknown quest id is still rejected");

            ActionResult noArc = ActionValidator.Validate(
                $$"""[ { "type": "complete_quest", "quest_id": "{{fixture.QuestId}}" } ]""",
                new(readyWorld, fixture.Inventory, Arc: null));
            Checks.True(!noArc.Accepted, "a ready_to_turn_in quest is still rejected without the story arc");
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// The §13.7 step-2 required-field layer: missing keys read as null/
    /// defaults at STJ level, and the validator rejects them per-action —
    /// the missing text / item_id / value / quest keys, and the null array
    /// element (the document parses; the element does not).
    /// </summary>
    private static void MissingRequiredFieldsAreSchemaErrors()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);
            string[] missingFields =
            [
                """[ { "type": "display_dialog" } ]""",
                """[ { "type": "give_item", "qty": 1 } ]""",
                """[ { "type": "set_flag", "flag": "some_flag" } ]""",
                """[ { "type": "add_quest" } ]""",
                "[null]",
            ];

            foreach (string json in missingFields)
            {
                ActionResult result = ActionValidator.Validate(json, ctx);
                string what = $"missing field ({json})";
                Checks.True(!result.Accepted, $"{what}: rejected");
                Checks.Equal(1, result.Errors.Count, $"{what}: exactly one error");
                Checks.Equal("schema", result.Errors[0].Code, $"{what}: schema");
                Checks.Equal(0, result.Errors[0].ActionIndex, $"{what}: action index 0");
            }
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }

    /// <summary>
    /// The card's purity + determinism checks: Validate never mutates the
    /// ctx (the records are immutable, but the underlying lists are what a
    /// mutating validator would touch — snapshotted across three inputs:
    /// the clean example, a mixed array, a malformed document), and the same
    /// input always produces the same result (errors are scalar records;
    /// the actions compare by re-serialized JSON — the QuestSpec list
    /// precedent).
    /// </summary>
    private static void InputsNeverMutatedAndDeterministic()
    {
        Fixture fixture = NewSeededFixture();
        try
        {
            ValidationContext ctx = new(fixture.World, fixture.Inventory, fixture.Arc);
            string flagsBefore = string.Join("|", fixture.World.Flags);
            string inventoryBefore = $"{fixture.Inventory.Gold}/{fixture.Inventory.AmberShards}/{fixture.Inventory.Items.Count}";
            string arcBefore = JsonSerializer.Serialize(fixture.Arc);

            (string label, string json)[] inputs =
            [
                ("the adapted A.3 example", AdaptedA3Example(fixture.DungeonId, fixture.QuestId)),
                ("a mixed array", """[ { "type": "display_dialog", "text": "The salve is yours." }, { "type": "take_item", "item_id": "bone_dust", "qty": 1 } ]"""),
                ("a malformed document", """[ { "type": "launch_missiles" } ]"""),
            ];

            foreach ((string label, string json) in inputs)
            {
                ActionResult first = ActionValidator.Validate(json, ctx);
                ActionResult second = ActionValidator.Validate(json, ctx);

                Checks.Equal(first.Accepted, second.Accepted, $"determinism ({label}): Accepted");
                Checks.Equal(first.Errors.Count, second.Errors.Count, $"determinism ({label}): error count");
                for (int i = 0; i < first.Errors.Count; i++)
                {
                    Checks.Equal(first.Errors[i], second.Errors[i], $"determinism ({label}): error {i}");
                }

                Checks.Equal(first.Actions.Count, second.Actions.Count, $"determinism ({label}): action count");
                Checks.Equal(
                    JsonSerializer.Serialize(first.Actions),
                    JsonSerializer.Serialize(second.Actions),
                    $"determinism ({label}): the sound actions re-serialize identically");
                Checks.Equal(first.RepairPrompt, second.RepairPrompt, $"determinism ({label}): repair prompt");
            }

            // Purity — the ctx is untouched by all three runs.
            Checks.Equal(flagsBefore, string.Join("|", fixture.World.Flags), "Validate never mutates World.Flags");
            Checks.Equal(
                inventoryBefore,
                $"{fixture.Inventory.Gold}/{fixture.Inventory.AmberShards}/{fixture.Inventory.Items.Count}",
                "Validate never mutates the inventory");
            Checks.Equal(arcBefore, JsonSerializer.Serialize(fixture.Arc), "Validate never mutates the arc");
        }
        finally
        {
            CleanupValidatorTempRoot(fixture.Root);
        }
    }
}
