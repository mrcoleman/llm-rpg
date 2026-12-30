using System.Globalization;
using LlmRpg.Core;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Core.Themes;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// M2 T3.3 — the title screen (spec §5.1 / Appendix A.2, §16): the scene the
// TownGame host starts on (D2 — the default dotnet run path). Menu rows in
// §5.1 order: "Continue — {name} (Day {d})" (enabled only when the
// campaigns/current pointer resolves AND all five files read — else the dim
// "Continue — no campaign" row the navigation skips; M6 T2.4 / D13 appends
// " · completed" when meta.Status == "completed" — the row STAYS enabled,
// read-only load), "Load old campaign…" (a submenu built from ListCampaigns
// — "{name} — Day {d} · {status} · Lv ~{avg}", " · read-only" inserted after
// the status for completed campaigns; Enter sets the pointer + loads the five
// files into TownState + pushes the town hub — T4.1's TownScene), "New
// campaign…" (name TextInput — non-blank required, empty Enter re-prompts —
// → random-seed TextInput (pre-filled roll — Enter keeps it; a typed value
// must be a whole number ≥ 0, blank re-rolls) → theme-pack picker → language
// picker (English / Japanese / Chinese Simplified / Spanish / French / German)
// → the §5.1 "The chronicle is written… the castle takes shape" beat → D3 switching rule at Enter: the
// synchronous M2 stub path (CampaignFactory.Create Arc: null) when
// LLMRPG_ARC=stub or auto + LLMRPG_BACKEND=canned, else the Chronicler path
// behind CampaignLoadingScene — T2.3), "Settings" (M7 T4.9 / D11 — pushes
// SettingsScene: the backend/GPU picker + the resolved-config display) and
// "Quit". The footer shows the resolved save root + the campaign count (the
// pre-T4.9 stand-in's info — kept as the screen's quick reference).
//
// BEAT SHAPE: the seed confirm lands on a Beat screen showing the §5.1
// line with an "Enter: write the chronicle" pause. On Enter T2.4 routes by
// the D3 switching rule: the stub fast path is synchronous + instant + shows
// a "stub arc — no model" toast in town (both env-forced cases); the
// chronicler path pushes CampaignLoadingScene (background generation, D14 —
// the loading scene renders progress and degrades to stub itself on D4).
// The explicit Enter keeps the pause (no timers) and lets a real failure pop
// the loading scene back to the title's top menu with the error toast.
//
// MODE-AWARE ESCAPE (the scene owns ALL escape semantics — the card):
//   TopMenu      Esc → ExitRequested (the top level exits; the Quit row
//                also exits)
//   LoadOld      Esc → TopMenu
//   NameInput    Esc (the TextInput's Cancelled event) → TopMenu
//   SeedInput    Esc (the TextInput's Cancelled event) → NameInput
//   PackSelect   Esc → SeedInput
//   LanguageSelect Esc → PackSelect
//   Beat         Esc → TopMenu
//   TownScene (pushed above after a create/load — T4.1): its Esc autosaves
//   and EXITS the game. After the M6 epilogue the host returns to the title
//   (TownGame.ReturnToTitle, T2.2 — §5.1 "player may start a new one
//   immediately"), popped back here above town.
// Keyboard-only — the gamepad Back button is NOT read (the card leaves it
// optional; the M2 title needs no gamepad).
//
// TRANSITION SHAPE: after a create/load the title RESETS to its top menu
// and PUSHES the town hub (T4.1's TownScene) onto the host's stack (the
// title stays below; when the town hub's Esc exits the game the title is
// not resumed, but M6 T2.2's ReturnToTitle pops back to the title after the
// epilogue and calls Rebuild — the title IS resumed above town within a run
// now). The row state is resolved in the ctor (Rebuild); Rebuild's
// edge-resync keeps the first fed frame's edge detection honest against any
// key held at window open / at a return to the title.
//
// INPUT CONTRACT (T3.2's widgets, one shared philosophy): EVERY input
// widget takes the frame's keyboard EVERY frame; the mode/focus gates what
// acts. The load-old menu is fed BEFORE the top menu (a mode switch inside
// the top menu's Enter handler can't leak the frame's keys into the other
// widget's edge detection — a held Enter would phantom-activate row 0), and
// the activation handlers are mode-gated. The text fields follow the same
// rule: the UNFOCUSED field is fed first (it ignores input but refreshes
// its edge bookkeeping), then the focused one. M7 T4.9: the Settings push
// raises _resumeResync — the Settings pop frame (its Esc/Enter may still
// be held against the title's frozen bookkeeping) resyncs BEFORE edge
// detection (the TownScene precedent — a held pop key would phantom the
// title's Esc exit).
//
// THREADING CONTRACT (Game1 / reuse map §4): every file read happens in the
// ctor (Rebuild — before the window opens, the DungeonWalkScene precedent)
// or on explicit menu actions (the Enter handlers — POC 2's synchronous
// precedent). Update/Draw touch render-thread state only; the campaign
// count is cached on Rebuild, never read per frame.

