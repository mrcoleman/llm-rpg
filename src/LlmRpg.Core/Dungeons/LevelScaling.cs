using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Dungeons;

// Level scaling for §12.3 / spec Appendix A.4: the story dungeon level
// curve, the monster stat-multiplier bands applied to HP/ATK/DEF, and the
// 2–4 monster party size roll (bosses are added separately by callers).
// The band multipliers and curve constants are tunable placeholders per
// the spec and live in the ONE constants block below.

/// <summary>
/// Level scaling helpers (spec §12.3 / Appendix A.4): the story dungeon
/// level curve, stat multiplier bands for monster parties, and the party
/// size roll derived from the campaign RNG.
/// </summary>
public static class LevelScaling
{
    // ═══ Tunable placeholder constants (D7 / M7 T2.1 balance pass) ═══════
    // Story curve: clamp(StoryLevelBase + StoryLevelStep·k, StoryLevelMin,
    // StoryLevelMax) — consecutive story dungeons sit ~6 levels apart.
    private const long StoryLevelBase = 3L;
    private const long StoryLevelStep = 6L;
    private const long StoryLevelMin = 3L;
    private const long StoryLevelMax = 100L;

    // Appendix A.4 stat-multiplier bands, applied to monster HP/ATK/DEF
    // only. M7 T2.1 balance-pass review against the Progression player
    // curve (attributes grow linearly with level) and the §15.1 band
    // mapping (DungeonGenerator uses clamp(level/10, 0, 2), so band 0
    // fights Lv 1–9, band 1 Lv 10–19 and band 2 Lv 20–100): the ×1.0 → ×5.0
    // span intentionally trails the ~20–40× linear player ATK/HP growth at
    // the top so late game is carried by the elite band-2 archetype
    // (MonsterStats retune) rather than a runaway multiplier; the curve
    // stays monotone non-decreasing. The exact band boundaries/values are
    // pinned by ScalingTests (rule 10 — constants, never test
    // expectations), so the balance pass re-verified rather than changed
    // them; BalanceTests pins monotonicity, story-curve clamping and the
    // band ordering invariants.
    private const double BandZeroMultiplier = 1.0;  // Lv ≤ 0..9 (base band)
    private const double BandOneMultiplier = 1.6;   // Lv 10–19
    private const double BandTwoMultiplier = 2.4;   // Lv 20–29
    private const double BandThreeMultiplier = 3.4; // Lv 30–49
    private const double BandFourMultiplier = 4.2;  // Lv 50–74
    private const double BandFiveMultiplier = 5.0;  // Lv 75–100 (top band)

    /// <summary>
    /// Story dungeon level for quest <paramref name="questIndex"/>:
    /// <c>clamp(3 + 6·k, 3, 100)</c> — consecutive story dungeons sit
    /// ~6 levels apart, clamped into the [3, 100] level range.
    /// </summary>
    /// <remarks>
    /// The curve is evaluated in <see cref="long"/> arithmetic so extreme
    /// quest indices cannot overflow the raw <c>3 + 6·k</c> expression.
    /// </remarks>
    public static int StoryLevel(int questIndex) =>
        (int)Math.Clamp(StoryLevelBase + StoryLevelStep * questIndex, StoryLevelMin, StoryLevelMax);

    /// <summary>
    /// Stat multiplier for monsters at <paramref name="level"/>, per the
    /// Appendix A.4 bands (tunable placeholders): Lv 1–9 ×1.0, 10–19 ×1.6,
    /// 20–29 ×2.4, 30–49 ×3.4, 50–74 ×4.2, 75–100 ×5.0 — applied to
    /// HP/ATK/DEF. Levels ≤ 0 clamp to ×1.0; levels &gt; 100 clamp to ×5.0.
    /// </summary>
    public static double StatMultiplier(int level) => level switch
    {
        <= 0 => BandZeroMultiplier,    // non-positive levels clamp to the base band
        <= 9 => BandZeroMultiplier,
        <= 19 => BandOneMultiplier,
        <= 29 => BandTwoMultiplier,
        <= 49 => BandThreeMultiplier,
        <= 74 => BandFourMultiplier,
        <= 100 => BandFiveMultiplier,
        _ => BandFiveMultiplier,       // levels above 100 clamp to the top band
    };

    /// <summary>
    /// Rolls a monster party size in [2, 4] (spec §12.3); bosses are added
    /// separately by callers. Deterministic per the given
    /// <paramref name="rng"/> stream (Appendix A.1 rule 6).
    /// </summary>
    public static int RollPartySize(SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        return rng.NextInt(2, 5); // 2–4 inclusive
    }

    /// <summary>
    /// Applies the <paramref name="level"/> stat multiplier to a base stat
    /// value (HP/ATK/DEF scaling, spec §12.3).
    /// </summary>
    public static double ScaleStat(double baseStat, int level) =>
        baseStat * StatMultiplier(level);
}
