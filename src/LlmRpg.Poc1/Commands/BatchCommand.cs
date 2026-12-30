using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Poc1.Commands;

// T5.3 — the `batch` subcommand: generate a batch of dungeons through
// DungeonGenerator.Generate and print a stats table against the card's
// thresholds. Harness style (tests/LlmRpg.Inference.Headless): switch-based
// arg parsing, `[poc1]` log prefix, failure counters, exit codes
// (0 = BATCH PASS, 1 = BATCH FAIL, 2 = usage/arg error).
//
// Determinism (orchestrator clarifications): the card's seed base "0xBATCH"
// is NOT valid hex (T/C/H are not hex digits) — the card allows any fixed
// base, so the base is the documented constant BatchSeedBase; per iteration
// i = 0..count-1: seed_i = SeededRng.Mix(BatchSeedBase, i),
// iterRng = new SeededRng(seed_i) picks the theme and the floor count
// (NextInt(minFloors, maxFloors + 1)), the level comes from the story curve
// (k = i % 8 → LevelScaling.StoryLevel(k)), and the request is generated
// with seed_i — the whole batch is replayable from (count, themes, floors).
//
// Stats per floor (all floors of all generated dungeons):
// - dead ends: walkable cells (anything but '#') with exactly one walkable
//   orthogonal neighbor, excluding 'E'/'X' cells (U/N stair cells sit on
//   path cells with degree ≥ 2, so they never qualify);
// - coverage: the walkable cell share (walkable / (W×H)) — min/mean/max +
//   the % of floors reaching the generator's 20% coverage floor (v3 tuning
//   measurement — docs/research/tunneler-algorithms.md §4; the retry
//   wrapper enforces the floor on every returned floor, so the counter is
//   an external check of that contract);
// - loops: the cyclomatic number of the walkable graph (walkable edges −
//   walkable cells + 1, each orthogonal edge counted once via its E/S
//   endpoints) — min/mean/max (0 = pure tree, ≥1 = a loop/shortcut exists);
// - feature distribution: tile scan for M/C/D/T/* — batch mode never binds
//   quests, so these tiles come purely from the generator's weighted table
//   — vs the §12.2 targets (monster 40 / chest 25 / door 15 / teleport 10 /
//   decor 10), tolerance ±8pp;
// - validation: MapGenerationException throws counted as failures, plus a
//   re-run of DungeonGenerator.ValidateFloor on every returned floor with
//   the D5 root rule (index 0 → 'E' cell, else 'U' cell; a missing root
//   tile counts as a miss);
// - duplicates: SHA-256 over each dungeon's concatenated floor tile strings
//   ('\n'-joined) → hash → seed list; collisions across distinct seeds;
// - party sizes: every monster_party FeatureEntry's PartyId resolved within
//   the floor's theme band (clamp(level/10, 0, 2) — the generator's
//   POC-simple band mapping). Interpretation of "party-size distribution
//   (2–4)": a histogram of the resolved (MinSize, MaxSize) ranges plus the
//   unresolved count; "boss_"-prefixed ids are skipped (batch never binds
//   quests, so expect none).
//
// Thresholds evaluated: feature distribution within ±8pp, validation
// failures 0 (both counters), duplicates 0, party sizes unresolved 0 and
// every resolved range within [2, 4]. Dead-end stats and mean generation ms
// are reported for observation — the card attaches no bound to them (the
// ≥3-dead-end bound is the T5.4 acceptance suite's job).

internal static class BatchCommand
{
    /// <summary>
    /// The fixed batch seed base (the card's "0xBATCH" is not valid hex —
    /// T/C/H are not hex digits; the orchestrator clarification allows any
    /// fixed base). <c>seed_i = SeededRng.Mix(BatchSeedBase, i)</c> for
    /// i = 0..count-1.
    /// </summary>
    private const long BatchSeedBase = 0xB16C0DE;

    /// <summary>The §12.2 feature-table tolerance in percentage points (±8pp).</summary>
    private const int FeatureTolerancePp = 8;

