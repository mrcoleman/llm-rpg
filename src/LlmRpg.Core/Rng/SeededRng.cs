namespace LlmRpg.Core.Rng;

/// <summary>
/// SplitMix64 generator fully determined by a campaign-scoped seed, so
/// generated content is deterministic and replayable. No <see cref="System.Random"/>,
/// wall clock, or GUIDs. Use <see cref="Mix(long, long)"/> for independent
/// sub-seeds without disturbing the main stream.
/// </summary>
public sealed class SeededRng
{
    private const ulong GoldenRatio = 0x9E3779B97F4A7C15UL;

    private ulong _state;

    public long Seed { get; }

    public SeededRng(long seed)
    {
        Seed = seed;
        _state = (ulong)seed;
    }

    /// <summary>
    /// Pure, order-sensitive sub-seed derivation: hashes
    /// <c>a * goldenRatio + b</c> through the SplitMix64 finalizer without
    /// touching RNG state.
    /// </summary>
    public static long Mix(long a, long b) =>
        (long)Finalize((ulong)a * GoldenRatio + (ulong)b);

    /// <summary>Returns a uniform integer in [<paramref name="minInclusive"/>, <paramref name="maxExclusive"/>).</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <c>minInclusive &gt;= maxExclusive</c>.</exception>
    public int NextInt(int minInclusive, int maxExclusive)
    {
        if (minInclusive >= maxExclusive)
        {
            throw new ArgumentOutOfRangeException(nameof(minInclusive),
                $"minInclusive ({minInclusive}) must be less than maxExclusive ({maxExclusive}).");
        }

        // Span in long so the full int range (span up to 2^32 - 1) cannot overflow.
        long span = (long)maxExclusive - minInclusive;
        long offset = (long)(NextDouble() * span);
        return (int)(minInclusive + offset);
    }

    /// <summary>Returns a uniform double in [0, 1), using 53 bits from one SplitMix64 draw.</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / 9007199254740992.0);

    /// <summary>Returns <c>true</c> with probability <paramref name="p"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="p"/> is outside [0, 1].</exception>
    public bool Chance(double p)
    {
        if (p < 0.0 || p > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(p),
                $"Probability must lie in [0, 1], got {p}.");
        }

        return NextDouble() < p;
    }

    /// <summary>Picks a uniform element from <paramref name="items"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="items"/> is empty.</exception>
    public T Pick<T>(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(items), "Cannot pick from an empty list.");
        }

        return items[NextInt(0, items.Count)];
    }

    /// <summary>Shuffles <paramref name="items"/> in place (Fisher–Yates).</summary>
    public void Shuffle<T>(IList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = NextInt(0, i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    private ulong NextUInt64()
    {
        _state += GoldenRatio;
        return Finalize(_state);
    }

    private static ulong Finalize(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
