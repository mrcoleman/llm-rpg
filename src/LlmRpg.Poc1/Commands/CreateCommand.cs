using LlmRpg.Core;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Inference;
using LlmRpg.Poc1.Chronicler;

namespace LlmRpg.Poc1.Commands;

// T5.2 — the `create` subcommand: run CampaignFactory.Create end-to-end
// (campaign + arc + roster + every story dungeon carved, quest-bound and
// saved), then print the campaign summary (id, name, seed, castle variant,
// arc length), one line per quest (id, title, theme, floors, level, flags)
// and — for every dungeon, every floor — the ASCII grid (GridAsciiRenderer,
// lines verbatim) plus a stats line (dead-end count, feature counts by
// kind, validation result). Harness style (tests/LlmRpg.Inference.Headless):
// switch-based arg parsing, `[poc1]` log prefix, exit codes
// (0 = success, 1 = ANY failure — orchestrator clarification 9; unlike
// BatchCommand, whose usage errors exit 2, this command exits 1 on every
// failure path).
//
// SEED RESOLUTION + OUT DIR (orchestrator clarifications 1–2): the seed is
// resolved FIRST — `parsedSeed ?? (long)Environment.TickCount`, mirroring
// CampaignFactory's own `opts.Seed ?? Environment.TickCount` rule — so the
// campaign id (`campaign_{seed:x8}`, D4) is known BEFORE the repository is
// constructed (SaveRepository must exist before CampaignFactory.Create — it
// goes into CampaignOptions.Repo). The repository root is ALWAYS explicit
// (D8: the POC harness never touches the real XDG save dir — `new
// SaveRepository()` with no argument is forbidden here): `--out <dir>` when
// given, else `Path.Combine(Path.GetTempPath(), "llm-rpg-poc1", campaignId)`;
// the campaign lands at `<root>/campaigns/<campaignId>/` (A.5 layout) and
// both paths are printed. A negative `--seed` is rejected at parse time
// (CampaignFactory rejects provided negative seeds — the id stays
// clean/hex-safe); the TickCount fallback can itself wrap negative on
// long-lived hosts — that edge surfaces as a `[poc1] create failed` message
// (the factory's provided-seed guard), exit 1.
//
// RENDER SOURCE (orchestrator clarification 3): every dungeon is read BACK
// from disk via repo.ReadDungeon for every id in summary.DungeonIds (arc
// order) — the save round-trip is exercised — and ALL printing (quest
// lines, grids, stats) runs off the read-back data; theme/level/floors come
// from the DungeonFile itself, never re-derived from the dungeon id
// (clarification 4).
//
// STATS LINE (orchestrator clarification 5), per floor:
// - dead ends: walkable cells (Grid.IsWalkable — D11: everything but Wall;
//   doors, teleports and feature tiles count as walkable) with exactly ONE
//   walkable 4-neighbor, computed via Grid.FromRowStrings + Grid.Neighbors4.
//   NOTE: plain D11 semantics per the clarification — unlike BatchCommand
//   (T5.3), 'E'/'X' cells are NOT excluded here;
// - feature counts: FloorFile.Features grouped by Kind — the three A.3
//   kinds (monster_party / chest / decor) in fixed print order, any
//   unexpected kind appended (sorted);
// - validation: the D5 entrance-rule root (floor 0 → the 'E' cell, floors
//   > 0 → the 'U' cell — DungeonGenerator.FindValidationRoot's rule) →
//   DungeonGenerator.ValidateFloor(floor, root); a missing rule tile counts
//   as fail. Deviation note: the clarification's literal "entrance cell
//   (tile E)" is read against ValidateFloor's documented root contract —
//   the generator paints 'E' only on floor 0 (floors > 0 root at 'U'), and
//   a root on the wrong tile validates false, so the entrance rule IS the
//   only viable reading (BatchCommand uses the same rule).
//
// T6.3 — `--chronicler` (boolean flag, no value): the arc is authored by the
// real Raon Chronicler — runtime options via PocRuntimeConfig (the 1:1
// mirror of Game's RaonRuntimeConfig), the RaonDialogueEngine started with
// the chronicler NpcProfile (ChroniclerPrompt), and the ChroniclerArcGenerator
// injected as CampaignOptions.Arc. When the engine has no model backend, a
// clean [poc1] notice prints and the stub arc is used instead (exit 0 —
// chronicler-path failures fall back to the stub inside the generator, still
// exit 0; failures that prevent the campaign itself still exit 1). After
// creation the generator reports its path via LastArcSource and the command
// prints "arc source: chronicler|stub" — chronicler path ONLY (without the
// flag the T5.2 output stays byte-identical). The engine is disposed in a
// finally; D8 unaffected (the repo root stays temp-dir-only).

