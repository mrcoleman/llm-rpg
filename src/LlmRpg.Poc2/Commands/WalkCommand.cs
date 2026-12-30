using LlmRpg.Core;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Poc2.Commands;

// T2.2 — the headless `walk` command (POC 2 phase 2, plan §6): the runtime
// half of the dungeon walkthrough — no combat (M5). Pairs T2.1's pure
// planning surface (WalkTour.CollectTargets + WalkTour.FindPath) with the
// DungeonRunner move surface (T1.3–T1.8): collect the tour targets, walk
// each one step by step (floor alignment via the stairs, locked-door key
// hand-off simulation, the D7 monster marker + simulated victory, the
// position-based warp rule), drain + print every tile event, then persist
// the state file and merge the fired flags into world.json (D12).
//
// FLAGS (orchestrator pins 1–2): `walk --out <root> [--seed <n>] [--create]
// [--campaign <id>] [--dungeon <id>]` — harness switch style mirroring
// src/LlmRpg.Poc1/Commands/CreateCommand.cs. `--out` is REQUIRED (a blank
// root would fall back to the real XDG save dir — D8 forbids it here);
// `--seed` is a non-negative long; `--create` and `--campaign` are mutually
// exclusive; an unknown flag fails. EVERY failure path (parse errors AND
// runtime errors — the whole body is wrapped in try/catch) prints
// `[poc2] walk failed: {message}` + the walk usage block to stderr and
// exits 1 (CreateCommand's single-Fail-path style).
//
// CAMPAIGN RESOLUTION (pin 3): `--create` → CampaignFactory.Create with the
// fixed name "POC 2 Walk" and `--seed ?? 0xC0DE` (the fixed default seed
// keeps the transcript deterministic); else `--campaign <id>`; else the
// campaigns/current pointer; else (nothing at the root) auto-create with
// the same fixed seed. The source line `[poc2] walk: campaign {id}
// ({source})` reports create / campaign-flag / current / auto-create.
//
// DUNGEON SELECTION (D8 / pin 4): `--dungeon <id>` overrides entirely (any
// id on disk — existence is checked by ReadDungeon's FileNotFoundException);
// else the first travelable dungeon from world.json — in index order — per
// QuestOps.IsTravelable (the M9 rule, D-M9-1 — re-pinned from the M4 T2.1
// D2 refinement: an index entry with status "accessible", NO quest entry
// referencing it that is !Visible (the story gate) AND NO POSTED
// (visible+hidden) quest referencing it unless another quest referencing it
// is already unlocked (the story-gate escape — the QuestOps header carries
// the full rule; D2's posted-never-locks clause is superseded,
// owner-approved deviation); none → clean failure, exit 1.
//
// TOUR LOOP (pin 5): the targets iterate in WalkTour order. Per target:
// (a) a DONE target is silently skipped (the resume case — a re-run takes
// ~zero moves); (b) floor alignment walks the runner to the target floor's
// stairs cell (row-major scan, first cell that is not the current position;
// budget: 16 completed hops) — standing on the only such cell uses the
// leave-and-reenter rule (5h: step off in N/E/S/W order, step back ONTO the
// stairs cell so the warp fires); (c) the direct path is BFS strict-first,
// locked-allow-second (unreachable → skip + warn); (d) the step executor
// moves each direction — BlockedLockedDoor triggers the D5 simulated key
// hand-off (TryUnlockDoor + re-issue), BlockedWall is a defensive skip —
// then drains + prints the events and runs the D7 monster check
// (SimulateVictory on an uncleared M/Q cell) after EVERY successful move;
// (e) event lines are `[poc2] floor F (x,y) dir {N/E/S/W}: {Kind} —
// {Detail}` with the runner's post-op position (SimulateVictory events use
// the Facing letter); (f) WARP RULE (refinement 2 — position-based,
// replaces the event-based teleport hazard): after every step, expected =
// posBefore + Delta(dir) on the floor captured BEFORE the move — when the
// runner's floor/position differ from expected, the step warped somewhere:
// the stepped-on cell (floorBefore, expected) equal to the target → done
// (stepping onto a T target fires its flag + warps away; stepping onto an
// N target warps down — both mean the target's action happened), else
// re-path (budget: 8 re-paths, then skip + warn; mid-path N/U crossings
// and unrelated pad warps both land here); (g) a path exhausted without a
// warp ends on the target → done.
//
// TARGET-DONE RULE (refinement 1 — refines pin 5a): a teleport target that
// carries ≥1 FlagPlacement is done ONLY when EVERY flag placed there has
// fired — a warp arrival VISITS the cell but fires nothing (D4), so a
// visited-but-unfired flag-bearing T target is re-approached (the normal
// flow: alignment + BFS + step executor; the approach's last step steps
// onto the T cell directly → the source flag fires + the warp → the warp
// rule marks the target done — the runner can never stand on a T cell
// after an op resolves, so the re-approach is always an ordinary BFS
// path). T targets without flag placements and every non-T target keep the
// plain pin-5a rule: visited ⇒ silently done.
//
// PERSIST (D12 / pin 6): runner.Save writes the state file ONLY; the fired
// flags are then union-merged into world.json (existing flags keep their
// order, new flags append in State.Flags order — idempotent). The summary
// block reports steps, visited / chests / doors / cleared counts, the fired
// flag names, the final floor + position and the skip count.
//
// DETERMINISM (pin 7): no timestamps, no absolute paths in transcript lines
// (the determinism check diffs transcripts across different roots), no
// GUIDs, fixed campaign name + default seed — the same seed always produces
// the byte-identical transcript and the identical state/world files.

