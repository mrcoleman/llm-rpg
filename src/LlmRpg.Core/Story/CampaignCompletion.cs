using LlmRpg.Core.Models;

namespace LlmRpg.Core.Story;

// Campaign completion (M6 T1.4, spec A.2 §5.1 / A.4 §6.1 / A.7 §6.4; D12):
// the epilogue trigger predicate and the completed-status meta transition.
//
// The trigger (D12): a campaign's story is a chain of quests ending in the
// final confrontation. Since M4/D9, CampaignFactory appends the posted side
// quests (Kind "side") to the END of arc.Quests after the N story quests, so
// arc.Quests[^1] is a trailing side quest, not the final story quest. The
// predicate therefore targets the LAST quest in arc.Quests whose Kind is
// "story" (the same convention as QuestOps.FindStorySuccessor). The epilogue
// is due iff that final story quest's WORLD entry (the live state, matched by
// id in world.Quests, ordinal) carries Status "completed" (the Ruler's
// turn-in, §11.3 step 4). Completing a middle quest or a trailing side quest
// never triggers; an arc with no story quest, a missing entry, or a non-story
// final entry never triggers. The predicate is a defensive query —
// null/empty/missing inputs return false and it never throws.
//
// Complete is PURE: it returns a COPY with Status = "completed" and leaves
// every other field (Name, Premise, CastleVariant, Day, Phase, StoryStep,
// Seed, Time) untouched. Story-step progression stays with M4 — Complete
// never advances it. The operation is idempotent: completing an already
// completed meta returns an equal meta. A null meta returns null (defensive,
// never throws — matching IsDue's no-throw stance).

/// <summary>
/// Campaign-completion domain helpers (M6 T1.4 — D12): the epilogue due
/// predicate (<see cref="IsDue"/>) and the pure completed-status meta
/// transition (<see cref="Complete"/>).
/// </summary>
public static class CampaignCompletion
{
    /// <summary>
    /// The campaign status written by <see cref="Complete"/> (spec §5.1 /
    /// §6.4): a completed campaign becomes a read-only archive entry.
    /// </summary>
    public const string CompletedStatus = "completed";

    /// <summary>
    /// The quest kind that identifies story-chain quests (shared with
    /// <see cref="QuestOps.FindStorySuccessor"/>); trailing posted side
    /// quests use <c>"side"</c>.
    /// </summary>
    public const string StoryKind = "story";

    /// <summary>
    /// Whether the campaign's epilogue is due (D12): the final STORY quest —
    /// the last quest in the arc whose <see cref="Quest.Kind"/> is
    /// <c>"story"</c>, skipping trailing side quests (Kind <c>"side"</c>,
    /// appended by M4/D9) and null entries — has a world entry matched by id
    /// whose <see cref="QuestEntry.Status"/> is <c>"completed"</c> (ordinal).
    /// A fresh arc, a middle quest completing, a trailing side quest
    /// completing, an arc with no story quest, or a final story quest whose
    /// world entry is missing returns false. Defensive: null world/arc, null
    /// or empty quest lists, a null final story quest or a null entry return
    /// false and never throw.
    /// </summary>
    /// <param name="world">The campaign world state (the live quest entries).</param>
    /// <param name="arc">The campaign story arc (the quest chain).</param>
    /// <returns>true when the final story quest's world entry is <c>completed</c>.</returns>
    public static bool IsDue(WorldState world, StoryArcFile arc)
    {
        if (world is null || arc is null)
        {
            return false;
        }

        IReadOnlyList<Quest>? arcQuests = arc.Quests;
        IReadOnlyList<QuestEntry>? worldQuests = world.Quests;
        if (arcQuests is null || arcQuests.Count == 0
            || worldQuests is null || worldQuests.Count == 0)
        {
            return false;
        }

        // Reverse scan: the final STORY quest, skipping trailing side quests
        // (and any null entries) appended after the story chain.
        Quest? finalQuest = null;
        for (int i = arcQuests.Count - 1; i >= 0; i--)
        {
            Quest? candidate = arcQuests[i];
            if (candidate is not null
                && string.Equals(candidate.Kind, StoryKind, StringComparison.Ordinal))
            {
                finalQuest = candidate;
                break;
            }
        }

        if (finalQuest is null || finalQuest.Id is null)
        {
            return false;
        }

        foreach (QuestEntry entry in worldQuests)
        {
            if (entry is null)
            {
                continue;
            }

            if (string.Equals(entry.Id, finalQuest.Id, StringComparison.Ordinal))
            {
                return string.Equals(entry.Status, CompletedStatus, StringComparison.Ordinal);
            }
        }

        return false; // The final story quest id is missing from the world.
    }

    /// <summary>
    /// Returns a COPY of <paramref name="meta"/> with
    /// <see cref="CampaignMeta.Status"/> set to <see cref="CompletedStatus"/>
    /// (<c>"completed"</c>). PURE: the input is never modified; every other
    /// field (Day, Phase, StoryStep, Seed, Time, Name, Premise,
    /// CastleVariant) is untouched — story-step progression is owned by M4.
    /// IDEMPOTENT: completing an already completed meta returns an equal
    /// meta. A null meta returns null (defensive; never throws).
    /// </summary>
    /// <param name="meta">The campaign metadata to mark completed.</param>
    /// <returns>
    /// A copy with status <c>"completed"</c>, or null when
    /// <paramref name="meta"/> is null.
    /// </returns>
    public static CampaignMeta Complete(CampaignMeta meta)
    {
        if (meta is null)
        {
            return null!; // Defensive no-throw passthrough.
        }

        return meta with { Status = CompletedStatus };
    }
}
