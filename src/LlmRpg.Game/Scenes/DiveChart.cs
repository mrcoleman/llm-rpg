using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace LlmRpg.Game.Scenes;

// M13 T13.2 — the Labyrinth Chart minimap, expanded 512×512 cartography
// overlay (M / Esc), and the rotating brass compass overlay (prototype
// `drawMapTo` + `.compass-overlay`). Prototype-faithful layout at 1024×600.
// M11 moved the panel chrome primitives to the shared Ui/GothicUi kit;
// DiveChart.DrawPanelChrome/DrawBorder/DrawChip delegate there so the dive
// and combat screens share one gothic kit without changing M13's visuals.
//
// DATA SOURCE: `DungeonRunner` (never reads state files). The reveal mask
// is scene-derived, deterministic, and persistence-free (D-M13-1): a cell
// is explored when it lies in the 3×3 neighbourhood of any of the runner's
// `State.Visited` cells on the current floor — the prototype's `reveal(px,
// py)` 3×3 rule, without adding a Core field or mutating the save shape.
// The directional player marker uses the renderer's smoothly interpolated
// camera angle; the compass letters highlight the logical facing.
//
// All drawing goes through the scene's ONE SpriteBatch Begin/End per frame.
// The three small generated textures (arrow / dot / compass rose) are made
// once in LoadContent — no file IO, no per-frame texture creation, and the
// placeholder tier stays green (generated shapes need no art files).

/// <summary>
/// M13 T13.2 — Labyrinth Chart panel, expanded map modal, and compass
/// overlay drawing helpers + generated marker textures.
/// </summary>
internal sealed class DiveChart
{
    // ═══ Tunable palette + geometry (ONE block) ═══════════════════════

    private const int ArrowTextureSize = 32;
    private const int DotTextureSize = 16;
    private const int CompassTextureSize = 72;

    // Compact nearby-area minimap (owner feedback: way too big; show only the
    // nearby area). The floating panel shrinks to a small tile; the minimap
    // shows a 9x9 cell window centred/clamped on the player. The M-expanded
    // 512x512 cartography modal still shows the full floor.
    internal const int MiniPanelWidth = 152;
    internal const int MiniPanelHeight = 144;
    internal const int MiniMapSize = 120;
    private const int MiniMapCells = 9;
    private const float MiniLegendScale = 0.66f;

    // The prototype "Labyrinth Chart" palette, adapted to the game's
    // 1024×600 font/rect primitives.
    private static readonly Color ChartBackground = new(14, 19, 24);
    private static readonly Color ChartGridLine = new(197, 155, 79);
    private static readonly Color WallFill = new(64, 74, 87);
    private static readonly Color WallNiche = new(41, 87, 92);
    private static readonly Color WallBorder = new(236, 210, 154);
    private static readonly Color FloorFill = new(35, 47, 55);
    private static readonly Color DoorFill = new(37, 44, 54);
    private static readonly Color LockedFill = new(92, 38, 38);
    private static readonly Color StairsFill = new(34, 79, 94);
    private static readonly Color StairsAccent = new(125, 211, 252);
    private static readonly Color WaterFill = new(24, 78, 112);
    private static readonly Color WaterAccent = new(86, 170, 208);
    private static readonly Color SewageFill = new(58, 68, 32);
    private static readonly Color SewageAccent = new(116, 128, 54);
    private static readonly Color PitFill = new(8, 10, 14);
    private static readonly Color PitAccent = new(52, 42, 58);
    private static readonly Color LavaFill = new(112, 32, 12);
    private static readonly Color LavaAccent = new(248, 152, 48);
    private static readonly Color MireFill = new(52, 44, 26);
    private static readonly Color MireAccent = new(112, 98, 52);
    private static readonly Color VoidFill = new(14, 8, 34);
    private static readonly Color VoidAccent = new(128, 72, 198);
    private static readonly Color TeleportFill = new(70, 34, 70);
    private static readonly Color PoiFill = new(74, 38, 104);
    private static readonly Color TeleportAccent = new(224, 64, 251);
    private static readonly Color Gold = new(197, 155, 79);
    private static readonly Color GoldBright = new(236, 210, 154);
    private static readonly Color TealText = new(158, 197, 190);
    private static readonly Color MutedText = new(128, 132, 132);
    private static readonly Color MonsterDot = new(231, 90, 90);
    private static readonly Color ChestDot = new(246, 213, 127);
    private static readonly Color OpenedChestDot = new(112, 92, 60);
    private static readonly Color EntranceDot = new(134, 239, 130);
    private static readonly Color ExitDot = new(163, 230, 53);
    private static readonly Color DecorDot = new(120, 138, 150);
    private static readonly Color PoiDot = new(190, 120, 255);