    /// <summary>
    /// The §12.2 feature-table targets, in tile-scan order: monster 40% ·
    /// chest 25% · door 15% · teleport 10% · decor 10%. The indices line up
    /// with <see cref="BatchStats.FeatureTileCounts"/>.
    /// </summary>
    private static readonly (string Label, TileCode Tile, int TargetPp)[] FeatureTargets =
    [
        ("monster", TileCode.MonsterSpawn, 40),
        ("chest", TileCode.Chest, 25),
        ("door", TileCode.LockedDoor, 15),
        ("teleport", TileCode.Teleport, 10),
        ("decor", TileCode.Decor, 10),
    ];

    /// <summary>
    /// Runs the batch: parses the flags, generates <c>--count</c> dungeons,
    /// prints the stats table, evaluates the thresholds and prints the final
    /// line. Returns 0 (BATCH PASS), 1 (BATCH FAIL) or 2 (usage/arg error).
    /// </summary>
    internal static int Run(string[] args)
    {
        // ---- Args (harness switch style; unknown flags → exit 2) ----
        int count = 20;
        List<ThemeDef> themes = [.. ThemeCatalog.V1]; // default: all v1 themes
        int minFloors = 1; // §12.1 floors 1–4 (Core's bound consts are internal)
        int maxFloors = 4;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--count":
                    if (args.Length <= i + 1)
                    {
                        return UsageError("--count expects a positive integer.");
                    }

                    string countText = args[++i];
                    if (!int.TryParse(countText, out count) || count <= 0)
                    {
                        return UsageError($"--count expects a positive integer, got '{countText}'.");
                    }

                    break;

                case "--themes":
                    if (args.Length <= i + 1)
                    {
                        return UsageError("--themes expects a comma-separated list of theme ids.");
                    }

                    string themesText = args[++i];
                    string[] themeIds = themesText.Split(
                        ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (themeIds.Length == 0)
                    {
                        return UsageError("--themes expects a comma-separated list of theme ids.");
                    }

                    var selectedThemes = new List<ThemeDef>();
                    foreach (string themeId in themeIds)
                    {
                        ThemeDef? theme = ThemeCatalog.V1.FirstOrDefault(t => t.Id == themeId);
                        if (theme is null)
                        {
                            return UsageError(
                                $"unknown theme id '{themeId}' "
                                + $"(v1 themes: {string.Join(",", ThemeCatalog.V1.Select(t => t.Id))}).");
                        }

                        selectedThemes.Add(theme);
                    }

                    themes = selectedThemes;
                    break;

                case "--floors":
                    if (args.Length <= i + 1)
                    {
                        return UsageError("--floors expects <min>-<max> with 1 <= min <= max <= 4.");
                    }

                    string floorsText = args[++i];
                    string[] rangeParts = floorsText.Split('-', 2);
                    if (rangeParts.Length != 2
                            || !int.TryParse(rangeParts[0], out int lo)
                            || !int.TryParse(rangeParts[1], out int hi)
                            || lo < 1 || hi > 4 || lo > hi)
                    {
                        return UsageError(
                            $"--floors expects <min>-<max> with 1 <= min <= max <= 4, got '{floorsText}'.");
                    }

                    minFloors = lo;
                    maxFloors = hi;
                    break;

                default:
                    return UsageError($"unknown flag '{args[i]}'.");
            }
        }

        Console.WriteLine(
            $"[poc1] batch: count={count}, themes={string.Join(",", themes.Select(t => t.Id))}, "
            + $"floors={minFloors}-{maxFloors}");
        Console.WriteLine("[poc1] (dungeon-level batch via DungeonGenerator.Generate — full campaigns are slower)");

