using System.Text.Json.Serialization;

namespace LlmRpg.Core.Models;

// Campaign/save-model records for spec §5.2 (Appendix A.5 save layout) and
// §11.1 (Appendix A.6 quest model): campaign.json, party.json,
// inventory.json, world.json and story/arc.json. JSON names are snake_case
// via [property: JsonPropertyName] attributes on the primary-constructor
// parameters (a bare [JsonPropertyName] on a parameter does not compile —
// CS0592). FlagDecl.Purpose reuses the FlagPurpose enum from
// DungeonModels.cs, whose type-level converter serializes it snake_case
// ("chest", "door", "teleport", "monster") with default
// JsonSerializerOptions — no options setup needed.

/// <summary>
/// Campaign metadata — the root record of <c>campaign.json</c> (spec §5.2,
/// Appendix A.5): name, premise, castle_variant, day, phase, story_step,
/// status, seed, time, theme_pack, language. Constructor defaults mirror a fresh campaign: Day 1,
/// Phase "town", StoryStep 0, Status "active", Time "morning". Seed defaults
/// to 0 as a placeholder — C# requires optional parameters to come last, and
/// the campaign generator always passes the real seed explicitly. Time
/// (design decision D3 — §7's day/time must survive loads; §5.2's meta list
/// doesn't include it) is the LAST optional parameter after Seed, so a
/// campaign.json without a "time" key deserializes to the "morning" default
/// (no migration — no shipped saves, the M1 D2 precedent).
/// </summary>
public record CampaignMeta(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("premise")] string? Premise,
    [property: JsonPropertyName("castle_variant")] string CastleVariant,
    [property: JsonPropertyName("day")] int Day = 1,
    [property: JsonPropertyName("phase")] string Phase = "town",
    [property: JsonPropertyName("story_step")] int StoryStep = 0,
    [property: JsonPropertyName("status")] string Status = "active",
    [property: JsonPropertyName("seed")] long Seed = 0,
    [property: JsonPropertyName("time")] string Time = "morning",
    [property: JsonPropertyName("theme_pack")] string ThemePack = "high_fantasy",
    [property: JsonPropertyName("language")] string Language = "english");

/// <summary>
/// The party roster — <c>party.json</c> (spec §5.2): the FULL persisted
/// <see cref="Character"/> records (design decision D2 — the POC-minimal
/// CharacterRecord is retired) of the active members plus the guild
/// reserves. Each character object carries the D6 raw-state keys only
/// (id/name/race/class_id/level/exp/hp/tp/equipment/resistances/duty/
/// faith); attributes and derived combat parameters are COMPUTED by
/// Progression from class base + growth·(level−1) + race + equipment —
/// never persisted.
/// </summary>
public record PartyFile(
    [property: JsonPropertyName("active")] IReadOnlyList<Character> Active,
    [property: JsonPropertyName("reserves")] IReadOnlyList<Character> Reserves);

/// <summary>
/// The party inventory — <c>inventory.json</c> (spec §5.2): gold, amber
/// shards and item stacks.
/// </summary>
public record InventoryFile(
    [property: JsonPropertyName("gold")] int Gold,
    [property: JsonPropertyName("amber_shards")] int AmberShards,
    [property: JsonPropertyName("items")] IReadOnlyList<InventoryItem> Items);

/// <summary>
/// One item stack in an <see cref="InventoryFile"/> (or a quest reward).
/// </summary>
public record InventoryItem(
    [property: JsonPropertyName("item_id")] string ItemId,
    [property: JsonPropertyName("qty")] int Qty);

/// <summary>
/// A quest — the Appendix A.6 model, embedded whole in <c>story/arc.json</c>
/// and summarized in <c>world.json</c> (spec §11.1). <see cref="Kind"/> is
/// "story" or "side"; <see cref="Status"/> is one of "hidden", "active",
/// "ready_to_turn_in", "completed"; <see cref="Description"/> is required
/// (1–2 sentences); <see cref="Giver"/> is an npc_id (story quests: always
/// the castle Ruler); <see cref="Dungeon"/> the dungeon_id the quest points
/// at; <see cref="Flags"/> the 1–4 campaign flags it flips; <see cref="BossId"/>
/// is null when no boss is involved; <see cref="Visible"/> implements the
/// visibility rule (only quest 1 is visible until its predecessor
/// completes). <see cref="Floors"/> is a POC extension beyond the A.6
/// shape: the per-quest floor count the arc carries, so the dungeon carver
/// (T4.3) can carve each quest's dungeon without re-drawing floors.
/// </summary>
public record Quest(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("giver")] string Giver,
    [property: JsonPropertyName("dungeon")] string Dungeon,
    [property: JsonPropertyName("flags")] IReadOnlyList<FlagDecl> Flags,
    [property: JsonPropertyName("reward")] QuestReward Reward,
    [property: JsonPropertyName("boss_id")] string? BossId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("visible")] bool Visible,
    [property: JsonPropertyName("floors")] int Floors);

/// <summary>
/// A campaign flag a quest flips when completed (spec Appendix A.6,
/// "flags"). <see cref="Purpose"/> reuses the <see cref="FlagPurpose"/>
/// enum, so it serializes as a snake_case string ("chest", "door",
/// "teleport", "monster") via the enum's type-level converter.
/// </summary>
public record FlagDecl(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("purpose")] FlagPurpose Purpose,
    [property: JsonPropertyName("detail")] string Detail,
    [property: JsonPropertyName("encounter")] string? Encounter = null);

/// <summary>
/// The reward granted on quest turn-in (spec Appendix A.6, "reward").
/// </summary>
public record QuestReward(
    [property: JsonPropertyName("gold")] int Gold,
    [property: JsonPropertyName("items")] IReadOnlyList<InventoryItem> Items);

/// <summary>
/// Campaign world state — <c>world.json</c> (spec §5.2): the flipped flags,
/// every quest (with visibility), and the index of carved dungeons.
/// </summary>
public record WorldState(
    [property: JsonPropertyName("flags")] IReadOnlyList<string> Flags,
    [property: JsonPropertyName("quests")] IReadOnlyList<QuestEntry> Quests,
    [property: JsonPropertyName("dungeons")] IReadOnlyList<DungeonIndexEntry> Dungeons,
    [property: JsonPropertyName("current_state")] string CurrentState = "");

/// <summary>
/// A quest's summary row in <see cref="WorldState"/> — the full quest lives
/// in <c>story/arc.json</c>. <see cref="Status"/> is one of "hidden",
/// "active", "ready_to_turn_in", "completed".
/// </summary>
public record QuestEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("visible")] bool Visible,
    [property: JsonPropertyName("dungeon")] string Dungeon,
    [property: JsonPropertyName("state")] string State = "");

/// <summary>
/// One carved dungeon's index row in <see cref="WorldState"/>. JSON note:
/// the theme id serializes as "theme_id" here — unlike <see
/// cref="DungeonFile"/>'s Appendix A.3 shape, which calls it "theme".
/// </summary>
public record DungeonIndexEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("theme_id")] string ThemeId,
    [property: JsonPropertyName("floors")] int Floors,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("status")] string Status);

/// <summary>
/// The full generated story arc — <c>story/arc.json</c> (spec §5.2): every
/// quest of the arc, hidden ones included (quests 2..N start
/// <see cref="Quest.Visible">invisible</see> until unlocked).
/// </summary>
public record StoryArcFile(
    [property: JsonPropertyName("castle_variant")] string CastleVariant,
    [property: JsonPropertyName("quests")] IReadOnlyList<Quest> Quests);
