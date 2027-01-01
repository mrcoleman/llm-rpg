using LlmRpg.Core.Themes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Core.Town;
using LlmRpg.Game.Ui;
using LlmRpg.Game.Localization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// Flat service menu: Drink (reuses TownServices.Eat), three talk rows
// pushing DialogScene, and an in-scene request board for posted side
// quests. Committed Drink/accept ops replace TownState records and
// Autosave; rejected ops toast and leave state untouched. The board is
// the universal accept point regardless of giver (visible + hidden,
// kind "side"); a hidden entry missing from the arc degrades to a dim
// raw-id row. Esc walks RequestBoard -> ServiceList -> town; talk pushes
// raise _resumeResync so a held pop key cannot phantom-pop this scene.

/// <summary>
/// Bar &amp; Tavern: Drink, three talk rows, and a request board for
/// posted side quests. Committed ops replace TownState records and
/// Autosave; rejected ops toast and leave state untouched. Esc walks
/// board -> service list -> town; the scene never exits.
/// </summary>
public sealed class TavernScene : ITownScene
{
    // Layout constants (1024x576 virtual canvas).

    private const int Margin = 16;
    private const int HeaderHeight = 36;
    private const int HeaderGap = 8;
    private const int TitleGap = 4;
    private const int FlavorGap = 12;
    private const int ToastRows = 2;
    private const int ToastGap = 8;

    // Fallback only when the host font failed to load (Draw then clears).
    private const int EstimatedLineHeight = 22;

    // Hint keys by word — arrows are not in the Dialogue font.
    private static string TitleText => ThemePackRegistry.Current.Town.Location("tavern").Label;
    private static string FlavorText => ThemePackRegistry.Current.Town.Location("tavern").Flavor;
    private static string BarkeepRowText => Loc.Get("Tavern_BarkeepRow");
    private static string DrunkardRowText => Loc.Get("Tavern_DrunkardRow");
    private static string VeteranPatronRowText => Loc.Get("Tavern_VeteranPatronRow");
    private static string RequestBoardTitleText => Loc.Get("Tavern_RequestBoardTitle");
    private static string NoRequestsText => Loc.Get("Tavern_NoRequests");
    private static string AcceptToastText => Loc.Get("Tavern_AcceptToast");
    private static string RejectToastText => Loc.Get("Tavern_RejectToast");
    private static string AcceptChoiceText => Loc.Get("Tavern_AcceptChoice");
    private static string RejectChoiceText => Loc.Get("Tavern_RejectChoice");
    private static string HintText => Loc.Get("Tavern_Hint");
    private static string BoardHintText => Loc.Get("Tavern_BoardHint");
    private static string DetailHintText => Loc.Get("Tavern_DetailHint");
    private static string DrinkToastText => Loc.Get("Tavern_DrinkToast");

    // Background every scene clears with.
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>ServiceList, RequestBoard, or RequestDetail.</summary>
    private enum TavernMode
    {
        ServiceList,
        RequestBoard,
        RequestDetail,
    }

    private readonly TownGame _host;

    // Loaded records, guarded in the ctor and replaced on committed
    // Drink/accept (pure ops return new records). RefreshHeader re-syncs
    // World/Inventory/Arc from live TownState every frame, since a pushed
    // DialogScene can mutate them.
    private CampaignMeta _meta;
    private PartyFile _party;
    private InventoryFile _inventory;
    private WorldState _world;
    private StoryArcFile _arc;

    // Ctor-computed layout anchors.
    private readonly int _band;
    private readonly int _titleY;
    private readonly int _flavorY;

    // Service/board/detail lists share one rectangle (one mode at a time).
    private readonly HeaderBar _header;
    private readonly MenuList _list;
    private readonly MenuList _boardList;
    private readonly MenuList _detailList;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    // Board entries, parallel 1:1 to the board menu's quest rows.
    private readonly List<QuestEntry> _boardEntries = [];

    // Selected posted quest id for RequestDetail.
    private string? _detailQuestId;

    private TavernMode _mode = TavernMode.ServiceList;

    // Mode at frame start; handlers gate on it (one transition per frame).
    private TavernMode _frameMode = TavernMode.ServiceList;

    // Born-mid-flow gate: first fed frame drops activations (held Enter).
    private bool _acceptActivations;

