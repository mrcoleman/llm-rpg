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

// Title screen: Continue / Load old / New campaign / Settings / Quit.
// Continue is enabled only when the current pointer and all five campaign
// files read; a completed campaign stays enabled (read-only archive).
// New campaign flows name -> seed -> pack -> language -> beat, then
// CampaignLoadingScene generates and pushes town. Esc is mode-aware
// (back one level; top level exits). All widgets are fed every frame so
// a held key cannot phantom-activate a newly focused widget; the
// Settings push raises _resumeResync for the same reason on pop.
// File reads happen in the ctor/Rebuild or on explicit actions only.

/// <summary>
/// Title screen: Continue, Load old, New campaign (name/seed/pack/
/// language/beat), Settings, Quit. Completed campaigns load read-only.
/// </summary>
public sealed class TitleScene : ITownScene
{
    // Layout constants (1024x576 virtual canvas).

    private const int Margin = 16;

    // Title block (centered).
    private const int TitleY = 48;
    private const float TitleScale = 2.4f;
    private const int TitleSpacing = 12;
    private const int SubtitleY = 104;
    private const float SubtitleScale = 0.72f;
    private const int DividerY = 136;
    private const int SectionHeaderY = 158;

    // Mode panel (centered; hugs its content).
    private const int PanelY = 180;
    private const int PanelWidth = 800;
    private const int PanelX = (VirtualScreen.Width - PanelWidth) / 2;
    private const int PanelPad = 22;
    private const int PanelCorner = 24;
    private const int ListMaxRows = 8;

    // Creation-flow text field + beat panel.
    private const int FieldWidth = 480;
    private const int FieldHeight = 36;
    private const float StepLabelScale = 0.66f;
    private const float FieldLabelScale = 0.78f;

    // Bottom strips: toast band, footer, hint.
    private const int ToastBandY = 448;
    private const int ToastBandHeight = 72;
    private const float FooterScale = 0.6f;
    private const float HintScale = 0.62f;
    private const int HintY = VirtualScreen.Height - 22;

    // Fixed strings / title dressing.
    private static string TitleLine => Loc.Get("Title_GameTitle");
    private static string SubtitleLine =>
        Loc.Format("Title_Subtitle", ThemePackRegistry.Current.Town.Name, ThemePackRegistry.Current.Town.Tagline);
    private static string NoCampaignLabel => Loc.Get("Title_ContinueNoCampaign");
    private static string ChronicleBeatLine => Loc.Get("Title_ChronicleBeat");
    private static string BuildTimeWarning => Loc.Get("Title_BuildTimeWarning");

    // Archive display: completed status, markers, in-town toasts.
    private const string CompletedStatus = "completed";
    private static string ContinueCompletedSuffix => Loc.Get("Title_ContinueCompletedSuffix");
    private static string LoadOldReadOnlySuffix => Loc.Get("Title_ReadOnlySuffix");
    private static string ReadOnlyToastText => Loc.Get("Title_ReadOnlyToast");
    private const string StubToastText = "stub arc — no model";

    // Background every scene clears with.
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>Scene modes; Esc backs one level (top level exits).</summary>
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

    // Widgets: every one is fed every frame; mode/focus gates what acts.
    private readonly MenuList _topMenu;
    private readonly MenuList _loadOldMenu;
    private readonly MenuList _packMenu;
    private readonly MenuList _languageMenu;
    private readonly ToastStack _toasts;

    // Creation fields, recreated on every New-campaign entry (no reset).
    private TextInput _nameInput;
    private TextInput _seedInput;

    // Row state from Rebuild (cached; never read per frame).
    private string? _currentCampaignId;
    private int _campaignCount;

    // Load-old rows source, rebuilt on entry.
    private IReadOnlyList<CampaignInfo> _campaigns = [];

