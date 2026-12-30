using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for <see cref="GridAsciiRenderer"/> (T5.1): a golden-string render
/// of a hand-built 8×8 floor covering every tile glyph (including P and the
/// impassable floors ~ % ^), ruler layout (ones row; tens row above it only
/// when Width &gt; 20) pinned against the floor width at the 20/21 boundary,
/// lenient '?' rendering of unknown chars, and structural + determinism
/// checks over generated floors (themes crypt / ember / frost, default 24×24
/// and a narrow 16×12).
/// </summary>
public static class AsciiTests
{
    /// <summary>Every tile glyph (the known-char set for glyph checks).</summary>
    private static readonly char[] KnownTileChars =
        Enum.GetValues<TileCode>().Select(code => code.ToChar()).ToArray();

    public static void Run()
    {
        GoldenStringMatchesHandBuiltFloor();
        RulerWidthsAndLegendMatchTheFloor();
        UnknownCharRendersAsQuestionMark();
        GeneratedFloorsRenderCorrectly();
    }

    private static void GoldenStringMatchesHandBuiltFloor()
    {
        // Hand-built 8×8 floor (T5.1 card) exercising ALL A.2 glyphs
        // (including P and the impassable floor hazards ~ % ^ = : _) — the
        // golden string pins the header, the ones-only ruler (Width 8 ≤ 20),
        // the grid rows verbatim and the full legend.
        string[] rows =
        [
            "########",
            "#E..C..#",
            "#.##.N.#",
            "#+D..M.#",
            "#.#*U.T#",
            "#.PQ~%^#",
            "#.##=:_#",
            "#...X..#",
        ];
        var floor = new FloorFile(0, 8, 8, string.Join("\n", rows), []);

        string[] expected =
        [
            "floor 0 (8x8)",
            "01234567",
            "########",
            "#E..C..#",
            "#.##.N.#",
            "#+D..M.#",
            "#.#*U.T#",
            "#.PQ~%^#",
            "#.##=:_#",
            "#...X..#",
            "# wall | . floor | + door | D locked | C chest | U up | N down "
                + "| T teleport | M monster | Q quest | P poi | E entrance | X exit | * decor "
                + "| ~ water | % sewage | ^ pit | = lava | : mire | _ void",
        ];

        IReadOnlyList<string> lines = GridAsciiRenderer.Render(floor);

        Checks.Equal(expected.Length, lines.Count,
            "golden floor line count (1 header + 1 ruler + 8 grid + 1 legend)");
        for (int i = 0; i < expected.Length && i < lines.Count; i++)
        {
            Checks.Equal(expected[i], lines[i], $"golden line {i}");
        }
    }

    private static void RulerWidthsAndLegendMatchTheFloor()
    {
        // Width 24 (> 20): the tens row sits above the ones row, both Width chars.
        string[] wide =
        [
            new string('#', 24),
            "#" + new string('.', 22) + "#",
            new string('#', 24),
        ];
        var wideFloor = new FloorFile(0, 24, 3, string.Join("\n", wide), []);
        IReadOnlyList<string> wideLines = GridAsciiRenderer.Render(wideFloor);

        Checks.Equal(1 + 2 + 3 + 1, wideLines.Count, "Width 24 renders 2 ruler rows");
        Checks.Equal(new string('0', 10) + new string('1', 10) + new string('2', 4),
            wideLines[1], "tens row: 0 for cols 0-9, 1 for 10-19, 2 for 20-23");
        Checks.Equal("012345678901234567890123", wideLines[2],
            "ones row repeats 0-9 and truncates to Width");
        Checks.Equal(24, wideLines[1].Length, "tens row length == Width");
        Checks.Equal(24, wideLines[2].Length, "ones row length == Width");
        for (int y = 0; y < 3; y++)
        {
            Checks.Equal(24, wideLines[3 + y].Length, $"grid row {y} length == Width");
            Checks.True(wideLines[3 + y].All(c => KnownTileChars.Contains(c)),
                $"grid row {y} glyphs are known tile chars");
        }
        CheckLegend(wideLines[^1], '#', '.');
        Checks.Equal("# wall | . floor", wideLines[^1], "legend lists only the present glyphs");

        // Boundary: Width 20 → ones row only.
        var at20 = new FloorFile(0, 20, 1, new string('.', 20), []);
        IReadOnlyList<string> at20Lines = GridAsciiRenderer.Render(at20);
        Checks.Equal(1 + 1 + 1 + 1, at20Lines.Count, "Width 20 renders a single ruler row");
        Checks.Equal("01234567890123456789", at20Lines[1], "Width 20 ones row");
        Checks.Equal(20, at20Lines[1].Length, "Width 20 ruler length == Width");
        CheckLegend(at20Lines[^1], '.');

        // Boundary: Width 21 → the tens row appears.
        var at21 = new FloorFile(0, 21, 1, new string('.', 21), []);
        IReadOnlyList<string> at21Lines = GridAsciiRenderer.Render(at21);
        Checks.Equal(1 + 2 + 1 + 1, at21Lines.Count, "Width 21 renders the tens row");
        Checks.Equal("000000000011111111112", at21Lines[1],
            "Width 21 tens row (0 for 0-9, 1 for 10-19, 2 for col 20)");
        Checks.Equal("012345678901234567890", at21Lines[2], "Width 21 ones row");
        Checks.Equal(21, at21Lines[1].Length, "Width 21 tens row length == Width");
        Checks.Equal(21, at21Lines[2].Length, "Width 21 ones row length == Width");
    }

