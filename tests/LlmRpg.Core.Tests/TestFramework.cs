using System.Reflection;

namespace LlmRpg.Core.Tests;

// Assertion helpers and the suite runner for the Core test harness.
//
// A suite is a public static class with a parameterless
// `public static void Run()`. TestRunner discovers every suite in this
// assembly by reflection (sorted by name) and runs them all — a failing
// check never aborts the run. Each failure prints `[FAIL] <what>: expected
// …, got …` and bumps the failure counter; the runner prints a per-suite
// summary and exits non-zero iff anything failed.

/// <summary>
/// Tiny assertion helpers shared by all test suites.
/// </summary>
public static class Checks
{
    /// <summary>Total failures recorded so far; the runner snapshots it per suite.</summary>
    public static int FailureCount { get; private set; }

    /// <summary>Asserts <paramref name="expected"/> equals <paramref name="actual"/>.</summary>
    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            Fail(what, $"expected {Format(expected)}, got {Format(actual)}");
        }
    }

    /// <summary>Asserts <paramref name="cond"/> is true.</summary>
    public static void True(bool cond, string what)
    {
        if (!cond)
        {
            Fail(what, "expected true, got false");
        }
    }

    /// <summary>Asserts <paramref name="v"/> lies in the closed interval [<paramref name="lo"/>, <paramref name="hi"/>].</summary>
    public static void Between(double v, double lo, double hi, string what)
    {
        if (v < lo || v > hi)
        {
            Fail(what, $"expected a value in [{lo}..{hi}], got {v}");
        }
    }

    /// <summary>Asserts <paramref name="value"/> is not null.</summary>
    public static void NotNull(object? value, string what)
    {
        if (value is null)
        {
            Fail(what, "expected non-null, got null");
        }
    }

    /// <summary>Records a failure (used by the checks above and by the runner for thrown suites).</summary>
    internal static void Fail(string what, string detail)
    {
        FailureCount++;
        Console.WriteLine($"[FAIL] {what}: {detail}");
    }

    private static string Format(object? value) =>
        value switch
        {
            null => "null",
            string s => $"\"{s}\"",
            _ => value.ToString() ?? "null",
        };
}

/// <summary>
/// Runs every suite in this assembly and reports the outcome.
/// </summary>
public static class TestRunner
{
    /// <summary>
    /// Discovers all suites (public static classes with a parameterless
    /// <c>public static void Run()</c>, sorted by name), runs them all, prints
    /// a per-suite summary, and returns the process exit code
    /// (0 iff zero failures).
    /// </summary>
    public static int RunAll()
    {
        // NB: C# `static class` compiles to an abstract sealed class in IL,
        // so suites are abstract — only public, non-nested classes qualify.
        var suites = typeof(TestRunner).Assembly.GetTypes()
            .Where(t => t.IsClass && t.IsPublic && !t.IsNested)
            .Select(t => (Type: t, Run: FindRun(t)))
            .Where(x => x.Run is not null)
            .OrderBy(x => x.Type.Name, StringComparer.Ordinal)
            .ToArray();

        foreach (var (suite, run) in suites)
        {
            int failuresBefore = Checks.FailureCount;
            try
            {
                run!.Invoke(null, null);
            }
            catch (Exception ex)
            {
                // A throwing suite counts as one failure — keep running the rest.
                var real = ex is TargetInvocationException tie && tie.InnerException is { } inner ? inner : ex;
                Checks.Fail(suite.Name, $"threw {real.GetType().Name}: {real.Message}");
            }

            int suiteFailures = Checks.FailureCount - failuresBefore;
            Console.WriteLine(suiteFailures == 0
                ? $"[suite] {suite.Name} … ok"
                : $"[suite] {suite.Name} … {suiteFailures} failure(s)");
        }

        int total = Checks.FailureCount;
        Console.WriteLine(total == 0
            ? $"[runner] {suites.Length} suite(s), 0 failure(s). OK"
            : $"[runner] {suites.Length} suite(s), {total} failure(s).");
        return total == 0 ? 0 : 1;
    }

    private static MethodInfo? FindRun(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .FirstOrDefault(m => m.Name == "Run" && m.ReturnType == typeof(void) && m.GetParameters().Length == 0);
}
