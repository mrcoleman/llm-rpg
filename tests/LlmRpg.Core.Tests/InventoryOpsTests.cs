using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

// Suite for the inventory rules (T2.3, spec A.7 §5.2 inventory line): the
// pure InventoryOps — gold/shard add & spend round-trips with the
// negative/insufficient guards, AddItems stack merge by item_id (2+3 → 5,
// existing stacks keep their position, newly-seen ids append, duplicate ids
// within one call also merge), partial and full RemoveItem, the unknown-id
// (KeyNotFoundException) and qty ≤ 0 (ArgumentOutOfRangeException) throws,
// ApplyRewards applying all three parts, and the immutability contract — the
// INPUT InventoryFile (item-stack list included) survives untouched after
// EVERY op, including the throwing ones. Throw convention (decided): ops
// THROW on insufficient/negative amounts (no HasGold-style pre-check).
// Fixtures: hand-built InventoryFiles in the SaveRepositoryTests SampleInventory
// style (Gold 137 / AmberShards 12 / a few stacks) using REAL catalog ids so
// ItemCatalog.ById validation passes (potion_minor_heal, bone_dust,
// training_sword, amber_ruby, copper_ring). Values are pinned independently of
// the implementation (§9/D7 — invariants and bounds, no magic formula outputs).

/// <summary>
/// Suite for <see cref="InventoryOps"/> (T2.3, spec A.7 §5.2): the gold/shard
/// add &amp; spend round-trips + guards, the AddItems stack merge + id/qty
/// validation, the RemoveItem partial/full removal + guards, the ApplyRewards
/// three-part application, and the input-unchanged contract after every op.
/// </summary>
public static class InventoryOpsTests
{
    // Fixture gold/shards, pinned independently of the implementation (the
    // SaveRepositoryTests SampleInventory shape).
    private const int SampleGold = 137;
    private const int SampleShards = 12;

    public static void Run()
    {
        GoldAddSpendRoundTripAndGuards();
        ShardsAddSpendRoundTripAndGuards();
        AddItemsMergesStacksByItemId();
        AddItemsRejectsUnknownIdsAndNonPositiveQuantities();
        RemoveItemPartialFullAndGuards();
        ApplyRewardsAppliesAllThreeParts();
        EveryOpLeavesTheInputInventoryFileUntouched();
    }

