using LlmRpg.Core.Models;

namespace LlmRpg.Core.Actions;

public sealed record AppliedAction(GameAction Action, string Detail);

public sealed record RejectedAction(GameAction Action, string Reason);

public sealed record ExecutionOutcome(
    WorldState World,
    InventoryFile Inventory,
    IReadOnlyList<AppliedAction> Applied,
    IReadOnlyList<RejectedAction> Rejected,
    StoryArcFile? Arc = null,
    IReadOnlyList<(string Path, DungeonFile File)>? DungeonWrites = null);

// Executes actions in order with per-action isolation: a throwing handler or
// callback becomes one rejection and the rest still run. Inputs are never
// mutated. Caller must run this on a worker thread, not the render thread.
public static class ActionExecutor
{

    private const string GoldItemId = "gold";

    private const string ShardsItemId = "shards";

    private const int MinQty = 1;

    public static ExecutionOutcome Execute(IReadOnlyList<GameAction> actions,
        WorldState world, InventoryFile inventory,
        Action<DisplayDialogAction>? onDisplayDialog = null,
        QuestActionContext? questContext = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(inventory);

        var applied = new List<AppliedAction>(actions.Count);
        var rejected = new List<RejectedAction>();

        List<string> flags = new(world.Flags);
        InventoryFile current = inventory;
        WorldState workingWorld = world;
        StoryArcFile? workingArc = null;
        var dungeonWrites = new List<(string Path, DungeonFile File)>();

        foreach (GameAction action in actions)
        {
            try
            {
                switch (action)
                {
                    case DisplayDialogAction dialog:
                        onDisplayDialog?.Invoke(dialog);
                        applied.Add(new AppliedAction(action, "dialog delivered"));
                        break;

                    case SetFlagAction flag:
                        applied.Add(new AppliedAction(action, ApplySetFlag(flag, flags)));
                        break;

                    case GiveItemAction give:
                        RequirePositiveQty(give.Qty, "give_item");
                        current = give.ItemId switch
                        {
                            GoldItemId => InventoryOps.AddGold(current, give.Qty),
                            ShardsItemId => InventoryOps.AddShards(current, give.Qty),
                            _ => InventoryOps.AddItems(current, [new InventoryItem(give.ItemId, give.Qty)]),
                        };
                        applied.Add(new AppliedAction(action, DescribeItemTransfer(give.ItemId, give.Qty, isTake: false)));
                        break;

                    case TakeItemAction take:
                        RequirePositiveQty(take.Qty, "take_item");
                        int owned = OwnedQuantity(take.ItemId, current);
                        if (owned < take.Qty)
                        {
                            rejected.Add(new RejectedAction(action,
                                $"take_item qty {take.Qty} exceeds the {owned} owned"));
                            break;
                        }

                        current = take.ItemId switch
                        {
                            GoldItemId => InventoryOps.SpendGold(current, take.Qty),
                            ShardsItemId => InventoryOps.SpendShards(current, take.Qty),
                            _ => InventoryOps.RemoveItem(current, take.ItemId, take.Qty),
                        };
                        applied.Add(new AppliedAction(action, DescribeItemTransfer(take.ItemId, take.Qty, isTake: true)));
                        break;

                    case AddQuestAction:
                    case CreateDungeonAction:
                    case CompleteQuestAction:
                        if (questContext is null)
                        {
                            rejected.Add(new RejectedAction(action,
                                $"{WireTypeName(action)} requires quest context"));
                            break;
                        }

                        QuestActionContext working = questContext with
                        {
                            Arc = workingArc ?? questContext.Arc,
                            World = workingWorld with { Flags = flags },
                            Inv = current,
                        };

                        QuestActionResult questResult = QuestActionHandler.ExecuteQuestAction(working, action);

                        if (questResult.Arc is not null)
                        {
                            workingArc = questResult.Arc;
                        }

                        if (questResult.World is not null)
                        {
                            workingWorld = questResult.World;
                        }

                        if (questResult.Inv is not null)
                        {
                            current = questResult.Inv;
                        }

                        dungeonWrites.AddRange(questResult.DungeonWrites);
                        applied.Add(new AppliedAction(action, questResult.Results[0]));
                        break;

                    default:
                        rejected.Add(new RejectedAction(action!, "action must not be null"));
                        break;
                }
            }
            catch (Exception ex)
            {
                rejected.Add(new RejectedAction(action, $"{ex.GetType().Name}: {ex.Message}"));
            }
        }

        return new ExecutionOutcome(
            workingWorld with { Flags = flags },
            current,
            applied,
            rejected,
            workingArc,
            dungeonWrites);
    }

    // Flag values are not persisted: the world stores flag names only, so
    // this is idempotent by name.
    private static string ApplySetFlag(SetFlagAction action, List<string> flags)
    {
        if (action.Value is null)
        {
            throw new ArgumentNullException(nameof(SetFlagAction.Value),
                "A FlagValue requires exactly one non-null member (Bool or Str), got neither.");
        }

        if (flags.Contains(action.Flag))
        {
            return $"flag '{action.Flag}' already set";
        }

        flags.Add(action.Flag);
        return $"flag '{action.Flag}' set";
    }

    private static int OwnedQuantity(string itemId, InventoryFile inventory) =>
        itemId switch
        {
            GoldItemId => inventory.Gold,
            ShardsItemId => inventory.AmberShards,
            _ => inventory.Items.Where(item => item.ItemId == itemId).Sum(item => item.Qty),
        };

    // Defensive re-check: validated arrays never carry qty <= 0, but the
    // currency ops treat 0 as a silent no-op, so reject it here.
    private static void RequirePositiveQty(int qty, string actionType)
    {
        if (qty < MinQty)
        {
            throw new ArgumentOutOfRangeException("qty", qty,
                $"{actionType} qty must be at least {MinQty}, got {qty}.");
        }
    }

    private static string DescribeItemTransfer(string itemId, int qty, bool isTake) =>
        itemId switch
        {
            GoldItemId => isTake ? $"gold -{qty}" : $"gold +{qty}",
            ShardsItemId => isTake ? $"shards -{qty}" : $"shards +{qty}",
            _ => isTake ? $"item '{itemId}' ×{qty} taken" : $"item '{itemId}' ×{qty} added",
        };

    private static string WireTypeName(GameAction action) => action switch
    {
        AddQuestAction => "add_quest",
        CreateDungeonAction => "create_dungeon",
        CompleteQuestAction => "complete_quest",
        _ => action.GetType().Name,
    };
}
