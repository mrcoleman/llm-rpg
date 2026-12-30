using LlmRpg.Core.Dungeons;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// M6 T2.5 — the chronicle overlay (spec §6.4 / Appendix A.7, §13.8; D9, D12):
// the full-screen epilogue overlay T2.6 pushes once the final story quest is
// completed and the epilogue task has drained. It renders READY-MADE epilogue
// narration (D9 — the EpilogueWriter's display_dialog text or its
// deterministic fallback; this scene NEVER calls a model), a header line
// "{campaignName} — Day {day} · the chronicle ends", the Ruler portrait
// PLACEHOLDER (a dim bordered Panel frame + "{displayName} — the Ruler";
// portrait art is M7 — the frame + label stand in) and the bottom hint strip.
//
// DISMISSAL (T2.2 / D12): Enter OR Esc → host.ReturnToTitle() — pops the scene
// stack back to the title and calls Rebuild so a new campaign can start
// immediately (§5.1). ExitRequested is ALWAYS false: dismissal is NOT game
// exit, so the host's ExitRequested → Autosave guard must never fire (D12/D13;
// Autosave no-ops on a completed campaign anyway). A one-shot _dismissed flag
// guards the ReturnToTitle call exactly once.
//
// INPUT CONTRACT: the scene-level Enter/Esc edges are the scene's
// (UiKit.JustPressed — a held key fires once); _previousKeyboard is seeded
// from Keyboard.GetState() in the ctor (the TitleScene.Rebuild resync rule),
// so a key held at entry cannot phantom-dismiss. The ctor reads NO files and
// Update/Draw perform NO file IO and NO model calls.
//
// THREADING / RENDER CONTRACT: the host's shared SpriteBatch + Dialogue font
// (the internal Batch/Font accessors) + ONE scene-local 1×1 white texture
// created in LoadContent; ONE Begin/End per frame; a null font degrades to a
// cleared screen with no text (Game1's pattern).
//
// LAYOUT (1024×600, Margin 16 — the card's guidance): the header line at the
// top (wrapped only if a pathological campaign name overflows the width) →
// the content row: the Ruler portrait placeholder Panel in a left column and
// the narration text column to its right (full wrapped text) → the
// bottom-anchored hint strip ("Enter/Esc: continue"). The narration renders
// ALL wrapped lines — NO typewriter in M6 (the card's full-text choice; the
// M3 DialogScene typewriter is optional polish left for a later pass if
// wanted). The epilogue is a few sentences; if the narration is extremely
// long, lines clip defensively at the content bottom just above the hint
// strip — never with any other truncation.
//
// GUARD (dispatch reconciliation / T1.3 precedent): CastleCatalog.ById throws
// ArgumentException on an unknown/corrupt id — the display name lookup is
// guarded (the TownScene.ResolveCastleLabel pattern) and falls back to the raw
// castleVariantId, so a corrupt campaign.json cannot crash the overlay.

