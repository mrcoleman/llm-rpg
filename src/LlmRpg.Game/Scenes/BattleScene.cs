using System.Globalization;
using System.Text.RegularExpressions;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// M5 T4.1 — the §9 menu-based battle screen (spec §9 / A.2, §16 / A.9,
// D2, D14; combat.md §9): the BattleSession presentation hosted in the
// TownGame scene stack. DiveScene (T4.2) composes a DungeonBattlePlan and
// pushes this scene with an onComplete callback; the scene starts the
// session, renders the battle, drives the player turns and reports the
// finished outcome. NO file IO here — persistence (CombatFlow.ResolveOutcome,
// runner.Save, flag merge, autosave, TPK wake) belongs to the DiveScene
// caller (T4.2).
//
// CONTRACT (the public surface T4.2 consumes):
//   BattleScene(TownGame host, DungeonBattlePlan plan, string themeId,
//               RaycastView dungeonView, DungeonRunner dungeonRunner,
//               Action<BattleOutcome, BattleResult> onComplete,
//               IReadOnlyList<InventoryItem>? items = null)
//   — themeId (M7 T4.4) scopes the monster-art resolution
//   (MonsterArtMap.ArtKeyForSpecies) for the enemy battle sprites; the
//   dungeon theme DiveScene composed the plan from. dungeonView/dungeonRunner
//   (owner feedback — combat happens INSIDE the dungeon) are the pushing
//   DiveScene's raycast navigation view + runner: the battle renders that
//   view full-bleed as its backdrop — the encounter-triggered corridor, not
//   a generic hall. The shared instance stays paused beneath the stack top
//   while the battle owns the frame; this scene drives its per-frame
//   UpdateCamera (the same cadence DiveScene uses) so the camera settles on
//   the encounter pose and the motes/breathing stay alive. items (M10 T10.2)
//   is the persisted inventory's item stacks (the consumables the party
//   carries into the fight; null = none).
//   * Starts the session in the ctor via DungeonBattleFlow.StartSession(plan,
//     items) (a BattleSession over BattleRequest(plan.BattleSeed,
//     plan.Party, plan.Enemies, Items: items) — the session resolves leading
//     enemy/skipped turns in its ctor and drains them into this scene's
//     display queue).
//   * FinishedResult (BattleResult?) exposes the finished result once the
//     battle ends (set BEFORE the callback + pop).
//   * onComplete(outcome, result) fires EXACTLY ONCE per battle, with
//     result.Outcome == outcome, result.Rounds == session.Round,
//     result.Log == every drained session log entry in order and
//     result.FinalState == session.FinalState (party then enemies, the
//     CombatFlow overlay contract).
//   * ORDER AT COMPLETION: the scene pops ITSELF FIRST (host.PopScene — the
//     pushing DiveScene is the top scene again) and THEN invokes onComplete.
//     That lets T4.2's callback own the stack on top of DiveScene: Victory /
//     Fled leave DiveScene in place (raise its _resumeResync flag); the TPK
//     flow calls host.PopScene() (now pops DiveScene) + pushes CathedralScene.
//     The callback must NOT expect BattleScene to still be on the stack.
//   * ExitRequested is ALWAYS false: Esc never exits the battle (D2 — the
//     battle owns the screen; fleeing is the in-battle exit). In the action
//     menu Esc does nothing; in a picker Esc backs out one level.
//
// TURN LOOP + PACING: the shipped BattleSession (T1.3/T2.1) is synchronous —
// enemy turns, status ticks and skipped turns auto-resolve inside Submit /
// the constructor until the next living non-skipped player actor awaits
// input or the battle ends. The scene therefore paces the DISPLAY of the
// drained log stream: DrainNewEntries() entries are queued and revealed one
// at a time per EntryDisplayDelayMs (one entry per tick, never more than one
// per frame) so enemy turns visibly stream; player input is blocked while
// entries are pending and for a short BattleEndDelayMs after the outcome is
// decided so the outcome banner and the floating numbers are visible
// before the scene pops; the Chronicle Log hides once the outcome is
// decided (owner feedback 2026-12-26). Deterministic: the scene owns NO
// RNG — the session's single
// SeededRng stream owns every roll; Environment.TickCount64 only drives
// presentation pacing and floating-number lifetimes (the DiveScene
// blocked-flash precedent). No background tasks.
//
// §9 MENU LAYOUT — M11 gothic combat presentation (owner-supplied
// prototype-combat.jpeg + docs/reference/crypts-of-valoria-prototype.html
// palette; 1024×600): M11 T11.1 replaces the M5 plain-panel block layout with
// the gothic combat presentation via the shared Ui/GothicUi kit (M13's
// DiveChart chrome delegates to it):
//   * backdrop: the dungeon's raycast navigation view (the shared M13
//     RaycastView + runner handed over by the pushing DiveScene — owner
//     feedback: combat happens INSIDE the dungeon, so the battle stands in
//     the very corridor the encounter triggered in; full-bleed with the
//     gothic UI floating over it like M13's navigation HUD, raycast fog +
//     vignette + motes included). The generated crypt-hall texture + radial
//     washes are gone — the fight no longer happens "outside" the dungeon.
//   * top bar: brand "CRYPTS OF VALORIA" (gold-bright), "Battle — Round {n}"
//     subtitle (teal), right-aligned HUD pills (TURN / PARTY / FOES, plus
//     RESULT once the outcome is decided).
//   * top-centre encounter banner: featured enemy name (gold; `[BOSS]` ember
//     red on a boss with the gold boss HP track) + HP track + numeric HP +
//     centred status/affix badge row; features the target-picker selection
//     when picking an enemy target, else the first living enemy.
//   * central enemy arena: one framed unit per enemy (M7 T4.4 monster/boss
//     art or rule-9 tinted placeholder + initial, affix aura/tint/particles/
//     enlarge preserved), status/affix badges, nameplate, HP meter; targeted
//     GoldBright border/glow, red hit pulse, dead dim + KO badge.
//   * left "Combat" command panel: "Combat" header + turn badge (actor name);
//     the six §9 action rows as a vertical colour-coded button stack (Attack
//     danger / Skill & Spell arcane / Guard neutral / Item gold / Flee
//     neutral, punctuation glyphs since the font lacks the prototype's
//     emoji/SVG icons); pacing veil + "Resolving turn…"; outcome dims rows.
//   * floating picker submenu (right of the command panel): "Skill"/"Spell"
//     ability list (TP cost + target, affordable dim + no-affordable note),
//     "Items" consumable list (name xQty + effect summary, `(no items)`),
//     "Enemy/Ally/Item target" list (HP detail); selected row gold band +
//     accent; empties show their text.
//   * framed Chronicle Log tail lines (3 wrapped lines, log-title label gold,
//     prototype log colours damage/heal/spell/loot/system, CRITICAL gold,
//     MISS silver) over the backdrop; the log hides once the outcome is
//     decided (owner feedback 2026-12-26).
//   * right turn-order timeline: art tokens (party portraits / enemy art,
//     initials fallback) joined by a line, current actor ringed ActiveGlow.
//   * full-width Guild Party hero cards along the bottom: double-bordered
//     gothic card + corner ticks, portrait frame (PortraitCatalog character
//     portrait or tinted initials), name + class, HP/TP meter tracks with
//     delayed HP damage trail, status badges, active-turn/target rings, red
//     hit pulse, dead dim + KO badge.
//   * footer: centred shadowed key-hint line; floating damage/heal/TP/miss
//     numbers anchored to the unit/card rects; outcome banner (VICTORY/
//     DEFEAT/FLED) centred during the end delay.
//
// Input/navigation is unchanged from M5/M10: keyboard only (Up/W, Down/S,
// Left/Right or A/D for the target picker, Enter/Space confirm, Esc
// back/ignore) — edge-detected with one scene-level _previousKeyboard; the
// first fed frame is a born-mid-flow gate (the key that pushed the scene is
// swallowed before any edge check). The scene draws its own row lists rather
// than MenuList so the dim-row detail hint, the picker lists and the born-gate
// share ONE edge bookkeeping (MenuList has no born-seeding hook). The command
// panel's vertical row order keeps the M10 linear order; all six rows stay
// enabled.

