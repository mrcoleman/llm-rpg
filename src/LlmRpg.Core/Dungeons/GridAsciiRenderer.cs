using System.Text;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Dungeons;

/// <summary>
/// Renders a <see cref="FloorFile"/> as headless ASCII (header, ruler, grid,
/// presence-only legend). Pure and lenient: unknown tile chars render as '?'
/// and never throw; the tens ruler row appears only when Width &gt; 20.
/// </summary>
public static class GridAsciiRenderer
{
    private const char UnknownGlyph = '?';

    private const string RulerDigits = "0123456789";

    private const int TensRowAbove = 20;

    private const string LegendSeparator = " | ";

    /// <summary>Fixed legend order (also the source of the lenient char table below).</summary>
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

    // Initializers run in declaration order, so this table derives from LegendOrder above.
    /// <summary>Lenient char → <see cref="TileCode"/> map; anything else renders '?'.</summary>
    private static readonly Dictionary<char, TileCode> KnownChars =
        LegendOrder.ToDictionary(entry => entry.Code.ToChar(), entry => entry.Code);

    /// <summary>Header + ruler + one line per tile row + legend; unknown chars render as '?' and never throw.</summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="floor"/> is null.</exception>
    public static IReadOnlyList<string> Render(FloorFile floor)
    {
        ArgumentNullException.ThrowIfNull(floor);

        var lines = new List<string>(floor.Height + 4)
        {
            $"floor {floor.Index} ({floor.Width}x{floor.Height})",
        };

        if (floor.Width > TensRowAbove)
        {
            lines.Add(BuildTensRow(floor.Width));
        }
        lines.Add(BuildOnesRow(floor.Width));

        // Split on '\n' rather than Grid.FromRowStrings, which throws on unknown chars.
        foreach (string row in floor.Tiles.Split('\n'))
        {
            lines.Add(RenderRow(row));
        }

        lines.Add(BuildLegend(floor.Tiles));
        return lines;
    }

    private static string BuildOnesRow(int width)
    {
        var row = new StringBuilder(width);
        for (int x = 0; x < width; x++)
        {
            row.Append(RulerDigits[x % RulerDigits.Length]);
        }
        return row.ToString();
    }

    /// <summary>One tens digit per column; widths beyond 99 are out of scope.</summary>
    private static string BuildTensRow(int width)
    {
        var row = new StringBuilder(width);
        for (int x = 0; x < width; x++)
        {
            row.Append((char)('0' + x / 10));
        }
        return row.ToString();
    }

    /// <summary>Tile-code chars keep their glyph; anything else becomes <see cref="UnknownGlyph"/>. Never throws.</summary>
    private static string RenderRow(string row)
    {
        var rendered = new StringBuilder(row.Length);
        foreach (char c in row)
        {
            rendered.Append(KnownChars.ContainsKey(c) ? c : UnknownGlyph);
        }
        return rendered.ToString();
    }

    /// <summary>Glyphs present in <paramref name="tiles"/>, in <see cref="LegendOrder"/>; empty when none are known.</summary>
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