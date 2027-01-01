using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Town;

namespace LlmRpg.Core.Tests;

// Blacksmith crafting suite (M2 T1.4, spec A.5 §10, D5): the pure
// BlacksmithOps craft/upgrade rules — recipe-table invariants, craft/upgrade
// happy paths (consume → spend → add), named-reason guards (missing input,
// unaffordable, wrong kind, unknown recipe) and determinism. Costs come from
// the Recipes table (no magic outputs); fixtures use REAL catalog ids.

public static class BlacksmithTests
{
    // Fixture gold/shards, pinned independently of the implementation (the
    // InventoryOpsTests SampleInventory pattern) — enough for every recipe
    // cost in the table individually AND for the craft → upgrade chain.
    private const int FixtureGold = 200;
    private const int FixtureShards = 10;

    /// <summary>The 5 §15.2 equipment slots — the recipe outputs are gear.</summary>
    private static readonly string[] EquipmentSlots = ["weapon", "shield", "head", "armor", "accessory"];

    /// <summary>The T1 starter gear per slot — the crafted variants improve on them.</summary>
    private static readonly (string Slot, string StarterId)[] StartersBySlot =
    [
        ("weapon", "training_sword"),
        ("shield", "wooden_shield"),
        ("head", "leather_cap"),
        ("armor", "leather_armor"),
        ("accessory", "copper_ring"),
    ];

    public static void Run()
    {
        CheckRecipeTable();
        CheckCraftHappyPath();
        CheckUpgradeHappyPath();
        CheckMissingInputThrows();
        CheckUnaffordableThrows();
        CheckWrongKindThrows();
        CheckUnknownRecipeThrows();
        CheckDeterminism();
    }

    /// <summary>Table invariants: unique ids, 2–3 recipes per kind, catalog
    /// ids resolve, costs ≥ 0, T2–T3 outputs strictly better than the T1
    /// starter, craft = materials, upgrade = base gear, shard-costed
    /// upgrades output T3+ ("rising cost").</summary>
    private static void CheckRecipeTable()
    {
        var recipes = BlacksmithOps.Recipes;
        Checks.True(recipes.Count >= 1, "the recipe table is non-empty");

        Checks.Equal(
            recipes.Count,
            recipes.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count(),
            "recipe ids unique");

        int craftCount = recipes.Count(r => r.Kind == "craft");
        int upgradeCount = recipes.Count(r => r.Kind == "upgrade");
        Checks.Between(craftCount, 2, 3, "2–3 craft recipes");
        Checks.Between(upgradeCount, 2, 3, "2–3 upgrade recipes");
        Checks.Equal(recipes.Count, craftCount + upgradeCount,
            "every recipe Kind is \"craft\" or \"upgrade\"");

        foreach (CraftRecipe recipe in recipes)
        {
            string where = $"recipe '{recipe.Id}'";

            Checks.NotNull(TryGetItem(recipe.OutputItemId),
                $"{where}: OutputItemId '{recipe.OutputItemId}' resolves in ItemCatalog");
            Checks.True(recipe.Inputs.Count >= 1, $"{where}: at least one input");
            foreach (InventoryItem input in recipe.Inputs)
            {
                Checks.NotNull(TryGetItem(input.ItemId),
                    $"{where}: input id '{input.ItemId}' resolves in ItemCatalog");
                Checks.True(input.Qty >= 1, $"{where}: input '{input.ItemId}' qty ≥ 1");
            }

            Checks.True(recipe.GoldCost >= 0, $"{where}: GoldCost ≥ 0");
            Checks.True(recipe.ShardCost >= 0, $"{where}: ShardCost ≥ 0");

            ItemDef? output = TryGetItem(recipe.OutputItemId);
            if (output is not { } item)
            {
                continue;
            }

            Checks.True(EquipmentSlots.Contains(item.Type, StringComparer.Ordinal),
                $"{where}: the output '{item.Id}' is equipment ('{item.Type}')");
            Checks.True(item.Tier is "T2" or "T3", $"{where}: the output tier is T2–T3 (got {item.Tier})");
            Checks.NotNull(item.Bonus, $"{where}: the output equipment carries a bonus");

            string starterId = StartersBySlot.FirstOrDefault(s => s.Slot == item.Type).StarterId;
            ItemDef? starter = TryGetItem(starterId ?? string.Empty);
            if (item.Bonus is { } bonus && starter?.Bonus is { } starterBonus)
            {
                Checks.True(TotalStats(bonus) > TotalStats(starterBonus),
                    $"{where}: the output '{item.Id}' total {TotalStats(bonus)} beats the T1 starter '{starter.Id}' total {TotalStats(starterBonus)}");
            }

            if (recipe.Kind == "craft")
            {
                foreach (InventoryItem input in recipe.Inputs)
                {
                    Checks.Equal("material", TryGetItem(input.ItemId)?.Type,
                        $"{where}: craft input '{input.ItemId}' is a material");
                }
            }
            else
            {
                bool hasEquipmentInput = recipe.Inputs.Any(input =>
                    TryGetItem(input.ItemId) is { } inputItem
                    && EquipmentSlots.Contains(inputItem.Type, StringComparer.Ordinal));
                Checks.True(hasEquipmentInput,
                    $"{where}: upgrade consumes an equipment item (the owned base gear)");

                if (recipe.ShardCost > 0)
                {
                    Checks.True(TierNumber(item.Tier) >= 3,
                        $"{where}: the shard-costed upgrade outputs a T3+ variant (got {item.Tier})");
                }
            }
        }

        Checks.True(recipes.Any(r => r.Kind == "upgrade" && r.ShardCost > 0),
            "at least one upgrade recipe carries a shard cost (rising cost)");
    }

