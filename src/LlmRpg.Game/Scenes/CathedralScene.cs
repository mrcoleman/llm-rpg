using LlmRpg.Core.Themes;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Town;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// CathedralScene — party-status + revive screen, pushed from the town hub.
// A drawn status band (one row per active member, HP/TP, fallen flagged
// "FALLEN"; max pools via guarded Progression.Derive, degrading to "—" on a
// corrupt roster) sits over an action MenuList: the revive row (first
// fallen member, ReviveShardCost shards, half MaxHp rounded up), the Priest
// talk row, and two dim placeholder rows. A successful revive replaces
// TownState records and Autosaves (an additive trigger beyond §5.2); a
// rejected op toasts the domain message and leaves state untouched.
// The status band is informational (not selectable) and sized for the
// loaded roster, which cannot change while this scene is on top.
// Esc pops back to town (no Leave row); ExitRequested is always false.
// The ctor guards Meta/Party/Inventory loudly (a null is a host bug);
// Update/Draw touch render-thread state only except the per-op Autosave.
// The born-mid-flow gate drops frame-1 activations (the pushing Enter may
// still be held); _resumeResync absorbs the dialog pop's held Esc edge.

/// <summary>
/// Party-status band over the action menu: revive (first fallen member),
/// Priest talk row, and two dim placeholder rows. Successful revives
/// replace TownState records and Autosave. Esc pops back to town.
/// </summary>
public sealed class CathedralScene : ITownScene
{
    // Tunable constants.

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors (VirtualScreen 1024×576 UI units).
    private const int Margin = 16;
    private const int HeaderHeight = 36; // the header band
    private const int HeaderGap = 8;     // gap: header band → the title line
    private const int TitleGap = 4;      // gap: the title line → the flavor line
    private const int FlavorGap = 12;    // gap: the flavor line → the status label
    private const int LabelGap = 4;      // gap: the status label → the first member row
    private const int MenuGap = 12;      // gap: the status band → the action menu
    private const int ToastRows = 2;     // the toast band's row budget
    private const int ToastGap = 8;      // gap: the toast band ↔ the hint line / the menu's bottom

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy. The hint names keys by WORD: the arrows ↑/↓/→ are NOT in the
    // Dialogue font's regions; "·" and the em dash are.
    private static string TitleText => ThemePackRegistry.Current.Town.Location("cathedral").Label;
    private static string FlavorText => ThemePackRegistry.Current.Town.Location("cathedral").Flavor;
    private static string StatusLabel => Loc.Get("Cathedral_StatusLabel");
    private static string FallenFlag => Loc.Get("Cathedral_FallenFlag");
    private static string NoFallenRowText => Loc.Get("Cathedral_NoFallenRow");
    private static string PriestRowText => Loc.Get("Cathedral_PriestRow");
    private static string CursesRowText => Loc.Get("Cathedral_CursesRow");
    private static string BlessingsRowText => Loc.Get("Cathedral_BlessingsRow");
    private static string HintText => Loc.Get("Cathedral_Hint");

    // Background clear colour.
    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly TownGame _host;

    // Guarded in the ctor (a null is a host bug); REPLACED on every
    // committed revive via Commit (cache and TownState together). Meta is
    // read only for the HeaderBar's day/time segment.
    private CampaignMeta _meta;
    private PartyFile _party;
    private InventoryFile _inventory;

    // Ctor-computed layout anchors (_band = one row's height).
    private readonly int _band;
    private readonly int _titleY;
    private readonly int _flavorY;
    private readonly int _statusLabelY;
    private readonly int _statusY;
    private readonly int _menuY;

    // The HeaderBar refreshes every frame; the MenuList carries the revive,
    // Priest talk and two dim placeholder rows (rebuilt after each revive).
    private readonly HeaderBar _header;
    private readonly MenuList _list;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    // Born-mid-flow gate: frame 1 drops activations (the pushing Enter may
    // still be held); frame 2+ accepts.
    private bool _acceptActivations;

    // Esc edge bookkeeping (the list owns its Up/Down/Enter edges).
    private KeyboardState _previousKeyboard = new();

    // Resume resync: raised on the talk-row push. The dialog's pop Esc may
    // still be held on the pop frame against this scene's frozen bookkeeping
    // and read as a fresh edge (phantom double-pop); the top of Update
    // resyncs before edge detection.
    private bool _resumeResync;

