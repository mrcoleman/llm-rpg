using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

// Suite for the M14 equipment rules (spec §8.3 slots, plan
// docs/plans/m14-status-equip.md T14.1): the pure EquipOps — equip moves one
// owned unit into the item's catalog-Type slot and returns the previous item
// to the inventory; unequip returns the slot's item; Hp/Tp clamp to the
// post-swap derived pools (the ClassChange min(old, newMax) precedent: never
// heals, caps down on a max-lowering swap); the active-party-only member
// scope; the throw conventions (unknown member/slot name → ArgumentException
// naming it, unknown item id → the catalog's KeyNotFoundException,
// non-equipment type / item not held / empty slot → InvalidOperationException)
// and the immutability contract (inputs untouched on success AND on every
// rejected path). Fixtures are hand-built Characters (the ProgressionTests
// MakeCharacter style) + hand-built inventories; stat assertions are DELTAS
// against Progression (the D6 computed-stats contract), never magic numbers.

/// <summary>
/// Suite for <see cref="EquipOps"/> (M14 T14.1, spec §8.3): the equip swap
/// (slot set, one unit out of the inventory, previous item back), the unequip
/// return, the stat/derived reflection through Progression, the Hp/Tp clamp
/// (never heals, caps down), the active-only member scope and every rejection
/// path — each leaving the input party/inventory untouched.
/// </summary>
public static class EquipOpsTests
{
    public static void Run()
    {
        EquipSetsTheItemSlotAndMovesOneUnit();
        EquipReturnsThePreviousItemToTheInventory();
        EquipReflectedInAttributesAndDerivedStats();
        UnequipReturnsTheItemAndClearsTheSlot();
        UnequipClampsHpDownWhenTheMaxPoolDrops();
        EquipNeverHealsAboveTheNewMax();
        UnknownMemberIdsThrowNamingTheId();
        ReservesAreNotEquippable();
        NonEquipmentItemsThrow();
        ItemsNotHeldThrow();
        UnequippingAnEmptySlotThrows();
        UnknownSlotNamesThrowNamingTheSlot();
        UnknownItemIdsThrowTheCatalogException();
        ClassRestrictionsAreEnforced();
        InputsAreUntouchedOnSuccessAndOnRejection();
    }

    private static void ClassRestrictionsAreEnforced()
    {
        Character mage = MakeMember("char_mage", null, "mage");
        PartyFile party = Party(mage);
        InventoryFile inventory = new(
            Gold: 100,
            AmberShards: 0,
            Items:
            [
                new InventoryItem("training_sword", 1),
                new InventoryItem("apprentice_staff", 1),
                new InventoryItem("leather_cap", 1),
            ]);

        ThrowsNaming<InvalidOperationException>(
            () => EquipOps.Equip(party, inventory, mage.Id, "training_sword"),
            mage.ClassId,
            "Equip(mage with sword) rejected naming the class");

        (PartyFile staffParty, InventoryFile staffInventory) =
            EquipOps.Equip(party, inventory, mage.Id, "apprentice_staff");
        Checks.Equal("apprentice_staff", staffParty.Active[0].Equipment.Weapon,
            "Equip(mage with staff) succeeds");
        Checks.Equal(0, Held(staffInventory, "apprentice_staff"),
            "Equip(mage with staff) consumes one unit");

        (PartyFile headParty, _) = EquipOps.Equip(party, inventory, mage.Id, "leather_cap");
        Checks.Equal("leather_cap", headParty.Active[0].Equipment.Head,
            "Equip(mage with class-neutral armor) succeeds");

        Character acolyte = MakeMember("char_acolyte", null, "acolyte");
        (PartyFile acolyteParty, _) =
            EquipOps.Equip(Party(acolyte), inventory, acolyte.Id, "apprentice_staff");
        Checks.Equal("apprentice_staff", acolyteParty.Active[0].Equipment.Weapon,
            "Equip(acolyte with staff) succeeds — a staff serves both classes");

        Character fighter = MakeMember("char_fighter", null, "fighter");
        ThrowsNaming<InvalidOperationException>(
            () => EquipOps.Equip(Party(fighter), inventory, fighter.Id, "apprentice_staff"),
            fighter.ClassId,
            "Equip(fighter with caster staff) rejected naming the class");
    }

    // ═══ Happy paths ═══════════════════════════════════════════════════════