        // ---- Generation loop (timed; the Stopwatch covers Generate only) ----
        var stats = new BatchStats();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < count; i++)
        {
            long seed = SeededRng.Mix(BatchSeedBase, i);
            var iterRng = new SeededRng(seed);

            // Per-iteration determinism (orchestrator clarification): the theme
            // and the floor count come from the iteration's own rng stream.
            ThemeDef theme = iterRng.Pick(themes);
            int floors = iterRng.NextInt(minFloors, maxFloors + 1);
            int level = LevelScaling.StoryLevel(i % 8);

            var request = new DungeonRequest(
                Id: $"dg_batch_{i:000}", ThemeId: theme.Id, Floors: floors, Level: level, Seed: seed);

            DungeonFile dungeon;
            try
            {
                dungeon = DungeonGenerator.Generate(request);
            }
            catch (MapGenerationException ex)
            {
                stats.MapGenerationFailures++;
                Console.WriteLine($"[poc1] {request.Id}: MapGenerationException — {ex.Message}");
                continue;
            }

            stats.DungeonsGenerated++;

            // Duplicate detection: SHA-256 over the dungeon's concatenated floor
            // tile strings ('\n'-joined) → hash → seed list.
            string tilesJoined = string.Join("\n", dungeon.Floors.Select(f => f.Tiles));
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tilesJoined)));
            if (!stats.TileHashesToSeeds.TryGetValue(hash, out List<long>? seeds))
            {
                seeds = [];
                stats.TileHashesToSeeds[hash] = seeds;
            }

            seeds.Add(seed);

            foreach (FloorFile floor in dungeon.Floors)
            {
                AnalyzeFloor(stats, floor, theme, level);
            }
        }

        sw.Stop();

        PrintStats(stats, count, themes, minFloors, maxFloors, sw.ElapsedMilliseconds);
        return EvaluateThresholds(stats);
    }

    /// <summary>
    /// Accumulates the per-floor stats: the dead-end scan, the feature tile
    /// scan, the coverage + loop counters (one shared pass), the
    /// ValidateFloor re-run (D5 root rule) and the party-size resolution
    /// within the theme band.
    /// </summary>
    private static void AnalyzeFloor(BatchStats stats, FloorFile floor, ThemeDef theme, int dungeonLevel)
    {
        stats.Floors++;

        Grid grid = Grid.FromRowStrings(floor.Tiles.Split('\n'));

        // Dead-end scan + feature tile scan + coverage/loop counters (one pass).
        int deadEnds = 0;
        int walkable = 0;
        int edges = 0;
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                TileCode tile = grid.Get(x, y);

                // Feature distribution: tile scan (M/C/D/T/*).
                for (int t = 0; t < FeatureTargets.Length; t++)
                {
                    if (tile == FeatureTargets[t].Tile)
                    {
                        stats.FeatureTileCounts[t]++;
                        break;
                    }
                }

                // Coverage: every non-wall cell counts (features, stairs and
                // E/X included — they sit on walkable cells). Loop count
                // (cyclomatic): each walkable E/S neighbor pair is one edge,
                // counted once (from its W/N endpoint).
                if (tile != TileCode.Wall)
                {
                    walkable++;
                    if (x + 1 < grid.Width && grid.IsWalkable(x + 1, y)) { edges++; }
                    if (y + 1 < grid.Height && grid.IsWalkable(x, y + 1)) { edges++; }
                }

                // Dead ends: walkable cells (anything but '#') with exactly one
                // walkable orthogonal neighbor, excluding 'E'/'X' cells.
                if (tile is TileCode.Wall or TileCode.Entrance or TileCode.Exit)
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

        stats.DeadEndMin = Math.Min(stats.DeadEndMin, deadEnds);
        stats.DeadEndMax = Math.Max(stats.DeadEndMax, deadEnds);
        stats.DeadEndSum += deadEnds;
        if (deadEnds >= 3)
        {
            stats.FloorsWithAtLeast3DeadEnds++;
        }

        // Coverage + loops accumulators (v3 tuning measurements).
        const int coverageFloorPercent = 20; // CoverageFloorPercent is internal — literal
        long cells = (long)grid.Width * grid.Height;
        double coveragePercent = cells > 0 ? 100.0 * walkable / cells : 0.0;
        stats.CoverageMinPercent = Math.Min(stats.CoverageMinPercent, coveragePercent);
        stats.CoverageMaxPercent = Math.Max(stats.CoverageMaxPercent, coveragePercent);
        stats.CoverageSumPercent += coveragePercent;
        if ((long)walkable * 100 >= (long)coverageFloorPercent * cells)
        {
            stats.FloorsAtLeast20PercentCoverage++;
        }

        int loops = edges - walkable + 1; // cyclomatic number (connected by construction)
        stats.LoopMin = Math.Min(stats.LoopMin, loops);
        stats.LoopMax = Math.Max(stats.LoopMax, loops);
        stats.LoopSum += loops;

        // Validation re-run: D5 root rule — index 0 → the 'E' cell, else the
        // 'U' cell (first in row-major order); a missing root tile counts as
        // a miss.
        TileCode ruleTile = floor.Index == 0 ? TileCode.Entrance : TileCode.StairsUp;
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

        if (root is null || !DungeonGenerator.ValidateFloor(floor, root.Value))
        {
            stats.ValidationMisses++;
        }

        // Party-size distribution: resolve every monster_party PartyId within
        // the floor's theme band (clamp(level/10, 0, 2) — the generator's
        // POC-simple band mapping). "boss_"-prefixed ids are skipped (batch
        // never binds quests); unresolved ids and ranges outside [2, 4] are
        // counted.
        ThemeBand band = theme.Bands.First(b => b.LevelBandIndex == Math.Clamp(dungeonLevel / 10, 0, 2));
        foreach (FeatureEntry feature in floor.Features)
        {
            if (feature.Kind != "monster_party")
            {
                continue;
            }

            if (feature.PartyId is null)
            {
                stats.UnresolvedParties++;
                continue;
            }

            if (feature.PartyId.StartsWith("boss_", StringComparison.Ordinal))
            {
                stats.BossPartiesSkipped++;
                continue;
            }

            PartyDef? party = band.Parties.FirstOrDefault(p => p.Id == feature.PartyId);
            if (party is null)
            {
                stats.UnresolvedParties++;
                continue;
            }

            if (party.MinSize < 2 || party.MaxSize > 4)
            {
                stats.OutOfRangeParties++;
            }

            (int MinSize, int MaxSize) range = (party.MinSize, party.MaxSize);
            stats.PartyHistogram[range] = stats.PartyHistogram.GetValueOrDefault(range) + 1;
        }
    }

    /// <summary>
    /// Prints the `[poc1]`-prefixed stats table (plain text, aligned columns).
    /// </summary>
    private static void PrintStats(
        BatchStats stats, int count, IReadOnlyList<ThemeDef> themes, int minFloors, int maxFloors, long totalMs)
    {
        double[] percents = ObservedFeaturePercents(stats);
        int featureTotal = stats.FeatureTileCounts.Sum();
        double deadEndMean = stats.Floors > 0 ? (double)stats.DeadEndSum / stats.Floors : 0.0;
        double floorsWith3Percent = stats.Floors > 0
            ? 100.0 * stats.FloorsWithAtLeast3DeadEnds / stats.Floors
            : 0.0;
        double coverageMean = stats.Floors > 0 ? stats.CoverageSumPercent / stats.Floors : 0.0;
        double floorsAt20Percent = stats.Floors > 0
            ? 100.0 * stats.FloorsAtLeast20PercentCoverage / stats.Floors
            : 0.0;
        double loopMean = stats.Floors > 0 ? (double)stats.LoopSum / stats.Floors : 0.0;
        double meanMs = count > 0 ? (double)totalMs / count : 0.0;
        int duplicateSeeds = CountDuplicateSeeds(stats);

        Console.WriteLine("[poc1] ------------------------------------------------------------");
        Console.WriteLine($"[poc1] batch stats: requested={count}, generated={stats.DungeonsGenerated}, "
            + $"failed={stats.MapGenerationFailures}");
        Console.WriteLine($"[poc1]   floors analyzed:      {stats.Floors}");
        Console.WriteLine($"[poc1]   dead ends / floor:    min={stats.DeadEndMin}  mean={deadEndMean.ToString("F1", CultureInfo.InvariantCulture)}  "
            + $"max={stats.DeadEndMax}");
        Console.WriteLine($"[poc1]   floors with >=3 dead ends: {floorsWith3Percent.ToString("F1", CultureInfo.InvariantCulture)}% "
            + $"({stats.FloorsWithAtLeast3DeadEnds}/{stats.Floors})");
        Console.WriteLine($"[poc1]   coverage / floor:    min={stats.CoverageMinPercent.ToString("F1", CultureInfo.InvariantCulture)}%  "
            + $"mean={coverageMean.ToString("F1", CultureInfo.InvariantCulture)}%  "
            + $"max={stats.CoverageMaxPercent.ToString("F1", CultureInfo.InvariantCulture)}%  "
            + $"(>=20%: {floorsAt20Percent.ToString("F1", CultureInfo.InvariantCulture)}% "
            + $"({stats.FloorsAtLeast20PercentCoverage}/{stats.Floors}))");
        Console.WriteLine($"[poc1]   loops / floor:       min={stats.LoopMin}  "
            + $"mean={loopMean.ToString("F1", CultureInfo.InvariantCulture)}  "
            + $"max={stats.LoopMax}  (cyclomatic: edges - walkable cells + 1)");
        Console.WriteLine("[poc1]   features (tile scan, observed % vs §12.2 target, ±8pp):");
        for (int t = 0; t < FeatureTargets.Length; t++)
        {
            (string label, TileCode tile, int targetPp) = FeatureTargets[t];
            char tileChar = TileCodeChars.ToChar(tile);
            double delta = percents[t] - targetPp;
            Console.WriteLine($"[poc1]     {label,-8} ({tileChar}): {percents[t].ToString("F1", CultureInfo.InvariantCulture),7}%  "
                + $"target {targetPp}%  delta {delta.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)}pp");
        }

        Console.WriteLine($"[poc1]   validation:           MapGenerationException={stats.MapGenerationFailures}  "
            + $"ValidateFloor misses={stats.ValidationMisses}");
        Console.WriteLine($"[poc1]   duplicates:           {duplicateSeeds} collisions across distinct seeds "
            + $"(SHA-256 over floor tiles; {stats.TileHashesToSeeds.Count} distinct hashes)");
        string histogram = stats.PartyHistogram.Count == 0
            ? "(none)"
            : string.Join("  ", stats.PartyHistogram
                .OrderBy(entry => entry.Key)
                .Select(entry => $"{entry.Key.MinSize}-{entry.Key.MaxSize}:{entry.Value}"));
        Console.WriteLine($"[poc1]   party sizes:          {histogram}  "
            + $"unresolved={stats.UnresolvedParties}  out-of-range={stats.OutOfRangeParties}  boss-skipped={stats.BossPartiesSkipped}");
        Console.WriteLine($"[poc1]   timing:               total={totalMs} ms  mean={meanMs.ToString("F1", CultureInfo.InvariantCulture)} ms/dungeon");
        Console.WriteLine("[poc1] ------------------------------------------------------------");
    }

    /// <summary>
    /// Evaluates the thresholds (feature distribution ±8pp, validation 0,
    /// duplicates 0, party sizes unresolved 0 and within [2, 4]), prints the
    /// final line and returns the exit code (0 = PASS, 1 = FAIL).
    /// </summary>
    private static int EvaluateThresholds(BatchStats stats)
    {
        double[] percents = ObservedFeaturePercents(stats);
        var reasons = new List<string>();

        for (int t = 0; t < FeatureTargets.Length; t++)
        {
            (string label, _, int targetPp) = FeatureTargets[t];
            double delta = percents[t] - targetPp;
            if (Math.Abs(delta) > FeatureTolerancePp)
            {
                reasons.Add(
                    $"feature {label} {percents[t].ToString("F1", CultureInfo.InvariantCulture)}% vs target {targetPp}% "
                    + $"(delta {delta.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)}pp > ±{FeatureTolerancePp}pp)");
            }
        }

        if (stats.MapGenerationFailures > 0)
        {
            reasons.Add($"validation: {stats.MapGenerationFailures} MapGenerationException failure(s)");
        }

        if (stats.ValidationMisses > 0)
        {
            reasons.Add($"validation: {stats.ValidationMisses} ValidateFloor miss(es)");
        }

        int duplicateSeeds = CountDuplicateSeeds(stats);
        if (duplicateSeeds > 0)
        {
            reasons.Add($"duplicates: {duplicateSeeds} seed(s) share floor-tile hashes across distinct seeds");
        }

        if (stats.UnresolvedParties > 0)
        {
            reasons.Add($"party sizes: {stats.UnresolvedParties} unresolved party id(s)");
        }

        if (stats.OutOfRangeParties > 0)
        {
            reasons.Add($"party sizes: {stats.OutOfRangeParties} party range(s) outside [2, 4]");
        }

        bool pass = reasons.Count == 0;
        Console.WriteLine();
        Console.WriteLine(pass ? "BATCH PASS" : $"BATCH FAIL ({string.Join("; ", reasons)})");
        return pass ? 0 : 1;
    }

    /// <summary>
    /// The observed feature-tile percentages (one entry per
    /// <see cref="FeatureTargets"/> row); zeros when no feature tiles exist.
    /// </summary>
    private static double[] ObservedFeaturePercents(BatchStats stats)
    {
        int total = stats.FeatureTileCounts.Sum();
        var percents = new double[FeatureTargets.Length];
        for (int t = 0; t < FeatureTargets.Length; t++)
        {
            percents[t] = total > 0 ? 100.0 * stats.FeatureTileCounts[t] / total : 0.0;
        }

        return percents;
    }

    /// <summary>
    /// The number of seeds sharing a floor-tile hash with another DISTINCT
    /// seed (per hash group: distinct-seed count − 1, summed; 0 expected).
    /// </summary>
    private static int CountDuplicateSeeds(BatchStats stats)
    {
        int duplicates = 0;
        foreach (List<long> seeds in stats.TileHashesToSeeds.Values)
        {
            duplicates += Math.Max(0, seeds.Distinct().Count() - 1);
        }

        return duplicates;
    }

    /// <summary>
    /// Prints the arg error (with the `[poc1]` prefix) and the batch usage to
    /// stderr, and returns the usage exit code 2.
    /// </summary>
    private static int UsageError(string message)
    {
        Console.Error.WriteLine($"[poc1] {message}");
        PrintBatchUsage();
        return 2;
    }

    private static void PrintBatchUsage()
    {
        Console.Error.WriteLine("Usage: dotnet run --project src/LlmRpg.Poc1 -c Release -- batch [options]");
        Console.Error.WriteLine("  --count <N>           dungeons to generate (positive int; default 20)");
        Console.Error.WriteLine("  --themes <csv>        theme ids, comma-separated (default: all v1 — crypt,ember,frost)");
        Console.Error.WriteLine("  --floors <min>-<max>  floor range, 1 <= min <= max <= 4 (default 1-4)");
    }

    /// <summary>
    /// The mutable batch accumulator — one instance per
    /// <see cref="Run"/> call.
    /// </summary>
    private sealed class BatchStats
    {
        public int DungeonsGenerated;
        public int MapGenerationFailures;
        public int ValidationMisses;

        public int Floors;
        public int DeadEndMin = int.MaxValue;
        public int DeadEndMax;
        public long DeadEndSum;
        public int FloorsWithAtLeast3DeadEnds;

        /// <summary>Coverage (walkable cell share) stats — v3 tuning measurement.</summary>
        public double CoverageMinPercent = double.MaxValue;
        public double CoverageMaxPercent;
        public double CoverageSumPercent;
        public int FloorsAtLeast20PercentCoverage;

        /// <summary>Loops per floor (cyclomatic number) stats — v3 tuning measurement.</summary>
        public int LoopMin = int.MaxValue;
        public int LoopMax;
        public int LoopSum;

        /// <summary>Tile counts per <see cref="FeatureTargets"/> entry.</summary>
        public readonly int[] FeatureTileCounts = new int[FeatureTargets.Length];

        /// <summary>SHA-256 (hex) of the concatenated floor tiles → the seeds that produced it.</summary>
        public readonly Dictionary<string, List<long>> TileHashesToSeeds = new();

        /// <summary>(MinSize, MaxSize) party range → count of monster_party features.</summary>
        public readonly Dictionary<(int MinSize, int MaxSize), int> PartyHistogram = new();

        public int UnresolvedParties;
        public int OutOfRangeParties;
        public int BossPartiesSkipped;
    }
}