    /// <summary>Craft happy path: inputs consumed by exactly their qty, output
    /// added (merged into a held stack), gold spent, input untouched.</summary>
    private static void CheckCraftHappyPath()
    {
        const string at = "Craft";
        CraftRecipe recipe = RecipeById("craft_steel_sword");

        InventoryFile inv = Fixture();
        InventoryFile before = Snapshot(inv);
        Dictionary<string, int> heldBefore = HeldByItem(inv);

        InventoryFile crafted = BlacksmithOps.Craft(inv, recipe.Id);

        Checks.Equal(FixtureGold - recipe.GoldCost, crafted.Gold,
            $"{at}: crafting spends exactly GoldCost gold");
        Checks.Equal(FixtureShards, crafted.AmberShards,
            $"{at}: a gold-only craft leaves the amber shards untouched");
        CheckInputsConsumedExactly(recipe, heldBefore, crafted, at);
        CheckOutputAdded(recipe, heldBefore, crafted, at);
        CheckUnchanged(before, inv, $"{at}: Craft left the input untouched");

        // Exact boundary: every input of craft_ironwood_shield is held at
        // exactly its qty → both stacks are consumed fully.
        CraftRecipe shieldRecipe = RecipeById("craft_ironwood_shield");
        InventoryFile exact = new(
            Gold: 40,
            AmberShards: 0,
            Items:
            [
                new InventoryItem("iron_ingot", 1),
                new InventoryItem("leather_strip", 1),
            ]);
        InventoryFile exactBefore = Snapshot(exact);

        InventoryFile shielded = BlacksmithOps.Craft(exact, shieldRecipe.Id);

        Dictionary<string, int> exactHeld = HeldByItem(exact);
        CheckInputsConsumedExactly(shieldRecipe, exactHeld, shielded, at);
        Checks.Equal(1, HeldQty(shielded, shieldRecipe.OutputItemId),
            $"{at}: the crafted output is added at the exact boundary");
        CheckUnchanged(exactBefore, exact, $"{at}: the exact-boundary craft left the input untouched");
    }

