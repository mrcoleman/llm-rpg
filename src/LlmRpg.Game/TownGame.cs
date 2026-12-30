using System.Globalization;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Settings;
using LlmRpg.Core.Story;
using LlmRpg.Core.Themes;
using LlmRpg.Game.Assets;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Scenes;
using LlmRpg.Game.Ui;
using LlmRpg.Inference;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using GameBase = Microsoft.Xna.Framework.Game;

namespace LlmRpg.Game;

/// <summary>
/// The town-host options (M2 T3.1 — D2): the save-root override. Root
/// null or blank → the XDG default (the <see cref="SaveRepository"/>
/// resolution — $XDG_DATA_HOME/llm-rpg, else $HOME/.local/share/llm-rpg);
/// Program.cs rejects a blank/whitespace --root value BEFORE the host is
/// constructed (the POC-2 exit-path convention), so the ctor only ever
/// sees null (the default) or a real path — resolved verbatim, no
/// normalization (the repository's documented choice).
/// </summary>
/// <param name="Root">The save-root override; null → the XDG default.</param>
public record TownGameOptions(string? Root);

/// <summary>
/// The town-scene contract (M2 T3.1): PLAIN classes — NOT Game-derived
/// types (the DungeonWalkScene/PocGridScene convention) — that the
/// <see cref="TownGame"/> host stacks and drives. The host reads the
/// keyboard every frame and hands it to the TOP scene's <see
/// cref="Update"/> (the DungeonWalkGame pattern — gamepad reads are the
/// scene's business), draws the top scene, and polls its <see
/// cref="ExitRequested"/> before base.Update (a set flag → Autosave then
/// Exit — T6.1's campaign-exit guard). Scenes
/// request transitions through the host (<see cref="TownGame.PushScene"/>
/// / <see cref="TownGame.PopScene"/> — a scene holds the host reference
/// it was constructed with) and own ALL escape semantics (edge-detected
/// Escape/Back — a held key fires once, the DungeonWalkScene pattern).
/// Threading contract (Game1 / reuse map §4): a scene does ALL file IO
/// outside Update/Draw — campaign loads happen in the scene ctor (before
/// the window opens) or on explicit host calls (POC 2's synchronous-save
/// precedent) — so Update/Draw touch render-thread state only and need no
/// locks. M6 (T2.3 / T2.6 consumers): campaign generation
/// (<c>CampaignLoadingScene</c>, T2.3) and epilogue generation (T2.6) run
/// on thread-pool tasks off the render thread; their results are drained
/// on the render thread.
/// </summary>
public interface ITownScene
{
    /// <summary>
    /// Loads the scene's content — the host calls it when the scene is
    /// pushed after the host's own LoadContent ran (a scene pushed before
    /// LoadContent is loaded by the host's LoadContent, which walks the
    /// whole stack). The shared SpriteBatch + Dialogue font live on the
    /// host (its internal Batch/Font accessors); scenes load scene-local
    /// resources here, if any.
    /// </summary>
    void LoadContent(ContentManager content, GraphicsDevice graphicsDevice);

    /// <summary>
    /// One frame of scene logic — the host hands over the frame's <see
    /// cref="KeyboardState"/> (the DungeonWalkGame pattern). No file IO
    /// (the threading contract above).
    /// </summary>
    void Update(KeyboardState keyboard);

    /// <summary>
    /// One frame of scene rendering — clear + draw (POC-2 style: the dark
    /// Game1 background, GhostWhite/Gray text, the Dialogue font with the
    /// '?' fallback; a null font degrades to a cleared screen — Game1's
    /// pattern). No file IO.
    /// </summary>
    void Draw(GraphicsDevice graphicsDevice);

    /// <summary>
    /// The exit request — set by the scene when Escape/Back is
    /// edge-detected (the scene owns ALL escape semantics — the
    /// DungeonWalkScene pattern). The host polls the TOP scene's flag
    /// before base.Update and calls <see cref="TownGame.Autosave"/> THEN
    /// Exit when it is set (T6.1's campaign-exit guard — §5.2's trigger;
    /// a host-level safety net for ANY scene that signals exit).
    /// </summary>
    bool ExitRequested { get; }
}

/// <summary>
/// The town's in-memory state (M2 T3.1) — the loaded campaign's id + its
/// five file-backed records (meta, party, inventory, world and — M4 T3.1,
/// D12 — story/arc.json), ALL NULL at the title screen (no campaign
/// loaded). The host's <see cref="TownGame.TryLoadCampaign"/> fills it
/// (the id + the five files via the repository — the shared load path);
/// <see cref="TownGame.Autosave"/> writes the
/// four autosave files back atomically (meta/party/inventory/world —
/// arc.json is factory-written and outside Autosave's write set; T6.1
/// WIRED the triggers — see <see cref="TownGame.Autosave"/>). Owned by the
/// <see cref="TownGame"/> host and mutated by scenes on the render thread
/// — no locks (the host's threading contract); the file IO itself happens
/// outside Update/Draw (explicit actions — POC 2's precedent).
/// </summary>
public sealed class TownState
{
    /// <summary>
    /// The loaded campaign's id (the campaigns/* directory name) — null at
    /// the title screen (no campaign loaded; <see cref="TownGame.Autosave"/>
    /// no-ops on it).
    /// </summary>
    public string? CampaignId { get; set; }

