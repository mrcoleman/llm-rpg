using LlmRpg.Game.Assets;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace LlmRpg.Game.Ui;

/// <summary>
/// Shared gothic chrome for the town location screens (menus, shops,
/// conversation): unique location backdrop + dark theme tint, an outer
/// card-border frame, and card-framed content panels using the same
/// <c>ui/card_border.png</c> as the hero cards and stat screen.
/// </summary>
internal static class TownChrome
{
    internal static readonly Rectangle OuterBounds = new(0, 0, VirtualScreen.Width, VirtualScreen.Height);

    internal const int OuterCorner = 38;
    internal const int PanelCorner = 24;

    /// <summary>The active pack's art path for the title-screen backdrop.</summary>
    internal const string TitleBackdropPath = "ui/title_backdrop.png";

    private static readonly Dictionary<string, Texture2D?> BackdropCache = [];

    /// <summary>The active pack's art path for a town location role.</summary>
    internal static string LocationArtPath(string role) =>
        LlmRpg.Core.Themes.ThemePackRegistry.Current.Town.Location(role).Art;

    /// <summary>Loads a location backdrop for a role from the active theme pack.</summary>
    internal static Texture2D? LoadLocation(AssetLoader assets, string role) =>
        LoadBackdrop(assets, LocationArtPath(role));

    /// <summary>Loads an explicit backdrop path (castle interior etc.) in LoadContent only.</summary>
    internal static Texture2D? LoadBackdrop(AssetLoader assets, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        string key = $"{assets.Root}|{path}";
        if (!BackdropCache.TryGetValue(key, out Texture2D? texture))
        {
            texture = assets.LoadTexture(path); // null + Missing record when absent (rule 9)
            BackdropCache[key] = texture;
        }

        return texture;
    }

    /// <summary>
    /// Draws the full-window location backdrop with the gothic theme tint +
    /// top/bottom vignette so the scene stays in the dark Valoria theme and
    /// text remains readable. Absent backdrop → dark gradient placeholder.
    /// </summary>
    internal static void DrawBackdrop(SpriteBatch batch, Texture2D pixel, Texture2D? backdrop)
    {
        Rectangle window = new(0, 0, VirtualScreen.Width, VirtualScreen.Height);
        if (backdrop is not null)
        {
            DrawCovered(batch, backdrop, window);
            batch.Draw(pixel, window, new Color(8, 10, 14) * 0.18f);
        }
        else
        {
            GothicUi.DrawVerticalGradient(batch, pixel, window, new Color(25, 24, 28), new Color(10, 12, 16));
        }

        GothicUi.DrawVerticalGradient(
            batch, pixel, new Rectangle(0, 0, VirtualScreen.Width, 120),
            new Color(6, 8, 12) * 0.34f, new Color(6, 8, 12) * 0f);
        GothicUi.DrawVerticalGradient(
            batch, pixel, new Rectangle(0, VirtualScreen.Height - 140, VirtualScreen.Width, 140),
            new Color(6, 8, 12) * 0f, new Color(6, 8, 12) * 0.56f);
    }

    /// <summary>Draws the full-window outer card-border frame (transparent center).</summary>
    internal static void DrawOuterFrame(SpriteBatch batch, Texture2D pixel, HeroCardArtSet cardArt)
    {
        GothicUi.DrawCardBorder(batch, pixel, cardArt, OuterBounds, OuterCorner);
    }

    /// <summary>
    /// Draws a dark translucent panel fill + the styled card-border frame
    /// around <paramref name="bounds"/>, inflated by <paramref name="inflate"/>
    /// pixels so existing +8 text insets clear the border art.
    /// </summary>
    internal static void DrawCardPanel(
        SpriteBatch batch,
        Texture2D pixel,
        HeroCardArtSet cardArt,
        Rectangle bounds,
        int inflate = 6,
        int corner = PanelCorner,
        bool fill = true)
    {
        Rectangle panel = bounds;
        if (inflate != 0)
        {
            panel.Inflate(inflate, inflate);
        }

        if (fill)
        {
            batch.Draw(pixel, panel, new Color(8, 10, 14) * 0.64f);
        }

        GothicUi.DrawCardBorder(batch, pixel, cardArt, panel, corner);
    }

    /// <summary>Dark translucent card fill (layered under an image/portrait).</summary>
    internal static void DrawCardFill(SpriteBatch batch, Texture2D pixel, Rectangle bounds, int inflate = 0)
    {
        Rectangle panel = bounds;
        if (inflate != 0)
        {
            panel.Inflate(inflate, inflate);
        }

        batch.Draw(pixel, panel, new Color(8, 10, 14) * 0.64f);
    }

    /// <summary>Draws only the styled card-border frame (used when content/art is layered in between).</summary>
    internal static void DrawCardBorder(
        SpriteBatch batch, Texture2D pixel, HeroCardArtSet cardArt, Rectangle bounds, int inflate = 0, int corner = PanelCorner)
    {
        Rectangle panel = bounds;
        if (inflate != 0)
        {
            panel.Inflate(inflate, inflate);
        }

        GothicUi.DrawCardBorder(batch, pixel, cardArt, panel, corner);
    }

    internal static void DrawCovered(
        SpriteBatch batch, Texture2D texture, Rectangle destination, float verticalAnchor = 0.5f)
    {
        if (destination.Width <= 0 || destination.Height <= 0)
        {
            return;
        }

        float scaleX = destination.Width / (float)texture.Width;
        float scaleY = destination.Height / (float)texture.Height;
        float scale = Math.Max(scaleX, scaleY);
        int sourceWidth = Math.Min(texture.Width, (int)Math.Ceiling(destination.Width / scale));
        int sourceHeight = Math.Min(texture.Height, (int)Math.Ceiling(destination.Height / scale));
        int sourceX = Math.Max(0, (texture.Width - sourceWidth) / 2);
        int sourceY = Math.Clamp(
            (int)MathF.Round((texture.Height - sourceHeight) * Math.Clamp(verticalAnchor, 0f, 1f)),
            0,
            Math.Max(0, texture.Height - sourceHeight));
        batch.Draw(texture, destination, new Rectangle(sourceX, sourceY, sourceWidth, sourceHeight), Color.White);
    }
}