    // Panel chrome (M11: delegated to the shared GothicUi kit — the
    // constants and draw order are identical to M13's original primitives).
    private static readonly Color PanelHeaderRule = new(197, 155, 79);
    private static readonly Color MapBoxBorder = new(197, 155, 79);
    private static readonly Color CompassPillFill = new(10, 14, 20);
    private static readonly Color CompassBorder = new(228, 193, 122);

    // Copy (prototype header/button labels; fit the 280 px right sidebar).
    private static string ChartTitle => Loc.Get("DiveChart_ChartTitle");
    private static string ExpandLabel => Loc.Get("DiveChart_ExpandLabel");
    private static string CloseLabel => Loc.Get("DiveChart_CloseLabel");
    private static string LegendYou => Loc.Get("DiveChart_LegendYou");
    private static string LegendMonster => Loc.Get("DiveChart_LegendMonster");
    private static string LegendChest => Loc.Get("DiveChart_LegendChest");
    private static string LegendStairs => Loc.Get("DiveChart_LegendStairs");

    private Texture2D _white = null!;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;
    private Texture2D _arrowTexture = null!;
    private Texture2D _dotTexture = null!;
    private Texture2D _compassTexture = null!;

    /// <summary>
    /// Creates the generated marker/compass textures once, in LoadContent
    /// (the scene's LoadContent-only asset contract). <paramref name="white"/>
    /// is the scene's shared 1×1 white pixel for panel/rect fills.
    /// </summary>
    public void LoadContent(GraphicsDevice graphicsDevice, Texture2D white, HeroCardArtSet cardArt)
    {
        _white = white;
        _cardArt = cardArt;
        _arrowTexture = CreateArrowTexture(graphicsDevice);
        _dotTexture = CreateDotTexture(graphicsDevice);
        _compassTexture = CreateCompassTexture(graphicsDevice);
    }

    // ---- Panel chrome (shared by the chart, expanded modal and compass) ----

    /// <summary>
    /// The lightweight gothic panel chrome: a soft drop shadow + translucent
    /// dark fill (the raycast background shows slightly through / around it,
    /// the M13 "floating UI over the 3D navigation background" layout), 2 px
    /// bronze outer border, inset 1 px gold inner border, and 4 small gold
    /// corner ticks.
    /// </summary>
    public static void DrawPanelChrome(SpriteBatch batch, Texture2D white, Rectangle panel) =>
        GothicUi.DrawPanelChrome(batch, white, panel);

    /// <summary>Draws a rectangular border of <paramref name="thickness"/> px inside <paramref name="rect"/>.</summary>
    public static void DrawBorder(SpriteBatch batch, Texture2D white, Rectangle rect, int thickness, Color color) =>
        GothicUi.DrawBorder(batch, white, rect, thickness, color);

    /// <summary>Draws a small header-chip (button-look) with its label centered inside.</summary>
    public static Rectangle DrawChip(
        SpriteBatch batch, SpriteFont font, Texture2D white, string label, int rightX, int y, float scale = 1f) =>
        GothicUi.DrawChip(batch, font, white, label, rightX, y, scale);