    /// <summary>Upgrade happy paths: base gear consumed (fully at qty 1,
    /// exactly 1 at qty 2), materials consumed, gold + shard costs spent,
    /// input untouched.</summary>
    private static void CheckUpgradeHappyPath()
    {
        const string at = "Upgrade";

        CraftRecipe swordUpgrade = RecipeById("upgrade_training_sword");
        InventoryFile inv = Fixture();
        InventoryFile before = Snapshot(inv);
        Dictionary<string, int> heldBefore = HeldByItem(inv);

        InventoryFile upgraded = BlacksmithOps.Upgrade(inv, swordUpgrade.Id);

        Checks.Equal(FixtureGold - swordUpgrade.GoldCost, upgraded.Gold,
            $"{at}: the upgrade spends exactly GoldCost gold");
        Checks.Equal(FixtureShards, upgraded.AmberShards,
            $"{at}: a gold-only upgrade leaves the amber shards untouched");
        CheckInputsConsumedExactly(swordUpgrade, heldBefore, upgraded, at);
        CheckOutputAdded(swordUpgrade, heldBefore, upgraded, at);
        Checks.Equal(0, HeldQty(upgraded, "training_sword"),
            $"{at}: the owned base gear stack is consumed (held 1, qty 1 → gone)");
        CheckUnchanged(before, inv, $"{at}: Upgrade(base gear) left the input untouched");

        CraftRecipe partialRecipe = RecipeById("upgrade_training_sword");
        InventoryFile partial = new(
            Gold: FixtureGold,
            AmberShards: FixtureShards,
            Items:
            [
                new InventoryItem("training_sword", 2),
                new InventoryItem("iron_ingot", 1),
            ]);
        InventoryFile partialBefore = Snapshot(partial);

        InventoryFile partiallyUpgraded = BlacksmithOps.Upgrade(partial, partialRecipe.Id);

        Checks.Equal(1, HeldQty(partiallyUpgraded, "training_sword"),
            $"{at}: a qty-2 base-gear stack keeps its remainder after consuming 1");
        Checks.Equal(0, HeldQty(partiallyUpgraded, "iron_ingot"),
            $"{at}: the material input is consumed fully");
        CheckUnchanged(partialBefore, partial, $"{at}: the partial upgrade left the input untouched");

        CraftRecipe runeUpgrade = RecipeById("upgrade_steel_sword");
        InventoryFile runeInv = Fixture();
        InventoryFile runeBefore = Snapshot(runeInv);
        Dictionary<string, int> runeHeld = HeldByItem(runeInv);

        InventoryFile runed = BlacksmithOps.Upgrade(runeInv, runeUpgrade.Id);

        Checks.Equal(FixtureGold - runeUpgrade.GoldCost, runed.Gold,
            $"{at}: the shard-costed upgrade spends exactly GoldCost gold");
        Checks.Equal(FixtureShards - runeUpgrade.ShardCost, runed.AmberShards,
            $"{at}: the shard-costed upgrade spends exactly ShardCost amber shards (rising cost)");
        CheckInputsConsumedExactly(runeUpgrade, runeHeld, runed, at);
        Checks.Equal(1, HeldQty(runed, runeUpgrade.OutputItemId),
            $"{at}: the T3 tier-up variant is added");
        CheckUnchanged(runeBefore, runeInv, $"{at}: Upgrade(shard-costed) left the input untouched");
    }

