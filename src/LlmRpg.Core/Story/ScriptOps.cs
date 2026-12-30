using System.Text;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Story;

/// <summary>One dialogue selection resolved from the pre-generated script.</summary>
public sealed record DialogueSelection(
    string NpcId,
    IReadOnlyList<string> Paragraphs,
    string? SideQuestId = null,
    string? SideQuestStateId = null,
    bool StartsSideQuest = false,
    bool CompletesSideQuest = false,
    IReadOnlyList<GameAction>? Events = null);

/// <summary>The result of applying a dialogue or advancing state transitions.</summary>
public sealed record ScriptOutcome(
    WorldState World,
    InventoryFile Inventory,
    bool Changed,
    bool CampaignCompleted);

/// <summary>
/// Pure runtime operations over a pre-generated <see cref="CampaignScript"/>:
/// dialogue selection by the explicit current states + flag conditions,
/// automatic state transitions, automatic side-quest offer/completion and
/// reward grants. No IO, no RNG, no model.
/// </summary>
public static class ScriptOps
{
    private const int MaxTransitionSteps = 128;

    public static bool ConditionsMatch(
        IReadOnlyList<string>? whenAll,
        IReadOnlyList<string>? whenNot,
        IReadOnlyCollection<string> flags)
    {
        if (whenAll is not null && whenAll.Any(f => !flags.Contains(f)))
        {
            return false;
        }

        if (whenNot is not null && whenNot.Any(flags.Contains))
        {
            return false;
        }

        return true;
    }

    public static ScriptState? CurrentMainState(CampaignScript script, WorldState world)
    {
        if (script.States.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(world.CurrentState))
        {
            return script.States.FirstOrDefault(s => s.Id == world.CurrentState) ?? script.States[0];
        }

        return script.States[0];
    }

    public static SideQuestScript? SideQuestById(CampaignScript script, string id) =>
        script.SideQuests.FirstOrDefault(q => q.Id == id);

    public static SideQuestState? SideQuestStateById(SideQuestScript quest, string stateId) =>
        quest.States.FirstOrDefault(s => s.Id == stateId);

    public static PoiDef? PoiByFlag(CampaignScript script, string flag)
    {
        foreach (SideQuestScript quest in script.SideQuests)
        {
            PoiDef? poi = quest.Pois?.FirstOrDefault(p => p.Flag == flag);
            if (poi is not null)
            {
                return poi;
            }
        }

        return null;
    }

    public static string? ResolveDungeonId(SideQuestScript quest, string? dungeonRef)
    {
        if (string.IsNullOrEmpty(dungeonRef))
        {
            return null;
        }

        return quest.Dungeons.FirstOrDefault(d => d.Ref == dungeonRef)?.DungeonId;
    }

