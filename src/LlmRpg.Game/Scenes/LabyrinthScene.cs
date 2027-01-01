using LlmRpg.Core.Themes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// Labyrinth Entrance: the full travelable-dungeon list (index order, via
// the shared QuestOps.IsTravelable helper); Enter pushes DiveScene. The
// ctor reads dungeon map files only to resolve display names, falling back
// to the raw id on any per-file failure. Born-mid-flow gate + resume
// resync: the pushing/pop key may still be held on the first frame.

/// <summary>Labyrinth Entrance: travelable dungeon list; Enter pushes DiveScene.</summary>
public sealed class LabyrinthScene : ITownScene
{

    private const int Margin = 16;
    private const int MenuGap = 12;
    private const int MenuWidth = 640;
    private const int HintGap = 8;

    // Fallback line height when the host font failed to load (Draw then clears only).
    private const int EstimatedLineHeight = 22;

    private static string TitleText => ThemePackRegistry.Current.Town.Location("labyrinth").Label;
    private static string HintText => Loc.Get("Labyrinth_Hint");
    private static string EmptyListText => Loc.Get("Labyrinth_EmptyList");

    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly record struct TravelableDungeon(
        string Id, string ThemeId, int Floors, int Level, string DisplayName);

    private readonly TownGame _host;

    private readonly string _campaignId;

    private readonly IReadOnlyList<MenuRow> _rows;

    private readonly IReadOnlyList<string> _rowDungeonIds;

    private readonly MenuList _dungeons;
    private readonly HintStrip _hint;

    // Raised when pushing DiveScene: its Esc pop may still be held on the resume frame.
    private bool _resumeResync;

    // Born-mid-flow gate: the pushing Enter may still be held on frame 1.
    private bool _acceptActivations;

    private KeyboardState _previousKeyboard = new();

    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>Always false: Esc pops to town; the scene never exits the game.</summary>
    public bool ExitRequested => false;

    /// <summary>Requires a loaded TownState (CampaignId + World); a null is a host bug, not player input.</summary>
    public LabyrinthScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        _campaignId = host.TownState.CampaignId
            ?? throw new InvalidOperationException(
                "TownState.CampaignId is null — the host must load a campaign before town pushes LabyrinthScene (a host bug, not player input).");
        WorldState world = host.TownState.World
            ?? throw new InvalidOperationException(
                "TownState.World is null — the host must load a campaign before town pushes LabyrinthScene (a host bug, not player input).");

        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        int band = (int)Math.Ceiling(lineHeight);

        int menuY = Margin + band + MenuGap;

        int hintTop = VirtualScreen.Height - Margin - band;
        int menuHeight = Math.Max(band, hintTop - HintGap - menuY);

        IReadOnlyList<TravelableDungeon> travelable = BuildTravelableList(world);

        var rows = new List<MenuRow>(travelable.Count);
        var rowDungeonIds = new List<string>(travelable.Count);
        foreach (TravelableDungeon dungeon in travelable)
        {
            rows.Add(new MenuRow(
                Loc.Format("Labyrinth_RowFormat", dungeon.DisplayName, dungeon.ThemeId, dungeon.Floors, dungeon.Level)));
            rowDungeonIds.Add(dungeon.Id);
        }

        _rows = rows;
        _rowDungeonIds = rowDungeonIds;

