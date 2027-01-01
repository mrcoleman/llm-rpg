using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Actions;

public sealed record QuestActionContext(
    long CampaignSeed,
    int PartyAvgLevel,
    StoryArcFile Arc,
    WorldState World,
    InventoryFile Inv,
    IReadOnlyList<DungeonFile>? DungeonFiles = null);

public record QuestActionResult(
    StoryArcFile? Arc,
    WorldState? World,
    InventoryFile? Inv,
    IReadOnlyList<(string Path, DungeonFile File)> DungeonWrites,
    IReadOnlyList<string> Results);

// Pure transforms: no file IO. Writing state directly would be clobbered
// by the next Autosave; the caller persists the returned DungeonWrites.
public static class QuestActionHandler
{

    private const string SideQuestKind = "side";

    // The wire QuestSpec carries no giver, so pin the town's side-quest giver.
    private const string DefaultSideQuestGiver = "barkeep";

    private const string NewDungeonMarker = "new";

    public static QuestActionResult ExecuteQuestAction(QuestActionContext ctx, GameAction action)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(action);

        return action switch
        {
            AddQuestAction addQuest => HandleAddQuest(ctx, addQuest),
            CreateDungeonAction createDungeon => HandleCreateDungeon(ctx, createDungeon),
            CompleteQuestAction completeQuest => HandleCompleteQuest(ctx, completeQuest),
            _ => throw new ArgumentException(
                $"The quest handler executes the three §13.2 quest types only "
                + $"(add_quest / create_dungeon / complete_quest), got \"{action.GetType().Name}\".",
                nameof(action)),
        };
    }

    // Resolve the dungeon first: AddQuest's known-dungeon check reads the
    // world index, so a new dungeon's index entry must be appended before it.
    private static QuestActionResult HandleAddQuest(QuestActionContext ctx, AddQuestAction action)
    {
        string questId = QuestOps.AssignQuestId(ctx.Arc, action.Quest.Title);

        IReadOnlyList<FlagDecl> flags =
            [.. action.Quest.Flags.Select(f => new FlagDecl(f.Name, f.Purpose, f.Detail))];

        string dungeonId;
        WorldState world = ctx.World;
        var dungeonWrites = new List<(string Path, DungeonFile File)>();
        string resolution;
        Quest probe;

        if (action.Quest.Dungeon == NewDungeonMarker)
        {
            NewDungeonSpec carve = action.Quest.NewDungeon
                ?? throw new InvalidOperationException(
                    "add_quest dungeon \"new\" requires a new_dungeon carve spec (§13.2 — "
                    + "the validator enforces the iff at the protocol layer; a hand-built array can omit it).");

            probe = new Quest(
                Id: questId,
                Title: action.Quest.Title,
                Description: action.Quest.Description,
                Kind: SideQuestKind,
                Giver: DefaultSideQuestGiver,
                Dungeon: carve.ThemeId,
                Flags: flags,
                Reward: action.Quest.Reward,
                BossId: action.Quest.BossId,
                Status: "hidden",
                Visible: true,
                Floors: carve.Floors);

            QuestDungeonResult created = QuestDungeons.CreateForQuest(
                probe, ctx.PartyAvgLevel, ctx.CampaignSeed, ctx.World, ctx.Arc);

            world = ctx.World with
            {
                Dungeons = [.. ctx.World.Dungeons, created.NewIndexEntry!],
            };
            dungeonId = created.DungeonId;
            dungeonWrites.Add((DungeonWritePath(created.DungeonId), created.Bound));
            resolution = "carved and bound";
        }
        else
        {
            DungeonIndexEntry? target = ctx.World.Dungeons.FirstOrDefault(d => d.Id == action.Quest.Dungeon);
            if (target is null)
            {
                throw new ArgumentException(
                    $"Unknown dungeon id \"{action.Quest.Dungeon}\" — not in the world index; resolve the dungeon FIRST "
                    + "(inline: dungeon = \"new\" + a new_dungeon block — the add_quest ordering contract).",
                    "quest.Dungeon");
            }

            DungeonFile targetFile = ctx.DungeonFiles?.FirstOrDefault(f => f.Id == action.Quest.Dungeon)
                ?? throw new InvalidOperationException(
                    $"Cannot bind quest flags onto dungeon \"{action.Quest.Dungeon}\" — the quest context carries no file for it "
                    + "(QuestActionContext.DungeonFiles — the application layer reads the file and supplies it; D10).");

            probe = new Quest(
                Id: questId,
                Title: action.Quest.Title,
                Description: action.Quest.Description,
                Kind: SideQuestKind,
                Giver: DefaultSideQuestGiver,
                Dungeon: action.Quest.Dungeon,
                Flags: flags,
                Reward: action.Quest.Reward,
                BossId: action.Quest.BossId,
                Status: "hidden",
                Visible: true,
                Floors: target.Floors);

            DungeonFile bound = QuestDungeons.BindExisting(
                targetFile, probe, ctx.CampaignSeed, ctx.World.Dungeons.Count);

            dungeonId = action.Quest.Dungeon;
            dungeonWrites.Add((DungeonWritePath(dungeonId), bound));
            resolution = "flags bound onto";
        }

        Quest quest = probe with { Dungeon = dungeonId };
        (StoryArcFile newArc, WorldState newWorld) = QuestOps.AddQuest(ctx.Arc, world, quest);

        return new QuestActionResult(
            newArc,
            newWorld,
            null,
            dungeonWrites,
            [$"Quest '{action.Quest.Title}' added ({questId}) — dungeon '{dungeonId}' {resolution}."]);
    }

    private static QuestActionResult HandleCreateDungeon(QuestActionContext ctx, CreateDungeonAction action)
    {
        QuestDungeonResult carved = QuestDungeons.CreateStandalone(
            action.ThemeId, action.Floors, action.Name, ctx.PartyAvgLevel,
            ctx.CampaignSeed, ctx.World, ctx.Arc);

        WorldState world = ctx.World with
        {
            Dungeons = [.. ctx.World.Dungeons, carved.NewIndexEntry!],
        };

        return new QuestActionResult(
            null,
            world,
            null,
            [(DungeonWritePath(carved.DungeonId), carved.Bound)],
            [$"Dungeon '{carved.DungeonId}' carved — {carved.Bound.Floors.Count} floors at level {carved.Bound.Level}."]);
    }

    private static QuestActionResult HandleCompleteQuest(QuestActionContext ctx, CompleteQuestAction action)
    {
        (WorldState world, InventoryFile inv) = QuestOps.TurnIn(
            ctx.Arc, ctx.World, ctx.Inv, action.QuestId);

        return new QuestActionResult(
            null,
            world,
            inv,
            [],
            [$"Quest '{action.QuestId}' completed — reward granted."]);
    }

    private static string DungeonWritePath(string dungeonId) => $"dungeons/{dungeonId}.json";
}
