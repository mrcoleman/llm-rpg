using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// POC 2 T3.2 — the OPTIONAL MonoGame dungeon-walk scene: lists the
// campaign's TRAVELABLE dungeons — the M9 rule via the shared
// QuestOps.IsTravelable helper (M9 / D-M9-1, re-pinned from M4 T2.1 / D2:
// an index entry qualifies when its status is "accessible", NO quest entry
// references its id with !Visible (the story gate) AND NO POSTED
// (visible+hidden) quest references its id unless another quest referencing
// it is already unlocked (the story-gate escape — the QuestOps header
// carries the full rule + the owner-approved deviation from D2's
// posted-never-locks clause; WalkCommand.SelectTravelableDungeon and
// LabyrinthScene.BuildTravelableList share the same helper, and this scene
// keeps the FULL list in index order, not just the first), and Enter starts
// a DungeonRunner walk on the selection. T3.2
// replaces the T3.1 stub with the real walk mode: the
// D11 placeholder first-person view (facing-based quads tinted by the
// LegendOrder palette), cell-by-cell movement (D2 — arrows/WASD + gamepad;
// the phase-3 controls rework remaps it 3D-style, FACING-RELATIVE: W/S =
// forward/backward step along/away from the facing, A/D = in-place turns),
// the HUD + blocked-move status flash, and the drained tile events kept
// fresh for T3.4's toasts. T3.3 adds the minimap panel (the right quarter
// of the window hosts it). T3.4 adds the tile-event toasts (the LAST 3
// drained events, stacked over the view's floor band — pins 2/3), the K/V
// debug actions (D5 simulated key hand-off / D7 simulated battle victory —
// pins 4/5), the state-aware rendering (an unlocked door renders open, a
// cleared M/Q cell renders as floor, an opened chest renders dimmed —
// view + minimap, pin 7) and the mode-aware Escape/Back ownership (walk →
// list, list → exit — pin 1). T3.5 adds the save wiring (D12 — the runner's
// state + its fired flags union-merged into world.json on dungeon exit AND on
// every floor change, mirroring WalkCommand's persist section), the HUD's
// dungeon name + theme segment and the debug fps counter (§21.2's "frame rate
// on target hardware" — T4.2 records the measured number). §12.5: "story
// dungeons appear only when their quest is visible".
//
// Threading contract (Game1 / reuse map §4): the dialogue scene runs engine
// work on the thread pool and guards render state under a lock; this scene
// has no background work at all — every campaign file is read and parsed
// BEFORE the window opens (ctor, via DungeonWalkGame's ctor), so
// Update/Draw only touch render-thread state and need no lock. The scene
// never carves/generates and never reads state files itself (D1 —
// DungeonRunner.Load owns the missing-state-file → Spawn fallback).
public sealed class DungeonWalkScene
{
    private const int Margin = 16; // Game1's text margin

    // Blocked-move status flash duration (pin 3): ~500 ms; a newer block
    // overwrites, an expired flash renders nothing.
    private const long BlockedFlashMs = 500;

    // T3.4 toast queue (pin 2): the LAST 3 drained tile events stay
    // visible (newest LAST); newer events push older toasts out — no
    // expiry/timer in T3.4 (T3.5 may add polish).
    private const int MaxToasts = 3;

    // Left-thumbstick hysteresis (pin 10): a move fires when the dominant
    // axis magnitude ≥ StickFireThreshold; the stick re-arms once the
    // magnitude drops below StickRearmThreshold ("re-arm on neutral").
    private const float StickFireThreshold = 0.4f;
    private const float StickRearmThreshold = 0.25f;

    // The fixed A.2 legend order (# . + D C U N T M Q E X *), with the short
    // names and per-tile colors — the same table as PocGridScene (T5.5) /
    // GridAsciiRenderer; T3.3's minimap reuses it too (D11).
    private static readonly (char Glyph, string Name, Color Color)[] LegendOrder =
    [
        ('#', "wall", Color.Gray),
        ('.', "floor", Color.DarkGray),
        ('+', "door", Color.Gold),
        ('D', "locked", Color.DarkGoldenrod),
        ('C', "chest", Color.Orange),
        ('U', "up", Color.Cyan),
        ('N', "down", Color.SteelBlue),
        ('T', "teleport", Color.Magenta),
        ('M', "monster", Color.Red),
        ('Q', "quest", Color.Yellow),
        ('P', "poi", Color.MediumPurple),
        ('E', "entrance", Color.LimeGreen),
        ('X', "exit", Color.Lime),
        ('*', "decor", Color.SlateGray),
        ('~', "water", Color.DeepSkyBlue),
        ('%', "sewage", Color.OliveDrab),
        ('^', "pit", Color.Indigo),
        ('=', "lava", Color.OrangeRed),
        (':', "mire", Color.SaddleBrown),
        ('_', "void", Color.MediumPurple),
    ];

    // Derived from LegendOrder (single source of truth): the tile name +
    // color lookup for the first-person view — the same lenient pattern as
    // PocGridScene.TileColors.
    private static readonly Dictionary<char, (string Name, Color Color)> TileInfo =
        LegendOrder.ToDictionary(entry => entry.Glyph, entry => (entry.Name, entry.Color));

    // D11 view-color adjustments (the card's legibility intent, pin 5): the
    // wall renders DARK — PocGridScene's wall Gray (128) darkened ~0.4×
    // (51,51,51) — and the floor renders LIGHT — a warm light gray
    // distinctly brighter than the LegendOrder floor DarkGray (169). Every
    // other tile keeps its LegendOrder color verbatim.
    private static readonly Color WallViewColor = new(51, 51, 51);
    private static readonly Color FloorViewColor = new(214, 204, 192);

    // Theme-neutral dark warm grays for the view's ceiling/floor bands —
    // they must read as "not a tile" (D11), unlike the light floor tile.
    private static readonly Color CeilingBandColor = new(36, 30, 26);
    private static readonly Color FloorBandColor = new(52, 42, 36);

    // T3.3 minimap fog-of-war: unvisited cells draw NEAR-BLACK — clearly
    // darker than every tile color (including the dark wall (51,51,51))
    // and the view's floor bands, so the unexplored grid reads as "not yet
    // seen" against the dark window background (24,22,20).
    private static readonly Color MinimapUnvisitedColor = new(16, 15, 14);

    // T3.4 (D6): an opened chest renders DIMMED — the LegendOrder Orange
    // (255,165,0) darkened ~0.5× on the RGB channels (128,83,0), alpha
    // pinned to 255. Built EXPLICITLY: MonoGame's Color * float multiplies
    // ALPHA too (T3.2's pitfall), so a dimmed color must never come from a
    // scalar multiply.
    private static readonly Color OpenedChestColor = new(128, 83, 0);

    // One row of the travelable list (pins 3/5) — the display data behind
    // each row: a world.json DungeonIndexEntry when the dungeon has one (the
    // normal path), else the DungeonFile read for a --dungeon override whose
    // id is not in the index. Same row format either way.
    private readonly record struct TravelableDungeon(string Id, string ThemeId, int Floors, int Level);

    private readonly SaveRepository _repo;
    private readonly string _campaignId;
    private readonly string _campaignName;
    private readonly IReadOnlyList<TravelableDungeon> _travelable;
    private int _selectedIndex;

    // Walk mode (pin 6 — T3.2–T3.5 build on these): null in list mode; Enter
    // on a selection loads the runner and switches the scene into walk mode.
    // The scene never reads state files itself — DungeonRunner.Load handles
    // the missing-state-file → Spawn fallback (D1).
    private DungeonRunner? _runner;
    private string _dungeonId = "";

