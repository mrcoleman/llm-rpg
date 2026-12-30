using System.Text.Json.Serialization;
using LlmRpg.Core.Actions;

namespace LlmRpg.Core.Models;

// Pre-generated campaign script (story/script.json): the multi-phase
// generated state machines, NPC personalities, dialogue blocks, side-quest
// state machines, points of interest and epilogue. Runtime gameplay is pure
// lookups/transitions over this data — no model is loaded outside campaign
// creation.

public record ScriptNpc(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("personality")] string Personality);

public record ScriptDialogue(
    [property: JsonPropertyName("npc_id")] string NpcId,
    [property: JsonPropertyName("paragraphs")] IReadOnlyList<string> Paragraphs,
    [property: JsonPropertyName("when_all")] IReadOnlyList<string>? WhenAll = null,
    [property: JsonPropertyName("when_not")] IReadOnlyList<string>? WhenNot = null,
    [property: JsonPropertyName("events")] IReadOnlyList<GameAction>? Events = null);

public record ScriptTransition(
    [property: JsonPropertyName("to")] string To,
    [property: JsonPropertyName("when_all")] IReadOnlyList<string>? WhenAll = null,
    [property: JsonPropertyName("when_not")] IReadOnlyList<string>? WhenNot = null);

public record ScriptState(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("quest_id")] string QuestId,
    [property: JsonPropertyName("transitions")] IReadOnlyList<ScriptTransition> Transitions,
    [property: JsonPropertyName("dialogues")] IReadOnlyList<ScriptDialogue> Dialogues,
    [property: JsonPropertyName("is_ending")] bool IsEnding = false);

public record PoiDef(
    [property: JsonPropertyName("flag")] string Flag,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("paragraphs")] IReadOnlyList<string> Paragraphs,
    [property: JsonPropertyName("encounter")] string? Encounter = null,
    [property: JsonPropertyName("events")] IReadOnlyList<GameAction>? Events = null);

public record SideQuestDungeon(
    [property: JsonPropertyName("ref")] string Ref,
    [property: JsonPropertyName("theme_id")] string ThemeId,
    [property: JsonPropertyName("floors")] int Floors,
    [property: JsonPropertyName("flags")] IReadOnlyList<FlagDecl> Flags,
    [property: JsonPropertyName("dungeon_id")] string? DungeonId = null);

public record SideQuestState(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("objective")] string Objective,
    [property: JsonPropertyName("dungeon_ref")] string? DungeonRef,
    [property: JsonPropertyName("speaker")] string? SpeakerId,
    [property: JsonPropertyName("transitions")] IReadOnlyList<ScriptTransition> Transitions,
    [property: JsonPropertyName("dialogues")] IReadOnlyList<ScriptDialogue> Dialogues,
    [property: JsonPropertyName("complete")] bool CompleteOnDialogue = false,
    [property: JsonPropertyName("next_state")] string? NextStateOnDialogue = null);

public record SideQuestScript(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("giver")] string Giver,
    [property: JsonPropertyName("reward")] QuestReward Reward,
    [property: JsonPropertyName("available_from_state")] string? AvailableFromState,
    [property: JsonPropertyName("initial_state")] string InitialState,
    [property: JsonPropertyName("states")] IReadOnlyList<SideQuestState> States,
    [property: JsonPropertyName("dungeons")] IReadOnlyList<SideQuestDungeon> Dungeons,
    [property: JsonPropertyName("pois")] IReadOnlyList<PoiDef> Pois);

public record CampaignScript(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("outline")] string Outline,
    [property: JsonPropertyName("npcs")] IReadOnlyList<ScriptNpc> Npcs,
    [property: JsonPropertyName("states")] IReadOnlyList<ScriptState> States,
    [property: JsonPropertyName("side_quests")] IReadOnlyList<SideQuestScript> SideQuests,
    [property: JsonPropertyName("epilogue")] string Epilogue)
{
    public const int CurrentVersion = 1;

    public static CampaignScript Empty => new(CurrentVersion, "", [], [], [], "");
}
