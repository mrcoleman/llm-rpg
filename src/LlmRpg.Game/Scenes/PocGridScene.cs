using System.Text.Json;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// POC 1 T5.5 — the OPTIONAL MonoGame grid viewer scene: renders SAVED dungeon
// grids (dungeons/dg_*.json written by the T5.2 CLI) with the monospace
// Dialogue font. Layout mirrors the headless GridAsciiRenderer (T5.1): header,
// ruler (ones row; tens row above it when Width > 20), tile rows, presence-only
// legend — plus per-cell tile colors and an on-screen key hint line.
//
// Threading contract (Game1 / reuse map §4): the dialogue scene runs engine
// work on the thread pool and guards render state under a lock; this scene has
// no background work at all — every dungeon file is read and parsed BEFORE the
// window opens (ctor, via GridViewerGame's ctor), so Update/Draw only touch
// render-thread state and need no lock. The viewer never carves/generates: it
// only renders saved files (generation stays in the CLI).
public sealed class PocGridScene
{
    private const int Margin = 16; // Game1's text margin

    // Widths strictly greater than this also get the tens ruler row — the
    // same rule as GridAsciiRenderer (T5.1).
    private const int TensRowAboveWidth = 20;

    /// <summary>The ruler digit cycle — repeated, one digit per column.</summary>
    private const string RulerDigits = "0123456789";

    /// <summary>The legend entry separator (ASCII " | ", as in GridAsciiRenderer).</summary>
    private const string LegendSeparator = " | ";

    /// <summary>The marker rendered for a char that is not an A.2 tile code.</summary>
    private const char UnknownGlyph = '?';

    // The fixed A.2 legend order (# . + D C U N T M Q E X *), with the short
    // names (same table as GridAsciiRenderer, T5.1) and the per-tile colors.
    private static readonly (char Glyph, string Name, Color Color)[] LegendOrder =
    [
        ('#', "wall", Color.Gray),
        ('.', "floor", Color.DarkGray),
        ('+', "door", Color.Gold),
        ('D', "locked", Color.DarkGoldenrod),
        ('C', "chest", Color.Orange),
        ('U', "up", Color.Cyan),
        ('N', "down", Color.SteelBlue),
        ('T', "teleport", Color.Magenta),
        ('M', "monster", Color.Red),
        ('Q', "quest", Color.Yellow),
        ('P', "poi", Color.MediumPurple),
        ('E', "entrance", Color.LimeGreen),
        ('X', "exit", Color.Lime),
        ('*', "decor", Color.SlateGray),
        ('~', "water", Color.DeepSkyBlue),
        ('%', "sewage", Color.OliveDrab),
        ('^', "pit", Color.Indigo),
        ('=', "lava", Color.OrangeRed),
        (':', "mire", Color.SaddleBrown),
        ('_', "void", Color.MediumPurple),
    ];

    // Derived like TileCodeChars' tables (single source of truth): the color
    // lookup for grid cells — a char absent from here is unknown and renders
    // '?', so the render never throws on a malformed Tiles string.
    private static readonly Dictionary<char, Color> TileColors =
        LegendOrder.ToDictionary(entry => entry.Glyph, entry => entry.Color);

    private readonly string _campaignName;
    private readonly IReadOnlyList<DungeonFile> _dungeons;
    private int _dungeonIndex;
    private int _floorIndex;

    private SpriteBatch _spriteBatch = null!;
    private SpriteFont? _font;

    // Edge detection for key navigation (a held key fires once per press).
    private KeyboardState _previousKeyboard = new();

    /// <param name="gridDirectory">
    /// A T5.2 campaign directory (dungeons/dg_*.json + campaign.json). Every
    /// file is read and parsed HERE — before the window opens — so load
    /// failures surface as exceptions the caller (Program.cs) turns into
    /// "[grid] …" on stderr + exit 1 without a window.
    /// </param>
    public PocGridScene(string gridDirectory)
    {
        (_campaignName, _dungeons) = LoadCampaign(gridDirectory);
        Console.Out.WriteLine(
            $"[grid] loaded {_dungeons.Count} dungeon(s) from {gridDirectory} (campaign \"{_campaignName}\")");
    }