/// <summary>
/// The headless walk driver (T2.2): parses the walk flags, resolves the
/// campaign and the dungeon, walks the <see cref="WalkTour"/> target tour
/// through the <see cref="DungeonRunner"/> move surface (printing every tile
/// event), persists the state + merges the flags (D12) and prints the
/// summary.
/// </summary>
internal static class WalkCommand
{
    /// <summary>
    /// The fixed default campaign seed (0xC0DE) — used when neither
    /// <c>--seed</c> nor an existing campaign supplies one, so a fresh
    /// auto-create is reproducible (pin 3/7).
    /// </summary>
    private const long DefaultSeed = 0xC0DE;

    /// <summary>
    /// The fixed campaign name for auto-creation (pin 3 — determinism: the
    /// name lands in campaign.json and the arc, never in the transcript, but
    /// the fixed value keeps every file byte-stable too).
    /// </summary>
    private const string DefaultCampaignName = "POC 2 Walk";

    /// <summary>
    /// The per-target alignment budget (pin 5b): at most 16 completed
    /// stairs hops per target before the target is skipped with a warning.
    /// </summary>
    private const int MaxAlignmentHops = 16;

    /// <summary>
    /// The per-target re-path budget (pin 5f): a teleport that warps away
    /// from an unrelated cell forces a re-path; after more than 8 re-paths
    /// the target is skipped with a warning.
    /// </summary>
    private const int MaxRepans = 8;

    /// <summary>
    /// The outcome of one alignment operation or path step: completed,
    /// the target reached via a warp, a warp re-path, or a skip (the
    /// warning already printed).
    /// </summary>
    private enum OpPhase
    {
        /// <summary>The operation finished normally (no warp interrupted it).</summary>
        Completed,

        /// <summary>The step warped onto the target's cell — the target is done.</summary>
        TargetDone,

        /// <summary>The step warped somewhere else — re-path from the new position.</summary>
        RePath,

        /// <summary>The target must be skipped (the warning is already printed).</summary>
        Skipped,
    }

