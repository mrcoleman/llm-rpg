using LlmRpg.Core.Themes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Town;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// M2 T5.2 — the town shops (spec A.4 §7's two shop rows + A.5 §10): ONE
// scene for BOTH §7 shops, pushed by town's routing seam (T4.1's
// OnLocationActivated — T5.2 swapped the Forge + Apothecary toast cases for
// PushTownScene(new ShopScene(_host, shopId)); the shop id parameterizes
// everything below). HeaderBar (day/time from TownState.Meta; gold/shards
// from the inventory — the card's live-header rule) + the shop-name title
// line + the tab strip (Buy / Sell, plus Craft / Upgrade on the blacksmith)
// + the tab's MenuList + the toast band + the hint strip. Every successful
// transaction replaces TownState.Inventory and fires the host's Autosave()
// (the card's rule — §5.2's "shop transaction" trigger; the Commit call site
// below is the documented trigger site, T6.1 audits the set); a rejected op
// toasts the domain's own message and leaves the inventory untouched (the
// pure ops throw BEFORE any file is built).
//
// PRICING (D4 — ShopCatalog's derived rules, no shop-item tables): Buy rows
// price every stock item at ShopCatalog.BuyPriceGold (Value) EXCEPT the rare
// items (Value ≥ 40 — the apothecary's rare stock), which cost
// BuyPriceShards amber shards; Sell rows price ANY owned item at
// SellPriceGold (floor(Value / 2)) — the sell side has NO stock check
// (treasures included). Currency suffixes are spelled lowercase ("{n} gold"
// / "{n} shards") — ONE consistent format across every row (judgment call,
// documented in the report).
//
// RECIPES (D5 — BlacksmithOps' ONE table, Kind-filtered): the Craft tab
// lists the "craft" recipes, the Upgrade tab the "upgrade" recipes; a row is
// "{name} — {inputs summary} => {output} ({costs})". The card's "→" arrow
// glyph is NOT inside the Dialogue font's CharacterRegions (arrows fall back
// to '?' — the TownScene/GuildScene glyph notes), so the row carries the
// ASCII "=>" instead (documented deviation; every other glyph the rows use
// — ×, —, · — IS in the font's regions).
//
// TABS + INPUT CONTRACT (the phase-4/5 shared set): Left/Right cycle the
// tabs WRAPPING at the ends (StatusScene's tab precedent — the card leaves
// the switch key open; Left/Right matches the scene family and the hint
// names them by word). The tab strip is a simple drawn row (StatusScene's
// DrawTabs shape — FloorBand + Gold on the active tab, LightGray on the
// rest; NOT a MenuList — the card's allowed choice). ONE MenuList serves
// every tab (GuildScene's swap-on-entry pattern): its rows are rebuilt on
// tab entry (the selection resets to row 0 — TitleScene/GuildScene's
// entry-reset precedent) and after every committed op. The Sell tab
// restores the selection BY ITEM ID, not by index (the T5.1 harness lesson:
// the Rows setter revalidates the index silently, and selling a stack's last
// unit REMOVES its row — InventoryOps drops emptied stacks — so an
// index-preserving revalidation would land the selection on a DIFFERENT
// item and the next Enter would mis-sell it). The scene-level Left/Right
// edges gate the activation handlers on the frame's STARTING tab
// (_frameTab — the GuildScene _frameMode discipline: exactly ONE tab
// transition per frame) plus the born-mid-flow gate (_acceptActivations —
// the town Enter that pushed this scene is likely still held on the first
// fed frame).
//
// THREADING CONTRACT (Game1 / reuse map §4): the ctor reads NO files —
// TownState is already loaded (the title's create/load filled all five
// fields; the ctor guards Meta/Inventory EXPLICITLY with a loud named-field
// InvalidOperationException — a null is a host bug, not player input, the
// GuildScene convention). Update touches render-thread state only; the ONE
// file-IO call is the per-op Autosave() on an explicit transaction (the
// POC-2 synchronous-save precedent — never per frame).
//
// LAYOUT (1024×600, Margin 16 — the card's guidance): header band
// (HeaderBar — 36 px, TownScene's precedent) → the centered shop-name title
// line → the tab strip → the tab's MenuList (full content width; the
// viewport cap is raised to the bounds' row capacity so the apothecary's 11
// stock rows fit WITHOUT scrolling (the card's "cap visible rows or let
// MenuList scroll" rule); a larger inventory still scrolls via the bounds
// clip + the selection-follow offset) →
// the toast band (stacks upward above the hint line; ToastRows=2, so a full
// stack cannot reach the list's last rows — M2 toasts never expire) → the
// bottom-anchored hint strip. The band/line positions are computed in the
// ctor from the font's LineSpacing (the degraded fallback when the host font
// failed to load — Draw degrades to a cleared screen anyway).

