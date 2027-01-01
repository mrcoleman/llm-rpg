using LlmRpg.Core.Models;

namespace LlmRpg.Core.Story;

// Epilogue trigger and completed-status transition. The trigger targets the
// last "story" quest in the arc (side quests are appended after the story
// chain), and is due only when its world entry is "completed". Both helpers
// are defensive: null/empty/missing inputs return false/null and never throw.
// Complete is pure and idempotent, and does not advance story-step progression.

/// <summary>Campaign-completion helpers: the epilogue due predicate and the completed-status meta transition.</summary>
public static class CampaignCompletion
{
    public const string CompletedStatus = "completed";

    public const string StoryKind = "story";

    /// <summary>
    /// Whether the epilogue is due: the last <c>"story"</c> quest in the arc
    /// (skipping trailing side quests) has a world entry matched by id with
    /// status <c>"completed"</c>. Null/empty/missing inputs return false.
    /// </summary>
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

        return false;
    }

    /// <summary>
    /// Returns a copy of <paramref name="meta"/> with status set to
    /// <c>"completed"</c>; all other fields are untouched. Pure and
    /// idempotent; a null meta returns null.
    /// </summary>
    public static CampaignMeta Complete(CampaignMeta meta)
    {
        if (meta is null)
        {
            return null!;
        }

        return meta with { Status = CompletedStatus };
    }
}