    // Esc edge bookkeeping (lists own Up/Down/Enter; held key fires once).
    private KeyboardState _previousKeyboard = new();

    // Talk pushes raise this: the dialog's pop Esc may still be held
    // while this scene's bookkeeping is frozen, so without a resync it
    // would phantom-pop this scene one level too soon.
    private bool _resumeResync;

    // Single 1x1 white texture for widget fills/borders.
    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>Always false — Esc walks board -> service list -> town.</summary>
    public bool ExitRequested => false;

    /// <param name="host">Host with a fully loaded TownState.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// TownState is not fully loaded (null Meta/Party/Inventory/World/Arc).
    /// </exception>
    public TavernScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // Fail loudly on a null record (host bug) rather than invent
        // default meta/party/inventory/world/arc data.
        _meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes TavernScene (a host bug, not player input).");
        _party = host.TownState.Party
            ?? throw new InvalidOperationException(
                "TownState.Party is null — the host must load a campaign before town pushes TavernScene (a host bug, not player input).");
        _inventory = host.TownState.Inventory
            ?? throw new InvalidOperationException(
                "TownState.Inventory is null — the host must load a campaign before town pushes TavernScene (a host bug, not player input).");
        _world = host.TownState.World
            ?? throw new InvalidOperationException(
                "TownState.World is null — the host must load a campaign before town pushes TavernScene (a host bug, not player input).");
        _arc = host.TownState.Arc
            ?? throw new InvalidOperationException(
                "TownState.Arc is null — the host must fill TownState.Arc (T3.1's ReadArc fill, D12) before town pushes TavernScene (a host bug, not player input).");

        // Band: one LineSpacing+2 row (fallback if the font failed).
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        _titleY = Margin + HeaderHeight + HeaderGap;
        _flavorY = _titleY + _band + TitleGap;
        int listY = _flavorY + _band + FlavorGap;

        // Toast band stacks upward; ToastRows caps it above the menu.
        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        // Lists share the full content width, running to the toast band.
        int listHeight = Math.Max(_band, toastTop - ToastGap - listY);
        Rectangle listBounds = new(Margin, listY, VirtualScreen.Width - 2 * Margin, listHeight);