    /// <summary>
    /// campaign.json — the campaign metadata; null until a campaign is
    /// loaded.
    /// </summary>
    public CampaignMeta? Meta { get; set; }

    /// <summary>
    /// party.json — the party roster (active + guild reserves); null until
    /// a campaign is loaded.
    /// </summary>
    public PartyFile? Party { get; set; }

    /// <summary>
    /// inventory.json — gold, amber shards + item stacks; null until a
    /// campaign is loaded.
    /// </summary>
    public InventoryFile? Inventory { get; set; }

    /// <summary>
    /// world.json — flags, quests + the dungeon index; null until a
    /// campaign is loaded.
    /// </summary>
    public WorldState? World { get; set; }

    /// <summary>
    /// story/arc.json — the full generated arc (every quest, hidden
    /// ones included, with its declared flags + reward); null until a
    /// campaign is loaded. M4 T3.1 (D12): the title's three load paths
    /// (new campaign / load-old / continue) fill it via <see
    /// cref="SaveRepository.ReadArc"/> — all-or-nothing like the other
    /// fields (a stub campaign always writes arc.json; a missing or
    /// corrupt file fails the load loudly); T3.2's journal scene reads
    /// it from memory (its ctor is IO-free — the threading contract).
    /// IN-MEMORY only: the D11 load refresh (<c>QuestOps.EvaluateQuests</c>
    /// — TitleScene's fill) consumes it read-only; the refreshed world
    /// persists on the next mutation's autosave.
    /// </summary>
    public StoryArcFile? Arc { get; set; }

    /// <summary>story/script.json — the pre-generated state machines, dialogue and epilogue.</summary>
    public CampaignScript? Script { get; set; }
}

/// <summary>
/// M2 T3.1 — the town host (D2): the DEFAULT `dotnet run` path — a
/// <see cref="GameBase"/> host around the town scene stack (<see
/// cref="ITownScene"/>), which ships with the T3.3 title screen (<see
/// cref="TitleScene"/> — it pushes the town hub (T4.1's <see
/// cref="Scenes.TownScene"/>) after a create/load). The host owns the
/// <see cref="SaveRepository"/> (the --root override / XDG default — the
/// ctor resolves it BEFORE the window opens), the <see cref="TownState"/>
/// (the loaded campaign — all null at the title) and the scene stack;
/// scenes request transitions through <see cref="PushScene"/> / <see
/// cref="PopScene"/> and signal exit through their ExitRequested flag —
/// the host polls the TOP scene's flag before base.Update and calls
/// <see cref="Autosave"/> THEN <see cref="GameBase.Exit"/> (the
/// DungeonWalkGame pattern, extended with T6.1's campaign-exit autosave
/// guard). Run it with no args (the XDG default root) or `--root
/// &lt;dir&gt;` (a dev/playtest root); `--scaffold` is retired in M3
/// (T3.1/D10 — Game1 was replaced by the Town/Dialog scenes, §17: an
/// explicit token exits 1 without a window). M3 (D11): the host owns ONE
/// <see cref="RaonDialogueEngine"/> (built in the ctor — options via
/// <see cref="RaonRuntimeConfig"/> + the roster via <see
/// cref="NpcRoster.LoadDefault"/>; <c>StartAsync</c> on a <c>Task.Run</c>
/// in LoadContent, <c>Dispose</c> in UnloadContent — the Game1 pattern,
/// D10; dialog turns run on worker tasks — DialogScene's job, T3.3). M7
/// T4.9 (D11) added the Settings rebuild seam (TryApplySettings: the
/// override holder + dispose → rebuild → restart on a worker task). The
/// §20 M2 gate ("playable town loop with NO LLM") is a historical record
/// of M2's acceptance.
/// </summary>
/// <remarks>
/// Threading contract (Game1 / reuse map §4, carried per D10): engine
/// startup runs on a thread-pool task (<c>Task.Run</c> — the model load
/// takes seconds on CPU; never blocks the window), and render-thread
/// reads of engine-start state go under <see cref="_sync"/>. The
/// repository root still resolves in the ctor (BEFORE the window opens,
/// so resolution failures exit 1 without a window); campaign loads and
/// <see cref="Autosave"/>'s small synchronous saves still happen on
/// explicit actions (POC 2's precedent), never per frame — no file IO in
/// Update/Draw. M6 (T2.3 / T2.6 consumers): campaign generation
/// (<c>CampaignLoadingScene</c>, T2.3) and epilogue generation (T2.6) run
/// on thread-pool tasks off the render thread; their results are drained
/// on the render thread. <see cref="UnloadContent"/> disposes the engine (kills
/// the sidecar process / frees the context). Font-fallback degradation
/// mirrors Game1.LoadContent.
/// </remarks>
public sealed class TownGame : GameBase
{
    // The window size is loaded from settings.json at startup (default
    // 1920×1080 standard HD). UI layouts use the VirtualScreen virtual canvas
    // (1024×576 virtual units, scaled/letterboxed to the actual backbuffer —
    // see Ui/VirtualScreen.cs) rather than raw pixels.

