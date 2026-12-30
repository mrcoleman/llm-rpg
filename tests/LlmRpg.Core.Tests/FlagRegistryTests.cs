using System.Text.Json;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for the flag registry (M4 T1.1, spec D4 — §11.2/§13.2/§13.7/§6.2):
// the snake_case name-rule accept/reject set, the reserved castle_variant
// detection, Declared over StubArcGenerator arcs (DERIVED — the expected
// union is computed from the arc itself, never pinned), Lore = fired −
// declared on hand-built fixtures, DuplicateNames catching a cross-quest
// collision AND an intra-list duplicate (ordinal), and purity — every op
// leaves its inputs untouched (the STJ re-serialize comparison, the
// CampaignModelsTests pattern for list-holding records).

/// <summary>
/// Suite for <see cref="FlagRegistry"/> (M4 T1.1): the name rules, the
/// reserved-flag rule, the declared/lore derivations, the campaign-wide
/// uniqueness check, and purity.
/// </summary>
public static class FlagRegistryTests
{
    public static void Run()
    {
        NameRuleAcceptsSnakeCaseAndRejectsViolations();
        ReservedFlagDetectedAlone();
        DeclaredCoversEveryStubQuestFlag();
        LoreIsFiredMinusDeclared();
        DuplicateNamesCatchCrossQuestAndIntraListCollisions();
        EveryOpLeavesItsInputsUntouched();
    }

    /// <summary>
    /// The hand-built fixture arc: two quests — a story quest (flags
    /// signal_lit + warden_slain) and a side quest (flag lantern_relit).
    /// The names are fixture-local; the stub-arc tests derive theirs.
    /// </summary>
    private static StoryArcFile BuildFixtureArc() => new(
        "ramparts",
        [
            new Quest(
                Id: "q_signal_fire",
                Title: "The Signal Fire",
                Description: "Rekindle the beacon on Hollow Hill.",
                Kind: "story",
                Giver: "castle_ruler",
                Dungeon: "dg_crypt_01",
                Flags:
                [
                    new FlagDecl("signal_lit", FlagPurpose.Monster, "the hill warden is slain"),
                    new FlagDecl("warden_slain", FlagPurpose.Chest, "the warden's chest is opened"),
                ],
                Reward: new QuestReward(60, []),
                BossId: null,
                Status: "active",
                Visible: true,
                Floors: 2),
            new Quest(
                Id: "q_lanterns",
                Title: "Lanterns of the Wayshrine",
                Description: "Relight the shrine lanterns.",
                Kind: "side",
                Giver: "barkeep",
                Dungeon: "dg_ember_01",
                Flags: [new FlagDecl("lantern_relit", FlagPurpose.Door, "the shrine door is opened")],
                Reward: new QuestReward(25, []),
                BossId: null,
                Status: "hidden",
                Visible: false,
                Floors: 1),
        ]);

    /// <summary>
    /// The D4 name rule ^[a-z0-9]+(_[a-z0-9]+)*$ (§13.7 "snake_case
    /// flags"): the card's accept/reject set — rubies_recovered ✓, Rubies ✗,
    /// _lead ✗, a__b ✗, "" ✗ — plus the obvious shape violations (trailing
    /// underscore, spaces, hyphens). castle_variant is a VALID name here;
    /// its reservedness is the separate IsReserved rule.
    /// </summary>
    private static void NameRuleAcceptsSnakeCaseAndRejectsViolations()
    {
        foreach (string valid in new[]
        {
            "rubies_recovered", "heard_the_crypt_rumor", "a1_b2_c3", "lanterns",
            FlagRegistry.ReservedCastleVariant,
        })
        {
            Checks.True(FlagRegistry.IsValidName(valid),
                $"the name '{valid}' satisfies the snake_case rule (D4)");
        }

        foreach (string invalid in new[]
        {
            "Rubies", "_lead", "lead_", "a__b", "", "rubies recovered", "rubies-recovered",
        })
        {
            Checks.True(!FlagRegistry.IsValidName(invalid),
                $"the name '{invalid}' violates the snake_case rule (D4)");
        }
    }