    // T3.2 walk-mode state: the tile events drained after the last
    // operation (the T3.2 contract — the field stays fresh so the runner's
    // queue never grows; T3.4 feeds the drained events into the rolling
    // toast queue below), the blocked-move status flash text + its expiry
    // (Environment.TickCount64 — pin 1, real time, no host change), and
    // the left-thumbstick re-arm flag (pin 10).
    private IReadOnlyList<TileEvent> _lastEvents = [];

    // T3.4 toast queue (pin 2): the drained tile events — a rolling list,
    // NEWEST LAST, capped at MaxToasts. Scene state, NOT runner state —
    // it survives a floor change (pin 11) and clears on ReturnToList
    // (pin 1).
    private readonly List<TileEvent> _toasts = [];
    private string _blockedFlash = "";
    private long _blockedUntilMs;
    private bool _stickArmed = true;

    // T3.5 fps counter (pin 6): walk-mode frames ONLY — the number T4.2
    // records is the walking fps, so the count rides the walk-mode draw
    // frames (DrawWalkMode's top) and is recomputed once per ~1 s window.
    // ints/longs only — the counter itself creates no per-frame GC churn
    // beyond the HUD string the HUD already builds.
    private int _frameCount;
    private long _fpsWindowStartMs = Environment.TickCount64;
    private int _fps;

    private SpriteBatch _spriteBatch = null!;

    // Pin 6: the single 1×1 white texture every view quad is tinted from
    // (created in LoadContent — no per-frame texture creation).
    private Texture2D _whiteTexture = null!;

    private SpriteFont? _font;

    // Edge detection for key navigation (a held key fires once per press).
    private KeyboardState _previousKeyboard = new();

    // Gamepad edge detection (pin 10 + T3.4 pin 1): the D-pad buttons AND
    // the Back button fire once per press, like the keyboard's
    // _previousKeyboard — the state is read EVERY frame (both modes) in
    // Update, so the comparison always sees the last frame's buttons.
    private GamePadState _previousGamePad;

    /// <summary>
    /// T3.4 (pin 1): the list-mode EXIT request — set when Escape/Back is
    /// edge-detected while the scene is in LIST mode (the scene owns ALL
    /// escape semantics). The host (DungeonWalkGame.Update) polls the flag
    /// before base.Update and calls Exit when it is set. Walk mode NEVER
    /// sets it — Escape there returns to the list instead (<see
    /// cref="ReturnToList"/>).
    /// </summary>
    public bool ExitRequested { get; private set; }

    /// <param name="campaignDirectory">
    /// The campaign directory ITSELF, laid out <c>&lt;root&gt;/campaigns/
    /// &lt;campaign_id&gt;</c> (the poc1/poc2 harness layout — campaign.json,
    /// world.json, dungeons/*.json). Every file is read and parsed HERE —
    /// before the window opens — so load failures surface as exceptions the
    /// caller (Program.cs) turns into "[explore] …" on stderr + exit 1
    /// without a window.
    /// </param>
    /// <param name="dungeonOverride">
    /// The optional <c>--dungeon &lt;id&gt;</c> override (D8): the id is
    /// validated here via the map-file read (a missing map file throws
    /// before the window opens) and the list then contains EXACTLY that one
    /// dungeon, pre-selected.
    /// </param>
    public DungeonWalkScene(string campaignDirectory, string? dungeonOverride)
    {
        (string campaignId, string root) = ResolveCampaignLayout(campaignDirectory);
        _campaignId = campaignId;
        _repo = new SaveRepository(root);

        // world.json — the quest list + dungeon index behind the M9 rule
        // (QuestOps.IsTravelable — the shared T2.1/D2 refined helper,
        // re-pinned by M9/D-M9-1). A
        // missing/corrupt file throws (FileNotFoundException / JsonException)
        // — Program.cs turns it into "[explore] …" + exit 1 BEFORE the window
        // opens.
        WorldState world = _repo.ReadWorld(_campaignId);

        // Campaign name (pin 2): campaign.json → CampaignMeta.Name, falling
        // back to the directory's last segment on ANY failure (the same
        // tolerance as PocGridScene.ReadCampaignName). Kept as a scene field
        // — the T3.5 HUD shows it.
        try
        {
            _campaignName = _repo.ReadCampaignMeta(_campaignId).Name;
        }
        catch (Exception)
        {
            _campaignName = _campaignId; // absent / unreadable / malformed
        }

        if (!string.IsNullOrEmpty(dungeonOverride))
        {
            // --dungeon override (pin 5): validate existence via the map-file
            // read — the FileNotFoundException propagates before the window
            // opens — then the list contains EXACTLY that one dungeon,
            // pre-selected. Row data = the world.json index entry when the id
            // has one, else the DungeonFile just read (same row format).
            DungeonFile overrideDungeon = _repo.ReadDungeon(_campaignId, dungeonOverride);
            DungeonIndexEntry? indexEntry = null;
            foreach (DungeonIndexEntry entry in world.Dungeons)
            {
                if (string.Equals(entry.Id, dungeonOverride, StringComparison.Ordinal))
                {
                    indexEntry = entry;
                    break;
                }
            }

            _travelable =
            [
                indexEntry is not null
                    ? new TravelableDungeon(indexEntry.Id, indexEntry.ThemeId, indexEntry.Floors, indexEntry.Level)
                    : new TravelableDungeon(
                        overrideDungeon.Id, overrideDungeon.ThemeId, overrideDungeon.Floors.Count, overrideDungeon.Level),
            ];
            _selectedIndex = 0;
            Console.Out.WriteLine($"[explore] dungeon override: {dungeonOverride}");
        }
        else
        {
            _travelable = BuildTravelableList(world);
            if (_travelable.Count == 0)
            {
                // Defensive only: the stub arc always lists quest 1's dungeon.
                throw new InvalidOperationException(
                    "no travelable dungeon — every accessible dungeon index entry is referenced by a "
                    + "hidden or invisible quest; pass --dungeon <id> to override.");
            }
        }

        Console.Out.WriteLine(
            $"[explore] loaded {_travelable.Count} travelable dungeon(s) from {campaignDirectory} (campaign \"{_campaignName}\")");
    }

    /// <summary>
    /// Creates the SpriteBatch, the single 1×1 white texture (pin 6 — every
    /// view quad is a tinted Draw of it; no per-frame texture creation) and
    /// loads the monospace Dialogue font with Game1's font-fallback
    /// degradation: a load failure only logs "[explore] font unavailable" —
    /// Draw then skips text (the console already carries the load summary).
    /// DefaultCharacter is pinned to '?' too, so a stale content build
    /// degrades to '?' glyphs instead of killing the draw loop (same pattern
    /// as Game1.LoadContent / PocGridScene.LoadContent).
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _spriteBatch = new SpriteBatch(graphicsDevice);

