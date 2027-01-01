// "--grid <dir>": run GridViewerGame over the saved campaign files.
// A missing value or unreadable dir, and ctor load failures, print
// "[grid] …" to stderr and exit 1 without opening a window.
for (int i = 0; i < args.Length; i++)
{
    if (args[i] != "--grid")
    {
        continue;
    }

    if (i + 1 >= args.Length)
    {
        Console.Error.WriteLine("[grid] error: --grid requires a directory argument (a T5.2 campaign dir with dungeons/dg_*.json).");
        return 1;
    }

    string gridDir = args[i + 1];
    if (!Directory.Exists(gridDir))
    {
        Console.Error.WriteLine($"[grid] error: directory not found or unreadable: {gridDir}");
        return 1;
    }

    try
    {
        using var viewer = new LlmRpg.Game.GridViewerGame(gridDir);
        viewer.Run();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[grid] error: {ex.Message}");
        return 1;
    }

    return 0;
}

// "--explore <dir> [--dungeon <id>]": run DungeonWalkGame over the
// campaign's travelable dungeons. A missing value or unreadable dir, and
// ctor load failures, print "[explore] …" to stderr and exit 1 without
// opening a window.
for (int i = 0; i < args.Length; i++)
{
    if (args[i] != "--explore")
    {
        continue;
    }

    if (i + 1 >= args.Length)
    {
        Console.Error.WriteLine("[explore] error: --explore requires a directory argument (a campaign dir with world.json + dungeons/).");
        return 1;
    }

    string exploreDir = args[i + 1];
    if (!Directory.Exists(exploreDir))
    {
        Console.Error.WriteLine($"[explore] error: directory not found or unreadable: {exploreDir}");
        return 1;
    }

    // Optional --dungeon <id> override (D8) — scanned over the WHOLE arg list
    // (the directory slot i + 1 is never a --dungeon value), so
    // "--dungeon <id> --explore <dir>" works too.
    string? dungeonOverride = null;
    for (int j = 0; j < args.Length; j++)
    {
        if (j == i + 1 || args[j] != "--dungeon")
        {
            continue;
        }

        if (j + 1 >= args.Length)
        {
            Console.Error.WriteLine("[explore] error: --dungeon expects the dungeon id.");
            return 1;
        }

        dungeonOverride = args[j + 1];
        break;
    }

    try
    {
        // Distinct name: top-level locals share one scope (CS0136).
        using var exploreGame = new LlmRpg.Game.DungeonWalkGame(exploreDir, dungeonOverride);
        exploreGame.Run();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[explore] error: {ex.Message}");
        return 1;
    }

    return 0;
}

// Default path: TownGame with the XDG save root, or --root <dir>.
// --scaffold is retired (see below). A missing, blank, or flag-like
// --root value prints "[root] …" to stderr and exits 1 without a window;
// ctor/Run failures land in the same handler.
string? townRoot = null;
bool townRootSeen = false;
bool townRootValueInvalid = false;

for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--root")
    {
        townRootSeen = true;
        if (i + 1 >= args.Length)
        {
            townRootValueInvalid = true;
        }
        else if (args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            // The next token is another flag: consumed as --root's invalid
            // value and does not run its own logic.
            townRootValueInvalid = true;
            i++;
        }
        else
        {
            townRoot = args[i + 1]; // last valid --root value wins
            i++;
        }
    }
}

// --scaffold is retired: any such token prints to stderr and exits 1
// without a window.
if (args.Contains("--scaffold"))
{
    Console.Error.WriteLine(
        "[scaffold] error: retired in M3 — the dialog scene replaced it (§17).");
    return 1;
}

if (townRootSeen && townRootValueInvalid)
{
    Console.Error.WriteLine(
        "[root] error: --root requires a directory argument (the save root — XDG default when omitted).");
    return 1;
}

if (townRootSeen && string.IsNullOrWhiteSpace(townRoot))
{
    Console.Error.WriteLine(
        "[root] error: --root requires a non-blank directory argument (the save root — XDG default when omitted).");
    return 1;
}

try
{
    // Distinct name: top-level locals share one scope (CS0136).
    using var townGame = new LlmRpg.Game.TownGame(new LlmRpg.Game.TownGameOptions(townRoot));
    townGame.Run();
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[root] error: {ex.Message}");
    return 1;
}

return 0;
