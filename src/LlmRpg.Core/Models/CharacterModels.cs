using System.Text.Json.Serialization;

namespace LlmRpg.Core.Models;

// Raw state only: attributes, derived stats and max HP/TP are computed by
// Progression from class base + growth·(level−1) + race + equipment, so
// they are not persisted. The model is deliberately dumb — vocabularies
// are validated by Progression/CharacterRoll, not here. JSON names use
// [property: JsonPropertyName] (a bare parameter attribute fails: CS0592).

/// <summary>
/// The five equipment slots of a <see cref="Character"/>; null means empty.
/// Ids are not validated here.
/// </summary>
public record CharacterEquipment(
    [property: JsonPropertyName("weapon")] string? Weapon,
    [property: JsonPropertyName("shield")] string? Shield,
    [property: JsonPropertyName("head")] string? Head,
    [property: JsonPropertyName("armor")] string? Armor,
    [property: JsonPropertyName("accessory")] string? Accessory);

/// <summary>The eight resistance axes of a <see cref="Character"/>.</summary>
public record CharacterResistances(
    [property: JsonPropertyName("slash")] int Slash,
    [property: JsonPropertyName("blunt")] int Blunt,
    [property: JsonPropertyName("pierce")] int Pierce,
    [property: JsonPropertyName("fire")] int Fire,
    [property: JsonPropertyName("ice")] int Ice,
    [property: JsonPropertyName("volt")] int Volt,
    [property: JsonPropertyName("holy")] int Holy,
    [property: JsonPropertyName("dark")] int Dark)
{
    /// <summary>The all-zero resistance vector.</summary>
    public static CharacterResistances None { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);
}

/// <summary>
/// Creation-time attribute bonus, added by <c>Progression.Attributes</c> on
/// top of class base + growth + race + equipment. Null means all-zero.
/// </summary>
public record CharacterStatBonus(
    [property: JsonPropertyName("str")] int Str,
    [property: JsonPropertyName("vit")] int Vit,
    [property: JsonPropertyName("int")] int Int,
    [property: JsonPropertyName("wis")] int Wis,
    [property: JsonPropertyName("agi")] int Agi,
    [property: JsonPropertyName("luc")] int Luc)
{
    public static CharacterStatBonus Zero { get; } = new(0, 0, 0, 0, 0, 0);

    [JsonIgnore]
    public int Total => Str + Vit + Int + Wis + Agi + Luc;
}

/// <summary>
/// A persisted player character — raw state only. Race is "human", "elf",
/// "dwarf" or "halfling"; Duty is "lawful", "neutral" or "chaotic"; Faith
/// is "holy", "neutral" or "dark". Gender defaults to "unspecified" and
/// Portrait to null (falling back to the race × class path). Attributes
/// and derived stats are computed by Progression, never persisted.
/// </summary>
public record Character(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("race")] string Race,
    [property: JsonPropertyName("class_id")] string ClassId,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("exp")] long Exp,
    [property: JsonPropertyName("hp")] int Hp,
    [property: JsonPropertyName("tp")] int Tp,
    [property: JsonPropertyName("equipment")] CharacterEquipment Equipment,
    [property: JsonPropertyName("resistances")] CharacterResistances Resistances,
    [property: JsonPropertyName("duty")] string Duty,
    [property: JsonPropertyName("faith")] string Faith,
    [property: JsonPropertyName("gender")] string Gender = "unspecified",
    [property: JsonPropertyName("portrait")] string? Portrait = null,
    [property: JsonPropertyName("stat_bonus")] CharacterStatBonus? StatBonus = null);