internal static class CreateCommand
{
    /// <summary>
    /// The three A.3 feature kinds in fixed print order (FeatureEntry.Kind
    /// values: monster_party / chest / decor).
    /// </summary>
    private static readonly string[] FeatureKinds = ["monster_party", "chest", "decor"];

    /// <summary>
    /// Runs the create: parses the flags, resolves the seed, creates the
    /// campaign through CampaignFactory, reads every dungeon back from disk
    /// and prints the summary, the quest lines and the per-floor grids +
    /// stats. Returns 0 on success, 1 on any failure (message on stderr).
    /// </summary>
    internal static int Run(string[] args)
    {
        // ---- Args (harness switch style; --flag value) ----
        string? name = null;
        long? seed = null;
        string? premise = null;
        string? outDir = null;
        bool chronicler = false; // T6.3: boolean flag, no value

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--name":
                    if (args.Length <= i + 1)
                    {
                        return Fail("--name expects the campaign name.");
                    }

                    name = args[++i];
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

                case "--premise":
                    if (args.Length <= i + 1)
                    {
                        return Fail("--premise expects the campaign premise text.");
                    }

                    premise = args[++i];
                    break;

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

                case "--chronicler":
                    chronicler = true; // boolean flag, no value
                    break;

                default:
                    return Fail($"unknown flag '{args[i]}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Fail("create requires --name <name>.");
        }

        // A blank premise is no premise (campaign.json keeps the null).
        if (string.IsNullOrWhiteSpace(premise))
        {
            premise = null;
        }

        // Seed resolution FIRST (orchestrator clarification 1): the campaign
        // id must be known before the repository is constructed.
        long resolvedSeed = seed ?? (long)Environment.TickCount;

        // D4: the same id rule CampaignFactory applies internally.
        string campaignId = $"campaign_{resolvedSeed:x8}";

        // D8: the repository root is ALWAYS explicit — never the real XDG
        // save dir (orchestrator clarification 2).
        string outRoot = outDir ?? Path.Combine(Path.GetTempPath(), "llm-rpg-poc1", campaignId);

        Console.WriteLine($"[poc1] create: name=\"{name}\" seed={resolvedSeed}");

        // T6.3: the engine lifecycle (null without the flag — the
        // non-chronicler flow stays byte-identical to T5.2).
        RaonDialogueEngine? engine = null;
        LlmRpg.Poc1.Chronicler.ChroniclerArcGenerator? chroniclerGenerator = null;
        try
        {
            var repo = new SaveRepository(outRoot);

            // T6.3 --chronicler: build the runtime options via
            // PocRuntimeConfig, register the chronicler NpcProfile and start
            // the engine; when a real model backend is active the
            // ChroniclerArcGenerator takes over the arc seam — otherwise a
            // clean notice + the stub arc (exit 0).
            IArcGenerator? arcGenerator = null;
            if (chronicler)
            {
                int arcLength = LlmRpg.Poc1.Chronicler.ChroniclerArcGenerator.ArcLengthFor(resolvedSeed);
                RaonOptions options = PocRuntimeConfig.Build();
                engine = new RaonDialogueEngine(options);
                // A null premise is no premise — ChroniclerPrompt renders
                // its improvisation placeholder for blank text.
                NpcProfile profile = ChroniclerPrompt.ChroniclerProfile(premise ?? "", arcLength);
                engine.RegisterNpc(profile);

                Console.WriteLine(
                    $"[poc1] chronicler: starting engine (model={options.ModelPath}, "
                    + $"arc length={arcLength} quests, seed-derived)…");

                // Blocking start (CLI): StartAsync never throws for backend
                // failures — it degrades to canned-lines mode.
                engine.StartAsync().GetAwaiter().GetResult();

                if (engine.IsModelActive)
                {
                    chroniclerGenerator = new LlmRpg.Poc1.Chronicler.ChroniclerArcGenerator(engine, profile);
                    arcGenerator = chroniclerGenerator;
                    Console.WriteLine(
                        $"[poc1] chronicler: engine ready — backend: {engine.ActiveBackendName}.");
                }
                else
                {
                    Console.WriteLine(
                        "[poc1] chronicler: no model backend available (engine in "
                        + "canned-lines mode) — falling back to the stub arc.");
                }
            }

            CampaignSummary summary = new CampaignFactory().Create(
                new CampaignOptions(name, premise, resolvedSeed, repo, arcGenerator));

            // T6.3: the arc source line after creation — every --chronicler
            // run reports its path (chronicler | stub, including the
            // no-model fallback); without the flag the output stays
            // byte-identical to T5.2.
            if (chronicler)
            {
                Console.WriteLine(
                    $"[poc1] arc source: {chroniclerGenerator?.LastArcSource ?? "stub"}");
            }

            // Read every dungeon back from disk (orchestrator clarification
            // 3 — the round-trip is exercised; arc order).
            var dungeons = new List<DungeonFile>(summary.DungeonIds.Count);
            foreach (string dungeonId in summary.DungeonIds)
            {
                dungeons.Add(repo.ReadDungeon(summary.Id, dungeonId));
            }

            PrintCampaignSummary(summary, outRoot);
            PrintQuestLines(summary, dungeons);
            PrintDungeonSections(dungeons);

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[poc1] create failed: {ex.Message}");
            return 1;
        }
        finally
        {
            engine?.Dispose(); // T6.3: frees the model context / sidecar process
        }
    }