    /// <summary>Selects the dialogue block to display for an NPC in the current state.</summary>
    public static DialogueSelection? SelectDialogue(CampaignScript script, WorldState world, string npcId)
    {
        int mainIndex = -1;
        ScriptState? main = CurrentMainState(script, world);
        if (main is not null)
        {
            mainIndex = script.States.ToList().FindIndex(s => s.Id == main.Id);
        }

        // Side quests override the main-state line for their speaker.
        foreach (SideQuestScript side in script.SideQuests)
        {
            QuestEntry? entry = world.Quests.FirstOrDefault(q => q.Id == side.Id);
            if (entry is null || entry.Status == "completed")
            {
                continue;
            }

            bool hiddenOffer = !entry.Visible || entry.Status == "hidden";
            if (hiddenOffer)
            {
                if (!string.IsNullOrEmpty(side.AvailableFromState) && mainIndex >= 0)
                {
                    int availableIndex = script.States.ToList().FindIndex(s => s.Id == side.AvailableFromState);
                    if (availableIndex > mainIndex)
                    {
                        continue;
                    }
                }
            }

            string stateId = string.IsNullOrEmpty(entry.State) ? side.InitialState : entry.State;
            SideQuestState? state = SideQuestStateById(side, stateId);
            if (state is null)
            {
                continue;
            }

            if (hiddenOffer && state.Id != side.InitialState)
            {
                continue;
            }

            foreach (ScriptDialogue dialogue in state.Dialogues ?? [])
            {
                if (dialogue.NpcId != npcId
                    || !ConditionsMatch(dialogue.WhenAll, dialogue.WhenNot, world.Flags))
                {
                    continue;
                }

                return new DialogueSelection(
                    npcId,
                    dialogue.Paragraphs,
                    side.Id,
                    state.Id,
                    StartsSideQuest: hiddenOffer,
                    CompletesSideQuest: state.CompleteOnDialogue && !hiddenOffer,
                    Events: dialogue.Events);
            }
        }

        if (main is not null)
        {
            foreach (ScriptDialogue dialogue in main.Dialogues ?? [])
            {
                if (dialogue.NpcId == npcId
                    && ConditionsMatch(dialogue.WhenAll, dialogue.WhenNot, world.Flags))
                {
                    return new DialogueSelection(npcId, dialogue.Paragraphs, Events: dialogue.Events);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Applies a shown dialogue's system events (set_flag / give_item /
    /// take_item), side-quest start/completion, then advances state-machine
    /// transitions.
    /// </summary>
    public static ScriptOutcome ApplyDialogue(
        CampaignScript script,
        StoryArcFile arc,
        WorldState world,
        InventoryFile inventory,
        DialogueSelection selection)
    {
        bool changed = false;
        if (selection.Events is { Count: > 0 } events)
        {
            ExecutionOutcome executed = ActionExecutor.Execute(events, world, inventory);
            world = executed.World;
            inventory = executed.Inventory;
            changed = executed.Applied.Count > 0;
        }

        var entries = world.Quests.ToList();

        if (selection.SideQuestId is { } sideId)
        {
            SideQuestScript? side = SideQuestById(script, sideId);
            int idx = entries.FindIndex(q => q.Id == sideId);
            if (side is not null && idx >= 0)
            {
                QuestEntry entry = entries[idx];
                if (selection.StartsSideQuest && entry.Status == "hidden")
                {
                    // Start the quest and move from the offer state to the
                    // first active state (the state after InitialState).
                    int initialIndex = side.States.ToList().FindIndex(s => s.Id == side.InitialState);
                    SideQuestState? next = initialIndex >= 0 && initialIndex + 1 < side.States.Count
                        ? side.States[initialIndex + 1]
                        : SideQuestStateById(side, selection.SideQuestStateId ?? "");
                    string? dungeonId = ResolveDungeonId(side, next?.DungeonRef)
                        ?? entry.Dungeon;
                    entries[idx] = entry with
                    {
                        Status = "active",
                        Visible = true,
                        State = next?.Id ?? side.InitialState,
                        Dungeon = dungeonId ?? "",
                    };
                    // Option-C unlock: the started quest's first stage
                    // references its dungeon — flip the carved "locked" index
                    // entry to "accessible". The Quests update composes at
                    // the exits below (`world with { Quests = entries }`
                    // preserves this Dungeons flip).
                    world = UnlockDungeon(world, dungeonId);
                    changed = true;
                }
                else if (entry.Status == "active" && selection.SideQuestStateId is { } shownStateId)
                {
                    SideQuestState? shownState = SideQuestStateById(side, shownStateId);
                    if (shownState?.NextStateOnDialogue is { Length: > 0 } nextStateId
                        && SideQuestStateById(side, nextStateId) is { } nextState)
                    {
                        string? nextDungeon = ResolveDungeonId(side, nextState.DungeonRef) ?? entry.Dungeon;
                        entries[idx] = entry with { State = nextState.Id, Dungeon = nextDungeon ?? "" };
                        // Option-C unlock: the next stage references its
                        // dungeon — flip the index entry (never re-locks:
                        // prior stages stay re-enterable, §12.5 resume
                        // spirit). Composes with the Quests updates at the
                        // exits below.
                        world = UnlockDungeon(world, nextDungeon);
                        changed = true;
                    }
                }
                if (entry.Status != "completed" && selection.CompletesSideQuest && !selection.StartsSideQuest)
                {
                    // No dungeon flip here: completion sets no new dungeon
                    // reference — the final stage's dungeon was already
                    // unlocked when it was reached (the start/advance flips
                    // above). A quest that completes without ANY state ever
                    // referencing a dungeon keeps its dungeons locked (the
                    // generator's repair guarantees an objective state bound
                    // to a dungeon, so this is unreachable for generated
                    // scripts — see UnlockDungeon).
                    var inv = InventoryOps.ApplyRewards(
                        inventory, side.Reward?.Gold ?? 0, 0, side.Reward?.Items ?? []);
                    entries[idx] = entries[idx] with { Status = "completed", Visible = true };
                    world = world with { Quests = entries };
                    return Advance(script, arc, world, inv, changed: true);
                }
            }
        }

        if (changed)
        {
            world = world with { Quests = entries };
        }

        return Advance(script, arc, world, inventory, changed);
    }

    /// <summary>
    /// Applies a scene/dialogue's system events (used for POI scenes) and then
    /// advances state-machine transitions.
    /// </summary>
    public static ScriptOutcome ApplyEvents(
        CampaignScript script,
        StoryArcFile arc,
        WorldState world,
        InventoryFile inventory,
        IReadOnlyList<GameAction>? events)
    {
        if (events is null || events.Count == 0)
        {
            return new ScriptOutcome(world, inventory, false, false);
        }

        ExecutionOutcome executed = ActionExecutor.Execute(events, world, inventory);
        return Advance(script, arc, executed.World, executed.Inventory, changed: executed.Applied.Count > 0);
    }

    /// <summary>
    /// Advances explicit state machines while any transition's flag
    /// conditions match. Story state changes automatically complete the prior
    /// story quest (granting its reward) and activate the new state's story
    /// quest. Side quest changes update their current dungeon reference.
    /// </summary>
    public static ScriptOutcome Advance(
        CampaignScript script,
        StoryArcFile arc,
        WorldState world,
        InventoryFile inventory,
        bool changed = false,
        bool completedBefore = false)
    {
        bool campaignCompleted = completedBefore;

        for (int step = 0; step < MaxTransitionSteps; step++)
        {
            bool stepped = false;

            // Main story state machine.
            ScriptState? main = CurrentMainState(script, world);
            if (main is not null)
            {
                ScriptTransition? transition = (main.Transitions ?? [])
                    .FirstOrDefault(t => ConditionsMatch(t.WhenAll, t.WhenNot, world.Flags));
                if (transition is not null)
                {
                    ScriptState? next = script.States.FirstOrDefault(s => s.Id == transition.To);
                    if (next is not null)
                    {
                        (world, inventory) = TransitionStoryQuest(arc, world, inventory, main, next);
                        world = world with { CurrentState = next.Id };
                        if (next.IsEnding)
                        {
                            campaignCompleted = true;
                        }

                        changed = true;
                        stepped = true;
                        continue;
                    }
                }
            }

            // Side quest state machines (active quests).
            var entries = world.Quests.ToList();
            foreach (SideQuestScript side in script.SideQuests)
            {
                int idx = entries.FindIndex(q => q.Id == side.Id);
                if (idx < 0)
                {
                    continue;
                }

                QuestEntry entry = entries[idx];
                if (entry.Status != "active")
                {
                    continue;
                }

                string stateId = string.IsNullOrEmpty(entry.State) ? side.InitialState : entry.State;
                SideQuestState? state = SideQuestStateById(side, stateId);
                if (state is null)
                {
                    continue;
                }

                ScriptTransition? transition = (state.Transitions ?? [])
                    .FirstOrDefault(t => ConditionsMatch(t.WhenAll, t.WhenNot, world.Flags));
                if (transition is null)
                {
                    continue;
                }

                SideQuestState? next = SideQuestStateById(side, transition.To);
                if (next is null)
                {
                    continue;
                }

                string? nextDungeon = ResolveDungeonId(side, next.DungeonRef) ?? entry.Dungeon;
                entries[idx] = entry with { State = next.Id, Dungeon = nextDungeon ?? "" };
                world = world with { Quests = entries };
                // Option-C unlock: the reached stage's dungeon flips from the
                // carved "locked" to "accessible" — composed with the Quests
                // update above so both land on the returned world (never
                // re-locks: prior stages stay re-enterable).
                world = UnlockDungeon(world, nextDungeon);
                changed = true;
                stepped = true;
                break;
            }

            if (!stepped)
            {
                break;
            }
        }

        return new ScriptOutcome(world, inventory, changed, campaignCompleted);
    }

    private static (WorldState World, InventoryFile Inventory) TransitionStoryQuest(
        StoryArcFile arc,
        WorldState world,
        InventoryFile inventory,
        ScriptState from,
        ScriptState to)
    {
        var entries = world.Quests.ToList();
        string oldId = from.QuestId ?? "";
        string newId = to.QuestId ?? "";

        if (!string.IsNullOrEmpty(oldId) && oldId != newId)
        {
            int oldIdx = entries.FindIndex(q => q.Id == oldId);
            if (oldIdx >= 0 && entries[oldIdx].Status != "completed")
            {
                entries[oldIdx] = entries[oldIdx] with { Status = "completed", Visible = true };
                Quest? quest = arc.Quests.FirstOrDefault(q => q.Id == oldId);
                if (quest is not null)
                {
                    inventory = InventoryOps.ApplyRewards(
                        inventory, quest.Reward.Gold, 0, quest.Reward.Items);
                }
            }
        }

        if (!string.IsNullOrEmpty(newId) && newId != oldId)
        {
            int newIdx = entries.FindIndex(q => q.Id == newId);
            if (newIdx >= 0 && entries[newIdx].Status != "completed")
            {
                entries[newIdx] = entries[newIdx] with { Status = "active", Visible = true };
            }
        }

        world = world with { Quests = entries };
        return (world, inventory);
    }

    /// <summary>
    /// Flips a dungeon index entry to <c>"accessible"</c> (the Option-C
    /// unlock: side-quest dungeons are carved with the index status
    /// <c>"locked"</c> and unlock when the quest's state machine reaches the
    /// stage that references them — <see cref="CampaignFactory"/> seeds the
    /// quest entry with an empty <c>Dungeon</c> reference, so the lock cannot
    /// ride the quest entries). No-op for null/unknown/already-accessible
    /// ids. NEVER re-locks (prior stages stay re-enterable — the §12.5
    /// resume spirit). Known edge: a side quest that completes without any
    /// state ever referencing a dungeon keeps its dungeons locked — the
    /// generator's repair guarantees an objective state bound to a dungeon,
    /// so this is unreachable for generated scripts.
    /// </summary>
    /// <param name="world">The campaign world state (the dungeon index).</param>
    /// <param name="dungeonId">The dungeon id the state machine just reached; null/empty → no-op.</param>
    /// <returns>The world with the entry flipped, or <paramref name="world"/> unchanged.</returns>
    private static WorldState UnlockDungeon(WorldState world, string? dungeonId)
    {
        if (string.IsNullOrEmpty(dungeonId))
        {
            return world;
        }

        var dungeons = world.Dungeons.ToList();
        int idx = dungeons.FindIndex(d => d.Id == dungeonId);
        if (idx < 0 || dungeons[idx].Status == "accessible")
        {
            return world;
        }

        dungeons[idx] = dungeons[idx] with { Status = "accessible" };
        return world with { Dungeons = dungeons };
    }

    /// <summary>True when the current main state is an ending state.</summary>
    public static bool IsCampaignComplete(CampaignScript script, WorldState world)
    {
        ScriptState? state = CurrentMainState(script, world);
        return state?.IsEnding == true;
    }

    /// <summary>Builds the pre-generated epilogue with runtime placeholders filled.</summary>
    public static string EpilogueText(CampaignScript script, CampaignMeta meta)
    {
        string text = string.IsNullOrWhiteSpace(script.Epilogue)
            ? LlmRpg.Core.Themes.ThemePackRegistry.Current.Story.EpilogueFallback
            : script.Epilogue;
        return text.Replace("{day}", meta.Day.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Resolves the active state for a side quest entry.</summary>
    public static SideQuestState? CurrentSideQuestState(CampaignScript script, QuestEntry entry)
    {
        SideQuestScript? side = SideQuestById(script, entry.Id);
        if (side is null)
        {
            return null;
        }

        return SideQuestStateById(side, string.IsNullOrEmpty(entry.State) ? side.InitialState : entry.State);
    }
}
