using System.Text.Json;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// Renders saved dungeon grids (dungeons/*.json) with the Dialogue font,
// mirroring GridAsciiRenderer's layout (header, ruler, tile rows,
// presence-only legend). Files are read in the ctor, before the window
// opens, so Update/Draw need no lock; the viewer never generates.
public sealed class PocGridScene
{
    private const int Margin = 16; // Game1's text margin

    // Tens row when Width > 20, same rule as GridAsciiRenderer.
    private const int TensRowAboveWidth = 20;

    private const string RulerDigits = "0123456789";

    private const string LegendSeparator = " | ";

    private const char UnknownGlyph = '?';

    // Fixed legend order with short names and per-tile colors.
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

    // Color lookup derived from LegendOrder; unknown chars render '?',
    // so the render never throws on a malformed Tiles string.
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
    /// Campaign directory. All files are read here, before the window opens,
    /// so load failures surface as exceptions instead of a broken window.
    /// </param>
    public PocGridScene(string gridDirectory)
    {
        (_campaignName, _dungeons) = LoadCampaign(gridDirectory);
        Console.Out.WriteLine(
            $"[grid] loaded {_dungeons.Count} dungeon(s) from {gridDirectory} (campaign \"{_campaignName}\")");
    }

    /// <summary>Loads the Dialogue font; a failure only logs and Draw then skips text.</summary>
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
    /// Edge-detected key navigation: Tab → next dungeon (floor resets);
    /// Left/PageUp and Right/PageDown page floors, wrapping. Escape is handled
    /// by GridViewerGame.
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

    /// <summary>Renders the current dungeon/floor; no font means a cleared screen only.</summary>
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

        string header = floorCount > 0
            ? $"{_campaignName} | {dungeon.Id} | floor {floorIndex + 1}/{floorCount}"
            : $"{_campaignName} | {dungeon.Id} | (no floors)";
        _spriteBatch.DrawString(font, header, new Vector2(Margin, Margin), Color.GhostWhite);

        if (floor is not null)
        {
            float gridBottom = DrawRulerAndGrid(font, floor, viewport, cellWidth, lineHeight);
            DrawLegend(font, floor, viewport, lineHeight, gridBottom + 8f);
        }

        _spriteBatch.DrawString(
            font,
            "Tab: dungeon | Left/Right PageUp/PageDown: floor | Esc: quit",
            new Vector2(Margin, viewport.Height - Margin - font.LineSpacing),
            Color.Gray);

        _spriteBatch.End();
    }

    /// <summary>
    /// Reads the campaign directory, sorted by file name for a stable Tab
    /// order. Throws on any failure — the caller exits before the window opens.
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

    /// <summary>campaign.json name, or null when absent/unreadable/unparseable.</summary>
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
    /// Ruler + tile rows: tens row above the ones row only when Width &gt; 20;
    /// unknown chars render '?'. Returns the y just below the last row.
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

    private void DrawCell(SpriteFont font, char glyph, int column, float y, float cellWidth, Color color) =>
        _spriteBatch.DrawString(font, glyph.ToString(), new Vector2(Margin + column * cellWidth, y), color);

    /// <summary>Legend of glyphs present on this floor, in fixed order, wrapped to the window.</summary>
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