    // The single 1×1 white texture every widget fill/border tints from.
    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// Always false — Esc pops back to town; the scene never exits the game.
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">Town host with a fully loaded TownState; the ctor guards Meta/Party/Inventory loudly (a null is a host bug).</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not fully loaded (a null Meta/Party/
    /// Inventory — unreachable via town's push path; a host bug).
    /// </exception>
    public CathedralScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // Null guards: a null here fails loudly with a named-field message
        // instead of fabricating default records and hiding the host bug.
        _meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes CathedralScene (a host bug, not player input).");
        _party = host.TownState.Party
            ?? throw new InvalidOperationException(
                "TownState.Party is null — the host must load a campaign before town pushes CathedralScene (a host bug, not player input).");
        _inventory = host.TownState.Inventory
            ?? throw new InvalidOperationException(
                "TownState.Inventory is null — the host must load a campaign before town pushes CathedralScene (a host bug, not player input).");

        // Band sizing: one LineSpacing+2 row (fallback if the font failed).
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        _titleY = Margin + HeaderHeight + HeaderGap;
        _flavorY = _titleY + _band + TitleGap;
        _statusLabelY = _flavorY + _band + FlavorGap;
        _statusY = _statusLabelY + _band + LabelGap;

        // The toast band stacks UPWARD from above the hint line; ToastRows
        // caps the stack so it cannot reach the menu's last rows.
        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        // The status band is sized for the loaded roster (the count cannot
        // change while this scene is on top); the menu gets what is left.
        _menuY = _statusY + _band * _party.Active.Count + MenuGap;
        int listHeight = Math.Max(_band, toastTop - ToastGap - _menuY);

