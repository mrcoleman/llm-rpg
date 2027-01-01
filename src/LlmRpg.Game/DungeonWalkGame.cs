using LlmRpg.Game.Scenes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using GameBase = Microsoft.Xna.Framework.Game;

namespace LlmRpg.Game;

/// <summary>
/// MonoGame dungeon-walk host around <see cref="DungeonWalkScene"/>, which
/// lists the campaign's travelable dungeons and starts a walk on selection.
/// Run with <c>--explore &lt;campaign dir&gt; [--dungeon &lt;id&gt;]</c>;
/// the host never carves/generates. The scene owns all escape semantics;
/// the host polls <see cref="DungeonWalkScene.ExitRequested"/> before
/// <c>base.Update</c> and calls <see cref="GameBase.Exit"/>.
/// </summary>
/// <remarks>
/// No background work: campaign files are read in the scene's constructor,
/// before the window opens, and <see cref="LoadContent"/> only creates the
/// batch and font — so Update/Draw need no lock.
/// </remarks>
public class DungeonWalkGame : GameBase
{
    private const int WindowWidth = 1024;
    private const int WindowHeight = 760; // mirrors GridViewerGame's window

    private readonly GraphicsDeviceManager _graphics;
    private readonly DungeonWalkScene _scene;

    /// <param name="campaignDirectory">
    /// The campaign directory itself (<c>&lt;root&gt;/campaigns/&lt;campaign_id&gt;</c>:
    /// campaign.json, world.json, dungeons/*.json). Load failures throw here,
    /// before the window opens.
    /// </param>
    /// <param name="dungeonOverride">
    /// Optional <c>--dungeon &lt;id&gt;</c>: the scene's list then contains
    /// exactly that one dungeon, pre-selected.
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
    /// The scene owns escape semantics (edge-detected, both modes); the host
    /// polls <see cref="DungeonWalkScene.ExitRequested"/> before
    /// <c>base.Update</c> and exits when set.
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
