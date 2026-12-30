using System.Text;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Game.Localization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Ui;

// M2 T3.2 — the shared UI primitives every M2 screen reuses (the card's
// list: MenuList / Panel / HeaderBar / PartyBar / TextInput / ToastStack /
// HintStrip). POC-2's color language (Scenes/DungeonWalkScene.cs):
// GhostWhite primary text, Gray hints + dim detail, LightGray normal rows,
// the Gold selection highlight, dark warm-gray bands (the (36,30,26)
// ceiling / (52,42,36) floor precedents). Scaffold-grade: no animations,
// no theme system, no asset loading — the M7 art pass replaces the
// placeholder look.
//
// RENDER CONTRACT: widgets NEVER own a batch/font/texture and never
// Begin/End — the scene owns the host's shared SpriteBatch + Dialogue font
// (TownGame's internal Batch/Font accessors) and ONE 1×1 white texture for
// widget fills/borders (DungeonWalkScene's _whiteTexture pattern, created
// in the scene's LoadContent), and passes them in through <see
// cref="UiRenderContext"/>. The scene does ONE Begin/End per frame around
// its whole draw (the POC-2 pattern); a null host font degrades the scene
// to a cleared screen BEFORE any context is built (the TownGame pattern).
//
// INPUT CONTRACT: the input-capable widgets (<see cref="MenuList"/> /
// <see cref="TextInput"/>) do their OWN edge detection with a per-instance
// _previousKeyboard (the DungeonWalkScene JustPressed pattern — a held key
// fires once per press), raising events the scene consumes
// (SelectionChanged/Activated, Confirmed/Cancelled). Escape/exit semantics
// stay the SCENE's (ITownScene.ExitRequested — the card: "scenes own input
// edge-detection"; a widget only raises Cancelled and lets the scene
// decide what cancel means — pop, back or exit).
//
// Every widget takes explicit bounds + content (constructor or property —
// no implicit global state; the only file-level shared state is the
// read-only tunable/helper block <see cref="UiKit"/>).

/// <summary>
/// The file's shared tunables + helpers (M2 T3.2) — ONE constants block per
/// file (the card's rule): every placeholder the widgets use lives here.
/// Internal — not part of the public scene-facing surface.
/// </summary>
internal static class UiKit
{
    // ═══ Tunable placeholder constants ═══════════════════════════════════

    // MenuList viewport: the row cap (the card's "renders at most N rows").
    internal const int DefaultVisibleRows = 10;

    // ToastStack capacity — POC-2's tile-event toasts keep the LAST 3
    // (DungeonWalkScene's MaxToasts); the card: "N tunable, default 3".
    internal const int DefaultMaxToasts = 3;

    // TextInput cap — the card's 80-char limit (campaign name/seed/rename).
    internal const int MaxTextInputChars = 80;

    // Text inset inside bands/panels (POC-2's 8 px toast inset) + the
    // Panel/TextInput border width.
    internal const int Padding = 8;
    internal const int BorderThickness = 2;

    // M7 T5.2 — the minimum gap a MenuList row keeps between its (left)
    // label and its (right-aligned) detail when both are present, so the
    // label's ellipsis never butts against the detail.
    internal const int LabelDetailGap = 12;

    // ═══ POC-2 color language (Scenes/DungeonWalkScene.cs) ═══════════════

    internal static readonly Color PrimaryTextColor = Color.GhostWhite;
    internal static readonly Color RowTextColor = Color.LightGray;
    internal static readonly Color DetailTextColor = Color.Gray; // dim detail + hint strip
    internal static readonly Color DimTextColor = Color.SlateGray; // dim/disabled rows
    internal static readonly Color SelectionTextColor = Color.Gold;

    // The dark warm-gray band precedents: the (36,30,26) ceiling band fills
    // panels + the header band; the (52,42,36) floor band backs the party
    // bar + the menu selection band.
    internal static readonly Color CeilingBandColor = new(36, 30, 26);
    internal static readonly Color FloorBandColor = new(52, 42, 36);

    // Warm-gray borders: the normal one (panels + the focused text input)
    // and the dimmed one (an unfocused text input — focus feedback).
    internal static readonly Color BorderColor = new(92, 76, 64);
    internal static readonly Color DimBorderColor = new(64, 52, 42);

    /// <summary>
    /// The DungeonWalkScene edge-detection rule: the key is down NOW and
    /// was up in the previous frame (a held key fires once per press).
    /// </summary>
    internal static bool JustPressed(KeyboardState keyboard, KeyboardState previous, Keys key) =>
        keyboard.IsKeyDown(key) && previous.IsKeyUp(key);

    /// <summary>
    /// The shared fill + border box (Panel / TextInput): the fill over the
    /// whole bounds, then the four border edges (each <see
    /// cref="BorderThickness"/> px) drawn over the fill's edges.
    /// </summary>
    internal static void DrawBox(SpriteBatch batch, Texture2D pixel, Rectangle bounds, Color fill, Color border)
    {
        batch.Draw(pixel, bounds, fill);
        int t = BorderThickness;
        batch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, bounds.Width, t), border);
        batch.Draw(pixel, new Rectangle(bounds.X, bounds.Bottom - t, bounds.Width, t), border);
        batch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, t, bounds.Height), border);
        batch.Draw(pixel, new Rectangle(bounds.Right - t, bounds.Y, t, bounds.Height), border);
    }

    /// <summary>
    /// M7 T5.2 — the single-line ellipsis: returns <paramref name="text"/>
    /// UNCHANGED when it fits <paramref name="maxWidth"/> (the common case —
    /// one <see cref="SpriteFont.MeasureString"/> call, so the per-frame row
    /// / hint draw pays the search only for text that actually clips);
    /// otherwise the longest prefix that still fits WITH a trailing "…"
    /// (U+2026 — inside the Dialogue font's character regions) measuring
    /// ≤ maxWidth. The prefix search is a binary over the font's own
    /// measurement (exact for any face, not just the monospace Dialogue),
    /// so it never over- or under-shoots by a glyph.
    /// </summary>
    /// <param name="font">The font the text measures in.</param>
    /// <param name="text">The text to fit (never null).</param>
    /// <param name="maxWidth">The pixel budget the result (prefix + "…") must stay within.</param>
    /// <returns>The text unchanged, or the longest fitting prefix + "…".</returns>
    internal static string Ellipsize(SpriteFont font, string text, float maxWidth)
    {
        if (font.MeasureString(text).X <= maxWidth)
        {
            return text;
        }

        const string suffix = "…"; // U+2026 HORIZONTAL ELLIPSIS
        if (maxWidth <= font.MeasureString(suffix).X)
        {
            return suffix; // even the ellipsis overflows — the best-effort signal
        }

        int lo = 0, hi = text.Length; // the longest prefix whose prefix + suffix fits
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (font.MeasureString(text.Substring(0, mid) + suffix).X <= maxWidth)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return text.Substring(0, lo) + suffix; // lo == 0 → just the suffix (it fits)
    }
}

