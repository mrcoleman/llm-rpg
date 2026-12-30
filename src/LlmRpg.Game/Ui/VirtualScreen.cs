using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace LlmRpg.Game.Ui;

/// <summary>
/// The single UI coordinate system for the game (M-window/HD pass): every
/// scene lays out in fixed VIRTUAL units — a 1024×576 (16:9) canvas — and
/// this class maps that canvas onto whatever backbuffer the window actually
/// has. The window opens at standard HD (<see cref="WindowWidth"/> ×
/// <see cref="WindowHeight"/>, 1920×1080), but the mapping is recomputed
/// from the live backbuffer every frame so a different resolution or a
/// non-16:9 window (including user-resized windows) scales uniformly and
/// letterboxes/pillarboxes instead of stretching or clipping.
///
/// RENDER CONTRACT: scenes call <see cref="Begin"/> instead of
/// <c>SpriteBatch.Begin</c> — it supplies the virtual→backbuffer transform
/// matrix (uniform scale + centered offset) and a scissor rect so draws are
/// clipped to the virtual canvas (letterbox bars stay clean). All existing
/// 1024×576 coordinates, rectangles, and font measurements are virtual
/// units; no scene should read <c>GraphicsDevice.Viewport</c> directly for
/// layout — use <see cref="GetViewport"/> (virtual 1024×576 bounds) or the
/// <see cref="Width"/>/<see cref="Height"/> constants.
///
/// The window opens at 16:9, so at the default size the virtual canvas
/// fills the backbuffer exactly (scale 1.875, no bars). At a non-16:9
/// aspect ratio the unused area is cleared to the scene's background color.
/// </summary>
public static class VirtualScreen
{
    // ═══ Window / video settings (actual backbuffer) ═════════════════════

    /// <summary>The window's default backbuffer width — standard HD (16:9).</summary>
    public const int WindowWidth = 1920;

    /// <summary>The window's default backbuffer height — standard HD (16:9).</summary>
    public const int WindowHeight = 1080;

    // ═══ Virtual canvas (UI design units) ═══════════════════════════════

    /// <summary>The virtual canvas width in UI units.</summary>
    public const int Width = 1024;

    /// <summary>The virtual canvas height in UI units (1024×576 = 16:9).</summary>
    public const int Height = 576;

    /// <summary>The full virtual canvas rectangle.</summary>
    public static readonly Rectangle Bounds = new(0, 0, Width, Height);

    // A single reusable rasterizer state for the scissor-clipped batch
    // (SpriteBatch never mutates it; no per-frame allocation).
    private static readonly RasterizerState ScissorState = new()
    {
        CullMode = CullMode.None,
        ScissorTestEnable = true,
    };

    /// <summary>
    /// The live virtual→backbuffer mapping: uniform scale plus centered
    /// offset. Recomputed from the GraphicsDevice's current backbuffer
    /// dimensions (window resize, different display resolution, etc.).
    /// </summary>
    /// <param name="graphicsDevice">The active graphics device.</param>
    /// <returns>
    /// The transform matrix, scale factor, and the clipped backbuffer
    /// rectangle the virtual canvas occupies.
    /// </returns>
    public static VirtualScreenLayout Measure(GraphicsDevice graphicsDevice)
    {
        ArgumentNullException.ThrowIfNull(graphicsDevice);

        int backW = graphicsDevice.PresentationParameters.BackBufferWidth;
        int backH = graphicsDevice.PresentationParameters.BackBufferHeight;
        if (backW <= 0 || backH <= 0)
        {
            backW = WindowWidth;
            backH = WindowHeight;
        }

        // Uniform scale = fit (contain) the whole virtual canvas; remaining
        // space becomes letterbox / pillarbox bars.
        float scale = MathF.Min(backW / (float)Width, backH / (float)Height);
        float drawnW = Width * scale;
        float drawnH = Height * scale;
        float offsetX = (backW - drawnW) / 2f;
        float offsetY = (backH - drawnH) / 2f;

        Matrix transform = Matrix.CreateScale(scale, scale, 1f)
            * Matrix.CreateTranslation(offsetX, offsetY, 0f);

        // The scissor rect is the integer pixel bounds enclosing the drawn
        // virtual canvas (clamped to the backbuffer).
        int left = Math.Max(0, (int)MathF.Floor(offsetX));
        int top = Math.Max(0, (int)MathF.Floor(offsetY));
        int right = Math.Min(backW, (int)MathF.Ceiling(offsetX + drawnW));
        int bottom = Math.Min(backH, (int)MathF.Ceiling(offsetY + drawnH));
        Rectangle clip = new(
            left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));

        return new VirtualScreenLayout(transform, scale, offsetX, offsetY, clip);
    }

    /// <summary>
    /// Begins the frame's single SpriteBatch pass in virtual coordinates:
    /// applies the current virtual→backbuffer transform and scissors all
    /// drawing to the virtual canvas. Replaces <c>batch.Begin()</c> in
    /// every scene's Draw.
    /// </summary>
    /// <param name="batch">The scene's shared SpriteBatch.</param>
    /// <param name="graphicsDevice">The active graphics device.</param>
    public static void Begin(SpriteBatch batch, GraphicsDevice graphicsDevice)
    {
        ArgumentNullException.ThrowIfNull(batch);

        VirtualScreenLayout layout = Measure(graphicsDevice);
        graphicsDevice.ScissorRectangle = layout.ContentBounds;
        batch.Begin(
            blendState: BlendState.AlphaBlend,
            samplerState: SamplerState.LinearClamp,
            rasterizerState: ScissorState,
            transformMatrix: layout.Transform);
    }

    /// <summary>
    /// A virtual-coordinate <see cref="Viewport"/> (0,0,1024,576) for
    /// scenes that want the standard Viewport shape; it is NOT the raw
    /// GraphicsDevice.Viewport (which is the actual window backbuffer).
    /// </summary>
    public static Viewport GetViewport() => new(0, 0, Width, Height);

    /// <summary>
    /// Converts a backbuffer pixel point (e.g. a mouse position) into
    /// virtual canvas units (may be outside <see cref="Bounds"/> inside the
    /// letterbox bars).
    /// </summary>
    public static Vector2 ToVirtual(GraphicsDevice graphicsDevice, Point screenPoint)
    {
        VirtualScreenLayout layout = Measure(graphicsDevice);
        return new Vector2(
            (screenPoint.X - layout.OffsetX) / layout.Scale,
            (screenPoint.Y - layout.OffsetY) / layout.Scale);
    }
}

/// <summary>
/// The computed virtual→backbuffer mapping for one frame.
/// </summary>
/// <param name="Transform">Matrix mapping virtual units to backbuffer pixels.</param>
/// <param name="Scale">Uniform virtual-unit → pixel scale factor.</param>
/// <param name="OffsetX">Centered horizontal offset of the virtual canvas in pixels.</param>
/// <param name="OffsetY">Centered vertical offset of the virtual canvas in pixels.</param>
/// <param name="ContentBounds">Integer backbuffer rectangle occupied by the virtual canvas (clip rect).</param>
public readonly record struct VirtualScreenLayout(
    Matrix Transform, float Scale, float OffsetX, float OffsetY, Rectangle ContentBounds);
