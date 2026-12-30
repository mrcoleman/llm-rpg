using LlmRpg.Core.Themes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// M2 T4.3 + M5 T3.1 — the Labyrinth Entrance (spec Appendix A.8 §12.5, D8/D9): the
// scene town pushes on the Labyrinth Entrance row (T4.1's routing seam). It
// lists the campaign's TRAVELABLE dungeons — the M9 rule via the shared
// QuestOps.IsTravelable helper (M9 / D-M9-1, re-pinned from M4 T2.1 / D2:
// an index entry qualifies when its status is "accessible", NO quest entry
// references its id with !Visible (the story gate — §12.5 "story dungeons
// appear only when their quest is visible") AND NO POSTED (visible+hidden)
// quest references its id unless another quest referencing it is already
// unlocked (the story-gate escape — the posted barkeep bound onto quest 1's
// dungeon must not lock the story dungeon). A FRESH campaign shows exactly
// ONE row — quest 1's dungeon; posted side-quest dungeons unlock on the
// request-board accept, later story dungeons on the predecessor's turn-in
// (the owner playtest ask: "all but one dungeon should be hidden … unlock
// as the game progresses"; D2's posted-never-locks clause superseded —
// owner-approved deviation); WalkCommand.SelectTravelableDungeon
// picks the FIRST qualifying entry only, this scene keeps the FULL list in
// index order) — and Enter on a row pushes T3.1's DiveScene for that row's
// dungeon id (`DiveScene(host, rowDungeonId)` — the M5 descend wiring; the
// D9 placeholder toast "Exploration arrives in M5 — meanwhile: --explore
// {root}" retired with it). The born-mid-flow activation gate STAYS: the
// Enter that activated the town's Labyrinth Entrance row is still held on
// this scene's first fed frame, and MenuList seeds its own _previousKeyboard
// all-up (it has no born seeding), so the carried-over Enter would read as
// a fresh edge and phantom-activate row 0 — pushing DiveScene before the
// list ever renders. The M4 gate pattern (TownScene/GuildScene): the scene
// primes _acceptActivations false in the ctor and flips it true right AFTER
// the first frame's menu feed (the first frame's Activated is dropped; the
// menu still updates its own bookkeeping, so the held key can never re-fire)
// and OnDungeonActivated returns while it is false. DiveScene ignoring the
// held Enter does not protect the list — the list itself is the key's
// shadow target. No inference, no state mutation here (D1).
//
// ROW FORMAT (the card): "{name or id} — {theme} · {floors} floors · Lv
// {level}" — theme/floors/level come from the world.json index entry (the
// D8 mirror's record); the display NAME comes from the map file
// (SaveRepository.ReadDungeon — the card sanctions reading every dungeon
// file at scene entry: small files, and the ctor runs on the host's push —
// an explicit action, POC 2's synchronous-IO precedent). ANY per-file
// failure (missing/corrupt/bogus id/IO) falls back to the raw id for that
// row — the ctor NEVER throws for a per-file problem (ResolveDisplayName).
// The row→dungeon-id mapping is kept beside the display rows
// (_rowDungeonIds — the Enter wiring needs the id, not the formatted label).
//
// INPUT CONTRACT (TownScene's philosophy): the MenuList owns Up/Down/Enter
// (its own per-instance edge bookkeeping + the Activated event); the Esc
// edge is the scene's (UiKit.JustPressed — a held key fires once). Esc →
// PopScene (the card: "Esc → town" — the scene NEVER exits the game,
// ExitRequested stays false; the town side's resume-resync flag — the T4.2
// lesson — covers the pop frame's held Esc against town's stale
// bookkeeping). RESUME-RESYNC (T3.1 — the M2 T4.2 lesson on this scene's
// own side): Enter pushes DiveScene; when DiveScene's Esc pops back to this
// list, that Esc is still held against this scene's frozen bookkeeping and
// would phantom-read as a fresh Esc edge (popping the list to town on the
// same press — a double-pop). Every push raises _resumeResync; the resume
// frame resyncs _previousKeyboard with the live state BEFORE edge detection,
// so one Esc press pops exactly one level (DiveScene → list; a later Esc →
// town).
//
// THREADING CONTRACT (Game1 / reuse map §4): the ONLY file IO is the
// per-dungeon map-file reads in the ctor (the scene-entry list build — the
// card's sanction above). Update/Draw touch render-thread state only — no
// locks, no IO.
//
// LAYOUT (1024×600, Margin 16 — the card's guidance): the centered title
// dressing line ("Labyrinth Entrance" — the D1 placeholder dressing
// precedent, centered over the centered menu column) → the centered menu
// column (TownScene's MenuWidth=640) → the bottom-anchored hint strip. (The
// toast band retired with the D9 toast — the list produces no toasts now,
// so the menu viewport runs to the hint line.) The band positions are
// computed in the ctor from the font's LineSpacing (the degraded fallback
// when the host font failed to load — Draw degrades to a cleared screen
// anyway). The empty list (no dungeon travelable yet) draws the card's
// "No travelable dungeons yet" line in the menu's place (MenuList with
// zero rows draws nothing; Esc + the hint still work).

