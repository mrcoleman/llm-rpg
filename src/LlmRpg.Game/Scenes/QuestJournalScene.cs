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

// M4 T3.2 — the quest journal (spec §16's journal row / A.12: "visible
// quests only; story quests appear as they unlock; pending-flag checklist
// per quest"; §11.1's quest model / A.2): the screen T3.3 routes to (Y on
// the status screen per D8 + the GuildScene "Quest Journal" row per §7).
// READ-ONLY screen — the card: no mutation, NO Autosave (nothing to save;
// the D11 triggers live in T3.4/T3.5/T4.1), no inference anywhere (D1 —
// every value is a pure function of the loaded records).
//
// ROWS (D1 — the journal filter): <see cref="QuestOps.VisibleQuests"/>'s
// rows (world order — world.json is the LIVE state, D5) filtered
// Status != "hidden" (a posted side quest is visible+hidden = "posted" on
// the giver's board per D1 — the tavern request board (T3.5) is its home,
// not the journal). Each row's CONTENT joins <see cref="TownState.Arc"/>
// by id (D5 — arc.json carries the full quest; world.json's QuestEntry
// carries the live status/visibility): "{title} — {status label}" (In
// progress / Ready to turn in — return to {giver} / Completed) + the kind
// detail "{kind} · {giver}" (story/side · giver npc id — the giver renders
// as the RAW id: the card names the {giver} field and no roster
// display-name resolution is pinned; M7's journal art pass is the polish
// candidate). Story quests "appear as they unlock" (the Visible flip —
// D1): the scene just renders what VisibleQuests yields — NO unlock logic
// here (T3.4's TurnIn is the flip's writer). COMPLETED rows carry
// <see cref="MenuRow.Dim"/> — the widget contract's dim (SlateGray +
// navigation skip + no activation): a completed quest cannot open the
// detail pane (the checklist is the pending-work list; D1's "completed
// rows dimmed"). Empty → the dim card-exact line (the GuildScene
// "No guild reserves" precedent).
//
// DETAIL PANE (Enter on a row — the card: description, giver, dungeon id,
// reward summary + the §16 pending-flag checklist): a MODE switch inside
// the scene (the GuildScene state machine's shape, scaled to two modes):
// List ↔ Detail, the detail ONE bordered <see cref="Panel"/> (the quest
// title as its title) over the same rectangle as the list. Lines: the
// description (greedy word-wrap — the DialogScene WrapLine rule, copied
// per scene as that helper is private), "Giver — {giver}", "Dungeon —
// {dungeon id}", "Reward — {summary}" (gold + "{name} ×{qty}" items —
// the ShopScene quantity idiom; item names via ItemCatalog.ById, GUARDED
// — an unknown id falls back to the raw id, the StatusScene equipment-
// guard precedent; gold ≤ 0 and no items render "—"), then the checklist:
// one row per <see cref="FlagDecl"/> — "[x]"/"[ ]" + flag name + "—
// {purpose} · {detail}" (the purpose renders as the enum's lowercase
// name — chest/door/teleport/monster; the detail is the declaration's
// purpose sentence). FIRED = the name ∈ TownState.World.Flags (the D12
// merged set — fired flags are the walk CLI's merge landing point).
//
// MODES + INPUT CONTRACT (TownScene/GuildScene's philosophy): the
// MenuList owns Up/Down/Enter (its per-instance edge bookkeeping + the
// Activated event); the Esc edge is the scene's (UiKit.JustPressed — a
// held key fires once) and is MODE-AWARE (the GuildScene chain): Detail →
// Esc walks back to List; List → Esc pops the scene stack
// (<see cref="TownGame.PopScene"/> — the StatusScene pattern: the scene
// never exits the game, ExitRequested stays false; the host hands the
// keyboard to the TOP scene, so town's Y/Esc stop firing while the journal
// is open). FEED ORDER IS THE BORN-MID-FLOW FIX (GuildScene's lesson,
// scaled): the list is fed EVERY frame (the Feed helper — the
// not-driven feed restores the selection, so Detail-mode keys cannot
// drift it) and the activation handler gates on the frame's STARTING mode
// (_frameMode — exactly ONE mode transition per frame, a Detail-mode
// Enter cannot re-open the pane). BORN-MID-FLOW GATE: the Y (status push)
// or Enter (guild row push — T3.3) that opens this scene is likely STILL
// HELD on the first fed frame and MenuList has no born seeding, so the
// first frame's activation is dropped (_acceptActivations); a phantom
// row-0 activation would open the first quest's detail pane on entry.
// The Esc that pops this scene is the PUSHING scene's resync problem
// (StatusScene needs a resume-resync for the journal push; GuildScene has
// _resumeResync already) — T3.3 owns that, documented in the card report.
//
// THREADING CONTRACT (Game1 / reuse map §4): the ctor reads NO files —
// TownState is already loaded (the title's create/load filled all six
// fields; T3.1/D12 filled Arc via ReadArc) and the ctor reads World + Arc
// from memory (§5's sketch line: "ctor reads TownState.World +
// TownState.Arc (in-memory)"). The ctor guards the two records it reads
// EXPLICITLY with a loud named-field InvalidOperationException (the
// TownScene/GuildScene convention — a null is a host bug, not player
// input; NOT TitleScene's degrade-gracefully style: that style guards
// corrupt PLAYER-editable saves; fabricating a world/arc here would
// INVENT data and hide the bug). Update/Draw touch render-thread state
// only — no file IO anywhere (read-only screen), no locks (the records
// are immutable and held by reference; nothing else mutates TownState
// while this scene owns the frame — only the TOP scene receives input).
//
// GUARDS (judgment calls — a corrupt/hand-edited save could disagree
// with itself; the starter campaigns never do):
//   1. A visible QuestEntry whose id is NOT in the arc (world.json and
//      arc.json disagree — hand-edited): the row degrades to the raw id
//      (no title/kind detail) and the detail pane renders a dim
//      "(no arc content …)" placeholder + the entry's dungeon id (the
//      StatusScene raw-id fallback precedent — never throw from the draw
//      loop).
//   2. An unknown status string (corrupt world.json): the status label
//      degrades to the raw string (the switch's fallback arm).
//   3. An unknown reward item id (corrupt arc.json): ItemCatalog.ById's
//      KeyNotFoundException degrades the item name to the raw id (the
//      StatusScene equipment-guard precedent).
//   No HeaderBar (judgment call — the card lists "header bar" among the
//   conventions, but §5's sketch pins the ctor to read ONLY World + Arc:
//   a HeaderBar would force Meta/Inventory reads + guards beyond the
//   card's named guards, and the card's named pattern source
//   StatusScene carries no HeaderBar). The centered title line
//   (the GuildScene/CastleScene title-beat shape) stands in for it.
//
// LAYOUT (1024×600, Margin 16 — the card's guidance): the centered title
// line ("Quest Journal" — §16's screen name) → the full-width quest list
// (MenuList — selection-follow scroll for a long arc; the viewport runs
// from the title's gap to the hint line) → the bottom-anchored hint
// strip. The detail pane reuses the list's rectangle. The band/line
// positions are computed in the ctor from the font's LineSpacing (the
// degraded fallback when the host font failed to load — Draw degrades to
// a cleared screen anyway). Width budget: the worst-case row label
// ("{title} — Ready to turn in — return to {giver}" at the conservative
// ~14.5 px/char advance) can touch the right-aligned kind detail on the
// longest stub titles — MenuList does not collision-manage (the
// scaffold-grade trade; the M7 art pass owns the polish).