/// <summary>
/// M2 T3.3 / M6 T2.4 / M7 T4.9 — the title screen (spec §5.1, Appendix A.2 / §16; D3,
/// D4, D11, D13, D14): the scene the <see cref="TownGame"/> host starts on. Five
/// menu rows (§5.1 order): Continue (the pointer + its five files must ALL
/// resolve — else a dim "Continue — no campaign" row; a completed campaign
/// appends " · completed" and stays enabled for a read-only archive load),
/// Load old campaign (the <see cref="SaveRepository.ListCampaigns"/> submenu
/// — completed rows show " · read-only"), New campaign (the name/seed
/// flow → the §5.1 chronicle beat → D3's switching rule: the synchronous
/// stub path via <see cref="CampaignFactory.Create"/> when
/// <c>LLMRPG_ARC=stub</c> or auto + <c>LLMRPG_BACKEND=canned</c>, else the
/// Chronicler path behind <see cref="CampaignLoadingScene"/>), Settings
/// (M7 T4.9 / D11 — pushes <see cref="SettingsScene"/>, the backend/GPU
/// picker + the resolved-config display) and Quit. The footer shows the
/// resolved save root + the campaign count (the pre-T4.9 stand-in's info —
/// kept as the screen's quick reference).
/// </summary>
/// <remarks>
/// <para>
/// The scene owns ALL escape semantics, mode-aware (the table in the file
/// header): top-level Esc exits, submenu/input Esc backs one level out,
/// the Beat backs out without writing. Keyboard-only (the gamepad Back
/// button is not read — the card leaves it optional for M2 scenes).
/// </para>
/// <para>
/// Documented choices: the beat is an explicit "Enter: write the chronicle"
/// pause; on Enter the D3 switching rule chooses the synchronous M2 stub
/// path (<c>LLMRPG_ARC=stub</c>, or <c>auto</c> with
/// <c>LLMRPG_BACKEND=canned</c> — instant, with a "stub arc — no model"
/// toast in town) or the Chronicler path behind <see
/// cref="CampaignLoadingScene"/> (background thread-pool generation, D14);
/// the seed step pre-fills a RANDOM ROLL (Enter keeps it; a typed value
/// must parse as a whole number ≥ 0 — a blank confirm re-rolls); that seed
/// drives the procedural generation (CampaignOptions.Seed — arc length,
/// castle, dungeons, roster) AND is sent to the model (the outline/
/// story-quest prompts' Seed line); the arc generator is <c>null</c>
/// → <see cref="LlmRpg.Core.Story.StubArcGenerator"/> (the §20 placeholder
/// arc) on the stub path only; the name is stored trimmed.
/// </para>
/// <para>
/// Row-state refresh: the row state is resolved in the ctor (<see
/// cref="Rebuild"/> — the initial state) and after the M6 epilogue via
/// <see cref="TownGame.ReturnToTitle"/> (the title IS resumed above town;
/// §5.1 "player may start a new one immediately"). The town hub (T4.1's
/// <see cref="TownScene"/>, pushed after a create/load) exits the game on
/// its Esc; the title resets itself to the top menu before pushing the hub.
/// </para>
/// <para>
/// Read-only archive (§5.1 / D13): loaders delegate to <see
/// cref="TownGame.TryLoadCampaign"/> (all-or-nothing, five files); the host's
/// <see cref="TownGame.Autosave"/> no-ops on a completed campaign, and a
/// one-shot "completed campaign — read-only archive (changes won't be
/// saved)" toast shows in town on every completed load (Continue or
/// load-old). Continue stays enabled; no repository guard (op-level refusal
/// deferred to M7).
/// </para>
/// </remarks>
public sealed class TitleScene : ITownScene
{
    // ═══ Tunable constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — the centered title block, the mode panel and the
    // bottom-anchored strips (the CharacterCreationScene chrome language:
    // backdrop + outer frame + card panels + gold headings).
    private const int Margin = 16; // Game1's text margin (the footer/toast insets)

    // The title block (top-anchored, centered): the letter-spaced title, the
    // town subtitle and the ornament divider under it.
    private const int TitleY = 48; // the big title line's y
    private const float TitleScale = 2.4f; // the title's draw scale
    private const int TitleSpacing = 12; // extra px between the title's glyphs
    private const int SubtitleY = 104; // the town subtitle line's y
    private const float SubtitleScale = 0.72f; // the subtitle's draw scale
    private const int DividerY = 136; // the ornament divider's y
    private const int SectionHeaderY = 158; // the load-old section header's y

    // The mode panel (centered; the menu/list/fields live inside it — the
    // panel hugs its content, the top edge fixed across the modes).
    private const int PanelY = 180; // the panel's top edge
    private const int PanelWidth = 800; // the panel width (centered — the
    // CharacterCreationScene width; the 560 ellipsized the load-old rows)
    private const int PanelX = (VirtualScreen.Width - PanelWidth) / 2;
    private const int PanelPad = 22; // the panel's inner padding
    private const int PanelCorner = 24; // the card-border corner size
    private const int ListMaxRows = 8; // the list viewport row cap inside the panel

    // The creation flow's text field (centered inside the panel) + the beat
    // panel's text rows.
    private const int FieldWidth = 480; // the TextInput width
    private const int FieldHeight = 36; // the TextInput height (text vertically centered)
    private const float StepLabelScale = 0.66f; // the "Step x of 3" line's scale
    private const float FieldLabelScale = 0.78f; // the field label's scale

    // The bottom strips: the toast band (stacks upward from its bottom edge,
    // ToastStack's default cap of 3), the footer lines above the hint, and
    // the centered key-hint line.
    private const int ToastBandY = 448; // the toast band's top edge
    private const int ToastBandHeight = 72; // the toast band's height (3 rows)
    private const float FooterScale = 0.6f; // the footer lines' scale
    private const float HintScale = 0.62f; // the key-hint line's scale
    private const int HintY = VirtualScreen.Height - 22; // the key hint's y

    // Copy — the card's verbatim strings + the title dressing (the letter-
    // spaced game title + the pack's town identity line).
    private static string TitleLine => Loc.Get("Title_GameTitle");
    private static string SubtitleLine =>
        Loc.Format("Title_Subtitle", ThemePackRegistry.Current.Town.Name, ThemePackRegistry.Current.Town.Tagline);
    private static string NoCampaignLabel => Loc.Get("Title_ContinueNoCampaign");
    private static string ChronicleBeatLine => Loc.Get("Title_ChronicleBeat");

    // Archive display (D13) — the completed status + the title markers + the
    // one-shot in-town toasts (T2.4).
    private const string CompletedStatus = "completed";
    private static string ContinueCompletedSuffix => Loc.Get("Title_ContinueCompletedSuffix");
    private static string LoadOldReadOnlySuffix => Loc.Get("Title_ReadOnlySuffix");
    private static string ReadOnlyToastText => Loc.Get("Title_ReadOnlyToast");
    private const string StubToastText = "stub arc — no model";

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>
    /// The scene's modes (the card's discretion within the escape table in
    /// the file header). Private — the mode is scene state; the widgets
    /// only ever see rows/text.
    /// </summary>
    private enum TitleMode
    {
        TopMenu,
        LoadOld,
        NameInput,
        SeedInput,
        PackSelect,
        LanguageSelect,
        Beat,
    }

    private readonly TownGame _host;
    private string _rootLine;

    // The T3.2 widgets — every one takes the frame's keyboard EVERY frame
    // (the input contract above); the mode/focus gates what acts.
    private readonly MenuList _topMenu;
    private readonly MenuList _loadOldMenu;
    private readonly MenuList _packMenu;
    private readonly MenuList _languageMenu;
    private readonly ToastStack _toasts;

    // The creation flow's fields — RECREATED on every New-campaign entry
    // (TextInput has no reset; recreating IS the reset). Non-nullable:
    // created in the ctor, so Update/Draw never null-check.
    private TextInput _nameInput;
    private TextInput _seedInput;

    // The row state (Rebuild) — the Continue row's campaign id (null → the
    // dim row) + the footer's campaign count (cached, never read per frame).
    private string? _currentCampaignId;
    private int _campaignCount;

    // The load-old submenu's rows source — rebuilt on every entry (an
    // explicit action; ListCampaigns never throws).
    private IReadOnlyList<CampaignInfo> _campaigns = [];

    // Installed theme packs for the New-campaign picker (manifest `name` is
    // the UI label) + the chosen pack id.
    private IReadOnlyList<ThemePackInfo> _packs = [];
    private string? _selectedPackId;
    private string _selectedLanguageId = CampaignLanguages.English;