    /// <summary>Missing-input throws: InvalidOperationException NAMING THE
    /// ITEM (no partial removal); every rejected op leaves the input untouched.</summary>
    private static void CheckMissingInputThrows()
    {
        const string at = "BlacksmithOps";

        InventoryFile inv = new(
            Gold: FixtureGold,
            AmberShards: FixtureShards,
            Items:
            [
                new InventoryItem("iron_ingot", 1),
            ]);
        InventoryFile before = Snapshot(inv);
        ThrowsNaming<InvalidOperationException>(
            () => BlacksmithOps.Craft(inv, "craft_steel_sword"),
            "iron_ingot",
            $"{at}: a missing input stack throws, naming the item");
        Checks.Equal(1, HeldQty(inv, "iron_ingot"),
            $"{at}: the rejected craft did NOT partially remove the stack");
        CheckUnchanged(before, inv, $"{at}: the rejected craft left the input untouched");

        InventoryFile noBase = new(
            Gold: FixtureGold,
            AmberShards: FixtureShards,
            Items:
            [
                new InventoryItem("iron_ingot", 1),
            ]);
        InventoryFile noBaseBefore = Snapshot(noBase);
        ThrowsNaming<InvalidOperationException>(
            () => BlacksmithOps.Upgrade(noBase, "upgrade_training_sword"),
            "training_sword",
            $"{at}: an upgrade missing the base gear throws, naming the item");
        CheckUnchanged(noBaseBefore, noBase, $"{at}: the rejected upgrade left the input untouched");

        InventoryFile noDust = new(
            Gold: FixtureGold,
            AmberShards: FixtureShards,
            Items:
            [
                new InventoryItem("steel_sword", 1),
            ]);
        InventoryFile noDustBefore = Snapshot(noDust);
        ThrowsNaming<InvalidOperationException>(
            () => BlacksmithOps.Upgrade(noDust, "upgrade_steel_sword"),
            "enchanted_dust",
            $"{at}: an upgrade missing a material throws, naming the item");
        CheckUnchanged(noDustBefore, noDust, $"{at}: the rejected upgrade left the input untouched");
    }

    /// <summary>
    /// Unaffordable throws: gold below GoldCost → InvalidOperationException
    /// naming the held gold (via SpendGold); shards below ShardCost → the
    /// same on the shard-costed upgrade (via SpendShards) — with the inputs
    /// held and the other currency sufficient, so the currency guard is what
    /// fires. Every rejected op leaves the input untouched.
    /// </summary>
    private static void CheckUnaffordableThrows()
    {
        const string at = "BlacksmithOps";

        // (a) Craft: inputs held exactly, gold = GoldCost − 1 → throws
        // naming the held gold.
        CraftRecipe recipe = RecipeById("craft_steel_sword");
        InventoryItem input = recipe.Inputs[0];
        InventoryFile inv = new(
            Gold: recipe.GoldCost - 1,
            AmberShards: FixtureShards,
            Items:
            [
                new InventoryItem(input.ItemId, input.Qty),
            ]);
        InventoryFile before = Snapshot(inv);
        ThrowsNaming<InvalidOperationException>(
            () => BlacksmithOps.Craft(inv, recipe.Id),
            inv.Gold.ToString(),
            $"{at}: unaffordable gold throws, naming the held amount");
        CheckUnchanged(before, inv, $"{at}: the rejected craft left the input untouched");

        // (b) Upgrade: inputs held, gold sufficient (exactly GoldCost),
        // shards = ShardCost − 1 → throws naming the held shards — the
        // "rising cost" is enforced like any other spend.
        CraftRecipe rune = RecipeById("upgrade_steel_sword");
        InventoryFile runeInv = new(
            Gold: rune.GoldCost,
            AmberShards: rune.ShardCost - 1,
            Items:
            [
                new InventoryItem("steel_sword", 1),
                new InventoryItem("enchanted_dust", 1),
            ]);
        InventoryFile runeBefore = Snapshot(runeInv);
        ThrowsNaming<InvalidOperationException>(
            () => BlacksmithOps.Upgrade(runeInv, rune.Id),
            runeInv.AmberShards.ToString(),
            $"{at}: unaffordable shards throw, naming the held amount");
        CheckUnchanged(runeBefore, runeInv, $"{at}: the rejected upgrade left the input untouched");
    }

