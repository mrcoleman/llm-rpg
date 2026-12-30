using LlmRpg.Core.Themes;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// M2 T5.4 + M3 T3.4 + M4 T3.4 — the Castle (spec A.4 §7's castle row + §7.1's
// flavor paragraph; D1/D6/D11 + M4's D1/D11): the scene town pushes on the
// Castle row (T4.1's routing seam — T5.4 swapped case Castle's arrival-
// milestone toast for this push). The audience hall renders the campaign's
// castle VARIANT's display name + tone (§7.1: "the variant drives flavor
// only"; CastleCatalog's eight v1 variants) over the three role-slot rows
// (T3.4 — Ruler/Warden/Sage, §7.1: stable engine ids castle_ruler /
// castle_warden / castle_sage; the role-generic personas + the castle variant
// hint ship via T3.2's InjectCastlePersonaHints — D6; the occupant
// identities/portraits ship in the variant packs, M7).
//
// M4 T3.4 — THE RULER STORY-QUEST FLOW (the card's dispatch reconciliation):
// M3 T3.4 wired ALL THREE role rows to DialogScene, so this card's flow RIDES
// ALONGSIDE the shipped spoken-Ruler conversation rather than replacing it.
// The Ruler row now reads "Ruler — story quests" and activates the
// deterministic StoryQuests subview (no inference — every value is a pure
// function of the loaded records; the spoken Ruler conversation stays
// reachable via the "Talk to the Ruler" row inside the subview, which pushes
// DialogScene("castle_ruler") exactly as M3 shipped — T4.1's Ruler
// conversation application depends on that path). The Warden/Sage rows stay
// AS-IS (M3/M6: Warden → "castle_warden", Sage → "castle_sage", both pushing
// DialogScene unchanged).
//
// STORY-QUESTS SUBVIEW (M4 T3.4 — the card): rows come from
// QuestOps.VisibleQuests(TownState.World) filtered to the STORY quests (the
// arc quest's Kind == "story" — content joins TownState.Arc by id: D5, world
// entries are the live status/visibility, arc carries title/flags/reward;
// posted side quests live on T3.5's tavern board, not here). Row shapes
// (label = quest title, right-aligned detail = the card's status):
//   active           → "{n}/{total} flags" progress (n = arc-declared flags
//                      whose names are in TownState.World.Flags; total =
//                      quest.Flags.Count — Enter is a no-op, no turn-in before
//                      the flags fire);
//   ready_to_turn_in → "Turn in quest" — Enter runs QuestOps.TurnIn(arc,
//                      world, inv, id), applies the NEW World/Inventory to
//                      TownState, fires host.Autosave() (§5.2's quest-state-
//                      change trigger — D11) and toasts the reward summary (+
//                      "The Ruler has new work." when a successor unlocked);
//   completed        → "Completed" DIM (MenuRow.Dim — navigation skips it, it
//                      never activates);
//   none visible     → the dim card-exact line "No story quests yet."
// The "Talk to the Ruler" row sits LAST (the GuildScene talk-last placement;
// the Ruler conversation rides alongside the deterministic flow). CORRUPT-
// SAVE GUARD: a visible world entry missing from the arc degrades to a dim
// raw-id row instead of throwing from the row build (the QuestJournalScene
// judgment-call-1 precedent); unknown statuses render the raw status string
// (judgment-call-2 precedent).
//
// TURN-IN FACTS (verified against Core at dispatch — recorded for the smoke):
// QuestOps.TurnIn mutates NEITHER the arc NOR any input: it returns NEW
// (World, Inventory) records — the turned-in entry → completed, the story
// successor entry → visible + active (D1 auto-offer — the successor unlock
// lives in WORLD entries, not the arc), the reward applied via
// InventoryOps.ApplyRewards. It takes no arc output and never writes arc.json;
// the arc's content is immutable after CampaignFactory. So Autosave's four-
// file write set (meta/party/inventory/world — no WriteArc) persists the
// whole quest-state change here; T4.1's application layer owns explicit
// WriteArc/pre-computed Arc writes for dialog-created quests (D10/D5). The
// successor-unlocked toast detection compares the visible sets before/after.
//
// VARIANT RESOLUTION (GUARDED — the TownScene.ResolveCastleLabel
// precedent): meta.CastleVariant is resolved via CastleCatalog.ById,
// which throws ArgumentException on an unknown id (the catalog's idiom —
// NOT KeyNotFoundException). A corrupt/hand-written campaign.json could
// carry a bogus castle_variant; the resolution catches ArgumentException
// and degrades to the raw id as the display name + a generic tone
// (FallbackTone — the judgment-call fallback string; the starter
// campaigns always use a valid variant) instead of throwing from the
// scene ctor. The title takes the town-menu label shape "Castle —
// {DisplayName}" (the §7 row's shape — judgment call; it degrades
// cleanly on the fallback path too).
//
// FLAVOR (D1 — §7.1): the castle's flavor IS the variant's DisplayName +
// Tone — the Tone renders as the centered flavor line under the title
// ("the variant drives flavor only"). In the StoryQuests subview that line
// is replaced by the subview label "Story quests" (the mode cue). NO NPC
// flavor placeholder is invented (the D1 no-inference rule).
//
// HEADERBAR (judgment call — the card leaves it open): ADDED for scene-
// family consistency (every town location screen — town hub, guild, shop,
// inn, cathedral, tavern — carries a live HeaderBar; a headerless castle
// screen would stand out in the orchestrator's side-by-side smoke). The ctor
// guards the records it reads: Meta (the CastleVariant id + the header's
// day/time segment), Inventory (the header's currency readout + the turn-in
// op), World (the quest rows + flag progress + the turn-in op) and Arc (the
// quest content + TurnIn's declared flags/reward). Party is NOT read (no
// roster ops here) and NOT guarded. RefreshHeader syncs the World/Inventory
// cache from the live TownState every frame — a pushed DialogScene CAN
// mutate those records (give_item/take_item/set_flag), and the turn-in op
// writes World/Inventory back to TownState, so a stale cache would clobber a
// dialog turn (the CastleScene side of the DD-T34-6 cache-staleness note —
// closed here).
//
// TOASTS + AUTOSAVE (M4 T3.4 — supersedes M2/M3's "No services" note): the
// Ruler turn-in is the ONE op on this scene — a successful TurnIn replaces
// TownState.World + TownState.Inventory and fires host.Autosave() (the §5.2
// "quest state change" trigger — D11; an explicit action, never per frame)
// and toasts the reward summary (+ the successor line). Pure navigation
// (role list, subview entry, Esc, Talk-to-Ruler push/pop) fires NO Autosave.
// The ToastStack band (ToastRows=2 — the shared convention) carries the
// reward toast + the optional "The Ruler has new work." successor toast.
//
// GLYPHS (the T5.2/T5.3 precedent): no row here uses an arrow (arrows are
// NOT inside the Dialogue font's regions — none needed); the em dash ("—")
// and "·" glyphs ARE in the regions — used verbatim (the title's "Castle
// — {DisplayName}" separator, the Ruler row's separator and the toast
// separator); a "?" never renders.
//
// INPUT CONTRACT (the phase-4/5 shared set + the T3.2/T3.3 mode discipline):
// TWO MenuLists (the role list + the StoryQuests list) share the menu
// rectangle. EVERY list is fed EVERY frame (the GuildScene/QuestJournalScene
// Feed helper — the not-driven feed keeps edge bookkeeping fresh and restores
// the selection); the activation handlers gate on `_frameMode` (the mode at
// the frame's START — exactly ONE mode transition per frame) and on the
// born-mid-flow gate (`_acceptActivations` — the Enter that pushed this scene
// from town is likely still held on frame 1; frame 2+ accepts). Esc is the
// scene's (UiKit.JustPressed — held fires once) and MODE-AWARE: StoryQuests
// → RoleList; RoleList → PopScene (town). `_resumeResync` (the TownScene/
// GuildScene precedent) is raised on every DialogScene push (PushTalk —
// Warden/Sage role rows + the subview's Talk row) so the dialog's pop Esc
// cannot phantom this scene's Esc edge. The menu's own Up/Down/Enter edge
// bookkeeping is refreshed every frame by Feed.
//
// THREADING CONTRACT (Game1 / reuse map §4): the ctor reads NO files —
// TownState is already loaded (the title's create/load filled all five
// records; the ctor guards Meta/Inventory/World/Arc EXPLICITLY with a loud
// named-field InvalidOperationException — a null is a host bug, not player
// input, the TownScene/QuestJournalScene convention). Update/Draw touch
// render-thread state only except the ONE explicit turn-in Autosave (the
// POC-2 synchronous-save precedent — an explicit action, never per frame).
//
// LAYOUT (1024×600, Margin 16 — the card's guidance): header band
// (HeaderBar — 36 px, TownScene/ShopScene's precedent) → the centered
// title line ("Castle — {DisplayName}", the §7 row shape) → the variant's
// Tone flavor line in RoleList mode (the subview label "Story quests" in
// StoryQuests mode — §7.1's flavor beat, the GuildScene title-beat shape)
// → the role-slot / story-quest MenuList → the toast band (ToastRows=2) →
// the bottom-anchored hint strip. The band/line positions are computed in
// the ctor from the font's LineSpacing (the degraded fallback when the host
// font failed to load — Draw degrades to a cleared screen anyway).
//
// M7 T4.8 — THE CASTLE PACK ART (D8; §15.7-B's pack contents): the
// campaign variant's art rides the scene through the T4.1 loader — the
// INTERIOR backdrop stretched full-window behind everything (the TownScene
// T4.5 slot precedent; the EXTERIOR art has NO scene slot in v1 — the
// castle scene IS the interior audience hall, the single-view escape the
// T4.5 location-arts note documents: manifest-covered + loader-servable,
// undrawn), the SIGIL beside the centered title line (§15.6's
// "sigil/banner UI art"), the three OCCUPANT portraits (the §7.1 role
// slots — the RoleList-mode court triptych between the flavor line and the
// menu; StoryQuests keeps the full menu budget — SetMode swaps the list
// bounds), and the AMBIENT loop (enter/exit lifecycle — the DiveScene T4.3
// precedent: first-frame start, Esc → town stop). The v1 four
// (PortraitCatalog.V1CastleVariants) have pack art; the other four + a
// corrupt id take the DOCUMENTED PLACEHOLDER path (D8): cleared backdrop,
// generic diamond sigil, tinted occupant placeholders, silent ambience —
// no code restriction on the variant choice (that's M6 territory). The
// variant id stays the ONLY campaign state (§15.6 — no new campaign
// field). All loads are LoadContent-only (the T4.1 contract); absent art
// keeps rule 9 green (null + a Missing record).

