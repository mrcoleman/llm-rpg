using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for the terrain/entity tile model: wall-layer classification
/// (doors/entrances are walls), floor-layer classification (stairs are
/// floors), room entities (POI/bosses/chests) and impassable floor hazards
/// (water, sewage, pits) — including runner collision and generator
/// placement.
/// </summary>
public static class TerrainTests
{
    public static void Run()
    {
        TileRulesClassifyWallsFloorsEntitiesAndHazards();
        ImpassableFloorNamesRoundTrip();
        ImpassableFloorsBlockRunnerWithoutStateChange();
        ThemeLoaderParsesImpassableFloors();
        GeneratorPlacesImpassableFloorsSafelyAndDeterministically();
        LegacyThemesRemainHazardFree();
    }

    private static void TileRulesClassifyWallsFloorsEntitiesAndHazards()
    {
        // Doors and entrances are wall-layer geometry.
        foreach (TileCode tile in new[] { TileCode.Wall, TileCode.Door, TileCode.LockedDoor, TileCode.Entrance })
        {
            Checks.True(TileRules.IsWallLayer(tile), $"{tile} is wall-layer");
            Checks.True(!TileRules.IsFloorLayer(tile), $"{tile} is not floor-layer");
            Checks.True(!TileRules.IsEntity(tile), $"{tile} is not an entity");
        }

        // Stairs are floors, never entities.
        foreach (TileCode tile in new[] { TileCode.StairsUp, TileCode.StairsDown })
        {
            Checks.True(TileRules.IsFloorLayer(tile), $"{tile} is floor-layer");
            Checks.True(TileRules.IsStairs(tile), $"{tile} is stairs");
            Checks.True(!TileRules.IsEntity(tile), $"{tile} is not an entity");
            Checks.True(TileRules.IsWalkable(tile), $"{tile} is walkable");
        }

        // POIs, monsters/bosses and chests are room entities on floor cells.
        foreach (TileCode tile in new[]
        {
            TileCode.Chest, TileCode.MonsterSpawn, TileCode.QuestTrigger,
            TileCode.PointOfInterest, TileCode.Teleport, TileCode.Exit, TileCode.Decor,
        })
        {
            Checks.True(TileRules.IsEntity(tile), $"{tile} is an entity");
            Checks.True(TileRules.IsFloorLayer(tile), $"{tile} sits on the floor layer");
            Checks.True(!TileRules.IsWallLayer(tile), $"{tile} is not wall-layer");
        }

        // Water, sewage and pits are impassable floors — floors, not walls.
        foreach (TileCode tile in TileRules.ImpassableFloors)
        {
            Checks.True(TileRules.IsImpassableFloor(tile), $"{tile} is an impassable floor");
            Checks.True(TileRules.IsFloorLayer(tile), $"{tile} is floor-layer");
            Checks.True(!TileRules.IsWallLayer(tile), $"{tile} is not wall-layer");
            Checks.True(!TileRules.IsEntity(tile), $"{tile} is not an entity");
            Checks.True(TileRules.BlocksMovement(tile), $"{tile} blocks movement");
            Checks.True(!TileRules.IsWalkable(tile), $"{tile} is not walkable");
        }

        Checks.True(TileRules.IsWalkable(TileCode.Floor), "Floor is walkable");
        Checks.True(TileRules.IsWalkable(TileCode.Door), "Door is walkable (door rules apply)");
        Checks.True(TileRules.IsWalkable(TileCode.LockedDoor), "LockedDoor is walkable once unlocked");
        Checks.True(TileRules.IsWalkable(TileCode.Entrance), "Entrance is walkable as the spawn/exit doorway");
        Checks.True(TileRules.BlocksMovement(TileCode.Wall), "Wall blocks movement");
    }

