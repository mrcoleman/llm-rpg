using LlmRpg.Game.Scenes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using GameBase = Microsoft.Xna.Framework.Game;

namespace LlmRpg.Game;

/// <summary>
/// MonoGame grid viewer: a minimal <see cref="GameBase"/> host around
/// <see cref="PocGridScene"/>, rendering saved dungeon grids
/// (dungeons/dg_*.json). Run with <c>--grid &lt;campaign dir&gt;</c>; the
/// viewer never carves/generates.
/// </summary>
/// <remarks>
/// No background work: dungeon files are read in the scene's constructor,
/// before the window opens, and <see cref="LoadContent"/> only creates the
/// batch and font — so Update/Draw need no lock.
/// </remarks>
public class GridViewerGame : GameBase
{
    private const int WindowWidth = 1024;
    private const int WindowHeight = 760; // fits a 24x24 floor + ruler + legend + hint line

    private readonly GraphicsDeviceManager _graphics;
    private readonly PocGridScene _scene;

    /// <param name="gridDirectory">
    /// A campaign directory (dungeons/dg_*.json + campaign.json). Load
    /// failures throw here, before the window opens.
    /// </param>
    public GridViewerGame(string gridDirectory)
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = WindowWidth,
            PreferredBackBufferHeight = WindowHeight,
        };
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        _scene = new PocGridScene(gridDirectory);
    }

    protected override void LoadContent()
    {
        _scene.LoadContent(Content, GraphicsDevice);
    }

    protected override void Update(GameTime gameTime)
    {
        KeyboardState keyboard = Keyboard.GetState();
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed ||
            keyboard.IsKeyDown(Keys.Escape))
        {
            Exit();
        }

        _scene.Update(keyboard);
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        _scene.Draw(GraphicsDevice);
        base.Draw(gameTime);
    }
}
