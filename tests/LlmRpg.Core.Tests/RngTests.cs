using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for <see cref="SeededRng"/> (T1.1): determinism across same-seed
/// instances, range guards, distribution sanity, and sub-seed derivation via
/// <see cref="SeededRng.Mix(long, long)"/>.
/// </summary>
public static class RngTests
{
    public static void Run()
    {
        SameSeedProducesIdenticalDraws();
        NextIntStaysInRangeAndHitsBounds();
        NextDoubleStaysInUnitInterval();
        ChanceLandsAroundHalf();
        PickOnlyReturnsMembers();
        ShufflePreservesMultiset();
        MixIsDeterministicAndOrderSensitive();
        GuardsRejectBadInputs();
    }

    private static void SameSeedProducesIdenticalDraws()
    {
        var a = new SeededRng(42);
        var b = new SeededRng(42);

        bool intsMatch = true;
        bool doublesMatch = true;
        for (int i = 0; i < 1000; i++)
        {
            intsMatch &= a.NextInt(-500, 500) == b.NextInt(-500, 500);
            doublesMatch &= a.NextDouble() == b.NextDouble();
        }
        Checks.True(intsMatch, "1000 NextInt draws identical across same-seed instances");
        Checks.True(doublesMatch, "1000 NextDouble draws identical across same-seed instances");

        // Pick and Shuffle must also be reproducible per seed.
        var pool = new[] { "sword", "shield", "potion", "map" };
        var pa = new SeededRng(2026);
        var pb = new SeededRng(2026);
        bool picksMatch = true;
        for (int i = 0; i < 100; i++)
        {
            picksMatch &= pa.Pick(pool) == pb.Pick(pool);
        }
        Checks.True(picksMatch, "Pick draws identical across same-seed instances");

        var la = Enumerable.Range(0, 30).ToList();
        var lb = Enumerable.Range(0, 30).ToList();
        new SeededRng(2026).Shuffle(la);
        new SeededRng(2026).Shuffle(lb);
        Checks.True(la.SequenceEqual(lb), "Shuffle produces identical permutations across same-seed instances");

        Checks.Equal(123L, new SeededRng(123).Seed, "Seed property echoes the constructor seed");
    }

    private static void NextIntStaysInRangeAndHitsBounds()
    {
        var rng = new SeededRng(12345);
        bool inRange = true;
        bool sawMin = false;
        bool sawMax = false;
        for (int i = 0; i < 10_000; i++)
        {
            int v = rng.NextInt(-500, 500);
            inRange &= v >= -500 && v < 500;
            sawMin |= v == -500;
            sawMax |= v == 499;
        }
        Checks.True(inRange, "10000 NextInt draws stay within [-500, 500)");
        Checks.True(sawMin, "NextInt hits the lower bound over 10000 draws");
        Checks.True(sawMax, "NextInt hits the upper bound over 10000 draws");

        // Full int span (2^32 - 1 wide) must not overflow the long arithmetic.
        var wide = new SeededRng(999);
        bool wideInRange = true;
        for (int i = 0; i < 100; i++)
        {
            int v = wide.NextInt(int.MinValue, int.MaxValue);
            wideInRange &= v >= int.MinValue && v < int.MaxValue;
        }
        Checks.True(wideInRange, "NextInt over the full int range stays in bounds");
    }

    private static void NextDoubleStaysInUnitInterval()
    {
        var rng = new SeededRng(31337);
        bool inUnit = true;
        for (int i = 0; i < 10_000; i++)
        {
            double d = rng.NextDouble();
            inUnit &= d >= 0.0 && d < 1.0;
        }
        Checks.True(inUnit, "10000 NextDouble draws stay within [0, 1)");
    }

