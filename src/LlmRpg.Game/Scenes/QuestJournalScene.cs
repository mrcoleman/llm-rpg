using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// Read-only quest journal: visible quests minus posted "hidden" side
// quests, joined to arc content by id; Enter opens a detail pane with the
// pending-flag checklist. Handlers gate on the frame's starting mode
// (_frameMode) and drop frame 1 (_acceptActivations) so a still-held
// pushing key cannot phantom-activate. The ctor reads only World + Arc
// from memory and guards them loudly; corrupt record disagreements
// degrade to raw ids/placeholders instead of throwing from the draw loop.

/// <summary>
/// Read-only quest journal (visible quests, minus posted "hidden" side
/// quests). Enter opens the selected quest's detail pane; Esc walks
/// Detail → List → pop. No mutation, no Autosave.
/// </summary>
public sealed class QuestJournalScene : ITownScene
{

    private const int Margin = 16;
    private const int TitleGap = 12;  // gap: the title line → the list
    private const int HintGap = 8;    // gap: the list bottom → the hint strip

    private const int EstimatedLineHeight = 22;

    // Hint lines name keys by word: arrows are not in the Dialogue font.
    private static string TitleText => Loc.Get("Journal_Title");
    private static string EmptyText => Loc.Get("Journal_Empty");
    private static string ListHintText => Loc.Get("Journal_ListHint");
    private static string DetailHintText => Loc.Get("Journal_DetailHint");

    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>List mode (quest menu) or Detail mode (one quest's pane).</summary>
    private enum JournalMode
    {
        List,
        Detail,
    }

    private readonly TownGame _host;

    // World feeds the checklist fired test; Arc feeds the content joins.
    private readonly WorldState _world;
    private readonly StoryArcFile _arc;
    private readonly CampaignScript? _script;

    // VisibleQuests output filtered Status != "hidden", in world order,
    // parallel 1:1 to the menu rows (except the empty-list placeholder).
    private readonly IReadOnlyList<QuestEntry> _entries;

    private readonly int _band;

    private readonly MenuList _quests;
    private readonly Panel _detail;
    private readonly HintStrip _hint;

    private JournalMode _mode = JournalMode.List;

    // Mode at the top of the frame: the activation handler gates on this,
    // so exactly one mode transition happens per frame.
    private JournalMode _frameMode = JournalMode.List;

    // Row index shown by Detail mode (set only by a validated activation).
    private int _detailIndex = -1;

    // Born-mid-flow gate: drop the first fed frame's activation — the
    // pushing Y/Enter is likely still held.
    private bool _acceptActivations;

    private KeyboardState _previousKeyboard = new();

    private Texture2D _whiteTexture = null!;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>Always false — Esc pops; the scene never exits the game.</summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host. REQUIREMENT: TownState is fully loaded WITH Arc filled.
    /// The ctor guards World and Arc explicitly: a null fails loudly with a
    /// named-field <see cref="InvalidOperationException"/> (a host bug, not
    /// player input), never a bare NullReferenceException.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">World or Arc is null.</exception>
    public QuestJournalScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // Explicit null guards: a null here fails loudly with a named-field
        // message instead of a NullReferenceException from the row build.
        _world = host.TownState.World
            ?? throw new InvalidOperationException(
                "TownState.World is null — the host must load a campaign before pushing QuestJournalScene (a host bug, not player input).");
        _arc = host.TownState.Arc
            ?? throw new InvalidOperationException(
                "TownState.Arc is null — the host must fill TownState.Arc (T3.1's ReadArc fill, D12) before pushing QuestJournalScene (a host bug, not player input).");
        _script = host.TownState.Script;

        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        int listY = Margin + _band + TitleGap;
        int listBottom = VirtualScreen.Height - Margin - _band - HintGap; // above the hint strip (no toast band — read-only screen)
        int listHeight = Math.Max(_band, listBottom - listY);
        Rectangle listBounds = new(Margin, listY, VirtualScreen.Width - 2 * Margin, listHeight);

        // Visible entries minus posted "hidden" side quests, in world order.
        // A visible entry missing from the arc degrades to the raw id.
        var entries = new List<QuestEntry>();
        var rows = new List<MenuRow>();
        foreach (QuestEntry entry in QuestOps.VisibleQuests(_world))
        {
            if (entry.Status == "hidden")
            {
                continue; // D1 — a posted side quest lives on the tavern board, not the journal
            }

            entries.Add(entry);
            Quest? quest = FindArcQuest(_arc, entry.Id);
            SideQuestScript? side = _script is null ? null : ScriptOps.SideQuestById(_script, entry.Id);
            if (quest is not null)
            {
                rows.Add(new MenuRow(
                    Loc.Format("Journal_QuestRow", quest.Title, StatusLabel(quest, entry.Status)),
                    Loc.Format("Journal_QuestKindDetail", quest.Kind, quest.Giver),
                    entry.Status == "completed"));
            }
            else if (side is not null)
            {
                rows.Add(new MenuRow(
                    Loc.Format("Journal_QuestRow", side.Title, SideStatusLabel(entry.Status)),
                    Loc.Format("Journal_SideKindDetail", side.Giver),
                    entry.Status == "completed"));
            }
            else
            {
                rows.Add(new MenuRow(entry.Id));
            }
        }

        if (rows.Count == 0)
        {
            rows.Add(new MenuRow(EmptyText, Dim: true)); // the exact empty line (the GuildScene precedent)
        }

        _entries = entries;

        _quests = new MenuList(listBounds, rows);
        _quests.Activated += OnQuestActivated;

        _detail = new Panel(listBounds, ""); // the title is set per draw (the quest's)

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            ListHintText);
    }

    /// <summary>Creates the 1×1 white texture the widgets tint from.</summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });
        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>
    /// One frame: the list is fed every frame (the not-driven feed restores
    /// its selection); Esc is mode-aware — Detail walks back, List pops.
    /// </summary>
    public void Update(KeyboardState keyboard)
    {
        _frameMode = _mode; // the activation handler gates on the frame's STARTING mode (the field doc)

        // Feed order is trivial here (ONE list) but the GuildScene Feed
        // pattern holds: the list is fed every frame — the not-driven
        // (Detail-mode) feed restores the selection, so Detail-mode keys
        // cannot drift it, and a key held across the mode switch cannot
        // phantom-activate against stale bookkeeping.
        Feed(_quests, _mode == JournalMode.List, keyboard);

        _acceptActivations = true; // frame 2+ accepts — the born-mid-flow gate (the file header)

        switch (_mode)
        {
            case JournalMode.List:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    _host.PopScene(); // Esc → pop (the scene never exits the game)
                }

                break;

            case JournalMode.Detail:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(JournalMode.List); // one level back (the GuildScene chain)
                }

                break;
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>One frame: clear, title, mode content, hint. No file IO.</summary>
    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(BackgroundColor);

        SpriteFont? font = _host.Font;
        if (font is null)
        {
            return; // font unavailable — cleared screen only
        }

        SpriteBatch batch = _host.Batch;
        VirtualScreen.Begin(batch, graphicsDevice);
        UiRenderContext ctx = new(batch, font, _whiteTexture);
        TownChrome.DrawBackdrop(batch, _whiteTexture, null);
        TownChrome.DrawOuterFrame(batch, _whiteTexture, _cardArt);

        DrawTitlePanel(ctx);
        DrawCentered(ctx, TitleText, Margin, UiKit.PrimaryTextColor);

        switch (_mode)
        {
            case JournalMode.List:
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _quests.Bounds);
                _quests.Draw(ctx);
                break;

            case JournalMode.Detail:
                DrawDetail(ctx);
                break;
        }

        DrawHintPanel(ctx);
        _hint.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// Feeds a list every frame; when not driven, restores its selection so
    /// Detail-mode keys cannot drift it.
    /// </summary>
    private static void Feed(MenuList list, bool driven, KeyboardState keyboard)
    {
        if (driven)
        {
            list.Update(keyboard);
            return;
        }

        int selected = list.SelectedIndex;
        list.Update(keyboard);
        list.Select(selected); // -1 (empty/all-dim) and unchanged indices are no-ops
    }

    /// <summary>
    /// Opens the selected quest's detail pane, gated by the born-mid-flow
    /// gate and the frame's starting mode (one transition per frame).
    /// </summary>
    private void OnQuestActivated(int index)
    {
        if (!_acceptActivations || _frameMode != JournalMode.List)
        {
            return; // the born-mid-flow / one-transition-per-frame gates
        }

        if (index < 0 || index >= _entries.Count)
        {
            return; // defensive — unreachable via MenuList's dim guard
        }

        _detailIndex = index;
        SetMode(JournalMode.Detail);
    }

    /// <summary>The mode + its hint-strip text in one step (the GuildScene SetMode shape).</summary>
    private void SetMode(JournalMode mode)
    {
        _mode = mode;
        _hint.Text = HintText(mode);
    }

    /// <summary>The per-mode hint line (name the keys by word —
    /// the arrows are not inside the Dialogue font's regions).</summary>
    private static string HintText(JournalMode mode) => mode switch
    {
        JournalMode.List => ListHintText,
        JournalMode.Detail => DetailHintText,
        _ => "",
    };

    /// <summary>
    /// Detail pane: description, giver, dungeon, reward, then the
    /// pending-flag checklist (fired = name ∈ WorldState.Flags). Lines clip
    /// at the pane bottom. A quest missing from the arc renders a dim
    /// placeholder instead of throwing.
    /// </summary>
    private void DrawDetail(UiRenderContext ctx)
    {
        if (_detailIndex < 0 || _detailIndex >= _entries.Count)
        {
            return; // defensive — unreachable via the activation handler
        }

        QuestEntry entry = _entries[_detailIndex];
        Quest? quest = FindArcQuest(_arc, entry.Id);
        SideQuestScript? side = _script is null ? null : ScriptOps.SideQuestById(_script, entry.Id);

        _detail.Title = quest?.Title ?? side?.Title ?? entry.Id; // the title is scene state
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _detail.Bounds);
        if (_detail.Title.Length > 0)
        {
            ctx.Batch.DrawString(
                ctx.Font, _detail.Title,
                new Vector2(_detail.Bounds.X + 18, _detail.Bounds.Y + 8),
                UiKit.PrimaryTextColor);
        }

        Rectangle bounds = _detail.Bounds;
        float x = bounds.X + UiKit.Padding;
        float y = bounds.Y + UiKit.Padding + (ctx.Font.LineSpacing + 2); // content line 0 — one pitch under the title's top (the StatusScene convention)
        float maxWidth = bounds.Width - 2 * UiKit.Padding;
        float bottom = bounds.Bottom;

        if (quest is null && side is null)
        {
            y = DrawWrappedLine(ctx, x, y, maxWidth, bottom,
                Loc.Format("Journal_NoContent", entry.Id), UiKit.DetailTextColor);
            DrawWrappedLine(ctx, x, y, maxWidth, bottom, Loc.Format("Journal_Dungeon", entry.Dungeon), UiKit.RowTextColor);
            return;
        }

        if (quest is not null)
        {
            y = DrawWrappedLine(ctx, x, y, maxWidth, bottom, quest.Description, UiKit.RowTextColor);
            y = DrawWrappedLine(ctx, x, y, maxWidth, bottom, Loc.Format("Journal_Giver", quest.Giver), UiKit.RowTextColor);
            y = DrawWrappedLine(ctx, x, y, maxWidth, bottom, Loc.Format("Journal_Dungeon", quest.Dungeon), UiKit.RowTextColor);
            y = DrawWrappedLine(ctx, x, y, maxWidth, bottom, Loc.Format("Journal_Reward", RewardSummary(quest.Reward)), UiKit.RowTextColor);
            y += ctx.Font.LineSpacing + 2;
            DrawWrappedLine(ctx, x, y, maxWidth, bottom, Loc.Get("Journal_Flags"), UiKit.DetailTextColor);
            y += ctx.Font.LineSpacing + 2;
            foreach (FlagDecl decl in quest.Flags)
            {
                bool fired = _world.Flags.Contains(decl.Name);
                y = DrawWrappedLine(ctx, x, y, maxWidth, bottom,
                    FormatFlagRow(fired, decl),
                    UiKit.RowTextColor);
            }

            return;
        }

        // Side quest from script.json.
        y = DrawWrappedLine(ctx, x, y, maxWidth, bottom, side!.Description, UiKit.RowTextColor);
        y = DrawWrappedLine(ctx, x, y, maxWidth, bottom, Loc.Format("Journal_Giver", side.Giver), UiKit.RowTextColor);
        SideQuestState? st = _script is null ? null : ScriptOps.CurrentSideQuestState(_script, entry);
        if (st is not null)
        {
            y = DrawWrappedLine(ctx, x, y, maxWidth, bottom, Loc.Format("Journal_Stage", st.Title, st.Objective), UiKit.RowTextColor);
        }

        if (!string.IsNullOrEmpty(entry.Dungeon))
        {
            y = DrawWrappedLine(ctx, x, y, maxWidth, bottom, Loc.Format("Journal_Dungeon", entry.Dungeon), UiKit.RowTextColor);
        }

        y = DrawWrappedLine(ctx, x, y, maxWidth, bottom, Loc.Format("Journal_Reward", RewardSummary(side.Reward)), UiKit.RowTextColor);
        y += ctx.Font.LineSpacing + 2;
        DrawWrappedLine(ctx, x, y, maxWidth, bottom, Loc.Get("Journal_Flags"), UiKit.DetailTextColor);
        y += ctx.Font.LineSpacing + 2;
        foreach (FlagDecl decl in side.Dungeons.SelectMany(d => d.Flags))
        {
            bool fired = _world.Flags.Contains(decl.Name);
            y = DrawWrappedLine(ctx, x, y, maxWidth, bottom,
                FormatFlagRow(fired, decl),
                UiKit.RowTextColor);
        }
    }

    /// <summary>
    /// One word-wrapped line, clipping at the pane's bottom edge.
    /// Returns the y after the last drawn segment.
    /// </summary>
    private static float DrawWrappedLine(UiRenderContext ctx, float x, float y, float maxWidth, float bottom, string text, Color color)
    {
        float lineHeight = ctx.Font.LineSpacing + 2; // Game1's text line spacing

        foreach (string segment in WrapText(ctx.Font, text, maxWidth))
        {
            if (y + ctx.Font.LineSpacing > bottom)
            {
                return y; // clip — the scene sizes the pane (the DialogScene precedent)
            }

            ctx.Batch.DrawString(ctx.Font, segment, new Vector2(x, y), color);
            y += lineHeight;
        }

        return y;
    }

    /// <summary>
    /// Greedy word-wrap: whitespace-class split, empty words drop, a
    /// too-long word sits on its own line.
    /// </summary>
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

    private static string FormatFlagRow(bool fired, FlagDecl decl) =>
        Loc.Format(
            "Journal_FlagRow",
            fired ? Loc.Get("Journal_FlagChecked") : Loc.Get("Journal_FlagUnchecked"),
            decl.Name,
            decl.Purpose.ToString().ToLowerInvariant(),
            decl.Detail);

    private static string RewardSummary(QuestReward reward)
    {
        var parts = new List<string>(3);
        if (reward.Gold > 0)
        {
            parts.Add(Loc.Format("Journal_Gold", reward.Gold));
        }

        foreach (InventoryItem item in reward.Items)
        {
            parts.Add(Loc.Format("Journal_ItemReward", ItemName(item.ItemId), item.Qty));
        }

        return parts.Count > 0 ? string.Join(Loc.Get("Journal_RewardSeparator"), parts) : Loc.Get("Journal_NoReward");
    }

    /// <summary>
    /// Item display name via <see cref="ItemCatalog.ById"/>; an unknown id
    /// (corrupt arc) falls back to the raw id instead of throwing.
    /// </summary>
    private static string ItemName(string itemId)
    {
        try
        {
            return ItemCatalog.ById(itemId).Name;
        }
        catch (KeyNotFoundException)
        {
            return itemId;
        }
    }

    /// <summary>
    /// Status label keyed on the live world status; an unknown status
    /// degrades to the raw string. The giver renders as the raw npc id.
    /// </summary>
    private static string StatusLabel(Quest quest, string status) => status switch
    {
        "active" => Loc.Get("Journal_StatusInProgress"),
        "ready_to_turn_in" => Loc.Format("Journal_StatusReadyToTurnIn", quest.Giver),
        "completed" => Loc.Get("Journal_StatusCompleted"),
        _ => status,
    };

    private static string SideStatusLabel(string status) => status switch
    {
        "active" => Loc.Get("Journal_StatusInProgress"),
        "completed" => Loc.Get("Journal_StatusCompleted"),
        _ => status,
    };

    /// <summary>Arc quest by id, or null when the arc does not carry it.</summary>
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

    // One bordered panel behind the centered title (text position
    // unchanged: Padding horizontal inset, 2 px vertical padding, width
    // fitted to the measured text and capped at the screen margins).
    private void DrawTitlePanel(UiRenderContext ctx)
    {
        if (TitleText.Length == 0)
        {
            return;
        }

        int maxWidth = VirtualScreen.Width - 2 * Margin;
        int width = (int)Math.Ceiling(ctx.Font.MeasureString(TitleText).X) + 2 * UiKit.Padding;
        if (width > maxWidth)
        {
            width = maxWidth;
        }

        int height = (int)Math.Ceiling((double)ctx.Font.LineSpacing) + 4;
        int x = width >= maxWidth ? Margin : (VirtualScreen.Width - width) / 2;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt, new Rectangle(x, Margin - 2, width, height), inflate: 0);
    }

    // Bordered panel hugging the hint line (HintStrip draws text only, at
    // Bounds.Bottom - LineSpacing from Bounds.X; the panel preserves that
    // with Padding horizontal inset and 2 px vertical padding).
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (_hint.Text.Length == 0)
        {
            return;
        }

        string displayed = UiKit.Ellipsize(ctx.Font, _hint.Text, _hint.Bounds.Width);
        if (displayed.Length == 0)
        {
            return;
        }

        int width = (int)Math.Ceiling(ctx.Font.MeasureString(displayed).X) + 2 * UiKit.Padding;
        int maxWidth = _hint.Bounds.Width + UiKit.Padding;
        if (width > maxWidth)
        {
            width = maxWidth;
        }

        int y = _hint.Bounds.Bottom - (int)Math.Ceiling((double)ctx.Font.LineSpacing) - 2;
        int height = (int)Math.Ceiling((double)ctx.Font.LineSpacing) + 4;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(_hint.Bounds.X - UiKit.Padding, y, width, height), inflate: 0);
    }

    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}
