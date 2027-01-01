using LlmRpg.Core.Themes;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// CastleScene — the castle audience hall (spec §7's castle row + §7.1's
// flavor paragraph; A.4 §7), pushed from the town hub's Castle row. The
// flavor is the campaign castle variant's DisplayName + Tone ("the variant
// drives flavor only"; CastleCatalog's eight v1 variants — a bogus
// castle_variant degrades to the raw id + FallbackTone, never a crash).
//
// Role rows (§7.1): Ruler / Warden / Sage (stable engine ids
// castle_ruler / castle_warden / castle_sage). The Ruler row opens the
// deterministic StoryQuests subview (no inference): QuestOps.VisibleQuests
// filtered to the arc's story quests (content join by id — D5; side quests
// live on the tavern board) — active rows show "{n}/{total} flags"
// progress, ready_to_turn_in rows commit QuestOps.TurnIn (PURE: returns NEW
// World + Inventory; the arc is immutable after CampaignFactory, so
// Autosave's four-file write set persists the whole change — §5.2's
// quest-state-change trigger, D11; an explicit action, never per frame),
// completed rows dim, a corrupt world/arc disagreement degrades to a dim
// raw-id row. "Talk to the Ruler" rides LAST (the spoken DialogScene
// conversation stays reachable alongside the deterministic flow);
// Warden/Sage push DialogScene directly.
//
// Pack art (§15.7-B, D8): interior backdrop, title sigil (§15.6's
// "sigil/banner UI art"), occupant triptych, ambient loop (first-frame
// start, Esc → town stop) — all LoadContent-only. The v1 four
// (PortraitCatalog.V1CastleVariants) have pack art; the other four + a
// corrupt id take the documented placeholder path (cleared backdrop,
// generic diamond sigil, tinted initials, silence — absent art keeps rule 9
// green: null + a Missing record). The EXTERIOR art has no scene slot in v1
// (this scene IS the interior hall): manifest-covered, undrawn. The
// variant id is the only campaign state (§15.6 — no new campaign field).
//
// Input: two MenuLists share the menu rect and are fed EVERY frame (fresh
// edge bookkeeping, selection restored); the activation handlers gate on
// _frameMode (the mode at the frame's START — exactly one transition per
// frame) and the born-mid-flow gate (_acceptActivations — frame 2+
// accepts). Esc is mode-aware: StoryQuests → RoleList → town.
// _resumeResync absorbs the dialog pop's held Esc edge.
//
// Threading: the ctor reads no files (TownState is already loaded); the
// four records it uses are guarded loudly with a named-field
// InvalidOperationException — a null is a host bug, not player input.
// Update/Draw touch render-thread state only except the ONE explicit
// turn-in Autosave.

/// <summary>
/// The castle audience hall: the variant's display name + tone over the
/// Ruler/Warden/Sage role rows; the Ruler row opens the deterministic
/// StoryQuests subview (quest turn-in + the spoken-Ruler ride-along).
/// Esc walks StoryQuests → RoleList → town (the scene never exits the
/// game — ExitRequested stays false).
/// </summary>
public sealed class CastleScene : ITownScene
{
    // Tunable layout constants (VirtualScreen 1024×576 UI units — every
    // anchor below; Margin = Game1's text margin convention).

    private const int Margin = 16;
    private const int HeaderHeight = 36; // the header band (TownScene/ShopScene's precedent)
    private const int HeaderGap = 8;     // gap: header band → the title line
    private const int TitleGap = 4;      // gap: the title line → the flavor line
    private const int FlavorGap = 12;    // gap: the flavor line → the menu
    private const int ToastRows = 2;     // the toast band's row budget (TownScene's precedent)
    private const int ToastGap = 8;      // gap: the toast band ↔ the hint line / the menu's bottom

    // Pack art layout (D8): the sigil square beside the title, the court
    // triptych's portrait squares + gaps, and the generic sigil's diamond
    // mask size. Pack art is painted 512×512 (the manifest contract) —
    // square→square draws stretch uniformly (no cover-crop needed).
    private const int SigilSize = 28;         // the sigil square (the title band's height − 2)
    private const int SigilGap = 10;          // gap: the sigil ↔ the title text
    private const int PortraitSize = 64;      // the occupant portrait square (the court triptych)
    private const int PortraitGap = 12;       // gap between the three portrait squares
    private const int PortraitBandGap = 8;    // gap: the flavor line ↔ the triptych / the triptych ↔ the menu
    private const int GenericSigilPixels = 16; // the generic sigil's diamond mask (built in LoadContent)

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the Loc.Get keys for the row labels, subview strings,
    // turn-in toasts and hint. The hint names keys by WORD: the arrows
    // ↑/↓/→ are NOT in the Dialogue font's regions; "·" and the em dash are.
    private static string RulerRowText => Loc.Get("Castle_RulerRow");
    private static string WardenRowText => Loc.Get("Castle_WardenRow");
    private static string SageRowText => Loc.Get("Castle_SageRow");
    private static string TalkToRulerRowText => Loc.Get("Castle_TalkToRulerRow");
    private static string StoryQuestsTitleText => Loc.Get("Castle_StoryQuestsTitle");
    private static string NoStoryQuestsText => Loc.Get("Castle_NoStoryQuests");
    private static string TurnInDetailText => Loc.Get("Castle_TurnInDetail");
    private static string CompletedDetailText => Loc.Get("Castle_CompletedDetail");
    private static string QuestCompleteText => Loc.Get("Castle_QuestComplete");
    private static string NewWorkToastText => Loc.Get("Castle_NewWorkToast");
    private static string HintText => Loc.Get("Castle_Hint");

