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

/// <summary>Save-root override; null/blank -> XDG default.</summary>
public record TownGameOptions(string? Root);

/// <summary>
/// Scene contract: plain classes the host stacks. The host hands the
/// keyboard to the top scene, draws it, and polls ExitRequested.
/// Scenes own escape semantics. File IO happens outside Update/Draw.
/// </summary>
public interface ITownScene
{
    /// <summary>Loads scene content (host calls it on push, or in its LoadContent).</summary>
    void LoadContent(ContentManager content, GraphicsDevice graphicsDevice);

    /// <summary>One frame of logic. No file IO.</summary>
    void Update(KeyboardState keyboard);

    /// <summary>One frame of rendering. No file IO.</summary>
    void Draw(GraphicsDevice graphicsDevice);

    /// <summary>Exit request; host Autosaves then exits when set.</summary>
    bool ExitRequested { get; }
}

/// <summary>
/// Loaded campaign state (id + meta/party/inventory/world/arc/script),
/// all null at the title. TryLoadCampaign fills it; Autosave writes
/// meta/party/inventory/world only. Render-thread only.
/// </summary>
public sealed class TownState
{
    /// <summary>Loaded campaign id; null at the title (Autosave no-ops).</summary>
    public string? CampaignId { get; set; }

    /// <summary>campaign.json metadata; null until loaded.</summary>
    public CampaignMeta? Meta { get; set; }

    /// <summary>party.json roster (active + reserves); null until loaded.</summary>
    public PartyFile? Party { get; set; }

    /// <summary>inventory.json (gold, shards, stacks); null until loaded.</summary>
    public InventoryFile? Inventory { get; set; }

    /// <summary>world.json (flags, quests, dungeon index); null until loaded.</summary>
    public WorldState? World { get; set; }

    /// <summary>story/arc.json (full arc); null until loaded. In-memory only.</summary>
    public StoryArcFile? Arc { get; set; }

    /// <summary>story/script.json — the pre-generated state machines, dialogue and epilogue.</summary>
    public CampaignScript? Script { get; set; }
}

/// <summary>
/// Town host: scene stack, SaveRepository, TownState, shared render
/// resources. The LLM is loaded only during new-campaign generation;
/// runtime dialogue is pre-generated script data.
/// </summary>
public sealed class TownGame : GameBase
{
    // Window size from settings.json; UI uses the VirtualScreen canvas.

    // Read-only archive status: Autosave no-ops on it.
    private const string CompletedStatus = "completed";

    // Active status the completion poll keys on.
    private const string ActiveStatus = "active";

    // Fallback strings (pre-generated script supplies narration).
    private const string DefaultFinalBossName = "the final foe";
    private const string SafeFallbackNarration = "The chronicle ends. The castle remembers.";

    private const string NoModelMessage = "no model";

    private readonly GraphicsDeviceManager _graphics;
    private readonly SaveRepository _repository;
    private readonly SettingsRepository _settingsRepository;
    private GameSettings _settings;
    private readonly TownState _state = new();
    private readonly List<ITownScene> _scenes = [];
    private readonly TitleScene _titleScene;

    // Set once LoadContent ran; PushScene loads immediately only after it.
    private bool _contentLoaded;

    // Shared SpriteBatch + Dialogue font. _font is swapped per language
    // (CJK subsets for Japanese / Simplified Chinese).
    private SpriteBatch _spriteBatch = null!;
    private SpriteFont? _font;
    private SpriteFont? _latinFont;
    private SpriteFont? _cjkJpFont;
    private SpriteFont? _cjkScFont;

    /// <summary>NPC roster, or null when unresolved (dialog disabled).</summary>
    private IReadOnlyList<NpcProfile>? _roster;

    // ONE AssetLoader for the whole game; device assigned once in
    // LoadContent. Missing files degrade, never throw.
    private readonly AssetLoader _assets;
    private readonly ThemePackStore _themeStore;

