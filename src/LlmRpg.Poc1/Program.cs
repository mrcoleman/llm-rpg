using LlmRpg.Poc1.Chronicler;
using LlmRpg.Poc1.Commands;

namespace LlmRpg.Poc1;

// POC 1 entry point — switch-based subcommand dispatch, following the
// tests/LlmRpg.Inference.Headless harness style. `create` (T5.2),
// `batch` (T5.3) and `show` (T5.6) are implemented; an unknown or
// missing command prints the usage line and exits 2.

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("[poc1] missing command.");
            PrintUsage();
            return 2;
        }

        if (args.Contains("--selftest"))
        {
            return ChroniclerParserSelfTest.Run();
        }

        switch (args[0])
        {
            case "create":
                return CreateCommand.Run(args[1..]);
            case "batch":
                return BatchCommand.Run(args[1..]);
            case "show":
                return ShowCommand.Run(args[1..]);
            default:
                Console.Error.WriteLine($"[poc1] unknown command: {args[0]}");
                PrintUsage();
                return 2;
        }
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("Usage: dotnet run --project src/LlmRpg.Poc1 -c Release -- <command>");
        Console.Error.WriteLine("Commands:");
        Console.Error.WriteLine("  create  Start a new game session");
        Console.Error.WriteLine("          flags: --name <name> (required)  --seed <n>  --premise <text>  --out <dir>");
        Console.Error.WriteLine("  batch   Run a batch of dungeon generations (dungeon-level — full campaigns are slower)");
        Console.Error.WriteLine("          flags: --count <N> (default 20)  --themes <csv> (default all v1)  --floors <min>-<max> (default 1-4)");
        Console.Error.WriteLine("  show    Re-inspect a saved campaign (no regeneration)");
        Console.Error.WriteLine("          flags: --out <root> (required)  --campaign <id> (optional — default: the campaigns/current pointer)");
        Console.Error.WriteLine("  --selftest  Run the Chronicler action-array parser self-test (T6.2; no other flags)");
    }
}