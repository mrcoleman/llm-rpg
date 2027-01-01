using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Actions;

public sealed record ActionValidationError(string Code, string Message, int ActionIndex);

public sealed record ActionResult(
    bool Accepted,
    IReadOnlyList<GameAction> Actions,
    IReadOnlyList<ActionValidationError> Errors,
    string RepairPrompt);

public sealed record ValidationContext(
    WorldState World,
    InventoryFile Inventory,
    StoryArcFile? Arc);

// Never throws on model input. A parse failure yields one "parse" error
// (ActionIndex -1) and no actions; otherwise violations are collected
// per-action and the sound actions survive.
public static class ActionValidator
{

    private const int MaxQuestDescriptionChars = 300;

    private const int MaxRewardGold = 2000;

    private const int MinFloors = 1;

    private const int MaxFloors = 4;

    private const int MinQuestFlags = 1;

    private const int MaxQuestFlags = 4;

    private const int MinQty = 1;

    private const string CodeFence = "```";

    private static readonly Regex SnakeCasePattern = new("^[a-z][a-z0-9_]*$", RegexOptions.Compiled);

    private const string NewDungeonMarker = "new";

    private const string GoldItemId = "gold";

    private const string ShardsItemId = "shards";

    private const string ActiveQuestStatus = "active";

    // QuestOps promotes an active quest with all flags fired to
    // ready_to_turn_in at load, so complete_quest must accept it too.
    private const string ReadyToTurnInQuestStatus = "ready_to_turn_in";

    public static ActionResult Validate(string rawJsonArray, ValidationContext ctx)
    {
        ArgumentNullException.ThrowIfNull(rawJsonArray);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(ctx.World);
        ArgumentNullException.ThrowIfNull(ctx.Inventory);

        GameAction[] actions;
        try
        {
            actions = JsonSerializer.Deserialize<GameAction[]>(rawJsonArray)
                ?? throw new JsonException("The JSON document is null, not an array of actions.");
        }
        catch (JsonException ex)
        {
            return RejectedDocument(ex.Message);
        }
        catch (NotSupportedException ex)
        {
            return RejectedDocument(ex.Message);
        }

        var errors = new List<ActionValidationError>();
        var sound = new List<GameAction>(actions.Length);
        for (int index = 0; index < actions.Length; index++)
        {
            int before = errors.Count;
            ValidateOne(actions[index], index, ctx, errors);
            if (errors.Count == before)
            {
                sound.Add(actions[index]);
            }
        }

        return new ActionResult(errors.Count == 0, sound, errors, BuildRepairPrompt(errors));
    }

    private static void ValidateOne(GameAction? action, int index, ValidationContext ctx, List<ActionValidationError> errors)
    {
        switch (action)
        {
            case DisplayDialogAction dialog:
                ValidateDialogAction(dialog, index, errors);
                break;
            case SetFlagAction flag:
                ValidateSetFlag(flag, index, errors);
                break;
            case GiveItemAction give:
                ValidateItemTransfer(give.ItemId, give.Qty, isTake: false, index, ctx, errors);
                break;
            case TakeItemAction take:
                ValidateItemTransfer(take.ItemId, take.Qty, isTake: true, index, ctx, errors);
                break;
            case CreateDungeonAction create:
                ValidateCreateDungeon(create, index, errors);
                break;
            case AddQuestAction addQuest:
                ValidateAddQuest(addQuest, index, ctx, errors);
                break;
            case CompleteQuestAction complete:
                ValidateCompleteQuest(complete, index, ctx, errors);
                break;
            default:
                errors.Add(Schema(index, "action must not be null"));
                break;
        }
    }

    private static void ValidateDialogAction(DisplayDialogAction dialog, int index, List<ActionValidationError> errors)
    {
        string? text = dialog.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add(Schema(index, "dialog text must be non-empty"));
            return;
        }

