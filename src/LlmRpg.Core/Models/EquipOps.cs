using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Models;

// Equipment rules (M14 T14.1, spec §8.3 "Equipment slots (prototype): weapon,
// shield, head, armor, accessory"): the pure equip/unequip ops on a
// <see cref="PartyFile"/> + <see cref="InventoryFile"/> pair — equip moves ONE
// unit of an owned equipment item into the character's slot and returns the
// previously equipped item to the inventory; unequip returns the slot's item
// to the inventory. PURE FUNCTIONS in the PartyOps/InventoryOps sense: every
// op returns a NEW PartyFile + InventoryFile built from NEW lists — the
// inputs survive untouched, and every throw fires BEFORE any result is built
// (the composition of the pure inventory ops is all-or-nothing from the
// caller's point of view, the ApplyRewards precedent).
//
// SLOT MODEL: the five <see cref="ItemDef.Type"/> equipment names
// ("weapon"/"shield"/"head"/"armor"/"accessory") ARE the slot names —
// <see cref="Slots"/> lists them in the canonical order; the slot an item
// equips into is its catalog Type (the equip op never takes a slot argument —
// the item decides). Member lookup is ACTIVE-PARTY ONLY (the owner's M14
// scope: equipping is a party-member action; the guild reserves are the roster
// pool, not party members — the StatusScene tabs precedent).
//
// POOL CLAMP (the ClassChange.Change precedent, D11): equipping/unequipping
// changes the derived MaxHp/MaxTp (Progression.Derive reads the equipment), so
// Hp/Tp clamp to min(old, newMax) after the swap — the op never HEALS above
// the new max, and a max-lowering swap (unequipping VIT gear) caps the pools
// down. The clamp runs on the POST-equipment state (the equipment already in
// the slot); Derive's catalog rejections (a corrupt id in ANOTHER slot)
// propagate unchanged — all-or-nothing.
//
// THROW CONVENTIONS (PartyOps/InventoryOps precedent):
//   * null arguments throw ArgumentNullException (the codebase idiom).
//   * an unknown member id throws ArgumentException NAMING the id
//     (the StartingRoster/PartyOps idiom) — reserves included in the search
//     are NOT matched (active-only scope, above).
//   * an unknown slot name (unequip) throws ArgumentException NAMING the slot.
//   * an unknown item id throws KeyNotFoundException — the ItemCatalog's own
//     exception propagates unchanged (the catalog-throw idiom).
//   * a state violation throws InvalidOperationException — the codebase's
//     state-violation type — naming the offender: a non-equipment item type,
//     an item whose catalog class list excludes the member's class, an item
//     the inventory does not hold, or an already-empty slot.
// Validation order within an op: the null guards, then the catalog/type
// checks, then the member lookup, then the state rules — so a typo'd id is
// reported as such even on a full party. No RNG anywhere (deterministic).

/// <summary>
/// The pure equipment rules (M14 T14.1, spec §8.3): equip an owned item into
/// a character's slot (the previous item returns to the inventory) and unequip
/// a slot (its item returns to the inventory), with Hp/Tp clamped to the new
/// derived pools. Every op returns a NEW <see cref="PartyFile"/> +
/// <see cref="InventoryFile"/> pair built from NEW lists — the inputs are
/// never mutated, including on the throwing paths. See the file header for the
/// slot model, the clamp precedent and the throw conventions.
/// </summary>
public static class EquipOps
{
    /// <summary>
    /// The five equipment slot names (the <see cref="ItemDef.Type"/>
    /// equipment values), in the canonical order (weapon, shield, head, armor,
    /// accessory — the <see cref="CharacterEquipment"/> field order). The
    /// equip/unequip vocabulary: an item equips into the slot named by its
    /// catalog Type; <see cref="Unequip"/> takes one of these names.
    /// </summary>
    public static IReadOnlyList<string> Slots { get; } =
        ["weapon", "shield", "head", "armor", "accessory"];

    /// <summary>
    /// Equips <paramref name="itemId"/> (owned by <paramref name="inventory"/>,
    /// qty ≥ 1) into the active member <paramref name="memberId"/>'s slot for
    /// the item's catalog Type: one unit leaves the inventory, the previously
    /// equipped item (if any) returns to it, and Hp/Tp clamp to the post-
    /// equipment derived pools (min(old, newMax) — never heals). Returns the
    /// new party + inventory pair; the inputs are untouched.
    /// </summary>
    /// <param name="party">The current party file (the member is looked up in Active only).</param>
    /// <param name="inventory">The current inventory file (must hold the item, qty ≥ 1).</param>
    /// <param name="memberId">The ACTIVE member id — the message names an unknown id.</param>
    /// <param name="itemId">The catalog id of the item to equip (equipment types only).</param>
    /// <returns>A new <see cref="PartyFile"/> + <see cref="InventoryFile"/> pair with the swap applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="party"/> or <paramref name="inventory"/> is null.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="itemId"/> is not in the catalog (the message names the id).</exception>
    /// <exception cref="ArgumentException">No ACTIVE member with id <paramref name="memberId"/> exists (the message names the id).</exception>
    /// <exception cref="InvalidOperationException">
    /// The item's Type is not one of <see cref="Slots"/> (non-equipment), the
    /// member's class is not in the item's valid class list, or the inventory
    /// holds fewer than 1 of the item (the message names the held amount) —
    /// the state is untouched.
    /// </exception>
    public static (PartyFile Party, InventoryFile Inventory) Equip(
        PartyFile party, InventoryFile inventory, string memberId, string itemId)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(inventory);

