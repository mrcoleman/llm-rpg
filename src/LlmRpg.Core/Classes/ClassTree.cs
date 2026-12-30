using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Classes;

// Class tree models (spec Appendix A.3 / §8.2) + active theme pack facade.

/// <summary>Per-level attribute increments for the six attributes (STR/VIT/INT/WIS/AGI/LUC).</summary>
public record ClassGrowth(int Str, int Vit, int Int, int Wis, int Agi, int Luc);

/// <summary>A class skill — stable id, display name, level gate and TP cost.</summary>
public record SkillDef(string Id, string Name, int MinLevel, int TpCost);

/// <summary>
/// One class of a theme pack's class tree (spec §8.2). Base classes carry
/// level-1 HP/TP pools (<see cref="BaseHp"/>, <see cref="BaseTp"/>).
/// </summary>
public record ClassDef(
    string Id,
    string Name,
    string Tier,
    string? ParentId,
    int MinLevel,
    ClassGrowth Base,
    ClassGrowth Growth,
    string Flavor,
    IReadOnlyList<SkillDef> Skills,
    int BaseHp = 0,
    int BaseTp = 0);

/// <summary>The active theme pack's class tree facade (spec Appendix A.3 / §8.2).</summary>
public static class ClassTree
{
    public static IReadOnlyList<ClassDef> All => ThemePackRegistry.Current.Classes;

    public static ClassDef ById(string id) => ThemePackRegistry.Current.ClassById(id);

    public static bool CanChangeTo(string fromId, string toId, int level)
    {
        ClassDef from = ById(fromId);
        ClassDef to = ById(toId);
        return to.ParentId == from.Id && level >= to.MinLevel;
    }

    public static IReadOnlyList<ClassDef> BranchesOf(string baseId) =>
        All.Where(c => c.Tier == "branch" && c.ParentId == baseId).ToArray();

    public static ClassDef? EliteOf(string branchId) =>
        All.FirstOrDefault(c => c.Tier == "elite" && c.ParentId == branchId);
}
