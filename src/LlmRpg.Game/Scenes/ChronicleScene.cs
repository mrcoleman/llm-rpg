using LlmRpg.Core.Dungeons;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

/// <summary>
/// Epilogue overlay: renders ready-made narration (never calls a model or does file IO).
/// Enter/Esc dismisses via <see cref="TownGame.ReturnToTitle"/>; <see cref="ExitRequested"/>
/// is always false so the host exit guard never fires.
/// </summary>
public sealed class ChronicleScene : ITownScene
{
    private const int Margin = 16;
    private const int HeaderGap = 12;
    private const int HintGap = 8;
    private const int PortraitWidth = 240;
    private const int ColumnGap = 16;

    // Fallback line height when the host font failed to load.
    private const int EstimatedLineHeight = 22;

    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly TownGame _host;
    private readonly string _narration;
    private readonly string _headerText;
    private readonly string _rulerLabel;

    private readonly int _band;
    private readonly IReadOnlyList<string> _headerLines;
    private readonly Rectangle _headerBounds;
    private readonly Rectangle _narrationBounds;
    private readonly Panel _portrait;
    private readonly HintStrip _hint;

    // Seeded in the ctor so a held key cannot phantom-dismiss.
    private bool _dismissed;
    private KeyboardState _previousKeyboard;

    private Texture2D _whiteTexture = null!;

    /// <summary>Always false: dismissal returns to the title, it is not game exit.</summary>
    public bool ExitRequested => false;

    /// <param name="castleVariantId">Castle variant id; unknown/corrupt ids fall back to the raw id.</param>
    public ChronicleScene(TownGame host, string narration, string campaignName, int day,
        string castleVariantId)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(narration);
        ArgumentNullException.ThrowIfNull(campaignName);
        ArgumentNullException.ThrowIfNull(castleVariantId);

        _host = host;
        _narration = narration;
        _headerText = Loc.Format("Chronicle_HeaderFormat", campaignName, day);
        _rulerLabel = Loc.Format("Chronicle_RulerLabelFormat", ResolveCastleLabel(castleVariantId));

        _previousKeyboard = Keyboard.GetState();

        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        int innerWidth = VirtualScreen.Width - 2 * Margin;

        if (font is not null)
        {
            _headerLines = WrapText(font, _headerText, Math.Max(1, innerWidth - 2 * UiKit.Padding));
        }
        else
        {
            _headerLines = new[] { _headerText };
        }

        int headerLineCount = Math.Max(1, _headerLines.Count);
        // Bordered header panel: padding inside the box, so the header
        // text is never bare on the cleared background.
        _headerBounds = new Rectangle(
            Margin, Margin, innerWidth, headerLineCount * _band + 2 * UiKit.Padding);
        int contentTop = _headerBounds.Bottom + HeaderGap;
        int contentBottom = VirtualScreen.Height - Margin - _band - HintGap; // above the hint strip
        int contentHeight = Math.Max(_band, contentBottom - contentTop);

        _portrait = new Panel(
            new Rectangle(Margin, contentTop, PortraitWidth, contentHeight), "");

        _narrationBounds = new Rectangle(
            Margin + PortraitWidth + ColumnGap,
            contentTop,
            Math.Max(1, innerWidth - PortraitWidth - ColumnGap),
            contentHeight);

