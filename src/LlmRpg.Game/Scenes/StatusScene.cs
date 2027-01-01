using LlmRpg.Core.Themes;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Game.Assets;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// One tab per active party member (reserves are the guild roster), five
// panels (attributes, derived, equipment, resistances, skills). Pure
// display: values are pure functions of loaded records; no file IO, no
// inference. Unknown class/equipment ids and level < 1 degrade to
// placeholders instead of throwing from the draw loop.
// Y pushes the quest journal, X the shared EquipScene. Both pushes raise
// _resumeResync: the pushing/popping key may still be held on the next
// frame, and the frozen bookkeeping would read it as a fresh edge and
// double-pop. The first frame's edges are swallowed for the same reason.

/// <summary>
/// Status screen: one tab per active member, five stat panels.
/// Left/Right switch tabs (wrap), Y pushes the quest journal, X the
/// equip scene, Esc pops to town. Catalog rejections degrade to
/// placeholders instead of throwing from the draw loop.
/// </summary>
public sealed class StatusScene : ITownScene
{
    // Layout anchors on the 1024x576 virtual canvas.
    private const int Margin = 16;
    private const int TabY = 52;
    private const int HeaderY = 88;
    private const int HeaderHeight = 34;
    private const int ContentTop = 128;
    private const int ContentBottom = 542;
    private const int PortraitX = 24;
    private const int PortraitWidth = 312;
    private const int MiddleX = 348;
    private const int MiddleWidth = 312;
    private const int RightX = 670;
    private const int RightWidth = 330;
    private const int PanelGapY = 8;

    private const int FrameCornerOuter = 44;
    private const int FrameCornerPanel = 24;
    private const int FrameCornerPortrait = 34;
    private const int FrameCornerPlaque = 14;

    private const float PanelInsetX = 22f;
    private const float PanelTitleScale = 0.74f;
    private const float PanelTextScale = 0.72f;
    private const float PanelSmallScale = 0.64f;
    private static string TitleText => Loc.Get("Status_Title");

    // Fallback only when the host font failed to load (Draw then clears).
    private const int EstimatedLineHeight = 22;

    // Footer hint: keys by word — arrows are not in the Dialogue font.
    private static string HintText => Loc.Get("Status_Hint");

    // Background every scene clears with.
    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly TownGame _host;

    // Active party only (reserves are the guild roster); held by reference.
    private readonly IReadOnlyList<Character> _members;

    // Panels frame/title only; this scene draws their content.
    private readonly Panel _attributes;
    private readonly Panel _derived;
    private readonly Panel _equipment;
    private readonly Panel _resistances;
    private readonly Panel _skills;

    // Fixed region rectangles (1024x576 virtual canvas).
    private static readonly Rectangle OuterBounds = new(8, 8, 1008, 550);
    private static readonly Rectangle TitlePlaqueBounds = new((VirtualScreen.Width - 300) / 2, 12, 300, 36);
    private static readonly Rectangle HeaderStripBounds = new(24, HeaderY, 976, HeaderHeight);
    private static readonly Rectangle PortraitCardBounds = new(
        PortraitX, ContentTop, PortraitWidth, ContentBottom - ContentTop);

    // Selected member index (Left/Right, wraps).
    private int _selected;

    // Per-member portraits (parallel to _members; null -> placeholder).
    // Static cache: a cached null counts as resolved, so absent art is
    // only probed once. Render-thread only.
    private static readonly Dictionary<string, Texture2D?> _characterArtCache = [];
    private Texture2D?[] _memberArt = [];

    // Card border / class-backdrop art, as on hero cards.
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    // Edge bookkeeping for Left/Right/Y/X/Esc (held key fires once).
    private KeyboardState _previousKeyboard = new();

    // Raised at birth (town's Y push) and on journal/equip pushes: the
    // pushing/popping key may still be held while this scene's bookkeeping
    // is empty/frozen, so without a resync it would phantom-fire on the
    // next frame. Update resyncs before any edge detection.
    private bool _resumeResync;

    // Single 1x1 white texture for widget fills/borders.
    private Texture2D _whiteTexture = null!;

    /// <summary>Always false — Esc pops to town; this scene never exits.</summary>
    public bool ExitRequested => false;

    /// <param name="host">Host with a fully loaded TownState (Party non-null).</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public StatusScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;
        _members = host.TownState.Party!.Active;

