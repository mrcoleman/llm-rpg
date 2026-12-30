using LlmRpg.Core.Themes;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// M2 T5.1 + M3 T3.5 + M4 T3.3 — the Guild Hall (spec A.4 §7's guild row + A.7
// §8.1/§8.2; D1/D6/D7/D11/D12 + M4 D8): the scene town pushes on the Guild Hall
// row (T4.1's routing seam — T5.1 swapped case 0's arrival-milestone toast
// for this push). The two member lists — the guild RESERVES left, the
// ACTIVE party right (§8.1: "assign up to 6 to the active party", the rest
// stay in the guild) — the top-level hire row, the Quest Journal row
// (M4 T3.3 — §7's deterministic service; Enter pushes QuestJournalScene)
// + the Guildmaster TALK row (M3 T3.5 — §7's guild NPC; Enter pushes
// M3 T3.3's DialogScene), the per-member action menu, the rename field
// and the class-change target list. Every successful op replaces
// TownState.Party and fires the host's Autosave() (the card's rule — see
// Commit); a rejected op toasts the domain's own message and leaves the
// party untouched (the pure ops throw BEFORE any list is built).
//
// MODES (a small state machine — the card leaves the rendering open; the
// choice here is REPLACEMENT, the card's allowed "replaces or overlays":
// each sub-mode draws its own centered column in place of the two lists):
//   List         the two member lists + the hire row + the Quest Journal
//                row (M4 T3.3) + the Guildmaster talk row (T3.5).
//                Left/Right switches the driven panel, Up/Down selects
//                inside it, Enter on a member opens Actions, Enter on the
//                hire row runs the hire directly (no member action menu),
//                Enter on the journal row pushes QuestJournalScene, Enter
//                on the talk row pushes DialogScene. Esc → PopScene (town).
//   Actions      the selected member's rows (reserve: "Recruit to active" /
//                "Rename" / "Class change…"; active: "Dismiss to reserves" /
//                "Rename" / "Class change…"). Esc → List.
//   Rename       the TextInput prefilled with the member's current name.
//                Enter confirms — the SCENE validates (a blank name toasts
//                and the sub-mode stays); Esc cancels (text discarded).
//   ClassChange  the eligible target classes (empty → the dim "no eligible
//                class" row, which navigation skips). Enter changes;
//                Esc → Actions.
//
// TALK ROW (T3.5 — §7's guild NPC column: "Guildmaster (flavor, party
// welcome)"): "Guildmaster" → Enter pushes DialogScene(host,
// "guildmaster") (D6's roster id; T3.3's ctor guards the id against
// TownGame.Roster). The row sits in the RESERVES column as the LAST row,
// AFTER the hire row (the hire-row precedent: the reserves column carries
// the hall's top-level non-member rows, kept distinct from the member rows
// by index — _talkRowIndex). The row label is the ROLE (no em-dash hint —
// the NPC's name/role shows inside DialogScene's portrait, D15; the T3.4
// tavern precedent). The ACTIVE column and every sub-mode (Actions/
// Rename/ClassChange) are untouched; the flavor line stays as scene
// dressing (D1 — the conversation arrives via the talk row).
//
// QUEST JOURNAL ROW (M4 T3.3 — §7's deterministic service; A.10's guild
// row lists "quest journal" among the DETERMINISTIC services, the
// Guildmaster the LLM-NPC column): "Quest Journal" (the card's exact
// string — the journal scene's §16 title uses the same words) → Enter
// pushes QuestJournalScene(host) via PushJournal (the PushTalk shape +
// the _resumeResync raise — the journal's List-mode Esc pop must not
// phantom this scene's edges; the journal's OWN born-mid-flow gate
// covers the activating Enter on its first fed frame — T3.2). PLACEMENT
// JUDGMENT (the card: "place the row per its pattern, document the
// choice"): BETWEEN the hire row and the talk row — the reserves
// column's top-level rows group the hall's deterministic services first
// (hire + journal), the NPC-conversation talk row stays LAST per T3.5's
// recorded placement; _hireRowIndex is unchanged, _journalRowIndex is
// new, _talkRowIndex shifts one (still last). No existing row's behavior
// moves (talk still pushes DialogScene; the hire/recruit/party ops are
// untouched). D8 (the journal placement ruling): the journal is reachable
// from HERE (§7's guild service) AND from the status screen's Y (town →
// Y → status → Y → journal — StatusScene's header records the same
// interpretation).
//
// INPUT CONTRACT (TownScene/TitleScene's philosophy): EVERY input widget
// takes the frame's keyboard EVERY frame; the mode/panel gates what acts.
// FEED ORDER IS THE BORN-MID-FLOW FIX (TitleScene's lesson): the widget a
// mode switch will PROMOTE is fed BEFORE the widget whose handler triggers
// the switch, so the promoting frame cannot leak its Enter into the promoted
// widget's stale edge bookkeeping (a held Enter would phantom-activate its
// row 0). Order: classes → actions → reserves → active. FEED ORDER ALONE IS
// NOT ENOUGH, though: a switch inside an EARLIER-fed widget's handler moves
// the mode before the LATER widgets run, and their handlers would then see
// the NEW mode and act on the same Enter (the shape: a committed recruit
// backs out to List, then the reserves list re-opens the action menu on the
// very same press). The activation handlers therefore gate on the frame's
// STARTING mode (_frameMode — set first thing in Update): exactly ONE mode
// transition can happen per frame. The rename field is
// RECREATED on every entry (TitleScene: "recreating IS the reset") and seeds
// its own bookkeeping on its first fed frame. The scene ALSO mirrors
// TownScene/LabyrinthScene's born-mid-flow activation gate: the Enter that
// pushed this scene is likely STILL HELD on the first fed frame and
// MenuList has no born seeding, so the first frame's activations are dropped
// (_acceptActivations). Panel focus: Left/Right (a judgment call — the card
// lists two side-by-side lists and no switch key; StatusScene's Left/Right
// tab precedent) picks which list Enter acts on. The UNFOCUSED list is still
// fed (fresh bookkeeping) and its selection is restored afterwards, so the
// every-frame feed cannot drift a list the player is not driving.
//
// M7 T5.1 (D10) — the double-highlight fix: panel focus ALSO gates the
// selection band (MenuList.Focused, Widgets.cs) — the un-driven list renders
// every row unselected (dim-detail styling unchanged) while keeping its
// SelectedIndex, so EXACTLY ONE band is visible on the guild screen at all
// times (the m2-phase-6 playtest's "both columns can show a selection band"
// note — closed). The per-frame assignment sits at the end of Update (after
// the mode switch — a panel switch takes effect on the same frame).
//
// THREADING CONTRACT (Game1 / reuse map §4): the ctor reads NO files —
// TownState is already loaded (the title's create/load filled all five
// fields; the ctor guards Meta/Party EXPLICITLY with a loud named-field
// InvalidOperationException — a null is a host bug, not player input, the
// TownScene/LabyrinthScene convention rather than a !-assumption). Update
// touches render-thread state only; the ONE file-IO call is the per-op
// Autosave() on an explicit action (the POC-2 synchronous-save precedent —
// never per frame).
//
// LAYOUT (1024×600, Margin 16 — the card's guidance): the title line
// ("Guild Hall") → the guildmaster flavor line (D1 dressing — T3.5) → the two
// column labels (reserves LEFT / active RIGHT) → the two lists side by side
// → the toast band (stacks upward above the hint line; ToastRows=2,
// TownScene's precedent, so a full stack cannot reach the lists' last rows —
// M2 toasts never expire) → the bottom-anchored hint strip. The sub-modes
// reuse the label band for the member header line and the lists' viewport
// for their centered column. The band/line positions are computed in the
// ctor from the font's LineSpacing (the degraded fallback when the host font
// failed to load — Draw degrades to a cleared screen anyway).
/// <summary>
/// M2 T5.1 + M3 T3.5 + M4 T3.3 — the Guild Hall (spec §7 guild row / §8.1 roster &amp;
/// party / §8.2 class thresholds): the guild RESERVES list and the ACTIVE
/// party list side by side, the top-level "Hire a new level-1 character…"
/// row, the Quest Journal row (M4 T3.3 — Enter pushes
/// <see cref="QuestJournalScene"/>) and the Guildmaster talk row (T3.5 —
/// Enter pushes <see cref="DialogScene"/>), the per-member action menu (recruit /
/// dismiss / rename / class change), the rename field and the class-change
/// target list. Every successful op replaces <see cref="TownState.Party"/>
/// and fires <see cref="TownGame.Autosave"/>; a rejected op toasts and
/// leaves the party untouched. Esc walks the mode stack back to town (the
/// scene never exits the game).
/// </summary>
/// <remarks>
/// <para>
/// The scene requires a fully loaded TownState (the title's all-or-nothing
/// create/load fills all five fields before town pushes); the ctor guards the
/// two records it reads EXPLICITLY — a null fails loudly with a named-field
/// message instead of a bare NullReferenceException from the list build (a
/// null is a host bug, not player input). The guildmaster line is D1
/// dressing (the conversation arrives via the talk row — T3.5).
/// </para>
/// </remarks>
public sealed class GuildScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — Margin = Game1's text margin convention (the card).
    private const int Margin = 16;
    private const int TitleGap = 4;      // gap: the title line → the flavor line
    private const int FlavorGap = 12;    // gap: the flavor line → the label/header band
    private const int LabelGap = 4;      // gap: the label band → the lists / the sub-mode column
    private const int ColumnGap = 12;    // gap: the reserves column ↔ the active column
    private const int SubWidth = 480;    // the centered sub-mode column (actions / class change / rename)
    private const int FieldHeight = 36;  // the rename TextInput's height (TitleScene's FieldHeight)
    private const int ToastRows = 2;     // the toast band's row budget (TownScene's precedent)
    private const int ToastGap = 8;      // gap: the toast band ↔ the hint line / the lists' bottom

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the dressing title + the D1 guildmaster flavor line (T3.5
    // dropped the stale "(Conversation arrives in M3.)" parenthetical —
    // the conversation arrives via the talk row), the two column labels,
    // the hire row (the card's exact string), the JOURNAL row label
    // (M4 T3.3 — §7's deterministic service; the card's exact string —
    // the journal scene's §16 title uses the same words), the TALK row
    // label (T3.5 — §7's guild NPC; the ROLE is the label's primary text,
    // the NPC's name/role shows inside DialogScene's portrait (D15) —
    // judgment call: no em-dash hint) and the two empty-state lines
    // (judgment calls 3 and the card's class-change rule). The keys are
    // named by WORD in the hints (the arrows ↑/↓ and → are NOT inside the
    // Dialogue font's regions; "·", the em dash and the ellipsis are).
    private static string TitleText => ThemePackRegistry.Current.Town.Location("guild").Label;
    private static string FlavorText => ThemePackRegistry.Current.Town.Location("guild").Flavor;
    private static string ReservesLabel => Loc.Get("Guild_ReservesLabel");
    private static string ActiveLabel => Loc.Get("Guild_ActiveLabel");
    private static string HireRowText => Loc.Get("Guild_HireRow");
    private static string JournalRowText => Loc.Get("Guild_JournalRow");
    private static string GuildmasterRowText => Loc.Get("Guild_GuildmasterRow");
    private static string NoReservesText => Loc.Get("Guild_NoReserves");
    private static string NoEligibleClassText => Loc.Get("Guild_NoEligibleClass");

    // The action-menu rows (the card's exact strings — the first row differs
    // per panel; Rename and Class change… share indices 1 and 2).
    private static string RecruitRowText => Loc.Get("Guild_RecruitRow");
    private static string DismissRowText => Loc.Get("Guild_DismissRow");
    private static string RenameRowText => Loc.Get("Guild_RenameRow");
    private static string ClassChangeRowText => Loc.Get("Guild_ClassChangeRow");

    // The per-mode hint lines (the card: "adapt to the active mode").
    private static string ListHintText => Loc.Get("Guild_HintList");
    private static string ActionsHintText => Loc.Get("Guild_HintActions");
    private static string RenameHintText => Loc.Get("Guild_HintRename");
    private static string ClassChangeHintText => Loc.Get("Guild_HintClassChange");

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>
    /// The scene's modes (the card's discretion — the state machine in the
    /// file header). Private: the mode is scene state; the widgets only ever
    /// see rows/text.
    /// </summary>
    private enum GuildMode
    {
        List,
        Actions,
        Rename,
        ClassChange,
    }

    /// <summary>
    /// Which of the two side-by-side lists Enter acts on (Left/Right
    /// switches — the file header's input contract).
    /// </summary>
    private enum GuildPanel
    {
        Reserves,
        Active,
    }

    private readonly TownGame _host;

    // The loaded party file — guarded in the ctor (a null is a host bug) and
    // REPLACED on every committed op (the pure ops return a new PartyFile;
    // nothing else mutates TownState.Party while this scene owns the frame).
    private PartyFile _party;

    // The ctor-computed layout anchors (the TownScene precedent): _band = one
    // text row's height; _labelY = the label/header band's y.
    private readonly int _band;
    private readonly int _labelY;

    // The T3.2 widgets. _reserves/_active are the two list-mode panels;
    // _actions/_classes are the sub-mode menus — created ONCE with empty rows
    // and swapped on entry (TitleScene's _loadOldMenu pattern), so their edge
    // bookkeeping stays fresh across mode switches.
    private readonly MenuList _reserves;
    private readonly MenuList _active;
    private readonly MenuList _actions;
    private readonly MenuList _classes;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    // The rename field — RECREATED on every entry (a fresh TextInput IS the
    // reset; it also seeds its own bookkeeping on its first fed frame, so the
    // activating Enter cannot phantom-confirm). Non-nullable past the ctor.
    private TextInput _renameInput = null!;
    private readonly Rectangle _renameBounds;

    // The hire row's index inside the reserves list (the placement
    // judgment call in the file header; M4 T3.3's journal row + T3.5's
    // talk row sit after it); set on every rebuild.
    private int _hireRowIndex;

    // The journal row's index inside the reserves list (M4 T3.3 — §7's
    // deterministic service; BETWEEN the hire row and the talk row per the
    // placement judgment call in the file header); set on every rebuild.
    private int _journalRowIndex;

    // The talk row's index inside the reserves list (T3.5 — the hall's
    // LAST top-level row, AFTER the hire row per the hire-row precedent;
    // M4 T3.3's journal row sits between the hire row and it: the reserves
    // column carries the hall's top-level non-member rows, kept distinct
    // from the member rows by index); set on every rebuild.
    private int _talkRowIndex;

    // The class-change target rows' backing list (the FILTERED candidates —
    // the handler maps the activated index 1:1 onto it; an empty list means
    // the dim "no eligible class" row, which never activates).
    private IReadOnlyList<ClassDef> _classTargets = [];

    private GuildMode _mode = GuildMode.List;
    private GuildPanel _panel = GuildPanel.Reserves;

    // The mode at the TOP of the current frame (set first thing in Update).
    // The activation handlers gate on THIS, not on _mode: exactly ONE mode
    // transition can happen per frame, so a mode switch inside an earlier-fed
    // widget's handler cannot let a LATER-fed widget act on the same frame's
    // Enter. (TitleScene solves the mirror case with feed ORDER — the promoted
    // widget is fed before the widget whose handler promotes it; a single order
    // cannot cover BOTH directions here, because List→Actions promotes the
    // actions menu above the member lists while Actions→List promotes the
    // member lists above the actions menu. Feeding every widget keeps the edge
    // bookkeeping fresh — a held key across a switch cannot phantom-activate —
    // and this gate keeps one press from firing two widgets.)
    private GuildMode _frameMode = GuildMode.List;

    // The member the sub-modes act on (its id — the record is re-resolved
    // from the party on every read, so a rename/class change shows the new
    // state immediately). Null only before the first entry.
    private string? _targetId;

    // The born-mid-flow activation gate (the input contract above): the
    // first fed frame drops every list's activation (the town Enter is likely
    // still held), frame 2+ accepts.
    private bool _acceptActivations;

    // The scene-level edge bookkeeping for Left/Right/Esc (the menus own
    // their own Up/Down/Enter edges — the JustPressed pattern, a held key
    // fires once).
    private KeyboardState _previousKeyboard = new();

    // The resume resync (the TownScene.PushTownScene precedent, on the
    // location-scene side): the talk row PUSHES DialogScene and this
    // scene's edge bookkeeping freezes while the dialog is on top — the
    // dialog's pop key (Esc) may still be held on the pop frame, reading
    // as a fresh Esc edge against the frozen bookkeeping and popping this
    // scene one level too soon (the T3.4 smoke's phantom double-pop: ONE
    // Esc walked dialog → guild → town, and the player's NEXT Esc then
    // autosaved + exited town). The Esc edge lives inside the
    // switch (_mode)'s List case; the resync block at the TOP of Update
    // covers it — the Left/Right edges are covered by the same resync
    // (harmless and correct: the pop key is Esc, but resyncing the whole
    // bookkeeping is the pattern). Raised on the talk-row push (PushTalk)
    // AND the journal-row push (PushJournal — M4 T3.3, the same shape: the
    // journal's List-mode Esc pops back here); the consumer is the top of
    // Update.
    private bool _resumeResync;

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// Always false — the scene NEVER exits the game (the card: Esc → town).
    /// The List mode's Escape pops the host's scene stack
    /// (<see cref="TownGame.PopScene"/>) back to the town hub; town's
    /// resume-resync flag (raised by TownScene's push of this scene — the
    /// T4.2 lesson) covers the pop frame's held key on the town side.
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (Meta
    /// behind the D12 hire seed, Party behind both lists),
    /// <see cref="TownGame.Autosave"/> (the per-op trigger — the card's
    /// rule), <see cref="TownGame.PopScene"/> (the Esc → town transition) and
    /// the internal Batch/Font render accessors. REQUIREMENT: the host's
    /// TownState is fully loaded (the title's all-or-nothing create/load
    /// fills all five fields before town pushes). The ctor guards the two
    /// records it reads EXPLICITLY: a null fails loudly with a named-field
    /// <see cref="InvalidOperationException"/> (a host bug, not player input
    /// — the TownScene convention), never a bare NullReferenceException from
    /// the list build.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not fully loaded (a null Meta/Party —
    /// unreachable via town's push path; a host bug).
    /// </exception>
    public GuildScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // The explicit null guards (judgment call 5 — the TownScene/
        // LabyrinthScene convention): town pushes this scene only with a
        // campaign loaded, so a null here fails LOUDLY with a named-field
        // message instead of a bare NullReferenceException from the list
        // build (or from the D12 seed's Meta.Seed read). NOT
        // TitleScene's degrade-gracefully style: that style guards corrupt
        // PLAYER-editable saves; fabricating default meta/party here would
        // INVENT data (a wrong seed, a false roster) and hide the host bug.
        CampaignMeta meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes GuildScene (a host bug, not player input).");
        _party = host.TownState.Party
            ?? throw new InvalidOperationException(
                "TownState.Party is null — the host must load a campaign before town pushes GuildScene (a host bug, not player input).");

        // The band sizing (the TownScene precedent): one LineSpacing+2 row;
        // the font measures the line, the degraded fallback only when the
        // host font failed to load.
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        int flavorY = Margin + _band + TitleGap;
        _labelY = flavorY + _band + FlavorGap; // the column labels / the member header band
        int listY = _labelY + _band + LabelGap;

        // The toast band stacks UPWARD from its bottom edge (ToastStack's
        // render rule — the band's top edge is decorative): the bottom edge
        // sits above the hint line (Bottom − LineSpacing), and the band's row
        // budget (ToastRows) caps the stack so a full stack (M2 toasts never
        // expire) cannot reach the lists' last rows.
        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        // The two columns split the content width (Margin .. VirtualScreen.Width −
        // Margin) around ColumnGap; the viewport runs from the label band's
        // gap to the toast band — MenuList clips to the bounds height and
        // follows the selection (a large roster scrolls; the starter
        // 4+4 fixture plus the hire row fits the budgeted 340 px).
        int columnWidth = (VirtualScreen.Width - 2 * Margin - ColumnGap) / 2;
        int rightX = Margin + columnWidth + ColumnGap;
        int listHeight = Math.Max(_band, toastTop - ToastGap - listY);

        _reserves = new MenuList(new Rectangle(Margin, listY, columnWidth, listHeight), []);
        _reserves.Activated += OnReservesActivated;

        _active = new MenuList(new Rectangle(rightX, listY, columnWidth, listHeight), []);
        _active.Activated += OnActiveActivated;

        // The sub-mode menus share ONE centered column (the card's allowed
        // "replaces" rendering): the actions menu and the class-change list
        // both sit where the two lists were, under the member header line.
        int subX = (VirtualScreen.Width - SubWidth) / 2;
        _actions = new MenuList(new Rectangle(subX, listY, SubWidth, listHeight), []);
        _actions.Activated += OnActionsActivated;

        _classes = new MenuList(new Rectangle(subX, listY, SubWidth, listHeight), []);
        _classes.Activated += OnClassesActivated;

        _renameBounds = new Rectangle(subX, listY, SubWidth, FieldHeight);
        _renameInput = new TextInput(_renameBounds); // replaced on every rename entry

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            ListHintText);

        _toasts = new ToastStack(
            new Rectangle(Margin, toastTop, VirtualScreen.Width - 2 * Margin, ToastRows * _band),
            ToastRows);

        RebuildLists();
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
        _backdrop = TownChrome.LoadLocation(_host.Assets, "guild");
    }

    /// <summary>
    /// One frame of scene logic — no file IO except the per-op Autosave() on
    /// an explicit action (the threading contract in the file header). Every
    /// widget takes the frame's keyboard (the feed order is the born-mid-flow
    /// fix — the file header); the mode/panel gates what acts, and the
    /// Left/Right/Esc edges are the scene's (JustPressed — a held key fires
    /// once).
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        _frameMode = _mode; // the activation handlers gate on the frame's STARTING mode (the field doc)

        if (_resumeResync)
        {
            // The pop frame: resync BEFORE edge detection — the dialog's
            // pop key (Esc) may still be held; against the frozen
            // bookkeeping it would read as a fresh Esc edge and pop this
            // scene one level too soon (the TownScene _resumeResync
            // precedent, location-scene side — the field doc). Also pick up
            // any party change made by a pushed scene (the create-character
            // flow commits a new roster member on top of this scene).
            _resumeResync = false;
            _previousKeyboard = keyboard;
            if (_host.TownState.Party is PartyFile liveParty && !ReferenceEquals(liveParty, _party))
            {
                _party = liveParty;
                RebuildLists();
            }
        }

        // Feed order = reverse transition order (TitleScene's lesson): the
        // widget a mode switch will promote is fed BEFORE the widget whose
        // handler triggers the switch, so the promoting frame's Enter cannot
        // leak into the promoted widget's stale bookkeeping.
        Feed(_classes, _mode == GuildMode.ClassChange, keyboard);
        Feed(_actions, _mode == GuildMode.Actions, keyboard);
        Feed(_reserves, _mode == GuildMode.List && _panel == GuildPanel.Reserves, keyboard);
        Feed(_active, _mode == GuildMode.List && _panel == GuildPanel.Active, keyboard);

        _acceptActivations = true; // frame 2+ accepts — the born-mid-flow gate (the file header)

        switch (_mode)
        {
            case GuildMode.List:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left))
                {
                    _panel = GuildPanel.Reserves;
                }
                else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right))
                {
                    _panel = GuildPanel.Active;
                }

                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    _host.PopScene(); // Esc → town (the card — the scene never exits the game)
                }

                break;

            case GuildMode.Actions:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(GuildMode.List); // one level back
                }

                break;

            case GuildMode.Rename:
                // The field is fed ONLY here (it is recreated on every entry,
                // so its first fed frame seeds its own bookkeeping — the
                // activating Enter cannot phantom-confirm). Its Esc raises
                // Cancelled and its Enter raises Confirmed; both handlers
                // move the mode, so no scene-level edge is needed.
                _renameInput.Update(keyboard);
                break;

            case GuildMode.ClassChange:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(GuildMode.Actions); // one level back
                }

                break;
        }

        // M7 T5.1 (D10) — the focus plumbing: the selection band renders
        // EXCLUSIVELY on the driven panel in List mode (MenuList.Focused gates
        // the band + gold colors in Widgets.cs), so exactly ONE band is
        // visible on the guild screen at all times. The un-driven list keeps
        // its SelectedIndex (the handlers' recruit/dismiss targets are
        // unaffected — the band returns when the panel is driven again) and
        // renders every row unselected. The sub-modes draw ONE widget each
        // (default Focused=true — the band renders as before there); the
        // assignment runs EVERY frame (after the mode switch, so a panel
        // switch takes effect on the same frame) and costs nothing when the
        // value is unchanged.
        _reserves.Focused = _mode == GuildMode.List && _panel == GuildPanel.Reserves;
        _active.Focused = _mode == GuildMode.List && _panel == GuildPanel.Active;

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// One frame of scene rendering — clear + the dressing title + the
    /// flavor line + the mode's content + the hint + the toasts, ONE
    /// Begin/End per frame (the POC-2 pattern). Mirrors Game1's font
    /// degradation: no font → cleared screen, no text (the failure was logged
    /// once in the host's LoadContent). No file IO.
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
        TownChrome.DrawBackdrop(batch, _whiteTexture, _backdrop);
        TownChrome.DrawOuterFrame(batch, _whiteTexture, _cardArt);

        // The dressing (the card: the title line + the guildmaster flavor
        // line under it — D1 placeholder, centered like LabyrinthScene's
        // title beat).
        DrawCentered(ctx, TitleText, Margin, UiKit.PrimaryTextColor);
        DrawCentered(ctx, FlavorText, Margin + _band + TitleGap, UiKit.DetailTextColor);

        switch (_mode)
        {
            case GuildMode.List:
                DrawList(ctx);
                break;

            case GuildMode.Actions:
                DrawMemberHeader(ctx);
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _actions.Bounds);
                _actions.Draw(ctx);
                break;

            case GuildMode.Rename:
                DrawRenameLabel(ctx);
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _renameBounds);
                _renameInput.Draw(ctx);
                break;

            case GuildMode.ClassChange:
                DrawMemberHeader(ctx);
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _classes.Bounds);
                _classes.Draw(ctx); // the dim "no eligible class" row renders itself
                break;
        }

        _hint.Draw(ctx);
        _toasts.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// Feeds one list the frame's keyboard and restores its selection when
    /// the list is NOT the driven one (the input contract in the file
    /// header): the every-frame feed keeps the widget's edge bookkeeping
    /// fresh — a key held across a mode/panel switch cannot phantom-activate
    /// — while the restore cancels the selection drift that feed would
    /// otherwise cause on a list the player is not driving.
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

    /// <summary>The mode + its hint-strip text in one step (TitleScene's shape).</summary>
    private void SetMode(GuildMode mode)
    {
        _mode = mode;
        _hint.Text = HintText(mode);
    }

    /// <summary>The per-mode hint line (the card: name the keys by word — the
    /// arrows are not inside the Dialogue font's regions).</summary>
    private static string HintText(GuildMode mode) => mode switch
    {
        GuildMode.List => ListHintText,
        GuildMode.Actions => ActionsHintText,
        GuildMode.Rename => RenameHintText,
        GuildMode.ClassChange => ClassChangeHintText,
        _ => "",
    };

    /// <summary>
    /// The two list-mode panels: the column labels (Gray, above each list) +
    /// both lists. The reserves list ALWAYS carries the hire row + the
    /// Guildmaster talk row (T3.5) (and a dim "No guild reserves" line
    /// above them when the roster is empty — judgment call 3,
    /// LabyrinthScene's empty-list precedent), so it never renders blank;
    /// the active list is never empty (PartyOps keeps ≥1 active).
    /// </summary>
    private void DrawList(UiRenderContext ctx)
    {
        DrawColumnLabel(ctx, _reserves.Bounds, ReservesLabel);
        DrawColumnLabel(ctx, _active.Bounds, ActiveLabel);

        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _reserves.Bounds);
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _active.Bounds);
        _reserves.Draw(ctx);
        _active.Draw(ctx);
    }

    /// <summary>One column's label line (inset like a row's label — the
    /// MenuList's own inset — Gray, the placeholder/detail color), on the
    /// ctor-computed label band above the list.</summary>
    private void DrawColumnLabel(UiRenderContext ctx, Rectangle bounds, string label) =>
        ctx.Batch.DrawString(ctx.Font, label, new Vector2(bounds.X + UiKit.Padding, _labelY), UiKit.DetailTextColor);

    /// <summary>
    /// The member header line the sub-modes draw over their column's label
    /// band: "{Name} — Lv {Level} {ClassName}" (the class name falls back to
    /// the raw id for a catalog-rejected class id — StatusScene's precedent).
    /// </summary>
    private void DrawMemberHeader(UiRenderContext ctx)
    {
        Character? member = Target;
        if (member is null)
        {
            return; // defensive — unreachable via the mode entries
        }

        DrawCentered(ctx, Loc.Format("Guild_MemberHeader", member.Name, member.Level, ClassName(member.ClassId)), _labelY, UiKit.PrimaryTextColor);
    }

    /// <summary>The rename field's label line: "Rename {Name}:" (the field is
    /// prefilled with the current name — the card).</summary>
    private void DrawRenameLabel(UiRenderContext ctx)
    {
        Character? member = Target;
        if (member is null)
        {
            return; // defensive — unreachable via the mode entries
        }

        DrawCentered(ctx, Loc.Format("Guild_RenameLabel", member.Name), _labelY, UiKit.PrimaryTextColor);
    }

    /// <summary>One centered text line at <paramref name="y"/> (the
    /// LabyrinthScene title-beat shape — the centering is TitleScene's).</summary>
    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }

    /// <summary>
    /// Rebuilds both lists' rows from the loaded party (the ctor + after
    /// every committed op — the roster moved). The reserves list carries the
    /// member rows, then the dim "No guild reserves" line when the roster is
    /// empty (judgment call 3), then the HIRE row, then the QUEST JOURNAL
    /// row (M4 T3.3 — §7's deterministic service; the placement judgment
    /// call in the file header), then the Guildmaster TALK row LAST (T3.5's
    /// placement — the hire-row precedent); _hireRowIndex /
    /// _journalRowIndex / _talkRowIndex record those three indices so the
    /// activation handler can tell the top-level rows from the member rows.
    /// The Rows setter revalidates each list's selection silently (an
    /// out-of-range or dim selection falls back to the first selectable
    /// row).
    /// </summary>
    private void RebuildLists()
    {
        PartyFile party = _party;

        var reserveRows = new List<MenuRow>(party.Reserves.Count + 4);
        foreach (Character reserve in party.Reserves)
        {
            reserveRows.Add(MemberRow(reserve));
        }

        if (party.Reserves.Count == 0)
        {
            reserveRows.Add(new MenuRow(NoReservesText, Dim: true)); // navigation skips it
        }

        reserveRows.Add(new MenuRow(HireRowText));
        _hireRowIndex = reserveRows.Count - 1;
        reserveRows.Add(new MenuRow(JournalRowText)); // M4 T3.3 — §7's deterministic service; pushes QuestJournalScene
        _journalRowIndex = reserveRows.Count - 1;
        reserveRows.Add(new MenuRow(GuildmasterRowText)); // T3.5 talk row — pushes DialogScene("guildmaster")
        _talkRowIndex = reserveRows.Count - 1;
        _reserves.Rows = reserveRows;

        var activeRows = new List<MenuRow>(party.Active.Count);
        foreach (Character member in party.Active)
        {
            activeRows.Add(MemberRow(member));
        }

        _active.Rows = activeRows;
    }

    /// <summary>
    /// One member row — the name as the label, "Lv {Level} · {ClassName}" as
    /// the right-aligned detail (the card leaves the format open; the class
    /// name falls back to the raw id for a catalog-rejected class id). The
    /// row budget: at the font's monospace advance the starter rows ("Tamsin
    /// Thistlewood" + "Lv 1 · Fighter") sit well inside a column; an extreme
    /// 80-char rename can overrun it (MenuList draws labels unclipped —
    /// scaffold-grade, M7's art pass brings clipping).
    /// </summary>
    private static MenuRow MemberRow(Character member) =>
        new(member.Name, Loc.Format("Guild_MemberRowDetail", member.Level, ClassName(member.ClassId)));

    /// <summary>
    /// The class's display name, GUARDED (StatusScene's judgment-call 1): an
    /// unknown class id in a corrupt/hand-written party.json falls back to
    /// the raw id instead of throwing from the list build.
    /// </summary>
    private static string ClassName(string classId)
    {
        try
        {
            return ClassTree.ById(classId).Name;
        }
        catch (KeyNotFoundException)
        {
            return classId;
        }
    }

    /// <summary>
    /// Enter on the reserves panel (frame-mode/panel/born-gate gated — the
    /// input contract in the file header): the HIRE row (the placement
    /// judgment call: the card's "a top-level row", kept DISTINCT from the
    /// member rows by its index) runs <see cref="PartyOps.Hire"/> directly
    /// with no member action menu; the QUEST JOURNAL row (M4 T3.3 — §7's
    /// deterministic service, between the hire row and the talk row) pushes
    /// <see cref="QuestJournalScene"/>; the Guildmaster TALK row (T3.5 —
    /// the reserves column's LAST top-level row) pushes
    /// <see cref="DialogScene"/>; any other row opens that reserve's action
    /// menu.
    /// </summary>
    private void OnReservesActivated(int index)
    {
        if (_frameMode != GuildMode.List || _panel != GuildPanel.Reserves || !_acceptActivations)
        {
            return; // the inactive menu never acts (the born-mid-flow gate)
        }

        if (index == _hireRowIndex)
        {
            PushCreateCharacter();
            return;
        }

        if (index == _journalRowIndex)
        {
            PushJournal();
            return;
        }

        if (index == _talkRowIndex)
        {
            PushTalk("guildmaster");
            return;
        }

        if (index < 0 || index >= _party.Reserves.Count)
        {
            return; // defensive — the rows mirror the reserves
        }

        EnterActions(_party.Reserves[index]);
    }

    /// <summary>
    /// Pushes <see cref="DialogScene"/> AND raises the resume-resync flag —
    /// the talk-row push goes through here (the TownScene.PushTownScene
    /// precedent, location-scene side): the dialog's pop key (Esc) may
    /// still be held on the pop frame, and this scene's edge bookkeeping
    /// froze while the dialog was on top — without the resync that held
    /// key reads as a fresh Esc edge and pops this scene one level too
    /// soon (the T3.4 smoke's phantom double-pop: ONE Esc walked dialog →
    /// guild → town, and the player's next Esc then autosaved + exited
    /// town). The flag's consumer is the top of Update (the resume-frame
    /// resync — see the field doc).
    /// </summary>
    /// <param name="npcId">
    /// The talked-to NPC's engine registry key (§7's guild row; D6's roster
    /// id — T3.3's ctor guards the id against the roster).
    /// </param>
    private void PushTalk(string npcId)
    {
        _host.PushScene(new DialogScene(_host, npcId, TownChrome.LocationArtPath("guild")));
        _resumeResync = true; // the pop frame resyncs (the field doc)
    }

    /// <summary>
    /// Pushes <see cref="QuestJournalScene"/> AND raises the resume-resync
    /// flag — the journal-row push goes through here (the PushTalk shape,
    /// the TownScene.PushTownScene precedent, M4 T3.3): the journal's pop
    /// key (Esc, List mode) may still be held on the pop frame, and this
    /// scene's edge bookkeeping froze while the journal was on top —
    /// without the resync that held Esc reads as a fresh Esc edge and
    /// double-pops to town (ONE Esc walked journal → guild → town). The
    /// journal scene's OWN born-mid-flow gate covers the activating Enter
    /// on its first fed frame (T3.2 — the ghost row-0 detail pane); this
    /// flag covers the guild side of the pop. The flag's consumer is the
    /// top of Update (the resume-frame resync — the field doc).
    /// </summary>
    private void PushJournal()
    {
        _host.PushScene(new QuestJournalScene(_host));
        _resumeResync = true; // the pop frame resyncs (the field doc)
    }

    /// <summary>
    /// Enter on the active panel (frame-mode/panel/born-gate gated): opens the
    /// member's action menu (the panel's first row dismisses instead of
    /// recruiting — see <see cref="OnActionsActivated"/>).
    /// </summary>
    private void OnActiveActivated(int index)
    {
        if (_frameMode != GuildMode.List || _panel != GuildPanel.Active || !_acceptActivations)
        {
            return; // the inactive menu never acts (the born-mid-flow gate)
        }

        if (index < 0 || index >= _party.Active.Count)
        {
            return; // defensive — the rows mirror the active party
        }

        EnterActions(_party.Active[index]);
    }

    /// <summary>
    /// Enter on the action menu (frame-mode/born-gate gated): row 0 is the
    /// panel-dependent move (a reserve's "Recruit to active" / an active
    /// member's "Dismiss to reserves"), row 1 renames, row 2 opens the class
    /// change. A rejected op toasts and stays here (the card: "state
    /// unchanged" — the party is untouched, the player keeps their context).
    /// </summary>
    private void OnActionsActivated(int index)
    {
        if (_frameMode != GuildMode.Actions || !_acceptActivations)
        {
            return; // the inactive menu never acts (the born-mid-flow gate)
        }

        Character? member = Target;
        if (member is null)
        {
            SetMode(GuildMode.List); // defensive — unreachable via the mode entries
            return;
        }

        switch (index)
        {
            case 0:
                if (IsReserve(member.Id))
                {
                    Recruit(member);
                }
                else
                {
                    Dismiss(member);
                }

                break;

            case 1:
                EnterRename(member);
                break;

            case 2:
                EnterClassChange(member);
                break;
        }
    }

    /// <summary>
    /// Enter on the class-change list (frame-mode/born-gate gated): the activated
    /// index maps 1:1 onto <see cref="_classTargets"/> (the FILTERED
    /// candidates), so the dim "no eligible class" row (an empty target list)
    /// never reaches here — and MenuList never activates a dim row anyway.
    /// </summary>
    private void OnClassesActivated(int index)
    {
        if (_frameMode != GuildMode.ClassChange || !_acceptActivations)
        {
            return; // the inactive menu never acts (the born-mid-flow gate)
        }

        Character? member = Target;
        if (member is null || index < 0 || index >= _classTargets.Count)
        {
            return; // defensive — the rows mirror the filtered candidates
        }

        ChangeClass(member, _classTargets[index]);
    }

    /// <summary>
    /// Opens the action menu for <paramref name="member"/>: the rows are the
    /// card's per-panel set (the first row differs — recruit vs. dismiss;
    /// Rename and Class change… share indices 1 and 2), the selection resets
    /// to the first row (the every-frame feed drifts the inactive menu's
    /// selection cosmetically — TitleScene's EnterLoadOld precedent).
    /// </summary>
    private void EnterActions(Character member)
    {
        _targetId = member.Id;

        _actions.Rows = IsReserve(member.Id)
            ? [new MenuRow(RecruitRowText), new MenuRow(RenameRowText), new MenuRow(ClassChangeRowText)]
            : [new MenuRow(DismissRowText), new MenuRow(RenameRowText), new MenuRow(ClassChangeRowText)];
        _actions.Select(0);

        SetMode(GuildMode.Actions);
    }

    /// <summary>
    /// Opens the rename field: the field is RECREATED (TitleScene:
    /// "recreating IS the reset") prefilled with the member's current name
    /// (the card), so its own born-mid-flow seed swallows the activating
    /// Enter and the buffer starts from the live name.
    /// </summary>
    private void EnterRename(Character member)
    {
        _targetId = member.Id;

        _renameInput = new TextInput(_renameBounds, member.Name);
        _renameInput.Confirmed += OnRenameConfirmed;
        _renameInput.Cancelled += OnRenameCancelled;

        SetMode(GuildMode.Rename);
    }

    /// <summary>
    /// The rename confirm — the SCENE validates (the TextInput contract: it
    /// neither clears nor validates). A blank/whitespace name is rejected
    /// with a toast and the sub-mode STAYS (the card); a valid name runs
    /// <see cref="CharacterRoll.Rename"/> (trimmed — TitleScene's
    /// name-stored-trimmed precedent), swaps the new record back into the
    /// party, autosaves and toasts, then backs out to the action menu.
    /// </summary>
    private void OnRenameConfirmed(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _toasts.Add(Loc.Get("Guild_ToastNameBlank"));
            return; // stay in the sub-mode (the card)
        }

        Character? member = Target;
        if (_targetId is null || member is null)
        {
            SetMode(GuildMode.Actions); // defensive — unreachable via the mode entries
            return;
        }

        string id = member.Id;
        string newName = value.Trim();

        if (Commit(() => WithCharacter(_party, id, CharacterRoll.Rename(member, newName))))
        {
            _toasts.Add(Loc.Format("Guild_ToastRenamed", newName));
            SetMode(GuildMode.Actions); // the header re-reads the party by id — the new name shows
        }
    }

    /// <summary>The rename cancel: Esc backs out to the action menu (the
    /// typed text is discarded — the field is recreated on the next entry).</summary>
    private void OnRenameCancelled() => SetMode(GuildMode.Actions);

    /// <summary>
    /// Opens the class-change list for <paramref name="member"/>: the target
    /// rows are the §8.2 candidates below, the selection resets to the first
    /// row (TitleScene's EnterLoadOld precedent).
    /// </summary>
    private void EnterClassChange(Character member)
    {
        _targetId = member.Id;
        _classTargets = ClassChangeTargets(member);

        var rows = new List<MenuRow>(_classTargets.Count);
        foreach (ClassDef target in _classTargets)
        {
            rows.Add(new MenuRow(target.Name, Loc.Format("Guild_ClassRowDetail", target.Tier, target.MinLevel)));
        }

        if (rows.Count == 0)
        {
            rows.Add(new MenuRow(NoEligibleClassText, Dim: true)); // the card's empty state
        }

        _classes.Rows = rows;
        _classes.Select(0); // -1 when every row is dim (the empty case) — MenuList no-ops

        SetMode(GuildMode.ClassChange);
    }

    /// <summary>
    /// §8.1's recruit: moves the reserve whole into the active party
    /// (<see cref="PartyOps.RecruitToActive"/>). The 6-active cap throws
    /// InvalidOperationException BEFORE any list is built → the toast carries
    /// the domain's message and the party is untouched; the scene stays in
    /// the action menu. A successful recruit backs out to the list (the
    /// member left the reserves).
    /// </summary>
    private void Recruit(Character member)
    {
        string id = member.Id;
        if (Commit(() => PartyOps.RecruitToActive(_party, id)))
        {
            _toasts.Add(Loc.Format("Guild_ToastRecruited", member.Name));
            SetMode(GuildMode.List);
        }
    }

    /// <summary>
    /// §8.1's dismissal: moves the active member to the END of the reserves
    /// (<see cref="PartyOps.Dismiss"/>). The ≥1 last-active rule throws
    /// InvalidOperationException the same way as the recruit cap. A
    /// successful dismissal backs out to the list.
    /// </summary>
    private void Dismiss(Character member)
    {
        string id = member.Id;
        if (Commit(() => PartyOps.Dismiss(_party, id)))
        {
            _toasts.Add(Loc.Format("Guild_ToastDismissed", member.Name));
            SetMode(GuildMode.List);
        }
    }

    /// <summary>
    /// Opens the guided create-character flow (name / race / base class /
    /// gender / stat allocation / portrait) instead of rolling a random hire.
    /// The creation scene commits the new character into the active party
    /// when there is room (otherwise reserves), autosaves, pops back here and
    /// reports the success toast through the callback.
    /// </summary>
    private void PushCreateCharacter()
    {
        _host.PushScene(new CharacterCreationScene(_host, message => _toasts.Add(message)));
        _resumeResync = true; // the pop frame resyncs + re-reads the party
    }

    /// <summary>
    /// D11's class change: swaps the member's class id through
    /// <see cref="ClassChange.Change"/> (validated by
    /// <see cref="ClassTree.CanChangeTo"/> at the character's current level —
    /// Level/Exp/Equipment/Resistances/Duty/Faith preserved, Hp/Tp clamped to
    /// the new class's maxima), swaps the new record back into the party,
    /// autosaves and toasts, then backs out to the action menu.
    /// </summary>
    private void ChangeClass(Character member, ClassDef target)
    {
        string id = member.Id;
        string targetName = target.Name;

        if (Commit(() => WithCharacter(_party, id, ClassChange.Change(member, target.Id))))
        {
            _toasts.Add(Loc.Format("Guild_ToastClassChanged", member.Name, targetName));
            SetMode(GuildMode.Actions);
        }
    }

    /// <summary>
    /// The §8.2 class-change CANDIDATE set for a character of class X, then
    /// the level filter (the card's construction): the candidates are
    /// <see cref="ClassTree.BranchesOf"/> of X — the branch tier hangs off a
    /// BASE id (exactly 2 per v1 base, EMPTY for a non-base id) — PLUS
    /// <see cref="ClassTree.EliteOf"/> of X when non-null (the elite tier
    /// hangs off a BRANCH id), so the union covers both base→branch and
    /// branch→elite. Each candidate is then kept only when
    /// <see cref="ClassTree.CanChangeTo"/> passes at the character's CURRENT
    /// level (it re-checks the parent — already true by construction — and the
    /// §8.2 threshold: branch 10 / elite 20). An UNKNOWN class id yields
    /// neither candidate (BranchesOf empty, EliteOf null) and never reaches
    /// CanChangeTo (which throws KeyNotFoundException on an unknown id) → the
    /// empty set → the dim "no eligible class" row. CONSEQUENCE for the
    /// campaign fixture: every character is level 1, so EVERY candidate fails
    /// the gate and the row is what renders.
    /// </summary>
    private static IReadOnlyList<ClassDef> ClassChangeTargets(Character member)
    {
        var candidates = new List<ClassDef>();

        foreach (ClassDef branch in ClassTree.BranchesOf(member.ClassId))
        {
            candidates.Add(branch);
        }

        ClassDef? elite = ClassTree.EliteOf(member.ClassId);
        if (elite is not null)
        {
            candidates.Add(elite);
        }

        var eligible = new List<ClassDef>(candidates.Count);
        foreach (ClassDef target in candidates)
        {
            if (ClassTree.CanChangeTo(member.ClassId, target.Id, member.Level))
            {
                eligible.Add(target);
            }
        }

        return eligible;
    }

    /// <summary>
    /// Runs one guild op and commits it: assigns the NEW PartyFile to
    /// <see cref="TownState.Party"/> (and the scene's cache), fires
    /// <see cref="TownGame.Autosave"/> and rebuilds both lists.
    ///
    /// EVERY successful op also autosaves — the card's rule ("every
    /// successful op: update the TownState + Autosave()"). NOTE the trigger
    /// set: the guild op is an ADDITIVE trigger beyond §5.2's listed set
    /// (inn rest, dungeon exit/defeat, quest state change, shop transaction,
    /// campaign-exit) — party.json changed, so the op persists it. T6.1's
    /// card audits the trigger set; this wiring is what it verifies.
    ///
    /// A REJECTED op throws BEFORE any list is built (the pure ops'
    /// all-or-nothing convention), so the toast carries the domain's own
    /// message and the party is untouched — the caller keeps its mode.
    /// Exceptions caught (judgment call 2 — the card's pair plus the one
    /// ClassChange.Change documents): InvalidOperationException (the 6-active
    /// cap, the ≥1 last-active rule, a rejected class transition),
    /// ArgumentException (an unknown character id — the ops name it) and
    /// KeyNotFoundException (a corrupt class/equipment id in a
    /// hand-edited party.json — a player-editable-save problem, never a
    /// crash of the scene; StatusScene/LabyrinthScene degrade instead of
    /// throwing on the same condition).
    /// </summary>
    /// <param name="op">The pure domain op (it returns the new PartyFile).</param>
    /// <returns>true when the op committed (the caller toasts its own success
    /// message — the hire's names the hiree, which only exists after the op
    /// ran); false on a rejection.</returns>
    private bool Commit(Func<PartyFile> op)
    {
        try
        {
            PartyFile next = op();

            _party = next;
            _host.TownState.Party = next;
            _host.Autosave(); // the additive trigger (the doc above) — an explicit action, never per frame
            RebuildLists();
            return true;
        }
        catch (InvalidOperationException ex)
        {
            _toasts.Add(ex.Message);
            return false;
        }
        catch (ArgumentException ex)
        {
            _toasts.Add(ex.Message);
            return false;
        }
        catch (KeyNotFoundException ex)
        {
            _toasts.Add(ex.Message);
            return false;
        }
    }

    /// <summary>
    /// The swap-back helper (judgment call 1): <see cref="CharacterRoll.Rename"/>
    /// and <see cref="ClassChange.Change"/> return a NEW Character and NO
    /// PartyOps helper puts it back, so this replaces the character in
    /// whichever list holds the id (active OR reserves — never both),
    /// preserving the list order and returning a NEW PartyFile with new lists
    /// (PartyOps' discipline — the input survives untouched). The id always
    /// comes from a list this scene just rendered, so the not-found throw is
    /// a logic-bug guard, not a player-facing path.
    /// </summary>
    private static PartyFile WithCharacter(PartyFile party, string id, Character replacement)
    {
        for (int i = 0; i < party.Active.Count; i++)
        {
            if (party.Active[i].Id == id)
            {
                List<Character> active = new(party.Active);
                active[i] = replacement;
                return new PartyFile(active, new List<Character>(party.Reserves));
            }
        }

        for (int i = 0; i < party.Reserves.Count; i++)
        {
            if (party.Reserves[i].Id == id)
            {
                List<Character> reserves = new(party.Reserves);
                reserves[i] = replacement;
                return new PartyFile(new List<Character>(party.Active), reserves);
            }
        }

        throw new InvalidOperationException(
            $"Unknown character id '{id}' — the guild op lost its target between the row build and the commit (a logic bug, not player input).");
    }

    /// <summary>
    /// The member the sub-modes act on — re-resolved from the party on every
    /// read (so a rename or class change shows the NEW record immediately),
    /// null before the first entry or if the member left the roster.
    /// </summary>
    private Character? Target => _targetId is null ? null : FindCharacter(_targetId);

    /// <summary>The character with <paramref name="id"/> in either list, or null.</summary>
    private Character? FindCharacter(string id)
    {
        foreach (Character member in _party.Active)
        {
            if (member.Id == id)
            {
                return member;
            }
        }

        foreach (Character reserve in _party.Reserves)
        {
            if (reserve.Id == id)
            {
                return reserve;
            }
        }

        return null;
    }

    /// <summary>True when <paramref name="id"/> names a guild reserve (the
    /// action menu's first row and the recruit/dismiss split key on it).</summary>
    private bool IsReserve(string id)
    {
        foreach (Character reserve in _party.Reserves)
        {
            if (reserve.Id == id)
            {
                return true;
            }
        }

        return false;
    }
}
