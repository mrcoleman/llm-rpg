using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for <see cref="TileCode"/> / <see cref="Grid"/> (T1.2): char
/// round-trips against the Appendix A.2 table, a seeded random 24×24 grid
/// surviving ToRowStrings → FromRowStrings, Neighbors4 bounds behavior,
/// IsWalkable semantics, and the bounds/constructor/parse guards.
/// </summary>
public static class GridTests
{
    public static void Run()
    {
        EveryCodeRoundTripsCharAndMatchesTheA2Table();
        FromCharRejectsUnknownChars();
        SeededRandomGridSurvivesRowStringRoundTrip();
        Neighbors4StaysInBoundsAtCornersAndInterior();
        IsWalkableIsFalseForWallsAndImpassableFloors();
        GridGuardsRejectBadInput();
        FromRowStringsRejectsBadInput();
    }

    private static void EveryCodeRoundTripsCharAndMatchesTheA2Table()
    {
        // The exact Appendix A.2 / §12.7 table, pinned char by char.
        (TileCode Code, char Char)[] expected =
        [
            (TileCode.Wall, '#'),
            (TileCode.Floor, '.'),
            (TileCode.Door, '+'),
            (TileCode.LockedDoor, 'D'),
            (TileCode.Chest, 'C'),
            (TileCode.StairsUp, 'U'),
            (TileCode.StairsDown, 'N'),
            (TileCode.Teleport, 'T'),
            (TileCode.MonsterSpawn, 'M'),
            (TileCode.QuestTrigger, 'Q'),
            (TileCode.PointOfInterest, 'P'),
            (TileCode.Entrance, 'E'),
            (TileCode.Exit, 'X'),
            (TileCode.Decor, '*'),
            (TileCode.Water, '~'),
            (TileCode.Sewage, '%'),
            (TileCode.Pit, '^'),
            (TileCode.Lava, '='),
            (TileCode.Mire, ':'),
            (TileCode.Void, '_'),
        ];

        foreach (var (code, ch) in expected)
        {
            Checks.Equal(ch, code.ToChar(), $"{code} maps to '{ch}' (Appendix A.2)");
            Checks.Equal(code, TileCodeChars.FromChar(ch), $"FromChar('{ch}') returns {code}");
        }

        Checks.Equal(expected.Length, Enum.GetValues<TileCode>().Length,
            "the A.2 table covers every TileCode member");
    }

    private static void FromCharRejectsUnknownChars()
    {
        bool threw;

        threw = false;
        try { TileCodeChars.FromChar('z'); } catch (ArgumentException) { threw = true; }
        Checks.True(threw, "FromChar('z') throws ArgumentException");

        threw = false;
        try { TileCodeChars.FromChar('@'); } catch (ArgumentException) { threw = true; }
        Checks.True(threw, "FromChar('@') throws ArgumentException");

        threw = false;
        try { TileCodeChars.FromChar('0'); } catch (ArgumentException) { threw = true; }
        Checks.True(threw, "FromChar('0') throws ArgumentException");

        threw = false;
        try { TileCodeChars.FromChar('\0'); } catch (ArgumentException) { threw = true; }
        Checks.True(threw, "FromChar('\\0') throws ArgumentException");

        // The mapping is case-sensitive: 'D' is the locked door, 'd' is not.
        threw = false;
        try { TileCodeChars.FromChar('d'); } catch (ArgumentException) { threw = true; }
        Checks.True(threw, "FromChar('d') throws — the A.2 mapping is case-sensitive");

        // And the round trip is exact: every valid char decodes to its code.
        Checks.Equal(TileCode.StairsUp, TileCodeChars.FromChar('U'), "FromChar('U') is StairsUp");
        Checks.Equal(TileCode.StairsDown, TileCodeChars.FromChar('N'), "FromChar('N') is StairsDown");
    }

    private static void SeededRandomGridSurvivesRowStringRoundTrip()
    {
        const int size = 24;
        const long seed = 20261220L;

        var codes = Enum.GetValues<TileCode>();
        var rng = new SeededRng(seed);
        var grid = new Grid(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                grid.Set(x, y, rng.Pick(codes));
            }
        }