        // Panel regions (card-framed).
        _attributes = new Panel(
            new Rectangle(MiddleX, ContentTop, MiddleWidth, 204), Loc.Get("Status_PanelAttributes"));
        _derived = new Panel(
            new Rectangle(MiddleX, ContentTop + 204 + PanelGapY, MiddleWidth, 202), Loc.Get("Status_PanelDerived"));
        _equipment = new Panel(
            new Rectangle(RightX, ContentTop, RightWidth, 160), Loc.Get("Status_PanelEquipment"));
        _skills = new Panel(
            new Rectangle(RightX, ContentTop + 160 + PanelGapY, RightWidth, 128), Loc.Get("Status_PanelSkills"));
        _resistances = new Panel(
            new Rectangle(RightX, ContentTop + 160 + PanelGapY + 128 + PanelGapY, RightWidth, 110), Loc.Get("Status_PanelResistances"));

        _resumeResync = true; // birth: swallow the held pushing Y
    }

    /// <summary>Creates the white texture and resolves member portraits.</summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        // Per-member portraits; absent/unresolvable -> placeholder.
        _memberArt = new Texture2D?[_members.Count];
        for (int i = 0; i < _members.Count; i++)
        {
            _memberArt[i] = ResolveMemberPortrait(_members[i]);
        }

        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>
    /// Portrait for one member (race x base class path; branch/elite reuse
    /// their path portrait). Unknown race/class -> null (placeholder).
    /// </summary>
    private Texture2D? ResolveMemberPortrait(Character member)
    {
        string path;
        try
        {
            path = PortraitCatalog.CharacterPortraitKey(member);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (KeyNotFoundException)
        {
            return null;
        }

        string cacheKey = $"{_host.Assets.Root}|{path}";
        if (!_characterArtCache.TryGetValue(cacheKey, out Texture2D? art))
        {
            art = _host.Assets.LoadTexture(path); // null when absent
            _characterArtCache[cacheKey] = art;
        }

        return art;
    }

    /// <summary>One frame: Left/Right tabs, Y journal, X equip, Esc pops.</summary>
    /// <param name="keyboard">Frame's keyboard state.</param>
    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            // Resync before edge detection: the held pushing/popping key
            // would otherwise read as a fresh edge.
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        int count = _members.Count;
        if (count > 0)
        {
            if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left))
            {
                _selected = (_selected - 1 + count) % count;
            }
            else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right))
            {
                _selected = (_selected + 1) % count;
            }
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Y))
        {
            PushJournal();
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.X))
        {
            PushEquip();
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            _host.PopScene();
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>Pushes the journal and raises the resume-resync flag.</summary>
    private void PushJournal()
    {
        _host.PushScene(new QuestJournalScene(_host));
        _resumeResync = true;
    }

    /// <summary>Pushes the equip scene and raises the resume-resync flag.</summary>
    private void PushEquip()
    {
        _host.PushScene(new EquipScene(_host));
        _resumeResync = true;
    }

    /// <summary>One frame: tab row, header, portrait card, panels, hint.</summary>
    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(BackgroundColor);

        SpriteFont? font = _host.Font;
        if (font is null)
        {
            return;
        }

        SpriteBatch batch = _host.Batch;
        VirtualScreen.Begin(batch, graphicsDevice);
        UiRenderContext ctx = new(batch, font, _whiteTexture);

        DrawOuterFrame(ctx);
        DrawTitlePlaque(ctx);
        if (_members.Count > 0)
        {
            Character member = _members[_selected];
            ClassDef? resolvedClass = TryResolveClass(member.ClassId);

            DrawTabs(ctx);
            DrawHeader(ctx, member, resolvedClass);
            DrawPortraitCard(ctx, member, resolvedClass);
            DrawPanels(ctx, member, resolvedClass);
        }

        DrawHintPanel(ctx);
        GothicUi.DrawKeyHint(batch, font, HintText, new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height), 559, 0.60f);
        batch.End();
    }

    private void DrawOuterFrame(UiRenderContext ctx)
    {
        ctx.Batch.Draw(ctx.Pixel, OuterBounds, new Color(8, 10, 14) * 0.92f);
        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, OuterBounds, FrameCornerOuter);
    }

    private void DrawTitlePlaque(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;
        Rectangle plaque = TitlePlaqueBounds;
        ctx.Batch.Draw(ctx.Pixel, plaque, new Color(10, 13, 19) * 0.96f);
        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, plaque, FrameCornerPlaque);

        const float scale = 0.86f;
        float w = font.MeasureString(TitleText).X * scale;
        float h = font.LineSpacing * scale;
        Vector2 pos = new(plaque.X + ((plaque.Width - w) / 2f), plaque.Y + ((plaque.Height - h) / 2f));
        ctx.Batch.DrawString(font, TitleText, pos + new Vector2(1, 1), Color.Black * 0.75f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        ctx.Batch.DrawString(font, TitleText, pos, GothicUi.GoldBright, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    // Bordered panel behind the footer key-hint line. DrawKeyHint draws
    // shadowed text only (centered at y=559, 0.60 scale); this panel is
    // fitted to that measured text with padding, preserving its position.
    // Drawn before the hint so the text sits on top.
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (string.IsNullOrEmpty(HintText))
        {
            return;
        }

        const float scale = 0.60f;
        const int hintY = 559;
        const int padX = 10;
        const int padY = 2;
        float textWidth = ctx.Font.MeasureString(HintText).X * scale;
        int panelWidth = (int)Math.Ceiling(textWidth) + 2 * padX;
        if (panelWidth > VirtualScreen.Width)
        {
            panelWidth = VirtualScreen.Width;
        }

        int panelHeight = (int)Math.Ceiling(ctx.Font.LineSpacing * scale) + 2 * padY;
        int panelX = Math.Clamp((int)Math.Floor((VirtualScreen.Width - textWidth) / 2f) - padX, 0, VirtualScreen.Width - panelWidth);
        int panelY = Math.Clamp(hintY - padY, 0, Math.Max(0, VirtualScreen.Height - panelHeight));
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(panelX, panelY, panelWidth, panelHeight), inflate: 0);
    }

    private void DrawTabs(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;
        int count = _members.Count;
        if (count == 0)
        {
            return;
        }

        const float maxGap = 26f;
        float gap = maxGap;
        float sum = 0f;
        for (int i = 0; i < count; i++)
        {
            sum += font.MeasureString(_members[i].Name).X;
        }

        float natural = sum + gap * (count - 1);
        float maxWidth = VirtualScreen.Width - 140f;
        if (natural > maxWidth)
        {
            gap = Math.Max(8f, (maxWidth - sum) / Math.Max(1, count - 1));
        }

        float scale = Math.Min(0.82f, maxWidth / Math.Max(1f, sum + gap * (count - 1)));
        float total = (sum * scale) + (gap * (count - 1));
        float x = (VirtualScreen.Width - total) / 2f;

        // One bordered panel behind the whole tab row (names + separators
        // + selected underline). Text positions are unchanged; the panel
        // is fitted to the measured row with padding so the border clears
        // the text and the underline.
        {
            const int padX = 12;
            const int padY = 6;
            int panelWidth = (int)Math.Ceiling(total) + 2 * padX;
            if (panelWidth > VirtualScreen.Width)
            {
                panelWidth = VirtualScreen.Width;
            }

            int panelHeight = (int)Math.Ceiling(font.LineSpacing * scale) + 2 * padY;
            int panelX = Math.Clamp((int)Math.Floor(x - padX), 0, VirtualScreen.Width - panelWidth);
            TownChrome.DrawCardPanel(
                ctx.Batch, ctx.Pixel, _cardArt,
                new Rectangle(panelX, TabY - padY, panelWidth, panelHeight), inflate: 0);
        }

        for (int i = 0; i < count; i++)
        {
            string name = _members[i].Name;
            float width = font.MeasureString(name).X * scale;
            if (i > 0)
            {
                string sep = Loc.Get("Status_TabSeparator");
                float sepW = font.MeasureString(sep).X * scale;
                ctx.Batch.DrawString(
                    font, sep, new Vector2(x - (gap / 2f) - (sepW / 2f), TabY),
                    GothicUi.GoldMid * 0.45f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }

            bool selected = i == _selected;
            Color color = selected ? GothicUi.GoldBright : GothicUi.MutedText;
            if (selected)
            {
                ctx.Batch.DrawString(font, name, new Vector2(x + 1, TabY + 1), Color.Black * 0.75f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                float underlineW = width + 12f;
                ctx.Batch.Draw(
                    ctx.Pixel,
                    new Rectangle((int)(x - 6f), (int)(TabY + (font.LineSpacing * scale) + 2f), (int)underlineW, 2),
                    GothicUi.GoldBright);
            }

            ctx.Batch.DrawString(font, name, new Vector2(x, TabY), color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            x += width + gap;
        }
    }

    private void DrawHeader(UiRenderContext ctx, Character member, ClassDef? resolvedClass)
    {
        SpriteFont font = ctx.Font;
        Rectangle strip = HeaderStripBounds;
        ctx.Batch.Draw(ctx.Pixel, strip, new Color(10, 13, 19) * 0.86f);
        ctx.Batch.Draw(ctx.Pixel, new Rectangle(strip.X, strip.Y, strip.Width, 1), GothicUi.GoldMid * 0.55f);
        ctx.Batch.Draw(ctx.Pixel, new Rectangle(strip.X, strip.Bottom - 1, strip.Width, 1), GothicUi.GoldMid * 0.55f);
        // Full border (not just top/bottom rules) so the header line and
        // XP label sit inside a bordered strip; the XP meter already has
        // its own DrawMeter border.
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, strip, UiKit.BorderThickness, UiKit.BorderColor);

        string className = resolvedClass is not null ? resolvedClass.Name : member.ClassId;
        string left = Loc.Format("Status_HeaderLine", member.Level, className.ToUpperInvariant(), member.Name.ToUpperInvariant());
        const float leftScale = 0.84f;
        ctx.Batch.DrawString(font, left, new Vector2(strip.X + 14f + 1f, strip.Y + 6f + 1f), Color.Black * 0.75f, 0f, Vector2.Zero, leftScale, SpriteEffects.None, 0f);
        ctx.Batch.DrawString(font, left, new Vector2(strip.X + 14f, strip.Y + 6f), GothicUi.GoldBright, 0f, Vector2.Zero, leftScale, SpriteEffects.None, 0f);

        long threshold = member.Level >= 1 ? Progression.ExpToNext(member.Level) : 0;
        string xpLabel = threshold <= 0
            ? Loc.Get("Status_ExpMax")
            : Loc.Format("Status_ExpProgress", member.Exp, threshold, Math.Max(0, threshold - member.Exp));
        const float xpScale = 0.62f;
        const int xpBarWidth = 220;
        const int xpBarHeight = 8;
        int barX = strip.Right - 14 - xpBarWidth;
        int barY = strip.Y + 21;
        float xpW = font.MeasureString(xpLabel).X * xpScale;
        ctx.Batch.DrawString(font, xpLabel, new Vector2(strip.Right - 14 - xpW, strip.Y + 2f), UiKit.PrimaryTextColor, 0f, Vector2.Zero, xpScale, SpriteEffects.None, 0f);

        Rectangle bar = new(barX, barY, xpBarWidth, xpBarHeight);
        float ratio = threshold <= 0 ? 1f : Math.Clamp((float)member.Exp / threshold, 0f, 1f);
        GothicUi.DrawMeter(ctx.Batch, ctx.Pixel, bar, ratio, -1f, new Color(150, 112, 48), new Color(236, 210, 154));
    }

    private void DrawPortraitCard(UiRenderContext ctx, Character member, ClassDef? resolvedClass)
    {
        SpriteFont font = ctx.Font;
        Rectangle card = PortraitCardBounds;

        Texture2D? backdrop = _cardArt.BackdropFor(member.ClassId);
        if (backdrop is not null)
        {
            DrawCovered(ctx, backdrop, card);
            ctx.Batch.Draw(ctx.Pixel, card, new Color(8, 10, 14) * 0.32f);
        }
        else
        {
            Color accent = HeroCardArt.FallbackBackdropColor(member.ClassId);
            Color top = Color.Lerp(new Color(32, 30, 38), accent, 0.35f);
            GothicUi.DrawVerticalGradient(ctx.Batch, ctx.Pixel, card, top, new Color(12, 12, 16));
        }

        Texture2D? art = _selected >= 0 && _selected < _memberArt.Length ? _memberArt[_selected] : null;
        if (art is not null)
        {
            DrawCovered(ctx, art, new Rectangle(card.X + 3, card.Y + 3, card.Width - 6, card.Height - 6), verticalAnchor: 0f);
        }

        // Scrims for the overlaid text.
        GothicUi.DrawVerticalGradient(
            ctx.Batch, ctx.Pixel, new Rectangle(card.X + 1, card.Y + 1, card.Width - 2, 128),
            new Color(6, 8, 12) * 0.72f, new Color(6, 8, 12) * 0f);
        GothicUi.DrawVerticalGradient(
            ctx.Batch, ctx.Pixel, new Rectangle(card.X + 1, card.Bottom - 160, card.Width - 2, 159),
            new Color(6, 8, 12) * 0f, new Color(6, 8, 12) * 0.94f);

        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, card, FrameCornerPortrait);

        float left = card.X + 18f;
        DrawScaledText(ctx.Batch, font, Loc.Get("Status_LevelLabel"), new Vector2(left, card.Y + 14f), GothicUi.GoldMid, 0.62f, shadow: true);
        DrawScaledText(ctx.Batch, font, member.Level.ToString(), new Vector2(left, card.Y + 31f), GothicUi.GoldBright, 1.55f, shadow: true);

        float right = card.Right - 18f;
        string className = resolvedClass is not null ? resolvedClass.Name : member.ClassId;
        DrawRightAligned(ctx.Batch, font, className.ToUpperInvariant(), right, card.Y + 14f, GothicUi.GoldBright, 0.78f, shadow: true);
        DrawRightAligned(ctx.Batch, font, member.Race.ToUpperInvariant(), right, card.Y + 38f, UiKit.RowTextColor, 0.68f, shadow: true);
        DrawRightAligned(
            ctx.Batch, font,
            Loc.Format("Status_DutyFaith", member.Duty.ToUpperInvariant(), member.Faith.ToUpperInvariant()),
            right, card.Y + 58f, GothicUi.MutedText, 0.64f, shadow: true);

        DerivedStats? derived = TryDerive(member);
        int maxHp = derived?.MaxHp ?? 0;
        int maxTp = derived?.MaxTp ?? 0;
        float meterX = card.X + 18f;
        float meterW = card.Width - 36f;
        float hpLabelY = card.Bottom - 124f;

        DrawScaledText(ctx.Batch, font, Loc.Get("Status_HpLabel"), new Vector2(meterX, hpLabelY), GothicUi.LogHeal, 0.70f, shadow: true);
        DrawRightAligned(
            ctx.Batch, font,
            maxHp > 0
                ? Loc.Format("Status_HpValue", Math.Max(0, member.Hp), maxHp)
                : Loc.Format("Status_HpValueUnknown", Math.Max(0, member.Hp)),
            meterX + meterW, hpLabelY, UiKit.PrimaryTextColor, 0.70f, shadow: true);
        float hpRatio = maxHp > 0 ? Math.Clamp(member.Hp / (float)maxHp, 0f, 1f) : 0f;
        GothicUi.DrawMeter(
            ctx.Batch, ctx.Pixel,
            new Rectangle((int)meterX, (int)(hpLabelY + 18f), (int)meterW, 10),
            hpRatio, -1f, GothicUi.HpStart, GothicUi.HpEnd);

        float tpLabelY = hpLabelY + 42f;
        DrawScaledText(ctx.Batch, font, Loc.Get("Status_TpLabel"), new Vector2(meterX, tpLabelY), GothicUi.TpEnd, 0.70f, shadow: true);
        DrawRightAligned(
            ctx.Batch, font,
            maxTp > 0
                ? Loc.Format("Status_TpValue", Math.Max(0, member.Tp), maxTp)
                : Loc.Format("Status_TpValueUnknown", Math.Max(0, member.Tp)),
            meterX + meterW, tpLabelY, UiKit.PrimaryTextColor, 0.70f, shadow: true);
        float tpRatio = maxTp > 0 ? Math.Clamp(member.Tp / (float)maxTp, 0f, 1f) : 0f;
        GothicUi.DrawMeter(
            ctx.Batch, ctx.Pixel,
            new Rectangle((int)meterX, (int)(tpLabelY + 18f), (int)meterW, 10),
            tpRatio, -1f, GothicUi.TpStart, GothicUi.TpEnd);

        string status = member.Hp <= 0 ? Loc.Get("Status_ConditionFallen") : Loc.Get("Status_ConditionNormal");
        DrawScaledText(
            ctx.Batch, font, Loc.Format("Status_ConditionLine", status),
            new Vector2(meterX, card.Bottom - 36f),
            member.Hp <= 0 ? GothicUi.HitRing : GothicUi.MutedText, 0.68f, shadow: true);
    }

    private void DrawScaledText(
        SpriteBatch batch, SpriteFont font, string text, Vector2 position, Color color, float scale, bool shadow)
    {
        if (shadow)
        {
            batch.DrawString(font, text, position + new Vector2(1, 1), Color.Black * 0.8f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        batch.DrawString(font, text, position, color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    private static void DrawRightAligned(
        SpriteBatch batch, SpriteFont font, string text, float rightX, float y, Color color, float scale, bool shadow)
    {
        float w = font.MeasureString(text).X * scale;
        Vector2 pos = new(rightX - w, y);
        if (shadow)
        {
            batch.DrawString(font, text, pos + new Vector2(1, 1), Color.Black * 0.8f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        batch.DrawString(font, text, pos, color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    /// <summary>Cover-fill: uniform scale to cover the rect, cropping overflow.</summary>
    private static void DrawCovered(
        UiRenderContext ctx, Texture2D texture, Rectangle destination, float verticalAnchor = 0.5f)
    {
        float scaleX = (float)destination.Width / texture.Width;
        float scaleY = (float)destination.Height / texture.Height;
        float scale = Math.Max(scaleX, scaleY);
        int sourceWidth = Math.Min(texture.Width, (int)Math.Ceiling(destination.Width / scale));
        int sourceHeight = Math.Min(texture.Height, (int)Math.Ceiling(destination.Height / scale));
        int sourceX = Math.Max(0, (texture.Width - sourceWidth) / 2);
        int sourceY = Math.Clamp(
            (int)MathF.Round((texture.Height - sourceHeight) * Math.Clamp(verticalAnchor, 0f, 1f)),
            0,
            Math.Max(0, texture.Height - sourceHeight));
        ctx.Batch.Draw(
            texture, destination,
            new Rectangle(sourceX, sourceY, sourceWidth, sourceHeight),
            Color.White);
    }

    private void DrawPanels(UiRenderContext ctx, Character member, ClassDef? resolvedClass)
    {
        DrawCardPanelFrame(ctx, _attributes, member);
        DrawCardPanelFrame(ctx, _derived, member);
        DrawCardPanelFrame(ctx, _equipment, member);
        DrawCardPanelFrame(ctx, _skills, member);
        DrawCardPanelFrame(ctx, _resistances, member);

        DrawAttributes(ctx, member);
        DrawDerived(ctx, member);
        DrawEquipment(ctx, member);
        DrawSkills(ctx, resolvedClass);
        DrawResistances(ctx, member);
    }

    private void DrawCardPanelFrame(UiRenderContext ctx, Panel panel, Character member)
    {
        SpriteFont font = ctx.Font;
        Rectangle bounds = panel.Bounds;
        Texture2D? classBackdrop = _cardArt.BackdropFor(member.ClassId);
        if (classBackdrop is not null)
        {
            DrawCovered(ctx, classBackdrop, bounds);
            ctx.Batch.Draw(ctx.Pixel, bounds, new Color(8, 10, 14) * 0.86f);
        }
        else
        {
            Color accent = HeroCardArt.FallbackBackdropColor(member.ClassId);
            Color top = Color.Lerp(new Color(32, 29, 30), accent, 0.20f);
            GothicUi.DrawVerticalGradient(ctx.Batch, ctx.Pixel, bounds, top, new Color(16, 15, 18));
        }

        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, bounds, FrameCornerPanel);

        if (panel.Title.Length > 0)
        {
            float tw = font.MeasureString(panel.Title).X * PanelTitleScale;
            float titleX = bounds.X + ((bounds.Width - tw) / 2f);
            float titleY = bounds.Y + 9f;
            ctx.Batch.DrawString(font, panel.Title, new Vector2(titleX + 1, titleY + 1), Color.Black * 0.75f, 0f, Vector2.Zero, PanelTitleScale, SpriteEffects.None, 0f);
            ctx.Batch.DrawString(font, panel.Title, new Vector2(titleX, titleY), GothicUi.GoldBright, 0f, Vector2.Zero, PanelTitleScale, SpriteEffects.None, 0f);

            float lineY = titleY + (font.LineSpacing * PanelTitleScale / 2f);
            int lineH = Math.Max(1, (int)MathF.Round(1f));
            Color lineColor = GothicUi.GoldMid * 0.42f;
            int leftEnd = Math.Max(bounds.X + 12, (int)titleX - 8);
            if (leftEnd > bounds.X + 22)
            {
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.X + 22, (int)lineY, leftEnd - (bounds.X + 22), lineH), lineColor);
            }

            int rightStart = (int)(titleX + tw) + 8;
            int rightEnd = bounds.Right - 22;
            if (rightEnd > rightStart)
            {
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(rightStart, (int)lineY, rightEnd - rightStart, lineH), lineColor);
            }
        }
    }

    private static float RowStep(SpriteFont font, float scale) => (font.LineSpacing * scale) + 3.2f;

    private static void DrawRowRule(UiRenderContext ctx, Rectangle bounds, float y)
    {
        int x0 = bounds.X + (int)PanelInsetX;
        int x1 = bounds.Right - (int)PanelInsetX;
        ctx.Batch.Draw(ctx.Pixel, new Rectangle(x0, (int)y, Math.Max(1, x1 - x0), 1), Color.White * 0.07f);
    }

    private void DrawAttributes(UiRenderContext ctx, Character member)
    {
        SpriteFont font = ctx.Font;
        Rectangle bounds = _attributes.Bounds;
        CharacterAttributes? attrs = TryAttributes(member);
        (string Label, int? Value)[] rows =
        [
            (Loc.Get("Status_AttrStr"), attrs?.Str), (Loc.Get("Status_AttrVit"), attrs?.Vit), (Loc.Get("Status_AttrInt"), attrs?.Int),
            (Loc.Get("Status_AttrWis"), attrs?.Wis), (Loc.Get("Status_AttrAgi"), attrs?.Agi), (Loc.Get("Status_AttrLuc"), attrs?.Luc),
        ];

        float scale = PanelTextScale;
        float x0 = bounds.X + PanelInsetX;
        float x1 = bounds.Right - PanelInsetX;
        float y = bounds.Y + 40f;
        float step = RowStep(font, scale);
        const int pipW = 4;
        const int pipGap = 1;
        const int pipCount = 10;
        const int pipsTotal = pipCount * (pipW + pipGap) - pipGap;

        for (int i = 0; i < rows.Length; i++)
        {
            ctx.Batch.DrawString(font, rows[i].Label, new Vector2(x0, y), UiKit.RowTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            if (rows[i].Value is int value)
            {
                string valueText = value.ToString();
                float valueW = font.MeasureString(valueText).X * scale;
                float pipsX = x1 - pipsTotal;
                ctx.Batch.DrawString(font, valueText, new Vector2(pipsX - 7f - valueW, y), UiKit.PrimaryTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                int filled = Math.Clamp((int)MathF.Round(value * pipCount / 50f), 0, pipCount);
                for (int p = 0; p < pipCount; p++)
                {
                    Rectangle pip = new((int)(pipsX + p * (pipW + pipGap)), (int)(y + (font.LineSpacing * scale * 0.28f)), pipW, (int)(font.LineSpacing * scale * 0.46f));
                    ctx.Batch.Draw(ctx.Pixel, pip, p < filled ? GothicUi.GoldMid : new Color(52, 50, 48));
                }
            }
            else
            {
                DrawRightAligned(ctx.Batch, font, Loc.Get("Status_EmDash"), x1, y, UiKit.DetailTextColor, scale, shadow: false);
            }

            if (i < rows.Length - 1)
            {
                DrawRowRule(ctx, bounds, y + step - 3f);
            }

            y += step;
        }
    }

    private void DrawDerived(UiRenderContext ctx, Character member)
    {
        SpriteFont font = ctx.Font;
        Rectangle bounds = _derived.Bounds;
        DerivedStats? derived = TryDerive(member);
        (string Label, int? Value)[] rows =
        [
            (Loc.Get("Status_DerAtk"), derived?.Atk), (Loc.Get("Status_DerDef"), derived?.Def), (Loc.Get("Status_DerMDef"), derived?.MDef),
            (Loc.Get("Status_DerHit"), derived?.Hit), (Loc.Get("Status_DerEva"), derived?.Eva), (Loc.Get("Status_DerCrt"), derived?.Crt),
        ];

        float scale = PanelTextScale;
        float x0 = bounds.X + PanelInsetX;
        float x1 = bounds.Right - PanelInsetX;
        float y = bounds.Y + 40f;
        float step = RowStep(font, scale);

        for (int i = 0; i < rows.Length; i++)
        {
            ctx.Batch.DrawString(font, rows[i].Label, new Vector2(x0, y), UiKit.RowTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            string valueText = rows[i].Value is int v ? v.ToString() : Loc.Get("Status_EmDash");
            DrawRightAligned(ctx.Batch, font, valueText, x1, y, rows[i].Value is not null ? UiKit.PrimaryTextColor : UiKit.DetailTextColor, scale, shadow: false);
            if (i < rows.Length - 1)
            {
                DrawRowRule(ctx, bounds, y + step - 3f);
            }

            y += step;
        }
    }

    private void DrawEquipment(UiRenderContext ctx, Character member)
    {
        SpriteFont font = ctx.Font;
        Rectangle bounds = _equipment.Bounds;
        string[] slots =
        [
            Loc.Get("Status_SlotWeapon"), Loc.Get("Status_SlotShield"), Loc.Get("Status_SlotHead"),
            Loc.Get("Status_SlotArmor"), Loc.Get("Status_SlotAccessory"),
        ];
        string?[] items =
        [
            member.Equipment.Weapon, member.Equipment.Shield, member.Equipment.Head,
            member.Equipment.Armor, member.Equipment.Accessory,
        ];

        float scale = 0.70f;
        float x0 = bounds.X + PanelInsetX;
        float x1 = bounds.Right - PanelInsetX;
        float y = bounds.Y + 39f;
        float step = (font.LineSpacing * scale) + 3.2f;

        for (int i = 0; i < slots.Length; i++)
        {
            string? itemId = items[i];
            if (itemId is null)
            {
                ctx.Batch.DrawString(font, Loc.Format("Status_EquipmentEmpty", slots[i]), new Vector2(x0, y), UiKit.DetailTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }
            else
            {
                try
                {
                    ItemDef item = ItemCatalog.ById(itemId);
                    string suffix = FormatBonus(item.Bonus);
                    ctx.Batch.DrawString(font, item.Name, new Vector2(x0, y), UiKit.RowTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                    if (suffix.Length > 0)
                    {
                        DrawRightAligned(ctx.Batch, font, suffix, x1, y, GothicUi.GoldMid, scale, shadow: false);
                    }
                }
                catch (KeyNotFoundException)
                {
                    ctx.Batch.DrawString(font, itemId, new Vector2(x0, y), UiKit.RowTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                }
            }

            if (i < slots.Length - 1)
            {
                DrawRowRule(ctx, bounds, y + step - 2.5f);
            }

            y += step;
        }
    }

    private void DrawSkills(UiRenderContext ctx, ClassDef? resolvedClass)
    {
        SpriteFont font = ctx.Font;
        Rectangle bounds = _skills.Bounds;
        float x0 = bounds.X + PanelInsetX;
        float x1 = bounds.Right - PanelInsetX;
        float scale = 0.70f;
        float y = bounds.Y + 40f;
        float step = (font.LineSpacing * scale) + 3.5f;

        if (resolvedClass is null)
        {
            ctx.Batch.DrawString(font, Loc.Get("Status_NoSkills"), new Vector2(x0, y), UiKit.DetailTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            return;
        }

        IReadOnlyList<SkillDef> skills = resolvedClass.Skills;
        int count = Math.Min(skills.Count, 2);
        for (int i = 0; i < count; i++)
        {
            SkillDef skill = skills[i];
            ctx.Batch.DrawString(font, skill.Name, new Vector2(x0, y), UiKit.RowTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            DrawRightAligned(ctx.Batch, font, Loc.Format("Status_SkillMeta", skill.MinLevel, skill.TpCost), x1, y, GothicUi.MutedText, scale, shadow: false);
            if (i < count - 1)
            {
                DrawRowRule(ctx, bounds, y + step - 2.5f);
            }

            y += step;
        }
    }

    private void DrawResistances(UiRenderContext ctx, Character member)
    {
        SpriteFont font = ctx.Font;
        Rectangle bounds = _resistances.Bounds;
        CharacterResistances res = member.Resistances;
        (string Label, int Value)[] axes =
        [
            (Loc.Get("Status_ResSlash"), res.Slash), (Loc.Get("Status_ResBlunt"), res.Blunt), (Loc.Get("Status_ResPierce"), res.Pierce),
            (Loc.Get("Status_ResFire"), res.Fire), (Loc.Get("Status_ResIce"), res.Ice), (Loc.Get("Status_ResVolt"), res.Volt),
            (Loc.Get("Status_ResHoly"), res.Holy), (Loc.Get("Status_ResDark"), res.Dark),
        ];

        float scale = PanelSmallScale;
        float innerX = bounds.X + PanelInsetX;
        float innerW = bounds.Width - (2 * PanelInsetX);
        float cellW = innerW / 3f;
        float y = bounds.Y + 38f;
        float step = (font.LineSpacing * scale) + 2.2f;

        for (int i = 0; i < axes.Length; i++)
        {
            int row = i / 3;
            int col = i % 3;
            string text = Loc.Format("Status_ResistanceValue", axes[i].Label, axes[i].Value);
            ctx.Batch.DrawString(
                font, text,
                new Vector2(innerX + col * cellW, y + row * step),
                UiKit.RowTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }
    }

    /// <summary>One stat cell; null value degrades to an em dash.</summary>
    private static void DrawStatCell(UiRenderContext ctx, float x, float y, string label, int? value)
    {
        string text = value is int v
            ? Loc.Format("Status_StatValue", label, v)
            : Loc.Format("Status_StatValueUnknown", label);
        Color color = value is not null ? UiKit.RowTextColor : UiKit.DetailTextColor;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }

    /// <summary>Non-zero bonus components in field order; "" for null/all-zero.</summary>
    private static string FormatBonus(ItemBonus? bonus)
    {
        if (bonus is null)
        {
            return "";
        }

        var parts = new List<string>(8);
        AppendBonusPart(parts, Loc.Get("Status_BonusAtk"), bonus.Atk);
        AppendBonusPart(parts, Loc.Get("Status_BonusDef"), bonus.Def);
        AppendBonusPart(parts, Loc.Get("Status_BonusStr"), bonus.Str);
        AppendBonusPart(parts, Loc.Get("Status_BonusVit"), bonus.Vit);
        AppendBonusPart(parts, Loc.Get("Status_BonusInt"), bonus.Int);
        AppendBonusPart(parts, Loc.Get("Status_BonusWis"), bonus.Wis);
        AppendBonusPart(parts, Loc.Get("Status_BonusAgi"), bonus.Agi);
        AppendBonusPart(parts, Loc.Get("Status_BonusLuc"), bonus.Luc);
        return string.Join(" ", parts);
    }

    /// <summary>Appends one non-zero bonus part; zero components are skipped.</summary>
    private static void AppendBonusPart(List<string> parts, string name, int value)
    {
        if (value != 0)
        {
            parts.Add(value > 0
                ? Loc.Format("Status_BonusPositive", name, value)
                : Loc.Format("Status_BonusNegative", name, Math.Abs(value)));
        }
    }

    /// <summary><see cref="ClassTree.ById"/> guarded: unknown id -> null.</summary>
    private static ClassDef? TryResolveClass(string classId)
    {
        try
        {
            return ClassTree.ById(classId);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary><see cref="Progression.Attributes"/> guarded: unknown id -> null.</summary>
    private static CharacterAttributes? TryAttributes(Character member)
    {
        try
        {
            return Progression.Attributes(member);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary><see cref="Progression.Derive"/> guarded: unknown id -> null.</summary>
    private static DerivedStats? TryDerive(Character member)
    {
        try
        {
            return Progression.Derive(member);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }
}