/// <summary>
/// M5 T4.1 + M11 T11.1 — the §9 menu-based battle screen (spec §9 / A.2,
/// §16 / A.9, D2, D14; docs/design/combat.md §9) presented with the M11
/// gothic combat UI over the dungeon raycast backdrop (the pushing
/// DiveScene's shared navigation view — owner feedback: combat happens
/// INSIDE the dungeon): hosts one <see cref="BattleSession"/> over the caller's
/// <see cref="DungeonBattlePlan"/>, renders the top bar + HUD pills, the
/// top-centre encounter banner (name + HP track + status/affix line, boss
/// variant), the central enemy arena units (framed monster/boss art with the
/// T4.4 affix overlay + nameplate/HP meter + badges), the left Combat command
/// panel + floating picker submenu (Skill/Spell ability pickers, Item
/// consumable + ally target pickers, target picker), the framed Chronicle Log
/// lines, the right turn-order timeline, the full-width Guild Party hero
/// cards (portrait, name/class, HP/TP meters with delayed HP trail, status
/// badges, active-turn/target rings), floating combat numbers and the key-hint
/// footer, drives the player turns, and reports the finished battle to the
/// caller's callback exactly once before popping itself. No file IO; Esc
/// never exits the battle (<see cref="ExitRequested"/> is always false).
/// </summary>
public sealed class BattleScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // Layout anchors — M11 gothic combat presentation (virtual 1024×576
    // 16:9 canvas; adapted from the owner's prototype-combat.jpeg mockup +
    // the HTML prototype palette: full-bleed crypt backdrop, top-centre
    // encounter banner, central enemy arena, left command panel + submenu
    // picker, framed log text, right turn-order timeline, full-width hero
    // cards along the bottom). Vertical anchors are fitted to the 576-high
    // virtual canvas (the original 600-high layout compressed by 24 px).
    private const int Margin = 12;
    private const int TopBarY = 8;
    private const int TopBarHeight = 34;
    private const int PanelPadding = 10;
    private const int HeaderY = 6;
    private const float HeaderScale = 0.78f;
    private const float ChipScale = 0.68f;

    // Encounter banner (top-centre) + central enemy arena.
    private const int EncounterY = 48;
    private const int EncounterWidth = 460;
    private const int EncounterHeight = 56;
    private const int ArenaX = 248;
    private const int ArenaY = 108;
    private const int ArenaBottom = 334;
    private const int BossFrameSize = 208;
    private const int BossMinionFrameSize = 116;
    private const int UnitFrameSingle = 190;
    private const int UnitFrameTwo = 170;
    private const int UnitFrameThree = 150;
    private const int UnitFrameFour = 132;
    private const int UnitGap = 24;
    private const int UnitPlateHeight = 42;

    // Command panel (left) + picker submenu panel (to its right).
    private const int CommandX = 12;
    private const int CommandY = 108;
    private const int CommandWidth = 228;
    private const int CommandHeight = 228;
    private const int PickerX = 248;
    private const int PickerY = 108;
    private const int PickerWidth = 356;
    private const int PickerRowHeight = 30;

    // Chronicle log (framed text over the backdrop, left above hero cards).
    private const int LogX = 14;
    private const int LogLabelY = 339;
    private const int LogLinesY = 351;
    private const int LogLinePitch = 13;
    private const int LogCapacity = 3;
    private const float LogTextScale = 0.55f;
    private const int LogWidth = 470;

    // Turn-order timeline (right above hero cards).
    private const int TurnOrderX = 640;
    private const int TurnOrderY = 364;
    private const int TurnOrderWidth = 372;
    private const int TurnOrderHeight = 36;

    // Hero cards (full-width bottom row) + the Guild Party label tab.
    private const int HeroCardsY = PartyCardPainter.HeroCardsY;
    private const int HeroCardsHeight = PartyCardPainter.HeroCardsHeight;
    private const int HeroCardGap = PartyCardPainter.HeroCardGap;
    private const int MaxHeroCardWidth = PartyCardPainter.MaxHeroCardWidth;
    private const int HeroCardPadding = PartyCardPainter.HeroCardPadding;
    private const int PartyLabelY = PartyCardPainter.PartyLabelY;

    // Footer key hints.
    private const int HintY = 558;
    private const float HintTextScale = 0.68f;

    private const int MeterTrackHeight = 8;

    // Display pacing (presentation only — the session itself is synchronous).
    private const int EntryDisplayDelayMs = 250;
    private const int BattleEndDelayMs = 650;

    // Floating damage numbers (log-driven; tunable lifetime + rise).
    private const int FloatingNumberLifetimeMs = 900;
    private const int FloatingNumberRisePx = 28;
    private const int FloatingNumberJitterPx = 18;

    // HP meter delayed-damage trail + hit-ring presentation (presentation only).
    private const long HpTrailHoldMs = 220;
    private const long HpTrailDrainMs = 520;
    private const long HitFlashMs = 280;

    // Log display: only the tail of revealed entries is wrapped/measured.
    private const int MaxDisplayedLogEntries = 24;

    // Copy — the M10 Item picker empty state + the gothic footer hints.
    private static string MenuHint => Loc.Get("Battle_HintMenu");
    private static string PickerHint => Loc.Get("Battle_HintPicker");
    private static string TargetHint => Loc.Get("Battle_HintTarget");
    private static string PacingHint => Loc.Get("Battle_HintPacing");
    private static string EmptyAbilityText => Loc.Get("Battle_EmptyAbility");
    private static string EmptyItemText => Loc.Get("Battle_EmptyItem");
    private static string EmptyTargetText => Loc.Get("Battle_EmptyTarget");
    private static string NoAffordableAbilityText => Loc.Get("Battle_NoAffordableAbility");
    private static string LogEmptyText => Loc.Get("Battle_LogEmpty");
    private static string BrandText => Loc.Get("Battle_Brand");
    private static string PartyTitle => Loc.Get("Battle_PartyTitle");
    private static string CombatTitle => Loc.Get("Battle_CombatTitle");
    private static string LogTitle => Loc.Get("Battle_LogTitle");

    // Prototype backdrop base (Game1 dark obsidian; the raycast dungeon
    // backdrop covers the virtual canvas over this clear — the clear only
    // shows in the letterbox bars; no binary asset).
    private static readonly Color BackgroundColor = GothicUi.Obsidian;

    // Panel geometry (fixed window — M11 gothic combat layout).
    private static readonly Rectangle TopBarBounds = new(Margin, TopBarY, VirtualScreen.Width - 2 * Margin, TopBarHeight);
    private static readonly Rectangle EncounterBarBounds = new(
        (VirtualScreen.Width - EncounterWidth) / 2, EncounterY, EncounterWidth, EncounterHeight);
    private static readonly Rectangle CommandPanelBounds = new(CommandX, CommandY, CommandWidth, CommandHeight);
    private static readonly Rectangle TurnOrderBounds = new(TurnOrderX, TurnOrderY, TurnOrderWidth, TurnOrderHeight);
    private static readonly Rectangle WindowBounds = new(0, 0, VirtualScreen.Width, VirtualScreen.Height);

    // Per-combatant slot palette (turn-order tokens, enemy placeholder tints,
    // engine log parsers below). Party slots then enemy slots.
    private static readonly Color[] PartyPalette =
    [
        new(125, 206, 250),
        new(144, 238, 144),
        new(186, 146, 255),
        new(255, 215, 120),
        new(255, 235, 205),
        new(200, 170, 220),
    ];

    private static readonly Color[] EnemyPalette =
    [
        new(255, 120, 100),
        new(250, 160, 130),
        new(240, 180, 120),
        new(220, 150, 150),
    ];

    // Affix badge scheme (M7 T4.4; §15.9 Visual column — the tint/particle/aura
    // cue→color maps live in the T4.4 helper block below; no unique affix art).
    private static readonly Color AffixChipBorder = new(150, 110, 190);
    private static readonly Color AffixChipText = new(232, 214, 255);
    private static readonly Color MissColor = new(192, 192, 192);

    // The six §9 action rows (M10 T10.2 — all enabled; Item opens the
    // consumable picker over the live session stock).
    private static readonly (MenuChoice Choice, string Label, string? Detail, bool Enabled)[] ActionRows =
    [
        (MenuChoice.Attack, "Battle_ActionAttack", null, true),
        (MenuChoice.Skill, "Battle_ActionSkill", null, true),
        (MenuChoice.Spell, "Battle_ActionSpell", null, true),
        (MenuChoice.Guard, "Battle_ActionGuard", null, true),
        (MenuChoice.Item, "Battle_ActionItem", null, true),
        (MenuChoice.Flee, "Battle_ActionFlee", null, true),
    ];

    // Log-line parsers (the engine's documented log formats — combat.md §5 /
    // CombatEngine.ResolveAttack / ResolveAbility / ResolveItem / ResolveTurnStart).
    private static readonly Regex DamageTokenRegex = new(@"(\d+) damage( CRITICAL!)?", RegexOptions.Compiled);
    private static readonly Regex HealTokenRegex = new(@"\+(\d+) HP", RegexOptions.Compiled);
    private static readonly Regex TpTokenRegex = new(@"\+(\d+) TP", RegexOptions.Compiled);
    private static readonly Regex StatusTickRegex = new(@"^(.+) suffers (\d+) (?:burn|poison) damage$", RegexOptions.Compiled);

    private enum MenuChoice
    {
        Attack,
        Skill,
        Spell,
        Guard,
        Item,
        Flee,
    }

    private enum SceneMode
    {
        Pacing,
        Menu,
        AbilityPicker,
        ItemPicker,
        TargetPicker,
    }

    private readonly record struct AbilityRow(AbilityDef Ability, bool Affordable);

    private readonly record struct ItemRow(
        string ItemId, string Name, int Qty, ConsumableEffect Effect);

    private readonly record struct FloatingNumber(
        int SlotIndex, string Text, Color Color, long ExpiresAtMs, float JitterX);

    private readonly TownGame _host;
    private readonly Action<BattleOutcome, BattleResult> _onComplete;
    private readonly BattleSession _session;

    // The stable combatant layout (plan order — party then enemies; matches
    // FinalState's order) + per-slot display metadata.
    private readonly int _partyCount;
    private readonly int _enemyCount;
    private readonly string[] _slotNames;
    private readonly Color[] _slotColors;
    private IReadOnlyList<Combatant> _snapshot;

    // Revealed/healed pacing state: every drained entry lands in _allEntries
    // (the final BattleResult.Log); _pendingEntries streams out one per tick
    // into _visibleEntries (the rendered log + turn-order tracker).
    private readonly List<BattleLogEntry> _allEntries = [];
    private readonly List<BattleLogEntry> _visibleEntries = [];
    private readonly Queue<BattleLogEntry> _pendingEntries = new();
    private long _nextEntryMs;

    // End pacing (the outcome is decided; wait briefly before completing).
    private bool _endScheduled;
    private long _endAtMs;
    private bool _finished;
    private bool _primed;

    // Current UI mode + selection state.
    private SceneMode _mode = SceneMode.Pacing;
    private int _selectedIndex;
    private int _menuReturnSelection;
    private AbilityKind _abilityKind;
    private readonly List<AbilityRow> _abilityRows = [];
    private int _abilitySelected = -1;
    private AbilityDef? _pendingAbility;
    private readonly List<ItemRow> _itemRows = [];
    private int _itemSelected = -1;
    private string? _pendingItemId;
    private SceneMode _targetBackMode;
    private bool _targetEnemySide;
    private readonly List<int> _targetCandidates = [];
    private int _targetSelected = -1;

    // Floating damage numbers (log-driven) + their sequence jitter.
    private readonly List<FloatingNumber> _floaters = [];
    private int _floaterSequence;

    // Combatant slot rectangles captured each Draw (the card rects: the
    // floating-number anchors): party cards [0, partyCount), enemy cards
    // [0, enemyCount).
    private readonly Rectangle[] _partyRowRects;
    private readonly Rectangle[] _enemyCardRects;

    // Scene-level edge bookkeeping (one source for every menu/picker key).
    private KeyboardState _previousKeyboard = new();

    // The single 1×1 white texture every gothic primitive fill/border/bar tints
    // from (created in LoadContent — no per-frame creation).
    private Texture2D _whiteTexture = null!;

    // Owner feedback (combat backdrop) — the pushing DiveScene's raycast
    // navigation view + runner: the battle renders that view full-bleed as
    // its backdrop (combat happens INSIDE the dungeon — the fight stands in
    // the corridor the encounter triggered in). The shared instance stays
    // paused beneath the stack top while the battle owns the frame; this
    // scene drives UpdateCamera per frame (the DiveScene cadence) so the
    // camera settles on the encounter pose and the motes/breathing live on.
    private readonly RaycastView _dungeonView;
    private readonly DungeonRunner _dungeonRunner;

    // M7 T4.4 — the dungeon theme scoping the monster-art resolution
    // (MonsterArtMap.ArtKeyForSpecies(themeId, species)); set in the ctor from
    // the caller (DiveScene passes _runner.Dungeon.ThemeId).
    private readonly string _themeId;

    // M7 T4.4 — per-enemy battle art (monsters/<key>.png / bosses/<id>.png),
    // loaded in LoadContent (the host contract: LoadContent-only, never
    // Update/Draw). Entry j is enemy j's texture or null (absent file → the
    // tinted placeholder quad, rule 9). Indexed by enemy ordinal j.
    private Texture2D?[] _enemyArt = [];

    // M11 T11.1 — per-party-member character portrait art (M7 T4.7 pattern:
    // PortraitCatalog.CharacterPortraitKey(race, class) from the in-memory
    // TownState party — no file IO); null → initials/tinted placeholder.
    private Texture2D?[] _partyArt = [];
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    // M11 — HP meter delayed-damage trail + fresh-damage hit pulse state
    // (presentation only; records keyed by slot: party [0, partyCount), enemies
    // [partyCount, count)).
    private readonly float[] _hpTrail;
    private readonly float[] _hpTrailFrom;
    private readonly long[] _hpTrailStartMs;
    private readonly long[] _hitUntilMs;

    /// <summary>
    /// Always false — the battle owns the screen (D2). Esc never exits the
    /// game or pops the battle; fleeing is the in-battle exit (the Flee row).
    /// </summary>
    public bool ExitRequested => false;

    /// <summary>
    /// The finished battle result once the session has ended (null while the
    /// battle is still running). Set before the <c>onComplete</c> callback
    /// fires and before the scene pops itself.
    /// </summary>
    public BattleResult? FinishedResult { get; private set; }

    /// <summary>
    /// Creates the battle scene over <paramref name="plan"/> and starts its
    /// <see cref="BattleSession"/> (via
    /// <see cref="DungeonBattleFlow.StartSession"/> — a
    /// <see cref="BattleSession"/> over
    /// <c>BattleRequest(plan.BattleSeed, plan.Party, plan.Enemies)</c>). NO
    /// file IO: the plan is already composed by the caller (T4.2), and
    /// persistence of the outcome is the caller's <paramref name="onComplete"/>
    /// callback's job. The backdrop is the dungeon itself (owner feedback —
    /// combat happens INSIDE the dungeon): <paramref name="dungeonView"/> +
    /// <paramref name="dungeonRunner"/> are the pushing DiveScene's raycast
    /// navigation view + runner, rendered full-bleed as the battle backdrop.
    /// </summary>
    /// <param name="host">The town host (shared Batch/Font render accessors + <see cref="TownGame.PopScene"/> + the T4.2 <c>Assets</c> loader seam).</param>
    /// <param name="plan">The composed dive battle plan (party, enemies, battle seed, triggering tile key).</param>
    /// <param name="themeId">The dungeon theme id (crypt / ember / frost) scoping the monster-art resolution (M7 T4.4 — <see cref="MonsterArtMap.ArtKeyForSpecies"/>); the theme DiveScene composed the plan from. Unknown ids degrade to the tinted placeholder (art resolution never throws — rule 9).</param>
    /// <param name="dungeonView">
    /// The pushing DiveScene's raycast navigation view (the shared M13
    /// <see cref="RaycastView"/> instance — already LoadContent-loaded with
    /// the theme art). The battle renders it full-bleed as the backdrop via
    /// PrepareFrame/DrawView and advances it with UpdateCamera every frame
    /// (the DiveScene cadence) while the battle owns the frame — the camera
    /// settles on the encounter-triggered pose; the motes/breathing live on.
    /// The paused DiveScene beneath the stack top never touches the instance.
    /// </param>
    /// <param name="dungeonRunner">
    /// The DiveScene's <see cref="DungeonRunner"/> the view renders (position/
    /// facing/grid/state — the source of truth for walls, billboards and the
    /// camera target). Its pose is the encounter-triggered one; nothing moves
    /// the runner while the battle is on top.
    /// </param>
    /// <param name="onComplete">Invoked EXACTLY ONCE when the battle ends (after the scene popped itself) with the outcome and the finished result.</param>
    /// <param name="items">
    /// M10 T10.2: the persisted inventory's item stacks (the consumables the
    /// party carries into this battle — DiveScene passes
    /// <c>ReadInventory(...).Items</c>); null = no consumables. Copied into
    /// the session's battle item stock; the input is never mutated.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/>, <paramref name="plan"/>, <paramref name="themeId"/>, <paramref name="dungeonView"/>, <paramref name="dungeonRunner"/> or <paramref name="onComplete"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="plan"/> carries a null Party or Enemies list, or <paramref name="themeId"/> is null/empty.</exception>
    public BattleScene(
        TownGame host,
        DungeonBattlePlan plan,
        string themeId,
        RaycastView dungeonView,
        DungeonRunner dungeonRunner,
        Action<BattleOutcome, BattleResult> onComplete,
        IReadOnlyList<InventoryItem>? items = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrEmpty(themeId);
        ArgumentNullException.ThrowIfNull(dungeonView);
        ArgumentNullException.ThrowIfNull(dungeonRunner);
        ArgumentNullException.ThrowIfNull(onComplete);
        if (plan.Party is null || plan.Enemies is null)
        {
            throw new ArgumentException(
                "DungeonBattlePlan.Party and DungeonBattlePlan.Enemies must not be null.",
                nameof(plan));
        }

        _host = host;
        _onComplete = onComplete;
        _themeId = themeId;
        _dungeonView = dungeonView;
        _dungeonRunner = dungeonRunner;

        _partyCount = plan.Party.Count;
        _enemyCount = plan.Enemies.Count;

        // The stable slot metadata (party then enemies — FinalState's order).
        int slotCount = _partyCount + _enemyCount;
        _slotNames = new string[slotCount];
        _slotColors = new Color[slotCount];
        for (int i = 0; i < _partyCount; i++)
        {
            Combatant c = plan.Party[i];
            _slotNames[i] = c.Name;
            _slotColors[i] = PartyPalette[i % PartyPalette.Length];
        }

        for (int j = 0; j < _enemyCount; j++)
        {
            int slot = _partyCount + j;
            Combatant c = plan.Enemies[j];
            _slotNames[slot] = c.Name;
            _slotColors[slot] = EnemyPalette[j % EnemyPalette.Length];
        }

        _partyRowRects = new Rectangle[_partyCount];
        _enemyCardRects = new Rectangle[_enemyCount];
        _hpTrail = new float[slotCount];
        _hpTrailFrom = new float[slotCount];
        _hpTrailStartMs = new long[slotCount];
        _hitUntilMs = new long[slotCount];

        // Starts the session (no IO): the session's ctor resolves any
        // leading enemy/skipped turns and ends immediately on degenerate
        // inputs; drain whatever it produced into the display queue.
        _session = DungeonBattleFlow.StartSession(plan, items);
        _snapshot = _session.FinalState;
        for (int i = 0; i < slotCount && i < _snapshot.Count; i++)
        {
            float hp = Math.Max(0, _snapshot[i].Hp);
            _hpTrail[i] = hp;
            _hpTrailFrom[i] = hp;
        }

        _mode = SceneMode.Pacing;
        // M7 T4.4 — §15.9 affix presentation: the "An {Affix} {Monster}
        // emerges!" battle-log line(s) enqueue BEFORE the session's entries so
        // they reveal first (the battle intro). No-op when no enemy carries an
        // affix (AffixId1/AffixId2 null).
        InjectAffixEmergesLines();
        DrainSessionEntries();
    }

    /// <summary>
    /// Creates the single 1×1 white texture every gothic primitive tints from
    /// (M11 — procedural in-code texture, no binary asset; identical at both
    /// tiers) and loads the enemy/party art (M7 T4.4 / M11 T11.1 — the host
    /// contract: LoadContent only, never Update/Draw). NO backdrop texture is
    /// created here — the backdrop IS the caller's shared raycast navigation
    /// view (already LoadContent-loaded with the theme art by the DiveScene).
    /// Absent files degrade to null → the tinted placeholder (rule 9); never
    /// throws on a missing/unresolvable key.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });
        LoadEnemyArt();
        LoadPartyArt();
        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>
    /// One frame of scene logic — presentation pacing + edge-detected menu/
    /// picker input, plus the shared dungeon backdrop's per-frame camera
    /// advance (the DiveScene cadence — the background lives on during the
    /// fight). No file IO, no RNG (the session owns every roll; the camera/
    /// mote advance is deterministic per call sequence), no timers beyond the
    /// display pacing / floating-number lifetimes.
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        // Owner feedback — combat happens INSIDE the dungeon: the shared
        // raycast navigation view keeps living while the battle owns the
        // frame (the paused DiveScene beneath the stack top never touches
        // it). Advance the camera smoothing (the encounter-triggered step
        // bob settles onto the encounter pose) + the mote/breathing phases —
        // the same UpdateCamera call DiveScene makes every walk frame.
        _dungeonView.UpdateCamera(_dungeonRunner);

        if (_finished)
        {
            return;
        }

        long now = Environment.TickCount64;
        PruneFloaters(now);
        UpdateMeters(now);

        // Born-mid-flow gate: the key that pushed this scene is still held on
        // the first fed frame — seed the edge bookkeeping before any check.
        bool justPrimed = !_primed;
        if (justPrimed)
        {
            _primed = true;
            _previousKeyboard = keyboard;
        }

        // 1. Stream the pending log entries — at most one per frame once the
        // tunable display delay elapsed. Input stays blocked while entries
        // remain pending (the enemy turns are auto-resolved by the session and
        // streamed through this display queue).
        bool revealedLastThisFrame = false;
        if (_pendingEntries.Count > 0)
        {
            if (now >= _nextEntryMs)
            {
                RevealEntry(_pendingEntries.Dequeue(), now);
                _nextEntryMs = now + EntryDisplayDelayMs;
                revealedLastThisFrame = _pendingEntries.Count == 0;
            }

            if (_pendingEntries.Count > 0)
            {
                _previousKeyboard = keyboard;
                return;
            }
        }

        // 2. Outcome decided: let the last line / float rest briefly, then
        // complete (pop + onComplete ONCE).
        if (_session.Outcome is not null)
        {
            if (!_endScheduled)
            {
                _endScheduled = true;
                _endAtMs = now + BattleEndDelayMs;
            }

            if (now >= _endAtMs)
            {
                CompleteBattle();
            }

            _previousKeyboard = keyboard;
            return;
        }

        // 3. Pacing just ended → open the action menu for the awaiting player
        // actor (drop keys on the transition frame — no phantom confirms).
        if (_mode == SceneMode.Pacing)
        {
            EnterMenuForCurrentActor();
            if (revealedLastThisFrame || justPrimed)
            {
                _previousKeyboard = keyboard;
                return;
            }
        }

        if (justPrimed || !_session.AwaitingPlayerInput)
        {
            _previousKeyboard = keyboard;
            return;
        }

        HandleInput(keyboard);
        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// One frame of scene rendering — the M11 gothic combat presentation over
    /// the dungeon raycast backdrop (owner feedback — combat happens INSIDE
    /// the dungeon: the shared navigation view renders full-bleed, the gothic
    /// UI floats over it like M13's navigation HUD), top bar with HUD pills,
    /// top-centre encounter banner, central enemy arena units, left Combat
    /// command panel + floating picker submenu, framed Chronicle Log text,
    /// right turn-order timeline, full-width Guild Party hero cards,
    /// floaters, key hints), ONE Begin/End per frame (the POC-2 pattern;
    /// PrepareFrame uploads the floor/ceiling texture BEFORE the Begin — the
    /// RaycastView contract). A null host font degrades to a cleared screen
    /// (the TownGame pattern). No file IO.
    /// </summary>
    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(BackgroundColor);

        SpriteFont? font = _host.Font;
        if (font is null)
        {
            return; // font unavailable — cleared screen only
        }

        // The dungeon backdrop: the encounter-triggered corridor, frozen at
        // the pose the encounter fired in (UpdateCamera keeps settling it +
        // the motes live). PrepareFrame MUST run before the single Begin
        // (the floor/ceiling SetData — the DiveScene pattern); DrawView runs
        // inside the batch (walls, billboards, motes, vignette).
        _dungeonView.PrepareFrame(_dungeonRunner, WindowBounds);

        SpriteBatch batch = _host.Batch;
        VirtualScreen.Begin(batch, graphicsDevice);

        _dungeonView.DrawView(batch, _dungeonRunner, WindowBounds);
        DrawTopBar(batch, font);
        DrawArena(batch, font);
        DrawEncounterBar(batch, font);
        DrawCommandPanel(batch, font);
        DrawPickerPanel(batch, font);
        DrawPartyCards(batch, font);
        DrawLog(batch, font);
        DrawTurnOrder(batch, font);
        DrawOutcomeBanner(batch, font);
        DrawFloaters(batch, font);
        DrawHintLine(batch, font);

        batch.End();
    }

    // ---- Session / pacing / completion ----

    /// <summary>
    /// Drains the session's newly accumulated log entries into the pending
    /// display queue (also appended to the full log for the finished
    /// result). Non-empty queue → Pacing; empty queue with a running session
    /// → the awaiting player actor's menu; empty queue with an outcome →
    /// the outcome rest window is scheduled in Update.
    /// </summary>
    private void DrainSessionEntries()
    {
        IReadOnlyList<BattleLogEntry> drained = _session.DrainNewEntries();
        foreach (BattleLogEntry entry in drained)
        {
            _allEntries.Add(entry);
            _pendingEntries.Enqueue(entry);
        }

        if (_pendingEntries.Count > 0)
        {
            _mode = SceneMode.Pacing;
            _nextEntryMs = 0; // reveal the first entry on the next Update frame
        }
        else if (_session.Outcome is null && _session.AwaitingPlayerInput)
        {
            EnterMenuForCurrentActor();
        }
    }

    /// <summary>
    /// Reveals one drained log entry: appends it to the visible log and
    /// spawns its log-driven floating damage/heal/miss numbers.
    /// </summary>
    private void RevealEntry(BattleLogEntry entry, long now)
    {
        _visibleEntries.Add(entry);
        SpawnFloatersForEntry(entry, now);
    }

    /// <summary>
    /// Opens the root action menu for the session's awaiting player actor
    /// (selection resets to the first enabled row — Attack; pickers close).
    /// </summary>
    private void EnterMenuForCurrentActor()
    {
        if (!_session.AwaitingPlayerInput)
        {
            return;
        }

        _mode = SceneMode.Menu;
        _selectedIndex = 0; // Attack is the first enabled row
        _menuReturnSelection = 0;
        _pendingAbility = null;
        _abilityRows.Clear();
        _abilitySelected = -1;
        _pendingItemId = null;
        _itemRows.Clear();
        _itemSelected = -1;
        _targetCandidates.Clear();
        _targetSelected = -1;
        _targetBackMode = SceneMode.Menu;
    }

    /// <summary>
    /// Completes the battle EXACTLY ONCE: builds the <see cref="BattleResult"/>
    /// from the session's outcome/round/full log/final state, stores it in
    /// <see cref="FinishedResult"/>, pops this scene (the caller's DiveScene
    /// is top again), then invokes the caller's callback with the outcome
    /// and the result.
    /// </summary>
    private void CompleteBattle()
    {
        if (_finished)
        {
            return;
        }

        BattleOutcome outcome = _session.Outcome
            ?? throw new InvalidOperationException(
                "BattleScene.CompleteBattle called before the session produced an outcome (scene bug).");

        IReadOnlyList<InventoryItem> consumed = _session.ConsumedItems;
        BattleResult result = new(
            outcome, _session.Round, [.. _allEntries], _session.FinalState,
            consumed.Count > 0 ? [.. consumed] : null);

        _finished = true;
        FinishedResult = result;

        // Pop FIRST so the caller's callback owns the stack on top of
        // DiveScene (T4.2: Victory/Fled resume DiveScene; TPK pops DiveScene
        // + pushes CathedralScene).
        _host.PopScene();
        _onComplete(outcome, result);
    }

    // ---- Player input (edge-detected through the single _previousKeyboard) ----

    private bool Pressed(KeyboardState keyboard, Keys key) =>
        UiKit.JustPressed(keyboard, _previousKeyboard, key);

    private void HandleInput(KeyboardState keyboard)
    {
        bool up = Pressed(keyboard, Keys.Up) || Pressed(keyboard, Keys.W);
        bool down = Pressed(keyboard, Keys.Down) || Pressed(keyboard, Keys.S);
        bool left = Pressed(keyboard, Keys.Left) || Pressed(keyboard, Keys.A);
        bool right = Pressed(keyboard, Keys.Right) || Pressed(keyboard, Keys.D);
        bool confirm = Pressed(keyboard, Keys.Enter) || Pressed(keyboard, Keys.Space);
        bool cancel = Pressed(keyboard, Keys.Escape);

        switch (_mode)
        {
            case SceneMode.Menu:
                if (up)
                {
                    MoveMenuSelection(-1);
                }
                else if (down)
                {
                    MoveMenuSelection(1);
                }

                if (confirm)
                {
                    ActivateMenuSelection();
                }

                // Escape is deliberately ignored in the root menu (D2 — the
                // battle owns the screen; fleeing is the in-battle exit).
                break;

            case SceneMode.AbilityPicker:
                if (up)
                {
                    MoveAbilitySelection(-1);
                }
                else if (down)
                {
                    MoveAbilitySelection(1);
                }

                if (confirm)
                {
                    ActivateAbilitySelection();
                }
                else if (cancel)
                {
                    ReturnToMenuFromPicker();
                }

                break;

            case SceneMode.ItemPicker:
                if (up)
                {
                    MoveItemSelection(-1);
                }
                else if (down)
                {
                    MoveItemSelection(1);
                }

                if (confirm)
                {
                    ActivateItemSelection();
                }
                else if (cancel)
                {
                    ReturnToMenuFromPicker();
                }

                break;

            case SceneMode.TargetPicker:
                if (up || left)
                {
                    MoveTargetSelection(-1);
                }
                else if (down || right)
                {
                    MoveTargetSelection(1);
                }

                if (confirm)
                {
                    ActivateTargetSelection();
                }
                else if (cancel)
                {
                    CancelTargetPicker();
                }

                break;
        }
    }

    private void MoveMenuSelection(int delta)
    {
        int count = ActionRows.Length;
        int index = _selectedIndex;
        for (int step = 0; step < count; step++)
        {
            index = index < 0
                ? (delta > 0 ? 0 : count - 1)
                : (index + delta + count) % count;
            if (ActionRows[index].Enabled)
            {
                _selectedIndex = index;
                return;
            }
        }
    }

    private void ActivateMenuSelection()
    {
        if (_selectedIndex < 0 || _selectedIndex >= ActionRows.Length)
        {
            return;
        }

        (MenuChoice choice, _, _, bool enabled) = ActionRows[_selectedIndex];
        if (!enabled || _session.CurrentActor is null)
        {
            return;
        }

        switch (choice)
        {
            case MenuChoice.Attack:
                _menuReturnSelection = _selectedIndex;
                OpenTargetPicker(enemySide: true, SceneMode.Menu, ability: null);
                break;
            case MenuChoice.Skill:
                OpenAbilityPicker(AbilityKind.Skill, rowIndex: _selectedIndex);
                break;
            case MenuChoice.Spell:
                OpenAbilityPicker(AbilityKind.Spell, rowIndex: _selectedIndex);
                break;
            case MenuChoice.Guard:
                SubmitAction(new BattleAction(BattleActionKind.Guard, null));
                break;
            case MenuChoice.Flee:
                SubmitAction(new BattleAction(BattleActionKind.Flee, null));
                break;
            case MenuChoice.Item:
                OpenItemPicker(rowIndex: _selectedIndex);
                break;
        }
    }

    private void OpenItemPicker(int rowIndex)
    {
        Combatant? actor = _session.CurrentActor;
        if (actor is null)
        {
            return;
        }

        _menuReturnSelection = rowIndex;
        _itemRows.Clear();

        // The live consumable list from the session's working stock: only
        // stacks with a battle effect row are usable (non-consumables such
        // as equipment/materials are excluded). A stack with zero qty (never
        // present after consumption) is skipped defensively.
        foreach (InventoryItem stack in _session.RemainingItems)
        {
            if (stack.Qty <= 0)
            {
                continue;
            }

            ConsumableEffect? effect = ConsumableEffects.Find(stack.ItemId);
            if (effect is null)
            {
                continue;
            }

            ItemDef def;
            try
            {
                def = ItemCatalog.ById(stack.ItemId);
            }
            catch (KeyNotFoundException)
            {
                continue; // unknown catalog id — never crash the picker
            }

            if (def.Type != "consumable")
            {
                continue;
            }

            _itemRows.Add(new ItemRow(def.Id, def.Name, stack.Qty, effect));
        }

        _itemSelected = _itemRows.Count > 0 ? 0 : -1;
        _pendingItemId = null;
        _mode = SceneMode.ItemPicker;
    }

    private void MoveItemSelection(int delta)
    {
        int count = _itemRows.Count;
        if (count == 0)
        {
            return;
        }

        _itemSelected = _itemSelected < 0
            ? 0
            : (_itemSelected + delta + count) % count;
    }

    private void ActivateItemSelection()
    {
        if (_itemSelected < 0 || _itemSelected >= _itemRows.Count)
        {
            return;
        }

        ItemRow row = _itemRows[_itemSelected];
        OpenTargetPicker(enemySide: false, SceneMode.ItemPicker, ability: null, itemId: row.ItemId);
    }

    /// <summary>The picker detail summary of a consumable effect (short, UI-side).</summary>
    private static string DescribeConsumableEffect(ConsumableEffect effect)
    {
        List<string> parts = [];
        if (effect.HealsHp)
        {
            if (effect.HealFlat > 0 && effect.HealPercent > 0)
            {
                parts.Add(Loc.Format("Battle_EffectHealFlatPercent", effect.HealFlat, effect.HealPercent));
            }
            else if (effect.HealPercent > 0)
            {
                parts.Add(Loc.Format("Battle_EffectHealPercent", effect.HealPercent));
            }
            else
            {
                parts.Add(Loc.Format("Battle_EffectHealFlat", effect.HealFlat));
            }
        }

        if (effect.RestoreTp > 0)
        {
            parts.Add(Loc.Format("Battle_EffectTp", effect.RestoreTp));
        }

        if (effect.CureStatuses is { Count: > 0 })
        {
            foreach (StatusEffectKind kind in effect.CureStatuses)
            {
                parts.Add(Loc.Format("Battle_EffectCure", StatusKindLabel(kind)));
            }
        }

        if (effect.GrantsGuard)
        {
            parts.Add(Loc.Get("Battle_EffectGuard"));
        }

        return parts.Count > 0 ? string.Join(Loc.Get("Battle_EffectSeparator"), parts) : Loc.Get("Battle_EffectNoEffect");
    }

    private void OpenAbilityPicker(AbilityKind kind, int rowIndex)
    {
        Combatant? actor = _session.CurrentActor;
        if (actor is null)
        {
            return;
        }

        _abilityKind = kind;
        _menuReturnSelection = rowIndex;
        _abilityRows.Clear();

        // The current actor's ability list, filtered to Skill or Spell
        // (CombatAbilities.ForClass returns the class's abilities in
        // ClassDef.Skills order with MinLevel ≤ level; an unknown class
        // degrades to an empty list rather than throwing from Update).
        if (!string.IsNullOrEmpty(actor.ClassId))
        {
            IReadOnlyList<AbilityDef> classAbilities;
            try
            {
                classAbilities = CombatAbilities.ForClass(actor.ClassId!, actor.Level);
            }
            catch (KeyNotFoundException)
            {
                classAbilities = [];
            }

            AbilityKind wanted = kind;
            foreach (AbilityDef ability in classAbilities)
            {
                if (ability.Kind == wanted)
                {
                    _abilityRows.Add(new AbilityRow(ability, actor.Tp >= ability.TpCost));
                }
            }
        }

        _abilitySelected = FirstAffordableIndex();
        _mode = SceneMode.AbilityPicker;
    }

    private int FirstAffordableIndex()
    {
        for (int i = 0; i < _abilityRows.Count; i++)
        {
            if (_abilityRows[i].Affordable)
            {
                return i;
            }
        }

        return -1;
    }

    private void MoveAbilitySelection(int delta)
    {
        int count = _abilityRows.Count;
        if (count == 0)
        {
            return;
        }

        int index = _abilitySelected;
        for (int step = 0; step < count; step++)
        {
            if (index < 0)
            {
                index = delta > 0 ? 0 : count - 1;
            }
            else
            {
                index = (index + delta + count) % count;
            }

            if (_abilityRows[index].Affordable)
            {
                _abilitySelected = index;
                return;
            }
        }
    }

    private void ActivateAbilitySelection()
    {
        if (_abilitySelected < 0 || _abilitySelected >= _abilityRows.Count)
        {
            return;
        }

        AbilityRow row = _abilityRows[_abilitySelected];
        if (!row.Affordable)
        {
            return;
        }

        AbilityDef ability = row.Ability;
        switch (ability.Target)
        {
            case AbilityTarget.Enemy:
                OpenTargetPicker(enemySide: true, SceneMode.AbilityPicker, ability);
                break;
            case AbilityTarget.Ally:
                OpenTargetPicker(enemySide: false, SceneMode.AbilityPicker, ability);
                break;
            case AbilityTarget.Self:
            case AbilityTarget.AllEnemies:
            case AbilityTarget.AllAllies:
                SubmitAction(new BattleAction(KindFor(ability), null, ability.Id));
                break;
        }
    }

    private static BattleActionKind KindFor(AbilityDef ability) =>
        ability.Kind == AbilityKind.Skill ? BattleActionKind.Skill : BattleActionKind.Spell;

    private void OpenTargetPicker(bool enemySide, SceneMode backMode, AbilityDef? ability, string? itemId = null)
    {
        _pendingAbility = ability;
        _pendingItemId = itemId;
        _targetBackMode = backMode;
        _targetEnemySide = enemySide;
        _targetCandidates.Clear();

        for (int slot = 0; slot < _snapshot.Count; slot++)
        {
            Combatant combatant = _snapshot[slot];
            if (combatant.IsPlayer != enemySide && combatant.Hp > 0)
            {
                _targetCandidates.Add(slot);
            }
        }

        _targetSelected = _targetCandidates.Count > 0 ? 0 : -1;
        _mode = SceneMode.TargetPicker;
    }

    private void MoveTargetSelection(int delta)
    {
        int count = _targetCandidates.Count;
        if (count == 0)
        {
            return;
        }

        _targetSelected = _targetSelected < 0
            ? 0
            : (_targetSelected + delta + count) % count;
    }

    private void ActivateTargetSelection()
    {
        if (_targetSelected < 0 || _targetSelected >= _targetCandidates.Count)
        {
            return;
        }

        int slot = _targetCandidates[_targetSelected];
        string targetId = _snapshot[slot].Id;

        if (_pendingItemId is { } itemId)
        {
            SubmitAction(new BattleAction(BattleActionKind.Item, targetId, ItemId: itemId));
        }
        else if (_pendingAbility is { } ability)
        {
            SubmitAction(new BattleAction(KindFor(ability), targetId, ability.Id));
        }
        else
        {
            SubmitAction(new BattleAction(BattleActionKind.Attack, targetId));
        }
    }

    private void CancelTargetPicker()
    {
        if (_pendingItemId is not null && _targetBackMode == SceneMode.ItemPicker)
        {
            _mode = SceneMode.ItemPicker;
            _pendingItemId = null;
            _targetCandidates.Clear();
            _targetSelected = -1;
            return;
        }

        if (_pendingAbility is not null && _targetBackMode == SceneMode.AbilityPicker)
        {
            _mode = SceneMode.AbilityPicker;
            _pendingAbility = null;
            _targetCandidates.Clear();
            _targetSelected = -1;
            return;
        }

        ReturnToMenuFromPicker();
    }

    private void ReturnToMenuFromPicker()
    {
        _mode = SceneMode.Menu;
        _pendingAbility = null;
        _abilityRows.Clear();
        _abilitySelected = -1;
        _pendingItemId = null;
        _itemRows.Clear();
        _itemSelected = -1;
        _targetCandidates.Clear();
        _targetSelected = -1;
        _selectedIndex = _menuReturnSelection;
        if (_selectedIndex < 0 || _selectedIndex >= ActionRows.Length || !ActionRows[_selectedIndex].Enabled)
        {
            _selectedIndex = 0;
        }
    }

    /// <summary>
    /// Submits the player's action to the session (the session validates and
    /// resolves it through the engine's helpers — identical formulas and draw
    /// order to Simulate), refreshes the working snapshot, then drains the
    /// new log entries into the pacing queue.
    /// </summary>
    private void SubmitAction(BattleAction action)
    {
        // M11 presentation: capture the pre-action HP pools for the delayed
        // HP-trail + hit-ring cues (the session resolves the action + enemy
        // turns synchronously; the new snapshot carries every delta).
        int[] previousHp = new int[_snapshot.Count];
        for (int i = 0; i < _snapshot.Count; i++)
        {
            previousHp[i] = Math.Max(0, _snapshot[i].Hp);
        }

        long now = Environment.TickCount64;
        _session.Submit(action);
        _snapshot = _session.FinalState;
        RecordMeterDeltas(previousHp, now);

        _pendingAbility = null;
        _abilityRows.Clear();
        _abilitySelected = -1;
        _pendingItemId = null;
        _itemRows.Clear();
        _itemSelected = -1;
        _targetCandidates.Clear();
        _targetSelected = -1;
        _mode = SceneMode.Pacing;
        DrainSessionEntries();
    }

    // ---- Log-driven floating numbers (parsed from the engine's log lines) ----

    private void SpawnFloatersForEntry(BattleLogEntry entry, long now)
    {
        string detail = entry.Detail;

        switch (entry.Action)
        {
            case "Attack":
            {
                // "{attacker} attacks {target}: {n} damage [CRITICAL!] | MISS"
                int attacksIdx = detail.IndexOf(" attacks ", StringComparison.Ordinal);
                if (attacksIdx < 0)
                {
                    break;
                }

                int colonIdx = detail.IndexOf(": ", attacksIdx, StringComparison.Ordinal);
                if (colonIdx < 0)
                {
                    break;
                }

                string targetName = detail.Substring(
                    attacksIdx + " attacks ".Length, colonIdx - (attacksIdx + " attacks ".Length));
                string tokens = detail[(colonIdx + 2)..];
                SpawnTokensForSlot(FindSlotByName(targetName), tokens, now);
                break;
            }
            case "Status":
            {
                // "{name} suffers {n} burn|poison damage"
                Match tick = StatusTickRegex.Match(detail);
                if (!tick.Success)
                {
                    break;
                }

                int slot = FindSlotByName(tick.Groups[1].Value);
                if (!int.TryParse(tick.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int amount))
                {
                    break;
                }

                AddFloater(slot, amount.ToString(CultureInfo.InvariantCulture), GothicUi.StatusTickColor, now);
                break;
            }
            case "Item":
            case "Skill":
            case "Spell":
            {
                // Single target: "{actor} uses {ability|item} on {target}: {tokens}"
                // Multi target:  "{actor} uses {ability}: {name} {tokens}; {name} {tokens}"
                int usesIdx = detail.IndexOf(" uses ", StringComparison.Ordinal);
                if (usesIdx < 0)
                {
                    break;
                }

                int searchFrom = usesIdx + " uses ".Length;
                int colonIdx = detail.IndexOf(": ", searchFrom, StringComparison.Ordinal);
                if (colonIdx < 0)
                {
                    break;
                }

                int onIdx = detail.IndexOf(" on ", searchFrom, StringComparison.Ordinal);
                if (onIdx >= 0 && onIdx < colonIdx)
                {
                    string targetName = detail.Substring(onIdx + 4, colonIdx - (onIdx + 4));
                    string tokens = detail[(colonIdx + 2)..];
                    SpawnTokensForSlot(FindSlotByName(targetName), tokens, now);
                }
                else
                {
                    string rest = detail[(colonIdx + 2)..];
                    foreach (string segment in rest.Split("; ", StringSplitOptions.RemoveEmptyEntries))
                    {
                        string trimmed = segment.Trim();
                        int slot = FindSlotByPrefix(trimmed, out int nameLength);
                        if (slot < 0)
                        {
                            continue;
                        }

                        SpawnTokensForSlot(slot, trimmed[nameLength..], now);
                    }
                }

                break;
            }
        }
    }

    private void SpawnTokensForSlot(int slot, string tokens, long now)
    {
        if (slot < 0)
        {
            return;
        }

        foreach (Match damage in DamageTokenRegex.Matches(tokens))
        {
            if (!int.TryParse(damage.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int amount))
            {
                continue;
            }

            bool critical = damage.Groups[2].Success;
            if (critical)
            {
                AddFloater(slot, Loc.Format("Battle_FloaterCritical", amount.ToString(CultureInfo.InvariantCulture)), GothicUi.GoldBright, now);
            }
            else
            {
                AddFloater(slot, amount.ToString(CultureInfo.InvariantCulture), GothicUi.LogDamage, now);
            }
        }

        foreach (Match heal in HealTokenRegex.Matches(tokens))
        {
            if (int.TryParse(heal.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int amount))
            {
                AddFloater(slot, Loc.Format("Battle_FloaterHeal", amount.ToString(CultureInfo.InvariantCulture)), GothicUi.LogHeal, now);
            }
        }

        foreach (Match tp in TpTokenRegex.Matches(tokens))
        {
            if (int.TryParse(tp.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int amount))
            {
                AddFloater(slot, Loc.Format("Battle_FloaterTp", amount.ToString(CultureInfo.InvariantCulture)), GothicUi.LogSpell, now);
            }
        }

        if (tokens.Contains("MISS", StringComparison.Ordinal))
        {
            AddFloater(slot, Loc.Get("Battle_FloaterMiss"), MissColor, now);
        }
    }

    private void AddFloater(int slot, string text, Color color, long now)
    {
        if (slot < 0 || slot >= _slotNames.Length)
        {
            return;
        }

        float jitter = ((_floaterSequence++ % 5) - 2) * FloatingNumberJitterPx;
        _floaters.Add(new FloatingNumber(
            slot, text, color, now + FloatingNumberLifetimeMs, jitter));
    }

    private void PruneFloaters(long now)
    {
        for (int i = _floaters.Count - 1; i >= 0; i--)
        {
            if (now >= _floaters[i].ExpiresAtMs)
            {
                _floaters.RemoveAt(i);
            }
        }
    }

    private int FindSlotByName(string name)
    {
        for (int i = 0; i < _slotNames.Length; i++)
        {
            if (string.Equals(_slotNames[i], name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private int FindSlotByPrefix(string text, out int nameLength)
    {
        int bestSlot = -1;
        nameLength = 0;
        for (int i = 0; i < _slotNames.Length; i++)
        {
            string name = _slotNames[i];
            if (string.IsNullOrEmpty(name) || name.Length <= nameLength)
            {
                continue;
            }

            if (string.Equals(text, name, StringComparison.Ordinal)
                || text.StartsWith(name + " ", StringComparison.Ordinal))
            {
                bestSlot = i;
                nameLength = name.Length;
            }
        }

        return bestSlot;
    }

    // ---- Rendering: M11 gothic combat presentation ----

    // ---- Top bar ----

    private void DrawTopBar(SpriteBatch batch, SpriteFont font)
    {
        Rectangle bar = TopBarBounds;
        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, bar, 12);

        const float brandScale = 0.9f;
        string brand = BrandText.ToUpperInvariant();
        Vector2 brandPos = new(bar.X + 12, bar.Y + 6);
        batch.DrawString(font, brand, brandPos + new Vector2(1, 1), Color.Black * 0.65f, 0f, Vector2.Zero, brandScale, SpriteEffects.None, 0f);
        batch.DrawString(font, brand, brandPos, GothicUi.GoldBright, 0f, Vector2.Zero, brandScale, SpriteEffects.None, 0f);
        float brandW = font.MeasureString(brand).X * brandScale;

        const float subtitleScale = 0.7f;
        string subtitle = Loc.Format("Battle_TopBarSubtitle", _session.Round);
        batch.DrawString(
            font, subtitle, new Vector2(brandPos.X + brandW + 12, brandPos.Y + 2),
            GothicUi.TealText, 0f, Vector2.Zero, subtitleScale, SpriteEffects.None, 0f);

        int pillRight = bar.Right - 10;
        int pillY = bar.Y + 7;
        string turnText = _session.CurrentActor?.Name ?? Loc.Get("Battle_EmDash");
        DrawPill(batch, font, ref pillRight, pillY, Loc.Get("Battle_PillTurn"), turnText);
        DrawPill(batch, font, ref pillRight, pillY, Loc.Get("Battle_PillParty"), Loc.Format("Battle_Fraction", CountAlive(true), _partyCount));
        DrawPill(batch, font, ref pillRight, pillY, Loc.Get("Battle_PillFoes"), Loc.Format("Battle_Fraction", CountAlive(false), _enemyCount));
        if (_session.Outcome is { } outcome)
        {
            DrawPill(batch, font, ref pillRight, pillY, Loc.Get("Battle_PillResult"), OutcomeText(outcome));
        }
    }

    private void DrawPill(
        SpriteBatch batch, SpriteFont font, ref int rightX, int y, string label, string value, float scale = 0.66f)
    {
        const float padX = 7f;
        const float gap = 4f;
        float labelW = font.MeasureString(label).X * scale;
        float valueW = font.MeasureString(value).X * scale;
        int w = (int)MathF.Ceiling(labelW + gap + valueW + 2 * padX);
        int h = (int)MathF.Ceiling(font.LineSpacing * scale) + 5;
        Rectangle rect = new(rightX - w, y, w, h);
        batch.Draw(_whiteTexture, rect, new Color(8, 10, 14) * 0.72f);
        GothicUi.DrawBorder(batch, _whiteTexture, rect, 1, GothicUi.GoldMid * 0.32f);
        float textY = rect.Y + 2f;
        batch.DrawString(font, label, new Vector2(rect.X + padX, textY), GothicUi.MutedText, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        batch.DrawString(font, value, new Vector2(rect.X + padX + labelW + gap, textY), GothicUi.GoldBright, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        rightX = rect.X - 6;
    }

    private int CountAlive(bool playerSide)
    {
        int alive = 0;
        for (int i = 0; i < _snapshot.Count; i++)
        {
            Combatant c = _snapshot[i];
            if (c.IsPlayer == playerSide && c.Hp > 0)
            {
                alive++;
            }
        }

        return alive;
    }

    /// <summary>
    /// Draws one gothic panel header (gold uppercase title + optional right
    /// chip + separator rule) and returns the content top y below the rule.
    /// If the title + badge do not fit, the badge ellipsizes to the remaining
    /// width (never overlaps the title or leaves the panel).
    /// </summary>
    private int DrawPanelHeader(
        SpriteBatch batch, SpriteFont font, Rectangle panel, string title, string? badge, float badgeScale = ChipScale)
    {
        int x = panel.X + PanelPadding;
        int y = panel.Y + HeaderY;
        string upper = title.ToUpperInvariant();
        batch.DrawString(font, upper, new Vector2(x + 1, y + 1), Color.Black * 0.55f, 0f, Vector2.Zero, HeaderScale, SpriteEffects.None, 0f);
        batch.DrawString(font, upper, new Vector2(x, y), GothicUi.GoldBright, 0f, Vector2.Zero, HeaderScale, SpriteEffects.None, 0f);

        if (!string.IsNullOrEmpty(badge))
        {
            float titleW = font.MeasureString(upper).X * HeaderScale;
            float available = panel.Width - 2 * PanelPadding - titleW - 14f;
            float availableForText = available - (12f * badgeScale);
            if (availableForText > 0f)
            {
                string shown = GothicUi.FitText(font, badge, availableForText, badgeScale);
                if (shown.Length > 0)
                {
                    GothicUi.DrawChip(batch, font, _whiteTexture, shown, panel.Right - PanelPadding, y, badgeScale);
                }
            }
        }

        int ruleY = (int)MathF.Ceiling(y + (font.LineSpacing * HeaderScale)) + 2;
        batch.Draw(_whiteTexture, new Rectangle(x, ruleY, panel.Width - (2 * PanelPadding), 1), GothicUi.GoldMid * 0.45f);
        return ruleY + 5;
    }

    // ---- Encounter banner (top-centre) ----

    private int FeaturedEnemyIndex()
    {
        if (_enemyCount <= 0)
        {
            return -1;
        }

        if (_mode == SceneMode.TargetPicker && _targetEnemySide
            && _targetSelected >= 0 && _targetSelected < _targetCandidates.Count)
        {
            int slot = _targetCandidates[_targetSelected];
            int j = slot - _partyCount;
            if (j >= 0 && j < _enemyCount)
            {
                return j;
            }
        }

        for (int j = 0; j < _enemyCount; j++)
        {
            int slot = _partyCount + j;
            if (slot < _snapshot.Count && _snapshot[slot].Hp > 0)
            {
                return j;
            }
        }

        return 0;
    }

    private void DrawEncounterBar(SpriteBatch batch, SpriteFont font)
    {
        int featured = FeaturedEnemyIndex();
        if (featured < 0 || _partyCount + featured >= _snapshot.Count)
        {
            return;
        }

        Combatant enemy = _snapshot[_partyCount + featured];
        Rectangle bar = EncounterBarBounds;
        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, bar, 16);
        if (enemy.IsBoss)
        {
            Rectangle inner = new(bar.X + 3, bar.Y + 3, bar.Width - 6, bar.Height - 6);
            batch.Draw(_whiteTexture, inner, new Color(70, 20, 22) * 0.35f);
            GothicUi.DrawBorder(batch, _whiteTexture, inner, 1, new Color(212, 175, 55) * 0.7f);
        }

        const float titleScale = 0.82f;
        string name = enemy.Name.ToUpperInvariant();
        string bossTag = Loc.Get("Battle_BossTag");
        float titleW = font.MeasureString(enemy.IsBoss ? name + bossTag : name).X * titleScale;
        float titleX = bar.X + (bar.Width - titleW) / 2f;
        float titleY = bar.Y + 4f;
        batch.DrawString(font, name, new Vector2(titleX + 1, titleY + 1), Color.Black * 0.75f, 0f, Vector2.Zero, titleScale, SpriteEffects.None, 0f);
        batch.DrawString(font, name, new Vector2(titleX, titleY), GothicUi.GoldBright, 0f, Vector2.Zero, titleScale, SpriteEffects.None, 0f);
        if (enemy.IsBoss)
        {
            float nameW = font.MeasureString(name).X * titleScale;
            batch.DrawString(font, bossTag, new Vector2(titleX + nameW + 1, titleY + 1), Color.Black * 0.75f, 0f, Vector2.Zero, titleScale, SpriteEffects.None, 0f);
            batch.DrawString(font, bossTag, new Vector2(titleX + nameW, titleY), new Color(239, 96, 86), 0f, Vector2.Zero, titleScale, SpriteEffects.None, 0f);
        }

        const int trackW = 280;
        Rectangle track = new(bar.X + ((bar.Width - trackW) / 2), bar.Y + 27, trackW, 9);
        float ratio = enemy.MaxHp > 0 ? Math.Clamp(enemy.Hp / (float)enemy.MaxHp, 0f, 1f) : 0f;
        GothicUi.DrawMeter(
            batch, _whiteTexture, track, ratio, -1f,
            enemy.IsBoss ? GothicUi.BossHpStart : GothicUi.EnemyHpStart,
            enemy.IsBoss ? GothicUi.BossHpEnd : GothicUi.EnemyHpEnd);
        const float hpScale = 0.55f;
        string hpText = Loc.Format("Battle_Fraction", Math.Max(0, enemy.Hp), enemy.MaxHp);
        float hpW = font.MeasureString(hpText).X * hpScale;
        batch.DrawString(font, hpText, new Vector2(track.Right + 7, track.Y - 2), GothicUi.MeterLabelColor, 0f, Vector2.Zero, hpScale, SpriteEffects.None, 0f);

        DrawBadgeRowCentered(batch, font, bar.X + 8, bar.Right - 8, bar.Y + 39, enemy);
    }

    private void DrawBadgeRowCentered(SpriteBatch batch, SpriteFont font, int left, int right, int y, Combatant c)
    {
        const float scale = 0.54f;
        var badges = new List<(string Label, Color Border, Color Text)>();
        foreach (ActiveStatus status in _session.StatusesOf(c.Id))
        {
            string label = Loc.Format("Battle_StatusBadge", StatusKindLabel(status.Kind), status.RemainingTurns).ToUpperInvariant();
            Color color = StatusColor(status.Kind);
            badges.Add((label, color, color));
        }

        foreach (string? affixId in new[] { c.AffixId1, c.AffixId2 })
        {
            AffixDef? affix = Affixes.Find(affixId);
            if (affix is null)
            {
                continue;
            }

            badges.Add((affix.Visual.StatusChipLabel.ToUpperInvariant(), AffixChipBorder, AffixChipText));
        }

        if (badges.Count == 0)
        {
            return;
        }

        const int gap = 4;
        int total = (badges.Count - 1) * gap;
        foreach ((string label, _, _) in badges)
        {
            total += GothicUi.BadgeWidth(font, label, scale);
        }

        int x = left + Math.Max(0, (right - left - total) / 2);
        foreach ((string label, Color border, Color text) in badges)
        {
            int w = GothicUi.BadgeWidth(font, label, scale);
            if (x + w > right)
            {
                break;
            }

            GothicUi.DrawBadgeLeft(batch, font, _whiteTexture, label, x, y, border, text, scale);
            x += w + gap;
        }
    }

    // ---- Central enemy arena (M7 T4.4 battle art + affix presentation) ----

    private void DrawArena(SpriteBatch batch, SpriteFont font)
    {
        if (_enemyCount <= 0)
        {
            return;
        }

        int availW = VirtualScreen.Width - Margin - ArenaX;
        int availH = ArenaBottom - ArenaY;
        bool anyBoss = false;
        for (int j = 0; j < _enemyCount; j++)
        {
            int slot = _partyCount + j;
            if (slot < _snapshot.Count && _snapshot[slot].IsBoss)
            {
                anyBoss = true;
            }
        }

        int baseFrame = anyBoss
            ? BossMinionFrameSize
            : _enemyCount switch
            {
                1 => UnitFrameSingle,
                2 => UnitFrameTwo,
                3 => UnitFrameThree,
                _ => UnitFrameFour,
            };

        int[] frames = new int[_enemyCount];
        int totalW = UnitGap * (_enemyCount - 1);
        for (int j = 0; j < _enemyCount; j++)
        {
            Combatant c = _snapshot[_partyCount + j];
            frames[j] = anyBoss ? (c.IsBoss ? BossFrameSize : BossMinionFrameSize) : baseFrame;
            totalW += frames[j];
        }

        int maxWidth = availW - 16;
        if (totalW > maxWidth)
        {
            float factor = maxWidth / (float)totalW;
            totalW = UnitGap * (_enemyCount - 1);
            for (int j = 0; j < _enemyCount; j++)
            {
                frames[j] = Math.Max(64, (int)MathF.Floor(frames[j] * factor));
                totalW += frames[j];
            }
        }

        int maxFrame = 0;
        for (int j = 0; j < _enemyCount; j++)
        {
            maxFrame = Math.Max(maxFrame, frames[j]);
        }

        int heightCap = availH - UnitPlateHeight - 8;
        if (maxFrame > heightCap)
        {
            float factor = heightCap / (float)maxFrame;
            totalW = UnitGap * (_enemyCount - 1);
            for (int j = 0; j < _enemyCount; j++)
            {
                frames[j] = Math.Max(64, (int)MathF.Floor(frames[j] * factor));
                totalW += frames[j];
            }
        }

        int cursor = ArenaX + ((availW - totalW) / 2);
        for (int j = 0; j < _enemyCount; j++)
        {
            int size = frames[j];
            int frameX = cursor;
            int frameY = ArenaBottom - UnitPlateHeight - 4 - size;
            Rectangle frame = new(frameX, frameY, size, size);
            int slot = _partyCount + j;
            _enemyCardRects[j] = new Rectangle(frameX, frameY, size, size + 4 + UnitPlateHeight);
            DrawEnemyUnit(batch, font, j, slot, frame);
            cursor += size + UnitGap;
        }
    }

    private void DrawEnemyUnit(SpriteBatch batch, SpriteFont font, int j, int slot, Rectangle frame)
    {
        Combatant c = _snapshot[slot];
        bool alive = c.Hp > 0;
        bool targeted = _mode == SceneMode.TargetPicker && _targetEnemySide
            && _targetSelected >= 0 && _targetSelected < _targetCandidates.Count
            && _targetCandidates[_targetSelected] == slot;
        bool hit = _hitUntilMs[slot] > 0 && Environment.TickCount64 < _hitUntilMs[slot];

        if (targeted)
        {
            Rectangle glow = frame;
            glow.Inflate(4, 4);
            batch.Draw(_whiteTexture, glow, GothicUi.ActiveGlow * 0.32f);
        }
        else if (hit)
        {
            Rectangle glow = frame;
            glow.Inflate(3, 3);
            batch.Draw(_whiteTexture, glow, GothicUi.HitRing * 0.34f);
        }

        DrawEnemySprite(batch, font, j, slot, c, frame);
        DrawCombatantBadges(batch, font, c, frame);

        if (!alive)
        {
            batch.Draw(_whiteTexture, frame, new Color(10, 10, 12) * 0.55f);
            GothicUi.DrawBadge(batch, font, _whiteTexture, Loc.Get("Battle_KoBadge"), frame.Right - 4, frame.Y + 4, GothicUi.GoldMid, GothicUi.MutedText, 0.56f);
        }

        const float nameScale = 0.72f;
        float nameY = frame.Bottom + 4f;
        string name = GothicUi.FitText(font, c.Name, frame.Width + 18f, nameScale);
        float nameW = font.MeasureString(name).X * nameScale;
        float nameX = frame.Center.X - (nameW / 2f);
        batch.DrawString(font, name, new Vector2(nameX + 1, nameY + 1), Color.Black * 0.7f, 0f, Vector2.Zero, nameScale, SpriteEffects.None, 0f);
        Color nameColor = !alive ? GothicUi.MutedText : targeted ? Color.White : GothicUi.GoldBright;
        batch.DrawString(font, name, new Vector2(nameX, nameY), nameColor, 0f, Vector2.Zero, nameScale, SpriteEffects.None, 0f);

        const float labelScale = 0.54f;
        float labelY = nameY + (font.LineSpacing * nameScale) + 1f;
        Color labelColor = alive ? GothicUi.MeterLabelColor : GothicUi.MutedText;
        int plateW = Math.Max(frame.Width, 96);
        int plateX = frame.Center.X - (plateW / 2);
        string hpText = Loc.Format("Battle_Fraction", Math.Max(0, c.Hp), c.MaxHp);
        float hpW = font.MeasureString(hpText).X * labelScale;
        batch.DrawString(font, Loc.Get("Battle_HpLabel"), new Vector2(plateX, labelY), labelColor, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);
        batch.DrawString(font, hpText, new Vector2(plateX + plateW - hpW, labelY), labelColor, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);

        Rectangle track = new(plateX, (int)MathF.Ceiling(labelY + (font.LineSpacing * labelScale)) + 1, plateW, MeterTrackHeight);
        float ratio = c.MaxHp > 0 ? Math.Clamp(c.Hp / (float)c.MaxHp, 0f, 1f) : 0f;
        GothicUi.DrawMeter(
            batch, _whiteTexture, track, ratio, -1f,
            c.IsBoss ? GothicUi.BossHpStart : GothicUi.EnemyHpStart,
            c.IsBoss ? GothicUi.BossHpEnd : GothicUi.EnemyHpEnd);
    }

    /// <summary>
    /// Loads the enemy battle art (M7 T4.4): enemy j's texture is
    /// <c>monsters/&lt;key&gt;.png</c> (band party, key from
    /// <see cref="MonsterArtMap.ArtKeyForSpecies"/>) or <c>bosses/&lt;id&gt;.png</c>
    /// (the elite boss — <c>Id</c> IS the boss id). Absent files load null (the
    /// loader's rule-9 contract); an unresolvable theme/species key degrades to
    /// null too (resolution never throws). Called from LoadContent only.
    /// </summary>
    private void LoadEnemyArt()
    {
        _enemyArt = new Texture2D?[_enemyCount];
        for (int j = 0; j < _enemyCount; j++)
        {
            int slot = _partyCount + j;
            if (slot >= _snapshot.Count)
            {
                break;
            }

            string? path = ResolveEnemyArtPath(_snapshot[slot]);
            if (path is not null)
            {
                _enemyArt[j] = _host.Assets.LoadTexture(path); // null when absent (rule 9)
            }
        }
    }

    /// <summary>
    /// The repo-relative art path of one enemy combatant (M7 T4.4), or null
    /// when the key cannot be resolved (an unknown theme/species — the
    /// placeholder path). Bosses use their id (the <c>bosses/&lt;id&gt;.png</c>
    /// stem); monsters resolve through <see cref="MonsterArtMap.ArtKeyForSpecies"/>
    /// with the battle's theme, guarded so a catalog mismatch never throws.
    /// </summary>
    private string? ResolveEnemyArtPath(Combatant c)
    {
        if (c.IsBoss)
        {
            return $"bosses/{c.Id}.png";
        }

        try
        {
            string key = MonsterArtMap.ArtKeyForSpecies(_themeId, c.Name);
            return $"monsters/{key}.png";
        }
        catch (Exception)
        {
            // Unknown theme/species (should not occur for a catalog-composed
            // plan) — the tinted placeholder stands in (rule 9: never throws).
            return null;
        }
    }

    /// <summary>
    /// Loads the per-party character portraits (M11 T11.1) for the hero cards
    /// — <see cref="PortraitCatalog.CharacterPortraitKey"/>'s race × class
    /// path from the in-memory <c>TownState.Party</c> (no file IO; the host's
    /// party is already loaded). Absent art, an unknown race/class id or a
    /// missing party snapshot degrades to null (the initials/tinted
    /// placeholder — rule 9). Called from LoadContent only.
    /// </summary>
    private void LoadPartyArt()
    {
        _partyArt = new Texture2D?[_partyCount];
        PartyFile? party = _host.TownState?.Party;
        for (int i = 0; i < _partyCount && i < _snapshot.Count; i++)
        {
            string? path = ResolvePartyArtPath(_snapshot[i], party);
            if (path is not null)
            {
                _partyArt[i] = _host.Assets.LoadTexture(path); // null when absent (rule 9)
            }
        }
    }

    private static string? ResolvePartyArtPath(Combatant c, PartyFile? party)
    {
        if (!c.IsPlayer || party is null || string.IsNullOrEmpty(c.ClassId))
        {
            return null;
        }

        foreach (Character member in party.Active)
        {
            if (!string.Equals(member.Id, c.Id, StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                return PortraitCatalog.CharacterPortraitKey(member);
            }
            catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Injects the §15.9 affix "emerges!" battle-log line(s) (M7 T4.4): one
    /// <c>"An {Affix} {Monster} emerges!"</c> entry per affixed enemy, keyed on
    /// the primary affix (<c>AffixId1</c>, else <c>AffixId2</c>) via
    /// <see cref="Affixes.BattleLogLine"/>. Enqueued BEFORE the session's
    /// entries (the ctor calls this first) so the intro reveals first. The
    /// species id is prettified to Title Case for the flavor line; the Action
    /// is "Affix" so <c>SpawnFloatersForEntry</c> spawns no damage floater and
    /// <c>LogEntryColor</c> colors it as loot. No-op when no enemy is affixed.
    /// </summary>
    private void InjectAffixEmergesLines()
    {
        for (int j = 0; j < _enemyCount; j++)
        {
            int slot = _partyCount + j;
            if (slot >= _snapshot.Count)
            {
                break;
            }

            Combatant c = _snapshot[slot];
            AffixDef? affix = Affixes.Find(c.AffixId1) ?? Affixes.Find(c.AffixId2);
            if (affix is null)
            {
                continue; // no affix → no emerges line
            }

            string line = Affixes.BattleLogLine(affix, PrettifySpecies(c.Name));
            var entry = new BattleLogEntry(_session.Round, c.Name, "Affix", line);
            _allEntries.Add(entry);
            _pendingEntries.Enqueue(entry);
        }
    }

    /// <summary>
    /// Draws one enemy's illustration in the arena (M7 T4.4): the battle art
    /// when loaded, else the rule-9 tinted placeholder + initial. The affix
    /// overlay parameterizes the sprite by the carried affix's Visual column —
    /// aura glow behind, sprite tint, particle flecks, and the Brute "enlarged"
    /// scale-up. No frame border is drawn around the enemy. Pure presentation:
    /// no RNG, no IO.
    /// </summary>
    private void DrawEnemySprite(
        SpriteBatch batch, SpriteFont font, int j, int slot, Combatant c, Rectangle frame)
    {
        AffixDef? affix = Affixes.Find(c.AffixId1) ?? Affixes.Find(c.AffixId2);
        AffixVisualData? visual = affix?.Visual;
        Texture2D? art = j < _enemyArt.Length ? _enemyArt[j] : null;

        // Aura glow BEHIND the frame — conveys even on the placeholder path.
        if (visual is not null && visual.Aura.Length > 0)
        {
            Rectangle glow = frame;
            glow.Inflate(4, 4);
            Color aura = AuraColor(visual.Aura);
            batch.Draw(_whiteTexture, glow, new Color((int)aura.R, (int)aura.G, (int)aura.B, 120));
        }

        batch.Draw(_whiteTexture, frame, new Color(13, 17, 24));
        if (art is not null)
        {
            Rectangle drawRect = frame;
            if (visual is { Enlarged: true })
            {
                int grown = (int)(frame.Width * 1.15f);
                int delta = (grown - frame.Width) / 2;
                drawRect = new Rectangle(frame.X - delta, frame.Y - delta, grown, grown);
            }

            Color tint = visual is not null && visual.Tint.Length > 0 ? TintColor(visual.Tint) : Color.White;
            GothicUi.DrawCovered(batch, art, drawRect, tint);
        }
        else
        {
            batch.Draw(_whiteTexture, frame, DimColor(_slotColors[slot]));
            string initial = c.Name.Length > 0 ? c.Name[..1].ToUpperInvariant() : Loc.Get("Battle_InitialFallback");
            const float scale = 1.9f;
            Vector2 size = font.MeasureString(initial) * scale;
            batch.DrawString(
                font, initial,
                new Vector2(frame.X + ((frame.Width - size.X) / 2f), frame.Y + ((frame.Height - size.Y) / 2f)),
                new Color(10, 12, 16) * 0.78f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        // Particle flecks ON TOP — deterministic, conveys the affix particle
        // cue on both the art and the placeholder path.
        if (visual is not null && visual.Particle.Length > 0)
        {
            DrawParticleFlecks(batch, _whiteTexture, frame, ParticleColor(visual.Particle));
        }
    }

    /// <summary>
    /// Draws a combatant's combat-status + §15.9 affix badges stacked at the
    /// top-right inside its portrait/sprite frame (M11 T11.1): status badges
    /// use the status colour scheme, affix badges the purple affix scheme;
    /// overflow past the frame bottom clips (never overlaps the card text).
    /// </summary>
    private void DrawCombatantBadges(SpriteBatch batch, SpriteFont font, Combatant c, Rectangle frame)
    {
        const float badgeScale = 0.54f;
        float y = frame.Y + 4f;
        float bottom = frame.Bottom - 2f;
        int right = frame.Right - 4;
        int badgeHeight = GothicUi.BadgeHeight(font, badgeScale);

        foreach (ActiveStatus status in _session.StatusesOf(c.Id))
        {
            if (y + badgeHeight > bottom)
            {
                break;
            }

            string label = Loc.Format("Battle_StatusBadge", StatusKindLabel(status.Kind), status.RemainingTurns).ToUpperInvariant();
            Color color = StatusColor(status.Kind);
            GothicUi.DrawBadge(batch, font, _whiteTexture, label, right, (int)y, color, color, badgeScale);
            y += badgeHeight + 2;
        }

        foreach (string? affixId in new[] { c.AffixId1, c.AffixId2 })
        {
            AffixDef? affix = Affixes.Find(affixId);
            if (affix is null)
            {
                continue;
            }

            if (y + badgeHeight > bottom)
            {
                break;
            }

            string label = affix.Visual.StatusChipLabel.ToUpperInvariant();
            GothicUi.DrawBadge(batch, font, _whiteTexture, label, right, (int)y, AffixChipBorder, AffixChipText, badgeScale);
            y += badgeHeight + 2;
        }
    }

    // ---- Left command panel + floating picker submenu ----

    private (string Title, string? Badge) ActionHeader()
    {
        if (_session.Outcome is { } outcome)
        {
            return (Loc.Get("Battle_BattleOver"), OutcomeText(outcome));
        }

        if (_mode == SceneMode.Pacing)
        {
            return (CombatTitle, Loc.Get("Battle_Resolving"));
        }

        return (CombatTitle, _session.CurrentActor?.Name ?? Loc.Get("Battle_EmDash"));
    }

    private void DrawCommandPanel(SpriteBatch batch, SpriteFont font)
    {
        Rectangle panel = CommandPanelBounds;
        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, panel, 24);
        (string title, string? badge) = ActionHeader();
        int contentTop = DrawPanelHeader(batch, font, panel, title, badge, 0.55f);
        int x = panel.X + PanelPadding;
        int width = panel.Width - (2 * PanelPadding);
        int bottom = panel.Bottom - PanelPadding;
        int count = ActionRows.Length;
        const int gap = 4;
        float buttonH = (bottom - contentTop - (gap * (count - 1))) / (float)count;
        bool dimmed = _session.Outcome is not null || _mode == SceneMode.Pacing;

        for (int i = 0; i < count; i++)
        {
            Rectangle rect = new(
                x,
                contentTop + (int)MathF.Round(i * (buttonH + gap)),
                width,
                (int)MathF.Round(buttonH));
            (MenuChoice choice, string labelKey, _, bool enabled) = ActionRows[i];
            bool highlight = _mode == SceneMode.Menu
                ? i == _selectedIndex
                : _mode is SceneMode.AbilityPicker or SceneMode.ItemPicker or SceneMode.TargetPicker
                    ? i == _menuReturnSelection
                    : false;
            string text = Loc.Format("Battle_ActionButton", ActionGlyph(choice), Loc.Get(labelKey));
            GothicUi.DrawButton(
                batch, font, _whiteTexture, rect, text, ActionStyle(choice), highlight, enabled && !dimmed, 0.78f);
        }

        if (_mode == SceneMode.Pacing && _session.Outcome is null)
        {
            Rectangle veil = new(panel.X + 4, contentTop - 2, panel.Width - 8, bottom - contentTop + 4);
            batch.Draw(_whiteTexture, veil, new Color(8, 10, 14) * 0.62f);
            string msg = Loc.Get("Battle_ResolvingTurn");
            const float scale = 0.66f;
            float w = font.MeasureString(msg).X * scale;
            batch.DrawString(
                font, msg,
                new Vector2(panel.X + ((panel.Width - w) / 2f), contentTop + ((bottom - contentTop) / 2f) - 8f),
                GothicUi.TealText, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }
    }

    private void DrawPickerPanel(SpriteBatch batch, SpriteFont font)
    {
        if (_mode is not (SceneMode.AbilityPicker or SceneMode.ItemPicker or SceneMode.TargetPicker)
            || _session.Outcome is not null)
        {
            return;
        }

        string title;
        string? badge = _session.CurrentActor?.Name ?? Loc.Get("Battle_EmDash");
        int rowCount;
        string emptyText;
        int selectedIndex;
        var rows = new List<(string Label, string? Detail, bool Enabled)>();
        bool showNoAffordable = false;

        switch (_mode)
        {
            case SceneMode.AbilityPicker:
            {
                title = _abilityKind == AbilityKind.Skill
                    ? Loc.Get("Battle_TitleSkill")
                    : Loc.Get("Battle_TitleSpell");
                if (_session.CurrentActor is { } actor)
                {
                    badge = Loc.Format("Battle_PickerTpBadge", actor.Name, actor.Tp, actor.MaxTp);
                }

                rowCount = _abilityRows.Count;
                emptyText = EmptyAbilityText;
                selectedIndex = _abilitySelected;
                foreach (AbilityRow row in _abilityRows)
                {
                    rows.Add((row.Ability.Name, Loc.Format("Battle_AbilityDetail", row.Ability.TpCost, TargetLabel(row.Ability.Target)), row.Affordable));
                }

                showNoAffordable = _abilityRows.Count > 0 && _abilitySelected < 0;
                break;
            }
            case SceneMode.ItemPicker:
            {
                title = Loc.Get("Battle_TitleItems");
                rowCount = _itemRows.Count;
                emptyText = EmptyItemText;
                selectedIndex = _itemSelected;
                foreach (ItemRow row in _itemRows)
                {
                    rows.Add((Loc.Format("Battle_ItemRow", row.Name, row.Qty), DescribeConsumableEffect(row.Effect), true));
                }

                break;
            }
            default:
            {
                title = _pendingItemId is not null
                    ? Loc.Get("Battle_TitleItemTarget")
                    : _targetEnemySide ? Loc.Get("Battle_TitleEnemyTarget") : Loc.Get("Battle_TitleAllyTarget");
                rowCount = _targetCandidates.Count;
                emptyText = EmptyTargetText;
                selectedIndex = _targetSelected;
                foreach (int slot in _targetCandidates)
                {
                    Combatant c = _snapshot[slot];
                    string label = c.IsPlayer ? c.Name : PrettifySpecies(c.Name);
                    rows.Add((label, Loc.Format("Battle_TargetHpDetail", Math.Max(0, c.Hp), c.MaxHp), true));
                }

                break;
            }
        }

        int contentOffset = HeaderY + (int)MathF.Ceiling(font.LineSpacing * HeaderScale) + 2 + 5;
        int rowsHeight = Math.Max(1, rowCount) * PickerRowHeight;
        if (showNoAffordable)
        {
            rowsHeight += 18;
        }

        Rectangle panel = new(PickerX, PickerY, PickerWidth, contentOffset + rowsHeight + PanelPadding);
        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, panel, 22);
        int contentTop = DrawPanelHeader(batch, font, panel, title, badge, 0.64f);
        if (rowCount == 0)
        {
            const float scale = 0.72f;
            batch.DrawString(font, emptyText, new Vector2(panel.X + PanelPadding + 4, contentTop + 4), GothicUi.MutedText, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            return;
        }

        Rectangle rowsArea = new(panel.X + PanelPadding, contentTop, panel.Width - (2 * PanelPadding), rowCount * PickerRowHeight);
        DrawPickerRows(batch, font, rowsArea, rows, selectedIndex);
        if (showNoAffordable)
        {
            const float scale = 0.6f;
            string noAffordableText = NoAffordableAbilityText;
            float nw = font.MeasureString(noAffordableText).X * scale;
            batch.DrawString(
                font, noAffordableText,
                new Vector2(panel.X + ((panel.Width - nw) / 2f), rowsArea.Bottom + 1),
                GothicUi.MutedText, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }
    }

    private void DrawPickerRows(
        SpriteBatch batch,
        SpriteFont font,
        Rectangle area,
        IReadOnlyList<(string Label, string? Detail, bool Enabled)> rows,
        int selectedIndex)
    {
        if (rows.Count == 0)
        {
            return;
        }

        const float padX = 6f;
        float rowH = Math.Min((float)PickerRowHeight, area.Height / rows.Count);
        const float labelScale = 0.68f;
        const float detailScale = 0.60f;
        for (int i = 0; i < rows.Count; i++)
        {
            (string label, string? detail, bool enabled) = rows[i];
            float y = area.Y + (i * rowH);
            Rectangle rowRect = new(
                (int)area.X, (int)y, area.Width, Math.Max(1, (int)MathF.Ceiling(rowH) - 2));
            bool selected = i == selectedIndex;
            if (selected)
            {
                batch.Draw(_whiteTexture, rowRect, GothicUi.GoldMid * 0.22f);
                GothicUi.DrawBorder(batch, _whiteTexture, rowRect, 1, GothicUi.GoldMid * 0.55f);
                batch.Draw(_whiteTexture, new Rectangle(rowRect.X, rowRect.Y, 2, rowRect.Height), GothicUi.GoldBright);
            }

            Color labelColor = !enabled ? GothicUi.MutedText : selected ? GothicUi.GoldBright : GothicUi.Ivory;
            Color detailColor = !enabled ? GothicUi.MutedText * 0.75f : selected ? GothicUi.GoldBright : GothicUi.MutedText;
            float innerW = area.Width - (2 * padX) - 2;
            float textY = y + Math.Max(1f, (rowH - (font.LineSpacing * labelScale)) / 2f);
            string? shownDetail = detail is { Length: > 0 } ? GothicUi.FitText(font, detail, innerW * 0.55f, detailScale) : null;
            float detailW = shownDetail is not null ? font.MeasureString(shownDetail).X * detailScale : 0f;
            string shownLabel = GothicUi.FitText(font, label, Math.Max(0f, innerW - detailW - 8f), labelScale);
            batch.DrawString(font, shownLabel, new Vector2(area.X + padX + 2, textY), labelColor, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);
            if (shownDetail is not null)
            {
                batch.DrawString(
                    font, shownDetail, new Vector2(area.Right - padX - detailW, textY + 1f),
                    detailColor, 0f, Vector2.Zero, detailScale, SpriteEffects.None, 0f);
            }
        }
    }

    private static string ActionGlyph(MenuChoice choice) => choice switch
    {
        MenuChoice.Attack => "†",
        MenuChoice.Skill => "‡",
        MenuChoice.Spell => "*",
        MenuChoice.Guard => "¤",
        MenuChoice.Item => "+",
        MenuChoice.Flee => "«",
        _ => "·",
    };

    private static GothicButtonStyle ActionStyle(MenuChoice choice) => choice switch
    {
        MenuChoice.Attack => GothicButtonStyle.Danger,
        MenuChoice.Skill => GothicButtonStyle.Arcane,
        MenuChoice.Spell => GothicButtonStyle.Arcane,
        MenuChoice.Guard => GothicButtonStyle.Neutral,
        MenuChoice.Item => GothicButtonStyle.Gold,
        MenuChoice.Flee => GothicButtonStyle.Neutral,
        _ => GothicButtonStyle.Neutral,
    };

    // ---- Chronicle Log (framed text over the backdrop) ----

    private void DrawLog(SpriteBatch batch, SpriteFont font)
    {
        // Owner feedback (2026-12-26): the log goes away once combat is
        // resolved — _endScheduled flips when the outcome is decided and the
        // final entries have streamed, so the rest window shows the outcome
        // banner + floating numbers instead (the log tail is not held).
        if (_endScheduled)
        {
            return;
        }

        string label = LogTitle.ToUpperInvariant();
        const float labelScale = 0.56f;
        batch.DrawString(font, label, new Vector2(LogX + 1, LogLabelY + 1), Color.Black * 0.75f, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);
        batch.DrawString(font, label, new Vector2(LogX, LogLabelY), GothicUi.GoldMid, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);

        var lines = new List<(string Text, Color Color)>();
        int first = Math.Max(0, _visibleEntries.Count - MaxDisplayedLogEntries);
        float wrapWidth = LogWidth / LogTextScale;
        for (int i = first; i < _visibleEntries.Count; i++)
        {
            BattleLogEntry entry = _visibleEntries[i];
            Color color = LogEntryColor(entry);
            string text = Loc.Format("Battle_LogLine", entry.Round, entry.Detail);
            foreach (string wrapped in WrapLine(font, text, wrapWidth))
            {
                lines.Add((wrapped, color));
            }
        }

        float y = LogLinesY;
        if (lines.Count == 0)
        {
            Vector2 emptyPos = new(LogX, y);
            batch.DrawString(font, LogEmptyText, emptyPos + new Vector2(1, 1), Color.Black * 0.8f, 0f, Vector2.Zero, LogTextScale, SpriteEffects.None, 0f);
            batch.DrawString(font, LogEmptyText, emptyPos, GothicUi.MutedText, 0f, Vector2.Zero, LogTextScale, SpriteEffects.None, 0f);
            return;
        }

        int start = Math.Max(0, lines.Count - LogCapacity);
        for (int i = start; i < lines.Count; i++)
        {
            Vector2 pos = new(LogX, y);
            batch.DrawString(font, lines[i].Text, pos + new Vector2(1, 1), Color.Black * 0.8f, 0f, Vector2.Zero, LogTextScale, SpriteEffects.None, 0f);
            batch.DrawString(font, lines[i].Text, pos, lines[i].Color, 0f, Vector2.Zero, LogTextScale, SpriteEffects.None, 0f);
            y += LogLinePitch;
        }
    }

    private Color LogEntryColor(BattleLogEntry entry)
    {
        if (entry.Action == "Status")
        {
            return GothicUi.StatusTickColor;
        }

        if (entry.Detail.Contains("CRITICAL!", StringComparison.Ordinal))
        {
            return GothicUi.GoldBright;
        }

        if (entry.Detail.Contains("MISS", StringComparison.Ordinal))
        {
            return MissColor;
        }

        bool heals = entry.Detail.Contains(" HP", StringComparison.Ordinal)
            && !entry.Detail.Contains("damage", StringComparison.Ordinal);
        return entry.Action switch
        {
            "Attack" => GothicUi.LogDamage,
            "Spell" or "Skill" => heals ? GothicUi.LogHeal : GothicUi.LogSpell,
            "Item" => heals || entry.Detail.Contains("cured", StringComparison.Ordinal)
                || entry.Detail.Contains("guarded", StringComparison.Ordinal)
                ? GothicUi.LogHeal
                : GothicUi.LogLoot,
            "Affix" => GothicUi.LogLoot,
            "Guard" => GothicUi.LogSystem,
            "Flee" => GothicUi.LogSystem,
            _ => GothicUi.LogNormal,
        };
    }

    // ---- Turn-order timeline (right, above the hero cards) ----

    private List<int> BuildTurnOrder()
    {
        List<int> order = [];
        int round = _session.Round;
        for (int i = 0; i < _visibleEntries.Count; i++)
        {
            BattleLogEntry entry = _visibleEntries[i];
            if (entry.Round != round)
            {
                continue;
            }

            int slot = FindSlotByName(entry.ActorName);
            if (slot >= 0 && !order.Contains(slot))
            {
                order.Add(slot);
            }
        }

        var remaining = new List<int>();
        for (int slot = 0; slot < _snapshot.Count; slot++)
        {
            if (_snapshot[slot].Hp > 0 && !order.Contains(slot))
            {
                remaining.Add(slot);
            }
        }

        remaining.Sort((a, b) =>
        {
            int agi = _snapshot[b].Agi.CompareTo(_snapshot[a].Agi);
            return agi != 0 ? agi : a.CompareTo(b);
        });
        order.AddRange(remaining);
        return order;
    }

    private void DrawTurnOrder(SpriteBatch batch, SpriteFont font)
    {
        Rectangle panel = TurnOrderBounds;
        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, panel, 12);

        string label = Loc.Get("Battle_TurnOrder");
        const float labelScale = 0.54f;
        float labelW = font.MeasureString(label).X * labelScale;
        batch.DrawString(font, label, new Vector2(panel.X + 10, panel.Y + 11), GothicUi.MutedText, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);

        List<int> order = BuildTurnOrder();
        if (order.Count == 0)
        {
            return;
        }

        float areaX = panel.X + 12 + labelW + 8;
        float areaW = panel.Right - 10 - areaX;
        const float tokenSize = 24f;
        const float gap = 6f;
        float total = (order.Count * tokenSize) + (Math.Max(0, order.Count - 1) * gap);
        float startX = areaX + Math.Max(0f, (areaW - total) / 2f);

        if (order.Count > 1)
        {
            batch.Draw(
                _whiteTexture,
                new Rectangle(
                    (int)(startX + (tokenSize / 2f)),
                    (int)(panel.Y + (panel.Height / 2f) - 1f),
                    (int)MathF.Max(1f, total - tokenSize),
                    2),
                new Color(46, 96, 140));
        }

        string? currentId = _session.CurrentActor?.Id;
        for (int k = 0; k < order.Count; k++)
        {
            int slot = order[k];
            Combatant c = _snapshot[slot];
            bool current = currentId is not null && string.Equals(c.Id, currentId, StringComparison.Ordinal);
            Rectangle token = new(
                (int)(startX + (k * (tokenSize + gap))),
                panel.Y + ((panel.Height - 24) / 2),
                24,
                24);
            if (token.Right > panel.Right - 6)
            {
                break;
            }

            if (current)
            {
                Rectangle glow = token;
                glow.Inflate(2, 2);
                batch.Draw(_whiteTexture, glow, GothicUi.ActiveGlow * 0.35f);
            }

            Texture2D? art = c.IsPlayer
                ? slot < _partyArt.Length ? _partyArt[slot] : null
                : slot - _partyCount < _enemyArt.Length ? _enemyArt[slot - _partyCount] : null;
            if (art is not null)
            {
                GothicUi.DrawCovered(batch, art, token, c.Hp > 0 ? Color.White : new Color(110, 110, 110));
            }
            else
            {
                Color fill = c.Hp > 0 ? _slotColors[slot] : GothicUi.MutedText * 0.7f;
                batch.Draw(_whiteTexture, token, fill);
                string initial = c.Name.Length > 0 ? c.Name[..1].ToUpperInvariant() : Loc.Get("Battle_InitialFallback");
                const float s = 0.55f;
                float iw = font.MeasureString(initial).X * s;
                float ih = font.LineSpacing * s;
                batch.DrawString(
                    font, initial, new Vector2(token.X + ((24 - iw) / 2f), token.Y + ((24 - ih) / 2f)),
                    new Color(10, 12, 16), 0f, Vector2.Zero, s, SpriteEffects.None, 0f);
            }

            if (c.Hp <= 0)
            {
                batch.Draw(_whiteTexture, token, new Color(8, 10, 14) * 0.55f);
            }

            GothicUi.DrawBorder(
                batch, _whiteTexture, token, current ? 2 : 1,
                current ? GothicUi.GoldBright : c.Hp > 0 ? GothicUi.PortraitBorder : new Color(50, 42, 36));
        }
    }

    // ---- Guild Party hero cards (full-width bottom row) ----

    private void DrawPartyCards(SpriteBatch batch, SpriteFont font)
    {
        if (_partyCount <= 0)
        {
            return;
        }

        int totalWidth = VirtualScreen.Width - (2 * Margin);
        int gap = HeroCardGap;
        int natural = (totalWidth - (gap * (_partyCount - 1))) / _partyCount;
        int cardW = Math.Min(MaxHeroCardWidth, Math.Max(1, natural));
        int total = (_partyCount * cardW) + (gap * (_partyCount - 1));
        int startX = Margin + ((totalWidth - total) / 2);
        for (int i = 0; i < _partyCount; i++)
        {
            Rectangle card = new(startX + (i * (cardW + gap)), HeroCardsY, cardW, HeroCardsHeight);
            _partyRowRects[i] = card;
            DrawPartyCard(batch, font, i, card);
        }
    }

    private void DrawPartyCard(SpriteBatch batch, SpriteFont font, int i, Rectangle card)
    {
        Combatant c = _snapshot[i];
        bool alive = c.Hp > 0;
        bool current = alive && IsCurrentActor(c);
        int targetedSlot = _mode == SceneMode.TargetPicker && !_targetEnemySide
            && _targetSelected >= 0 && _targetSelected < _targetCandidates.Count
            ? _targetCandidates[_targetSelected]
            : -1;
        bool targeted = i == targetedSlot;
        bool hit = _hitUntilMs[i] > 0 && Environment.TickCount64 < _hitUntilMs[i];
        float hpRatio = c.MaxHp > 0 ? Math.Clamp(c.Hp / (float)c.MaxHp, 0f, 1f) : 0f;
        float trailRatio = i < _hpTrail.Length && c.MaxHp > 0
            ? Math.Clamp(_hpTrail[i] / c.MaxHp, 0f, 1f)
            : hpRatio;
        var data = new PartyCardPainter.CardData(
            Name: c.Name,
            ClassName: ClassDisplayName(c),
            ClassId: c.ClassId,
            Hp: c.Hp,
            MaxHp: c.MaxHp,
            Tp: c.Tp,
            MaxTp: c.MaxTp,
            Art: i < _partyArt.Length ? _partyArt[i] : null,
            PlaceholderColor: _slotColors[i],
            TrailRatio: trailRatio,
            Alive: alive,
            ActiveTurn: current,
            Targeted: targeted,
            Hit: hit,
            ShowKoBadge: !alive);
        Rectangle portrait = PartyCardPainter.DrawCard(batch, font, _whiteTexture, card, data, _cardArt, i);

        if (alive)
        {
            DrawCombatantBadges(batch, font, c, portrait);
        }
    }

    private static string ClassDisplayName(Combatant c)
    {
        if (!string.IsNullOrEmpty(c.ClassId))
        {
            try
            {
                return ClassTree.ById(c.ClassId!).Name;
            }
            catch (KeyNotFoundException)
            {
                return c.ClassId!; // guard — unknown class id renders the raw id
            }
        }

        if (c.IsBoss)
        {
            return Loc.Get("Battle_ClassBoss");
        }

        return c.Level > 0 ? Loc.Format("Battle_LevelFormat", c.Level) : Loc.Get("Battle_ClassFoe");
    }

    // ---- Outcome banner (end-delay overlay) ----

    private void DrawOutcomeBanner(SpriteBatch batch, SpriteFont font)
    {
        if (_session.Outcome is not { } outcome)
        {
            return;
        }

        string text = OutcomeText(outcome);
        Color color = outcome == BattleOutcome.Victory
            ? GothicUi.GoldBright
            : outcome == BattleOutcome.Defeat ? GothicUi.HitRing : GothicUi.Ivory;
        Rectangle banner = new((VirtualScreen.Width - 280) / 2, 186, 280, 64);
        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, banner, 18);
        const float scale = 1.25f;
        float tw = font.MeasureString(text).X * scale;
        float th = font.LineSpacing * scale;
        Vector2 pos = new(banner.X + ((banner.Width - tw) / 2f), banner.Y + ((banner.Height - th) / 2f));
        batch.DrawString(font, text, pos + new Vector2(1, 2), Color.Black * 0.75f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        batch.DrawString(font, text, pos, color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    // ---- Floating combat numbers + bottom hint ----

    private void DrawFloaters(SpriteBatch batch, SpriteFont font)
    {
        if (_floaters.Count == 0)
        {
            return;
        }

        long now = Environment.TickCount64;
        const float scale = 1.05f;
        foreach (FloatingNumber floater in _floaters)
        {
            if (now >= floater.ExpiresAtMs)
            {
                continue;
            }

            Rectangle anchor = SlotAnchor(floater.SlotIndex);
            float remaining = (floater.ExpiresAtMs - now) / (float)FloatingNumberLifetimeMs;
            float progress = 1f - remaining;
            float textWidth = font.MeasureString(floater.Text).X * scale;
            float x = anchor.Center.X - (textWidth / 2f) + floater.JitterX;
            float y = anchor.Y + 20f - (progress * FloatingNumberRisePx);
            batch.DrawString(font, floater.Text, new Vector2(x + 1, y + 1), Color.Black * 0.75f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            batch.DrawString(font, floater.Text, new Vector2(x, y), floater.Color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }
    }

    private Rectangle SlotAnchor(int slot)
    {
        if (slot >= 0 && slot < _partyCount && slot < _partyRowRects.Length && _partyRowRects[slot].Width > 0)
        {
            return _partyRowRects[slot];
        }

        int enemyIndex = slot - _partyCount;
        if (enemyIndex >= 0 && enemyIndex < _enemyCardRects.Length && _enemyCardRects[enemyIndex].Width > 0)
        {
            return _enemyCardRects[enemyIndex];
        }

        return new Rectangle(VirtualScreen.Width / 2, VirtualScreen.Height / 2, 1, 1);
    }

    private void DrawHintLine(SpriteBatch batch, SpriteFont font)
    {
        string hint = BuildHintText();
        GothicUi.DrawKeyHint(batch, font, hint, WindowBounds, HintY, HintTextScale);
    }

    private bool IsCurrentActor(Combatant combatant) =>
        _session.CurrentActor is { } actor && string.Equals(actor.Id, combatant.Id, StringComparison.Ordinal);

    private string BuildHintText()
    {
        if (_session.Outcome is not null)
        {
            return string.Empty;
        }

        return _mode switch
        {
            SceneMode.Menu => MenuHint,
            SceneMode.AbilityPicker => PickerHint,
            SceneMode.ItemPicker => PickerHint,
            SceneMode.TargetPicker => TargetHint,
            _ => PacingHint,
        };
    }

    // ---- Presentation-only HP trail + hit pulse state ----

    private void UpdateMeters(long now)
    {
        for (int i = 0; i < _hpTrail.Length && i < _snapshot.Count; i++)
        {
            float hp = Math.Max(0, _snapshot[i].Hp);
            if (_hpTrail[i] <= hp)
            {
                _hpTrail[i] = hp;
                continue;
            }

            long start = _hpTrailStartMs[i];
            if (start == 0 || now < start)
            {
                continue; // holding at the pre-damage fill before draining
            }

            float t = Math.Clamp((now - start) / (float)HpTrailDrainMs, 0f, 1f);
            _hpTrail[i] = _hpTrailFrom[i] + ((hp - _hpTrailFrom[i]) * t);
            if (t >= 1f)
            {
                _hpTrail[i] = hp;
            }
        }
    }

    private void RecordMeterDeltas(int[] previousHp, long now)
    {
        for (int i = 0; i < _hpTrail.Length && i < _snapshot.Count && i < previousHp.Length; i++)
        {
            int hp = Math.Max(0, _snapshot[i].Hp);
            int old = previousHp[i];
            if (hp < old)
            {
                _hpTrailFrom[i] = Math.Max(_hpTrail[i], old);
                _hpTrail[i] = _hpTrailFrom[i];
                _hpTrailStartMs[i] = now + HpTrailHoldMs;
                _hitUntilMs[i] = now + HitFlashMs;
            }
            else if (hp > old || hp > _hpTrail[i])
            {
                _hpTrail[i] = hp;
                _hpTrailFrom[i] = hp;
                _hpTrailStartMs[i] = 0;
            }
        }
    }

    // ---- Small lookups + T4.4 affix presentation helpers ----

    private static string StatusKindLabel(StatusEffectKind kind) => kind switch
    {
        StatusEffectKind.Stun => Loc.Get("Battle_StatusStun"),
        StatusEffectKind.Freeze => Loc.Get("Battle_StatusFreeze"),
        StatusEffectKind.Burn => Loc.Get("Battle_StatusBurn"),
        StatusEffectKind.Poison => Loc.Get("Battle_StatusPoison"),
        StatusEffectKind.Curse => Loc.Get("Battle_StatusCurse"),
        _ => kind.ToString(),
    };

    private static string TargetLabel(AbilityTarget target) => target switch
    {
        AbilityTarget.Enemy => Loc.Get("Battle_TargetEnemy"),
        AbilityTarget.Ally => Loc.Get("Battle_TargetAlly"),
        AbilityTarget.Self => Loc.Get("Battle_TargetSelf"),
        AbilityTarget.AllEnemies => Loc.Get("Battle_TargetAllEnemies"),
        AbilityTarget.AllAllies => Loc.Get("Battle_TargetAllAllies"),
        _ => Loc.Get("Battle_TargetUnknown"),
    };

    private static string OutcomeText(BattleOutcome outcome) => outcome switch
    {
        BattleOutcome.Victory => Loc.Get("Battle_OutcomeVictory"),
        BattleOutcome.Defeat => Loc.Get("Battle_OutcomeDefeat"),
        BattleOutcome.Fled => Loc.Get("Battle_OutcomeFled"),
        _ => outcome.ToString().ToUpperInvariant(),
    };

    private static Color StatusColor(StatusEffectKind kind) => kind switch
    {
        StatusEffectKind.Stun => new Color(230, 200, 60),
        StatusEffectKind.Freeze => new Color(120, 210, 245),
        StatusEffectKind.Burn => new Color(245, 140, 60),
        StatusEffectKind.Poison => new Color(110, 205, 110),
        StatusEffectKind.Curse => new Color(155, 115, 205),
        _ => Color.LightGray,
    };

    /// <summary>The §15.9 sprite tint cue → color (empty/unknown → white = no tint).</summary>
    private static Color TintColor(string cue) => cue switch
    {
        "ember" => new Color(255, 130, 50),
        "frost" => new Color(170, 215, 255),
        "shadow" => new Color(120, 90, 160),
        "green" => new Color(90, 200, 90),
        _ => Color.White,
    };

    /// <summary>The §15.9 particle cue → color (empty/unknown → white).</summary>
    private static Color ParticleColor(string cue) => cue switch
    {
        "flame" => new Color(255, 150, 50),
        "snow" => new Color(235, 245, 255),
        "spark" => new Color(255, 235, 90),
        _ => Color.White,
    };

    /// <summary>The §15.9 aura cue → color (the §15.9 Visual-column vocabulary).</summary>
    private static Color AuraColor(string cue) => cue switch
    {
        "crackle" => new Color(255, 240, 120),
        "glow, halo" => new Color(255, 225, 140),
        "red aura" => new Color(235, 60, 50),
        "pulsing red aura" => new Color(235, 50, 50),
        "metallic sheen" => new Color(185, 195, 215),
        "motion blur" => new Color(150, 200, 235),
        "drips" => new Color(90, 185, 80),
        "dark runes" => new Color(125, 75, 165),
        _ => new Color(200, 200, 200),
    };

    /// <summary>
    /// A few deterministic particle flecks around the sprite rect (M7 T4.4) —
    /// fixed offsets, no RNG (Draw stays deterministic; the session owns every
    /// roll).
    /// </summary>
    private static void DrawParticleFlecks(SpriteBatch batch, Texture2D pixel, Rectangle rect, Color color)
    {
        const int s = 4;
        batch.Draw(pixel, new Rectangle(rect.Right - 6, rect.Y - 4, s, s), color);
        batch.Draw(pixel, new Rectangle(rect.X + 4, rect.Y - 6, s, s), color);
        batch.Draw(pixel, new Rectangle(rect.Right - 4, rect.Bottom - 1, s, s), color);
        batch.Draw(pixel, new Rectangle(rect.X - 1, rect.Bottom - 6, s, s), color);
    }

    /// <summary>Dim a color to ~55% brightness (the rule-9 placeholder silhouette).</summary>
    private static Color DimColor(Color c) =>
        new((int)(c.R * 0.55), (int)(c.G * 0.55), (int)(c.B * 0.55));

    /// <summary>
    /// Prettify a snake_case species id into its display name ("giant_rat"
    /// → "Giant Rat") for the §15.9 flavor line and the target picker rows.
    /// Engine log parsing still keys on the raw combatant name.
    /// </summary>
    private static string PrettifySpecies(string speciesId)
    {
        if (speciesId.Length == 0)
        {
            return speciesId;
        }

        string[] parts = speciesId.Split('_', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i][1..];
        }

        return string.Join(' ', parts);
    }

    /// <summary>
    /// The greedy word-wrap (the DiveScene/QuestJournalScene WrapLine
    /// pattern): whitespace-class split, empty words drop, a single word
    /// wider than <paramref name="maxWidth"/> is hard-split by character so
    /// no rendered line overruns the panel.
    /// </summary>
    private static IReadOnlyList<string> WrapLine(SpriteFont font, string text, float maxWidth)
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
            if (font.MeasureString(candidate).X <= maxWidth)
            {
                current = candidate;
                continue;
            }

            if (current.Length > 0)
            {
                wrapped.Add(current);
                current = string.Empty;
            }

            if (font.MeasureString(word).X <= maxWidth)
            {
                current = word;
                continue;
            }

            string chunk = string.Empty;
            foreach (char c in word)
            {
                string next = chunk + c;
                if (chunk.Length > 0 && font.MeasureString(next).X > maxWidth)
                {
                    wrapped.Add(chunk);
                    chunk = c.ToString();
                }
                else
                {
                    chunk = next;
                }
            }

            current = chunk;
        }

        if (current.Length > 0)
        {
            wrapped.Add(current);
        }

        return wrapped;
    }
}
