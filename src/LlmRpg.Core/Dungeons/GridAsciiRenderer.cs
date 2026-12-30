using System.Text;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Dungeons;

// Headless ASCII renderer for one dungeon floor (POC 1 T5.1, spec Appendix
// A.2 / §12.7 tile codes): a PURE function of the A.3 FloorFile — no RNG,
// no state, no I/O (the "keep pure" rule of the T5.1 card). Layout, pinned
// by the AsciiTests golden string:
//   line 1    header    "floor {index} ({width}x{height})" — ASCII 'x',
//                       NOT the spec's '×' (headless console renderer)
//   ruler     ones row: "0123456789" repeated and truncated to Width; PLUS
//             a tens row ABOVE it only when Width > 20, showing each
//             column's tens digit (0 for cols 0-9, 1 for 10-19, 2 for
//             20-23, … — one digit per column; widths beyond 99 are out of
//             POC 1 scope)
//   grid      one line per tile row (Tiles split on '\n' — deliberately NOT
//             Grid.FromRowStrings, which throws on unknown chars): every
//             char rendered as its A.2 glyph (the glyph IS the char);
//             UNKNOWN chars render as '?' — lenient, the render never
//             throws on a malformed Tiles string
//   last line legend    the glyphs PRESENT on the floor only, in the fixed
//             A.2 order (# . + D C U N T M Q P E X * ~ % ^ = : _), each "<glyph> <name>",
//             joined with " | " (ASCII separator; the spec's '·' is
//             non-ASCII). Empty line when no known glyph is present.
// Assumption: the A.3 shape holds — Tiles carries exactly Height rows of
// Width chars each (the generator and the file format guarantee it).

/// <summary>
/// Renders a <see cref="FloorFile"/> as headless console ASCII (POC 1
/// T5.1): header line, column ruler, the tile grid, and a trailing
/// presence-only legend. Pure function — the same floor always renders
/// identically.
/// </summary>
public static class GridAsciiRenderer
{
    /// <summary>The marker rendered for a char that is not an A.2 tile code.</summary>
    private const char UnknownGlyph = '?';

    /// <summary>The ruler digit cycle — repeated and truncated to the floor width.</summary>
    private const string RulerDigits = "0123456789";

    /// <summary>Widths strictly greater than this also get the tens ruler row.</summary>
    private const int TensRowAbove = 20;

    /// <summary>The legend entry separator (ASCII " | "; the spec's '·' is non-ASCII).</summary>
    private const string LegendSeparator = " | ";

    /// <summary>
    /// The fixed legend order (T5.1 card: # . + D C U N T M Q P E X * plus the
    /// appended impassable floors ~ % ^ = : _) with the
    /// legend names — also the source of the lenient char table below (the
    /// A.2 glyphs are the chars themselves, so <c>ToChar</c> never throws
    /// over valid enum values).
    /// </summary>
    private static readonly (TileCode Code, string Name)[] LegendOrder =
    [
        (TileCode.Wall, "wall"),
        (TileCode.Floor, "floor"),
        (TileCode.Door, "door"),
        (TileCode.LockedDoor, "locked"),
        (TileCode.Chest, "chest"),
        (TileCode.StairsUp, "up"),
        (TileCode.StairsDown, "down"),
        (TileCode.Teleport, "teleport"),
        (TileCode.MonsterSpawn, "monster"),
        (TileCode.QuestTrigger, "quest"),
        (TileCode.PointOfInterest, "poi"),
        (TileCode.Entrance, "entrance"),
        (TileCode.Exit, "exit"),
        (TileCode.Decor, "decor"),
        (TileCode.Water, "water"),
        (TileCode.Sewage, "sewage"),
        (TileCode.Pit, "pit"),
        (TileCode.Lava, "lava"),
        (TileCode.Mire, "mire"),
        (TileCode.Void, "void"),
    ];

