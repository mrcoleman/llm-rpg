using LlmRpg.Core.Themes;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Core.Town;
using LlmRpg.Game.Assets;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// File IO only on explicit actions (entry, successful move, unlock, leave,
// battle outcome, exit); turns/blocked moves never save. Fresh entries roll
// the encounter interval from the campaign seed; resumed entries keep it.
// Entrance prompt arms only after stepping off the entrance cell (or on a
// resumed entry standing on it); tile battles take precedence over random ones.

/// <summary>First-person dungeon walk; drained tile events push <see cref="BattleScene"/>.</summary>
public sealed class DiveScene : ITownScene
{
    private const int Margin = 16;
    private const int CardsDrop = 14; // navigation cards sit at the bottom (no footer hint row)

    private const long BlockedFlashMs = 500;

    // Hysteresis: fire at StickFireThreshold, re-arm below StickRearmThreshold.
    private const float StickFireThreshold = 0.4f;
    private const float StickRearmThreshold = 0.25f;

    // Fallback line height when the host font failed to load.
    private const int EstimatedLineHeight = 22;

    // Keys named by word: arrows are not in the Dialogue font's regions.
    private static string HintText => Loc.Get("Dive_HintText");

    private static string EntrancePromptText => Loc.Get("Dive_EntrancePrompt");

    private static readonly Color EntrancePromptColor = new(236, 210, 154);

    private static string ChestLootTitleText => Loc.Get("Dive_ChestLootTitle");
    private static string ChestLootEquipHintText => Loc.Get("Dive_ChestLootEquipHint");
    private static readonly Color ChestLootTitleColor = new(236, 210, 154);
    private static readonly Color ChestLootHintColor = new(188, 168, 128);

    private static string LevelUpTitleText => Loc.Get("Dive_LevelUpTitle");
    private static readonly Color LevelUpTitleColor = new(236, 210, 154);
    private static readonly Color LevelUpLineColor = Color.GhostWhite;

    private const int DecorSpriteCount = 3;

    private static readonly Color BackgroundColor = new(24, 22, 20);

    private static readonly (char Glyph, string Name)[] LegendOrder =
    [
        ('#', Loc.Get("Dive_TileWall")),
        ('.', Loc.Get("Dive_TileFloor")),
        ('+', Loc.Get("Dive_TileDoor")),
        ('D', Loc.Get("Dive_TileLocked")),
        ('C', Loc.Get("Dive_TileChest")),
        ('U', Loc.Get("Dive_TileUp")),
        ('N', Loc.Get("Dive_TileDown")),
        ('T', Loc.Get("Dive_TileTeleport")),
        ('M', Loc.Get("Dive_TileMonster")),
        ('Q', Loc.Get("Dive_TileQuest")),
        ('P', Loc.Get("Dive_TilePoi")),
        ('E', Loc.Get("Dive_TileEntrance")),
        ('X', Loc.Get("Dive_TileExit")),
        ('*', Loc.Get("Dive_TileDecor")),
        ('~', Loc.Get("Dive_TileWater")),
        ('%', Loc.Get("Dive_TileSewage")),
        ('^', Loc.Get("Dive_TilePit")),
        ('=', Loc.Get("Dive_TileLava")),
        (':', Loc.Get("Dive_TileMire")),
        ('_', Loc.Get("Dive_TileVoid")),
    ];

    private static readonly Dictionary<char, string> TileNameByGlyph =
        LegendOrder.ToDictionary(entry => entry.Glyph, entry => entry.Name);

    private readonly RaycastView _raycast = new();
    private readonly DiveChart _chart = new();

    // Esc/Back closes the map before the dive-exit path runs.
    private bool _mapExpanded;

    // False on fresh entry; arms after stepping off the entrance cell.
    private bool _entrancePromptArmed;

    // Modal notice: any key/button dismisses it; Update swallows all input while shown.
    private string? _chestLootItem;
    private bool _chestLootEquippable;

    private readonly List<CharacterLevelUp> _levelUps = [];

    private readonly TownGame _host;

    private readonly string _campaignId;
    private readonly long _campaignSeed;
    private readonly StoryArcFile _arc;

    private readonly DungeonRunner _runner;

    private string _blockedFlash = "";
    private long _blockedUntilMs;

    private bool _stickArmed = true;

    private KeyboardState _previousKeyboard = new();
    private GamePadState _previousGamePad;

    // The resume resync (raised when this scene pushes BattleScene/EquipScene/
    // StatusScene): the pop frame's held key would otherwise read as a fresh
    // edge against the frozen bookkeeping, and the in-memory TownState is
    // stale after repo writes — the resume frame resyncs both before any
    // edge detection (so a carried-over key can never phantom-act).
    private bool _resumeResync;

    private Texture2D _whiteTexture = null!;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    private static readonly Dictionary<string, Texture2D?> _characterArtCache = [];
    private readonly Dictionary<string, Texture2D?> _partyArt = [];

    // Static per-theme cache (process-lifetime constants, render-thread only).
    private static readonly Dictionary<string, ThemeArt> _themeArtCache = [];

    private ThemeArt _themeArt = null!; // set in LoadContent from the cache

    private sealed record ThemeArt(
        TilesetTextureSet[] Tilesets, Texture2D[] Decor, Dictionary<string, Texture2D> Monsters, Texture2D? PoiMarker);

    // Loops start on first Update (device ready in game loop); WAV via
    // SoundEffectInstance.IsLooped (DesktopGL media pipeline is OGG-only).
    // StopThemeLoops on exit/defeat — the only paths that pop this scene.
    private SoundEffect? _ambienceEffect;
    private SoundEffect? _musicEffect;
    private SoundEffectInstance? _ambienceLoop;
    private SoundEffectInstance? _musicLoop;
    private bool _themeAudioPending; // start the loops on the first Update

    /// <summary>Always false: Esc pops one level, never exits the game.</summary>
    public bool ExitRequested => false;

    /// <summary>Loads campaign + dungeon state (file IO allowed: before first fed frame).</summary>
    public DiveScene(TownGame host, string dungeonId)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrEmpty(dungeonId);

        _host = host;
        TownState state = host.TownState;

        // The loud named-field guards (a null is a host bug, not player input).
        _campaignId = state.CampaignId
            ?? throw new InvalidOperationException(
                "TownState.CampaignId is null — the host must load a campaign before LabyrinthScene pushes DiveScene (a host bug, not player input).");
        _arc = state.Arc
            ?? throw new InvalidOperationException(
                "TownState.Arc is null — the host must load all five campaign files (T3.1's ReadArc fill) before LabyrinthScene pushes DiveScene (a host bug, not player input).");
        if (state.Meta is null || state.Party is null || state.Inventory is null || state.World is null)
        {
            throw new InvalidOperationException(
                "TownState is not fully loaded (Meta/Party/Inventory/World null) — the host must load a campaign before LabyrinthScene pushes DiveScene (a host bug, not player input).");
        }

        // TownState resync on entry (explicit Enter action — the threading
        // contract allows it here, before the first fed frame).
        ResyncTownStateFromRepo();
        _campaignSeed = state.Meta!.Seed;

        // DungeonRunner.Load: the immutable map + the runtime state (missing
        // state file → Spawn inside Load). An unknown dungeon id fails the
        // map-file read — wrapped into a loud named throw.
        try
        {
            _runner = DungeonRunner.Load(host.Repository, _campaignId, dungeonId);
        }
        catch (FileNotFoundException ex)
        {
            throw new InvalidOperationException(
                $"Unknown dungeon id \"{dungeonId}\" — no map file for campaign \"{_campaignId}\" (DungeonRunner.Load).",
                ex);
        }