/// <summary>
/// M2 T5.2 — the town shops (spec §7's two shop rows / §10): ONE scene for
/// BOTH the Blacksmith's Forge and the Apothecary &amp; Shop, parameterized
/// by the shop id (town's routing seam pushes it). A live HeaderBar
/// (day/time + gold/shards), the shop-name title line, the tab strip (Buy /
/// Sell — plus Craft / Upgrade on the blacksmith) and the tab's <see
/// cref="MenuList"/>. Every successful transaction replaces
/// <see cref="TownState.Inventory"/> and fires <see cref="TownGame.Autosave"/>;
/// a rejected op toasts the domain's own message and leaves the inventory
/// untouched. Esc pops back to town (the scene never exits the game).
/// </summary>
/// <remarks>
/// <para>
/// The scene requires a fully loaded TownState (the title's all-or-nothing
/// create/load fills all five fields before town pushes); the ctor guards the
/// two records it reads (Meta/Inventory) EXPLICITLY — a null fails loudly
/// with a named-field message instead of a bare NullReferenceException (a
/// null is a host bug, not player input — the GuildScene convention). An
/// unknown shop id fails through <see cref="ShopCatalog.ById"/>'s own
/// KeyNotFoundException (both routing call sites pass the two literal §7
/// ids; the catalog's message already names the offending id). The shops are
/// deterministic UI (§10) — NO NPC flavor line is rendered (the §7 note:
/// "v1: deterministic menus; banter is a later option").
/// </para>
/// </remarks>
public sealed class ShopScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — Margin = Game1's text margin convention (the card).
    private const int Margin = 16;
    private const int HeaderHeight = 36; // the header band (TownScene's precedent)
    private const int HeaderGap = 8;     // gap: header band → the title line
    private const int TitleGap = 4;      // gap: the title line → the tab strip
    private const int TabGap = 8;        // gap: the tab strip → the list
    private const int TabSpacing = 24;   // gap between tab labels (StatusScene's)
    private const int TabPadX = 6;       // the selection band's side padding (StatusScene's)
    private const int ToastRows = 2;     // the toast band's row budget (TownScene's precedent)
    private const int ToastGap = 8;      // gap: the toast band ↔ the hint line / the list's bottom

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the empty-sell line (the card's string) + the two hint lines
    // (the keys are named by WORD — the arrows ↑/↓ are NOT inside the
    // Dialogue font's regions; "·" and the em dash are).
    private static string NothingToSellText => Loc.Get("Shop_NothingToSell");
    private static string BuySellHintText => Loc.Get("Shop_Hint_BuySell");
    private static string BlacksmithHintText => Loc.Get("Shop_Hint_Blacksmith");

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>
    /// The scene's tabs — the card's strip order (Buy / Sell [, Craft /
    /// Upgrade for the blacksmith]). Private: the tab state is scene state;
    /// the widgets only ever see rows/text.
    /// </summary>
    private enum ShopTab
    {
        Buy,
        Sell,
        Craft,
        Upgrade,
    }

    private readonly TownGame _host;

    // The resolved shop (§7 row — Name for the title line, Kind for the tab
    // set + the hint line). Resolved in the ctor via ShopCatalog.ById (an
    // unknown id surfaces the catalog's own KeyNotFoundException — a host
    // bug; both routing call sites pass literal ids).
    private readonly ShopDef _shop;

    // The loaded inventory file — guarded in the ctor (a null is a host bug)
    // and REPLACED on every committed transaction (the pure ops return a new
    // InventoryFile; nothing else mutates TownState.Inventory while this
    // scene owns the frame).
    private InventoryFile _inventory;

    // The ctor-computed layout anchors (the TownScene precedent): _band = one
    // text row's height; _titleY/_tabY = the title line's / the tab strip's y.
    private readonly int _band;
    private readonly int _titleY;
    private readonly int _tabY;

    // The T3.2 widgets — the card's list. ONE MenuList serves every tab
    // (GuildScene's swap-on-entry pattern); the HeaderBar is the card's
    // live-currency rule (refreshed every frame from the live TownState —
    // TownScene's RefreshTownState precedent).
    private readonly HeaderBar _header;
    private readonly MenuList _list;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    // The tab set (the card: Buy/Sell for the apothecary, + Craft/Upgrade
    // for the blacksmith) + the current position in it.
    private readonly IReadOnlyList<ShopTab> _tabs;
    private int _tabIndex;

    // The tab the frame STARTED in (set first thing in Update). The
    // activation handlers gate on THIS, not on Tab: exactly ONE tab
    // transition can happen per frame, so the scene-level Left/Right edge
    // (which runs AFTER the list's Update) cannot let a LATER widget act on
    // the same Enter. (The card's multi-mode discipline — the GuildScene
    // _frameMode precedent; here it is defensive, because the tab switch is
    // scene-level and cannot interleave with the widget's Enter handler.)
    private ShopTab _frameTab;

    // The row backings (the activated index maps 1:1 onto these, like
    // GuildScene's _classTargets): _stock = the Buy tab's rows (ShopCatalog
    // .Stock — static per shop); the two recipe lists are the Kind-filtered
    // D5 table (only the blacksmith's tabs ever render them).
    private readonly IReadOnlyList<ItemDef> _stock;
    private readonly IReadOnlyList<CraftRecipe> _craftRecipes;
    private readonly IReadOnlyList<CraftRecipe> _upgradeRecipes;

    // The born-mid-flow activation gate (the input contract above): the
    // first fed frame drops every activation (the town Enter is likely still
    // held), frame 2+ accepts.
    private bool _acceptActivations;

    // The scene-level edge bookkeeping for Left/Right/Esc (the list owns its
    // own Up/Down/Enter edges — the JustPressed pattern, a held key fires
    // once).
    private KeyboardState _previousKeyboard = new();

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// Always false — the scene NEVER exits the game (the card: Esc → town).
    /// The tab strip is not a mode stack (Left/Right switches tabs within
    /// the one level), so Esc always pops the host's scene stack
    /// (<see cref="TownGame.PopScene"/>) back to the town hub; town's
    /// resume-resync flag (raised by TownScene's push of this scene — the
    /// T4.2 lesson) covers the pop frame's held key on the town side.
    /// </summary>
    public bool ExitRequested => false;

    /// <summary>The current tab (a computed view of <see cref="_tabIndex"/>
    /// — the single source of truth).</summary>
    private ShopTab Tab => _tabs[_tabIndex];

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (Meta
    /// behind the HeaderBar's day/time, Inventory behind every row + the
    /// ops), <see cref="TownGame.Autosave"/> (the per-transaction trigger —
    /// the card's rule), <see cref="TownGame.PopScene"/> (the Esc → town
    /// transition) and the internal Batch/Font render accessors. REQUIREMENT:
    /// the host's TownState is fully loaded (the title's all-or-nothing
    /// create/load fills all five fields before town pushes). The ctor guards
    /// the two records it reads EXPLICITLY: a null fails loudly with a
    /// named-field <see cref="InvalidOperationException"/> (a host bug, not
    /// player input — the GuildScene convention), never a bare
    /// NullReferenceException from the row build.
    /// </param>
    /// <param name="shopId">
    /// The shop's <see cref="ShopDef.Id"/> — town's routing seam passes the
    /// two literal §7 ids ("blacksmith" / "apothecary"). An unknown id
    /// surfaces <see cref="ShopCatalog.ById"/>'s own KeyNotFoundException
    /// (the documented judgment call: a bad id is a host bug, and the
    /// catalog's message already names the offending id — re-wrapping would
    /// only add noise).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> or <paramref name="shopId"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not fully loaded (a null Meta/Inventory —
    /// unreachable via town's push path; a host bug).
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// <paramref name="shopId"/> is not a known shop id (a host bug — both
    /// routing call sites pass literal ids).
    /// </exception>
    public ShopScene(TownGame host, string shopId)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(shopId);

        _host = host;

        // The explicit null guards (the card's rule — the GuildScene/
        // TownScene convention): town pushes this scene only with a campaign
        // loaded, so a null here fails LOUDLY with a named-field message
        // instead of a bare NullReferenceException from the row build (or
        // from the HeaderBar's initial values). NOT TitleScene's
        // degrade-gracefully style: that style guards corrupt PLAYER-editable
        // saves; fabricating default meta/inventory here would INVENT data
        // (a false purse) and hide the host bug.
        CampaignMeta meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes ShopScene (a host bug, not player input).");
        _inventory = host.TownState.Inventory
            ?? throw new InvalidOperationException(
                "TownState.Inventory is null — the host must load a campaign before town pushes ShopScene (a host bug, not player input).");

        // The shop resolution — let the catalog's own KeyNotFoundException
        // surface (the judgment call in the ctor doc: a bad id is a host
        // bug; the message already names the offending id).
        _shop = ShopCatalog.ById(shopId);

        // The card's tab set: the blacksmith gets Craft/Upgrade (D5 — its
        // recipe table); the apothecary (and any future non-blacksmith kind)
        // gets Buy/Sell only.
        bool isBlacksmith = _shop.Kind == "blacksmith";
        _tabs = isBlacksmith
            ? [ShopTab.Buy, ShopTab.Sell, ShopTab.Craft, ShopTab.Upgrade]
            : [ShopTab.Buy, ShopTab.Sell];

        // The Buy rows' backing — the shop's stock, derived from ItemCatalog
        // (D4 — no shop-item tables).
        _stock = ShopCatalog.Stock(shopId);

        // The recipe backings — D5's ONE table, Kind-filtered (the tabs gate
        // their use; the lists are built unconditionally so the fields stay
        // readonly).
        _craftRecipes = BlacksmithOps.Recipes.Where(r => r.Kind is "craft").ToList();
        _upgradeRecipes = BlacksmithOps.Recipes.Where(r => r.Kind is "upgrade").ToList();

        // The band sizing (the TownScene precedent): one LineSpacing+2 row;
        // the font measures the line, the degraded fallback only when the
        // host font failed to load.
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        _titleY = Margin + HeaderHeight + HeaderGap;
        _tabY = _titleY + _band + TitleGap;
        int listY = _tabY + _band + TabGap;

        // The toast band stacks UPWARD from its bottom edge (ToastStack's
        // render rule — the band's top edge is decorative): the bottom edge
        // sits above the hint line (Bottom − LineSpacing), and the band's
        // row budget (ToastRows) caps the stack so a full stack (M2 toasts
        // never expire) cannot reach the list's last rows.
        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        // The list spans the full content width (the long recipe rows need
        // it); its height runs to the toast band. The viewport cap is raised
        // to the bounds' row capacity so the WHOLE apothecary stock (11 rows)
        // fits without scrolling (the card's "cap visible rows or let
        // MenuList scroll" rule — the cap, here); a larger sell inventory
        // still scrolls via the bounds clip + the selection-follow offset.
        int listHeight = Math.Max(_band, toastTop - ToastGap - listY);

        _header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            meta.Day, meta.Time, _inventory.Gold, _inventory.AmberShards);

        _list = new MenuList(new Rectangle(Margin, listY, VirtualScreen.Width - 2 * Margin, listHeight), []);
        _list.VisibleRows = Math.Max(1, listHeight / _band); // the bounds stay the hard clip (MenuList's rule)
        _list.Activated += OnListActivated;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            isBlacksmith ? BlacksmithHintText : BuySellHintText);

        _toasts = new ToastStack(
            new Rectangle(Margin, toastTop, VirtualScreen.Width - 2 * Margin, ToastRows * _band),
            ToastRows);

        RebuildCurrentRows(restoreSellSelection: false); // the ctor's initial rows (the Buy tab)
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
        _backdrop = TownChrome.LoadLocation(_host.Assets, _shop.Id == "blacksmith" ? "blacksmith" : "apothecary");
    }

    /// <summary>
    /// One frame of scene logic — no file IO except the per-transaction
    /// Autosave() on an explicit action (the threading contract in the file
    /// header). The HeaderBar refreshes from the LIVE TownState every frame
    /// (the card's live-header rule — the documented choice: a few int
    /// assignments, so the header can never drift after ANY transaction
    /// without wiring every op path — TownScene's RefreshTownState
    /// precedent); the list takes the frame's keyboard; the Left/Right/Esc
    /// edges are the scene's (JustPressed — a held key fires once).
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        _frameTab = Tab; // the activation handlers gate on the frame's STARTING tab (the field doc)

        RefreshHeader();

        // The ONE input widget — fed every frame (its per-instance edge
        // bookkeeping stays fresh, so a key held across a tab switch cannot
        // phantom-activate).
        _list.Update(keyboard);

        _acceptActivations = true; // frame 2+ accepts — the born-mid-flow gate (the file header)

        // Left/Right cycle the tabs, WRAPPING at the ends (StatusScene's tab
        // precedent — the file header's judgment call).
        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left))
        {
            MoveTab(-1);
        }
        else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right))
        {
            MoveTab(1);
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            _host.PopScene(); // Esc → town (the card — the scene never exits the game)
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// One frame of scene rendering — clear + the header band + the centered
    /// shop-name title + the tab strip + the tab's list + the hint + the
    /// toasts, ONE Begin/End per frame (the POC-2 pattern). Mirrors Game1's
    /// font degradation: no font → cleared screen, no text (the failure was
    /// logged once in the host's LoadContent). No file IO.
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

        // The title line — the shop's display name (§7), centered (the
        // GuildScene title-beat shape). NO flavor line: §7 marks the shops
        // deterministic UI ("v1: deterministic menus; banter is a later
        // option") — the file header's judgment call.
        DrawCentered(ctx, _shop.Name, _titleY, UiKit.PrimaryTextColor);

        DrawTabs(ctx);
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _list.Bounds);
        _list.Draw(ctx);
        _hint.Draw(ctx);
        _toasts.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// Refreshes the HeaderBar from the LIVE TownState — called every frame
    /// from Update (the documented choice: the card requires the header to
    /// update live after every transaction; a per-frame refresh makes that
    /// structurally true without a Commit-path hook, and the cost is a few
    /// int assignments — TownScene.RefreshTownState's precedent). The ctor
    /// guards Meta/Inventory and nothing nulls them while this scene is on
    /// top, so the <c>!</c> matches TownScene's.
    /// </summary>
    private void RefreshHeader()
    {
        TownState state = _host.TownState;
        CampaignMeta meta = state.Meta!;
        InventoryFile inventory = state.Inventory!;

        _header.Day = meta.Day;
        _header.Time = meta.Time;
        _header.Gold = inventory.Gold;
        _header.AmberShards = inventory.AmberShards;
    }

    /// <summary>
    /// Moves the tab cursor by <paramref name="direction"/> (-1 left / +1
    /// right), WRAPPING at the ends (StatusScene's precedent), then swaps
    /// the list's rows for the new tab and resets the selection to row 0
    /// (the tab-entry reset — GuildScene's EnterActions precedent; -1 when
    /// every row is dim — the empty Sell tab — MenuList no-ops).
    /// </summary>
    private void MoveTab(int direction)
    {
        int count = _tabs.Count;
        int index = (_tabIndex + direction + count) % count; // wrap at the ends
        if (index == _tabIndex)
        {
            return; // a single-tab shop never moves (defensive — both §7 shops have ≥ 2 tabs)
        }

        _tabIndex = index;
        RebuildCurrentRows(restoreSellSelection: false); // the tab entry's row-0 reset owns the selection (the param doc)
        _list.Select(0);
    }

    /// <summary>
    /// Rebuilds the list's rows for the CURRENT tab (the ctor + every tab
    /// switch + every committed op — the rows are always live). The Sell tab
    /// goes through <see cref="RebuildSellRows"/>; the other tabs' rows are
    /// static (the stock / the recipe table), so the Rows setter's silent
    /// revalidation keeps the selection.
    /// </summary>
    /// <param name="restoreSellSelection">
    /// Whether the Sell tab restores its selection BY ITEM ID (true on a
    /// committed op — the selection really was a sell selection). FALSE on a
    /// tab entry: the list's selection then belongs to the tab being LEFT
    /// (stale for the sell rows), and <see cref="MoveTab"/>'s row-0 reset
    /// owns the selection instead.
    /// </param>
    private void RebuildCurrentRows(bool restoreSellSelection)
    {
        switch (Tab)
        {
            case ShopTab.Buy:
                _list.Rows = BuyRows();
                break;

            case ShopTab.Sell:
                RebuildSellRows(restoreSellSelection);
                break;

            case ShopTab.Craft:
                _list.Rows = RecipeRows(_craftRecipes);
                break;

            case ShopTab.Upgrade:
                _list.Rows = RecipeRows(_upgradeRecipes);
                break;
        }
    }

    /// <summary>
    /// The Buy tab's rows — the shop's stock in <see cref="ShopCatalog.Stock"/>'s
    /// (catalog) order: "{name} ({tier}) — {price}" with the D4 currency
    /// (rare → shards, everything else → gold). The stock never renders empty
    /// (both shops stock ≥ 5 items), so no dim line is needed here.
    /// </summary>
    private List<MenuRow> BuyRows()
    {
        var rows = new List<MenuRow>(_stock.Count);
        foreach (ItemDef item in _stock)
        {
            rows.Add(new MenuRow(BuyRowText(item)));
        }

        return rows;
    }

    /// <summary>
    /// The Sell tab's rows — EVERY owned stack from the LIVE inventory
    /// ("{name} ×{qty} — {sell price} each"; the shop buys ANY item, D4 —
    /// treasures included), or the dim "nothing to sell" line when the
    /// inventory is empty (the LabyrinthScene/GuildScene empty-list
    /// precedent — navigation skips it). When <paramref name="restoreSelection"/>
    /// is set (a committed op — NOT a tab entry), the selection is restored
    /// BY ITEM ID, not by index: selling a stack's last unit REMOVES its row
    /// (InventoryOps drops emptied stacks), and the Rows setter's silent
    /// index revalidation would land the selection on a DIFFERENT item —
    /// the T5.1 harness lesson. A restored id that left the list entirely
    /// falls back to the setter's first-selectable revalidation.
    /// </summary>
    private void RebuildSellRows(bool restoreSelection)
    {
        string? selectedId = restoreSelection ? SelectedSellItemId() : null; // captured BEFORE the swap (the rows still mirror the pre-op inventory)

        InventoryFile inventory = _inventory;
        var rows = new List<MenuRow>(inventory.Items.Count + 1);
        foreach (InventoryItem stack in inventory.Items)
        {
            rows.Add(SellRow(stack));
        }

        if (rows.Count == 0)
        {
            rows.Add(new MenuRow(NothingToSellText, Dim: true)); // navigation skips it
        }

        _list.Rows = rows;

        if (selectedId is string id)
        {
            for (int i = 0; i < inventory.Items.Count; i++)
            {
                if (inventory.Items[i].ItemId == id)
                {
                    _list.Select(i); // a no-op when already selected
                    return;
                }
            }
            // The sold item left the list entirely — the Rows setter's
            // revalidation already fell the selection back to the first
            // selectable row (-1 when every row is dim).
        }
    }

    /// <summary>
    /// The currently selected Sell row's item id — null when the Sell tab is
    /// not active, nothing is selected (-1) or the selection is out of the
    /// backing range (the dim "nothing to sell" row).
    /// </summary>
    private string? SelectedSellItemId()
    {
        if (Tab != ShopTab.Sell)
        {
            return null;
        }

        int index = _list.SelectedIndex;
        IReadOnlyList<InventoryItem> items = _inventory.Items;
        return index >= 0 && index < items.Count ? items[index].ItemId : null;
    }

    /// <summary>The recipe rows for one tab (the Kind-filtered D5 table).</summary>
    private static List<MenuRow> RecipeRows(IReadOnlyList<CraftRecipe> recipes)
    {
        var rows = new List<MenuRow>(recipes.Count);
        foreach (CraftRecipe recipe in recipes)
        {
            rows.Add(new MenuRow(RecipeRowText(recipe)));
        }

        return rows;
    }

    /// <summary>
    /// One Buy row — "{name} ({tier}) — {price}" (the card's format). The D4
    /// currency: a rare item (Value ≥ 40) costs BuyPriceShards amber
    /// shards; everything else costs BuyPriceGold gold. The lowercase
    /// suffix ("{n} gold" / "{n} shards") is the documented judgment call —
    /// ONE consistent format across every row.
    /// </summary>
    private static string BuyRowText(ItemDef item)
    {
        string price = ShopCatalog.IsRare(item)
            ? Loc.Format("Shop_PriceShards", ShopCatalog.BuyPriceShards(item))
            : Loc.Format("Shop_PriceGold", ShopCatalog.BuyPriceGold(item));
        return Loc.Format("Shop_BuyRow", item.Name, item.Tier, price);
    }

    /// <summary>
    /// One Sell row — "{name} ×{qty} — {sell price} each" (the card's
    /// format; the sell price is floor(Value / 2), D4). A corrupt/
    /// hand-written inventory.json stack whose id the catalog rejects
    /// degrades to the raw id + an em-dash price (the GuildScene ClassName
    /// precedent — the row build never throws); trying to sell it still
    /// reaches <see cref="ShopOps.Sell"/>, which throws KeyNotFoundException
    /// → the Commit toasts the domain's message and the state is untouched.
    /// </summary>
    private static MenuRow SellRow(InventoryItem stack)
    {
        ItemDef? item = TryResolveItem(stack.ItemId);
        string name = item?.Name ?? stack.ItemId;
        string price = item is not null
            ? Loc.Format("Shop_PriceEach", ShopCatalog.SellPriceGold(item))
            : Loc.Get("Shop_PriceEachUnknown");
        return new MenuRow(Loc.Format("Shop_SellRow", name, stack.Qty, price));
    }

    /// <summary>
    /// One Craft/Upgrade row — "{name} — {inputs summary} => {output name}
    /// ({costs})" (the card's format; the ASCII "=>" stands in for the
    /// card's "→" arrow glyph, which the Dialogue font does not carry — the
    /// file header's documented deviation). The inputs summary joins the
    /// recipe's stacks as "{itemName} ×{qty}" with " + "; the costs are
    /// "{gold} gold" plus "+ {shards} shards" when the recipe carries a
    /// shard cost (D5's "rising cost" on the T3+ upgrade).
    /// </summary>
    private static string RecipeRowText(CraftRecipe recipe)
    {
        string inputs = string.Join(
            Loc.Get("Shop_RecipeInputSeparator"),
            recipe.Inputs.Select(i => Loc.Format("Shop_RecipeInput", ItemName(i.ItemId), i.Qty)));
        string costs = recipe.ShardCost > 0
            ? Loc.Format("Shop_CostGoldShards", recipe.GoldCost, recipe.ShardCost)
            : Loc.Format("Shop_CostGold", recipe.GoldCost);
        return Loc.Format("Shop_RecipeRow", recipe.Name, inputs, ItemName(recipe.OutputItemId), costs);
    }

    /// <summary>
    /// The catalog item's display name, GUARDED (the GuildScene ClassName
    /// precedent): an unknown item id in a corrupt/hand-written
    /// inventory.json falls back to the raw id instead of throwing from the
    /// row build or a toast.
    /// </summary>
    private static string ItemName(string itemId) => TryResolveItem(itemId)?.Name ?? itemId;

    /// <summary>The catalog lookup, or null when the catalog rejects the id
    /// (the <see cref="ShopOps"/>/<see cref="BlacksmithOps"/> throw paths
    /// still report it — the rows only degrade).</summary>
    private static ItemDef? TryResolveItem(string itemId)
    {
        try
        {
            return ItemCatalog.ById(itemId);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Enter on the list (frame-tab/born-gate gated — the input contract in
    /// the file header): the activated index maps 1:1 onto the current
    /// tab's backing (the stock / the inventory stacks / the Kind-filtered
    /// recipes), so the dim "nothing to sell" row never reaches here (a dim
    /// row never activates — MenuList's rule).
    /// </summary>
    private void OnListActivated(int index)
    {
        if (_frameTab != Tab || !_acceptActivations)
        {
            return; // the born-mid-flow gate (the file header)
        }

        switch (Tab)
        {
            case ShopTab.Buy:
                Buy(index);
                break;

            case ShopTab.Sell:
                Sell(index);
                break;

            case ShopTab.Craft:
                Craft(index);
                break;

            case ShopTab.Upgrade:
                Upgrade(index);
                break;
        }
    }

    /// <summary>
    /// The Buy op — <see cref="ShopOps.Buy"/> qty 1 at this shop (the card:
    /// "Enter buys qty 1"). Insufficient gold/shards throws
    /// InvalidOperationException BEFORE any file is built → the Commit
    /// toasts the domain's message (it names the held amount) and the state
    /// is unchanged; the scene stays on the Buy tab.
    /// </summary>
    private void Buy(int index)
    {
        if (index < 0 || index >= _stock.Count)
        {
            return; // defensive — the rows mirror the stock
        }

        ItemDef item = _stock[index];
        InventoryFile inventory = _inventory;

        if (Commit(() => ShopOps.Buy(inventory, _shop.Id, item.Id, 1)))
        {
            _toasts.Add(Loc.Format("Shop_ToastBought", item.Name));
        }
    }

    /// <summary>
    /// The Sell op — <see cref="ShopOps.Sell"/> qty 1 of the selected
    /// stack (the card: "Enter sells 1"). ANY owned item is sellable (D4 —
    /// no stock check); the domain's throws (a held-qty shortfall, a
    /// catalog-rejected id) toast through the Commit and leave the state
    /// unchanged.
    /// </summary>
    private void Sell(int index)
    {
        InventoryFile inventory = _inventory;
        if (index < 0 || index >= inventory.Items.Count)
        {
            return; // defensive — the rows mirror the inventory stacks
        }

        InventoryItem stack = inventory.Items[index];
        string name = ItemName(stack.ItemId); // for the toast — the success path always resolves (Sell throws otherwise)

        if (Commit(() => ShopOps.Sell(inventory, _shop.Id, stack.ItemId, 1)))
        {
            _toasts.Add(Loc.Format("Shop_ToastSold", name));
        }
    }

    /// <summary>
    /// The Craft op — <see cref="BlacksmithOps.Craft"/> with the selected
    /// "craft" recipe (D5). A missing input stack or an unaffordable cost
    /// throws InvalidOperationException → the Commit toasts the domain's
    /// message (it names the offender) and the state is unchanged.
    /// </summary>
    private void Craft(int index)
    {
        if (index < 0 || index >= _craftRecipes.Count)
        {
            return; // defensive — the rows mirror the recipe table
        }

        CraftRecipe recipe = _craftRecipes[index];
        InventoryFile inventory = _inventory;
        string output = ItemName(recipe.OutputItemId);

        if (Commit(() => BlacksmithOps.Craft(inventory, recipe.Id)))
        {
            _toasts.Add(Loc.Format("Shop_ToastCrafted", output));
        }
    }

    /// <summary>
    /// The Upgrade op — <see cref="BlacksmithOps.Upgrade"/> with the
    /// selected "upgrade" recipe (D5 — the T3+ result carries the shard
    /// cost, the §10 "rising cost"). The throw conventions match
    /// <see cref="Craft"/>.
    /// </summary>
    private void Upgrade(int index)
    {
        if (index < 0 || index >= _upgradeRecipes.Count)
        {
            return; // defensive — the rows mirror the recipe table
        }

        CraftRecipe recipe = _upgradeRecipes[index];
        InventoryFile inventory = _inventory;
        string output = ItemName(recipe.OutputItemId);

        if (Commit(() => BlacksmithOps.Upgrade(inventory, recipe.Id)))
        {
            _toasts.Add(Loc.Format("Shop_ToastUpgraded", output));
        }
    }

    /// <summary>
    /// Runs one shop transaction and commits it: assigns the NEW
    /// InventoryFile to <see cref="TownState.Inventory"/> (and the scene's
    /// cache), fires <see cref="TownGame.Autosave"/> and rebuilds the
    /// current tab's rows (the Sell tab restores the selection by id).
    ///
    /// EVERY successful transaction also autosaves — the card's rule
    /// ("every successful transaction → Autosave()"). NOTE the trigger
    /// site: §5.2's listed set includes the "shop transaction", and this
    /// per-op call is that trigger (an explicit action — the POC-2
    /// synchronous-save precedent, never per frame); T6.1's card audits the
    /// trigger set and verifies this wiring.
    ///
    /// A REJECTED op throws BEFORE any file is built (the pure ops'
    /// all-or-nothing convention), so the toast carries the domain's own
    /// message and the inventory is untouched — the caller keeps its tab.
    /// Exceptions caught (the card's list): InvalidOperationException
    /// (insufficient gold/shards, a held-qty shortfall, a missing recipe
    /// input, a wrong-kind recipe), KeyNotFoundException (an unknown shop /
    /// item / recipe id — a corrupt/hand-written inventory.json degrades the
    /// ROWS but the op still throws and toasts here, never crashes the
    /// scene) and ArgumentOutOfRangeException (the qty guard — structurally
    /// unreachable, every call passes qty 1; kept per the card's throw
    /// list).
    /// </summary>
    /// <param name="op">The pure domain op (it returns the new InventoryFile).</param>
    /// <returns>true when the op committed (the caller toasts its own success
    /// message); false on a rejection.</returns>
    private bool Commit(Func<InventoryFile> op)
    {
        try
        {
            InventoryFile next = op();

            _inventory = next;
            _host.TownState.Inventory = next;
            _host.Autosave(); // the per-transaction trigger (the doc above) — an explicit action, never per frame
            RebuildCurrentRows(restoreSellSelection: true); // a committed op's selection really was a sell selection
            return true;
        }
        catch (InvalidOperationException ex)
        {
            _toasts.Add(ex.Message);
            return false;
        }
        catch (KeyNotFoundException ex)
        {
            _toasts.Add(ex.Message);
            return false;
        }
        catch (ArgumentOutOfRangeException ex)
        {
            _toasts.Add(ex.Message);
            return false;
        }
    }

    /// <summary>
    /// The tab strip — one label per tab (StatusScene's DrawTabs shape: the
    /// active tab carries the FloorBand highlight band + Gold text, the
    /// others LightGray). NOT a MenuList (the card's allowed choice — the
    /// strip is a simple drawn row). No overflow guard: the four fixed short
    /// labels always fit the content width (StatusScene's guard exists for
    /// arbitrary party names).
    /// </summary>
    private void DrawTabs(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;
        float x = Margin;

        for (int i = 0; i < _tabs.Count; i++)
        {
            string name = TabName(_tabs[i]);
            float width = font.MeasureString(name).X;

            if (i == _tabIndex)
            {
                ctx.Batch.Draw(
                    ctx.Pixel,
                    new Rectangle((int)(x - TabPadX), _tabY, (int)width + 2 * TabPadX, _band),
                    UiKit.FloorBandColor);
            }

            Color color = i == _tabIndex ? UiKit.SelectionTextColor : UiKit.RowTextColor;
            ctx.Batch.DrawString(font, name, new Vector2(x, _tabY), color);
            x += width + TabSpacing;
        }
    }

    /// <summary>The tab's strip label.</summary>
    private static string TabName(ShopTab tab) => tab switch
    {
        ShopTab.Buy => Loc.Get("Shop_TabBuy"),
        ShopTab.Sell => Loc.Get("Shop_TabSell"),
        ShopTab.Craft => Loc.Get("Shop_TabCraft"),
        ShopTab.Upgrade => Loc.Get("Shop_TabUpgrade"),
        _ => "",
    };

    /// <summary>One centered text line at <paramref name="y"/> (the
    /// GuildScene title-beat shape).</summary>
    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}