using System.Text.Json;
using System.Text.Json.Nodes;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for the persisted character model (T1.3): full JSON round-trip
/// with default System.Text.Json options preserving every field (including
/// null equipment slots and zero resistances), tolerance of unknown extra
/// fields, the all-zero <see cref="CharacterResistances.None"/> helper, an
/// all-slots-populated equipment round-trip, record value equality, and the
/// exact snake_case key set T2.1 asserts in party.json.
/// </summary>
public static class CharacterModelTests
{
    public static void Run()
    {
        FullRoundTripPreservesEveryField();
        UnknownExtraFieldDoesNotThrowAndKeepsKnownFields();
        ResistancesNoneIsAllZero();
        RoundTripWithAllEquipmentSlotsSet();
        IdenticallyConstructedCharactersAreValueEqual();
        SerializedShapeUsesTheExactPartyJsonKeys();
    }

    private static void FullRoundTripPreservesEveryField()
    {
        Character original = new(
            Id: "char_01",
            Name: "Bram",
            Race: "human",
            ClassId: "fighter",
            Level: 4,
            Exp: 1234L,
            Hp: 27,
            Tp: 6,
            Equipment: new CharacterEquipment(null, null, null, null, null),
            Resistances: CharacterResistances.None,
            Duty: "lawful",
            Faith: "holy");

        string json = JsonSerializer.Serialize(original);
        Character? roundTripped = JsonSerializer.Deserialize<Character>(json);

        Checks.NotNull(roundTripped, "deserialize yields a character");

        // Character holds only scalar and nested scalar records (no lists),
        // so whole-record equality works — every field must survive.
        Checks.Equal(original, roundTripped!, "Character round-trip preserves every field");

        // Null equipment slots are emitted as JSON null and read back as
        // null (the slot is empty).
        foreach (string slot in new[] { "weapon", "shield", "head", "armor", "accessory" })
        {
            Checks.True(json.Contains($"\"{slot}\":null", StringComparison.Ordinal),
                $"empty equipment slot \"{slot}\" emitted as JSON null");
        }

        // Zero resistances survive the round-trip (spot-check the axes).
        Checks.Equal(0, roundTripped!.Resistances.Slash, "zero Slash resistance");
        Checks.Equal(0, roundTripped.Resistances.Dark, "zero Dark resistance");

        // A non-zero resistance vector round-trips too (plain signed ints).
        CharacterResistances tuned = new(2, 0, -3, 5, 1, 0, 4, 0);
        Checks.Equal(tuned,
            JsonSerializer.Deserialize<CharacterResistances>(JsonSerializer.Serialize(tuned))!,
            "CharacterResistances round-trip (non-zero axes)");
    }

    private static void UnknownExtraFieldDoesNotThrowAndKeepsKnownFields()
    {
        Character original = new(
            Id: "char_02",
            Name: "Mira",
            Race: "elf",
            ClassId: "runemaster",
            Level: 11,
            Exp: 500L,
            Hp: 18,
            Tp: 22,
            Equipment: new CharacterEquipment("oak_staff", null, null, null, "mana_ring"),
            Resistances: new CharacterResistances(1, 0, 0, 2, 0, 0, 3, 0),
            Duty: "neutral",
            Faith: "dark");

        string json = JsonSerializer.Serialize(original);

        // Inject unknown extra fields (e.g. fields a future save version or
        // a foreign tool might add) — default System.Text.Json options must
        // ignore them, not throw.
        JsonObject obj = (JsonObject)JsonNode.Parse(json)!;
        obj["legacy_stats"] = 12;
        obj["notes"] = "whatever";

        Character? tolerant = JsonSerializer.Deserialize<Character>(obj.ToJsonString());

        Checks.NotNull(tolerant, "deserialize ignores unknown extra fields");
        Checks.Equal(original, tolerant!, "known fields kept despite unknown extras");
    }

    private static void ResistancesNoneIsAllZero()
    {
        CharacterResistances none = CharacterResistances.None;

        Checks.Equal(0, none.Slash, "None.Slash");
        Checks.Equal(0, none.Blunt, "None.Blunt");
        Checks.Equal(0, none.Pierce, "None.Pierce");
        Checks.Equal(0, none.Fire, "None.Fire");
        Checks.Equal(0, none.Ice, "None.Ice");
        Checks.Equal(0, none.Volt, "None.Volt");
        Checks.Equal(0, none.Holy, "None.Holy");
        Checks.Equal(0, none.Dark, "None.Dark");
    }

