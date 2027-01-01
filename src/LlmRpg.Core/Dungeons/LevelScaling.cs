using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Dungeons;

/// <summary>Story dungeon level curve, monster stat-multiplier bands (HP/ATK/DEF), and party-size roll.</summary>
public static class LevelScaling
{
    private const long StoryLevelBase = 3L;
    private const long StoryLevelStep = 6L;
    private const long StoryLevelMin = 3L;
    private const long StoryLevelMax = 100L;

    // The ×1.0 → ×5.0 span intentionally trails linear player ATK/HP growth
    // so late game is carried by elite archetypes, not a runaway multiplier.
    private const double BandZeroMultiplier = 1.0;
    private const double BandOneMultiplier = 1.6;
    private const double BandTwoMultiplier = 2.4;
    private const double BandThreeMultiplier = 3.4;
    private const double BandFourMultiplier = 4.2;
    private const double BandFiveMultiplier = 5.0;

    /// <summary>Story dungeon level: <c>clamp(3 + 6·k, 3, 100)</c>, evaluated in <see cref="long"/> arithmetic to avoid overflow.</summary>
    public static int StoryLevel(int questIndex) =>
        (int)Math.Clamp(StoryLevelBase + StoryLevelStep * questIndex, StoryLevelMin, StoryLevelMax);

    /// <summary>Stat multiplier (HP/ATK/DEF) per Appendix A.4 bands; levels ≤ 0 clamp to ×1.0, &gt; 100 to ×5.0.</summary>
    public static double StatMultiplier(int level) => level switch
    {
        <= 0 => BandZeroMultiplier,
        <= 9 => BandZeroMultiplier,
        <= 19 => BandOneMultiplier,
        <= 29 => BandTwoMultiplier,
        <= 49 => BandThreeMultiplier,
        <= 74 => BandFourMultiplier,
        <= 100 => BandFiveMultiplier,
        _ => BandFiveMultiplier,
    };

    /// <summary>Rolls a monster party size in [2, 4]; bosses are added separately by callers.</summary>
    public static int RollPartySize(SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        return rng.NextInt(2, 5);
    }

    public static double ScaleStat(double baseStat, int level) =>
        baseStat * StatMultiplier(level);
}