        // A fresh entry (Spawn leaves the interval 0) rolls the §12.8
        // interval deterministically from the campaign seed; a resumed state
        // keeps its persisted interval + step counter (§12.5). The interval
        // > 0 check BEFORE the roll is also the fresh/resumed discriminator
        // for the entrance prompt: a resumed entry standing on the entrance
        // cell arms it immediately; a fresh entry spawns there UNARMED (no
        // prompt on the first frame).
        bool resumedEntry = _runner.State.EncounterInterval > 0;
        if (_runner.State.EncounterInterval <= 0)
        {
            _runner.RollEncounters(_campaignSeed);
        }

        _entrancePromptArmed = resumedEntry && IsOnEntranceCell();

        // The smooth camera starts snapped to the runner's logical
        // spawn/resume pose (no sweep across the map on entry).
        _raycast.SnapCamera(_runner);

        // The born-mid-flow gate: the Enter that pushed this scene from
        // LabyrinthScene is still held on the first fed frame (the default
        // bookkeeping reads every key as a fresh edge) — raising the resume
        // flag makes frame 1 resync the bookkeeping + TownState BEFORE any
        // edge detection, so the carried-over key can never phantom-interact
        // or phantom-leave through the entrance prompt.
        _resumeResync = true;
    }

    /// <summary>Loads theme art, overlays, portraits and audio (LoadContent-only; static theme cache).</summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        string themeId = _runner.Dungeon.ThemeId;
        AssetLoader assets = _host.Assets;
        string cacheKey = $"{assets.Root}|{themeId}";
        if (!_themeArtCache.TryGetValue(cacheKey, out ThemeArt? art))
        {
            var tilesetPathSets = new List<TilesetTextures>();
            var hazardPaths = new List<(TileCode Tile, string Path)>();
            try
            {
                ThemeDef theme = ThemeCatalog.ById(themeId);
                int tilesetCount = DungeonTilesets.TilesetsOf(theme).Count;
                for (int i = 0; i < tilesetCount; i++)
                {
                    tilesetPathSets.Add(DungeonTilesets.TexturesOf(theme, i));
                }
                hazardPaths.AddRange(DungeonTilesets.HazardTexturesOf(theme));
            }
            catch (KeyNotFoundException)
            {
                tilesetPathSets.Add(DungeonTilesets.DefaultTextures(themeId));
            }

            Texture2D?[] LoadTextures(IReadOnlyList<string> paths)
            {
                var loaded = new Texture2D?[paths.Count];
                for (int i = 0; i < paths.Count; i++)
                {
                    loaded[i] = assets.LoadTexture(paths[i]);
                }
                return loaded;
            }

            // Absent files stay null; renderer falls back to procedural hazard palette.
            var hazardTextures = new Dictionary<TileCode, Texture2D?>();
            foreach ((TileCode tile, string path) in hazardPaths)
            {
                hazardTextures[tile] = assets.LoadTexture(path);
            }

            TilesetTextureSet[] tilesets = tilesetPathSets
                .Select(set => new TilesetTextureSet(
                    LoadTextures(set.Walls),
                    LoadTextures(set.Floors),
                    LoadTextures(set.Ceilings),
                    LoadTextures(set.Doors),
                    hazardTextures))
                .ToArray();

            // Contiguous decor_01.. prefix; a gap stops the walk.
            List<Texture2D> decor = [];
            for (int i = 1; i <= DecorSpriteCount; i++)
            {
                Texture2D? sprite = assets.LoadTexture($"themes/{themeId}/decor_{i:00}.png");
                if (sprite is null)
                {
                    break;
                }

                decor.Add(sprite);
            }

            // Monster billboard art by MonsterArtMap key; absent → generated fallback.
            Dictionary<string, Texture2D> monsters = new(StringComparer.Ordinal);
            try
            {
                foreach (string key in MonsterArtMap.ArtKeysForTheme(themeId))
                {
                    Texture2D? texture = assets.LoadTexture($"monsters/{key}.png");
                    if (texture is not null)
                    {
                        monsters[key] = texture;
                    }
                }
            }
            catch (KeyNotFoundException)
            {
                // Unknown theme id: generated fallback still renders.
            }

            Texture2D? poiMarker = assets.LoadTexture($"themes/{themeId}/poi_marker.png");
            art = new ThemeArt(tilesets, decor.ToArray(), monsters, poiMarker);
            _themeArtCache[cacheKey] = art;
        }

        _themeArt = art;

        _raycast.LoadContent(
            graphicsDevice,
            _whiteTexture,
            _themeArt.Tilesets,
            _themeArt.Decor,
            _themeArt.Monsters,
            themeId,
            _themeArt.PoiMarker);
        _cardArt = HeroCardArt.Load(_host.Assets);
        _chart.LoadContent(graphicsDevice, _whiteTexture, _cardArt);

        PartyFile? party = _host.TownState.Party;
        if (party is not null)
        {
            foreach (Character member in party.Active)
            {
                string? path = ResolveCharacterPortraitPath(member);
                if (path is null)
                {
                    _partyArt[member.Id] = null;
                    continue;
                }

                string portraitCacheKey = $"{_host.Assets.Root}|{path}";
                if (!_characterArtCache.TryGetValue(portraitCacheKey, out Texture2D? portrait))
                {
                    portrait = _host.Assets.LoadTexture(path);
                    _characterArtCache[portraitCacheKey] = portrait;
                }

                _partyArt[member.Id] = portrait;
            }
        }

        // Absent/decode-failed audio degrades to silence.
        try
        {
            _ambienceEffect = assets.LoadSfx($"themes/{themeId}/ambience.wav");
            _musicEffect = assets.LoadSfx($"themes/{themeId}/music.wav");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[dive] theme audio load failed ({themeId}): {ex.Message}");
            _ambienceEffect = null;
            _musicEffect = null;
        }

        _themeAudioPending = _ambienceEffect is not null || _musicEffect is not null;
    }

    /// <summary>Starts theme loops on first Update; best-effort, logs once on failure.</summary>
    private void StartThemeLoops()
    {
        try
        {
            if (_ambienceEffect is not null)
            {
                _ambienceLoop = _ambienceEffect.CreateInstance();
                _ambienceLoop.IsLooped = true;
                _ambienceLoop.Play();
            }

            if (_musicEffect is not null)
            {
                _musicLoop = _musicEffect.CreateInstance();
                _musicLoop.IsLooped = true;
                _musicLoop.Play();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[dive] theme audio playback failed: {ex.Message}");
            StopThemeLoops();
        }
    }

    /// <summary>Stops/disposes theme loops (exit + defeat only).</summary>
    private void StopThemeLoops()
    {
        StopAndDispose(_ambienceLoop);
        StopAndDispose(_musicLoop);
        _ambienceLoop = null;
        _musicLoop = null;
    }

    private static void StopAndDispose(SoundEffectInstance? instance)
    {
        if (instance is null)
        {
            return;
        }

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

    /// <summary>One frame: edge-detected walk/turn/strafe/interact, overlays, modal notices, exit. File IO only on explicit actions.</summary>
    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            // The resume frame (a pushed scene's pop): resync the
            // bookkeeping + TownState BEFORE any edge detection so a held
            // pop key neither phantom-exits nor acts, and the in-memory
            // state matches the repo.
            _resumeResync = false;
            _previousKeyboard = keyboard;
            _previousGamePad = GamePad.GetState(PlayerIndex.One);
            _stickArmed = true;
            ResyncTownStateFromRepo();
        }

        // Start the theme loops on the FIRST frame (one-shot: the pending
        // flag clears here, so a battle resume never restarts them — the
        // loops run until the exit/defeat seam stops them).
        if (_themeAudioPending)
        {
            _themeAudioPending = false;
            StartThemeLoops();
        }

        GamePadState gamePad = GamePad.GetState(PlayerIndex.One);
        GamePadState previousGamePad = _previousGamePad;

        bool escapePressed = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape)
            || (gamePad.Buttons.Back == ButtonState.Pressed
                && previousGamePad.Buttons.Back == ButtonState.Released);

        bool mapPressed = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.M)
            || (gamePad.Buttons.Y == ButtonState.Pressed
                && previousGamePad.Buttons.Y == ButtonState.Released);

        // X → EquipScene (the chest-loot fast path); keyboard Y →
        // StatusScene (gamepad Y stays the map toggle).
        bool equipPressed = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.X)
            || (gamePad.Buttons.X == ButtonState.Pressed
                && previousGamePad.Buttons.X == ButtonState.Released);
        bool statusPressed = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Y);

        // Chest loot modal notice: while it shows, EVERY input is swallowed
        // and ANY key/button press dismisses it (a notice, not a choice).
        // Phantom-safe by construction: no scene push/pop happens, so
        // refreshing the previous-state snapshots on the dismiss frame is
        // enough (the dismissing press reads as held next frame — no fresh
        // edge). The camera keeps easing behind the notice.
        if (_chestLootItem is not null)
        {
            if (AnyInputJustPressed(keyboard, _previousKeyboard, gamePad, previousGamePad))
            {
                _chestLootItem = null;
                _chestLootEquippable = false;
            }

            _raycast.UpdateCamera(_runner);
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            return;
        }

        // Battle victory level-up follow-up — modal like the chest-loot
        // notice: swallows walk/exit input until any key/button dismisses it.
        if (_levelUps.Count > 0)
        {
            if (AnyInputJustPressed(keyboard, _previousKeyboard, gamePad, previousGamePad))
            {
                _levelUps.Clear();
            }

            _raycast.UpdateCamera(_runner);
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            return;
        }

        if (_mapExpanded)
        {
            // While the cartography overlay is open, Esc/M close it and
            // every walk input is swallowed (no movement underneath the
            // modal; Esc closes the map BEFORE the dive-exit path can run).
            if (escapePressed || mapPressed)
            {
                _mapExpanded = false;
            }

            _raycast.UpdateCamera(_runner);
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            return;
        }

        if (escapePressed)
        {
            ExitDive();
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            return;
        }

        if (mapPressed)
        {
            _mapExpanded = true;
            _raycast.UpdateCamera(_runner);
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            return;
        }

        // Equip / status overlay entries: raise _resumeResync BEFORE the
        // push so the resumed dive frame resyncs its bookkeeping + live
        // TownState before any edge detection (the battle-push precedent).
        if (equipPressed || statusPressed)
        {
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            if (equipPressed)
            {
                _resumeResync = true;
                _host.PushScene(new EquipScene(_host));
            }
            else
            {
                _resumeResync = true;
                _host.PushScene(new StatusScene(_host));
            }

            return;
        }

        WalkAction? action = KeyboardAction(keyboard);
        if (action is null)
        {
            action = GamePadAction(gamePad, previousGamePad);
        }

        if (action is WalkAction move)
        {
            switch (move)
            {
                case WalkAction.TurnLeft:
                    // In-place rotation: no move, no tile events, no save.
                    _runner.TurnLeft();
                    break;

                case WalkAction.TurnRight:
                    _runner.TurnRight();
                    break;

                case WalkAction.Forward:
                    ExecuteStep(() => _runner.Move(_runner.Facing));
                    break;

                case WalkAction.Backward:
                    ExecuteStep(() => _runner.MoveBackward());
                    break;

                case WalkAction.StrafeLeft:
                    // Facing-relative sideways step (Facing preserved).
                    ExecuteStep(() => _runner.StrafeLeft());
                    break;

                case WalkAction.StrafeRight:
                    ExecuteStep(() => _runner.StrafeRight());
                    break;

                case WalkAction.Interact:
                    // Unlock the locked door ahead when there is one;
                    // the action key never doubles as a forward step.
                    ExecuteInteract();
                    break;
            }
        }

        // A pushed BattleScene owns the frame from now on; this scene pauses
        // underneath until the outcome callback completes (the resumed scene
        // resets its own bookkeeping via _resumeResync).
        _raycast.UpdateCamera(_runner);
        _previousKeyboard = keyboard;
        _previousGamePad = gamePad;
    }

    /// <summary>One step: drain events, grant chest loot, save+merge on success, battle on trigger (tile precedence).</summary>
    private void ExecuteStep(Func<StepResult> step)
    {
        StepResult result = step();

        // Drain after EVERY step (the runner's queue never grows).
        IReadOnlyList<TileEvent> drained = DrainTileEvents();

        // The chest loot grant runs BEFORE the battle push: a chest step can
        // also trip the §12.8 encounter counter (the drain can carry
        // ChestOpened + RandomEncounter), and the inventory write + autosave
        // must not wait on the battle scene.
        GrantChestLoot(drained);

        if (result == StepResult.Moved)
        {
            // Save the dungeon state + merge fired flags on every successful
            // move (explicit action, never per frame).
            _raycast.OnStep();
            PersistDungeonState();

            // The entrance prompt re-arm: stepping OFF the entrance cell
            // arms it, so re-entering the cell (walking back over it, or a
            // Teleport leftover warp to 'E') shows the prompt again. The
            // check runs after EVERY successful move (the stairs/teleport
            // transitions inside the step move the position too).
            if (!IsOnEntranceCell())
            {
                _entrancePromptArmed = true;
            }

            // Point of interest: show its scripted dialogue first; the
            // close callback resolves the flag or starts the encounter.
            if (TryOpenPointOfInterest(drained))
            {
                return;
            }

            // One battle per step — the tile takes precedence when both
            // events fire.
            TryStartBattle(drained);
            return;
        }

        FlashIfBlocked(result);
        _raycast.OnBlocked();
    }

    /// <summary>On armed entrance cell: exit flow. Else unlock door ahead. Never moves forward.</summary>
    private void ExecuteInteract()
    {
        // The entrance-tile leave: the prompt names Space/Enter, so the
        // check precedes the unlock path (a locked door ahead is unlocked
        // by stepping off the entrance cell first).
        if (_entrancePromptArmed && IsOnEntranceCell())
        {
            ExitDive();
            return;
        }

        if (_runner.TryUnlockDoor(_runner.Facing))
        {
            DrainTileEvents();
            PersistDungeonState();
        }
    }

    /// <summary>One render frame: raycast background + floating UI, one Begin/End. No file IO.</summary>
    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(BackgroundColor);

        SpriteFont? font = _host.Font;
        if (font is null)
        {
            return; // font unavailable — cleared screen only
        }

        Viewport viewport = VirtualScreen.GetViewport();
        float lineHeight = font.LineSpacing + 2; // Game1's text line spacing

        (Rectangle topBar, string title, string detail, float hudScale) = LayoutTopBar(font, viewport);
        Rectangle view = viewport.Bounds;
        const int sidebarWidth = DiveChart.MiniPanelWidth;
        int sidebarY = topBar.Bottom + 10;
        int sidebarHeight = DiveChart.MiniPanelHeight;
        Rectangle sidebar = new(viewport.Width - Margin - sidebarWidth, sidebarY, sidebarWidth, sidebarHeight);
        int lowerUiBottom = PartyCardPainter.HeroCardsY + CardsDrop - 16;
        int flashY = lowerUiBottom - (int)lineHeight - 4;

        // Entrance prompt geometry: a floating one-line gothic panel centred
        // above the footer hint while the party stands on the armed
        // entrance cell (hidden while the expanded map modal owns the
        // screen); when it shows, the blocked flash stacks above it (no
        // overlap). The text shrinks to fit as a font-metric guard.
        Rectangle entrancePrompt = Rectangle.Empty;
        if (!_mapExpanded && _entrancePromptArmed && IsOnEntranceCell())
        {
            float promptTextWidth = font.MeasureString(EntrancePromptText).X;
            float promptScale = Math.Min(
                1f, (viewport.Width - 2 * Margin - 24f) / Math.Max(1f, promptTextWidth));
            int promptHeight = (int)MathF.Ceiling(font.LineSpacing * promptScale) + 10;
            int promptWidth = (int)MathF.Ceiling(promptTextWidth * promptScale) + 24;
            entrancePrompt = new Rectangle(
                (viewport.Width - promptWidth) / 2,
                lowerUiBottom - promptHeight,
                promptWidth,
                promptHeight);
            flashY = entrancePrompt.Y - (int)lineHeight - 4;
        }

        // Chest loot popup geometry: a short centered panel in the vertical
        // gap between the top HUD bar's bottom edge and the party cards
        // (PartyCardPainter.HeroCardsY), centred in that gap so it clears
        // both; width = the widest line + 24 px padding, height = the line
        // count × the scaled line + 16 px padding. The shrink guard mirrors
        // the entrance prompt's.
        Rectangle chestLootPopup = Rectangle.Empty;
        if (_chestLootItem is not null)
        {
            int popupLines = _chestLootEquippable ? 3 : 2;
            float popupTextWidth = Math.Max(
                font.MeasureString(ChestLootTitleText).X,
                font.MeasureString(Loc.Format("Dive_ChestLootFound", _chestLootItem)).X);
            if (_chestLootEquippable)
            {
                popupTextWidth = Math.Max(
                    popupTextWidth, font.MeasureString(ChestLootEquipHintText).X);
            }

            float popupScale = Math.Min(
                1f, (viewport.Width - 2 * Margin - 24f) / Math.Max(1f, popupTextWidth));
            int popupHeight = (int)MathF.Ceiling(font.LineSpacing * popupScale * popupLines) + 16;
            int popupWidth = (int)MathF.Ceiling(popupTextWidth * popupScale) + 24;
            chestLootPopup = new Rectangle(
                (viewport.Width - popupWidth) / 2,
                (topBar.Bottom + PartyCardPainter.HeroCardsY - popupHeight) / 2,
                popupWidth,
                popupHeight);
        }

        Rectangle levelUpPopup = Rectangle.Empty;
        if (_levelUps.Count > 0)
        {
            int popupLines = 1 + _levelUps.Count;
            float popupTextWidth = font.MeasureString(LevelUpTitleText).X;
            foreach (CharacterLevelUp levelUp in _levelUps)
            {
                popupTextWidth = Math.Max(
                    popupTextWidth, font.MeasureString(FormatLevelUpLine(levelUp)).X);
            }

            float popupScale = Math.Min(
                1f, (viewport.Width - 2 * Margin - 24f) / Math.Max(1f, popupTextWidth));
            int popupHeight = (int)MathF.Ceiling(font.LineSpacing * popupScale * popupLines) + 16;
            int popupWidth = (int)MathF.Ceiling(popupTextWidth * popupScale) + 24;
            levelUpPopup = new Rectangle(
                (viewport.Width - popupWidth) / 2,
                (topBar.Bottom + PartyCardPainter.HeroCardsY - popupHeight) / 2,
                popupWidth,
                popupHeight);
        }

        _raycast.PrepareFrame(_runner, view);

        SpriteBatch batch = _host.Batch;
        VirtualScreen.Begin(batch, graphicsDevice);
        DrawWalkMode(
            batch, font, viewport, lineHeight, topBar, title, detail, hudScale,
            view, sidebar, flashY, entrancePrompt);
        if (_mapExpanded)
        {
            _chart.DrawExpandedMap(
                batch, font, _runner, viewport.Bounds, lineHeight, _raycast.CameraAngle);
        }

        // The chest loot popup draws topmost-last: popup + map are mutually
        // exclusive in practice, but topmost-last is the safe order.
        if (chestLootPopup.Width > 0)
        {
            DrawChestLootPopup(batch, font, chestLootPopup);
        }

        if (levelUpPopup.Width > 0)
        {
            DrawLevelUpPopup(batch, font, levelUpPopup);
        }

        batch.End();
    }

    /// <summary>
    /// The centered two-line top HUD bar (dungeon/floor title + detail line)
    /// scaled to stay within 820 px so it floats over the full-window
    /// raycast (nothing is clipped mid-word).
    /// </summary>
    private (Rectangle Rect, string Title, string Detail, float Scale) LayoutTopBar(
        SpriteFont font, Viewport viewport)
    {
        DungeonRunner runner = _runner;
        string title = Loc.Format("Dive_TopBarTitle", runner.Dungeon.Name, runner.FloorIndex + 1);
        float titleWidth = font.MeasureString(title).X;
        float maxTextWidth = Math.Min(820f, viewport.Width - 2 * Margin - 32f);
        float scale = Math.Min(0.86f, maxTextWidth / Math.Max(1f, titleWidth));
        int width = Math.Min(
            viewport.Width - 2 * Margin,
            (int)MathF.Ceiling(titleWidth * scale) + 28);
        float step = font.LineSpacing * scale + 1f;
        int height = (int)MathF.Ceiling(step) + 12;
        Rectangle rect = new((viewport.Width - width) / 2, 8, width, height);
        return (rect, title, string.Empty, scale);
    }

    /// <summary>Resyncs TownState from the repository (entry, resume, battle outcome).</summary>
    private void ResyncTownStateFromRepo()
    {
        SaveRepository repo = _host.Repository;
        TownState state = _host.TownState;
        state.Meta = repo.ReadCampaignMeta(_campaignId);
        state.Party = repo.ReadParty(_campaignId);
        state.Inventory = repo.ReadInventory(_campaignId);
        state.World = repo.ReadWorld(_campaignId);
    }

    /// <summary>Saves walk state and union-merges fired flags into world.json (existing order kept, new appended).</summary>
    private void PersistDungeonState()
    {
        SaveRepository repo = _host.Repository;
        _runner.Save(repo, _campaignId); // the state file ONLY — the merge below is this method's job.

        WorldState world = repo.ReadWorld(_campaignId);
        var mergedFlags = new List<string>(world.Flags);
        foreach (string flag in _runner.State.Flags)
        {
            if (!mergedFlags.Contains(flag, StringComparer.Ordinal))
            {
                mergedFlags.Add(flag);
            }
        }

        WorldState merged = world with { Flags = mergedFlags };
        InventoryFile inv = repo.ReadInventory(_campaignId);
        CampaignScript? script = _host.TownState.Script;
        if (script is not null)
        {
            ScriptOutcome outcome = ScriptOps.Advance(script, _arc, merged, inv);
            merged = outcome.World;
            inv = outcome.Inventory;
            repo.WriteInventory(_campaignId, inv);
            _host.TownState.Inventory = inv;
        }

        repo.WriteWorld(_campaignId, merged);
        _host.TownState.World = merged;
    }

    private bool TryOpenPointOfInterest(IReadOnlyList<TileEvent> drained)
    {
        foreach (TileEvent tileEvent in drained)
        {
            if (tileEvent.Kind != TileEventKind.PointOfInterest)
            {
                continue;
            }

            string flag = tileEvent.Detail;
            CampaignScript? script = _host.TownState.Script;
            PoiDef? poi = script is null ? null : ScriptOps.PoiByFlag(script, flag);
            if (poi is null)
            {
                _runner.SimulateVictory();
                _runner.DrainEvents();
                PersistDungeonState();
                return false;
            }

            _resumeResync = true;
            _host.PushScene(new DialogScene(
                _host, poi.Title, poi.Paragraphs, () => OnPoiDialogueClosed(poi), events: poi.Events));
            return true;
        }

        return false;
    }

    private void OnPoiDialogueClosed(PoiDef poi)
    {
        // poi.Encounter is authoritative when present; ResolvePoiPartyId
        // validates it (or, for a null/empty encounter, the cell's
        // feature/placement fallback) against the dungeon's theme and
        // returns null for "unknown"/invalid ids — a POI with no usable
        // party id resolves without a battle instead of pushing a plan
        // that would throw in MonsterStats from this dialog callback.
        string? partyId = DungeonBattleFlow.ResolvePoiPartyId(_runner, poi.Encounter);
        if (partyId is not null)
        {
            long battleSeed = DungeonEncounters.BattleSeed(
                _campaignSeed, _runner.Dungeon, _runner.State.StepsTaken);
            DungeonBattlePlan plan = DungeonBattleFlow.PreparePoiBattle(
                _host.Repository, _campaignId, _runner, battleSeed, partyId);
            PushBattle(plan);
            return;
        }

        if (!string.IsNullOrEmpty(poi.Encounter))
        {
            Console.Error.WriteLine(
                $"[dive] POI '{poi.Flag}' encounter '{poi.Encounter}' has no usable party id for theme '{_runner.Dungeon.ThemeId}' — resolving without a battle");
        }

        _runner.SimulateVictory();
        _runner.DrainEvents();
        PersistDungeonState();
        ResyncTownStateFromRepo();
        _resumeResync = true;
    }

    /// <summary>Exit flow: save+merge, advance trip clock once, autosave, pop one level. Corrupt time skips advance only.</summary>
    private void ExitDive()
    {
        PersistDungeonState();
        AdvanceDungeonTripClock(); // exit counts as a trip (D8).

        _host.Autosave(); // §5.2 "dungeon exit" trigger — writes the four autosave files.
        StopThemeLoops(); // the ambience/music loops stop as the dive ends.
        _host.PopScene(); // one level: back to the Labyrinth Entrance list.
    }

    /// <summary>
    /// Applies <see cref="TownTime.AfterDungeonTrip"/> to
    /// <see cref="TownState.Meta"/> — shared by the Esc exit flow and the
    /// TPK flow (a TPK counts as a dungeon trip). A corrupt campaign time
    /// skips the advance + logs (no invented clock value).
    /// </summary>
    private void AdvanceDungeonTripClock()
    {
        TownState state = _host.TownState;
        if (state.Meta is { } meta)
        {
            try
            {
                TimeOfDay current = TownTime.FromJson(meta.Time);
                (int day, TimeOfDay time) = TownTime.AfterDungeonTrip(meta.Day, current);
                state.Meta = meta with { Day = day, Time = TownTime.ToJson(time) };
            }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine(
                    $"[dive] unreadable campaign time \"{meta.Time}\" — clock not advanced: {ex.Message}");
            }
        }
    }

    /// <summary>Starts tile battle (precedence) or random battle, seeded via BattleSeed.</summary>
    private bool TryStartBattle(IReadOnlyList<TileEvent> drained)
    {
        bool hasMonsterMarker = false;
        bool hasRandomEncounter = false;
        foreach (TileEvent tileEvent in drained)
        {
            if (tileEvent.Kind == TileEventKind.MonsterMarker)
            {
                hasMonsterMarker = true;
            }
            else if (tileEvent.Kind == TileEventKind.RandomEncounter)
            {
                hasRandomEncounter = true;
            }
        }

        if (hasMonsterMarker && IsCurrentCellUnclearedMonsterTile())
        {
            long battleSeed = DungeonEncounters.BattleSeed(
                _campaignSeed, _runner.Dungeon, _runner.State.StepsTaken);
            DungeonBattlePlan plan = DungeonBattleFlow.PrepareTileBattle(
                _host.Repository, _campaignId, _runner, battleSeed);
            PushBattle(plan);
            return true;
        }

        if (hasRandomEncounter)
        {
            long battleSeed = DungeonEncounters.BattleSeed(
                _campaignSeed, _runner.Dungeon, _runner.State.StepsTaken);
            DungeonBattlePlan plan = DungeonBattleFlow.PrepareRandomBattle(
                _host.Repository, _campaignId, _runner, battleSeed);
            _runner.AdvanceEncounterPool();
            PushBattle(plan);
            return true;
        }

        return false;
    }

    /// <summary>
    /// True when the runner's current cell is an 'M'/'Q' tile
    /// (MonsterSpawn/QuestTrigger) whose key is not in
    /// <see cref="DungeonState.ClearedCells"/> — the tile-battle trigger
    /// guard (defense in depth on top of the runner's own cleared-cell
    /// suppression: a cleared tile never re-enters battle).
    /// </summary>
    private bool IsCurrentCellUnclearedMonsterTile()
    {
        (int X, int Y) position = _runner.Position;
        Grid grid = _runner.CurrentGrid;
        if (!grid.InBounds(position.X, position.Y))
        {
            return false;
        }

        TileCode tile = grid.Get(position.X, position.Y);
        if (tile is not (TileCode.MonsterSpawn or TileCode.QuestTrigger))
        {
            return false;
        }

        string key = DungeonCells.CellKey(_runner.FloorIndex, position.X, position.Y);
        return !_runner.State.ClearedCells.Contains(key);
    }

    /// <summary>True when standing on floor 0's entrance cell (pure runner read).</summary>
    private bool IsOnEntranceCell()
    {
        if (_runner.FloorIndex != 0)
        {
            return false;
        }

        (int X, int Y) position = _runner.Position;
        Grid grid = _runner.CurrentGrid;
        return grid.InBounds(position.X, position.Y)
            && grid.Get(position.X, position.Y) == TileCode.Entrance;
    }

    /// <summary>Pushes BattleScene with outcome callback, raising _resumeResync before the push.</summary>
    private void PushBattle(DungeonBattlePlan plan)
    {
        InventoryFile inventory = _host.Repository.ReadInventory(_campaignId);
        _resumeResync = true;
        _host.PushScene(new BattleScene(
            _host,
            plan,
            _runner.Dungeon.ThemeId, // scopes the monster-art resolution
            _raycast,                // the combat backdrop IS this scene's
            _runner,                 // dungeon raycast view
            (outcome, result) => OnBattleComplete(plan, outcome, result),
            inventory.Items)); // consumable stock
    }

    /// <summary>Resolves outcome first, then tile mechanics, merge, save; defeat runs TPK flow. Resyncs after every outcome.</summary>
    private void OnBattleComplete(DungeonBattlePlan plan, BattleOutcome outcome, BattleResult result)
    {
        DungeonFile dungeon = _runner.Dungeon;
        CombatFlowResult resolution = CombatFlow.ResolveOutcome(
            _host.Repository,
            _campaignId,
            dungeon.ThemeId,
            dungeon.Level,
            result,
            plan.BattleSeed);

        _levelUps.Clear();
        if (outcome == BattleOutcome.Victory)
        {
            // Follow the victory banner with the characters who leveled up.
            _levelUps.AddRange(resolution.LevelUps);

            if (plan.SourceTileKey is not null)
            {
                // Tile victory: clear the cell + fire the monster flag
                // (SimulateVictory emits FlagSet then SimulatedVictory);
                // drain those events to keep the runner's queue clean.
                _runner.SimulateVictory();
                _runner.DrainEvents();
            }

            // Pinned order: resolve → tile mechanics → merge → save. A
            // random victory mutates no tile; PersistDungeonState is
            // idempotent there (its merge/save complete the pinned order).
            PersistDungeonState();
            FinishBattleAndResumeWalk();
            return;
        }

        if (outcome == BattleOutcome.Fled)
        {
            FinishBattleAndResumeWalk();
            return;
        }

        // Defeat — the TPK flow: state persists (NO dungeon reset), the
        // §12.8 fresh roll resets the encounter counter before save/merge,
        // the trip clock advances, the defeat autosave fires, then DiveScene
        // is popped and the Cathedral wake pushed (fallen stay Hp 0; revive
        // is the cathedral's paid service, the free inn rest is the
        // fallback).
        _runner.RollEncounters(_campaignSeed); // §12.8 fresh roll on TPK re-entry (counter reset).
        PersistDungeonState();                 // runner.Save + flag union-merge (idempotent).
        ResyncTownStateFromRepo();             // dead party Hp 0 + gold penalty from the repo; the Cathedral ctor reads this state.
        AdvanceDungeonTripClock();             // a TPK counts as a dungeon trip (D8).
        _host.Autosave();                      // §5.2 "dungeon defeat" trigger — writes the four autosave files.
        StopThemeLoops();                      // the loops stop as the dive ends (the defeat seam).
        _host.PopScene();                      // pops this DiveScene (BattleScene already popped itself).
        _host.PushScene(new CathedralScene(_host)); // the wake at the Holy Cathedral.
    }

    /// <summary>
    /// The Victory/Fled resume: resyncs <see cref="TownGame.TownState"/>
    /// from the repository and raises <see cref="_resumeResync"/> so the
    /// next frame primes the input bookkeeping (holding the battle's confirm
    /// key cannot phantom-walk or phantom-exit) before the walk resumes.
    /// </summary>
    private void FinishBattleAndResumeWalk()
    {
        ResyncTownStateFromRepo();
        _resumeResync = true;
    }

    /// <summary>
    /// The walk-mode control action an input maps to (facing-relative walk
    /// set + strafes + interact).
    /// </summary>
    private enum WalkAction
    {
        Forward,
        Backward,
        TurnLeft,
        TurnRight,
        StrafeLeft,
        StrafeRight,
        Interact,
    }

    /// <summary>
    /// The keyboard walk action: Up/W step FORWARD, Down/S step BACKWARD,
    /// Left/A + Right/D turn in place, Q/E strafe, Space/Enter interact
    /// (never a movement key). Each key is edge-detected (a held key fires
    /// once); the first match wins and the gamepad is only consulted when
    /// the keyboard is idle.
    /// </summary>
    private WalkAction? KeyboardAction(KeyboardState keyboard)
    {
        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Q))
        {
            return WalkAction.StrafeLeft;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.E))
        {
            return WalkAction.StrafeRight;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Space)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Enter))
        {
            return WalkAction.Interact;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Up)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.W))
        {
            return WalkAction.Forward;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Down)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.S))
        {
            return WalkAction.Backward;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.A))
        {
            return WalkAction.TurnLeft;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.D))
        {
            return WalkAction.TurnRight;
        }

        return null;
    }

    /// <summary>
    /// The gamepad walk action: D-pad move/turn (edge-detected), LB/RB
    /// strafe, A interact, and the left thumbstick (dominant axis,
    /// hysteresis — fires at <see cref="StickFireThreshold"/>, re-arms
    /// below <see cref="StickRearmThreshold"/>). Y (map) and Back
    /// (close map / leave) are handled in <see cref="Update"/>.
    /// </summary>
    private WalkAction? GamePadAction(GamePadState gamePad, GamePadState previous)
    {
        if (gamePad.Buttons.LeftShoulder == ButtonState.Pressed
            && previous.Buttons.LeftShoulder == ButtonState.Released)
        {
            return WalkAction.StrafeLeft;
        }

        if (gamePad.Buttons.RightShoulder == ButtonState.Pressed
            && previous.Buttons.RightShoulder == ButtonState.Released)
        {
            return WalkAction.StrafeRight;
        }

        if (gamePad.Buttons.A == ButtonState.Pressed
            && previous.Buttons.A == ButtonState.Released)
        {
            return WalkAction.Interact;
        }

        if (gamePad.DPad.Up == ButtonState.Pressed && previous.DPad.Up == ButtonState.Released)
        {
            return WalkAction.Forward;
        }

        if (gamePad.DPad.Down == ButtonState.Pressed && previous.DPad.Down == ButtonState.Released)
        {
            return WalkAction.Backward;
        }

        if (gamePad.DPad.Left == ButtonState.Pressed && previous.DPad.Left == ButtonState.Released)
        {
            return WalkAction.TurnLeft;
        }

        if (gamePad.DPad.Right == ButtonState.Pressed && previous.DPad.Right == ButtonState.Released)
        {
            return WalkAction.TurnRight;
        }

        float stickX = gamePad.ThumbSticks.Left.X;
        float stickY = gamePad.ThumbSticks.Left.Y;
        float dominant = Math.Max(Math.Abs(stickX), Math.Abs(stickY));

        if (!_stickArmed)
        {
            if (dominant < StickRearmThreshold)
            {
                _stickArmed = true; // back to neutral — re-arm
            }

            return null;
        }

        if (dominant >= StickFireThreshold)
        {
            _stickArmed = false;
            return Math.Abs(stickX) >= Math.Abs(stickY)
                ? (stickX > 0 ? WalkAction.TurnRight : WalkAction.TurnLeft)
                : (stickY > 0 ? WalkAction.Forward : WalkAction.Backward);
        }

        return null;
    }

    // The chest-loot popup's dismiss-scan enums (cached — Enum.GetValues
    // would allocate per frame otherwise).
    private static readonly Keys[] AllKeys = [.. Enum.GetValues<Keys>()];
    private static readonly Buttons[] AllButtons = [.. Enum.GetValues<Buttons>()];

    /// <summary>
    /// ANY keyboard key or gamepad button edge dismisses the notice (the
    /// notice is not a choice, so no specific key is privileged; edge-only —
    /// a held input from an earlier frame never dismisses).
    /// </summary>
    private static bool AnyInputJustPressed(
        KeyboardState keyboard,
        KeyboardState previousKeyboard,
        GamePadState gamePad,
        GamePadState previousGamePad)
    {
        foreach (Keys key in AllKeys)
        {
            if (keyboard.IsKeyDown(key) && previousKeyboard.IsKeyUp(key))
            {
                return true;
            }
        }

        foreach (Buttons button in AllButtons)
        {
            if (ButtonStateOf(gamePad, button) == ButtonState.Pressed
                && ButtonStateOf(previousGamePad, button) == ButtonState.Released)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// One gamepad button's state by its <see cref="Buttons"/> value (the
    /// D-pad directions live on <see cref="GamePadState.DPad"/>, the rest on
    /// <see cref="GamePadState.Buttons"/> — GamePadButtons has no indexer,
    /// so the mapping is explicit).
    /// </summary>
    private static ButtonState ButtonStateOf(GamePadState gamePad, Buttons button) => button switch
    {
        Buttons.A => gamePad.Buttons.A,
        Buttons.B => gamePad.Buttons.B,
        Buttons.Back => gamePad.Buttons.Back,
        Buttons.BigButton => gamePad.Buttons.BigButton,
        Buttons.Start => gamePad.Buttons.Start,
        Buttons.X => gamePad.Buttons.X,
        Buttons.Y => gamePad.Buttons.Y,
        Buttons.LeftShoulder => gamePad.Buttons.LeftShoulder,
        Buttons.RightShoulder => gamePad.Buttons.RightShoulder,
        Buttons.LeftStick => gamePad.Buttons.LeftStick,
        Buttons.RightStick => gamePad.Buttons.RightStick,
        Buttons.DPadUp => gamePad.DPad.Up,
        Buttons.DPadDown => gamePad.DPad.Down,
        Buttons.DPadLeft => gamePad.DPad.Left,
        Buttons.DPadRight => gamePad.DPad.Right,
        _ => ButtonState.Released,
    };

    /// <summary>Flashes blocked-move line (~500 ms; newer block overwrites).</summary>
    private void FlashIfBlocked(StepResult result)
    {
        if (result == StepResult.BlockedWall)
        {
            _blockedFlash = Loc.Get("Dive_BlockedWall");
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
        else if (result == StepResult.BlockedLockedDoor)
        {
            _blockedFlash = Loc.Get("Dive_BlockedLockedDoor");
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
        else if (result == StepResult.BlockedImpassable)
        {
            _blockedFlash = Loc.Get("Dive_BlockedImpassableFloor");
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
    }

    /// <summary>
    /// Drains the runner's tile-event queue for the battle-trigger
    /// inspection (the queue never grows; there is no display queue — the
    /// tile-event overlay was removed).
    /// </summary>
    /// <returns>The events drained since the last drain, in emission order.</returns>
    private IReadOnlyList<TileEvent> DrainTileEvents()
    {
        return _runner.DrainEvents();
    }

    /// <summary>Grants chest feature item (qty 1) + autosaves; corrupt ids skip silently. Arms loot popup.</summary>
    private void GrantChestLoot(IReadOnlyList<TileEvent> drained)
    {
        bool chestOpened = false;
        foreach (TileEvent tileEvent in drained)
        {
            if (tileEvent.Kind == TileEventKind.ChestOpened)
            {
                chestOpened = true;
                break;
            }
        }

        if (!chestOpened)
        {
            return;
        }

        // The chest feature at the post-move position (the runner's
        // position IS the chest cell — the step that fired the event).
        (int x, int y) = _runner.Position;
        FeatureEntry? entry = null;
        foreach (FeatureEntry feature in _runner.Dungeon.Floors[_runner.FloorIndex].Features)
        {
            if (feature.Kind == "chest" && feature.X == x && feature.Y == y)
            {
                entry = feature;
                break;
            }
        }

        if (entry?.ItemId is not string itemId)
        {
            return; // no chest entry / null ItemId — nothing to grant
        }

        ItemDef item;
        try
        {
            item = ItemCatalog.ById(itemId);
        }
        catch (KeyNotFoundException)
        {
            return; // corrupt/hand-written id — the grant is skipped
        }

        TownState state = _host.TownState;
        if (state.Inventory is not { } inventory)
        {
            return; // defensive — a loaded campaign always fills it
        }

        state.Inventory = InventoryOps.AddItems(inventory, [new InventoryItem(itemId, 1)]);
        _host.Autosave(); // the chest open is an explicit action (§5.2 ADDITIVE)

        // Arm the loot popup AFTER the grant lands (every skip guard above
        // keeps its paths silent — no entry / null ItemId / corrupt id /
        // null inventory show nothing). One step opens at most one chest,
        // so one popup per drain; the equippable check drives the
        // "X opens the EquipScene" hint.
        _chestLootItem = item.Name;
        _chestLootEquippable = EquipOps.Slots.Contains(item.Type, StringComparer.Ordinal);
    }

    /// <summary>Walk frame: full-window raycast + floating HUD, compass, chart, prompts and popups.</summary>
    private void DrawWalkMode(
        SpriteBatch batch,
        SpriteFont font,
        Viewport viewport,
        float lineHeight,
        Rectangle topBar,
        string hudTitle,
        string hudDetail,
        float hudScale,
        Rectangle view,
        Rectangle sidebar,
        int flashY,
        Rectangle entrancePrompt)
    {
        // 1 — full-window raycast background.
        _raycast.DrawView(batch, _runner, view);

        // 2 — floating top HUD bar: gothic chrome + the dungeon/floor title.
        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, topBar, 14);
        float hudX = topBar.X + 14;
        float hudTitleY = topBar.Y + ((topBar.Height - (font.LineSpacing * hudScale)) / 2f);
        batch.DrawString(
            font, hudTitle, new Vector2(hudX, hudTitleY),
            new Color(236, 210, 154), 0f, Vector2.Zero, hudScale, SpriteEffects.None, 0f);
        if (!string.IsNullOrEmpty(hudDetail))
        {
            float hudStep = font.LineSpacing * hudScale + 1f;
            batch.DrawString(
                font, hudDetail, new Vector2(hudX, hudTitleY + hudStep),
                Color.GhostWhite, 0f, Vector2.Zero, hudScale, SpriteEffects.None, 0f);
        }

        // 4 — floating compass overlay (centred directly under the minimap).
        _chart.DrawCompass(
            batch, font, _runner, sidebar, sidebar.Bottom + 8, _raycast.CameraAngle, lineHeight);

        // 5 — floating Labyrinth Chart panel on the right.
        _chart.DrawChartPanel(batch, font, _runner, sidebar, lineHeight, _raycast.CameraAngle);

        // 5b — bottom Guild Party hero cards (shared card system).
        DrawPartyCards(batch, font);

        // 7 — floating blocked-move flash (centered above the footer).
        DrawBlockedFlash(batch, font, viewport, flashY);

        // 9 — the entrance prompt (topmost: the persistent
        // notification over the transient flash; the caller passes
        // Rectangle.Empty while hidden — the expanded map modal owns the
        // screen then, and the party standing on an UNARMED entrance —
        // fresh spawn — shows nothing either).
        if (entrancePrompt.Width > 0)
        {
            DrawEntrancePrompt(batch, font, entrancePrompt);
        }
    }

    /// <summary>
    /// Blocked-move flash on a bordered panel: the text keeps its previous
    /// centred position (shadow + OrangeRed), and a filled UiKit.DrawBox
    /// panel sized to the measured text with padding is drawn behind it so
    /// no bare text floats over the raycast view.
    /// </summary>
    private void DrawBlockedFlash(SpriteBatch batch, SpriteFont font, Viewport viewport, int flashY)
    {
        if (Environment.TickCount64 >= _blockedUntilMs || _blockedFlash.Length == 0)
        {
            return;
        }

        const int padX = 12;
        const int padY = 4;
        float flashWidth = font.MeasureString(_blockedFlash).X;
        Vector2 flashPos = new((viewport.Width - flashWidth) / 2f, flashY);
        int panelWidth = (int)MathF.Ceiling(flashWidth) + 2 * padX;
        if (panelWidth > viewport.Width)
        {
            panelWidth = viewport.Width;
        }

        int panelHeight = font.LineSpacing + 2 * padY;
        int panelX = Math.Clamp((int)MathF.Round(flashPos.X) - padX, 0, Math.Max(0, viewport.Width - panelWidth));
        UiKit.DrawBox(
            batch, _whiteTexture,
            new Rectangle(panelX, flashY - padY, panelWidth, panelHeight),
            UiKit.CeilingBandColor, UiKit.BorderColor);
        batch.DrawString(font, _blockedFlash, flashPos + new Vector2(1f, 1f), Color.Black * 0.85f);
        batch.DrawString(font, _blockedFlash, flashPos, Color.OrangeRed);
    }

    /// <summary>Bottom party hero cards (shared layout/art as town hub and combat).</summary>
    private void DrawPartyCards(SpriteBatch batch, SpriteFont font)
    {
        IReadOnlyList<Character>? active = _host.TownState.Party?.Active;
        if (active is null || active.Count == 0)
        {
            return;
        }

        List<PartyCardPainter.CardData> cards = new(active.Count);
        for (int i = 0; i < active.Count; i++)
        {
            Character member = active[i];
            (int maxHp, int maxTp) = TryDerivePools(member);
            cards.Add(new PartyCardPainter.CardData(
                Name: member.Name,
                ClassName: ResolveClassName(member.ClassId),
                ClassId: member.ClassId,
                Hp: member.Hp,
                MaxHp: maxHp,
                Tp: member.Tp,
                MaxTp: maxTp,
                Art: _partyArt.GetValueOrDefault(member.Id),
                PlaceholderColor: PartyCardPainter.PlaceholderPalette[i % PartyCardPainter.PlaceholderPalette.Length],
                TrailRatio: -1f,
                Alive: member.Hp > 0,
                ActiveTurn: false,
                Targeted: false,
                Hit: false));
        }

        PartyCardPainter.DrawRow(batch, font, _whiteTexture, cards, _cardArt, yOffset: CardsDrop);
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

    private static string ResolveClassName(string classId)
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

    private static string? ResolveCharacterPortraitPath(Character member)
    {
        try
        {
            return PortraitCatalog.CharacterPortraitKey(member);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Entrance prompt panel with shrink-to-fit guard; no per-frame textures.</summary>
    private void DrawEntrancePrompt(SpriteBatch batch, SpriteFont font, Rectangle panel)
    {
        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, panel, 14);

        float textWidth = font.MeasureString(EntrancePromptText).X;
        float scale = Math.Min(1f, (panel.Width - 24f) / Math.Max(1f, textWidth));
        float textHeight = font.LineSpacing * scale;
        Vector2 pos = new(
            panel.X + (panel.Width - textWidth * scale) / 2f,
            panel.Y + (panel.Height - textHeight) / 2f);
        batch.DrawString(
            font, EntrancePromptText, pos + new Vector2(1.2f, 1.2f), Color.Black * 0.85f,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        batch.DrawString(
            font, EntrancePromptText, pos, EntrancePromptColor,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    /// <summary>Chest loot modal popup; each line has its own shrink guard.</summary>
    private void DrawChestLootPopup(SpriteBatch batch, SpriteFont font, Rectangle panel)
    {
        if (_chestLootItem is not string itemName)
        {
            return; // defensive — the caller only passes a live panel
        }

        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, panel, 14);

        // The lines sit in even slots inside the panel's 8 px top/bottom
        // padding (the geometry's height budget).
        int lineCount = _chestLootEquippable ? 3 : 2;
        float lineStep = (panel.Height - 16f) / lineCount;
        float top = panel.Y + 8f;
        float centerX = panel.X + panel.Width / 2f;
        float maxWidth = panel.Width - 24f;

        DrawPopupLine(
            batch, font, ChestLootTitleText, ChestLootTitleColor, centerX, top, maxWidth);
        DrawPopupLine(
            batch, font, Loc.Format("Dive_ChestLootFound", itemName), Color.GhostWhite,
            centerX, top + lineStep, maxWidth);
        if (_chestLootEquippable)
        {
            DrawPopupLine(
                batch, font, ChestLootEquipHintText, ChestLootHintColor,
                centerX, top + 2 * lineStep, maxWidth);
        }
    }

    /// <summary>Level-up follow-up popup, one line per member who leveled up.</summary>
    private void DrawLevelUpPopup(SpriteBatch batch, SpriteFont font, Rectangle panel)
    {
        if (_levelUps.Count == 0)
        {
            return; // defensive — the caller only passes a live panel
        }

        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, panel, 14);

        int lineCount = 1 + _levelUps.Count;
        float lineStep = (panel.Height - 16f) / lineCount;
        float top = panel.Y + 8f;
        float centerX = panel.X + panel.Width / 2f;
        float maxWidth = panel.Width - 24f;

        DrawPopupLine(
            batch, font, LevelUpTitleText, LevelUpTitleColor, centerX, top, maxWidth);
        for (int i = 0; i < _levelUps.Count; i++)
        {
            DrawPopupLine(
                batch, font, FormatLevelUpLine(_levelUps[i]), LevelUpLineColor,
                centerX, top + ((i + 1) * lineStep), maxWidth);
        }
    }

    private static string FormatLevelUpLine(CharacterLevelUp levelUp) =>
        Loc.Format("Dive_LevelUpLine", levelUp.Name, levelUp.PreviousLevel, levelUp.NewLevel);

    /// <summary>One shadowed centred popup line, shrunk to fit maxWidth.</summary>
    private static void DrawPopupLine(
        SpriteBatch batch,
        SpriteFont font,
        string text,
        Color color,
        float centerX,
        float top,
        float maxWidth)
    {
        float textWidth = font.MeasureString(text).X;
        float scale = Math.Min(1f, maxWidth / Math.Max(1f, textWidth));
        Vector2 pos = new(centerX - textWidth * scale / 2f, top);
        batch.DrawString(
            font, text, pos + new Vector2(1.2f, 1.2f), Color.Black * 0.85f,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        batch.DrawString(
            font, text, pos, color,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    /// <summary>State-aware tile in front of the runner, for the facing overlay.</summary>
    private string FrontTileName()
    {
        (int dx, int dy) = DungeonRunner.Delta(_runner.Facing);
        int x = _runner.Position.X + dx;
        int y = _runner.Position.Y + dy;
        Grid grid = _runner.CurrentGrid;
        if (!grid.InBounds(x, y))
        {
            return Loc.Get("Dive_TileWall");
        }

        string key = DungeonCells.CellKey(_runner.FloorIndex, x, y);
        return TileName(grid.Get(x, y), key, _runner.State);
    }

    /// <summary>Tile as rendered under state overrides (unlocked door, cleared M/Q).</summary>
    private static TileCode RenderedTile(TileCode tile, string cellKey, DungeonState state) => tile switch
    {
        TileCode.LockedDoor when state.UnlockedDoors.Contains(cellKey) => TileCode.Door,
        TileCode.MonsterSpawn or TileCode.QuestTrigger or TileCode.PointOfInterest
            when state.ClearedCells.Contains(cellKey) => TileCode.Floor,
        _ => tile,
    };

    /// <summary>LegendOrder name for the facing overlay.</summary>
    private static string TileName(TileCode tile, string cellKey, DungeonState state)
    {
        tile = RenderedTile(tile, cellKey, state);
        return TileNameByGlyph[tile.ToChar()];
    }

    /// <summary>The D2 facing letter (N/E/S/W) — HUD line + view overlay.</summary>
    private static string FacingLetter(Direction facing) => facing switch
    {
        Direction.North => Loc.Get("Dive_FacingNorth"),
        Direction.East => Loc.Get("Dive_FacingEast"),
        Direction.South => Loc.Get("Dive_FacingSouth"),
        Direction.West => Loc.Get("Dive_FacingWest"),
        _ => Loc.Get("Dive_FacingUnknown"),
    };
}
