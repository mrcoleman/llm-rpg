using LlmRpg.Game.Localization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace LlmRpg.Game.Ui;

/// <summary>
/// Shared bottom-row hero-card painter (combat + town hub); one
/// implementation keeps town cards positioned like combat. The scene owns
/// the batch/font/pixel, already Begun; no file IO or per-frame texture
/// creation. A missing portrait falls back to a tinted placeholder + initial.
/// </summary>
internal static class PartyCardPainter
{
    internal const int HeroCardsY = 406;

    internal const int HeroCardsHeight = 148;

    internal const int HeroCardGap = 8;

    /// <summary>Width cap; narrower rosters keep cards centered.</summary>
    internal const int MaxHeroCardWidth = 250;

    internal const int HeroCardPadding = 5;

    internal const int Margin = 12;

    internal const int PartyLabelY = 390;

    /// <summary>Portrait bust rises above the card top border (prototype look).</summary>
    internal const int PortraitTopOverflow = 12;

    /// <summary>Portrait extends past the card's left/right edges.</summary>
    internal const int PortraitSideOverflow = 2;

    internal const int MeterTrackHeight = 8;
    internal static readonly Color[] PlaceholderPalette =
    [
        new(125, 206, 250),
        new(144, 238, 144),
        new(186, 146, 255),
        new(255, 215, 120),
        new(255, 235, 205),
        new(200, 170, 220),
    ];

    /// <summary>Everything one hero card needs to render (battle + town share it).</summary>
    internal readonly record struct CardData(
        string Name,
        string ClassName,
        string? ClassId,
        int Hp,
        int MaxHp,
        int Tp,
        int MaxTp,
        Texture2D? Art,
        Color PlaceholderColor,
        float TrailRatio,
        bool Alive,
        bool ActiveTurn,
        bool Targeted,
        bool Hit,
        bool ShowKoBadge = false)
    {
        internal bool Highlighted => Targeted || ActiveTurn;
    }

    /// <summary>Draws the hero-card row and returns the card rectangles in member order.</summary>
    internal static Rectangle[] DrawRow(
        SpriteBatch batch,
        SpriteFont font,
        Texture2D pixel,
        IReadOnlyList<CardData> cards,
        HeroCardArtSet cardArt,
        IReadOnlyList<Rectangle>? cardRects = null,
        int yOffset = 0)
    {
        ArgumentNullException.ThrowIfNull(cardArt);
        int count = cards.Count;
        Rectangle[] rects = cardRects is not null && cardRects.Count == count
            ? [.. cardRects]
            : new Rectangle[count];
        if (count == 0)
        {
            return rects;
        }

        int totalWidth = VirtualScreen.Width - (2 * Margin);
        int natural = (totalWidth - (HeroCardGap * (count - 1))) / count;
        int cardW = Math.Min(MaxHeroCardWidth, Math.Max(1, natural));
        int total = (count * cardW) + (HeroCardGap * (count - 1));
        int startX = Margin + ((totalWidth - total) / 2);
        for (int i = 0; i < count; i++)
        {
            Rectangle card = new(startX + (i * (cardW + HeroCardGap)), HeroCardsY + yOffset, cardW, HeroCardsHeight);
            rects[i] = card;
            DrawCard(batch, font, pixel, card, cards[i], cardArt, i);
        }

        return rects;
    }

    /// <summary>Draws cards at explicit rectangles (the battle scene keeps its rect map for floating-number anchors).</summary>
    internal static void DrawCards(
        SpriteBatch batch,
        SpriteFont font,
        Texture2D pixel,
        IReadOnlyList<CardData> cards,
        IReadOnlyList<Rectangle> cardRects,
        HeroCardArtSet cardArt)
    {
        ArgumentNullException.ThrowIfNull(cardArt);
        for (int i = 0; i < cards.Count && i < cardRects.Count; i++)
        {
            DrawCard(batch, font, pixel, cardRects[i], cards[i], cardArt, i);
        }
    }