    // Theme packs for the picker (manifest name is the UI label).
    private IReadOnlyList<ThemePackInfo> _packs = [];
    private string? _selectedPackId;
    private string _selectedLanguageId = CampaignLanguages.English;

    // Creation flow's captured name/seed.
    private string _name = "";
    private long _seed;

    private TitleMode _mode = TitleMode.TopMenu;

    // Edge detection for widget-less modes (menus own Up/Down/Enter).
    private KeyboardState _previousKeyboard = new();

    // Settings push raises this: its pop key may still be held while
    // this scene's bookkeeping is frozen, so Update resyncs first.
    private bool _resumeResync;

    // Single 1x1 white texture for widget fills/borders.
    private Texture2D _whiteTexture = null!;

    // Title art: full-window backdrop + card-border art.
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>True when Esc/Quit is pressed at the top menu.</summary>
    public bool ExitRequested { get; private set; }

    /// <param name="host">Host (repository, TownState, scene stack).</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public TitleScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;
        _rootLine = "";
        _selectedLanguageId = CampaignLanguages.Normalize(_host.Settings.Language);

        // Bounds re-resolved in Draw; ctor bounds are placeholders.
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

        // Initial row state; file reads happen here, before the window.
        Rebuild();
    }

    /// <summary>
    /// Re-resolves Continue (pointer + all five files must read; completed
    /// stays enabled, read-only) and the footer campaign count. Reads
    /// happen here, never per frame.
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

                // Validate-only reads: all five must read for the row.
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
            // Any read fails -> dim "no campaign" row.
            _currentCampaignId = null;
            continueLabel = NoCampaignLabel;
            continueEnabled = false;
        }

        // Rows setter revalidates selection (dim Continue falls back).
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

        // Footer count, cached here. ListCampaigns never throws.
        _campaignCount = _host.Repository.ListCampaigns().Count;

        // Resync edge bookkeeping so a held key is not a fresh press.
        _previousKeyboard = Keyboard.GetState();
    }

    /// <summary>Creates the white texture and loads title art.</summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        _backdrop = TownChrome.LoadBackdrop(_host.Assets, TownChrome.TitleBackdropPath);
        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>
    /// One frame. Menus/fields are fed in an order that prevents a held
    /// Enter leaking into a newly focused widget; scene edges use the
    /// mode at frame start.
    /// </summary>
    /// <param name="keyboard">Frame's keyboard state.</param>
    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            // Resync before edge detection: held pop key would phantom-fire.
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        // Edges use the frame-start mode: a mid-frame switch must not
        // let the activating Enter confirm the new mode.
        TitleMode modeAtFrameStart = _mode;

        _loadOldMenu.Update(keyboard);
        // Language before pack: a pack Enter switching modes must not
        // phantom-pick a language on the same frame.
        _languageMenu.Update(keyboard);
        _packMenu.Update(keyboard);
        _topMenu.Update(keyboard);

        switch (modeAtFrameStart)
        {
            case TitleMode.TopMenu:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    ExitRequested = true;
                }

                break;

            case TitleMode.LoadOld:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(TitleMode.TopMenu);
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
                // Unfocused field first (bookkeeping only), then focused.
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
                    SetMode(TitleMode.TopMenu);
                }

                break;
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>One frame: backdrop, title block, mode content, footer.</summary>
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

        // Backdrop, outer frame, title block.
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
        DrawBorderedHint(ctx, HintText(_mode));
        batch.End();
    }

    /// <summary>Switches mode (hint is derived at draw time).</summary>
    private void SetMode(TitleMode mode)
    {
        _mode = mode;
    }

    /// <summary>Per-mode hint line.</summary>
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

    /// <summary>Top-menu activation: Continue/Load old/New/Settings/Quit.</summary>
    private void OnTopMenuActivated(int index)
    {
        if (_mode != TitleMode.TopMenu)
        {
            return;
        }

        switch (index)
        {
            case 0: // Continue
                if (_currentCampaignId is null)
                {
                    return;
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

            case 3: // Settings
                _resumeResync = true;
                _host.PushScene(new SettingsScene(_host));
                break;

            case 4: // Quit
                ExitRequested = true;
                break;
        }
    }

    /// <summary>Load-old activation: set pointer, load, push town.</summary>
    private void OnLoadOldActivated(int index)
    {
        if (_mode != TitleMode.LoadOld)
        {
            return;
        }

        if (index < 0 || index >= _campaigns.Count)
        {
            return;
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

    /// <summary>Rebuilds load-old rows on entry and selects the first.</summary>
    private void EnterLoadOld()
    {
        IReadOnlyList<CampaignInfo> campaigns = _host.Repository.ListCampaigns();
        _campaigns = campaigns;

        var rows = new List<MenuRow>(campaigns.Count);
        foreach (CampaignInfo info in campaigns)
        {
            // "~" prefixes the floored active-average.
            bool isCompleted = string.Equals(info.Status, CompletedStatus, StringComparison.Ordinal);
            string readOnlySuffix = isCompleted ? LoadOldReadOnlySuffix : "";
            rows.Add(new MenuRow(
                Loc.Format("Title_LoadOldRow", info.Name, info.Day, info.Status, readOnlySuffix, info.PartyAvgLevel)));
        }

        _loadOldMenu.Rows = rows;
        _loadOldMenu.Select(0);
        SetMode(TitleMode.LoadOld);
    }

    /// <summary>Recreates both text fields (fresh seed roll) and focuses name.</summary>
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

    /// <summary>Fresh random seed (creation-time entropy only).</summary>
    private static long RollSeed() => Random.Shared.Next();

    /// <summary>Seed roll as invariant-digit pre-fill text.</summary>
    private static string RollSeedText() => RollSeed().ToString(CultureInfo.InvariantCulture);

    /// <summary>Name confirm: non-blank required, else re-prompt.</summary>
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

    /// <summary>Name cancel: back to the top menu.</summary>
    private void OnNameCancelled() => SetMode(TitleMode.TopMenu);

    /// <summary>
    /// Seed confirm: blank re-rolls; a typed value must be a whole
    /// number >= 0 (factory rejects negatives).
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

    /// <summary>Loads installed packs and enters the picker.</summary>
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

    /// <summary>Enters the language picker, current selection highlighted.</summary>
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

    /// <summary>Seed cancel: back to the name field.</summary>
    private void OnSeedCancelled()
    {
        _nameInput.Focused = true;
        _seedInput.Focused = false;
        _selectedPackId = null;
        SetMode(TitleMode.NameInput);
    }

    /// <summary>
    /// Beat Enter: validate pack, sync AssetLoader root, push
    /// <see cref="CampaignLoadingScene"/> (town on completion).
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

        // Keep AssetLoader root in sync with the selected pack.
        _host.Assets.Root = selected.AssetsRoot;

        // Generation runs behind the loading scene; failures show there.
        SetMode(TitleMode.TopMenu);
        _host.PushScene(new CampaignLoadingScene(
            _host, _name, _seed, selected, onError: message => _toasts.Add(message),
            language: _selectedLanguageId));
    }

    /// <summary>True when meta status is "completed" (ordinal, null-safe).</summary>
    private static bool IsCompleted(CampaignMeta? meta) =>
        string.Equals(meta?.Status, CompletedStatus, StringComparison.Ordinal);

    /// <summary>Resets to the top menu and pushes TownScene.</summary>
    /// <param name="initialToast">One-shot toast shown once in town, or null.</param>
    private void PushTown(string? initialToast = null)
    {
        SetMode(TitleMode.TopMenu);
        _host.PushScene(new TownScene(_host, initialToast));
    }

    /// <summary>Load-old submenu: header + rows, or an empty-list line.</summary>
    private void DrawLoadOldList(UiRenderContext ctx)
    {
        DrawSectionHeader(ctx, Loc.Get("Title_LoadOldHeader"));

        if (_campaigns.Count == 0)
        {
            int height = ctx.Font.LineSpacing + 2 * PanelPad;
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

    /// <summary>Chronicle beat: explicit Enter pause before generation.</summary>
    private void DrawBeat(UiRenderContext ctx)
    {
        const float beatScale = 0.9f;
        const float themeScale = 0.7f;

        float beatH = ctx.Font.LineSpacing * beatScale;
        float themeH = ctx.Font.LineSpacing * themeScale;
        string? packName = SelectedPackName();
        int metaLines = packName is null ? 2 : 3;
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
        metaY += themeH + 4;
        DrawCenteredScaled(ctx, BuildTimeWarning, metaY, themeScale, GothicUi.GoldMid);
    }

    /// <summary>
    /// Footer: cached save root + campaign count above the hint, drawn at
    /// their original positions inside one bordered panel sized to the
    /// wider of the two lines (multi-line block, not per-line panels).
    /// </summary>
    private void DrawFooter(UiRenderContext ctx)
    {
        float lineH = ctx.Font.LineSpacing * FooterScale + 3;
        float countY = HintY - lineH - 2;
        float rootY = countY - lineH - 2;

        string countLine = Loc.Format("Title_CampaignCount", _campaignCount);
        const int padX = 10;
        // 2 px vertical: the hint panel below starts 5 px under this
        // block's text bottom, so larger pads would overlap it.
        const int padY = 2;
        float textWidth = Math.Max(
            ctx.Font.MeasureString(_rootLine).X, ctx.Font.MeasureString(countLine).X) * FooterScale;
        int panelX = Math.Max(0, Margin - padX);
        int panelWidth = (int)Math.Ceiling(textWidth) + 2 * padX;
        panelWidth = Math.Min(panelWidth, VirtualScreen.Width - panelX - Margin);
        int panelTop = (int)Math.Floor(rootY - padY);
        int panelBottom = (int)Math.Ceiling(countY + ctx.Font.LineSpacing * FooterScale) + padY;
        DrawTextPanel(ctx, new Rectangle(panelX, panelTop, panelWidth, panelBottom - panelTop));

        ctx.Batch.DrawString(
            ctx.Font, _rootLine, new Vector2(Margin, rootY), GothicUi.MutedText,
            0f, Vector2.Zero, FooterScale, SpriteEffects.None, 0f);
        ctx.Batch.DrawString(
            ctx.Font, countLine, new Vector2(Margin, countY), GothicUi.MutedText,
            0f, Vector2.Zero, FooterScale, SpriteEffects.None, 0f);
    }

    // Title dressing / mode-panel chrome.

    /// <summary>
    /// Title block: letter-spaced title, subtitle, divider. Title and
    /// subtitle keep their original positions inside one bordered panel
    /// sized to the wider line (a block, not per-line panels — at the
    /// title's 2.4× scale separate panels would overlap).
    /// </summary>
    private void DrawTitleBlock(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;

        // Monospace: one glyph measure drives the advance.
        float charWidth = font.MeasureString("M").X * TitleScale;
        float titleWidth = charWidth * TitleLine.Length + TitleSpacing * (TitleLine.Length - 1);
        float titleX = (VirtualScreen.Width - titleWidth) / 2f;

        const int padX = 20;
        const int padY = 8;
        float subtitleWidth = font.MeasureString(SubtitleLine).X * SubtitleScale;
        int panelWidth = (int)Math.Ceiling(Math.Max(titleWidth, subtitleWidth)) + 2 * padX;
        int panelX = (int)Math.Floor((VirtualScreen.Width - Math.Max(titleWidth, subtitleWidth)) / 2f) - padX;
        if (panelWidth > VirtualScreen.Width)
        {
            panelWidth = VirtualScreen.Width;
            panelX = 0;
        }
        else
        {
            panelX = Math.Max(0, Math.Min(panelX, VirtualScreen.Width - panelWidth));
        }

        int panelHeight = (int)Math.Ceiling(SubtitleY + font.LineSpacing * SubtitleScale - TitleY) + 2 * padY;
        DrawTextPanel(ctx, new Rectangle(panelX, TitleY - padY, panelWidth, panelHeight));

        DrawSpacedTitle(ctx, titleX, TitleY, Color.Black * 0.75f, new Vector2(2, 2));
        DrawSpacedTitle(ctx, titleX, TitleY, GothicUi.GoldBright, Vector2.Zero);

        DrawCenteredScaled(ctx, SubtitleLine, SubtitleY, SubtitleScale, GothicUi.GoldMid);
        DrawDivider(ctx);
    }

    /// <summary>One letter-spaced title pass.</summary>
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

    /// <summary>Ornament divider: two gold rules flanking a diamond.</summary>
    private static void DrawDivider(UiRenderContext ctx)
    {
        const int lineLength = 140;
        const int halfGap = 14;
        int cx = VirtualScreen.Width / 2;
        Color line = GothicUi.GoldMid * 0.5f;

        ctx.Batch.Draw(ctx.Pixel, new Rectangle(cx - halfGap - lineLength, DividerY, lineLength, 1), line);
        ctx.Batch.Draw(ctx.Pixel, new Rectangle(cx + halfGap, DividerY, lineLength, 1), line);
        ctx.Batch.Draw(
            ctx.Pixel, new Vector2(cx, DividerY), null, GothicUi.GoldMid,
            MathF.PI / 4f, new Vector2(0.5f), new Vector2(7f), SpriteEffects.None, 0f);
    }

    /// <summary>Card panel around the mode content.</summary>
    private void DrawPanel(UiRenderContext ctx, int height)
    {
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(PanelX, PanelY, PanelWidth, height),
            inflate: 0, corner: PanelCorner);
    }

    /// <summary>Panel interior rectangle for a given content height.</summary>
    private static Rectangle PanelInterior(int height) =>
        new(PanelX + PanelPad, PanelY + PanelPad, PanelWidth - 2 * PanelPad, height);

    /// <summary>Creation field's centered rectangle at a given y.</summary>
    private static Rectangle FieldBounds(int y) =>
        new((VirtualScreen.Width - FieldWidth) / 2, y, FieldWidth, FieldHeight);

    /// <summary>Menu/list mode: panel hugging rows, capped at ListMaxRows.</summary>
    private void DrawListMode(UiRenderContext ctx, MenuList menu)
    {
        float band = ctx.Font.LineSpacing + 2;
        int rows = Math.Min(Math.Max(1, menu.Rows.Count), ListMaxRows);
        int height = (int)Math.Ceiling(rows * band) + 2 * PanelPad;

        DrawPanel(ctx, height);
        menu.Bounds = PanelInterior(height - 2 * PanelPad);
        menu.Draw(ctx);
    }

    /// <summary>Creation-flow step (name / seed): labels + text field.</summary>
    private void DrawInputMode(UiRenderContext ctx, TextInput field, string stepLabel, string fieldLabel)
    {
        int height = 66 + FieldHeight + PanelPad;
        DrawPanel(ctx, height);

        DrawCenteredScaled(ctx, stepLabel, PanelY + 16, StepLabelScale, GothicUi.GoldMid);
        DrawCenteredScaled(ctx, fieldLabel, PanelY + 42, FieldLabelScale, GothicUi.Ivory);

        field.Bounds = FieldBounds(PanelY + 66);
        field.Draw(ctx);
    }

    /// <summary>Theme-pack picker step.</summary>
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

    /// <summary>Generation-language picker step.</summary>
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

    /// <summary>Load-old section header (centered, inside its own bordered panel).</summary>
    private void DrawSectionHeader(UiRenderContext ctx, string header) =>
        DrawBorderedCenteredScaled(ctx, header, SectionHeaderY, 0.7f, GothicUi.GoldMid, padY: 4);

    /// <summary>One centered scaled draw.</summary>
    private static void DrawCenteredScaled(UiRenderContext ctx, string text, float y, float scale, Color color)
    {
        float w = ctx.Font.MeasureString(text).X * scale;
        ctx.Batch.DrawString(
            ctx.Font, text, new Vector2((VirtualScreen.Width - w) / 2f, y), color,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    /// <summary>Toast band with a dark fill and a border for readability.</summary>
    private void DrawToasts(UiRenderContext ctx)
    {
        if (_toasts.Count == 0)
        {
            return;
        }

        ctx.Batch.Draw(ctx.Pixel, _toasts.Bounds, new Color(8, 10, 14) * 0.42f);
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, _toasts.Bounds, 2, GothicUi.GoldMid * 0.7f);
        _toasts.Draw(ctx);
    }

    /// <summary>
    /// Local bordered-panel helper (this scene only): card-border frame +
    /// dark fill behind text, in VirtualScreen coordinates. Reuses the
    /// same <see cref="TownChrome.DrawCardPanel"/> chrome as <see cref="DrawPanel"/>.
    /// </summary>
    private void DrawTextPanel(UiRenderContext ctx, Rectangle rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt, rect, inflate: 0, corner: PanelCorner);
    }

    /// <summary>
    /// One centered scaled line drawn inside its own bordered panel
    /// (padding included), preserving the original text position.
    /// </summary>
    private void DrawBorderedCenteredScaled(
        UiRenderContext ctx, string text, float y, float scale, Color color, int padX = 14, int padY = 6)
    {
        float w = ctx.Font.MeasureString(text).X * scale;
        int height = (int)Math.Ceiling(ctx.Font.LineSpacing * scale) + 2 * padY;
        int panelWidth = (int)Math.Ceiling(w) + 2 * padX;
        int panelX;
        if (panelWidth > VirtualScreen.Width)
        {
            panelWidth = VirtualScreen.Width;
            panelX = 0;
        }
        else
        {
            panelX = (int)Math.Floor((VirtualScreen.Width - w) / 2f) - padX;
            panelX = Math.Max(0, Math.Min(panelX, VirtualScreen.Width - panelWidth));
        }

        DrawTextPanel(ctx, new Rectangle(panelX, Math.Max(0, (int)Math.Floor(y - padY)), panelWidth, height));
        DrawCenteredScaled(ctx, text, y, scale, color);
    }

    /// <summary>
    /// Key-hint line inside its own bordered panel, preserving the
    /// original <see cref="GothicUi.DrawKeyHint"/> shadowed draw and
    /// <see cref="HintY"/> position.
    /// </summary>
    private void DrawBorderedHint(UiRenderContext ctx, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        const int padX = 14;
        // 2 px vertical: the footer panel above ends 5 px over this
        // line's text top, so larger pads would overlap it.
        const int padY = 2;
        float w = ctx.Font.MeasureString(text).X * HintScale;
        int panelWidth = (int)Math.Ceiling(w) + 2 * padX;
        int panelX;
        if (panelWidth > VirtualScreen.Width)
        {
            panelWidth = VirtualScreen.Width;
            panelX = 0;
        }
        else
        {
            panelX = (int)Math.Floor((VirtualScreen.Width - w) / 2f) - padX;
            panelX = Math.Max(0, Math.Min(panelX, VirtualScreen.Width - panelWidth));
        }

        int height = (int)Math.Ceiling(ctx.Font.LineSpacing * HintScale) + 2 * padY;
        DrawTextPanel(ctx, new Rectangle(panelX, HintY - padY, panelWidth, height));
        GothicUi.DrawKeyHint(
            ctx.Batch, ctx.Font, text,
            new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height), HintY, HintScale);
    }
}