    private static void EquipSetsTheItemSlotAndMovesOneUnit()
    {
        Character member = MakeMember("char_01", null);
        PartyFile party = Party(member);
        InventoryFile inventory = Inventory(trainingSwords: 2);

        (PartyFile nextParty, InventoryFile nextInventory) =
            EquipOps.Equip(party, inventory, member.Id, "training_sword");

        Checks.Equal("training_sword", nextParty.Active[0].Equipment.Weapon, "equip: weapon slot carries the item");
        Checks.Equal(1, Held(nextInventory, "training_sword"), "equip: exactly one unit left the inventory");
        Checks.Equal(0, nextParty.Reserves.Count, "equip: reserves list survives empty");
    }

    private static void EquipReturnsThePreviousItemToTheInventory()
    {
        Character member = MakeMember("char_01", new CharacterEquipment("training_sword", null, null, null, null));
        PartyFile party = Party(member);
        InventoryFile inventory = Inventory(trainingSwords: 0, steelSwords: 1);

        (PartyFile nextParty, InventoryFile nextInventory) =
            EquipOps.Equip(party, inventory, member.Id, "steel_sword");

        Checks.Equal("steel_sword", nextParty.Active[0].Equipment.Weapon, "equip swap: the new item takes the slot");
        Checks.Equal(0, Held(nextInventory, "steel_sword"), "equip swap: the new item's stack emptied");
        Checks.Equal(1, Held(nextInventory, "training_sword"), "equip swap: the previous item returned to the inventory");
    }

    private static void EquipReflectedInAttributesAndDerivedStats()
    {
        Character member = MakeMember("char_01", null);
        PartyFile party = Party(member);
        InventoryFile inventory = Inventory(trainingSwords: 1);

        CharacterAttributes before = Progression.Attributes(member);
        DerivedStats beforeStats = Progression.Derive(member);

        (PartyFile nextParty, _) = EquipOps.Equip(party, inventory, member.Id, "training_sword");
        Character equipped = nextParty.Active[0];
        CharacterAttributes after = Progression.Attributes(equipped);
        DerivedStats afterStats = Progression.Derive(equipped);

        ItemDef sword = ItemCatalog.ById("training_sword");
        Checks.Equal(before.Str + sword.Bonus!.Str, after.Str, "equip: STR carries the item bonus");
        Checks.Equal(before.Vit + sword.Bonus.Vit, after.Vit, "equip: VIT carries the item bonus");
        // The derived ATK is fed by the attribute sums only (the item's own
        // Atk mod stays a D7 placeholder the Derive formulas ignore), so the
        // assertion is directional: a Str bonus raises ATK. The exact pool
        // relationship is weight-independent in the clamp tests (two Derive
        // calls across the swap).
        Checks.True(afterStats.Atk > beforeStats.Atk, "equip: the Str bonus raises derived ATK");
    }

    private static void UnequipReturnsTheItemAndClearsTheSlot()
    {
        Character member = MakeMember("char_01", new CharacterEquipment(null, "wooden_shield", null, null, null));
        PartyFile party = Party(member);
        InventoryFile inventory = Inventory(trainingSwords: 0);

        (PartyFile nextParty, InventoryFile nextInventory) =
            EquipOps.Unequip(party, inventory, member.Id, "shield");

        Checks.True(nextParty.Active[0].Equipment.Shield is null, "unequip: the slot is cleared");
        Checks.Equal(1, Held(nextInventory, "wooden_shield"), "unequip: the item returned to the inventory");
    }

    private static void UnequipClampsHpDownWhenTheMaxPoolDrops()
    {
        // leather_armor carries Vit+1 → unequipping it drops MaxHp by 4
        // (MaxHpVitWeight). Hp starts AT the pre-unequip max: the clamp must
        // cap it down to the new max (the ClassChange min(old, newMax) rule).
        Character member = MakeMember("char_01", new CharacterEquipment(null, null, null, "leather_armor", null));
        int maxWithArmor = Progression.Derive(member).MaxHp;
        member = member with { Hp = maxWithArmor };
        PartyFile party = Party(member);
        InventoryFile inventory = Inventory(trainingSwords: 0);

        (PartyFile nextParty, _) = EquipOps.Unequip(party, inventory, member.Id, "armor");
        Character unequipped = nextParty.Active[0];
        int maxWithout = Progression.Derive(unequipped).MaxHp;

        Checks.True(maxWithout < maxWithArmor, "clamp fixture: the swap lowers MaxHp (Vit bonus leaves)");
        Checks.Equal(maxWithout, unequipped.Hp, "unequip: Hp capped down to the new max (never left above it)");
    }