        _header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            _meta.Day, _meta.Time, _inventory.Gold, _inventory.AmberShards);

        _list = new MenuList(listBounds, []);
        _list.Activated += OnListActivated;

        _boardList = new MenuList(listBounds, []);
        _boardList.Activated += OnBoardActivated;

        // Accept/Reject choices at the bottom of the shared panel.
        int detailChoicesHeight = 2 * _band;
        Rectangle detailChoicesBounds = new(
            listBounds.X,
            listBounds.Bottom - detailChoicesHeight - 8,
            listBounds.Width,
            detailChoicesHeight);
        _detailList = new MenuList(
            detailChoicesBounds,
            [new MenuRow(AcceptChoiceText), new MenuRow(RejectChoiceText)]);
        _detailList.Activated += OnDetailActivated;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            HintText);

        _toasts = new ToastStack(
            new Rectangle(Margin, toastTop, VirtualScreen.Width - 2 * Margin, ToastRows * _band),
            ToastRows);

        RebuildRows();
        RebuildBoardRows();
    }

    /// <summary>Creates the white texture and loads tavern art.</summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        _cardArt = HeroCardArt.Load(_host.Assets);
        _backdrop = TownChrome.LoadLocation(_host.Assets, "tavern");
    }

    /// <summary>One frame: feed all lists, mode-aware Esc, refresh header.</summary>
    /// <param name="keyboard">Frame's keyboard state.</param>
    public void Update(KeyboardState keyboard)
    {
        _frameMode = _mode;

        if (_resumeResync)
        {
            // Resync before edge detection: held pop Esc would phantom-fire.
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        RefreshHeader();

        // Feed all lists every frame so non-driven lists stay fresh.
        Feed(_list, _mode == TavernMode.ServiceList, keyboard);
        Feed(_boardList, _mode == TavernMode.RequestBoard, keyboard);
        Feed(_detailList, _mode == TavernMode.RequestDetail, keyboard);

        _acceptActivations = true;

        switch (_mode)
        {
            case TavernMode.ServiceList:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    _host.PopScene();
                }

                break;

            case TavernMode.RequestBoard:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(TavernMode.ServiceList);
                }

                break;

            case TavernMode.RequestDetail:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(TavernMode.RequestBoard);
                }

                break;
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>One frame: header, title, mode menu, hint, toasts.</summary>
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

        _header.Draw(ctx);
        // HeaderBar draws only a fill; give its text a border.
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, _header.Bounds, UiKit.BorderThickness, UiKit.BorderColor);

        // Title, then flavor line (ServiceList) or board cue.
        DrawCentered(ctx, TitleText, _titleY, UiKit.PrimaryTextColor);
        DrawCentered(
            ctx,
            _mode == TavernMode.ServiceList ? FlavorText : RequestBoardTitleText,
            _flavorY,
            UiKit.DetailTextColor);

        switch (_mode)
        {
            case TavernMode.ServiceList:
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _list.Bounds);
                _list.Draw(ctx);
                break;

            case TavernMode.RequestBoard:
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _boardList.Bounds);
                _boardList.Draw(ctx);
                break;

            case TavernMode.RequestDetail:
                DrawRequestDetail(ctx);
                break;
        }

        DrawHintPanel(ctx);
        _hint.Draw(ctx);
        DrawToastPanel(ctx);
        _toasts.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// Refreshes the header and re-syncs World/Inventory/Arc from live
    /// TownState (a pushed DialogScene can mutate them; a stale cache
    /// would clobber a dialog turn on the next Drink/accept).
    /// </summary>
    private void RefreshHeader()
    {
        if (_host.TownState.World is { } world)
        {
            _world = world;
        }

        if (_host.TownState.Inventory is { } inventory)
        {
            _inventory = inventory;
        }

        if (_host.TownState.Arc is { } arc)
        {
            _arc = arc;
        }

        _header.Day = _meta.Day;
        _header.Time = _meta.Time;
        _header.Gold = _inventory.Gold;
        _header.AmberShards = _inventory.AmberShards;

    }

    /// <summary>Rebuilds service rows; Drink cost read live from EatGoldCost.</summary>
    private void RebuildRows()
    {
        _list.Rows =
        [
            new MenuRow(Loc.Format("Tavern_DrinkRow", TownServices.EatGoldCost)),
            new MenuRow(BarkeepRowText),
            new MenuRow(DrunkardRowText),
            new MenuRow(VeteranPatronRowText),
        ];
    }

    /// <summary>Board label: "Request board — {n} posted".</summary>
    private static string RequestBoardLabel(int postedCount) => Loc.Format("Tavern_RequestBoardRow", postedCount);

    /// <summary>Posted count, matching <see cref="RebuildBoardRows"/> rows.</summary>
    private static int PostedCount(WorldState world, StoryArcFile arc)
    {
        int count = 0;
        foreach (QuestEntry entry in QuestOps.VisibleQuests(world))
        {
            if (entry.Status != "hidden")
            {
                continue;
            }

            Quest? quest = FindArcQuest(arc, entry.Id);
            if (quest is null || quest.Kind == "side")
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Rebuilds board rows: visible, hidden, kind "side". Hidden entries
    /// missing from the arc become dim raw-id rows; empty board gets a
    /// dim placeholder row.
    /// </summary>
    private void RebuildBoardRows()
    {
        _boardEntries.Clear();
        var rows = new List<MenuRow>();

        foreach (QuestEntry entry in QuestOps.VisibleQuests(_world))
        {
            Quest? quest = FindArcQuest(_arc, entry.Id);
            if (quest is null)
            {
                if (entry.Status == "hidden")
                {
                    // Corrupt save: no arc entry, so dim raw-id row.
                    _boardEntries.Add(entry);
                    rows.Add(new MenuRow(entry.Id, Dim: true));
                }

                continue;
            }

            if (quest.Kind != "side" || entry.Status != "hidden")
            {
                continue;
            }

            _boardEntries.Add(entry);
            rows.Add(new MenuRow(quest.Title, quest.Giver));
        }

        if (rows.Count == 0)
        {
            rows.Add(new MenuRow(NoRequestsText, Dim: true));
        }

        _boardList.Rows = rows;
    }

    /// <summary>Switches mode and updates the hint.</summary>
    private void SetMode(TavernMode mode)
    {
        _mode = mode;
        _hint.Text = mode switch
        {
            TavernMode.RequestBoard => BoardHintText,
            TavernMode.RequestDetail => DetailHintText,
            _ => HintText,
        };
    }

    /// <summary>Feeds a list; restores selection when not the driven mode.</summary>
    private static void Feed(MenuList list, bool driven, KeyboardState keyboard)
    {
        if (driven)
        {
            list.Update(keyboard);
            return;
        }

        int selected = list.SelectedIndex;
        list.Update(keyboard);
        list.Select(selected);
    }

    /// <summary>Service-list Enter: row 0 drinks, rows 1-3 push dialog.</summary>
    private void OnListActivated(int index)
    {
        if (!_acceptActivations || _frameMode != TavernMode.ServiceList)
        {
            return;
        }

        switch (index)
        {
            case 0:
                Drink();
                break;

            case 1:
                PushTalk("barkeep");
                break;

            case 2:
                PushTalk("drunkard");
                break;

            case 3:
                PushTalk("veteran_patron");
                break;
        }
    }

    /// <summary>Rebuilds posted rows and enters RequestBoard.</summary>
    private void EnterRequestBoard()
    {
        RebuildBoardRows();
        SetMode(TavernMode.RequestBoard);
    }

    /// <summary>Board Enter opens RequestDetail for a posted side quest.</summary>
    private void OnBoardActivated(int index)
    {
        if (!_acceptActivations || _frameMode != TavernMode.RequestBoard)
        {
            return;
        }

        if (index < 0 || index >= _boardEntries.Count)
        {
            return;
        }

        QuestEntry entry = _boardEntries[index];
        Quest? quest = FindArcQuest(_arc, entry.Id);
        if (quest is null || quest.Kind != "side" || entry.Status != "hidden")
        {
            return;
        }

        _detailQuestId = entry.Id;
        _detailList.Select(0);
        SetMode(TavernMode.RequestDetail);
    }

    /// <summary>Detail Enter: Accept accepts, Reject returns to the board.</summary>
    private void OnDetailActivated(int index)
    {
        if (!_acceptActivations || _frameMode != TavernMode.RequestDetail)
        {
            return;
        }

        if (_detailQuestId is not string questId)
        {
            SetMode(TavernMode.RequestBoard);
            return;
        }

        QuestEntry? entry = null;
        foreach (QuestEntry candidate in _boardEntries)
        {
            if (candidate.Id == questId)
            {
                entry = candidate;
                break;
            }
        }

        Quest? quest = FindArcQuest(_arc, questId);
        if (entry is null || quest is null || quest.Kind != "side" || entry.Status != "hidden")
        {
            SetMode(TavernMode.RequestBoard);
            return;
        }

        if (index == 0)
        {
            if (AcceptPostedQuest(entry))
            {
                SetMode(TavernMode.RequestBoard);
            }
        }
        else if (index == 1)
        {
            // Reject leaves the request posted (no state change).
            _toasts.Add(RejectToastText);
            SetMode(TavernMode.RequestBoard);
        }
    }

    /// <summary>
    /// Accepts via <see cref="QuestOps.AcceptQuest"/> (pure: new WorldState,
    /// arc untouched), replaces TownState.World, Autosaves, toasts, rebuilds.
    /// Returns false (state untouched) on rejection.
    /// </summary>
    private bool AcceptPostedQuest(QuestEntry entry)
    {
        try
        {
            WorldState world = QuestOps.AcceptQuest(_world, entry.Id);

            _world = world;
            TownState state = _host.TownState;
            state.World = world;
            _host.Autosave();

            _toasts.Add(AcceptToastText);
            RebuildRows();
            RebuildBoardRows();
            return true;
        }
        catch (InvalidOperationException ex)
        {
            _toasts.Add(ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            _toasts.Add(ex.Message);
        }
        catch (ArgumentException ex)
        {
            _toasts.Add(ex.Message);
        }

        return false;
    }

    /// <summary>RequestDetail: quest title/description above Accept/Reject.</summary>
    private void DrawRequestDetail(UiRenderContext ctx)
    {
        Rectangle bounds = _boardList.Bounds;
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, bounds);

        Quest? quest = _detailQuestId is null ? null : FindArcQuest(_arc, _detailQuestId);
        string title = quest?.Title ?? _detailQuestId ?? "";
        float lineHeight = ctx.Font.LineSpacing + 2;
        float x = bounds.X + 16f;
        float y = bounds.Y + 10f;
        float maxWidth = bounds.Width - 32f;
        float contentBottom = _detailList.Bounds.Y - 8f;

        if (y + ctx.Font.LineSpacing <= contentBottom)
        {
            ctx.Batch.DrawString(
                ctx.Font, title, new Vector2(x, y), UiKit.PrimaryTextColor);
            y += lineHeight + 6f;
        }

        if (quest is null)
        {
            DrawWrappedLine(
                ctx, x, y, maxWidth, contentBottom,
                Loc.Get("Tavern_DetailNoArc"),
                UiKit.DetailTextColor);
        }
        else
        {
            DrawWrappedLine(
                ctx, x, y, maxWidth, contentBottom,
                quest.Description, UiKit.RowTextColor);
        }

        _detailList.Draw(ctx);
    }

    /// <summary>Greedy word-wrap, clipped at the pane bottom.</summary>
    private static float DrawWrappedLine(
        UiRenderContext ctx, float x, float y, float maxWidth, float bottom, string text, Color color)
    {
        float lineHeight = ctx.Font.LineSpacing + 2;
        foreach (string segment in WrapText(ctx.Font, text, maxWidth))
        {
            if (y + ctx.Font.LineSpacing > bottom)
            {
                return y;
            }

            ctx.Batch.DrawString(ctx.Font, segment, new Vector2(x, y), color);
            y += lineHeight;
        }

        return y;
    }

    /// <summary>Greedy word-wrap by measured width.</summary>
    private static IReadOnlyList<string> WrapText(SpriteFont font, string text, float maxWidth)
    {
        var wrapped = new List<string>();
        string current = string.Empty;
        foreach (string word in text.Split(' ', '\n', '\r', '\t'))
        {
            if (word.Length == 0)
            {
                continue;
            }

            string candidate = current.Length == 0 ? word : current + " " + word;
            if (current.Length == 0 || font.MeasureString(candidate).X <= maxWidth)
            {
                current = candidate;
            }
            else
            {
                wrapped.Add(current);
                current = word;
            }
        }

        if (current.Length > 0)
        {
            wrapped.Add(current);
        }

        return wrapped;
    }

    /// <summary>Arc quest by id, or null (corrupt-save degradation).</summary>
    private static Quest? FindArcQuest(StoryArcFile arc, string questId)
    {
        foreach (Quest quest in arc.Quests)
        {
            if (quest.Id == questId)
            {
                return quest;
            }
        }

        return null;
    }

    /// <summary>Pushes DialogScene and raises the resume-resync flag.</summary>
    /// <param name="npcId">NPC engine registry key.</param>
    private void PushTalk(string npcId)
    {
        _host.PushScene(new DialogScene(_host, npcId, TownChrome.LocationArtPath("tavern")));
        _resumeResync = true;
    }

    /// <summary>Drink via <see cref="TownServices.Eat"/> (inn's pure op).</summary>
    private void Drink()
    {
        PartyFile party = _party;
        InventoryFile inv = _inventory;

        Commit(DrinkToastText, () =>
        {
            (PartyFile refreshed, InventoryFile paid) = TownServices.Eat(party, inv);

            _party = refreshed;
            _inventory = paid;

            TownState state = _host.TownState;
            state.Party = refreshed;
            state.Inventory = paid;
        });
    }

    /// <summary>
    /// Runs a pure op, then Autosaves, rebuilds rows and toasts. A rejected
    /// op throws before any assignment, so state stays untouched.
    /// </summary>
    private void Commit(string successMessage, Action op)
    {
        try
        {
            op();
            _host.Autosave();
            RebuildRows();
            _toasts.Add(successMessage);
        }
        catch (InvalidOperationException ex)
        {
            _toasts.Add(ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            _toasts.Add(ex.Message);
        }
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

    /// <summary>
    /// Bordered panel behind the toast stack (ToastStack draws text only).
    /// Only drawn when there is at least one toast; its 8 px text inset
    /// clears the border.
    /// </summary>
    private void DrawToastPanel(UiRenderContext ctx)
    {
        if (_toasts.Count == 0)
        {
            return;
        }

        UiKit.DrawBox(ctx.Batch, ctx.Pixel, _toasts.Bounds, UiKit.CeilingBandColor, UiKit.BorderColor);
    }
}