    /// <summary>
    /// The reserved rule (D4 / §6.2): castle_variant ONLY — the constant
    /// reads "castle_variant", the name is reserved, and near-misses
    /// (prefixes/suffixes/substrings of it) are not.
    /// </summary>
    private static void ReservedFlagDetectedAlone()
    {
        Checks.Equal("castle_variant", FlagRegistry.ReservedCastleVariant,
            "the reserved constant is \"castle_variant\"");
        Checks.True(FlagRegistry.IsReserved(FlagRegistry.ReservedCastleVariant),
            "castle_variant is reserved");

        foreach (string notReserved in new[]
        {
            "rubies_recovered", "castle", "castle_variant_x", "variant_castle", "",
        })
        {
            Checks.True(!FlagRegistry.IsReserved(notReserved),
                $"the name '{notReserved}' is not reserved");
        }
    }

    /// <summary>
    /// Declared over StubArcGenerator arcs — DERIVED, never pinned: the
    /// expected union is computed from the arc itself (quest order, flag
    /// order, deduped ordinal — the documented rule), so every quest's
    /// flags are covered for whatever the seeded generator produced.
    /// </summary>
    private static void DeclaredCoversEveryStubQuestFlag()
    {
        for (int seed = 0; seed < 5; seed++)
        {
            long seedValue = seed * 6151 + 33;
            StoryArcFile arc = new StubArcGenerator().Generate(new ArcRequest("Test Campaign", seedValue, null));
            string ctx = $"seed {seedValue}";

            IReadOnlyList<string> declared = FlagRegistry.Declared(arc);

            // The expected union, derived from the arc (same rule the
            // registry documents — declaration order, deduped).
            var expected = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Quest quest in arc.Quests)
            {
                foreach (FlagDecl flag in quest.Flags)
                {
                    if (seen.Add(flag.Name))
                    {
                        expected.Add(flag.Name);
                    }
                }
            }

            // Every quest's flags are declared — and IsDeclared agrees.
            foreach (Quest quest in arc.Quests)
            {
                foreach (FlagDecl flag in quest.Flags)
                {
                    Checks.True(declared.Contains(flag.Name),
                        $"{ctx}: Declared covers quest '{quest.Id}' flag '{flag.Name}'");
                    Checks.True(FlagRegistry.IsDeclared(arc, flag.Name),
                        $"{ctx}: IsDeclared('{flag.Name}') is true for the quest's own flag");
                }
            }

            // Declaration order + dedup: element-wise equality with the
            // expected union, and no repeats inside the result.
            Checks.Equal(expected.Count, declared.Count,
                $"{ctx}: Declared holds exactly the unique names");
            for (int i = 0; i < Math.Min(expected.Count, declared.Count); i++)
            {
                Checks.Equal(expected[i], declared[i],
                    $"{ctx}: Declared[{i}] keeps declaration order");
            }
            var repeats = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in declared)
            {
                Checks.True(repeats.Add(name), $"{ctx}: Declared has no duplicate '{name}'");
            }

            // A free-form lore name (§11.2 — outside the stub's pattern
            // pool) is not declared.
            Checks.True(!FlagRegistry.IsDeclared(arc, "heard_the_crypt_rumor"),
                $"{ctx}: a free-form lore name is not declared");

