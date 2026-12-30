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

// M2 T4.1 — the town hub (spec §7 / Appendix A.4, §16 / A.6): the scene the
// title pushes after a create/load (T3.3's push site — it replaces the T3.1
// town placeholder). HeaderBar (day/time from TownState.Meta; gold/shards
// from the inventory) + PartyBar (the active members' HP/TP) + the 8-entry
// location menu in §7 order — Guild Hall / Blacksmith's Forge / Apothecary
// & Shop / Sunlit Inn / Holy Cathedral / Castle — {variant display name} /
// Labyrinth Entrance / Bar & Tavern (the castle label shows the variant's
// DisplayName, §7 "menu label shows the variant name"; GUARDED against a
// corrupt castle_variant). The HintStrip footer spells the keys; Y pushes
// the status screen (T4.2's StatusScene);
// Enter routes through THE ROUTING SEAM (OnLocationActivated — ONE switch,
// the card's sanctioned seam): the Labyrinth Entrance pushes T4.3's
// LabyrinthScene (the travelable list, D9), the Guild Hall pushes T5.1's
// GuildScene, the Forge + Apothecary push T5.2's ShopScene (ONE scene,
// parameterized by the shop id), the Sunlit Inn + Holy Cathedral push
// T5.3's InnScene / CathedralScene, and the Castle + Bar & Tavern push
// T5.4's CastleScene / TavernScene — ALL EIGHT §7 locations now push a
// real scene (no arrival-milestone toast cases remain). Every push from
// town goes through PushTownScene (the resume-resync flag — the T4.2
// lesson, extended to T4.3). Esc → Autosave() + exit (the card: T6.1
// finalizes the trigger set — this call site STAYS; T6.1 also added the
// host-level ExitRequested → Autosave guard as a safety net, so the
// exit-path save is idempotent — see TownGame.Update).
//
// INPUT CONTRACT (T3.2's widgets, TitleScene's philosophy): the MenuList
// owns Up/Down/Enter (its own per-instance edge bookkeeping + the
// Activated event); the Y/Esc edges are the scene's (UiKit.JustPressed — a
// held key fires once, the DungeonWalkScene pattern). BORN-MID-FLOW GATE:
// the Enter that pushed this scene is likely STILL HELD on the first fed
// frame (the title's handler pushes mid-frame), and MenuList has no
// born-mid-flow seeding (TextInput does) — that same held Enter would read
// as a fresh activation edge and phantom-activate row 0, so the first
// frame's activation is dropped (OnLocationActivated).
//
// THREADING CONTRACT (Game1 / reuse map §4): the ctor reads no files —
// TownState is already loaded (the title's create/load filled all five
// fields; the ctor guards the three records it reads EXPLICITLY — a null
// is a host bug that fails loudly, not player input). Update/Draw touch
// render-thread state only — the ONE file-IO call is the Esc-edge
// Autosave() (the card-sanctioned trigger call site; a small synchronous
// save on an explicit action — POC 2's precedent — never per frame).
//
// LAYOUT (VirtualScreen 1024×576, Margin 16): the town backdrop
// (M7 T4.5 + T4.8 — the D8 swap chain: the variant's pack backdrop → the
// fixed town backdrop → cleared background, stretched behind everything
// when present) → header band → the town identity line (M7 T4.5 — the
// campaign name + §7's flavor on ONE centered row, the semi-transparent
// strip under it) → the left-aligned menu column (ALL EIGHT rows when the
// window allows; MenuList's selection-follow scroll carries any overflow
// per §7) → the toast band (stacks upward above the party cards) → the
// bottom Guild Party hero cards (PartyCardPainter: portraits, name/class,
// HP/TP gradient meters — positioned exactly like the combat/navigation
// screen bottom row) + the Character Status [Y] chip in the party label
// row → the bottom key-hint line. The 8 location arts
// (town/locations/*.png) are manifest-covered (T1.4's validation) and
// loader-servable, but NOT drawn in v1 — the per-location scenes have no
// art seam (a post-v1 enhancement).