    private static void ChanceLandsAroundHalf()
    {
        var rng = new SeededRng(2026);
        int hits = 0;
        for (int i = 0; i < 1000; i++)
        {
            if (rng.Chance(0.5))
            {
                hits++;
            }
        }
        Checks.Between(hits / 1000.0, 0.40, 0.60, "Chance(0.5) lands 40–60% over 1000 draws");

        // Boundary probabilities are deterministic.
        var edge = new SeededRng(5);
        bool zeroNever = true;
        bool oneAlways = true;
        for (int i = 0; i < 100; i++)
        {
            zeroNever &= !edge.Chance(0.0);
            oneAlways &= edge.Chance(1.0);
        }
        Checks.True(zeroNever, "Chance(0.0) never fires");
        Checks.True(oneAlways, "Chance(1.0) always fires");
    }

    private static void PickOnlyReturnsMembers()
    {
        var rng = new SeededRng(77);
        var pool = new[] { "goblin", "orc", "troll", "wraith" };
        bool onlyMembers = true;
        for (int i = 0; i < 500; i++)
        {
            onlyMembers &= pool.Contains(rng.Pick(pool));
        }
        Checks.True(onlyMembers, "Pick only returns members of the list");

        var single = new[] { 42 };
        Checks.Equal(42, rng.Pick(single), "Pick on a single-element list returns that element");
    }

    private static void ShufflePreservesMultiset()
    {
        var rng = new SeededRng(9);

        var dupes = new List<int> { 3, 1, 4, 1, 5, 9, 2, 6, 5, 3, 5 };
        var dupeExpected = dupes.OrderBy(x => x).ToArray();
        rng.Shuffle(dupes);
        Checks.True(dupes.OrderBy(x => x).SequenceEqual(dupeExpected),
            "Shuffle preserves the multiset (with duplicates)");

        var big = Enumerable.Range(1, 100).ToList();
        var bigExpected = big.ToArray();
        rng.Shuffle(big);
        Checks.True(big.Count == 100 && big.OrderBy(x => x).SequenceEqual(bigExpected),
            "Shuffle preserves a 100-element multiset");

        var empty = new List<int>();
        rng.Shuffle(empty);
        Checks.Equal(0, empty.Count, "Shuffle on an empty list is a no-op");

        var single = new List<int> { 42 };
        rng.Shuffle(single);
        Checks.Equal(42, single[0], "Shuffle on a single-element list keeps the element");
    }

    private static void MixIsDeterministicAndOrderSensitive()
    {
        Checks.Equal(SeededRng.Mix(12345L, 67890L), SeededRng.Mix(12345L, 67890L),
            "Mix is deterministic for repeated calls");

        Checks.True(SeededRng.Mix(1L, 2L) != SeededRng.Mix(2L, 1L),
            "Mix is order-sensitive for small arguments");
        Checks.True(SeededRng.Mix(987654321L, -55L) != SeededRng.Mix(-55L, 987654321L),
            "Mix is order-sensitive for mixed-sign arguments");

        // Sub-seed derivation: different quest indices must yield different seeds.
        const long campaign = 20261220L;
        bool distinct = true;
        for (int i = 1; i < 100; i++)
        {
            distinct &= SeededRng.Mix(campaign, i) != SeededRng.Mix(campaign, 0);
        }
        Checks.True(distinct, "Mix(campaignSeed, questIndex) differs across quest indices");
    }

    private static void GuardsRejectBadInputs()
    {
        var rng = new SeededRng(1);

        bool threw;

        threw = false;
        try { rng.NextInt(5, 5); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "NextInt(min == max) throws ArgumentOutOfRangeException");

        threw = false;
        try { rng.NextInt(10, 3); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "NextInt(min > max) throws ArgumentOutOfRangeException");

        threw = false;
        try { rng.Chance(-0.1); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Chance(p < 0) throws ArgumentOutOfRangeException");

        threw = false;
        try { rng.Chance(1.1); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Chance(p > 1) throws ArgumentOutOfRangeException");

        threw = false;
        try { rng.Pick(Array.Empty<int>()); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Pick(empty list) throws ArgumentOutOfRangeException");
    }
}
