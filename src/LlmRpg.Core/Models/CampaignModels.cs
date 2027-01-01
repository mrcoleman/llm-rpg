using System.Text.Json.Serialization;

namespace LlmRpg.Core.Models;

// JSON names are snake_case via [property: JsonPropertyName] on the
// primary-constructor parameters (a bare attribute on a parameter does not
// compile — CS0592). FlagPurpose's type-level converter serializes it
// snake_case with default JsonSerializerOptions.

/// <summary>
/// Root record of <c>campaign.json</c>. Seed defaults to 0 only because
/// optional parameters must come last; the generator always passes the real
/// seed. Time is last, so files without a "time" key load as "morning".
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
/// Root record of <c>party.json</c>: persisted <see cref="Character"/>
/// records only — attributes and derived stats are computed by Progression,
/// never persisted.
/// </summary>
public record PartyFile(
    [property: JsonPropertyName("active")] IReadOnlyList<Character> Active,
    [property: JsonPropertyName("reserves")] IReadOnlyList<Character> Reserves);

/// <summary>Root record of <c>inventory.json</c>.</summary>
public record InventoryFile(
    [property: JsonPropertyName("gold")] int Gold,
    [property: JsonPropertyName("amber_shards")] int AmberShards,
    [property: JsonPropertyName("items")] IReadOnlyList<InventoryItem> Items);

public record InventoryItem(
    [property: JsonPropertyName("item_id")] string ItemId,
    [property: JsonPropertyName("qty")] int Qty);

/// <summary>
/// A quest, embedded whole in <c>story/arc.json</c> and summarized in
/// <c>world.json</c>. Kind is "story" or "side"; Status is "hidden",
/// "active", "ready_to_turn_in" or "completed". Story quest givers are
/// always the castle Ruler. Only quest 1 is visible until its predecessor
/// completes. <see cref="Floors"/> carries the per-quest floor count so the
/// dungeon carver need not re-draw floors.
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
/// A flag a quest flips on completion. <see cref="Purpose"/> serializes
/// snake_case via <see cref="FlagPurpose"/>'s type-level converter.
/// </summary>
public record FlagDecl(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("purpose")] FlagPurpose Purpose,
    [property: JsonPropertyName("detail")] string Detail,
    [property: JsonPropertyName("encounter")] string? Encounter = null);

public record QuestReward(
    [property: JsonPropertyName("gold")] int Gold,
    [property: JsonPropertyName("items")] IReadOnlyList<InventoryItem> Items);

/// <summary>Root record of <c>world.json</c>: flipped flags, quests and the carved-dungeon index.</summary>
public record WorldState(
    [property: JsonPropertyName("flags")] IReadOnlyList<string> Flags,
    [property: JsonPropertyName("quests")] IReadOnlyList<QuestEntry> Quests,
    [property: JsonPropertyName("dungeons")] IReadOnlyList<DungeonIndexEntry> Dungeons,
    [property: JsonPropertyName("current_state")] string CurrentState = "");

/// <summary>
/// Quest summary row in <see cref="WorldState"/> (full quest is in
/// <c>story/arc.json</c>). Status is "hidden", "active",
/// "ready_to_turn_in" or "completed".
/// </summary>
public record QuestEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("visible")] bool Visible,
    [property: JsonPropertyName("dungeon")] string Dungeon,
    [property: JsonPropertyName("state")] string State = "");

/// <summary>
/// Carved-dungeon index row in <see cref="WorldState"/>. The theme id
/// serializes as "theme_id" here, unlike <see cref="DungeonFile"/>'s "theme".
/// </summary>
public record DungeonIndexEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("theme_id")] string ThemeId,
    [property: JsonPropertyName("floors")] int Floors,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("status")] string Status);

/// <summary>
/// Root record of <c>story/arc.json</c>: every quest, hidden ones included
/// (quests 2..N start invisible until unlocked).
/// </summary>
public record StoryArcFile(
    [property: JsonPropertyName("castle_variant")] string CastleVariant,
    [property: JsonPropertyName("quests")] IReadOnlyList<Quest> Quests);