    // The guarded castle-variant fallback: a bogus castle_variant degrades
    // to the raw id as the display name + this GENERIC tone (neutral
    // stone-and-halls imagery that invents no variant identity; mirrors the
    // Tone register's lowercase descriptive phrase).
    private static string FallbackTone => Loc.Get("Castle_FallbackTone");

    // Background clear colour.
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>
    /// The scene's two modes: RoleList (the three role rows) and
    /// StoryQuests (the Ruler subview's quest rows + Talk-to-Ruler row).
    /// </summary>
    private enum CastleMode
    {
        RoleList,
        StoryQuests,
    }

    private readonly TownGame _host;

    // The loaded records — guarded in the ctor (a null is a host bug).
    // World/Inventory are REPLACED by the turn-in commit AND synced from
    // TownState every frame in RefreshHeader (a dialog turn can mutate
    // them); Arc content is immutable after CampaignFactory (the successor
    // unlock lives in world entries — D5). Party is not read.
    private CampaignMeta _meta;
    private InventoryFile _inventory;
    private WorldState _world;
    private readonly StoryArcFile _arc;

    // The ctor-resolved variant flavor (ResolveVariant — guarded): the
    // display name (the raw id on the fallback path) + the tone line. The
    // title is built once (static data — no op mutates the variant).
    private readonly string _displayName;
    private readonly string _tone;
    private readonly string _titleText;

    private readonly int _band;
    private readonly int _titleY;
    private readonly int _flavorY;

    // The RoleList menu sits below the court triptych (a RoleList-only
    // beat); SetMode swaps the list bounds per mode.
    private readonly int _portraitBandY;
    private readonly Rectangle _roleListBounds;
    private readonly Rectangle _storyBounds;

    private readonly HeaderBar _header;
    private readonly MenuList _list;
    private readonly MenuList _storyList;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    // The story list's backing entries — PARALLEL to the quest rows 1:1
    // (the Talk row sits AFTER them).
    private readonly List<QuestEntry> _storyEntries = [];

    // The Talk-to-Ruler row's index (always the LAST story-list row).
    private int _storyTalkIndex;

    private CastleMode _mode = CastleMode.RoleList;

    // The mode at the TOP of the current frame: the activation handlers
    // gate on THIS, so exactly ONE mode transition can happen per frame
    // and a not-driven list's feed cannot act.
    private CastleMode _frameMode = CastleMode.RoleList;

    // The born-mid-flow activation gate (the input contract above): the
    // first fed frame drops every activation (the town Enter is likely
    // still held), frame 2+ accepts.
    private bool _acceptActivations;

    // The scene-level edge bookkeeping for Esc (the lists own their own
    // Up/Down/Enter edges — the JustPressed pattern, a held key fires once).
    private KeyboardState _previousKeyboard = new();

    // Raised on every dialog push: this scene's Esc bookkeeping freezes
    // while the dialog is on top, and the dialog's pop key (Esc) may still
    // be held on the pop frame — without the resync that held key reads as
    // a fresh Esc edge and pops this scene one level too soon (the phantom
    // double-pop). The consumer is the top of Update.
    private bool _resumeResync;

    // The single 1×1 white texture every widget fill/border tints from
    // (no per-frame creation).
    private Texture2D _whiteTexture = null!;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;
    private string _talkBackdropPath = TownChrome.LocationArtPath("castle");

    // The castle pack art + ambient loop (LoadContent-only; null/absent →
    // the documented placeholder path — D8, rule 9). _occupantArt is 1:1
    // with PortraitCatalog.OccupantRoles (§7.1 role-slot order). The
    // ambient effect is WAV (LoadSfx's whitelist) — absent → silence; the
    // loop starts on the first Update frame (the audio device is ready in
    // the game loop).
    private Texture2D? _castleInterior;   // the variant's interior backdrop (null → the cleared background)
    private Texture2D? _castleSigil;      // the variant's sigil (null → the generic diamond placeholder)
    private Texture2D? _genericSigil;     // the diamond mask (built in LoadContent — always non-null after)
    private readonly Texture2D?[] _occupantArt = new Texture2D?[PortraitCatalog.OccupantRoles.Count];
    private SoundEffect? _ambientEffect;  // the variant's ambient loop (absent → silence)
    private SoundEffectInstance? _ambientLoop;
    private bool _ambientPending;