    // Session backend/GPU overrides set by Settings → Save (in-memory;
    // the same picks are persisted in settings.json and re-applied at
    // the next engine construction via the persisted fallback in
    // RaonRuntimeConfig.Build). Env vars stay authoritative. Null = no override.
    private RaonBackendMode? _backendOverride;
    private int? _gpuOverride;
    private string? _vulkanDeviceOverride;
    private InferenceType? _inferenceTypeOverride;

    /// <summary>Render-thread epilogue snapshot (unused: completion is drained on the render thread).</summary>
    private sealed record EpilogueSnapshot(
        string CampaignId,
        CampaignMeta Meta,
        string CampaignName,
        int Day,
        string CastleVariant,
        EpilogueInput Input);

    /// <param name="opts">Host options (save-root override).</param>
    public TownGame(TownGameOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts);

        // Root resolution before the window opens (failure exits 1).
        _repository = new SaveRepository(opts.Root);
        // Settings loaded before the window so saved resolution drives it.
        _settingsRepository = new SettingsRepository(_repository.Root);
        _settings = _settingsRepository.Load();
        ApplyUiCulture(_settings.Language);
        _themeStore = new ThemePackStore(
            ThemePackStore.ResolveDefaultBuiltInRoot(),
            ThemePackStore.ResolveUserRoot(_repository.Root));
        _assets = new AssetLoader(ThemePackRegistry.Current.AssetsRoot);

        // Roster before the window: unresolved -> degrade; malformed
        // throws (do not catch).
        _roster = NpcRoster.LoadDefault();
        if (_roster is null)
        {
            Console.Error.WriteLine("[town] npcs.json unresolved — dialog disabled");
        }