    private static void UnknownCharRendersAsQuestionMark()
    {
        // Hand-built floor with '!' (not a tile char) at (3, 2) plus a few
        // known glyphs — the renderer must be lenient: '?' in that cell, no
        // throw, and the legend ignores '!'.
        string[] rows =
        [
            "########",
            "#E.....#",
            "#..!...#",
            "#......#",
            "#......#",
            "#..C...#",
            "#......#",
            "#X.....#",
        ];
        var floor = new FloorFile(0, 8, 8, string.Join("\n", rows), []);

        IReadOnlyList<string> lines = GridAsciiRenderer.Render(floor); // must not throw

        Checks.Equal(1 + 1 + 8 + 1, lines.Count, "unknown-char floor line count");
        Checks.Equal("#..?...#", lines[2 + 2], "the '!' cell renders '?' (row y = 2)");
        CheckLegend(lines[^1], '#', '.', 'C', 'E', 'X');
        Checks.True(!lines[^1].Contains('!'), "the legend never mentions '!'");

        // Every glyph in the grid rows is a known tile char or '?'.
        var knownOrUnknown = KnownTileChars.ToHashSet();
        knownOrUnknown.Add('?');
        for (int y = 0; y < 8; y++)
        {
            Checks.True(lines[2 + y].All(c => knownOrUnknown.Contains(c)),
                $"unknown-char floor grid row {y} glyphs");
        }

        // A floor with NO known glyph renders '?' cells and an empty legend line.
        var allUnknown = new FloorFile(0, 4, 2, "!!!!\n!!!!", []);
        IReadOnlyList<string> unknownLines = GridAsciiRenderer.Render(allUnknown);
        Checks.Equal(1 + 1 + 2 + 1, unknownLines.Count, "all-unknown floor line count");
        Checks.Equal("????", unknownLines[2], "all-'!' row 0 renders '????'");
        Checks.Equal("????", unknownLines[3], "all-'!' row 1 renders '????'");
        Checks.Equal("", unknownLines[^1], "the legend line is empty when no known glyph is present");
    }

    private static void GeneratedFloorsRenderCorrectly()
    {
        // Rotate themes / floor counts / sizes (T5.1 card: 3-5 floors). The
        // default 24×24 exercises the tens row; 16×12 stays on the ones row.
        DungeonRequest[] requests =
        [
            new DungeonRequest("dg_ascii_01", "crypt", 2, 12, 710001),
            new DungeonRequest("dg_ascii_02", "ember", 3, 7, 710002),
            new DungeonRequest("dg_ascii_03", "frost", 1, 25, 710003),
            new DungeonRequest("dg_ascii_04", "crypt", 4, 18, 710004, Width: 16, Height: 12),
        ];

        var known = KnownTileChars.ToHashSet();
        var knownOrUnknown = KnownTileChars.ToHashSet();
        knownOrUnknown.Add('?');

        foreach (DungeonRequest req in requests)
        {
            DungeonFile dungeon = DungeonGenerator.Generate(req);
            foreach (FloorFile floor in dungeon.Floors)
            {
                IReadOnlyList<string> lines = GridAsciiRenderer.Render(floor);
                string tag = $"[{req.ThemeId} seed {req.Seed} floor {floor.Index}]";

                int rulerRows = floor.Width > 20 ? 2 : 1;
                Checks.Equal(1 + rulerRows + floor.Height + 1, lines.Count,
                    $"{tag} line count = 1 header + {rulerRows} ruler + {floor.Height} grid + 1 legend");

                Checks.Equal($"floor {floor.Index} ({floor.Width}x{floor.Height})", lines[0],
                    $"{tag} header (ASCII 'x' separator)");

                for (int r = 0; r < rulerRows; r++)
                {
                    Checks.Equal(floor.Width, lines[1 + r].Length, $"{tag} ruler row {r} width");
                }

                for (int y = 0; y < floor.Height; y++)
                {
                    string gridRow = lines[1 + rulerRows + y];
                    Checks.Equal(floor.Width, gridRow.Length, $"{tag} grid row {y} width");
                    Checks.True(gridRow.All(c => knownOrUnknown.Contains(c)),
                        $"{tag} grid row {y} glyphs are known-or-'?'");
                }

                // The legend lists exactly the glyphs present on the floor
                // (the expected set is computed here from Tiles).
                var present = floor.Tiles.Where(c => known.Contains(c)).Distinct().ToHashSet();
                CheckLegend(lines[^1], present.ToArray());

                // Determinism: the same floor rendered twice is identical.
                Checks.True(lines.SequenceEqual(GridAsciiRenderer.Render(floor)),
                    $"{tag} deterministic re-render");
            }
        }
    }

    /// <summary>
    /// Asserts <paramref name="legend"/> is exactly the
    /// "&lt;glyph&gt; &lt;name&gt;" entries for <paramref name="expectedGlyphs"/>,
    /// joined by " | " — one entry per present glyph, the glyph set matching
    /// exactly (the fixed glyph ORDER itself is pinned by the golden test).
    /// </summary>
    private static void CheckLegend(string legend, params char[] expectedGlyphs)
    {
        var expected = expectedGlyphs.ToHashSet();
        string[] entries = legend.Length == 0 ? Array.Empty<string>() : legend.Split(" | ");

        Checks.Equal(expected.Count, entries.Length,
            $"legend: one entry per present glyph ({expected.Count})");
        foreach (string entry in entries)
        {
            Checks.True(entry.Length >= 3 && entry[1] == ' ',
                $"legend entry '{entry}' is '<glyph> <name>'");
            if (entry.Length >= 1)
            {
                Checks.True(expected.Contains(entry[0]),
                    $"legend glyph '{entry[0]}' is present on the floor");
            }
        }

        var got = entries.Where(e => e.Length >= 1).Select(e => e[0]).ToHashSet();
        Checks.True(expected.SetEquals(got), "legend glyph set == the present-glyph set");
    }
}