/// <summary>
/// The explicit render context every widget draws with (M2 T3.2): the
/// scene owns the resources — the host's shared SpriteBatch + Dialogue font
/// (TownGame's internal Batch/Font accessors) and ONE 1×1 white texture
/// for widget fills/borders (the DungeonWalkScene _whiteTexture pattern,
/// created in the scene's LoadContent) — and passes them in. Widgets never
/// own a batch/font/texture and never Begin/End the batch (the scene does
/// one Begin/End per frame around its whole draw — the POC-2 pattern).
/// </summary>
/// <remarks>
/// The host's font is NULLABLE (a load failure degrades to '?' glyphs or no
/// text — TownGame's pattern): the scene checks it and returns (cleared
/// screen, no text) BEFORE building the context — the context requires a
/// non-null font.
/// </remarks>
public sealed class UiRenderContext
{
    /// <param name="batch">
    /// The shared SpriteBatch — already Begun by the scene for this frame
    /// (widgets never Begin/End).
    /// </param>
    /// <param name="font">
    /// The shared Dialogue font ('?' DefaultCharacter fallback) — non-null
    /// (the scene guards the host's nullable font first).
    /// </param>
    /// <param name="pixel">
    /// The shared 1×1 white texture every widget fill/border is tinted
    /// from (the DungeonWalkScene pattern — no per-frame texture creation).
    /// </param>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    public UiRenderContext(SpriteBatch batch, SpriteFont font, Texture2D pixel)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(pixel);

        Batch = batch;
        Font = font;
        Pixel = pixel;
    }

    /// <summary>
    /// The shared SpriteBatch — already Begun by the scene for this frame.
    /// </summary>
    public SpriteBatch Batch { get; }

    /// <summary>
    /// The shared Dialogue font ('?' DefaultCharacter fallback).
    /// </summary>
    public SpriteFont Font { get; }

    /// <summary>
    /// The shared 1×1 white texture every widget fill/border tints from.
    /// </summary>
    public Texture2D Pixel { get; }
}

/// <summary>
/// One <see cref="MenuList"/> row (M2 T3.2): the display label, the
/// optional dim detail (right-aligned — Gray on normal rows; the card's
/// "label + optional dim detail") and the dim/disabled flag. A dim row
/// renders SlateGray AND navigation skips it: Up/Down wrap past it, Enter
/// never activates it and the initial selection skips it too — later
/// screens (locked shop/guild entries, §7/§10) mark unavailable rows with
/// it.
/// </summary>
/// <param name="Label">The row's display label (never null).</param>
/// <param name="Detail">
/// The optional right-aligned detail — null/empty draws no detail text.
/// </param>
/// <param name="Dim">
/// The dim/disabled flag — SlateGray rendering + navigation skip (see
/// above).
/// </param>
public sealed record MenuRow(string Label, string? Detail = null, bool Dim = false);

/// <summary>
/// The scrollable menu list (M2 T3.2 — §16's town/status menus, the §7
/// "scrolls" hint): rows of <see cref="MenuRow"/> (label + optional dim
/// detail + dim/disabled flag), Up/Down navigation that WRAPS at the ends
/// (the card's wrap rule — unlike DungeonWalkScene's clamped list) and
/// skips dim rows, Enter activation, and a scroll viewport: at most
/// <see cref="VisibleRows"/> rows render (the card's tunable N, also
/// clipped to the bounds height), tracking the selection offset so the
/// selection stays visible when it moves past a viewport edge. The
/// selection highlight is the POC-2 Gold — a floor-band highlight band
/// behind the selected row + Gold text (the card leaves the marker/band
/// choice open; the '>' marker is dropped — the band carries the signal).
/// Left/Right (the prototype's LB/RB) are NOT handled here: section
/// switching (the town menu's LB/RB sections) is the scene's business —
/// the viewport follows the selection automatically.
/// </summary>
/// <remarks>
/// Input: <see cref="Update"/> does its OWN edge detection with a
/// per-instance _previousKeyboard (the DungeonWalkScene pattern — a held
/// key fires once per press) and raises <see cref="SelectionChanged"/> /
/// <see cref="Activated"/> for the scene to consume. Escape semantics stay
/// the scene's (the list has no cancel handling).
/// </remarks>
public sealed class MenuList
{
    private IReadOnlyList<MenuRow> _rows;
    private int _selectedIndex = -1;
    private int _scrollOffset;
    private KeyboardState _previousKeyboard = new();

    /// <param name="bounds">
    /// The list's screen rectangle — rows render top-down inside it (the
    /// scene owns the layout; the virtual canvas is 1024×576 UI units).
    /// </param>
    /// <param name="rows">
    /// The row list (index order — the §7 menu order). The initial
    /// selection is the first NON-dim row (-1 when every row is dim or the
    /// list is empty).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> is null.</exception>
    public MenuList(Rectangle bounds, IReadOnlyList<MenuRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        Bounds = bounds;
        _rows = rows;
        _selectedIndex = FirstSelectable(rows);
    }

    /// <summary>
    /// The list's screen rectangle (the scene owns the layout — settable
    /// for late adjustments).
    /// </summary>
    public Rectangle Bounds { get; set; }