    /// <summary>
    /// Wrong-kind throws (D5 — one table, kind-filtered ops): an UPGRADE
    /// recipe id passed to Craft throws InvalidOperationException, and a
    /// CRAFT recipe id passed to Upgrade throws the same — each naming the
    /// recipe id; the input is untouched.
    /// </summary>
    private static void CheckWrongKindThrows()
    {
        const string at = "BlacksmithOps";
        InventoryFile inv = Fixture();
        InventoryFile before = Snapshot(inv);

        ThrowsNaming<InvalidOperationException>(
            () => BlacksmithOps.Craft(inv, "upgrade_training_sword"),
            "upgrade_training_sword",
            $"{at}: an upgrade recipe passed to Craft throws, naming the id");
        ThrowsNaming<InvalidOperationException>(
            () => BlacksmithOps.Upgrade(inv, "craft_steel_sword"),
            "craft_steel_sword",
            $"{at}: a craft recipe passed to Upgrade throws, naming the id");
        CheckUnchanged(before, inv, $"{at}: the wrong-kind rejects left the input untouched");
    }

    /// <summary>
    /// Unknown-recipe throws: an id outside the table throws
    /// KeyNotFoundException NAMING THE ID in both ops; the input is untouched.
    /// </summary>
    private static void CheckUnknownRecipeThrows()
    {
        const string at = "BlacksmithOps";
        InventoryFile inv = Fixture();
        InventoryFile before = Snapshot(inv);

        ThrowsNaming<KeyNotFoundException>(
            () => BlacksmithOps.Craft(inv, "no_such_recipe"),
            "no_such_recipe",
            $"{at}: Craft(unknown recipe id) throws, naming the id");
        ThrowsNaming<KeyNotFoundException>(
            () => BlacksmithOps.Upgrade(inv, "no_such_recipe"),
            "no_such_recipe",
            $"{at}: Upgrade(unknown recipe id) throws, naming the id");
        CheckUnchanged(before, inv, $"{at}: the unknown-recipe rejects left the input untouched");
    }

    /// <summary>
    /// Determinism (static tables + pure ops): the same input yields the
    /// same output — two independent crafts from equal fixtures produce
    /// identical gold/shards/stacks, and the craft → upgrade chain (steel_sword
    /// → runed_steel_blade) reproduces exactly; both runs leave their inputs
    /// untouched.
    /// </summary>
    private static void CheckDeterminism()
    {
        const string at = "BlacksmithOps";

        // (a) Same input → same output (craft).
        InventoryFile first = Fixture();
        InventoryFile second = Fixture();
        InventoryFile firstBefore = Snapshot(first);
        InventoryFile secondBefore = Snapshot(second);

        InventoryFile result1 = BlacksmithOps.Craft(first, "craft_steel_sword");
        InventoryFile result2 = BlacksmithOps.Craft(second, "craft_steel_sword");

        Checks.Equal(result1.Gold, result2.Gold,
            $"{at}: two crafts from equal inputs produce equal gold");
        Checks.Equal(result1.AmberShards, result2.AmberShards,
            $"{at}: two crafts from equal inputs produce equal amber shards");
        Checks.True(result1.Items.SequenceEqual(result2.Items),
            $"{at}: two crafts from equal inputs produce equal item stacks");
        CheckUnchanged(firstBefore, first, $"{at}: the first craft left its input untouched");
        CheckUnchanged(secondBefore, second, $"{at}: the second craft left its input untouched");

        // (b) The chain: craft a steel_sword, then rune it — reproduced
        // exactly from the two equal results.
        InventoryFile chain1 = BlacksmithOps.Upgrade(result1, "upgrade_steel_sword");
        InventoryFile chain2 = BlacksmithOps.Upgrade(result2, "upgrade_steel_sword");

        Checks.Equal(chain1.Gold, chain2.Gold,
            $"{at}: the craft → upgrade chain reproduces (gold)");
        Checks.Equal(chain1.AmberShards, chain2.AmberShards,
            $"{at}: the craft → upgrade chain reproduces (amber shards)");
        Checks.True(chain1.Items.SequenceEqual(chain2.Items),
            $"{at}: the craft → upgrade chain reproduces (item stacks)");
        Checks.Equal(1, HeldQty(chain1, "runed_steel_blade"),
            $"{at}: the chain ends with the T3 variant");
    }

    // ---- Fixtures & helpers ----

