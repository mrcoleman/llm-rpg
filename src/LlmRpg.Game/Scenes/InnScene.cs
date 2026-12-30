using LlmRpg.Core.Themes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Town;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// M2 T5.3 + M3 T3.5 — the Sunlit Inn (spec A.4 §7's inn row; D1/D6/D7/
// D8/D13): the scene town pushes on the Sunlit Inn row (T4.1's routing
// seam — T5.3 swapped case SunlitInn's arrival-milestone toast for this
// push). A FLAT service menu (the simpler of this card's pair): the Rest /
// Eat rows + the TWO talk rows (T3.5 — §7's Innkeeper / Inn patron, the
// rumor-giver; each Enter pushes T3.3's DialogScene) + the Leave row on ONE
// MenuList, under the scene's title line + the innkeeper flavor beat, with
// a live HeaderBar making the day/gold the rows reference live (a judgment
// call — the card does not require it; see the layout note below). Every
// successful op replaces TownState records and fires the host's Autosave()
// (the card's rule — §5.2's "inn rest" trigger lands HERE; eat is an
// ADDITIVE trigger beyond §5.2's literal list; see Commit);
// a rejected op toasts the domain's own message and leaves the state
// untouched (the pure ops throw BEFORE any record is built).
//
// REST (D8/D13): "Rest — full HP/TP, next morning (Day {d} => {d+1})" —
// TownServices.Rest heals EVERY member (active AND guild reserves) to its
// Progression.Derive MaxHp/MaxTp and advances the clock to the NEXT morning
// (Day + 1 — D13's ONE advance rule, from ANY input clock state). Rest is
// FREE (§7 lists no cost — D8; no inventory is involved). The rows rebuild
// after the commit, so the day label moves with the clock ("Day 1 => 2"
// becomes "Day 2 => 3").
//
// EAT (D6 placeholder — the buff system is deferred): "Eat — small refresh,
// {gold} gold" — TownServices.Eat charges TownServices.EatGoldCost gold and
// gives EVERY ACTIVE member the small instant restore (+EatRestorePercent%
// of its Derive MaxHp/MaxTp, floor rounding, capped at the maxima; the
// reserves are untouched). Insufficient gold → the domain's own message
// ("Cannot spend {n} gold…", naming the held amount) toasts and nothing is
// charged.
//
// TALK ROWS (T3.5 — §7's inn NPC column: "Innkeeper, patrons,
// rumor-givers (side quests, rumors)"): "Innkeeper" / "Inn patron" → each
// Enter pushes DialogScene(host, npcId) with the engine registry key
// (innkeeper / inn_patron — D6's roster ids; T3.3's ctor guards the id
// against TownGame.Roster). D7: the rumor topic lives INSIDE
// DialogScene's topic menu, never a scene row. The row label is the ROLE
// (no em-dash hint — the NPC's name/role shows inside DialogScene's
// portrait, D15; the T3.4 tavern precedent). Order (the T3.4 tavern
// precedent): service rows, then talk rows, then the explicit Leave row
// last.
//
// GLYPH DEVIATION (the T5.2 precedent): the card's rest-row format uses
// "→" — the Dialogue font's CharacterRegions do NOT include arrows (the
// TownScene/GuildScene glyph notes), so the row carries the ASCII "=>"
// instead (ShopScene's documented precedent): "…(Day {d} => {d+1})". The
// "—" (em dash) and "·" glyphs ARE in the font's regions — used verbatim;
// a "?" never renders.
//
// FLAVOR (D1): the innkeeper line stays as scene dressing ("The innkeeper
// nods." — T3.5 dropped the stale "(Conversation arrives in M3.)"
// parenthetical: the conversation ARRIVES here, via the talk rows; the
// line must not claim it is absent).
//
// LEAVE + ESC (judgment call — documented): the card lists a "Leave" row
// explicitly; BOTH the Leave row and the Escape edge pop the host's scene
// stack (TownGame.PopScene) back to the town hub — the scene never exits
// the game (ExitRequested is always false). Town's resume-resync flag
// (raised by TownScene's push of this scene — the T4.2 lesson) covers the
// pop frame's held key on the town side; on return, town's header/party bar
// update via TownScene.RefreshTownState (T5.1 — the rested day + healed
// roster show there; this scene only assigns the new records).
//
// INPUT CONTRACT (the phase-4/5 shared set): the MenuList owns Up/Down/
// Enter (its per-instance edge bookkeeping + the Activated event); the Esc
// edge is the scene's (UiKit.JustPressed — a held key fires once).
// BORN-MID-FLOW GATE: the Enter that pushed this scene is likely STILL
// HELD on the first fed frame (town's handler pushes mid-frame), and
// MenuList has no born seeding — that held Enter would read as a fresh
// activation edge and phantom-activate row 0 (Rest!), so the first frame's
// activation is dropped (_acceptActivations; frame 2+ accepts).
// SINGLE-MODE SCENE — no _frameMode-style frame-STARTING gate (the
// GuildScene/ShopScene multi-mode discipline): there is exactly ONE
// activatable widget, so no widget switch can interleave with an
// activation; the born gate alone is sufficient.
//
// THREADING CONTRACT (Game1 / reuse map §4): the ctor reads NO files —
// TownState is already loaded (the title's create/load filled all five
// fields; the ctor guards Meta/Party/Inventory EXPLICITLY with a loud
// named-field InvalidOperationException — a null is a host bug, not player
// input, the GuildScene/ShopScene convention). Update/Draw touch
// render-thread state only; the ONE file-IO call is the per-op Autosave()
// on an explicit action (the POC-2 synchronous-save precedent — never per
// frame).
//
// LAYOUT (1024×600, Margin 16 — the card's guidance): header band
// (HeaderBar — 36 px, TownScene/ShopScene's precedent) → the centered title
// line ("Sunlit Inn", §7's location name) → the innkeeper flavor line (D1
// dressing, the GuildScene title-beat shape) → the service MenuList →
// the toast band (stacks upward above the hint line; ToastRows=2 so a full
// stack cannot reach the menu's last rows — M2 toasts never expire) → the
// bottom-anchored hint strip. The band/line positions are computed in the
// ctor from the font's LineSpacing (the degraded fallback when the host
// font failed to load — Draw degrades to a cleared screen anyway).

