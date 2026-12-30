using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Dungeons;

// QuestBinder (spec §12.6 / §11.2 / Appendix A.6): on add_quest the binder
// places each declared flag's event tile onto the target dungeon — the A.6
// purpose table: chest on a dead end holding a theme-pool item · locked-door
// tile · teleport tile · quest-trigger tile hosting a themed party scaled to
// the dungeon level (or the quest's boss_id party) — and appends one
// FlagPlacement per declaration to the map file's flags array (T3.1's 0-based
// floor-index convention). T3.3 — POC 1 Phase 3. Quest-bound features
// override or add to the generator's dead-end features (§12.2 step 3): the
// chest purpose takes the override path (stale-entry cleanup + tile replace)
// when the drawn floor holds no plain-Floor dead end. The runtime-trigger
// half of §12.6 ("bind runtime triggers") lands with T4.3 — this file is the
// map-side half (tile painting + placements).

/// <summary>
/// Places quest flag placements onto a generated <see cref="DungeonFile"/>
/// (spec §12.6): for every <see cref="FlagDecl"/> in <c>quest.Flags</c> it
/// paints the purpose's event tile on a seeded candidate cell and records a
/// <see cref="FlagPlacement"/>. All randomness comes from the caller's
/// <see cref="SeededRng"/>, so a given (dungeon, quest, seed) always produces
/// the same bound file (spec Appendix A.1 rule 6: deterministic, replayable).
/// </summary>
/// <remarks>
/// <para>
/// Immutability deviation (orchestrator clarification 1): the card's
/// <c>static void BindQuest</c> cannot mutate in place — <see
/// cref="DungeonFile"/>, <see cref="FloorFile"/> and <see
/// cref="FeatureEntry"/> are immutable records, and
/// <see cref="DungeonGenerator.Generate"/> leaves <see cref="DungeonFile.Flags"/>
/// empty. The binder is therefore PURE: it returns a NEW <see
/// cref="DungeonFile"/> with the bound floors + appended flags; the input
/// file is never mutated. T4.3's add_quest uses the return value. Untouched
/// floors keep their original <see cref="FloorFile"/> instance; touched floors
/// are reconstructed (new Tiles string via <c>string.Join("\n", rows)</c>, new
/// Features list — the original entries in their original order, minus
/// override removals, plus the appended placements).
/// </para>
/// <para>
/// Per-flag algorithm (orchestrator clarifications 3a–3d — the deterministic
/// draw order): <c>quest.Flags</c> are processed in declaration order; per
/// flag:
/// </para>
/// <list type="number">
/// <item>
/// <description>
/// <strong>Floor pick</strong> — one uniform draw <c>rng.NextInt(0,
/// dungeon.Floors.Count)</c> per attempt (documented: uniform over the floor
/// count). When the drawn floor holds no candidate cell for the purpose, the
/// floor is re-picked, up to <see cref="MaxFloorAttempts"/> attempts total,
/// then <see cref="InvalidOperationException"/> is thrown (practically
/// unreachable on 24×24 floors — every generated floor holds ≥ 3 dead ends
/// and ≥ 60 path cells, so every purpose has candidates on every floor).
/// </description>
/// </item>
/// <item>
/// <description>
/// <strong>Cell pick</strong> — the candidate scan runs row-major over the
/// floor grid and excludes cells already used by THIS BindQuest call (no
/// reuse across placements in the same quest); one uniform
/// <c>rng.Pick(candidates)</c> draw selects the cell. Per purpose
/// (orchestrator clarification 3b):
/// <list type="bullet">
/// <item><description>chest — FIRST preference: degree-1 walkable cells with
/// a plain <see cref="TileCode.Floor"/> tile and no feature entry (the
/// post-room top-up dead ends — plain Floor, no features). When none remain
/// on the floor, the OVERRIDE path takes over: any degree-1 walkable cell
/// EXCEPT the structural tiles (<c>E</c>/<c>X</c>/<c>U</c>/<c>N</c> — a
/// chest there would destroy the D5 validation root or the exit target
/// §12.2 step 6 validates; the generator's dead-end bound excludes
/// entrance/exit, so the pool never runs empty on generated floors), seeded
/// pick, tile replaced with <see cref="TileCode.Chest"/>, and any existing
/// <see cref="FeatureEntry"/> at that cell REMOVED (stale-entry cleanup per
/// §12.2 step 3 "overriding or adding to" the dead-end features), then the
/// chest's entry appended.</description></item>
/// <item><description>door / monster — corridor cells: <see
/// cref="TileCode.Floor"/> tile, degree ≥ 2 (not a dead end), no feature
/// entry at the cell.</description></item>
/// <item><description>teleport — any <see cref="TileCode.Floor"/> cell with
/// no feature entry at the cell (degree-1 allowed).</description></item>
/// </list>
/// </description>
/// </item>
/// <item>
/// <description>
/// <strong>Category draw</strong> (after the cell pick, clarification 3c):
/// chest → one <c>rng.Pick(theme.ItemPool)</c>; monster → the quest's boss
/// party when <c>quest.BossId</c> is set (NO draw — the <c>"boss_"</c> prefix
/// is deterministic), otherwise one <c>rng.Pick(band.Parties)</c> over the
/// POC-simple band <c>Math.Clamp(dungeon.Level / 10, 0, 2)</c> (the T2.3
/// convention) of <see cref="ThemeCatalog.ById(dungeon.ThemeId)"/>;
/// door/teleport → no extra draw.
/// </description>
/// </item>
/// <item>
/// <description>
/// <strong>Painting</strong>: the tile is painted (chest → <see
/// cref="TileCode.Chest"/>, door → <see cref="TileCode.LockedDoor"/> — it
/// stays locked; no key logic in POC 1, teleport → <see
/// cref="TileCode.Teleport"/>, monster → <see cref="TileCode.QuestTrigger"/>),
/// the FeatureEntry appended (chest/monster only — doors and teleports are
/// conveyed by tile codes alone per §12.7), and the <see
/// cref="FlagPlacement"/> appended with <c>Purpose =
/// decl.Purpose.ToString().ToLowerInvariant()</c> ("chest"/"door"/"teleport"/
/// "monster"), the 0-based floor index (T3.1 convention), and <c>PartyId</c>
/// non-null ONLY for the monster purpose.
/// </description>
/// </item>
/// </list>
/// <para>
/// Connectivity invariant (orchestrator clarification 5): every tile swap is
/// between walkable codes (Floor ↔ C/D/T/Q), so degrees and connectivity
/// never change — <see cref="DungeonGenerator.ValidateFloor"/> (BFS per §12.2
/// step 6, D11 walkability) still passes on every bound floor.
/// </para>
/// </remarks>
/// <exception cref="ArgumentNullException">
/// Thrown when <paramref name="dungeon"/>, <paramref name="quest"/>,
/// <paramref name="rng"/> or <c>quest.Flags</c> is null.
/// </exception>
/// <exception cref="InvalidOperationException">
/// Thrown when the dungeon has no floors, or when a flag's floor pick
/// exhausted <see cref="MaxFloorAttempts"/> attempts without finding a
/// candidate cell (degenerate dungeons only — see the per-flag algorithm).
/// </exception>
/// <exception cref="KeyNotFoundException">
/// Propagated from <see cref="ThemeCatalog.ById"/> on an unknown theme id.
/// </exception>
/// <exception cref="ArgumentException">
/// Propagated from <see cref="Grid.FromRowStrings(string[])"/> when a floor's
/// Tiles string is malformed (ragged rows, unknown chars).
/// </exception>
public static class QuestBinder
{
    /// <summary>
    /// The maximum number of floor-pick attempts per flag before throwing
    /// <see cref="InvalidOperationException"/> (orchestrator clarification
    /// 3a). Practically unreachable on 24×24 floors: every generated floor
    /// holds ≥ 3 dead ends (the §21.1 bound) and ≥ 60 path cells, so every
    /// purpose has candidate cells on every floor.
    /// </summary>
    internal const int MaxFloorAttempts = 8;