/// <summary>
/// M2 T5.4 + M3 T3.4 + M4 T3.4 — the Castle (spec §7's castle row + §7.1's
/// flavor paragraph / A.4): the scene town's routing seam pushes on the
/// Castle row. An audience-hall screen — the campaign's castle variant's
/// display name + tone (§7.1: "the variant drives flavor only"; <see
/// cref="CastleCatalog"/>'s eight v1 variants, GUARDED against a bogus
/// castle_variant — the TownScene.ResolveCastleLabel precedent: a bad id
/// degrades to the raw id + a generic tone, never a crash) over the three
/// role-slot rows (Ruler / Warden / Sage). M4 T3.4 — the Ruler row
/// ("Ruler — story quests") opens the deterministic StoryQuests subview: the
/// visible story quests from <see cref="TownState.World"/> joined with
/// <see cref="TownState.Arc"/> ("{n}/{total} flags" progress for active
/// quests; "Turn in quest" on ready_to_turn_in → <see cref="QuestOps.TurnIn"/>
/// + TownState world/inventory replace + <see cref="TownGame.Autosave"/> +
/// reward/successor toasts; completed dim; empty line) plus the "Talk to the
/// Ruler" row that keeps M3's spoken <see cref="DialogScene"/> reachable.
/// Warden/Sage rows stay M3 talk rows. Esc walks StoryQuests → RoleList →
/// town (the scene never exits the game — ExitRequested stays false).
/// </summary>
/// <remarks>
/// <para>
/// The scene requires a loaded TownState (the title's all-or-nothing
/// create/load fills all five file-backed records before town pushes); the
/// ctor guards the four records it reads (Meta — the CastleVariant id + the
/// header's day/time segment; Inventory — the header's currency readout +
/// the turn-in op; World — the quest rows + flag progress + the turn-in op;
/// Arc — the quest content + TurnIn's declared flags/reward) EXPLICITLY — a
/// null fails loudly with a named-field message instead of a bare
/// NullReferenceException (a null is a host bug, not player input — the
/// TownScene/QuestJournalScene convention). Party is NOT read (no roster ops
/// here) and NOT guarded. Corrupt world/arc disagreements degrade (dim
/// raw-id row / raw status) instead of throwing from the row build. The
/// castle's flavor is the variant's DisplayName + Tone (§7.1) — no NPC
/// placeholder is invented (D1).
/// </para>
/// </remarks>
public sealed class CastleScene : ITownScene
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

    // M7 T4.8 — the castle pack art (D8; the file header's T4.8 paragraph):
    // the sigil square beside the title, the court triptych's portrait
    // squares + their gaps (the RoleList-mode beat between the flavor line
    // and the menu), and the generic sigil's diamond-mask size. All painted
    // pack art is 512×512 (the manifest contract) — square → square draws
    // stretch uniformly (no cover-crop needed).
    private const int SigilSize = 28;         // the sigil square (the title band's height − 2)
    private const int SigilGap = 10;          // gap: the sigil ↔ the title text
    private const int PortraitSize = 64;      // the occupant portrait square (the court triptych)
    private const int PortraitGap = 12;       // gap between the three portrait squares
    private const int PortraitBandGap = 8;    // gap: the flavor line ↔ the triptych / the triptych ↔ the menu
    private const int GenericSigilPixels = 16; // the generic sigil's diamond mask (built in LoadContent)

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (the ctor's band sizing — Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the title prefix (the §7 row's "Castle — {DisplayName}" shape;
    // the em dash IS in the font's regions), the three role-row labels
    // (M4 T3.4 re-points the Ruler row to the story-quest subview — the
    // card's exact "Ruler — story quests"; Warden/Sage keep M3's talk rows),
    // the Ruler subview's strings (the subview label, the card's exact empty
    // line, the two status details, the M3 dialogue ride-along row and the
    // turn-in toasts) and the hint. The keys are named by WORD in the hint
    // (the arrows ↑/↓ and → are NOT inside the Dialogue font's regions;
    // "·" and the em dash are).
    private static string RulerRowText => Loc.Get("Castle_RulerRow");
    private static string WardenRowText => Loc.Get("Castle_WardenRow");
    private static string SageRowText => Loc.Get("Castle_SageRow");
    private static string TalkToRulerRowText => Loc.Get("Castle_TalkToRulerRow");
    private static string StoryQuestsTitleText => Loc.Get("Castle_StoryQuestsTitle");
    private static string NoStoryQuestsText => Loc.Get("Castle_NoStoryQuests");
    private static string TurnInDetailText => Loc.Get("Castle_TurnInDetail");
    private static string CompletedDetailText => Loc.Get("Castle_CompletedDetail");
    private static string QuestCompleteText => Loc.Get("Castle_QuestComplete");
    private static string NewWorkToastText => Loc.Get("Castle_NewWorkToast");
    private static string HintText => Loc.Get("Castle_Hint");

    // The guarded castle-variant fallback (the TownScene.ResolveCastleLabel
    // precedent — a bogus castle_variant degrades, never crashes): the raw
    // id stands in as the display name; the flavor line gets this GENERIC
    // tone (the judgment-call string — neutral stone-and-halls imagery that
    // invents no variant identity; the Tone register is a lowercase
    // descriptive phrase, which this mirrors).
    private static string FallbackTone => Loc.Get("Castle_FallbackTone");

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>
    /// The scene's two modes (the QuestJournalScene/GuildScene state-machine
    /// shape): RoleList drives the three role rows; StoryQuests drives the
    /// Ruler subview's story-quest rows + the Talk-to-Ruler row.
    /// </summary>
    private enum CastleMode
    {
        RoleList,
        StoryQuests,
    }

    private readonly TownGame _host;

    // The loaded records — guarded in the ctor (a null is a host bug).
    // Meta is read-only here; World and Inventory are REPLACED by the turn-in
    // commit AND synced from TownState every frame in RefreshHeader (a
    // dialog turn can mutate them — the DD-T34-6 cache-staleness guard).
    // Arc content is immutable after CampaignFactory (TurnIn returns no arc
    // — the successor unlock lives in world entries; D5). Party is NOT read.
    private CampaignMeta _meta;
    private InventoryFile _inventory;
    private WorldState _world;
    private readonly StoryArcFile _arc;

    // The ctor-resolved variant flavor (ResolveVariant — the guarded
    // CastleCatalog.ById): the display name (the raw id on the fallback
    // path) + the tone line (the variant's Tone, or FallbackTone). The
    // title string is built once from the display name (static data — no op
    // mutates the variant, so there is no rebuild path).
    private readonly string _displayName;
    private readonly string _tone;
    private readonly string _titleText;

    // The ctor-computed layout anchors (the TownScene precedent): _band =
    // one text row's height; _titleY/_flavorY = the title's / the flavor
    // line's y.
    private readonly int _band;
    private readonly int _titleY;
    private readonly int _flavorY;

    // M7 T4.8 — the RoleList menu sits below the court triptych (the
    // portrait band between the flavor line and the menu; SetMode swaps the
    // list bounds per mode — StoryQuests keeps the FULL budget, the
    // triptych is a RoleList-only beat).
    private readonly int _portraitBandY;
    private readonly Rectangle _roleListBounds;
    private readonly Rectangle _storyBounds;

    // The T3.2 widgets — the card's list. The HeaderBar is refreshed every
    // frame (RefreshHeader); the role list carries the three role rows; the
    // story list (M4 T3.4) carries the Ruler subview's rows and shares the
    // role list's rectangle (one mode draws at a time).
    private readonly HeaderBar _header;
    private readonly MenuList _list;
    private readonly MenuList _storyList;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    // The story list's backing entries — QuestOps.VisibleQuests(World)
    // filtered to Kind == "story" (with the corrupt-save dim fallback),
    // PARALLEL to the story menu's quest rows 1:1 (the Talk row sits AFTER
    // them; the empty placeholder only when there are no quest rows).
    private readonly List<QuestEntry> _storyEntries = [];

    // The Talk-to-Ruler row's index inside the story list (set on every
    // rebuild — always the LAST row; the GuildScene talk-last placement).
    private int _storyTalkIndex;

    private CastleMode _mode = CastleMode.RoleList;

    // The mode at the TOP of the current frame (set first thing in Update —
    // the GuildScene/QuestJournalScene discipline): the activation handlers
    // gate on THIS, so exactly ONE mode transition can happen per frame and a
    // not-driven list's feed cannot act.
    private CastleMode _frameMode = CastleMode.RoleList;

    // The born-mid-flow activation gate (the input contract above): the
    // first fed frame drops every activation (the town Enter is likely
    // still held), frame 2+ accepts.
    private bool _acceptActivations;

    // The scene-level edge bookkeeping for Esc (the lists own their own
    // Up/Down/Enter edges — the JustPressed pattern, a held key fires once).
    private KeyboardState _previousKeyboard = new();

    // The resume resync (the TownScene.PushTownScene precedent, on the
    // location-scene side): the Warden/Sage role rows AND the subview's
    // Talk-to-Ruler row PUSH DialogScene and this scene's Esc bookkeeping
    // freezes while the dialog is on top — the dialog's pop key (Esc) may
    // still be held on the pop frame, reading as a fresh Esc edge against
    // the frozen bookkeeping and popping this scene one level too soon (the
    // M3 smoke's phantom double-pop). Raised on every PushTalk; the consumer
    // is the top of Update.
    private bool _resumeResync;

    // The single 1×1 white texture every widget fill/border tints from
    // (LoadContent — the TitleScene pattern; no per-frame creation).
    private Texture2D _whiteTexture = null!;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;
    private string _talkBackdropPath = TownChrome.LocationArtPath("castle");

    // M7 T4.8 — the castle pack art + the ambient loop (the T4.1
    // LoadContent-only contract; null/absent → the documented placeholder
    // path, rule 9 — D8). _occupantArt is 1:1 with PortraitCatalog.
    // OccupantRoles (ruler/warden/sage — the §7.1 role slots' order, which
    // matches the role rows'). The ambient effect is WAV (LoadSfx's
    // whitelist); the owner-supply gap means silence everywhere today —
    // the null path is the verifiable tier.
    private Texture2D? _castleInterior;   // the variant's interior backdrop (null → the cleared background)
    private Texture2D? _castleSigil;      // the variant's sigil (null → the generic diamond placeholder)
    private Texture2D? _genericSigil;     // the diamond mask (built in LoadContent — always non-null after)
    private readonly Texture2D?[] _occupantArt = new Texture2D?[PortraitCatalog.OccupantRoles.Count];
    private SoundEffect? _ambientEffect;  // the variant's ambient loop (absent → silence)
    private SoundEffectInstance? _ambientLoop;
    private bool _ambientPending;         // start the loop on the first Update (the DiveScene T4.3 precedent)

    /// <summary>
    /// Always false — the scene NEVER exits the game (the card: Esc → town).
    /// The RoleList mode's Escape edge pops the host's scene stack
    /// (<see cref="TownGame.PopScene"/>) back to the town hub; the
    /// StoryQuests mode's Escape walks back to the role list first (the
    /// mode-aware chain). Town's resume-resync flag (raised by TownScene's
    /// push of this scene) covers the pop frame's held key on the town side.
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (Meta
    /// behind the CastleVariant id + the header's day/time segment,
    /// Inventory + World behind the header readout, the story-quest rows and
    /// the turn-in op, Arc behind the quest content), <see
    /// cref="TownGame.Autosave"/> (the turn-in's quest-state-change trigger
    /// — D11), <see cref="TownGame.PopScene"/> (the Esc → town transition)
    /// and the internal Batch/Font render accessors. REQUIREMENT: the host's
    /// TownState is loaded (the title's all-or-nothing create/load fills all
    /// five records before town pushes). The ctor guards the FOUR records it
    /// reads EXPLICITLY: a null fails loudly with a named-field
    /// <see cref="InvalidOperationException"/> (a host bug, not player
    /// input — the TownScene/QuestJournalScene convention), never a bare
    /// NullReferenceException from the layout math. Party is NOT read (no
    /// roster ops) and NOT guarded.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not loaded (a null Meta/Inventory/World/Arc
    /// — unreachable via town's push path; a host bug).
    /// </exception>
    public CastleScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        // The explicit null guards (the card's rule — the TownScene/
        // GuildScene/QuestJournalScene convention): town pushes this scene
        // only with a campaign loaded, so a null here fails LOUDLY with a
        // named-field message instead of a bare NullReferenceException from
        // the layout math (or from the row build). NOT TitleScene's
        // degrade-gracefully style: that style guards corrupt PLAYER-editable
        // saves; fabricating default records here would INVENT data and hide
        // the host bug. Party is NOT read (no roster ops here) and NOT
        // guarded.
        _meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes CastleScene (a host bug, not player input).");
        _inventory = host.TownState.Inventory
            ?? throw new InvalidOperationException(
                "TownState.Inventory is null — the host must load a campaign before town pushes CastleScene (a host bug, not player input).");
        _world = host.TownState.World
            ?? throw new InvalidOperationException(
                "TownState.World is null — the host must load a campaign before town pushes CastleScene (a host bug, not player input).");
        _arc = host.TownState.Arc
            ?? throw new InvalidOperationException(
                "TownState.Arc is null — the host must fill TownState.Arc (T3.1's ReadArc fill, D12) before town pushes CastleScene (a host bug, not player input).");

        // The guarded variant resolution (the TownScene.ResolveCastleLabel
        // precedent — CastleCatalog.ById throws ArgumentException on an
        // unknown id; a corrupt/hand-written campaign.json could carry a
        // bogus castle_variant, and the scene ctor never crashes on it).
        (_displayName, _tone) = ResolveVariant(_meta.CastleVariant);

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
        // row budget (ToastRows) caps the stack (the turn-in's reward +
        // successor toasts are the two rows).
        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        // Both lists span the full content width (the inn/tavern precedent),
        // running to the toast band. M7 T4.8 — the RoleList menu sits below
        // the court triptych (the portrait band between the flavor line and
        // the menu); the StoryQuests list keeps the FULL budget (the subview
        // carries the quest rows + the Talk row — SetMode swaps the bounds
        // per mode; the triptych is a RoleList-only beat).
        int listHeight = Math.Max(_band, toastTop - ToastGap - listY);
        _storyBounds = new Rectangle(Margin, listY, VirtualScreen.Width - 2 * Margin, listHeight);

        _portraitBandY = _flavorY + _band + PortraitBandGap;
        int roleListY = _portraitBandY + PortraitSize + PortraitBandGap;
        _roleListBounds = new Rectangle(
            Margin, roleListY, VirtualScreen.Width - 2 * Margin,
            Math.Max(_band, toastTop - ToastGap - roleListY));

        // The title string (static — no op mutates the variant).
        _titleText = Loc.Format("Castle_Title", _displayName);

        _header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            _meta.Day, _meta.Time, _inventory.Gold, _inventory.AmberShards);

        _list = new MenuList(_roleListBounds, []);
        _list.Activated += OnListActivated;

        _storyList = new MenuList(_storyBounds, []);
        _storyList.Activated += OnStoryActivated;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            HintText);

        _toasts = new ToastStack(
            new Rectangle(Margin, toastTop, VirtualScreen.Width - 2 * Margin, ToastRows * _band),
            ToastRows);

        BuildRows();       // the three role rows (Ruler subview + Warden/Sage talk rows)
        RebuildStoryRows(); // the Ruler subview's rows (rebuilt on every entry + after a turn-in)
    }

    /// <summary>
    /// Creates the single 1×1 white texture every widget fill/border tints
    /// from (the TitleScene pattern — no per-frame texture creation) + loads
    /// the castle pack art through the host's AssetLoader (M7 T4.8 — the
    /// T4.1 LoadContent-only contract). The host provides the shared
    /// SpriteBatch + Dialogue font.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        // M7 T4.8 — the pack art (the v1-four guard:
        // PortraitCatalog.V1CastleVariants via ResolvePackVariantId; a
        // non-v1 or corrupt variant id leaves every field null → the
        // documented placeholder path, D8 — the variant id stays the ONLY
        // campaign state, §15.6). The interior/sigil/occupant art is painted
        // 512×512 (the manifest contract); the ambient loop is WAV
        // (LoadSfx's whitelist) — absent → silence (the owner-supply gap;
        // rule 9). The EXTERIOR art has NO scene slot in v1 (the castle
        // scene IS the interior audience hall — the single-view escape the
        // T4.5 location-arts note documents): it stays manifest-covered +
        // loader-servable, undrawn. Inside the v1 guard,
        // CastleOccupantKey cannot throw (the variant resolved + the roles
        // come from the catalog's own list).
        _cardArt = HeroCardArt.Load(_host.Assets);
        string? variantId = ResolvePackVariantId(_meta.CastleVariant);
        if (variantId is not null)
        {
            _castleInterior = _host.Assets.LoadTexture($"castles/{variantId}/interior.png");
            _talkBackdropPath = $"castles/{variantId}/interior.png";
            _castleSigil = _host.Assets.LoadTexture($"castles/{variantId}/sigil.png");

            for (int i = 0; i < PortraitCatalog.OccupantRoles.Count; i++)
            {
                _occupantArt[i] = _host.Assets.LoadTexture(
                    PortraitCatalog.CastleOccupantKey(_meta.CastleVariant, PortraitCatalog.OccupantRoles[i])!);
            }

            _ambientEffect = _host.Assets.LoadSfx($"castles/{variantId}/ambient.wav");
        }
        else
        {
            _castleInterior = TownChrome.LoadLocation(_host.Assets, "castle");
        }

        // The generic sigil's diamond mask (the D8 placeholder — a filled
        // 16×16 diamond, |dx|+|dy| ≤ 7.5, tinted gold at draw).
        int n = GenericSigilPixels;
        Color[] mask = new Color[n * n];
        float center = (n - 1) / 2f;
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                mask[y * n + x] = MathF.Abs(x - center) + MathF.Abs(y - center) <= 7.5f
                    ? Color.White
                    : Color.Transparent;
            }
        }

        _genericSigil = new Texture2D(graphicsDevice, n, n);
        _genericSigil.SetData(mask);

        // The ambient loop starts on the first Update frame (the DiveScene
        // T4.3 precedent — the audio device is ready in the game loop).
        _ambientPending = _ambientEffect is not null;
    }

    /// <summary>
    /// One frame of scene logic — no file IO except the ONE turn-in
    /// Autosave() on an explicit action (the threading contract in the file
    /// header). The mode gates what acts: BOTH lists are fed every frame (the
    /// Feed helper — the GuildScene/QuestJournalScene discipline), the Esc
    /// edge is mode-aware (StoryQuests → RoleList; RoleList → PopScene), and
    /// the HeaderBar refreshes from the live TownState-synced cache.
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        _frameMode = _mode; // the activation handlers gate on the frame's STARTING mode (the field doc)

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

        // M7 T4.8 — the ambient loop starts exactly once, on the first frame
        // (the DiveScene T4.3 precedent; absent effect → _ambientPending
        // stays false → silence, rule 9).
        if (_ambientPending)
        {
            _ambientPending = false;
            StartAmbient();
        }

        RefreshHeader();

        // Feed both lists every frame — the not-driven list's edge
        // bookkeeping stays fresh and its selection is restored, so a key
        // held across a mode switch cannot phantom-activate and the
        // not-driven list cannot act (its handler is _frameMode-gated).
        Feed(_list, _mode == CastleMode.RoleList, keyboard);
        Feed(_storyList, _mode == CastleMode.StoryQuests, keyboard);

        _acceptActivations = true; // frame 2+ accepts — the born-mid-flow gate (the file header)

        switch (_mode)
        {
            case CastleMode.RoleList:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    StopAmbient(); // M7 T4.8 — the loop stops as the scene pops (the ONLY exit — the DiveScene exit-seam precedent)
                    _host.PopScene(); // Esc → town (the card — the ONLY exit; the scene never exits the game)
                }

                break;

            case CastleMode.StoryQuests:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(CastleMode.RoleList); // one level back (the mode-aware Esc chain)
                }

                break;
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// One frame of scene rendering — clear + the interior backdrop
    /// (M7 T4.8) + the header band + the centered title + the sigil beside
    /// it + the mode's flavor/subview line + the RoleList-mode court
    /// triptych + the mode's menu + the hint + the toasts, ONE Begin/End per
    /// frame (the POC-2 pattern). Mirrors Game1's font degradation: no font
    /// → cleared screen, no text (the failure was logged once in the host's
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

        TownChrome.DrawBackdrop(batch, _whiteTexture, _castleInterior);
        TownChrome.DrawOuterFrame(batch, _whiteTexture, _cardArt);

        _header.Draw(ctx);

        // The title beat (the GuildScene shape): the "Castle —
        // {DisplayName}" title (§7's row shape), then the variant's Tone as
        // the flavor line in RoleList mode (§7.1 — "the variant drives
        // flavor only"), or the StoryQuests subview label as the mode cue.
        DrawCentered(ctx, _titleText, _titleY, UiKit.PrimaryTextColor);

        // M7 T4.8 — the sigil beside the title (§15.6's "sigil/banner UI
        // art"): the variant's painted sigil stretched into the square, or
        // the generic diamond placeholder (non-v1/absent — D8). Left of the
        // centered title text, clamped to the margin (the titles are short;
        // the clamp only guards a corrupt raw-id title).
        float titleWidth = font.MeasureString(_titleText).X;
        float sigilX = Math.Max(Margin, (VirtualScreen.Width - titleWidth) / 2f - SigilSize - SigilGap);
        bool paintedSigil = _castleSigil is not null;
        ctx.Batch.Draw(
            paintedSigil ? _castleSigil! : _genericSigil!,
            new Rectangle((int)sigilX, _titleY + (_band - SigilSize) / 2, SigilSize, SigilSize),
            paintedSigil ? Color.White : UiKit.SelectionTextColor);

        DrawCentered(
            ctx,
            _mode == CastleMode.RoleList ? _tone : StoryQuestsTitleText,
            _flavorY,
            UiKit.DetailTextColor);

        switch (_mode)
        {
            case CastleMode.RoleList:
                DrawCourtTriptych(ctx); // M7 T4.8 — the §7.1 role slots above the menu
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _list.Bounds);
                _list.Draw(ctx);
                break;

            case CastleMode.StoryQuests:
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _storyList.Bounds);
                _storyList.Draw(ctx);
                break;
        }

        _hint.Draw(ctx);
        _toasts.Draw(ctx);
        batch.End();
    }

    /// <summary>
    /// Refreshes the HeaderBar AND syncs the World/Inventory cache from the
    /// live TownState — called every frame from Update. The sync closes the
    /// DD-T34-6 cache-staleness class on the castle side: a pushed
    /// DialogScene CAN mutate TownState.World/Inventory (give_item/take_item/
    /// set_flag), and a stale cache would clobber those changes when the
    /// Ruler turn-in writes World/Inventory back (or show stale flag
    /// progress). Meta is static during the scene (no time advance), so it
    /// stays ctor-guarded. The ctor guards Meta/Inventory/World/Arc and
    /// nothing nulls them while this scene is on top.
    /// </summary>
    private void RefreshHeader()
    {
        if (_host.TownState.World is { } world)
        {
            _world = world;
        }

        if (_host.TownState.Inventory is { } inventory)
        {
            _inventory = inventory;
        }

        _header.Day = _meta.Day;
        _header.Time = _meta.Time;
        _header.Gold = _inventory.Gold;
        _header.AmberShards = _inventory.AmberShards;
    }

    /// <summary>
    /// Builds the role-slot rows (the ctor ONLY — the role rows are static:
    /// no rebuild path). M4 T3.4: the Ruler row ("Ruler — story quests")
    /// opens the deterministic StoryQuests subview; Warden/Sage keep M3's
    /// DialogScene talk rows. All three rows are enabled → the initial
    /// selection is row 0 (MenuList's FirstSelectable).
    /// </summary>
    private void BuildRows()
    {
        _list.Rows =
        [
            new MenuRow(RulerRowText),  // M4 T3.4 — opens the StoryQuests subview (the Talk-to-Ruler row there keeps M3's dialog)
            new MenuRow(WardenRowText), // M3 T3.4 talk row — pushes DialogScene("castle_warden") (§7.1)
            new MenuRow(SageRowText),   // M3 T3.4 talk row — pushes DialogScene("castle_sage") (§7.1)
        ];
    }

    /// <summary>
    /// Feeds one list the frame's keyboard and restores its selection when
    /// the list is NOT the driven mode's (the GuildScene/QuestJournalScene
    /// Feed — the every-frame feed keeps the widget's edge bookkeeping
    /// fresh, while the restore cancels the selection drift the feed would
    /// otherwise cause on a list the player is not driving).
    /// </summary>
    private static void Feed(MenuList list, bool driven, KeyboardState keyboard)
    {
        if (driven)
        {
            list.Update(keyboard);
            return;
        }

        int selected = list.SelectedIndex;
        list.Update(keyboard);
        list.Select(selected); // -1 (empty/all-dim) and unchanged indices are no-ops
    }

    /// <summary>The mode switch in one step (the QuestJournalScene SetMode shape).</summary>
    private void SetMode(CastleMode mode)
    {
        _mode = mode;

        // M7 T4.8 — the mode's list bounds: RoleList sits below the court
        // triptych; StoryQuests keeps the full budget (the triptych is a
        // RoleList-only beat — the subview's quest rows keep every pixel).
        Rectangle bounds = mode == CastleMode.RoleList ? _roleListBounds : _storyBounds;
        _list.Bounds = bounds;
        _storyList.Bounds = bounds;
    }

    /// <summary>
    /// Enter on the role list (born-gate + frame-mode gated — the input
    /// contract in the file header): row 0 opens the Ruler StoryQuests
    /// subview; rows 1/2 push <see cref="DialogScene"/> with the §7.1 role
    /// slots' stable engine ids (castle_warden / castle_sage — T3.3's ctor
    /// guards the id against the roster). No row is dim, so the activated
    /// index is always 0–2. The castle variant hint on the role personas is
    /// T3.2's InjectCastlePersonaHints (D6) — this scene only pushes.
    /// </summary>
    private void OnListActivated(int index)
    {
        if (!_acceptActivations || _frameMode != CastleMode.RoleList)
        {
            return; // the born-mid-flow gate + the inactive-mode gate (the file header)
        }

        switch (index)
        {
            case 0:
                PushTalk("castle_ruler");
                break;

            case 1:
                PushTalk("castle_warden");
                break;

            case 2:
                PushTalk("castle_sage");
                break;
        }
    }

    /// <summary>
    /// Opens the Ruler StoryQuests subview: rebuilds the rows from the live
    /// world/arc (the ctor + every entry — a dialog turn may have changed
    /// the statuses/flags since the last visit) and switches the mode. The
    /// list is state-preserved across entries via the Rows setter's silent
    /// revalidation (the first entry lands on the first selectable row).
    /// </summary>
    private void EnterStoryQuests()
    {
        RebuildStoryRows();
        SetMode(CastleMode.StoryQuests);
    }

    /// <summary>
    /// Rebuilds the StoryQuests subview's rows from
    /// <see cref="QuestOps.VisibleQuests"/> (world order, D5 — the live
    /// state) filtered to the arc's story quests (content join by id):
    ///   active           → title + "{n}/{total} flags" progress detail
    ///   ready_to_turn_in → title + "Turn in quest" detail (Enter commits)
    ///   completed        → title + "Completed" detail, DIM
    ///   missing arc row  → raw id DIM (the corrupt-save degradation)
    ///   none visible     → the dim card-exact "No story quests yet." row
    /// The "Talk to the Ruler" row is appended LAST (M3's spoken-dialog
    /// ride-along — _storyTalkIndex records it). _storyEntries parallels the
    /// quest rows 1:1 for the activation handler.
    /// </summary>
    private void RebuildStoryRows()
    {
        _storyEntries.Clear();
        var rows = new List<MenuRow>();

        foreach (QuestEntry entry in QuestOps.VisibleQuests(_world))
        {
            Quest? quest = FindArcQuest(_arc, entry.Id);
            if (quest is null)
            {
                // Corrupt-save degradation (judgment call 1 — world.json and
                // arc.json disagree): raw id, dim (no content/kind to act on).
                _storyEntries.Add(entry);
                rows.Add(new MenuRow(entry.Id, Dim: true));
                continue;
            }

            if (quest.Kind != "story")
            {
                continue; // side quests live on the tavern request board (T3.5)
            }

            _storyEntries.Add(entry);

            if (entry.Status == "completed")
            {
                rows.Add(new MenuRow(quest.Title, CompletedDetailText, Dim: true));
            }
            else if (entry.Status == "ready_to_turn_in")
            {
                rows.Add(new MenuRow(quest.Title, TurnInDetailText));
            }
            else if (entry.Status == "active")
            {
                rows.Add(new MenuRow(
                    quest.Title,
                    Loc.Format("Castle_QuestFlagsProgress", FiredFlagCount(quest), quest.Flags.Count)));
            }
            else
            {
                rows.Add(new MenuRow(quest.Title, entry.Status)); // corrupt-save degradation (judgment call 2)
            }
        }

        if (rows.Count == 0)
        {
            rows.Add(new MenuRow(NoStoryQuestsText, Dim: true)); // the card's exact empty line
        }

        _storyTalkIndex = rows.Count;
        rows.Add(new MenuRow(TalkToRulerRowText)); // M3's spoken Ruler conversation rides alongside
        _storyList.Rows = rows;
    }

    /// <summary>
    /// Enter on the StoryQuests list (born-gate + frame-mode gated): the
    /// Talk-to-Ruler row pushes <see cref="DialogScene"/> with castle_ruler
    /// (the M3 ride-along — the spoken Ruler conversation); a
    /// ready_to_turn_in quest row commits the turn-in; an active/completed
    /// row is a no-op (completed rows are dim and never activate anyway).
    /// </summary>
    private void OnStoryActivated(int index)
    {
        if (!_acceptActivations || _frameMode != CastleMode.StoryQuests)
        {
            return; // the born-mid-flow gate + the inactive-mode gate (the file header)
        }

        if (index == _storyTalkIndex)
        {
            PushTalk("castle_ruler"); // M3 T3.4's Ruler dialogue — rides alongside the deterministic flow
            return;
        }

        if (index < 0 || index >= _storyEntries.Count)
        {
            return; // defensive — unreachable via MenuList's dim guard
        }

        QuestEntry entry = _storyEntries[index];
        if (entry.Status != "ready_to_turn_in")
        {
            return; // active rows show progress only (no turn-in before the flags fire)
        }

        TurnInQuest(entry);
    }

    /// <summary>
    /// The Ruler turn-in (M4 T3.4 — the card): runs
    /// <see cref="QuestOps.TurnIn"/> (PURE — returns NEW World + Inventory;
    /// the arc is untouched — the successor unlock lives in world entries,
    /// so Autosave's four-file write set persists the whole change, no
    /// WriteArc), replaces <see cref="TownState.World"/> +
    /// <see cref="TownState.Inventory"/> + the scene cache, fires
    /// <see cref="TownGame.Autosave"/> (§5.2's quest-state-change trigger —
    /// D11; an explicit action, never per frame), toasts the reward summary
    /// (+ "The Ruler has new work." when a quest row flipped visible — the
    /// successor unlocked), and rebuilds the subview rows (the completed row
    /// dims, the successor appears active). A rejected op (corrupt save —
    /// the pure op throws BEFORE building) toasts the domain's message and
    /// leaves the state untouched (the GuildScene Commit convention).
    /// </summary>
    private void TurnInQuest(QuestEntry entry)
    {
        Quest? quest = FindArcQuest(_arc, entry.Id);
        if (quest is null)
        {
            return; // defensive — the row would be the dim missing-arc fallback
        }

        try
        {
            WorldState before = _world;
            (WorldState world, InventoryFile inv) = QuestOps.TurnIn(_arc, _world, _inventory, entry.Id);
            bool successorUnlocked = SuccessorUnlocked(before, world);

            _world = world;
            _inventory = inv;
            TownState state = _host.TownState;
            state.World = world;
            state.Inventory = inv;
            _host.Autosave(); // §5.2 quest-state-change trigger (D11) — world.json + inventory.json

            string summary = RewardSummary(quest.Reward);
            _toasts.Add(summary == "—"
                ? QuestCompleteText
                : Loc.Format("Castle_QuestCompleteReward", summary));
            if (successorUnlocked)
            {
                _toasts.Add(NewWorkToastText);
            }

            RebuildStoryRows();
        }
        catch (InvalidOperationException ex)
        {
            _toasts.Add(ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            _toasts.Add(ex.Message);
        }
        catch (ArgumentException ex)
        {
            _toasts.Add(ex.Message);
        }
    }

    /// <summary>
    /// The fired-flag count for a quest's progress detail: how many of the
    /// arc quest's declared flags are in the world's fired set (D12's merged
    /// flags). The total is <see cref="Quest.Flags"/>.Count.
    /// </summary>
    private int FiredFlagCount(Quest quest)
    {
        int fired = 0;
        foreach (FlagDecl flag in quest.Flags)
        {
            if (_world.Flags.Contains(flag.Name))
            {
                fired++;
            }
        }

        return fired;
    }

    /// <summary>
    /// True when a quest row flipped visible between <paramref name="before"/>
    /// and <paramref name="after"/> — the D1 story-successor unlock
    /// (<see cref="QuestOps.TurnIn"/> sets the successor entry visible+active;
    /// completed quests stay visible, so the new visible row is the
    /// successor). Drives the optional "The Ruler has new work." toast.
    /// </summary>
    private static bool SuccessorUnlocked(WorldState before, WorldState after)
    {
        foreach (QuestEntry row in after.Quests)
        {
            if (!row.Visible)
            {
                continue;
            }

            bool wasVisible = false;
            foreach (QuestEntry prior in before.Quests)
            {
                if (prior.Id == row.Id && prior.Visible)
                {
                    wasVisible = true;
                    break;
                }
            }

            if (!wasVisible)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The reward summary (the card's "reward summary" — the
    /// QuestJournalScene format): "{gold} gold" + one "{name} ×{qty}" part
    /// per item stack, joined with " · "; gold ≤ 0 parts drop and an empty
    /// reward renders "—".
    /// </summary>
    private static string RewardSummary(QuestReward reward)
    {
        var parts = new List<string>(3);
        if (reward.Gold > 0)
        {
            parts.Add(Loc.Format("Castle_RewardGold", reward.Gold));
        }

        foreach (InventoryItem item in reward.Items)
        {
            parts.Add(Loc.Format("Castle_RewardItem", ItemName(item.ItemId), item.Qty));
        }

        return parts.Count > 0 ? string.Join(Loc.Get("Castle_RewardSeparator"), parts) : "—";
    }

    /// <summary>
    /// The item's display name via <see cref="ItemCatalog.ById"/>,
    /// GUARDED (the QuestJournalScene item-guard precedent): an unknown id
    /// (a corrupt arc.json reward) falls back to the raw id instead of
    /// throwing from the commit path.
    /// </summary>
    private static string ItemName(string itemId)
    {
        try
        {
            return ItemCatalog.ById(itemId).Name;
        }
        catch (KeyNotFoundException)
        {
            return itemId;
        }
    }

    /// <summary>
    /// The arc content join (D5 — arc.json carries the full quest): the
    /// quest with <paramref name="questId"/>, or null when the arc does not
    /// carry it (judgment call 1 — the row degrades to a dim raw id).
    /// </summary>
    private static Quest? FindArcQuest(StoryArcFile arc, string questId)
    {
        foreach (Quest quest in arc.Quests)
        {
            if (quest.Id == questId)
            {
                return quest;
            }
        }

        return null;
    }

    /// <summary>
    /// Pushes <see cref="DialogScene"/> AND raises the resume-resync flag —
    /// EVERY dialog push goes through here (the Warden/Sage role rows AND the
    /// StoryQuests subview's Talk-to-Ruler row; the TownScene.PushTownScene
    /// precedent, location-scene side): the dialog's pop key (Esc) may still
    /// be held on the pop frame, and this scene's Esc bookkeeping froze while
    /// the dialog was on top — without the resync that held key reads as a
    /// fresh Esc edge and pops this scene one level too soon (the M3 smoke's
    /// phantom double-pop). The flag's consumer is the top of Update (the
    /// resume-frame resync — see the field doc).
    /// </summary>
    /// <param name="npcId">
    /// The role slot's stable engine id (§7.1 — castle_ruler /
    /// castle_warden / castle_sage; T3.3's ctor guards the id against the
    /// roster).
    /// </param>
    private void PushTalk(string npcId)
    {
        _host.PushScene(new DialogScene(_host, npcId, _talkBackdropPath));
        _resumeResync = true; // the pop frame resyncs (the field doc)
    }

    /// <summary>
    /// The guarded castle-variant resolution (the TownScene.ResolveCastleLabel
    /// precedent): <see cref="CastleCatalog.ById"/> throws
    /// <see cref="ArgumentException"/> on an unknown id (the catalog's
    /// idiom — NOT KeyNotFoundException); a corrupt/hand-written
    /// campaign.json could carry a bogus castle_variant, and the scene ctor
    /// must never crash on it. The fallback degrades to the raw id as the
    /// display name + the generic <see cref="FallbackTone"/> flavor line
    /// (the starter campaigns always use a valid variant).
    /// </summary>
    /// <param name="castleVariantId">
    /// <see cref="CampaignMeta.CastleVariant"/> — the variant id from the
    /// loaded campaign.json.
    /// </param>
    private static (string DisplayName, string Tone) ResolveVariant(string castleVariantId)
    {
        try
        {
            CastleVariant variant = CastleCatalog.ById(castleVariantId);
            return (variant.DisplayName, variant.Tone);
        }
        catch (ArgumentException)
        {
            return (castleVariantId, FallbackTone); // the raw id + the generic tone (never a crash)
        }
    }

    /// <summary>
    /// M7 T4.8 — the guarded pack-variant resolution (the ResolveVariant /
    /// TownScene.ResolveCastleLabel guard idiom): the v1-four variants
    /// (<see cref="PortraitCatalog.V1CastleVariants"/>) yield their
    /// NORMALIZED id (the pack path segment); the other four + a corrupt id
    /// (<see cref="CastleCatalog.ById"/> throws
    /// <see cref="ArgumentException"/>) yield null — the caller takes the
    /// documented placeholder path (D8: cleared backdrop, generic sigil,
    /// tinted occupant placeholders, silent ambience; no code restriction
    /// on the variant choice — that's M6 territory).
    /// </summary>
    private static string? ResolvePackVariantId(string castleVariantId)
    {
        try
        {
            CastleVariant variant = CastleCatalog.ById(castleVariantId);
            return PortraitCatalog.V1CastleVariants.Contains(variant.Id, StringComparer.Ordinal)
                ? variant.Id
                : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// M7 T4.8 — the court triptych (the RoleList mode's beat — the §7.1
    /// role slots): the three occupant portrait squares centered between
    /// the flavor line and the menu (<see cref="_portraitBandY"/>). Painted
    /// art stretches square→square (the 512×512 manifest contract) + the
    /// Border frame over the edges (the StatusScene T4.7 convention — the
    /// DrawBox edges alone, no fill); absent art (or the non-v1 D8 path) →
    /// the initials/tinted placeholder: FloorBand fill + Border + the
    /// role's initial centered @1.5× (the T4.7 StatusScene precedent).
    /// </summary>
    private void DrawCourtTriptych(UiRenderContext ctx)
    {
        int count = PortraitCatalog.OccupantRoles.Count;
        int totalWidth = count * PortraitSize + (count - 1) * PortraitGap;
        int startX = (VirtualScreen.Width - totalWidth) / 2;
        int borderThickness = UiKit.BorderThickness;

        for (int i = 0; i < count; i++)
        {
            Rectangle bounds = new(
                startX + i * (PortraitSize + PortraitGap), _portraitBandY,
                PortraitSize, PortraitSize);

            if (_occupantArt[i] is Texture2D art)
            {
                ctx.Batch.Draw(art, bounds, Color.White);

                // The border frame over the art edges (the StatusScene
                // T4.7 convention — the DrawBox edges alone, no fill).
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.X, bounds.Y, bounds.Width, borderThickness), UiKit.BorderColor);
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.X, bounds.Bottom - borderThickness, bounds.Width, borderThickness), UiKit.BorderColor);
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.X, bounds.Y, borderThickness, bounds.Height), UiKit.BorderColor);
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.Right - borderThickness, bounds.Y, borderThickness, bounds.Height), UiKit.BorderColor);
                continue;
            }

            // The placeholder (rule 9 — absent art / the non-v1 variant):
            // FloorBand fill + Border, then the centered role initial.
            UiKit.DrawBox(ctx.Batch, ctx.Pixel, bounds, UiKit.FloorBandColor, UiKit.BorderColor);

            string role = PortraitCatalog.OccupantRoles[i];
            string initial = role.Length > 0 ? role[..1].ToUpperInvariant() : string.Empty;
            float scale = 1.5f;
            SpriteFont font = ctx.Font;
            float width = font.MeasureString(initial).X * scale;
            float height = font.LineSpacing * scale;
            ctx.Batch.DrawString(
                font, initial,
                new Vector2(bounds.X + (bounds.Width - width) / 2f,
                            bounds.Y + (bounds.Height - height) / 2f),
                UiKit.PrimaryTextColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }
    }

    /// <summary>
    /// M7 T4.8 — starts the ambient loop on the first frame (the DiveScene
    /// T4.3 precedent: <see cref="SoundEffectInstance.IsLooped"/> is set
    /// BEFORE <c>Play</c> — the loop contract; best-effort — a
    /// device/instance failure degrades to silence (rule 9), logs once and
    /// stops the half-started loop, never crashing the scene).
    /// </summary>
    private void StartAmbient()
    {
        try
        {
            if (_ambientEffect is not null)
            {
                _ambientLoop = _ambientEffect.CreateInstance();
                _ambientLoop.IsLooped = true;
                _ambientLoop.Play();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[castle] ambient playback failed: {ex.Message}");
            StopAmbient();
        }
    }

    /// <summary>
    /// M7 T4.8 — stops + disposes the ambient loop (the Esc → town exit
    /// seam — the ONLY path that pops this scene; the DiveScene
    /// StopThemeLoops precedent). Best-effort per instance (a
    /// never-played / already-stopped one does not throw); the field nulls
    /// so a repeated stop stays clean.
    /// </summary>
    private void StopAmbient()
    {
        if (_ambientLoop is null)
        {
            return;
        }

        SoundEffectInstance instance = _ambientLoop;
        _ambientLoop = null;

        try
        {
            if (instance.State != SoundState.Stopped)
            {
                instance.Stop();
            }
        }
        catch
        {
            // Best-effort — the Dispose below releases the instance regardless.
        }

        instance.Dispose();
    }

    /// <summary>One centered text line at <paramref name="y"/> (the
    /// GuildScene title-beat shape — the centering is TitleScene's).</summary>
    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}