    /// <summary>
    /// Always false — the scene NEVER exits the game. Esc → town: the
    /// RoleList mode's Escape pops the host's scene stack
    /// (<see cref="TownGame.PopScene"/>); the StoryQuests mode's Escape
    /// walks back to the role list first (the mode-aware chain).
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/>, <see
    /// cref="TownGame.Autosave"/> (the turn-in's quest-state-change trigger
    /// — D11), <see cref="TownGame.PopScene"/> (the Esc → town transition)
    /// and the render accessors. REQUIREMENT: the host's TownState is
    /// loaded; the ctor guards the four records it reads EXPLICITLY — a
    /// null fails loudly with a named-field <see
    /// cref="InvalidOperationException"/> (a host bug, not player input).
    /// Party is not read and not guarded.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not loaded (a null Meta/Inventory/World/Arc
    /// — unreachable via town's push path; a host bug).
    /// </exception>
    public CastleScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // The explicit null guards (the TownScene/QuestJournalScene
        // convention): town pushes this scene only with a campaign loaded,
        // so a null here fails LOUDLY with a named-field message instead of
        // fabricating default records and hiding the host bug. Party is not
        // read and not guarded.
        _meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes CastleScene (a host bug, not player input).");
        _inventory = host.TownState.Inventory
            ?? throw new InvalidOperationException(
                "TownState.Inventory is null — the host must load a campaign before town pushes CastleScene (a host bug, not player input).");
        _world = host.TownState.World
            ?? throw new InvalidOperationException(
                "TownState.World is null — the host must load a campaign before town pushes CastleScene (a host bug, not player input).");
        _arc = host.TownState.Arc
            ?? throw new InvalidOperationException(
                "TownState.Arc is null — the host must fill TownState.Arc (T3.1's ReadArc fill, D12) before town pushes CastleScene (a host bug, not player input).");

        // The guarded variant resolution — CastleCatalog.ById throws
        // ArgumentException on an unknown id; a corrupt campaign.json must
        // never crash the scene ctor.
        (_displayName, _tone) = ResolveVariant(_meta.CastleVariant);

        // Band sizing: one LineSpacing+2 row (the degraded fallback only
        // when the host font failed to load).
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        _titleY = Margin + HeaderHeight + HeaderGap;
        _flavorY = _titleY + _band + TitleGap;
        int listY = _flavorY + _band + FlavorGap;

        // The toast band stacks UPWARD from its bottom edge (ToastStack's
        // render rule — the band's top edge is decorative): the bottom edge
        // sits above the hint line, and ToastRows caps the stack.
        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        // Both lists span the full content width, running to the toast
        // band. The RoleList menu sits below the court triptych; the
        // StoryQuests list keeps the FULL budget (SetMode swaps the bounds
        // per mode).
        int listHeight = Math.Max(_band, toastTop - ToastGap - listY);
        _storyBounds = new Rectangle(Margin, listY, VirtualScreen.Width - 2 * Margin, listHeight);

        _portraitBandY = _flavorY + _band + PortraitBandGap;
        int roleListY = _portraitBandY + PortraitSize + PortraitBandGap;
        _roleListBounds = new Rectangle(
            Margin, roleListY, VirtualScreen.Width - 2 * Margin,
            Math.Max(_band, toastTop - ToastGap - roleListY));

        // The title string (static — no op mutates the variant).
        _titleText = Loc.Format("Castle_Title", _displayName);