    /// <summary>
    /// Binds every flag of <paramref name="quest"/> onto
    /// <paramref name="dungeon"/>: paints each flag's event tile and appends
    /// its <see cref="FlagPlacement"/> to the file's flags array. Returns a
    /// NEW <see cref="DungeonFile"/> (bound floors + original flags followed
    /// by the new placements); the input file is never mutated.
    /// </summary>
    /// <remarks>
    /// <paramref name="quest"/>'s <see cref="Quest.Dungeon"/> field is NOT
    /// matched against <paramref name="dungeon"/>'s id here — the caller
    /// (T4.3's add_quest) resolves the target dungeon first; the binder is a
    /// pure map-side operation on whatever file it is handed.
    /// </remarks>
    public static DungeonFile BindQuest(DungeonFile dungeon, Quest quest, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        ArgumentNullException.ThrowIfNull(quest);
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(quest.Flags);
        if (dungeon.Floors.Count == 0)
        {
            throw new InvalidOperationException(
                "The dungeon has no floors — there is nothing to bind flag placements onto.");
        }

        // Theme resolution up front (no RNG draws): an unknown theme id
        // propagates ThemeCatalog.ById's KeyNotFoundException.
        ThemeDef theme = ThemeCatalog.ById(dungeon.ThemeId);

        // POC-simple band mapping (the T2.3 convention): level/10 clamped to
        // the 3 theme bands — consumed by the monster purpose's party pick.
        int bandIndex = Math.Clamp(dungeon.Level / 10, 0, 2);

        // Per-floor working state: the parsed grid, the feature working list
        // (the original entries — same records — plus placements/removals),
        // and the cells already used by THIS call (no reuse across
        // placements in the same quest).
        var grids = new List<Grid>(dungeon.Floors.Count);
        var features = new List<List<FeatureEntry>>(dungeon.Floors.Count);
        var used = new List<HashSet<Point>>(dungeon.Floors.Count);
        foreach (FloorFile floor in dungeon.Floors)
        {
            grids.Add(Grid.FromRowStrings(floor.Tiles.Split('\n')));
            features.Add(new List<FeatureEntry>(floor.Features));
            used.Add(new HashSet<Point>());
        }

        var placements = new List<FlagPlacement>();
        var touched = new HashSet<int>(); // floor indices modified during this call

        foreach (FlagDecl decl in quest.Flags)
        {
            // (a) Floor pick: one uniform draw per attempt; a floor without a
            // candidate cell for this purpose is re-picked, up to
            // MaxFloorAttempts attempts (documented: practically unreachable).
            int floorIndex = -1;
            List<Point> candidates = [];
            for (int attempt = 0; attempt < MaxFloorAttempts; attempt++)
            {
                int draw = rng.NextInt(0, dungeon.Floors.Count);
                candidates = ScanCandidates(grids[draw], used[draw], features[draw], decl.Purpose);
                if (candidates.Count > 0)
                {
                    floorIndex = draw;
                    break;
                }
            }
            if (floorIndex < 0)
            {
                throw new InvalidOperationException(
                    $"Flag '{decl.Name}' ({decl.Purpose}): no candidate cell on any floor after "
                    + $"{MaxFloorAttempts} floor picks (degenerate dungeon — every generated floor "
                    + "holds dead ends and corridor cells for every purpose).");
            }

            // (b) Cell pick: one uniform draw over the row-major candidate
            // list (used cells excluded — no reuse across placements).
            Point cell = rng.Pick(candidates);

            // (c) Category draw + (d) tile painting, feature entry and
            // placement append — the draw order: cell pick FIRST, then the
            // category draw (chest item / monster party).
            string? partyId = null;
            TileCode tile;
            switch (decl.Purpose)
            {
                case FlagPurpose.Chest:
                {
                    // One theme-pool item pick (the category draw).
                    string item = rng.Pick(theme.ItemPool);
                    tile = TileCode.Chest;

                    // Stale-entry cleanup (§12.2 step 3 "overriding"): the
                    // preferred path guarantees an entry-free cell, but the
                    // override path may land on a feature cell — remove any
                    // entry there, then append the chest's.
                    features[floorIndex].RemoveAll(f => f.X == cell.X && f.Y == cell.Y);
                    features[floorIndex].Add(new FeatureEntry(
                        "chest", cell.X, cell.Y, Level: null, PartyId: null, ItemId: item));
                    break;
                }
                case FlagPurpose.Door:
                    // Tile only — locked doors produce no FeatureEntry (§12.7)
                    // and no extra draw. Stays locked (no key logic in POC 1).
                    tile = TileCode.LockedDoor;
                    break;
                case FlagPurpose.Teleport:
                    // Tile only — no feature entry (§12.7), no extra draw.
                    tile = TileCode.Teleport;
                    break;
                case FlagPurpose.Monster:
                {
                    // The quest's boss party when it names one (NO draw — the
                    // "boss_" prefix is deterministic); otherwise one pick
                    // over the clamped band's parties.
                    partyId = quest.BossId is not null
                        ? "boss_" + quest.BossId
                        : rng.Pick(DungeonGenerator.ResolveBand(theme, bandIndex).Parties).Id;
                    tile = TileCode.QuestTrigger;
                    features[floorIndex].Add(new FeatureEntry(
                        "monster_party", cell.X, cell.Y, Level: dungeon.Level, PartyId: partyId, ItemId: null));
                    break;
                }
                case FlagPurpose.Poi:
                {
                    // Point of interest: tile-only, optional encounter party
                    // carried on the declaration (boss_<id> or a band party id).
                    partyId = decl.Encounter;
                    tile = TileCode.PointOfInterest;
                    break;
                }
                default:
                    throw new InvalidOperationException(
                        $"Flag '{decl.Name}' carries an out-of-range FlagPurpose value.");
            }

            grids[floorIndex].Set(cell.X, cell.Y, tile);
            used[floorIndex].Add(cell);
            touched.Add(floorIndex);
            placements.Add(new FlagPlacement(
                decl.Name, decl.Purpose.ToString().ToLowerInvariant(),
                floorIndex, cell.X, cell.Y, partyId));
        }

        // Reconstruction: touched floors get fresh Tiles/Features; untouched
        // floors keep their ORIGINAL FloorFile instance.
        var newFloors = new List<FloorFile>(dungeon.Floors.Count);
        for (int i = 0; i < dungeon.Floors.Count; i++)
        {
            if (!touched.Contains(i))
            {
                newFloors.Add(dungeon.Floors[i]);
                continue;
            }
            FloorFile original = dungeon.Floors[i];
            string tiles = string.Join("\n", grids[i].ToRowStrings());
            newFloors.Add(new FloorFile(original.Index, original.Width, original.Height, tiles, features[i], original.TilesetCells));
        }

        // Flags = the original placements followed by this call's, in quest
        // declaration order.
        var newFlags = new List<FlagPlacement>(dungeon.Flags.Count + placements.Count);
        newFlags.AddRange(dungeon.Flags);
        newFlags.AddRange(placements);

        return dungeon with { Floors = newFloors, Flags = newFlags };
    }