    /// <summary>
    /// The row list — settable for scene-driven row swaps (the town menu's
    /// sections): the setter REVALIDATES the selection silently (an
    /// out-of-range or dim selection falls back to the first selectable
    /// row, -1 when there is none; the scene keeps driving <see
    /// cref="Select"/> for the selection it wants).
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public IReadOnlyList<MenuRow> Rows
    {
        get => _rows;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _rows = value;
            if (_selectedIndex < 0 || _selectedIndex >= value.Count || value[_selectedIndex].Dim)
            {
                _selectedIndex = FirstSelectable(value); // silent revalidation
            }
        }
    }

    /// <summary>
    /// The viewport row cap (the card's tunable N — default <see
    /// cref="UiKit.DefaultVisibleRows"/>); values ≤ 0 clamp to 1 at draw
    /// time, and the bounds height clips further (never more rows than fit
    /// render).
    /// </summary>
    public int VisibleRows { get; set; } = UiKit.DefaultVisibleRows;

    /// <summary>
    /// The selected row index — always a legal (non-dim) row or -1 (empty
    /// list / every row dim). Set through <see cref="Select"/> or the
    /// navigation keys; never by hand.
    /// </summary>
    public int SelectedIndex => _selectedIndex;

    /// <summary>
    /// The selected row — null when nothing is selectable (-1).
    /// </summary>
    public MenuRow? SelectedRow =>
        _selectedIndex >= 0 && _selectedIndex < _rows.Count ? _rows[_selectedIndex] : null;

    /// <summary>
    /// M7 T5.1 — whether this list RENDERS its selection band (D10's
    /// double-highlight fix): the band + the gold selection colors apply
    /// ONLY when focused; an unfocused list renders every row unselected
    /// (its <see cref="SelectedIndex"/> is PRESERVED — the band returns
    /// when the list is focused again, and the selection state the scene's
    /// handlers read never changes). Default true — single-list screens
    /// are unaffected (the band renders exactly as before); a multi-list
    /// scene (the GuildScene's two columns) sets focus on navigation so
    /// exactly ONE band is visible at all times (the m2-phase-6 playtest's
    /// "both columns can show a selection band" note — closed here).
    /// </summary>
    public bool Focused { get; set; } = true;

    /// <summary>
    /// Raised after the selection moves (navigation keys or <see
    /// cref="Select"/>) — carries the NEW index. The scene consumes it
    /// (the card: "a raise-selection event the scene consumes").
    /// </summary>
    public event Action<int>? SelectionChanged;

    /// <summary>
    /// Raised on Enter over a legal selection — carries the selected
    /// index. A dim row never activates (no event). The scene consumes it
    /// (push a scene, run an action).
    /// </summary>
    public event Action<int>? Activated;

    /// <summary>
    /// One frame of list input, edge-detected per instance (a held key
    /// fires once per press — the DungeonWalkScene JustPressed pattern):
    /// Up moves the selection up (wrapping at the top), Down moves it down
    /// (wrapping at the bottom), both skipping dim rows; Enter activates
    /// the selection. Escape/exit semantics are NOT handled here — the
    /// scene owns them (ITownScene.ExitRequested).
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        KeyboardState previous = _previousKeyboard;

        if (UiKit.JustPressed(keyboard, previous, Keys.Up))
        {
            MoveSelection(-1);
        }
        else if (UiKit.JustPressed(keyboard, previous, Keys.Down))
        {
            MoveSelection(1);
        }

        // Enter — activate the selection (the selection is always legal
        // after MoveSelection/Select, so the dim guard is defensive only).
        if (UiKit.JustPressed(keyboard, previous, Keys.Enter)
            && _selectedIndex >= 0 && !_rows[_selectedIndex].Dim)
        {
            Activated?.Invoke(_selectedIndex);
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// Programmatically selects <paramref name="index"/> (the scene driving
    /// the selection — e.g. restoring the last selection): a no-op for an
    /// out-of-range or dim row or when the index already is the selection.
    /// Raises <see cref="SelectionChanged"/> when the selection actually
    /// moves.
    /// </summary>
    /// <param name="index">The row index to select.</param>
    public void Select(int index)
    {
        if (index < 0 || index >= _rows.Count || _rows[index].Dim)
        {
            return; // illegal/dim row — no-op
        }

        if (index == _selectedIndex)
        {
            return;
        }

        _selectedIndex = index;
        SelectionChanged?.Invoke(index);
    }

    /// <summary>
    /// Renders the viewport: at most <see cref="VisibleRows"/> rows (also
    /// clipped to the bounds height), the selection offset tracked so the
    /// selected row stays visible (the §7 "scrolls" behavior), the
    /// floor-band highlight + Gold text on the selected row, LightGray
    /// labels + Gray details on normal rows and SlateGray on dim rows.
    /// Assumes the batch is Begun (the scene's one Begin/End per frame).
    /// </summary>
    /// <param name="ctx">The render context (the scene's batch/font/pixel).</param>
    public void Draw(UiRenderContext ctx)
    {
        int count = _rows.Count;
        if (count == 0)
        {
            return;
        }

        SpriteFont font = ctx.Font;
        float lineHeight = font.LineSpacing + 2; // Game1's text line spacing
        int bandHeight = (int)Math.Ceiling(lineHeight);

        // Viewport: at most VisibleRows rows, clipped to the bounds height.
        int visible = Math.Min(Math.Max(1, VisibleRows), count);
        visible = Math.Min(visible, Math.Max(1, Bounds.Height / bandHeight));

        // Track the selection offset: clamp the viewport into the list,
        // then follow the selection (the card: "tracks the selection
        // offset" — the selection stays visible as it moves).
        int offset = _scrollOffset;
        if (offset > count - visible)
        {
            offset = Math.Max(0, count - visible);
        }

        if (_selectedIndex >= 0)
        {
            if (_selectedIndex < offset)
            {
                offset = _selectedIndex;
            }
            else if (_selectedIndex >= offset + visible)
            {
                offset = _selectedIndex - visible + 1;
            }
        }

        _scrollOffset = offset;

        for (int i = offset; i < offset + visible; i++)
        {
            MenuRow row = _rows[i];
            bool selected = Focused && i == _selectedIndex; // M7 T5.1 — the band is a FOCUSED-list render (the Focused doc)
            float y = Bounds.Y + (i - offset) * lineHeight;

            if (selected)
            {
                // The highlight band (the card's choice left open — the
                // floor-band precedent carries the selection; no '>' marker).
                ctx.Batch.Draw(
                    ctx.Pixel,
                    new Rectangle(Bounds.X, (int)y, Bounds.Width, bandHeight),
                    UiKit.FloorBandColor);
            }

            Color labelColor = selected ? UiKit.SelectionTextColor : row.Dim ? UiKit.DimTextColor : UiKit.RowTextColor;
            Color detailColor = selected
                ? UiKit.SelectionTextColor
                : row.Dim ? UiKit.DimTextColor : UiKit.DetailTextColor;

            // M7 T5.2 — the row's text fits the viewport width (the m2
            // playtest's clipped blacksmith recipe rows — a long single-label
            // row — ran off the window's right edge). The detail (right-
            // aligned) is guarded against overflowing the left edge, and the
            // label (left-aligned) is ELLIPSIZED into the width the detail
            // leaves (a LabelDetailGap minimum). Rows that fit render
            // byte-identical — no regression on the short rows (the guild
            // member rows, the town locations).
            float innerWidth = Bounds.Width - 2 * UiKit.Padding;
            string? detail = row.Detail is string d && d.Length > 0 ? d : null;
            float detailWidth = 0f;
            if (detail is not null)
            {
                detailWidth = font.MeasureString(detail).X;
                if (detailWidth > innerWidth)
                {
                    detail = UiKit.Ellipsize(font, detail, innerWidth); // a too-wide detail degrades too
                    detailWidth = font.MeasureString(detail).X;
                }
            }

            float labelMaxWidth = detail is null
                ? innerWidth
                : Math.Max(0f, innerWidth - detailWidth - UiKit.LabelDetailGap);
            string label = UiKit.Ellipsize(font, row.Label, labelMaxWidth);

            ctx.Batch.DrawString(font, label, new Vector2(Bounds.X + UiKit.Padding, y), labelColor);

            if (detail is not null)
            {
                float detailX = Bounds.Right - UiKit.Padding - detailWidth;
                ctx.Batch.DrawString(font, detail, new Vector2(detailX, y), detailColor);
            }
        }
    }

    /// <summary>
    /// The first non-dim row index (-1 when every row is dim or the list is
    /// empty) — the initial/programmatic selection target.
    /// </summary>
    private static int FirstSelectable(IReadOnlyList<MenuRow> rows)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (!rows[i].Dim)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Moves the selection by <paramref name="direction"/> (-1 up / +1
    /// down), WRAPPING at the ends (the card's wrap rule) and skipping dim
    /// rows (the walk never lands on one); when every row is dim the
    /// selection stays put. Raises <see cref="SelectionChanged"/> on a
    /// move (via <see cref="Select"/>).
    /// </summary>
    private void MoveSelection(int direction)
    {
        int count = _rows.Count;
        if (count == 0)
        {
            return;
        }

        if (_selectedIndex < 0)
        {
            Select(FirstSelectable(_rows)); // nothing selectable yet — land on the first legal row
            return;
        }

        int index = _selectedIndex;
        for (int step = 0; step < count; step++)
        {
            index = (index + direction + count) % count; // wrap at the ends
            if (!_rows[index].Dim)
            {
                Select(index);
                return;
            }
        }
        // Every row is dim — the selection stays put.
    }
}

/// <summary>
/// The bordered rectangle + title line (M2 T3.2 — the status-screen panels
/// (§8.3 / §16) and the shop tabs): the dark warm-gray fill (the ceiling
/// band precedent), a warm-gray border and the GhostWhite title line
/// inside the top edge (an empty title draws no title line). The scene
/// draws its panel content (stat rows, tab rows) inside the bounds itself
/// — the widget only frames.
/// </summary>
public sealed class Panel
{
    /// <param name="bounds">The panel's screen rectangle (the scene owns the layout).</param>
    /// <param name="title">The title line (empty/null-safe — an empty title draws no line).</param>
    /// <exception cref="ArgumentNullException"><paramref name="title"/> is null.</exception>
    public Panel(Rectangle bounds, string title)
    {
        ArgumentNullException.ThrowIfNull(title);

        Bounds = bounds;
        Title = title;
    }

    /// <summary>
    /// The panel's screen rectangle (settable for late adjustments).
    /// </summary>
    public Rectangle Bounds { get; set; }

    /// <summary>
    /// The title line (GhostWhite, inside the top edge) — empty draws no
    /// title line.
    /// </summary>
    public string Title { get; set; }

    /// <summary>
    /// Renders the fill + border + title. Assumes the batch is Begun (the
    /// scene's one Begin/End per frame).
    /// </summary>
    /// <param name="ctx">The render context (the scene's batch/font/pixel).</param>
    public void Draw(UiRenderContext ctx)
    {
        UiKit.DrawBox(ctx.Batch, ctx.Pixel, Bounds, UiKit.CeilingBandColor, UiKit.BorderColor);

        if (Title.Length > 0)
        {
            ctx.Batch.DrawString(
                ctx.Font, Title, new Vector2(Bounds.X + UiKit.Padding, Bounds.Y + UiKit.Padding),
                UiKit.PrimaryTextColor);
        }
    }
}

/// <summary>
/// The town header bar (M2 T3.2 — §16's day/time + currency header, the
/// prototype's dual-currency bar): the dark warm-gray ceiling band across
/// the bounds, left "Day {d} – {time}" and right-aligned "Gold {g} · Amber
/// Shards {s}" (the card's exact strings; the en dash and the middle dot
/// are inside the Dialogue font's regions). The values are settable — the
/// scene refreshes them as the day/time advances and the currency changes.
/// </summary>
public sealed class HeaderBar
{
    /// <param name="bounds">The header band's screen rectangle (the scene owns the layout).</param>
    /// <param name="day">The campaign day (the ctor default mirrors CampaignMeta's fresh default).</param>
    /// <param name="time">
    /// The campaign time-of-day string (CampaignMeta.Time — the default
    /// mirrors its fresh "morning" default).
    /// </param>
    /// <param name="gold">The party's gold (InventoryFile.Gold).</param>
    /// <param name="amberShards">The party's amber shards (InventoryFile.AmberShards).</param>
    public HeaderBar(Rectangle bounds, int day = 1, string time = "morning", int gold = 0, int amberShards = 0)
    {
        Bounds = bounds;
        Day = day;
        Time = time;
        Gold = gold;
        AmberShards = amberShards;
    }

    /// <summary>
    /// The header band's screen rectangle (settable for late adjustments).
    /// </summary>
    public Rectangle Bounds { get; set; }

    /// <summary>
    /// The campaign day (left segment: "Day {d} – {time}").
    /// </summary>
    public int Day { get; set; }

    /// <summary>
    /// The campaign time-of-day string (CampaignMeta.Time — the left
    /// segment's {time}).
    /// </summary>
    public string Time { get; set; }

    /// <summary>
    /// The party's gold (right segment).
    /// </summary>
    public int Gold { get; set; }

    /// <summary>
    /// The party's amber shards (right segment).
    /// </summary>
    public int AmberShards { get; set; }

    /// <summary>
    /// Renders the band + both segments (GhostWhite; the right segment
    /// right-aligned against the band's right edge). Assumes the batch is
    /// Begun (the scene's one Begin/End per frame).
    /// </summary>
    /// <param name="ctx">The render context (the scene's batch/font/pixel).</param>
    public void Draw(UiRenderContext ctx)
    {
        ctx.Batch.Draw(ctx.Pixel, Bounds, UiKit.CeilingBandColor);

        float y = Bounds.Y + (Bounds.Height - ctx.Font.LineSpacing) / 2f; // vertically centered
        string left = Loc.Format("Shared_DayTime", Day, Time);
        string right = Loc.Format("Shared_GoldAmberShards", Gold, AmberShards);

        ctx.Batch.DrawString(ctx.Font, left, new Vector2(Bounds.X + UiKit.Padding, y), UiKit.PrimaryTextColor);
        ctx.Batch.DrawString(
            ctx.Font, right,
            new Vector2(Bounds.Right - UiKit.Padding - ctx.Font.MeasureString(right).X, y),
            UiKit.PrimaryTextColor);
    }
}

/// <summary>
/// The party bar (M2 T3.2 — §16's HP/TP bar): one row per ACTIVE member,
/// "name  HP x/y  TP x/y" (the card's exact shape — no level segment), on
/// the dark warm-gray floor band. The widget consumes the raw persisted
/// <see cref="Character"/> records (PartyFile.Active — Name/Hp/Tp) and
/// derives the max pools through <see cref="Progression.Derive"/>
/// (DerivedStats carries MaxHp/MaxTp — D6: they are computed, never
/// persisted); a member whose class/equipment id the catalog rejects
/// degrades to "—" for its max values (the em dash is inside the Dialogue
/// font's regions) instead of throwing from the draw loop. Rows clip at
/// the bounds' bottom edge — the scene sizes the band (one LineSpacing+2
/// row per member + 2×Padding).
/// </summary>
/// <remarks>
/// The member list is settable (the roster changes — guild promotions,
/// §10): the scene reassigns <see cref="Members"/> from the loaded
/// PartyFile.Active (or precomputed rows of its own — the card left that
/// open; the derive path is the documented default). Derivation happens in
/// Draw (a pure function of the record — no file IO, threading-contract
/// clean).
/// </remarks>
public sealed class PartyBar
{
    private IReadOnlyList<Character> _members;

    /// <param name="bounds">The bar's screen rectangle (the scene owns the layout).</param>
    /// <param name="active">
    /// The ACTIVE members (PartyFile.Active — the card: "per active
    /// member"); the guild reserves are NOT listed.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="active"/> is null.</exception>
    public PartyBar(Rectangle bounds, IReadOnlyList<Character> active)
    {
        ArgumentNullException.ThrowIfNull(active);

        Bounds = bounds;
        _members = active;
    }

    /// <summary>
    /// The bar's screen rectangle (settable for late adjustments).
    /// </summary>
    public Rectangle Bounds { get; set; }

    /// <summary>
    /// The active members — settable when the roster changes (the scene
    /// reassigns from PartyFile.Active).
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public IReadOnlyList<Character> Members
    {
        get => _members;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _members = value;
        }
    }

    /// <summary>
    /// Renders the band + one row per member (GhostWhite), clipping rows
    /// that would overflow the bounds' bottom edge. Assumes the batch is
    /// Begun (the scene's one Begin/End per frame).
    /// </summary>
    /// <param name="ctx">The render context (the scene's batch/font/pixel).</param>
    public void Draw(UiRenderContext ctx)
    {
        ctx.Batch.Draw(ctx.Pixel, Bounds, UiKit.FloorBandColor);

        SpriteFont font = ctx.Font;
        float lineHeight = font.LineSpacing + 2; // Game1's text line spacing
        float y = Bounds.Y + UiKit.Padding;

        foreach (Character member in _members)
        {
            if (y + font.LineSpacing > Bounds.Bottom)
            {
                break; // clip — the scene sizes the band to the roster
            }

            (int MaxHp, int MaxTp)? pools = TryDerivePools(member);
            string row = pools is not null
                ? Loc.Format("Shared_PartyBarRow", member.Name, member.Hp, pools.Value.MaxHp, member.Tp, pools.Value.MaxTp)
                : Loc.Format("Shared_PartyBarRowUnknown", member.Name, member.Hp, member.Tp); // unknown class/equipment id

            ctx.Batch.DrawString(font, row, new Vector2(Bounds.X + UiKit.Padding, y), UiKit.PrimaryTextColor);
            y += lineHeight;
        }
    }

    /// <summary>
    /// The member's max HP/TP pools via <see cref="Progression.Derive"/>
    /// (D6 — computed, never persisted), or null when the catalog rejects
    /// the member's class/equipment id (KeyNotFoundException — the row
    /// degrades to "—" instead of throwing from the draw loop).
    /// </summary>
    private static (int MaxHp, int MaxTp)? TryDerivePools(Character member)
    {
        try
        {
            DerivedStats derived = Progression.Derive(member);
            return (derived.MaxHp, derived.MaxTp);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }
}

/// <summary>
/// The simple keyboard line editor (M2 T3.2 — campaign name/seed at
/// title creation (§16/§7.1) and the rename flow): printable characters
/// from a US-layout Keys→char table (letters, digits, space, common
/// punctuation; shift for the upper/right-hand glyph — unmapped keys are
/// ignored), Backspace removes one character, Enter confirms (raising
/// <see cref="Confirmed"/> + storing <see cref="ConfirmedValue"/>), Esc
/// cancels (raising <see cref="Cancelled"/> — the text is KEPT; the scene
/// decides what cancel means) and the text caps at <see
/// cref="UiKit.MaxTextInputChars"/> characters (the card's 80-char cap —
/// overflow characters are dropped, and an over-cap initial text is
/// truncated at construction). M7 T5.3 — a NON-EMPTY initial buffer opens
/// with ALL its text selected: the first printable character REPLACES the
/// selection (replace-by-default — the m2 rename concatenation fix), a
/// Backspace on the selection deletes the whole buffer, and Ctrl+
/// Backspace is the explicit clear-all gesture (intentional blanking).
/// While selected the buffer renders in the MenuList selection language
/// (FloorBand highlight + Gold text); the "_" caret returns once editing
/// starts. An EMPTY initial buffer (the title's name field)
/// selects nothing — the M2 behavior is unchanged.
/// </summary>
/// <remarks>
/// Conventions: the caret is FIXED AT THE END (the card enumerates chars/
/// Backspace/Enter/Esc only — no cursor-movement keys); there is no
/// auto-repeat (the POC-2 edge convention — a held key inserts ONE
/// character per press); several mapped keys down in the same frame each
/// append one character (table order — practically never happens). Focus:
/// a multi-field screen (name + seed) sets <see cref="Focused"/> — an
/// unfocused widget ignores ALL input (its border dims as the feedback);
/// the scene toggles focus itself (e.g. edge-detected Tab) and may hand
/// every field the frame's keyboard (the per-instance edge bookkeeping
/// stays fresh across focus changes, so a re-focus sees no phantom edge).
/// Input is edge-detected per instance (the DungeonWalkScene pattern — a
/// held key fires once per press).
/// </remarks>
public sealed class TextInput
{
    private string _text;
    private KeyboardState _previousKeyboard = new();
    private bool _seeded; // first fed frame seeds the bookkeeping (see Update)
    private bool _allSelected; // M7 T5.3 — the whole buffer is selected (a pre-fill opens selected; the first printable key REPLACES it)

    /// <param name="bounds">The field's screen rectangle (the scene owns the layout).</param>
    /// <param name="initial">
    /// The initial buffer (the rename flow prefills the current name);
    /// truncated to the 80-char cap when longer.
    /// </param>
    public TextInput(Rectangle bounds, string initial = "")
    {
        ArgumentNullException.ThrowIfNull(initial);

        Bounds = bounds;
        _text = initial.Length > UiKit.MaxTextInputChars ? initial[..UiKit.MaxTextInputChars] : initial;
        // M7 T5.3 — a NON-EMPTY pre-fill (the rename flow's current name) opens
        // with all its text selected (replace-by-default); an empty pre-fill
        // (the title's name field; the seed field pre-fills a roll) selects
        // nothing when empty and behaves as before.
        _allSelected = _text.Length > 0;
    }

    /// <summary>
    /// The field's screen rectangle (settable for late adjustments).
    /// </summary>
    public Rectangle Bounds { get; set; }

    /// <summary>
    /// Whether this field takes keyboard input (default true — the
    /// single-field case). An unfocused field ignores ALL input (including
    /// Esc/Enter) and renders a dimmed border; the scene toggles focus
    /// (e.g. edge-detected Tab cycling the fields).
    /// </summary>
    public bool Focused { get; set; } = true;

    /// <summary>
    /// The current buffer (≤ 80 chars — the widget never exceeds the cap).
    /// </summary>
    public string Text => _text;

    /// <summary>
    /// The value confirmed with Enter (null until the first confirm) —
    /// the <see cref="Confirmed"/> event carries the same string.
    /// </summary>
    public string? ConfirmedValue { get; private set; }

    /// <summary>
    /// Raised on Enter confirm — carries the confirmed text. The scene
    /// validates (e.g. rejects an empty name) and acts; the widget neither
    /// clears nor validates.
    /// </summary>
    public event Action<string>? Confirmed;

    /// <summary>
    /// Raised on Esc cancel — the text is KEPT (the scene decides what
    /// cancel means: pop the dialog, back out, or exit).
    /// </summary>
    public event Action? Cancelled;

    /// <summary>
    /// One frame of field input, edge-detected per instance (a held key
    /// fires once per press — no auto-repeat): Esc raises <see
    /// cref="Cancelled"/>; Enter confirms (stores <see cref="ConfirmedValue"/>
    /// + raises <see cref="Confirmed"/>) — on the opened selection Enter
    /// confirms the pre-fill as-is (the identity-rename semantics; the
    /// scene's blank guard still rejects an emptied buffer); Backspace
    /// removes one character, EXCEPT on the opened selection (deletes the
    /// whole buffer) or with Ctrl held (clears the whole buffer regardless
    /// of selection — the M7 T5.3 clear-all gesture); otherwise the mapped
    /// printable keys append their character (shift picks the upper/
    /// right-hand glyph) — on the opened selection the FIRST char replaces
    /// the pre-fill — while below the 80-char cap. An UNFOCUSED field
    /// ignores every key (the edge bookkeeping stays fresh, so a re-focus
    /// sees no phantom edge).
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        // First fed frame: seed the edge bookkeeping with the LIVE state and
        // skip — a field born mid-flow (e.g. the name field opened by an
        // Enter still held) starts with empty bookkeeping, and that same held
        // key would otherwise read as a fresh confirm edge (the spurious
        // "the chronicle needs a name" toast on entry to the name step).
        if (!_seeded)
        {
            _seeded = true;
            _previousKeyboard = keyboard;
            return;
        }

        if (!Focused)
        {
            _previousKeyboard = keyboard; // keep the bookkeeping fresh across focus changes
            return;
        }

        KeyboardState previous = _previousKeyboard;
        bool shift = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
        bool ctrl = keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl); // M7 T5.3 — the clear-all gesture modifier

        if (UiKit.JustPressed(keyboard, previous, Keys.Escape))
        {
            Cancelled?.Invoke(); // the text is kept — the scene decides what cancel does
        }
        else if (UiKit.JustPressed(keyboard, previous, Keys.Enter))
        {
            ConfirmedValue = _text;
            Confirmed?.Invoke(_text);
        }
        else if (UiKit.JustPressed(keyboard, previous, Keys.Back))
        {
            // M7 T5.3 — Ctrl+Backspace is the explicit clear-all gesture (the
            // card's first suggestion — intentional blanking regardless of the
            // selection); a plain Backspace on the opened selection deletes the
            // WHOLE buffer (the editor convention — deleting a selection); else
            // it removes the last character as before.
            if (ctrl)
            {
                _text = string.Empty;
                _allSelected = false;
            }
            else if (_allSelected)
            {
                _text = string.Empty;
                _allSelected = false;
            }
            else if (_text.Length > 0)
            {
                _text = _text[..^1];
            }
        }
        else
        {
            // Printable keys — the US-layout table; unmapped keys are
            // ignored, the cap drops overflow characters.
            foreach (KeyValuePair<Keys, (char Unshifted, char Shifted)> entry in KeyChars)
            {
                if (!UiKit.JustPressed(keyboard, previous, entry.Key))
                {
                    continue;
                }

                // M7 T5.3 — the first printable key on the opened selection
                // REPLACES the pre-fill (the m2 rename bug: typing appended to
                // the pre-filled name — "Renamed to Pip EmberlynPip the
                // Bright"). The selection clears BEFORE the append so the cap
                // check sees the post-clear buffer — an at-cap pre-fill still
                // replaces (the old check would drop the char and keep the
                // pre-fill).
                if (_allSelected)
                {
                    _text = string.Empty;
                    _allSelected = false;
                }

                if (_text.Length < UiKit.MaxTextInputChars)
                {
                    _text += shift ? entry.Value.Shifted : entry.Value.Unshifted;
                }
            }
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// Renders the field: the warm-gray box (the focused border, dimmed
    /// when unfocused) + the buffer. While the selection is open (M7
    /// T5.3) the buffer renders in the MenuList selection language — a
    /// FloorBand highlight hugging the text + Gold text, no caret; else
    /// the buffer with the static "_" caret suffix (no blink — no
    /// timers/animation in M2). Assumes the batch is Begun (the scene's
    /// one Begin/End per frame).
    /// </summary>
    /// <param name="ctx">The render context (the scene's batch/font/pixel).</param>
    public void Draw(UiRenderContext ctx)
    {
        Color border = Focused ? UiKit.BorderColor : UiKit.DimBorderColor;
        UiKit.DrawBox(ctx.Batch, ctx.Pixel, Bounds, UiKit.CeilingBandColor, border);

        float y = Bounds.Y + (Bounds.Height - ctx.Font.LineSpacing) / 2f; // vertically centered
        float textX = Bounds.X + UiKit.Padding;

        // M7 T5.3 — the opened selection renders in the MenuList selection
        // language: a FloorBand highlight hugging the text + Gold text (the
        // selection IS the state — no caret while selected). Once editing
        // starts (the selection cleared by a printable key, Backspace, or
        // Ctrl+Backspace) the usual "_" caret returns.
        if (_allSelected && _text.Length > 0)
        {
            float textWidth = ctx.Font.MeasureString(_text).X;
            ctx.Batch.Draw(
                ctx.Pixel,
                new Rectangle(
                    (int)textX - 2, (int)y - 2,
                    (int)Math.Ceiling(textWidth) + 4, ctx.Font.LineSpacing + 4),
                UiKit.FloorBandColor);

            ctx.Batch.DrawString(ctx.Font, _text, new Vector2(textX, y), UiKit.SelectionTextColor);
        }
        else
        {
            ctx.Batch.DrawString(
                ctx.Font, _text + "_", new Vector2(textX, y), UiKit.PrimaryTextColor);
        }
    }

    // The US-layout Keys→char table (M2 T3.2 card: "a simple static table
    // in Widgets.cs; unmapped keys ignored"). MonoGame's Keys values are
    // the Win32 virtual-key codes; the punctuation keys carry the Oem*
    // names (OemPlus is the '=' key, Add/Subtract are the NUMPAD keys —
    // not mapped here). Shift picks the upper/right-hand glyph; Space maps
    // to itself in both states.
    private static readonly Dictionary<Keys, (char Unshifted, char Shifted)> KeyChars = new()
    {
        [Keys.Space] = (' ', ' '),
        [Keys.D0] = ('0', ')'), [Keys.D1] = ('1', '!'), [Keys.D2] = ('2', '@'), [Keys.D3] = ('3', '#'),
        [Keys.D4] = ('4', '$'), [Keys.D5] = ('5', '%'), [Keys.D6] = ('6', '^'), [Keys.D7] = ('7', '&'),
        [Keys.D8] = ('8', '*'), [Keys.D9] = ('9', '('),
        [Keys.A] = ('a', 'A'), [Keys.B] = ('b', 'B'), [Keys.C] = ('c', 'C'), [Keys.D] = ('d', 'D'),
        [Keys.E] = ('e', 'E'), [Keys.F] = ('f', 'F'), [Keys.G] = ('g', 'G'), [Keys.H] = ('h', 'H'),
        [Keys.I] = ('i', 'I'), [Keys.J] = ('j', 'J'), [Keys.K] = ('k', 'K'), [Keys.L] = ('l', 'L'),
        [Keys.M] = ('m', 'M'), [Keys.N] = ('n', 'N'), [Keys.O] = ('o', 'O'), [Keys.P] = ('p', 'P'),
        [Keys.Q] = ('q', 'Q'), [Keys.R] = ('r', 'R'), [Keys.S] = ('s', 'S'), [Keys.T] = ('t', 'T'),
        [Keys.U] = ('u', 'U'), [Keys.V] = ('v', 'V'), [Keys.W] = ('w', 'W'), [Keys.X] = ('x', 'X'),
        [Keys.Y] = ('y', 'Y'), [Keys.Z] = ('z', 'Z'),
        [Keys.OemMinus] = ('-', '_'), [Keys.OemPlus] = ('=', '+'),
        [Keys.OemOpenBrackets] = ('[', '{'), [Keys.OemCloseBrackets] = (']', '}'),
        [Keys.OemPipe] = ('\\', '|'), [Keys.OemSemicolon] = (';', ':'),
        [Keys.OemQuotes] = ('\'', '"'), [Keys.OemComma] = (',', '<'),
        [Keys.OemPeriod] = ('.', '>'), [Keys.OemQuestion] = ('/', '?'),
        [Keys.OemTilde] = ('`', '~'),
    };
}

/// <summary>
/// The rolling message stack (M2 T3.2 — POC-2's toast pattern, the card:
/// "last N messages over a screen band, no timers in M2"): <see
/// cref="Add"/> appends (newest LAST, older messages pushed out past the
/// cap — default <see cref="UiKit.DefaultMaxToasts"/>, POC-2's LAST 3);
/// <see cref="Draw"/> stacks the messages UPWARD from the band's
/// bottom-left (the DungeonWalkScene tile-event toast shape — newest at
/// the band's bottom edge). The widget draws TEXT ONLY (no background of
/// its own — the scene passes the band bounds and draws over a dark band,
/// the POC-2 precedent); no expiry/timers — messages persist until newer
/// ones push them out or <see cref="Clear"/> empties the stack.
/// </summary>
public sealed class ToastStack
{
    private readonly List<string> _messages = [];
    private readonly int _maxMessages;

    /// <param name="bounds">
    /// The band's screen rectangle — messages stack upward from its
    /// bottom-left (the scene decides the band bounds, per the card).
    /// </param>
    /// <param name="maxMessages">
    /// The stack capacity (values ≤ 0 clamp to 1; default <see
    /// cref="UiKit.DefaultMaxToasts"/>).
    /// </param>
    public ToastStack(Rectangle bounds, int maxMessages = UiKit.DefaultMaxToasts)
    {
        Bounds = bounds;
        _maxMessages = Math.Max(1, maxMessages);
    }

    /// <summary>
    /// The band's screen rectangle (settable for late adjustments).
    /// </summary>
    public Rectangle Bounds { get; set; }

    /// <summary>
    /// The number of messages currently stacked (0 when empty — a scene
    /// uses it to decide whether to draw a backing band under the stack).
    /// </summary>
    internal int Count => _messages.Count;

    /// <summary>
    /// Appends a message (newest LAST); older messages are pushed out past
    /// the cap. No timers — the stack persists until pushed out or
    /// cleared.
    /// </summary>
    /// <param name="message">The message text (never null).</param>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is null.</exception>
    public void Add(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        _messages.Add(message);
        while (_messages.Count > _maxMessages)
        {
            _messages.RemoveAt(0);
        }
    }

    /// <summary>
    /// Empties the stack (the scene clears on a transition — the
    /// DungeonWalkScene ReturnToList precedent).
    /// </summary>
    public void Clear() => _messages.Clear();

    /// <summary>
    /// Renders the messages (GhostWhite) stacked upward from the band's
    /// bottom-left — newest at the bottom edge (the POC-2 shape). M7 T5.2:
    /// each message WRAPS to the band's inner width (a long message — the
    /// m2 playtest's clipped D9 toast with a long --root path — no longer
    /// runs off the window's right edge), and the wrapped LINES stack
    /// upward so the full text stays readable. Assumes the batch is Begun
    /// (the scene's one Begin/End per frame).
    /// </summary>
    /// <param name="ctx">The render context (the scene's batch/font/pixel).</param>
    public void Draw(UiRenderContext ctx)
    {
        if (_messages.Count == 0)
        {
            return;
        }

        float lineHeight = ctx.Font.LineSpacing + 2; // Game1's text line spacing
        float innerWidth = Bounds.Width - 2 * UiKit.Padding;

        // Wrap every message to the band width, then stack the flattened
        // lines upward from the bottom (the newest message's last line at
        // the bottom edge — the POC-2 shape, extended to wrapped lines). A
        // single-line message yields exactly one line, so short toasts lay
        // out byte-identical to the pre-T5.2 shape. The band's top edge
        // stays decorative: a wrapped stack taller than the scene's row
        // budget overflows upward (readability over strict containment —
        // the card's priority; the GuildScene "decorative top edge"
        // precedent).
        List<string> lines = [];
        foreach (string message in _messages)
        {
            lines.AddRange(WrapText(ctx.Font, message, innerWidth));
        }

        float top = Bounds.Bottom - lines.Count * lineHeight;
        for (int i = 0; i < lines.Count; i++)
        {
            ctx.Batch.DrawString(
                ctx.Font, lines[i],
                new Vector2(Bounds.X + UiKit.Padding, top + i * lineHeight),
                UiKit.PrimaryTextColor);
        }
    }

    /// <summary>
    /// M7 T5.2 — the greedy word-wrap for one toast message: words
    /// (space-delimited runs) fill each line up to <paramref name="maxWidth"/>;
    /// a word that cannot fit on a line by itself (a spaceless token — a
    /// path — longer than the line) HARD-BREAKS character-wise so the full
    /// text stays readable. Whitespace at a break collapses to the single
    /// separator (a toast is prose, not an aligned column). An empty message
    /// yields ONE empty line (the pre-T5.2 single-line shape).
    /// </summary>
    private static List<string> WrapText(SpriteFont font, string text, float maxWidth)
    {
        List<string> lines = [];
        if (text.Length == 0)
        {
            lines.Add(string.Empty);
            return lines;
        }

        if (maxWidth <= 0f)
        {
            lines.Add(text); // degenerate band — no wrap possible
            return lines;
        }

        StringBuilder line = new();
        int i = 0;
        while (i < text.Length)
        {
            int wordStart = i;
            while (i < text.Length && text[i] != ' ')
            {
                i++;
            }

            string word = text[wordStart..i];
            while (i < text.Length && text[i] == ' ')
            {
                i++; // the space run after the word — a break collapses it
            }

            string candidate = line.Length == 0 ? word : line.ToString() + " " + word;
            if (font.MeasureString(candidate).X <= maxWidth)
            {
                line.Clear();
                line.Append(candidate);
                continue;
            }

            if (line.Length == 0)
            {
                HardBreakToken(font, word, maxWidth, lines); // the word alone overflows
                continue;
            }

            lines.Add(line.ToString()); // flush; retry the word on a fresh line
            line.Clear();
            if (font.MeasureString(word).X <= maxWidth)
            {
                line.Append(word);
            }
            else
            {
                HardBreakToken(font, word, maxWidth, lines);
            }
        }

        if (line.Length > 0)
        {
            lines.Add(line.ToString());
        }

        if (lines.Count == 0)
        {
            lines.Add(string.Empty);
        }

        return lines;
    }

    /// <summary>
    /// M7 T5.2 — the character-wise hard-break for a token that overflows a
    /// line: emit the longest fitting prefix as a line, repeat until the
    /// token is consumed (at least one char per line — a toast line is never
    /// narrower than a glyph). Binary over the font's measurement (exact).
    /// </summary>
    private static void HardBreakToken(SpriteFont font, string token, float maxWidth, List<string> lines)
    {
        int start = 0;
        while (start < token.Length)
        {
            int lo = 1, hi = token.Length - start, best = 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (font.MeasureString(token.Substring(start, mid)).X <= maxWidth)
                {
                    best = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            lines.Add(token.Substring(start, best));
            start += best;
        }
    }
}

/// <summary>
/// The controller-hint line (M2 T3.2 — the prototype's hint strip: "A
/// select · B back · LB/RB scroll", §16): one Gray line (the POC-2 hint
/// color), bottom-anchored inside the strip's bounds (the POC-2 hint-line
/// position — viewport.Height − Margin − LineSpacing), left-aligned. The
/// text is the scene's (each screen spells its own keys — glyph coverage:
/// "·" is inside the Dialogue font's regions; the arrows ↑/↓ are NOT, so
/// keys are named by letter/word).
/// </summary>
public sealed class HintStrip
{
    /// <param name="bounds">The strip's screen rectangle (the scene owns the layout).</param>
    /// <param name="text">The hint text (empty draws nothing).</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public HintStrip(Rectangle bounds, string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        Bounds = bounds;
        Text = text;
    }

    /// <summary>
    /// The strip's screen rectangle (settable for late adjustments).
    /// </summary>
    public Rectangle Bounds { get; set; }

    /// <summary>
    /// The hint text (Gray) — empty draws nothing.
    /// </summary>
    public string Text { get; set; }

    /// <summary>
    /// Renders the hint line, bottom-anchored inside the bounds. M7 T5.2:
    /// the text TRUNCATES with an ellipsis instead of clipping at the
    /// window's right edge (the m2 playtest's 84-char blacksmith hint ran
    /// off-screen); a hint that fits renders unchanged. Assumes the batch is
    /// Begun (the scene's one Begin/End per frame).
    /// </summary>
    /// <param name="ctx">The render context (the scene's batch/font/pixel).</param>
    public void Draw(UiRenderContext ctx)
    {
        if (Text.Length == 0)
        {
            return;
        }

        float y = Bounds.Bottom - ctx.Font.LineSpacing; // bottom-anchored (the POC-2 hint line)
        // The strip draws from Bounds.X, so the fit budget is the full
        // Bounds.Width (the bounds already carry the scene's margin — the
        // text stays within [Bounds.X, Bounds.Right]).
        string text = UiKit.Ellipsize(ctx.Font, Text, Bounds.Width);
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(Bounds.X, y), UiKit.DetailTextColor);
    }
}
