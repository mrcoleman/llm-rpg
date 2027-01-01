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

// One scene for both town shops (blacksmith / apothecary), parameterized
// by shop id: live HeaderBar, tab strip (Buy/Sell, plus Craft/Upgrade on
// the blacksmith), and one MenuList. A successful transaction replaces
// TownState.Inventory and Autosaves; a rejected op toasts and leaves it
// untouched. Buy prices rare items (Value ≥ 40) in shards, the rest in
// gold; Sell takes any owned item at floor(Value / 2). Rows use ASCII
// "=>" — the arrow glyph is not in the Dialogue font. The Sell tab
// restores selection by item id (a sold-out row disappears), handlers
// gate on _frameTab, and frame 1 is dropped (_acceptActivations).
// The ctor reads no files and guards Meta/Inventory loudly.

/// <summary>
/// The town shops (blacksmith and apothecary), parameterized by shop id.
/// Successful transactions replace the inventory and Autosave; rejected
/// ops toast and leave it untouched. Esc pops back to town.
/// </summary>
/// <remarks>
/// The ctor guards Meta/Inventory explicitly — a null is a host bug, not
/// player input. An unknown shop id surfaces ShopCatalog.ById's own
/// KeyNotFoundException.
/// </remarks>
public sealed class ShopScene : ITownScene
{

    private const int Margin = 16;
    private const int HeaderHeight = 36; // the header band (TownScene's precedent)
    private const int HeaderGap = 8;     // gap: header band → the title line
    private const int TitleGap = 4;      // gap: the title line → the tab strip
    private const int TabGap = 8;        // gap: the tab strip → the list
    private const int TabSpacing = 24;   // gap between tab labels (StatusScene's)
    private const int TabPadX = 6;       // the selection band's side padding (StatusScene's)
    private const int ToastRows = 2;     // the toast band's row budget (TownScene's precedent)
    private const int ToastGap = 8;      // gap: the toast band ↔ the hint line / the list's bottom

    // Fallback line height when the host font failed to load.
    private const int EstimatedLineHeight = 22;

    // Hint lines name keys by word: arrows are not in the Dialogue font.
    private static string NothingToSellText => Loc.Get("Shop_NothingToSell");
    private static string BuySellHintText => Loc.Get("Shop_Hint_BuySell");
    private static string BlacksmithHintText => Loc.Get("Shop_Hint_Blacksmith");

    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>Buy/Sell, plus Craft/Upgrade for the blacksmith.</summary>
    private enum ShopTab
    {
        Buy,
        Sell,
        Craft,
        Upgrade,
    }

    private readonly TownGame _host;

    // Resolved shop (name for the title, kind for the tab set).
    private readonly ShopDef _shop;

    // Guarded inventory, REPLACED on every committed transaction
    // (the pure ops return a new InventoryFile).
    private InventoryFile _inventory;

    private readonly int _band;
    private readonly int _titleY;
    private readonly int _tabY;

    // ONE MenuList serves every tab; the HeaderBar refreshes every
    // frame from the live TownState.
    private readonly HeaderBar _header;
    private readonly MenuList _list;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    private readonly IReadOnlyList<ShopTab> _tabs;
    private int _tabIndex;

    // Tab at the frame's start: handlers gate on this so exactly one
    // tab transition happens per frame.
    private ShopTab _frameTab;

    // Row backings: Buy stock, plus the Kind-filtered craft/upgrade
    // recipe lists (blacksmith tabs only).
    private readonly IReadOnlyList<ItemDef> _stock;
    private readonly IReadOnlyList<CraftRecipe> _craftRecipes;
    private readonly IReadOnlyList<CraftRecipe> _upgradeRecipes;

    // Born-mid-flow gate: drop frame 1's activations — the town Enter
    // is likely still held.
    private bool _acceptActivations;

    // Edge bookkeeping for Left/Right/Esc (the list owns Up/Down/Enter).
    private KeyboardState _previousKeyboard = new();

    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>Always false — Esc pops to town; the scene never exits.</summary>
    public bool ExitRequested => false;

    private ShopTab Tab => _tabs[_tabIndex];

    /// <param name="host">
    /// The town host. REQUIREMENT: TownState is fully loaded. The ctor guards
    /// Meta and Inventory explicitly: a null fails loudly with a named-field
    /// <see cref="InvalidOperationException"/> (a host bug, not player input).
    /// </param>
    /// <param name="shopId">The shop id ("blacksmith" / "apothecary"); unknown ids surface ShopCatalog.ById's KeyNotFoundException.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> or <paramref name="shopId"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Meta or Inventory is null.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="shopId"/> is unknown.</exception>
    public ShopScene(TownGame host, string shopId)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(shopId);

