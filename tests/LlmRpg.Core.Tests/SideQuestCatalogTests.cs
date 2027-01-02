using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for the side-quest catalog (M4 T2.2, spec D9/D6/D3/D4/D7 — §11.3
// step 5 / §7 tavern+inn rows): the 3 static defs the CampaignFactory seeds
// into every campaign. The T2.2 card's Verify set: defs resolve (themes/
// items/givers), names snake_case + non-reserved + non-colliding vs the
// stub patterns, rewards valid (D7 — membership/non-negative). Plus the D3
// pinned-id stability (the engine-assigned id equals the pin for the fixed
// titles — against an empty arc AND a real stub arc) and the PURE/
// deterministic catalog contract (the same static instances every call).
//
// Giver ids are PINNED by M3's roster (assets/npcs.json — m3.md D6; D9 —
// verified against the shipped roster: barkeep = Gorm/Tavern,
// veteran_patron = Hesta/Tavern, inn_patron = Tam/Sunlit Inn); the test
// mirrors the ids as constants (the QuestOpsTests RulerGiverId idiom —
// NpcRoster lives in LlmRpg.Inference, so Core.Tests asserts the pin, not
// the asset load).
//
// The stub-collision check is two-layered: (a) EXHAUSTIVE — every name the
// StubArcGenerator can draw starts with one of its four pattern prefixes
// (slain_/recovered_/opened_/kindled_, including the within-quest _N
// collision suffixes, which keep the prefix), so a catalog name outside
// those prefixes can never collide campaign-wide (D4); (b) EMPIRICAL — a
// 32-seed stub-arc sweep declares no catalog name.

/// <summary>
/// Suite for <see cref="SideQuestCatalog"/> (M4 T2.2): the 3 defs resolve
/// (givers pinned by the M3 roster, themes ∈ ThemeCatalog, floors 1–4),
/// the flag names are snake_case + non-reserved + outside the stub's
/// pattern pool (exhaustive prefix argument + empirical sweep), the
/// rewards are D7-valid (fixed gold, level-1 band), the pinned ids match
/// the engine's assignment (D3), and the catalog is pure/deterministic.
/// </summary>
public static class SideQuestCatalogTests
{
    /// <summary>The quest-id shape carrying the slug (D3 — q_{slug(title)}).</summary>
    private static readonly Regex QuestIdPattern = new(@"^q_[a-z0-9]+(_[a-z0-9]+)*$", RegexOptions.Compiled);

    /// <summary>
    /// The StubArcGenerator's flag-name pattern prefixes — a test-side
    /// MIRROR of the generator's private pool (slain_{theme}_warden /
    /// recovered_{noun} / opened_{theme}_vault / kindled_{theme}_beacon —
    /// StubArcGenerator.FlagNamePatterns; the within-quest _N collision
    /// suffixes keep the prefix). Every stub-drawn name starts with one of
    /// these; a catalog name outside them cannot collide (D4).
    /// </summary>
    private static readonly string[] StubFlagPrefixes =
    [
        "slain_", "recovered_", "opened_", "kindled_",
    ];

    /// <summary>The seed sweep for the empirical stub-collision check (32 arcs).</summary>
    private const int SweepSeeds = 32;

    public static void Run()
    {
        CatalogHoldsThreePinnedDefs();      // givers pinned (M3 roster) + shape
        DefsResolveThemesTargetsAndFloors(); // D9 targets + ThemeCatalog + floors
        FlagDeclsAreValidDistinctAndPurposed(); // D4 names + the card's purposes
        FlagNamesStayOutsideStubPatternPool();   // exhaustive prefix + empirical sweep
        RewardsAreValidGoldOnly();           // D7 — non-negative gold, no items
        PinnedIdsMatchEngineAssignment();    // D3 — AssignQuestId == the pin
        CatalogIsPureDeterministic();        // same instances, no mutation
    }

    /// <summary>
    /// The catalog holds exactly the 3 pinned defs: givers
    /// barkeep/veteran_patron/inn_patron (M3's roster — assets/npcs.json,
    /// m3.md D6; D9 — each a valid snake_case side-giver per the AddQuest
    /// rule), non-empty titles, unique ids.
    /// </summary>
    private static void CatalogHoldsThreePinnedDefs()
    {
        IReadOnlyList<SideQuestDef> all = SideQuestCatalog.All;
        Checks.Equal(3, all.Count, "the catalog holds exactly 3 defs (D9)");

        string[] expectedGivers = ["barkeep", "veteran_patron", "inn_patron"];
        for (int i = 0; i < all.Count; i++)
        {
            SideQuestDef def = all[i];
            string ctx = $"def {i} ('{def.Title}')";
            Checks.Equal(expectedGivers[i], def.Giver,
                $"{ctx}: the giver id is pinned by M3's roster (assets/npcs.json)");
            Checks.True(FlagRegistry.IsValidName(def.Giver),
                $"{ctx}: the giver id satisfies the snake_case side-giver rule (AddQuest)");
            Checks.True(def.Title.Length > 0, $"{ctx}: the title is non-empty");
            Checks.NotNull(def.Id, $"{ctx}: the pinned id is present");
        }

        var ids = new HashSet<string>(all.Select(d => d.Id), StringComparer.Ordinal);
        Checks.Equal(all.Count, ids.Count, "the pinned ids are unique within the catalog");
    }

    /// <summary>
    /// The defs resolve: barkeep targets quest 1's EXISTING dungeon
    /// (ExistingQuest1 — §11.3 step 5's existing path); veteran_patron
    /// inline-creates "ember" floors 2; inn_patron inline-creates "frost"
    /// floors 1 (D9 + the card's Do #1). Both inline themes resolve in
    /// ThemeCatalog (ById — no throw); the floors lie in [1..4] (§13.2);
    /// the descriptions are non-empty (§11.1 — required).
    /// </summary>
    private static void DefsResolveThemesTargetsAndFloors()
    {
        SideQuestDef barkeep = SideQuestCatalog.All[0];
        Checks.True(barkeep.Dungeon is SideQuestDungeonTarget.ExistingQuest1,
            "barkeep: the target is quest 1's existing dungeon (ExistingQuest1)");

        SideQuestDef veteran = SideQuestCatalog.All[1];
        Checks.True(veteran.Dungeon is SideQuestDungeonTarget.InlineDungeon veteranInline,
            "veteran_patron: the target is an inline dungeon");
        if (veteran.Dungeon is SideQuestDungeonTarget.InlineDungeon v)
        {
            Checks.Equal("ember", v.ThemeId, "veteran_patron: the inline theme is ember (D9)");
            Checks.Equal(2, v.Floors, "veteran_patron: the inline floors are 2 (D9)");
            Checks.Equal(ThemeCatalog.ById(v.ThemeId).Id, v.ThemeId,
                "veteran_patron: the theme resolves in ThemeCatalog");
            Checks.Between(v.Floors, 1, 4, "veteran_patron: the floors lie in [1..4] (§13.2)");
        }

        SideQuestDef inn = SideQuestCatalog.All[2];
        Checks.True(inn.Dungeon is SideQuestDungeonTarget.InlineDungeon innInline,
            "inn_patron: the target is an inline dungeon");
        if (inn.Dungeon is SideQuestDungeonTarget.InlineDungeon n)
        {
            Checks.Equal("frost", n.ThemeId, "inn_patron: the inline theme is frost (D9)");
            Checks.Equal(1, n.Floors, "inn_patron: the inline floors are 1 (D9)");
            Checks.Equal(ThemeCatalog.ById(n.ThemeId).Id, n.ThemeId,
                "inn_patron: the theme resolves in ThemeCatalog");
            Checks.Between(n.Floors, 1, 4, "inn_patron: the floors lie in [1..4] (§13.2)");
        }

        for (int i = 0; i < SideQuestCatalog.All.Count; i++)
        {
            Checks.True(SideQuestCatalog.All[i].Description.Length > 0,
                $"def {i}: the description is non-empty (§11.1 — required, 1–2 sentences)");
        }
    }

    /// <summary>
    /// The flag declarations: each def carries the card's pinned objective
    /// flag (barkeep → chest, veteran_patron → monster, inn_patron →
    /// teleport — §11.2's placement table) plus a poi flag (QuestBinder's
    /// only 'P' source, so every pack-seeded side quest has a discoverable
    /// point of interest); every name is snake_case
    /// (FlagRegistry.IsValidName — D4) and NOT reserved (!IsReserved —
    /// castle_variant); the names are pairwise DISTINCT (side-vs-side
    /// uniqueness — D4); the details are non-empty.
    /// </summary>
    private static void FlagDeclsAreValidDistinctAndPurposed()
    {
        FlagPurpose[] expectedPurposes =
            [FlagPurpose.Chest, FlagPurpose.Monster, FlagPurpose.Teleport];

        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < SideQuestCatalog.All.Count; i++)
        {
            SideQuestDef def = SideQuestCatalog.All[i];
            string ctx = $"def {i} ('{def.Title}')";
            Checks.Equal(2, def.Flags.Count,
                $"{ctx}: the def pins its objective flag plus one poi flag");
            Checks.Equal(expectedPurposes[i], def.Flags[0].Purpose,
                $"{ctx}: the purpose matches the card's pin (§11.2)");
            Checks.Equal(FlagPurpose.Poi, def.Flags[1].Purpose,
                $"{ctx}: the second flag is the poi flag");

            foreach (FlagDecl flag in def.Flags)
            {
                Checks.True(FlagRegistry.IsValidName(flag.Name),
                    $"{ctx}: the flag name '{flag.Name}' is snake_case (D4)");
                Checks.True(!FlagRegistry.IsReserved(flag.Name),
                    $"{ctx}: the flag name '{flag.Name}' is not reserved (D4)");
                Checks.True(names.Add(flag.Name),
                    $"{ctx}: the flag name '{flag.Name}' is distinct side-vs-side (D4)");
                Checks.True(flag.Detail.Length > 0,
                    $"{ctx}: the flag detail is non-empty (§11.2 — purpose detail)");
            }
        }
    }

    /// <summary>
    /// The names stay outside the stub's pattern pool (D4 — no campaign-
    /// wide collision at seeding): (a) EXHAUSTIVE — every stub-drawn name
    /// starts with one of the four pattern prefixes (the within-quest _N
    /// suffixes keep the prefix), so no catalog name starting outside
    /// them can ever collide; (b) EMPIRICAL — a 32-seed stub-arc sweep
    /// declares none of the catalog names.
    /// </summary>
    private static void FlagNamesStayOutsideStubPatternPool()
    {
        IReadOnlyList<string> catalogNames =
            [.. SideQuestCatalog.All.SelectMany(d => d.Flags.Select(f => f.Name))];

        // (a) The exhaustive prefix argument (the mirror documented above).
        foreach (string name in catalogNames)
        {
            bool matchesPrefix = StubFlagPrefixes.Any(p =>
                name.StartsWith(p, StringComparison.Ordinal));
            Checks.True(!matchesPrefix,
                $"'{name}' starts outside the stub's pattern prefixes — a collision is impossible (D4)");
        }

        // (b) The empirical sweep: 32 stub arcs, every declared name.
        var declared = new HashSet<string>(StringComparer.Ordinal);
        for (int seed = 0; seed < SweepSeeds; seed++)
        {
            StoryArcFile arc = new StubArcGenerator()
                .Generate(new ArcRequest("Sweep", seed, null));
            foreach (Quest quest in arc.Quests)
            {
                foreach (FlagDecl flag in quest.Flags)
                {
                    declared.Add(flag.Name);
                }
            }
        }

        foreach (string name in catalogNames)
        {
            Checks.True(!declared.Contains(name),
                $"'{name}' is declared by no stub arc across the {SweepSeeds}-seed sweep");
        }
    }

    /// <summary>
    /// The rewards are D7-valid: gold ≥ 0 (the non-negative rule — caps
    /// are M7's), and the defs carry NO items (the fixed-gold-only choice —
    /// the membership check stays vacuous; the loop asserts it anyway).
    /// </summary>
    private static void RewardsAreValidGoldOnly()
    {
        for (int i = 0; i < SideQuestCatalog.All.Count; i++)
        {
            SideQuestDef def = SideQuestCatalog.All[i];
            string ctx = $"def {i} ('{def.Title}')";
            Checks.True(def.Reward.Gold >= 0,
                $"{ctx}: the reward gold is non-negative (D7 — {def.Reward.Gold})");
            Checks.Equal(0, def.Reward.Items.Count,
                $"{ctx}: the reward is fixed-gold-only (D7 — the tunable level-1 band)");
            foreach (InventoryItem item in def.Reward.Items)
            {
                Checks.True(ItemCatalog.All.Any(c => c.Id == item.ItemId),
                    $"{ctx}: the reward item '{item.ItemId}' is in the catalog (§15.2 — D7)");
            }
        }
    }

    /// <summary>
    /// The pinned ids match the engine's assignment (D3 — "catalog defs use
    /// stable pinned ids"): for every def, QuestOps.AssignQuestId over an
    /// EMPTY arc AND over a real stub arc (seed 4242 — the stub's
    /// q_{slug}_{k+1} vocabulary) yields the def's pinned id (no
    /// collision); the ids carry the q_{slug} shape.
    /// </summary>
    private static void PinnedIdsMatchEngineAssignment()
    {
        StoryArcFile emptyArc = new("royal", []);
        StoryArcFile stubArc = new StubArcGenerator()
            .Generate(new ArcRequest("Pin Check", 4242, null));

        for (int i = 0; i < SideQuestCatalog.All.Count; i++)
        {
            SideQuestDef def = SideQuestCatalog.All[i];
            string ctx = $"def {i} ('{def.Title}')";
            Checks.True(QuestIdPattern.IsMatch(def.Id),
                $"{ctx}: the pinned id '{def.Id}' carries the q_{{slug}} shape (D3)");
            Checks.Equal(def.Id, QuestOps.AssignQuestId(emptyArc, def.Title),
                $"{ctx}: AssignQuestId (empty arc) equals the pinned id");
            Checks.Equal(def.Id, QuestOps.AssignQuestId(stubArc, def.Title),
                $"{ctx}: AssignQuestId (stub arc) equals the pinned id — no stub collision");
        }
    }

    /// <summary>
    /// The catalog is PURE/deterministic: the SAME list instance on every
    /// call (a static initializer — no per-call allocation, no RNG, no IO),
    /// the defs equal themselves field-wise across calls, and the flag/
    /// reward lists keep their instances (the catalog never mutates its
    /// own records — the caller sees the static defs verbatim).
    /// </summary>
    private static void CatalogIsPureDeterministic()
    {
        IReadOnlyList<SideQuestDef> first = SideQuestCatalog.All;
        IReadOnlyList<SideQuestDef> second = SideQuestCatalog.All;
        Checks.True(ReferenceEquals(first, second),
            "All returns the same static list instance on every call");

        for (int i = 0; i < first.Count; i++)
        {
            Checks.Equal(first[i], second[i],
                $"def {i}: the def record equals itself across calls");
            Checks.True(ReferenceEquals(first[i].Flags, second[i].Flags),
                $"def {i}: the flag list instance is stable (no mutation)");
            Checks.True(ReferenceEquals(first[i].Reward, second[i].Reward),
                $"def {i}: the reward instance is stable (no mutation)");
        }
    }
}
