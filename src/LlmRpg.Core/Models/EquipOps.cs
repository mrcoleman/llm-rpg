using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Models;

// Pure equip/unequip ops: each returns NEW PartyFile + InventoryFile pairs
// (inputs untouched, all throws before any result is built). An item equips
// into the slot named by its catalog Type; lookup is active-party only.
// Hp/Tp clamp to min(old, newMax) on the post-equipment derived pools.

/// <summary>Pure equipment rules: equip/unequip with Hp/Tp clamped to the new derived pools.</summary>
public static class EquipOps
{
    /// <summary>The five equipment slot names, in canonical order.</summary>
    public static IReadOnlyList<string> Slots { get; } =
        ["weapon", "shield", "head", "armor", "accessory"];

    /// <summary>
    /// Equips <paramref name="itemId"/> (qty ≥ 1) into the active member's
    /// slot for the item's catalog Type, returning any previously equipped
    /// item to the inventory. Hp/Tp clamp to the post-equipment pools.
    /// </summary>
    /// <exception cref="ArgumentException">No active member with id <paramref name="memberId"/>.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="itemId"/> is not in the catalog.</exception>
    /// <exception cref="InvalidOperationException">
    /// Non-equipment type, class not allowed, or inventory holds fewer than 1.
    /// </exception>
    public static (PartyFile Party, InventoryFile Inventory) Equip(
        PartyFile party, InventoryFile inventory, string memberId, string itemId)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(inventory);

        // Validate first (all-or-nothing): unknown ids throw and non-equipment
        // is rejected before any list is built.
        ItemDef item = ItemCatalog.ById(itemId);
        if (!Slots.Contains(item.Type, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"Cannot equip '{itemId}': item type '{item.Type}' is not equipment.");
        }

        string slot = item.Type;
        int index = IndexOfActive(party, memberId);
        Character member = party.Active[index];

        if (!item.AllowsClass(member.ClassId))
        {
            throw new InvalidOperationException(
                $"Cannot equip '{itemId}': class '{member.ClassId}' may not use this item.");
        }

        // One unit leaves the inventory; the previous item, if any, returns.
        InventoryFile nextInventory = InventoryOps.RemoveItem(inventory, itemId, 1);
        string? previous = CurrentSlot(member.Equipment, slot);
        if (previous is not null)
        {
            nextInventory = InventoryOps.AddItems(
                nextInventory, [new InventoryItem(previous, 1)]);
        }

        Character equipped = ClampToPools(member with
        {
            Equipment = SetSlot(member.Equipment, slot, itemId),
        });

        List<Character> active = new(party.Active);
        active[index] = equipped;
        return (new PartyFile(active, new List<Character>(party.Reserves)), nextInventory);
    }

    /// <summary>
    /// Unequips <paramref name="slot"/> of the active member, returning the
    /// item to the inventory and clamping Hp/Tp to the post-unequip pools.
    /// </summary>
    /// <exception cref="ArgumentException">No active member, or unknown slot.</exception>
    /// <exception cref="KeyNotFoundException">The equipped item id is not in the catalog.</exception>
    /// <exception cref="InvalidOperationException">The slot is already empty.</exception>
    public static (PartyFile Party, InventoryFile Inventory) Unequip(
        PartyFile party, InventoryFile inventory, string memberId, string slot)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(inventory);

        if (!Slots.Contains(slot, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Unknown equipment slot '{slot}'.", nameof(slot));
        }

        int index = IndexOfActive(party, memberId);
        Character member = party.Active[index];
        string? current = CurrentSlot(member.Equipment, slot);
        if (current is null)
        {
            throw new InvalidOperationException(
                $"Cannot unequip '{memberId}': the {slot} slot is already empty.");
        }

        InventoryFile nextInventory = InventoryOps.AddItems(
            inventory, [new InventoryItem(current, 1)]);

        Character unequipped = ClampToPools(member with
        {
            Equipment = SetSlot(member.Equipment, slot, null),
        });

        List<Character> active = new(party.Active);
        active[index] = unequipped;
        return (new PartyFile(active, new List<Character>(party.Reserves)), nextInventory);
    }

    private static string? CurrentSlot(CharacterEquipment equipment, string slot) => slot switch
    {
        "weapon" => equipment.Weapon,
        "shield" => equipment.Shield,
        "head" => equipment.Head,
        "armor" => equipment.Armor,
        "accessory" => equipment.Accessory,
        _ => throw new ArgumentException($"Unknown equipment slot '{slot}'.", nameof(slot)),
    };

    private static CharacterEquipment SetSlot(CharacterEquipment equipment, string slot, string? itemId) => slot switch
    {
        "weapon" => equipment with { Weapon = itemId },
        "shield" => equipment with { Shield = itemId },
        "head" => equipment with { Head = itemId },
        "armor" => equipment with { Armor = itemId },
        "accessory" => equipment with { Accessory = itemId },
        _ => throw new ArgumentException($"Unknown equipment slot '{slot}'.", nameof(slot)),
    };

    // Clamp on the post-equipment state: never heals above the new max, and
    // caps down when the max drops. Derive rejections propagate unchanged.
    private static Character ClampToPools(Character c)
    {
        DerivedStats stats = Progression.Derive(c);
        return c with
        {
            Hp = Math.Min(c.Hp, stats.MaxHp),
            Tp = Math.Min(c.Tp, stats.MaxTp),
        };
    }

    // Active list only; reserves are not matched.
    private static int ActiveIndex(PartyFile party, string id)
    {
        for (int i = 0; i < party.Active.Count; i++)
        {
            if (party.Active[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    private static int IndexOfActive(PartyFile party, string id)
    {
        int index = ActiveIndex(party, id);
        if (index < 0)
        {
            throw new ArgumentException($"Unknown character id '{id}'.", nameof(id));
        }

        return index;
    }
}
