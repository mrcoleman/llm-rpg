using System.Text.RegularExpressions;
using LlmRpg.Core.Classes;

namespace LlmRpg.Core.Tests;

/// <summary>
/// T1.2 suite — class tree (spec Appendix A.3, §8.2). Checks: 20 classes
/// with unique snake_case ids and the table's display names; per base line
/// exactly 2 branches (MinLevel 10, ParentId = base) and each branch exactly
/// 1 elite (MinLevel 20, ParentId = branch); CanChangeTo accepts valid
/// transitions at/above threshold and rejects below-threshold, wrong-parent,
/// cross-line and self-to-self; BranchesOf/EliteOf agree with the table;
/// every ClassDef has 6 Base + 6 Growth values ≥ 0; every skill has a
/// unique catalog-wide snake_case id, MinLevel ≤ 20 (and ≤ its class's tier
/// threshold) and TpCost ≥ 1.
/// </summary>
public static class ClassTreeTests
{
    private static readonly Regex SnakeCase = new("^[a-z0-9]+(_[a-z0-9]+)*$");

    /// <summary>
    /// The four §8.2 base lines in table order: base id, its two branches
    /// (table order) and the elite of each branch (table order).
    /// </summary>
    private static readonly (string BaseId, string Branch1, string Branch2, string Elite1, string Elite2)[] ExpectedLines =
    [
        ("fighter", "fencer", "knight", "duelist_sovereign", "paladin"),
        ("mage", "runemaster", "warlock", "archmage", "grand_warlock"),
        ("acolyte", "cleric", "inquisitor", "bishop", "templar"),
        ("rogue", "marksman", "thief", "sharpshooter", "shadowmaster"),
    ];

    /// <summary>Display names per the §8.2 table.</summary>
    private static readonly (string Id, string Name)[] ExpectedNames =
    [
        ("fighter", "Fighter"), ("mage", "Mage"), ("acolyte", "Acolyte"), ("rogue", "Rogue"),
        ("fencer", "Fencer"), ("knight", "Knight"), ("runemaster", "Runemaster"), ("warlock", "Warlock"),
        ("cleric", "Cleric"), ("inquisitor", "Inquisitor"), ("marksman", "Marksman"), ("thief", "Thief"),
        ("duelist_sovereign", "Duelist Sovereign"), ("paladin", "Paladin"),
        ("archmage", "Archmage"), ("grand_warlock", "Grand Warlock"),
        ("bishop", "Bishop"), ("templar", "Templar"),
        ("sharpshooter", "Sharpshooter"), ("shadowmaster", "Shadowmaster"),
    ];

    public static void Run()
    {
        CheckCatalogShape();
        CheckLineStructure();
        CheckCanChangeTo();
        CheckAttributeBounds();
        CheckSkills();
    }

    private static void CheckCatalogShape()
    {
        var classes = ClassTree.All;

        // 20 classes, unique snake_case ids, matching the §8.2 table.
        Checks.Equal(20, classes.Count, "ClassTree.All has exactly 20 classes");
        Checks.Equal(
            classes.Count,
            classes.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count(),
            "class ids unique");
        Checks.True(
            classes.Select(c => c.Id).All(id => SnakeCase.IsMatch(id)),
            "class ids are snake_case");
        Checks.True(
            ExpectedLines.SelectMany(l => new[] { l.BaseId, l.Branch1, l.Branch2, l.Elite1, l.Elite2 })
                .ToHashSet(StringComparer.Ordinal)
                .SetEquals(classes.Select(c => c.Id)),
            "class ids match the §8.2 table");

        // Display names per the table.
        foreach (var (id, name) in ExpectedNames)
        {
            Checks.Equal(name, ClassTree.ById(id).Name, $"class '{id}' display name");
        }

        // Tier vocabulary + counts: 4 base / 8 branch / 8 elite.
        foreach (var c in classes)
        {
            Checks.True(
                c.Tier is "base" or "branch" or "elite",
                $"{c.Id}: Tier is base|branch|elite");
        }

        Checks.Equal(4, classes.Count(c => c.Tier == "base"), "exactly 4 base classes");
        Checks.Equal(8, classes.Count(c => c.Tier == "branch"), "exactly 8 branch classes");
        Checks.Equal(8, classes.Count(c => c.Tier == "elite"), "exactly 8 elite classes");

        // ParentId wiring: base → null; branch → a base; elite → a branch.
        foreach (var c in classes)
        {
            switch (c.Tier)
            {
                case "base":
                    Checks.True(c.ParentId is null, $"{c.Id}: base ParentId is null");
                    break;
                case "branch":
                    Checks.True(
                        classes.Any(p => p.Tier == "base" && p.Id == c.ParentId),
                        $"{c.Id}: branch ParentId is a base class");
                    break;
                case "elite":
                    Checks.True(
                        classes.Any(p => p.Tier == "branch" && p.Id == c.ParentId),
                        $"{c.Id}: elite ParentId is a branch class");
                    break;
            }
        }

        // ById round-trips every class; unknown ids throw.
        foreach (var c in classes)
        {
            Checks.Equal(c.Id, ClassTree.ById(c.Id).Id, $"ClassTree.ById('{c.Id}') round-trips");
        }

        Checks.True(
            Throws<KeyNotFoundException>(() => ClassTree.ById("no_such_class")),
            "ClassTree.ById throws KeyNotFoundException on unknown id");
    }

