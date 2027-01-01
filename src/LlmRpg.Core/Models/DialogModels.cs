using System.Text.Json.Serialization;

namespace LlmRpg.Core.Models;

// One dialog file per NPC, holding two stores: the rolling record (last N
// exchanges) and quest-scoped excerpts. The last-5 context-window selection
// is ContextBuilder's job; these records store the trimmed stores. JSON
// names use [property: JsonPropertyName] (bare parameter attribute fails:
// CS0592). Persistence is SaveRepository's atomic WriteDialog/ReadDialog;
// a missing file reads as null.

/// <summary>
/// One dialog turn. <see cref="Who"/> is "player" or an npc_id.
/// <see cref="QuestId"/> is null for unscoped turns (rolling store only).
/// </summary>
public sealed record DialogTurn(
    [property: JsonPropertyName("who")] string Who,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("day")] int Day,
    [property: JsonPropertyName("quest_id")] string? QuestId = null);

/// <summary>
/// Exchanges tagged with one quest, oldest first, trimmed by
/// <see cref="DialogMemory.Append"/>. Excerpts are kept in first-use order.
/// </summary>
public sealed record QuestExcerpt(
    [property: JsonPropertyName("quest_id")] string QuestId,
    [property: JsonPropertyName("turns")] IReadOnlyList<DialogTurn> Turns);

/// <summary>
/// Root record of <c>dialog/&lt;npc_id&gt;.json</c>: rolling record plus
/// per-quest excerpts. <see cref="Version"/> is pinned at
/// <see cref="CurrentVersion"/> for now.
/// </summary>
public sealed record DialogFile(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("npc_id")] string NpcId,
    [property: JsonPropertyName("rolling")] IReadOnlyList<DialogTurn> Rolling,
    [property: JsonPropertyName("quest_excerpts")] IReadOnlyList<QuestExcerpt> QuestExcerpts)
{
    /// <summary>The current save-format version.</summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// A fresh file for an NPC nobody has talked to yet. The file is not
    /// written until after the first successful turn.
    /// </summary>
    public static DialogFile Fresh(string npcId) =>
        new(CurrentVersion, npcId, [], []);
}

/// <summary>
/// Pure dialog-memory operations: each returns a new <see cref="DialogFile"/>;
/// inputs are never mutated. No RNG, clock or IO.
/// </summary>
public static class DialogMemory
{
    /// <summary>
    /// Appends a turn to the rolling record (trimmed to the last
    /// <paramref name="maxRolling"/> turns), and — when the turn has a
    /// QuestId — to that quest's excerpt (find-or-create, trimmed to the
    /// last <paramref name="maxPerQuest"/> turns). Unscoped turns touch
    /// only the rolling record. Caps must be ≥ 1: a ≤ 0 cap would drop
    /// every turn, so invalid caps throw rather than clamp.
    /// </summary>
    public static DialogFile Append(DialogFile file, DialogTurn turn, int maxRolling, int maxPerQuest)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(turn);
        if (maxRolling < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRolling), maxRolling,
                $"maxRolling must be at least 1, got {maxRolling}.");
        }

        if (maxPerQuest < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPerQuest), maxPerQuest,
                $"maxPerQuest must be at least 1, got {maxPerQuest}.");
        }

        List<DialogTurn> rolling = [.. file.Rolling, turn];
        if (rolling.Count > maxRolling)
        {
            rolling = rolling.GetRange(rolling.Count - maxRolling, maxRolling);
        }

        List<QuestExcerpt> excerpts = [.. file.QuestExcerpts];
        if (turn.QuestId is not null)
        {
            int index = excerpts.FindIndex(excerpt => excerpt.QuestId == turn.QuestId);
            if (index < 0)
            {
                excerpts.Add(new QuestExcerpt(turn.QuestId, [turn]));
            }
            else
            {
                List<DialogTurn> questTurns = [.. excerpts[index].Turns, turn];
                if (questTurns.Count > maxPerQuest)
                {
                    questTurns = questTurns.GetRange(questTurns.Count - maxPerQuest, maxPerQuest);
                }

                excerpts[index] = new QuestExcerpt(turn.QuestId, questTurns);
            }
        }

        return new DialogFile(file.Version, file.NpcId, rolling, excerpts);
    }
}