    /// <summary>
    /// Runs the walk: parses the flags, resolves the campaign and the
    /// dungeon, walks the target tour, persists + merges and prints the
    /// summary. Returns 0 on success, 1 on any failure (message + usage on
    /// stderr).
    /// </summary>
    internal static int Run(string[] args)
    {
        // ---- Args (harness switch style; --flag value) ----
        string? outRoot = null;
        long? seed = null;
        bool create = false; // boolean flag, no value
        string? campaignFlag = null;
        string? dungeonFlag = null;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--out":
                    if (args.Length <= i + 1)
                    {
                        return Fail("--out expects a directory path.");
                    }

                    string outText = args[++i];
                    if (string.IsNullOrWhiteSpace(outText))
                    {
                        return Fail(
                            "--out expects a non-empty directory path "
                            + "(a blank root would fall back to the real XDG save dir — D8).");
                    }

                    outRoot = outText;
                    break;

                case "--seed":
                    if (args.Length <= i + 1)
                    {
                        return Fail("--seed expects an integer.");
                    }

                    string seedText = args[++i];
                    if (!long.TryParse(seedText, out long parsedSeed) || parsedSeed < 0)
                    {
                        return Fail($"--seed expects a non-negative integer, got '{seedText}'.");
                    }

                    seed = parsedSeed;
                    break;

                case "--create":
                    create = true; // boolean flag, no value
                    break;

                case "--campaign":
                    if (args.Length <= i + 1)
                    {
                        return Fail("--campaign expects the campaign id.");
                    }

                    string campaignText = args[++i];
                    if (string.IsNullOrWhiteSpace(campaignText))
                    {
                        return Fail("--campaign expects a non-empty campaign id.");
                    }

                    campaignFlag = campaignText;
                    break;

                case "--dungeon":
                    if (args.Length <= i + 1)
                    {
                        return Fail("--dungeon expects the dungeon id.");
                    }

                    string dungeonText = args[++i];
                    if (string.IsNullOrWhiteSpace(dungeonText))
                    {
                        return Fail("--dungeon expects a non-empty dungeon id.");
                    }

                    dungeonFlag = dungeonText;
                    break;

                default:
                    return Fail($"unknown flag '{args[i]}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(outRoot))
        {
            return Fail("walk requires --out <root>.");
        }

        if (create && campaignFlag is not null)
        {
            return Fail("--create and --campaign are mutually exclusive.");
        }

        // The whole body is wrapped (pin 2): a runtime failure (e.g. the
        // documented FileNotFoundException of ReadDungeon/ReadWorld/Load for
        // --dungeon nosuch) lands here — the same clean failure treatment.
        try
        {
            return Walk(outRoot, seed, create, campaignFlag, dungeonFlag);
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    /// <summary>
    /// The walk body: resolves the campaign (pin 3), selects the dungeon
    /// (D8 / pin 4), runs the target tour (pin 5), persists the state +
    /// merges the flags (D12 / pin 6) and prints the summary.
    /// </summary>
    private static int Walk(string outRoot, long? seed, bool create, string? campaignFlag, string? dungeonFlag)
    {
        // D8: the repository root is ALWAYS explicit — never the real XDG
        // save dir.
        var repo = new SaveRepository(outRoot);

        // ---- Campaign resolution (pin 3) ----
        string campaignId;
        string source;
        if (create)
        {
            CampaignSummary summary = new CampaignFactory().Create(
                new CampaignOptions(DefaultCampaignName, null, seed ?? DefaultSeed, repo, null));
            campaignId = summary.Id;
            source = "create";
        }
        else if (campaignFlag is not null)
        {
            // Existence is validated by the subsequent reads (a missing
            // campaign lands in the FileNotFound catch — exit 1).
            campaignId = campaignFlag;
            source = "campaign-flag";
        }
        else
        {
            string? current = repo.ReadCurrentCampaign();
            if (current is not null)
            {
                campaignId = current;
                source = "current";
            }
            else
            {
                // Nothing at the root — auto-create with the fixed seed.
                CampaignSummary summary = new CampaignFactory().Create(
                    new CampaignOptions(DefaultCampaignName, null, seed ?? DefaultSeed, repo, null));
                campaignId = summary.Id;
                source = "auto-create";
            }
        }

        Console.WriteLine($"[poc2] walk: campaign {campaignId} ({source})");

        // ---- Dungeon selection (D8 / pin 4) ----
        string dungeonId;
        if (dungeonFlag is not null)
        {
            // The override skips the travelable rule entirely — any id on
            // disk (existence checked by ReadDungeon).
            dungeonId = dungeonFlag;
        }
        else
        {
            WorldState world = repo.ReadWorld(campaignId);
            dungeonId = SelectTravelableDungeon(world)
                ?? throw new InvalidOperationException(
                    "no travelable dungeon — every accessible dungeon index entry is "
                    + "referenced by a hidden or invisible quest; pass --dungeon <id> to override.");
        }

        Console.WriteLine($"[poc2] walk: dungeon {dungeonId}");

        // Load the runner (a missing state file spawns at floor 0's 'E' —
        // the resume case rehydrates the saved state instead).
        DungeonRunner runner = DungeonRunner.Load(repo, campaignId, dungeonId);

        // ---- The tour (pin 5) ----
        IReadOnlyList<(int Floor, int X, int Y)> targets = WalkTour.CollectTargets(runner.Dungeon);
        int skips = 0;
        foreach ((int floor, int x, int y) in targets)
        {
            // (a) A done target is silently skipped (resume case, or crossed
            // en route) — no warn, no skip count. Refinement 1: a
            // flag-bearing teleport target counts as done only when its
            // placed flags have fired (a warp arrival visits but never
            // fires — D4).
            if (IsTargetDone(runner, (floor, x, y), DungeonCells.CellKey(floor, x, y)))
            {
                continue;
            }

            if (!WalkTarget(runner, (floor, x, y)))
            {
                skips++;
            }
        }

        // ---- Persist (D12 / pin 6) ----
        runner.Save(repo, campaignId); // the state file ONLY — the merge below is D12's job.

        WorldState finalWorld = repo.ReadWorld(campaignId);
        var mergedFlags = new List<string>(finalWorld.Flags);
        foreach (string flag in runner.State.Flags)
        {
            // Union: existing world flags keep their order; new flags append
            // in State.Flags order (ordinal comparison) — idempotent.
            if (!mergedFlags.Contains(flag, StringComparer.Ordinal))
            {
                mergedFlags.Add(flag);
            }
        }

        repo.WriteWorld(campaignId, finalWorld with { Flags = mergedFlags });

        // ---- Summary (pin 6) ----
        PrintSummary(runner, dungeonId, skips);
        return 0;
    }

    /// <summary>
    /// The M9 travelable rule via the shared <see cref="QuestOps.IsTravelable"/>
    /// helper (M9 / D-M9-1 — re-pinned from the M4 T2.1 D2 refinement): the
    /// FIRST world.json dungeon index entry (index order) the helper admits —
    /// status "accessible", NO quest entry referencing it that is
    /// <c>!Visible</c> (the story gate) AND NO POSTED (visible+hidden) quest
    /// referencing it unless another quest referencing it is already
    /// unlocked (the story-gate escape) — or null when none qualifies. The
    /// QuestOps header carries the full rule + the owner-approved deviation
    /// from D2's posted-never-locks clause.
    /// </summary>
    private static string? SelectTravelableDungeon(WorldState world)
    {
        foreach (DungeonIndexEntry entry in world.Dungeons)
        {
            if (QuestOps.IsTravelable(world, entry.Id))
            {
                return entry.Id;
            }
        }

        return null;
    }

    /// <summary>
    /// Walks ONE tour target (pin 5): floor alignment, the direct path and
    /// the step executor, with the warp re-path loop (refinement 2). Returns
    /// true when the target is done (reached, visited or warped onto), false
    /// when it is skipped (the <c>[poc2] skip</c> warning is already
    /// printed).
    /// </summary>
    private static bool WalkTarget(DungeonRunner runner, (int Floor, int X, int Y) target)
    {
        string cellKey = DungeonCells.CellKey(target.Floor, target.X, target.Y);
        int repans = 0;        // the warp re-path budget (refinement 2)
        int alignmentHops = 0; // the stairs-hop budget (pin 5b — per target)

        while (true) // the per-target loop — restarts on a warp re-path
        {
            // (a) The target may be done already (visited en route, the run
            // resumed onto it — or, refinement 1, a flag-bearing teleport
            // target whose placed flags have all fired) — silently done.
            if (IsTargetDone(runner, target, cellKey))
            {
                return true;
            }

            // (b) FLOOR ALIGNMENT — cross-floor teleports and stair arrivals
            // can strand the runner on the wrong floor.
            bool alignInterrupted = false;
            while (runner.FloorIndex != target.Floor)
            {
                if (alignmentHops >= MaxAlignmentHops)
                {
                    PrintSkip(target, "alignment hop cap");
                    return false;
                }

                OpPhase phase = AlignOneHop(runner, target);
                if (phase == OpPhase.Skipped)
                {
                    return false; // the warning is already printed
                }

                if (phase == OpPhase.RePath)
                {
                    repans++;
                    if (repans > MaxRepans)
                    {
                        PrintSkip(target, "re-path cap");
                        return false;
                    }

                    alignInterrupted = true;
                    break; // restart the per-target loop from (a)/(b)
                }

                if (phase == OpPhase.TargetDone)
                {
                    return true; // defensive — cannot fire during alignment (the floors differ)
                }

                alignmentHops++;
                // Completed (defensive under refinement 2 — an intended
                // alignment warp surfaces as RePath): the loop re-checks
                // the floor.
            }

            if (alignInterrupted)
            {
                continue; // restart from (a)/(b) with the new position
            }

            // (c) DIRECT PATH — strict BFS first, locked-allow second.
            IReadOnlyList<Direction>? path =
                WalkTour.FindPath(runner.CurrentGrid, runner.Position, (target.X, target.Y), allowLocked: false)
                ?? WalkTour.FindPath(runner.CurrentGrid, runner.Position, (target.X, target.Y), allowLocked: true);
            if (path is null)
            {
                PrintSkip(target, "unreachable");
                return false;
            }

            // (d)–(g): walk the path with the step executor.
            OpPhase phase2 = WalkPath(runner, path, target);
            if (phase2 == OpPhase.Skipped)
            {
                return false;
            }

            if (phase2 == OpPhase.TargetDone)
            {
                return true; // the warp landed on the target's cell
            }

            if (phase2 == OpPhase.RePath)
            {
                repans++;
                if (repans > MaxRepans)
                {
                    PrintSkip(target, "re-path cap");
                    return false;
                }

                continue; // restart from (a)/(b) with the new position
            }

            // (g): the path was exhausted without a warp — the last cell IS
            // the target (its events already printed).
            return true;
        }
    }

    /// <summary>
    /// The target-DONE rule (pin 5a + refinement 1): a teleport target that
    /// carries ≥1 <see cref="FlagPlacement"/> is done ONLY when EVERY flag
    /// placed there has fired (<see cref="DungeonState.Flags"/>) — a warp
    /// arrival VISITS the cell but fires nothing (D4), so a
    /// visited-but-unfired flag-bearing "T" target is NOT done: the caller
    /// re-approaches it (the normal flow — alignment + BFS + step executor;
    /// the approach's last step steps onto the "T" cell directly → the
    /// source flag fires + the warp → the warp rule marks the target done;
    /// the runner can never stand on a "T" cell after an op resolves, so
    /// the re-approach is always an ordinary BFS path). Every other target
    /// — including "T" targets WITHOUT flag placements — is done when its
    /// cell key is in <see cref="DungeonState.Visited"/> (pin 5a: the
    /// resume case, or crossed en route).
    /// </summary>
    private static bool IsTargetDone(DungeonRunner runner, (int Floor, int X, int Y) target, string cellKey)
    {
        if (IsFlagBearingTeleportTarget(runner.Dungeon, target))
        {
            foreach (FlagPlacement placement in runner.Dungeon.Flags)
            {
                if (placement.Floor == target.Floor && placement.X == target.X && placement.Y == target.Y
                    && !runner.State.Flags.Contains(placement.Name, StringComparer.Ordinal))
                {
                    return false; // visited-but-unfired (e.g. a warp arrival) → re-approach
                }
            }

            return true; // every placed flag fired
        }

        return runner.State.Visited.Contains(cellKey);
    }

    /// <summary>
    /// True when <paramref name="target"/>'s tile is <see
    /// cref="TileCode.Teleport"/> AND at least one <see
    /// cref="FlagPlacement"/> sits on the cell — the refinement-1 trigger
    /// (the cheap flag-scan runs first; the tile check parses the target
    /// floor's grid only for flag-bearing cells).
    /// </summary>
    private static bool IsFlagBearingTeleportTarget(DungeonFile dungeon, (int Floor, int X, int Y) target)
    {
        bool hasFlag = false;
        foreach (FlagPlacement placement in dungeon.Flags)
        {
            if (placement.Floor == target.Floor && placement.X == target.X && placement.Y == target.Y)
            {
                hasFlag = true;
                break;
            }
        }

        if (!hasFlag)
        {
            return false;
        }

        return GetFloorGrid(dungeon, target.Floor).Get(target.X, target.Y) == TileCode.Teleport;
    }

    /// <summary>
    /// Parses floor <paramref name="floor"/>'s grid from the map file's tile
    /// rows (the <see cref="DungeonRunner"/> caches its grids privately —
    /// the target-tile check parses on demand; the grids are small and the
    /// tour visits every target once).
    /// </summary>
    private static Grid GetFloorGrid(DungeonFile dungeon, int floor) =>
        Grid.FromRowStrings(dungeon.Floors[floor].Tiles.Split('\n'));

    /// <summary>
    /// One floor-alignment hop (pin 5b/5h): walks the runner to the stairs
    /// cell of the current floor that leads toward the target floor (the
    /// first row-major cell with the needed tile that is NOT the runner's
    /// current position), or — when the runner stands on the ONLY such cell
    /// — applies the leave-and-reenter rule (step off in N/E/S/W order,
    /// step back ONTO the stairs cell so the warp fires). Under refinement
    /// 2 the warp rule inside the step executor reports the hop's intended
    /// warp (and any mid-route N/U crossing or unrelated pad warp) as
    /// <see cref="OpPhase.RePath"/> — the alignment loop restarts the
    /// per-target loop from the new floor.
    /// </summary>
    private static OpPhase AlignOneHop(DungeonRunner runner, (int Floor, int X, int Y) target)
    {
        // Toward the target floor: down-stairs when below it, up-stairs
        // when above it (D3 partners are guaranteed by the generator).
        TileCode stairsTile = target.Floor > runner.FloorIndex
            ? TileCode.StairsDown
            : TileCode.StairsUp;

        IReadOnlyList<(int X, int Y)> stairsCells = FindStairsCells(runner, stairsTile);
        if (stairsCells.Count == 0)
        {
            PrintSkip(target, "no stairs to the target floor");
            return OpPhase.Skipped;
        }

        // Prefer the first cell that is NOT the runner's current position.
        (int X, int Y)? stairsCell = stairsCells.FirstOrDefault(cell => cell != runner.Position);
        if (stairsCell is (int sx, int sy))
        {
            // Strict BFS first, locked-allow second (the door key hand-off
            // may be needed on the way to the stairs).
            IReadOnlyList<Direction>? path =
                WalkTour.FindPath(runner.CurrentGrid, runner.Position, (sx, sy), allowLocked: false)
                ?? WalkTour.FindPath(runner.CurrentGrid, runner.Position, (sx, sy), allowLocked: true);
            if (path is null)
            {
                PrintSkip(target, "unreachable");
                return OpPhase.Skipped;
            }

            // The last step lands ON the stairs cell — the D3 warp fires;
            // the warp rule inside WalkPath reports it as RePath (the
            // stepped cell sits on THIS floor, the target on another — the
            // floors differ during alignment), so the alignment loop
            // restarts from the new floor.
            return WalkPath(runner, path, target);
        }

        // The runner stands on the only stairs cell of this floor —
        // leave-and-reenter (pin 5h).
        return LeaveAndReenter(runner, target);
    }

    /// <summary>
    /// The leave-and-reenter rule (pin 5h + refinement 2): the runner
    /// stands on the only stairs cell of the current floor (the generator
    /// paints exactly one "U" per floor &gt; 0 — a mid-route "N" crossing
    /// lands the runner exactly there) — try the four directions in N/E/S/W
    /// order: <c>Move(d)</c> off the cell (the first non-blocked direction),
    /// then <c>Move(Opposite(d))</c> steps back ONTO the stairs cell so the
    /// stair warp fires. Both steps go through the same step-executor
    /// treatment (drain + print + monster check + the refinement-2 warp
    /// rule): a warp mid-cycle — the intended stair warp or anything
    /// unexpected — reports <see cref="OpPhase.RePath"/> (the stepped cell
    /// sits on THIS floor, the target on another), so the caller restarts
    /// the per-target loop from the new floor. All four directions blocked →
    /// alignment impossible → skip + warn.
    /// </summary>
    private static OpPhase LeaveAndReenter(DungeonRunner runner, (int Floor, int X, int Y) target)
    {
        Direction[] directions = [Direction.North, Direction.East, Direction.South, Direction.West];
        foreach (Direction dir in directions)
        {
            (int X, int Y) posBefore = runner.Position;
            int floorBefore = runner.FloorIndex;

            StepResult result = runner.Move(dir);
            if (result != StepResult.Moved)
            {
                // Blocked (wall / locked door) — drain + print any event the
                // blocked move emitted (the D5 DoorLocked note), then try
                // the next direction.
                PrintEvents(runner, runner.DrainEvents(), DirLetter(dir));
                continue;
            }

            // Drain + print the move's events, then the D7 monster check.
            IReadOnlyList<TileEvent> events = runner.DrainEvents();
            PrintEvents(runner, events, DirLetter(dir));
            SimulateVictoryIfNeeded(runner);

            // The warp rule (refinement 2): a warped leave step (an
            // unrelated pad or stairs tile adjacent to the cell) re-paths.
            OpPhase? phase = WarpCheck(runner, target, floorBefore, posBefore, dir);
            if (phase.HasValue)
            {
                return phase.Value;
            }

            // Step back ONTO the stairs cell — the D3 warp fires (the cell
            // is walkable, so the move always succeeds; the defensive
            // branch below never fires on generated dungeons). The
            // step-back's warp is the hop's intended warp — the warp rule
            // still reports it (the stepped cell sits on THIS floor), so
            // the caller restarts from the new floor.
            Direction back = DungeonRunner.Opposite(dir);
            (int X, int Y) posBack = runner.Position; // the adjacent cell
            StepResult backResult = runner.Move(back);
            if (backResult != StepResult.Moved)
            {
                PrintEvents(runner, runner.DrainEvents(), DirLetter(back));
                PrintSkip(target, "blocked");
                return OpPhase.Skipped;
            }

            IReadOnlyList<TileEvent> backEvents = runner.DrainEvents();
            PrintEvents(runner, backEvents, DirLetter(back));
            SimulateVictoryIfNeeded(runner);

            return WarpCheck(runner, target, floorBefore, posBack, back) ?? OpPhase.Completed;
        }

        // All four directions blocked — alignment impossible.
        PrintSkip(target, "no way off the stairs cell");
        return OpPhase.Skipped;
    }

    /// <summary>
    /// The step executor's path walk (pin 5d–5g + refinement 2): for every
    /// direction of the path — capture the position + floor BEFORE the move,
    /// <c>Move(dir)</c>, handle <see cref="StepResult.BlockedLockedDoor"/>
    /// with the D5 simulated key hand-off (<c>TryUnlockDoor</c> + re-issue)
    /// and <see cref="StepResult.BlockedWall"/> as a defensive skip — then
    /// drain + print the events, run the D7 monster check (the post-op
    /// standing cell; warps land on "T"/"E" or stairs partners, never
    /// "M"/"Q", so the order is safe) and apply the warp rule: the step
    /// warped somewhere → the stepped cell (floor BEFORE the move) equal to
    /// the target → <see cref="OpPhase.TargetDone"/>, otherwise →
    /// <see cref="OpPhase.RePath"/>.
    /// </summary>
    private static OpPhase WalkPath(DungeonRunner runner, IReadOnlyList<Direction> path, (int Floor, int X, int Y) target)
    {
        foreach (Direction dir in path)
        {
            (int X, int Y) posBefore = runner.Position;
            int floorBefore = runner.FloorIndex;

            StepResult result = runner.Move(dir);

            if (result == StepResult.BlockedLockedDoor)
            {
                // D5: the simulated key hand-off — unlock the adjacent door,
                // then re-issue the move (the DoorLocked + DoorUnlocked +
                // crossing events all drain together below).
                if (!runner.TryUnlockDoor(dir))
                {
                    PrintEvents(runner, runner.DrainEvents(), DirLetter(dir));
                    PrintSkip(target, "door would not unlock");
                    return OpPhase.Skipped;
                }

                result = runner.Move(dir);
                if (result != StepResult.Moved)
                {
                    // Defensive — the unlock just succeeded; a blocked
                    // outcome here is a state inconsistency.
                    PrintEvents(runner, runner.DrainEvents(), DirLetter(dir));
                    PrintSkip(target, "blocked");
                    return OpPhase.Skipped;
                }
            }
            else if (result == StepResult.BlockedWall)
            {
                // Defensive — a path cell is walkable (BFS); a blocked
                // outcome here is a state inconsistency.
                PrintSkip(target, "blocked");
                return OpPhase.Skipped;
            }

            // Drain + print the move's events (the runner's position is the
            // post-op one — a stairs/teleport warp already moved it).
            IReadOnlyList<TileEvent> events = runner.DrainEvents();
            PrintEvents(runner, events, DirLetter(dir));

            // The D7 monster check after EVERY successful move, wherever it
            // happens (target walk, alignment transit or leave-and-reenter).
            SimulateVictoryIfNeeded(runner);

            // The warp rule (refinement 2): a warped step ends the walk —
            // the target reached (done) or re-path from the new position.
            OpPhase? phase = WarpCheck(runner, target, floorBefore, posBefore, dir);
            if (phase.HasValue)
            {
                return phase.Value;
            }
        }

        // (g): the path was exhausted without a warp — the last cell IS
        // the target.
        return OpPhase.Completed;
    }

    /// <summary>
    /// The warp rule (refinement 2 — position-based, replaces the
    /// event-based teleport hazard): <c>expected = posBefore +
    /// Delta(dir)</c> on <paramref name="floorBefore"/> (both captured
    /// BEFORE the step). When the runner's floor/position differ from
    /// expected, the step warped somewhere (a stairs transition, a teleport
    /// warp): the stepped cell (<paramref name="floorBefore"/>, expected)
    /// equal to the current tour target → <see cref="OpPhase.TargetDone"/>
    /// (the target's action happened — stepping onto a "T" target fires its
    /// flag + warps away; stepping onto an "N" target warps down), else →
    /// <see cref="OpPhase.RePath"/> (mid-route "N"/"U" crossings and
    /// unrelated pad warps land here; the caller counts the re-path budget).
    /// A step that did not warp — including a "no pair — stay" teleport
    /// (the position equals expected) — returns null: the path continues.
    /// </summary>
    private static OpPhase? WarpCheck(
        DungeonRunner runner, (int Floor, int X, int Y) target, int floorBefore, (int X, int Y) posBefore, Direction dir)
    {
        (int dx, int dy) = DungeonRunner.Delta(dir);
        (int X, int Y) expected = (posBefore.X + dx, posBefore.Y + dy);
        if (runner.FloorIndex == floorBefore && runner.Position == expected)
        {
            return null; // no warp — the step landed where the path expected
        }

        (int Floor, int X, int Y) stepped = (floorBefore, expected.X, expected.Y);
        return stepped == target ? OpPhase.TargetDone : OpPhase.RePath;
    }

    /// <summary>
    /// The D7 monster check (pin 5d): when the runner stands on an uncleared
    /// <see cref="TileCode.MonsterSpawn"/> / <see cref="TileCode.QuestTrigger"/>
    /// cell, <c>SimulateVictory()</c> fires (it guards the tile + cleared
    /// checks itself) and its events drain + print with the Facing letter
    /// (the op has no move direction).
    /// </summary>
    private static void SimulateVictoryIfNeeded(DungeonRunner runner)
    {
        TileCode tile = runner.CurrentGrid.Get(runner.Position.X, runner.Position.Y);
        if ((tile == TileCode.MonsterSpawn || tile == TileCode.QuestTrigger) && runner.SimulateVictory())
        {
            PrintEvents(runner, runner.DrainEvents(), DirLetter(runner.Facing));
        }
    }

    /// <summary>
    /// The stairs-cell scan for one alignment hop: every cell of
    /// <paramref name="tile"/> on the runner's current floor in row-major
    /// order (y outer, x inner — the <see cref="DungeonState.Spawn"/>
    /// convention).
    /// </summary>
    private static IReadOnlyList<(int X, int Y)> FindStairsCells(DungeonRunner runner, TileCode tile)
    {
        Grid grid = runner.CurrentGrid;
        var cells = new List<(int X, int Y)>();
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == tile)
                {
                    cells.Add((x, y));
                }
            }
        }

        return cells;
    }