    /// <summary>
    /// Draws a panel header (gold title left, optional chip right) + separator
    /// rule. If title + chip do not fit at full size, BOTH shrink together
    /// (minimum 0.65×) so the prototype's one-line header survives the narrow
    /// 1024×600 sidebar; a still-too-wide chip wraps onto a second line.
    /// </summary>
    private static int DrawHeader(
        SpriteBatch batch,
        SpriteFont font,
        Texture2D white,
        Rectangle panel,
        int padding,
        string title,
        string? chipLabel,
        float lineHeight)
    {
        int textY = panel.Y + padding - 2;
        int available = panel.Width - 2 * padding;
        float titleScale = 1f;
        float chipScale = 1f;
        bool chipBelow = false;

        if (chipLabel is not null)
        {
            float titleW = font.MeasureString(title).X;
            float chipW = font.MeasureString(chipLabel).X * chipScale + 12f;
            float needed = titleW + chipW + 14f;
            if (needed > available)
            {
                float fitted = available / needed;
                if (fitted >= 0.65f)
                {
                    titleScale = fitted;
                    chipScale = fitted;
                }
                else
                {
                    titleScale = 1f;
                    chipScale = 1f;
                    chipBelow = true;
                }
            }
        }

        batch.DrawString(
            font, title, new Vector2(panel.X + padding, textY),
            GoldBright, 0f, Vector2.Zero, titleScale, SpriteEffects.None, 0f);

        float bottom = textY + font.LineSpacing * titleScale;
        if (chipLabel is not null)
        {
            if (chipBelow)
            {
                DrawChip(batch, font, white, chipLabel, panel.Right - padding, (int)bottom, chipScale);
                bottom += font.LineSpacing * chipScale + 2f;
            }
            else
            {
                DrawChip(batch, font, white, chipLabel, panel.Right - padding, textY, chipScale);
                bottom = MathF.Max(bottom, textY + font.LineSpacing * chipScale + 2f);
            }
        }

        int ruleY = (int)MathF.Ceiling(bottom) + 1;
        batch.Draw(
            white,
            new Rectangle(panel.X + padding, ruleY, available, 1),
            PanelHeaderRule * 0.45f);
        return ruleY + 1;
    }

    /// <summary>
    /// The right-sidebar Labyrinth Chart panel (sidebar bounds from
    /// DiveScene): gothic chrome, "Labyrinth Chart" header + "Expand (M)"
    /// chip, square map box with the explored-cell chart + entity dots +
    /// directional player arrow, and a compact 2×2 legend/floor readout.
    /// </summary>
    public void DrawChartPanel(
        SpriteBatch batch,
        SpriteFont font,
        DungeonRunner runner,
        Rectangle panel,
        float lineHeight,
        float cameraAngle)
    {
        GothicUi.DrawCardPanelChrome(batch, _white, _cardArt, panel, 16);

        // Small square minimap box centered in the text-free panel.
        int boxSize = MiniMapSize;
        int boxX = panel.X + (panel.Width - boxSize) / 2;
        int boxY = panel.Y + (panel.Height - boxSize) / 2;
        Rectangle box = new(boxX, boxY, boxSize, boxSize);
        batch.Draw(_white, box, ChartBackground);
        DrawBorder(batch, _white, box, 1, MapBoxBorder * 0.42f);

        Rectangle mapRect = new(box.X + 4, box.Y + 4, box.Width - 8, box.Height - 8);
        DrawMap(batch, font, runner, mapRect, cameraAngle, expanded: false);
    }

    /// <summary>
    /// The expanded 512×512 "Full Labyrinth Cartography" modal overlay
    /// (M / Esc toggles in DiveScene): dims the whole window, centers a
    /// gothic panel with header + Close (M) chip, and draws the same chart at
    /// full 512×512.
    /// </summary>
    public void DrawExpandedMap(
        SpriteBatch batch, SpriteFont font, DungeonRunner runner, Rectangle window, float lineHeight, float cameraAngle)
    {
        // Dim the world behind the modal (premultiplied dark overlay).
        batch.Draw(_white, window, new Color(5, 7, 11) * 0.84f);

        const int mapSize = 512;
        const int padding = 16;
        int headerH = (int)lineHeight + 4;
        int panelW = mapSize + 2 * padding;
        int panelH = headerH + 8 + mapSize + padding;
        panelW = Math.Min(panelW, window.Width - 16);
        panelH = Math.Min(panelH, window.Height - 8);
        int panelX = window.X + (window.Width - panelW) / 2;
        int panelY = window.Y + (window.Height - panelH) / 2;
        Rectangle panel = new(panelX, panelY, panelW, panelH);

        GothicUi.DrawCardPanelChrome(batch, _white, _cardArt, panel, 26);
        string title = Loc.Format("DiveChart_ExpandedTitle", runner.FloorIndex + 1);
        int contentTop = DrawHeader(batch, font, _white, panel, padding, title, CloseLabel, lineHeight);

        int size = Math.Min(mapSize, Math.Min(panel.Width - 2 * padding, panel.Bottom - contentTop - padding));
        size = Math.Max(64, size);
        int mapX = panel.X + (panel.Width - size) / 2;
        int mapY = contentTop + 8;
        Rectangle mapBox = new(mapX, mapY, size, size);
        batch.Draw(_white, mapBox, ChartBackground);
        DrawBorder(batch, _white, mapBox, 1, MapBoxBorder * 0.5f);
        Rectangle mapRect = new(mapBox.X + 2, mapBox.Y + 2, mapBox.Width - 4, mapBox.Height - 4);
        DrawMap(batch, font, runner, mapRect, cameraAngle, expanded: true);
    }