    // The creation flow's captured values (the name is non-blank by the
    // time the beat runs; the seed is the confirmed roll or the typed
    // whole number ≥ 0).
    private string _name = "";
    private long _seed;

    private TitleMode _mode = TitleMode.TopMenu;

    // The scene-level edge detection for the modes WITHOUT an input widget
    // (TopMenu / LoadOld / Beat — the menus own their own Up/Down/Enter
    // edges; the Esc/Beat-Enter edges are the scene's).
    private KeyboardState _previousKeyboard = new();

    // The resume resync (the TownScene/LabyrinthScene precedent — M7
    // T4.9): the Settings push raises this flag; Settings' pop key (the
    // Esc cancel / Enter apply) resumes the title on the NEXT frame with
    // that key STILL HELD against the title's frozen _previousKeyboard —
    // a phantom Esc edge would hit the TopMenu's exit (the game closes
    // instead of returning to the title; the TownScene "Esc → town"
    // phantom's shape, on the title side of a pop). The resume frame
    // resyncs the bookkeeping with the live state FIRST, so the held pop
    // key reads as no edge. (The menus keep their OWN bookkeeping:
    // MenuList ignores Esc, and its frozen state already carries the
    // activating Enter's hold — the Enter-apply pop needs no menu-side
    // resync.)
    private bool _resumeResync;

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the DungeonWalkScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;

    // The title art (LoadContent — the T4.1 LoadContent-only contract): the
    // full-window backdrop + the layered card-border art (absent → the
    // gradient placeholder / the procedural border, rule 9).
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// The exit request — set when Escape is edge-detected at the TOP menu
    /// or on the Quit row (the scene owns ALL escape semantics). The host
    /// polls the flag before base.Update and calls Exit. The submenu/input/
    /// beat modes never set it — their Esc backs one level out instead.
    /// </summary>
    public bool ExitRequested { get; private set; }

    /// <param name="host">
    /// The town host — the repository (the --root override / XDG default),
    /// the <see cref="TownGame.TownState"/> the flows load into and the
    /// scene stack the transitions push through.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public TitleScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;
        _rootLine = "";
        _selectedLanguageId = CampaignLanguages.Normalize(_host.Settings.Language);

        // The menus' bounds are re-resolved per mode in Draw (the panel hugs
        // its rows — PanelInterior); the ctor bounds are placeholders
        // overwritten on the first fed frame.
        _topMenu = new MenuList(PanelInterior(1), []);
        _topMenu.Activated += OnTopMenuActivated;

        _loadOldMenu = new MenuList(PanelInterior(1), []);
        _loadOldMenu.Activated += OnLoadOldActivated;

        _packMenu = new MenuList(PanelInterior(1), []);
        _packMenu.Activated += OnPackActivated;

        _languageMenu = new MenuList(
            PanelInterior(1),
            CampaignLanguages.All.Select(language => new MenuRow(Loc.LanguageName(language.Id))).ToList());
        _languageMenu.Activated += OnLanguageActivated;

        _toasts = new ToastStack(
            new Rectangle(Margin, ToastBandY, VirtualScreen.Width - 2 * Margin, ToastBandHeight));

        _nameInput = new TextInput(FieldBounds(PanelY + 66));
        _nameInput.Confirmed += OnNameConfirmed;
        _nameInput.Cancelled += OnNameCancelled;

        _seedInput = new TextInput(FieldBounds(PanelY + 66), RollSeedText());
        _seedInput.Confirmed += OnSeedConfirmed;
        _seedInput.Cancelled += OnSeedCancelled;