        // Validate FIRST (all-or-nothing): the catalog lookup throws for an
        // unknown id, and the Type gate rejects non-equipment before any list
        // is built.
        ItemDef item = ItemCatalog.ById(itemId);
        if (!Slots.Contains(item.Type, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"Cannot equip '{itemId}': item type '{item.Type}' is not equipment.");
        }

        string slot = item.Type;
        int index = IndexOfActive(party, memberId);
        Character member = party.Active[index];

        // Class gate: equipment declares its valid theme-pack class ids.
        if (!item.AllowsClass(member.ClassId))
        {
            throw new InvalidOperationException(
                $"Cannot equip '{itemId}': class '{member.ClassId}' may not use this item.");
        }

        // One unit leaves the inventory (the held-balance throw fires before
        // any list is built); the previous item — if the slot was occupied —
        // returns to it (AddItems validates the previous id against the
        // catalog, so a corrupt equipped id throws here and nothing is built).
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
    /// Unequips the <paramref name="slot"/>'s item of the active member
    /// <paramref name="memberId"/>: the item returns to
    /// <paramref name="inventory"/> (qty 1) and Hp/Tp clamp to the post-
    /// unequip derived pools (min(old, newMax) — a max-lowering swap caps the
    /// pools down). Returns the new party + inventory pair; the inputs are
    /// untouched.
    /// </summary>
    /// <param name="party">The current party file (the member is looked up in Active only).</param>
    /// <param name="inventory">The current inventory file (the item stack is appended/merged).</param>
    /// <param name="memberId">The ACTIVE member id — the message names an unknown id.</param>
    /// <param name="slot">One of <see cref="Slots"/> — the message names an unknown slot.</param>
    /// <returns>A new <see cref="PartyFile"/> + <see cref="InventoryFile"/> pair with the item returned.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="party"/> or <paramref name="inventory"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// No ACTIVE member with id <paramref name="memberId"/>, or <paramref name="slot"/>
    /// is not one of <see cref="Slots"/> — the message names the offender.
    /// </exception>
    /// <exception cref="KeyNotFoundException">The equipped item id is not in the catalog (a corrupt record).</exception>
    /// <exception cref="InvalidOperationException">The slot is already empty (the state is untouched).</exception>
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

        // The item returns to the inventory (AddItems validates its id — a
        // corrupt equipped id throws before any list is built).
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

    /// <summary>
    /// The item id currently in <paramref name="slot"/>, or null when the slot
    /// is empty. The slot name is validated by the callers (the public ops
    /// gate it first); the discard arm is defensive.
    /// </summary>
    private static string? CurrentSlot(CharacterEquipment equipment, string slot) => slot switch
    {
        "weapon" => equipment.Weapon,
        "shield" => equipment.Shield,
        "head" => equipment.Head,
        "armor" => equipment.Armor,
        "accessory" => equipment.Accessory,
        _ => throw new ArgumentException($"Unknown equipment slot '{slot}'.", nameof(slot)),
    };

    /// <summary>
    /// A copy of <paramref name="equipment"/> with <paramref name="slot"/>
    /// carrying <paramref name="itemId"/> (null clears the slot) — the record
    /// <c>with</c> form per slot name. The slot name is validated by the
    /// callers; the discard arm is defensive.
    /// </summary>
    private static CharacterEquipment SetSlot(CharacterEquipment equipment, string slot, string? itemId) => slot switch
    {
        "weapon" => equipment with { Weapon = itemId },
        "shield" => equipment with { Shield = itemId },
        "head" => equipment with { Head = itemId },
        "armor" => equipment with { Armor = itemId },
        "accessory" => equipment with { Accessory = itemId },
        _ => throw new ArgumentException($"Unknown equipment slot '{slot}'.", nameof(slot)),
    };

    /// <summary>
    /// Clamps Hp/Tp to the derived MaxHp/MaxTp of the POST-equipment state
    /// (min(old, newMax) — the <see cref="ClassChange.Change"/> precedent:
    /// never heals above the new max, caps down when the max drops). Derive's
    /// catalog rejections (an unknown class/equipment id — including a corrupt
    /// id in ANOTHER slot) propagate unchanged (all-or-nothing).
    /// </summary>
    private static Character ClampToPools(Character c)
    {
        DerivedStats stats = Progression.Derive(c);
        return c with
        {
            Hp = Math.Min(c.Hp, stats.MaxHp),
            Tp = Math.Min(c.Tp, stats.MaxTp),
        };
    }

    /// <summary>
    /// The index of <paramref name="id"/> in <paramref name="party"/>'s ACTIVE
    /// list, or -1 when the id matches no active member (the reserves are NOT
    /// matched — the active-only scope, the file header). The callers turn the
    /// miss into the ArgumentException naming the id.
    /// </summary>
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

    /// <summary>
    /// <see cref="ActiveIndex"/> + the miss throw (the PartyOps IndexOfId
    /// idiom): an unknown member id throws ArgumentException NAMING the id.
    /// </summary>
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