    /// <summary>
    /// The rotating compass overlay pinned to the top-center of the 3D
    /// viewport: gothic pill with the brass rose texture (rotated against
    /// the smoothly interpolated camera angle), floor label, and N/E/S/W
    /// letters with the logical facing highlighted (prototype
    /// `.compass-overlay`).
    /// </summary>
    public void DrawCompass(
        SpriteBatch batch,
        SpriteFont font,
        DungeonRunner runner,
        Rectangle anchor,
        int topY,
        float cameraAngle,
        float lineHeight)
    {
        int pillHeight = Math.Max(42, (int)lineHeight + 12);
        const int roseSize = 38;
        string[] dirs =
        [
            Loc.Get("DiveChart_CompassNorth"),
            Loc.Get("DiveChart_CompassEast"),
            Loc.Get("DiveChart_CompassSouth"),
            Loc.Get("DiveChart_CompassWest"),
        ];
        float dirsWidth = 4 * font.MeasureString(dirs[0]).X + 3 * 8;
        int pillWidth = 8 + roseSize + 8 + (int)MathF.Ceiling(dirsWidth) + 8;
        Rectangle pill = new(
            anchor.X + (anchor.Width - pillWidth) / 2,
            topY,
            pillWidth,
            pillHeight);

        // Floating drop shadow + translucent pill so the 3D scene reads behind it.
        batch.Draw(
            _white,
            new Rectangle(pill.X + 4, pill.Y + 4, pill.Width, pill.Height),
            Color.Black * 0.42f);
        batch.Draw(_white, pill, CompassPillFill * 0.86f);
        GothicUi.DrawCardBorder(batch, _white, _cardArt, pill, 10);

        // Brass rose — rotation maps camera angle so North points north
        // (facing N → 0°, E → −90°, S → 180°, W → 90° in screen space).
        Vector2 roseCenter = new(pill.X + 8 + roseSize / 2f, pill.Y + pillHeight / 2f);
        float rotation = -(cameraAngle + MathF.PI / 2f);
        batch.Draw(
            _compassTexture,
            roseCenter,
            null,
            Color.White,
            rotation,
            new Vector2(CompassTextureSize / 2f, CompassTextureSize / 2f),
            roseSize / (float)CompassTextureSize,
            SpriteEffects.None,
            0f);

        float textX = pill.X + 8 + roseSize + 8;
        float dirsY = pill.Y + ((pillHeight - font.LineSpacing) / 2f);
        float letterX = textX;
        float letterStep = font.MeasureString(dirs[0]).X + 8;
        for (int i = 0; i < dirs.Length; i++)
        {
            bool active = (int)runner.Facing == i;
            batch.DrawString(
                font,
                dirs[i],
                new Vector2(letterX, dirsY),
                active ? GoldBright : MutedText);
            letterX += letterStep;
        }
    }

    // ---- The chart map itself ----