    /// <summary>
    /// The `[poc1]`-prefixed campaign summary block: id, name, seed, castle
    /// variant, arc length, premise, the out root AND the campaign dir
    /// (orchestrator clarification 2 — both printed so the files are easy to
    /// find).
    /// </summary>
    private static void PrintCampaignSummary(CampaignSummary summary, string outRoot)
    {
        Console.WriteLine("[poc1] ------------------------------------------------------------");
        Console.WriteLine("[poc1] campaign summary");
        SummaryLine("id:", summary.Id);
        SummaryLine("name:", summary.Meta.Name);
        SummaryLine("seed:", $"{summary.Meta.Seed} (0x{summary.Meta.Seed:x})");
        SummaryLine("castle:", summary.Meta.CastleVariant);
        SummaryLine("arc length:", $"{summary.Arc.Quests.Count} quests");
        SummaryLine("premise:", summary.Meta.Premise ?? "(none)");
        SummaryLine("out root:", outRoot);
        SummaryLine("campaign dir:", Path.Combine(outRoot, "campaigns", summary.Id));
        Console.WriteLine("[poc1] ------------------------------------------------------------");
    }

    /// <summary>One aligned `[poc1]` summary line ("label" padded to 13 chars).</summary>
    private static void SummaryLine(string label, string value) =>
        Console.WriteLine($"[poc1]   {label,-13} {value}");

