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

// M2 T5.4 + M3 T3.4 + M4 T3.5 — the Bar & Tavern (spec A.4 §7's tavern row /
// A.10's "Bar / Tavern" row "Drink ... request board"; D1/D6/D7/D11 + M4's
// D1/D9/D11): the scene town pushes on the Bar & Tavern row (T4.1's routing
// seam — T5.4 swapped case BarTavern's arrival-milestone toast for this
// push). A FLAT service menu (the simpler of this card's paired screens —
// the InnScene sibling shape): the Drink row + the THREE talk rows (T3.4 —
// §7's Barkeep / Drunkard / Veteran patron; each Enter pushes T3.3's
// DialogScene) + the REQUEST BOARD row (M4 T3.5 — §7's deterministic
// "request board" service; replaces M3's dim "Request board — side quests
// arrive in M4" placeholder) on ONE MenuList, under the scene's title line +
// the barkeep flavor beat, with a live HeaderBar making the gold the Drink
// charges live (a judgment call — the card does not require it; see the
// layout note below). The Drink REUSES TownServices.Eat (D6: eat/drink are
// identical mechanics, flavor-differing — the same gold buys the same small
// restore here as at the inn); every successful Drink replaces TownState
// records and fires the host's Autosave() (the card's "D6 + Autosave" rule —
// see Commit); a rejected Drink toasts the domain's own message and leaves
// the state untouched (the pure op throws BEFORE any record is built).
//
// DRINK (D6 placeholder — the buff system is deferred): "Drink — small
// refresh, {gold} gold" ({gold} = TownServices.EatGoldCost, read LIVE —
// never hardcoded) → TownServices.Eat charges that gold and gives EVERY
// ACTIVE member the small instant restore (+EatRestorePercent% of its
// Derive MaxHp/MaxTp, floor rounding, capped at the maxima; the reserves
// are untouched). Insufficient gold → the domain's own message ("Cannot
// spend {n} gold…", naming the held amount) toasts and nothing is charged.
// The success toast is DRINK-flavored ("You take a drink." — the card's
// suggested wording, adopted verbatim; NOT the inn's "A warm meal." — D6
// flavor-differing, identical mechanics; the cost is already on the row
// label, so the toast stays short — the InnScene precedent).
//
// TALK ROWS (T3.4 — the rumor row is REPLACED by the three talk rows;
// D7's "the rumor topic lives INSIDE the dialog" clause: Rumors is one of
// DialogScene's topic menu rows, never a scene row): "Barkeep" / "Drunkard"
// / "Veteran patron" (§7's tavern NPCs — the row label is the ROLE; the
// NPC's name/role shows inside DialogScene's portrait, D15 — judgment call:
// no em-dash hint) → each Enter pushes DialogScene(host, npcId) with the
// engine registry key (barkeep / drunkard / veteran_patron — D5's Id ?? Name
// rule; T3.3's ctor guards the id against TownGame.Roster). Unchanged by
// T3.5.
//
// REQUEST BOARD (M4 T3.5 — supersedes M3's dim placeholder): the board row
// now activates and its label is the card's exact "Request board — {n}
// posted" (n = the posted side-quest count, read from the live world/arc).
// It opens the in-scene RequestBoard subview (the CastleScene StoryQuests
// sibling shape — a deterministic MenuList, no inference): the POSTED set is
// QuestOps.VisibleQuests(TownState.World) filtered to kind "side" (content
// joins TownState.Arc by id — D5: world entries are the LIVE status/
// visibility, arc carries title/giver/kind) AND status "hidden" (D1 — a
// posted side quest is born visible+hidden). The board is the UNIVERSAL
// accept point for posted side quests REGARDLESS OF GIVER (D9 — the three
// catalog defs' givers are barkeep / veteran_patron / inn_patron; the
// veteran and inn givers are reached here too, the card's documented rule —
// the board ignores the giver column). Row shape: label = the quest title,
// right-aligned detail = the raw giver npc id (the QuestJournalScene raw-id
// giver rendering — judgment call; the card leaves the detail open). Enter
// on a posted row opens the RequestDetail subview: the quest title +
// wrapped description above an Accept/Reject choice list. Accept runs
// QuestOps.AcceptQuest(world, id) — PURE, returns a NEW WorldState (the
// entry's status flipped hidden → active; the arc is NOT touched) — assigns
// the NEW world to TownState.World + the scene cache, fires host.Autosave()
// (§5.2's quest-state-change trigger — D11; one of the three call sites
// TownGame.Autosave's doc audit names: CastleScene turn-in, this board
// accept, T4.1's dialog application), toasts the card's exact "Quest
// accepted — check your journal", and rebuilds both row sets (the accepted
// row leaves the board; the tavern row's "{n} posted" count drops
// immediately). Reject (or Esc) returns to the board with the request still
// posted — no state change and no autosave. Empty board → the card's exact
// dim "No requests on the board." row — the subview STAYS open so Esc walks
// back normally. The
// posted count in the tavern row label is refreshed LIVE whenever the synced
// world/arc's posted count changes (RefreshHeader — e.g. a dialog-added side
// quest, T4.1) and on every accept; the board rows themselves rebuild on
// every mode entry and after every accept. CORRUPT-SAVE GUARD: a hidden
// world entry missing from the arc degrades to a dim raw-id row (the
// CastleScene/QuestJournalScene judgment-call-1 precedent) and counts in the
// label so the count matches the visible rows; unknown-kind rows are skipped.
//
// FLAVOR (D1): the barkeep line stays as scene dressing ("The barkeep
// nods." — T3.4 dropped the stale "(Conversation arrives in M3.)"
// parenthetical: the conversation ARRIVES here, via the talk rows; the line
// must not claim it is absent). In the RequestBoard subview the flavor line
// is replaced by the centered subview cue "Request board" (the CastleScene
// StoryQuests mode-cue shape — the card leaves the subview title open).
//
// ESC (judgment call — documented): the card lists NO "Leave" row for the
// tavern (the inn's card does); the Escape edge is the exit — MODE-AWARE per
// the CastleScene/QuestJournalScene chain: RequestBoard → ServiceList →
// PopScene (back to the town hub). The scene never exits the game
// (ExitRequested is always false). The board is an IN-SCENE MODE (no scene
// push), so there is no pop-frame issue for the board chain — the
// _previousKeyboard edge bookkeeping stays live across the mode switch. Town's
// resume-resync flag (raised by TownScene's push of this scene — the T4.2
// lesson) covers the pop frame's held key on the town side; this scene's own
// _resumeResync covers the DialogScene talk-row pushes (unchanged, T3.4).
// On return, town's header/party bar update via TownScene.RefreshTownState
// (T5.1 — the Drink's gold + healed roster show there; this scene only
// assigns the new records).
//
// GLYPHS (the T5.2/T5.3 precedent): no row here uses an arrow (arrows are
// NOT inside the Dialogue font's regions — none needed); the em dash ("—")
// and "·" glyphs ARE in the regions — used verbatim; a "?" never renders.
//
// INPUT CONTRACT (the phase-4/5 shared set + the T3.4/T3.5 mode discipline):
// TWO MenuLists (the service list + the RequestBoard list) share the menu
// rectangle. EVERY list is fed EVERY frame (the GuildScene/CastleScene Feed
// helper — the not-driven feed keeps edge bookkeeping fresh and restores the
// selection); the activation handlers gate on `_frameMode` (the mode at the
// frame's START) and on the born-mid-flow gate (`_acceptActivations` — the
// Enter that pushed this scene from town is likely still held on frame 1;
// frame 2+ accepts). The MenuList owns Up/Down/Enter (its per-instance edge
// bookkeeping + the Activated event); the Esc edge is the scene's
// (UiKit.JustPressed — a held key fires once).
//
// THREADING CONTRACT (Game1 / reuse map §4): the ctor reads NO files —
// TownState is already loaded (the title's create/load filled all six fields
// — T3.1/D12 filled Arc; the ctor guards Meta/Party/Inventory/World/Arc
// EXPLICITLY with a loud named-field InvalidOperationException — a null is a
// host bug, not player input, the CastleScene/QuestJournalScene convention).
// Update/Draw touch render-thread state only; the ONE file-IO call is the
// per-op Autosave() on an explicit action (the POC-2 synchronous-save
// precedent, never per frame).
//
// LAYOUT (1024×600, Margin 16 — the card's guidance): header band
// (HeaderBar — 36 px, TownScene/ShopScene's precedent; judgment call — the
// Drink charges gold like the inn's Eat, so the live currency readout keeps
// the scene family consistent) → the centered title line ("Bar & Tavern",
// §7's location name) → the barkeep flavor line (ServiceList) / "Request
// board" subview cue (RequestBoard) → the service / board MenuList → the
// toast band (stacks upward above the hint line; ToastRows=2 so a full stack
// cannot reach the menu's last rows — M2 toasts never expire) → the bottom-
// anchored hint strip. The band/line positions are computed in the ctor
// from the font's LineSpacing (the degraded fallback when the host font
// failed to load — Draw degrades to a cleared screen anyway).