    /// <summary>
    /// Prints one drained event per line (pin 5e):
    /// <c>[poc2] floor {F} ({x},{y}) dir {D}: {Kind} — {Detail}</c> — the
    /// runner's post-op floor/position, the move's direction letter (or the
    /// Facing letter for the SimulateVictory ops) and the pinned Detail
    /// string verbatim.
    /// </summary>
    private static void PrintEvents(DungeonRunner runner, IReadOnlyList<TileEvent> events, char dirLetter)
    {
        foreach (TileEvent ev in events)
        {
            Console.WriteLine(
                $"[poc2] floor {runner.FloorIndex} ({runner.Position.X},{runner.Position.Y}) "
                + $"dir {dirLetter}: {ev.Kind} — {ev.Detail}");
        }
    }

    /// <summary>
    /// The direction letter (N/E/S/W) for an event line (pin 5e).
    /// </summary>
    private static char DirLetter(Direction dir) => dir switch
    {
        Direction.North => 'N',
        Direction.East => 'E',
        Direction.South => 'S',
        Direction.West => 'W',
        _ => '?',
    };

    /// <summary>
    /// Prints the <c>[poc2] skip</c> warning for an unreachable / capped /
    /// blocked target (pin 5): <c>[poc2] skip: floor {F} ({x},{y})
    /// {reason}</c>. The caller counts the skip.
    /// </summary>
    private static void PrintSkip((int Floor, int X, int Y) target, string reason) =>
        Console.WriteLine($"[poc2] skip: floor {target.Floor} ({target.X},{target.Y}) {reason}");