        _header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            _meta.Day, _meta.Time, _inventory.Gold, _inventory.AmberShards);

        _list = new MenuList(_roleListBounds, []);
        _list.Activated += OnListActivated;

        _storyList = new MenuList(_storyBounds, []);
        _storyList.Activated += OnStoryActivated;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            HintText);

        _toasts = new ToastStack(
            new Rectangle(Margin, toastTop, VirtualScreen.Width - 2 * Margin, ToastRows * _band),
            ToastRows);

        BuildRows();
        RebuildStoryRows();
    }

    /// <summary>
    /// Creates the single 1×1 white texture every widget fill/border tints
    /// from + loads the castle pack art (LoadContent-only contract). The
    /// host provides the shared SpriteBatch + Dialogue font.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        // The pack art (the v1-four guard via ResolvePackVariantId; a
        // non-v1 or corrupt variant leaves every field null → the
        // documented placeholder path, D8 — the variant id stays the ONLY
        // campaign state, §15.6). The ambient loop is WAV (LoadSfx's
        // whitelist) — absent → silence. The EXTERIOR art has NO scene
        // slot in v1 (this scene IS the interior hall): manifest-covered,
        // undrawn. Inside the v1 guard, CastleOccupantKey cannot throw.
        _cardArt = HeroCardArt.Load(_host.Assets);
        string? variantId = ResolvePackVariantId(_meta.CastleVariant);
        if (variantId is not null)
        {
            _castleInterior = _host.Assets.LoadTexture($"castles/{variantId}/interior.png");
            _talkBackdropPath = $"castles/{variantId}/interior.png";
            _castleSigil = _host.Assets.LoadTexture($"castles/{variantId}/sigil.png");

            for (int i = 0; i < PortraitCatalog.OccupantRoles.Count; i++)
            {
                _occupantArt[i] = _host.Assets.LoadTexture(
                    PortraitCatalog.CastleOccupantKey(_meta.CastleVariant, PortraitCatalog.OccupantRoles[i])!);
            }

            _ambientEffect = _host.Assets.LoadSfx($"castles/{variantId}/ambient.wav");
        }
        else
        {
            _castleInterior = TownChrome.LoadLocation(_host.Assets, "castle");
        }

        // The generic sigil's diamond mask (the D8 placeholder — filled,
        // |dx|+|dy| ≤ 7.5, tinted gold at draw).
        int n = GenericSigilPixels;
        Color[] mask = new Color[n * n];
        float center = (n - 1) / 2f;
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                mask[y * n + x] = MathF.Abs(x - center) + MathF.Abs(y - center) <= 7.5f
                    ? Color.White
                    : Color.Transparent;
            }
        }

        _genericSigil = new Texture2D(graphicsDevice, n, n);
        _genericSigil.SetData(mask);

        // The ambient loop starts on the first Update frame (the audio
        // device is ready in the game loop).
        _ambientPending = _ambientEffect is not null;
    }

    /// <summary>
    /// One frame of scene logic — no file IO except the ONE turn-in
    /// Autosave() on an explicit action. The mode gates what acts: BOTH
    /// lists are fed every frame, the Esc edge is mode-aware (StoryQuests →
    /// RoleList; RoleList → PopScene), and the HeaderBar refreshes from the
    /// live TownState-synced cache.
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state.</param>
    public void Update(KeyboardState keyboard)
    {
        _frameMode = _mode;

        if (_resumeResync)
        {
            // The pop frame: resync BEFORE edge detection — the dialog's
            // pop key (Esc) may still be held; against the frozen
            // bookkeeping it would read as a fresh Esc edge and pop this
            // scene one level too soon.
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        if (_ambientPending)
        {
            _ambientPending = false;
            StartAmbient();
        }

        RefreshHeader();

        // Feed both lists every frame — the not-driven list's edge
        // bookkeeping stays fresh and its selection is restored, so a key
        // held across a mode switch cannot phantom-activate.
        Feed(_list, _mode == CastleMode.RoleList, keyboard);
        Feed(_storyList, _mode == CastleMode.StoryQuests, keyboard);

        _acceptActivations = true;

        switch (_mode)
        {
            case CastleMode.RoleList:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    StopAmbient();
                    _host.PopScene();
                }

                break;

            case CastleMode.StoryQuests:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(CastleMode.RoleList);
                }

                break;
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// One frame of scene rendering — clear + the interior backdrop + the
    /// header + the title/sigil + the mode's flavor/subview line + the
    /// RoleList-mode court triptych + the mode's menu + the hint + the
    /// toasts, ONE Begin/End per frame. Mirrors Game1's font degradation:
    /// no font → cleared screen, no text. No file IO.
    /// </summary>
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

        TownChrome.DrawBackdrop(batch, _whiteTexture, _castleInterior);
        TownChrome.DrawOuterFrame(batch, _whiteTexture, _cardArt);

        _header.Draw(ctx);
        // HeaderBar draws its fill only; border it here so its text is not bare.
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, _header.Bounds, UiKit.BorderThickness, UiKit.BorderColor);

        // One bordered panel behind the title + flavor block (and the sigil
        // beside the title), drawn first so the sigil/text sit on top.
        DrawTitleFlavorPanel(ctx);

        // The title beat: the "Castle — {DisplayName}" title (§7), then the
        // variant's Tone as the flavor line in RoleList mode (§7.1 — "the
        // variant drives flavor only") or the StoryQuests subview label as
        // the mode cue.
        DrawCentered(ctx, _titleText, _titleY, UiKit.PrimaryTextColor);

        // The sigil beside the title (§15.6's "sigil/banner UI art"): the
        // variant's painted sigil or the generic diamond placeholder
        // (non-v1/absent — D8). Left of the centered title text, clamped to
        // the margin (guards a corrupt raw-id title).
        float titleWidth = font.MeasureString(_titleText).X;
        float sigilX = Math.Max(Margin, (VirtualScreen.Width - titleWidth) / 2f - SigilSize - SigilGap);
        bool paintedSigil = _castleSigil is not null;
        ctx.Batch.Draw(
            paintedSigil ? _castleSigil! : _genericSigil!,
            new Rectangle((int)sigilX, _titleY + (_band - SigilSize) / 2, SigilSize, SigilSize),
            paintedSigil ? Color.White : UiKit.SelectionTextColor);

        DrawCentered(
            ctx,
            _mode == CastleMode.RoleList ? _tone : StoryQuestsTitleText,
            _flavorY,
            UiKit.DetailTextColor);

        switch (_mode)
        {
            case CastleMode.RoleList:
                DrawCourtTriptych(ctx);
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _list.Bounds);
                _list.Draw(ctx);
                break;

            case CastleMode.StoryQuests:
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _storyList.Bounds);
                _storyList.Draw(ctx);
                break;
        }

        // HintStrip / ToastStack draw text only; back each with a bordered
        // panel (the toast panel only when there is a toast to show).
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
    /// Refreshes the HeaderBar AND syncs the World/Inventory cache from the
    /// live TownState every frame — a pushed DialogScene CAN mutate those
    /// records (give_item/take_item/set_flag), and a stale cache would
    /// clobber a dialog turn when the Ruler turn-in writes World/Inventory
    /// back. Meta is static during the scene.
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

        _header.Day = _meta.Day;
        _header.Time = _meta.Time;
        _header.Gold = _inventory.Gold;
        _header.AmberShards = _inventory.AmberShards;
    }

    /// <summary>
    /// Builds the role-slot rows (ctor only — the rows are static). The
    /// Ruler row opens the StoryQuests subview; Warden/Sage keep the
    /// DialogScene talk rows.
    /// </summary>
    private void BuildRows()
    {
        _list.Rows =
        [
            // Ruler opens the StoryQuests subview (the Talk-to-Ruler row
            // there keeps the spoken dialog reachable); Warden/Sage push
            // DialogScene with their §7.1 role ids.
            new MenuRow(RulerRowText),
            new MenuRow(WardenRowText),
            new MenuRow(SageRowText),
        ];
    }

    /// <summary>
    /// Feeds one list the frame's keyboard and restores its selection when
    /// the list is NOT the driven mode's (the every-frame feed keeps the
    /// widget's edge bookkeeping fresh; the restore cancels selection
    /// drift).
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

    /// <summary>The mode switch in one step (the QuestJournalScene SetMode shape).</summary>
    private void SetMode(CastleMode mode)
    {
        _mode = mode;

        Rectangle bounds = mode == CastleMode.RoleList ? _roleListBounds : _storyBounds;
        _list.Bounds = bounds;
        _storyList.Bounds = bounds;
    }

    /// <summary>
    /// Enter on the role list (born-gate + frame-mode gated): row 0 opens
    /// the Ruler StoryQuests subview; rows 1/2 push <see cref="DialogScene"/>
    /// with the §7.1 role slots' stable engine ids (the ctor guards the id
    /// against the roster).
    /// </summary>
    private void OnListActivated(int index)
    {
        if (!_acceptActivations || _frameMode != CastleMode.RoleList)
        {
            return;
        }

        switch (index)
        {
            case 0:
                PushTalk("castle_ruler");
                break;

            case 1:
                PushTalk("castle_warden");
                break;

            case 2:
                PushTalk("castle_sage");
                break;
        }
    }

    /// <summary>
    /// Opens the Ruler StoryQuests subview: rebuilds the rows from the live
    /// world/arc (a dialog turn may have changed the statuses/flags since
    /// the last visit) and switches the mode.
    /// </summary>
    private void EnterStoryQuests()
    {
        RebuildStoryRows();
        SetMode(CastleMode.StoryQuests);
    }

    /// <summary>
    /// Rebuilds the StoryQuests subview's rows from
    /// <see cref="QuestOps.VisibleQuests"/> (world order, D5 — the live
    /// state) filtered to the arc's story quests (content join by id); a
    /// world entry missing from the arc degrades to a dim raw-id row
    /// (corrupt-save guard). The "Talk to the Ruler" row is appended LAST
    /// (_storyTalkIndex records it); _storyEntries parallels the quest rows
    /// 1:1 for the activation handler.
    /// </summary>
    private void RebuildStoryRows()
    {
        _storyEntries.Clear();
        var rows = new List<MenuRow>();

        foreach (QuestEntry entry in QuestOps.VisibleQuests(_world))
        {
            Quest? quest = FindArcQuest(_arc, entry.Id);
            if (quest is null)
            {
                // Corrupt-save degradation (world.json and arc.json
                // disagree): raw id, dim (no content/kind to act on).
                _storyEntries.Add(entry);
                rows.Add(new MenuRow(entry.Id, Dim: true));
                continue;
            }

            if (quest.Kind != "story")
            {
                continue; // side quests live on the tavern request board
            }

            _storyEntries.Add(entry);

            if (entry.Status == "completed")
            {
                rows.Add(new MenuRow(quest.Title, CompletedDetailText, Dim: true));
            }
            else if (entry.Status == "ready_to_turn_in")
            {
                rows.Add(new MenuRow(quest.Title, TurnInDetailText));
            }
            else if (entry.Status == "active")
            {
                rows.Add(new MenuRow(
                    quest.Title,
                    Loc.Format("Castle_QuestFlagsProgress", FiredFlagCount(quest), quest.Flags.Count)));
            }
            else
            {
                rows.Add(new MenuRow(quest.Title, entry.Status));
            }
        }

        if (rows.Count == 0)
        {
            rows.Add(new MenuRow(NoStoryQuestsText, Dim: true));
        }

        _storyTalkIndex = rows.Count;
        rows.Add(new MenuRow(TalkToRulerRowText));
        _storyList.Rows = rows;
    }

    /// <summary>
    /// Enter on the StoryQuests list (born-gate + frame-mode gated): the
    /// Talk-to-Ruler row pushes <see cref="DialogScene"/> with castle_ruler;
    /// a ready_to_turn_in row commits the turn-in; other rows are no-ops
    /// (completed rows are dim and never activate).
    /// </summary>
    private void OnStoryActivated(int index)
    {
        if (!_acceptActivations || _frameMode != CastleMode.StoryQuests)
        {
            return;
        }

        if (index == _storyTalkIndex)
        {
            PushTalk("castle_ruler");
            return;
        }

        if (index < 0 || index >= _storyEntries.Count)
        {
            return; // defensive — unreachable via MenuList's dim guard
        }

        QuestEntry entry = _storyEntries[index];
        if (entry.Status != "ready_to_turn_in")
        {
            return; // active rows show progress only (no turn-in before the flags fire)
        }

        TurnInQuest(entry);
    }

    /// <summary>
    /// The Ruler turn-in: runs <see cref="QuestOps.TurnIn"/> (PURE — returns
    /// NEW World + Inventory; the arc is untouched, so Autosave's four-file
    /// write set persists the whole change — no WriteArc), replaces
    /// <see cref="TownState.World"/> + <see cref="TownState.Inventory"/> +
    /// the scene cache, fires <see cref="TownGame.Autosave"/> (§5.2's
    /// quest-state-change trigger — D11; an explicit action, never per
    /// frame), toasts the reward summary (+ "The Ruler has new work." when
    /// a successor unlocked) and rebuilds the subview rows. A rejected op
    /// toasts the domain's message and leaves the state untouched.
    /// </summary>
    private void TurnInQuest(QuestEntry entry)
    {
        Quest? quest = FindArcQuest(_arc, entry.Id);
        if (quest is null)
        {
            return; // defensive — the row would be the dim missing-arc fallback
        }

        try
        {
            WorldState before = _world;
            (WorldState world, InventoryFile inv) = QuestOps.TurnIn(_arc, _world, _inventory, entry.Id);
            bool successorUnlocked = SuccessorUnlocked(before, world);

            _world = world;
            _inventory = inv;
            TownState state = _host.TownState;
            state.World = world;
            state.Inventory = inv;
            _host.Autosave(); // §5.2 quest-state-change trigger (D11) — world.json + inventory.json

            string summary = RewardSummary(quest.Reward);
            _toasts.Add(summary == "—"
                ? QuestCompleteText
                : Loc.Format("Castle_QuestCompleteReward", summary));
            if (successorUnlocked)
            {
                _toasts.Add(NewWorkToastText);
            }

            RebuildStoryRows();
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
    }

    /// <summary>
    /// How many of the quest's declared flags are in the world's fired set
    /// (D12's merged flags); the total is <see cref="Quest.Flags"/>.Count.
    /// </summary>
    private int FiredFlagCount(Quest quest)
    {
        int fired = 0;
        foreach (FlagDecl flag in quest.Flags)
        {
            if (_world.Flags.Contains(flag.Name))
            {
                fired++;
            }
        }

        return fired;
    }

    /// <summary>
    /// True when a quest row flipped visible between <paramref name="before"/>
    /// and <paramref name="after"/> — the D1 story-successor unlock (TurnIn
    /// sets the successor entry visible+active; completed quests stay
    /// visible). Drives the optional "The Ruler has new work." toast.
    /// </summary>
    private static bool SuccessorUnlocked(WorldState before, WorldState after)
    {
        foreach (QuestEntry row in after.Quests)
        {
            if (!row.Visible)
            {
                continue;
            }

            bool wasVisible = false;
            foreach (QuestEntry prior in before.Quests)
            {
                if (prior.Id == row.Id && prior.Visible)
                {
                    wasVisible = true;
                    break;
                }
            }

            if (!wasVisible)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The reward summary: "{gold} gold" + one "{name} ×{qty}" part per
    /// item stack, joined with " · "; gold ≤ 0 parts drop and an empty
    /// reward renders "—".
    /// </summary>
    private static string RewardSummary(QuestReward reward)
    {
        var parts = new List<string>(3);
        if (reward.Gold > 0)
        {
            parts.Add(Loc.Format("Castle_RewardGold", reward.Gold));
        }

        foreach (InventoryItem item in reward.Items)
        {
            parts.Add(Loc.Format("Castle_RewardItem", ItemName(item.ItemId), item.Qty));
        }

        return parts.Count > 0 ? string.Join(Loc.Get("Castle_RewardSeparator"), parts) : "—";
    }

    /// <summary>
    /// The item's display name via <see cref="ItemCatalog.ById"/>, GUARDED:
    /// an unknown id (a corrupt arc.json reward) falls back to the raw id
    /// instead of throwing.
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
    /// The arc content join (D5 — arc.json carries the full quest): the
    /// quest with <paramref name="questId"/>, or null when the arc does not
    /// carry it (the row degrades to a dim raw id).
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
    /// Pushes <see cref="DialogScene"/> AND raises the resume-resync flag
    /// (EVERY dialog push goes through here): the dialog's pop key (Esc)
    /// may still be held on the pop frame, and this scene's Esc
    /// bookkeeping froze while the dialog was on top — without the resync
    /// that held key reads as a fresh Esc edge and pops this scene one
    /// level too soon. The flag's consumer is the top of Update.
    /// </summary>
    /// <param name="npcId">
    /// The role slot's stable engine id (§7.1 — castle_ruler /
    /// castle_warden / castle_sage).
    /// </param>
    private void PushTalk(string npcId)
    {
        _host.PushScene(new DialogScene(_host, npcId, _talkBackdropPath));
        _resumeResync = true;
    }

    /// <summary>
    /// The guarded castle-variant resolution: <see cref="CastleCatalog.ById"/>
    /// throws <see cref="ArgumentException"/> on an unknown id (the
    /// catalog's idiom — NOT KeyNotFoundException); a corrupt campaign.json
    /// must never crash the scene ctor. The fallback degrades to the raw id
    /// as the display name + the generic <see cref="FallbackTone"/> flavor
    /// line (the starter campaigns always use a valid variant).
    /// </summary>
    private static (string DisplayName, string Tone) ResolveVariant(string castleVariantId)
    {
        try
        {
            CastleVariant variant = CastleCatalog.ById(castleVariantId);
            return (variant.DisplayName, variant.Tone);
        }
        catch (ArgumentException)
        {
            return (castleVariantId, FallbackTone); // the raw id + the generic tone (never a crash)
        }
    }

    /// <summary>
    /// The guarded pack-variant resolution: the v1-four variants
    /// (<see cref="PortraitCatalog.V1CastleVariants"/>) yield their
    /// NORMALIZED id (the pack path segment); the other four + a corrupt id
    /// yield null — the caller takes the documented placeholder path (D8).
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

    /// <summary>
    /// The court triptych (the RoleList mode's beat — the §7.1 role slots):
    /// the three occupant portrait squares centered between the flavor line
    /// and the menu. Painted art stretches square→square (the 512×512
    /// manifest contract) + a Border frame over the edges (edges alone, no
    /// fill); absent art (or the non-v1 D8 path) → the initials/tinted
    /// placeholder: FloorBand fill + Border + the role's initial centered
    /// @1.5×.
    /// </summary>
    private void DrawCourtTriptych(UiRenderContext ctx)
    {
        int count = PortraitCatalog.OccupantRoles.Count;
        int totalWidth = count * PortraitSize + (count - 1) * PortraitGap;
        int startX = (VirtualScreen.Width - totalWidth) / 2;
        int borderThickness = UiKit.BorderThickness;

        for (int i = 0; i < count; i++)
        {
            Rectangle bounds = new(
                startX + i * (PortraitSize + PortraitGap), _portraitBandY,
                PortraitSize, PortraitSize);

            if (_occupantArt[i] is Texture2D art)
            {
                ctx.Batch.Draw(art, bounds, Color.White);

                // The border frame over the art edges (edges alone, no fill).
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.X, bounds.Y, bounds.Width, borderThickness), UiKit.BorderColor);
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.X, bounds.Bottom - borderThickness, bounds.Width, borderThickness), UiKit.BorderColor);
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.X, bounds.Y, borderThickness, bounds.Height), UiKit.BorderColor);
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.Right - borderThickness, bounds.Y, borderThickness, bounds.Height), UiKit.BorderColor);
                continue;
            }

            // The placeholder (rule 9 — absent art / the non-v1 variant):
            // FloorBand fill + Border, then the centered role initial.
            UiKit.DrawBox(ctx.Batch, ctx.Pixel, bounds, UiKit.FloorBandColor, UiKit.BorderColor);

            string role = PortraitCatalog.OccupantRoles[i];
            string initial = role.Length > 0 ? role[..1].ToUpperInvariant() : string.Empty;
            float scale = 1.5f;
            SpriteFont font = ctx.Font;
            float width = font.MeasureString(initial).X * scale;
            float height = font.LineSpacing * scale;
            ctx.Batch.DrawString(
                font, initial,
                new Vector2(bounds.X + (bounds.Width - width) / 2f,
                            bounds.Y + (bounds.Height - height) / 2f),
                UiKit.PrimaryTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }
    }

    /// <summary>
    /// Starts the ambient loop — <see cref="SoundEffectInstance.IsLooped"/>
    /// is set BEFORE <c>Play</c> (the loop contract); best-effort: a
    /// device/instance failure degrades to silence (rule 9), logs once and
    /// stops the half-started loop, never crashing the scene.
    /// </summary>
    private void StartAmbient()
    {
        try
        {
            if (_ambientEffect is not null)
            {
                _ambientLoop = _ambientEffect.CreateInstance();
                _ambientLoop.IsLooped = true;
                _ambientLoop.Play();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[castle] ambient playback failed: {ex.Message}");
            StopAmbient();
        }
    }

    /// <summary>
    /// Stops + disposes the ambient loop (the Esc → town exit seam — the
    /// ONLY path that pops this scene). Best-effort per instance (a
    /// never-played / already-stopped one does not throw); the field nulls
    /// so a repeated stop stays clean.
    /// </summary>
    private void StopAmbient()
    {
        if (_ambientLoop is null)
        {
            return;
        }

        SoundEffectInstance instance = _ambientLoop;
        _ambientLoop = null;

        try
        {
            if (instance.State != SoundState.Stopped)
            {
                instance.Stop();
            }
        }
        catch
        {
            // Best-effort — the Dispose below releases the instance regardless.
        }

        instance.Dispose();
    }

    // One bordered panel behind the title + flavor block, fitted to the
    // union of the title text, the flavor line, and the sigil beside the
    // title (text/sigil positions unchanged). Drawn before the sigil and
    // the centered lines so they sit on top of the panel.
    private void DrawTitleFlavorPanel(UiRenderContext ctx)
    {
        string flavor = _mode == CastleMode.RoleList ? _tone : StoryQuestsTitleText;
        if (_titleText.Length == 0 && flavor.Length == 0)
        {
            return;
        }

        float titleWidth = ctx.Font.MeasureString(_titleText).X;
        float flavorWidth = ctx.Font.MeasureString(flavor).X;
        float titleLeft = (VirtualScreen.Width - titleWidth) / 2f;
        float flavorLeft = (VirtualScreen.Width - flavorWidth) / 2f;
        // Same sigil anchor Draw uses (left of the centered title, clamped).
        float sigilX = Math.Max(Margin, titleLeft - SigilSize - SigilGap);

        int left = Math.Max(0, (int)Math.Floor(Math.Min(sigilX, Math.Min(titleLeft, flavorLeft)) - UiKit.Padding));
        int right = Math.Min(VirtualScreen.Width, (int)Math.Ceiling(Math.Max(titleLeft + titleWidth, flavorLeft + flavorWidth) + UiKit.Padding));
        int top = Math.Max(0, _titleY - UiKit.Padding);
        int height = (_flavorY + _band - top) + UiKit.Padding;
        if (right <= left || height <= 0)
        {
            return;
        }

        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, new Rectangle(left, top, right - left, height), inflate: 0);
    }

    // Bordered panel hugging the hint line (HintStrip draws text only, at
    // Bounds.Bottom - LineSpacing from Bounds.X; the panel preserves that).
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (_hint.Text.Length == 0)
        {
            return;
        }

        string displayed = UiKit.Ellipsize(ctx.Font, _hint.Text, _hint.Bounds.Width);
        int width = (int)Math.Ceiling(ctx.Font.MeasureString(displayed).X) + 2 * UiKit.Padding;
        if (width > _hint.Bounds.Width)
        {
            width = _hint.Bounds.Width;
        }

        int y = _hint.Bounds.Bottom - ctx.Font.LineSpacing - UiKit.Padding;
        int height = ctx.Font.LineSpacing + 2 * UiKit.Padding;
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, new Rectangle(_hint.Bounds.X, y, width, height), inflate: 0);
    }

    /// <summary>One centered text line at <paramref name="y"/>.</summary>
    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}
