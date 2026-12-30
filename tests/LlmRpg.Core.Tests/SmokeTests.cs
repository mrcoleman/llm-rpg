namespace LlmRpg.Core.Tests;

/// <summary>
/// Trivial sanity suite — proves the harness wires up, runs, and reports.
/// Also exercises each <see cref="Checks"/> helper once.
/// </summary>
public static class SmokeTests
{
    public static void Run()
    {
        Checks.Equal(1 + 1, 2, "1 + 1 == 2");
        Checks.True(2 * 2 == 4, "arithmetic sanity");
        Checks.Between(1.5, 1.0, 2.0, "midpoint within range");
        Checks.NotNull("harness", "harness is alive");
    }
}