        // No engine here: LLM loads only in CampaignLoadingScene.
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = _settings.ResolutionWidth,
            PreferredBackBufferHeight = _settings.ResolutionHeight,
        };
        Content.RootDirectory = "Content";
        IsMouseVisible = true;

        // VirtualScreen maps 1024x576 onto any backbuffer.
        Window.AllowUserResizing = true;

        // Title pushed through the normal stack; loaded by host LoadContent.
        _titleScene = new TitleScene(this);
        PushScene(_titleScene);
    }

    /// <summary>Save repository (root resolved in the ctor).</summary>
    public SaveRepository Repository => _repository;

    /// <summary>Theme pack store (built-ins + user themes).</summary>
    internal ThemePackStore ThemeStore => _themeStore;

    /// <summary>Town state (all null at the title); render-thread only.</summary>
    public TownState TownState => _state;

    /// <summary>Shared SpriteBatch (created in LoadContent).</summary>
    internal SpriteBatch Batch => _spriteBatch;

    /// <summary>Shared Dialogue font, or null if load failed.</summary>
    internal SpriteFont? Font => _font;

    /// <summary>Session backend/GPU picks (null = no override).</summary>
    internal RaonBackendMode? BackendOverride => _backendOverride;

    internal int? GpuOverride => _gpuOverride;

    /// <summary>Session GPU device pick (<c>"Vulkan&lt;n&gt;"</c>), or null for auto/CPU.</summary>
    internal string? VulkanDeviceOverride => _vulkanDeviceOverride;

    /// <summary>Session inference-type pick (Settings → Save), or null when none. Wins over the persisted <c>inference_type</c> at the next <c>RaonRuntimeConfig.Build</c>, but not over <c>LLMRPG_INFERENCE_TYPE</c>.</summary>
    internal InferenceType? InferenceTypeOverride => _inferenceTypeOverride;

    /// <summary>Active persisted settings.</summary>
    internal GameSettings Settings => _settings;

    /// <summary>NPC roster, or null when unresolved.</summary>
    internal IReadOnlyList<NpcProfile>? Roster => _roster;

    /// <summary>Host-owned AssetLoader for scene art.</summary>
    internal AssetLoader Assets => _assets;

    /// <summary>Pushes a scene, loading it immediately if content is ready.</summary>
    public void PushScene(ITownScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);

        _scenes.Add(scene);
        if (_contentLoaded)
        {
            scene.LoadContent(Content, GraphicsDevice);
        }
    }

    /// <summary>Pops the top scene; empty stack exits on next Update.</summary>
    public void PopScene()
    {
        if (_scenes.Count > 0)
        {
            _scenes.RemoveAt(_scenes.Count - 1);
        }
    }

    /// <summary>
    /// All-or-nothing campaign load: fills TownState only after every
    /// file reads. No autosave on load.
    /// </summary>
    /// <param name="campaignId">The campaign id to load.</param>
    /// <param name="error">The failure message (null on success).</param>
    /// <returns>true when all files read and TownState was filled.</returns>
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

            // Resolve theme pack before touching state (missing fails loudly).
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
            // Any read failure: state untouched.
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Returns to (and rebuilds) the title after the epilogue.</summary>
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

    /// <summary>Sets UI culture from the persisted language.</summary>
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
    /// Picks the Dialogue font: CJK UI language wins, else campaign
    /// language; other languages fall back to Latin.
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

    /// <summary>Activates a pack: catalog, asset root, NPC roster.</summary>
    private void ActivateThemePack(ThemePack pack)
    {
        ThemePackRegistry.Set(pack);
        _assets.Root = pack.AssetsRoot;
        _roster = NpcRoster.FromPack(pack);
    }

    /// <summary>
    /// Writes meta/party/inventory/world atomically. No-op when no
    /// campaign is loaded or it is completed (read-only archive).
    /// Arc/script are factory-written, never autosaved.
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
            return;
        }

        if (string.Equals(meta.Status, CompletedStatus, StringComparison.Ordinal))
        {
            return;
        }

        _repository.WriteCampaignMeta(campaignId, meta);
        _repository.WriteParty(campaignId, party);
        _repository.WriteInventory(campaignId, inventory);
        _repository.WriteWorld(campaignId, world);
    }

    /// <summary>Creates SpriteBatch, loads fonts, walks the scene stack.</summary>
    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);

        // Assign device before the scene walk (LoadTexture needs it).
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
        // No runtime LLM startup (generation only, behind the title).
    }

    /// <summary>Loads one font; missing asset logs and returns null.</summary>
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

    /// <summary>Stores session backend/GPU picks (in-memory only).</summary>
    internal bool TryApplySettings(RaonBackendMode backend, int gpuLayers, string? vulkanDevice = null)
    {
        _backendOverride = backend;
        _gpuOverride = gpuLayers;
        _vulkanDeviceOverride = gpuLayers <= 0 ? null : GameSettings.NormalizeVulkanDevice(vulkanDevice);
        return true;
    }

    /// <summary>
    /// Persists settings (including the GPU layer count and pinned
    /// Vulkan device), stores the inference overrides, applies resolution.
    /// Returns false with <paramref name="error"/> on write failure.
    /// </summary>
    internal bool TrySaveSettings(
        GameSettings settings, RaonBackendMode backend, int gpuLayers, string? vulkanDevice, out string? error)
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
            _gpuOverride = normalized.GpuLayers;
            _vulkanDeviceOverride = normalized.VulkanDevice;
            _inferenceTypeOverride = normalized.InferenceType;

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
    /// Hands keyboard to the top scene; both exit paths Autosave first.
    /// TryCompleteCampaign runs before the scene acts.
    /// </summary>
    protected override void Update(GameTime gameTime)
    {
        if (_scenes.Count == 0)
        {
            Autosave();
            Exit();
            return;
        }

        TryCompleteCampaign();

        KeyboardState keyboard = Keyboard.GetState();
        ITownScene scene = _scenes[^1];
        scene.Update(keyboard);
        if (scene.ExitRequested)
        {
            Autosave();
            Exit();
            return;
        }

        base.Update(gameTime);
    }

    /// <summary>Draws the top scene; empty stack draws nothing.</summary>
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

    /// <summary>On an ending state: mark completed, push ChronicleScene.</summary>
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