        _hint = new HintStrip(
            new Rectangle(Margin, 0, innerWidth, VirtualScreen.Height - Margin),
            Loc.Get("Chronicle_HintText"));
    }

    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });
    }

    /// <summary>Enter/Esc dismisses exactly once (guarded by <c>_dismissed</c>). No file IO.</summary>
    public void Update(KeyboardState keyboard)
    {
        if (_dismissed)
        {
            return; // ReturnToTitle already ran — the scene is being popped
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Enter)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            _dismissed = true;
            _host.ReturnToTitle(); // dismiss → title (+ Rebuild); never sets ExitRequested
            return;
        }

        _previousKeyboard = keyboard;
    }

    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(BackgroundColor);

        SpriteFont? font = _host.Font;
        if (font is null)
        {
            return; // font unavailable — cleared screen only
        }

        SpriteBatch batch = _host.Batch;
        VirtualScreen.Begin(batch, graphicsDevice);
        UiRenderContext ctx = new(batch, font, _whiteTexture);

        float lineHeight = font.LineSpacing + 2;

        // Header panel (UiKit.DrawBox) behind the whole header block.
        UiKit.DrawBox(batch, _whiteTexture, _headerBounds, UiKit.CeilingBandColor, UiKit.BorderColor);
        float y = _headerBounds.Y + UiKit.Padding;
        foreach (string line in _headerLines)
        {
            batch.DrawString(
                font, line, new Vector2(_headerBounds.X + UiKit.Padding, y), UiKit.PrimaryTextColor);
            y += lineHeight;
        }

        // One bordered panel for the whole epilogue narration (not per line).
        UiKit.DrawBox(batch, _whiteTexture, _narrationBounds, UiKit.CeilingBandColor, UiKit.BorderColor);
        // Defensive clip only at the content bottom for a pathologically long epilogue.
        float narrY = _narrationBounds.Y + UiKit.Padding;
        float narrMaxWidth = Math.Max(1f, _narrationBounds.Width - 2 * UiKit.Padding);
        float bottom = _narrationBounds.Bottom - UiKit.Padding;
        foreach (string segment in WrapText(font, _narration, narrMaxWidth))
        {
            if (narrY + font.LineSpacing > bottom)
            {
                break; // defensive clip — the epilogue is bounded in practice
            }

            batch.DrawString(
                font, segment, new Vector2(_narrationBounds.X + UiKit.Padding, narrY), UiKit.RowTextColor);
            narrY += lineHeight;
        }

        _portrait.Draw(ctx); // Panel.DrawBox already borders the ruler label inside it.
        DrawPortraitLabel(ctx, lineHeight);

        DrawHintPanel(ctx);
        _hint.Draw(ctx);
        batch.End();
    }

    // Bordered box hugging the hint line. HintStrip draws text only, at
    // Bounds.Bottom - LineSpacing from Bounds.X; the box preserves that
    // position and adds UiKit.Padding on every side.
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (_hint.Text.Length == 0)
        {
            return;
        }

        string displayed = UiKit.Ellipsize(ctx.Font, _hint.Text, _hint.Bounds.Width);
        int width = (int)Math.Ceiling(ctx.Font.MeasureString(displayed).X) + 2 * UiKit.Padding;
        if (width > _hint.Bounds.Width)
        {
            width = _hint.Bounds.Width;
        }

        int y = _hint.Bounds.Bottom - ctx.Font.LineSpacing - UiKit.Padding;
        int height = (int)Math.Ceiling((double)ctx.Font.LineSpacing) + 2 * UiKit.Padding;
        UiKit.DrawBox(
            ctx.Batch, ctx.Pixel,
            new Rectangle(_hint.Bounds.X, y, width, height),
            UiKit.CeilingBandColor, UiKit.BorderColor);
    }

    private void DrawPortraitLabel(UiRenderContext ctx, float lineHeight)
    {
        Rectangle bounds = _portrait.Bounds;
        float maxWidth = bounds.Width - 2 * UiKit.Padding;
        if (maxWidth <= 0)
        {
            return;
        }

        IReadOnlyList<string> lines = WrapText(ctx.Font, _rulerLabel, maxWidth);
        if (lines.Count == 0)
        {
            return;
        }

        float total = lines.Count * lineHeight;
        float y = bounds.Y + Math.Max(UiKit.Padding, (bounds.Height - total) / 2f);
        float centerX = bounds.X + bounds.Width / 2f;
        foreach (string line in lines)
        {
            if (y + ctx.Font.LineSpacing > bounds.Bottom - UiKit.Padding)
            {
                break; // defensive clip inside the frame
            }

            float width = ctx.Font.MeasureString(line).X;
            ctx.Batch.DrawString(
                ctx.Font, line, new Vector2(centerX - width / 2f, y), UiKit.PrimaryTextColor);
            y += lineHeight;
        }
    }

    /// <summary>
    /// The guarded castle-variant display-name lookup (the
    /// TownScene.ResolveCastleLabel precedent): <see cref="CastleCatalog.ById"/>
    /// throws <see cref="ArgumentException"/> on an unknown/corrupt id — fall
    /// back to the raw id so a corrupt campaign.json cannot crash the overlay.
    /// </summary>
    private static string ResolveCastleLabel(string castleVariantId)
    {
        try
        {
            return CastleCatalog.ById(castleVariantId).DisplayName;
        }
        catch (ArgumentException)
        {
            return castleVariantId;
        }
    }

    // Greedy word-wrap; whitespace-class split defends against model-output newlines/tabs.
    private static IReadOnlyList<string> WrapText(SpriteFont font, string text, float maxWidth)
    {
        var wrapped = new List<string>();
        string current = string.Empty;
        foreach (string word in text.Split(' ', '\n', '\r', '\t'))
        {
            if (word.Length == 0)
            {
                continue;
            }

            string candidate = current.Length == 0 ? word : current + " " + word;
            if (current.Length == 0 || font.MeasureString(candidate).X <= maxWidth)
            {
                current = candidate;
            }
            else
            {
                wrapped.Add(current);
                current = word;
            }
        }

        if (current.Length > 0)
        {
            wrapped.Add(current);
        }

        return wrapped;
    }
}
