using LlmRpg.Core.Tests;

// Entry point for the Core test harness — a console runner (no xunit).
//
// Discovers every suite in this assembly (a suite is a public static class
// with a parameterless `public static void Run()`; see TestFramework.cs),
// runs them all, and exits non-zero iff anything failed.
//
// Usage:
//   dotnet run --project tests/LlmRpg.Core.Tests -c Release

return TestRunner.RunAll();
