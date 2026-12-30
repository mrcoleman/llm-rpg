using System.Text.Json.Serialization;

namespace LlmRpg.Core.Models;

// Character model records for spec §8.1 / §8.3 / §14 (Appendix A.7): the
// persisted Character that T2.1 writes into party.json (retiring the POC-
// minimal CharacterRecord). JSON names are snake_case via
// [property: JsonPropertyName] attributes on the primary-constructor
// parameters (a bare [JsonPropertyName] on a parameter does not compile —
// CS0592; same convention as CampaignModels.cs). RAW STATE ONLY (D6): the
// six attributes (STR/VIT/INT/WIS/AGI/LUC), the derived combat parameters
// (ATK/DEF/M.DEF/HIT/EVA/CRT) and max HP/TP are COMPUTED by Progression
// (T1.4) from class base + growth·(level−1) + race + equipment — no stat
// drift on level-up — so the record carries none of them. The model stays
// "dumb": the race/class/duty/faith vocabularies are NOT validated here
// (the T1.4/T1.5 lookups and their tests enforce them). Records are
// immutable — every op (Progression.GrantExp, CharacterRoll.Rename, party
// ops) returns a NEW instance.

/// <summary>
/// The five equipment slots of a <see cref="Character"/> (spec §8.3):
/// weapon, shield, head, armor, accessory. Each slot holds an item id (an
/// <c>ItemCatalog</c> entry) or null when the slot is empty. Ids are NOT
/// validated here — the model stays dumb (vocabulary checks live in
/// Progression T1.4 / the inventory ops T2.3).
/// </summary>
public record CharacterEquipment(
    [property: JsonPropertyName("weapon")] string? Weapon,
    [property: JsonPropertyName("shield")] string? Shield,
    [property: JsonPropertyName("head")] string? Head,
    [property: JsonPropertyName("armor")] string? Armor,
    [property: JsonPropertyName("accessory")] string? Accessory);

/// <summary>
/// The eight resistance axes of a <see cref="Character"/> (spec §8.3):
/// physical (slash/blunt/pierce), elemental (fire/ice/volt) and sacred
/// (holy/dark). Magnitudes are tunable placeholders (D7); the combat engine
/// (T3.2) reads them. Immutable record — ops return new instances.
/// </summary>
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
    /// <summary>
    /// The all-zero resistance vector — fresh characters start with no
    /// resistances (T1.5 rolls use it). Axis order: slash, blunt, pierce,
    /// fire, ice, volt, holy, dark.
    /// </summary>
    public static CharacterResistances None { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);
}

/// <summary>
/// The player-allocated attribute bonus chosen during character creation
/// (six raw attributes, STR/VIT/INT/WIS/AGI/LUC). Persisted on the
/// <see cref="Character"/> and added by <c>Progression.Attributes</c> on top
/// of class base + growth + race + equipment. Null/absent on legacy and
/// rolled characters (treated as all-zero).
/// </summary>
public record CharacterStatBonus(
    [property: JsonPropertyName("str")] int Str,
    [property: JsonPropertyName("vit")] int Vit,
    [property: JsonPropertyName("int")] int Int,
    [property: JsonPropertyName("wis")] int Wis,
    [property: JsonPropertyName("agi")] int Agi,
    [property: JsonPropertyName("luc")] int Luc)
{
    /// <summary>The all-zero allocation (fresh/legacy characters).</summary>
    public static CharacterStatBonus Zero { get; } = new(0, 0, 0, 0, 0, 0);

    /// <summary>The total number of allocated points across all six attributes.</summary>
    [JsonIgnore]
    public int Total => Str + Vit + Int + Wis + Agi + Luc;
}

/// <summary>
/// A persisted player character (spec §8.1/§8.3, Appendix A.7) — raw state
/// ONLY (D6). <see cref="Race"/> is one of "human", "elf", "dwarf",
/// "halfling" (stat modifiers per §8.1); <see cref="ClassId"/> a
/// <c>ClassTree</c> class id (base, branch or elite); <see cref="Level"/>
/// follows the class thresholds (1/10/20) up to the hard cap 100;
/// <see cref="Exp"/> is accumulated XP (the curve lives in Progression,
/// T1.4); <see cref="Hp"/>/<see cref="Tp"/> are the current pool values;
/// <see cref="Equipment"/> the five slots (null slot = empty);
/// <see cref="Resistances"/> the eight axes; <see cref="Duty"/> is one of
/// "lawful", "neutral", "chaotic" and <see cref="Faith"/> one of "holy",
/// "neutral", "dark" — the two alignment axes of §8.1. <see cref="Gender"/>
/// is the chosen character gender (defaults to "unspecified" on legacy and
/// rolled characters); <see cref="Portrait"/> is the chosen character
/// portrait path (relative to the pack assets root; null/empty falls back
/// to the race × class path); <see cref="StatBonus"/> is the creation stat
/// allocation (null on legacy/rolled characters). Attributes and derived
/// combat parameters are NOT persisted: Progression (T1.4) computes them
/// from class base + growth·(level−1) + race + equipment + the optional
/// stat bonus (no stat drift on level-up).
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