    // D13 — the read-only archive status (§5.1: "loadable read-write until
    // completed, then read-only archive"); Autosave no-ops on it (T2.6 also
    // reuses it for the epilogue-running freeze).
    private const string CompletedStatus = "completed";

    // D12 — the active campaign status the epilogue poll keys on.
    private const string ActiveStatus = "active";

    // D9 — defensive final-boss fallback when the final story quest has no
    // resolvable boss id, plus the last-resort narration if even the writer's
    // deterministic fallback somehow failed.
    private const string DefaultFinalBossName = "the final foe";
    private const string SafeFallbackNarration = "The chronicle ends. The castle remembers.";

    // D9 — the NoModelArcClient guard message (EpilogueWriter catches the
    // throw and returns its deterministic fallback narration).
    private const string NoModelMessage = "no model";

    private readonly GraphicsDeviceManager _graphics;
    private readonly SaveRepository _repository;
    private readonly SettingsRepository _settingsRepository;
    private GameSettings _settings;
    private readonly TownState _state = new();
    private readonly List<ITownScene> _scenes = [];
    private readonly TitleScene _titleScene;

    // Set once LoadContent ran — PushScene loads a scene right away only
    // after it (the ctor's title scene is loaded by LoadContent itself).
    private bool _contentLoaded;

    // The shared render resources (Game1's pattern): one SpriteBatch + the
    // Dialogue font ('?' DefaultCharacter fallback) every scene draws with.
    // _font is the ACTIVE font, swapped per loaded campaign language:
    // Latin languages keep DejaVu Sans Mono; Japanese / Simplified Chinese
    // use the bundled Noto CJK subsets so generated text renders real glyphs.
    private SpriteBatch _spriteBatch = null!;
    private SpriteFont? _font;
    private SpriteFont? _latinFont;
    private SpriteFont? _cjkJpFont;
    private SpriteFont? _cjkScFont;

    /// <summary>
    /// The NPC roster (D6 — <c>assets/npcs.json</c> via <see
    /// cref="NpcRoster.LoadDefault"/>, resolved in the ctor BEFORE the
    /// window opens), or null when the file is unresolved (degraded —
    /// dialog cannot open; the town loop is unaffected, pillar 4).
    /// PRISTINE: the castle persona-hint injection (D6) re-registers
    /// rebuilt profiles (<c>with { }</c>); this list is never mutated.
    /// </summary>
    private IReadOnlyList<NpcProfile>? _roster;

    // M7 T4.2 (D1/D2) — the host-owned AssetLoader: ONE loader for the whole
    // game (the T4.1 contract). DefaultRoot = assets/ beside the binary (the
    // csproj CopyGameAssets target stages the repo tree there); the
    // GraphicsDevice is assigned ONCE in LoadContent (before the scene walk —
    // Texture2D.FromStream needs it). Scenes pull through <see cref="Assets"/>
    // in their own LoadContent (DiveScene's theme tilesets/decor now; T4.4–
    // T4.8's art next). Never throws on a missing file (rule 9) — the
    // placeholder paths stay green; Missing is the smoke evidence.
    private readonly AssetLoader _assets;
    private readonly ThemePackStore _themeStore;



    // M7 T4.9 (D11) — the settings-override HOLDER: the confirmed picks
    // (backend mode + GPU layer count) live HERE for the session —
    // in-memory only (no settings file, no env writes; RaonRuntimeConfig
    // stays unchanged — env vars remain the persistent source across
    // launches, so a restart reverts to the env defaults). Null = no
    // override (the env-resolved value stands). Applied at the next
    // engine construction (the rebuild seam: TryApplySettings).
    private RaonBackendMode? _backendOverride;
    private int? _gpuOverride;

    // The castle variant whose persona hints are currently injected (D6 —
    // render-thread state; no lock, TownState is render-thread state per
    // the host contract). Null = none applied yet.

    /// <summary>
    /// The immutable render-thread snapshot the epilogue worker task and the
    /// render-thread drain both read (M6 T2.6): the campaign id + active meta,
    /// the header fields (<see cref="CampaignName"/>, <see cref="Day"/>,
    /// <see cref="CastleVariant"/>) and the Core <see cref="EpilogueInput"/>.
    /// Captured BEFORE the task starts so no worker thread ever reads mutable
    /// <see cref="TownState"/> (the host threading contract).
    /// </summary>
    private sealed record EpilogueSnapshot(
        string CampaignId,
        CampaignMeta Meta,
        string CampaignName,
        int Day,
        string CastleVariant,
        EpilogueInput Input);

