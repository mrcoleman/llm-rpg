using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// POC 2 reference walk scene: travelable list via QuestOps.IsTravelable,
// then a DungeonRunner first-person walk (facing-relative W/S, A/D turns).
// All campaign files are read in the ctor, before the window opens;
// Update/Draw touch render-thread state only. Saves happen on exit and
// floor change only, union-merging fired flags into world.json.

/// <summary>Reference dungeon-walk scene: travelable list, then first-person walk.</summary>
public sealed class DungeonWalkScene
{
    private const int Margin = 16;

    private const long BlockedFlashMs = 500;

    private const int MaxToasts = 3;

    // Hysteresis: fire at StickFireThreshold, re-arm below StickRearmThreshold.
    private const float StickFireThreshold = 0.4f;
    private const float StickRearmThreshold = 0.25f;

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

    private static readonly Dictionary<char, (string Name, Color Color)> TileInfo =
        LegendOrder.ToDictionary(entry => entry.Glyph, entry => (entry.Name, entry.Color));

    private static readonly Color WallViewColor = new(51, 51, 51);
    private static readonly Color FloorViewColor = new(214, 204, 192);

    private static readonly Color CeilingBandColor = new(36, 30, 26);
    private static readonly Color FloorBandColor = new(52, 42, 36);

    private static readonly Color MinimapUnvisitedColor = new(16, 15, 14);

    // Dimmed explicitly: Color * float also scales alpha, so never derive it by scalar multiply.
    private static readonly Color OpenedChestColor = new(128, 83, 0);

    private readonly record struct TravelableDungeon(string Id, string ThemeId, int Floors, int Level);

    private readonly SaveRepository _repo;
    private readonly string _campaignId;
    private readonly string _campaignName;
    private readonly IReadOnlyList<TravelableDungeon> _travelable;
    private int _selectedIndex;

    // Walk mode only (null in list mode); DungeonRunner.Load owns the missing-state-file to Spawn fallback.
    private DungeonRunner? _runner;
    private string _dungeonId = "";

    private IReadOnlyList<TileEvent> _lastEvents = [];

    // Rolling last MaxToasts drained events, newest last; survives floor changes, cleared on ReturnToList.
    private readonly List<TileEvent> _toasts = [];
    private string _blockedFlash = "";
    private long _blockedUntilMs;
    private bool _stickArmed = true;

    private int _frameCount;
    private long _fpsWindowStartMs = Environment.TickCount64;
    private int _fps;

    private SpriteBatch _spriteBatch = null!;

    private Texture2D _whiteTexture = null!;

    private SpriteFont? _font;

    private KeyboardState _previousKeyboard = new();

    private GamePadState _previousGamePad;

    /// <summary>Set only by Escape/Back in list mode; walk mode returns to the list instead.</summary>
    public bool ExitRequested { get; private set; }

    /// <summary>Reads all campaign files here, before the window opens.</summary>
    public DungeonWalkScene(string campaignDirectory, string? dungeonOverride)
    {
        (string campaignId, string root) = ResolveCampaignLayout(campaignDirectory);
        _campaignId = campaignId;
        _repo = new SaveRepository(root);

        WorldState world = _repo.ReadWorld(_campaignId);

        try
        {
            _campaignName = _repo.ReadCampaignMeta(_campaignId).Name;
        }
        catch (Exception)
        {
            _campaignName = _campaignId;
        }

        if (!string.IsNullOrEmpty(dungeonOverride))
        {
            DungeonFile overrideDungeon = _repo.ReadDungeon(_campaignId, dungeonOverride);
            DungeonIndexEntry? indexEntry = null;
            foreach (DungeonIndexEntry entry in world.Dungeons)
            {
                if (string.Equals(entry.Id, dungeonOverride, StringComparison.Ordinal))
                {
                    indexEntry = entry;
                    break;
                }
            }

            _travelable =
            [
                indexEntry is not null
                    ? new TravelableDungeon(indexEntry.Id, indexEntry.ThemeId, indexEntry.Floors, indexEntry.Level)
                    : new TravelableDungeon(
                        overrideDungeon.Id, overrideDungeon.ThemeId, overrideDungeon.Floors.Count, overrideDungeon.Level),
            ];
            _selectedIndex = 0;
            Console.Out.WriteLine($"[explore] dungeon override: {dungeonOverride}");
        }
        else
        {
            _travelable = BuildTravelableList(world);
            if (_travelable.Count == 0)
            {
                throw new InvalidOperationException(
                    "no travelable dungeon — every accessible dungeon index entry is referenced by a "
                    + "hidden or invisible quest; pass --dungeon <id> to override.");
            }
        }

        Console.Out.WriteLine(
            $"[explore] loaded {_travelable.Count} travelable dungeon(s) from {campaignDirectory} (campaign \"{_campaignName}\")");
    }

