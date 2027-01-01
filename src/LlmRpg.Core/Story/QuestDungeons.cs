using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Story;

// Pure dungeon resolution for quests: no file IO, inputs never mutated, caller persists results.
// Ids are dg_{theme}_{NN} (max existing NN for the theme across world index + arc quest ids, +1).
// Carve seed: Mix(campaignSeed, 3000 + dungeonCountBefore); bind seed: Mix(campaignSeed, 4000 + n).
// Inline creation passes the bare theme id as quest.Dungeon; caller sets quest.Dungeon = result.DungeonId before QuestOps.AddQuest.

/// <summary>Result of dungeon creation: the file, index entry to append, and assigned id. Caller persists/appends.</summary>
/// <param name="Bound">Dungeon file — bound on <see cref="CreateForQuest"/>, unbound on <see cref="CreateStandalone"/>.</param>
/// <param name="NewIndexEntry">Index entry for world.json's dungeon index (non-null).</param>
/// <param name="DungeonId">Assigned id (<c>dg_{theme}_{NN}</c>).</param>
public record QuestDungeonResult(DungeonFile Bound, DungeonIndexEntry? NewIndexEntry, string DungeonId);

/// <summary>Inline dungeon creation, existing-dungeon bind, and questless carve. Pure and deterministic; no file IO.</summary>
public static class QuestDungeons
{
    private const long CarveStreamBase = 3000;

    private const long BindStreamBase = 4000;

    /// <summary>Dungeon-id shape with NN capture: <c>^dg_(\w+)_(\d{2})$</c>.</summary>
    private static readonly Regex DungeonIdPattern =
        new(@"^dg_(\w+)_(\d{2})$", RegexOptions.Compiled);

    /// <summary>
    /// Carves and binds the inline dungeon for <paramref name="quest"/> (<c>quest.Dungeon</c> carries the bare theme id).
    /// Caller persists the file, appends the index entry, and sets <c>quest.Dungeon = DungeonId</c> before <see cref="QuestOps.AddQuest"/>.
    /// </summary>
    /// <param name="dungeonLevel">Party-average level, clamped to [1, 100].</param>
    /// <exception cref="KeyNotFoundException"><c>quest.Dungeon</c> is not a theme id.</exception>
    /// <exception cref="ArgumentException">Propagated from the generator, e.g. floors outside [1, 4].</exception>
    /// <exception cref="InvalidOperationException">Propagated from <see cref="QuestBinder.BindQuest"/>.</exception>
    public static QuestDungeonResult CreateForQuest(Quest quest, int dungeonLevel, long campaignSeed,
        WorldState world, StoryArcFile arc)
    {
        ArgumentNullException.ThrowIfNull(quest);

        (string dungeonId, DungeonFile carved) = Carve(
            quest.Dungeon, quest.Floors, dungeonLevel, campaignSeed, world, arc, name: null);

        // Bind seed uses world.Dungeons.Count, unchanged by the pure carve.
        DungeonFile bound = QuestBinder.BindQuest(
            carved, quest, new SeededRng(SeededRng.Mix(campaignSeed, BindStreamBase + world.Dungeons.Count)));

        return new QuestDungeonResult(
            bound,
            new DungeonIndexEntry(bound.Id, bound.ThemeId, bound.Floors.Count, bound.Level, bound.Status),
            dungeonId);
    }

    /// <summary>Thin wrapper over <see cref="QuestBinder.BindQuest"/> for an already-carved dungeon; returns a new file, input never mutated.</summary>
    /// <remarks><paramref name="existingDungeonCount"/> is the count before the bind (bind-seed index). The quest's <c>Dungeon</c> is not matched against the dungeon id here — the caller resolved it first.</remarks>
    /// <exception cref="KeyNotFoundException">Propagated from <see cref="QuestBinder.BindQuest"/> if the dungeon's theme is unknown.</exception>
    /// <exception cref="InvalidOperationException">Propagated from <see cref="QuestBinder.BindQuest"/>.</exception>
    public static DungeonFile BindExisting(DungeonFile dungeon, Quest quest, long campaignSeed, int existingDungeonCount)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        ArgumentNullException.ThrowIfNull(quest);

        return QuestBinder.BindQuest(
            dungeon, quest, new SeededRng(SeededRng.Mix(campaignSeed, BindStreamBase + existingDungeonCount)));
    }

    /// <summary>Carves a questless dungeon: same id scheme, carve stream, and level clamp as <see cref="CreateForQuest"/>, with no flag bind.</summary>
    /// <param name="themeId">Bare theme id, validated up front (unknown → <see cref="KeyNotFoundException"/>).</param>
    /// <param name="name">Optional display name; null uses the generator's seeded pick.</param>
    /// <param name="dungeonLevel">Party-average level, clamped to [1, 100].</param>
    /// <exception cref="ArgumentException">Propagated from the generator, e.g. floors outside [1, 4].</exception>
    public static QuestDungeonResult CreateStandalone(
        string themeId, int floors, string? name, int dungeonLevel, long campaignSeed,
        WorldState world, StoryArcFile arc)
    {
        (string dungeonId, DungeonFile carved) = Carve(
            themeId, floors, dungeonLevel, campaignSeed, world, arc, name);

        return new QuestDungeonResult(
            carved,
            new DungeonIndexEntry(carved.Id, carved.ThemeId, carved.Floors.Count, carved.Level, carved.Status),
            dungeonId);
    }

    /// <summary>Shared carve path: validates theme before any RNG draws, assigns the id, clamps the level, and generates. Seed uses the index size before the caller's append.</summary>
    /// <exception cref="KeyNotFoundException"><paramref name="themeId"/> is not a theme id.</exception>
    /// <exception cref="ArgumentException">Propagated from the generator, e.g. floors outside [1, 4].</exception>
    private static (string DungeonId, DungeonFile Carved) Carve(
        string themeId, int floors, int dungeonLevel, long campaignSeed,
        WorldState world, StoryArcFile arc, string? name)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(arc);

        ThemeCatalog.ById(themeId);

        string dungeonId = AssignDungeonId(themeId, world, arc);

        int dungeonCountBefore = world.Dungeons.Count;

        int level = Math.Clamp(dungeonLevel, 1, 100);

        DungeonFile carved = DungeonGenerator.Generate(new DungeonRequest(
            Id: dungeonId,
            ThemeId: themeId,
            Floors: floors,
            Level: level,
            Seed: SeededRng.Mix(campaignSeed, CarveStreamBase + dungeonCountBefore),
            Name: name));

        return (dungeonId, carved);
    }

    /// <summary>Assigns <c>dg_{theme}_{NN}</c>: max existing NN for the theme across world index + arc quest ids, +1 (starts at 01).</summary>
    private static string AssignDungeonId(string themeId, WorldState world, StoryArcFile arc)
    {
        int max = 0;
        foreach (DungeonIndexEntry entry in world.Dungeons)
        {
            max = TrackMaxNN(entry.Id, themeId, max);
        }

        foreach (Quest quest in arc.Quests)
        {
            max = TrackMaxNN(quest.Dungeon, themeId, max);
        }

        return $"dg_{themeId}_{max + 1:00}";
    }

    /// <summary>Updates max NN if <paramref name="id"/> is a well-formed id of <paramref name="themeId"/>.</summary>
    private static int TrackMaxNN(string id, string themeId, int max)
    {
        Match match = DungeonIdPattern.Match(id);
        if (!match.Success || !string.Equals(match.Groups[1].Value, themeId, StringComparison.Ordinal))
        {
            return max;
        }

        return Math.Max(max, int.Parse(match.Groups[2].Value));
    }
}