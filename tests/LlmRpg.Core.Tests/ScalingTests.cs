using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for <see cref="LevelScaling"/> (T1.6): the story level curve and
/// its clamps, the Appendix A.4 stat-multiplier bands (boundaries exact),
/// <see cref="LevelScaling.ScaleStat"/>, and the deterministic 2–4 party
/// size roll.
/// </summary>
public static class ScalingTests
{
    public static void Run()
    {
        StoryLevelCurveAndClamps();
        StatMultiplierBandsAreExact();
        ScaleStatAppliesBandMultiplier();
        RollPartySizeStaysInRangeAndIsDeterministic();
    }

    private static void StoryLevelCurveAndClamps()
    {
        // The curve itself: 3 + 6·k, ~6 levels apart per dungeon.
        Checks.Equal(3, LevelScaling.StoryLevel(0), "StoryLevel(k=0) is 3");
        Checks.Equal(9, LevelScaling.StoryLevel(1), "StoryLevel(k=1) is 9");
        Checks.Equal(15, LevelScaling.StoryLevel(2), "StoryLevel(k=2) is 15");
        Checks.Equal(99, LevelScaling.StoryLevel(16), "StoryLevel(k=16) is 99");
        Checks.Equal(100, LevelScaling.StoryLevel(17), "StoryLevel(k=17) is 100");
        Checks.Equal(100, LevelScaling.StoryLevel(50), "StoryLevel(k=50) is clamped to 100");

        // Clamping at both ends — including extremes that would overflow
        // int arithmetic in the raw 3 + 6·k expression.
        Checks.Equal(3, LevelScaling.StoryLevel(-1), "StoryLevel(k=-1) is clamped to 3");
        Checks.Equal(3, LevelScaling.StoryLevel(int.MinValue), "StoryLevel(k=int.MinValue) is clamped to 3");
        Checks.Equal(100, LevelScaling.StoryLevel(int.MaxValue), "StoryLevel(k=int.MaxValue) is clamped to 100");
    }

    private static void StatMultiplierBandsAreExact()
    {
        // Appendix A.4 band boundaries (tunable placeholders), exact.
        Checks.Equal(1.0, LevelScaling.StatMultiplier(1), "StatMultiplier(1) is 1.0");
        Checks.Equal(1.0, LevelScaling.StatMultiplier(9), "StatMultiplier(9) is 1.0");
        Checks.Equal(1.6, LevelScaling.StatMultiplier(10), "StatMultiplier(10) is 1.6");
        Checks.Equal(1.6, LevelScaling.StatMultiplier(19), "StatMultiplier(19) is 1.6");
        Checks.Equal(2.4, LevelScaling.StatMultiplier(20), "StatMultiplier(20) is 2.4");
        Checks.Equal(2.4, LevelScaling.StatMultiplier(29), "StatMultiplier(29) is 2.4");
        Checks.Equal(3.4, LevelScaling.StatMultiplier(30), "StatMultiplier(30) is 3.4");
        Checks.Equal(3.4, LevelScaling.StatMultiplier(49), "StatMultiplier(49) is 3.4");
        Checks.Equal(4.2, LevelScaling.StatMultiplier(50), "StatMultiplier(50) is 4.2");
        Checks.Equal(4.2, LevelScaling.StatMultiplier(74), "StatMultiplier(74) is 4.2");
        Checks.Equal(5.0, LevelScaling.StatMultiplier(75), "StatMultiplier(75) is 5.0");
        Checks.Equal(5.0, LevelScaling.StatMultiplier(100), "StatMultiplier(100) is 5.0");

        // Clamps outside the table.
        Checks.Equal(1.0, LevelScaling.StatMultiplier(0), "StatMultiplier(0) is 1.0");
        Checks.Equal(1.0, LevelScaling.StatMultiplier(-5), "StatMultiplier(-5) is 1.0");
        Checks.Equal(5.0, LevelScaling.StatMultiplier(101), "StatMultiplier(101) is 5.0");
        Checks.Equal(5.0, LevelScaling.StatMultiplier(int.MaxValue), "StatMultiplier(int.MaxValue) is 5.0");
    }

    private static void ScaleStatAppliesBandMultiplier()
    {
        // Band boundary: base 10 at level 10 → 16.0 (×1.6).
        Checks.Equal(16.0, LevelScaling.ScaleStat(10.0, 10), "ScaleStat(10, 10) is 16.0");

        // Interior points across bands, plus the top band.
        Checks.Equal(5.0, LevelScaling.ScaleStat(5.0, 1), "ScaleStat(5, 1) is 5.0");
        Checks.Equal(34.0, LevelScaling.ScaleStat(10.0, 30), "ScaleStat(10, 30) is 34.0");
        Checks.Equal(50.0, LevelScaling.ScaleStat(10.0, 75), "ScaleStat(10, 75) is 50.0");
    }

    private static void RollPartySizeStaysInRangeAndIsDeterministic()
    {
        var rng = new SeededRng(20261220);
        bool sawMin = false;
        bool sawMax = false;
        for (int i = 0; i < 1000; i++)
        {
            int size = LevelScaling.RollPartySize(rng);
            Checks.Between(size, 2, 4, $"RollPartySize draw {i} stays within [2, 4]");
            sawMin |= size == 2;
            sawMax |= size == 4;
        }
        Checks.True(sawMin, "RollPartySize hits the lower bound (2) over 1000 draws");
        Checks.True(sawMax, "RollPartySize hits the upper bound (4) over 1000 draws");

        // Deterministic per seed: two same-seed streams produce identical rolls.
        var a = new SeededRng(777);
        var b = new SeededRng(777);
        bool identical = true;
        for (int i = 0; i < 1000; i++)
        {
            identical &= LevelScaling.RollPartySize(a) == LevelScaling.RollPartySize(b);
        }
        Checks.True(identical, "1000 RollPartySize draws identical across same-seed instances");
    }
}