    private static void EquipNeverHealsAboveTheNewMax()
    {
        // studded_leather_armor carries Vit+2 → equipping it RAISES MaxHp;
        // Hp below the old max must stay put (the op never heals).
        Character member = MakeMember("char_01", null);
        int max = Progression.Derive(member).MaxHp;
        member = member with { Hp = Math.Max(1, max - 6) };
        int hpBefore = member.Hp;
        PartyFile party = Party(member);
        InventoryFile inventory = Inventory(trainingSwords: 0, studdedArmor: 1);

        (PartyFile nextParty, _) = EquipOps.Equip(party, inventory, member.Id, "studded_leather_armor");

        Checks.Equal(hpBefore, nextParty.Active[0].Hp, "equip: Hp untouched — the op never heals to the new max");
    }

    // ═══ Rejection paths ═══════════════════════════════════════════════════

    private static void UnknownMemberIdsThrowNamingTheId()
    {
        PartyFile party = Party(MakeMember("char_01", null));
        InventoryFile inventory = Inventory(trainingSwords: 1);
        const string missing = "no_such_char";

        ThrowsNaming<ArgumentException>(
            () => EquipOps.Equip(party, inventory, missing, "training_sword"), missing,
            "Equip(unknown member id)");
        ThrowsNaming<ArgumentException>(
            () => EquipOps.Unequip(party, inventory, missing, "weapon"), missing,
            "Unequip(unknown member id)");
    }

    private static void ReservesAreNotEquippable()
    {
        Character reserve = MakeMember("char_99", null);
        PartyFile party = new PartyFile([MakeMember("char_01", null)], [reserve]);
        InventoryFile inventory = Inventory(trainingSwords: 1);

        ThrowsNaming<ArgumentException>(
            () => EquipOps.Equip(party, inventory, reserve.Id, "training_sword"), reserve.Id,
            "Equip(reserve member) — active-party-only scope");
    }

    private static void NonEquipmentItemsThrow()
    {
        PartyFile party = Party(MakeMember("char_01", null));
        InventoryFile inventory = Inventory(trainingSwords: 0, amberRuby: 1, potion: 1, ironIngot: 1);

        foreach (string id in new[] { "amber_ruby", "potion_minor_heal", "iron_ingot" })
        {
            Checks.True(Throws<InvalidOperationException>(
                () => EquipOps.Equip(party, inventory, "char_01", id)),
                $"Equip('{id}') — non-equipment type throws InvalidOperationException");
        }
    }

    private static void ItemsNotHeldThrow()
    {
        PartyFile party = Party(MakeMember("char_01", null));
        InventoryFile inventory = Inventory(trainingSwords: 0, steelSwords: 1);

        bool threw = false;
        try
        {
            EquipOps.Equip(party, inventory, "char_01", "training_sword");
        }
        catch (InvalidOperationException ex)
        {
            threw = ex.Message.Contains("0", StringComparison.Ordinal); // the message names the held amount
        }

        Checks.True(threw, "Equip(item not held) — InvalidOperationException naming the held amount");
    }

    private static void UnequippingAnEmptySlotThrows()
    {
        PartyFile party = Party(MakeMember("char_01", null));
        InventoryFile inventory = Inventory(trainingSwords: 0);

        Checks.True(Throws<InvalidOperationException>(
            () => EquipOps.Unequip(party, inventory, "char_01", "weapon")),
            "Unequip(empty slot) throws InvalidOperationException");
    }

    private static void UnknownSlotNamesThrowNamingTheSlot()
    {
        Character member = MakeMember("char_01", new CharacterEquipment(null, null, null, null, null));
        PartyFile party = Party(member);
        InventoryFile inventory = Inventory(trainingSwords: 0);
        const string badSlot = "boots";

        ThrowsNaming<ArgumentException>(
            () => EquipOps.Unequip(party, inventory, member.Id, badSlot), badSlot,
            "Unequip(unknown slot name)");
    }

    private static void UnknownItemIdsThrowTheCatalogException()
    {
        PartyFile party = Party(MakeMember("char_01", null));
        InventoryFile inventory = Inventory(trainingSwords: 1);

        Checks.True(Throws<KeyNotFoundException>(
            () => EquipOps.Equip(party, inventory, "char_01", "no_such_item")),
            "Equip(unknown item id) throws the catalog's KeyNotFoundException");
    }

    // ═══ Immutability ══════════════════════════════════════════════════════