/// <summary>
/// M2 T5.3 + M3 T3.5 — the Sunlit Inn (spec §7's inn row / A.4): the scene
/// town's routing seam pushes on the Sunlit Inn row. A flat service menu —
/// Rest (D8/D13: full HP/TP for the whole roster, the next morning, free),
/// Eat (D6 placeholder: a small restore for a gold cost), the two talk rows
/// (T3.5 — §7's Innkeeper / Inn patron, the rumor-giver; each Enter pushes
/// <see cref="DialogScene"/>) and the card's explicit "Leave" row — under
/// the §7 title line + the D1 innkeeper flavor beat, with a live HeaderBar
/// (the day/gold the rows reference are live). Every successful op
/// replaces <see cref="TownState"/> records and fires
/// <see cref="TownGame.Autosave"/> (§5.2's "inn rest" trigger call site;
/// eat is ADDITIVE beyond the literal list — see Commit); a rejected op
/// toasts the domain's own message and leaves the state untouched. Esc
/// (and the Leave row) pop back to town — the scene never exits the game.
/// </summary>
/// <remarks>
/// <para>
/// The scene requires a fully loaded TownState (the title's all-or-nothing
/// create/load fills all five fields before town pushes); the ctor guards
/// the three records it reads (Meta/Party/Inventory — rest reads
/// Meta+Party, eat reads Party+Inventory, the HeaderBar reads Meta+
/// Inventory) EXPLICITLY — a null fails loudly with a named-field message
/// instead of a bare NullReferenceException (a null is a host bug, not
/// player input — the GuildScene convention). The innkeeper line is D1
/// dressing (the conversation arrives via the talk rows — T3.5).
/// </para>
/// </remarks>
public sealed class InnScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — Margin = Game1's text margin convention (the card).
    private const int Margin = 16;
    private const int HeaderHeight = 36; // the header band (TownScene/ShopScene's precedent)
    private const int HeaderGap = 8;     // gap: header band → the title line
    private const int TitleGap = 4;      // gap: the title line → the flavor line
    private const int FlavorGap = 12;    // gap: the flavor line → the menu
    private const int ToastRows = 2;     // the toast band's row budget (TownScene's precedent)
    private const int ToastGap = 8;      // gap: the toast band ↔ the hint line / the menu's bottom

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the dressing title (§7's location name), the D1 innkeeper
    // flavor line (T3.5 dropped the stale "(Conversation arrives in M3.)"
    // parenthetical — the conversation arrives via the talk rows), the TWO
    // TALK row labels (T3.5 — §7's inn NPCs; the ROLE is the label's
    // primary text, the NPC's name/role shows inside DialogScene's
    // portrait (D15) — judgment call: no em-dash hint), the "Leave" row
    // (the card lists it explicitly), the hint and the two success toasts
    // (judgment calls — the card's suggested wordings, adopted verbatim;
    // the eat cost is already on the row label, so the toast stays short).
    // The keys are named by WORD in the hint (the arrows ↑/↓ and → are NOT
    // inside the Dialogue font's regions; "·" and the em dash are).
    private static string TitleText => ThemePackRegistry.Current.Town.Location("inn").Label;
    private static string FlavorText => ThemePackRegistry.Current.Town.Location("inn").Flavor;
    private static string InnkeeperRowText => Loc.Get("Inn_InnkeeperRow");
    private static string InnPatronRowText => Loc.Get("Inn_InnPatronRow");
    private static string LeaveRowText => Loc.Get("Inn_LeaveRow");
    private static string HintText => Loc.Get("Inn_Hint");
    private static string RestToastText => Loc.Get("Inn_RestToast");
    private static string EatToastText => Loc.Get("Inn_EatToast");

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly TownGame _host;

    // The loaded records — guarded in the ctor (a null is a host bug) and
    // REPLACED on every committed op (the pure ops return NEW records;
    // nothing else mutates TownState while this scene owns the frame). The
    // cache IS the live state: every mutation goes through Commit, which
    // updates the cache AND TownState (the RefreshHeader doc).
    private CampaignMeta _meta;
    private PartyFile _party;
    private InventoryFile _inventory;

    // The ctor-computed layout anchors (the TownScene precedent): _band =
    // one text row's height; _titleY/_flavorY = the title's / the flavor
    // line's y.
    private readonly int _band;
    private readonly int _titleY;
    private readonly int _flavorY;

    // The T3.2 widgets — the card's list. The HeaderBar is refreshed every
    // frame (RefreshHeader — ShopScene's precedent); the MenuList carries
    // the two service rows + the two TALK rows + the Leave row (rebuilt
    // after every committed op — the rest row's day label moves with the
    // clock).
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
    // location-scene side): the talk rows PUSH DialogScene and this
    // scene's Esc bookkeeping freezes while the dialog is on top — the
    // dialog's pop key (Esc) may still be held on the pop frame, reading
    // as a fresh Esc edge against the frozen bookkeeping and popping this
    // scene one level too soon (the T3.4 smoke's phantom double-pop: ONE
    // Esc walked dialog → inn → town, and the player's NEXT Esc then
    // autosaved + exited town). Raised on every talk-row push (PushTalk);
    // the consumer is the top of Update.
    private bool _resumeResync;

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// Always false — the scene NEVER exits the game (the card: Esc → town).
    /// Both the "Leave" row and the Escape edge pop the host's scene stack
    /// (<see cref="TownGame.PopScene"/>) back to the town hub; town's
    /// resume-resync flag (raised by TownScene's push of this scene — the
    /// T4.2 lesson) covers the pop frame's held key on the town side.
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (Meta
    /// behind the HeaderBar's day/time + the rest row's day label, Party
    /// behind the rest/eat ops, Inventory behind the eat cost + the
    /// HeaderBar's currency readout), <see cref="TownGame.Autosave"/> (the
    /// per-op trigger — the card's rule), <see cref="TownGame.PopScene"/>
    /// (the Esc → town transition) and the internal Batch/Font render
    /// accessors. REQUIREMENT: the host's TownState is fully loaded (the
    /// title's all-or-nothing create/load fills all five fields before town
    /// pushes). The ctor guards the three records it reads EXPLICITLY: a
    /// null fails loudly with a named-field <see
    /// cref="InvalidOperationException"/> (a host bug, not player input —
    /// the GuildScene convention), never a bare NullReferenceException from
    /// the row build.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not fully loaded (a null Meta/Party/
    /// Inventory — unreachable via town's push path; a host bug).
    /// </exception>
    public InnScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // The explicit null guards (the card's rule — the GuildScene/
        // ShopScene/TownScene convention): town pushes this scene only with
        // a campaign loaded, so a null here fails LOUDLY with a named-field
        // message instead of a bare NullReferenceException from the row
        // build (or from the HeaderBar's initial values). NOT
        // TitleScene's degrade-gracefully style: that style guards corrupt
        // PLAYER-editable saves; fabricating default meta/party/inventory
        // here would INVENT data (a false day, a false roster) and hide the
        // host bug.
        _meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes InnScene (a host bug, not player input).");
        _party = host.TownState.Party
            ?? throw new InvalidOperationException(
                "TownState.Party is null — the host must load a campaign before town pushes InnScene (a host bug, not player input).");
        _inventory = host.TownState.Inventory
            ?? throw new InvalidOperationException(
                "TownState.Inventory is null — the host must load a campaign before town pushes InnScene (a host bug, not player input).");

        // The band sizing (the TownScene precedent): one LineSpacing+2 row;
        // the font measures the line, the degraded fallback only when the
        // host font failed to load.
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        _titleY = Margin + HeaderHeight + HeaderGap;
        _flavorY = _titleY + _band + TitleGap;
        int listY = _flavorY + _band + FlavorGap;

        // The toast band stacks UPWARD from its bottom edge (ToastStack's
        // render rule — the band's top edge is decorative): the bottom edge
        // sits above the hint line (Bottom − LineSpacing), and the band's
        // row budget (ToastRows) caps the stack so a full stack (M2 toasts
        // never expire) cannot reach the menu's last rows.
        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        // The menu spans the full content width (the shop's precedent —
        // the rest row is the long row); its height runs to the toast band.
        int listHeight = Math.Max(_band, toastTop - ToastGap - listY);

        _header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            _meta.Day, _meta.Time, _inventory.Gold, _inventory.AmberShards);

        _list = new MenuList(new Rectangle(Margin, listY, VirtualScreen.Width - 2 * Margin, listHeight), []);
        _list.Activated += OnListActivated;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            HintText);

        _toasts = new ToastStack(
            new Rectangle(Margin, toastTop, VirtualScreen.Width - 2 * Margin, ToastRows * _band),
            ToastRows);

        RebuildRows(); // the ctor's initial rows (the rest row shows the loaded day)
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
        _backdrop = TownChrome.LoadLocation(_host.Assets, "inn");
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
        // bookkeeping stays fresh, so a key held across a committed op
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
    /// title + the flavor line + the menu + the hint + the toasts, ONE
    /// Begin/End per frame (the POC-2 pattern). Mirrors Game1's font
    /// degradation: no font → cleared screen, no text (the failure was
    /// logged once in the host's LoadContent). No file IO.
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
        // the D1 innkeeper flavor line under it (scene dressing — the
        // conversation arrives via the talk rows, T3.5).
        DrawCentered(ctx, TitleText, _titleY, UiKit.PrimaryTextColor);
        DrawCentered(ctx, FlavorText, _flavorY, UiKit.DetailTextColor);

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
    /// row labels' source (the rest row's day comes from the same _meta;
    /// ShopScene's live-read precedent exists for the same reason, and
    /// either source is identical here). The ctor guards Meta/Inventory and
    /// nothing nulls them while this scene is on top.
    /// </summary>
    private void RefreshHeader()
    {
        _header.Day = _meta.Day;
        _header.Time = _meta.Time;
        _header.Gold = _inventory.Gold;
        _header.AmberShards = _inventory.AmberShards;
    }

    /// <summary>
    /// Rebuilds the rows from the loaded state (the ctor + after every
    /// committed op — the clock/currency moved) — the T3.4 tavern order:
    /// rows 0–1 are the service rows (rest/eat — unchanged), rows 2–3 are
    /// the TALK rows (T3.5 — §7's Innkeeper / Inn patron, enabled; each
    /// Enter pushes <see cref="DialogScene"/>), row 4 is the card's
    /// explicit "Leave" row (still last). The rest row's day label reads
    /// the live _meta, so after a rest it shows the NEW day ("Day 1 => 2"
    /// becomes "Day 2 => 3"); the eat row's cost reads
    /// <see cref="TownServices.EatGoldCost"/> LIVE (the tunable — never
    /// hardcoded, the card's rule). The ASCII "=>" stands in for the card's
    /// "→" arrow glyph (the Dialogue font does not carry arrows — the file
    /// header's documented deviation). The Rows setter silently revalidates
    /// the selection — after a rest the selection stays on row 0 (the rest
    /// row is still first and not dim), so a second Enter rests again (the
    /// next day).
    /// </summary>
    private void RebuildRows()
    {
        int day = _meta.Day;

        _list.Rows =
        [
            new MenuRow(Loc.Format("Inn_RestRow", day, day + 1)),
            new MenuRow(Loc.Format("Inn_EatRow", TownServices.EatGoldCost)),
            new MenuRow(InnkeeperRowText),   // T3.5 talk row — pushes DialogScene("innkeeper")
            new MenuRow(InnPatronRowText),   // T3.5 talk row — pushes DialogScene("inn_patron")
            new MenuRow(LeaveRowText),
        ];
    }

    /// <summary>
    /// Enter on the list (born-gate gated — the input contract in the file
    /// header): row 0 rests (D8/D13 — free, the next morning), row 1 eats
    /// (D6 — the gold cost), rows 2–3 push <see cref="DialogScene"/> with
    /// the §7 inn NPC's engine registry key (innkeeper / inn_patron — D6's
    /// roster ids; T3.3's ctor guards the id against the roster; the
    /// rumor-giver's rumors are a dialog topic, D7 — never a scene row),
    /// row 4 is the card's explicit "Leave" row (Esc pops too — both paths
    /// go back to town). The rows are fixed and never dim, so the activated
    /// index is always 0–4.
    /// </summary>
    private void OnListActivated(int index)
    {
        if (!_acceptActivations)
        {
            return; // the born-mid-flow gate (the file header)
        }

        switch (index)
        {
            case 0:
                Rest();
                break;

            case 1:
                Eat();
                break;

            case 2:
                PushTalk("innkeeper");
                break;

            case 3:
                PushTalk("inn_patron");
                break;

            case 4:
                _host.PopScene(); // "Leave" — back to town (the card lists the row explicitly)
                break;
        }
    }

    /// <summary>
    /// Pushes <see cref="DialogScene"/> AND raises the resume-resync flag —
    /// EVERY talk-row push goes through here (the TownScene.PushTownScene
    /// precedent, location-scene side): the dialog's pop key (Esc) may
    /// still be held on the pop frame, and this scene's Esc bookkeeping
    /// froze while the dialog was on top — without the resync that held
    /// key reads as a fresh Esc edge and pops this scene one level too
    /// soon (the T3.4 smoke's phantom double-pop: ONE Esc walked dialog →
    /// inn → town, and the player's next Esc then autosaved + exited
    /// town). The flag's consumer is the top of Update (the resume-frame
    /// resync — see the field doc).
    /// </summary>
    /// <param name="npcId">
    /// The talked-to NPC's engine registry key (§7's inn rows; D6's roster
    /// id — T3.3's ctor guards the id against the roster).
    /// </param>
    private void PushTalk(string npcId)
    {
        _host.PushScene(new DialogScene(_host, npcId, TownChrome.LocationArtPath("inn")));
        _resumeResync = true; // the pop frame resyncs (the field doc)
    }

    /// <summary>
    /// The rest op — <see cref="TownServices.Rest"/>: heals the WHOLE
    /// roster (active AND guild reserves) to its Derive MaxHp/MaxTp and
    /// advances the clock to the next morning (Day + 1 — D13's ONE advance
    /// rule). FREE (D8 — §7 lists no cost; no inventory is involved). A
    /// corrupt roster (an unknown class/equipment id) throws
    /// KeyNotFoundException BEFORE any record is built → the Commit toasts
    /// the domain's message and the state is untouched.
    /// </summary>
    private void Rest()
    {
        CampaignMeta meta = _meta;
        PartyFile party = _party;

        Commit(RestToastText, () =>
        {
            (CampaignMeta restedMeta, PartyFile restedParty) = TownServices.Rest(meta, party);

            _meta = restedMeta;
            _party = restedParty;

            TownState state = _host.TownState;
            state.Meta = restedMeta;
            state.Party = restedParty;
        });
    }

    /// <summary>
    /// The eat op — <see cref="TownServices.Eat"/> (the D6 placeholder):
    /// charges <see cref="TownServices.EatGoldCost"/> gold and gives every
    /// ACTIVE member the small instant restore (+
    /// <see cref="TownServices.EatRestorePercent"/>% of its Derive
    /// MaxHp/MaxTp, floor rounding, capped; the reserves are untouched).
    /// Insufficient gold throws InvalidOperationException BEFORE any record
    /// is built (the message names the held amount — SpendGold's rule) →
    /// the Commit toasts it and the state is untouched.
    /// </summary>
    private void Eat()
    {
        PartyFile party = _party;
        InventoryFile inv = _inventory;

        Commit(EatToastText, () =>
        {
            (PartyFile fed, InventoryFile paid) = TownServices.Eat(party, inv);

            _party = fed;
            _inventory = paid;

            TownState state = _host.TownState;
            state.Party = fed;
            state.Inventory = paid;
        });
    }

    /// <summary>
    /// Runs one inn op and commits it: the op lambda runs the PURE domain
    /// op and assigns the NEW records (Meta+Party for rest; Party+
    /// Inventory for eat) to TownState AND the scene's cache; this helper
    /// then fires <see cref="TownGame.Autosave"/>, rebuilds the rows (the
    /// rest row's day label moves with the clock) and toasts the success
    /// message.
    ///
    /// EVERY successful op also autosaves — the card's rule. NOTE the
    /// trigger sites: REST is §5.2-LISTED ("inn rest"), EAT is an ADDITIVE
    /// trigger beyond §5.2's listed set (mirroring GuildScene's phrasing)
    /// — and this per-op call is that trigger (an explicit action — the
    /// POC-2 synchronous-save precedent, never per frame); T6.1's card
    /// audits the trigger set and verifies this wiring.
    ///
    /// A REJECTED op throws BEFORE any record is built (the pure ops'
    /// all-or-nothing convention — the pure op runs before the lambda's
    /// assignments), so the toast carries the domain's own message and the
    /// state is untouched — the caller keeps its rows/selection.
    /// Exceptions caught (TownServices' documented throws, minus
    /// ArgumentNullException — a null argument is a host bug that fails
    /// loudly): InvalidOperationException (eat's insufficient gold —
    /// SpendGold's rule, the message names the held amount) and
    /// KeyNotFoundException (a corrupt roster — an unknown class/equipment
    /// id; Progression.Derive's catalog exception propagates).
    /// </summary>
    /// <param name="successMessage">
    /// The toast added on commit (the judgment-call copy — the constants
    /// block documents each string).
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

    /// <summary>One centered text line at <paramref name="y"/> (the
    /// GuildScene title-beat shape — the centering is TitleScene's).</summary>
    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}