        // Pin 6: ONE 1×1 white texture — every first-person view quad is a
        // tinted Draw of it (no per-frame texture/render-target creation).
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        try
        {
            _font = content.Load<SpriteFont>("Fonts/Dialogue");
            _font.DefaultCharacter ??= '?';
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[explore] font unavailable: {ex.Message}");
        }
    }

    /// <summary>
    /// Key navigation + movement, edge-detected (a held key fires once per
    /// press). List mode — Up/Down move the selection (clamped at the
    /// ends), Enter starts the runner on the selected dungeon and switches
    /// the scene into walk mode. Walk mode (pin 2) — control inputs
    /// (arrows/WASD + gamepad; the phase-3 controls rework's 3D-style,
    /// FACING-RELATIVE mapping) act ONLY here; list inputs ONLY in list
    /// mode. Escape/Back (T3.4, pin 1) — the scene owns ALL escape
    /// semantics: both are edge-detected in BOTH modes (a held key/button
    /// fires once) — walk mode returns to the list (<see
    /// cref="ReturnToList"/>, T3.5 — the exit saves the runner's state +
    /// merges its fired flags into world.json, D12), list
    /// mode sets <see cref="ExitRequested"/> (the host polls it and calls
    /// Exit). The gamepad state is read EVERY frame (both modes — the
    /// host no longer reads it).
    /// </summary>
    public void Update(KeyboardState keyboard)
    {
        // The gamepad read lives HERE (not in walk mode — the host no
        // longer reads it): the D-pad/stick edge detection (pin 10) and the
        // Back-button edge detection (pin 1) both ride on it, and the
        // previous state is stored at the END of Update so every edge
        // comparison sees the last frame's buttons.
        GamePadState gamePad = GamePad.GetState(PlayerIndex.One);
        GamePadState previousGamePad = _previousGamePad;

        // Escape/Back — edge-detected in BOTH modes (pin 1): a held key or
        // button fires ONCE (the _previousKeyboard / _previousGamePad
        // comparisons).
        bool escapePressed = JustPressed(keyboard, Keys.Escape)
            || (gamePad.Buttons.Back == ButtonState.Pressed
                && previousGamePad.Buttons.Back == ButtonState.Released);

        DungeonRunner? runner = _runner;
        if (runner is not null)
        {
            UpdateWalkMode(keyboard, gamePad, previousGamePad, runner);
            if (escapePressed)
            {
                ReturnToList();
            }
        }
        else
        {
            UpdateListMode(keyboard);
            if (escapePressed)
            {
                ExitRequested = true;
            }
        }

        _previousKeyboard = keyboard;
        _previousGamePad = gamePad;
    }

    /// <summary>
    /// List mode: Up/Down move the selection (clamped at the ends), Enter
    /// starts the runner on the selected dungeon and switches the scene
    /// into walk mode. (The _previousKeyboard bookkeeping lives in Update —
    /// both modes share it.)
    /// </summary>
    private void UpdateListMode(KeyboardState keyboard)
    {
        if (JustPressed(keyboard, Keys.Up) && _selectedIndex > 0)
        {
            _selectedIndex--;
        }
        else if (JustPressed(keyboard, Keys.Down) && _selectedIndex < _travelable.Count - 1)
        {
            _selectedIndex++;
        }

        // MonoGame's Keys enum has no separate Return member — Keys.Enter is
        // the main keyboard's return/enter key (both map to it).
        if (JustPressed(keyboard, Keys.Enter))
        {
            StartWalk(_travelable[_selectedIndex].Id);
        }
    }

    /// <summary>
    /// Walk mode (pin 2/3 + the phase-3 controls rework): control inputs
    /// act ONLY here — the 3D-style, FACING-RELATIVE mapping (owner
    /// feedback on T3.2's absolute-direction controls): forward (Up/W,
    /// D-pad Up, stick-Y+) steps along the facing
    /// (<see cref="DungeonRunner.Move"/>), backward (Down/S, D-pad Down,
    /// stick-Y−) steps away from the facing with the facing PRESERVED
    /// (<see cref="DungeonRunner.MoveBackward"/>), and left/right (Left/A,
    /// D-pad Left/Right, stick-X±) rotate IN PLACE (<see
    /// cref="DungeonRunner.TurnLeft"/> / <see cref="DungeonRunner.TurnRight"/>).
    /// Each accepted input runs the op, then the MOVES always drain the
    /// tile events into the rolling toast queue (pin 2 —
    /// <see cref="DrainToasts"/>; the runner's queue never grows; turns
    /// emit no events) and flash the status line on a blocked outcome
    /// (~500 ms; a newer block overwrites). T3.4 adds the debug actions
    /// (pins 4/5): K runs <see cref="DungeonRunner.TryUnlockDoor"/> (D5 —
    /// the simulated key hand-off) and V runs <see
    /// cref="DungeonRunner.SimulateVictory"/> (D7 — the simulated battle
    /// victory); the runner validates both calls, so pressing K/V in any
    /// other context is a no-op (false, no event) — each is followed by
    /// the same drain.
    /// </summary>
    private void UpdateWalkMode(
        KeyboardState keyboard, GamePadState gamePad, GamePadState previousGamePad, DungeonRunner runner)
    {
        WalkAction? action = KeyboardAction(keyboard);
        if (action is null)
        {
            action = GamePadAction(gamePad, previousGamePad);
        }

        if (action is WalkAction move)
        {
            if (move is WalkAction.TurnLeft or WalkAction.TurnRight)
            {
                // The in-place rotation (3D-style controls): no move, no
                // tile events, no flash — Facing alone changes.
                if (move == WalkAction.TurnLeft)
                {
                    runner.TurnLeft();
                }
                else
                {
                    runner.TurnRight();
                }
            }
            else
            {
                // Forward/backward step along/away from the facing.
                StepResult result = move == WalkAction.Forward
                    ? runner.Move(runner.Facing)
                    : runner.MoveBackward();

                // Pin 2: drain after EVERY move — the drained events join
                // the rolling toast queue (the runner's queue never grows
                // between moves).
                DrainToasts(runner);
                FlashIfBlocked(result);
            }
        }

        // K (D5 — pin 4): the simulated key hand-off — TryUnlockDoor adds
        // the facing LockedDoor's cell to State.UnlockedDoors (a
        // DoorUnlocked event; the door FLAG fires on the later crossing
        // move, not here). The runner validates the target — pressing K
        // when not facing an unlockable door is a no-op (false, no event).
        if (JustPressed(keyboard, Keys.K))
        {
            runner.TryUnlockDoor(runner.Facing);
            DrainToasts(runner);
        }

        // V (D7 — pin 5): the simulated battle victory — SimulateVictory
        // adds the standing cell to State.ClearedCells (+ a monster-
        // purpose FlagSet when one sits there, + the SimulatedVictory
        // event). The runner validates the cell — pressing V elsewhere is
        // a no-op (false, no event).
        if (JustPressed(keyboard, Keys.V))
        {
            runner.SimulateVictory();
            DrainToasts(runner);
        }
    }

    /// <summary>
    /// Walk mode → list mode (T3.4, pin 1 — the Escape/Back rewiring; T3.5
    /// adds the exit save, D12): the exiting runner's state is SAVED and its
    /// fired flags union-merged into world.json (<see cref="SaveDungeonState"/>)
    /// BEFORE the runner is dropped, then the runner is DROPPED (it is
    /// recreated per entry — StartWalk re-Loads from the state file just
    /// written, resuming position/steps/flags) and the walk-mode state
    /// resets: the event field, the blocked flash (+ its expiry), the toast
    /// queue and the stick re-arm flag.
    /// </summary>
    private void ReturnToList()
    {
        DungeonRunner? runner = _runner;
        if (runner is not null)
        {
            SaveDungeonState(runner); // D12 — save + world-flag merge on exit
        }

        _runner = null;
        _lastEvents = [];
        _blockedFlash = "";
        _blockedUntilMs = 0;
        _toasts.Clear();
        _stickArmed = true;
    }

    /// <summary>
    /// Drains the runner's tile-event queue into the scene's rolling toast
    /// list (pin 2): the drained events APPEND to <c>_toasts</c> (newest
    /// LAST), keeping at most the LAST 3 — older toasts are pushed out by
    /// newer events (no expiry/timer in T3.4; they persist until newer
    /// events push them out). The queue is scene state, NOT runner state —
    /// it survives a floor change (pin 11). The T3.2/T3.3 <c>_lastEvents</c>
    /// field stays fresh so the runner's queue never grows between drains.
    /// T3.5 (pin 3): after the append, when ANY drained event is a
    /// <see cref="TileEventKind.FloorChanged"/> (a stairs landing) OR a
    /// <see cref="TileEventKind.Teleported"/> (a warp landed — the partner
    /// may sit on another floor; a same-floor teleport also changed state,
    /// and the "no pair — stay" variant fires its flag), the state is saved
    /// + the flags merged (<see cref="SaveDungeonState"/>). K/V never emit
    /// these kinds, so those drains stay no-save; per-move saves are out of
    /// scope (the card's triggers are exit + floor change only).
    /// T1.2: the step-counted <see cref="TileEventKind.RandomEncounter"/> is
    /// a toast row like <see cref="TileEventKind.MonsterMarker"/> — it takes
    /// the generic append path and is NOT in the
    /// FloorChanged/Teleported save family.
    /// </summary>
    private void DrainToasts(DungeonRunner runner)
    {
        IReadOnlyList<TileEvent> drained = runner.DrainEvents();
        _lastEvents = drained;

        bool floorChanged = false;
        foreach (TileEvent tileEvent in drained)
        {
            _toasts.Add(tileEvent);
            if (tileEvent.Kind is TileEventKind.FloorChanged or TileEventKind.Teleported)
            {
                floorChanged = true;
            }
        }

        while (_toasts.Count > MaxToasts)
        {
            _toasts.RemoveAt(0);
        }

        if (floorChanged)
        {
            SaveDungeonState(runner); // D12 — save + world-flag merge on floor change
        }
    }

    /// <summary>
    /// T3.5 (pin 4 / D12): persists the dungeon walk state AND merges the
    /// fired flags into world.json. <c>DungeonRunner.Save</c> writes the
    /// state file ONLY — the world-flag merge is the CALLER's job (D12), so
    /// this mirrors WalkCommand's persist section verbatim: existing world
    /// flags keep their order, new flags append in <see
    /// cref="DungeonState.Flags"/> order (ordinal comparison) — idempotent.
    /// NO try/catch (POC 2 scope — WalkCommand doesn't catch either; the
    /// campaign dir is valid by construction).
    /// </summary>
    private void SaveDungeonState(DungeonRunner runner)
    {
        runner.Save(_repo, _campaignId); // the state file ONLY — the merge below is D12's job.

        WorldState finalWorld = _repo.ReadWorld(_campaignId);
        var mergedFlags = new List<string>(finalWorld.Flags);
        foreach (string flag in runner.State.Flags)
        {
            // Union: existing world flags keep their order; new flags append
            // in State.Flags order (ordinal comparison) — idempotent.
            if (!mergedFlags.Contains(flag, StringComparer.Ordinal))
            {
                mergedFlags.Add(flag);
            }
        }

        _repo.WriteWorld(_campaignId, finalWorld with { Flags = mergedFlags });
    }

    /// <summary>
    /// The walk-mode control action an input maps to (the phase-3 controls
    /// rework — 3D-style, FACING-RELATIVE): the forward/backward steps
    /// along/away from the facing and the in-place left/right rotations.
    /// </summary>
    private enum WalkAction
    {
        Forward,
        Backward,
        TurnLeft,
        TurnRight,
    }

    /// <summary>
    /// The keyboard control action (the phase-3 controls rework — 3D-style,
    /// facing-relative): Up/W = step FORWARD along the facing, Down/S =
    /// step BACKWARD (the facing is preserved), Left/A = turn LEFT in
    /// place, Right/D = turn RIGHT in place. Each key is edge-detected (a
    /// held key fires once per press — the _previousKeyboard pattern);
    /// when several fire in one frame the first match wins (the gamepad is
    /// only consulted when the keyboard is idle).
    /// </summary>
    private WalkAction? KeyboardAction(KeyboardState keyboard)
    {
        if (JustPressed(keyboard, Keys.Up) || JustPressed(keyboard, Keys.W))
        {
            return WalkAction.Forward;
        }

        if (JustPressed(keyboard, Keys.Down) || JustPressed(keyboard, Keys.S))
        {
            return WalkAction.Backward;
        }

        if (JustPressed(keyboard, Keys.Left) || JustPressed(keyboard, Keys.A))
        {
            return WalkAction.TurnLeft;
        }

        if (JustPressed(keyboard, Keys.Right) || JustPressed(keyboard, Keys.D))
        {
            return WalkAction.TurnRight;
        }

        return null;
    }

    /// <summary>
    /// The gamepad control action (pin 10 + the phase-3 controls rework)
    /// from the current and previous <see cref="GamePadState"/>: the D-pad
    /// (edge-detected — a held button fires once per press) and the left
    /// thumbstick (dominant axis |X| vs |Y|; a fire when the dominant
    /// magnitude ≥ <see cref="StickFireThreshold"/>, re-arming once it
    /// drops below <see cref="StickRearmThreshold"/> — hysteresis, "re-arm
    /// on neutral"). Both families map to the same facing-relative
    /// <see cref="WalkAction"/> values: Up / stick-Y+ = the forward step,
    /// Down / stick-Y− = the backward step, Left / Right / stick-X− /
    /// stick-X+ = the in-place turns (the XNA convention — positive stick
    /// Y is up — keeps stick-Y+ forward).
    /// </summary>
    private WalkAction? GamePadAction(GamePadState gamePad, GamePadState previous)
    {
        // D-pad: facing-relative actions, edge-detected by manual
        // comparison (the _previousKeyboard pattern — MonoGame exposes the
        // D-pad via GamePadState.DPad's GamePadDPad struct, and
        // GamePadState has no IsButtonPressed(oldState) overload).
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

        // Left thumbstick: dominant axis with hysteresis. While disarmed,
        // only a neutral stick (< StickRearmThreshold) re-arms; while
        // armed, a dominant magnitude ≥ StickFireThreshold fires the
        // action and disarms. Stick-Y dominant: Y > 0 = forward (the XNA
        // convention — positive Y is up), Y < 0 = backward. Stick-X
        // dominant: X > 0 = turn right, X < 0 = turn left.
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

    /// <summary>
    /// Flashes the status line when a step was blocked (pin 3 — ~500 ms;
    /// a newer block overwrites). The turns never reach here (no move, no
    /// blocked outcome).
    /// </summary>
    private void FlashIfBlocked(StepResult result)
    {
        if (result == StepResult.BlockedWall)
        {
            _blockedFlash = "blocked — wall";
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
        else if (result == StepResult.BlockedImpassable)
        {
            _blockedFlash = "blocked — impassable floor";
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
        else if (result == StepResult.BlockedLockedDoor)
        {
            _blockedFlash = "blocked — locked door";
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
    }

    /// <summary>
    /// Renders the current mode: list mode — the title line, one row per
    /// travelable dungeon with the selection marker, and the key hint line;
    /// walk mode (T3.2) — the HUD line, the first-person placeholder view,
    /// the blocked-move status flash and the key hint line (pins 4/8/9).
    /// Mirrors Game1's font degradation: no font → cleared screen, no text
    /// (the failure was logged once in LoadContent).
    /// </summary>
    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(new Color(24, 22, 20)); // Game1's background

        SpriteFont? font = _font;
        if (font is null)
        {
            return;
        }

        Viewport viewport = graphicsDevice.Viewport;
        float lineHeight = font.LineSpacing + 2; // Game1's text line spacing

        _spriteBatch.Begin();

        if (_runner is null)
        {
            DrawListMode(font, viewport, lineHeight);
        }
        else
        {
            DrawWalkMode(font, _runner, viewport, lineHeight);
        }

        _spriteBatch.End();
    }

    /// <summary>
    /// Derives the campaign id and the save-repository root from the campaign
    /// directory (pin 1): campaignId = the directory's last path segment; the
    /// root = the parent's parent WHEN the parent directory is named
    /// "campaigns" (the poc1/poc2 harness layout <c>&lt;root&gt;/campaigns/
    /// &lt;campaign_id&gt;</c> — the directory contains campaign.json,
    /// world.json, dungeons/*.json). Any other layout throws
    /// <see cref="InvalidOperationException"/> naming the expected layout —
    /// Program.cs turns it into "[explore] …" + exit 1 before the window
    /// opens.
    /// </summary>
    private static (string CampaignId, string Root) ResolveCampaignLayout(string campaignDirectory)
    {
        string fullPath = Path.GetFullPath(campaignDirectory);
        string campaignId = Path.GetFileName(fullPath);
        string? parent = Path.GetDirectoryName(fullPath);
        string? root = parent is null ? null : Path.GetDirectoryName(parent);

        if (parent is null || root is null
            || !string.Equals(Path.GetFileName(parent), "campaigns", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"expected a <root>/campaigns/<campaign_id> campaign directory, got: {campaignDirectory}");
        }

        return (campaignId, root);
    }

    /// <summary>
    /// The M9 travelable rule via the shared <see cref="QuestOps.IsTravelable"/>
    /// helper (M9 / D-M9-1, re-pinned from M4 T2.1 / D2 — the same rule
    /// WalkCommand.SelectTravelableDungeon and LabyrinthScene.BuildTravelableList
    /// apply, which picks the FIRST qualifying entry only; this scene keeps
    /// the FULL list): an index entry qualifies when its status is "accessible"
    /// AND NO quest entry references its id with <c>!Visible</c> (the story
    /// gate — §12.5: "story dungeons appear only when their quest is visible")
    /// AND NO POSTED (visible+hidden) quest references its id unless another
    /// quest referencing it is already unlocked (the story-gate escape — the
    /// QuestOps header carries the full rule; D2's posted-never-locks clause
    /// is superseded, owner-approved deviation). Every qualifying entry is
    /// kept, in index order.
    /// </summary>
    private static IReadOnlyList<TravelableDungeon> BuildTravelableList(WorldState world)
    {
        var travelable = new List<TravelableDungeon>();
        foreach (DungeonIndexEntry entry in world.Dungeons)
        {
            if (QuestOps.IsTravelable(world, entry.Id))
            {
                travelable.Add(new TravelableDungeon(entry.Id, entry.ThemeId, entry.Floors, entry.Level));
            }
        }

        return travelable;
    }

    /// <summary>
    /// Enter on a selection (pin 6): <see cref="DungeonRunner.Load"/> the
    /// runner for the selected dungeon — a missing state file falls back to
    /// Spawn at floor-0's entrance inside Load (D1 — the scene never reads
    /// state files itself) — and switch the scene into walk mode. The id is
    /// kept as a scene field for T3.2–T3.5 (the save call and the HUD build
    /// on it). T3.2 renders the walk view + HUD; T3.3 adds the minimap
    /// panel.
    /// </summary>
    private void StartWalk(string dungeonId)
    {
        _dungeonId = dungeonId;
        _runner = DungeonRunner.Load(_repo, _campaignId, _dungeonId);
    }

    /// <summary>
    /// List mode: the title line, one row per travelable dungeon
    /// ("<c>id — theme, floors floors, level level</c>", pin 3) with the
    /// <c>'&gt;'</c> selection marker + Gold highlight on the selected row,
    /// and the key hint line. Glyph coverage: the em dash and · are inside
    /// the Dialogue font's regions (General Punctuation / Latin-1), but the
    /// arrows ↑/↓ are NOT — the hint spells them "Up/Down" instead.
    /// </summary>
    private void DrawListMode(SpriteFont font, Viewport viewport, float lineHeight)
    {
        _spriteBatch.DrawString(
            font, $"{_campaignName} — travelable dungeons", new Vector2(Margin, Margin), Color.GhostWhite);

        float y = Margin + lineHeight;
        for (int i = 0; i < _travelable.Count; i++)
        {
            TravelableDungeon dungeon = _travelable[i];
            bool selected = i == _selectedIndex;
            string marker = selected ? "> " : "  ";
            string row = $"{marker}{dungeon.Id} — {dungeon.ThemeId}, {dungeon.Floors} floors, level {dungeon.Level}";
            _spriteBatch.DrawString(
                font, row, new Vector2(Margin, y), selected ? Color.Gold : Color.LightGray);
            y += lineHeight;
        }

        _spriteBatch.DrawString(
            font,
            "Up/Down: select · Enter: enter · Esc: quit",
            new Vector2(Margin, viewport.Height - Margin - font.LineSpacing),
            Color.Gray);
    }

    /// <summary>
    /// Walk mode (T3.2 + T3.3 + T3.4 + T3.5): the HUD line (pin 8 — floor
    /// k/N 0-based, T3.5's dungeon name + theme, the party position, the D2
    /// facing letter, the step count, T3.4's flag-set + opened-chest counts
    /// and T3.5's debug fps counter — the name/theme segment is dropped when
    /// the full line overflows the viewport), the first-person placeholder
    /// view (pin 4 — facing-based quads in the LEFT 3/4 of the window,
    /// state-aware per T3.4), T3.3's minimap panel in the RIGHT QUARTER
    /// (fog-of-war + player marker, state-aware per T3.4), the T3.4 toast
    /// queue over the view's floor band (pin 2 — the LAST 3 drained events),
    /// the status strip (pin 6 — the flash-strip row's priority chain:
    /// blocked flash → monster prompt → locked-door prompt) and the key
    /// hint line (pin 9). Mirrors Game1's font degradation: no font →
    /// cleared screen, no text.
    /// </summary>
    private void DrawWalkMode(SpriteFont font, DungeonRunner runner, Viewport viewport, float lineHeight)
    {
        // T3.5 fps counter (pin 6): walk-mode frames ONLY (the number T4.2
        // records is the walking fps) — the count rides the draw frames,
        // recomputed once per ~1 s window. ints/longs only; no per-frame
        // allocation beyond the HUD string the HUD already builds.
        long now = Environment.TickCount64;
        long elapsed = now - _fpsWindowStartMs;
        if (elapsed >= 1000)
        {
            _fps = (int)(_frameCount * 1000L / elapsed);
            _frameCount = 0;
            _fpsWindowStartMs = now;
        }

        _frameCount++;

        // HUD (pin 8 + T3.5): floor k/N (0-based — the T3.1 header convention
        // and the headless transcript), the dungeon name + theme (T3.5), the
        // party position, the D2 facing letter, the step count — plus T3.4's
        // flag-set and opened-chest counts (pin 8: "· flags
        // {State.Flags.Count} · chests {State.OpenedChests.Count}") and
        // T3.5's fps counter ("· fps {fps}", last). Defensive width: when the
        // full line (with name/theme) overflows the viewport, the
        // "· {Name} ({ThemeId})" segment is dropped — the shortened line
        // always fits (~70 chars at size 18). One MeasureString per frame.
        string hud =
            $"floor {runner.FloorIndex}/{runner.Dungeon.Floors.Count} · {runner.Dungeon.Name} ({runner.Dungeon.ThemeId})"
            + $" · ({runner.Position.X},{runner.Position.Y})"
            + $" · facing {FacingLetter(runner.Facing)} · steps {runner.State.StepsTaken}"
            + $" · flags {runner.State.Flags.Count} · chests {runner.State.OpenedChests.Count}"
            + $" · fps {_fps}";

        if (font.MeasureString(hud).X > viewport.Width - 2 * Margin)
        {
            hud =
                $"floor {runner.FloorIndex}/{runner.Dungeon.Floors.Count}"
                + $" · ({runner.Position.X},{runner.Position.Y})"
                + $" · facing {FacingLetter(runner.Facing)} · steps {runner.State.StepsTaken}"
                + $" · flags {runner.State.Flags.Count} · chests {runner.State.OpenedChests.Count}"
                + $" · fps {_fps}";
        }

        _spriteBatch.DrawString(font, hud, new Vector2(Margin, Margin), Color.GhostWhite);

        // View geometry (pin 4): the view fills the LEFT 3/4 of the window,
        // between the HUD line and the hint line; the flash strip sits
        // below the view. The RIGHT QUARTER hosts T3.3's minimap panel.
        int viewWidth = viewport.Width * 3 / 4;
        int viewTop = Margin + (int)lineHeight + 8;
        int hintTop = viewport.Height - Margin - (int)font.LineSpacing;
        int flashY = hintTop - (int)lineHeight - 4;
        Rectangle view = new(0, viewTop, viewWidth, flashY - 8 - viewTop);

        DrawFirstPersonView(font, runner, view);

        // T3.4 toast queue (pins 2/3): the LAST 3 drained tile events,
        // stacked UPWARD from the view's bottom-left edge (newest at the
        // bottom) over the dark floor band — the line format is the
        // headless transcript's "{Kind} — {Detail}" half, verbatim (the
        // chest line's Detail IS the item display name). No
        // expiry/timer: the queue persists until newer events push older
        // toasts out; it never overlaps the HUD, the hint line, the flash
        // strip (8 px below the view) or the minimap panel (right quarter).
        int toastTop = view.Bottom - _toasts.Count * (int)lineHeight;
        for (int i = 0; i < _toasts.Count; i++)
        {
            TileEvent toast = _toasts[i];
            _spriteBatch.DrawString(
                font,
                $"{toast.Kind} — {toast.Detail}",
                new Vector2(view.X + 8f, toastTop + i * lineHeight),
                ToastColor(toast.Kind));
        }

        // Minimap panel (T3.3): the RIGHT QUARTER (x ≥ viewWidth) inset by a
        // Margin on each side; vertically from the view's top down to just
        // above the flash strip row — the panel never overlaps the view,
        // the HUD/hint lines or the flash strip.
        Rectangle panel = new(
            viewWidth + Margin, viewTop,
            viewport.Width - viewWidth - 2 * Margin,
            flashY - 4 - viewTop);
        DrawMinimapPanel(font, runner, panel, lineHeight);

        // Status strip (pin 6 — the flash-strip row, priority order): (1)
        // the active blocked flash ("blocked — wall"/"blocked — locked
        // door", OrangeRed) wins while its ~500 ms window is open; (2)
        // else standing on an uncleared M/Q cell → the D7 monster prompt
        // (the party id resolves scene-side, pin 6 — NOT parsed out of
        // event Details); (3) else facing a locked-but-not-unlocked door →
        // the D5 key-hand-off prompt; (4) else nothing.
        if (Environment.TickCount64 < _blockedUntilMs)
        {
            DrawStatusLine(font, _blockedFlash, Color.OrangeRed, viewWidth, flashY);
        }
        else if (StandingOnUnclearedMonster(runner))
        {
            string prompt =
                $"Monster here — combat TBD (party: {ResolveMonsterPartyId(runner)}) — press V to simulate victory";
            DrawStatusLine(font, prompt, Color.Red, viewWidth, flashY);
        }
        else if (FacingLockedDoor(runner))
        {
            DrawStatusLine(
                font, "Locked — press K to simulate handing over the key", Color.DarkGoldenrod, viewWidth, flashY);
        }

        // Hint line (pin 9) — documents the phase-3 controls rework's
        // facing-relative mapping (W/S forward/backward, A/D in-place
        // turns) + T3.4's debug keys (K unlock / V simulate) and the Esc
        // semantics (walk mode goes BACK to the list, not quit). Glyph
        // coverage: "·" is inside the Dialogue font's regions (Latin-1);
        // the arrows ↑/↓ are NOT (the keys are named by letter here).
        _spriteBatch.DrawString(
            font,
            "W/S: forward/back · A/D: turn · K: unlock · V: simulate · Esc: back",
            new Vector2(Margin, viewport.Height - Margin - font.LineSpacing),
            Color.Gray);
    }

    /// <summary>
    /// Draws one centered status line on the flash-strip row (pin 6's
    /// priority chain decides WHICH line — this only places it): centered
    /// under the view, at the flash-strip y.
    /// </summary>
    private void DrawStatusLine(SpriteFont font, string text, Color color, int viewWidth, float y)
    {
        float x = (viewWidth - font.MeasureString(text).X) / 2f;
        _spriteBatch.DrawString(font, text, new Vector2(x, y), color);
    }

    /// <summary>
    /// The D11 placeholder first-person view (pin 4): a facing-based camera
    /// — the front cell's tile tints the large central quad, the 90°-left/
    /// right side cells tint the narrower edge quads, and theme-neutral
    /// dark bands frame the top (ceiling) and bottom (floor plane). Every
    /// quad is a tinted Draw of the single 1×1 white texture (pin 6 — no
    /// per-frame texture creation; the rectangles are stack structs).
    /// Out-of-bounds cells read as wall (pin 4). T3.4 (pin 7): the tile
    /// colors/names are STATE-AWARE — <see cref="CellTile"/> returns the
    /// neighbor cell's coordinates too, so each cell key is built ONCE per
    /// visible cell and <see cref="ViewColor"/>/<see cref="TileName"/>
    /// consult the runner's runtime state (an unlocked LockedDoor renders
    /// as the open door, a cleared M/Q cell as floor, an opened chest
    /// dimmed). The facing letter + front tile name overlay the view's
    /// top-left edge (pin 7).
    /// </summary>
    private void DrawFirstPersonView(SpriteFont font, DungeonRunner runner, Rectangle view)
    {
        Grid grid = runner.CurrentGrid;
        (int X, int Y) position = runner.Position;
        Direction facing = runner.Facing;
        DungeonState state = runner.State;
        int floor = runner.FloorIndex;

        // The three visible cells (front + 90° sides) — the neighbor
        // coordinates come back with the tile so each cell key is built
        // ONCE per visible cell (pin 7 — no second key build per cell).
        (TileCode? Tile, (int X, int Y) Cell) front = CellTile(grid, position, facing);
        (Direction Left, Direction Right) sides = SideDirections(facing);
        (TileCode? Tile, (int X, int Y) Cell) left = CellTile(grid, position, sides.Left);
        (TileCode? Tile, (int X, int Y) Cell) right = CellTile(grid, position, sides.Right);

        string frontKey = DungeonCells.CellKey(floor, front.Cell.X, front.Cell.Y);
        string leftKey = DungeonCells.CellKey(floor, left.Cell.X, left.Cell.Y);
        string rightKey = DungeonCells.CellKey(floor, right.Cell.X, right.Cell.Y);

        // View proportions (pin 4): dark ceiling/floor bands top/bottom,
        // the central quad large, the side quads narrower — integer rects
        // keep the quads flush (no seams from float truncation).
        int bandHeight = view.Height * 16 / 100;
        int sideWidth = view.Width * 16 / 100;
        int midTop = view.Y + bandHeight;
        int midHeight = view.Height - 2 * bandHeight;
        int centralWidth = view.Width - 2 * sideWidth;

        // Ceiling + floor bands — theme-neutral dark warm grays ("not a
        // tile", D11).
        _spriteBatch.Draw(_whiteTexture, new Rectangle(view.X, view.Y, view.Width, bandHeight), CeilingBandColor);
        _spriteBatch.Draw(
            _whiteTexture, new Rectangle(view.X, view.Y + view.Height - bandHeight, view.Width, bandHeight), FloorBandColor);

        // Side quads (narrower) + the central quad (large), tinted by the
        // side / front cells (D11 palette + T3.4 state overrides).
        _spriteBatch.Draw(
            _whiteTexture, new Rectangle(view.X, midTop, sideWidth, midHeight), ViewColor(left.Tile, leftKey, state));
        _spriteBatch.Draw(
            _whiteTexture, new Rectangle(view.Right - sideWidth, midTop, sideWidth, midHeight), ViewColor(right.Tile, rightKey, state));
        _spriteBatch.Draw(
            _whiteTexture, new Rectangle(view.X + sideWidth, midTop, centralWidth, midHeight), ViewColor(front.Tile, frontKey, state));

        // Facing indicator + front tile name (pin 7): over the ceiling
        // band — GhostWhite on the dark band stays legible. The name is
        // state-aware too (T3.4): an unlocked door reads "door", a cleared
        // M/Q cell reads "floor".
        _spriteBatch.DrawString(
            font,
            $"facing {FacingLetter(facing)} — {TileName(front.Tile, frontKey, state)}",
            new Vector2(view.X + 8f, view.Y + 4f),
            Color.GhostWhite);
    }

    /// <summary>
    /// T3.3's minimap panel: the current floor's grid at small scale in the
    /// reserved RIGHT QUARTER. FOG-OF-WAR (D11): visited cells draw their
    /// tile color through the SAME <see cref="ViewColor"/> palette as the
    /// first-person view (view + minimap stay visually consistent),
    /// unvisited cells draw near-black, and the player's cell draws its
    /// tile color PLUS a bright white inner square on top — unmistakable at
    /// 8 px. Source of truth: <c>runner.State.Visited</c> (D1 — the scene
    /// never reads state files); floor changes (stairs/teleport) redraw the
    /// new floor automatically because <c>CurrentGrid</c>/<c>FloorIndex</c>
    /// change with the runner — no event handling. Row 0 of the map is the
    /// TOP row (y = 0 — D2, same orientation as the grid text rows).
    /// T3.4 (pin 7) makes the visited-cell color STATE-AWARE (the same
    /// ViewColor path as the first-person view): an unlocked LockedDoor
    /// renders as the open door, a cleared M/Q cell as floor, an opened
    /// chest dimmed — the map file is never mutated; only the rendering
    /// consults the runtime-state overrides.
    ///
    /// Rendering (no per-frame allocations beyond strings): every cell is a
    /// tinted Draw of the single 1×1 white texture (rectangles are stack
    /// structs; the colors are the static palette fields); the only
    /// per-frame allocations are the header/legend strings (same pattern as
    /// the HUD line) and the per-cell <c>CellKey</c> strings the visited
    /// lookup needs.
    /// </summary>
    private void DrawMinimapPanel(SpriteFont font, DungeonRunner runner, Rectangle panel, float lineHeight)
    {
        Grid grid = runner.CurrentGrid;
        (int X, int Y) position = runner.Position;

        // Cell size: 8 px when it fits, scaled down defensively (integer
        // math) if a floor ever exceeds the panel; the header and the
        // legend each reserve one text row + a small gap.
        int headerHeight = (int)lineHeight;
        int gap = 4;
        int cell = Math.Min(8, Math.Min(
            panel.Width / grid.Width,
            (panel.Height - 2 * headerHeight - 2 * gap) / grid.Height));
        cell = Math.Max(1, cell);

        int gridWidth = cell * grid.Width;
        int gridHeight = cell * grid.Height;

        // Vertically center the header + grid + legend block in the panel
        // (the centering is the scene's call); the grid and both text rows
        // share the block's left edge, centered horizontally in the panel.
        int blockHeight = 2 * headerHeight + 2 * gap + gridHeight;
        int blockY = panel.Y + Math.Max(0, (panel.Height - blockHeight) / 2);
        int gridX = panel.X + (panel.Width - gridWidth) / 2;
        int gridTop = blockY + headerHeight + gap;

        // Header: floor k/N (0-based — consistent with the walk HUD line).
        _spriteBatch.DrawString(
            font, $"floor {runner.FloorIndex}/{runner.Dungeon.Floors.Count}",
            new Vector2(gridX, blockY), Color.GhostWhite);

        // Fog-of-war (D11): visited cells draw their tile color via the
        // STATE-AWARE ViewColor (T3.4, pin 7); unvisited cells draw
        // near-black. The visited set is the runner's (D1 — source of
        // truth); the per-cell Contains check is the prescribed lookup —
        // no per-frame HashSets/Lists.
        //
        // Pin 7: ONE cell key per cell — the key built for the visited
        // check is REUSED for the render adjustments (no second key build
        // per cell).
        IReadOnlyList<string> visited = runner.State.Visited;
        DungeonState state = runner.State;
        int floor = runner.FloorIndex;
        for (int row = 0; row < grid.Height; row++)
        {
            int cellY = gridTop + row * cell;
            for (int col = 0; col < grid.Width; col++)
            {
                string cellKey = DungeonCells.CellKey(floor, col, row);
                bool seen = visited.Contains(cellKey);
                Color color = seen ? ViewColor(grid.Get(col, row), cellKey, state) : MinimapUnvisitedColor;
                _spriteBatch.Draw(_whiteTexture, new Rectangle(gridX + col * cell, cellY, cell, cell), color);
            }
        }

        // Player marker: the player's cell already drew its tile color (it
        // is always visited); overlay a bright white inner square — inset
        // cell/4 (2 px at 8 px cells), unmistakable at 8 px. The runner
        // keeps the position in bounds; the InBounds check is defensive.
        if (grid.InBounds(position.X, position.Y))
        {
            int inset = cell / 4;
            _spriteBatch.Draw(
                _whiteTexture,
                new Rectangle(
                    gridX + position.X * cell + inset,
                    gridTop + position.Y * cell + inset,
                    cell - 2 * inset,
                    cell - 2 * inset),
                Color.White);
        }

        // Legend hint: one line under the grid, Gray like the other hint
        // lines. Glyph coverage: plain ASCII — safe in the Dialogue font.
        _spriteBatch.DrawString(
            font, "minimap: visited cells only",
            new Vector2(gridX, gridTop + gridHeight + gap), Color.Gray);
    }

    /// <summary>
    /// The 90°-left/right side directions of a facing (pin 4): North → W/E,
    /// East → N/S, South → E/W, West → S/N. The _ arm is unreachable — D2
    /// defines N/E/S/W only (Facing comes from the runner).
    /// </summary>
    private static (Direction Left, Direction Right) SideDirections(Direction facing) => facing switch
    {
        Direction.North => (Direction.West, Direction.East),
        Direction.East => (Direction.North, Direction.South),
        Direction.South => (Direction.East, Direction.West),
        Direction.West => (Direction.South, Direction.North),
        _ => (Direction.North, Direction.East), // unreachable — D2 defines N/E/S/W only
    };

    /// <summary>
    /// The tile <paramref name="dir"/> away from <paramref name="position"/>
    /// on <paramref name="grid"/>, PLUS the target cell's coordinates: the
    /// T3.4 state-aware render helpers need the cell (pin 7 — the caller
    /// builds ONE cell key from the coordinates and feeds it to
    /// ViewColor/TileName). Out-of-bounds cells read as wall (pin 4): the
    /// tile is null and the coordinates may lie outside the grid (the
    /// helpers ignore the key for a null tile).
    /// </summary>
    private static (TileCode? Tile, (int X, int Y) Cell) CellTile(Grid grid, (int X, int Y) position, Direction dir)
    {
        (int dx, int dy) = DungeonRunner.Delta(dir);
        (int X, int Y) cell = (position.X + dx, position.Y + dy);
        return (grid.InBounds(cell.X, cell.Y) ? grid.Get(cell.X, cell.Y) : null, cell);
    }

    /// <summary>
    /// The first-person view color of a cell tile (D11 + pin 5 + T3.4's
    /// state-aware overrides, pin 7): null (out of bounds) and Wall render
    /// the DARK wall color, Floor the LIGHT floor color, every other tile
    /// its LegendOrder color verbatim — UNLESS the runtime state overrides
    /// the rendering (the map file is NEVER mutated): an opened chest
    /// (State.OpenedChests) renders DIMMED, an unlocked LockedDoor (State.
    /// UnlockedDoors) renders as the open door ("+"/Gold) and a cleared
    /// M/Q cell (State.ClearedCells) renders as FLOOR — via <see
    /// cref="RenderedTile"/>. <paramref name="cellKey"/> is built by the
    /// CALLER (the minimap reuses its visited-check key — no second key
    /// build per cell, pin 7).
    /// </summary>
    private static Color ViewColor(TileCode? tile, string cellKey, DungeonState state)
    {
        if (tile is not null)
        {
            if (tile == TileCode.Chest && state.OpenedChests.Contains(cellKey))
            {
                return OpenedChestColor; // D6: opened chest — dimmed (view + minimap)
            }

            tile = RenderedTile(tile.Value, cellKey, state); // D5/D7: unlocked door / cleared cell
        }

        return tile switch
        {
            null => WallViewColor, // out of bounds reads as wall (pin 4)
            TileCode.Wall => WallViewColor, // D11: the wall renders DARK (~0.4× Gray)
            TileCode.Floor => FloorViewColor, // D11: the floor renders LIGHT (warm light gray)
            TileCode code => TileInfo[code.ToChar()].Color,
        };
    }

    /// <summary>
    /// The tile a cell RENDERS AS under the runtime-state overrides (T3.4,
    /// pin 7 — D5/D7; the map file is never mutated, only the rendering
    /// consults the overrides): an unlocked LockedDoor (its key in State.
    /// UnlockedDoors) renders as the open Door ("+"/Gold), a cleared
    /// MonsterSpawn/QuestTrigger (its key in State.ClearedCells) renders
    /// as Floor. An opened chest is NOT remapped — it keeps its Chest
    /// identity (name "chest"); its DIMMED color is the opened signal
    /// (<see cref="ViewColor"/>).
    /// </summary>
    private static TileCode RenderedTile(TileCode tile, string cellKey, DungeonState state) => tile switch
    {
        TileCode.LockedDoor when state.UnlockedDoors.Contains(cellKey) => TileCode.Door,
        TileCode.MonsterSpawn or TileCode.QuestTrigger when state.ClearedCells.Contains(cellKey) => TileCode.Floor,
        _ => tile,
    };

    /// <summary>
    /// The front tile's LegendOrder name for the facing overlay (pin 7) —
    /// null (out of bounds) reads as "wall" (pin 4); the same state-aware
    /// remapping as ViewColor applies (T3.4, pin 7): an unlocked door
    /// reads "door", a cleared M/Q cell reads "floor" — an opened chest
    /// keeps "chest" (the dimmed color carries the opened state).
    /// </summary>
    private static string TileName(TileCode? tile, string cellKey, DungeonState state)
    {
        if (tile is not null)
        {
            tile = RenderedTile(tile.Value, cellKey, state);
        }

        return tile is TileCode code ? TileInfo[code.ToChar()].Name : "wall"; // null = out of bounds (pin 4)
    }

    /// <summary>
    /// The toast line color per tile-event kind (pin 3 — the card names the
    /// five core kinds; the pin extends the same palette logic to the
    /// rest): ChestOpened = Orange, FlagSet = Lime, Teleported = Magenta,
    /// FloorChanged = Cyan, MonsterMarker / SimulatedVictory / RandomEncounter
    /// = Red (the monster-encounter family; RandomEncounter is the T1.2
    /// step-counted kind), DoorLocked AND DoorUnlocked = DarkGoldenrod (the
    /// door family), ExitReached = LimeGreen. One mapping for the card's
    /// five + the pin's extensions.
    /// </summary>
    private static Color ToastColor(TileEventKind kind) => kind switch
    {
        TileEventKind.ChestOpened => Color.Orange,
        TileEventKind.FlagSet => Color.Lime,
        TileEventKind.Teleported => Color.Magenta,
        TileEventKind.FloorChanged => Color.Cyan,
        TileEventKind.MonsterMarker or TileEventKind.SimulatedVictory or TileEventKind.RandomEncounter => Color.Red,
        TileEventKind.DoorLocked or TileEventKind.DoorUnlocked => Color.DarkGoldenrod,
        TileEventKind.ExitReached => Color.LimeGreen,
        _ => Color.LightGray, // unreachable — every kind is mapped above
    };

    /// <summary>
    /// The D2 facing letter (N/E/S/W) — the walk-mode HUD line and the
    /// view's facing overlay print the facing as its letter.
    /// </summary>
    private static string FacingLetter(Direction facing) => facing switch
    {
        Direction.North => "N",
        Direction.East => "E",
        Direction.South => "S",
        Direction.West => "W",
        _ => "?",
    };

    /// <summary>
    /// The D7 status check (pin 6): the party stands on an M/Q cell whose
    /// key is NOT in State.ClearedCells yet — the cleared-cell guard also
    /// suppresses the runner's marker re-emission, so the status prompt
    /// and the rendering must agree on "cleared" (a cleared cell shows
    /// nothing here and renders as floor).
    /// </summary>
    private static bool StandingOnUnclearedMonster(DungeonRunner runner)
    {
        (int X, int Y) position = runner.Position;
        TileCode tile = runner.CurrentGrid.Get(position.X, position.Y);
        if (tile is not (TileCode.MonsterSpawn or TileCode.QuestTrigger))
        {
            return false;
        }

        string cellKey = DungeonCells.CellKey(runner.FloorIndex, position.X, position.Y);
        return !runner.State.ClearedCells.Contains(cellKey);
    }

    /// <summary>
    /// The D5 status check (pin 6): the cell in the FACING direction is a
    /// LockedDoor whose key is NOT in State.UnlockedDoors yet — the same
    /// condition <see cref="DungeonRunner.TryUnlockDoor"/> validates, so
    /// the "Locked — press K" prompt only shows while the key hand-off is
    /// still owed (an unlocked door renders open and prompts nothing).
    /// </summary>
    private static bool FacingLockedDoor(DungeonRunner runner)
    {
        (int X, int Y) position = runner.Position;
        (int dx, int dy) = DungeonRunner.Delta(runner.Facing);
        int x = position.X + dx;
        int y = position.Y + dy;
        Grid grid = runner.CurrentGrid;
        if (!grid.InBounds(x, y) || grid.Get(x, y) != TileCode.LockedDoor)
        {
            return false;
        }

        string cellKey = DungeonCells.CellKey(runner.FloorIndex, x, y);
        return !runner.State.UnlockedDoors.Contains(cellKey);
    }

    /// <summary>
    /// Resolves the monster party id for the D7 status prompt (pin 6) —
    /// the SAME resolution order as the runner's marker detail: the floor's
    /// "monster_party" <see cref="FeatureEntry"/> at the cell → its
    /// PartyId; else a monster-purpose <see cref="FlagPlacement"/> at the
    /// cell → its PartyId; else "unknown". Resolved scene-side (pin 6 —
    /// NOT parsed out of event Details).
    /// </summary>
    private static string ResolveMonsterPartyId(DungeonRunner runner)
    {
        (int X, int Y) position = runner.Position;
        int floor = runner.FloorIndex;

        foreach (FeatureEntry feature in runner.Dungeon.Floors[floor].Features)
        {
            if (feature.Kind == "monster_party" && feature.X == position.X && feature.Y == position.Y
                && feature.PartyId is string partyId)
            {
                return partyId;
            }
        }

        foreach (FlagPlacement placement in runner.Dungeon.Flags)
        {
            if (placement.Floor == floor && placement.X == position.X && placement.Y == position.Y
                && string.Equals(placement.Purpose, "monster", StringComparison.Ordinal))
            {
                return placement.PartyId ?? "unknown";
            }
        }

        return "unknown";
    }

    private bool JustPressed(KeyboardState keyboard, Keys key) =>
        keyboard.IsKeyDown(key) && _previousKeyboard.IsKeyUp(key);
}
