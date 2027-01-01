using LlmRpg.Core.Themes;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// Town hub: header, identity line, 8-entry location menu, party cards.
// Enter routes through OnLocationActivated (one switch; enum order
// mirrors the menu rows 1:1). Every push goes through PushTownScene,
// which raises _resumeResync so a held pop key cannot phantom-fire a
// town Esc (autosave + exit). First frame drops menu activations for
// the same reason (the pushing Enter may still be held). Esc autosaves
// and exits. The ctor guards Meta/Party/Inventory loudly — a null is
// a host bug, not player input.

/// <summary>
/// Town hub: header, identity line, 8-entry location menu, party cards.
/// Y pushes status, X pushes equip, Esc autosaves and exits.
/// </summary>
public sealed class TownScene : ITownScene
{
    // Layout anchors (1024x576 virtual canvas).
    private const int Margin = 16;
    private const int HeaderHeight = 32;
    private const int HeaderIdentityGap = 2;
    private const int IdentityMenuGap = 2;
    private const int MenuWidth = 320;
    private const int ToastRows = 2;
    private const int ToastGap = 4;
    private const int HintY = 556;
    private const int PartyLabelHeight = 20;

    // Identity line: campaign name + pack flavor, centered under the header.
    private static string TownFlavor => Loc.Format("Town_Flavor", ThemePackRegistry.Current.Town.Name, ThemePackRegistry.Current.Town.Tagline);
    private const int IdentityStripAlpha = 168;

    // Fallback only when the host font failed to load (Draw then clears).
    private const int EstimatedLineHeight = 22;

    // Footer hint: keys by word (arrows are not in the Dialogue font).
    private static string HintText => Loc.Get("Town_Hint");

    // Status button chip in the party band; Y stays the activation key.
    private static string StatusButtonLabel => Loc.Get("Town_StatusButtonLabel");

    // Background every scene clears with.
    private static readonly Color BackgroundColor = new(24, 22, 20);

    // Routing enum: order mirrors the menu rows 1:1, so the Activated
    // index casts directly to it.
    private enum TownLocation
    {
        GuildHall,
        BlacksmithsForge,
        ApothecaryShop,
        SunlitInn,
        HolyCathedral,
        Castle,
        LabyrinthEntrance,
        BarTavern,
    }

    private readonly TownGame _host;

    // Menu owns Up/Down/Enter; this scene owns X/Y/Esc edges.
    private readonly HeaderBar _header;
    private readonly MenuList _locations;
    private readonly ToastStack _toasts;

    // Born-mid-flow gate: first fed frame drops activations (held Enter).
    private bool _acceptActivations;

    // Raised on every push: the pop resumes town with the pop key
    // still held against stale bookkeeping, so without a resync it
    // would phantom-fire a town Esc (autosave + exit).
    private bool _resumeResync;

    // Font band height (LineSpacing+2; fallback if font failed).
    private readonly int _band;

    // Party-card portraits, preloaded in LoadContent (static per-path cache).
    private static readonly Dictionary<string, Texture2D?> _characterArtCache = [];

    // Edge bookkeeping for X/Y/Esc (held key fires once).
    private KeyboardState _previousKeyboard = new();

    // Single 1x1 white texture for widget fills/borders.
    private Texture2D _whiteTexture = null!;

    // Town backdrop (null -> cleared background) and pack-variant id
    // (null for non-v1/corrupt ids -> fixed backdrop).
    private Texture2D? _townBackdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;
    private readonly string _campaignName;
    private readonly string? _packVariantId;

    /// <summary>Set on the Escape edge, after autosaving.</summary>
    public bool ExitRequested { get; private set; }

    /// <param name="host">Host with a fully loaded TownState.</param>
    /// <param name="initialToast">One-shot initial toast, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// TownState is not fully loaded (null Meta/Party/Inventory).
    /// </exception>
    public TownScene(TownGame host, string? initialToast = null)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // Fail loudly on a null record (host bug) rather than invent
        // default meta/party/inventory data.
        if (host.TownState.Meta is not CampaignMeta meta
            || host.TownState.Party is not PartyFile party
            || host.TownState.Inventory is not InventoryFile inventory)
        {
            throw new InvalidOperationException(
                "TownState is not fully loaded (Meta/Party/Inventory null) — the host must fill all five TownState fields before pushing TownScene (the title's create/load is all-or-nothing).");
        }

        // Identity line's campaign name.
        _campaignName = meta.Name;