    /// <param name="opts">
    /// The host options — the save-root override (null/blank → the XDG
    /// default). Validation happens HERE, before the window opens: the
    /// <see cref="SaveRepository"/> ctor resolves the root and throws only
    /// when NEITHER XDG_DATA_HOME nor HOME is set — Program.cs turns that
    /// into "[root] …" + exit 1 WITHOUT a window. (A blank/whitespace
    /// --root VALUE is rejected by Program.cs before the ctor runs — the
    /// card's division of labour.)
    /// </param>
    public TownGame(TownGameOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts);

        // Root resolution BEFORE the window opens — a failure (no
        // XDG_DATA_HOME and no HOME) throws here, before any window state
        // exists, and Program.cs exits 1 without a window.
        _repository = new SaveRepository(opts.Root);
        // Global settings (settings.json under the save root): loaded before
        // the window opens so the saved resolution drives the initial
        // backbuffer. A missing/corrupt file degrades to the 1920×1080 /
        // English defaults (SettingsRepository.Load never throws).
        _settingsRepository = new SettingsRepository(_repository.Root);
        _settings = _settingsRepository.Load();
        ApplyUiCulture(_settings.Language);
        _themeStore = new ThemePackStore(
            ThemePackStore.ResolveDefaultBuiltInRoot(),
            ThemePackStore.ResolveUserRoot(_repository.Root));
        _assets = new AssetLoader(ThemePackRegistry.Current.AssetsRoot);

        // D6/D11 — the NPC roster resolves HERE, before the window opens
        // (file IO in the ctor = the established precedent — the
        // repository resolution above). null (npcs.json unresolved) →
        // DEGRADE, do not throw: the town loop is unaffected (pillar 4),
        // dialog simply cannot open. A MALFORMED roster throws (the
        // documented loader contract — NpcRoster "throws rather than
        // degrading silently") and PROPAGATES to Program.cs's [root]
        // handler → exit 1 without a window (the POC-2 exit-path
        // convention) — do NOT catch it here.
        _roster = NpcRoster.LoadDefault();
        if (_roster is null)
        {
            Console.Error.WriteLine("[town] npcs.json unresolved — dialog disabled");
        }