        _host = host;

        // Explicit null guards: a null here fails loudly with a named-field
        // message instead of a NullReferenceException from the row build.
        CampaignMeta meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes ShopScene (a host bug, not player input).");
        _inventory = host.TownState.Inventory
            ?? throw new InvalidOperationException(
                "TownState.Inventory is null — the host must load a campaign before town pushes ShopScene (a host bug, not player input).");

        _shop = ShopCatalog.ById(shopId);

        // Blacksmith gets Craft/Upgrade; other kinds get Buy/Sell only.
        bool isBlacksmith = _shop.Kind == "blacksmith";
        _tabs = isBlacksmith
            ? [ShopTab.Buy, ShopTab.Sell, ShopTab.Craft, ShopTab.Upgrade]
            : [ShopTab.Buy, ShopTab.Sell];

        _stock = ShopCatalog.Stock(shopId);

        // Recipe backings: the Kind-filtered table, built unconditionally.
        _craftRecipes = BlacksmithOps.Recipes.Where(r => r.Kind is "craft").ToList();
        _upgradeRecipes = BlacksmithOps.Recipes.Where(r => r.Kind is "upgrade").ToList();

        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        _titleY = Margin + HeaderHeight + HeaderGap;
        _tabY = _titleY + _band + TitleGap;
        int listY = _tabY + _band + TabGap;

        // Toast band stacks upward from above the hint line; its row budget
        // caps the stack so it cannot reach the list's last rows.
        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        // List spans the full content width; the viewport cap is raised to
        // the bounds' row capacity so the whole apothecary stock fits.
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