    /// <summary>
    /// The candidate cells for one flag purpose on one floor — row-major
    /// deterministic order, cells in <paramref name="used"/> (this BindQuest
    /// call) excluded. See <see cref="BindQuest"/>'s per-flag algorithm for
    /// the per-purpose rules; the chest case additionally collects the
    /// override pool (every degree-1 walkable cell EXCEPT the structural
    /// tiles <c>E</c>/<c>X</c>/<c>U</c>/<c>N</c> — painting a chest there
    /// would destroy the D5 validation root or the exit target §12.2 step 6
    /// validates; the preferred list excludes them by construction) and
    /// returns it when the preferred list is empty (§12.2 step 3
    /// "overriding"). An out-of-range <paramref name="purpose"/> yields an
    /// empty list (the caller's floor attempts exhaust and throw).
    /// </summary>
    private static List<Point> ScanCandidates(
        Grid grid, IReadOnlySet<Point> used, IReadOnlyList<FeatureEntry> features, FlagPurpose purpose)
    {
        var candidates = new List<Point>();
        var overridePool = new List<Point>(); // chest only — see above

        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                Point cell = new Point(x, y);
                if (used.Contains(cell)) { continue; }      // no reuse across placements
                if (!grid.IsWalkable(x, y)) { continue; }

                int degree = 0;
                foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                {
                    if (grid.IsWalkable(nx, ny)) { degree++; }
                }

                switch (purpose)
                {
                    case FlagPurpose.Chest:
                        // Dead-end cells only. Preferred: plain Floor tile +
                        // no feature entry (the top-up dead ends); the
                        // override pool keeps every degree-1 walkable cell
                        // EXCEPT the structural tiles (E/X/U/N — a chest
                        // there would destroy the D5 validation root or the
                        // exit target §12.2 step 6 validates; the entrance
                        // cell CAN be degree-1 when its only walkable
                        // neighbor is the next path cell).
                        if (degree != 1) { continue; }
                        if (grid.Get(x, y) is not (TileCode.Entrance or TileCode.Exit
                                or TileCode.StairsUp or TileCode.StairsDown))
                        {
                            overridePool.Add(cell);
                        }
                        if (grid.Get(x, y) == TileCode.Floor && !HasFeatureAt(features, cell))
                        {
                            candidates.Add(cell);
                        }
                        break;

                    case FlagPurpose.Door:
                    case FlagPurpose.Monster:
                        // Corridor cells: plain Floor tile, degree ≥ 2 (not a
                        // dead end), no feature entry at the cell.
                        if (grid.Get(x, y) != TileCode.Floor) { continue; }
                        if (degree < 2) { continue; }
                        if (HasFeatureAt(features, cell)) { continue; }
                        candidates.Add(cell);
                        break;

                    case FlagPurpose.Teleport:
                    case FlagPurpose.Poi:
                        // Any plain Floor cell with no feature entry
                        // (degree-1 allowed).
                        if (grid.Get(x, y) != TileCode.Floor) { continue; }
                        if (HasFeatureAt(features, cell)) { continue; }
                        candidates.Add(cell);
                        break;
                }
            }
        }

        return purpose == FlagPurpose.Chest && candidates.Count == 0 ? overridePool : candidates;
    }

    /// <summary>True when any feature entry sits at <paramref name="cell"/>.</summary>
    private static bool HasFeatureAt(IReadOnlyList<FeatureEntry> features, Point cell)
    {
        foreach (FeatureEntry feature in features)
        {
            if (feature.X == cell.X && feature.Y == cell.Y) { return true; }
        }
        return false;
    }
}
