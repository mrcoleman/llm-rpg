namespace LlmRpg.Core.Rng;

/// <summary>
/// Deterministic pseudo-random number generator based on SplitMix64, seeded
/// from a campaign-scoped <see cref="long"/> seed.
/// </summary>
/// <remarks>
/// Spec Appendix A.1 rule 6: all RNG derives from the campaign-scoped seed,
/// so maps are deterministic and replayable. The only state is the SplitMix64
/// stream position — no <see cref="System.Random"/>, wall clock, or GUIDs.
/// Use <see cref="Mix(long, long)"/> to derive independent sub-seeds
/// (quest index, floor index, …) without disturbing the main stream.
/// </remarks>
public sealed class SeededRng
{
    /// <summary>Golden-ratio constant used by SplitMix64 (and by <see cref="Mix"/>).</summary>
    private const ulong GoldenRatio = 0x9E3779B97F4A7C15UL;

    private ulong _state;

    /// <summary>The seed this generator was created from; never changes.</summary>
    public long Seed { get; }

    /// <summary>Creates a generator whose output stream is fully determined by <paramref name="seed"/>.</summary>
    public SeededRng(long seed)
    {
        Seed = seed;
        _state = (ulong)seed;
    }

    /// <summary>
    /// Deterministically derives a sub-seed from two longs (e.g. a campaign
    /// seed combined with a quest index) by hashing <c>a * goldenRatio + b</c>
    /// through the SplitMix64 finalizer.
    /// </summary>
    /// <remarks>
    /// Pure function — no RNG state is touched, and the same inputs always
    /// yield the same result. The combination is order-sensitive:
    /// <c>Mix(a, b) != Mix(b, a)</c> for (essentially) all distinct pairs.
    /// </remarks>
    public static long Mix(long a, long b) =>
        (long)Finalize((ulong)a * GoldenRatio + (ulong)b);

    /// <summary>
    /// Returns a uniformly distributed integer in
    /// [<paramref name="minInclusive"/>, <paramref name="maxExclusive"/>).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <c>minInclusive &gt;= maxExclusive</c> (the range is empty).
    /// </exception>
    public int NextInt(int minInclusive, int maxExclusive)
    {
        if (minInclusive >= maxExclusive)
        {
            throw new ArgumentOutOfRangeException(nameof(minInclusive),
                $"minInclusive ({minInclusive}) must be less than maxExclusive ({maxExclusive}).");
        }

        // Span in long so the full int range (span up to 2^32 - 1) cannot overflow.
        long span = (long)maxExclusive - minInclusive;
        long offset = (long)(NextDouble() * span); // offset in [0, span - 1]
        return (int)(minInclusive + offset);       // result in [min, max - 1]
    }

    /// <summary>
    /// Returns a uniformly distributed double in [0, 1), consuming 53 bits of
    /// randomness from one SplitMix64 draw.
    /// </summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / 9007199254740992.0);

    /// <summary>
    /// Returns <c>true</c> with probability <paramref name="p"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="p"/> is outside [0, 1].
    /// </exception>
    public bool Chance(double p)
    {
        if (p < 0.0 || p > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(p),
                $"Probability must lie in [0, 1], got {p}.");
        }

        return NextDouble() < p;
    }

    /// <summary>
    /// Picks a uniformly random element from <paramref name="items"/>.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="items"/> is empty — specifically an
    /// <see cref="ArgumentOutOfRangeException"/> (a subclass of
    /// <see cref="ArgumentException"/>, chosen as the documented failure mode).
    /// </exception>
    public T Pick<T>(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(items), "Cannot pick from an empty list.");
        }

        return items[NextInt(0, items.Count)];
    }

    /// <summary>
    /// Shuffles <paramref name="items"/> in place using the Fisher–Yates
    /// algorithm; the multiset of elements is preserved.
    /// </summary>
    public void Shuffle<T>(IList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = NextInt(0, i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    /// <summary>Advances the SplitMix64 stream and returns the next raw 64-bit word.</summary>
    private ulong NextUInt64()
    {
        _state += GoldenRatio;
        return Finalize(_state);
    }

    /// <summary>The standard SplitMix64 finalizer (output mixer).</summary>
    private static ulong Finalize(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
