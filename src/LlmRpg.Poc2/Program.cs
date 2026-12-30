using LlmRpg.Poc2.Commands;

namespace LlmRpg.Poc2;

// POC 2 entry point — switch-based subcommand dispatch, following the
// src/LlmRpg.Poc1 harness style. `walk` (T2.2 — the headless dungeon
// walkthrough, no combat) is implemented; `play` is not implemented yet;
// an unknown or missing command prints the usage line and exits 2.

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("[poc2] missing command.");
            PrintUsage();
            return 2;
        }

        switch (args[0])
        {
            case "walk":
                return WalkCommand.Run(args[1..]);
            case "play":
                Console.WriteLine("[poc2] play: not implemented yet.");
                return 0;
            default:
                Console.Error.WriteLine($"[poc2] unknown command: {args[0]}");
                PrintUsage();
                return 2;
        }
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("Usage: dotnet run --project src/LlmRpg.Poc2 -c Release -- <command>");
        Console.Error.WriteLine("Commands:");
        Console.Error.WriteLine("  walk  Walk a dungeon headlessly — the target tour + step executor (no combat)");
        Console.Error.WriteLine("        flags: --out <root> (required)  --seed <n>  --create  --campaign <id>  --dungeon <id>");
        Console.Error.WriteLine("  play  Play the game (placeholder — not implemented yet)");
    }
}