    private static void CheckLineStructure()
    {
        foreach (var (baseId, branch1, branch2, elite1, elite2) in ExpectedLines)
        {
            // Base: tier base, MinLevel 1, no parent.
            ClassDef baseClass = ClassTree.ById(baseId);
            Checks.Equal("base", baseClass.Tier, $"{baseId}: tier is base");
            Checks.Equal(1, baseClass.MinLevel, $"{baseId}: MinLevel 1");

            // BranchesOf: exactly the two branches, in table order.
            var branches = ClassTree.BranchesOf(baseId);
            Checks.Equal(2, branches.Count, $"{baseId}: exactly 2 branches");
            Checks.Equal(
                $"{branch1},{branch2}",
                string.Join(",", branches.Select(b => b.Id)),
                $"{baseId}: BranchesOf returns the table-order branches");

            foreach (var branch in branches)
            {
                // Branch shape: MinLevel 10, ParentId = the base.
                Checks.Equal("branch", branch.Tier, $"{branch.Id}: tier is branch");
                Checks.Equal(10, branch.MinLevel, $"{branch.Id}: MinLevel 10");
                Checks.Equal(baseId, branch.ParentId, $"{branch.Id}: ParentId is '{baseId}'");

                // EliteOf: exactly one elite, MinLevel 20, ParentId = the branch.
                string expectedEliteId = branch.Id == branch1 ? elite1 : elite2;
                ClassDef? elite = ClassTree.EliteOf(branch.Id);
                Checks.NotNull(elite, $"{branch.Id}: EliteOf returns its elite");
                if (elite is null)
                {
                    continue;
                }

                Checks.Equal(expectedEliteId, elite.Id, $"{branch.Id}: EliteOf is '{expectedEliteId}'");
                Checks.Equal("elite", elite.Tier, $"{elite.Id}: tier is elite");
                Checks.Equal(20, elite.MinLevel, $"{elite.Id}: MinLevel 20");
                Checks.Equal(branch.Id, elite.ParentId, $"{elite.Id}: ParentId is '{branch.Id}'");
            }

            // No elite hangs off the base class itself.
            Checks.Equal(
                0,
                ClassTree.All.Count(c => c.Tier == "elite" && c.ParentId == baseId),
                $"{baseId}: no elite hangs off a base class");
        }

        // EliteOf on a non-branch id yields null (no elite declares it as parent).
        Checks.True(ClassTree.EliteOf("fighter") is null, "EliteOf('fighter') is null (not a branch)");
        Checks.True(ClassTree.EliteOf("no_such_class") is null, "EliteOf on an unknown id is null");
    }