    /// <summary>Creates the 1×1 white texture the widgets tint from.</summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        _cardArt = HeroCardArt.Load(_host.Assets);
        _backdrop = TownChrome.LoadLocation(_host.Assets, _shop.Id == "blacksmith" ? "blacksmith" : "apothecary");
    }

    /// <summary>
    /// One frame: refresh the header from live state, feed the list, then
    /// handle Left/Right (tabs) and Esc (pop). No file IO except the
    /// per-transaction Autosave.
    /// </summary>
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
            _host.PopScene(); // Esc → town (the scene never exits the game)
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>One frame: header, title, tabs, list, hint, toasts. No file IO.</summary>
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
        // HeaderBar draws its fill only; border it here so its text is not bare.
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, _header.Bounds, UiKit.BorderThickness, UiKit.BorderColor);

        // Centered shop name; no flavor line — the shops are deterministic UI.
        DrawTitlePanel(ctx);
        DrawCentered(ctx, _shop.Name, _titleY, UiKit.PrimaryTextColor);

        DrawTabs(ctx);
        // The list rows are drawn inside the card-bordered panel below.
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _list.Bounds);
        _list.Draw(ctx);
        // HintStrip / ToastStack draw text only; back each with a bordered
        // panel before drawing the text (the toast panel only when there is
        // a toast to show).
        DrawHintPanel(ctx);
        _hint.Draw(ctx);
        if (_toasts.Count > 0)
        {
            TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _toasts.Bounds, inflate: 0);
        }

        _toasts.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// Refreshes the HeaderBar from live TownState every frame, so it can
    /// never drift after a transaction without wiring every op path.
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
    /// Moves the tab (wrapping), swaps the rows, resets the selection to row 0.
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
    /// Rebuilds the current tab's rows (ctor, tab switch, committed op).
    /// <paramref name="restoreSellSelection"/> restores the Sell selection
    /// by item id on a committed op; on tab entry MoveTab owns the selection.
    /// </summary>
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

    /// <summary>Buy rows: stock in catalog order, "{name} ({tier}) - {price}".</summary>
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
    /// Sell rows: every owned stack, or the dim "nothing to sell" line.
    /// When restoring (a committed op, not a tab entry), the selection is
    /// restored BY ITEM ID: selling a stack's last unit removes its row,
    /// so index revalidation would select a different item.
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

    /// <summary>Selected Sell row's item id, or null when not applicable.</summary>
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
    /// One Buy row: rare items (Value ≥ 40) cost shards, the rest gold.
    /// </summary>
    private static string BuyRowText(ItemDef item)
    {
        string price = ShopCatalog.IsRare(item)
            ? Loc.Format("Shop_PriceShards", ShopCatalog.BuyPriceShards(item))
            : Loc.Format("Shop_PriceGold", ShopCatalog.BuyPriceGold(item));
        return Loc.Format("Shop_BuyRow", item.Name, item.Tier, price);
    }

    /// <summary>
    /// One Sell row at floor(Value / 2). An unknown catalog id degrades to
    /// the raw id + an em-dash price; the op itself still throws and toasts.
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
    /// One Craft/Upgrade row: "{name} — {inputs} => {output} ({costs})".
    /// ASCII "=>" stands in for the arrow glyph the font does not carry.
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
    /// Catalog display name; an unknown id falls back to the raw id.
    /// </summary>
    private static string ItemName(string itemId) => TryResolveItem(itemId)?.Name ?? itemId;

    /// <summary>Catalog lookup, or null when the catalog rejects the id.</summary>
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
    /// Enter on the list, gated by frame tab and the born-mid-flow gate.
    /// The index maps 1:1 onto the current tab's backing.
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
    /// Buy qty 1. Insufficient funds throws before any file is built, so
    /// Commit toasts and the state is unchanged.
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
    /// Sell qty 1 of the selected stack (any owned item). Domain throws
    /// toast through Commit and leave the state unchanged.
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
    /// Craft the selected "craft" recipe. Missing input or unaffordable
    /// cost throws, toasts, and leaves the state unchanged.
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

    /// <summary>Upgrade the selected "upgrade" recipe (same throw conventions as Craft).</summary>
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
    /// Runs one shop transaction: replaces the inventory, Autosaves, and
    /// rebuilds the rows (Sell restores selection by id). Rejected ops
    /// throw before any file is built, so the toast carries the domain's
    /// message and the inventory is untouched. Catches
    /// InvalidOperationException, KeyNotFoundException and
    /// ArgumentOutOfRangeException (qty guard, structurally unreachable).
    /// </summary>
    /// <param name="op">The pure domain op returning the new InventoryFile.</param>
    /// <returns>true when the op committed.</returns>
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

    // One bordered panel behind the centered shop name (text position
    // unchanged: Padding horizontal inset, 2 px vertical padding, width
    // fitted to the measured text and capped at the screen margins).
    private void DrawTitlePanel(UiRenderContext ctx)
    {
        if (_shop.Name.Length == 0)
        {
            return;
        }

        int maxWidth = VirtualScreen.Width - 2 * Margin;
        int width = (int)Math.Ceiling(ctx.Font.MeasureString(_shop.Name).X) + 2 * UiKit.Padding;
        if (width > maxWidth)
        {
            width = maxWidth;
        }

        int height = (int)Math.Ceiling((double)ctx.Font.LineSpacing) + 4;
        int x = width >= maxWidth ? Margin : (VirtualScreen.Width - width) / 2;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt, new Rectangle(x, _titleY - 2, width, height), inflate: 0);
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
        if (width > _hint.Bounds.Width + UiKit.Padding)
        {
            width = _hint.Bounds.Width + UiKit.Padding;
        }

        int y = _hint.Bounds.Bottom - (int)Math.Ceiling((double)ctx.Font.LineSpacing) - 2;
        int height = (int)Math.Ceiling((double)ctx.Font.LineSpacing) + 4;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(_hint.Bounds.X - UiKit.Padding, y, width, height), inflate: 0);
    }

    /// <summary>
    /// Tab strip: one label per tab, active tab highlighted. No overflow
    /// guard — the four fixed short labels always fit.
    /// </summary>
    private void DrawTabs(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;
        float x = Margin;

        for (int i = 0; i < _tabs.Count; i++)
        {
            string name = TabName(_tabs[i]);
            float width = font.MeasureString(name).X;

            // Every tab label gets a bordered box (the active tab keeps the
            // floor-band fill + gold text); the box extends 2 px above/below
            // _tabY so the border clears the text, which stays at _tabY.
            bool active = i == _tabIndex;
            UiKit.DrawBox(
                ctx.Batch, ctx.Pixel,
                new Rectangle((int)(x - TabPadX), _tabY - 2, (int)width + 2 * TabPadX, _band + 4),
                active ? UiKit.FloorBandColor : UiKit.CeilingBandColor, UiKit.BorderColor);

            Color color = active ? UiKit.SelectionTextColor : UiKit.RowTextColor;
            ctx.Batch.DrawString(font, name, new Vector2(x, _tabY), color);
            x += width + TabSpacing;
        }
    }

    private static string TabName(ShopTab tab) => tab switch
    {
        ShopTab.Buy => Loc.Get("Shop_TabBuy"),
        ShopTab.Sell => Loc.Get("Shop_TabSell"),
        ShopTab.Craft => Loc.Get("Shop_TabCraft"),
        ShopTab.Upgrade => Loc.Get("Shop_TabUpgrade"),
        _ => "",
    };

    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}