            // Determinism: the same arc derives the same view.
            Checks.Equal(string.Join('|', declared), string.Join('|', FlagRegistry.Declared(arc)),
                $"{ctx}: Declared is deterministic");
        }
    }

    /// <summary>
    /// Lore = fired − declared (D4): hand-built fixture — the fired list
    /// mixes lore names, a legitimately fired declared name (§11.2's door
    /// row) and a repeated fired name (the D12 merge is union-idempotent,
    /// so the dedup is defensive). Firing order preserved; an empty or
    /// fully declared fired list derives no lore.
    /// </summary>
    private static void LoreIsFiredMinusDeclared()
    {
        StoryArcFile arc = BuildFixtureArc();

        WorldState world = new(
            Flags: ["heard_the_crypt_rumor", "signal_lit", "rubies_recovered", "heard_the_crypt_rumor"],
            Quests: [],
            Dungeons: []);

        IReadOnlyList<string> lore = FlagRegistry.Lore(world, arc);
        Checks.Equal(2, lore.Count, "Lore holds the fired names minus the declared one");
        Checks.Equal("heard_the_crypt_rumor", lore[0], "Lore keeps the firing order");
        Checks.Equal("rubies_recovered", lore[1], "Lore keeps the firing order");
        foreach (string name in lore)
        {
            Checks.True(!FlagRegistry.IsDeclared(arc, name),
                $"the lore name '{name}' is not declared");
        }

        Checks.Equal(0, FlagRegistry.Lore(new WorldState([], [], []), arc).Count,
            "no fired flags derive no lore");
        Checks.Equal(0, FlagRegistry.Lore(new WorldState(["signal_lit", "lantern_relit"], [], []), arc).Count,
            "a fully declared fired list derives no lore");
    }

    /// <summary>
    /// The campaign-wide uniqueness check (D4): a candidate colliding with
    /// a DECLARED name of another quest (the cross-quest collision — one
    /// firing must never tick two checklists), a candidate repeated within
    /// the list, both at once (collision order, deduped), clean candidates
    /// reporting nothing, and the ordinal rule (a case variant of a
    /// declared name does NOT collide).
    /// </summary>
    private static void DuplicateNamesCatchCrossQuestAndIntraListCollisions()
    {
        StoryArcFile arc = BuildFixtureArc(); // declares signal_lit, warden_slain, lantern_relit

        IReadOnlyList<string> crossQuest = FlagRegistry.DuplicateNames(arc, ["warden_slain", "fresh_flag"]);
        Checks.Equal(1, crossQuest.Count, "exactly the colliding candidate is reported");
        Checks.Equal("warden_slain", crossQuest[0], "the cross-quest collision is the reported name");

        IReadOnlyList<string> intraList = FlagRegistry.DuplicateNames(arc, ["fresh_flag", "fresh_flag", "other_flag"]);
        Checks.Equal(1, intraList.Count, "the intra-list duplicate is reported once");
        Checks.Equal("fresh_flag", intraList[0], "the intra-list duplicate is the reported name");

        IReadOnlyList<string> both = FlagRegistry.DuplicateNames(arc,
            ["lantern_relit", "fresh_flag", "fresh_flag", "signal_lit"]);
        Checks.Equal(3, both.Count, "declared collision + intra-list duplicate are both reported");
        Checks.Equal("lantern_relit", both[0], "the collisions keep candidate order");
        Checks.Equal("fresh_flag", both[1], "the collisions keep candidate order");
        Checks.Equal("signal_lit", both[2], "the collisions keep candidate order");

        Checks.Equal(0, FlagRegistry.DuplicateNames(arc, ["fresh_flag", "other_flag"]).Count,
            "clean candidates report nothing");
        Checks.Equal(0, FlagRegistry.DuplicateNames(arc, ["Signal_Lit"]).Count,
            "the collision check is ordinal — a case variant of a declared name passes");
    }

    /// <summary>
    /// Purity (the M1 InventoryOps pattern): every op leaves its inputs
    /// untouched — the arc, the world and the candidates serialize
    /// identically after a full exercise of the API (including the
    /// collision paths, which prove less than a clean call). List-holding
    /// records compare via STJ re-serialization (the CampaignModelsTests
    /// note).
    /// </summary>
    private static void EveryOpLeavesItsInputsUntouched()
    {
        StoryArcFile arc = BuildFixtureArc();
        WorldState world = new(
            Flags: ["heard_the_crypt_rumor", "signal_lit"],
            Quests: [new QuestEntry("q_signal_fire", "active", true, "dg_crypt_01")],
            Dungeons: [new DungeonIndexEntry("dg_crypt_01", "crypt", 2, 5, "accessible")]);
        List<string> candidates = ["warden_slain", "fresh_flag", "fresh_flag"];

        string arcBefore = JsonSerializer.Serialize(arc);
        string worldBefore = JsonSerializer.Serialize(world);
        string candidatesBefore = JsonSerializer.Serialize(candidates);

        FlagRegistry.IsValidName("rubies_recovered");
        FlagRegistry.IsReserved("castle_variant");
        FlagRegistry.Declared(arc);
        FlagRegistry.Lore(world, arc);
        FlagRegistry.IsDeclared(arc, "signal_lit");
        FlagRegistry.DuplicateNames(arc, candidates);

        Checks.Equal(arcBefore, JsonSerializer.Serialize(arc),
            "the arc survives every op untouched");
        Checks.Equal(worldBefore, JsonSerializer.Serialize(world),
            "the world survives every op untouched");
        Checks.Equal(candidatesBefore, JsonSerializer.Serialize(candidates),
            "the candidates survive DuplicateNames untouched");
    }
}
