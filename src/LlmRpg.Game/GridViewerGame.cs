using LlmRpg.Game.Scenes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using GameBase = Microsoft.Xna.Framework.Game;

namespace LlmRpg.Game;

/// <summary>
/// POC 1 T5.5 — the OPTIONAL MonoGame grid viewer: a minimal <see cref="GameBase"/>
/// host around <see cref="PocGridScene"/>, which renders saved dungeon grids
/// (dungeons/dg_*.json written by the T5.2 CLI) with the monospace Dialogue
/// font. Run it with <c>--grid &lt;campaign dir&gt;</c> (the Program.cs hook);
/// the CLI generates first — the viewer never carves/generates.
/// </summary>
/// <remarks>
/// Threading contract (Game1 / reuse map §4): the dialogue scene runs engine
/// work on the thread pool and guards render state under a lock; this viewer
/// has no background work at all — every dungeon file is read and parsed in
/// the scene's constructor (BEFORE the window opens, so load failures exit 1
/// without a window) and <see cref="LoadContent"/> only creates the batch +
/// font, so Update/Draw touch render-thread state only and need no lock.
/// Font-fallback degradation mirrors Game1.LoadContent.
/// </remarks>
public class GridViewerGame : GameBase
{
    private const int WindowWidth = 1024;
    private const int WindowHeight = 760; // fits a 24x24 floor + ruler + legend + hint line

    private readonly GraphicsDeviceManager _graphics;
    private readonly PocGridScene _scene;

    /// <param name="gridDirectory">
    /// A T5.2 campaign directory (dungeons/dg_*.json + campaign.json). The
    /// caller must have checked that it exists; load failures (missing
    /// dungeons dir, no/invalid dungeon files) throw here — before the window
    /// opens — and Program.cs turns them into "[grid] …" + exit 1.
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