/// <summary>
/// M6 T2.5 — the chronicle overlay (spec §6.4 / A.7, §13.8; D9, D12): renders
/// the ready-made epilogue narration, the "{campaignName} — Day {day} · the
/// chronicle ends" header and the Ruler portrait placeholder (a dim bordered
/// <see cref="Panel"/> frame + "{displayName} — the Ruler" label — portrait
/// art is M7). Enter or Esc dismisses via <see cref="TownGame.ReturnToTitle"/>
/// (back to the title so a new campaign can start immediately, §5.1); the
/// scene NEVER exits the game — <see cref="ExitRequested"/> is always false,
/// so the host's exit guard (ExitRequested → Autosave) does not fire.
/// </summary>
/// <remarks>
/// <para>
/// The narration arrives ready-made from T2.6 (D9 — the EpilogueWriter never
/// throws: either the model's display_dialog text or the deterministic
/// fallback). No file IO and no model calls occur anywhere in this scene.
/// </para>
/// <para>
/// Documented choices: the narration is rendered in full with greedy
/// <see cref="SpriteFont.MeasureString(string)"/> word-wrap and NO typewriter
/// (the card's M6 full-text choice; the M3 DialogScene typewriter is optional
/// polish); the castle display name comes from a guarded
/// <see cref="CastleCatalog.ById"/> lookup — an unknown/corrupt id degrades to
/// the raw id instead of throwing (the TownScene.ResolveCastleLabel
/// precedent); the narration clips only at the content bottom as a defensive
/// fallback for a pathologically long epilogue.
/// </para>
/// </remarks>
public sealed class ChronicleScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — Margin = Game1's text margin convention (the card).
    private const int Margin = 16;
    private const int HeaderGap = 12;    // gap: the header block → the content row
    private const int HintGap = 8;       // gap: the content bottom → the hint strip
    private const int PortraitWidth = 240; // the Ruler portrait placeholder frame (left column)
    private const int ColumnGap = 16;    // gap: the portrait frame → the narration column

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's layout sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the card's exact strings: the header format (em dash + middle
    // dot), the Ruler label format, and the hint. "·" and "—" are inside the
    // Dialogue font's regions (the TitleScene/DialogScene precedent).

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly TownGame _host;
    private readonly string _narration;
    private readonly string _headerText;
    private readonly string _rulerLabel;

    // The font band height (one LineSpacing+2 row; the degraded fallback when
    // the host font failed) + the header's wrapped lines (normally exactly
    // one — wrapping only defends against a pathological campaign name).
    private readonly int _band;
    private readonly IReadOnlyList<string> _headerLines;

    // The content-row rectangles: the portrait placeholder frame (left) and
    // the narration column (right).
    private readonly Rectangle _narrationBounds;

    // The T3.2 widgets: the portrait placeholder frame (its label is drawn by
    // the scene inside the bounds — the Panel widget only frames) + the hint.
    private readonly Panel _portrait;
    private readonly HintStrip _hint;

    // Dismissal state: one-shot guard so ReturnToTitle runs exactly once, and
    // the scene-level edge bookkeeping for Enter/Esc (seeded in the ctor —
    // the TitleScene.Rebuild resync rule so a held key cannot phantom-dismiss).
    private bool _dismissed;
    private KeyboardState _previousKeyboard;

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;

    /// <summary>
    /// Always false — Enter/Esc dismissal is NOT game exit (D12; the scene
    /// pops itself back to the title via <see cref="TownGame.ReturnToTitle"/>,
    /// so the host's ExitRequested → Autosave guard never fires).
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — <see cref="TownGame.ReturnToTitle"/> (the dismiss
    /// transition) and the internal Batch/Font render accessors.
    /// </param>
    /// <param name="narration">
    /// The ready-made epilogue narration (D9 — the EpilogueWriter's
    /// display_dialog text or its deterministic fallback); rendered in full
    /// with greedy word-wrap and no typewriter.
    /// </param>
    /// <param name="campaignName">The campaign name for the header line.</param>
    /// <param name="day">The campaign day for the header line.</param>
    /// <param name="castleVariantId">
    /// The campaign's castle variant id; the Ruler label's display name is
    /// looked up via <see cref="CastleCatalog.ById"/> GUARDED — an unknown or
    /// corrupt id falls back to the raw id (never throws).
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="host"/>, <paramref name="narration"/>,
    /// <paramref name="campaignName"/> or <paramref name="castleVariantId"/>
    /// is null.
    /// </exception>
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

        // The ctor resync (TitleScene.Rebuild precedent): a key held at entry
        // reads as already down on the first fed frame — no phantom dismiss.
        _previousKeyboard = Keyboard.GetState();

        // The band sizing (the TownScene/QuestJournalScene precedent): one
        // LineSpacing+2 row; the font measures the line, the degraded
        // fallback only when the host font failed to load.
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        int innerWidth = VirtualScreen.Width - 2 * Margin;

        // Header lines — normally exactly one; wrapped defensively if a
        // pathological campaign name overflows the window width.
        if (font is not null)
        {
            _headerLines = WrapText(font, _headerText, innerWidth);
        }
        else
        {
            _headerLines = new[] { _headerText };
        }

        int headerLineCount = Math.Max(1, _headerLines.Count);
        int contentTop = Margin + headerLineCount * _band + HeaderGap;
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

    /// <summary>
    /// Creates the single 1×1 white texture every widget fill/border tints
    /// from (the TitleScene pattern — no per-frame texture creation). The
    /// host provides the shared SpriteBatch + Dialogue font.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });
    }

    /// <summary>
    /// One frame of scene logic — no file IO, no model calls. Enter OR Esc
    /// (scene-level JustPressed edges — a held key fires once) dismisses the
    /// overlay by calling <see cref="TownGame.ReturnToTitle"/> exactly once
    /// (guarded by <c>_dismissed</c>); <see cref="ExitRequested"/> stays
    /// false so the host's exit guard never fires (D12).
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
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

    /// <summary>
    /// One frame of scene rendering — clear + the header + the narration
    /// column + the Ruler portrait placeholder frame/label + the hint strip,
    /// ONE Begin/End per frame (the POC-2 pattern). Mirrors Game1's font
    /// degradation: no font → cleared screen, no text. No file IO.
    /// </summary>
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

        // Header block — "{campaignName} — Day {day} · the chronicle ends".
        float y = Margin;
        foreach (string line in _headerLines)
        {
            batch.DrawString(font, line, new Vector2(Margin, y), UiKit.PrimaryTextColor);
            y += lineHeight;
        }

        // Narration — full wrapped text, NO typewriter in M6. Defensive clip
        // only at the content bottom (above the hint strip) for a
        // pathologically long epilogue.
        float narrY = _narrationBounds.Y;
        float narrMaxWidth = _narrationBounds.Width;
        float bottom = _narrationBounds.Bottom;
        foreach (string segment in WrapText(font, _narration, narrMaxWidth))
        {
            if (narrY + font.LineSpacing > bottom)
            {
                break; // defensive clip — the epilogue is bounded in practice
            }

            batch.DrawString(font, segment, new Vector2(_narrationBounds.X, narrY), UiKit.RowTextColor);
            narrY += lineHeight;
        }

        // The Ruler portrait PLACEHOLDER (M7 owns the art): the dim bordered
        // Panel frame + the centered "{displayName} — the Ruler" label.
        _portrait.Draw(ctx);
        DrawPortraitLabel(ctx, lineHeight);

        _hint.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// The Ruler label inside the portrait placeholder frame, word-wrapped to
    /// the frame's inner width and centered vertically; clips defensively at
    /// the frame's inner bottom (the label is normally one short line).
    /// </summary>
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

    /// <summary>
    /// The greedy word-wrap (the DialogScene/QuestJournalScene WrapText rule,
    /// copied — that helper is private): whitespace-class split (defense
    /// against model-output newlines/tabs), empty words drop (consecutive
    /// spaces collapse), a too-long single word sits on its own line
    /// (overflow — pathological only; the epilogue is prose).
    /// </summary>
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