        string[] rows = grid.ToRowStrings();
        Checks.Equal(size, rows.Length, "ToRowStrings returns one row per y");
        Checks.True(rows.All(r => r.Length == size), "every row string has Width chars");
        Checks.True(rows.SelectMany(r => r.ToCharArray()).Distinct().Count() > 1,
            "the random fill mixes multiple tile codes");

        var parsed = Grid.FromRowStrings(rows);
        Checks.Equal(grid.Width, parsed.Width, "round-trip preserves Width");
        Checks.Equal(grid.Height, parsed.Height, "round-trip preserves Height");

        bool cellsMatch = true;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                cellsMatch &= grid.Get(x, y) == parsed.Get(x, y);
            }
        }
        Checks.True(cellsMatch,
            "a seeded random 24x24 grid survives ToRowStrings -> FromRowStrings cell-by-cell");

        // Determinism (spec Appendix A.1 rule 6): the same seed must refill identically.
        var rngAgain = new SeededRng(seed);
        var again = new Grid(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                again.Set(x, y, rngAgain.Pick(codes));
            }
        }
        bool reproducible = true;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                reproducible &= grid.Get(x, y) == again.Get(x, y);
            }
        }
        Checks.True(reproducible, "the seeded random fill is reproducible from the same seed");
    }

    private static void Neighbors4StaysInBoundsAtCornersAndInterior()
    {
        var grid = new Grid(5, 5);

        // Corners: exactly two in-bounds neighbors, yielded in N, E, S, W order.
        (int x, int y)[] n00 = grid.Neighbors4(0, 0).ToArray();
        Checks.Equal(2, n00.Length, "Neighbors4 at (0,0) yields exactly 2 neighbors");
        Checks.True(n00.SequenceEqual(new[] { (1, 0), (0, 1) }),
            "Neighbors4 at (0,0) is E then S");

        (int x, int y)[] nTopRight = grid.Neighbors4(4, 0).ToArray();
        Checks.Equal(2, nTopRight.Length, "Neighbors4 at (4,0) yields exactly 2 neighbors");
        Checks.True(nTopRight.SequenceEqual(new[] { (4, 1), (3, 0) }),
            "Neighbors4 at (4,0) is S then W");

        (int x, int y)[] nBottomLeft = grid.Neighbors4(0, 4).ToArray();
        Checks.Equal(2, nBottomLeft.Length, "Neighbors4 at (0,4) yields exactly 2 neighbors");
        Checks.True(nBottomLeft.SequenceEqual(new[] { (0, 3), (1, 4) }),
            "Neighbors4 at (0,4) is N then E");

        (int x, int y)[] nBottomRight = grid.Neighbors4(4, 4).ToArray();
        Checks.Equal(2, nBottomRight.Length, "Neighbors4 at (4,4) yields exactly 2 neighbors");
        Checks.True(nBottomRight.SequenceEqual(new[] { (4, 3), (3, 4) }),
            "Neighbors4 at (4,4) is N then W");

        // Interior: four neighbors, N, E, S, W.
        (int x, int y)[] interior = grid.Neighbors4(2, 2).ToArray();
        Checks.Equal(4, interior.Length, "Neighbors4 at an interior cell yields exactly 4 neighbors");
        Checks.True(interior.SequenceEqual(new[] { (2, 1), (3, 2), (2, 3), (1, 2) }),
            "Neighbors4 at (2,2) is N, E, S, W");

        // Every yielded neighbor is in bounds (the sequence checks above pin the
        // exact coordinates; this asserts the invariant directly).
        bool allInBounds = grid.Neighbors4(0, 0).All(p => grid.InBounds(p.x, p.y))
            && grid.Neighbors4(4, 0).All(p => grid.InBounds(p.x, p.y))
            && grid.Neighbors4(0, 4).All(p => grid.InBounds(p.x, p.y))
            && grid.Neighbors4(4, 4).All(p => grid.InBounds(p.x, p.y));
        Checks.True(allInBounds, "every Neighbors4 result lies inside the grid");

        // An out-of-bounds origin is a programming error (iterator: thrown on enumeration).
        bool threw = false;
        try { grid.Neighbors4(-1, 0).ToArray(); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Neighbors4 with an out-of-bounds origin throws ArgumentOutOfRangeException");
    }

    private static void IsWalkableIsFalseForWallsAndImpassableFloors()
    {
        var grid = new Grid(3, 3);
        foreach (var code in Enum.GetValues<TileCode>())
        {
            grid.Set(1, 1, code);
            bool walkable = code != TileCode.Wall
                && !TileRules.IsImpassableFloor(code);
            Checks.Equal(walkable, grid.IsWalkable(1, 1),
                $"IsWalkable treats {code} as {(walkable ? "walkable" : "not walkable")}");
        }
    }

    private static void GridGuardsRejectBadInput()
    {
        var grid = new Grid(4, 3, TileCode.Floor);
        Checks.Equal(4, grid.Width, "Width echoes the constructor argument");
        Checks.Equal(3, grid.Height, "Height echoes the constructor argument");
        Checks.True(Enumerable.Range(0, 4).All(x => Enumerable.Range(0, 3).All(y => grid.Get(x, y) == TileCode.Floor)),
            "the fill applies to every cell");
        Checks.Equal(TileCode.Wall, new Grid(2, 2).Get(1, 1), "the default fill is Wall");

        Checks.True(grid.InBounds(0, 0) && grid.InBounds(3, 2), "InBounds is true inside the grid");
        Checks.True(!grid.InBounds(4, 0) && !grid.InBounds(0, 3) && !grid.InBounds(-1, 0) && !grid.InBounds(0, -1),
            "InBounds is false outside the grid");

        grid.Set(2, 1, TileCode.Door);
        Checks.Equal(TileCode.Door, grid.Get(2, 1), "Set overwrites the previous tile");

        bool threw;

        threw = false;
        try { grid.Get(4, 0); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Get beyond Width throws ArgumentOutOfRangeException");

        threw = false;
        try { grid.Get(0, 3); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Get beyond Height throws ArgumentOutOfRangeException");

        threw = false;
        try { grid.Get(-1, 0); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Get with a negative x throws ArgumentOutOfRangeException");

        threw = false;
        try { grid.Set(4, 0, TileCode.Floor); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Set beyond Width throws ArgumentOutOfRangeException");

        threw = false;
        try { grid.Set(0, -1, TileCode.Floor); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Set with a negative y throws ArgumentOutOfRangeException");

        threw = false;
        try { grid.IsWalkable(-1, -1); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "IsWalkable outside the grid throws ArgumentOutOfRangeException");

        threw = false;
        try { new Grid(0, 5); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Grid with width <= 0 throws ArgumentOutOfRangeException");

        threw = false;
        try { new Grid(5, -1); } catch (ArgumentOutOfRangeException) { threw = true; }
        Checks.True(threw, "Grid with height <= 0 throws ArgumentOutOfRangeException");
    }

    private static void FromRowStringsRejectsBadInput()
    {
        bool threw;

        threw = false;
        try { Grid.FromRowStrings(null!); } catch (ArgumentNullException) { threw = true; }
        Checks.True(threw, "FromRowStrings(null) throws ArgumentNullException");

        threw = false;
        try { Grid.FromRowStrings([]); } catch (ArgumentException) { threw = true; }
        Checks.True(threw, "FromRowStrings(empty array) throws ArgumentException");

        threw = false;
        try { Grid.FromRowStrings([""]); } catch (ArgumentException) { threw = true; }
        Checks.True(threw, "FromRowStrings with an empty first row throws ArgumentException");

        threw = false;
        try { Grid.FromRowStrings(["..", "..."]); } catch (ArgumentException) { threw = true; }
        Checks.True(threw, "FromRowStrings with ragged rows throws ArgumentException");

        threw = false;
        try { Grid.FromRowStrings(["#z"]); } catch (ArgumentException) { threw = true; }
        Checks.True(threw, "FromRowStrings with an unknown char throws ArgumentException");

        // A well-formed single row parses.
        var single = Grid.FromRowStrings(["..+D"]);
        Checks.Equal(4, single.Width, "single-row grid width comes from the row length");
        Checks.Equal(1, single.Height, "single-row grid height is 1");
        Checks.Equal(TileCode.Floor, single.Get(0, 0), "single-row grid parses '.' as Floor");
        Checks.Equal(TileCode.Door, single.Get(2, 0), "single-row grid parses '+' as Door");
        Checks.Equal(TileCode.LockedDoor, single.Get(3, 0), "single-row grid parses 'D' as LockedDoor");
    }
}