    private static void RoundTripWithAllEquipmentSlotsSet()
    {
        // Placeholder item ids — the model does NOT validate them against
        // the catalog (dumb model; validation lives in Progression T1.4 /
        // the inventory ops T2.3).
        Character original = new(
            Id: "char_03",
            Name: "Torv",
            Race: "dwarf",
            ClassId: "knight",
            Level: 12,
            Exp: 900L,
            Hp: 30,
            Tp: 8,
            Equipment: new CharacterEquipment(
                Weapon: "iron_hammer",
                Shield: "kite_shield",
                Head: "iron_helm",
                Armor: "chain_mail",
                Accessory: "brass_ring"),
            Resistances: new CharacterResistances(2, 4, 1, 0, 0, 0, 3, 0),
            Duty: "lawful",
            Faith: "holy");

        string json = JsonSerializer.Serialize(original);
        Character? roundTripped = JsonSerializer.Deserialize<Character>(json);

        Checks.NotNull(roundTripped, "deserialize yields the equipped character");
        Checks.Equal(original, roundTripped!, "equipped Character round-trip");

        // Spot-check each slot so a failure points at the field.
        CharacterEquipment equipment = roundTripped!.Equipment;
        Checks.Equal("iron_hammer", equipment.Weapon, "Equipment.Weapon");
        Checks.Equal("kite_shield", equipment.Shield, "Equipment.Shield");
        Checks.Equal("iron_helm", equipment.Head, "Equipment.Head");
        Checks.Equal("chain_mail", equipment.Armor, "Equipment.Armor");
        Checks.Equal("brass_ring", equipment.Accessory, "Equipment.Accessory");
    }

    private static void IdenticallyConstructedCharactersAreValueEqual()
    {
        Character a = new(
            "char_04", "Sela", "halfling", "thief", 10, 300L, 21, 9,
            new CharacterEquipment(null, null, "leather_cap", null, null),
            new CharacterResistances(1, 1, 2, 0, 0, 0, 0, 3),
            "chaotic", "neutral");
        Character b = new(
            "char_04", "Sela", "halfling", "thief", 10, 300L, 21, 9,
            new CharacterEquipment(null, null, "leather_cap", null, null),
            new CharacterResistances(1, 1, 2, 0, 0, 0, 0, 3),
            "chaotic", "neutral");

        // Record semantics: structural equality, including the nested
        // records (no reference identity needed).
        Checks.Equal(a, b, "identically-constructed characters are value-equal");

        // A `with` copy that changes one field is NOT equal, and the
        // original is untouched — records are immutable.
        Character renamed = a with { Name = "Selwyn" };
        Checks.True(!Equals(a, renamed), "a changed field breaks equality");
        Checks.Equal("Sela", a.Name, "the original is unchanged by `with`");

        // JSON round-trip preserves record value equality too.
        Checks.Equal(a, JsonSerializer.Deserialize<Character>(JsonSerializer.Serialize(a))!,
            "JSON round-trip preserves record value equality");
    }

    private static void SerializedShapeUsesTheExactPartyJsonKeys()
    {
        // T2.1 asserts these exact keys in party.json — check the full key
        // set here: 12 top-level + 5 equipment slots + 8 resistance axes.
        Character sample = new(
            "char_01", "Bram", "human", "fighter", 1, 0L, 10, 2,
            new CharacterEquipment(null, null, null, null, null),
            CharacterResistances.None,
            "lawful", "holy");

        string json = JsonSerializer.Serialize(sample);

        string[] topLevelKeys =
        [
            "\"id\"", "\"name\"", "\"race\"", "\"class_id\"", "\"level\"", "\"exp\"",
            "\"hp\"", "\"tp\"", "\"equipment\"", "\"resistances\"", "\"duty\"", "\"faith\"",
            "\"gender\"", "\"portrait\"", "\"stat_bonus\"",
        ];
        foreach (string key in topLevelKeys)
        {
            Checks.True(json.Contains(key, StringComparison.Ordinal), $"top-level key {key}");
        }

        string[] equipmentKeys = ["\"weapon\"", "\"shield\"", "\"head\"", "\"armor\"", "\"accessory\""];
        foreach (string key in equipmentKeys)
        {
            Checks.True(json.Contains(key, StringComparison.Ordinal), $"equipment key {key}");
        }

        string[] resistanceKeys =
        [
            "\"slash\"", "\"blunt\"", "\"pierce\"", "\"fire\"",
            "\"ice\"", "\"volt\"", "\"holy\"", "\"dark\"",
        ];
        foreach (string key in resistanceKeys)
        {
            Checks.True(json.Contains(key, StringComparison.Ordinal), $"resistance key {key}");
        }

        // PascalCase C# member names must not leak into the JSON.
        foreach (string pascal in new[] { "ClassId", "Resistances", "Equipment", "Faith" })
        {
            Checks.True(!json.Contains(pascal, StringComparison.Ordinal), $"no {pascal} leak");
        }
    }
}