        _dungeons = new MenuList(
            new Rectangle((VirtualScreen.Width - MenuWidth) / 2, menuY, MenuWidth, menuHeight), _rows);
        _dungeons.Activated += OnDungeonActivated;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            HintText);
    }

    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        _cardArt = HeroCardArt.Load(_host.Assets);
        _backdrop = TownChrome.LoadLocation(_host.Assets, "labyrinth");
    }

    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        _dungeons.Update(keyboard);
        _acceptActivations = true;

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            _host.PopScene();
        }

        _previousKeyboard = keyboard;
    }

    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(BackgroundColor);

        SpriteFont? font = _host.Font;
        if (font is null)
        {
            return;
        }

        SpriteBatch batch = _host.Batch;
        VirtualScreen.Begin(batch, graphicsDevice);
        UiRenderContext ctx = new(batch, font, _whiteTexture);
        TownChrome.DrawBackdrop(batch, _whiteTexture, _backdrop);
        TownChrome.DrawOuterFrame(batch, _whiteTexture, _cardArt);

        DrawCentered(ctx, TitleText, Margin, UiKit.PrimaryTextColor);

        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _dungeons.Bounds);
        if (_rows.Count == 0)
        {
            Rectangle menu = _dungeons.Bounds;
            ctx.Batch.DrawString(
                font, EmptyListText, new Vector2(menu.X + UiKit.Padding, menu.Y), UiKit.DetailTextColor);
        }
        else
        {
            _dungeons.Draw(ctx);
        }

        DrawHintPanel(ctx);
        _hint.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// One centered text line at <paramref name="y"/>, on a bordered panel
    /// sized to the measured text with padding (2 px vertical / 10 px
    /// horizontal) so the glyphs clear the 2 px border.
    /// </summary>
    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        if (text.Length == 0)
        {
            return;
        }

        const int padX = 10;
        const int padY = 2;
        float textWidth = ctx.Font.MeasureString(text).X;
        int panelWidth = (int)Math.Ceiling(textWidth) + 2 * padX;
        int panelHeight = ctx.Font.LineSpacing + 2 * padY;
        int panelX = (int)Math.Round((VirtualScreen.Width - panelWidth) / 2f);
        UiKit.DrawBox(
            ctx.Batch, ctx.Pixel,
            new Rectangle(panelX, y - padY, panelWidth, panelHeight),
            UiKit.CeilingBandColor, UiKit.BorderColor);
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(panelX + padX, y), color);
    }

    /// <summary>
    /// Bordered panel behind the hint line, sized to the ellipsized hint
    /// HintStrip draws (left-anchored at its bounds, bottom-anchored at
    /// Bounds.Bottom - LineSpacing). HintStrip itself draws text only.
    /// </summary>
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (_hint.Text.Length == 0)
        {
            return;
        }

        string text = UiKit.Ellipsize(ctx.Font, _hint.Text, _hint.Bounds.Width);
        if (text.Length == 0)
        {
            return;
        }

        const int padX = 10;
        const int padY = 2;
        float y = _hint.Bounds.Bottom - ctx.Font.LineSpacing;
        int panelWidth = (int)Math.Ceiling(ctx.Font.MeasureString(text).X) + 2 * padX;
        int panelHeight = ctx.Font.LineSpacing + 2 * padY;
        UiKit.DrawBox(
            ctx.Batch, ctx.Pixel,
            new Rectangle(_hint.Bounds.X - padX, (int)Math.Round(y) - padY, panelWidth, panelHeight),
            UiKit.CeilingBandColor, UiKit.BorderColor);
    }

    private IReadOnlyList<TravelableDungeon> BuildTravelableList(WorldState world)
    {
        var travelable = new List<TravelableDungeon>();
        foreach (DungeonIndexEntry entry in world.Dungeons)
        {
            if (QuestOps.IsTravelable(world, entry.Id))
            {
                travelable.Add(new TravelableDungeon(
                    entry.Id, entry.ThemeId, entry.Floors, entry.Level,
                    ResolveDisplayName(entry.Id)));
            }
        }

        return travelable;
    }

    // Any per-file failure falls back to the raw id; the ctor never throws for a bad dungeon file.
    private string ResolveDisplayName(string dungeonId)
    {
        try
        {
            DungeonFile file = _host.Repository.ReadDungeon(_campaignId, dungeonId);
            return string.IsNullOrWhiteSpace(file.Name) ? dungeonId : file.Name;
        }
        catch (Exception)
        {
            return dungeonId;
        }
    }

    private void OnDungeonActivated(int index)
    {
        if (!_acceptActivations)
        {
            return;
        }

        if (index < 0 || index >= _rowDungeonIds.Count)
        {
            return;
        }

        _resumeResync = true;
        _host.PushScene(new DiveScene(_host, _rowDungeonIds[index]));
    }
}