/// <summary>
/// M2 T4.1 — the town hub (spec §7, Appendix A.4 / §16, A.6): the scene
/// the title pushes after a create/load. The town backdrop (M7 T4.5 +
/// T4.8 — the D8 swap chain: the campaign variant's pack backdrop
/// (castles/{variant}/town_backdrop.png, v1 four only) → the fixed
/// town/town_backdrop.png → the cleared background is the placeholder
/// path) + HeaderBar (day/time from
/// TownState.Meta; gold/shards from the inventory) + bottom Guild Party
/// hero cards (the active members' portraits, class, HP/TP meters) + the
/// town identity line (M7 T4.5 — the restored M2
/// dressing: campaign name + §7's flavor) + the 8-entry location menu in §7
/// order (the castle row
/// shows the variant's display name, guarded against a corrupt
/// castle_variant) + the HintStrip footer + the ToastStack band. Y pushes
/// the status screen (T4.2's StatusScene); Enter routes through the ONE
/// routing seam (OnLocationActivated) — every one of the eight locations
/// pushes a real scene (T5.1–T5.4 swapped the last arrival-milestone
/// toasts). Esc autosaves and exits (the T6.1 trigger call site lands
/// here).
/// </summary>
/// <remarks>
/// <para>
/// The scene requires a fully loaded TownState (the title's all-or-nothing
/// create/load fills all five fields before the push); the ctor guards the
/// three records it reads EXPLICITLY — a null fails loudly with a
/// named-field message instead of a bare NullReferenceException from the
/// layout math (a null is a host bug, not player input — the degrade-
/// gracefully style TitleScene uses exists for corrupt player-editable
/// saves; fabricating default state here would invent data and hide the
/// bug). The castle label falls back to the raw castle_variant id when the
/// catalog rejects it (a corrupt/hand-written campaign.json could carry a
/// bogus id; the starter campaigns always use a valid variant).
/// </para>
/// </remarks>
public sealed class TownScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — Margin = Game1's text margin convention (the card).
    private const int Margin = 16;
    private const int HeaderHeight = 32; // the header band (one centered text line + padding)
    private const int HeaderIdentityGap = 2; // gap: header band → identity line
    private const int IdentityMenuGap = 2;   // gap: identity line → the menu
    private const int MenuWidth = 320;   // half-width left-aligned menu column
    private const int ToastRows = 2;     // the toast band's row budget (maxMessages — see below)
    private const int ToastGap = 4;      // gap: toast band ↔ the menu bottom
    private const int HintY = 556;       // centered key-hint line below the party cards
    private const int PartyLabelHeight = 20; // party-label row (Guild Party + status chip)

    // M7 T4.5 — the town identity line (the RESTORED M2 dressing — the file
    // header's LAYOUT paragraph): §7's flavor (the tunable name) on ONE
    // centered line between the party band and the menu, prefixed with the
    // campaign name. The em-dash IS inside the Dialogue font's regions
    // (StatusScene's header line ships it). The line consumes ONE band of
    // the menu budget — at the shipped font's metrics (band 30) the starter
    // roster keeps all eight rows exactly (240 px); a taller roster scrolls
    // the menu (§7's documented behavior). The semi-transparent strip
    // behind the line (the DialogScene nameplate convention) keeps it
    // legible over the backdrop's tones.
    private static string TownFlavor => Loc.Format("Town_Flavor", ThemePackRegistry.Current.Town.Name, ThemePackRegistry.Current.Town.Tagline);
    private const int IdentityStripAlpha = 168;

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18pt)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the footer hint. The hint spells the keys by the ACTUAL
    // keys (the M2 scenes are keyboard-only; the card's A/B/Y gamepad
    // letters map to Enter/Y/Esc) and names the arrows "Up/Down" (the
    // arrows ↑/↓ are NOT inside the Dialogue font's regions — TitleScene's
    // precedent; "·" is).
    private static string HintText => Loc.Get("Town_Hint");

    // M14 D14-1 — the drawn status button inside the party band (right-
    // aligned, vertically centered; the M2 language chip: FloorBand fill +
    // BorderColor frame + gold label). Activation stays the existing Y key
    // (the hint already spells "Y: status").
    private static string StatusButtonLabel => Loc.Get("Town_StatusButtonLabel");

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    // The routing table's per-entry enum (the design note's shape: "a small
    // per-entry enum + switch" — ONE place Enter routing lives). The enum's
    // ORDER MIRRORS the menu rows' §7 order 1:1 (the rows array in the ctor
    // is the single source of truth for the row order; the §7 order is
    // fixed — the card: "keep the §7 order exactly"), so
    // OnLocationActivated casts the Activated row index. T4.2/T4.3/T5.x
    // swap a case's placeholder for a real scene push — nothing else moves.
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

    // The T3.2 widgets (the card's list) — the menu owns Up/Down/Enter,
    // the scene owns the Y/Esc edges (the input contract above).
    private readonly HeaderBar _header;
    private readonly MenuList _locations;
    private readonly ToastStack _toasts;

    // The born-mid-flow activation gate (the input contract above): the
    // first fed frame drops the menu's activation (the title's Enter is
    // likely still held), frame 2+ accepts.
    private bool _acceptActivations;

    // The resume resync (the pop from a pushed scene — T4.2's StatusScene,
    // T4.3's LabyrinthScene): EVERY push from town (the PushTownScene
    // helper) raises this flag; the pop (the pushed scene's Esc) resumes
    // town on the NEXT frame with that Esc STILL HELD against town's stale
    // _previousKeyboard — a phantom Esc edge would autosave + exit the game
    // instead of returning to town (the card: "Esc → town"; the T3.3
    // placeholder bug's shape, on the town side of a pop). The resume frame
    // resyncs the bookkeeping with the live state FIRST, so the held pop key
    // reads as no edge.
    private bool _resumeResync;

    // The font band height (one LineSpacing+2 row; the degraded fallback when
    // the host font failed).
    private readonly int _band;

    // Character portraits for the bottom party cards — preloaded for all 16
    // race × base-class keys in LoadContent through the static per-path cache
    // (the StatusScene pattern). Roster changes on return from the guild are
    // therefore reflected without Update/Draw file IO; absent art degrades to
    // the tinted-initial placeholder (rule 9).
    private static readonly Dictionary<string, Texture2D?> _characterArtCache = [];

    // The scene-level edge bookkeeping for Y/Esc (the menu owns its own
    // Up/Down/Enter edges — the JustPressed pattern, a held key fires once).
    private KeyboardState _previousKeyboard = new();

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;

    // M7 T4.5 — the town backdrop (null → the cleared-background
    // placeholder path; LoadContent-only, the T4.1 loader contract) + the
    // identity line's cached campaign name (the ctor's meta guard).
    // M7 T4.8 — the pack-variant id (the D8 backdrop chain's probe key;
    // null for the non-v1 four + a corrupt id — the fixed-backdrop path).
    private Texture2D? _townBackdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;
    private readonly string _campaignName;
    private readonly string? _packVariantId;

    /// <summary>
    /// The exit request — set on the Escape edge (AFTER the autosave — the
    /// card: Esc → Autosave() + exit; T6.1 finalizes the trigger set and
    /// added the host-level ExitRequested → Autosave guard — the host's
    /// second save is idempotent). The host polls the flag before
    /// base.Update and calls Exit.
    /// </summary>
    public bool ExitRequested { get; private set; }

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (the
    /// header/party/menu inputs), <see cref="TownGame.Autosave"/> (the Esc
    /// trigger call site) and the internal Batch/Font render accessors.
    /// REQUIREMENT: the host's TownState is fully loaded — Meta/Party/
    /// Inventory non-null (the title's all-or-nothing create/load fills
    /// all five fields before the push). The ctor guards the three records
    /// it reads EXPLICITLY: a null fails loudly with a named-field
    /// <see cref="InvalidOperationException"/> (a host bug, not player
    /// input — the ThrowIfNull convention), never a bare
    /// NullReferenceException from the layout math.
    /// </param>
    /// <param name="initialToast">
    /// Optional one-shot initial toast — host/title transition note, e.g.
    /// read-only archive (D13) or forced stub (D3); added once to the toast
    /// stack so it is visible in town (the host draws only the top scene).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not fully loaded (a null Meta/Party/
    /// Inventory — unreachable via the title's push path; a host bug).
    /// </exception>
    public TownScene(TownGame host, string? initialToast = null)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // The explicit null guards (the design note's rule — "still guard
        // nulls defensively"): the title's push path fills ALL FIVE
        // TownState fields before pushing (TryLoadCampaign is
        // all-or-nothing — a partial state never reaches the host), so a
        // null here is a host bug, not player input — fail LOUDLY with a
        // message naming the missing field instead of a bare
        // NullReferenceException from the layout math. NOT TitleScene's
        // degrade-gracefully style: that style guards corrupt PLAYER-
        // editable saves (the title dims rows / toasts); fabricating
        // default meta/party/inventory here would INVENT data (a wrong
        // castle variant, a false party) and hide the host bug.
        if (host.TownState.Meta is not CampaignMeta meta
            || host.TownState.Party is not PartyFile party
            || host.TownState.Inventory is not InventoryFile inventory)
        {
            throw new InvalidOperationException(
                "TownState is not fully loaded (Meta/Party/Inventory null) — the host must fill all five TownState fields before pushing TownScene (the title's create/load is all-or-nothing).");
        }

        // M7 T4.5 — the identity line's campaign name (the meta guard above
        // pins it non-null).
        _campaignName = meta.Name;

        // M7 T4.8 — the pack-variant id (the D8 backdrop chain's probe key;
        // the ctor's meta guard pins CastleVariant non-null).
        _packVariantId = ResolvePackVariantId(meta.CastleVariant);

        // The font band height (LineSpacing+2; the degraded fallback when the
        // host font failed to load).
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        int band = (int)Math.Ceiling(lineHeight);
        _band = band;

        // Layout (1024×576): header → identity line → menu → toast band →
        // bottom party hero cards (fixed bottom row, same geometry as the
        // combat/navigation screen).
        int identityY = Margin + HeaderHeight + HeaderIdentityGap;
        int menuY = identityY + band + IdentityMenuGap;

        // The toast band stacks UPWARD from its bottom edge (ToastStack's
        // render rule — the band's top edge is decorative): the bottom edge
        // sits just above the party label row, and ToastRows caps the stack.
        int toastBottom = PartyCardPainter.PartyLabelY - 2;
        int toastTop = toastBottom - ToastRows * band;

        // The menu gets ALL EIGHT rows when the window allows; MenuList's
        // selection-follow scroll carries any overflow (§7's menu scrolls).
        int menuHeight = Math.Max(band, Math.Min(band * 8, toastTop - ToastGap - menuY));

        _header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            meta.Day, meta.Time, inventory.Gold, inventory.AmberShards);

        // The §7 menu order, verbatim (the card) — the castle row shows the
        // variant's display name (§7.1), guarded (ResolveCastleLabel).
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

    /// <summary>
    /// Creates the single 1×1 white texture every widget fill/border tints
    /// from (the TitleScene pattern — no per-frame texture creation) + loads
    /// the town backdrop through the host's AssetLoader (M7 T4.5 — the T4.1
    /// LoadContent-only contract). The host provides the shared SpriteBatch
    /// + Dialogue font.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        // M7 T4.5 + T4.8 — the town backdrop through the D8 swap chain:
        // the campaign variant's pack backdrop (the v1 four —
        // PortraitCatalog.V1CastleVariants via ResolvePackVariantId; a
        // non-v1 or corrupt id skips the probe — no guaranteed-miss
        // record) → the fixed town backdrop → the cleared-background
        // placeholder (absent → null + a Missing record; rule 9 stays
        // green). The production contract is exactly 1024×600 (the
        // size-honored backdrop set); Draw stretches it to the window
        // either way.
        _townBackdrop = _packVariantId is not null
            ? _host.Assets.LoadTexture($"castles/{_packVariantId}/town_backdrop.png")
            : null;
        _townBackdrop ??= _host.Assets.LoadTexture("town/town_backdrop.png");

        // Bottom party cards — preload all 16 race × base-class portraits
        // once in LoadContent (the StatusScene static-cache pattern); absent
        // files stay null → tinted-initial placeholder (rule 9).
        foreach (string stem in PortraitCatalog.CharacterPortraitKeys)
        {
            string path = $"portraits/characters/{stem}.png";
            string cacheKey = $"{_host.Assets.Root}|{path}";
            if (!_characterArtCache.ContainsKey(cacheKey))
            {
                _characterArtCache[cacheKey] = _host.Assets.LoadTexture(path);
            }
        }

        // Preload any character-chosen portrait paths (the create-character
        // flow stores the selected pack-relative portrait path on the record).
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
                    // Corrupt race/id — the card falls back to a placeholder.
                }
                catch (KeyNotFoundException)
                {
                    // Corrupt class id — the card falls back to a placeholder.
                }
            }
        }

        // Layered hero-card art: class backdrop images + styled border image.
        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>
    /// One frame of scene logic — no file IO except the card-sanctioned
    /// Esc-edge autosave (the threading contract in the file header). The
    /// menu takes the frame's keyboard (it owns Up/Down/Enter); the Y/Esc
    /// edges are the scene's (JustPressed — a held key fires once).
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        RefreshTownState(); // the header/party/menu track the LIVE TownState (the T5.1 verify)

        if (_resumeResync)
        {
            // The pop frame: resync BEFORE edge detection — the pushed
            // scene's pop key (Esc) may still be held; against the stale
            // bookkeeping it would read as a fresh town Esc (autosave +
            // exit instead of "Esc → town").
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        _locations.Update(keyboard);
        _acceptActivations = true; // frame 2+ accepts — the born-mid-flow gate (the file header)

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
            // Esc → autosave + exit (the card; T6.1 finalizes the trigger
            // set — this call site STAYS, the host-level ExitRequested →
            // Autosave guard being the safety net; the double save is
            // idempotent). The synchronous save on an explicit action is
            // the POC-2 precedent — never per frame.
            _host.Autosave();
            ExitRequested = true;
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// Pushes a scene above town AND raises the resume-resync flag — EVERY
    /// push from town goes through here (the T4.2 lesson, extended to T4.3's
    /// LabyrinthScene): the pushed scene's pop frame resumes town with the
    /// pop key STILL HELD against town's stale bookkeeping, and without the
    /// resync that held key reads as a phantom town Esc (autosave + exit
    /// instead of "Esc → town"). The flag's consumer is the top of Update
    /// (the resume-frame resync — see the field doc).
    /// </summary>
    /// <param name="scene">The scene to push (the host validates non-null).</param>
    private void PushTownScene(ITownScene scene)
    {
        _host.PushScene(scene);
        _resumeResync = true; // the pop frame resyncs (see the field doc)
    }

    /// <summary>
    /// Refreshes the town header from the LIVE TownState. The bottom party
    /// cards read PartyFile.Active directly in Draw (so a guild recruit /
    /// dismiss / swap updates the row on return automatically); the header
    /// values are settable BY DESIGN (HeaderBar's Day/Time/Gold/AmberShards
    /// — the T3.2 docs say "the scene refreshes them"). Called every frame
    /// from Update — cheap (four assignments).
    /// </summary>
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

    /// <summary>
    /// One frame of scene rendering — clear + the town backdrop (M7 T4.5) +
    /// the header/party bands + the identity line + the
    /// menu + the hint + the toasts, ONE Begin/End per frame (the POC-2
    /// pattern). Mirrors Game1's font degradation: no font → cleared
    /// screen, no text (the failure was logged once in the host's
    /// LoadContent). No file IO.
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

        // M7 T4.5 — the town backdrop behind everything (stretched to the
        // window — the production contract is exactly 1024×600; absent →
        // the cleared background, the placeholder path unchanged). T4.8's
        // variant swap rides this slot.
        if (_townBackdrop is not null)
        {
            ctx.Batch.Draw(_townBackdrop, new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height), Color.White);
        }

        _header.Draw(ctx);

        // M7 T4.5 — the town identity line: the campaign name + §7's flavor,
        // centered under the header, the semi-transparent strip under it.
        string identity = Loc.Format("Town_Identity", _campaignName, TownFlavor);
        float identityWidth = font.MeasureString(identity).X;
        int identityY = Margin + HeaderHeight + HeaderIdentityGap;
        ctx.Batch.Draw(
            ctx.Pixel,
            new Rectangle(
                (int)((VirtualScreen.Width - identityWidth) / 2f) - UiKit.Padding, identityY,
                (int)identityWidth + 2 * UiKit.Padding, _band),
            new Color(0, 0, 0, IdentityStripAlpha));
        ctx.Batch.DrawString(
            font, identity, new Vector2((VirtualScreen.Width - identityWidth) / 2f, identityY),
            UiKit.PrimaryTextColor);

        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _locations.Bounds, inflate: 2, corner: 20);
        _locations.Draw(ctx);
        _toasts.Draw(ctx);

        // Bottom Guild Party hero cards — the same bottom-row geometry and
        // card chrome as the combat/navigation screen (owner directive:
        // characters belong in the bottom row, not a text band at top).
        DrawPartyCards(ctx);
        DrawStatusButton(ctx); // M14 D14-1 — the drawn Character Status button chip
        GothicUi.DrawKeyHint(batch, font, HintText, new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height), HintY, 0.68f);
        batch.End();
    }

    /// <summary>
    /// The bottom Guild Party hero cards (PartyCardPainter) built from the
    /// LIVE active roster: portrait (alpha PNG or tinted-initial placeholder),
    /// name/class, HP/TP meters (derived max pools; unknown ids degrade to
    /// "—" instead of throwing).
    /// </summary>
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
            return (0, 0); // corrupt class/equipment id — the card shows "/—"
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

    /// <summary>
    /// M14 D14-1 — the Character Status button chip: right-aligned in the
    /// party-label row above the hero cards (no overlap with cards/menu).
    /// M2 language: FloorBand fill + BorderColor frame + gold label.
    /// Draw-only — Y stays the activation key.
    /// </summary>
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
    /// ═══ THE ROUTING SEAM (T4.1 → T4.3 / T5.x) — ONE switch on the
    /// per-entry enum is the ONLY place Enter routing lives (the card's
    /// sanctioned seam): T4.3 swaps the LabyrinthEntrance case for the
    /// LabyrinthScene push (the travelable list, D9); T5.1–T5.4 swap the
    /// location cases for their scene-screen pushes — ALL EIGHT cases now
    /// push a real scene (T5.4 removed the last arrival-milestone toasts;
    /// the ToastStack band stays but town never adds a message).
    ///
    /// The born-mid-flow gate (the input contract in the file header): the
    /// Enter that pushed this scene is likely still held on the first fed
    /// frame — MenuList has no born-mid-flow seeding (TextInput does), so
    /// that same held Enter would phantom-activate row 0; the first
    /// frame's activation is dropped (a real press cannot land in the same
    /// ~16 ms window as the push — and even if it did, dropping one Enter
    /// on the scene that just opened is the harmless direction).
    /// </summary>
    private void OnLocationActivated(int index)
    {
        if (!_acceptActivations)
        {
            return; // the born-mid-flow gate
        }

        // The index is always a legal row index (MenuList activates only a
        // non-dim selection; the rows are the fixed 8 §7 entries), so the
        // cast to the per-entry enum is safe (the enum mirrors the row
        // order 1:1 — documented at the enum).
        switch ((TownLocation)index)
        {
            case TownLocation.GuildHall: // roster/hire + party management + class change (the quest journal is M4)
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

            case TownLocation.LabyrinthEntrance: // D9: the travelable list (T4.3's scene)
                PushTownScene(new LabyrinthScene(_host));
                break;

            case TownLocation.BarTavern: // drink, rumor, request board
                PushTownScene(new TavernScene(_host));
                break;
        }
    }

    /// <summary>
    /// The castle row's display name — <see cref="CastleCatalog.ById"/>'s
    /// DisplayName (§7: "menu label shows the variant name"). GUARDED (the
    /// card's judgment call): a corrupt/hand-written campaign.json could
    /// carry a bogus castle_variant and ById throws ArgumentException — the
    /// label falls back to the raw id string instead of throwing from the
    /// scene ctor (the starter campaigns always use a valid variant;
    /// "royal" in the smoke fixture).
    /// </summary>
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
    /// M7 T4.8 — the guarded pack-variant resolution (the ResolveCastleLabel
    /// guard idiom above): the v1-four variants (PortraitCatalog.
    /// V1CastleVariants) yield their NORMALIZED id (the pack path segment);
    /// the other four + a corrupt id (CastleCatalog.ById throws
    /// ArgumentException) yield null — the D8 backdrop chain skips the pack
    /// probe and takes the fixed town backdrop (no guaranteed-miss record).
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