    /// <summary>
    /// Gold: AddGold raises the gold (stacks + input untouched), AddGold(0) is
    /// a no-op, AddGold(negative) throws; SpendGold round-trips an AddGold,
    /// SpendGold(0) is a no-op, SpendGold(negative) throws, SpendGold(more
    /// than held) throws InvalidOperationException naming the held amount, and
    /// SpendGold(exactly the held amount) empties the gold.
    /// </summary>
    private static void GoldAddSpendRoundTripAndGuards()
    {
        InventoryFile inv = SampleInventory();
        const string at = "gold";

        // AddGold raises the gold; stacks and the input survive.
        InventoryFile beforeAdd = Snapshot(inv);
        InventoryFile added = InventoryOps.AddGold(inv, 50);
        Checks.Equal(SampleGold + 50, added.Gold, $"{at}: AddGold(50) raises the gold");
        Checks.Equal(SampleShards, added.AmberShards, $"{at}: AddGold keeps the amber shards");
        Checks.True(added.Items.SequenceEqual(inv.Items), $"{at}: AddGold keeps the item stacks");
        Checks.True(!ReferenceEquals(added.Items, inv.Items), $"{at}: AddGold builds a NEW items list");
        CheckUnchanged(beforeAdd, inv, $"{at}: AddGold left the input untouched");

        // AddGold(0) is a no-op — an equal new file.
        InventoryFile zeroAdd = InventoryOps.AddGold(inv, 0);
        Checks.Equal(inv.Gold, zeroAdd.Gold, $"{at}: AddGold(0) is a no-op on gold");
        Checks.True(zeroAdd.Items.SequenceEqual(inv.Items), $"{at}: AddGold(0) keeps the stacks");

        // AddGold(negative) throws and changes nothing.
        InventoryFile beforeNeg = Snapshot(inv);
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => InventoryOps.AddGold(inv, -1)),
            $"{at}: AddGold(negative) throws ArgumentOutOfRangeException");
        CheckUnchanged(beforeNeg, inv, $"{at}: AddGold(negative) left the input untouched");

        // SpendGold round-trips: AddGold then SpendGold returns to the start.
        InventoryFile beforeSpend = Snapshot(added);
        InventoryFile spent = InventoryOps.SpendGold(added, 50);
        Checks.Equal(SampleGold, spent.Gold, $"{at}: SpendGold(50) after AddGold(50) round-trips the gold");
        CheckUnchanged(beforeSpend, added, $"{at}: SpendGold left the input untouched");

        // SpendGold(0) is a no-op.
        InventoryFile zeroSpend = InventoryOps.SpendGold(added, 0);
        Checks.Equal(added.Gold, zeroSpend.Gold, $"{at}: SpendGold(0) is a no-op");

        // SpendGold(negative) throws.
        InventoryFile beforeNegSpend = Snapshot(added);
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => InventoryOps.SpendGold(added, -5)),
            $"{at}: SpendGold(negative) throws ArgumentOutOfRangeException");
        CheckUnchanged(beforeNegSpend, added, $"{at}: SpendGold(negative) left the input untouched");

        // SpendGold(more than held) throws InvalidOperationException naming the held amount.
        InventoryFile beforeOver = Snapshot(added);
        ThrowsNaming<InvalidOperationException>(
            () => InventoryOps.SpendGold(added, added.Gold + 1),
            added.Gold.ToString(),
            $"{at}: SpendGold(more than held)");
        CheckUnchanged(beforeOver, added, $"{at}: SpendGold(insufficient) left the input untouched");

        // SpendGold(exactly the held amount) is allowed → gold 0.
        InventoryFile emptied = InventoryOps.SpendGold(added, added.Gold);
        Checks.Equal(0, emptied.Gold, $"{at}: SpendGold(exactly held) empties the gold");
    }

    /// <summary>
    /// Amber shards: the same round-trip + guards as gold, on
    /// <see cref="InventoryFile.AmberShards"/>.
    /// </summary>
    private static void ShardsAddSpendRoundTripAndGuards()
    {
        InventoryFile inv = SampleInventory();
        const string at = "shards";

        // AddShards raises the shards; gold and stacks survive.
        InventoryFile beforeAdd = Snapshot(inv);
        InventoryFile added = InventoryOps.AddShards(inv, 8);
        Checks.Equal(SampleShards + 8, added.AmberShards, $"{at}: AddShards(8) raises the amber shards");
        Checks.Equal(SampleGold, added.Gold, $"{at}: AddShards keeps the gold");
        Checks.True(added.Items.SequenceEqual(inv.Items), $"{at}: AddShards keeps the item stacks");
        CheckUnchanged(beforeAdd, inv, $"{at}: AddShards left the input untouched");

        // AddShards(0) is a no-op.
        InventoryFile zeroAdd = InventoryOps.AddShards(inv, 0);
        Checks.Equal(inv.AmberShards, zeroAdd.AmberShards, $"{at}: AddShards(0) is a no-op");

        // AddShards(negative) throws.
        InventoryFile beforeNeg = Snapshot(inv);
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => InventoryOps.AddShards(inv, -1)),
            $"{at}: AddShards(negative) throws ArgumentOutOfRangeException");
        CheckUnchanged(beforeNeg, inv, $"{at}: AddShards(negative) left the input untouched");

        // SpendShards round-trips.
        InventoryFile beforeSpend = Snapshot(added);
        InventoryFile spent = InventoryOps.SpendShards(added, 8);
        Checks.Equal(SampleShards, spent.AmberShards, $"{at}: SpendShards(8) after AddShards(8) round-trips");
        CheckUnchanged(beforeSpend, added, $"{at}: SpendShards left the input untouched");

        // SpendShards(negative) throws.
        InventoryFile beforeNegSpend = Snapshot(added);
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => InventoryOps.SpendShards(added, -3)),
            $"{at}: SpendShards(negative) throws ArgumentOutOfRangeException");
        CheckUnchanged(beforeNegSpend, added, $"{at}: SpendShards(negative) left the input untouched");

        // SpendShards(more than held) throws InvalidOperationException naming the held amount.
        InventoryFile beforeOver = Snapshot(added);
        ThrowsNaming<InvalidOperationException>(
            () => InventoryOps.SpendShards(added, added.AmberShards + 1),
            added.AmberShards.ToString(),
            $"{at}: SpendShards(more than held)");
        CheckUnchanged(beforeOver, added, $"{at}: SpendShards(insufficient) left the input untouched");

        // SpendShards(exactly the held amount) is allowed → shards 0.
        InventoryFile emptied = InventoryOps.SpendShards(added, added.AmberShards);
        Checks.Equal(0, emptied.AmberShards, $"{at}: SpendShards(exactly held) empties the shards");
    }

    /// <summary>
    /// AddItems merges stacks by item_id: an existing id sums its qty and
    /// keeps its position, a newly-seen id appends, duplicate ids WITHIN one
    /// call merge (2+3 → 5), and an empty list is a no-op. Gold/shards are
    /// untouched and the input survives every case.
    /// </summary>
    private static void AddItemsMergesStacksByItemId()
    {
        // (a) Existing id merges (2+3 → 5) keeping its position; new id appends.
        InventoryFile inv = SampleInventory(); // potion_minor_heal:3, bone_dust:2, training_sword:1
        InventoryFile before = Snapshot(inv);

        InventoryFile merged = InventoryOps.AddItems(inv,
        [
            new InventoryItem("bone_dust", 3),   // existing 2 → 5, keeps position (index 1)
            new InventoryItem("amber_ruby", 1),  // new → appends at the end
        ]);

        Checks.Equal("bone_dust", merged.Items[1].ItemId, "the merge keeps the existing stack's position");
        Checks.Equal(5, merged.Items[1].Qty, "existing stack 2 + added 3 = 5");
        Checks.Equal("amber_ruby", merged.Items[^1].ItemId, "a newly-seen id appends");
        Checks.Equal(1, merged.Items[^1].Qty, "the appended stack carries its qty");
        Checks.Equal(SampleGold, merged.Gold, "AddItems keeps the gold");
        Checks.Equal(SampleShards, merged.AmberShards, "AddItems keeps the amber shards");
        Checks.True(!ReferenceEquals(merged.Items, inv.Items), "AddItems builds a NEW items list");
        CheckUnchanged(before, inv, "AddItems left the input untouched");

        // (b) Duplicate ids WITHIN the input list also merge (2 + 3 → 5).
        InventoryFile empty = new(Gold: 0, AmberShards: 0, Items: []);
        InventoryFile dup = InventoryOps.AddItems(empty,
        [
            new InventoryItem("bone_dust", 2),
            new InventoryItem("bone_dust", 3),
        ]);
        Checks.Equal(1, dup.Items.Count, "duplicate ids within the input merge into one stack");
        Checks.Equal("bone_dust", dup.Items[0].ItemId, "the merged stack is bone_dust");
        Checks.Equal(5, dup.Items[0].Qty, "2 + 3 = 5 in one call");

        // (c) An empty items list is a no-op (an equal new file).
        InventoryFile noop = InventoryOps.AddItems(inv, []);
        Checks.Equal(inv.Gold, noop.Gold, "an empty items list keeps the gold");
        Checks.Equal(inv.AmberShards, noop.AmberShards, "an empty items list keeps the shards");
        Checks.True(noop.Items.SequenceEqual(inv.Items), "an empty items list keeps the stacks");
    }

    /// <summary>
    /// AddItems validation: an unknown id throws KeyNotFoundException (naming
    /// the id), the "gold"/"shards" pseudo-ids are NOT catalog ids (they throw
    /// too), a list mixing valid and unknown ids throws and changes nothing,
    /// and a qty ≤ 0 throws ArgumentOutOfRangeException. The input survives
    /// every rejected call.
    /// </summary>
    private static void AddItemsRejectsUnknownIdsAndNonPositiveQuantities()
    {
        InventoryFile inv = SampleInventory();
        InventoryFile before = Snapshot(inv);

        // Unknown id → KeyNotFoundException naming the id.
        ThrowsNaming<KeyNotFoundException>(
            () => InventoryOps.AddItems(inv, [new InventoryItem("no_such_item", 1)]),
            "no_such_item",
            "AddItems(unknown id)");
        CheckUnchanged(before, inv, "AddItems(unknown id) left the input untouched");

        // "gold"/"shards" are currencies, NOT catalog ids → they throw here too.
        Checks.True(Throws<KeyNotFoundException>(
            () => InventoryOps.AddItems(inv, [new InventoryItem("gold", 1)])),
            "AddItems(\"gold\") throws — gold is a currency, not a catalog id");
        Checks.True(Throws<KeyNotFoundException>(
            () => InventoryOps.AddItems(inv, [new InventoryItem("shards", 1)])),
            "AddItems(\"shards\") throws — shards is a currency, not a catalog id");

        // A list with one unknown id among valid entries throws and changes nothing.
        Checks.True(Throws<KeyNotFoundException>(
            () => InventoryOps.AddItems(inv,
            [
                new InventoryItem("bone_dust", 1),
                new InventoryItem("not_an_item", 1),
            ])),
            "AddItems(valid + unknown id) throws KeyNotFoundException");
        CheckUnchanged(before, inv, "AddItems(valid + unknown) left the input untouched");

        // qty ≤ 0 → ArgumentOutOfRangeException (0 and negative).
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => InventoryOps.AddItems(inv, [new InventoryItem("bone_dust", 0)])),
            "AddItems(qty 0) throws ArgumentOutOfRangeException");
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => InventoryOps.AddItems(inv, [new InventoryItem("bone_dust", -2)])),
            "AddItems(negative qty) throws ArgumentOutOfRangeException");
        CheckUnchanged(before, inv, "AddItems(bad qty) left the input untouched");
    }

    /// <summary>
    /// RemoveItem: a partial removal reduces the stack (it stays), a full
    /// removal drops the stack; removing more than held (or an id not held)
    /// throws InvalidOperationException WITHOUT partially removing; qty ≤ 0
    /// throws ArgumentOutOfRangeException; an unknown id throws
    /// KeyNotFoundException. The input survives every case.
    /// </summary>
    private static void RemoveItemPartialFullAndGuards()
    {
        InventoryFile inv = SampleInventory(); // bone_dust:2, training_sword:1, …
        InventoryFile pristine = Snapshot(inv);

        // Partial removal: bone_dust 2 → remove 1 → 1 left, the stack stays.
        InventoryFile partial = InventoryOps.RemoveItem(inv, "bone_dust", 1);
        Checks.Equal(1, FindStack(partial.Items, "bone_dust")?.Qty, "partial removal leaves the remainder");
        Checks.Equal(inv.Items.Count, partial.Items.Count, "partial removal keeps the stack count");
        Checks.Equal(SampleGold, partial.Gold, "RemoveItem keeps the gold");
        CheckUnchanged(pristine, inv, "RemoveItem(partial) left the input untouched");

        // Full removal: training_sword 1 → remove 1 → the stack is dropped.
        InventoryFile full = InventoryOps.RemoveItem(inv, "training_sword", 1);
        Checks.True(FindStack(full.Items, "training_sword") is null, "full removal drops the stack");
        Checks.Equal(inv.Items.Count - 1, full.Items.Count, "full removal shrinks the stack list");
        CheckUnchanged(pristine, inv, "RemoveItem(full) left the input untouched");

        // Insufficient: remove more than held → InvalidOperationException, no partial removal.
        int boneDust = FindStack(inv.Items, "bone_dust")?.Qty ?? 0;
        ThrowsNaming<InvalidOperationException>(
            () => InventoryOps.RemoveItem(inv, "bone_dust", boneDust + 1),
            boneDust.ToString(),
            "RemoveItem(more than held)");
        Checks.Equal(boneDust, FindStack(inv.Items, "bone_dust")?.Qty,
            "a rejected removal did NOT partially remove the stack");
        CheckUnchanged(pristine, inv, "RemoveItem(insufficient) left the input untouched");

        // Removing an id the inventory does not hold → insufficient (held 0).
        Checks.True(Throws<InvalidOperationException>(
            () => InventoryOps.RemoveItem(inv, "amber_ruby", 1)),
            "RemoveItem(id not held) throws InvalidOperationException");

        // qty ≤ 0 → ArgumentOutOfRangeException.
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => InventoryOps.RemoveItem(inv, "bone_dust", 0)),
            "RemoveItem(qty 0) throws ArgumentOutOfRangeException");
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => InventoryOps.RemoveItem(inv, "bone_dust", -1)),
            "RemoveItem(negative qty) throws ArgumentOutOfRangeException");

        // Unknown id → KeyNotFoundException naming the id.
        ThrowsNaming<KeyNotFoundException>(
            () => InventoryOps.RemoveItem(inv, "no_such_item", 1),
            "no_such_item",
            "RemoveItem(unknown id)");

        // The input survived every op above (including the rejects).
        CheckUnchanged(pristine, inv, "RemoveItem guards left the input untouched");
    }

    /// <summary>
    /// ApplyRewards applies gold + shards + items in one call (merging item
    /// stacks), an empty items list is fine, and each guard (negative gold /
    /// negative shards / unknown item id) throws and leaves the input
    /// untouched — the reward is all-or-nothing.
    /// </summary>
    private static void ApplyRewardsAppliesAllThreeParts()
    {
        InventoryFile inv = SampleInventory();
        const string at = "rewards";
        InventoryFile before = Snapshot(inv);

        InventoryFile rewarded = InventoryOps.ApplyRewards(inv,
            gold: 100,
            shards: 8,
            items:
            [
                new InventoryItem("bone_dust", 3),   // existing 2 → 5
                new InventoryItem("amber_ruby", 1),  // new → appends
            ]);

        Checks.Equal(SampleGold + 100, rewarded.Gold, $"{at}: ApplyRewards adds the gold");
        Checks.Equal(SampleShards + 8, rewarded.AmberShards, $"{at}: ApplyRewards adds the amber shards");
        Checks.Equal(5, FindStack(rewarded.Items, "bone_dust")?.Qty, $"{at}: ApplyRewards merges the item stack");
        Checks.Equal(1, FindStack(rewarded.Items, "amber_ruby")?.Qty, $"{at}: ApplyRewards appends the new stack");
        Checks.Equal(3, FindStack(rewarded.Items, "potion_minor_heal")?.Qty,
            $"{at}: ApplyRewards keeps the untouched stack");
        CheckUnchanged(before, inv, $"{at}: ApplyRewards left the input untouched");

        // An empty items list is fine (gold + shards still apply).
        InventoryFile currencyOnly = InventoryOps.ApplyRewards(inv, gold: 10, shards: 2, items: []);
        Checks.Equal(SampleGold + 10, currencyOnly.Gold, $"{at}: ApplyRewards with no items still adds gold");
        Checks.Equal(SampleShards + 2, currencyOnly.AmberShards, $"{at}: ApplyRewards with no items still adds shards");
        Checks.True(currencyOnly.Items.SequenceEqual(inv.Items), $"{at}: ApplyRewards with no items keeps the stacks");

        // Guards: negative gold / shards / unknown item id throw; nothing changes.
        InventoryFile beforeGuard = Snapshot(inv);
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => InventoryOps.ApplyRewards(inv, gold: -1, shards: 0, items: [])),
            $"{at}: ApplyRewards(negative gold) throws");
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => InventoryOps.ApplyRewards(inv, gold: 0, shards: -1, items: [])),
            $"{at}: ApplyRewards(negative shards) throws");
        Checks.True(Throws<KeyNotFoundException>(
            () => InventoryOps.ApplyRewards(inv, gold: 0, shards: 0, items: [new InventoryItem("no_such_item", 1)])),
            $"{at}: ApplyRewards(unknown item id) throws");
        CheckUnchanged(beforeGuard, inv, $"{at}: the rejected rewards left the input untouched");
    }

    /// <summary>
    /// The immutability contract end to end: every op (AddGold, SpendGold,
    /// AddShards, SpendShards, AddItems, RemoveItem, ApplyRewards) returns a
    /// new file and leaves the INPUT InventoryFile (item-stack list included)
    /// exactly as it was. The walkthrough result is internally consistent.
    /// </summary>
    private static void EveryOpLeavesTheInputInventoryFileUntouched()
    {
        // `current` accumulates the results; for each op `input` is the file
        // the op RECEIVES, `before` its snapshot — the unchanged check always
        // compares the snapshot against `input` (never the result).
        InventoryFile current = SampleInventory();
        InventoryFile input = current;
        InventoryFile before;

        before = Snapshot(input);
        current = InventoryOps.AddGold(input, 10);
        CheckUnchanged(before, input, "AddGold left the input untouched");

        input = current;
        before = Snapshot(input);
        current = InventoryOps.SpendGold(input, 5);
        CheckUnchanged(before, input, "SpendGold left the input untouched");

        input = current;
        before = Snapshot(input);
        current = InventoryOps.AddShards(input, 3);
        CheckUnchanged(before, input, "AddShards left the input untouched");

        input = current;
        before = Snapshot(input);
        current = InventoryOps.SpendShards(input, 1);
        CheckUnchanged(before, input, "SpendShards left the input untouched");

        input = current;
        before = Snapshot(input);
        current = InventoryOps.AddItems(input,
        [
            new InventoryItem("bone_dust", 1),
            new InventoryItem("amber_ruby", 2),
        ]);
        CheckUnchanged(before, input, "AddItems left the input untouched");

        input = current;
        before = Snapshot(input);
        current = InventoryOps.RemoveItem(input, "bone_dust", 1);
        CheckUnchanged(before, input, "RemoveItem left the input untouched");

        input = current;
        before = Snapshot(input);
        current = InventoryOps.ApplyRewards(input, gold: 5, shards: 1, items: [new InventoryItem("copper_ring", 1)]);
        CheckUnchanged(before, input, "ApplyRewards left the input untouched");

        // The accumulated result is internally consistent.
        Checks.Equal(SampleGold + 10 - 5 + 5, current.Gold, "the walkthrough gold is consistent");
        Checks.Equal(SampleShards + 3 - 1 + 1, current.AmberShards, "the walkthrough amber shards are consistent");
        Checks.Equal(1, FindStack(current.Items, "copper_ring")?.Qty, "the walkthrough added the reward stack");
    }

    // ---- Fixtures & helpers ----

    /// <summary>
    /// A hand-built inventory fixture (the SaveRepositoryTests SampleInventory
    /// pattern) using REAL catalog ids so <see cref="Dungeons.ItemCatalog.ById"/>
    /// validation passes: Gold 137 / AmberShards 12 and three stacks
    /// (potion_minor_heal:3, bone_dust:2, training_sword:1).
    /// </summary>
    private static InventoryFile SampleInventory() => new(
        Gold: SampleGold,
        AmberShards: SampleShards,
        Items:
        [
            new InventoryItem("potion_minor_heal", 3),
            new InventoryItem("bone_dust", 2),
            new InventoryItem("training_sword", 1),
        ]);

    /// <summary>
    /// A copy of <paramref name="inv"/> for the unchanged checks: NEW lists
    /// holding the same (immutable) InventoryItem records — an op that mutated
    /// the input's items list in place would diverge from this snapshot.
    /// </summary>
    private static InventoryFile Snapshot(InventoryFile inv) => new(
        Gold: inv.Gold,
        AmberShards: inv.AmberShards,
        Items: inv.Items.ToList());

    /// <summary>
    /// Asserts <paramref name="actual"/> still holds exactly the gold, shards
    /// and item stacks of <paramref name="expected"/> (counts + element-wise
    /// record equality).
    /// </summary>
    private static void CheckUnchanged(InventoryFile expected, InventoryFile actual, string what)
    {
        Checks.Equal(expected.Gold, actual.Gold, $"{what}: gold");
        Checks.Equal(expected.AmberShards, actual.AmberShards, $"{what}: amber shards");
        Checks.Equal(expected.Items.Count, actual.Items.Count, $"{what}: item stack count");
        for (int i = 0; i < expected.Items.Count && i < actual.Items.Count; i++)
        {
            Checks.Equal(expected.Items[i], actual.Items[i], $"{what}: item stack [{i}]");
        }
    }

    /// <summary>The stack with <paramref name="id"/> in <paramref name="stacks"/>, or null.</summary>
    private static InventoryItem? FindStack(IReadOnlyList<InventoryItem> stacks, string id) =>
        stacks.FirstOrDefault(s => s.ItemId == id);

    /// <summary>True when <paramref name="action"/> throws <typeparamref name="TException"/>.</summary>
    private static bool Throws<TException>(Action action) where TException : Exception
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
    }

    /// <summary>
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message contains <paramref name="expectedInMessage"/>; a missing
    /// throw or a different exception type is recorded as a failure (never
    /// crashes the suite run).
    /// </summary>
    private static void ThrowsNaming<TException>(Action action, string expectedInMessage, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
        }
        catch (TException ex)
        {
            Checks.True(ex.Message.Contains(expectedInMessage, StringComparison.Ordinal),
                $"{what}: the message names \"{expectedInMessage}\" (got: {ex.Message})");
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }
}