    /// <summary>
    /// The <c>[poc2]</c>-prefixed walk summary (pin 6): steps taken, visited
    /// count, opened chests, unlocked doors, cleared cells, the fired flag
    /// names (<c>(none)</c> when empty), the final floor + position, the
    /// skip count and the campaign-relative state-file line (no absolute
    /// paths — determinism).
    /// </summary>
    private static void PrintSummary(DungeonRunner runner, string dungeonId, int skips)
    {
        DungeonState state = runner.State;

        Console.WriteLine("[poc2] ------------------------------------------------------------");
        Console.WriteLine("[poc2] walk summary");
        SummaryLine("steps:", state.StepsTaken.ToString());
        SummaryLine("visited:", state.Visited.Count.ToString());
        SummaryLine("chests:", state.OpenedChests.Count.ToString());
        SummaryLine("doors:", state.UnlockedDoors.Count.ToString());
        SummaryLine("cleared:", state.ClearedCells.Count.ToString());
        SummaryLine("flags:", state.Flags.Count == 0 ? "(none)" : string.Join(", ", state.Flags));
        SummaryLine("final:", $"floor {runner.FloorIndex} ({runner.Position.X},{runner.Position.Y})");
        SummaryLine("skips:", skips.ToString());
        SummaryLine("state:", $"dungeons/{dungeonId}.state.json written");
        Console.WriteLine("[poc2] ------------------------------------------------------------");
    }

