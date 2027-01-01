using System.Text;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Game.Localization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Ui;

// Shared UI primitives every town screen reuses (MenuList / Panel /
// HeaderBar / PartyBar / TextInput / ToastStack / HintStrip) —
// scaffold-grade: no animations, no theme system, no asset loading. Color
// language: POC-2's (Scenes/DungeonWalkScene.cs) — GhostWhite primary
// text, Gray hints, Gold selection highlight, dark warm-gray bands.
//
// RENDER CONTRACT: widgets NEVER own a batch/font/texture and never
// Begin/End — the scene owns the host's shared SpriteBatch + Dialogue font
// and ONE 1×1 white texture for fills/borders, passes them in through
// UiRenderContext, and does ONE Begin/End per frame around its whole draw.
//
// INPUT CONTRACT: the input-capable widgets (MenuList / TextInput) do
// their OWN edge detection with a per-instance previous keyboard (a held
// key fires once per press), raising events the scene consumes
// (SelectionChanged/Activated, Confirmed/Cancelled). Escape/exit semantics
// stay the SCENE's — a widget only raises Cancelled and lets the scene
// decide what cancel means.
//
// Every widget takes explicit bounds + content (constructor or property —
// no implicit global state; the only file-level shared state is the
// read-only tunable/helper block UiKit).

/// <summary>
/// The file's shared tunables + helpers — internal, not scene-facing.
/// </summary>
internal static class UiKit
{
    // Tunable constants

    internal const int DefaultVisibleRows = 10;

    // ToastStack capacity — POC-2's tile-event toasts keep the last 3.
    internal const int DefaultMaxToasts = 3;

    // TextInput cap (campaign name/seed/rename fields).
    internal const int MaxTextInputChars = 80;

    // Text inset inside bands/panels (POC-2's 8 px toast inset) + border width.
    internal const int Padding = 8;
    internal const int BorderThickness = 2;

    // Minimum gap a row keeps between its label and its right-aligned
    // detail, so the label's ellipsis never butts against the detail.
    internal const int LabelDetailGap = 12;

    // POC-2 color language (Scenes/DungeonWalkScene.cs)

    internal static readonly Color PrimaryTextColor = Color.GhostWhite;
    internal static readonly Color RowTextColor = Color.LightGray;
    internal static readonly Color DetailTextColor = Color.Gray; // dim detail + hint strip
    internal static readonly Color DimTextColor = Color.SlateGray; // dim/disabled rows
    internal static readonly Color SelectionTextColor = Color.Gold;

    // Dark warm-gray bands: the ceiling band fills panels + the header bar;
    // the floor band backs the party bar + the menu selection band.
    internal static readonly Color CeilingBandColor = new(36, 30, 26);
    internal static readonly Color FloorBandColor = new(52, 42, 36);

    // Borders: normal (panels, focused text input) vs dimmed (unfocused text
    // input — focus feedback).
    internal static readonly Color BorderColor = new(92, 76, 64);
    internal static readonly Color DimBorderColor = new(64, 52, 42);

    /// <summary>
    /// Edge detection: the key is down now and was up the previous frame —
    /// a held key fires once per press.
    /// </summary>
    internal static bool JustPressed(KeyboardState keyboard, KeyboardState previous, Keys key) =>
        keyboard.IsKeyDown(key) && previous.IsKeyUp(key);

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
    /// Single-line ellipsis: returns <paramref name="text"/> unchanged when
    /// it fits <paramref name="maxWidth"/> (one MeasureString call — the
    /// common case); otherwise the longest prefix that fits WITH a trailing
    /// "…" (U+2026 — inside the Dialogue font's character regions). Binary
    /// search over the font's own measurement — exact for any face, never
    /// over- or under-shoots by a glyph.
    /// </summary>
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

        int lo = 0, hi = text.Length;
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
/// The explicit render context every widget draws with: the scene owns the
/// shared resources (SpriteBatch, Dialogue font, ONE 1×1 white pixel
/// texture) and passes them in — widgets never own them and never
/// Begin/End. The host's font is NULLABLE (a load failure degrades to '?'
/// glyphs): the scene checks it and returns (cleared screen, no text)
/// BEFORE building the context — the context requires a non-null font.
/// </summary>
public sealed class UiRenderContext
{
    public UiRenderContext(SpriteBatch batch, SpriteFont font, Texture2D pixel)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(pixel);

