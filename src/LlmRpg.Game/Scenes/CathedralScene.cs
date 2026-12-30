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

// M2 T5.3 + M3 T3.5 — the Holy Cathedral (spec A.4 §7's cathedral row;
// D1/D6/D7): the scene town pushes on the Holy Cathedral row (T4.1's
// routing seam — T5.3 swapped case HolyCathedral's arrival-milestone toast
// for this push). The party-status + revive screen: a DRAWN active-party
// status band (one row per active member — HP/TP, fallen members flagged
// "FALLEN") over the action MenuList — the revive row (D7), the Priest
// TALK row (T3.5 — §7's cathedral NPC; Enter pushes T3.3's DialogScene),
// the two disabled placeholder rows (D6), the toast band and the hint
// strip. Every successful revive replaces TownState records and fires the
// host's Autosave() (the card's rule — an ADDITIVE trigger beyond §5.2's
// literal list; see Commit); a rejected op toasts the domain's own message
// and leaves the state untouched (the pure op throws BEFORE any record is
// built).
//
// WIDGET STRUCTURE (judgment call — the card leaves it open: "a drawn
// status section + a MenuList of [revive, curses, blessings]; or a unified
// list"): the card's "active-party list with status" is a DRAWN section
// (the PartyBar row shape — "{name}  HP {hp}/{max}  TP {tp}/{max}") over a
// separate MenuList of the action rows (T3.5's set adds the Priest talk
// row); the status rows are INFORMATIONAL (not selectable — the revive
// affordance is the menu's first row, so a unified list would need dim
// status rows carrying no state).
// The max pools come from the GUARDED Progression.Derive pattern (the
// PartyBar.TryDerivePools / StatusScene.TryDerive precedent): a corrupt
// roster (an unknown class/equipment id) degrades the row's maxes to "—"
// instead of throwing from the draw loop. Fallen rows (Hp ≤ 0) render in
// Gold (SelectionTextColor — the flag's signal color in this palette) with
// the " — FALLEN" suffix (the card's flag). The band is sized in the ctor
// for the loaded roster — the active count CANNOT change while this scene
// is on top (no recruit/dismiss here; only the TOP scene receives input),
// and a revive changes Hp values, never the count.
//
// REVIVE (D7 — the "which member" judgment call): "Revive — {shards}
// shards" ({shards} = TownServices.ReviveShardCost, read LIVE — never
// hardcoded) charges that many amber shards and restores the member to
// HALF of its Derive MaxHp, rounded UP (the card-pinned ReviveHealDivisor;
// Tp untouched). With SEVERAL fallen members the row revives the FIRST
// fallen member in active-list order — one press per member, the rows
// rebuild after each revive (the card leaves the choice open; the
// alternative — selecting among the party rows — would make the status
// band selectable, which this structure deliberately keeps informational).
// M2 HAS NO COMBAT, so no member is ever fallen in practice: the dim "no
// fallen members" row is what the orchestrator's smoke renders, and the
// revive happy path is covered by T2.1's headless suite (the
// TownServicesTests). When nobody is fallen the revive row is DIM (the
// card's rule — navigation skips it); T3.5 stops the menu from being fully
// dim — the Priest talk row is enabled, so FirstSelectable lands on it
// (the T3.4 castle precedent: the born gate is now MEANINGFUL — it
// prevents the town's held Enter from phantom-activating the talk row on
// frame 1).
//
// DISABLED ROWS (D6): "Remove curses — arrives with the status-effect
// system" and "Blessings — arrives with the buff system" — Dim: true
// (never activate; each row NAMES its arrival milestone, the card's exact
// strings — GuildScene's locked-entry precedent).
//
// TALK ROWS (T3.5 — §7's cathedral NPC column: "Priest (hints, blessings
// lore)"): "Priest" → Enter pushes DialogScene(host, "priest") (D6's
// roster id; T3.3's ctor guards the id against TownGame.Roster). The row
// sits after the revive / dim "no fallen members" row (the T3.4 tavern
// precedent's order: service row, then talk row, then the dim rows). The
// row label is the ROLE (no em-dash hint — the NPC's name/role shows
// inside DialogScene's portrait, D15; the T3.4 tavern precedent).
//
// FLAVOR (D1): the priest line stays as scene dressing ("The priest
// nods." — T3.5 dropped the stale "(Conversation arrives in M3.)"
// parenthetical: the conversation ARRIVES here, via the talk row; the
// line must not claim it is absent).
//
// HEADERBAR (judgment call — the card recommends it for consistency): the
// revive costs amber shards, so the shards readout is relevant; Meta is
// read for the header's day/time segment (the card's "Meta is not required"
// note covers the OPS — the revive reads Party+Inventory only — but
// HeaderBar cannot omit day/time, so Meta is guarded too; a stale "Day 1"
// would be a lie).
//
// ESC (judgment call — documented): the card lists NO "Leave" row for the
// cathedral (the inn's card does); the Escape edge is the exit — it pops
// the host's scene stack (TownGame.PopScene) back to the town hub, and the
// scene never exits the game (ExitRequested is always false). Town's
// resume-resync flag (raised by TownScene's push of this scene — the T4.2
// lesson) covers the pop frame's held key on the town side.
//
// INPUT CONTRACT (the phase-4/5 shared set): the MenuList owns Up/Down/
// Enter (its per-instance edge bookkeeping + the Activated event); the Esc
// edge is the scene's (UiKit.JustPressed — a held key fires once).
// BORN-MID-FLOW GATE: the Enter that pushed this scene is likely STILL
// HELD on the first fed frame (town's handler pushes mid-frame), and
// MenuList has no born seeding — that held Enter would read as a fresh
// activation edge, so the first frame's activation is dropped
// (_acceptActivations; frame 2+ accepts). SINGLE-MODE SCENE — no
// _frameMode-style frame-STARTING gate (the GuildScene/ShopScene
// multi-mode discipline): there is exactly ONE activatable widget, so no
// widget switch can interleave with an activation; the born gate alone is
// sufficient.
//
// THREADING CONTRACT (Game1 / reuse map §4): the ctor reads NO files —
// TownState is already loaded (the title's create/load filled all five
// fields; the ctor guards Meta/Party/Inventory EXPLICITLY with a loud
// named-field InvalidOperationException — a null is a host bug, not player
// input, the GuildScene/ShopScene convention). Update/Draw touch
// render-thread state only; the ONE file-IO call is the per-op Autosave()
// on an explicit action (the POC-2 synchronous-save precedent — never per
// frame). Progression.Derive in the status band is a pure function of the
// record (the PartyBar precedent — no file IO, threading-contract clean).
//
// LAYOUT (1024×600, Margin 16 — the card's guidance): header band
// (HeaderBar — 36 px, TownScene/ShopScene's precedent) → the centered title
// line ("Holy Cathedral", §7's location name) → the priest flavor line (D1
// dressing, the GuildScene title-beat shape) → the status label + the
// member rows (sized to the loaded roster) → the action MenuList → the
// toast band (stacks upward above the hint line; ToastRows=2 so a full
// stack cannot reach the menu's last rows — M2 toasts never expire) → the
// bottom-anchored hint strip. The bands/positions are computed in the ctor
// from the font's LineSpacing (the degraded fallback when the host font
// failed to load — Draw degrades to a cleared screen anyway).