/// <summary>
/// M2 T5.4 + M3 T3.4 + M4 T3.5 — the Bar &amp; Tavern (spec §7's tavern row /
/// A.4/A.10): the scene town's routing seam pushes on the Bar &amp; Tavern
/// row. A flat service menu — the Drink row (D6: reuses
/// <see cref="TownServices.Eat"/>, the small gold-costed restore for every
/// active member; a committed Drink replaces <see cref="TownState"/> records
/// and fires <see cref="TownGame.Autosave"/>), the three talk rows (T3.4 —
/// §7's Barkeep / Drunkard / Veteran patron; each Enter pushes
/// <see cref="DialogScene"/>), and the Request Board row (M4 T3.5 — opens
/// the deterministic RequestBoard subview of posted side quests:
/// <see cref="QuestOps.VisibleQuests"/> filtered to side + hidden; Enter
/// opens the quest detail (title + description + Accept/Reject choices) —
/// Accept accepts via <see cref="QuestOps.AcceptQuest"/>, replaces
/// <see cref="TownState.World"/>, fires <see cref="TownGame.Autosave"/> —
/// the §5.2 quest-state-change trigger, D11 — and toasts; Reject leaves the
/// request posted; empty line when none are posted), under the §7 title line + the D1 barkeep flavor beat,
/// with a live HeaderBar (the gold the Drink charges is live). A rejected
/// Drink toasts the domain's own message and leaves the state untouched. Esc
/// walks RequestBoard → service list → town — the scene never exits the game.
/// </summary>
/// <remarks>
/// <para>
/// The scene requires a fully loaded TownState (the title's all-or-nothing
/// create/load fills all six fields before town pushes); the ctor guards the
/// five records it reads (Meta behind the HeaderBar's day/time segment —
/// the Drink op needs Party+Inventory only; Party behind the Drink;
/// Inventory behind the Drink cost + the HeaderBar's currency readout +
/// the board's accept commit; World behind the posted rows + AcceptQuest;
/// Arc behind the posted rows' title/giver/kind joins) EXPLICITLY — a null
/// fails loudly with a named-field message instead of a bare
/// NullReferenceException (a null is a host bug, not player input — the
/// CastleScene/QuestJournalScene convention). The barkeep line is D1
/// dressing (the conversation arrives via the talk rows — T3.4).
/// </para>
/// </remarks>
public sealed class TavernScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — Margin = Game1's text margin convention (the card).
    private const int Margin = 16;
    private const int HeaderHeight = 36; // the header band (TownScene/ShopScene's precedent)
    private const int HeaderGap = 8;     // gap: header band → the title line
    private const int TitleGap = 4;      // gap: the title line → the flavor line
    private const int FlavorGap = 12;    // gap: the flavor line → the menu
    private const int ToastRows = 2;     // the toast band's row budget (TownScene's precedent)
    private const int ToastGap = 8;      // gap: the toast band ↔ the hint line / the menu's bottom

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the dressing title (§7's location name), the D1 barkeep flavor
    // line (T3.4 dropped the stale "(Conversation arrives in M3.)"
    // parenthetical — the conversation arrives via the talk rows), the
    // three TALK row labels (T3.4 — §7's tavern NPCs; the ROLE is the
    // label's primary text, the NPC's name/role shows inside DialogScene's
    // portrait (D15) — judgment call: no em-dash hint), the M4 T3.5 request
    // board strings (the tavern row label's exact "Request board — {n}
    // posted" format — built by RequestBoardLabel; the subview cue "Request
    // board"; the card's exact empty line "No requests on the board."; the
    // card's exact accept toast "Quest accepted — check your journal"), the
    // hint and the success toast (the card's suggested drink-flavored
    // wording, adopted verbatim — D6 flavor-differing from the inn's "A warm
    // meal."). The keys are named by WORD in the hint (the arrows ↑/↓ and →
    // are NOT inside the Dialogue font's regions; "·" and the em dash are).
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

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>
    /// The scene's two modes (the CastleScene/QuestJournalScene state-machine
    /// shape): ServiceList drives the Drink / talk / request-board rows;
    /// RequestBoard drives the posted side-quest rows.
    /// </summary>
    private enum TavernMode
    {
        ServiceList,
        RequestBoard,
        RequestDetail,
    }

    private readonly TownGame _host;

    // The loaded records — guarded in the ctor (a null is a host bug) and
    // REPLACED on every committed Drink / board accept (the pure ops return
    // NEW records). Party is replaced by the Drink; Inventory is replaced by
    // both the Drink and the board accept; World is replaced by the board
    // accept; Arc content is immutable after CampaignFactory (AcceptQuest
    // takes no arc — D5) but is synced from TownState for T4.1. RefreshHeader
    // syncs World/Inventory/Arc from the live TownState every frame (the
    // CastleScene DD-T34-6 cache-staleness guard — a pushed DialogScene CAN
    // mutate them; closes the TavernScene cached-_inventory half of the
    // follow-up). Meta is read ONLY for the HeaderBar's day/time segment
    // (static during the scene).
    private CampaignMeta _meta;
    private PartyFile _party;
    private InventoryFile _inventory;
    private WorldState _world;
    private StoryArcFile _arc;

    // The ctor-computed layout anchors (the TownScene precedent): _band =
    // one text row's height; _titleY/_flavorY = the title's / the flavor
    // line's y.
    private readonly int _band;
    private readonly int _titleY;
    private readonly int _flavorY;

    // The T3.2 widgets — the card's list. The HeaderBar is refreshed every
    // frame (RefreshHeader — ShopScene's precedent); the service list carries
    // the Drink row + the three talk rows + the request-board row; the board
    // list (M4 T3.5) carries the posted side-quest rows and shares the
    // service list's rectangle (one mode draws at a time).
    private readonly HeaderBar _header;
    private readonly MenuList _list;
    private readonly MenuList _boardList;
    private readonly MenuList _detailList;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    // The board list's backing entries — QuestOps.VisibleQuests(World)
    // filtered to side + hidden (with the corrupt-save dim fallback),
    // PARALLEL to the board menu's quest rows 1:1 (the empty placeholder
    // only when there are no posted rows and never activates).
    private readonly List<QuestEntry> _boardEntries = [];

    // The request-detail mode's selected posted quest id (set by the board
    // activation handler; the detail pane draws its title + description and
    // the Accept/Reject choice list acts on it).
    private string? _detailQuestId;

    // The posted count shown in the tavern row label ("Request board — {n}
    // posted") — recomputed on every RebuildRows and compared in
    // RefreshHeader for the live refresh (a dialog turn can add/accept
    // quests — T4.1).

    private TavernMode _mode = TavernMode.ServiceList;

    // The mode at the TOP of the current frame (set first thing in Update —
    // the GuildScene/CastleScene discipline): the activation handlers gate on
    // THIS, so exactly ONE mode transition can happen per frame and a
    // not-driven list's feed cannot act.
    private TavernMode _frameMode = TavernMode.ServiceList;

    // The born-mid-flow activation gate (the input contract above): the
    // first fed frame drops every activation (the town Enter is likely
    // still held), frame 2+ accepts.
    private bool _acceptActivations;

    // The scene-level edge bookkeeping for Esc (the lists own their own
    // Up/Down/Enter edges — the JustPressed pattern, a held key fires once).
    private KeyboardState _previousKeyboard = new();

    // The resume resync (the TownScene.PushTownScene precedent, on the
    // location-scene side): the talk rows PUSH DialogScene and this
    // scene's Esc bookkeeping freezes while the dialog is on top — the
    // dialog's pop key (Esc) may still be held on the pop frame, reading
    // as a fresh Esc edge against the frozen bookkeeping and popping this
    // scene one level too soon (the T3.4 smoke's phantom double-pop: ONE
    // Esc walked dialog → tavern → town, and the player's NEXT Esc then
    // autosaved + exited town). Raised on every talk-row push (PushTalk);
    // the consumer is the top of Update. The T3.5 RequestBoard subview is an
    // in-scene mode (no scene push), so it does NOT raise this flag.
    private bool _resumeResync;

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// Always false — the scene NEVER exits the game (the card: Esc → town).
    /// The ServiceList mode's Escape edge pops the host's scene stack
    /// (<see cref="TownGame.PopScene"/>) back to the town hub (the card
    /// lists NO "Leave" row for the tavern — Esc is the exit; the judgment
    /// call is documented in the file header); the RequestBoard mode's
    /// Escape walks back to the service list first (the mode-aware chain).
    /// Town's resume-resync flag (raised by TownScene's push of this scene
    /// — the T4.2 lesson) covers the pop frame's held key on the town side.
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (Meta
    /// behind the HeaderBar's day/time segment; Party behind the Drink op;
    /// Inventory behind the Drink cost + the HeaderBar's currency readout +
    /// the board accept; World + Arc behind the posted rows and
    /// AcceptQuest), <see cref="TownGame.Autosave"/> (the per-op trigger —
    /// the card's "D6 + Autosave" rule + M4 T3.5's quest-state-change
    /// trigger — D11), <see cref="TownGame.PopScene"/> (the Esc → town
    /// transition) and the internal Batch/Font render accessors.
    /// REQUIREMENT: the host's TownState is fully loaded (the title's
    /// all-or-nothing create/load fills all six fields before town pushes).
    /// The ctor guards the five records it reads EXPLICITLY: a null fails
    /// loudly with a named-field <see cref="InvalidOperationException"/> (a
    /// host bug, not player input — the CastleScene/QuestJournalScene
    /// convention), never a bare NullReferenceException from the row build.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not fully loaded (a null Meta/Party/
    /// Inventory/World/Arc — unreachable via town's push path; a host bug).
    /// </exception>
    public TavernScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // The explicit null guards (the card's rule — the GuildScene/
        // ShopScene/InnScene/TownScene/CastleScene convention): town pushes
        // this scene only with a campaign loaded, so a null here fails
        // LOUDLY with a named-field message instead of a bare
        // NullReferenceException from the row build (or from the HeaderBar's
        // initial values). NOT TitleScene's degrade-gracefully style: that
        // style guards corrupt PLAYER-editable saves; fabricating default
        // meta/party/inventory/world/arc here would INVENT data (a false
        // roster, a false gold count, a false quest board) and hide the host
        // bug.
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

        // The band sizing (the TownScene precedent): one LineSpacing+2 row;
        // the font measures the line, the degraded fallback only when the
        // host font failed to load.
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        _titleY = Margin + HeaderHeight + HeaderGap;
        _flavorY = _titleY + _band + TitleGap;
        int listY = _flavorY + _band + FlavorGap;

        // The toast band stacks UPWARD from its bottom edge (ToastStack's
        // render rule — the band's top edge is decorative): the bottom edge
        // sits above the hint line (Bottom − LineSpacing), and the band's
        // row budget (ToastRows) caps the stack so a full stack (M2 toasts
        // never expire) cannot reach the menu's last rows.
        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        // Both lists share the full content width (the inn/tavern
        // precedent), running to the toast band.
        int listHeight = Math.Max(_band, toastTop - ToastGap - listY);
        Rectangle listBounds = new(Margin, listY, VirtualScreen.Width - 2 * Margin, listHeight);

        _header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            _meta.Day, _meta.Time, _inventory.Gold, _inventory.AmberShards);

        _list = new MenuList(listBounds, []);
        _list.Activated += OnListActivated;

        _boardList = new MenuList(listBounds, []);
        _boardList.Activated += OnBoardActivated;

        // The request-detail Accept/Reject choices sit at the bottom of the
        // shared content panel (same full-width row rhythm as the board).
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

        RebuildRows(); // the ctor's initial rows (the Drink row shows the live gold cost; the board row the live posted count)
        RebuildBoardRows(); // the board rows (rebuilt again on every subview entry + after every accept)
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
        _backdrop = TownChrome.LoadLocation(_host.Assets, "tavern");
    }

    /// <summary>
    /// One frame of scene logic — no file IO except the per-op Autosave()
    /// on an explicit action (the threading contract in the file header).
    /// The mode gates what acts: BOTH lists are fed every frame (the Feed
    /// helper — the GuildScene/CastleScene discipline), the Esc edge is
    /// mode-aware (RequestBoard → ServiceList; ServiceList → PopScene), and
    /// the HeaderBar refreshes from the live TownState-synced cache.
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
            // precedent, location-scene side — the field doc).
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        RefreshHeader();

        // Feed both lists every frame — the not-driven list's edge
        // bookkeeping stays fresh and its selection is restored, so a key
        // held across a mode switch cannot phantom-activate and the
        // not-driven list cannot act (its handler is _frameMode-gated).
        Feed(_list, _mode == TavernMode.ServiceList, keyboard);
        Feed(_boardList, _mode == TavernMode.RequestBoard, keyboard);
        Feed(_detailList, _mode == TavernMode.RequestDetail, keyboard);

        _acceptActivations = true; // frame 2+ accepts — the born-mid-flow gate (the file header)

        switch (_mode)
        {
            case TavernMode.ServiceList:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    _host.PopScene(); // Esc → town (the card — the scene never exits the game)
                }

                break;

            case TavernMode.RequestBoard:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(TavernMode.ServiceList); // one level back (the mode-aware Esc chain)
                }

                break;

            case TavernMode.RequestDetail:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(TavernMode.RequestBoard); // back to the board; the request stays posted
                }

                break;
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// One frame of scene rendering — clear + the header band + the centered
    /// title + the flavor line / subview cue + the mode's menu + the hint +
    /// the toasts, ONE Begin/End per frame (the POC-2 pattern). Mirrors
    /// Game1's font degradation: no font → cleared screen, no text (the
    /// failure was logged once in the host's LoadContent). No file IO.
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

        _header.Draw(ctx);

        // The title beat (the GuildScene shape): §7's location name, then
        // the D1 barkeep flavor line under it (ServiceList — scene dressing)
        // or the RequestBoard subview cue (the CastleScene mode cue shape).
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

        _hint.Draw(ctx);
        _toasts.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// Refreshes the HeaderBar AND syncs the World/Inventory/Arc cache from
    /// the live TownState — called every frame from Update (the CastleScene
    /// DD-T34-6 cache-staleness guard): a pushed DialogScene CAN mutate
    /// TownState.World/Inventory (give_item/take_item/set_flag) and T4.1's
    /// application layer can replace World/Arc, so a stale cache would
    /// clobber a dialog turn on the next Drink/accept or show a stale board.
    /// Also keeps the request-board row label LIVE: when the synced posted
    /// count changes (an accept path rebuilds explicitly; a dialog mutation
    /// lands here), the service rows rebuild; in subview mode the board rows
    /// rebuild too. Meta is static during the scene; Party is not touched by
    /// dialog turns (the Drink is the only party op here) and stays
    /// ctor-guarded. The ctor guards Meta/Party/Inventory/World/Arc and
    /// nothing nulls them while this scene is on top.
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

    /// <summary>
    /// Rebuilds the service rows (the ctor, after every committed Drink,
    /// and when the live posted count changes) — DD-T34-1's order: row 0 is
    /// the Drink row — "Drink — small refresh, {gold} gold" with
    /// <see cref="TownServices.EatGoldCost"/> read LIVE (the tunable — never
    /// hardcoded, the card's rule); rows 1–3 are the TALK rows (T3.4 — §7's
    /// Barkeep / Drunkard / Veteran patron, enabled; each Enter pushes
    /// <see cref="DialogScene"/>); row 4 is the M4 T3.5 REQUEST BOARD row —
    /// the card's exact "Request board — {n} posted" (now enabled; Enter
    /// opens the RequestBoard subview). The rows are static across Drinks
    /// except the board count, so the rebuild after a commit is
    /// shape-uniformity with the siblings; the Rows setter silently
    /// revalidates the selection — after a Drink the selection stays on row
    /// 0 (the Drink row is still first and not dim), so a second Enter
    /// drinks again (while gold holds).
    /// </summary>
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

    /// <summary>
    /// The request-board row's exact label (the card): "Request board — {n}
    /// posted" (n = the posted side-quest count). The em dash is inside the
    /// Dialogue font's regions.
    /// </summary>
    private static string RequestBoardLabel(int postedCount) => Loc.Format("Tavern_RequestBoardRow", postedCount);

    /// <summary>
    /// The posted-quest count for the board row label — the same criterion
    /// as <see cref="RebuildBoardRows"/>: <see cref="QuestOps.VisibleQuests"/>
    /// entries in status "hidden" whose arc quest is kind "side", plus a
    /// hidden entry missing from the arc (the corrupt-save dim fallback
    /// counts in the label so the count matches the rendered rows).
    /// </summary>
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
    /// Rebuilds the RequestBoard subview's rows from the live world/arc (the
    /// ctor + every subview entry + after every accept): the POSTED side
    /// quests — <see cref="QuestOps.VisibleQuests"/> filtered to kind "side"
    /// + status "hidden" (D1; the board is the universal accept point
    /// regardless of giver — D9). Row = quest title (label) + raw giver npc
    /// id (detail — the QuestJournalScene raw-id giver rendering). A hidden
    /// world entry missing from the arc degrades to a dim raw-id row (the
    /// corrupt-save fallback); an arc-known non-side or non-hidden entry is
    /// skipped. Empty → the card's exact dim "No requests on the board."
    /// row (the subview stays open so Esc walks back). <see cref="_boardEntries"/>
    /// parallels the quest rows 1:1 for the activation handler.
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
                    // Corrupt-save degradation (world.json and arc.json
                    // disagree): raw id, dim (no title/giver/kind to act on).
                    _boardEntries.Add(entry);
                    rows.Add(new MenuRow(entry.Id, Dim: true));
                }

                continue;
            }

            if (quest.Kind != "side" || entry.Status != "hidden")
            {
                continue; // not posted: story quests live at the castle (T3.4); active/completed quests are off the board
            }

            _boardEntries.Add(entry);
            rows.Add(new MenuRow(quest.Title, quest.Giver)); // Enter opens the request detail (Accept/Reject)
        }

        if (rows.Count == 0)
        {
            rows.Add(new MenuRow(NoRequestsText, Dim: true)); // the card's exact empty line
        }

        _boardList.Rows = rows;
    }

    /// <summary>The mode switch in one step (the CastleScene SetMode shape).</summary>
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

    /// <summary>
    /// Feeds one list the frame's keyboard and restores its selection when
    /// the list is NOT the driven mode's (the GuildScene/CastleScene Feed —
    /// the every-frame feed keeps the widget's edge bookkeeping fresh, while
    /// the restore cancels the selection drift the feed would otherwise
    /// cause on a list the player is not driving).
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
    /// Enter on the service list (born-gate + frame-mode gated — the input
    /// contract in the file header): row 0 drinks, rows 1–3 push
    /// <see cref="DialogScene"/> with the §7 tavern NPC's engine registry key
    /// (D5's Id ?? Name rule — T3.3's ctor guards the id against the roster;
    /// the rumor topic lives INSIDE the dialog, D7 — the drunkard is ALWAYS
    /// available: night gating is flavor, not a hard lock). Row 4 (M4 T3.5)
    /// opens the RequestBoard subview (rebuilt from the live world/arc — a
    /// dialog turn may have changed the posted set since the last visit).
    /// </summary>
    private void OnListActivated(int index)
    {
        if (!_acceptActivations || _frameMode != TavernMode.ServiceList)
        {
            return; // the born-mid-flow gate + the inactive-mode gate (the file header)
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

    /// <summary>
    /// Opens the RequestBoard subview: rebuilds the posted rows from the live
    /// world/arc (the ctor + every entry) and switches the mode. The list is
    /// state-preserved across entries via the Rows setter's silent
    /// revalidation (the first entry lands on the first selectable row).
    /// </summary>
    private void EnterRequestBoard()
    {
        RebuildBoardRows();
        SetMode(TavernMode.RequestBoard);
    }

    /// <summary>
    /// Enter on the RequestBoard list (born-gate + frame-mode gated): a
    /// posted side-quest row opens the RequestDetail subview showing that
    /// quest's title + description with Accept/Reject choices; the dim
    /// empty/fallback rows never activate (MenuList's dim guard). The bounds
    /// and the status/kind re-checks are defensive only.
    /// </summary>
    private void OnBoardActivated(int index)
    {
        if (!_acceptActivations || _frameMode != TavernMode.RequestBoard)
        {
            return; // the born-mid-flow gate + the inactive-mode gate (the file header)
        }

        if (index < 0 || index >= _boardEntries.Count)
        {
            return; // defensive — unreachable via MenuList's dim guard
        }

        QuestEntry entry = _boardEntries[index];
        Quest? quest = FindArcQuest(_arc, entry.Id);
        if (quest is null || quest.Kind != "side" || entry.Status != "hidden")
        {
            return; // defensive — the dim fallback row never activates
        }

        _detailQuestId = entry.Id;
        _detailList.Select(0); // Accept is the default choice
        SetMode(TavernMode.RequestDetail);
    }

    /// <summary>
    /// Enter on the RequestDetail choices (born-gate + frame-mode gated):
    /// Accept runs <see cref="AcceptPostedQuest"/> and returns to the board;
    /// Reject returns to the board with the request still posted (no state
    /// change, no autosave). Esc also walks back to the board without
    /// removing the request.
    /// </summary>
    private void OnDetailActivated(int index)
    {
        if (!_acceptActivations || _frameMode != TavernMode.RequestDetail)
        {
            return; // the born-mid-flow gate + the inactive-mode gate (the file header)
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
            // Rejecting leaves the request on the board (no state change).
            _toasts.Add(RejectToastText);
            SetMode(TavernMode.RequestBoard);
        }
    }

    /// <summary>
    /// The request-board accept (M4 T3.5 — the card): runs
    /// <see cref="QuestOps.AcceptQuest"/> (PURE — returns a NEW
    /// <see cref="WorldState"/> with the posted entry's status flipped
    /// hidden → active; the arc is NOT touched), replaces
    /// <see cref="TownState.World"/> + the scene cache, fires
    /// <see cref="TownGame.Autosave"/> (§5.2's quest-state-change trigger —
    /// D11; one of the three call sites TownGame.Autosave's doc audit names),
    /// toasts the card's exact "Quest accepted — check your journal", and
    /// rebuilds both row sets (the accepted row leaves the board; the tavern
    /// row's posted count drops immediately). Returns true on success so the
    /// detail view can return to the board; a rejected op (corrupt save —
    /// the pure op throws BEFORE building) toasts the domain's message and
    /// leaves the state untouched (the GuildScene/CastleScene Commit
    /// convention), returning false.
    /// </summary>
    private bool AcceptPostedQuest(QuestEntry entry)
    {
        try
        {
            WorldState world = QuestOps.AcceptQuest(_world, entry.Id);

            _world = world;
            TownState state = _host.TownState;
            state.World = world;
            _host.Autosave(); // §5.2 quest-state-change trigger (D11) — world.json

            _toasts.Add(AcceptToastText);
            RebuildRows();      // the tavern row's "{n} posted" count drops
            RebuildBoardRows(); // the accepted row leaves the board (empty line when none remain)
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

    /// <summary>
    /// The RequestDetail subview: the shared card panel showing the selected
    /// quest's title + wrapped description above the Accept/Reject choice
    /// list. The request remains posted while this view is open; Reject and
    /// Esc simply return to the board.
    /// </summary>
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

    /// <summary>
    /// One word-wrapped content line (the QuestJournalScene DrawWrappedLine
    /// rule — greedy whitespace split, clipped at the pane bottom).
    /// </summary>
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

    /// <summary>The greedy word-wrap (the QuestJournalScene WrapText rule).</summary>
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
    /// The arc content join (D5 — arc.json carries the full quest): the
    /// quest with <paramref name="questId"/>, or null when the arc does not
    /// carry it (the corrupt-save degradation — dim raw-id row).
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

    /// <summary>
    /// Pushes <see cref="DialogScene"/> AND raises the resume-resync flag —
    /// EVERY talk-row push goes through here (the TownScene.PushTownScene
    /// precedent, location-scene side): the dialog's pop key (Esc) may
    /// still be held on the pop frame, and this scene's Esc bookkeeping
    /// froze while the dialog was on top — without the resync that held
    /// key reads as a fresh Esc edge and pops this scene one level too
    /// soon (the T3.4 smoke's phantom double-pop: ONE Esc walked dialog →
    /// tavern → town, and the player's next Esc then autosaved + exited
    /// town). The flag's consumer is the top of Update (the resume-frame
    /// resync — see the field doc).
    /// </summary>
    /// <param name="npcId">
    /// The talked-to NPC's engine registry key (§7's tavern rows; D5's
    /// Id ?? Name rule — T3.3's ctor guards the id against the roster).
    /// </param>
    private void PushTalk(string npcId)
    {
        _host.PushScene(new DialogScene(_host, npcId, TownChrome.LocationArtPath("tavern")));
        _resumeResync = true; // the pop frame resyncs (the field doc)
    }

    /// <summary>
    /// The drink op — <see cref="TownServices.Eat"/> (D6: eat/drink are
    /// identical mechanics, flavor-differing — the tavern REUSES the inn's
    /// pure op verbatim): charges <see cref="TownServices.EatGoldCost"/>
    /// gold and gives every ACTIVE member the small instant restore (+
    /// <see cref="TownServices.EatRestorePercent"/>% of its Derive
    /// MaxHp/MaxTp, floor rounding, capped at the maxima; the reserves are
    /// untouched). Insufficient gold throws InvalidOperationException
    /// BEFORE any record is built (the message names the held amount —
    /// SpendGold's rule) → the Commit toasts it and the state is untouched;
    /// a corrupt roster throws KeyNotFoundException the same way
    /// (Progression.Derive's catalog exception propagates).
    /// </summary>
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
    /// Runs one tavern op and commits it: the op lambda runs the PURE domain
    /// op and assigns the NEW records (Party+Inventory for the Drink) to
    /// TownState AND the scene's cache; this helper then fires
    /// <see cref="TownGame.Autosave"/>, rebuilds the rows and toasts the
    /// success message.
    ///
    /// EVERY successful Drink also autosaves — the card's rule ("D6 +
    /// Autosave"). NOTE the trigger site: this per-op call is the tavern's
    /// autosave trigger — an ADDITIVE trigger beyond §5.2's listed set
    /// (mirroring GuildScene's phrasing; an explicit action — the POC-2
    /// synchronous-save precedent, never per frame); T6.1's card audits
    /// the trigger set and verifies this wiring.
    ///
    /// A REJECTED op throws BEFORE any record is built (the pure op's
    /// all-or-nothing convention — it runs before the lambda's assignments),
    /// so the toast carries the domain's own message and the state is
    /// untouched — the caller keeps its rows/selection. Exceptions caught
    /// (TownServices.Eat's documented throws, minus ArgumentNullException —
    /// a null argument is a host bug that fails loudly):
    /// InvalidOperationException (insufficient gold — SpendGold's rule, the
    /// message names the held amount) and KeyNotFoundException (a corrupt
    /// roster — an unknown class/equipment id; Progression.Derive's catalog
    /// exception propagates).
    /// </summary>
    /// <param name="successMessage">
    /// The toast added on commit (the judgment-call copy — the constants
    /// block documents the string).
    /// </param>
    /// <param name="op">
    /// The op lambda: the pure op + the record assignments (it throws
    /// BEFORE any assignment on a rejection — the state stays untouched).
    /// </param>
    private void Commit(string successMessage, Action op)
    {
        try
        {
            op();
            _host.Autosave(); // the per-op trigger (the doc above) — an explicit action, never per frame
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

    /// <summary>One centered text line at <paramref name="y"/> (the
    /// GuildScene title-beat shape — the centering is TitleScene's).</summary>
    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}