        Batch = batch;
        Font = font;
        Pixel = pixel;
    }

    public SpriteBatch Batch { get; }

    public SpriteFont Font { get; }

    public Texture2D Pixel { get; }
}

/// <summary>
/// One MenuList row: the display label, the optional right-aligned dim
/// detail, and the dim/disabled flag. A dim row renders SlateGray AND
/// navigation skips it: Up/Down wrap past it, Enter never activates it and
/// the initial selection skips it too — screens mark unavailable rows with
/// it.
/// </summary>
public sealed record MenuRow(string Label, string? Detail = null, bool Dim = false);

/// <summary>
/// The scrollable menu list: rows of MenuRow, Up/Down navigation that WRAPS
/// at the ends (unlike DungeonWalkScene's clamped list) and skips dim rows,
/// Enter activation, and a scroll viewport (at most VisibleRows rows, also
/// clipped to the bounds height) tracking the selection so it stays
/// visible. Selection highlight: floor-band + Gold text (no '>' marker).
/// Left/Right are NOT handled here — section switching is the scene's.
/// </summary>
/// <remarks>
/// Update does its OWN edge detection (per-instance previous keyboard — a
/// held key fires once per press) and raises SelectionChanged/Activated;
/// Escape semantics stay the scene's (the list has no cancel handling).
/// </remarks>
public sealed class MenuList
{
    private IReadOnlyList<MenuRow> _rows;
    private int _selectedIndex = -1;
    private int _scrollOffset;
    private KeyboardState _previousKeyboard = new();

    public MenuList(Rectangle bounds, IReadOnlyList<MenuRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        Bounds = bounds;
        _rows = rows;
        _selectedIndex = FirstSelectable(rows);
    }

    public Rectangle Bounds { get; set; }