    private static void InputsAreUntouchedOnSuccessAndOnRejection()
    {
        Character member = MakeMember("char_01", null);
        PartyFile party = Party(member);
        InventoryFile inventory = Inventory(trainingSwords: 2);

        PartyFile partyCopy = Snapshot(party);
        InventoryFile inventoryCopy = Snapshot(inventory);

        (PartyFile nextParty, InventoryFile nextInventory) =
            EquipOps.Equip(party, inventory, member.Id, "training_sword");
        CheckUnchanged(party, partyCopy, "equip: input party untouched");
        CheckUnchanged(inventory, inventoryCopy, "equip: input inventory untouched");

        PartyFile unequipInputParty = nextParty;
        InventoryFile unequipInputInventory = nextInventory;
        PartyFile unequipPartyCopy = Snapshot(unequipInputParty);
        InventoryFile unequipInventoryCopy = Snapshot(unequipInputInventory);
        (nextParty, nextInventory) =
            EquipOps.Unequip(unequipInputParty, unequipInputInventory, member.Id, "weapon");
        CheckUnchanged(unequipInputParty, unequipPartyCopy, "unequip: input party untouched");
        CheckUnchanged(unequipInputInventory, unequipInventoryCopy, "unequip: input inventory untouched");

        // A rejected op leaves its inputs untouched too.
        PartyFile rejectedParty = Party(MakeMember("char_01", null));
        InventoryFile rejectedInventory = Inventory(trainingSwords: 0);
        PartyFile rejectedPartyCopy = Snapshot(rejectedParty);
        InventoryFile rejectedInventoryCopy = Snapshot(rejectedInventory);
        Checks.True(Throws<InvalidOperationException>(
            () => EquipOps.Equip(rejectedParty, rejectedInventory, "char_01", "training_sword")),
            "rejected equip threw");
        CheckUnchanged(rejectedParty, rejectedPartyCopy, "rejected equip: input party untouched");
        CheckUnchanged(rejectedInventory, rejectedInventoryCopy, "rejected equip: input inventory untouched");
    }

    // ═══ Fixtures + helpers ════════════════════════════════════════════════

    private static Character MakeMember(string id, CharacterEquipment? equipment, string classId = "fighter") => new(
        Id: id,
        Name: "Tester",
        Race: "human",
        ClassId: classId,
        Level: 1,
        Exp: 0,
        Hp: 20,
        Tp: 5,
        Equipment: equipment ?? new CharacterEquipment(null, null, null, null, null),
        Resistances: CharacterResistances.None,
        Duty: "neutral",
        Faith: "neutral");

    private static PartyFile Party(Character member) => new([member], []);

    private static InventoryFile Inventory(
        int trainingSwords = 0, int steelSwords = 0, int studdedArmor = 0,
        int amberRuby = 0, int potion = 0, int ironIngot = 0) => new(
        Gold: 100,
        AmberShards: 0,
        Items:
        [
            .. Stack("training_sword", trainingSwords),
            .. Stack("steel_sword", steelSwords),
            .. Stack("studded_leather_armor", studdedArmor),
            .. Stack("amber_ruby", amberRuby),
            .. Stack("potion_minor_heal", potion),
            .. Stack("iron_ingot", ironIngot),
        ]);

    private static IEnumerable<InventoryItem> Stack(string id, int qty)
    {
        if (qty > 0)
        {
            yield return new InventoryItem(id, qty);
        }
    }

    private static int Held(InventoryFile inventory, string itemId) =>
        inventory.Items.FirstOrDefault(i => i.ItemId == itemId)?.Qty ?? 0;

    private static PartyFile Snapshot(PartyFile party) => new(
        [.. party.Active], [.. party.Reserves]);

    private static InventoryFile Snapshot(InventoryFile inventory) => new(
        inventory.Gold, inventory.AmberShards, [.. inventory.Items]);

    private static void CheckUnchanged(PartyFile actual, PartyFile expected, string what)
    {
        Checks.Equal(expected.Active.Count, actual.Active.Count, what + " (active count)");
        Checks.Equal(expected.Reserves.Count, actual.Reserves.Count, what + " (reserves count)");
        for (int i = 0; i < expected.Active.Count; i++)
        {
            Checks.Equal(expected.Active[i], actual.Active[i], $"{what} (active[{i}])");
        }
    }

    private static void CheckUnchanged(InventoryFile actual, InventoryFile expected, string what)
    {
        Checks.Equal(expected.Gold, actual.Gold, what + " (gold)");
        Checks.Equal(expected.AmberShards, actual.AmberShards, what + " (shards)");
        Checks.Equal(expected.Items.Count, actual.Items.Count, what + " (stack count)");
        for (int i = 0; i < expected.Items.Count; i++)
        {
            Checks.Equal(expected.Items[i], actual.Items[i], $"{what} (stack[{i}])");
        }
    }

    private static bool Throws<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
        // A wrong exception type propagates (the PartyTests precedent — the
        // suite crashes loudly on an unexpected throw instead of masking it).
    }

    private static void ThrowsNaming<TException>(Action action, string id, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
        }
        catch (TException ex)
        {
            Checks.True(ex.Message.Contains(id, StringComparison.Ordinal),
                $"{what}: the message names \"{id}\" (got: {ex.Message})");
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }
}