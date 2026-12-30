using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;

namespace LlmRpg.Poc1.Commands;

// T5.6 — the `show` subcommand: re-inspect a saved campaign (NO
// regeneration) — every campaign file is read BACK through the
// SaveRepository readers (the save round-trip, like create) and printed
// in six `[poc1]` sections: campaign meta (id, name, seed, castle
// variant, day, phase, story_step, status, premise, out root + campaign
// dir), party (active/reserve split), inventory (gold, amber shards,
// items), quests (from the arc — story/arc.json is the richer source;
// world.Quests mirrors these rows), world (flags + the dungeon index),
// and — for every dungeon in world.json's index (the authoritative
// saved-dungeon list), every floor — the GridAsciiRenderer lines
// VERBATIM plus a stats line with IDENTICAL semantics/format to
// CreateCommand's (dead ends: plain Grid.IsWalkable degree-1 count —
// 'E'/'X' NOT excluded; feature counts by kind, fixed order
// monster_party/chest/decor; validation: the D5 root rule — floor 0 →
// the 'E' cell, floors > 0 → the 'U' cell, row-major scan →
// DungeonGenerator.ValidateFloor; a missing rule tile counts as fail).
//
// ARGS (harness switch style, mirroring CreateCommand): `--out <root>`
// is REQUIRED — same semantics as create's --out (the campaign lives at
// <root>/campaigns/<id>/; D8 — no implicit default, never the real XDG
// save dir; blank/missing → usage error). `--campaign <id>` is optional;
// the default is repo.ReadCurrentCampaign() (the campaigns/current
// pointer). Unknown flag → usage error.
//
// EXIT CODES (CreateCommand's convention — NOT BatchCommand's exit-2
// usage convention): 0 on success, 1 on EVERY failure path. Arg errors
// go through the Fail pattern (message + show usage on stderr); the
// unresolvable campaign (no --campaign and no current pointer) and every
// read failure (missing/corrupt files — SaveRepository throws) print a
// clean `[poc1] show failed: ...` message on stderr.
//
// SELF-CONTAINED: no changes to LlmRpg.Core or CreateCommand — the
// private stats helpers (dead ends, feature counts, the validation root
// scan) duplicate CreateCommand's semantics here (DungeonGenerator.
// FindValidationRoot is internal, so the root is a local row-major scan
// exactly like CreateCommand.ValidateFloorResult).

internal static class ShowCommand
{
    /// <summary>
    /// The three A.3 feature kinds in fixed print order (FeatureEntry.Kind
    /// values: monster_party / chest / decor) — same as CreateCommand.
    /// </summary>
    private static readonly string[] FeatureKinds = ["monster_party", "chest", "decor"];