    /// <summary>
    /// Settable for scene-driven row swaps: the setter REVALIDATES the
    /// selection silently (an out-of-range or dim selection falls back to
    /// the first selectable row, -1 when there is none).
    /// </summary>
    public IReadOnlyList<MenuRow> Rows
    {
        get => _rows;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _rows = value;
            if (_selectedIndex < 0 || _selectedIndex >= value.Count || value[_selectedIndex].Dim)
            {
                _selectedIndex = FirstSelectable(value);
            }
        }
    }

    /// <summary>
    /// The viewport row cap — values ≤ 0 clamp to 1 at draw time; the
    /// bounds height clips further.
    /// </summary>
    public int VisibleRows { get; set; } = UiKit.DefaultVisibleRows;

    /// <summary>
    /// The selected row index — always a legal (non-dim) row or -1 (empty
    /// list / every row dim); set through Select or the navigation keys.
    /// </summary>
    public int SelectedIndex => _selectedIndex;

    public MenuRow? SelectedRow =>
        _selectedIndex >= 0 && _selectedIndex < _rows.Count ? _rows[_selectedIndex] : null;

    /// <summary>
    /// Whether this list RENDERS its selection band: the band + gold
    /// selection colors apply ONLY when focused; an unfocused list renders
    /// every row unselected but PRESERVES SelectedIndex (the band returns
    /// when the list is focused again). Multi-list scenes (the Guild's two
    /// columns) set focus on navigation so exactly ONE band is visible at
    /// all times. Default true — single-list screens are unaffected.
    /// </summary>
    public bool Focused { get; set; } = true;

    /// <summary>
    /// Raised after the selection moves (navigation keys or Select) —
    /// carries the NEW index.
    /// </summary>
    public event Action<int>? SelectionChanged;

    /// <summary>
    /// Raised on Enter over a legal selection — carries the selected index;
    /// a dim row never activates (no event).
    /// </summary>
    public event Action<int>? Activated;

    /// <summary>
    /// One frame of list input — edge-detected per instance (a held key
    /// fires once per press): Up/Down move the selection (wrapping at the
    /// ends, skipping dim rows), Enter activates. Escape/exit semantics
    /// are NOT handled here — the scene owns them.
    /// </summary>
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

        // Enter activates the selection (the dim guard is defensive — the
        // selection is always legal after MoveSelection/Select).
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
    /// out-of-range or dim row or when the index already is the selection;
    /// raises SelectionChanged only when the selection actually moves.
    /// </summary>
    public void Select(int index)
    {
        if (index < 0 || index >= _rows.Count || _rows[index].Dim)
        {
            return;
        }

        if (index == _selectedIndex)
        {
            return;
        }

        _selectedIndex = index;
        SelectionChanged?.Invoke(index);
    }

    /// <summary>
    /// Renders the viewport: at most VisibleRows rows (also clipped to the
    /// bounds height), the selection offset tracked so the selected row
    /// stays visible, floor-band highlight + Gold text on the selected row.
    /// Assumes the batch is Begun.
    /// </summary>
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

        int visible = Math.Min(Math.Max(1, VisibleRows), count);
        visible = Math.Min(visible, Math.Max(1, Bounds.Height / bandHeight));

        // Track the selection offset: clamp the viewport into the list, then
        // follow the selection so it stays visible as it moves.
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
            bool selected = Focused && i == _selectedIndex;
            float y = Bounds.Y + (i - offset) * lineHeight;

            if (selected)
            {
                // Highlight band — the floor-band precedent carries the
                // selection; no '>' marker. Inset inside the bounds (the
                // text's Padding on both sides, 1 px top/bottom) so the
                // band never reaches the card border the scene framed
                // around these bounds — the border stays on top of the
                // highlight instead of being painted over by it.
                ctx.Batch.Draw(
                    ctx.Pixel,
                    new Rectangle(
                        Bounds.X + UiKit.Padding, (int)y + 1,
                        Math.Max(1, Bounds.Width - 2 * UiKit.Padding), Math.Max(1, bandHeight - 2)),
                    UiKit.FloorBandColor);
            }

            Color labelColor = selected ? UiKit.SelectionTextColor : row.Dim ? UiKit.DimTextColor : UiKit.RowTextColor;
            Color detailColor = selected
                ? UiKit.SelectionTextColor
                : row.Dim ? UiKit.DimTextColor : UiKit.DetailTextColor;

            // Fit the row's text to the viewport width: the right-aligned
            // detail is guarded against overflowing the left edge, the
            // left-aligned label is ellipsized into the width the detail
            // leaves (a LabelDetailGap minimum). Rows that fit render
            // unchanged.
            float innerWidth = Bounds.Width - 2 * UiKit.Padding;
            string? detail = row.Detail is string d && d.Length > 0 ? d : null;
            float detailWidth = 0f;
            if (detail is not null)
            {
                detailWidth = font.MeasureString(detail).X;
                if (detailWidth > innerWidth)
                {
                    detail = UiKit.Ellipsize(font, detail, innerWidth);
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
    /// down), WRAPPING at the ends and skipping dim rows; when every row is
    /// dim the selection stays put. Raises SelectionChanged on a move (via
    /// Select).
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
            Select(FirstSelectable(_rows));
            return;
        }

        int index = _selectedIndex;
        for (int step = 0; step < count; step++)
        {
            index = (index + direction + count) % count;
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
/// Bordered rectangle + title line (the status-screen panels §8.3/§16 and
/// the shop tabs): ceiling-band fill, warm-gray border, GhostWhite title
/// inside the top edge (an empty title draws no title line). The scene
/// draws its panel content inside the bounds itself — the widget only
/// frames.
/// </summary>
public sealed class Panel
{
    public Panel(Rectangle bounds, string title)
    {
        ArgumentNullException.ThrowIfNull(title);

        Bounds = bounds;
        Title = title;
    }

    public Rectangle Bounds { get; set; }

    public string Title { get; set; }

    /// <summary>
    /// Renders the fill + border + title. Assumes the batch is Begun.
    /// </summary>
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
/// The town header bar (§16's day/time + currency header): ceiling band
/// across the bounds, left day/time segment + right-aligned gold/amber
/// segment (strings via Loc — Shared_DayTime / Shared_GoldAmberShards).
/// The values are settable — the scene refreshes them as the day/time
/// advances and the currency changes.
/// </summary>
public sealed class HeaderBar
{
    public HeaderBar(Rectangle bounds, int day = 1, string time = "morning", int gold = 0, int amberShards = 0)
    {
        Bounds = bounds;
        Day = day;
        Time = time;
        Gold = gold;
        AmberShards = amberShards;
    }

    public Rectangle Bounds { get; set; }

    public int Day { get; set; }

    public string Time { get; set; }

    public int Gold { get; set; }

    public int AmberShards { get; set; }

    /// <summary>
    /// Renders the band + both segments (the right segment right-aligned
    /// against the band's right edge). Assumes the batch is Begun.
    /// </summary>
    public void Draw(UiRenderContext ctx)
    {
        ctx.Batch.Draw(ctx.Pixel, Bounds, UiKit.CeilingBandColor);

        float y = Bounds.Y + (Bounds.Height - ctx.Font.LineSpacing) / 2f;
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
/// The party bar (§16's HP/TP bar): one "name  HP x/y  TP x/y" row per
/// ACTIVE member on the floor band. Consumes the raw persisted
/// Character records (PartyFile.Active — Name/Hp/Tp) and derives the max
/// pools through Progression.Derive (D6: computed, never persisted); a
/// member whose class/equipment id the catalog rejects degrades to "—"
/// (inside the Dialogue font's regions) instead of throwing from the draw
/// loop. Rows clip at the bounds' bottom edge — the scene sizes the band.
/// Members is settable when the roster changes; derivation happens in
/// Draw (a pure function of the record — no file IO).
/// </summary>
public sealed class PartyBar
{
    private IReadOnlyList<Character> _members;

    public PartyBar(Rectangle bounds, IReadOnlyList<Character> active)
    {
        ArgumentNullException.ThrowIfNull(active);

        Bounds = bounds;
        _members = active;
    }

    public Rectangle Bounds { get; set; }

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
    /// Renders the band + one row per member, clipping rows that would
    /// overflow the bounds' bottom edge. Assumes the batch is Begun.
    /// </summary>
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
                break;
            }

            (int MaxHp, int MaxTp)? pools = TryDerivePools(member);
            string row = pools is not null
                ? Loc.Format("Shared_PartyBarRow", member.Name, member.Hp, pools.Value.MaxHp, member.Tp, pools.Value.MaxTp)
                : Loc.Format("Shared_PartyBarRowUnknown", member.Name, member.Hp, member.Tp);

            ctx.Batch.DrawString(font, row, new Vector2(Bounds.X + UiKit.Padding, y), UiKit.PrimaryTextColor);
            y += lineHeight;
        }
    }

    /// <summary>
    /// The member's max HP/TP pools via Progression.Derive (D6 — computed,
    /// never persisted), or null when the catalog rejects the member's
    /// class/equipment id (KeyNotFoundException — the row degrades to "—"
    /// instead of throwing from the draw loop).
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
/// Simple keyboard line editor (campaign name/seed at title creation, the
/// rename flow): printable characters from a US-layout Keys→char table
/// (shift picks the upper/right-hand glyph; unmapped keys are ignored),
/// Backspace removes one character, Enter confirms (raising Confirmed +
/// storing ConfirmedValue), Esc cancels (raising Cancelled — the text is
/// KEPT; the scene decides what cancel means), capped at
/// MaxTextInputChars (overflow dropped; an over-cap initial text is
/// truncated at construction). A NON-EMPTY initial buffer opens with ALL
/// its text selected: the first printable key REPLACES the selection,
/// Backspace on the selection deletes the whole buffer, Ctrl+Backspace is
/// the explicit clear-all gesture; while selected the buffer renders in
/// the MenuList selection language (FloorBand highlight + Gold text), the
/// "_" caret returns once editing starts. An EMPTY initial buffer
/// selects nothing.
/// </summary>
/// <remarks>
/// Conventions: the caret is FIXED AT THE END (no cursor-movement keys);
/// there is no auto-repeat (a held key inserts one character per press);
/// several mapped keys down in the same frame each append one character
/// (table order). Input is edge-detected per instance (a held key fires
/// once per press). Focus: an UNFOCUSED field ignores ALL input (its
/// border dims as the feedback) — the scene toggles focus itself (e.g.
/// edge-detected Tab) and may hand every field the frame's keyboard, so
/// the per-instance edge bookkeeping stays fresh across focus changes (a
/// re-focus sees no phantom edge).
/// </remarks>
public sealed class TextInput
{
    private string _text;
    private KeyboardState _previousKeyboard = new();
    private bool _seeded; // first fed frame seeds the bookkeeping (see Update)
    private bool _allSelected;

    public TextInput(Rectangle bounds, string initial = "")
    {
        ArgumentNullException.ThrowIfNull(initial);

        Bounds = bounds;
        _text = initial.Length > UiKit.MaxTextInputChars ? initial[..UiKit.MaxTextInputChars] : initial;
        _allSelected = _text.Length > 0;
    }

    public Rectangle Bounds { get; set; }

    /// <summary>
    /// Whether this field takes keyboard input (default true — the
    /// single-field case); an unfocused field ignores ALL input (including
    /// Esc/Enter) and renders a dimmed border.
    /// </summary>
    public bool Focused { get; set; } = true;

    /// <summary>
    /// The current buffer (≤ 80 chars — the widget never exceeds the cap).
    /// </summary>
    public string Text => _text;

    /// <summary>
    /// The value confirmed with Enter (null until the first confirm).
    /// </summary>
    public string? ConfirmedValue { get; private set; }

    /// <summary>
    /// Raised on Enter confirm — carries the confirmed text; the scene
    /// validates (e.g. rejects an empty name) and acts — the widget neither
    /// clears nor validates.
    /// </summary>
    public event Action<string>? Confirmed;

    /// <summary>
    /// Raised on Esc cancel — the text is KEPT (the scene decides what
    /// cancel means: pop the dialog, back out, or exit).
    /// </summary>
    public event Action? Cancelled;

    /// <summary>
    /// One frame of field input (edge-detected, no auto-repeat): Esc raises
    /// Cancelled; Enter confirms (on the opened selection it confirms the
    /// pre-fill as-is — the scene's blank guard still rejects an emptied
    /// buffer); Backspace removes one character, EXCEPT on the opened
    /// selection (deletes the whole buffer) or with Ctrl held (clears the
    /// whole buffer regardless of selection); otherwise the mapped
    /// printable keys append their character (shift picks the upper/
    /// right-hand glyph) — on the opened selection the FIRST char replaces
    /// the pre-fill — while below the cap. An UNFOCUSED field ignores every
    /// key (the edge bookkeeping stays fresh, so a re-focus sees no phantom
    /// edge).
    /// </summary>
    public void Update(KeyboardState keyboard)
    {
        // First fed frame: seed the edge bookkeeping with the LIVE state and
        // skip — a field born mid-flow (an Enter still held from the previous
        // screen) would otherwise read a spurious confirm edge.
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
        bool ctrl = keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl);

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
            // Ctrl+Backspace clears the whole buffer (intentional blanking
            // regardless of the selection); a plain Backspace on the opened
            // selection deletes the WHOLE buffer; else removes the last
            // character.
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
            foreach (KeyValuePair<Keys, (char Unshifted, char Shifted)> entry in KeyChars)
            {
                if (!UiKit.JustPressed(keyboard, previous, entry.Key))
                {
                    continue;
                }

                // The first printable key on the opened selection REPLACES
                // the pre-fill. The selection clears BEFORE the append so the
                // cap check sees the post-clear buffer — an at-cap pre-fill
                // still replaces.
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
    /// Renders the field: the warm-gray box (border dims when unfocused) +
    /// the buffer. While the selection is open the buffer renders in the
    /// MenuList selection language — a FloorBand highlight hugging the text
    /// + Gold text, no caret; else the buffer with the static "_" caret
    /// suffix (no blink). Assumes the batch is Begun.
    /// </summary>
    public void Draw(UiRenderContext ctx)
    {
        Color border = Focused ? UiKit.BorderColor : UiKit.DimBorderColor;
        UiKit.DrawBox(ctx.Batch, ctx.Pixel, Bounds, UiKit.CeilingBandColor, border);

        float y = Bounds.Y + (Bounds.Height - ctx.Font.LineSpacing) / 2f;
        float textX = Bounds.X + UiKit.Padding;

        // The opened selection renders in the MenuList selection language
        // (the selection IS the state — no caret while selected); once
        // editing starts the usual "_" caret returns.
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

    // US-layout Keys→char table (unmapped keys ignored). MonoGame's Keys
    // values are the Win32 virtual-key codes; the punctuation keys carry
    // the Oem* names (OemPlus is the '=' key, Add/Subtract are the NUMPAD
    // keys — not mapped here). Shift picks the upper/right-hand glyph;
    // Space maps to itself in both states.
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
/// The rolling message stack (POC-2's toast pattern): Add appends (newest
/// LAST, older messages pushed out past the cap — default
/// UiKit.DefaultMaxToasts); Draw stacks the messages UPWARD from the
/// band's bottom-left (newest at the band's bottom edge). The widget draws
/// TEXT ONLY (no background of its own — the scene passes the band bounds
/// over a dark band); no expiry/timers — messages persist until newer ones
/// push them out or Clear empties the stack.
/// </summary>
public sealed class ToastStack
{
    private readonly List<string> _messages = [];
    private readonly int _maxMessages;

    public ToastStack(Rectangle bounds, int maxMessages = UiKit.DefaultMaxToasts)
    {
        Bounds = bounds;
        _maxMessages = Math.Max(1, maxMessages);
    }

    public Rectangle Bounds { get; set; }

    /// <summary>
    /// The number of messages currently stacked (0 when empty — a scene
    /// uses it to decide whether to draw a backing band under the stack).
    /// </summary>
    internal int Count => _messages.Count;

    public void Add(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        _messages.Add(message);
        while (_messages.Count > _maxMessages)
        {
            _messages.RemoveAt(0);
        }
    }

    public void Clear() => _messages.Clear();

    /// <summary>
    /// Renders the messages stacked upward from the band's bottom-left —
    /// newest at the bottom edge; each message WRAPS to the band's inner
    /// width and the wrapped LINES stack upward so the full text stays
    /// readable. Assumes the batch is Begun.
    /// </summary>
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
        // the bottom edge). A wrapped stack taller than the scene's row
        // budget overflows upward — readability over strict containment.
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
    /// Greedy word-wrap for one message: words (space-delimited runs) fill
    /// each line up to <paramref name="maxWidth"/>; a token that cannot fit
    /// on a line by itself (a spaceless token — a path — longer than the
    /// line) HARD-BREAKS character-wise so the full text stays readable.
    /// Whitespace at a break collapses to the single separator (a toast is
    /// prose, not an aligned column). An empty message yields ONE empty
    /// line.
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

            lines.Add(line.ToString());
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
    /// Character-wise hard-break for a token that overflows a line: emit
    /// the longest fitting prefix as a line, repeat until the token is
    /// consumed (at least one char per line — a toast line is never
    /// narrower than a glyph). Binary over the font's measurement.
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
/// The controller-hint line (§16): one Gray line, bottom-anchored inside
/// the strip's bounds, left-aligned. The text is the scene's (each screen
/// spells its own keys — glyph coverage: "·" is inside the Dialogue font's
/// regions; the arrows ↑/↓ are NOT, so keys are named by letter/word).
/// </summary>
public sealed class HintStrip
{
    public HintStrip(Rectangle bounds, string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        Bounds = bounds;
        Text = text;
    }

    public Rectangle Bounds { get; set; }

    /// <summary>
    /// The hint text (Gray) — empty draws nothing.
    /// </summary>
    public string Text { get; set; }

    /// <summary>
    /// Renders the hint line, bottom-anchored inside the bounds; the text
    /// TRUNCATES with an ellipsis instead of clipping at the window's right
    /// edge (a hint that fits renders unchanged). Assumes the batch is
    /// Begun.
    /// </summary>
    public void Draw(UiRenderContext ctx)
    {
        if (Text.Length == 0)
        {
            return;
        }

        float y = Bounds.Bottom - ctx.Font.LineSpacing;
        // The strip draws from Bounds.X, so the fit budget is the full
        // Bounds.Width (the bounds already carry the scene's margin).
        string text = UiKit.Ellipsize(ctx.Font, Text, Bounds.Width);
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(Bounds.X, y), UiKit.DetailTextColor);
    }
}