    private static void ImpassableFloorNamesRoundTrip()
    {
        (TileCode Tile, string Name)[] expected =
        [
            (TileCode.Water, "water"),
            (TileCode.Sewage, "sewage"),
            (TileCode.Pit, "pit"),
            (TileCode.Lava, "lava"),
            (TileCode.Mire, "mire"),
            (TileCode.Void, "void"),
        ];
        foreach ((TileCode tile, string name) in expected)
        {
            Checks.Equal(name, TileRules.ImpassableFloorName(tile), $"{tile} name is '{name}'");
            Checks.True(TileRules.TryParseImpassableFloor(name, out TileCode parsed),
                $"TryParseImpassableFloor('{name}') succeeds");
            Checks.Equal(tile, parsed, $"'{name}' parses to {tile}");
        }

        Checks.True(!TileRules.TryParseImpassableFloor("quicksand", out _), "unknown hazard name is rejected");
        Checks.True(TileRules.ImpassableFloorName(TileCode.Floor) is null, "plain floor has no hazard name");
    }

    private static void ImpassableFloorsBlockRunnerWithoutStateChange()
    {
        foreach ((TileCode hazard, char glyph) in new[]
        {
            (TileCode.Water, '~'),
            (TileCode.Sewage, '%'),
            (TileCode.Pit, '^'),
            (TileCode.Lava, '='),
            (TileCode.Mire, ':'),
            (TileCode.Void, '_'),
        })
        {
            string tiles = string.Join("\n",
            [
                "#####",
                $"#E{glyph}.#",
                "#####",
            ]);
            var floor = new FloorFile(0, 5, 3, tiles, []);
            DungeonFile dungeon = MakeDungeon(floor);
            var runner = new DungeonRunner(dungeon, DungeonState.Spawn(dungeon));
            DungeonState before = runner.State;

            StepResult result = runner.Move(Direction.East);

            Checks.Equal(StepResult.BlockedImpassable, result,
                $"{hazard}: moving into {glyph} returns BlockedImpassable");
            Checks.Equal(before, runner.State, $"{hazard}: blocked move changes no state");
            Checks.Equal(0, runner.DrainEvents().Count, $"{hazard}: blocked move emits no event");
        }

        // Positive control: the same corridor with plain floor moves.
        string openTiles = "#####\n#E..#\n#####";
        var openFloor = new FloorFile(0, 5, 3, openTiles, []);
        DungeonFile openDungeon = MakeDungeon(openFloor);
        var openRunner = new DungeonRunner(openDungeon, DungeonState.Spawn(openDungeon));
        Checks.Equal(StepResult.Moved, openRunner.Move(Direction.East),
            "positive control: moving onto plain floor moves");
    }

    private static void ThemeLoaderParsesImpassableFloors()
    {
        ThemePackStore store = ThemePackStore.Default();
        ThemePack gothic = store.Load("gothic");
        ThemeDef drowned = gothic.ThemeById("drowned_crypt");
        Checks.NotNull(drowned.ImpassableFloors, "drowned_crypt declares impassable floors");
        if (drowned.ImpassableFloors is { } hazards)
        {
            Checks.True(hazards.Contains(TileCode.Water), "drowned_crypt hazards include water");
            Checks.True(hazards.Contains(TileCode.Sewage), "drowned_crypt hazards include sewage");
            Checks.True(hazards.Contains(TileCode.Pit), "drowned_crypt hazards include pit");
        }

        // Theme-aligned hazards in the other packs: lava for the fire theme,
        // mire for the bog, void for the rift.
        Checks.True(gothic.ThemeById("ashen_cathedral").ImpassableFloors!.Contains(TileCode.Lava),
            "ashen_cathedral includes lava");
        Checks.True(gothic.ThemeById("blood_mire").ImpassableFloors!.Contains(TileCode.Mire),
            "blood_mire includes mire");
        ThemePack anime = store.Load("anime_jrpg");
        Checks.True(anime.ThemeById("void_rift").ImpassableFloors!.Contains(TileCode.Void),
            "void_rift includes void");
        Checks.True(anime.ThemeById("crystal_vale").ImpassableFloors!.Contains(TileCode.Water),
            "crystal_vale includes water");

        ThemePack highFantasy = store.Load("high_fantasy");
        ThemeDef crypt = highFantasy.ThemeById("crypt");
        Checks.True(crypt.ImpassableFloors is null || crypt.ImpassableFloors.Count == 0,
            "legacy high_fantasy crypt declares no impassable floors");
        Checks.True(highFantasy.ThemeById("ember").ImpassableFloors!.Contains(TileCode.Lava),
            "high_fantasy ember includes lava");
        Checks.True(highFantasy.ThemeById("frost").ImpassableFloors!.Contains(TileCode.Water),
            "high_fantasy frost includes water");
    }