        // Pack-variant id for the backdrop chain.
        _packVariantId = ResolvePackVariantId(meta.CastleVariant);

        // Font band height (fallback if font failed).
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        int band = (int)Math.Ceiling(lineHeight);
        _band = band;

        // Layout: header -> identity -> menu -> toast -> party cards.
        int identityY = Margin + HeaderHeight + HeaderIdentityGap;
        int menuY = identityY + band + IdentityMenuGap;

        // Toast band stacks upward, capped by ToastRows.
        int toastBottom = PartyCardPainter.PartyLabelY - 2;
        int toastTop = toastBottom - ToastRows * band;

        // Menu shows all eight rows when possible; scroll carries overflow.
        int menuHeight = Math.Max(band, Math.Min(band * 8, toastTop - ToastGap - menuY));

        _header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            meta.Day, meta.Time, inventory.Gold, inventory.AmberShards);

        // Menu order is fixed; castle row shows the variant display name.
        TownDef town = ThemePackRegistry.Current.Town;
        MenuRow[] rows =
        [
            new MenuRow(town.Location("guild").Label),
            new MenuRow(town.Location("blacksmith").Label),
            new MenuRow(town.Location("apothecary").Label),
            new MenuRow(town.Location("inn").Label),
            new MenuRow(town.Location("cathedral").Label),
            new MenuRow(Loc.Format("Town_CastleRow", town.Location("castle").Label, ResolveCastleLabel(meta.CastleVariant))),
            new MenuRow(town.Location("labyrinth").Label),
            new MenuRow(town.Location("tavern").Label),
        ];

        _locations = new MenuList(
            new Rectangle(Margin, menuY, MenuWidth, menuHeight), rows);
        _locations.Activated += OnLocationActivated;

        _toasts = new ToastStack(
            new Rectangle(Margin, toastTop, VirtualScreen.Width - 2 * Margin, ToastRows * band),
            ToastRows);

        if (!string.IsNullOrWhiteSpace(initialToast))
        {
            _toasts.Add(initialToast);
        }
    }

    /// <summary>Creates the white texture, loads backdrop and portraits.</summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        // Backdrop chain: pack variant -> fixed town -> cleared background.
        _townBackdrop = _packVariantId is not null
            ? _host.Assets.LoadTexture($"castles/{_packVariantId}/town_backdrop.png")
            : null;
        _townBackdrop ??= _host.Assets.LoadTexture("town/town_backdrop.png");

        // Preload all 16 race x base-class portraits once.
        foreach (string stem in PortraitCatalog.CharacterPortraitKeys)
        {
            string path = $"portraits/characters/{stem}.png";
            string cacheKey = $"{_host.Assets.Root}|{path}";
            if (!_characterArtCache.ContainsKey(cacheKey))
            {
                _characterArtCache[cacheKey] = _host.Assets.LoadTexture(path);
            }
        }

        // Preload character-chosen portrait paths.
        PartyFile? party = _host.TownState.Party;
        if (party is not null)
        {
            foreach (Character member in party.Active.Concat(party.Reserves))
            {
                try
                {
                    string path = PortraitCatalog.CharacterPortraitKey(member);
                    string cacheKey = $"{_host.Assets.Root}|{path}";
                    if (!_characterArtCache.ContainsKey(cacheKey))
                    {
                        _characterArtCache[cacheKey] = _host.Assets.LoadTexture(path);
                    }
                }
                catch (ArgumentException)
                {
                    // Corrupt race/id — fall back to a placeholder.
                }
                catch (KeyNotFoundException)
                {
                    // Corrupt class id — fall back to a placeholder.
                }
            }
        }

        // Layered hero-card art (class backdrops + border image).
        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>One frame: menu, X/Y/Esc edges, Esc autosaves and exits.</summary>
    /// <param name="keyboard">Frame's keyboard state.</param>
    public void Update(KeyboardState keyboard)
    {
        RefreshTownState();

        if (_resumeResync)
        {
            // Resync before edge detection: held pop Esc would phantom-fire.
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        _locations.Update(keyboard);
        _acceptActivations = true;

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.X))
        {
            PushTownScene(new EquipScene(_host));
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Y))
        {
            PushTownScene(new StatusScene(_host));
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            // Esc autosaves + exits (host guard makes a second save idempotent).
            _host.Autosave();
            ExitRequested = true;
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>Pushes a scene and raises the resume-resync flag.</summary>
    /// <param name="scene">Scene to push.</param>
    private void PushTownScene(ITownScene scene)
    {
        _host.PushScene(scene);
        _resumeResync = true;
    }

    /// <summary>Refreshes the header from live TownState (party cards read it in Draw).</summary>
    private void RefreshTownState()
    {
        TownState state = _host.TownState;
        CampaignMeta meta = state.Meta!;
        InventoryFile inventory = state.Inventory!;

        _header.Day = meta.Day;
        _header.Time = meta.Time;
        _header.Gold = inventory.Gold;
        _header.AmberShards = inventory.AmberShards;
    }

    /// <summary>One frame: backdrop, header, identity, menu, party cards.</summary>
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

        // Backdrop behind everything (stretched to the window).
        if (_townBackdrop is not null)
        {
            ctx.Batch.Draw(_townBackdrop, new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height), Color.White);
        }

        _header.Draw(ctx);
        // HeaderBar draws its fill only; border it here so its text is not bare.
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, _header.Bounds, UiKit.BorderThickness, UiKit.BorderColor);

        // Identity line, centered under the header, on a bordered strip
        // (the existing fill rect keeps its size/alpha; the border is
        // drawn inside it, with UiKit.Padding clearing the text).
        string identity = Loc.Format("Town_Identity", _campaignName, TownFlavor);
        float identityWidth = font.MeasureString(identity).X;
        int identityY = Margin + HeaderHeight + HeaderIdentityGap;
        Rectangle identityStrip = new(
            (int)((VirtualScreen.Width - identityWidth) / 2f) - UiKit.Padding, identityY,
            (int)identityWidth + 2 * UiKit.Padding, _band);
        ctx.Batch.Draw(ctx.Pixel, identityStrip, new Color(0, 0, 0, IdentityStripAlpha));
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, identityStrip, UiKit.BorderThickness, UiKit.BorderColor);
        ctx.Batch.DrawString(
            font, identity, new Vector2((VirtualScreen.Width - identityWidth) / 2f, identityY),
            UiKit.PrimaryTextColor);

        // The menu rows are drawn inside the card-bordered panel below.
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _locations.Bounds, inflate: 2, corner: 20);
        _locations.Draw(ctx);
        if (_toasts.Count > 0)
        {
            // ToastStack draws text only; back it with a bordered panel.
            TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _toasts.Bounds, inflate: 0);
        }

        _toasts.Draw(ctx);

        // Bottom party hero cards.
        DrawPartyCards(ctx);
        DrawStatusButton(ctx);
        DrawHintPanel(ctx);
        GothicUi.DrawKeyHint(batch, font, HintText, new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height), HintY, 0.68f);
        batch.End();
    }

    /// <summary>Bottom party hero cards from the live active roster.</summary>
    private void DrawPartyCards(UiRenderContext ctx)
    {
        IReadOnlyList<Character> active = _host.TownState.Party!.Active;
        List<PartyCardPainter.CardData> cards = new(active.Count);
        for (int i = 0; i < active.Count; i++)
        {
            Character member = active[i];
            (int maxHp, int maxTp) = TryDerivePools(member);
            string className = ResolveClassDisplayName(member.ClassId);
            cards.Add(new PartyCardPainter.CardData(
                Name: member.Name,
                ClassName: className,
                ClassId: member.ClassId,
                Hp: member.Hp,
                MaxHp: maxHp,
                Tp: member.Tp,
                MaxTp: maxTp,
                Art: ResolveMemberPortrait(member),
                PlaceholderColor: PartyCardPainter.PlaceholderPalette[i % PartyCardPainter.PlaceholderPalette.Length],
                TrailRatio: -1f,
                Alive: member.Hp > 0,
                ActiveTurn: false,
                Targeted: false,
                Hit: false));
        }

        PartyCardPainter.DrawRow(ctx.Batch, ctx.Font, ctx.Pixel, cards, _cardArt);
    }

    private static (int MaxHp, int MaxTp) TryDerivePools(Character member)
    {
        try
        {
            DerivedStats derived = Progression.Derive(member);
            return (derived.MaxHp, derived.MaxTp);
        }
        catch (KeyNotFoundException)
        {
            return (0, 0);
        }
    }

    private static string ResolveClassDisplayName(string classId)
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

    private Texture2D? ResolveMemberPortrait(Character member)
    {
        string path;
        try
        {
            path = PortraitCatalog.CharacterPortraitKey(member);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (KeyNotFoundException)
        {
            return null;
        }

        return _characterArtCache.GetValueOrDefault($"{_host.Assets.Root}|{path}");
    }

    /// <summary>Status button chip above the hero cards (draw-only; Y activates).</summary>
    private void DrawStatusButton(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;
        const float scale = 0.64f;
        int textWidth = (int)Math.Ceiling(font.MeasureString(StatusButtonLabel).X * scale);
        int width = textWidth + 2 * UiKit.Padding;
        int height = PartyLabelHeight;
        Rectangle button = new(
            VirtualScreen.Width - Margin - width,
            PartyCardPainter.PartyLabelY - 6,
            width,
            height);

        UiKit.DrawBox(ctx.Batch, ctx.Pixel, button, UiKit.FloorBandColor, UiKit.BorderColor);
        float textY = button.Y + (button.Height - font.LineSpacing * scale) / 2f;
        ctx.Batch.DrawString(
            font, StatusButtonLabel, new Vector2(button.X + UiKit.Padding, textY),
            UiKit.SelectionTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    /// <summary>
    /// Bordered panel behind the footer key-hint line. DrawKeyHint draws
    /// shadowed text only (centered at <see cref="HintY"/> at 0.68 scale);
    /// this panel is fitted to that measured text with padding, preserving
    /// the hint's position. Drawn before the hint so the text sits on top.
    /// </summary>
    private void DrawHintPanel(UiRenderContext ctx)
    {
        string text = HintText;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        const float scale = 0.68f;
        const int padX = 10;
        const int padY = 2;
        float textWidth = ctx.Font.MeasureString(text).X * scale;
        int panelWidth = (int)Math.Ceiling(textWidth) + 2 * padX;
        int panelHeight = (int)Math.Ceiling(ctx.Font.LineSpacing * scale) + 2 * padY;
        int panelX;
        if (panelWidth > VirtualScreen.Width)
        {
            panelWidth = VirtualScreen.Width;
            panelX = 0;
        }
        else
        {
            panelX = (int)Math.Floor((VirtualScreen.Width - textWidth) / 2f) - padX;
            panelX = Math.Max(0, Math.Min(panelX, VirtualScreen.Width - panelWidth));
        }

        UiKit.DrawBox(
            ctx.Batch, ctx.Pixel,
            new Rectangle(panelX, HintY - padY, panelWidth, panelHeight),
            UiKit.CeilingBandColor, UiKit.BorderColor);
    }

    /// <summary>
    /// Enter routing — the only place it lives. First frame's activation
    /// is dropped (the pushing Enter may still be held).
    /// </summary>
    private void OnLocationActivated(int index)
    {
        if (!_acceptActivations)
        {
            return;
        }

        // Index casts safely: the enum mirrors the fixed row order 1:1.
        switch ((TownLocation)index)
        {
            case TownLocation.GuildHall: // roster/hire + party management + class change
                PushTownScene(new GuildScene(_host));
                break;

            case TownLocation.BlacksmithsForge: // buy/sell, craft, upgrade
                PushTownScene(new ShopScene(_host, "blacksmith"));
                break;

            case TownLocation.ApothecaryShop: // potions, consumables, rare stock
                PushTownScene(new ShopScene(_host, "apothecary"));
                break;

            case TownLocation.SunlitInn: // rest, eat
                PushTownScene(new InnScene(_host));
                break;

            case TownLocation.HolyCathedral: // revive, curses, blessings
                PushTownScene(new CathedralScene(_host));
                break;

            case TownLocation.Castle: // audience hall + the variant's role-slot NPCs
                PushTownScene(new CastleScene(_host));
                break;

            case TownLocation.LabyrinthEntrance:
                PushTownScene(new LabyrinthScene(_host));
                break;

            case TownLocation.BarTavern: // drink, rumor, request board
                PushTownScene(new TavernScene(_host));
                break;
        }
    }

    /// <summary>Castle display name; bogus variant id falls back to the raw id.</summary>
    private static string ResolveCastleLabel(string castleVariantId)
    {
        try
        {
            return CastleCatalog.ById(castleVariantId).DisplayName;
        }
        catch (ArgumentException)
        {
            return castleVariantId;
        }
    }

    /// <summary>
    /// Pack-variant id for v1-four variants, else null (fixed backdrop).
    /// </summary>
    private static string? ResolvePackVariantId(string castleVariantId)
    {
        try
        {
            CastleVariant variant = CastleCatalog.ById(castleVariantId);
            return PortraitCatalog.V1CastleVariants.Contains(variant.Id, StringComparer.Ordinal)
                ? variant.Id
                : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
