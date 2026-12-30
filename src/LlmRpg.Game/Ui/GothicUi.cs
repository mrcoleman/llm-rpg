using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace LlmRpg.Game.Ui;

// M11 T11.1 — the shared gothic UI kit (prototype reference:
// docs/reference/crypts-of-valoria-prototype.html :root palette + .gothic-panel
// / .meter-track / .meter-trail / .meter-fill / .portrait-frame / .btn /
// .status-badge). M13 first shipped three chrome helpers inside DiveChart
// (DrawPanelChrome / DrawBorder / DrawChip); M11 moves those primitives here so
// every screen (M11 combat now, M13 chart via delegation, future screens) uses
// ONE gothic kit.
//
// RENDER CONTRACT: pure SpriteBatch primitives. The scene owns the batch/font
// and ONE 1×1 white pixel texture; the batch is already Begun (one Begin/End
// per frame — the scene contract). No file IO, no per-frame texture creation
// (the optional radial glow texture is created once in the scene's
// LoadContent via CreateRadialGlowTexture). Every op is deterministic.
//
// PLACEHOLDER TIER (rule 9): the kit draws geometry/text/gradients only. Art
// is optional input (DrawPortraitFrame falls back to a tinted frame + initial);
// absence of PNG binaries never breaks a primitive.
//
// PALETTE (prototype :root CSS):
//   --obsidian #0a0c10, --slate-deep #11151d, --gold-bright #ecd29a,
//   --gold-mid #c59b4f, --gold-dim #73592a, --ivory #f1ece1, --muted #98a2b3,
//   --emerald-fog #122126, --hp-start #9e2a2b → --hp-end #e75a5a,
//   --tp-start #1d5b8c → --tp-end #4bb0e8, --active-glow #e8c77b;
//   log classes: normal #dce1ea, damage #ff9c9e, heal #7ce6b3, spell #7fd1fa,
//   loot #f6d57f, system #9ec5be.
//
// FONT LIMITS (recorded deviation): the Dialogue SpriteFont is DejaVu Sans
// Mono 18 (Latin-1 + selected punctuation only) — there is no serif face / web
// font / SVG / shader. Headings are uppercase + scaled + shadowed monospace;
// button "glyphs" are the supported punctuation glyphs († ‡ * ¤ + «), not the
// prototype's unsupported emoji/SVG icons.

/// <summary>The command-button colour families (.btn.danger/.arcane/.gold/neutral).</summary>
internal enum GothicButtonStyle
{
    Neutral,
    Gold,
    Danger,
    Arcane,
}

/// <summary>
/// M11 T11.1 — the shared gothic primitives (prototype palette + panel chrome,
/// gradients, meters with delayed-damage trail, portrait/sprite frames,
/// status badges, command buttons, key hint line, generated radial glow).
/// </summary>
internal static class GothicUi
{
    // ═══ Tunable palette (prototype :root — ONE block) ═══════════════════

    internal static readonly Color Obsidian = new(7, 9, 13);
    internal static readonly Color SlateDeep = new(13, 17, 24);
    internal static readonly Color SlateGlass = new(16, 20, 28);
    internal static readonly Color GoldBright = new(236, 210, 154);
    internal static readonly Color GoldMid = new(197, 155, 79);
    internal static readonly Color GoldDim = new(115, 89, 42);
    internal static readonly Color Ivory = new(241, 236, 225);
    internal static readonly Color MutedText = new(152, 162, 179);
    internal static readonly Color TealText = new(158, 197, 190);
    internal static readonly Color EmeraldFog = new(18, 33, 38);
    internal static readonly Color ActiveGlow = new(232, 199, 123);

    // Panel chrome (identical constants to M13's DiveChart primitives — the
    // delegation keeps the dive chrome byte-identical).
    internal static readonly Color PanelFill = new(16, 18, 24);
    internal static readonly Color PanelHeaderRule = new(197, 155, 79);
    internal static readonly Color PanelOuterBorder = new(92, 72, 42);
    internal static readonly Color PanelInnerBorder = new(197, 155, 79);
    internal static readonly Color ChipFill = new(34, 27, 17);
    internal static readonly Color ChipBorder = new(197, 155, 79);

