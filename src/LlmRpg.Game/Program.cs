// T5.5: the optional MonoGame grid viewer — when args contain "--grid <dir>",
// run GridViewerGame over the saved campaign files instead of Game1. A missing
// "--grid" value or a missing/unreadable dir → "[grid] …" on stderr + exit 1
// WITHOUT opening a window; load failures (bad dungeon JSON etc.) throw from
// the viewer ctor (before the window opens) and land in the same handler.
// Without "--grid" the Game1 path below runs exactly as before.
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

// T3.1: the optional MonoGame dungeon-walk host — when args contain
// "--explore <dir> [--dungeon <id>]", run DungeonWalkGame over the
// campaign's travelable dungeon list (§12.5 / D8) instead of Game1. A
// missing "--explore" value or a missing/unreadable dir → "[explore] …" on
// stderr + exit 1 WITHOUT opening a window; load failures (bad world.json,
// missing/invalid dungeon map files, no travelable dungeon) throw from the
// host ctor (before the window opens) and land in the same handler. The
// --grid block above and the Game1 path below run exactly as before.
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
        // Named exploreGame, not game: the top-level Game1 local below owns
        // the name in this scope (CS0136) — the --grid block names its host
        // viewer for the same reason.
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

// M2 T3.1 (D2): the town host is the DEFAULT dotnet run path — no args →
// TownGame with the XDG default save root; --root <dir> → TownGame with
// that root (dev/playtest runs never touch the real save dir). --scaffold
// is retired in M3 (T3.1/D10 — Game1 was replaced by the Town/Dialog
// scenes, §17): an explicit token anywhere → "[scaffold] …" on stderr +
// exit 1 WITHOUT a window (the conflict-error precedent it replaces). A
// missing --root value — or a value that is blank/whitespace or another
// flag token ("--root --scaffold" counts as missing) → "[root] …" on
// stderr + exit 1 WITHOUT a window (the POC-2 exit-path convention);
// TownGame ctor/Run failures land in the same [root] handler (the ctor's
// only throw is root resolution — SaveRepository throws when neither
// XDG_DATA_HOME nor HOME is set). The --grid/--explore blocks above run
// first and return early, so this logic only sees arg lists without them.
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
            townRootValueInvalid = true; // --root with no value at all
        }
        else if (args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            // The next token is another flag: it was consumed as --root's
            // (invalid) value and does NOT run its own logic — "--root
            // --scaffold" is a missing-value error, not a scaffold conflict.
            townRootValueInvalid = true;
            i++;
        }
        else
        {
            townRoot = args[i + 1]; // the last valid --root value wins
            i++;
        }
    }
}

// T3.1 (D10): --scaffold is retired — Game1 was replaced by the Town/
// Dialog scenes (§17). An explicit token anywhere in args → the retired
// message on stderr + exit 1 WITHOUT a window (the conflict-error
// precedent this check replaces).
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
    // Named townGame, not game: keeps the town host distinct from the
    // scaffold host above — the --grid/--explore blocks name their hosts
    // distinctly (viewer/exploreGame) for the same clarity reason.
    using var townGame = new LlmRpg.Game.TownGame(new LlmRpg.Game.TownGameOptions(townRoot));
    townGame.Run();
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[root] error: {ex.Message}");
    return 1;
}

return 0;
