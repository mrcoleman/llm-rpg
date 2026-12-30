using LlmRpg.Game.Scenes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using GameBase = Microsoft.Xna.Framework.Game;

namespace LlmRpg.Game;

/// <summary>
/// POC 2 T3.1 — the OPTIONAL MonoGame dungeon-walk host: a minimal
/// <see cref="GameBase"/> host around <see cref="DungeonWalkScene"/>, which
/// lists the campaign's travelable dungeons (§12.5 / D8) and starts a
/// <see cref="LlmRpg.Core.Dungeons.DungeonRunner"/> walk on the selection
/// (stub header in T3.1 — T3.2 replaces it with the real walk view). Run it
/// with <c>--explore &lt;campaign dir&gt; [--dungeon &lt;id&gt;]</c> (the
/// Program.cs hook); the POC-1/POC-2 CLI generates first — the host never
/// carves/generates. T3.4 (pin 1): the SCENE owns ALL escape semantics —
/// it edge-detects Escape (keyboard) and Back (gamepad) in BOTH modes
/// (walk → back to the dungeon list, list → <see
/// cref="DungeonWalkScene.ExitRequested"/>); the host only polls the flag
/// before <c>base.Update</c> and calls <see cref="GameBase.Exit"/>.
/// </summary>
/// <remarks>
/// Threading contract (Game1 / reuse map §4): the dialogue scene runs engine
/// work on the thread pool and guards render state under a lock; this host
/// has no background work at all — every campaign file is read and parsed in
/// the scene's constructor (BEFORE the window opens, so load failures exit 1
/// without a window) and <see cref="LoadContent"/> only creates the batch +
/// font, so Update/Draw touch render-thread state only and need no lock.
/// Font-fallback degradation mirrors Game1.LoadContent.
/// </remarks>
public class DungeonWalkGame : GameBase
{
    private const int WindowWidth = 1024;
    private const int WindowHeight = 760; // mirrors GridViewerGame's window

    private readonly GraphicsDeviceManager _graphics;
    private readonly DungeonWalkScene _scene;

    /// <param name="campaignDirectory">
    /// The campaign directory ITSELF, laid out <c>&lt;root&gt;/campaigns/
    /// &lt;campaign_id&gt;</c> (the poc1/poc2 harness layout — contains
    /// campaign.json, world.json, dungeons/*.json). The caller must have
    /// checked that it exists; load failures (bad world.json, missing/invalid
    /// dungeon map files, no travelable dungeon without an override, a
    /// non-<c>campaigns</c> parent layout) throw here — before the window
    /// opens — and Program.cs turns them into "[explore] …" + exit 1.
    /// </param>
    /// <param name="dungeonOverride">
    /// The optional <c>--dungeon &lt;id&gt;</c> override (D8): validated here
    /// via the map-file read (a missing map file throws before the window
    /// opens) and the scene's list then contains EXACTLY that one dungeon,
    /// pre-selected.
    /// </param>
    public DungeonWalkGame(string campaignDirectory, string? dungeonOverride)
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = WindowWidth,
            PreferredBackBufferHeight = WindowHeight,
        };
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        _scene = new DungeonWalkScene(campaignDirectory, dungeonOverride);
    }

    protected override void LoadContent()
    {
        _scene.LoadContent(Content, GraphicsDevice);
    }

    /// <summary>
    /// T3.4 (pin 1): the scene owns ALL escape semantics — it edge-detects
    /// Escape (keyboard) and Back (gamepad) in BOTH modes (a held
    /// key/button fires once): walk mode returns to the dungeon list, list
    /// mode sets <see cref="DungeonWalkScene.ExitRequested"/>. The host
    /// polls the flag BEFORE <c>base.Update</c> and exits when it is set —
    /// the unconditional T3.1 ESC/Back → Exit() check (which fired in walk
    /// mode too) is gone; the host no longer reads the gamepad (the scene
    /// reads it itself, every frame).
    /// </summary>
    protected override void Update(GameTime gameTime)
    {
        KeyboardState keyboard = Keyboard.GetState();

        _scene.Update(keyboard);
        if (_scene.ExitRequested)
        {
            Exit();
            return;
        }

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        _scene.Draw(GraphicsDevice);
        base.Draw(gameTime);
    }
}