    /// <summary>
    /// One line per quest (orchestrator clarification 4): id and title from
    /// the arc; theme, floors and level from the READ-BACK dungeon (never
    /// re-derived from the dungeon id); flags from the quest declarations —
    /// count plus each flag's name and purpose, e.g.
    /// <c>flags: 2 (slain_crypt_warden [monster], …)</c>.
    /// </summary>
    private static void PrintQuestLines(CampaignSummary summary, IReadOnlyList<DungeonFile> dungeons)
    {
        int total = summary.Arc.Quests.Count;
        for (int k = 0; k < total; k++)
        {
            Quest quest = summary.Arc.Quests[k];
            DungeonFile dungeon = dungeons[k]; // arc order — same index (clarification 4)

            string flags = quest.Flags.Count == 0
                ? "(none)"
                : string.Join(", ", quest.Flags.Select(
                    f => $"{f.Name} [{f.Purpose.ToString().ToLowerInvariant()}]"));

            Console.WriteLine(
                $"[poc1] quest {k + 1}/{total}: {quest.Id} - \"{quest.Title}\" "
                + $"(dungeon={dungeon.Id}, theme={dungeon.ThemeId}, "
                + $"floors={dungeon.Floors.Count}, level={dungeon.Level})");
            Console.WriteLine($"[poc1]   flags: {quest.Flags.Count} ({flags})");
        }
    }

    /// <summary>
    /// The per-dungeon sections (arc order): a header line, then for every
    /// floor the GridAsciiRenderer lines VERBATIM (orchestrator
    /// clarification 6) followed by the stats line.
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
    /// feature counts by kind and the validation result (orchestrator
    /// clarification 5 — see the file header for the exact semantics).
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
    /// The dead-end count: walkable cells (D11 — <see cref="Grid.IsWalkable"/>:
    /// everything but Wall) with exactly ONE walkable 4-neighbor. Unlike
    /// BatchCommand (T5.3), 'E'/'X' cells are NOT excluded (orchestrator
    /// clarification 5 prescribes plain IsWalkable semantics).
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
    /// cell, floors > 0 → the 'U' cell — the same rule
    /// <c>DungeonGenerator.FindValidationRoot</c> applies; a root on the
    /// wrong tile validates false, so the rule tile IS the entrance for
    /// every floor) → <see cref="DungeonGenerator.ValidateFloor"/>. A
    /// missing rule tile counts as fail.
    /// </summary>
    private static string ValidateFloorResult(FloorFile floor, Grid grid)
    {
        TileCode ruleTile = floor.Index == 0 ? TileCode.Entrance : TileCode.StairsUp;

        // Row-major scan for the rule tile (the BatchCommand root-scan pattern).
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
    /// Prints the arg error (with the `[poc1]` prefix) and the create usage
    /// to stderr and returns the failure exit code 1 (orchestrator
    /// clarification 9 — every failure path of this command exits 1).
    /// </summary>
    private static int Fail(string message)
    {
        Console.Error.WriteLine($"[poc1] {message}");
        PrintCreateUsage();
        return 1;
    }

    private static void PrintCreateUsage()
    {
        Console.Error.WriteLine("Usage: dotnet run --project src/LlmRpg.Poc1 -c Release -- create [options]");
        Console.Error.WriteLine("  --name <name>      campaign name (required)");
        Console.Error.WriteLine("  --seed <n>         campaign seed, non-negative integer (default: Environment.TickCount)");
        Console.Error.WriteLine("  --premise <text>   campaign premise (optional)");
        Console.Error.WriteLine("  --out <dir>        save root — the campaign lands under <dir>/campaigns/<campaignId>/ "
            + "(default: <tmp>/llm-rpg-poc1/<campaignId>; D8 — never the real save dir)");
        Console.Error.WriteLine("  --chronicler       author the arc with the real Raon Chronicler model (runtime config via the");
        Console.Error.WriteLine("                     LLMRPG_* env contract; no model backend -> clean notice + stub arc, exit 0)");
    }
}