    // Card / portrait / meter chrome.
    internal static readonly Color CardBorder = new(88, 74, 48);
    internal static readonly Color PortraitBorder = new(151, 122, 64);
    internal static readonly Color MeterLabelColor = new(203, 213, 225);
    internal static readonly Color TrackFill = new(10, 13, 18);
    internal static readonly Color TrackBorder = new(255, 255, 255, 23);
    internal static readonly Color HpStart = new(158, 42, 43);
    internal static readonly Color HpEnd = new(231, 90, 90);
    internal static readonly Color TpStart = new(29, 91, 140);
    internal static readonly Color TpEnd = new(75, 176, 232);
    internal static readonly Color BossHpStart = new(171, 102, 35);
    internal static readonly Color BossHpEnd = new(242, 190, 92);
    internal static readonly Color TrailColor = new(247, 178, 103, 166);
    internal static readonly Color EnemyHpStart = new(158, 42, 43);
    internal static readonly Color EnemyHpEnd = new(231, 90, 90);
    internal static readonly Color HitRing = new(239, 68, 68);

    // Log line classes (.log-line.*).
    internal static readonly Color LogNormal = new(220, 225, 234);
    internal static readonly Color LogDamage = new(255, 156, 158);
    internal static readonly Color LogHeal = new(124, 230, 179);
    internal static readonly Color LogSpell = new(127, 209, 250);
    internal static readonly Color LogLoot = new(246, 213, 127);
    internal static readonly Color LogSystem = new(158, 197, 190);
    internal static readonly Color StatusTickColor = new(245, 140, 60);

    // ═══ Chrome primitives (M13 DiveChart delegates these) ═══════════════

    /// <summary>
    /// The gothic panel chrome (M13 prototype-faithful floating panel): soft
    /// drop shadow + translucent dark fill, 2 px bronze outer border, inset
    /// 1 px gold inner border, and four small gold corner ticks.
    /// </summary>
    internal static void DrawPanelChrome(SpriteBatch batch, Texture2D pixel, Rectangle panel)
    {
        batch.Draw(pixel, new Rectangle(panel.X + 5, panel.Y + 5, panel.Width, panel.Height), Color.Black * 0.45f);
        batch.Draw(pixel, panel, PanelFill * 0.92f);

        DrawBorder(batch, pixel, panel, 2, PanelOuterBorder);
        Rectangle inner = new(panel.X + 4, panel.Y + 4, panel.Width - 8, panel.Height - 8);
        if (inner.Width > 0 && inner.Height > 0)
        {
            DrawBorder(batch, pixel, inner, 1, PanelInnerBorder * 0.42f);
        }

        const int tick = 4;
        batch.Draw(pixel, new Rectangle(panel.X, panel.Y, tick, tick), GoldBright);
        batch.Draw(pixel, new Rectangle(panel.Right - tick, panel.Y, tick, tick), GoldBright);
        batch.Draw(pixel, new Rectangle(panel.X, panel.Bottom - tick, tick, tick), GoldBright);
        batch.Draw(pixel, new Rectangle(panel.Right - tick, panel.Bottom - tick, tick, tick), GoldBright);
    }