        // No word-count ceiling: length follows the character's persona/voice
        // (see PromptTemplates.DialogLengthRule); generation is bounded by
        // the engine's token cap instead.
        if (text.Contains(CodeFence, StringComparison.Ordinal))
        {
            errors.Add(Schema(index, "dialog text contains markdown fences"));
        }
    }

    // Wire-layer snake_case is intentionally looser than FlagRegistry's
    // domain rule; string values and castle_variant are Chronicler-only.
    private static void ValidateSetFlag(SetFlagAction flag, int index, List<ActionValidationError> errors)
    {
        if (string.IsNullOrEmpty(flag.Flag))
        {
            errors.Add(Schema(index, "flag name must be non-empty"));
            return;
        }

        if (!SnakeCasePattern.IsMatch(flag.Flag))
        {
            errors.Add(Schema(index, $"flag '{flag.Flag}' is not snake_case"));
            return;
        }

        if (flag.Flag == FlagRegistry.ReservedCastleVariant)
        {
            errors.Add(Semantic(index, "castle_variant is Chronicler-mode only"));
            return;
        }

        if (flag.Value is null)
        {
            errors.Add(Schema(index, "flag value is required"));
            return;
        }

        if (flag.Value.Str is not null)
        {
            errors.Add(Schema(index, "string flag values are Chronicler-mode only"));
            return;
        }

        if (flag.Value.Bool is null)
        {
            errors.Add(Schema(index, "flag value must be true, false or a string"));
            return;
        }
    }

    private static void ValidateItemTransfer(string itemId, int qty, bool isTake, int index, ValidationContext ctx, List<ActionValidationError> errors)
    {
        if (string.IsNullOrEmpty(itemId))
        {
            errors.Add(Schema(index, "item_id must be non-empty"));
            return;
        }

        if (qty < MinQty)
        {
            errors.Add(Schema(index, $"qty must be at least {MinQty} (got {qty})"));
        }

        bool known = itemId == GoldItemId || itemId == ShardsItemId
            || ItemCatalog.All.Any(item => item.Id == itemId);
        if (!known)
        {
            errors.Add(Semantic(index, $"unknown item '{itemId}'"));
            return;
        }

        if (isTake)
        {
            int owned = OwnedQuantity(itemId, ctx.Inventory);
            if (owned < qty)
            {
                errors.Add(Semantic(index, $"take_item qty {qty} exceeds the {owned} owned"));
            }
        }
    }

    private static int OwnedQuantity(string itemId, InventoryFile inventory) =>
        itemId switch
        {
            GoldItemId => inventory.Gold,
            ShardsItemId => inventory.AmberShards,
            _ => inventory.Items.Where(item => item.ItemId == itemId).Sum(item => item.Qty),
        };

    private static void ValidateCreateDungeon(CreateDungeonAction create, int index, List<ActionValidationError> errors)
    {
        if (string.IsNullOrEmpty(create.ThemeId))
        {
            errors.Add(Schema(index, "theme_id must be non-empty"));
            return;
        }

        if (!ThemeCatalog.V1.Any(theme => theme.Id == create.ThemeId))
        {
            errors.Add(Semantic(index, $"unknown theme '{create.ThemeId}'"));
            return;
        }

        if (create.Floors < MinFloors || create.Floors > MaxFloors)
        {
            errors.Add(Schema(index, $"floors must be between {MinFloors} and {MaxFloors} (got {create.Floors})"));
        }
    }

    private static void ValidateAddQuest(AddQuestAction addQuest, int index, ValidationContext ctx, List<ActionValidationError> errors)
    {
        QuestSpec? quest = addQuest.Quest;
        if (quest is null)
        {
            errors.Add(Schema(index, "add_quest requires a quest spec"));
            return;
        }

        if (string.IsNullOrWhiteSpace(quest.Title))
        {
            errors.Add(Schema(index, "quest title must be non-empty"));
        }

        if (string.IsNullOrWhiteSpace(quest.Description))
        {
            errors.Add(Schema(index, "quest description must be non-empty"));
        }
        else if (quest.Description.Length > MaxQuestDescriptionChars)
        {
            errors.Add(Schema(index, $"quest description exceeds {MaxQuestDescriptionChars} characters (got {quest.Description.Length})"));
        }

        ValidateQuestDungeon(quest, index, ctx, errors);
        ValidateQuestFlags(quest, index, errors);
        ValidateQuestReward(quest, index, errors);

        if (quest.BossId is not null && !BossCatalog.All.Any(boss => boss.Id == quest.BossId))
        {
            errors.Add(Semantic(index, $"unknown boss '{quest.BossId}'"));
        }
    }

    private static void ValidateQuestDungeon(QuestSpec quest, int index, ValidationContext ctx, List<ActionValidationError> errors)
    {
        string? dungeon = quest.Dungeon;
        if (string.IsNullOrEmpty(dungeon))
        {
            errors.Add(Schema(index, "quest dungeon must be non-empty"));
            return;
        }

        if (dungeon == NewDungeonMarker)
        {
            if (quest.NewDungeon is null)
            {
                errors.Add(Schema(index, "new_dungeon is required when dungeon is 'new'"));
                return;
            }

            NewDungeonSpec carve = quest.NewDungeon;
            if (string.IsNullOrEmpty(carve.ThemeId))
            {
                errors.Add(Schema(index, "new_dungeon theme_id must be non-empty"));
                return;
            }

            if (!ThemeCatalog.V1.Any(theme => theme.Id == carve.ThemeId))
            {
                errors.Add(Semantic(index, $"unknown theme '{carve.ThemeId}'"));
            }

            if (carve.Floors < MinFloors || carve.Floors > MaxFloors)
            {
                errors.Add(Schema(index, $"new_dungeon floors must be between {MinFloors} and {MaxFloors} (got {carve.Floors})"));
            }

            return;
        }

        if (quest.NewDungeon is not null)
        {
            errors.Add(Schema(index, "new_dungeon must be absent when dungeon is not 'new'"));
        }

        if (!ctx.World.Dungeons.Any(entry => entry.Id == dungeon))
        {
            errors.Add(Semantic(index, $"unknown dungeon '{dungeon}'"));
        }
    }

    private static void ValidateQuestFlags(QuestSpec quest, int index, List<ActionValidationError> errors)
    {
        IReadOnlyList<QuestFlagSpec>? flags = quest.Flags;
        if (flags is null)
        {
            errors.Add(Schema(index, "quest flags must be present"));
            return;
        }

        if (flags.Count < MinQuestFlags || flags.Count > MaxQuestFlags)
        {
            errors.Add(Schema(index, $"quest must declare {MinQuestFlags}–{MaxQuestFlags} flags (got {flags.Count})"));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (QuestFlagSpec flag in flags)
        {
            if (flag is null)
            {
                errors.Add(Schema(index, "quest flag must not be null"));
                continue;
            }

            if (string.IsNullOrEmpty(flag.Name))
            {
                errors.Add(Schema(index, "quest flag name must be non-empty"));
                continue;
            }

            if (!seen.Add(flag.Name))
            {
                errors.Add(Semantic(index, $"duplicate flag name '{flag.Name}'"));
            }
        }
    }

    private static void ValidateQuestReward(QuestSpec quest, int index, List<ActionValidationError> errors)
    {
        QuestReward? reward = quest.Reward;
        if (reward is null)
        {
            errors.Add(Schema(index, "quest reward must be present"));
            return;
        }

        if (reward.Gold < 0 || reward.Gold > MaxRewardGold)
        {
            errors.Add(Schema(index, $"reward gold must be between 0 and {MaxRewardGold} (got {reward.Gold})"));
        }

        IReadOnlyList<InventoryItem>? items = reward.Items;
        if (items is null)
        {
            errors.Add(Schema(index, "reward items must be present"));
            return;
        }

        foreach (InventoryItem item in items)
        {
            if (item is null)
            {
                errors.Add(Schema(index, "reward item must not be null"));
                continue;
            }

            if (string.IsNullOrEmpty(item.ItemId))
            {
                errors.Add(Schema(index, "reward item_id must be non-empty"));
                continue;
            }

            if (!ItemCatalog.All.Any(catalog => catalog.Id == item.ItemId))
            {
                errors.Add(Semantic(index, $"unknown item '{item.ItemId}'"));
                continue;
            }

            if (item.Qty < MinQty)
            {
                errors.Add(Schema(index, $"reward item qty must be at least {MinQty} (got {item.Qty})"));
            }
        }
    }

    // Without the arc, complete_quest's flag precondition cannot be
    // verified, so the action is rejected.
    private static void ValidateCompleteQuest(CompleteQuestAction complete, int index, ValidationContext ctx, List<ActionValidationError> errors)
    {
        if (string.IsNullOrEmpty(complete.QuestId))
        {
            errors.Add(Schema(index, "quest_id must be non-empty"));
            return;
        }

        QuestEntry? entry = ctx.World.Quests.FirstOrDefault(quest => quest.Id == complete.QuestId);
        if (entry is null)
        {
            errors.Add(Semantic(index, $"unknown quest '{complete.QuestId}'"));
            return;
        }

        if (entry.Status != ActiveQuestStatus && entry.Status != ReadyToTurnInQuestStatus)
        {
            errors.Add(Semantic(index, $"quest '{complete.QuestId}' is not active or ready to turn in (status '{entry.Status}')"));
            return;
        }

        if (!entry.Visible)
        {
            errors.Add(Semantic(index, $"quest '{complete.QuestId}' is not visible (visible=false, status '{entry.Status}')"));
            return;
        }

        if (ctx.Arc is null)
        {
            errors.Add(Semantic(index, $"quest '{complete.QuestId}' flags cannot be verified without the story arc"));
            return;
        }

        Quest? arcQuest = ctx.Arc.Quests.FirstOrDefault(quest => quest.Id == complete.QuestId);
        if (arcQuest is null)
        {
            errors.Add(Semantic(index, $"quest '{complete.QuestId}' has no story-arc entry"));
            return;
        }

        if (entry.Status == ReadyToTurnInQuestStatus)
        {
            return;
        }

        IReadOnlyList<string> unset = [.. arcQuest.Flags
            .Where(flag => !ctx.World.Flags.Contains(flag.Name))
            .Select(flag => flag.Name)];
        if (unset.Count > 0)
        {
            errors.Add(Semantic(index, $"quest '{complete.QuestId}' has unset flags: {string.Join(", ", unset)}"));
        }
    }

    private static string BuildRepairPrompt(IReadOnlyList<ActionValidationError> errors) =>
        errors.Count == 0
            ? string.Empty
            : $"Your last reply was invalid: {errors[0].Message}. Reply with the JSON array only.";

    private static ActionResult RejectedDocument(string detail)
    {
        ActionValidationError error = Parse($"the reply could not be parsed as an action array: {detail}");
        return new ActionResult(false, [], [error], BuildRepairPrompt([error]));
    }

    private static ActionValidationError Parse(string message) => new("parse", message, -1);

    private static ActionValidationError Schema(int actionIndex, string message) => new("schema", message, actionIndex);

    private static ActionValidationError Semantic(int actionIndex, string message) => new("semantic", message, actionIndex);
}