    private static void CheckCanChangeTo()
    {
        // Accepts valid transitions at/above the target's threshold.
        Checks.True(ClassTree.CanChangeTo("fighter", "fencer", 10), "fighter→fencer at 10 accepted");
        Checks.True(ClassTree.CanChangeTo("fighter", "knight", 11), "fighter→knight at 11 accepted");
        Checks.True(ClassTree.CanChangeTo("mage", "warlock", 25), "mage→warlock at 25 accepted");
        Checks.True(ClassTree.CanChangeTo("acolyte", "cleric", 10), "acolyte→cleric at 10 accepted");
        Checks.True(ClassTree.CanChangeTo("rogue", "thief", 100), "rogue→thief at 100 accepted");
        Checks.True(ClassTree.CanChangeTo("fencer", "duelist_sovereign", 20), "fencer→duelist_sovereign at 20 accepted");
        Checks.True(ClassTree.CanChangeTo("knight", "paladin", 90), "knight→paladin at 90 accepted");

        // Rejects below threshold.
        Checks.True(!ClassTree.CanChangeTo("fighter", "fencer", 9), "fighter→fencer at 9 rejected");
        Checks.True(!ClassTree.CanChangeTo("cleric", "bishop", 19), "cleric→bishop at 19 rejected");

        // Rejects wrong parent (sibling branch / cousin elite).
        Checks.True(!ClassTree.CanChangeTo("fencer", "knight", 15), "fencer→knight rejected (sibling, wrong parent)");
        Checks.True(!ClassTree.CanChangeTo("knight", "duelist_sovereign", 30), "knight→duelist_sovereign rejected (wrong parent)");

        // Rejects cross-line.
        Checks.True(!ClassTree.CanChangeTo("fighter", "cleric", 10), "fighter→cleric rejected (cross-line)");
        Checks.True(!ClassTree.CanChangeTo("mage", "marksman", 30), "mage→marksman rejected (cross-line)");
        Checks.True(!ClassTree.CanChangeTo("acolyte", "thief", 10), "acolyte→thief rejected (cross-line)");

        // Rejects self-to-self.
        Checks.True(!ClassTree.CanChangeTo("fighter", "fighter", 5), "fighter→fighter rejected (self)");
        Checks.True(!ClassTree.CanChangeTo("fencer", "fencer", 10), "fencer→fencer rejected (self)");
        Checks.True(!ClassTree.CanChangeTo("paladin", "paladin", 20), "paladin→paladin rejected (self)");

        // Unknown ids throw (documented ById semantics).
        Checks.True(
            Throws<KeyNotFoundException>(() => ClassTree.CanChangeTo("no_such_class", "fencer", 10)),
            "CanChangeTo throws KeyNotFoundException on unknown fromId");
        Checks.True(
            Throws<KeyNotFoundException>(() => ClassTree.CanChangeTo("fighter", "no_such_class", 10)),
            "CanChangeTo throws KeyNotFoundException on unknown toId");
    }

    private static void CheckAttributeBounds()
    {
        foreach (var c in ClassTree.All)
        {
            int[] baseValues = [c.Base.Str, c.Base.Vit, c.Base.Int, c.Base.Wis, c.Base.Agi, c.Base.Luc];
            int[] growthValues = [c.Growth.Str, c.Growth.Vit, c.Growth.Int, c.Growth.Wis, c.Growth.Agi, c.Growth.Luc];

            Checks.True(baseValues.All(v => v >= 0), $"{c.Id}: all 6 Base values >= 0");
            Checks.True(baseValues.Sum() > 0, $"{c.Id}: Base vector is not all-zero");
            Checks.True(growthValues.All(v => v >= 0), $"{c.Id}: all 6 Growth values >= 0");
            Checks.True(c.Flavor.Length > 0, $"{c.Id}: Flavor is non-empty");
        }
    }

    private static void CheckSkills()
    {
        var allSkillIds = ClassTree.All.SelectMany(c => c.Skills).Select(s => s.Id).ToArray();

        foreach (var c in ClassTree.All)
        {
            // 1–2 skills per class.
            Checks.Between(c.Skills.Count, 1, 2, $"{c.Id}: 1–2 skills");

            foreach (var skill in c.Skills)
            {
                string where = $"{c.Id}/{skill.Id}";
                Checks.True(SnakeCase.IsMatch(skill.Id), $"{where}: skill id is snake_case");
                Checks.True(skill.MinLevel <= c.MinLevel, $"{where}: MinLevel <= class tier threshold ({c.MinLevel})");
                Checks.True(skill.MinLevel <= 20, $"{where}: MinLevel <= 20");
                Checks.True(skill.TpCost >= 1, $"{where}: TpCost >= 1");
                Checks.True(skill.Name.Length > 0, $"{where}: display name is non-empty");
            }
        }

        // Skill ids unique across the whole catalog.
        Checks.Equal(
            allSkillIds.Length,
            allSkillIds.Distinct(StringComparer.Ordinal).Count(),
            "skill ids unique across the catalog");
    }

    private static bool Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }
}