    private void DrawMap(
        SpriteBatch batch,
        SpriteFont font,
        DungeonRunner runner,
        Rectangle mapRect,
        float cameraAngle,
        bool expanded)
    {
        Grid grid = runner.CurrentGrid;
        int floor = runner.FloorIndex;
        DungeonState state = runner.State;

        // Minimap = local window (9x9 cells) around the player; expanded map =
        // the whole floor.
        int viewCols;
        int viewRows;
        int originX;
        int originY;
        if (expanded)
        {
            viewCols = grid.Width;
            viewRows = grid.Height;
            originX = 0;
            originY = 0;
        }
        else
        {
            viewCols = Math.Min(MiniMapCells, grid.Width);
            viewRows = Math.Min(MiniMapCells, grid.Height);
            originX = Math.Clamp(runner.Position.X - (viewCols / 2), 0, Math.Max(0, grid.Width - viewCols));
            originY = Math.Clamp(runner.Position.Y - (viewRows / 2), 0, Math.Max(0, grid.Height - viewRows));
        }

        float cellW = mapRect.Width / (float)viewCols;
        float cellH = mapRect.Height / (float)viewRows;
        bool[,] explored = BuildExploredMask(runner, grid, floor);

        // Subtle slate/parchment grid on the background first.
        Color gridLine = ChartGridLine * (expanded ? 0.10f : 0.10f);
        for (int i = 0; i <= viewCols; i++)
        {
            int x = mapRect.X + (int)MathF.Round(i * cellW);
            batch.Draw(_white, new Rectangle(x, mapRect.Y, 1, mapRect.Height), gridLine);
        }

        for (int i = 0; i <= viewRows; i++)
        {
            int y = mapRect.Y + (int)MathF.Round(i * cellH);
            batch.Draw(_white, new Rectangle(mapRect.X, y, mapRect.Width, 1), gridLine);
        }

        // Explored cells only (unexplored stays the dark chart background).
        for (int y = originY; y < originY + viewRows; y++)
        {
            for (int x = originX; x < originX + viewCols; x++)
            {
                if (!explored[x, y])
                {
                    continue;
                }

                Rectangle cell = CellRect(mapRect, x - originX, y - originY, cellW, cellH);
                string key = DungeonCells.CellKey(floor, x, y);
                TileCode tile = grid.Get(x, y);
                TileCode rendered = RenderedTile(tile, key, state);
                bool openedChest = tile == TileCode.Chest && state.OpenedChests.Contains(key);

                switch (rendered)
                {
                    case TileCode.Wall:
                        DrawWallCell(batch, cell);
                        break;

                    case TileCode.Door:
                        batch.Draw(_white, cell, DoorFill);
                        FillInset(batch, cell, 0.28f, Gold);
                        break;

                    case TileCode.LockedDoor:
                        batch.Draw(_white, cell, LockedFill);
                        FillInset(batch, cell, 0.34f, new Color(170, 70, 70));
                        break;

                    case TileCode.Entrance:
                        // Entrances are wall-layer geometry: wall styling with
                        // a green doorway inset so the way out stays readable.
                        DrawWallCell(batch, cell);
                        FillInset(batch, cell, 0.30f, EntranceDot * 0.9f);
                        break;

                    case TileCode.StairsUp:
                    case TileCode.StairsDown:
                        // Stairs are floor tiles with a teal stair accent.
                        batch.Draw(_white, cell, StairsFill);
                        FillInset(batch, cell, 0.22f, StairsAccent * 0.85f);
                        FillInset(batch, cell, 0.48f, StairsFill);
                        break;

                    case TileCode.Water:
                        batch.Draw(_white, cell, WaterFill);
                        FillInset(batch, cell, 0.24f, WaterAccent * 0.55f);
                        FillInset(batch, cell, 0.50f, WaterFill);
                        break;

                    case TileCode.Sewage:
                        batch.Draw(_white, cell, SewageFill);
                        FillInset(batch, cell, 0.24f, SewageAccent * 0.55f);
                        FillInset(batch, cell, 0.50f, SewageFill);
                        break;

                    case TileCode.Pit:
                        batch.Draw(_white, cell, PitFill);
                        FillInset(batch, cell, 0.20f, PitAccent * 0.85f);
                        FillInset(batch, cell, 0.44f, PitFill);
                        break;

                    case TileCode.Lava:
                        batch.Draw(_white, cell, LavaFill);
                        FillInset(batch, cell, 0.24f, LavaAccent * 0.72f);
                        FillInset(batch, cell, 0.50f, LavaFill);
                        break;

                    case TileCode.Mire:
                        batch.Draw(_white, cell, MireFill);
                        FillInset(batch, cell, 0.24f, MireAccent * 0.65f);
                        FillInset(batch, cell, 0.50f, MireFill);
                        break;

                    case TileCode.Void:
                        batch.Draw(_white, cell, VoidFill);
                        FillInset(batch, cell, 0.22f, VoidAccent * 0.80f);
                        FillInset(batch, cell, 0.46f, VoidFill);
                        break;

                    case TileCode.Teleport:
                        batch.Draw(_white, cell, TeleportFill);
                        FillInset(batch, cell, 0.30f, TeleportAccent * 0.9f);
                        break;

                    case TileCode.PointOfInterest when !state.ClearedCells.Contains(key):
                        batch.Draw(_white, cell, PoiFill);
                        FillInset(batch, cell, 0.32f, PoiDot * 0.9f);
                        break;

                    case TileCode.Chest when openedChest:
                    case TileCode.MonsterSpawn when state.ClearedCells.Contains(key):
                    case TileCode.QuestTrigger when state.ClearedCells.Contains(key):
                    case TileCode.PointOfInterest when state.ClearedCells.Contains(key):
                    case TileCode.Exit:
                    case TileCode.Decor:
                    case TileCode.Floor:
                    default:
                        batch.Draw(_white, cell, FloorFill);
                        break;
                }
            }
        }

        // Entity dots (visible only on explored cells in the local view).
        for (int y = originY; y < originY + viewRows; y++)
        {
            for (int x = originX; x < originX + viewCols; x++)
            {
                if (!explored[x, y])
                {
                    continue;
                }

                string key = DungeonCells.CellKey(floor, x, y);
                TileCode tile = RenderedTile(grid.Get(x, y), key, state);
                Color? dot = tile switch
                {
                    TileCode.MonsterSpawn or TileCode.QuestTrigger
                        when !state.ClearedCells.Contains(key) => MonsterDot,
                    TileCode.PointOfInterest when !state.ClearedCells.Contains(key) => PoiDot,
                    TileCode.Chest => state.OpenedChests.Contains(key) ? OpenedChestDot : ChestDot,
                    TileCode.Exit => ExitDot,
                    TileCode.Decor => DecorDot,
                    _ => null,
                };
                if (dot is Color color)
                {
                    float size = Math.Max(2f, Math.Min(cellW, cellH) * (tile == TileCode.Decor ? 0.34f : 0.62f));
                    Rectangle cell = CellRect(mapRect, x - originX, y - originY, cellW, cellH);
                    DrawDot(batch, cell, size, color);
                }
            }
        }

        // Player directional arrow — smooth camera angle, gold with outline.
        (int px, int py) = runner.Position;
        if (grid.InBounds(px, py))
        {
            int relX = Math.Clamp(px - originX, 0, viewCols - 1);
            int relY = Math.Clamp(py - originY, 0, viewRows - 1);
            Rectangle cell = CellRect(mapRect, relX, relY, cellW, cellH);
            float arrowSize = Math.Max(7f, Math.Min(cellW, cellH) * 1.12f);
            Vector2 center = new(cell.X + cell.Width / 2f, cell.Y + cell.Height / 2f);
            float rotation = cameraAngle + MathF.PI / 2f;
            batch.Draw(
                _arrowTexture,
                center,
                null,
                Color.White,
                rotation,
                new Vector2(ArrowTextureSize / 2f, ArrowTextureSize / 2f),
                arrowSize / ArrowTextureSize,
                SpriteEffects.None,
                0f);
        }
    }