    /// <summary>Draws one hero card and returns its portrait rectangle.</summary>
    internal static Rectangle DrawCard(
        SpriteBatch batch,
        SpriteFont font,
        Texture2D pixel,
        Rectangle card,
        CardData data,
        HeroCardArtSet cardArt,
        int index = 0)
    {
        bool alive = data.Alive;
        bool current = data.ActiveTurn;
        bool targeted = data.Targeted;
        bool hit = data.Hit;

        Color top = targeted ? new Color(44, 35, 24) : current ? new Color(30, 33, 42) : alive ? new Color(21, 26, 37) : new Color(18, 20, 24);
        Color bottom = targeted ? new Color(26, 19, 14) : current ? new Color(17, 20, 27) : alive ? new Color(12, 15, 22) : new Color(10, 12, 16);
        if (targeted)
        {
            Rectangle glow = card;
            glow.Inflate(3, 3);
            batch.Draw(pixel, glow, GothicUi.ActiveGlow * 0.30f);
        }
        else if (current)
        {
            Rectangle glow = card;
            glow.Inflate(3, 3);
            batch.Draw(pixel, glow, GothicUi.ActiveGlow * 0.26f);
        }
        else if (hit)
        {
            Rectangle glow = card;
            glow.Inflate(2, 2);
            batch.Draw(pixel, glow, GothicUi.HitRing * 0.30f);
        }

        Rectangle shadow = card;
        shadow.Offset(4, 4);
        batch.Draw(pixel, shadow, Color.Black * 0.38f);

        // Backdrop image, or a class-tinted fallback gradient when absent.
        Texture2D? classBackdrop = cardArt.BackdropFor(data.ClassId);
        if (classBackdrop is not null)
        {
            GothicUi.DrawCovered(batch, classBackdrop, card, Color.White, verticalAnchor: 0.5f);
            batch.Draw(pixel, card, new Color(8, 10, 14) * 0.22f);
        }
        else
        {
            Color accent = HeroCardArt.FallbackBackdropColor(data.ClassId);
            Color fallbackTop = Color.Lerp(top, accent, 0.42f);
            Color fallbackBottom = Color.Lerp(bottom, Color.Lerp(accent, Color.Black, 0.55f), 0.42f);
            GothicUi.DrawVerticalGradient(batch, pixel, card, fallbackTop, fallbackBottom);
        }

        // Sliced card-border pieces, or a full-border/procedural fallback.
        GothicUi.DrawCardBorder(batch, pixel, cardArt, card);

        int pad = HeroCardPadding;
        float metaScale = 0.72f;
        float labelScale = 0.6f;
        float metaH = font.LineSpacing * metaScale;
        float labelH = font.LineSpacing * labelScale;
        float blockH = labelH + 1f + MeterTrackHeight;
        // HP and TP share one row so the portrait gets the extra height.
        float fixedH = pad + 3f + metaH + 2f + blockH + pad;
        int portraitH = Math.Max(24, (int)MathF.Round(card.Height - fixedH));
        Rectangle portrait = new(card.X + pad, card.Y + pad, Math.Max(1, card.Width - (2 * pad)), portraitH);
        float metaY = portrait.Bottom + 3f;

        // Portrait drawn larger than the framed box, overflowing its
        // top/side borders; a dark scrim keeps the text rows legible.
        // No art → tinted-initial placeholder in the same box.
        if (data.Art is not null)
        {
            Rectangle artRect = new(
                card.X - PortraitSideOverflow,
                card.Y - PortraitTopOverflow,
                card.Width + (2 * PortraitSideOverflow),
                card.Height + PortraitTopOverflow - 1);
            GothicUi.DrawCovered(batch, data.Art, artRect, Color.White, verticalAnchor: 0.03f);
            int scrimTop = card.Y + 10;
            Rectangle scrim = new(card.X + 1, scrimTop, Math.Max(1, card.Width - 2), Math.Max(1, card.Bottom - scrimTop - 1));
            GothicUi.DrawVerticalGradient(
                batch, pixel, scrim,
                new Color(8, 10, 14) * 0.04f,
                new Color(8, 10, 14) * 0.96f);
        }
        else
        {
            string initial = data.Name.Length > 0 ? data.Name[..1] : "?";
            GothicUi.DrawPortraitFrame(
                batch, font, pixel, portrait, null, initial, GothicUi.DimColor(data.PlaceholderColor), GothicUi.PortraitBorder);
        }

        float classScale = 0.62f;
        float classW = font.MeasureString(data.ClassName).X * classScale;
        float nameScale = 0.74f;
        string name = GothicUi.FitText(font, data.Name, Math.Max(0f, portrait.Width - classW - 6f), nameScale);
        Color nameColor = !alive ? GothicUi.MutedText : targeted || current ? Color.White : GothicUi.GoldBright;
        Color classColor = alive ? GothicUi.MutedText : GothicUi.MutedText * 0.7f;
        batch.DrawString(font, name, new Vector2(portrait.X + 1, metaY + 1), Color.Black * 0.85f, 0f, Vector2.Zero, nameScale, SpriteEffects.None, 0f);
        batch.DrawString(font, name, new Vector2(portrait.X, metaY), nameColor, 0f, Vector2.Zero, nameScale, SpriteEffects.None, 0f);
        batch.DrawString(font, data.ClassName, new Vector2(portrait.Right - classW + 1, metaY + 2f), Color.Black * 0.85f, 0f, Vector2.Zero, classScale, SpriteEffects.None, 0f);
        batch.DrawString(font, data.ClassName, new Vector2(portrait.Right - classW, metaY + 1f), classColor, 0f, Vector2.Zero, classScale, SpriteEffects.None, 0f);

        float hpLabelY = metaY + metaH + 2f;
        const float meterGap = 6f;
        float halfWidth = Math.Max(1f, (portrait.Width - meterGap) / 2f);
        float hpRatio = data.MaxHp > 0 ? Math.Clamp(data.Hp / (float)data.MaxHp, 0f, 1f) : 0f;
        float trailRatio = data.TrailRatio >= 0f ? data.TrailRatio : hpRatio;
        string hpText = data.MaxHp > 0 ? $"{Math.Max(0, data.Hp)}/{data.MaxHp}" : $"{Math.Max(0, data.Hp)}/—";
        DrawMeterBlock(
            batch, font, pixel, portrait.X, hpLabelY, halfWidth, Loc.Get("Shared_StatHp"), hpText,
            hpRatio, trailRatio, GothicUi.HpStart, GothicUi.HpEnd, !alive);
        float tpRatio = data.MaxTp > 0 ? Math.Clamp(data.Tp / (float)data.MaxTp, 0f, 1f) : 0f;
        string tpText = data.MaxTp > 0 ? $"{data.Tp}/{data.MaxTp}" : $"{data.Tp}/—";
        DrawMeterBlock(
            batch, font, pixel, portrait.X + halfWidth + meterGap, hpLabelY, halfWidth, Loc.Get("Shared_StatTp"), tpText,
            tpRatio, -1f, GothicUi.TpStart, GothicUi.TpEnd, !alive);

        if (targeted || current || hit)
        {
            Color highlight = targeted ? GothicUi.GoldBright : current ? GothicUi.ActiveGlow : GothicUi.HitRing;
            GothicUi.DrawBorder(batch, pixel, card, 2, highlight);
        }

        if (data.ShowKoBadge)
        {
            batch.Draw(pixel, card, new Color(12, 12, 14) * 0.45f);
            GothicUi.DrawBadge(batch, font, pixel, Loc.Get("Shared_KoBadge"), portrait.Right - 4, portrait.Y + 4, GothicUi.GoldMid, GothicUi.MutedText, 0.56f);
        }

        return portrait;
    }

    internal static void DrawMeterBlock(
        SpriteBatch batch,
        SpriteFont font,
        Texture2D pixel,
        float x,
        float y,
        float width,
        string label,
        string value,
        float ratio,
        float trailRatio,
        Color start,
        Color end,
        bool dim)
    {
        const float labelScale = 0.6f;
        Color labelColor = dim ? GothicUi.MutedText : GothicUi.MeterLabelColor;
        float valueW = font.MeasureString(value).X * labelScale;
        batch.DrawString(font, label, new Vector2(x + 1, y + 1), Color.Black * 0.8f, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);
        batch.DrawString(font, label, new Vector2(x, y), labelColor, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);
        batch.DrawString(font, value, new Vector2(x + width - valueW + 1, y + 1), Color.Black * 0.8f, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);
        batch.DrawString(font, value, new Vector2(x + width - valueW, y), labelColor, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);

        Rectangle track = new(
            (int)MathF.Round(x),
            (int)MathF.Ceiling(y + (font.LineSpacing * labelScale)) + 1,
            Math.Max(1, (int)MathF.Round(width)),
            MeterTrackHeight);
        GothicUi.DrawMeter(batch, pixel, track, ratio, trailRatio, start, end);
    }
}