    private static void GeneratorPlacesImpassableFloorsSafelyAndDeterministically()
    {
        ThemePack highFantasy = ThemePackStore.Default().Load("high_fantasy");
        ThemeDef hazardTheme = highFantasy.ThemeById("crypt") with
        {
            ImpassableFloors = TileRules.ImpassableFloors,
        };
        var seen = new HashSet<TileCode>();
        int floorsWithHazard = 0;

        for (int seed = 0; seed < 24; seed++)
        {
            long floorSeed = SeededRng.Mix(9000 + seed, 1);
            FloorFile floor = DungeonGenerator.GenerateFloor(
                0, 1, 24, 24, floorSeed, hazardTheme, 3,
                new SeededRng(SeededRng.Mix(floorSeed, 7777)));
            Grid grid = Grid.FromRowStrings(floor.Tiles.Split('\n'));
            Point? root = FindTile(grid, TileCode.Entrance);
            Checks.NotNull(root, $"seed {seed}: generated floor has an entrance");
            if (root is not null)
            {
                Checks.True(DungeonGenerator.ValidateFloor(floor, root.Value),
                    $"seed {seed}: hazard-bearing floor still validates");
            }

            int hazardCount = 0;
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    TileCode tile = grid.Get(x, y);
                    if (TileRules.IsImpassableFloor(tile) && seen.Add(tile))
                    {
                        Checks.True(TileRules.IsFloorLayer(tile), $"seed {seed}: {tile} remains a floor tile");
                        Checks.True(!grid.IsWalkable(x, y), $"seed {seed}: hazard ({x},{y}) blocks movement");
                    }
                    if (TileRules.IsImpassableFloor(tile))
                    {
                        hazardCount++;
                    }
                }
            }
            if (hazardCount > 0)
            {
                floorsWithHazard++;
            }

            // Determinism: same arguments → identical map.
            FloorFile again = DungeonGenerator.GenerateFloor(
                0, 1, 24, 24, floorSeed, hazardTheme, 3,
                new SeededRng(SeededRng.Mix(floorSeed, 7777)));
            Checks.Equal(floor.Tiles, again.Tiles, $"seed {seed}: hazard placement is deterministic");
        }

        Checks.True(floorsWithHazard > 0, "hazard-bearing theme generates at least one hazard floor");
        Checks.Equal(TileRules.ImpassableFloors.Count, seen.Count,
            "all six impassable floor hazards appear across the seeded floors");
    }

    private static void LegacyThemesRemainHazardFree()
    {
        ThemePack highFantasy = ThemePackStore.Default().Load("high_fantasy");
        ThemeDef crypt = highFantasy.ThemeById("crypt");
        for (int seed = 0; seed < 5; seed++)
        {
            long floorSeed = SeededRng.Mix(7000 + seed, 1);
            FloorFile floor = DungeonGenerator.GenerateFloor(
                0, 1, 24, 24, floorSeed, crypt, 3,
                new SeededRng(SeededRng.Mix(floorSeed, 7777)));
            Checks.True(floor.Tiles.IndexOfAny(['~', '%', '^', '=', ':', '_']) < 0,
                $"legacy crypt seed {seed}: no impassable floors");
        }
    }

    private static Point? FindTile(Grid grid, TileCode code)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == code)
                {
                    return new Point(x, y);
                }
            }
        }
        return null;
    }

    private static DungeonFile MakeDungeon(FloorFile floor) =>
        new("dg_terrain", "Terrain Test", "crypt", 1, 1, 12, 1, "accessible", [floor], []);
}