/// <summary>
/// M2 T4.3 + M5 T3.1 — the Labyrinth Entrance (spec A.8 §12.5, D8/D9; the
/// M9 unlock rule — D-M9-1): the travelable dungeon list (the M9 rule via
/// the shared QuestOps.IsTravelable helper — the FULL list in index order,
/// rows "{name or id} — {theme} · {floors} floors · Lv {level}"; a fresh
/// campaign shows exactly quest 1's dungeon, locked dungeons are omitted —
/// no "???" rows) with the M5 descend: Enter on a row pushes
/// <see cref="DiveScene"/> for that row's dungeon id. Esc pops back to town
/// (the scene never exits the game); an empty list draws "No travelable
/// dungeons yet". The D9 placeholder toast retired with T3.1.
/// </summary>
/// <remarks>
/// <para>
/// The scene assumes TownState is fully loaded (the title's create/load
/// fills it before town pushes; town guards its own three records): the ctor
/// guards the two fields it reads EXPLICITLY — a null fails loudly with a
/// named-field message (a host bug, not player input — TownScene's
/// convention). The per-dungeon map-file reads degrade to the raw id
/// instead (a corrupt or missing dungeon file is a player-editable-save
/// problem, never a scene-opening one — the card's "never throw from the
/// ctor for a corrupt file").
/// </para>
/// </remarks>
public sealed class LabyrinthScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — every layout anchor below.

    // Layout anchors — Margin = Game1's text margin convention (the card).
    private const int Margin = 16;
    private const int MenuGap = 12;     // gap: title line → the menu column
    private const int MenuWidth = 640;  // the centered menu column (TownScene's width)
    private const int HintGap = 8;      // gap: menu bottom ↔ the hint line

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the dressing title, the footer hint and the empty-list line
    // (the card's exact strings; the hint names the keys by WORD — the
    // arrows ↑/↓ are NOT inside the Dialogue font's regions, the TownScene
    // precedent; "·" and the em dash are).
    private static string TitleText => ThemePackRegistry.Current.Town.Location("labyrinth").Label;
    private static string HintText => Loc.Get("Labyrinth_Hint");
    private static string EmptyListText => Loc.Get("Labyrinth_EmptyList");

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    // One row of the travelable list (the card: the scene keeps its OWN row
    // record — DungeonWalkScene's TravelableDungeon record struct is private
    // to that scene). The D8 mirror's four fields (id/theme/floors/level —
    // the world.json index entry's) + the resolved display name (the map
    // file's Name when it reads, else the raw id — ResolveDisplayName).
    private readonly record struct TravelableDungeon(
        string Id, string ThemeId, int Floors, int Level, string DisplayName);

    private readonly TownGame _host;

    // The loaded campaign's id (the ctor's guard — non-null past that
    // point; the map-file reads key on it).
    private readonly string _campaignId;

    // The travelable rows in index order (the D8 list — built in the ctor;
    // empty until a quest unlocks a dungeon).
    private readonly IReadOnlyList<MenuRow> _rows;

    // The row → dungeon-id mapping, parallel to _rows (T3.1's Enter wiring:
    // the formatted row label is not the id, so the ids are kept beside it).
    private readonly IReadOnlyList<string> _rowDungeonIds;

    // The T3.2 widgets — the menu owns Up/Down/Enter, the scene owns the
    // Esc edge (the input contract above).
    private readonly MenuList _dungeons;
    private readonly HintStrip _hint;

    // The resume resync (the TownScene/StatusScene _resumeResync precedent,
    // on the Labyrinth side): Enter pushes DiveScene; DiveScene's Esc pop
    // resumes this scene with that Esc STILL HELD against this scene's
    // frozen _previousKeyboard — without the resync it would read as a
    // fresh Esc edge and pop to town on the same keypress (the M2 T4.2
    // double-pop). Raised on the push; the resume frame resyncs the
    // bookkeeping BEFORE edge detection (the top of Update).
    private bool _resumeResync;

    // The born-mid-flow activation gate (the TownScene/GuildScene pattern —
    // the input contract in the file header): the town menu's Enter that
    // pushed this scene is still held on the first fed frame, and MenuList
    // seeds its own _previousKeyboard all-up (no born seeding) — without
    // the gate the held Enter activates row 0 and pushes DiveScene before
    // the list ever renders. Primed false (the bool default in the ctor),
    // flipped true right AFTER the first frame's menu feed: frame 1's
    // activation is dropped while the menu still absorbs the key state, so
    // a 40 ms or 250 ms hold never re-fires and a fresh later Enter still
    // activates the selected row.
    private bool _acceptActivations;

    // The scene-level edge bookkeeping for Esc (the JustPressed pattern — a
    // held key fires once; the menu owns its own Up/Down/Enter edges).
    private KeyboardState _previousKeyboard = new();

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// Always false — the scene NEVER exits the game (the card: Esc → town).
    /// Escape pops the host's scene stack (<see cref="TownGame.PopScene"/>)
    /// back to the town hub; town's resume-resync flag (raised by
    /// TownScene's push of this scene — the T4.2 lesson) covers the pop
    /// frame's held key on the town side.
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (World +
    /// CampaignId behind the travelable list), <see cref="TownGame.PopScene"/>
    /// (the Esc → town transition), <see cref="TownGame.PushScene"/> (Enter
    /// pushes <see cref="DiveScene"/>), <see cref="TownGame.Repository"/> (the
    /// per-dungeon map-file reads for the row names) and the
    /// internal Batch/Font render accessors. ASSUMPTION (the card): the
    /// host's TownState is fully loaded (the title's create/load fills it
    /// before town pushes). The ctor guards the two fields it reads
    /// EXPLICITLY: a null fails loudly with a named-field
    /// <see cref="InvalidOperationException"/> (a host bug, not player
    /// input — TownScene's convention); the per-dungeon map-file reads
    /// degrade to the raw id instead (never a ctor-throwing condition —
    /// ResolveDisplayName).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not loaded (a null CampaignId/World —
    /// unreachable via town's push path; a host bug).
    /// </exception>
    public LabyrinthScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // The explicit null guards (TownScene's convention — a null is a
        // host bug, not player input): town pushes this scene only with a
        // campaign loaded, so a null here fails LOUDLY with a named-field
        // message instead of a bare NullReferenceException from the list
        // build (or a null campaignId reaching ReadDungeon's id guard).
        _campaignId = host.TownState.CampaignId
            ?? throw new InvalidOperationException(
                "TownState.CampaignId is null — the host must load a campaign before town pushes LabyrinthScene (a host bug, not player input).");
        WorldState world = host.TownState.World
            ?? throw new InvalidOperationException(
                "TownState.World is null — the host must load a campaign before town pushes LabyrinthScene (a host bug, not player input).");

        // The band sizing (the TownScene precedent): one LineSpacing+2 row;
        // the font measures the line, the degraded fallback only when the
        // host font failed to load.
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        int band = (int)Math.Ceiling(lineHeight);

        int menuY = Margin + band + MenuGap; // the title line sits at the margin

        // The menu viewport runs from the title's gap down to just above the
        // hint line (the D9 toast band retired with T3.1 — no toasts here);
        // MenuList clips to the bounds height and follows the selection
        // (the stub arc's list is short, no scroll expected).
        int hintTop = VirtualScreen.Height - Margin - band;
        int menuHeight = Math.Max(band, hintTop - HintGap - menuY);

        // The D8 travelable list (the file header) → one row per entry, in
        // index order, in the card's format: "{name or id} — {theme} ·
        // {floors} floors · Lv {level}" (the em dash + middle dot are inside
        // the Dialogue font's regions; "1 floors" stays verbatim — the card
        // pins the format, no pluralization logic).
        IReadOnlyList<TravelableDungeon> travelable = BuildTravelableList(world);

        var rows = new List<MenuRow>(travelable.Count);
        var rowDungeonIds = new List<string>(travelable.Count);
        foreach (TravelableDungeon dungeon in travelable)
        {
            rows.Add(new MenuRow(
                Loc.Format("Labyrinth_RowFormat", dungeon.DisplayName, dungeon.ThemeId, dungeon.Floors, dungeon.Level)));
            rowDungeonIds.Add(dungeon.Id); // the Enter wiring's dungeon id
        }

        _rows = rows;
        _rowDungeonIds = rowDungeonIds;

        _dungeons = new MenuList(
            new Rectangle((VirtualScreen.Width - MenuWidth) / 2, menuY, MenuWidth, menuHeight), _rows);
        _dungeons.Activated += OnDungeonActivated;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            HintText);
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
        _backdrop = TownChrome.LoadLocation(_host.Assets, "labyrinth");
    }

    /// <summary>
    /// One frame of scene logic — no file IO (the threading contract in the
    /// file header). A resume frame resyncs the keyboard bookkeeping BEFORE
    /// any edge detection so the pop key that returned us here (DiveScene's
    /// Esc) never phantom-pops this list to town. The first fed frame's
    /// menu activation is dropped (the born-mid-flow gate — the Enter that
    /// pushed this scene is still held and MenuList seeds all-up); the menu
    /// still consumes the frame's keyboard, so the held key cannot re-fire.
    /// The menu takes the frame's keyboard (it owns Up/Down/Enter); the Esc
    /// edge is the scene's (JustPressed — a held key fires once): Esc pops
    /// the scene stack back to town (the card — the scene never exits the
    /// game).
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            _resumeResync = false;
            _previousKeyboard = keyboard; // swallow the pop frame's held Esc
        }

        _dungeons.Update(keyboard);
        _acceptActivations = true; // frame 2+ accepts — the born-mid-flow gate (the file header)

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            _host.PopScene(); // Esc → town (the card — the scene never exits the game)
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// One frame of scene rendering — clear + the centered title + the menu
    /// (or the empty-list line) + the hint, ONE Begin/End per frame (the
    /// POC-2 pattern). Mirrors Game1's font degradation: no font → cleared
    /// screen, no text (the failure was logged once in the host's
    /// LoadContent). No file IO.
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

        // The centered dressing title (the D1 placeholder dressing precedent;
        // the centering is TitleScene's beat-line shape).
        float titleX = (VirtualScreen.Width - font.MeasureString(TitleText).X) / 2f;
        ctx.Batch.DrawString(font, TitleText, new Vector2(titleX, Margin), UiKit.PrimaryTextColor);

        // The travelable list — or the card's empty-list line when nothing
        // qualifies yet (MenuList with zero rows draws NOTHING, so the scene
        // draws the line itself: where the first row would sit, inset like a
        // row's label, Gray like the other placeholders — StatusScene's
        // "(no skills — unknown class)"). Esc + the hint still work.
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _dungeons.Bounds);
        if (_rows.Count == 0)
        {
            Rectangle menu = _dungeons.Bounds;
            ctx.Batch.DrawString(
                font, EmptyListText, new Vector2(menu.X + UiKit.Padding, menu.Y), UiKit.DetailTextColor);
        }
        else
        {
            _dungeons.Draw(ctx);
        }

        _hint.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// The M9 travelable rule via the shared <see cref="QuestOps.IsTravelable"/>
    /// helper (M9 / D-M9-1 — the same rule WalkCommand.SelectTravelableDungeon
    /// applies, which picks the FIRST qualifying entry only; this scene keeps
    /// the FULL list): an index entry qualifies when its status is "accessible"
    /// AND NO quest entry references its id with <c>!Visible</c> (the story
    /// gate — §12.5: "story dungeons appear only when their quest is visible")
    /// AND NO POSTED (visible+hidden) quest references its id unless another
    /// quest referencing it is already unlocked (the story-gate escape — a
    /// posted side-quest lock otherwise, superseding D2's posted-never-locks
    /// clause; the owner-approved M9 deviation). Locked dungeons are OMITTED
    /// (the owner's ask: "all but one dungeon should be hidden" — no "???"
    /// rows, no count hint). Every qualifying entry is kept, in index
    /// order; each carries the resolved display name (ResolveDisplayName — the
    /// map-file read + its degrade).
    /// </summary>
    private IReadOnlyList<TravelableDungeon> BuildTravelableList(WorldState world)
    {
        var travelable = new List<TravelableDungeon>();
        foreach (DungeonIndexEntry entry in world.Dungeons)
        {
            if (QuestOps.IsTravelable(world, entry.Id))
            {
                travelable.Add(new TravelableDungeon(
                    entry.Id, entry.ThemeId, entry.Floors, entry.Level,
                    ResolveDisplayName(entry.Id)));
            }
        }

        return travelable;
    }

    /// <summary>
    /// The row's display name — the map file's <see cref="DungeonFile.Name"/>
    /// (the card sanctions reading every dungeon file at scene entry: small
    /// files, and the ctor runs on the host's push — an explicit action, the
    /// POC-2 synchronous-IO precedent). GUARDED (the card: "on ANY per-file
    /// failure fall back to the id for that row — never throw from the ctor
    /// for a corrupt file"): a missing file (FileNotFoundException), a
    /// corrupt document (JsonException), a bogus id (the repository's id
    /// guard's ArgumentException) or ANY other IO failure degrades the row to
    /// the raw id. A null/blank Name (a hand-written file — the record's
    /// annotation is not enforced by System.Text.Json) degrades the same
    /// way.
    /// </summary>
    private string ResolveDisplayName(string dungeonId)
    {
        try
        {
            DungeonFile file = _host.Repository.ReadDungeon(_campaignId, dungeonId);
            return string.IsNullOrWhiteSpace(file.Name) ? dungeonId : file.Name;
        }
        catch (Exception)
        {
            return dungeonId; // ANY per-file failure — the id row (the card)
        }
    }

    /// <summary>
    /// Enter on a row (T3.1 — the M5 descend wiring): pushes
    /// <see cref="DiveScene"/> for the selected row's dungeon id
    /// (<see cref="_rowDungeonIds"/>) and raises the resume-resync flag (the
    /// pop frame's held Esc must not phantom-pop this list to town). Guarded
    /// by the born-mid-flow gate (<see cref="_acceptActivations"/>): the
    /// Enter that pushed this scene is still held on frame 1 and MenuList
    /// seeds all-up, so that frame's activation is dropped — a fresh later
    /// Enter on the list descends normally. The D9 placeholder toast retired
    /// with T3.1.
    /// </summary>
    private void OnDungeonActivated(int index)
    {
        if (!_acceptActivations)
        {
            return; // the born-mid-flow gate (the file header)
        }

        if (index < 0 || index >= _rowDungeonIds.Count)
        {
            return; // defensive — unreachable via MenuList's dim/bounds guard
        }

        _resumeResync = true; // raised before the push (the pop frame resyncs)
        _host.PushScene(new DiveScene(_host, _rowDungeonIds[index]));
    }
}