        // The initial row state — the file reads happen HERE (the ctor runs
        // before the window opens, the DungeonWalkScene precedent).
        Rebuild();
    }

    /// <summary>
    /// Re-resolves the row state: the Continue row (the campaigns/current
    /// pointer + the five campaign files must ALL read — any failure dims
    /// the row, which navigation skips; a completed campaign appends
    /// " · completed" and STAYS enabled for a read-only archive load, D13)
    /// and the footer's campaign count. Called from the ctor (the initial
    /// state) and from <see cref="TownGame.ReturnToTitle"/> after the M6
    /// epilogue (T2.2 — the title resumes above town; §5.1 "player may
    /// start a new one immediately"). Every read happens HERE (an explicit
    /// action), never per frame.
    /// </summary>
    public void Rebuild()
    {
        _rootLine = Loc.Format("Title_SaveRoot", _host.Repository.Root);
        _currentCampaignId = null;
        string continueLabel = NoCampaignLabel;
        bool continueEnabled = false;

        try
        {
            string? currentId = _host.Repository.ReadCurrentCampaign();
            if (currentId is not null)
            {
                CampaignMeta meta = _host.Repository.ReadCampaignMeta(currentId);

                // Validate-only reads — the card's rule ("try ReadCampaignMeta
                // (+ the other four reads) — ALL readable → enabled"); the
                // Continue handler re-reads all five fresh on Enter (M4 T3.1 /
                // D12 — the arc joins the validation set, so the row mirrors
                // the full all-or-nothing load).
                _ = _host.Repository.ReadParty(currentId);
                _ = _host.Repository.ReadInventory(currentId);
                _ = _host.Repository.ReadWorld(currentId);
                _ = _host.Repository.ReadArc(currentId);

                _currentCampaignId = currentId;
                continueLabel = Loc.Format("Title_ContinueRow", meta.Name, meta.Day);
                if (string.Equals(meta.Status, CompletedStatus, StringComparison.Ordinal))
                {
                    continueLabel += ContinueCompletedSuffix; // read-only archive, row stays enabled
                }

                continueEnabled = true;
            }
        }
        catch (Exception)
        {
            // Missing pointer target / unreadable or corrupt files → the dim
            // row (the card: ANY read fails → "Continue — no campaign").
            _currentCampaignId = null;
            continueLabel = NoCampaignLabel;
            continueEnabled = false;
        }

        // The Rows setter revalidates the selection silently (a dimmed
        // Continue falls the selection back to the first selectable row).
        _topMenu.Rows =
        [
            new MenuRow(continueLabel, Dim: !continueEnabled),
            new MenuRow(Loc.Get("Title_LoadOldCampaign")),
            new MenuRow(Loc.Get("Title_NewCampaign")),
            new MenuRow(Loc.Get("Title_Settings")),
            new MenuRow(Loc.Get("Title_Quit")),
        ];

        // Refresh the language picker labels for the active UI culture.
        _languageMenu.Rows =
            CampaignLanguages.All.Select(language => new MenuRow(Loc.LanguageName(language.Id))).ToList();

        // The footer's campaign count (D10's stand-in) — cached HERE, never
        // read per frame. ListCampaigns never throws (a missing campaigns/
        // dir lists empty).
        _campaignCount = _host.Repository.ListCampaigns().Count;

        // Resync the edge bookkeeping with the LIVE keyboard state (T3.3's
        // placeholder-pop resync): a key held at window open or at the M6
        // ReturnToTitle->Rebuild resync would otherwise read as a fresh press
        // edge against the empty initial bookkeeping on the first fed frame.
        _previousKeyboard = Keyboard.GetState();
    }

    /// <summary>
    /// Creates the single 1×1 white texture every widget fill/border tints
    /// from (the DungeonWalkScene pattern — no per-frame texture creation) +
    /// loads the title art through the host's ONE AssetLoader (the T4.1
    /// LoadContent-only contract): the full-window backdrop + the layered
    /// card-border art. Absent files degrade to the gradient placeholder /
    /// the procedural border (rule 9 — the Missing record is the evidence).
    /// The host provides the shared SpriteBatch + Dialogue font.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        _backdrop = TownChrome.LoadBackdrop(_host.Assets, TownChrome.TitleBackdropPath);
        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>
    /// One frame of scene logic — no file IO (the threading contract). Both
    /// menus take the frame's keyboard EVERY frame (the load-old menu
    /// FIRST — a mode switch inside the top menu's Enter handler can't leak
    /// the frame's keys into the other menu's edge detection, and the
    /// activation handlers are mode-gated below); the input modes feed the
    /// UNFOCUSED text field first (bookkeeping-only), then the focused one.
    /// The Esc/Beat-Enter edges are the scene's (the menus own their own
    /// Up/Down/Enter edges), evaluated against the mode at frame START (the
    /// snapshot in the body — a menu activation switching the mode
    /// mid-frame can't leak its activating key into the new mode's edges).
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            // The pop frame (Settings' Esc cancel / Enter apply): resync
            // BEFORE edge detection — the held pop key may still be down;
            // against the frozen bookkeeping it would read as a fresh
            // title Esc (the game exits instead of returning to the title).
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        // The mode at frame start owns this frame's scene-level edges: the
        // menu feeds below can switch the mode mid-frame (the pack menu's
        // Enter lands on the Beat), and the NEW mode's edges must not see
        // the activating key's edge on that same frame — the scene-level
        // bookkeeping has no per-mode seed like TextInput's, so the held
        // Enter would phantom-confirm the beat (WriteChronicle on the
        // activation frame; the card wants an explicit second Enter). The
        // snapshot keeps every transition's edges on the frame pressed.
        TitleMode modeAtFrameStart = _mode;

        _loadOldMenu.Update(keyboard);
        // Feed the language menu BEFORE the pack menu: OnPackActivated
        // switches the mode to LanguageSelect inside _packMenu.Update, so a
        // later-fed language menu would see the still-held Enter as a fresh
        // edge and phantom-pick the highlighted language. Fed first, it
        // records this frame's Enter while the mode gate still rejects it.
        _languageMenu.Update(keyboard);
        _packMenu.Update(keyboard);
        _topMenu.Update(keyboard);

        switch (modeAtFrameStart)
        {
            case TitleMode.TopMenu:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    ExitRequested = true; // the top level exits (the scene owns escape)
                }

                break;

            case TitleMode.LoadOld:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(TitleMode.TopMenu); // one level back
                }

                break;

            case TitleMode.PackSelect:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    _nameInput.Focused = false;
                    _seedInput.Focused = true;
                    SetMode(TitleMode.SeedInput);
                }

                break;

            case TitleMode.LanguageSelect:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(TitleMode.PackSelect);
                }

                break;

            case TitleMode.NameInput:
            case TitleMode.SeedInput:
                // The unfocused field first (it ignores input but refreshes
                // its edge bookkeeping — the TextInput contract), then the
                // focused one: a mode switch inside the focused field's
                // Update (name confirm → seed) can't leak the frame's
                // Enter into the other field's edge detection. (A field born
                // mid-flow seeds itself on its first fed frame — see
                // TextInput.Update — so the activating Enter can't phantom-
                // confirm the blank name either.)
                if (_nameInput.Focused)
                {
                    _seedInput.Update(keyboard);
                    _nameInput.Update(keyboard);
                }
                else
                {
                    _nameInput.Update(keyboard);
                    _seedInput.Update(keyboard);
                }

                break;

            case TitleMode.Beat:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Enter))
                {
                    WriteChronicle();
                }
                else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(TitleMode.TopMenu); // the beat backs out, nothing written
                }

                break;
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// One frame of scene rendering — clear + the backdrop + the outer frame
    /// + the title block + the mode content (the card panel around the
    /// menu/list/fields) + the toast band + the footer + the centered key
    /// hint, ONE Begin/End per frame (the POC-2 pattern — the
    /// CharacterCreationScene chrome language). Mirrors Game1's font
    /// degradation: no font → cleared screen, no text (the failure was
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

        // The title dressing: the full-window backdrop + tint + vignette
        // (absent → the gradient placeholder), the outer card frame and the
        // title block (the letter-spaced game title + the town subtitle +
        // the ornament divider).
        TownChrome.DrawBackdrop(batch, _whiteTexture, _backdrop);
        TownChrome.DrawOuterFrame(batch, _whiteTexture, _cardArt);
        DrawTitleBlock(ctx);

        switch (_mode)
        {
            case TitleMode.TopMenu:
                DrawListMode(ctx, _topMenu);
                break;

            case TitleMode.LoadOld:
                DrawLoadOldList(ctx);
                break;

            case TitleMode.NameInput:
                DrawInputMode(ctx, _nameInput, Loc.Get("Title_StepName"), Loc.Get("Title_FieldCampaignName"));
                break;

            case TitleMode.SeedInput:
                DrawInputMode(ctx, _seedInput, Loc.Get("Title_StepSeed"), Loc.Get("Title_FieldSeed"));
                break;

            case TitleMode.PackSelect:
                DrawPackSelect(ctx);
                break;

            case TitleMode.LanguageSelect:
                DrawLanguageSelect(ctx);
                break;

            case TitleMode.Beat:
                DrawBeat(ctx);
                break;
        }

        DrawToasts(ctx);
        DrawFooter(ctx);
        GothicUi.DrawKeyHint(
            batch, font, HintText(_mode),
            new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height), HintY, HintScale);
        batch.End();
    }

    /// <summary>
    /// The mode switch in one step (the hint line is derived from the mode
    /// at draw time — the keys are spelled by letter; the arrows ↑/↓ are NOT
    /// inside the Dialogue font's regions, "·" is).
    /// </summary>
    private void SetMode(TitleMode mode)
    {
        _mode = mode;
    }

    /// <summary>The per-mode hint line (the card's example shape).</summary>
    private static string HintText(TitleMode mode) => mode switch
    {
        TitleMode.TopMenu => Loc.Get("Title_HintTopMenu"),
        TitleMode.LoadOld => Loc.Get("Title_HintLoadOld"),
        TitleMode.NameInput => Loc.Get("Title_HintName"),
        TitleMode.SeedInput => Loc.Get("Title_HintSeed"),
        TitleMode.PackSelect => Loc.Get("Title_HintPack"),
        TitleMode.LanguageSelect => Loc.Get("Title_HintLanguage"),
        TitleMode.Beat => Loc.Get("Title_HintBeat"),
        _ => "",
    };

    /// <summary>
    /// The top menu's activation (mode-gated — the menu is fed every frame
    /// but acts only in its mode): 0 Continue, 1 Load old, 2 New campaign,
    /// 3 Settings (M7 T4.9 / D11 — pushes <see cref="SettingsScene"/>),
    /// 4 Quit (§5.1 order). A dim Continue row never raises this (the
    /// widget skips dim rows) — the null guard is defensive only. Continue
    /// delegates to <see cref="TownGame.TryLoadCampaign"/> (the host's single
    /// loader since T2.2 — all-or-nothing five-file read + the
    /// <see cref="QuestOps.EvaluateQuests"/> refresh); a completed campaign
    /// loads read-only with the D13 one-shot toast in town.
    /// </summary>
    private void OnTopMenuActivated(int index)
    {
        if (_mode != TitleMode.TopMenu)
        {
            return; // the inactive menu never acts
        }

        switch (index)
        {
            case 0: // Continue
                if (_currentCampaignId is null)
                {
                    return; // defensive — the dim row never activates
                }

                if (_host.TryLoadCampaign(_currentCampaignId, out string? error))
                {
                    bool completed = IsCompleted(_host.TownState.Meta);
                    PushTown(completed ? ReadOnlyToastText : null);
                }
                else
                {
                    _toasts.Add(Loc.Format("Title_LoadFailed", error));
                }

                break;

            case 1: // Load old campaign…
                EnterLoadOld();
                break;

            case 2: // New campaign…
                EnterNewCampaign();
                break;

            case 3: // Settings (M7 T4.9 / D11 — the backend/GPU picker)
                _resumeResync = true; // raised before the push (the pop frame resyncs — the field doc)
                _host.PushScene(new SettingsScene(_host));
                break;

            case 4: // Quit
                ExitRequested = true;
                break;
        }
    }

    /// <summary>
    /// The load-old submenu's activation (mode-gated): the pointer flip +
    /// the host's five-file load (<see cref="TownGame.TryLoadCampaign"/>,
    /// T2.2), then the town hub push. A completed campaign loads read-only
    /// with the D13 one-shot toast. A row whose
    /// files fail to read after SetCurrentCampaign → an error toast, stay
    /// in the submenu (defensive — ListCampaigns already skips corrupt
    /// metas, so only party/inventory/world/arc could still be corrupt
    /// here).
    /// </summary>
    private void OnLoadOldActivated(int index)
    {
        if (_mode != TitleMode.LoadOld)
        {
            return; // the inactive menu never acts
        }

        if (index < 0 || index >= _campaigns.Count)
        {
            return; // defensive — the rows mirror _campaigns
        }

        CampaignInfo info = _campaigns[index];
        try
        {
            _host.Repository.SetCurrentCampaign(info.Id);
        }
        catch (Exception ex)
        {
            _toasts.Add(Loc.Format("Title_LoadFailed", ex.Message));
            return;
        }

        if (_host.TryLoadCampaign(info.Id, out string? error))
        {
            bool completed = IsCompleted(_host.TownState.Meta);
            PushTown(completed ? ReadOnlyToastText : null);
        }
        else
        {
            _toasts.Add(Loc.Format("Title_LoadFailed", error));
        }
    }

    /// <summary>
    /// Enters the load-old submenu: the rows are rebuilt on EVERY entry
    /// (an explicit action — the file read happens here, never per frame)
    /// and the selection resets to the first row (the every-frame feed
    /// drifts the inactive menu's selection cosmetically).
    /// </summary>
    private void EnterLoadOld()
    {
        IReadOnlyList<CampaignInfo> campaigns = _host.Repository.ListCampaigns();
        _campaigns = campaigns;

        var rows = new List<MenuRow>(campaigns.Count);
        foreach (CampaignInfo info in campaigns)
        {
            // The card's exact row format — the "~" prefixes the floored
            // active-average (CampaignInfo.PartyAvgLevel); D13 appends
            // " · read-only" right after the status for completed campaigns.
            bool isCompleted = string.Equals(info.Status, CompletedStatus, StringComparison.Ordinal);
            string readOnlySuffix = isCompleted ? LoadOldReadOnlySuffix : "";
            rows.Add(new MenuRow(
                Loc.Format("Title_LoadOldRow", info.Name, info.Day, info.Status, readOnlySuffix, info.PartyAvgLevel)));
        }

        _loadOldMenu.Rows = rows;
        _loadOldMenu.Select(0); // normalize the selection on entry
        SetMode(TitleMode.LoadOld);
    }

    /// <summary>
    /// Enters the New-campaign flow: BOTH text fields are recreated (a
    /// fresh entry resets them — TextInput has no reset method; the seed
    /// field carries a FRESH random roll as its pre-fill) and the name
    /// field takes focus.
    /// </summary>
    private void EnterNewCampaign()
    {
        _nameInput = new TextInput(FieldBounds(PanelY + 66));
        _nameInput.Confirmed += OnNameConfirmed;
        _nameInput.Cancelled += OnNameCancelled;

        _seedInput = new TextInput(FieldBounds(PanelY + 66), RollSeedText());
        _seedInput.Confirmed += OnSeedConfirmed;
        _seedInput.Cancelled += OnSeedCancelled;

        _nameInput.Focused = true;
        _seedInput.Focused = false;
        _selectedPackId = null;
        _selectedLanguageId = CampaignLanguages.Normalize(_host.Settings.Language);
        SetMode(TitleMode.NameInput);
    }

    /// <summary>
    /// Rolls a fresh random campaign seed (non-negative int range — the
    /// campaign id stays a clean 8 hex digits). Creation-time entropy
    /// ONLY: every gameplay RNG derives from the resolved seed
    /// (SeededRng's contract — no wall clock inside gameplay).
    /// </summary>
    private static long RollSeed() => Random.Shared.Next();

    /// <summary>The roll as the seed field's pre-fill text (invariant digits).</summary>
    private static string RollSeedText() => RollSeed().ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The name confirm: non-blank required — an empty/whitespace Enter
    /// re-prompts (the card's rule; the widget does not validate). A valid
    /// name advances to the seed step.
    /// </summary>
    private void OnNameConfirmed(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _toasts.Add(Loc.Get("Title_NameRequired"));
            return;
        }

        _name = value.Trim();
        _nameInput.Focused = false;
        _seedInput.Focused = true;
        SetMode(TitleMode.SeedInput);
    }

    /// <summary>The name cancel: Esc backs one level — the top menu (the
    /// fields are recreated on the next entry).</summary>
    private void OnNameCancelled() => SetMode(TitleMode.TopMenu);

    /// <summary>
    /// The seed confirm: Enter on the pre-filled roll keeps it (the
    /// widget's replace-by-default selection means a typed digit overwrites
    /// the roll); a blank buffer re-rolls a fresh random seed; a typed
    /// value must parse as a whole number ≥ 0 — anything else re-prompts
    /// with a toast (the factory rejects negative seeds, so the check
    /// keeps the error out of the generation worker).
    /// </summary>
    private void OnSeedConfirmed(string value)
    {
        string text = value.Trim();
        if (text.Length == 0)
        {
            _seed = RollSeed();
            EnterPackSelect();
            return;
        }

        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long seed))
        {
            _toasts.Add(Loc.Get("Title_SeedInvalid"));
            return;
        }

        _seed = seed;
        EnterPackSelect();
    }

    /// <summary>Loads the installed packs list (explicit action) and enters the picker.</summary>
    private void EnterPackSelect()
    {
        _packs = _host.ThemeStore.List();
        var rows = _packs.Select(p => new MenuRow(p.Name)).ToList();
        if (rows.Count == 0)
        {
            _toasts.Add(Loc.Get("Title_NoThemePacks"));
            SetMode(TitleMode.SeedInput);
            return;
        }

        _packMenu.Rows = rows;
        int selectedIndex = 0;
        if (_selectedPackId is not null)
        {
            int existing = _packs.ToList().FindIndex(p => p.Id == _selectedPackId);
            if (existing >= 0) selectedIndex = existing;
        }
        else
        {
            string current = ThemePackRegistry.Current.Id;
            int currentIndex = _packs.ToList().FindIndex(p => p.Id == current);
            if (currentIndex >= 0) selectedIndex = currentIndex;
        }
        _packMenu.Select(selectedIndex);
        SetMode(TitleMode.PackSelect);
    }

    private void OnPackActivated(int index)
    {
        if (_mode != TitleMode.PackSelect || index < 0 || index >= _packs.Count)
        {
            return;
        }

        _selectedPackId = _packs[index].Id;
        EnterLanguageSelect();
    }

    /// <summary>Enters the language picker with the current selection highlighted.</summary>
    private void EnterLanguageSelect()
    {
        int selectedIndex = 0;
        for (int i = 0; i < CampaignLanguages.All.Count; i++)
        {
            if (string.Equals(CampaignLanguages.All[i].Id, _selectedLanguageId, StringComparison.Ordinal))
            {
                selectedIndex = i;
                break;
            }
        }

        _languageMenu.Select(selectedIndex);
        SetMode(TitleMode.LanguageSelect);
    }

    private void OnLanguageActivated(int index)
    {
        if (_mode != TitleMode.LanguageSelect || index < 0 || index >= CampaignLanguages.All.Count)
        {
            return;
        }

        _selectedLanguageId = CampaignLanguages.All[index].Id;
        SetMode(TitleMode.Beat);
    }

    private string? SelectedPackName() =>
        _selectedPackId is null
            ? null
            : _packs.FirstOrDefault(p => p.Id == _selectedPackId)?.Name;

    private string SelectedLanguageName() =>
        Loc.LanguageName(_selectedLanguageId);

    /// <summary>The seed cancel: Esc backs one level — the name field
    /// (the typed text is gone; the fields were recreated on entry, so
    /// the next entry re-rolls the seed).</summary>
    private void OnSeedCancelled()
    {
        _nameInput.Focused = true;
        _seedInput.Focused = false;
        _selectedPackId = null;
        SetMode(TitleMode.NameInput);
    }

    /// <summary>
    /// The beat's Enter: the §5.1 "Chronicler generation" step, routed by
    /// D3's switching rule (<see cref="RaonRuntimeConfig.ResolveArcMode"/>):
    /// <c>stub</c>, or <c>auto</c> with <c>LLMRPG_BACKEND=canned</c> → the
    /// synchronous M2 stub fast path (<see cref="CampaignFactory.Create"/>
    /// with the stub arc — <see cref="LlmRpg.Core.Story.StubArcGenerator"/>)
    /// plus the "stub arc — no model" toast in town; <c>chronicler</c>, or
    /// <c>auto</c> with a model-capable backend → push <see
    /// cref="CampaignLoadingScene"/> (T2.3 — background thread-pool
    /// generation, D14) after resetting to the top menu so a real failure
    /// (which pops the loading scene and calls onError → <c>_toasts.Add</c>)
    /// reveals the title on its top menu.
    /// Documented choices: the confirmed seed (the accepted roll or the
    /// typed whole number) flows into the generation request AND
    /// CampaignOptions.Seed (the factory's procedural generation); Repo =
    /// the HOST's repository (the --root override / XDG default — never a
    /// fresh XDG-default repo); Arc null (the loading scene supplies the
    /// generated arc + script).
    /// On stub success the pointer + files are already on disk (Create sets
    /// the pointer LAST) — load via <see cref="TownGame.TryLoadCampaign"/>
    /// and push the town hub. On failure: a toast back at the top menu with
    /// the message, state unchanged (TownState still holds the previous
    /// campaign, if any).
    /// </summary>
    private void WriteChronicle()
    {
        ThemePack? selected = null;
        if (_selectedPackId is not null)
        {
            if (!_host.ThemeStore.TryLoad(_selectedPackId, out selected, out string? packError) || selected is null)
            {
                _toasts.Add(Loc.Format("Title_ThemePackFailed", packError));
                EnterPackSelect();
                return;
            }
        }
        selected ??= ThemePackRegistry.Current;
        ThemePackRegistry.Set(selected);

        // Keep the host's ONE AssetLoader in sync with the registry (the
        // ActivateThemePack pairing) — the loading scene's LoadContent and
        // the town push below resolve art against the selected pack's root.
        _host.Assets.Root = selected.AssetsRoot;

        // New campaigns always run the multi-phase LLM generation behind the
        // loading scene; failures are displayed there and quit.
        SetMode(TitleMode.TopMenu);
        _host.PushScene(new CampaignLoadingScene(
            _host, _name, _seed, selected, onError: message => _toasts.Add(message),
            language: _selectedLanguageId));
    }

    /// <summary>
    /// True when the loaded campaign's meta status is the read-only archive
    /// status (D13: "completed" — ordinal, null-safe via
    /// <see cref="string.Equals(string, string?, StringComparison)"/>).
    /// </summary>
    private static bool IsCompleted(CampaignMeta? meta) =>
        string.Equals(meta?.Status, CompletedStatus, StringComparison.Ordinal);

    /// <summary>
    /// The post-create/load transition: the title RESETS to its top menu
    /// and PUSHES the town hub (T4.1's TownScene) onto the host's stack
    /// (the title stays below; the hub's Esc autosaves + exits the game,
    /// while the M6 epilogue returns here via <see
    /// cref="TownGame.ReturnToTitle"/> — §5.1 "player may start a new one
    /// immediately"). <paramref name="initialToast"/> is the one-shot
    /// transition note carried into <see cref="TownScene"/> (read-only
    /// archive D13 / forced stub D3) — visible because the host draws only
    /// the top scene. NO Autosave — nothing mutated yet (T6.1 wires the
    /// triggers).
    /// </summary>
    /// <param name="initialToast">One-shot toast shown once in town, or null.</param>
    private void PushTown(string? initialToast = null)
    {
        SetMode(TitleMode.TopMenu);
        _host.PushScene(new TownScene(_host, initialToast));
    }

    /// <summary>
    /// The load-old submenu: the section header + the rows inside the card
    /// panel, or the empty-list line (defensive — the flow always has a way
    /// out): one centered muted line inside the panel.
    /// </summary>
    private void DrawLoadOldList(UiRenderContext ctx)
    {
        DrawSectionHeader(ctx, Loc.Get("Title_LoadOldHeader"));

        if (_campaigns.Count == 0)
        {
            int height = ctx.Font.LineSpacing + 2 * PanelPad; // one row's worth of space
            DrawPanel(ctx, height);

            string empty = Loc.Get("Title_NoCampaigns");
            float w = ctx.Font.MeasureString(empty).X;
            ctx.Batch.DrawString(
                ctx.Font, empty, new Vector2((VirtualScreen.Width - w) / 2f, PanelY + PanelPad),
                GothicUi.MutedText);
            return;
        }

        DrawListMode(ctx, _loadOldMenu);
    }

    /// <summary>
    /// The chronicle beat (the card's shape: the §5.1 line, verbatim,
    /// centered — the beat is the explicit Enter pause before the D3
    /// routing; the chronicler path's real loading screen is
    /// <see cref="CampaignLoadingScene"/>, pushed on Enter; no timers).
    /// Dressed as a card panel: the shadowed gold chronicle line + the
    /// selected pack's name under it.
    /// </summary>
    private void DrawBeat(UiRenderContext ctx)
    {
        const float beatScale = 0.9f;
        const float themeScale = 0.7f;

        float beatH = ctx.Font.LineSpacing * beatScale;
        float themeH = ctx.Font.LineSpacing * themeScale;
        string? packName = SelectedPackName();
        int metaLines = packName is null ? 1 : 2;
        int height = 26 + (int)Math.Ceiling(beatH) + 8
            + metaLines * ((int)Math.Ceiling(themeH) + 4) + 18;
        DrawPanel(ctx, height);

        string beatLine = ChronicleBeatLine;
        float w = ctx.Font.MeasureString(beatLine).X * beatScale;
        float x = (VirtualScreen.Width - w) / 2f;
        float y = PanelY + 26;
        ctx.Batch.DrawString(
            ctx.Font, beatLine, new Vector2(x + 2, y + 2), Color.Black * 0.7f,
            0f, Vector2.Zero, beatScale, SpriteEffects.None, 0f);
        ctx.Batch.DrawString(
            ctx.Font, beatLine, new Vector2(x, y), GothicUi.GoldBright,
            0f, Vector2.Zero, beatScale, SpriteEffects.None, 0f);

        float metaY = y + beatH + 8;
        if (packName is not null)
        {
            DrawCenteredScaled(ctx, Loc.Format("Title_ThemeMeta", packName), metaY, themeScale, GothicUi.MutedText);
            metaY += themeH + 4;
        }

        DrawCenteredScaled(ctx, Loc.Format("Title_LanguageMeta", SelectedLanguageName()), metaY, themeScale, GothicUi.MutedText);
    }

    /// <summary>
    /// The footer: two muted scaled lines above the key hint — the resolved
    /// save root (cached from the ctor) + the campaign count (cached on
    /// Rebuild — no per-frame IO). The pre-T4.9 stand-in's info, kept as
    /// the screen's quick reference now that the Settings row exists
    /// (M7 T4.9 / D11).
    /// </summary>
    private void DrawFooter(UiRenderContext ctx)
    {
        float lineH = ctx.Font.LineSpacing * FooterScale + 3;
        float countY = HintY - lineH - 2;
        float rootY = countY - lineH - 2;

        ctx.Batch.DrawString(
            ctx.Font, _rootLine, new Vector2(Margin, rootY), GothicUi.MutedText,
            0f, Vector2.Zero, FooterScale, SpriteEffects.None, 0f);
        ctx.Batch.DrawString(
            ctx.Font, Loc.Format("Title_CampaignCount", _campaignCount), new Vector2(Margin, countY), GothicUi.MutedText,
            0f, Vector2.Zero, FooterScale, SpriteEffects.None, 0f);
    }

    // ═══ The title dressing + the mode-panel chrome (the M-art pass) ═══

    /// <summary>
    /// The title block: the letter-spaced game title (shadowed gold — the
    /// GothicUi heading language: uppercase + scaled + shadowed monospace),
    /// the town subtitle (the pack's identity line) under it and the
    /// ornament divider (two gold rules flanking a center diamond).
    /// </summary>
    private void DrawTitleBlock(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;

        // Monospace: one glyph measure drives the per-char advance.
        float charWidth = font.MeasureString("M").X * TitleScale;
        float titleWidth = charWidth * TitleLine.Length + TitleSpacing * (TitleLine.Length - 1);
        float titleX = (VirtualScreen.Width - titleWidth) / 2f;

        DrawSpacedTitle(ctx, titleX, TitleY, Color.Black * 0.75f, new Vector2(2, 2)); // the shadow pass
        DrawSpacedTitle(ctx, titleX, TitleY, GothicUi.GoldBright, Vector2.Zero);

        DrawCenteredScaled(ctx, SubtitleLine, SubtitleY, SubtitleScale, GothicUi.GoldMid);
        DrawDivider(ctx);
    }

    /// <summary>
    /// One pass of the letter-spaced title: every glyph drawn at the fixed
    /// scale with <see cref="TitleSpacing"/> extra px between glyphs.
    /// </summary>
    private static void DrawSpacedTitle(UiRenderContext ctx, float x, float y, Color color, Vector2 offset)
    {
        SpriteFont font = ctx.Font;
        float cursor = x + offset.X;
        foreach (char c in TitleLine)
        {
            ctx.Batch.DrawString(
                font, c.ToString(), new Vector2(cursor, y + offset.Y), color,
                0f, Vector2.Zero, TitleScale, SpriteEffects.None, 0f);
            cursor += font.MeasureString(c.ToString()).X * TitleScale + TitleSpacing;
        }
    }

    /// <summary>
    /// The ornament divider under the subtitle: two dim gold rules flanking
    /// the center diamond (the 1×1 pixel scaled to a small square and
    /// rotated 45° around its center).
    /// </summary>
    private static void DrawDivider(UiRenderContext ctx)
    {
        const int lineLength = 140;
        const int halfGap = 14; // the gap each side leaves around the diamond
        int cx = VirtualScreen.Width / 2;
        Color line = GothicUi.GoldMid * 0.5f;

        ctx.Batch.Draw(ctx.Pixel, new Rectangle(cx - halfGap - lineLength, DividerY, lineLength, 1), line);
        ctx.Batch.Draw(ctx.Pixel, new Rectangle(cx + halfGap, DividerY, lineLength, 1), line);
        ctx.Batch.Draw(
            ctx.Pixel, new Vector2(cx, DividerY), null, GothicUi.GoldMid,
            MathF.PI / 4f, new Vector2(0.5f), new Vector2(7f), SpriteEffects.None, 0f);
    }

    /// <summary>
    /// The card panel around the mode content (the TownChrome card-panel
    /// chrome — dark translucent fill + the styled border, the procedural
    /// fallback when the border art is absent, rule 9).
    /// </summary>
    private void DrawPanel(UiRenderContext ctx, int height)
    {
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(PanelX, PanelY, PanelWidth, height),
            inflate: 0, corner: PanelCorner);
    }

    /// <summary>The panel's interior rectangle (the padding inset) for a given content height.</summary>
    private static Rectangle PanelInterior(int height) =>
        new(PanelX + PanelPad, PanelY + PanelPad, PanelWidth - 2 * PanelPad, height);

    /// <summary>The creation field's centered rectangle at a given y.</summary>
    private static Rectangle FieldBounds(int y) =>
        new((VirtualScreen.Width - FieldWidth) / 2, y, FieldWidth, FieldHeight);

    /// <summary>
    /// A menu/list mode: the panel hugging the rows (the viewport capped at
    /// <see cref="ListMaxRows"/> — the list scrolls past it), the list's
    /// bounds re-resolved into the panel interior, then the list itself.
    /// </summary>
    private void DrawListMode(UiRenderContext ctx, MenuList menu)
    {
        float band = ctx.Font.LineSpacing + 2; // the MenuList row height
        int rows = Math.Min(Math.Max(1, menu.Rows.Count), ListMaxRows);
        int height = (int)Math.Ceiling(rows * band) + 2 * PanelPad;

        DrawPanel(ctx, height);
        menu.Bounds = PanelInterior(height - 2 * PanelPad);
        menu.Draw(ctx);
    }

    /// <summary>
    /// A creation-flow step (name / seed): the panel with the step label
    /// (GoldMid) + the field label (Ivory), centered — the
    /// CharacterCreationScene label language — and the text field below.
    /// </summary>
    private void DrawInputMode(UiRenderContext ctx, TextInput field, string stepLabel, string fieldLabel)
    {
        int height = 66 + FieldHeight + PanelPad;
        DrawPanel(ctx, height);

        DrawCenteredScaled(ctx, stepLabel, PanelY + 16, StepLabelScale, GothicUi.GoldMid);
        DrawCenteredScaled(ctx, fieldLabel, PanelY + 42, FieldLabelScale, GothicUi.Ivory);

        field.Bounds = FieldBounds(PanelY + 66);
        field.Draw(ctx);
    }

    /// <summary>
    /// The theme-pack picker step: the step label + the "Theme pack:" label
    /// + the pack menu inside the panel (the rows capped at
    /// <see cref="ListMaxRows"/> — the list scrolls past it).
    /// </summary>
    private void DrawPackSelect(UiRenderContext ctx)
    {
        float band = ctx.Font.LineSpacing + 2;
        int rows = Math.Min(Math.Max(1, _packs.Count), ListMaxRows);
        int height = 66 + (int)Math.Ceiling(rows * band) + PanelPad;
        DrawPanel(ctx, height);

        DrawCenteredScaled(ctx, Loc.Get("Title_StepTheme"), PanelY + 16, StepLabelScale, GothicUi.GoldMid);
        DrawCenteredScaled(ctx, Loc.Get("Title_FieldThemePack"), PanelY + 42, FieldLabelScale, GothicUi.Ivory);

        _packMenu.Bounds = new Rectangle(
            PanelX + PanelPad, PanelY + 66,
            PanelWidth - 2 * PanelPad, height - 66 - PanelPad);
        _packMenu.Draw(ctx);
    }

    /// <summary>
    /// The generation-language picker step: the step label + the "Language:"
    /// label + the language menu inside the panel (English, Japanese, Chinese
    /// Simplified, Spanish, French, German).
    /// </summary>
    private void DrawLanguageSelect(UiRenderContext ctx)
    {
        float band = ctx.Font.LineSpacing + 2;
        int rows = Math.Min(Math.Max(1, CampaignLanguages.All.Count), ListMaxRows);
        int height = 66 + (int)Math.Ceiling(rows * band) + PanelPad;
        DrawPanel(ctx, height);

        DrawCenteredScaled(ctx, Loc.Get("Title_StepLanguage"), PanelY + 16, StepLabelScale, GothicUi.GoldMid);
        DrawCenteredScaled(ctx, Loc.Get("Title_FieldLanguage"), PanelY + 42, FieldLabelScale, GothicUi.Ivory);

        _languageMenu.Bounds = new Rectangle(
            PanelX + PanelPad, PanelY + 66,
            PanelWidth - 2 * PanelPad, height - 66 - PanelPad);
        _languageMenu.Draw(ctx);
    }

    /// <summary>The load-old section header above the panel (GoldMid, centered).</summary>
    private static void DrawSectionHeader(UiRenderContext ctx, string header) =>
        DrawCenteredScaled(ctx, header, SectionHeaderY, 0.7f, GothicUi.GoldMid);

    /// <summary>One centered scaled draw (the shadowless heading/label language).</summary>
    private static void DrawCenteredScaled(UiRenderContext ctx, string text, float y, float scale, Color color)
    {
        float w = ctx.Font.MeasureString(text).X * scale;
        ctx.Batch.DrawString(
            ctx.Font, text, new Vector2((VirtualScreen.Width - w) / 2f, y), color,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    /// <summary>
    /// The toast band: a subtle dark fill under the stack keeps the text
    /// readable over the backdrop art (the TownScene identity-strip
    /// precedent); nothing is drawn when the stack is empty.
    /// </summary>
    private void DrawToasts(UiRenderContext ctx)
    {
        if (_toasts.Count == 0)
        {
            return;
        }

        ctx.Batch.Draw(ctx.Pixel, _toasts.Bounds, new Color(8, 10, 14) * 0.42f);
        _toasts.Draw(ctx);
    }
}
