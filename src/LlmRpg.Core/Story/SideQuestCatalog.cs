using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

/// <summary>
/// The dungeon target of a <see cref="SideQuestDef"/>: quest 1's existing
/// dungeon (bind-existing) or an inline-created dungeon at a theme/floors.
/// </summary>
public abstract record SideQuestDungeonTarget
{
    public sealed record ExistingQuest1 : SideQuestDungeonTarget;

    public sealed record InlineDungeon(string ThemeId, int Floors) : SideQuestDungeonTarget;
}

/// <summary>
/// One side-quest definition, seeded into every campaign of the active
/// theme pack (pack-owned data since the theme-pack system).
/// </summary>
public record SideQuestDef(
    string Id,
    string Title,
    string Description,
    string Giver,
    SideQuestDungeonTarget Dungeon,
    IReadOnlyList<FlagDecl> Flags,
    QuestReward Reward);

/// <summary>
/// The active theme pack's side-quest catalog, in seeding order.
/// </summary>
public static class SideQuestCatalog
{
    public static IReadOnlyList<SideQuestDef> All => ThemePackRegistry.Current.SideQuests;
}