    /// <summary>
    /// Runs the show: parses the flags, resolves the campaign id, reads
    /// every campaign file back from disk and prints the six sections.
    /// Returns 0 on success, 1 on any failure (message on stderr).
    /// </summary>
    internal static int Run(string[] args)
    {
        // ---- Args (harness switch style; --flag value; mirrors CreateCommand) ----
        string? campaignId = null;
        string? outDir = null;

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

                    outDir = outText;
                    break;

                case "--campaign":
                    if (args.Length <= i + 1)
                    {
                        return Fail("--campaign expects a campaign id.");
                    }

                    string campaignText = args[++i];
                    if (string.IsNullOrWhiteSpace(campaignText))
                    {
                        return Fail("--campaign expects a non-empty campaign id.");
                    }

                    campaignId = campaignText;
                    break;

                default:
                    return Fail($"unknown flag '{args[i]}'.");
            }
        }

        // D8: --out is REQUIRED for show — no implicit default (unlike
        // create's temp-dir fallback, show never guesses a root).
        if (string.IsNullOrWhiteSpace(outDir))
        {
            return Fail(
                "show requires --out <root> (the repository root — the campaign "
                + "lives at <root>/campaigns/<id>/; D8 — no implicit default).");
        }

        var repo = new SaveRepository(outDir);
        string? resolvedId = campaignId ?? repo.ReadCurrentCampaign();
        if (resolvedId is null)
        {
            Console.Error.WriteLine(
                $"[poc1] show failed: no campaign to show — --campaign was not given "
                + $"and campaigns/current is unset under '{outDir}'.");
            return 1;
        }

        Console.WriteLine($"[poc1] show: campaign={resolvedId}");

        try
        {
            // Read every campaign file back (the save round-trip, like create).
            CampaignMeta meta = repo.ReadCampaignMeta(resolvedId);
            PartyFile party = repo.ReadParty(resolvedId);
            InventoryFile inventory = repo.ReadInventory(resolvedId);
            WorldState world = repo.ReadWorld(resolvedId);
            StoryArcFile arc = repo.ReadArc(resolvedId);

            // Dungeons: world.json's index is the authoritative saved-dungeon
            // list — read each entry back (world-index order).
            var dungeons = new List<DungeonFile>(world.Dungeons.Count);
            foreach (DungeonIndexEntry entry in world.Dungeons)
            {
                dungeons.Add(repo.ReadDungeon(resolvedId, entry.Id));
            }

            PrintCampaignSection(meta, resolvedId, outDir);
            PrintPartySection(party);
            PrintInventorySection(inventory);
            PrintQuestSection(arc);
            PrintWorldSection(world);
            PrintDungeonSections(dungeons);

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[poc1] show failed: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Section 1 — the `[poc1]`-prefixed campaign block: id, name, seed,
    /// castle variant, day, phase, story_step, status, premise (or
    /// "(none)"), the out root AND the campaign dir (mirroring
    /// CreateCommand's summary idiom — both paths printed so the files
    /// are easy to find).
    /// </summary>
    private static void PrintCampaignSection(CampaignMeta meta, string campaignId, string outRoot)
    {
        Console.WriteLine("[poc1] ------------------------------------------------------------");
        Console.WriteLine("[poc1] campaign");
        SummaryLine("id:", campaignId);
        SummaryLine("name:", meta.Name);
        SummaryLine("seed:", $"{meta.Seed} (0x{meta.Seed:x})");
        SummaryLine("castle:", meta.CastleVariant);
        SummaryLine("day:", meta.Day.ToString());
        SummaryLine("phase:", meta.Phase);
        SummaryLine("story_step:", meta.StoryStep.ToString());
        SummaryLine("status:", meta.Status);
        SummaryLine("premise:", meta.Premise ?? "(none)");
        SummaryLine("out root:", outRoot);
        SummaryLine("campaign dir:", Path.Combine(outRoot, "campaigns", campaignId));
        Console.WriteLine("[poc1] ------------------------------------------------------------");
    }

    /// <summary>One aligned `[poc1]` summary line ("label" padded to 13 chars).</summary>
    private static void SummaryLine(string label, string value) =>
        Console.WriteLine($"[poc1]   {label,-13} {value}");

    /// <summary>
    /// Section 2 — the party: an active/reserve split header, then one
    /// line per member: <c>id name (race class, Lv N, HP h/TP t)</c> —
    /// compact full-character rows (T2.1).
    /// </summary>
    private static void PrintPartySection(PartyFile party)
    {
        Console.WriteLine("[poc1] ------------------------------------------------------------");
        Console.WriteLine("[poc1] party");
        Console.WriteLine($"[poc1]   active ({party.Active.Count}):");
        PrintMembers(party.Active);
        Console.WriteLine($"[poc1]   reserves ({party.Reserves.Count}):");
        PrintMembers(party.Reserves);
        Console.WriteLine("[poc1] ------------------------------------------------------------");
    }

    /// <summary>
    /// One indented line per party member (or a single "(none)" line when
    /// the group is empty): id, name, race, class, level and hp/tp.
    /// </summary>
    private static void PrintMembers(IReadOnlyList<Character> members)
    {
        if (members.Count == 0)
        {
            Console.WriteLine("[poc1]     (none)");
            return;
        }

        foreach (Character member in members)
        {
            Console.WriteLine(
                $"[poc1]     {member.Id} {member.Name} "
                + $"({member.Race} {member.ClassId}, Lv {member.Level}, "
                + $"HP {member.Hp}/{member.Tp})");
        }
    }

    /// <summary>
    /// Section 3 — the inventory: gold, amber shards and the items —
    /// <c>item_id ×qty</c> per line, or "(empty)".
    /// </summary>
    private static void PrintInventorySection(InventoryFile inventory)
    {
        Console.WriteLine("[poc1] ------------------------------------------------------------");
        Console.WriteLine("[poc1] inventory");
        SummaryLine("gold:", inventory.Gold.ToString());
        SummaryLine("amber shards:", inventory.AmberShards.ToString());
        if (inventory.Items.Count == 0)
        {
            SummaryLine("items:", "(empty)");
        }
        else
        {
            Console.WriteLine("[poc1]   items:");
            foreach (InventoryItem item in inventory.Items)
            {
                Console.WriteLine($"[poc1]     {item.ItemId} ×{item.Qty}");
            }
        }

        Console.WriteLine("[poc1] ------------------------------------------------------------");
    }

    /// <summary>
    /// Section 4 — the quests, from the arc (story/arc.json — the richer
    /// source; world.Quests mirrors these rows): per quest
    /// <c>k/total</c>: id, title, status, visible, dungeon, flags (count
    /// + <c>name [purpose]</c> list) — mirroring CreateCommand's quest-line
    /// idiom.
    /// </summary>
    private static void PrintQuestSection(StoryArcFile arc)
    {
        Console.WriteLine("[poc1] ------------------------------------------------------------");
        Console.WriteLine("[poc1] quests (story/arc.json)");
        int total = arc.Quests.Count;
        for (int k = 0; k < total; k++)
        {
            Quest quest = arc.Quests[k];

            string flags = quest.Flags.Count == 0
                ? "(none)"
                : string.Join(", ", quest.Flags.Select(
                    f => $"{f.Name} [{f.Purpose.ToString().ToLowerInvariant()}]"));

            Console.WriteLine(
                $"[poc1]   quest {k + 1}/{total}: {quest.Id} - \"{quest.Title}\" "
                + $"(status={quest.Status}, visible={(quest.Visible ? "true" : "false")}, "
                + $"dungeon={quest.Dungeon})");
            Console.WriteLine(
                quest.Flags.Count == 0
                    ? $"[poc1]     flags: 0 (none)"
                    : $"[poc1]     flags: {quest.Flags.Count} ({flags})");
        }

        Console.WriteLine("[poc1] ------------------------------------------------------------");
    }

    /// <summary>
    /// Section 5 — the world state: flags (count + names, or "(none)") and
    /// the dungeon index rows (id, theme_id, floors, level, status).
    /// </summary>
    private static void PrintWorldSection(WorldState world)
    {
        Console.WriteLine("[poc1] ------------------------------------------------------------");
        Console.WriteLine("[poc1] world");
        string flags = world.Flags.Count == 0
            ? "(none)"
            : string.Join(", ", world.Flags);
        Console.WriteLine(
            world.Flags.Count == 0
                ? "[poc1]   flags: 0 (none)"
                : $"[poc1]   flags: {world.Flags.Count} ({flags})");
        Console.WriteLine($"[poc1]   dungeon index: {world.Dungeons.Count}");
        foreach (DungeonIndexEntry entry in world.Dungeons)
        {
            Console.WriteLine(
                $"[poc1]     {entry.Id} (theme_id={entry.ThemeId}, "
                + $"floors={entry.Floors}, level={entry.Level}, "
                + $"status={entry.Status})");
        }

        Console.WriteLine("[poc1] ------------------------------------------------------------");
    }

    /// <summary>
    /// Section 6 — the per-dungeon sections (world-index order): a header
    /// line, then for every floor the GridAsciiRenderer lines VERBATIM
    /// followed by the stats line — mirroring CreateCommand's
    /// PrintDungeonSections exactly.
    /// </summary>
    private static void PrintDungeonSections(IReadOnlyList<DungeonFile> dungeons)
    {
        int total = dungeons.Count;
        for (int d = 0; d < total; d++)
        {
            DungeonFile dungeon = dungeons[d];

            Console.WriteLine();
            Console.WriteLine(
                $"[poc1] dungeon {d + 1}/{total}: {dungeon.Id} - \"{dungeon.Name}\" "
                + $"(theme={dungeon.ThemeId}, level={dungeon.Level}, floors={dungeon.Floors.Count})");

            foreach (FloorFile floor in dungeon.Floors)
            {
                foreach (string line in GridAsciiRenderer.Render(floor))
                {
                    Console.WriteLine(line);
                }

                PrintFloorStats(floor);
            }
        }
    }

    /// <summary>
    /// The `[poc1]`-prefixed stats line for one floor: dead-end count,
    /// feature counts by kind and the validation result — IDENTICAL
    /// format/semantics to CreateCommand's (see the file header).
    /// </summary>
    private static void PrintFloorStats(FloorFile floor)
    {
        Grid grid = Grid.FromRowStrings(floor.Tiles.Split('\n'));
        int deadEnds = CountDeadEnds(grid);
        string features = FeatureCountsByKind(floor);
        string validation = ValidateFloorResult(floor, grid);

        Console.WriteLine(
            $"[poc1]   floor {floor.Index}: dead-ends={deadEnds}  "
            + $"features: {features}  validation={validation}");
    }

    /// <summary>
    /// The dead-end count: walkable cells (<see cref="Grid.IsWalkable"/> —
    /// D11: everything but Wall; doors, teleports and feature tiles count
    /// as walkable) with exactly ONE walkable 4-neighbor. 'E'/'X' cells
    /// are NOT excluded (CreateCommand semantics).
    /// </summary>
    private static int CountDeadEnds(Grid grid)
    {
        int deadEnds = 0;
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (!grid.IsWalkable(x, y))
                {
                    continue;
                }

                int degree = 0;
                foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                {
                    if (grid.IsWalkable(nx, ny))
                    {
                        degree++;
                    }
                }

                if (degree == 1)
                {
                    deadEnds++;
                }
            }
        }

        return deadEnds;
    }

    /// <summary>
    /// The feature counts by kind: the three A.3 kinds in fixed print order
    /// (<see cref="FeatureKinds"/>), any unexpected kind appended sorted.
    /// </summary>
    private static string FeatureCountsByKind(FloorFile floor)
    {
        Dictionary<string, int> counts = floor.Features
            .GroupBy(f => f.Kind, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var parts = new List<string>(FeatureKinds.Length);
        foreach (string kind in FeatureKinds)
        {
            parts.Add($"{kind}={counts.GetValueOrDefault(kind)}");
        }

        foreach (string kind in counts.Keys.Except(FeatureKinds).OrderBy(k => k, StringComparer.Ordinal))
        {
            parts.Add($"{kind}={counts[kind]}");
        }

        return string.Join(" ", parts);
    }

    /// <summary>
    /// The validation result: the D5 entrance-rule root (floor 0 → the 'E'
    /// cell, floors &gt; 0 → the 'U' cell — the same rule
    /// <c>DungeonGenerator.FindValidationRoot</c> applies; FindValidationRoot
    /// is internal, so the root is a local row-major scan exactly like
    /// CreateCommand.ValidateFloorResult) →
    /// <see cref="DungeonGenerator.ValidateFloor"/>. A missing rule tile
    /// counts as fail.
    /// </summary>
    private static string ValidateFloorResult(FloorFile floor, Grid grid)
    {
        TileCode ruleTile = floor.Index == 0 ? TileCode.Entrance : TileCode.StairsUp;

        // Row-major scan for the rule tile (the CreateCommand/BatchCommand
        // root-scan pattern).
        Point? root = null;
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == ruleTile)
                {
                    root = new Point(x, y);
                    break;
                }
            }

            if (root is not null)
            {
                break;
            }
        }

        return root is not null && DungeonGenerator.ValidateFloor(floor, root.Value)
            ? "pass"
            : "fail";
    }

    /// <summary>
    /// Prints the arg error (with the `[poc1]` prefix) and the show usage
    /// to stderr and returns the failure exit code 1 (CreateCommand's Fail
    /// pattern — every failure path of this command exits 1).
    /// </summary>
    private static int Fail(string message)
    {
        Console.Error.WriteLine($"[poc1] {message}");
        PrintShowUsage();
        return 1;
    }

    private static void PrintShowUsage()
    {
        Console.Error.WriteLine("Usage: dotnet run --project src/LlmRpg.Poc1 -c Release -- show [options]");
        Console.Error.WriteLine("  --out <root>        save repository root (required — the campaign lives at <root>/campaigns/<id>/; D8 — never the real save dir)");
        Console.Error.WriteLine("  --campaign <id>     campaign id to show (optional — default: the campaigns/current pointer)");
    }
}