        _header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            _meta.Day, _meta.Time, _inventory.Gold, _inventory.AmberShards);

        _list = new MenuList(new Rectangle(Margin, _menuY, VirtualScreen.Width - 2 * Margin, listHeight), []);
        _list.Activated += OnListActivated;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            HintText);

        _toasts = new ToastStack(
            new Rectangle(Margin, toastTop, VirtualScreen.Width - 2 * Margin, ToastRows * _band),
            ToastRows);

        RebuildRows();
    }

    /// <summary>
    /// Creates the 1×1 white texture and loads the location art.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        _cardArt = HeroCardArt.Load(_host.Assets);
        _backdrop = TownChrome.LoadLocation(_host.Assets, "cathedral");
    }

    /// <summary>
    /// Refreshes the header, feeds the list, and handles the Esc edge.
    /// The only file IO is the per-op Autosave on an explicit action.
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            // The pop frame: resync BEFORE edge detection — the dialog's
            // pop key (Esc) may still be held; against the frozen
            // bookkeeping it would read as a fresh Esc edge and pop this
            // scene one level too soon (the TownScene _resumeResync
            // precedent, location-scene side — the field doc).
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        RefreshHeader();

        // The one input widget — fed every frame to keep its edge bookkeeping fresh.
        _list.Update(keyboard);

        _acceptActivations = true;

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            _host.PopScene(); // Esc → town (the scene never exits the game)
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// Renders header, title, status band, menu, hint and toasts (one
    /// Begin/End). A null font degrades to the cleared screen only.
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
        TownChrome.DrawBackdrop(batch, _whiteTexture, _backdrop);
        TownChrome.DrawOuterFrame(batch, _whiteTexture, _cardArt);

        _header.Draw(ctx);
        // HeaderBar draws its fill only; border it here so its text is not bare.
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, _header.Bounds, UiKit.BorderThickness, UiKit.BorderColor);

        // One bordered panel behind the title + flavor block, drawn first so
        // the centered lines sit on top of it.
        DrawTitleFlavorPanel(ctx);

        // Title, then the priest flavor line under it.
        DrawCentered(ctx, TitleText, _titleY, UiKit.PrimaryTextColor);
        DrawCentered(ctx, FlavorText, _flavorY, UiKit.DetailTextColor);

        DrawStatus(ctx);
        // The menu rows are drawn inside the card-bordered panel below.
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _list.Bounds);
        _list.Draw(ctx);
        // HintStrip / ToastStack draw text only; back each with a bordered
        // panel before drawing the text (the toast panel only when there is
        // a toast to show).
        DrawHintPanel(ctx);
        if (_toasts.Count > 0)
        {
            TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _toasts.Bounds, inflate: 0);
        }

        _hint.Draw(ctx);
        _toasts.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// Refreshes the HeaderBar from the cached records (Commit keeps the
    /// cache and TownState in sync, so the cache is the live state).
    /// </summary>
    private void RefreshHeader()
    {
        _header.Day = _meta.Day;
        _header.Time = _meta.Time;
        _header.Gold = _inventory.Gold;
        _header.AmberShards = _inventory.AmberShards;
    }

    /// <summary>
    /// Draws the status label and one row per active member
    /// ("{name}  HP {hp}/{max}  TP {tp}/{max}"). Max pools come from the
    /// guarded <see cref="TryDerivePools"/> (corrupt roster → "—"); fallen
    /// members (Hp ≤ 0) get the FALLEN suffix and gold.
    /// </summary>
    private void DrawStatus(UiRenderContext ctx)
    {
        // Build the rows first so one bordered panel can hug the whole
        // status block (label + every member row) before any text is drawn.
        var rows = new List<(string Text, Color Color)>(_party.Active.Count);
        foreach (Character member in _party.Active)
        {
            (int MaxHp, int MaxTp)? pools = TryDerivePools(member);
            bool fallen = member.Hp <= 0;

            string row = pools is not null
                ? Loc.Format("Cathedral_StatusRow", member.Name, member.Hp, pools.Value.MaxHp, member.Tp, pools.Value.MaxTp)
                : Loc.Format("Cathedral_StatusRowNoMax", member.Name, member.Hp, member.Tp); // unknown class/equipment id

            if (fallen)
            {
                row += FallenFlag;
            }

            rows.Add((row, fallen ? UiKit.SelectionTextColor : UiKit.PrimaryTextColor));
        }

        float textWidth = ctx.Font.MeasureString(StatusLabel).X;
        foreach ((string Text, _) in rows)
        {
            textWidth = Math.Max(textWidth, ctx.Font.MeasureString(Text).X);
        }

        int width = (int)Math.Ceiling(textWidth) + 2 * UiKit.Padding;
        int maxWidth = VirtualScreen.Width - 2 * (Margin - UiKit.Padding);
        if (width > maxWidth)
        {
            width = maxWidth;
        }

        int height = (_statusY + rows.Count * _band - _statusLabelY) + 4;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(Margin - UiKit.Padding, _statusLabelY - 2, width, height), inflate: 0);

        ctx.Batch.DrawString(ctx.Font, StatusLabel, new Vector2(Margin, _statusLabelY), UiKit.DetailTextColor);

        float y = _statusY;
        foreach ((string Text, Color Color) in rows)
        {
            ctx.Batch.DrawString(ctx.Font, Text, new Vector2(Margin, y), Color);
            y += _band;
        }
    }

    // One bordered panel behind the title + flavor block (text positions
    // unchanged; the panel is fitted to the widest line, centered, with
    // Padding horizontal and 2 px vertical padding).
    private void DrawTitleFlavorPanel(UiRenderContext ctx)
    {
        if (TitleText.Length == 0 && FlavorText.Length == 0)
        {
            return;
        }

        float textWidth = Math.Max(
            ctx.Font.MeasureString(TitleText).X,
            ctx.Font.MeasureString(FlavorText).X);
        int width = (int)Math.Ceiling(textWidth) + 2 * UiKit.Padding;
        int maxWidth = VirtualScreen.Width - 2 * Margin;
        if (width > maxWidth)
        {
            width = maxWidth;
        }

        int x = Margin + Math.Max(0, (maxWidth - width) / 2);
        int height = (_flavorY - _titleY + _band) + 4;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(x, _titleY - 2, width, height), inflate: 0);
    }

    // Bordered panel hugging the hint line (HintStrip draws text only, at
    // Bounds.Bottom - LineSpacing from Bounds.X; the panel preserves that
    // with Padding horizontal and 2 px vertical padding).
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (_hint.Text.Length == 0)
        {
            return;
        }

        string displayed = UiKit.Ellipsize(ctx.Font, _hint.Text, _hint.Bounds.Width);
        if (displayed.Length == 0)
        {
            return;
        }

        int width = (int)Math.Ceiling(ctx.Font.MeasureString(displayed).X) + 2 * UiKit.Padding;
        if (width > _hint.Bounds.Width + UiKit.Padding)
        {
            width = _hint.Bounds.Width + UiKit.Padding;
        }

        int y = _hint.Bounds.Bottom - (int)Math.Ceiling((double)ctx.Font.LineSpacing) - 2;
        int height = (int)Math.Ceiling((double)ctx.Font.LineSpacing) + 4;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(_hint.Bounds.X - UiKit.Padding, y, width, height), inflate: 0);
    }

    /// <summary>
    /// Rebuilds the action rows: row 0 is the revive row (shard cost read
    /// live) or the dim "no fallen members" row; row 1 is the Priest talk
    /// row; rows 2–3 are dim placeholders. Revalidation lands the selection
    /// on the first selectable row after the last revive.
    /// </summary>
    private void RebuildRows()
    {
        var rows = new List<MenuRow>(4);

        if (FirstFallen() is not null)
        {
            rows.Add(new MenuRow(Loc.Format("Cathedral_ReviveRow", TownServices.ReviveShardCost)));
        }
        else
        {
            rows.Add(new MenuRow(NoFallenRowText, Dim: true)); // navigation skips it
        }

        rows.Add(new MenuRow(PriestRowText));               // talk row — pushes DialogScene("priest")
        rows.Add(new MenuRow(CursesRowText, Dim: true));
        rows.Add(new MenuRow(BlessingsRowText, Dim: true));

        _list.Rows = rows;
    }

    /// <summary>
    /// Row 0 revives; row 1 pushes the Priest talk row. Dim rows never
    /// activate, so with nobody fallen the selection lands on row 1.
    /// </summary>
    private void OnListActivated(int index)
    {
        if (!_acceptActivations)
        {
            return;
        }

        if (index == 0)
        {
            Revive();
        }
        else if (index == 1)
        {
            PushTalk("priest");
        }
    }

    /// <summary>
    /// Pushes <see cref="DialogScene"/> and raises the resume-resync flag
    /// (the dialog's pop Esc may still be held on the pop frame).
    /// </summary>
    /// <param name="npcId">The talked-to NPC's engine registry key.</param>
    private void PushTalk(string npcId)
    {
        _host.PushScene(new DialogScene(_host, npcId, TownChrome.LocationArtPath("cathedral")));
        _resumeResync = true;
    }

    /// <summary>
    /// Revives the first fallen active member (half MaxHp rounded up, Tp
    /// untouched). Rejections throw before any record is built, so Commit
    /// toasts the domain message and state stays untouched.
    /// </summary>
    private void Revive()
    {
        Character? fallen = FirstFallen();
        if (fallen is null)
        {
            return; // defensive — the row is dim when nobody is fallen
        }

        string id = fallen.Id;
        string name = fallen.Name;
        PartyFile party = _party;
        InventoryFile inv = _inventory;

        Commit(Loc.Format("Cathedral_RevivedToast", name), () =>
        {
            (PartyFile revived, InventoryFile paid) = TownServices.Revive(party, inv, id);

            _party = revived;
            _inventory = paid;

            TownState state = _host.TownState;
            state.Party = revived;
            state.Inventory = paid;
        });
    }

    /// <summary>
    /// Runs the pure op, then Autosaves (an additive trigger beyond §5.2),
    /// rebuilds the rows and toasts. A rejected op throws before any
    /// assignment, so the domain message is toasted and state is untouched.
    /// </summary>
    private void Commit(string successMessage, Action op)
    {
        try
        {
            op();
            _host.Autosave();
            RebuildRows();
            _toasts.Add(successMessage);
        }
        catch (InvalidOperationException ex)
        {
            _toasts.Add(ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            _toasts.Add(ex.Message);
        }
    }

    /// <summary>
    /// The first fallen (Hp ≤ 0) member of the ACTIVE list, or null.
    /// Reserves are not searched.
    /// </summary>
    private Character? FirstFallen()
    {
        foreach (Character member in _party.Active)
        {
            if (member.Hp <= 0)
            {
                return member;
            }
        }

        return null;
    }

    /// <summary>
    /// Max HP/TP via <see cref="Progression.Derive"/>, or null when the
    /// catalog rejects the member's class/equipment id (row degrades to "—").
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

    /// <summary>One centered text line at <paramref name="y"/>.</summary>
    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}