/// <summary>
/// M4 T3.2 — the quest journal (spec §16's journal row / A.12): the
/// visible-quest list (D1 — <see cref="QuestOps.VisibleQuests"/> minus
/// the posted "hidden" side quests; story quests appear as they unlock —
/// the Visible flip is T3.4's, this scene only renders) with the
/// "{title} — {status label}" rows + the kind detail, the per-quest
/// detail pane (description, giver, dungeon id, reward summary + the
/// §16 pending-flag checklist — "[x]"/"[ ]" per <see cref="FlagDecl"/>,
/// fired = the name ∈ <see cref="WorldState.Flags"/>), and the empty
/// line. Enter opens the selected quest's detail (a mode switch); Esc
/// walks Detail → List → pop (the scene never exits the game —
/// ExitRequested stays false). Read-only: no mutation, no Autosave.
/// </summary>
/// <remarks>
/// <para>
/// The scene requires a fully loaded TownState with Arc filled (the
/// title's all-or-nothing create/load fills all six fields before town
/// pushes; T3.1/D12's ReadArc fill is part of that contract); the ctor
/// guards the two records it reads (World + Arc) EXPLICITLY — a null
/// fails loudly with a named-field message instead of a bare
/// NullReferenceException from the row build (a null is a host bug, not
/// player input). Corrupt record disagreements (a visible entry missing
/// from the arc, an unknown status/item id) degrade to placeholders/raw
/// ids instead of throwing from the draw loop (the guards in the file
/// header).
/// </para>
/// </remarks>
public sealed class QuestJournalScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — Margin = Game1's text margin convention (the card).
    private const int Margin = 16;
    private const int TitleGap = 12;  // gap: the title line → the list
    private const int HintGap = 8;    // gap: the list bottom → the hint strip

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~21px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the title (the §16 screen name — T3.3's guild row uses the
    // same words), the card's exact empty line, and the two per-mode hint
    // lines (the card: name the keys by WORD — the arrows ↑/↓ are NOT
    // inside the Dialogue font's regions; "·" is).
    private static string TitleText => Loc.Get("Journal_Title");
    private static string EmptyText => Loc.Get("Journal_Empty");
    private static string ListHintText => Loc.Get("Journal_ListHint");
    private static string DetailHintText => Loc.Get("Journal_DetailHint");

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>
    /// The scene's two modes (the GuildScene state machine's shape, scaled
    /// down): the List mode drives the quest menu; the Detail mode renders
    /// the selected quest's pane (text only — no widget of its own).
    /// Private: the mode is scene state.
    /// </summary>
    private enum JournalMode
    {
        List,
        Detail,
    }

    private readonly TownGame _host;

    // The loaded records (ctor-guarded non-null) — held by reference
    // (immutable; nothing mutates TownState while this scene owns the
    // frame). World feeds the checklist's fired test; Arc feeds every
    // content join (D5).
    private readonly WorldState _world;
    private readonly StoryArcFile _arc;
    private readonly CampaignScript? _script;

    // The journal rows' backing entries — <see cref="QuestOps.VisibleQuests"/>'s
    // output filtered Status != "hidden" (D1), in world order, PARALLEL to
    // the menu rows 1:1 (the empty placeholder breaks the parallelism only
    // when the list is empty — and a dim row never activates).
    private readonly IReadOnlyList<QuestEntry> _entries;

    // The ctor-computed layout anchor (the TownScene precedent): _band =
    // one text row's height.
    private readonly int _band;

    // The T3.2 widgets: the quest list + the detail pane's frame (its title
    // is set on every draw — the Panel widget only frames) + the hint.
    private readonly MenuList _quests;
    private readonly Panel _detail;
    private readonly HintStrip _hint;

    private JournalMode _mode = JournalMode.List;

    // The mode at the TOP of the current frame (set first thing in Update —
    // the GuildScene discipline): the activation handler gates on THIS, so
    // exactly ONE mode transition can happen per frame (a Detail-mode Enter
    // cannot re-open the pane on the same press that closed it).
    private JournalMode _frameMode = JournalMode.List;

    // The list row index the Detail mode shows (set only by the activation
    // handler's validated index — always a legal _entries index past that).
    private int _detailIndex = -1;

    // The born-mid-flow activation gate (the input contract above): the
    // first fed frame drops the list's activation (the pushing Y/Enter is
    // likely still held), frame 2+ accepts.
    private bool _acceptActivations;

    // The scene-level edge bookkeeping for Esc (the list owns its own
    // Up/Down/Enter edges — the JustPressed pattern, a held key fires once).
    private KeyboardState _previousKeyboard = new();

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// Always false — the scene NEVER exits the game (the card: Esc → pop,
    /// the StatusScene pattern). The List mode's Escape pops the host's
    /// scene stack (<see cref="TownGame.PopScene"/>) back to the pushing
    /// screen (status or guild — T3.3's routes); the Detail mode's Escape
    /// walks back to the List instead.
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (World
    /// behind the rows + the checklist's fired test, Arc behind every
    /// content join — §5's sketch: "ctor reads TownState.World +
    /// TownState.Arc (in-memory)"), <see cref="TownGame.PopScene"/> (the
    /// Esc → pop transition) and the internal Batch/Font render accessors.
    /// REQUIREMENT: the host's TownState is fully loaded WITH Arc filled
    /// (the title's all-or-nothing create/load fills all six fields —
    /// T3.1/D12's ReadArc fill is part of that contract). The ctor guards
    /// the two records it reads EXPLICITLY: a null fails loudly with a
    /// named-field <see cref="InvalidOperationException"/> (a host bug,
    /// not player input — the TownScene/GuildScene convention), never a
    /// bare NullReferenceException from the row build.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not fully loaded (a null World/Arc —
    /// unreachable via the routing paths; a host bug).
    /// </exception>
    public QuestJournalScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // The explicit null guards (the TownScene/GuildScene convention):
        // the routing paths (T3.3 — status Y / guild row) push this scene
        // only with a campaign loaded, so a null here fails LOUDLY with a
        // named-field message instead of a bare NullReferenceException from
        // the row build. NOT TitleScene's degrade-gracefully style: that
        // style guards corrupt PLAYER-editable saves; fabricating a
        // world/arc here would INVENT data and hide the host bug.
        _world = host.TownState.World
            ?? throw new InvalidOperationException(
                "TownState.World is null — the host must load a campaign before pushing QuestJournalScene (a host bug, not player input).");
        _arc = host.TownState.Arc
            ?? throw new InvalidOperationException(
                "TownState.Arc is null — the host must fill TownState.Arc (T3.1's ReadArc fill, D12) before pushing QuestJournalScene (a host bug, not player input).");
        _script = host.TownState.Script;

        // The band sizing (the TownScene precedent): one LineSpacing+2 row;
        // the font measures the line, the degraded fallback only when the
        // host font failed to load.
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        int listY = Margin + _band + TitleGap;
        int listBottom = VirtualScreen.Height - Margin - _band - HintGap; // above the hint strip (no toast band — read-only screen)
        int listHeight = Math.Max(_band, listBottom - listY);
        Rectangle listBounds = new(Margin, listY, VirtualScreen.Width - 2 * Margin, listHeight);

        // The rows (D1 — the journal filter + the D5 content join): the
        // visible entries minus the posted "hidden" side quests, in world
        // order; each row's content joins the arc by id. GUARDED: a
        // visible entry missing from the arc degrades to the raw id (the
        // file header's judgment call 1 — never throw from the draw loop).
        var entries = new List<QuestEntry>();
        var rows = new List<MenuRow>();
        foreach (QuestEntry entry in QuestOps.VisibleQuests(_world))
        {
            if (entry.Status == "hidden")
            {
                continue; // D1 — a posted side quest lives on the tavern board (T3.5), not the journal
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
            rows.Add(new MenuRow(EmptyText, Dim: true)); // the card's exact empty line (the GuildScene precedent)
        }

        _entries = entries;

        _quests = new MenuList(listBounds, rows);
        _quests.Activated += OnQuestActivated;

        _detail = new Panel(listBounds, ""); // the title is set per draw (the quest's)

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            ListHintText);
    }

    /// <summary>
    /// Creates the single 1×1 white texture every widget fill/border tints
    /// from (the TitleScene pattern — no per-frame texture creation). The
    /// host provides the shared SpriteBatch + Dialogue font.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });
        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>
    /// One frame of scene logic — no file IO (the threading contract in the
    /// file header; the read-only screen fires no Autosave). The list takes
    /// the frame's keyboard EVERY frame (the Feed helper — the not-driven
    /// feed keeps its edge bookkeeping fresh and restores the selection);
    /// the mode gates what acts, and the Esc edge is the scene's
    /// (JustPressed — a held key fires once): Detail walks back to List,
    /// List pops the scene stack.
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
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
                    _host.PopScene(); // Esc → pop (the card — the scene never exits the game)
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

    /// <summary>
    /// One frame of scene rendering — clear + the title line + the mode's
    /// content + the hint, ONE Begin/End per frame (the POC-2 pattern).
    /// Mirrors Game1's font degradation: no font → cleared screen, no text
    /// (the failure was logged once in the host's LoadContent). No file IO
    /// — every value is a pure function of the loaded records, evaluated
    /// here (the PartyBar precedent).
    /// </summary>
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

        _hint.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// Feeds one list the frame's keyboard and restores its selection when
    /// the list is NOT the driven mode's (the GuildScene Feed — the
    /// every-frame feed keeps the widget's edge bookkeeping fresh — a key
    /// held across a mode switch cannot phantom-activate — while the
    /// restore cancels the selection drift the feed would otherwise cause
    /// on a list the player is not driving).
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
    /// The list's Enter activation — opens the selected quest's detail
    /// pane. GATED (the file header's input contract): the born-mid-flow
    /// gate (the first fed frame drops the activation — the pushing
    /// Y/Enter is likely still held) and the frame's STARTING mode (exactly
    /// ONE mode transition per frame — a Detail-mode Enter cannot re-open
    /// the pane). The index is always a legal row index (MenuList
    /// activates only a non-dim selection; the empty placeholder row is
    /// dim) — the bounds check is defensive only.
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

    /// <summary>The per-mode hint line (the card: name the keys by word —
    /// the arrows are not inside the Dialogue font's regions).</summary>
    private static string HintText(JournalMode mode) => mode switch
    {
        JournalMode.List => ListHintText,
        JournalMode.Detail => DetailHintText,
        _ => "",
    };

    /// <summary>
    /// The Detail mode's pane — the quest's bordered frame (the quest title
    /// as its title; the raw id on the corrupt-save degradation) over the
    /// list's rectangle, then the card's content lines: the description
    /// (word-wrapped), "Giver — {giver}", "Dungeon — {dungeon id}", "Reward
    /// — {summary}", then the §16 pending-flag checklist — one row per
    /// <see cref="FlagDecl"/>: "[x]"/"[ ]" + flag name + "— {purpose} ·
    /// {detail}" (fired = the name ∈ <see cref="WorldState.Flags"/> — the
    /// D12 merged set). Lines CLIP at the pane's bottom edge (the
    /// DialogScene/PartyBar precedent — the scene sizes the band).
    /// GUARDED (judgment call 1): a visible entry missing from the arc
    /// renders the dim disagreement placeholder + the entry's dungeon id
    /// instead of throwing from the draw loop.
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
    /// One word-wrapped content line: the greedy wrap (the DialogScene
    /// WrapLine rule — whitespace-class split, empty words drop, a
    /// too-long word sits on its own line) drawn segment by segment at
    /// <paramref name="y"/> in <paramref name="color"/>, CLIPPING at the
    /// pane's bottom edge (the DialogScene/PartyBar precedent — the scene
    /// sizes the band). Returns the y after the last drawn segment (the
    /// caller advances per line).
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
    /// The greedy word-wrap (the DialogScene WrapLine rule, copied — that
    /// helper is private and the wrap is this scene's only prose surface):
    /// whitespace-class split (defense against hand-edited newlines/tabs),
    /// empty words drop (consecutive spaces collapse), a too-long single
    /// word sits on its own line (overflow — pathological only; the quest
    /// text is prose).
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

    /// <summary>
    /// The reward summary (the card's "reward summary"): "{gold} gold" +
    /// one "{name} ×{qty}" part per item stack (the ShopScene quantity
    /// idiom — "×" is inside the Dialogue font's regions), joined with
    /// " · "; gold ≤ 0 parts drop (the D7 non-negative validation — a zero
    /// gold row reads as noise) and an empty reward renders "—" (the
    /// StatusScene empty-slot idiom).
    /// </summary>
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
    /// The item's display name via <see cref="ItemCatalog.ById"/>,
    /// GUARDED (judgment call 3 — the StatusScene equipment-guard
    /// precedent): an unknown id (a corrupt arc.json reward) falls back to
    /// the raw id instead of throwing from the draw loop.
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
    /// The status label for a row (the card: In progress / Ready to turn in
    /// — return to {giver} / Completed) — keyed on the LIVE world status
    /// (D5 — world.json's QuestEntry is the single source for status; the
    /// arc's status is the birth state). GUARDED (judgment call 2): an
    /// unknown status string (corrupt world.json) degrades to the raw
    /// string. The giver renders as the quest's raw npc_id (the card names
    /// the {giver} field; no roster display-name resolution is pinned).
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

    /// <summary>
    /// The arc content join (D5 — arc.json carries the full quest): the
    /// quest with <paramref name="questId"/>, or null when the arc does
    /// not carry it (judgment call 1 — the row/pane degrade to the raw id
    /// + placeholder instead of throwing).
    /// </summary>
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

    /// <summary>One centered text line at <paramref name="y"/> (the
    /// GuildScene title-beat shape — the centering is TitleScene's).</summary>
    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}
