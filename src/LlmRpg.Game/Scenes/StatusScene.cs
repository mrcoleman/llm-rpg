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

// M2 T4.2 + M4 T3.3 — the status screen (spec Appendix A.6 §16's status row + §8.3's
// panel list, prototype prototype-stat-screen.jpeg): one tab per ACTIVE
// member (the card: "active party only — reserves aren't party members";
// PartyFile.Reserves is the guild roster and is NOT listed), the member's
// header (name + Lv + class name, the prototype's DUTY/FAITH identity line
// and the XP bar) and the five §8.3 panels — attributes (the FINAL values
// from Progression.Attributes), derived (ATK/DEF/M.DEF/HIT/EVA/CRT),
// equipment (the 5 slots — EMPTY at campaign start: M2 has NO equip op, the
// gear pass is M5/M7), resistances (the 8 axes) and skills (data-only per
// D5/M1 — name + Lv gate + TP cost, no effect descriptions). Pure
// deterministic display (D1 — no inference anywhere in M2): every value is
// a pure function of the loaded records (Progression/ClassTree/ItemCatalog);
// no file IO, no mutation, no inference.
//
// LAYOUT (1024×600, Margin 16 — the card's guidance): tab row (the member
// names; the selected tab carries the FloorBand highlight band + Gold text —
// the MenuList selection precedent) → header block (M7 T4.7: the member's
// portrait square — the race × class-path portrait cover-filling a 56 px
// slot at the left margin, the initials/tinted placeholder when no art
// resolves — spanning the TWO header rows, the text shifted right of it:
// the name/level/class line, then ONE folded row carrying the identity line
// AND the XP bar — the identity left-aligned at the shifted text edge, the
// "XP {exp} / {next}" label + bar right-aligned against the window's right
// margin, untouched; folding saved a 32 px band the five panels need) →
// TWO panel columns: attributes + derived +
// resistances LEFT, equipment + skills RIGHT (the semantic split — the stat
// panels vs. the gear/abilities panels; the split also balances the column
// row counts 7|7 — a six-cell stat row overflows the column at the budgeted
// advance, so the stat panels repack to three cells per line; see ROW
// PACKING). ROW PACKING (the card's datum contract is fixed; the packing is
// this scene's): attributes and derived render TWO rows of three cells each
// (STR/VIT/INT · WIS/AGI/LUC — ATK/DEF/M.DEF · HIT/EVA/CRT — the three-cell
// pitch keeps the columns aligned; ONE row of six cells would run ≈ 595 px
// at the budgeted ~14.5 px/char advance — past the left column's 456 px of
// content width), equipment ONE slot per line (a two-slot line overflows
// even the starter gear — "WEAPON Training Sword ATK+2 STR+1" ≈ 478 px at
// the budgeted advance + "SHIELD Wooden Shield DEF+2"), resistances THREE
// axes per line (the model's order — slash/blunt/pierce · fire/ice/volt ·
// holy/dark; the pitch budgets a ±99 hand-edit — the reachable M2 data is
// all-zero), skills one per line. Every band/panel position is computed in
// the ctor from the font's LineSpacing (the TownScene precedent — the
// degraded EstimatedLineHeight fallback only matters when the host font
// failed to load, and Draw degrades to a cleared screen anyway); the
// Dialogue font measures 30 px (band 32), which the packing below is
// budgeted against — panelTop 132, panelBottom 544 → 412 px available; the
// left column totals 384 px (slack 28), the right 328 px (slack 84); the
// horizontal budget is the conservative ~14.5 px/char advance (the runtime
// band contradicts the TTF metrics — the conservative width prevents
// overflow). Column slack is distributed EVENLY across each column's panels
// so both columns end flush at the panel bottom (the ragged-bottom
// alternative was rejected — flush columns read as deliberate; a panel's
// extra height simply leaves empty space under its content, the
// scaffold-grade trade). The DUTY/FAITH format is the layout guidance's
// "HUMAN · LAWFUL / HOLY" variant: "{RACE} · {DUTY} / {FAITH}", model
// values uppercased, middle-dot separator (· is inside the Dialogue font's
// regions; the prototype's comma variant was dropped for consistency with
// the town hub's separator language).
//
// INPUT CONTRACT (TownScene's philosophy): the tabs are the scene's own
// edge-detected Left/Right (UiKit.JustPressed — a held key fires once; the
// selection wraps at the ends) — MenuList is a LIST widget and does NOT own
// tabs. Esc → PopScene (the card: "Esc → town" — the sanctioned seam: the
// scene never exits the game, ExitRequested stays false; the host hands the
// keyboard to the TOP scene, so town's Esc/Y stop firing while status is
// open).
//
// M14 T14.4 — X pushes the shared EquipScene (D14-2/D14-7: the
// prototype's X EQUIP action); the hint gains "X: equip" and the push
// raises _resumeResync (the PushJournal precedent — the equip scene's pop
// Esc can never phantom a second pop here).
//
// M4 T3.3 — JOURNAL ENTRY (spec §16's "Y on town/status" / A.12, D8): Y —
// a JustPressed edge added to the _previousKeyboard bookkeeping — pushes
// QuestJournalScene (the host-only ctor); Esc from the journal pops back
// here (the journal owns it — T3.2), the next Esc pops to town. D8's
// recorded interpretation: town's Y → status is UNCHANGED (M2 behavior +
// town's "Y: status" hint stay — accurate; the journal is the SECOND Y's
// destination here: town → Y → status → Y → journal), PLUS GuildScene's
// "Quest Journal" row (§7 lists the journal as a guild deterministic
// service — that file's header records the same interpretation). The hint
// gains "Y: journal".
//
// BORN-MID-FLOW + RESUME RESYNC (M4 T3.3 — the M2 header's "NO
// born-mid-flow gate" note is SUPERSEDED): M2 carried no gate because Y —
// the key town pushes this scene with — did not overlap Left/Right/Esc.
// T3.3 makes Y overlap (Y is now this scene's journal key), so the scene
// gains TownScene/GuildScene's _resumeResync mechanism, raised at BOTH
// transition frames (the field doc): BIRTH (town's Y push — the pushing Y
// is likely STILL HELD on the first fed frame against the empty
// bookkeeping seed; a phantom Y edge would open the journal on entry,
// breaking "town → Y → status") and THE JOURNAL PUSH (the journal's pop
// key is Esc and the bookkeeping freezes while the journal is on top —
// the pop-frame held Esc would phantom a fresh Esc edge here and double-
// pop to town). The resync block at the TOP of Update aligns the
// bookkeeping with the live state before any edge detection; the first
// frame's edges (Y AND the direction keys — M2 tolerated the "moves the
// tab once" pathological case, the resync now swallows it: the safe
// direction, the TownScene/GuildScene first-frame-drop philosophy) cannot
// fire.
//
// THREADING CONTRACT (Game1 / reuse map §4): the ctor reads no files —
// TownState.Party is already loaded (the title's create/load filled it; the
// scene assumes non-null, the card) and holds the Active list by reference
// (records are immutable — no mutation). Update/Draw touch render-thread
// state only; Progression/ClassTree/ItemCatalog calls are pure functions
// evaluated in Draw (PartyBar's precedent — derivation happens in Draw, no
// file IO, no locks).
//
// GUARDS (judgment calls — a corrupt party.json could carry bogus ids; the
// starter campaigns always use valid catalog ids):
//   1. Unknown class id → ClassTree.ById throws KeyNotFoundException: the
//      header falls back to the RAW id (no class name), the attributes/
//      derived panels degrade their values to "—" (PartyBar's precedent —
//      never throw from the draw loop) and the skills panel renders a dim
//      "(no skills — unknown class)" placeholder (the card: "fall back to
//      the raw id, no skills list"). Progression.Attributes/Derive also
//      reject an unknown class — the same "—" degradation covers them.
//   2. Unknown equipment id → ItemCatalog.ById throws: the slot falls back
//      to the raw id with no bonus summary (the card's guard pattern).
//   3. Level < 1 (corrupt record — ExpToNext throws ArgumentException):
//      the XP bar treats the threshold as the cap ("XP MAX", full bar).
//   4. Empty Active list (corrupt file — PartyOps keeps ≥ 1 active): the
//      member rendering is skipped (tabs/header/panels), the hint strip and
//      Esc still work.
// Tab overflow: a tab whose label would run past the window's right edge is
// skipped (long names — the rename flow's cap is 80 chars; the starter
// roster's names always fit); a skipped SELECTED tab is invisible until the
// selection moves back — documented, harmless.