    /// <summary>
    /// A hand-built inventory fixture (the InventoryOpsTests SampleInventory
    /// pattern) using REAL catalog ids — enough materials for every craft and
    /// upgrade recipe, one held stack per upgrade base gear (training_sword,
    /// leather_armor, steel_sword), the shard material (enchanted_dust), and
    /// gold/shards covering every recipe cost AND the craft → upgrade chain.
    /// </summary>
    private static InventoryFile Fixture() => new(
        Gold: FixtureGold,
        AmberShards: FixtureShards,
        Items:
        [
            new InventoryItem("iron_ingot", 3),
            new InventoryItem("leather_strip", 2),
            new InventoryItem("training_sword", 1),
            new InventoryItem("leather_armor", 1),
            new InventoryItem("steel_sword", 1),
            new InventoryItem("enchanted_dust", 1),
        ]);

    /// <summary>The recipe with <paramref name="id"/> in <see cref="BlacksmithOps.Recipes"/>.</summary>
    private static CraftRecipe RecipeById(string id) =>
        BlacksmithOps.Recipes.First(r => r.Id == id);

    /// <summary>The held qty of <paramref name="id"/> in <paramref name="inv"/>, 0 when absent.</summary>
    private static int HeldQty(InventoryFile inv, string id) =>
        inv.Items.FirstOrDefault(s => s.ItemId == id)?.Qty ?? 0;

    /// <summary>Every held stack of <paramref name="inv"/> as an id → qty map (the before-snapshot).</summary>
    private static Dictionary<string, int> HeldByItem(InventoryFile inv) =>
        inv.Items.ToDictionary(s => s.ItemId, s => s.Qty, StringComparer.Ordinal);

    /// <summary>
    /// Asserts every input stack of <paramref name="recipe"/> was consumed by
    /// exactly its qty from the <paramref name="heldBefore"/> snapshot (a
    /// full stack drops to 0, a partial one keeps its remainder).
    /// </summary>
    private static void CheckInputsConsumedExactly(
        CraftRecipe recipe, Dictionary<string, int> heldBefore, InventoryFile result, string at)
    {
        foreach (InventoryItem input in recipe.Inputs)
        {
            Checks.Equal(heldBefore[input.ItemId] - input.Qty, HeldQty(result, input.ItemId),
                $"{at}: input '{input.ItemId}' is consumed by exactly its qty ({input.Qty})");
        }
    }

    /// <summary>
    /// Asserts the recipe output was added: a held stack of the output id
    /// merges with the added unit, an unheld one appends at qty 1.
    /// </summary>
    private static void CheckOutputAdded(
        CraftRecipe recipe, Dictionary<string, int> heldBefore, InventoryFile result, string at)
    {
        int expected = heldBefore.TryGetValue(recipe.OutputItemId, out int held) ? held + 1 : 1;
        Checks.Equal(expected, HeldQty(result, recipe.OutputItemId),
            $"{at}: the output '{recipe.OutputItemId}' is added (merged into a held stack)");
    }

    /// <summary>
    /// A copy of <paramref name="inv"/> for the unchanged checks: NEW lists
    /// holding the same (immutable) InventoryItem records — a BlacksmithOps
    /// call that mutated the input's items list in place would diverge from
    /// this snapshot.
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

    /// <summary>The catalog entry with <paramref name="id"/>, or null when unknown.</summary>
    private static ItemDef? TryGetItem(string id)
    {
        try
        {
            return ItemCatalog.ById(id);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The sum of the 8 stat mods — the "better bonuses" bound.</summary>
    private static int TotalStats(ItemBonus bonus) =>
        bonus.Atk + bonus.Def + bonus.Str + bonus.Vit + bonus.Int + bonus.Wis + bonus.Agi + bonus.Luc;

    /// <summary>The numeric part of a "T&lt;n&gt;" tier ("T3" → 3; -1 when unparseable).</summary>
    private static int TierNumber(string tier) =>
        int.TryParse(tier[1..], out int n) ? n : -1;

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