    /// <summary>One aligned <c>[poc2]</c> summary line ("label" padded to 13 chars).</summary>
    private static void SummaryLine(string label, string value) =>
        Console.WriteLine($"[poc2]   {label,-13} {value}");

    /// <summary>
    /// Prints the arg/runtime error (with the <c>[poc2] walk failed:</c>
    /// prefix) and the walk usage to stderr and returns the failure exit
    /// code 1 (pin 2 — every failure path of this command exits 1).
    /// </summary>
    private static int Fail(string message)
    {
        Console.Error.WriteLine($"[poc2] walk failed: {message}");
        PrintWalkUsage();
        return 1;
    }

    private static void PrintWalkUsage()
    {
        Console.Error.WriteLine("Usage: dotnet run --project src/LlmRpg.Poc2 -c Release -- walk [options]");
        Console.Error.WriteLine("  --out <root>        save root (required) — campaigns live under <root>/campaigns/ "
            + "(D8 — never the real save dir)");
        Console.Error.WriteLine("  --seed <n>         campaign seed for creation, non-negative integer (default: 0xC0DE)");
        Console.Error.WriteLine("  --create           create a fresh campaign instead of loading one");
        Console.Error.WriteLine("  --campaign <id>    walk an existing campaign (mutually exclusive with --create)");
        Console.Error.WriteLine("  --dungeon <id>     walk a specific dungeon (overrides the travelable selection)");
    }
}