    /// <summary>Creates the batch/white texture; font load failure degrades to '?' glyphs instead of killing Draw.</summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _spriteBatch = new SpriteBatch(graphicsDevice);

        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        try
        {
            _font = content.Load<SpriteFont>("Fonts/Dialogue");
            _font.DefaultCharacter ??= '?';
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[explore] font unavailable: {ex.Message}");
        }
    }

    /// <summary>Edge-detected navigation: list selection, or facing-relative walk in walk mode.</summary>
    public void Update(KeyboardState keyboard)
    {
        GamePadState gamePad = GamePad.GetState(PlayerIndex.One);
        GamePadState previousGamePad = _previousGamePad;

        bool escapePressed = JustPressed(keyboard, Keys.Escape)
            || (gamePad.Buttons.Back == ButtonState.Pressed
                && previousGamePad.Buttons.Back == ButtonState.Released);

        DungeonRunner? runner = _runner;
        if (runner is not null)
        {
            UpdateWalkMode(keyboard, gamePad, previousGamePad, runner);
            if (escapePressed)
            {
                ReturnToList();
            }
        }
        else
        {
            UpdateListMode(keyboard);
            if (escapePressed)
            {
                ExitRequested = true;
            }
        }

        _previousKeyboard = keyboard;
        _previousGamePad = gamePad;
    }

    private void UpdateListMode(KeyboardState keyboard)
    {
        if (JustPressed(keyboard, Keys.Up) && _selectedIndex > 0)
        {
            _selectedIndex--;
        }
        else if (JustPressed(keyboard, Keys.Down) && _selectedIndex < _travelable.Count - 1)
        {
            _selectedIndex++;
        }

        if (JustPressed(keyboard, Keys.Enter))
        {
            StartWalk(_travelable[_selectedIndex].Id);
        }
    }

    private void UpdateWalkMode(
        KeyboardState keyboard, GamePadState gamePad, GamePadState previousGamePad, DungeonRunner runner)
    {
        WalkAction? action = KeyboardAction(keyboard);
        if (action is null)
        {
            action = GamePadAction(gamePad, previousGamePad);
        }

        if (action is WalkAction move)
        {
            if (move is WalkAction.TurnLeft or WalkAction.TurnRight)
            {
                if (move == WalkAction.TurnLeft)
                {
                    runner.TurnLeft();
                }
                else
                {
                    runner.TurnRight();
                }
            }
            else
            {
                StepResult result = move == WalkAction.Forward
                    ? runner.Move(runner.Facing)
                    : runner.MoveBackward();

                DrainToasts(runner);
                FlashIfBlocked(result);
            }
        }

        if (JustPressed(keyboard, Keys.K))
        {
            runner.TryUnlockDoor(runner.Facing);
            DrainToasts(runner);
        }

        if (JustPressed(keyboard, Keys.V))
        {
            runner.SimulateVictory();
            DrainToasts(runner);
        }
    }

    private void ReturnToList()
    {
        DungeonRunner? runner = _runner;
        if (runner is not null)
        {
            SaveDungeonState(runner);
        }

        _runner = null;
        _lastEvents = [];
        _blockedFlash = "";
        _blockedUntilMs = 0;
        _toasts.Clear();
        _stickArmed = true;
    }

    private void DrainToasts(DungeonRunner runner)
    {
        IReadOnlyList<TileEvent> drained = runner.DrainEvents();
        _lastEvents = drained;

        bool floorChanged = false;
        foreach (TileEvent tileEvent in drained)
        {
            _toasts.Add(tileEvent);
            if (tileEvent.Kind is TileEventKind.FloorChanged or TileEventKind.Teleported)
            {
                floorChanged = true;
            }
        }

        while (_toasts.Count > MaxToasts)
        {
            _toasts.RemoveAt(0);
        }

        if (floorChanged)
        {
            SaveDungeonState(runner);
        }
    }

    // Union-merge (not overwrite) the runner's fired flags into world.json.
    private void SaveDungeonState(DungeonRunner runner)
    {
        runner.Save(_repo, _campaignId);

        WorldState finalWorld = _repo.ReadWorld(_campaignId);
        var mergedFlags = new List<string>(finalWorld.Flags);
        foreach (string flag in runner.State.Flags)
        {
            if (!mergedFlags.Contains(flag, StringComparer.Ordinal))
            {
                mergedFlags.Add(flag);
            }
        }

        _repo.WriteWorld(_campaignId, finalWorld with { Flags = mergedFlags });
    }

    private enum WalkAction
    {
        Forward,
        Backward,
        TurnLeft,
        TurnRight,
    }

    private WalkAction? KeyboardAction(KeyboardState keyboard)
    {
        if (JustPressed(keyboard, Keys.Up) || JustPressed(keyboard, Keys.W))
        {
            return WalkAction.Forward;
        }

        if (JustPressed(keyboard, Keys.Down) || JustPressed(keyboard, Keys.S))
        {
            return WalkAction.Backward;
        }

        if (JustPressed(keyboard, Keys.Left) || JustPressed(keyboard, Keys.A))
        {
            return WalkAction.TurnLeft;
        }

        if (JustPressed(keyboard, Keys.Right) || JustPressed(keyboard, Keys.D))
        {
            return WalkAction.TurnRight;
        }

        return null;
    }

    private WalkAction? GamePadAction(GamePadState gamePad, GamePadState previous)
    {
        if (gamePad.DPad.Up == ButtonState.Pressed && previous.DPad.Up == ButtonState.Released)
        {
            return WalkAction.Forward;
        }

        if (gamePad.DPad.Down == ButtonState.Pressed && previous.DPad.Down == ButtonState.Released)
        {
            return WalkAction.Backward;
        }

        if (gamePad.DPad.Left == ButtonState.Pressed && previous.DPad.Left == ButtonState.Released)
        {
            return WalkAction.TurnLeft;
        }

        if (gamePad.DPad.Right == ButtonState.Pressed && previous.DPad.Right == ButtonState.Released)
        {
            return WalkAction.TurnRight;
        }

        float stickX = gamePad.ThumbSticks.Left.X;
        float stickY = gamePad.ThumbSticks.Left.Y;
        float dominant = Math.Max(Math.Abs(stickX), Math.Abs(stickY));

        if (!_stickArmed)
        {
            if (dominant < StickRearmThreshold)
            {
                _stickArmed = true;
            }

            return null;
        }

        if (dominant >= StickFireThreshold)
        {
            _stickArmed = false;
            return Math.Abs(stickX) >= Math.Abs(stickY)
                ? (stickX > 0 ? WalkAction.TurnRight : WalkAction.TurnLeft)
                : (stickY > 0 ? WalkAction.Forward : WalkAction.Backward);
        }

        return null;
    }

    private void FlashIfBlocked(StepResult result)
    {
        if (result == StepResult.BlockedWall)
        {
            _blockedFlash = "blocked — wall";
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
        else if (result == StepResult.BlockedImpassable)
        {
            _blockedFlash = "blocked — impassable floor";
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
        else if (result == StepResult.BlockedLockedDoor)
        {
            _blockedFlash = "blocked — locked door";
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
    }

    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(new Color(24, 22, 20));

        SpriteFont? font = _font;
        if (font is null)
        {
            return;
        }

        Viewport viewport = graphicsDevice.Viewport;
        float lineHeight = font.LineSpacing + 2;

        _spriteBatch.Begin();

        if (_runner is null)
        {
            DrawListMode(font, viewport, lineHeight);
        }
        else
        {
            DrawWalkMode(font, _runner, viewport, lineHeight);
        }

        _spriteBatch.End();
    }

    private static (string CampaignId, string Root) ResolveCampaignLayout(string campaignDirectory)
    {
        string fullPath = Path.GetFullPath(campaignDirectory);
        string campaignId = Path.GetFileName(fullPath);
        string? parent = Path.GetDirectoryName(fullPath);
        string? root = parent is null ? null : Path.GetDirectoryName(parent);

        if (parent is null || root is null
            || !string.Equals(Path.GetFileName(parent), "campaigns", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"expected a <root>/campaigns/<campaign_id> campaign directory, got: {campaignDirectory}");
        }

        return (campaignId, root);
    }

    private static IReadOnlyList<TravelableDungeon> BuildTravelableList(WorldState world)
    {
        var travelable = new List<TravelableDungeon>();
        foreach (DungeonIndexEntry entry in world.Dungeons)
        {
            if (QuestOps.IsTravelable(world, entry.Id))
            {
                travelable.Add(new TravelableDungeon(entry.Id, entry.ThemeId, entry.Floors, entry.Level));
            }
        }

        return travelable;
    }

    private void StartWalk(string dungeonId)
    {
        _dungeonId = dungeonId;
        _runner = DungeonRunner.Load(_repo, _campaignId, _dungeonId);
    }

    private void DrawListMode(SpriteFont font, Viewport viewport, float lineHeight)
    {
        _spriteBatch.DrawString(
            font, $"{_campaignName} — travelable dungeons", new Vector2(Margin, Margin), Color.GhostWhite);

        float y = Margin + lineHeight;
        for (int i = 0; i < _travelable.Count; i++)
        {
            TravelableDungeon dungeon = _travelable[i];
            bool selected = i == _selectedIndex;
            string marker = selected ? "> " : "  ";
            string row = $"{marker}{dungeon.Id} — {dungeon.ThemeId}, {dungeon.Floors} floors, level {dungeon.Level}";
            _spriteBatch.DrawString(
                font, row, new Vector2(Margin, y), selected ? Color.Gold : Color.LightGray);
            y += lineHeight;
        }

        _spriteBatch.DrawString(
            font,
            "Up/Down: select · Enter: enter · Esc: quit",
            new Vector2(Margin, viewport.Height - Margin - font.LineSpacing),
            Color.Gray);
    }

    private void DrawWalkMode(SpriteFont font, DungeonRunner runner, Viewport viewport, float lineHeight)
    {
        long now = Environment.TickCount64;
        long elapsed = now - _fpsWindowStartMs;
        if (elapsed >= 1000)
        {
            _fps = (int)(_frameCount * 1000L / elapsed);
            _frameCount = 0;
            _fpsWindowStartMs = now;
        }

        _frameCount++;

        string hud =
            $"floor {runner.FloorIndex}/{runner.Dungeon.Floors.Count} · {runner.Dungeon.Name} ({runner.Dungeon.ThemeId})"
            + $" · ({runner.Position.X},{runner.Position.Y})"
            + $" · facing {FacingLetter(runner.Facing)} · steps {runner.State.StepsTaken}"
            + $" · flags {runner.State.Flags.Count} · chests {runner.State.OpenedChests.Count}"
            + $" · fps {_fps}";

        if (font.MeasureString(hud).X > viewport.Width - 2 * Margin)
        {
            hud =
                $"floor {runner.FloorIndex}/{runner.Dungeon.Floors.Count}"
                + $" · ({runner.Position.X},{runner.Position.Y})"
                + $" · facing {FacingLetter(runner.Facing)} · steps {runner.State.StepsTaken}"
                + $" · flags {runner.State.Flags.Count} · chests {runner.State.OpenedChests.Count}"
                + $" · fps {_fps}";
        }

        _spriteBatch.DrawString(font, hud, new Vector2(Margin, Margin), Color.GhostWhite);

        int viewWidth = viewport.Width * 3 / 4;
        int viewTop = Margin + (int)lineHeight + 8;
        int hintTop = viewport.Height - Margin - (int)font.LineSpacing;
        int flashY = hintTop - (int)lineHeight - 4;
        Rectangle view = new(0, viewTop, viewWidth, flashY - 8 - viewTop);

        DrawFirstPersonView(font, runner, view);

        int toastTop = view.Bottom - _toasts.Count * (int)lineHeight;
        for (int i = 0; i < _toasts.Count; i++)
        {
            TileEvent toast = _toasts[i];
            _spriteBatch.DrawString(
                font,
                $"{toast.Kind} — {toast.Detail}",
                new Vector2(view.X + 8f, toastTop + i * lineHeight),
                ToastColor(toast.Kind));
        }

        Rectangle panel = new(
            viewWidth + Margin, viewTop,
            viewport.Width - viewWidth - 2 * Margin,
            flashY - 4 - viewTop);
        DrawMinimapPanel(font, runner, panel, lineHeight);

        if (Environment.TickCount64 < _blockedUntilMs)
        {
            DrawStatusLine(font, _blockedFlash, Color.OrangeRed, viewWidth, flashY);
        }
        else if (StandingOnUnclearedMonster(runner))
        {
            string prompt =
                $"Monster here — combat TBD (party: {ResolveMonsterPartyId(runner)}) — press V to simulate victory";
            DrawStatusLine(font, prompt, Color.Red, viewWidth, flashY);
        }
        else if (FacingLockedDoor(runner))
        {
            DrawStatusLine(
                font, "Locked — press K to simulate handing over the key", Color.DarkGoldenrod, viewWidth, flashY);
        }

        _spriteBatch.DrawString(
            font,
            "W/S: forward/back · A/D: turn · K: unlock · V: simulate · Esc: back",
            new Vector2(Margin, viewport.Height - Margin - font.LineSpacing),
            Color.Gray);
    }

    private void DrawStatusLine(SpriteFont font, string text, Color color, int viewWidth, float y)
    {
        float x = (viewWidth - font.MeasureString(text).X) / 2f;
        _spriteBatch.DrawString(font, text, new Vector2(x, y), color);
    }

    private void DrawFirstPersonView(SpriteFont font, DungeonRunner runner, Rectangle view)
    {
        Grid grid = runner.CurrentGrid;
        (int X, int Y) position = runner.Position;
        Direction facing = runner.Facing;
        DungeonState state = runner.State;
        int floor = runner.FloorIndex;

        (TileCode? Tile, (int X, int Y) Cell) front = CellTile(grid, position, facing);
        (Direction Left, Direction Right) sides = SideDirections(facing);
        (TileCode? Tile, (int X, int Y) Cell) left = CellTile(grid, position, sides.Left);
        (TileCode? Tile, (int X, int Y) Cell) right = CellTile(grid, position, sides.Right);

        string frontKey = DungeonCells.CellKey(floor, front.Cell.X, front.Cell.Y);
        string leftKey = DungeonCells.CellKey(floor, left.Cell.X, left.Cell.Y);
        string rightKey = DungeonCells.CellKey(floor, right.Cell.X, right.Cell.Y);

        int bandHeight = view.Height * 16 / 100;
        int sideWidth = view.Width * 16 / 100;
        int midTop = view.Y + bandHeight;
        int midHeight = view.Height - 2 * bandHeight;
        int centralWidth = view.Width - 2 * sideWidth;

        _spriteBatch.Draw(_whiteTexture, new Rectangle(view.X, view.Y, view.Width, bandHeight), CeilingBandColor);
        _spriteBatch.Draw(
            _whiteTexture, new Rectangle(view.X, view.Y + view.Height - bandHeight, view.Width, bandHeight), FloorBandColor);

        _spriteBatch.Draw(
            _whiteTexture, new Rectangle(view.X, midTop, sideWidth, midHeight), ViewColor(left.Tile, leftKey, state));
        _spriteBatch.Draw(
            _whiteTexture, new Rectangle(view.Right - sideWidth, midTop, sideWidth, midHeight), ViewColor(right.Tile, rightKey, state));
        _spriteBatch.Draw(
            _whiteTexture, new Rectangle(view.X + sideWidth, midTop, centralWidth, midHeight), ViewColor(front.Tile, frontKey, state));

        _spriteBatch.DrawString(
            font,
            $"facing {FacingLetter(facing)} — {TileName(front.Tile, frontKey, state)}",
            new Vector2(view.X + 8f, view.Y + 4f),
            Color.GhostWhite);
    }

    // Fog-of-war: unvisited cells use MinimapUnvisitedColor (near-black, darker than every tile).
    private void DrawMinimapPanel(SpriteFont font, DungeonRunner runner, Rectangle panel, float lineHeight)
    {
        Grid grid = runner.CurrentGrid;
        (int X, int Y) position = runner.Position;

        int headerHeight = (int)lineHeight;
        int gap = 4;
        int cell = Math.Min(8, Math.Min(
            panel.Width / grid.Width,
            (panel.Height - 2 * headerHeight - 2 * gap) / grid.Height));
        cell = Math.Max(1, cell);

        int gridWidth = cell * grid.Width;
        int gridHeight = cell * grid.Height;

        int blockHeight = 2 * headerHeight + 2 * gap + gridHeight;
        int blockY = panel.Y + Math.Max(0, (panel.Height - blockHeight) / 2);
        int gridX = panel.X + (panel.Width - gridWidth) / 2;
        int gridTop = blockY + headerHeight + gap;

        _spriteBatch.DrawString(
            font, $"floor {runner.FloorIndex}/{runner.Dungeon.Floors.Count}",
            new Vector2(gridX, blockY), Color.GhostWhite);

        IReadOnlyList<string> visited = runner.State.Visited;
        DungeonState state = runner.State;
        int floor = runner.FloorIndex;
        for (int row = 0; row < grid.Height; row++)
        {
            int cellY = gridTop + row * cell;
            for (int col = 0; col < grid.Width; col++)
            {
                string cellKey = DungeonCells.CellKey(floor, col, row);
                bool seen = visited.Contains(cellKey);
                Color color = seen ? ViewColor(grid.Get(col, row), cellKey, state) : MinimapUnvisitedColor;
                _spriteBatch.Draw(_whiteTexture, new Rectangle(gridX + col * cell, cellY, cell, cell), color);
            }
        }

        if (grid.InBounds(position.X, position.Y))
        {
            int inset = cell / 4;
            _spriteBatch.Draw(
                _whiteTexture,
                new Rectangle(
                    gridX + position.X * cell + inset,
                    gridTop + position.Y * cell + inset,
                    cell - 2 * inset,
                    cell - 2 * inset),
                Color.White);
        }

        _spriteBatch.DrawString(
            font, "minimap: visited cells only",
            new Vector2(gridX, gridTop + gridHeight + gap), Color.Gray);
    }

    private static (Direction Left, Direction Right) SideDirections(Direction facing) => facing switch
    {
        Direction.North => (Direction.West, Direction.East),
        Direction.East => (Direction.North, Direction.South),
        Direction.South => (Direction.East, Direction.West),
        Direction.West => (Direction.South, Direction.North),
        _ => (Direction.North, Direction.East),
    };

    private static (TileCode? Tile, (int X, int Y) Cell) CellTile(Grid grid, (int X, int Y) position, Direction dir)
    {
        (int dx, int dy) = DungeonRunner.Delta(dir);
        (int X, int Y) cell = (position.X + dx, position.Y + dy);
        return (grid.InBounds(cell.X, cell.Y) ? grid.Get(cell.X, cell.Y) : null, cell);
    }

    // State-aware: unlocked doors / cleared cells render as door / floor; opened chests render dimmed.
    private static Color ViewColor(TileCode? tile, string cellKey, DungeonState state)
    {
        if (tile is not null)
        {
            if (tile == TileCode.Chest && state.OpenedChests.Contains(cellKey))
            {
                return OpenedChestColor;
            }

            tile = RenderedTile(tile.Value, cellKey, state);
        }

        return tile switch
        {
            null => WallViewColor,
            TileCode.Wall => WallViewColor,
            TileCode.Floor => FloorViewColor,
            TileCode code => TileInfo[code.ToChar()].Color,
        };
    }

    private static TileCode RenderedTile(TileCode tile, string cellKey, DungeonState state) => tile switch
    {
        TileCode.LockedDoor when state.UnlockedDoors.Contains(cellKey) => TileCode.Door,
        TileCode.MonsterSpawn or TileCode.QuestTrigger when state.ClearedCells.Contains(cellKey) => TileCode.Floor,
        _ => tile,
    };

    private static string TileName(TileCode? tile, string cellKey, DungeonState state)
    {
        if (tile is not null)
        {
            tile = RenderedTile(tile.Value, cellKey, state);
        }

        return tile is TileCode code ? TileInfo[code.ToChar()].Name : "wall";
    }

    private static Color ToastColor(TileEventKind kind) => kind switch
    {
        TileEventKind.ChestOpened => Color.Orange,
        TileEventKind.FlagSet => Color.Lime,
        TileEventKind.Teleported => Color.Magenta,
        TileEventKind.FloorChanged => Color.Cyan,
        TileEventKind.MonsterMarker or TileEventKind.SimulatedVictory or TileEventKind.RandomEncounter => Color.Red,
        TileEventKind.DoorLocked or TileEventKind.DoorUnlocked => Color.DarkGoldenrod,
        TileEventKind.ExitReached => Color.LimeGreen,
        _ => Color.LightGray,
    };

    private static string FacingLetter(Direction facing) => facing switch
    {
        Direction.North => "N",
        Direction.East => "E",
        Direction.South => "S",
        Direction.West => "W",
        _ => "?",
    };

    private static bool StandingOnUnclearedMonster(DungeonRunner runner)
    {
        (int X, int Y) position = runner.Position;
        TileCode tile = runner.CurrentGrid.Get(position.X, position.Y);
        if (tile is not (TileCode.MonsterSpawn or TileCode.QuestTrigger))
        {
            return false;
        }

        string cellKey = DungeonCells.CellKey(runner.FloorIndex, position.X, position.Y);
        return !runner.State.ClearedCells.Contains(cellKey);
    }

    // Same condition TryUnlockDoor validates, so the prompt shows only while the key hand-off is owed.
    private static bool FacingLockedDoor(DungeonRunner runner)
    {
        (int X, int Y) position = runner.Position;
        (int dx, int dy) = DungeonRunner.Delta(runner.Facing);
        int x = position.X + dx;
        int y = position.Y + dy;
        Grid grid = runner.CurrentGrid;
        if (!grid.InBounds(x, y) || grid.Get(x, y) != TileCode.LockedDoor)
        {
            return false;
        }

        string cellKey = DungeonCells.CellKey(runner.FloorIndex, x, y);
        return !runner.State.UnlockedDoors.Contains(cellKey);
    }

    private static string ResolveMonsterPartyId(DungeonRunner runner)
    {
        (int X, int Y) position = runner.Position;
        int floor = runner.FloorIndex;

        foreach (FeatureEntry feature in runner.Dungeon.Floors[floor].Features)
        {
            if (feature.Kind == "monster_party" && feature.X == position.X && feature.Y == position.Y
                && feature.PartyId is string partyId)
            {
                return partyId;
            }
        }

        foreach (FlagPlacement placement in runner.Dungeon.Flags)
        {
            if (placement.Floor == floor && placement.X == position.X && placement.Y == position.Y
                && string.Equals(placement.Purpose, "monster", StringComparison.Ordinal))
            {
                return placement.PartyId ?? "unknown";
            }
        }

        return "unknown";
    }

    private bool JustPressed(KeyboardState keyboard, Keys key) =>
        keyboard.IsKeyDown(key) && _previousKeyboard.IsKeyUp(key);
}