    private static Rectangle CellRect(Rectangle mapRect, int x, int y, float cellW, float cellH) =>
        new(
            mapRect.X + (int)MathF.Floor(x * cellW),
            mapRect.Y + (int)MathF.Floor(y * cellH),
            Math.Max(1, (int)MathF.Ceiling(cellW)),
            Math.Max(1, (int)MathF.Ceiling(cellH)));

    private void DrawWallCell(SpriteBatch batch, Rectangle cell)
    {
        batch.Draw(_white, cell, WallFill);
        if (cell.Width >= 4 && cell.Height >= 4)
        {
            DrawBorder(batch, _white, cell, 1, WallBorder * 0.28f);
        }
    }

    private void FillInset(SpriteBatch batch, Rectangle cell, float fraction, Color color)
    {
        int insetX = (int)MathF.Round(cell.Width * fraction);
        int insetY = (int)MathF.Round(cell.Height * fraction);
        int w = cell.Width - 2 * insetX;
        int h = cell.Height - 2 * insetY;
        if (w < 1 || h < 1)
        {
            return;
        }

        batch.Draw(_white, new Rectangle(cell.X + insetX, cell.Y + insetY, w, h), color);
    }

    /// <summary>
    /// The scene-derived explore reveal mask (D-M13-1): a cell is explored
    /// when it is inside the 3×3 neighbourhood of any <c>State.Visited</c>
    /// cell on the current floor. Deterministic, no Core change, no save
    /// mutation.
    /// </summary>
    private static bool[,] BuildExploredMask(DungeonRunner runner, Grid grid, int floor)
    {
        bool[,] explored = new bool[grid.Width, grid.Height];
        foreach (string key in runner.State.Visited)
        {
            if (!DungeonCells.TryParseCellKey(key, out int keyFloor, out int keyX, out int keyY)
                || keyFloor != floor)
            {
                continue;
            }

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = keyX + dx;
                    int ny = keyY + dy;
                    if (grid.InBounds(nx, ny))
                    {
                        explored[nx, ny] = true;
                    }
                }
            }
        }

        return explored;
    }

    private static int CountExploredCells(DungeonRunner runner)
    {
        Grid grid = runner.CurrentGrid;
        bool[,] explored = BuildExploredMask(runner, runner.CurrentGrid, runner.FloorIndex);
        int count = 0;
        for (int x = 0; x < grid.Width; x++)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                if (explored[x, y])
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static TileCode RenderedTile(TileCode tile, string cellKey, DungeonState state) => tile switch
    {
        TileCode.LockedDoor when state.UnlockedDoors.Contains(cellKey) => TileCode.Door,
        TileCode.MonsterSpawn or TileCode.QuestTrigger or TileCode.PointOfInterest
            when state.ClearedCells.Contains(cellKey) => TileCode.Floor,
        _ => tile,
    };

    private void DrawDot(SpriteBatch batch, Rectangle cell, float size, Color color)
    {
        float centerX = cell.X + cell.Width / 2f;
        float centerY = cell.Y + cell.Height / 2f;
        batch.Draw(
            _dotTexture,
            new Vector2(centerX, centerY),
            null,
            color,
            0f,
            new Vector2(DotTextureSize / 2f, DotTextureSize / 2f),
            size / DotTextureSize,
            SpriteEffects.None,
            0f);
    }

    private void DrawLegendDot(SpriteBatch batch, SpriteFont font, float x, float y, Color color, string label, float scale)
    {
        float textH = font.LineSpacing * scale;
        float cy = y + textH / 2f;
        Rectangle icon = new((int)x + 2, (int)cy - 3, 6, 6);
        batch.Draw(_white, icon, color);
        batch.DrawString(font, label, new Vector2(x + 12, y), MutedText, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    private void DrawLegendArrow(SpriteBatch batch, SpriteFont font, float x, float y, string label, float scale)
    {
        float textH = font.LineSpacing * scale;
        float cy = y + textH / 2f;
        batch.Draw(
            _arrowTexture,
            new Vector2(x + 5, cy),
            null,
            Color.White,
            0f,
            new Vector2(ArrowTextureSize / 2f, ArrowTextureSize / 2f),
            11f / ArrowTextureSize,
            SpriteEffects.None,
            0f);
        batch.DrawString(font, label, new Vector2(x + 12, y), MutedText, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    // ---- Generated textures (LoadContent only) ----

    private static Texture2D CreateArrowTexture(GraphicsDevice graphicsDevice)
    {
        Color[] pixels = new Color[ArrowTextureSize * ArrowTextureSize];
        Color fill = GoldBright;
        Color outline = new(10, 12, 16);
        for (int y = 0; y < ArrowTextureSize; y++)
        {
            for (int x = 0; x < ArrowTextureSize; x++)
            {
                // Concave arrowhead pointing up: tip (16,2), wings (29,28)
                // and (3,28), rear notch (16,21).
                bool inside = false;
                bool nearEdge = false;
                if (PointInTriangle(x, y, 16, 2, 29, 28, 16, 21)
                    || PointInTriangle(x, y, 16, 2, 3, 28, 16, 21))
                {
                    inside = true;
                }

                if (inside)
                {
                    // Outline: inside but a neighbour is outside.
                    nearEdge =
                        !PointInTriangle(x - 1, y, 16, 2, 29, 28, 16, 21)
                            && !PointInTriangle(x - 1, y, 16, 2, 3, 28, 16, 21)
                        || !PointInTriangle(x + 1, y, 16, 2, 29, 28, 16, 21)
                            && !PointInTriangle(x + 1, y, 16, 2, 3, 28, 16, 21)
                        || !PointInTriangle(x, y - 1, 16, 2, 29, 28, 16, 21)
                            && !PointInTriangle(x, y - 1, 16, 2, 3, 28, 16, 21)
                        || !PointInTriangle(x, y + 1, 16, 2, 29, 28, 16, 21)
                            && !PointInTriangle(x, y + 1, 16, 2, 3, 28, 16, 21);
                }

                pixels[y * ArrowTextureSize + x] = inside
                    ? (nearEdge ? outline : fill)
                    : Color.Transparent;
            }
        }

        return NewTexture(graphicsDevice, ArrowTextureSize, ArrowTextureSize, pixels);
    }

    private static bool PointInTriangle(float px, float py, float ax, float ay, float bx, float by, float cx, float cy)
    {
        float d1 = (px - bx) * (ay - by) - (ax - bx) * (py - by);
        float d2 = (px - cx) * (by - cy) - (bx - cx) * (py - cy);
        float d3 = (px - ax) * (cy - ay) - (cx - ax) * (py - ay);
        bool hasNeg = d1 < 0 || d2 < 0 || d3 < 0;
        bool hasPos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(hasNeg && hasPos);
    }

    private static Texture2D CreateDotTexture(GraphicsDevice graphicsDevice)
    {
        Color[] pixels = new Color[DotTextureSize * DotTextureSize];
        float center = (DotTextureSize - 1) / 2f;
        float radius = DotTextureSize * 0.46f;
        for (int y = 0; y < DotTextureSize; y++)
        {
            for (int x = 0; x < DotTextureSize; x++)
            {
                float dx = x - center;
                float dy = y - center;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                float coverage = Math.Clamp(radius - dist + 0.5f, 0f, 1f);
                byte a = (byte)MathF.Round(coverage * 255f);
                // Premultiplied white dot: RGB == alpha (the tint supplies hue).
                pixels[y * DotTextureSize + x] = new Color(a, a, a, a);
            }
        }

        return NewTexture(graphicsDevice, DotTextureSize, DotTextureSize, pixels);
    }

    private static Texture2D CreateCompassTexture(GraphicsDevice graphicsDevice)
    {
        const int size = CompassTextureSize;
        Color[] pixels = new Color[size * size];
        Color ring = Gold;
        Color ringDim = GoldBright;
        Color north = new(231, 90, 90);
        Color south = new(94, 107, 124);
        Color needle = Gold;
        Color center = GoldBright;
        float c = (size - 1) / 2f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - c;
                float dy = y - c;
                float r = MathF.Sqrt(dx * dx + dy * dy);
                float angle = MathF.Atan2(dy, dx);
                Color color = Color.Transparent;

                // Outer brass ring (3 px) + inner dashed latitude ring.
                if (r >= 29.5f && r <= 32.5f)
                {
                    color = ring;
                }
                else if (r >= 23.2f && r <= 24.8f && MathF.Sin(angle * 8f) > 0.15f)
                {
                    color = ringDim * 0.55f;
                }
                else if (dy < -2f && dy > -28f && MathF.Abs(dx) <= (28f + dy) * 0.16f)
                {
                    color = north; // north needle
                }
                else if (dy > 2f && dy < 22f && MathF.Abs(dx) <= (22f - dy) * 0.13f)
                {
                    color = south; // south needle
                }
                else if (MathF.Abs(dy) <= 2f && MathF.Abs(dx) > 4f && MathF.Abs(dx) < 25f
                         && MathF.Abs(dx) * 0.14f + MathF.Abs(dy) <= 2.4f)
                {
                    color = needle; // east/west needle
                }
                else if (r <= 4.2f)
                {
                    color = center;
                }

                pixels[y * size + x] = color;
            }
        }

        return NewTexture(graphicsDevice, size, size, pixels);
    }

    private static Texture2D NewTexture(GraphicsDevice graphicsDevice, int width, int height, Color[] pixels)
    {
        Texture2D texture = new(graphicsDevice, width, height);
        texture.SetData(pixels);
        return texture;
    }
}