/// <summary>
/// M2 T4.2 + M4 T3.3 — the status screen (spec A.6 §16 / §8.3): one tab per ACTIVE
/// member (the reserves are the guild roster, NOT party members), the
/// selected member's header (M7 T4.7 — the character portrait square at the
/// left margin; name + Lv + class name, the uppercased
/// "{RACE} · {DUTY} / {FAITH}" identity line, the XP bar — "XP {exp} /
/// {next}", "XP MAX" at the level-100 cap) and the five panels (attributes
/// / derived / equipment / resistances / skills — data-only skills per
/// D5/M1; equipment slots are EMPTY at campaign start, M2 has no equip op).
/// Left/Right switch the member tab (wrap around), Y pushes the quest
/// journal (M4 T3.3 — D8's journal key from this screen; the journal's Esc
/// pops back here), Esc pops back to town (the scene never exits the game
/// — ExitRequested stays false).
/// </summary>
/// <remarks>
/// <para>
/// The scene assumes TownState.Party is fully loaded (the card: the title's
/// create/load fills it before town pushes; the Active list is assumed
/// non-null — a null would be a host bug, not player input). Every catalog
/// rejection (class/equipment id, level &lt; 1) degrades to a placeholder
/// instead of throwing from the draw loop (the guards in the file header).
/// </para>
/// </remarks>
public sealed class StatusScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — mapped from prototype-stat-screen.jpeg onto the
    // 1024×576 virtual canvas: outer gothic frame, centered title plaque,
    // centered tab row, header strip (level/class/name + XP), left portrait
    // hero card, and two right columns of card-framed stat panels.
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

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~21px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the footer hint (the card's exact text; the keys are named by
    // WORD — the arrows ←/→ are NOT inside the Dialogue font's regions, the
    // TownScene precedent; "·" is). M4 T3.3 gains "Y: journal" (D8 — Y is
    // this screen's journal key; town's hint stays "Y: status" — accurate,
    // UNTOUCHED). M14 D14-7 gains "X: equip" (X pushes the shared
    // EquipScene — the prototype's X EQUIP action; the 54-char line still
    // sits well inside the strip's width at the budgeted advance).
    private static string HintText => Loc.Get("Status_Hint");

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly TownGame _host;

    // The tabs = the ACTIVE party only (the card: reserves aren't party
    // members — PartyFile.Reserves is the guild roster). Held by reference
    // (the records are immutable; no party op runs while status is open).
    private readonly IReadOnlyList<Character> _members;

    // The five §8.3 panels (the card's list) — created in the ctor with the
    // font-driven bounds; the scene draws its own content lines inside (the
    // Panel widget only frames + titles).
    private readonly Panel _attributes;
    private readonly Panel _derived;
    private readonly Panel _equipment;
    private readonly Panel _resistances;
    private readonly Panel _skills;

    // Fixed stat-screen region rectangles (1024×576 virtual canvas).
    private static readonly Rectangle OuterBounds = new(8, 8, 1008, 550);
    private static readonly Rectangle TitlePlaqueBounds = new((VirtualScreen.Width - 300) / 2, 12, 300, 36);
    private static readonly Rectangle HeaderStripBounds = new(24, HeaderY, 976, HeaderHeight);
    private static readonly Rectangle PortraitCardBounds = new(
        PortraitX, ContentTop, PortraitWidth, ContentBottom - ContentTop);

    // The selected member's index (the Left/Right tab cursor — wraps).
    private int _selected;

    // M7 T4.7 — the per-member character portraits (parallel to _members;
    // null → the initials/tinted placeholder). LoadContent-only resolution
    // (the T4.1 loader contract) through the host's ONE AssetLoader + a
    // static per-path cache (the DialogScene _portraitArtCache precedent —
    // repeat status opens reuse the texture; a cached null counts as
    // resolved — absent stays absent, the Missing record lands on the FIRST
    // miss only). The Active list is held by reference (no party op runs
    // while status is open — the file header), so the arrays stay in sync.
    // All access is render-thread — no lock.
    private static readonly Dictionary<string, Texture2D?> _characterArtCache = [];
    private Texture2D?[] _memberArt = [];

    // Layered card art for the stat screen: the same styled border image +
    // class backdrops as the hero cards (panels framed like character cards;
    // the header portrait layered class backdrop -> border -> portrait).
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    // The scene-level edge bookkeeping for Left/Right/Y/Esc (the
    // JustPressed pattern — a held key fires once; TownScene's pattern).
    private KeyboardState _previousKeyboard = new();

    // The resume resync (the TownScene.PushTownScene / GuildScene.PushTalk
    // precedent, status side) — raised at BOTH of the scene's transition
    // frames; the consumer is the top of Update (the resync block):
    //   1. BIRTH (the ctor's raise): town pushes this scene on its Y edge
    //      (the only push site) — the pushing Y is likely STILL HELD on
    //      the first fed frame, and _previousKeyboard seeds EMPTY (all
    //      keys up); M4 T3.3 made Y this scene's journal key, so a phantom
    //      Y edge would open the journal on entry (breaking D8's "town →
    //      Y → status"). The resync aligns the bookkeeping with the live
    //      state BEFORE any edge detection — the first frame's edges (Y
    //      AND the direction keys; M2's header tolerated the "moves the
    //      tab once" pathological case, the resync now swallows it — the
    //      safe direction, the TownScene/GuildScene first-frame-drop
    //      philosophy) cannot fire.
    //   2. THE JOURNAL PUSH (PushJournal's raise): the journal's pop key
    //      is Esc and this scene's bookkeeping FREEZES while the journal
    //      is on top — the pop-frame held Esc would read as a fresh Esc
    //      edge against the frozen bookkeeping and double-pop to town
    //      (ONE Esc walked journal → status → town; the T3.4 smoke's
    //      phantom double-pop, on the status side).
    private bool _resumeResync;

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;

    /// <summary>
    /// Always false — the scene NEVER exits the game (the card: Esc → town).
    /// Escape pops the host's scene stack (<see cref="TownGame.PopScene"/>)
    /// back to the town hub; the host polls the TOP scene's flag before
    /// base.Update (a set flag → Exit) and this scene never sets it.
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (the
    /// party roster behind the tabs), <see cref="TownGame.PopScene"/> (the
    /// Esc → town transition) and the internal Batch/Font render accessors.
    /// ASSUMPTION (the card): the host's TownState is fully loaded —
    /// Party non-null (the title's create/load fills it before town pushes);
    /// no defensive null handling on the state itself (a null would be a
    /// host bug, not player input — the empty-Active-list case IS guarded,
    /// the file header).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public StatusScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;
        _members = host.TownState.Party!.Active;

        // Prototype-stat-screen layout regions (card-framed panels).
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

        // The birth raise (the _resumeResync field doc): town's Y push —
        // the first fed frame resyncs the bookkeeping so the held pushing
        // Y cannot phantom-open the journal (D8's "town → Y → status").
        _resumeResync = true;
    }

    /// <summary>
    /// Creates the single 1×1 white texture every widget fill/border tints
    /// from (the TitleScene pattern — no per-frame texture creation) +
    /// resolves the per-member character portraits through the host's
    /// AssetLoader (M7 T4.7 — the T4.1 LoadContent-only contract; the static
    /// per-path cache makes repeat status opens free). The host provides the
    /// shared SpriteBatch + Dialogue font.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        // M7 T4.7 — the per-member portraits (the card: race × class path,
        // branch/elite reusing their path portrait — D7; absent or
        // unresolvable → the initials/tinted placeholder).
        _memberArt = new Texture2D?[_members.Count];
        for (int i = 0; i < _members.Count; i++)
        {
            _memberArt[i] = ResolveMemberPortrait(_members[i]);
        }

        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>
    /// The character portrait of one member (M7 T4.7):
    /// <see cref="PortraitCatalog.CharacterPortraitKey"/>'s race × class
    /// BASE path (<c>portraits/characters/{race}_{basePath}.png</c> —
    /// branch/elite reuse their path portrait, D7). GUARDED: an unknown race
    /// (ArgumentException — the vocabulary guard) or class id
    /// (KeyNotFoundException — ClassTree drift; a corrupt party file degrades
    /// the header, the file header's guard convention) → null → the
    /// initials/tinted placeholder; an absent file loads null + a Missing
    /// record (rule 9 — the placeholder path stays green).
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
            return null; // an unknown race — the placeholder
        }
        catch (KeyNotFoundException)
        {
            return null; // an unknown class id — the placeholder
        }

        string cacheKey = $"{_host.Assets.Root}|{path}";
        if (!_characterArtCache.TryGetValue(cacheKey, out Texture2D? art))
        {
            art = _host.Assets.LoadTexture(path); // null when absent (rule 9)
            _characterArtCache[cacheKey] = art;
        }

        return art;
    }

    /// <summary>
    /// One frame of scene logic — no file IO (the threading contract in the
    /// file header). Left/Right move the member tab (the selection WRAPS at
    /// the ends — the card); Y pushes the quest journal (M4 T3.3 — D8's
    /// journal key from this screen); Esc pops the scene stack back to town
    /// (the sanctioned transition — ExitRequested stays false). Edge-detected
    /// (JustPressed — a held key fires once).
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            // The birth/resume frame: resync BEFORE edge detection — the
            // held pushing key (town's Y on the birth frame; the journal's
            // Esc on the resume frame) would read as a fresh edge against
            // the stale bookkeeping and act one level too far (the
            // TownScene _resumeResync precedent — the field doc).
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        int count = _members.Count;
        if (count > 0)
        {
            if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left))
            {
                _selected = (_selected - 1 + count) % count; // wrap at the top
            }
            else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right))
            {
                _selected = (_selected + 1) % count; // wrap at the bottom
            }
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Y))
        {
            PushJournal(); // Y → the quest journal (D8 — this screen's journal key; NOT party-gated — the journal reads World/Arc, not the party)
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.X))
        {
            PushEquip(); // M14 D14-2/D14-7 — X → the shared equip scene (the prototype's X EQUIP action)
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            _host.PopScene(); // Esc → town (the card — the scene never exits the game)
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// Pushes the quest journal AND raises the resume-resync flag — the Y
    /// push goes through here (the GuildScene.PushTalk /
    /// TownScene.PushTownScene precedent): the journal's pop key (Esc) may
    /// still be held on the pop frame, and this scene's edge bookkeeping
    /// froze while the journal was on top — without the resync that held
    /// Esc reads as a fresh Esc edge and double-pops to town (ONE Esc
    /// walked journal → status → town). The flag's consumer is the top of
    /// Update (the resume-frame resync — the field doc).
    /// </summary>
    private void PushJournal()
    {
        _host.PushScene(new QuestJournalScene(_host));
        _resumeResync = true; // the pop frame resyncs (the field doc)
    }

    /// <summary>
    /// M14 D14-2/D14-8 — X pushes the shared <see cref="EquipScene"/> AND
    /// raises the resume-resync flag (the PushJournal precedent): the
    /// equip scene's pop Esc may still be held on the pop frame and, with
    /// this scene's bookkeeping frozen while equip was on top, would
    /// phantom a fresh Esc edge here (double-pop to town).
    /// </summary>
    private void PushEquip()
    {
        _host.PushScene(new EquipScene(_host));
        _resumeResync = true; // the pop frame resyncs (the field doc)
    }

    /// <summary>
    /// One frame of scene rendering — clear + the tab row + the header block
    /// + the five panels + the hint, ONE Begin/End per frame (the POC-2
    /// pattern). Mirrors Game1's font degradation: no font → cleared screen,
    /// no text (the failure was logged once in the host's LoadContent). No
    /// file IO — every value is a pure function of the loaded records,
    /// evaluated here (PartyBar's precedent).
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

        DrawOuterFrame(ctx);
        DrawTitlePlaque(ctx);
        if (_members.Count > 0)
        {
            Character member = _members[_selected];
            ClassDef? resolvedClass = TryResolveClass(member.ClassId); // the guard (the file header)

            DrawTabs(ctx);
            DrawHeader(ctx, member, resolvedClass);
            DrawPortraitCard(ctx, member, resolvedClass);
            DrawPanels(ctx, member, resolvedClass);
        }

        GothicUi.DrawKeyHint(batch, font, HintText, new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height), 559, 0.60f);
        batch.End();
    }

    /// <summary>Draws the outer gothic window frame (card border image, 9-sliced).</summary>
    private void DrawOuterFrame(UiRenderContext ctx)
    {
        ctx.Batch.Draw(ctx.Pixel, OuterBounds, new Color(8, 10, 14) * 0.92f);
        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, OuterBounds, FrameCornerOuter);
    }

    /// <summary>Draws the centered "CHARACTER STATUS" title plaque over the top frame.</summary>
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

    /// <summary>
    /// The centered member tab row (prototype-stat-screen layout): active
    /// names across the top, selected member gold with an underline; wraps
    /// via Left/Right.
    /// </summary>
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

    /// <summary>
    /// The header strip below the tabs (prototype-stat-screen): left
    /// "LV. {Level} {CLASS} | {NAME}", right the XP label + bar.
    /// </summary>
    private void DrawHeader(UiRenderContext ctx, Character member, ClassDef? resolvedClass)
    {
        SpriteFont font = ctx.Font;
        Rectangle strip = HeaderStripBounds;
        ctx.Batch.Draw(ctx.Pixel, strip, new Color(10, 13, 19) * 0.86f);
        ctx.Batch.Draw(ctx.Pixel, new Rectangle(strip.X, strip.Y, strip.Width, 1), GothicUi.GoldMid * 0.55f);
        ctx.Batch.Draw(ctx.Pixel, new Rectangle(strip.X, strip.Bottom - 1, strip.Width, 1), GothicUi.GoldMid * 0.55f);

        string className = resolvedClass is not null ? resolvedClass.Name : member.ClassId; // guard 1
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

    /// <summary>
    /// The left portrait card (prototype-stat-screen): class backdrop →
    /// transparent portrait → scrims → card border image → level/class/
    /// identity text + HP/TP meters + status line.
    /// </summary>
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

        // Top/bottom scrims for the overlaid text.
        GothicUi.DrawVerticalGradient(
            ctx.Batch, ctx.Pixel, new Rectangle(card.X + 1, card.Y + 1, card.Width - 2, 128),
            new Color(6, 8, 12) * 0.72f, new Color(6, 8, 12) * 0f);
        GothicUi.DrawVerticalGradient(
            ctx.Batch, ctx.Pixel, new Rectangle(card.X + 1, card.Bottom - 160, card.Width - 2, 159),
            new Color(6, 8, 12) * 0f, new Color(6, 8, 12) * 0.94f);

        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, card, FrameCornerPortrait);

        // Top-left: LEVEL + big number.
        float left = card.X + 18f;
        DrawScaledText(ctx.Batch, font, Loc.Get("Status_LevelLabel"), new Vector2(left, card.Y + 14f), GothicUi.GoldMid, 0.62f, shadow: true);
        DrawScaledText(ctx.Batch, font, member.Level.ToString(), new Vector2(left, card.Y + 31f), GothicUi.GoldBright, 1.55f, shadow: true);

        // Top-right: class / race / duty-faith.
        float right = card.Right - 18f;
        string className = resolvedClass is not null ? resolvedClass.Name : member.ClassId;
        DrawRightAligned(ctx.Batch, font, className.ToUpperInvariant(), right, card.Y + 14f, GothicUi.GoldBright, 0.78f, shadow: true);
        DrawRightAligned(ctx.Batch, font, member.Race.ToUpperInvariant(), right, card.Y + 38f, UiKit.RowTextColor, 0.68f, shadow: true);
        DrawRightAligned(
            ctx.Batch, font,
            Loc.Format("Status_DutyFaith", member.Duty.ToUpperInvariant(), member.Faith.ToUpperInvariant()),
            right, card.Y + 58f, GothicUi.MutedText, 0.64f, shadow: true);

        // Bottom: HP/TP meters + status.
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

    /// <summary>
    /// Cover-fill (M7 T4.7 — the DialogScene.DrawCovered convention): scales
    /// the texture UNIFORMLY so it covers the whole destination rect,
    /// center-cropping the overflow via the source rect.
    /// </summary>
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

    /// <summary>
    /// The five card-framed stat panels (frames first, then content).
    /// </summary>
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

    /// <summary>
    /// Draws one stat panel framed with the character-card border image
    /// (9-sliced at a fixed corner scale so every region looks consistently
    /// scaled): class backdrop + dim scrim → styled border → centered title.
    /// </summary>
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

    /// <summary>Base attributes panel rows (STR/VIT/INT/WIS/AGI/LUC) with value + pips.</summary>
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

    /// <summary>Combat parameters rows (ATK/DEF/M.DEF/HIT/EVA/CRT).</summary>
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

    /// <summary>Equipment rows (5 slots; item name left, compact bonus right).</summary>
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

    /// <summary>Skills rows (data-only: name left, Lv gate + TP cost right).</summary>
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

    /// <summary>Elemental resistances (3 rows × 3 cells, prototype layout).</summary>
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

    /// <summary>
    /// One stat cell — "{Label} {value}" (LightGray) or "{Label} —" (Gray)
    /// when the value is null (the catalog-rejection degradation — PartyBar's
    /// precedent; the file header's judgment calls).
    /// </summary>
    private static void DrawStatCell(UiRenderContext ctx, float x, float y, string label, int? value)
    {
        string text = value is int v
            ? Loc.Format("Status_StatValue", label, v)
            : Loc.Format("Status_StatValueUnknown", label);
        Color color = value is not null ? UiKit.RowTextColor : UiKit.DetailTextColor;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }

    /// <summary>
    /// The compact bonus summary for an equipped item — the NON-ZERO
    /// ItemBonus components in field order ("ATK+4 STR+2" — the card's
    /// example; signed values render "ATK-2"), or the empty string for a
    /// null/all-zero bonus (no suffix — the card).
    /// </summary>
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

    /// <summary>
    /// Appends one non-zero bonus part ("{Name}{+|-}{magnitude}") — zero
    /// components are skipped (the card: "render the NON-ZERO components
    /// compactly").
    /// </summary>
    private static void AppendBonusPart(List<string> parts, string name, int value)
    {
        if (value != 0)
        {
            parts.Add(value > 0
                ? Loc.Format("Status_BonusPositive", name, value)
                : Loc.Format("Status_BonusNegative", name, Math.Abs(value)));
        }
    }

    /// <summary>
    /// <see cref="ClassTree.ById"/>, guarded (judgment call 1): an unknown
    /// class id yields null (the header falls back to the raw id; the skills
    /// panel the placeholder) instead of throwing from the draw loop.
    /// </summary>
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

    /// <summary>
    /// <see cref="Progression.Attributes"/>, guarded (judgment calls 1/2):
    /// an unknown class/equipment id yields null — the stat cells degrade to
    /// "—" (PartyBar's precedent) instead of throwing from the draw loop.
    /// </summary>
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

    /// <summary>
    /// <see cref="Progression.Derive"/>, guarded (judgment calls 1/2 —
    /// Derive delegates to Attributes, so the same catalog rejections
    /// apply): null degrades the derived cells to "—".
    /// </summary>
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