    /// <summary>
    /// Creates the SpriteBatch and loads the monospace Dialogue font with
    /// Game1's font-fallback degradation: a load failure only logs
    /// "[grid] font unavailable" — Draw then skips text (the console already
    /// carries the load summary). DefaultCharacter is pinned to '?' too, so a
    /// stale content build degrades to '?' glyphs instead of killing the draw
    /// loop (same pattern as Game1.LoadContent).
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _spriteBatch = new SpriteBatch(graphicsDevice);
        try
        {
            _font = content.Load<SpriteFont>("Fonts/Dialogue");
            _font.DefaultCharacter ??= '?';
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[grid] font unavailable: {ex.Message}");
        }
    }

    /// <summary>
    /// Key navigation, edge-detected (a held key fires once per press):
    /// Tab → next dungeon (wrap, floor resets to 0); Left/PageUp AND
    /// Right/PageDown page floors (wrap) — Left/PageUp go back a floor,
    /// Right/PageDown go forward (both pairs per clarification 4, documented
    /// on the on-screen hint line). Escape/Back are handled by GridViewerGame
    /// (Exit).
    /// </summary>
    public void Update(KeyboardState keyboard)
    {
        if (JustPressed(keyboard, Keys.Tab))
        {
            _dungeonIndex = (_dungeonIndex + 1) % _dungeons.Count;
            _floorIndex = 0;
        }

        int floorCount = _dungeons[_dungeonIndex].Floors.Count;
        if (floorCount > 0)
        {
            if (JustPressed(keyboard, Keys.Left) || JustPressed(keyboard, Keys.PageUp))
            {
                _floorIndex = (_floorIndex - 1 + floorCount) % floorCount;
            }
            else if (JustPressed(keyboard, Keys.Right) || JustPressed(keyboard, Keys.PageDown))
            {
                _floorIndex = (_floorIndex + 1) % floorCount;
            }
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// Renders the current dungeon/floor: header (campaign name, dungeon id,
    /// floor i/N — 1-based), coordinate ruler (ones row; tens row above it
    /// when Width &gt; 20, like the ASCII renderer), per-cell tile glyphs
    /// colored by tile, the presence-only legend (glyphs present on this
    /// floor, fixed A.2 order, wrapped to the window width) and the key hint
    /// line. Mirrors Game1's font degradation: no font → cleared screen, no
    /// text (the failure was logged once in LoadContent).
    /// </summary>
    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(new Color(24, 22, 20)); // Game1's background

        SpriteFont? font = _font;
        if (font is null)
        {
            return;
        }

        DungeonFile dungeon = _dungeons[_dungeonIndex];
        int floorCount = dungeon.Floors.Count;
        int floorIndex = floorCount > 0 ? Math.Clamp(_floorIndex, 0, floorCount - 1) : 0;
        FloorFile? floor = floorCount > 0 ? dungeon.Floors[floorIndex] : null;

        Viewport viewport = graphicsDevice.Viewport;
        float cellWidth = (float)Math.Ceiling(font.MeasureString("M").X);
        float lineHeight = font.LineSpacing + 2; // Game1's text line spacing

        _spriteBatch.Begin();

        // Header: campaign name, dungeon id, floor i/N.
        string header = floorCount > 0
            ? $"{_campaignName} | {dungeon.Id} | floor {floorIndex + 1}/{floorCount}"
            : $"{_campaignName} | {dungeon.Id} | (no floors)";
        _spriteBatch.DrawString(font, header, new Vector2(Margin, Margin), Color.GhostWhite);

        if (floor is not null)
        {
            float gridBottom = DrawRulerAndGrid(font, floor, viewport, cellWidth, lineHeight);
            DrawLegend(font, floor, viewport, lineHeight, gridBottom + 8f);
        }

        // Key hints — documents the Left/Right + PageUp/PageDown floor choice.
        _spriteBatch.DrawString(
            font,
            "Tab: dungeon | Left/Right PageUp/PageDown: floor | Esc: quit",
            new Vector2(Margin, viewport.Height - Margin - font.LineSpacing),
            Color.Gray);

        _spriteBatch.End();
    }

    /// <summary>
    /// Reads the T5.2 campaign directory: campaign.json → CampaignMeta.Name
    /// (falling back to the directory name when absent/unparseable) and every
    /// dungeons/*.json parsed via <see cref="DungeonFileIo.FromJson"/>, sorted
    /// by file name (stable Tab order). Throws on any failure — the caller
    /// turns it into "[grid] …" + exit 1 BEFORE the window opens.
    /// </summary>
    private static (string CampaignName, IReadOnlyList<DungeonFile> Dungeons) LoadCampaign(string gridDirectory)
    {
        string dungeonsDir = Path.Combine(gridDirectory, "dungeons");
        if (!Directory.Exists(dungeonsDir))
        {
            throw new DirectoryNotFoundException($"dungeons directory not found: {dungeonsDir}");
        }

        string[] files = Directory.GetFiles(dungeonsDir, "*.json");
        if (files.Length == 0)
        {
            throw new InvalidOperationException($"no dungeon files found in {dungeonsDir}");
        }

        // Stable Tab order: sort by file name (ordinal — deterministic across locales).
        Array.Sort(files, (a, b) => string.CompareOrdinal(Path.GetFileName(a), Path.GetFileName(b)));

        var dungeons = new List<DungeonFile>(files.Length);
        foreach (string file in files)
        {
            try
            {
                dungeons.Add(DungeonFileIo.FromJson(File.ReadAllText(file)));
            }
            catch (Exception ex)
            {
                throw new InvalidDataException($"failed to parse {Path.GetFileName(file)}: {ex.Message}", ex);
            }
        }

        string campaignName = ReadCampaignName(gridDirectory)
            ?? Path.GetFileName(Path.GetFullPath(gridDirectory));
        return (campaignName, dungeons);
    }

    /// <summary>
    /// campaign.json → CampaignMeta.Name; null when absent, unreadable or
    /// unparseable (the caller falls back to the directory name).
    /// </summary>
    private static string? ReadCampaignName(string gridDirectory)
    {
        try
        {
            string campaignFile = Path.Combine(gridDirectory, "campaign.json");
            CampaignMeta? meta = JsonSerializer.Deserialize<CampaignMeta>(File.ReadAllText(campaignFile));
            string? name = meta?.Name;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (Exception)
        {
            return null; // absent / unreadable / malformed — fall back to the directory name
        }
    }

    /// <summary>
    /// Draws the coordinate ruler and the tile rows (mirrors GridAsciiRenderer's
    /// layout): ones row "0123456789" repeated per column, with the tens row
    /// ABOVE it only when Width &gt; 20; tile rows lenient (unknown chars render
    /// '?', the render never throws on a malformed Tiles string). Returns the
    /// y coordinate just below the last rendered row (for the legend).
    /// </summary>
    private float DrawRulerAndGrid(SpriteFont font, FloorFile floor, Viewport viewport, float cellWidth, float lineHeight)
    {
        float y = Margin + lineHeight; // below the header line

        if (floor.Width > TensRowAboveWidth)
        {
            for (int x = 0; x < floor.Width; x++)
            {
                DrawCell(font, (char)('0' + x / 10), x, y, cellWidth, Color.Gray);
            }
            y += lineHeight;
        }

        for (int x = 0; x < floor.Width; x++)
        {
            DrawCell(font, RulerDigits[x % RulerDigits.Length], x, y, cellWidth, Color.Gray);
        }
        y += lineHeight;

        foreach (string row in floor.Tiles.Split('\n'))
        {
            if (y > viewport.Height - Margin)
            {
                break; // viewport guard — the window is sized to fit the 24x24 max floor
            }

            for (int x = 0; x < Math.Min(row.Length, floor.Width); x++)
            {
                char c = row[x];
                if (TileColors.TryGetValue(c, out Color color))
                {
                    DrawCell(font, c, x, y, cellWidth, color);
                }
                else
                {
                    DrawCell(font, UnknownGlyph, x, y, cellWidth, Color.Red);
                }
            }

            y += lineHeight;
        }

        return y;
    }

    /// <summary>
    /// Draws one glyph at tile column <paramref name="column"/> of row
    /// <paramref name="y"/> — monospace cells keep ruler and grid aligned.
    /// </summary>
    private void DrawCell(SpriteFont font, char glyph, int column, float y, float cellWidth, Color color) =>
        _spriteBatch.DrawString(font, glyph.ToString(), new Vector2(Margin + column * cellWidth, y), color);

    /// <summary>
    /// The legend: glyphs PRESENT on this floor only, in the fixed A.2 order,
    /// each entry colored like its tile and joined with " | " (same separator
    /// as GridAsciiRenderer); wrapped to the window width.
    /// </summary>
    private void DrawLegend(SpriteFont font, FloorFile floor, Viewport viewport, float lineHeight, float startY)
    {
        var present = new HashSet<char>(floor.Tiles);
        float gapWidth = font.MeasureString(LegendSeparator).X;
        float rightEdge = viewport.Width - Margin;
        float x = Margin;
        float y = startY;

        foreach ((char glyph, string name, Color color) in LegendOrder)
        {
            if (!present.Contains(glyph))
            {
                continue;
            }

            string entry = $"{glyph} {name}";
            float entryWidth = font.MeasureString(entry).X;
            bool needsSeparator = x > Margin;
            if (needsSeparator && x + gapWidth + entryWidth > rightEdge)
            {
                x = Margin; // wrap to the next line
                y += lineHeight;
                needsSeparator = false;
            }

            if (needsSeparator)
            {
                _spriteBatch.DrawString(font, LegendSeparator, new Vector2(x, y), Color.DarkGray);
                x += gapWidth;
            }

            _spriteBatch.DrawString(font, entry, new Vector2(x, y), color);
            x += entryWidth;
        }
    }

    private bool JustPressed(KeyboardState keyboard, Keys key) =>
        keyboard.IsKeyDown(key) && _previousKeyboard.IsKeyUp(key);
}