        // The LLM is loaded only when creating a new campaign (the
        // CampaignLoadingScene owns that one-shot engine). Runtime dialogue
        // is pre-generated script data — no engine is started here.
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = _settings.ResolutionWidth,
            PreferredBackBufferHeight = _settings.ResolutionHeight,
        };
        Content.RootDirectory = "Content";
        IsMouseVisible = true;

        // The virtual canvas (Ui/VirtualScreen.cs) maps 1024×576 units onto
        // whatever backbuffer the window has, so user resizes keep the UI
        // correctly scaled/letterboxed rather than clipped.
        Window.AllowUserResizing = true;

        // T3.3's title screen (the card: it replaces T3.1's inline
        // placeholder) — pushed through the same stack path every later
        // scene uses; its LoadContent is deferred (the host's content is
        // not loaded yet — LoadContent walks the whole stack). The ctor's
        // file reads (the title's initial rows — TitleScene.Rebuild)
        // happen HERE, before the window opens (the DungeonWalkScene
        // precedent). The host holds the reference: T2.2's ReturnToTitle pops
        // back to it and calls Rebuild() (the title RESUMES after the epilogue).
        _titleScene = new TitleScene(this);
        PushScene(_titleScene);
    }

    /// <summary>
    /// The save repository — the root resolved in the ctor (the --root
    /// override or the XDG default). <see cref="SaveRepository.Root"/> is
    /// the RESOLVED root (the title-screen footer will show it); every
    /// campaign file IO goes through the repository.
    /// </summary>
    public SaveRepository Repository => _repository;

    /// <summary>The installed theme pack store (built-ins + user themes under this save root).</summary>
    internal ThemePackStore ThemeStore => _themeStore;

    /// <summary>
    /// The town state — the loaded campaign's id + its five file-backed
    /// records (campaign/party/inventory/world + story/arc.json — Arc joins
    /// in M4 T3.1, D12), all null at the title screen.
    /// <see cref="TryLoadCampaign"/> loads a campaign into it (the shared
    /// path); <see cref="Autosave"/> writes the four
    /// autosave files back (arc.json is factory-written and not in
    /// Autosave's write set). Shared render-thread state — no locks
    /// (the threading contract above).
    /// </summary>
    public TownState TownState => _state;

    /// <summary>
    /// The shared SpriteBatch (created in <see cref="LoadContent"/>) — the
    /// top scene draws through it (Begin/End per frame). Same-assembly
    /// access for the scene stack (the title scene + the town hub and
    /// later location scenes); see the <see cref="ITownScene"/> contract.
    /// </summary>
    internal SpriteBatch Batch => _spriteBatch;

    /// <summary>
    /// The shared Dialogue font ('?' DefaultCharacter fallback — Game1's
    /// pattern), or null when the font failed to load (scenes degrade to a
    /// cleared screen — the failure was logged once in LoadContent).
    /// </summary>
    internal SpriteFont? Font => _font;

    /// <summary>
    /// Settings-override holder's reads: confirmed backend/GPU picks for the
    /// session (null = no override). Campaign creation reads these when it
    /// builds its one-shot generation engine.
    /// </summary>
    internal RaonBackendMode? BackendOverride => _backendOverride;

    internal int? GpuOverride => _gpuOverride;

    /// <summary>The active persisted settings (loaded at startup; updated by the settings screen's Save).</summary>
    internal GameSettings Settings => _settings;

    /// <summary>
    /// The NPC roster (D6) — or null when unresolved. DialogScene renders
    /// profiles from it; pre-generated dialogue text comes from the script.
    /// </summary>
    internal IReadOnlyList<NpcProfile>? Roster => _roster;

    /// <summary>
    /// The host-owned AssetLoader (M7 T4.2 — the T4.1 one-loader contract):
    /// scenes load plain-file art through it in their own LoadContent (the
    /// host's LoadContent assigns the device BEFORE the scene walk). Same-
    /// assembly access (the Batch/Font precedent).
    /// </summary>
    internal AssetLoader Assets => _assets;

    /// <summary>
    /// Pushes a scene onto the stack — T3.3's title scene is the initial
    /// scene; the town hub (T4.1) + later location scenes ride the same
    /// path. The pushed
    /// scene loads its content right away when the host's content is
    /// already loaded (the normal case — scenes are pushed from Update); a
    /// scene pushed BEFORE LoadContent (the ctor's title scene) is loaded
    /// by the host's LoadContent, which walks the whole stack.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="scene"/> is null.
    /// </exception>
    public void PushScene(ITownScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);

        _scenes.Add(scene);
        if (_contentLoaded)
        {
            scene.LoadContent(Content, GraphicsDevice);
        }
    }

    /// <summary>
    /// Pops the TOP scene — a location scene's Back/Escape returns to the
    /// town (T4.1). Popping the last scene leaves the stack empty; the
    /// host's next Update then exits (nothing left to update or draw) — a
    /// pop-then-push transition within one frame is fine (the empty check
    /// runs at the top of the next Update).
    /// </summary>
    public void PopScene()
    {
        if (_scenes.Count > 0)
        {
            _scenes.RemoveAt(_scenes.Count - 1);
        }
    }

    /// <summary>
    /// M6 T2.2 — the shared campaign loader: reads the FIVE files
    /// (campaign.json, party.json, inventory.json, world.json and
    /// story/arc.json — ALL required; a missing/corrupt arc fails the load,
    /// keeping M2's all-or-nothing rule) and fills <see cref="TownState"/>
    /// only after every read AND the D11 <see cref="QuestOps.EvaluateQuests"/>
    /// refresh succeed (a partial state never reaches the host, so
    /// <see cref="Autosave"/>'s guards stay defensive). Mirrors
    /// <c>TitleScene.TryLoadCampaign</c> exactly; T2.4 will delegate the
    /// title's private loader to this host method (the loading scene + the
    /// title share ONE path). IN-MEMORY only — NO autosave on load; the
    /// refreshed world persists on the next mutation's autosave. An explicit
    /// action — the threading contract allows file IO here.
    /// </summary>
    /// <param name="campaignId">The campaign id to load.</param>
    /// <param name="error">The failure message (null on success).</param>
    /// <returns>true when all five files read and TownState was filled.</returns>
    public bool TryLoadCampaign(string campaignId, out string? error)
    {
        try
        {
            CampaignMeta meta = _repository.ReadCampaignMeta(campaignId);
            PartyFile party = _repository.ReadParty(campaignId);
            InventoryFile inventory = _repository.ReadInventory(campaignId);
            WorldState world = _repository.ReadWorld(campaignId);
            StoryArcFile arc = _repository.ReadArc(campaignId);
            CampaignScript script = _repository.ReadScript(campaignId);

            // Resolve the campaign's theme pack before touching state; a
            // missing/invalid pack fails the load loudly (the user can
            // install it from the CLI).
            string packId = string.IsNullOrWhiteSpace(meta.ThemePack) ? "high_fantasy" : meta.ThemePack;
            ThemePack pack = _themeStore.Load(packId);

            TownState state = _state;
            state.CampaignId = campaignId;
            state.Meta = meta;
            state.Party = party;
            state.Inventory = inventory;
            state.World = world;
            state.Arc = arc;
            state.Script = script;
            ActivateThemePack(pack);
            SelectFontForLanguage(_settings.Language, meta.Language);

            error = null;
            return true;
        }
        catch (Exception ex)
        {
            // FileNotFoundException / JsonException (missing or corrupt
            // files — arc.json included), ArgumentException (bad id). All
            // caught broadly: state is untouched on failure.
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// M6 T2.2 — returns to the title screen after the epilogue (§5.1: the
    /// campaign is archived and the "player may start a new one immediately";
    /// the title RESUMES rather than only ever existing below town — the M2
    /// "title is never resumed above town" assumption is superseded).
    /// Pops scenes until the top is the host's <see cref="TitleScene"/>
    /// instance (defensive: if the stack is somehow empty, the title is
    /// re-pushed so it can never be lost), then calls <see cref="TitleScene.Rebuild"/>
    /// to refresh the Continue row + campaign count and resync the keyboard
    /// edge detection.
    /// </summary>
    public void ReturnToTitle()
    {
        while (_scenes.Count > 0 && !ReferenceEquals(_scenes[^1], _titleScene))
        {
            _scenes.RemoveAt(_scenes.Count - 1);
        }

        if (_scenes.Count == 0)
        {
            PushScene(_titleScene);
        }

        SelectFontForLanguage(_settings.Language);
        _titleScene.Rebuild();
    }

    /// <summary>
    /// Sets the thread UI culture from the persisted language so satellite
    /// resources (Strings.ja/zh-Hans/es/fr/de.resx) resolve for every scene.
    /// </summary>
    private static void ApplyUiCulture(string? language)
    {
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(Loc.CultureName(language));
        }
        catch (CultureNotFoundException)
        {
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        }
    }

    /// <summary>
    /// Picks the active Dialogue font from the UI language and, when a
    /// campaign is loaded, the campaign content language: Japanese and
    /// Simplified Chinese use their bundled CJK glyph fonts (the UI language
    /// takes priority when it is CJK, otherwise the campaign language decides
    /// so generated CJK prose still renders); every other language (and
    /// missing CJK assets) falls back to the Latin DejaVu font.
    /// </summary>
    private void SelectFontForLanguage(string? uiLanguage, string? campaignLanguage = null)
    {
        string ui = CampaignLanguages.Normalize(uiLanguage);
        string content = CampaignLanguages.Normalize(campaignLanguage);
        string pick = ui switch
        {
            CampaignLanguages.Japanese => ui,
            CampaignLanguages.ChineseSimplified => ui,
            _ => content,
        };
        SpriteFont? selected = pick switch
        {
            CampaignLanguages.Japanese => _cjkJpFont ?? _latinFont,
            CampaignLanguages.ChineseSimplified => _cjkScFont ?? _latinFont,
            _ => _latinFont,
        };
        if (selected is not null)
        {
            _font = selected;
        }
    }

    /// <summary>
    /// Activates a campaign's theme pack: sets the ambient catalog, switches
    /// the host asset root to the pack's assets dir, swaps the NPC roster and
    /// re-registers the engine profiles.
    /// </summary>
    private void ActivateThemePack(ThemePack pack)
    {
        ThemePackRegistry.Set(pack);
        _assets.Root = pack.AssetsRoot;
        _roster = NpcRoster.FromPack(pack);
    }

    /// <summary>
    /// Writes the loaded campaign's four files — campaign.json (meta),
    /// party.json, inventory.json and world.json — through the repository's
    /// atomic writers (tmp + rename, spec Appendix A.5). world.json changes
    /// on quest-state mutations (M4's turn-in / accept / dialog-result
    /// triggers) and writing it on every save keeps the exit state
    /// canonical. NO-OP while no campaign is loaded (CampaignId null — the
    /// title screen); the file guards are defensive (the shared load fills
    /// all five file-backed records at once — M4 T3.1's arc fill included —
    /// so a partial state should never reach here). The guard covers the
    /// four records this method writes; Arc is deliberately NOT guarded —
    /// Autosave writes no arc (arc.json is factory-written; Arc is non-null
    /// after any successful load per D12, and T4.1's application layer owns
    /// explicit WriteArc on quest mutations).
    ///
    /// D13 — READ-ONLY ARCHIVE (M6 T2.2): no-op when the campaign is
    /// <c>completed</c> (§5.1 L128–129: "loadable read-write until
    /// completed, then read-only archive"; <see cref="SaveRepository"/>'s M6
    /// note at L437–439 — host-level guard only, no repository guard).
    /// M6 T2.6 — EPILOGUE-RUNNING FREEZE (D12/D13): also a no-op while
    /// <see cref="_epilogueRunning"/> is true, freezing state while the
    /// epilogue worker runs so player mutations cannot race the completed
    /// write (the completed meta then keeps the archive read-only).
    ///
    /// The WIRED trigger set (T6.1's audit against §5.2's "Autosave on:"
    /// list — inn rest, dungeon exit/defeat, quest state change, shop
    /// transaction, campaign-exit; M4 T3.4's doc audit moved "quest state
    /// change" from DEFERRED to WIRED — D11; M5 T3.1 moved "dungeon exit"
    /// from DEFERRED to WIRED — D9, with the defeat half landing in T4.2):
    ///   §5.2-LISTED — shop transaction (ShopScene.Commit), inn rest
    ///     (InnScene.Commit), campaign-exit (TownScene's Esc call site +
    ///     the host's ExitRequested / empty-stack guards in Update),
    ///     quest state change (CastleScene's Ruler turn-in — M4 T3.4;
    ///     TavernScene's request-board accept — M4 T3.5; DialogScene's
    ///     dialog-result application — M4 T4.1) and dungeon exit/defeat
    ///     (dungeon exit: DiveScene.ExitDive — M5 T3.1: save + flag merge +
    ///     AfterDungeonTrip + this Autosave; defeat/TPK: DiveScene's
    ///     OnBattleComplete defeat branch — M5 T4.2: save + flag merge +
    ///     AfterDungeonTrip + this Autosave — D7/D9);
    ///   ADDITIVE beyond §5.2's literal list — inn eat (InnScene.Commit),
    ///     tavern drink (TavernScene.Commit), cathedral revive
    ///     (CathedralScene.Commit), guild ops (GuildScene.Commit —
    ///     party.json changed) and chest loot (DiveScene.GrantChestLoot —
    ///     inventory.json changed; M14 D14-4);
    ///   no §5.2 trigger remains DEFERRED (D9).
    /// Pure navigation (title ↔ town and location push/pop) fires NO
    /// Autosave — nothing mutates there.
    /// </summary>
    public void Autosave()
    {
        TownState state = _state;
        string? campaignId = state.CampaignId;
        CampaignMeta? meta = state.Meta;
        PartyFile? party = state.Party;
        InventoryFile? inventory = state.Inventory;
        WorldState? world = state.World;

        if (campaignId is null || meta is null || party is null || inventory is null || world is null)
        {
            return; // no campaign loaded (or incompletely loaded) — no-op
        }

        if (string.Equals(meta.Status, CompletedStatus, StringComparison.Ordinal))
        {
            return; // read-only archive (D13 — §5.1 L128–129) — no-op
        }

        _repository.WriteCampaignMeta(campaignId, meta);
        _repository.WriteParty(campaignId, party);
        _repository.WriteInventory(campaignId, inventory);
        _repository.WriteWorld(campaignId, world);
    }

    /// <summary>
    /// Creates the shared SpriteBatch + loads the Dialogue font with
    /// Game1's font-fallback degradation ('?' DefaultCharacter — a stale
    /// content build degrades to '?' glyphs instead of killing the draw
    /// loop; a load failure only logs "[town] font unavailable"), then
    /// flags the content as loaded and walks the scene stack — every scene
    /// on it gets its LoadContent (the ctor's title scene included).
    /// </summary>
    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);

        // M7 T4.2 — the loader's device seam (the T4.1 contract: assigned
        // ONCE in the host's LoadContent, BEFORE the scene walk — every
        // scene's LoadTexture needs the device).
        _assets.GraphicsDevice = GraphicsDevice;

        _latinFont = TryLoadFont("Fonts/Dialogue");
        _cjkJpFont = TryLoadFont("Fonts/DialogueCjkJp");
        _cjkScFont = TryLoadFont("Fonts/DialogueCjkSc");
        _font = _latinFont ?? _cjkJpFont ?? _cjkScFont;
        if (_font is not null)
        {
            SelectFontForLanguage(_settings.Language);
        }

        _contentLoaded = true;
        foreach (ITownScene scene in _scenes)
        {
            scene.LoadContent(Content, GraphicsDevice);
        }
        // No runtime LLM startup: the model is loaded only during new
        // campaign generation behind the title flow.
    }

    /// <summary>
    /// Loads one SpriteFont with the '?' DefaultCharacter fallback; a missing
    /// asset logs and returns null so scenes degrade to glyph fallbacks (the
    /// pre-existing "[town] font unavailable" contract).
    /// </summary>
    private SpriteFont? TryLoadFont(string assetName)
    {
        try
        {
            SpriteFont font = Content.Load<SpriteFont>(assetName);
            font.DefaultCharacter ??= '?';
            return font;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[town] font unavailable ({assetName}): {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// M7 T4.9 (D11) — the Settings screen's confirm: stores the
    /// confirmed picks in the override holder and rebuilds the engine
    /// (dispose → rebuild with the overridden options → restart — the
    /// threading contract: the superseded engine is disposed and the
    /// restart runs on a thread-pool task, NEVER the render thread).
    /// Returns false when an engine-startup worker is in flight
    /// (SettingsScene toasts "engine still starting" — the D9
    /// DialogScene precedent; the picks are NOT stored then — the
    /// player retries once the startup settles). Settings is
    /// title-level, so no dialog turn or epilogue worker can observe the
    /// swap (the scene stack gates both).
    /// </summary>
    /// <param name="backend">The confirmed backend-mode pick.</param>
    /// <param name="gpuLayers">The confirmed GPU-layer pick (0 / 99).</param>
    internal bool TryApplySettings(RaonBackendMode backend, int gpuLayers)
    {
        _backendOverride = backend;
        _gpuOverride = gpuLayers;
        return true;
    }

    /// <summary>
    /// The settings screen's Save: persists the selected resolution +
    /// language to settings.json, stores the inference overrides and applies
    /// the selected screen resolution immediately (resize the backbuffer via
    /// ApplyChanges). Returns false with <paramref name="error"/> when the
    /// file write fails; the draft stays in the settings screen in that case
    /// and nothing is applied.
    /// </summary>
    internal bool TrySaveSettings(
        GameSettings settings, RaonBackendMode backend, int gpuLayers, out string? error)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            GameSettings normalized = settings.Normalize();
            _settingsRepository.Save(normalized);
            _settings = normalized;
            ApplyUiCulture(normalized.Language);
            SelectFontForLanguage(
                normalized.Language,
                _state.CampaignId is null ? null : _state.Meta?.Language);
            _titleScene.Rebuild();

            _backendOverride = backend;
            _gpuOverride = gpuLayers;

            if (_graphics.PreferredBackBufferWidth != normalized.ResolutionWidth
                || _graphics.PreferredBackBufferHeight != normalized.ResolutionHeight)
            {
                _graphics.PreferredBackBufferWidth = normalized.ResolutionWidth;
                _graphics.PreferredBackBufferHeight = normalized.ResolutionHeight;
                _graphics.ApplyChanges();
            }

            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// The DungeonWalkGame pattern, extended to the stack: read the
    /// keyboard, hand it to the TOP scene, poll the scene's
    /// ExitRequested BEFORE base.Update and Exit when it is set (the scene
    /// owns ALL escape semantics). T6.1's campaign-exit guard: BOTH exit
    /// paths autosave BEFORE Exit (§5.2's "campaign-exit" trigger) — the
    /// ExitRequested flag is a host-level safety net for ANY scene that
    /// signals exit (TownScene's Esc autosave call site STAYS as the
    /// card-sanctioned site; the host's second save is idempotent — the
    /// same state, four small JSON files), and the empty-stack branch
    /// (a scene popped the last scene without pushing a replacement — no
    /// M2 path pops town to empty: town's Esc signals ExitRequested
    /// instead) gets the same guard DEFENSIVELY (judgment call: any exit
    /// path persists the campaign; Autosave no-ops without a loaded
    /// campaign, so a title-only exit writes nothing).
    /// M6 T2.6 — epilogue orchestration runs BEFORE the top scene acts on
    /// the frame: <see cref="TryStartEpilogue"/> polls the D12 completion
    /// predicate (once per campaign; the final STORY quest's world entry is
    /// <c>"completed"</c> via the Ruler's turn-in — the boss-tile flag fires
    /// earlier inside the dungeon runtime) and starts the thread-pool worker
    /// with a render-thread snapshot; <see cref="DrainEpilogueResult"/>
    /// consumes the worker's volatile narration on the render thread, writes
    /// the completed meta (atomic campaign.json), updates the in-memory
    /// <see cref="TownState.Meta"/> and pushes the <see cref="ChronicleScene"/>
    /// overlay. The current-campaign pointer stays on the completed campaign
    /// (§5.1 — Continue opens the read-only archive; D13).
    /// </summary>
    protected override void Update(GameTime gameTime)
    {
        if (_scenes.Count == 0)
        {
            Autosave(); // the campaign-exit guard (defensive — the doc above)
            Exit();
            return;
        }

        // The pre-generated epilogue fires as soon as the main state machine
        // reaches its ending state.
        TryCompleteCampaign();

        KeyboardState keyboard = Keyboard.GetState();
        ITownScene scene = _scenes[^1]; // the TOP scene owns the frame
        scene.Update(keyboard);
        if (scene.ExitRequested)
        {
            Autosave(); // the campaign-exit guard BEFORE Exit (T6.1 — §5.2's trigger)
            Exit();
            return;
        }

        base.Update(gameTime);
    }

    /// <summary>
    /// Draws the TOP scene (the stack's active scene); an empty stack
    /// draws nothing (the next Update exits).
    /// </summary>
    protected override void Draw(GameTime gameTime)
    {
        if (_scenes.Count > 0)
        {
            _scenes[^1].Draw(GraphicsDevice);
        }

        base.Draw(gameTime);
    }

    protected override void UnloadContent()
    {
        // No long-lived inference engine is owned by the host.
    }

    /// <summary>
    /// Completes the campaign immediately when the scripted main state
    /// machine has reached an ending state: marks campaign.json completed,
    /// then pushes the ChronicleScene with the pre-generated epilogue.
    /// </summary>
    private void TryCompleteCampaign()
    {
        if (_state.CampaignId is not { } campaignId)
        {
            return;
        }

        if (_state.Meta is not { Status: ActiveStatus } meta)
        {
            return;
        }

        if (_state.Script is not { } script || _state.World is not { } world)
        {
            return;
        }

        if (!ScriptOps.IsCampaignComplete(script, world))
        {
            return;
        }

        CampaignMeta completedMeta = CampaignCompletion.Complete(meta);
        try
        {
            _repository.WriteCampaignMeta(campaignId, completedMeta);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[town] campaign completion write failed: {ex.Message}");
        }

        _state.Meta = completedMeta;
        string narration = ScriptOps.EpilogueText(script, completedMeta);
        string campaignName = string.IsNullOrEmpty(completedMeta.Name) ? "Campaign" : completedMeta.Name;
        PushScene(new ChronicleScene(
            this, narration, campaignName, completedMeta.Day, completedMeta.CastleVariant));
    }
}