/// <summary>
/// M2 T5.3 + M3 T3.5 — the Holy Cathedral (spec §7's cathedral row / A.4):
/// the scene town's routing seam pushes on the Holy Cathedral row. A drawn
/// active-party status band (per-member HP/TP, fallen members flagged
/// "FALLEN" — the max pools via the guarded <see
/// cref="Progression.Derive"/> pattern, degrading to "—" on a corrupt
/// roster) over the action <see cref="MenuList"/> — the revive row (D7: a
/// shard cost per fallen member, the first fallen member revived per
/// activation; dim "no fallen members" when none is), the Priest talk row
/// (T3.5 — Enter pushes <see cref="DialogScene"/>) and the two disabled
/// placeholder rows (D6 — each naming its arrival milestone), under the §7
/// title line + the D1 priest flavor beat, with a live HeaderBar (the shard
/// readout the revive costs are relevant). Every successful revive replaces
/// <see cref="TownState"/> records and fires <see cref="TownGame.Autosave"/>
/// (an ADDITIVE trigger beyond §5.2's literal list — see Commit); a
/// rejected op toasts the domain's own message and leaves the state
/// untouched. Esc pops back to town — the scene never exits the game.
/// </summary>
/// <remarks>
/// <para>
/// The scene requires a fully loaded TownState (the title's all-or-nothing
/// create/load fills all five fields before town pushes); the ctor guards
/// the three records it reads (Meta for the HeaderBar's day/time segment,
/// Party behind the status band + the revive op, Inventory behind the
/// revive shard cost + the HeaderBar's currency readout) EXPLICITLY — a
/// null fails loudly with a named-field message instead of a bare
/// NullReferenceException (a null is a host bug, not player input — the
/// GuildScene convention). The priest line is D1 dressing (the
/// conversation arrives via the talk row — T3.5).
/// </para>
/// </remarks>
public sealed class CathedralScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — Margin = Game1's text margin convention (the card).
    private const int Margin = 16;
    private const int HeaderHeight = 36; // the header band (TownScene/ShopScene's precedent)
    private const int HeaderGap = 8;     // gap: header band → the title line
    private const int TitleGap = 4;      // gap: the title line → the flavor line
    private const int FlavorGap = 12;    // gap: the flavor line → the status label
    private const int LabelGap = 4;      // gap: the status label → the first member row
    private const int MenuGap = 12;      // gap: the status band → the action menu
    private const int ToastRows = 2;     // the toast band's row budget (TownScene's precedent)
    private const int ToastGap = 8;      // gap: the toast band ↔ the hint line / the menu's bottom

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the dressing title (§7's location name), the D1 priest flavor
    // line (T3.5 dropped the stale "(Conversation arrives in M3.)"
    // parenthetical — the conversation arrives via the talk row), the
    // status label (GuildScene's column-label vocabulary), the fallen flag
    // suffix (the card's "FALLEN" flag — the em dash IS in the font's
    // regions), the dim "no fallen members" row (the card's suggested
    // wording, lowercase like GuildScene's "no eligible class" /
    // ShopScene's "nothing to sell"), the TALK row label (T3.5 — §7's
    // cathedral NPC; the ROLE is the label's primary text, the NPC's
    // name/role shows inside DialogScene's portrait (D15) — judgment call:
    // no em-dash hint), the two D6 disabled rows (the card's exact strings
    // — each naming its arrival milestone) and the hint. The keys are
    // named by WORD in the hint (the arrows ↑/↓ and → are NOT inside the
    // Dialogue font's regions; "·" and the em dash are).
    private static string TitleText => ThemePackRegistry.Current.Town.Location("cathedral").Label;
    private static string FlavorText => ThemePackRegistry.Current.Town.Location("cathedral").Flavor;
    private static string StatusLabel => Loc.Get("Cathedral_StatusLabel");
    private static string FallenFlag => Loc.Get("Cathedral_FallenFlag");
    private static string NoFallenRowText => Loc.Get("Cathedral_NoFallenRow");
    private static string PriestRowText => Loc.Get("Cathedral_PriestRow");
    private static string CursesRowText => Loc.Get("Cathedral_CursesRow");
    private static string BlessingsRowText => Loc.Get("Cathedral_BlessingsRow");
    private static string HintText => Loc.Get("Cathedral_Hint");

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly TownGame _host;

    // The loaded records — guarded in the ctor (a null is a host bug) and
    // REPLACED on every committed revive (the pure op returns NEW records;
    // nothing else mutates TownState while this scene owns the frame). The
    // cache IS the live state: every mutation goes through Commit, which
    // updates the cache AND TownState (the RefreshHeader doc). Meta is read
    // ONLY for the HeaderBar's day/time segment (the revive op needs
    // Party+Inventory — the card's "Meta is not required" note).
    private CampaignMeta _meta;
    private PartyFile _party;
    private InventoryFile _inventory;

    // The ctor-computed layout anchors (the TownScene precedent): _band =
    // one text row's height; _titleY/_flavorY = the title's / the flavor
    // line's y; _statusLabelY = the status label's y; _statusY = the first
    // member row's y; _menuY = the action menu's y.
    private readonly int _band;
    private readonly int _titleY;
    private readonly int _flavorY;
    private readonly int _statusLabelY;
    private readonly int _statusY;
    private readonly int _menuY;

    // The T3.2 widgets — the card's list. The HeaderBar is refreshed every
    // frame (RefreshHeader — ShopScene's precedent); the MenuList carries
    // the revive row + the Priest talk row + the two dim placeholder rows
    // (rebuilt after every committed revive — the revive row's dim/active
    // state follows the fallen members).
    private readonly HeaderBar _header;
    private readonly MenuList _list;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    // The born-mid-flow activation gate (the input contract above): the
    // first fed frame drops every activation (the town Enter is likely
    // still held), frame 2+ accepts.
    private bool _acceptActivations;

    // The scene-level edge bookkeeping for Esc (the list owns its own
    // Up/Down/Enter edges — the JustPressed pattern, a held key fires once).
    private KeyboardState _previousKeyboard = new();

    // The resume resync (the TownScene.PushTownScene precedent, on the
    // location-scene side): the talk row PUSHES DialogScene and this
    // scene's Esc bookkeeping freezes while the dialog is on top — the
    // dialog's pop key (Esc) may still be held on the pop frame, reading
    // as a fresh Esc edge against the frozen bookkeeping and popping this
    // scene one level too soon (the T3.4 smoke's phantom double-pop: ONE
    // Esc walked dialog → cathedral → town, and the player's NEXT Esc then
    // autosaved + exited town). Raised on the talk-row push (PushTalk);
    // the consumer is the top of Update.
    private bool _resumeResync;

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// Always false — the scene NEVER exits the game (the card: Esc → town).
    /// The Escape edge pops the host's scene stack
    /// (<see cref="TownGame.PopScene"/>) back to the town hub (the card
    /// lists NO "Leave" row for the cathedral — Esc is the exit; the
    /// judgment call is documented in the file header); town's
    /// resume-resync flag (raised by TownScene's push of this scene — the
    /// T4.2 lesson) covers the pop frame's held key on the town side.
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (Meta
    /// behind the HeaderBar's day/time segment, Party behind the status
    /// band + the revive op, Inventory behind the revive shard cost + the
    /// HeaderBar's currency readout), <see cref="TownGame.Autosave"/> (the
    /// per-op trigger — the card's rule), <see cref="TownGame.PopScene"/>
    /// (the Esc → town transition) and the internal Batch/Font render
    /// accessors. REQUIREMENT: the host's TownState is fully loaded (the
    /// title's all-or-nothing create/load fills all five fields before town
    /// pushes). The ctor guards the three records it reads EXPLICITLY: a
    /// null fails loudly with a named-field <see
    /// cref="InvalidOperationException"/> (a host bug, not player input —
    /// the GuildScene convention), never a bare NullReferenceException from
    /// the status band build.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not fully loaded (a null Meta/Party/
    /// Inventory — unreachable via town's push path; a host bug).
    /// </exception>
    public CathedralScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // The explicit null guards (the card's rule — the GuildScene/
        // ShopScene/TownScene convention): town pushes this scene only with
        // a campaign loaded, so a null here fails LOUDLY with a named-field
        // message instead of a bare NullReferenceException from the status
        // band build (or from the HeaderBar's initial values). NOT
        // TitleScene's degrade-gracefully style: that style guards corrupt
        // PLAYER-editable saves; fabricating default meta/party/inventory
        // here would INVENT data (a false roster) and hide the host bug.
        _meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes CathedralScene (a host bug, not player input).");
        _party = host.TownState.Party
            ?? throw new InvalidOperationException(
                "TownState.Party is null — the host must load a campaign before town pushes CathedralScene (a host bug, not player input).");
        _inventory = host.TownState.Inventory
            ?? throw new InvalidOperationException(
                "TownState.Inventory is null — the host must load a campaign before town pushes CathedralScene (a host bug, not player input).");

        // The band sizing (the TownScene precedent): one LineSpacing+2 row;
        // the font measures the line, the degraded fallback only when the
        // host font failed to load.
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        _titleY = Margin + HeaderHeight + HeaderGap;
        _flavorY = _titleY + _band + TitleGap;
        _statusLabelY = _flavorY + _band + FlavorGap;
        _statusY = _statusLabelY + _band + LabelGap;

        // The toast band stacks UPWARD from its bottom edge (ToastStack's
        // render rule — the band's top edge is decorative): the bottom edge
        // sits above the hint line (Bottom − LineSpacing), and the band's
        // row budget (ToastRows) caps the stack so a full stack (M2 toasts
        // never expire) cannot reach the menu's last rows.
        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        // The status band is sized for the LOADED roster (the count cannot
        // change while this scene is on top — the file header); the menu
        // gets what's left down to the toast band (the §8.1 6-active cap
        // plus the four action rows fit the budgeted viewport; a
        // hand-edited roster beyond the cap degrades — the menu clips to
        // its bounds and the status rows draw past the band — the scene
        // never crashes, and PartyOps enforces the cap for everything the
        // game itself does).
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

        RebuildRows(); // the ctor's initial rows (the revive row follows the loaded roster's fallen state)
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

        _cardArt = HeroCardArt.Load(_host.Assets);
        _backdrop = TownChrome.LoadLocation(_host.Assets, "cathedral");
    }

    /// <summary>
    /// One frame of scene logic — no file IO except the per-op Autosave()
    /// on an explicit action (the threading contract in the file header).
    /// The HeaderBar refreshes from the cached records every frame (the
    /// documented choice in <see cref="RefreshHeader"/>); the list takes the
    /// frame's keyboard (the ONE input widget); the Esc edge is the scene's
    /// (JustPressed — a held key fires once).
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

        // The ONE input widget — fed every frame (its per-instance edge
        // bookkeeping stays fresh, so a key held across a committed revive
        // cannot phantom-activate).
        _list.Update(keyboard);

        _acceptActivations = true; // frame 2+ accepts — the born-mid-flow gate (the file header)

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            _host.PopScene(); // Esc → town (the card — the scene never exits the game)
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// One frame of scene rendering — clear + the header band + the centered
    /// title + the flavor line + the status band + the action menu + the
    /// hint + the toasts, ONE Begin/End per frame (the POC-2 pattern).
    /// Mirrors Game1's font degradation: no font → cleared screen, no text
    /// (the failure was logged once in the host's LoadContent). No file IO
    /// (Progression.Derive in the status band is a pure function of the
    /// record — the PartyBar precedent).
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

        // The title beat (the GuildScene shape): §7's location name, then
        // the D1 priest flavor line under it (scene dressing — the
        // conversation arrives via the talk row, T3.5).
        DrawCentered(ctx, TitleText, _titleY, UiKit.PrimaryTextColor);
        DrawCentered(ctx, FlavorText, _flavorY, UiKit.DetailTextColor);

        DrawStatus(ctx);
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _list.Bounds);
        _list.Draw(ctx);
        _hint.Draw(ctx);
        _toasts.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// Refreshes the HeaderBar from the scene's CACHED records — called
    /// every frame from Update. Documented judgment call: every state
    /// mutation while this scene is on top goes through <see
    /// cref="Commit"/>, which updates the cache AND TownState, so the cache
    /// IS the live state — reading it keeps the header consistent with the
    /// status band's source (the same _party/_inventory; ShopScene's
    /// live-read precedent exists for the same reason, and either source is
    /// identical here). The ctor guards Meta/Inventory and nothing nulls
    /// them while this scene is on top.
    /// </summary>
    private void RefreshHeader()
    {
        _header.Day = _meta.Day;
        _header.Time = _meta.Time;
        _header.Gold = _inventory.Gold;
        _header.AmberShards = _inventory.AmberShards;
    }

    /// <summary>
    /// The status band — the "Active party" label (Gray, the GuildScene
    /// column-label precedent) + one row per ACTIVE member, drawn text-only
    /// (no band fill — the menu's selection band carries the interactive
    /// signal). Row shape: "{name}  HP {hp}/{max}  TP {tp}/{max}" (the
    /// PartyBar row shape); the max pools come from the GUARDED
    /// <see cref="TryDerivePools"/> — a corrupt roster degrades the maxes
    /// to "—" instead of throwing from the draw loop. A FALLEN member
    /// (Hp ≤ 0 — the card's flag) carries the " — FALLEN" suffix and
    /// renders in Gold (SelectionTextColor — the flag's signal color in
    /// this palette); normal rows render in GhostWhite (the PartyBar row
    /// color — the band is informational, not interactive).
    /// </summary>
    private void DrawStatus(UiRenderContext ctx)
    {
        ctx.Batch.DrawString(ctx.Font, StatusLabel, new Vector2(Margin, _statusLabelY), UiKit.DetailTextColor);

        float y = _statusY;

        foreach (Character member in _party.Active)
        {
            (int MaxHp, int MaxTp)? pools = TryDerivePools(member);
            bool fallen = member.Hp <= 0;

            string row = pools is not null
                ? Loc.Format("Cathedral_StatusRow", member.Name, member.Hp, pools.Value.MaxHp, member.Tp, pools.Value.MaxTp)
                : Loc.Format("Cathedral_StatusRowNoMax", member.Name, member.Hp, member.Tp); // unknown class/equipment id (the guarded degrade)

            if (fallen)
            {
                row += FallenFlag;
            }

            Color color = fallen ? UiKit.SelectionTextColor : UiKit.PrimaryTextColor;
            ctx.Batch.DrawString(ctx.Font, row, new Vector2(Margin, y), color);
            y += _band;
        }
    }

    /// <summary>
    /// Rebuilds the action rows from the loaded roster (the ctor + after
    /// every committed revive — the fallen state moved): row 0 is the revive
    /// row — "Revive — {shards} shards" with <see
    /// cref="TownServices.ReviveShardCost"/> read LIVE (the tunable — never
    /// hardcoded, the card's rule) when a member is fallen, or the DIM
    /// "no fallen members" row when none is (the card's rule — navigation
    /// skips it); row 1 is the Priest TALK row (T3.5 — enabled; Enter
    /// pushes <see cref="DialogScene"/>), rows 2–3 are the D6 disabled
    /// placeholders (Dim: true — never activate; each names its arrival
    /// milestone). The Rows setter silently revalidates the selection —
    /// after the last revive row 0 turns dim and the revalidation lands the
    /// selection on row 1 (the Priest talk row — the first selectable row).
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
            rows.Add(new MenuRow(NoFallenRowText, Dim: true)); // navigation skips it (the card's rule)
        }

        rows.Add(new MenuRow(PriestRowText));               // T3.5 talk row — pushes DialogScene("priest")
        rows.Add(new MenuRow(CursesRowText, Dim: true));    // D6 — names its arrival milestone
        rows.Add(new MenuRow(BlessingsRowText, Dim: true)); // D6 — names its arrival milestone

        _list.Rows = rows;
    }

    /// <summary>
    /// Enter on the list (born-gate gated — the input contract in the file
    /// header): row 0 is the revive row and row 1 is the Priest TALK row
    /// (T3.5 — pushes <see cref="DialogScene"/>); rows 2–3 are dim and
    /// MenuList never activates a dim row, and when no member is fallen row
    /// 0 is dim too, so the selection lands on row 1 (the Priest row —
    /// FirstSelectable). <see cref="Revive"/> re-checks the fallen state
    /// defensively.
    /// </summary>
    private void OnListActivated(int index)
    {
        if (!_acceptActivations)
        {
            return; // the born-mid-flow gate (the file header)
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
    /// Pushes <see cref="DialogScene"/> AND raises the resume-resync flag —
    /// the talk-row push goes through here (the TownScene.PushTownScene
    /// precedent, location-scene side): the dialog's pop key (Esc) may
    /// still be held on the pop frame, and this scene's Esc bookkeeping
    /// froze while the dialog was on top — without the resync that held
    /// key reads as a fresh Esc edge and pops this scene one level too
    /// soon (the T3.4 smoke's phantom double-pop: ONE Esc walked dialog →
    /// cathedral → town, and the player's next Esc then autosaved + exited
    /// town). The flag's consumer is the top of Update (the resume-frame
    /// resync — see the field doc).
    /// </summary>
    /// <param name="npcId">
    /// The talked-to NPC's engine registry key (§7's cathedral row; D6's
    /// roster id — T3.3's ctor guards the id against the roster).
    /// </param>
    private void PushTalk(string npcId)
    {
        _host.PushScene(new DialogScene(_host, npcId, TownChrome.LocationArtPath("cathedral")));
        _resumeResync = true; // the pop frame resyncs (the field doc)
    }

    /// <summary>
    /// The revive op — <see cref="TownServices.Revive"/> (D7): revives the
    /// FIRST fallen (Hp ≤ 0) member of the ACTIVE list (the file header's
    /// judgment call) for <see cref="TownServices.ReviveShardCost"/> amber
    /// shards, restoring it to HALF of its Derive MaxHp rounded up (Tp
    /// untouched). Insufficient shards throw InvalidOperationException
    /// BEFORE any record is built (the message names the held amount —
    /// SpendShards' rule) → the Commit toasts it and the state is untouched
    /// (a reserve id / a corrupt roster throw KeyNotFoundException the same
    /// way — structurally unreachable from this row's target, which is
    /// always an active member).
    /// </summary>
    private void Revive()
    {
        Character? fallen = FirstFallen();
        if (fallen is null)
        {
            return; // defensive — the row is dim when nobody is fallen (MenuList never activates a dim row)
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
    /// Runs one cathedral revive and commits it: the op lambda runs the
    /// PURE domain op and assigns the NEW records (Party+Inventory) to
    /// TownState AND the scene's cache; this helper then fires
    /// <see cref="TownGame.Autosave"/>, rebuilds the rows (the revive row's
    /// dim/active state follows the fallen members) and toasts the success
    /// message.
    ///
    /// EVERY successful revive also autosaves — the card's rule. NOTE the
    /// trigger site: the revive is an ADDITIVE trigger beyond §5.2's
    /// listed set (mirroring GuildScene's phrasing), and this per-op call
    /// is that trigger (an explicit action — the POC-2 synchronous-save
    /// precedent, never per frame); T6.1's card audits the trigger set and
    /// verifies this wiring.
    ///
    /// A REJECTED op throws BEFORE any record is built (the pure op's
    /// all-or-nothing convention — it runs before the lambda's assignments),
    /// so the toast carries the domain's own message and the state is
    /// untouched — the caller keeps its rows/selection. Exceptions caught
    /// (TownServices.Revive's documented throws, minus ArgumentNullException
    /// — a null argument is a host bug that fails loudly):
    /// InvalidOperationException (insufficient shards — SpendShards' rule,
    /// the message names the held amount; OR a member that is not fallen —
    /// structurally unreachable, the target is re-checked every activation)
    /// and KeyNotFoundException (an id that is not an active member —
    /// structurally unreachable from this row's target — OR a corrupt
    /// roster; Progression.Derive's catalog exception propagates).
    /// </summary>
    /// <param name="successMessage">
    /// The toast added on commit (the judgment-call copy — the GuildScene
    /// "{name} ..." verb-first convention).
    /// </param>
    /// <param name="op">
    /// The op lambda: the pure op + the record assignments (it throws
    /// BEFORE any assignment on a rejection — the state stays untouched).
    /// </param>
    private void Commit(string successMessage, Action op)
    {
        try
        {
            op();
            _host.Autosave(); // the per-op trigger (the doc above) — an explicit action, never per frame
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
    /// The first fallen (Hp ≤ 0) member of the ACTIVE list in list order,
    /// or null when none is — the revive row's target (the file header's
    /// judgment call: "which member when several are fallen"; M2 has NO
    /// combat, so this is null in practice and the dim "no fallen members"
    /// row renders instead — the happy path is covered by T2.1's suite).
    /// Reserves are NOT searched (the cathedral revives active members
    /// only — TownServices.Revive's contract).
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
    /// The member's max HP/TP pools via <see cref="Progression.Derive"/>
    /// (D6 — computed, never persisted), or null when the catalog rejects
    /// the member's class/equipment id (KeyNotFoundException — the status
    /// row degrades to "—" instead of throwing from the draw loop; the
    /// PartyBar.TryDerivePools / StatusScene.TryDerive guarded pattern).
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

    /// <summary>One centered text line at <paramref name="y"/> (the
    /// GuildScene title-beat shape — the centering is TitleScene's).</summary>
    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}