    /// <summary>Draws a rectangular border of <paramref name="thickness"/> px inside <paramref name="rect"/>.</summary>
    internal static void DrawBorder(SpriteBatch batch, Texture2D pixel, Rectangle rect, int thickness, Color color)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || thickness <= 0)
        {
            return;
        }

        int t = Math.Min(thickness, Math.Min(rect.Width, rect.Height));
        batch.Draw(pixel, new Rectangle(rect.X, rect.Y, rect.Width, t), color);
        batch.Draw(pixel, new Rectangle(rect.X, rect.Bottom - t, rect.Width, t), color);
        batch.Draw(pixel, new Rectangle(rect.X, rect.Y, t, rect.Height), color);
        batch.Draw(pixel, new Rectangle(rect.Right - t, rect.Y, t, rect.Height), color);
    }

    /// <summary>Draws the small header-chip (button-look) with its label inside, right-anchored at <paramref name="rightX"/>.</summary>
    internal static Rectangle DrawChip(
        SpriteBatch batch, SpriteFont font, Texture2D pixel, string label, int rightX, int y, float scale = 1f)
    {
        int textWidth = (int)MathF.Ceiling(font.MeasureString(label).X * scale);
        int w = textWidth + (int)MathF.Ceiling(12 * scale);
        int h = (int)MathF.Ceiling(font.LineSpacing * scale) + 2;
        Rectangle rect = new(rightX - w, y - 1, w, h);
        batch.Draw(pixel, rect, ChipFill);
        DrawBorder(batch, pixel, rect, 1, ChipBorder * 0.8f);
        batch.DrawString(
            font, label, new Vector2(rect.X + 6 * scale, rect.Y),
            GoldBright, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        return rect;
    }

    // ═══ M11 combat primitives ═══════════════════════════════════════════

    /// <summary>
    /// Vertical 2-stop gradient (smooth per-row interpolation; prototype
    /// button/card linear-gradients). One 1 px slice per row — the step
    /// count equals the rect height, so the ramp never shows flat color
    /// bands — tiling rows exactly [Y+i, Y+i+1) with no overlap or gap
    /// seams, on the same batch.Draw path (and blend state) as every other
    /// UI primitive. Row 0 takes the exact top color, the last row the
    /// exact bottom color; H == 1 collapses to the top color. The batch
    /// auto-batches the slices, so even a full-window rect stays cheap.
    /// </summary>
    internal static void DrawVerticalGradient(
        SpriteBatch batch, Texture2D pixel, Rectangle rect, Color top, Color bottom)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        int h = rect.Height;
        for (int i = 0; i < h; i++)
        {
            float t = h == 1 ? 0f : i / (float)(h - 1);
            batch.Draw(pixel, new Rectangle(rect.X, rect.Y + i, rect.Width, 1), Color.Lerp(top, bottom, t));
        }
    }

    /// <summary>Horizontal 3-stop gradient (left → centre → right) used by meters and the encounter bar.</summary>
    internal static void DrawHorizontalGradient(
        SpriteBatch batch, Texture2D pixel, Rectangle rect, Color left, Color center, Color right, int slices = 8)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        int n = Math.Max(1, slices);
        for (int i = 0; i < n; i++)
        {
            float t = (i + 0.5f) / n;
            Color color = t <= 0.5f
                ? Color.Lerp(left, center, t * 2f)
                : Color.Lerp(center, right, (t - 0.5f) * 2f);
            int x0 = rect.X + rect.Width * i / n;
            int x1 = rect.X + rect.Width * (i + 1) / n;
            batch.Draw(pixel, new Rectangle(x0, rect.Y, x1 - x0, rect.Height), color);
        }
    }

    /// <summary>
    /// One prototype meter: dark rounded-look track (#0a0d12 + 1 px subtle
    /// border), an optional delayed-damage trail block (rgba(247,178,103,.65)),
    /// then a horizontal gradient fill (HP red / TP blue / boss gold). Ratios
    /// are clamped 0–1; a trail ≤ fill draws nothing.
    /// </summary>
    internal static void DrawMeter(
        SpriteBatch batch,
        Texture2D pixel,
        Rectangle track,
        float ratio,
        float trailRatio,
        Color fillStart,
        Color fillEnd)
    {
        if (track.Width <= 0 || track.Height <= 0)
        {
            return;
        }

        batch.Draw(pixel, track, TrackFill);
        const int inset = 1;
        Rectangle inner = new(track.X + inset, track.Y + inset, track.Width - 2 * inset, track.Height - 2 * inset);
        if (inner.Width > 0 && inner.Height > 0)
        {
            float clamped = Math.Clamp(ratio, 0f, 1f);
            float trail = Math.Clamp(trailRatio, 0f, 1f);
            if (trail > clamped)
            {
                int trailWidth = (int)MathF.Round(inner.Width * trail);
                if (trailWidth > 0)
                {
                    batch.Draw(pixel, new Rectangle(inner.X, inner.Y, trailWidth, inner.Height), TrailColor);
                }
            }

            int fillWidth = (int)MathF.Round(inner.Width * clamped);
            if (fillWidth > 0)
            {
                DrawHorizontalGradient(
                    batch, pixel, new Rectangle(inner.X, inner.Y, fillWidth, inner.Height),
                    fillStart, Color.Lerp(fillStart, fillEnd, 0.5f), fillEnd);
            }
        }

        DrawBorder(batch, pixel, track, 1, TrackBorder);
    }

    /// <summary>
    /// The gothic panel chrome rendered with the sliced character-card border
    /// system: same drop shadow + translucent dark fill as
    /// <see cref="DrawPanelChrome"/>, with the reusable corner/edge/flourish
    /// border over it (procedural chrome fallback when border art is absent).
    /// </summary>
    internal static void DrawCardPanelChrome(
        SpriteBatch batch,
        Texture2D pixel,
        HeroCardArtSet art,
        Rectangle panel,
        int cornerSize = 24,
        float fillAlpha = 0.92f)
    {
        if (!art.HasBorderArt)
        {
            DrawPanelChrome(batch, pixel, panel);
            return;
        }

        batch.Draw(pixel, new Rectangle(panel.X + 5, panel.Y + 5, panel.Width, panel.Height), Color.Black * 0.45f);
        batch.Draw(pixel, panel, PanelFill * fillAlpha);
        DrawCardBorder(batch, pixel, art, panel, cornerSize);
    }

    /// <summary>
    /// Draws the reusable card-border frame for a destination rectangle.
    /// Prefers the sliced assets (4 corners kept square, 4 edge tiles
    /// stretched to any length, top-center flourish overlaid at scale);
    /// falls back to the legacy full border 9-slice or a procedural frame
    /// when the pieces are absent (rule 9 placeholder tier).
    /// </summary>
    internal static void DrawCardBorder(
        SpriteBatch batch,
        Texture2D pixel,
        HeroCardArtSet art,
        Rectangle dest,
        int? cornerSize = null)
    {
        if (dest.Width <= 0 || dest.Height <= 0)
        {
            return;
        }

        int defaultCorner = Math.Max(1, (int)MathF.Round(128f * dest.Height / 512f));
        int corner = cornerSize is int cs && cs > 0 ? cs : defaultCorner;
        corner = Math.Min(corner, Math.Min(dest.Width, dest.Height) / 2);
        if (corner <= 0)
        {
            return;
        }

        CardBorderPieces pieces = art.Pieces;
        if (pieces.IsComplete)
        {
            int midW = dest.Width - (2 * corner);
            int midH = dest.Height - (2 * corner);

            if (midW > 0)
            {
                batch.Draw(pieces.EdgeTop!, new Rectangle(dest.X + corner, dest.Y, midW, corner), Color.White);
                batch.Draw(pieces.EdgeBottom!, new Rectangle(dest.X + corner, dest.Bottom - corner, midW, corner), Color.White);
            }

            if (midH > 0)
            {
                batch.Draw(pieces.EdgeLeft!, new Rectangle(dest.X, dest.Y + corner, corner, midH), Color.White);
                batch.Draw(pieces.EdgeRight!, new Rectangle(dest.Right - corner, dest.Y + corner, corner, midH), Color.White);
            }

            batch.Draw(pieces.TopLeft!, new Rectangle(dest.X, dest.Y, corner, corner), Color.White);
            batch.Draw(pieces.TopRight!, new Rectangle(dest.Right - corner, dest.Y, corner, corner), Color.White);
            batch.Draw(pieces.BottomLeft!, new Rectangle(dest.X, dest.Bottom - corner, corner, corner), Color.White);
            batch.Draw(pieces.BottomRight!, new Rectangle(dest.Right - corner, dest.Bottom - corner, corner, corner), Color.White);

            // Top-center flourish: native aspect, centered over the top edge.
            float scale = corner / 128f;
            int fw = Math.Max(1, (int)MathF.Round(pieces.TopFlourish!.Width * scale));
            int fh = Math.Max(1, (int)MathF.Round(pieces.TopFlourish!.Height * scale));
            if (fw <= dest.Width)
            {
                batch.Draw(
                    pieces.TopFlourish!,
                    new Rectangle(dest.X + ((dest.Width - fw) / 2), dest.Y, fw, fh),
                    Color.White);
            }

            return;
        }

        if (art.Border is not null)
        {
            DrawNineSliceFrame(batch, art.Border, dest, corner);
            return;
        }

        DrawBorder(batch, pixel, dest, 2, CardBorder);
        Rectangle inset = new(dest.X + 4, dest.Y + 4, dest.Width - 8, dest.Height - 8);
        if (inset.Width > 2 && inset.Height > 2)
        {
            DrawBorder(batch, pixel, inset, 1, GoldMid * 0.42f);
        }
    }

    /// <summary>
    /// Draws a styled frame texture (e.g. <c>ui/card_border.png</c>) as a
    /// 9-slice around <paramref name="dest"/>: the four corner flourishes keep
    /// their aspect (scaled by the destination height), the edge strips
    /// stretch, and the transparent center is skipped so the backdrop/panel
    /// fill underneath stays visible. Used by the hero cards and the status
    /// screen panels/portrait so both share the same card-border look.
    /// </summary>
    internal static void DrawNineSliceFrame(
        SpriteBatch batch, Texture2D border, Rectangle dest, int? cornerSize = null)
    {
        int sw = border.Width;
        int sh = border.Height;
        int sliceX = Math.Max(1, sw / 4);
        int sliceY = Math.Max(1, sh / 4);
        int defaultCorner = Math.Max(1, (int)MathF.Round(sliceX * (dest.Height / (float)sh)));
        int cornerW = cornerSize is int cs && cs > 0 ? cs : defaultCorner;
        int cornerH = cornerSize is int cs2 && cs2 > 0 ? cs2 : defaultCorner;
        cornerW = Math.Min(cornerW, dest.Width / 2);
        cornerH = Math.Min(cornerH, dest.Height / 2);
        int midDestW = Math.Max(1, dest.Width - (2 * cornerW));
        int midDestH = Math.Max(1, dest.Height - (2 * cornerH));
        int midSrcW = Math.Max(1, sw - (2 * sliceX));
        int midSrcH = Math.Max(1, sh - (2 * sliceY));

        void DrawPart(Rectangle src, Rectangle dst)
        {
            if (src.Width <= 0 || src.Height <= 0 || dst.Width <= 0 || dst.Height <= 0)
            {
                return;
            }

            batch.Draw(border, dst, src, Color.White);
        }

        // Corners.
        DrawPart(new Rectangle(0, 0, sliceX, sliceY), new Rectangle(dest.X, dest.Y, cornerW, cornerH));
        DrawPart(new Rectangle(sw - sliceX, 0, sliceX, sliceY), new Rectangle(dest.Right - cornerW, dest.Y, cornerW, cornerH));
        DrawPart(new Rectangle(0, sh - sliceY, sliceX, sliceY), new Rectangle(dest.X, dest.Bottom - cornerH, cornerW, cornerH));
        DrawPart(new Rectangle(sw - sliceX, sh - sliceY, sliceX, sliceY), new Rectangle(dest.Right - cornerW, dest.Bottom - cornerH, cornerW, cornerH));
        // Edges.
        DrawPart(new Rectangle(sliceX, 0, midSrcW, sliceY), new Rectangle(dest.X + cornerW, dest.Y, midDestW, cornerH));
        DrawPart(new Rectangle(sliceX, sh - sliceY, midSrcW, sliceY), new Rectangle(dest.X + cornerW, dest.Bottom - cornerH, midDestW, cornerH));
        DrawPart(new Rectangle(0, sliceY, sliceX, midSrcH), new Rectangle(dest.X, dest.Y + cornerH, cornerW, midDestH));
        DrawPart(new Rectangle(sw - sliceX, sliceY, sliceX, midSrcH), new Rectangle(dest.Right - cornerW, dest.Y + cornerH, cornerW, midDestH));
    }

    /// <summary>
    /// A framed portrait/sprite square: dark slate fill + optional art
    /// (cover-cropped, no distortion) or the rule-9 placeholder (tinted fill +
    /// centered initial) + 1 px frame border. The caller draws status badges
    /// afterwards so they sit above the frame.
    /// </summary>
    internal static void DrawPortraitFrame(
        SpriteBatch batch,
        SpriteFont font,
        Texture2D pixel,
        Rectangle frame,
        Texture2D? art,
        string initial,
        Color placeholderColor,
        Color borderColor)
    {
        if (frame.Width <= 0 || frame.Height <= 0)
        {
            return;
        }

        batch.Draw(pixel, frame, new Color(13, 17, 24));
        if (art is not null)
        {
            // Hero-card portrait slots are wide strips; bias the square-art
            // crop toward the top so a bust portrait keeps the face/head in
            // frame (the transparent qwen-image portraits sit top-centered).
            DrawCovered(batch, art, frame, Color.White, verticalAnchor: 0.28f);
        }
        else
        {
            batch.Draw(pixel, frame, placeholderColor);
            string glyph = string.IsNullOrEmpty(initial) ? "?" : initial[..1].ToUpperInvariant();
            const float scale = 1.7f;
            Vector2 size = font.MeasureString(glyph) * scale;
            Vector2 pos = new(
                frame.X + (frame.Width - size.X) / 2f,
                frame.Y + (frame.Height - size.Y) / 2f);
            batch.DrawString(font, glyph, pos, new Color(10, 12, 16) * 0.78f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        DrawBorder(batch, pixel, frame, 1, borderColor);
    }

    /// <summary>
    /// Cover-fill (the StatusScene/DialogScene convention): scales the texture
    /// uniformly so it covers the destination and center-crops the overflow via
    /// the source rect — no letterboxing, no distortion. Optional tint multiplies.
    /// </summary>
    internal static void DrawCovered(
        SpriteBatch batch,
        Texture2D texture,
        Rectangle destination,
        Color tint,
        float verticalAnchor = 0.5f)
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
        batch.Draw(texture, destination, new Rectangle(sourceX, sourceY, sourceWidth, sourceHeight), tint);
    }

    /// <summary>
    /// A small status/affix badge (prototype .status-badge): dark translucent
    /// fill, 1 px coloured border, coloured uppercase text, right-anchored at
    /// <paramref name="rightX"/> and top-anchored at <paramref name="topY"/>.
    /// Returns the drawn bounds so callers can stack badges downward.
    /// </summary>
    internal static Rectangle DrawBadge(
        SpriteBatch batch,
        SpriteFont font,
        Texture2D pixel,
        string label,
        int rightX,
        int topY,
        Color borderColor,
        Color textColor,
        float scale = 0.56f)
    {
        int w = (int)MathF.Ceiling(font.MeasureString(label).X * scale + 8 * scale + 2);
        return DrawBadgeLeft(batch, font, pixel, label, rightX - w, topY, borderColor, textColor, scale);
    }

    /// <summary>Draws a badge with its left edge at <paramref name="leftX"/> (centered rows in the encounter bar).</summary>
    internal static Rectangle DrawBadgeLeft(
        SpriteBatch batch,
        SpriteFont font,
        Texture2D pixel,
        string label,
        int leftX,
        int topY,
        Color borderColor,
        Color textColor,
        float scale = 0.56f)
    {
        int w = (int)MathF.Ceiling(font.MeasureString(label).X * scale + 8 * scale + 2);
        int h = (int)MathF.Ceiling(font.LineSpacing * scale) + 2;
        Rectangle rect = new(leftX, topY, w, h);
        batch.Draw(pixel, rect, new Color(10, 14, 20) * 0.85f);
        DrawBorder(batch, pixel, rect, 1, borderColor);
        batch.DrawString(
            font, label, new Vector2(rect.X + 4 * scale + 1, rect.Y),
            textColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        return rect;
    }

    internal static int BadgeWidth(SpriteFont font, string label, float scale) =>
        (int)MathF.Ceiling(font.MeasureString(label).X * scale + 8 * scale + 2);

    internal static int BadgeHeight(SpriteFont font, float scale) =>
        (int)MathF.Ceiling(font.LineSpacing * scale) + 2;

    /// <summary>
    /// One prototype command-grid button (.btn + .danger/.arcane/.gold/neutral):
    /// vertical gradient fill, 1 px coloured border (or 2 px GoldBright +
    /// outer ActiveGlow halo when selected), top inner highlight, centered
    /// label. Disabled buttons dim to the muted palette.
    /// </summary>
    internal static void DrawButton(
        SpriteBatch batch,
        SpriteFont font,
        Texture2D pixel,
        Rectangle rect,
        string label,
        GothicButtonStyle style,
        bool selected,
        bool enabled,
        float scale = 0.82f)
    {
        (Color top, Color bottom, Color border, Color text) = StyleColors(style);
        if (!enabled)
        {
            top = Color.Lerp(top, new Color(18, 20, 24), 0.65f);
            bottom = Color.Lerp(bottom, new Color(12, 14, 18), 0.65f);
            border = CardBorder;
            text = MutedText;
        }

        if (selected)
        {
            top = Color.Lerp(top, Color.White, 0.16f);
            bottom = Color.Lerp(bottom, Color.White, 0.10f);
            border = GoldBright;
            text = Color.Lerp(text, Color.White, 0.25f);
        }

        if (selected)
        {
            Rectangle glow = rect;
            glow.Inflate(2, 2);
            batch.Draw(pixel, glow, ActiveGlow * 0.28f);
        }

        DrawVerticalGradient(batch, pixel, rect, top, bottom);
        DrawBorder(batch, pixel, rect, selected ? 2 : 1, border);
        if (rect.Width > 2 && rect.Height > 2)
        {
            batch.Draw(pixel, new Rectangle(rect.X + 1, rect.Y + 1, rect.Width - 2, 1), new Color(255, 240, 200) * 0.14f);
        }

        float w = font.MeasureString(label).X * scale;
        float h = font.LineSpacing * scale;
        Vector2 pos = new(rect.X + (rect.Width - w) / 2f, rect.Y + (rect.Height - h) / 2f);
        batch.DrawString(font, label, pos, text, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    /// <summary>The shared centered shadowed key-hint line (prototype .key-hints — muted, centered).</summary>
    internal static void DrawKeyHint(
        SpriteBatch batch, SpriteFont font, string text, Rectangle window, int y, float scale = 0.72f)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        float w = font.MeasureString(text).X * scale;
        float x = window.X + (window.Width - w) / 2f;
        batch.DrawString(font, text, new Vector2(x + 1, y + 1), Color.Black * 0.7f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        batch.DrawString(font, text, new Vector2(x, y), MutedText, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    /// <summary>
    /// Creates the soft radial glow texture once in LoadContent (used as a
    /// translucent backdrop wash; white RGB + smoothstep radial alpha — tint
    /// per draw). No file IO, no per-frame creation.
    /// </summary>
    internal static Texture2D CreateRadialGlowTexture(GraphicsDevice device, int size = 32)
    {
        var texture = new Texture2D(device, size, size);
        var data = new Color[size * size];
        float center = (size - 1) / 2f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - center) / center;
                float dy = (y - center) / center;
                float d = MathF.Sqrt(dx * dx + dy * dy);
                float a = Math.Clamp(1f - d, 0f, 1f);
                a = a * a * (3f - 2f * a);
                data[y * size + x] = new Color(255, 255, 255, (int)MathF.Round(a * 255f));
            }
        }

        texture.SetData(data);
        return texture;
    }

    /// <summary>The rule-9 placeholder tint (dim a slot colour to ~45% brightness).</summary>
    internal static Color DimColor(Color c) =>
        new((int)(c.R * 0.45f), (int)(c.G * 0.45f), (int)(c.B * 0.45f));

    /// <summary>Fits <paramref name="text"/> inside <paramref name="maxScaledWidth"/> at <paramref name="scale"/> (ellipsis when clipping).</summary>
    internal static string FitText(SpriteFont font, string text, float maxScaledWidth, float scale)
    {
        if (scale <= 0f || maxScaledWidth <= 0f)
        {
            return text;
        }

        return UiKit.Ellipsize(font, text, maxScaledWidth / scale);
    }

    private static (Color Top, Color Bottom, Color Border, Color Text) StyleColors(GothicButtonStyle style) => style switch
    {
        GothicButtonStyle.Danger => (new Color(105, 35, 40), new Color(59, 18, 22), new Color(209, 104, 110), new Color(255, 227, 229)),
        GothicButtonStyle.Arcane => (new Color(27, 77, 112), new Color(15, 43, 66), new Color(107, 194, 235), new Color(220, 244, 255)),
        GothicButtonStyle.Gold => (new Color(110, 82, 37), new Color(61, 44, 18), new Color(228, 193, 122), new Color(255, 242, 209)),
        _ => (new Color(42, 48, 60), new Color(20, 24, 32), new Color(110, 92, 51), new Color(241, 236, 225)),
    };
}
