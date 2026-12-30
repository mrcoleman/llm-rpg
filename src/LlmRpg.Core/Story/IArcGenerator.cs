using LlmRpg.Core.Models;

namespace LlmRpg.Core.Story;

// Story-arc generation contracts (POC 1 T4.1, spec §6.1/§6.2): the arc is
// the chain of 4–8 story quests (§6.1) carried by story/arc.json (the
// Appendix A.6 model in Models/CampaignModels.cs). The future LLM-driven
// Chronicler implements IArcGenerator; POC 1 ships the deterministic stub
// (StubArcGenerator) so the rest of the pipeline has a working arc source.

/// <summary>
/// One arc-generation request (spec §6.2): the campaign name, the
/// campaign-scoped seed (all RNG derives from it — Appendix A.1 rule 6),
/// and the optional premise. The stub generator ignores
/// <see cref="Premise"/> (unused-but-preserved); the LLM Chronicler will
/// weave it into titles and descriptions.
/// </summary>
public record ArcRequest(
    string CampaignName,
    long Seed,
    string? Premise,
    string? ThemePackId = null);

/// <summary>
/// Generates the full story arc for a campaign — the chain of 4–8 story
/// quests (§6.1), each covering one dungeon and given by the castle Ruler.
/// </summary>
public interface IArcGenerator
{
    /// <summary>
    /// Generates the arc for <paramref name="request"/>. Implementations
    /// MUST be deterministic: the same request always yields the same arc
    /// (§6.2 — seed = campaign seed + quest index, reproducible retries).
    /// </summary>
    StoryArcFile Generate(ArcRequest request);
}