    // Field initializers run in declaration order, so the lenient table is
    // derived from LegendOrder above (same pattern as TileCodeChars).
    /// <summary>
    /// The lenient char → <see cref="TileCode"/> map: every tile-code char
    /// (built from <see cref="LegendOrder"/>, including the impassable floor
    /// hazards); anything else is unknown and renders '?'.
    /// </summary>
    private static readonly Dictionary<char, TileCode> KnownChars =
        LegendOrder.ToDictionary(entry => entry.Code.ToChar(), entry => entry.Code);

    /// <summary>
    /// Renders <paramref name="floor"/>: 1 header line + (Width &gt; 20 ? 2 :
    /// 1) ruler lines + one line per tile row + 1 legend line. Unknown tile
    /// chars render as '?' — the render never throws on a malformed Tiles
    /// string.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="floor"/> is null.
    /// </exception>
    public static IReadOnlyList<string> Render(FloorFile floor)
    {
        ArgumentNullException.ThrowIfNull(floor);

        var lines = new List<string>(floor.Height + 4)
        {
            $"floor {floor.Index} ({floor.Width}x{floor.Height})",
        };

        // Ruler: the tens row sits ABOVE the ones row, and only for Width > 20.
        if (floor.Width > TensRowAbove)
        {
            lines.Add(BuildTensRow(floor.Width));
        }
        lines.Add(BuildOnesRow(floor.Width));

        // Grid rows — Tiles split on '\n' (the A.3 contract: exactly Height
        // rows), rendered leniently char by char (unknown → '?').
        foreach (string row in floor.Tiles.Split('\n'))
        {
            lines.Add(RenderRow(row));
        }

        lines.Add(BuildLegend(floor.Tiles));
        return lines;
    }

    /// <summary>The ones row: <see cref="RulerDigits"/> repeated, truncated to <paramref name="width"/>.</summary>
    private static string BuildOnesRow(int width)
    {
        var row = new StringBuilder(width);
        for (int x = 0; x < width; x++)
        {
            row.Append(RulerDigits[x % RulerDigits.Length]);
        }
        return row.ToString();
    }

    /// <summary>
    /// The tens row: each column's tens digit as ONE char (0 for cols 0-9, 1
    /// for 10-19, 2 for 20-29, …). Single digit per column — widths beyond
    /// 99 are outside the POC 1 scope (floors are ≤ 24 wide).
    /// </summary>
    private static string BuildTensRow(int width)
    {
        var row = new StringBuilder(width);
        for (int x = 0; x < width; x++)
        {
            row.Append((char)('0' + x / 10));
        }
        return row.ToString();
    }

    /// <summary>
    /// Renders one tile row: every char that is an A.2 tile code keeps its
    /// glyph (the glyph IS the char); anything else becomes
    /// <see cref="UnknownGlyph"/>. Never throws —
    /// <see cref="TileCodeChars.FromChar(char)"/>'s ArgumentException is
    /// deliberately not used here (lenient rendering per the T5.1 card).
    /// </summary>
    private static string RenderRow(string row)
    {
        var rendered = new StringBuilder(row.Length);
        foreach (char c in row)
        {
            rendered.Append(KnownChars.ContainsKey(c) ? c : UnknownGlyph);
        }
        return rendered.ToString();
    }

    /// <summary>
    /// The legend: the glyphs present in <paramref name="tiles"/>, in the
    /// fixed <see cref="LegendOrder"/>, as "&lt;glyph&gt; &lt;name&gt;"
    /// entries joined by <see cref="LegendSeparator"/>. Empty string when no
    /// known glyph is present.
    /// </summary>
    private static string BuildLegend(string tiles)
    {
        var present = new HashSet<char>();
        foreach (char c in tiles)
        {
            if (KnownChars.ContainsKey(c))
            {
                present.Add(c);
            }
        }

        var entries = new List<string>();
        foreach ((TileCode code, string name) in LegendOrder)
        {
            char glyph = code.ToChar();
            if (present.Contains(glyph))
            {
                entries.Add($"{glyph} {name}");
            }
        }
        return string.Join(LegendSeparator, entries);
    }
}