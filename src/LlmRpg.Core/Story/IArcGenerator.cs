using LlmRpg.Core.Models;

namespace LlmRpg.Core.Story;

/// <summary>One arc-generation request: campaign name, seed, and optional premise.</summary>
public record ArcRequest(
    string CampaignName,
    long Seed,
    string? Premise,
    string? ThemePackId = null);

/// <summary>Generates the full story arc (4–8 story quests) for a campaign.</summary>
public interface IArcGenerator
{
    /// <summary>Generates the arc for <paramref name="request"/>. Must be deterministic: the same request always yields the same arc.</summary>
    StoryArcFile Generate(ArcRequest request);
}
