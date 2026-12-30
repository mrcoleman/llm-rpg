using LlmRpg.Core.Themes;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Core.Town;
using LlmRpg.Game.Assets;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// M5 T3.1 + M13 + M12 + M14 — the dungeon dive scene (spec §16 dungeon-crawl row /
// A.9, §12.5 / A.6, §12.8 / A.4, §5.2 / A.10, D9, D13): the exploration
// presentation hosted in the TownGame scene stack. LabyrinthScene's Enter on
// a travelable row pushes this scene with the row's dungeon id.
//
// M13 VIEW + INPUT CONTRACT (the owner's highest-priority fix — "smooth 3D
// dungeon crawler + prototype mini map and navigation"): the first-person
// view is a smooth DDA raycast renderer (`Scenes/RaycastView.cs`): textured
// raycast wall columns from the theme's individual wall/door textures,
// CPU floor-cast textured floor/ceiling from individual floor/ceiling
// textures with distance fog, z-buffered billboards (decor sprites, monster art from the
// theme's MonsterArtMap keys where present, generated pixel-art fallbacks
// for chest/stairs/teleport/entrance/exit/quest/monster), dust motes,
// vignette, and a camera that eases toward the runner's logical position /
// facing with a step head-bob + blocked-move bump. The theme tileset is
// optional: absent art degrades to flat-colour raycast walls + flat-colour
// ceiling/floor with the same smooth camera, fog and billboard fallbacks
// (rule 9 placeholder tier stays green). The raycast view fills the WHOLE
// window as a background; all UI floats over it (`Scenes/DiveChart.cs` for
// the gothic chrome + overlays): the "Labyrinth Chart" minimap panel on the
// right — explored cells (the scene-derived 3×3 reveal around
// `DungeonState.Visited`, D-M13-1 — no Core change), tile styling, entity
// dots, directional player arrow, and the M-toggled 512×512 "Full Labyrinth
// Cartography" overlay (Esc/M closes it before Esc can leave the dive) —
// plus the rotating brass compass pill (top-centre, floor label + active
// N/E/S/W letter), the centered two-line HUD bar, a facing-label chip, and
// shadowed hint text.
//
// CONTROLS (edge-triggered — one logical action per key press, deterministic
// runner mutations): W/S + Up/Down forward/backward, A/D + Left/Right
// in-place turns, Q/E strafe left/right (facing preserved — the runner's
// M13 StrafeLeft/StrafeRight), Space/Enter interact (unlock the locked door
// ahead when present; the action key never moves the party forward —
// M12: while standing on the ARMED entrance cell, Space/Enter/gamepad A
// instead LEAVES the dungeon through the exact Esc exit flow, D-M12-1),
// M toggles the expanded map,
// Esc leaves the dive (or closes the expanded map first). Gamepad parity:
// D-pad + left stick move/turn (hysteresis), LB/RB strafe, A interact, Y
// toggles the map, Back closes the map / leaves the dive. A held key never
// repeats (the POC-2 edge contract).
//
// ENTRY / PERSISTENCE (D9/D12 + D3): the ctor runs on the explicit Enter
// action (LabyrinthScene's activation handler — the threading contract's
// explicit-action IO allowance, the TitleScene load precedent) and BEFORE
// the first fed frame: TownState is resynced from the repository (meta /
// party / inventory / world; the world read runs M4 D11's pure
// QuestOps.EvaluateQuests load refresh, mirroring TitleScene.TryLoadCampaign),
// then DungeonRunner.Load loads the immutable map + runtime state (missing
// state file → Spawn; unknown dungeon id → loud named InvalidOperationException),
// then D3: a FRESH state (EncounterInterval <= 0) is armed via
// runner.RollEncounters(campaignSeed) (deterministic per campaign + dungeon,
// counter 0); a RESUMED state (EncounterInterval > 0) keeps the persisted
// interval AND counter (§12.5 — resume keeps the persisted counter; T4.2's
// TPK flow resets the counter via RollEncounters before its save/merge —
// §12.8's "re-entry after a TPK counts as a new entry: fresh roll", D3
// re-derives the identical interval).
// Every successful move (Moved) is an explicit action: the runner state is
// saved (dungeons/<id>.state.json) AND the fired flags are union-merged into
// world.json (D12 — the WalkCommand / DungeonWalkScene.SaveDungeonState
// idiom: existing flags keep their order, new flags append in State.Flags
// order, ordinal, idempotent), then M4 D11's pure EvaluateQuests refresh is
// applied to the merged record and written (so a quest whose declared flags
// fired promotes to ready_to_turn_in in-session — the return loop works
// without a reload) and TownState.World is resynced to it. Blocked moves and
// in-place turns never save (the blocked locked-door DoorLocked event
// still drains).
//
// EXIT FLOW (Esc — edge-detected, the scene owns ALL escape semantics; D8/D9):
// runner.Save + flag merge + TownTime.AfterDungeonTrip applied to
// TownState.Meta (one phase forward: Morning→Afternoon→Evening→Night; Night
// wraps to the next morning, D8) + host.Autosave() (§5.2 "dungeon exit"
// trigger — writes campaign/party/inventory/world) → host.PopScene() (one
// level: back to the Labyrinth Entrance list; the list's Esc pops to town —
// the Labyrinth resume-resync swallows the pop frame's held Esc so one
// keypress pops exactly one level). No exit-confirmation dialog (the M2
// scenes pop directly — documented choice; M12 adds the entrance-tile leave
// option below — Esc still pops directly anywhere). A corrupt campaign time
// string degrades: the clock advance is skipped (logged) rather than
// inventing a time — the save + autosave + pop still happen. ExitRequested
// stays false (this scene never exits the game).
//
// ENTRANCE PROMPT (M12 — the owner's entrance-tile finding: "walked back
// over the entrance tile nothing happened … no notification about being at
// the entrance with an option to leave"; D-M12-1 pinned in R12.2): standing
// on floor 0's entrance cell ('E' — the generator places exactly one, on
// floor 0 only) shows a floating one-line gothic prompt above the footer
// hint — "You stand at the dungeon entrance — Space/Enter: leave the
// dungeon" — and Space/Enter/gamepad A (the Interact seam) runs the EXACT
// exit flow above (save + merge + trip clock + autosave + pop — the clock
// advances exactly once, same as Esc; the leave check precedes the
// door-unlock path in ExecuteInteract: while the prompt shows,
// Enter leaves). SCENE-DERIVED (R12.4 — NO Core change: the runner keeps
// its pinned "stepping onto 'E' fires nothing" contract — Poc2WalkTests;
// the scene reads FloorIndex/Position/CurrentGrid: pure reads, no mutation,
// no RNG, deterministic):
// * arming — a FRESH entry spawns on the entrance UNARMED (the born-mid-
//   flow gate: the dive starts on the entrance cell, so no prompt on
//   spawn/first frame); the prompt ARMES when the party steps OFF the
//   entrance cell at any point (re-arm on re-entry — the owner's "walked
//   back over" scenario; a Teleport leftover warp back to 'E' re-arms too,
//   the position check runs after EVERY Moved step) OR when a RESUMED
//   entry stands on the entrance (the D3 discriminator — EncounterInterval
//   > 0 before the entry roll — the notification shows immediately on
//   re-entry, the honest state readout).
// * Esc semantics are UNCHANGED while the prompt shows (Esc leaves anywhere
//   — the footer hint names it; the plan's "Esc: stay" example was NOT
//   taken: the M13 handoff pinned "keeping Esc's exit flow identical").
// * phantom safety (R12.3): the ctor raises _resumeResync (the StatusScene
//   M4 born-mid-flow precedent) — the first fed frame resyncs the
//   keyboard/gamepad bookkeeping + TownState BEFORE any edge detection, so
//   the Enter that pushed this scene from LabyrinthScene (or a held gamepad
//   key) can never phantom-interact (step/unlock) or phantom-leave through
//   the prompt; the T4.2 battle-resume raise already covers a held confirm
//   key after a battle; LabyrinthScene's own push-side raise + MenuList's
//   frozen held-Enter bookkeeping keep the leave pop at exactly one level.
// * the 'X' exit tile keeps its existing ExitReached drain — no leave
//   option there (M12 scope = the entrance tile per the
//   owner's feedback; an 'X' is a per-floor marker with no pinned leave
//   semantics — leaving from every floor's 'X' would conflate floor-exit
//   with dungeon-exit).
//
// TILE EVENTS + BATTLE TRIGGERS (T3.1 drain + T4.2 wiring): every move
// drains the runner's events (`DrainEvents`; the runner's queue never
// grows). A `MonsterMarker` on an UNCLEARED M/Q cell
// (the current cell is MonsterSpawn/QuestTrigger and its key is absent from
// ClearedCells — defense in depth on top of the runner's own cleared-cell
// guard) composes a tile battle via DungeonBattleFlow.PrepareTileBattle
// with the D5 seed DungeonEncounters.BattleSeed(campaignSeed, dungeon,
// State.StepsTaken) and pushes BattleScene. A step-counted `RandomEncounter`
// event composes a random battle via PrepareRandomBattle with the SAME D5
// seed recipe (`SourceTileKey` null — no tile consumed; §12.8 "from around
// the corner"). One battle starts per step: when both events fire on the
// same step the tile battle takes precedence (the runner emits the tile
// event first; the random-encounter counter has already reset and that
// encounter is superseded). `_resumeResync` is raised before the push so
// the resume frame resyncs the keyboard/gamepad bookkeeping and TownState
// before walk input resumes (the T3.1 seam). The tile trigger also checks
// the cleared cell, so a cleared tile never re-enters battle; an uncleared
// tile re-arms naturally via the runner's MonsterMarker rule only when the
// player leaves and re-steps it (no per-frame trigger: events are drained
// once and the battle pauses this scene).
//
// COMBAT BACKDROP (owner feedback — combat happens INSIDE the dungeon): the
// battle push hands this scene's raycast navigation view + runner to
// BattleScene — the combat backdrop IS the raycast dungeon corridor the
// encounter triggered in (not a generic hall image). While the battle owns
// the stack top this scene pauses; the battle drives the shared view's
// UpdateCamera/PrepareFrame/DrawView until it pops, then the walk resumes
// on the same instance (the camera pose is continuous).
//
// M14 D14-7 — X (keyboard + gamepad X) pushes the shared EquipScene (the
// chest-loot fast path); keyboard Y pushes the full StatusScene (gamepad Y
// stays the map toggle). Both pushes raise _resumeResync before the push
// (D14-8 — the battle-push precedent), and the footer hint gains
// "X: equip · Y: status".
//
// M14 CHEST LOOT (D14-4, T14.5): a drained ChestOpened step grants
// the chest's feature item to the town inventory (InventoryOps.AddItems,
// qty 1) + host.Autosave() — SCENE-DERIVED (the M12 R12.4 precedent: the
// runner keeps its name-only ChestOpened event; the scene resolves the
// feature's ItemId at the post-move position through the dungeon's
// Features); a corrupt catalog id skips the grant (never throw from the scene).
//
// BATTLE OUTCOMES (T4.2 — BattleScene pops ITSELF first, then invokes the
// callback, so DiveScene is the top scene during OnBattleComplete):
// `CombatFlow.ResolveOutcome(repo, campaignId, dungeon.ThemeId,
// dungeon.Level, result, plan.BattleSeed)` runs FIRST for EVERY outcome —
// victory rewards / defeat 10% gold penalty + dead Hp 0 / fled no rewards
// or penalty, plus the FinalState Hp/Tp pool overlay and the atomic
// party.json + inventory.json writes. Then:
//   * VICTORY — tile battle (SourceTileKey != null): runner.SimulateVictory
//     (clear cell + fire the monster flag + emit FlagSet/SimulatedVictory —
//     the POC 2 mechanics, now real) + drain those events; then
//     PersistDungeonState (D12 flag union-merge + EvaluateQuests + runner
//     save) for BOTH tile and random victories (random: no tile mutation,
//     the merge/save idempotent — the pinned resolve → tile mechanics →
//     merge → save order). ResyncTownStateFromRepo + `_resumeResync` true
//     resumes the walk.
//   * FLED — ResolveOutcome's fled branch persists the FinalState pools
//     (nothing else changes; the per-move dungeon save already happened
//     before the battle); ResyncTownStateFromRepo + `_resumeResync` true
//     resumes the walk. No tile mutation.
//   * DEFEAT (TPK, D7) — ResolveOutcome applies the 10% gold penalty and
//     persists fallen members at Hp 0; RollEncounters(campaignSeed) resets
//     the §12.8 encounter counter (fresh roll on TPK re-entry; D3's
//     interval re-derives identically) BEFORE the save/merge; then
//     PersistDungeonState (state persists — NO dungeon reset/cleared cells
//     stay cleared; flag merge idempotent), ResyncTownStateFromRepo,
//     TownTime.AfterDungeonTrip applied to TownState.Meta (D8 — the TPK
//     counts as a trip), host.Autosave() (§5.2 "dungeon defeat" trigger —
//     D9), host.PopScene() (pops this DiveScene — BattleScene is already
//     gone) then host.PushScene(new CathedralScene(host)) (the wake: fallen
//     stay Hp 0, revive = M2's paid service, the free inn rest fallback;
//     the resync runs BEFORE the push so the Cathedral ctor's cached
//     Meta/Party/Inventory reflect the post-battle repo). No campaign death.
// TownState resync runs after EVERY outcome (party/inventory/world from the
// repo — the in-memory state is stale after the repo writes).
//
// HUD STATUS LINE: floor k/N · dungeon name (theme) · (x,y) · facing N/E/S/W
// · steps · encounter since/interval (§12.8 debug-friendly) · flags · chests.
// When the full line overflows the viewport (the POC-2 width guard, extended
// to a progressive drop order): drop the name/theme segment first, then
// chests, then flags — the required core (floor · position · facing · steps
// · encounter) always remains and a segment is never cut mid-word (at
// 1024×600: 992 px available = 70 chars at the Dialogue font's 14 px/char;
// the required-only worst case is ~64 chars).
//
// THREADING CONTRACT (Game1 / reuse map §4): the ONLY file IO is the ctor's
// load/resync (explicit Enter action — before the first fed frame; the M12
// born-mid-flow gate raises _resumeResync, so the first fed frame re-reads
// the four campaign records once more — the StatusScene M4 precedent,
// redundant but harmless), the per-successful-move state save + world
// merge, the interact door-unlock save (UnlockedDoors changed), the M12
// entrance-prompt leave (the exit flow — an explicit interact action), the
// battle outcome callback
// (ResolveOutcome's party/inventory writes, PersistDungeonState's save +
// merge, the TPK autosave — explicit actions triggered by the battle end),
// and the exit flow's save/merge + host.Autosave(). Update/Draw otherwise
// touch render-thread state only — no locks needed. M13 asset loading stays
// in LoadContent (theme art through the static per-theme cache; generated
// marker/floor/billboard textures once); Update/Draw perform no file IO and
// no per-frame texture creation (the dynamic floor/ceiling texture is
// updated in place via SetData before Begin).
//
// LAYOUT (1024×600, Margin 16 — M13 floating-UI layout, per the owner's
// prototype reference): the raycast 3D navigation view is the FULL-WINDOW
// BACKGROUND; every UI element is a translucent floating overlay over it:
//   * centered two-line top HUD bar (dungeon/theme/floor title + position/
//     facing/steps/encounter/flags/chests detail; scaled to fit ≤ 820 px),
//   * compass pill (top-centre, below the bar),
//   * facing / front-tile chip (top-left),
//   * "Labyrinth Chart" panel (right, 300×≤430: header + Expand (M) chip,
//     explored-cell chart, entity dots, directional arrow, legend/readout),
//   * the M12 entrance prompt (a floating one-line gothic panel centred
//     above the footer hint while standing on the armed entrance cell —
//     the blocked flash stacks above it while it shows; hidden while the
//     expanded map modal owns the screen),
//   * blocked-move flash (centered above the footer) and a shadowed footer
//     hint line (bottom-centre, no bar/block).
// M toggles the expanded 512×512 "Full Labyrinth Cartography" modal overlay
// (dims the full window, centered gothic panel with Close (M) chip); Esc
// closes it before leaving.

/// <summary>
/// M5 T3.1 + M13 + M12 + M14 — the dungeon dive scene (spec A.9 §16 dungeon crawl,
/// A.6 §12.5, A.4 §12.8, A.10 §5.2, D9/D13): the exploration view wired into
/// the town scene stack. <see cref="LabyrinthScene"/>'s Enter pushes this
/// scene with the selected travelable dungeon id. M12 adds the entrance-tile
/// prompt + leave (D-M12-1): standing on the armed floor-0 entrance cell,
/// Space/Enter/gamepad A runs the same exit flow as Esc. M13 renders the
/// first-person view through <see cref="RaycastView"/> (smooth camera,
/// textured raycast walls, floor-cast floor/ceiling, fog, z-buffered
/// billboards, motes) and the prototype-style Labyrinth Chart + compass
/// through <see cref="DiveChart"/>, with the runner as the single source
/// of truth for movement/turns/strafes/interact, per-move dungeon-state
/// saves + D12 flag union-merge into <c>world.json</c>, the Esc exit flow
/// (save + merge + <see cref="TownTime.AfterDungeonTrip"/> +
/// <see cref="TownGame.Autosave"/> → pop), and the T4.2 dive ↔ battle
/// wiring: a <c>MonsterMarker</c> on an uncleared M/Q cell or a step-counted
/// <c>RandomEncounter</c> pushes <see cref="BattleScene"/>; the outcome
/// callback resolves the battle (<see cref="CombatFlow.ResolveOutcome"/>),
/// clears tile victories via <see cref="DungeonRunner.SimulateVictory"/>,
/// resumes the walk on victory/flee, and wakes a TPK at
/// <see cref="CathedralScene"/> (D7 — state persists, no dungeon reset).
/// </summary>
public sealed class DiveScene : ITownScene
{
    // ═══ Tunable placeholder constants (ONE block per file — the card's rule) ═══

    // Layout anchors — Margin = Game1's text margin convention.
    private const int Margin = 16;
    private const int CardsDrop = 14; // navigation cards sit at the bottom (no footer hint row)

    // Blocked-move status flash duration (~500 ms; a newer block overwrites).
    private const long BlockedFlashMs = 500;

    // Left-thumbstick hysteresis (the POC-2 pin-10 shape): a move fires when
    // the dominant axis magnitude ≥ StickFireThreshold; the stick re-arms
    // once the magnitude drops below StickRearmThreshold ("re-arm on neutral").
    private const float StickFireThreshold = 0.4f;
    private const float StickRearmThreshold = 0.25f;

    // Font-degraded fallback — the Dialogue font (DejaVu Sans Mono 18px)
    // measures ~22px per line; used ONLY when the host font failed to load
    // (Draw degrades to a cleared screen anyway).
    private const int EstimatedLineHeight = 22;

    // Copy — the bottom-anchored footer hint (keys named by WORD — the
    // arrows ↑/↓ are NOT inside the Dialogue font's regions; "·" is). M14
    // D14-7 adds "X: equip · Y: status" (X opens the shared EquipScene,
    // keyboard Y opens StatusScene; the footer scales to fit at 1024×600
    // via DrawWalkMode's hintScale).
    private static string HintText => Loc.Get("Dive_HintText");

    // M12 — the entrance prompt copy (D-M12-1): the notification + the
    // leave option on one line (67 chars — the Dialogue font's ~14 px/char
    // fits the 968 px footer budget at 1024×600; DrawEntrancePrompt
    // shrinks to fit as a font-metric guard). Keys named by WORD (the
    // HintText region rule); the gamepad A parity is silent (the footer
    // names no gamepad keys either).
    private static string EntrancePromptText => Loc.Get("Dive_EntrancePrompt");

    // The entrance prompt's text colour — the HUD title's gold family (the
    // notification reads as an affordance, not an error: the blocked flash
    // keeps OrangeRed).
    private static readonly Color EntrancePromptColor = new(236, 210, 154);

    // Chest loot popup copy + colours (owner feedback 2026-12-26): the
    // modal notice's title + the equippable hint (the old D14-6 toast's
    // "X: equip" echo — keyboard/gamepad X opens the shared EquipScene);
    // the item line is dynamic ("Found {name}" — GrantChestLoot's state).
    // Colours: the title in the entrance prompt's gold family, the item
    // line in the HUD detail's GhostWhite, the hint a dimmer gold — all
    // shadowed over the dark panel fill (the DrawEntrancePrompt text
    // treatment).
    private static string ChestLootTitleText => Loc.Get("Dive_ChestLootTitle");
    private static string ChestLootEquipHintText => Loc.Get("Dive_ChestLootEquipHint");
    private static readonly Color ChestLootTitleColor = new(236, 210, 154);
    private static readonly Color ChestLootHintColor = new(188, 168, 128);

    // Battle victory level-up follow-up popup: after the VICTORY banner and
    // the resumed dive, list each active member who gained a level so the
    // player can tell who leveled up (dismissed by any key/button press,
    // same modal-notice behavior as the chest loot popup).
    private static string LevelUpTitleText => Loc.Get("Dive_LevelUpTitle");
    private static readonly Color LevelUpTitleColor = new(236, 210, 154);
    private static readonly Color LevelUpLineColor = Color.GhostWhite;

    // M7 T4.2 — the decor sprite count per theme (the manifest ships
    // decor_01..03; the LoadContent walk stops at the first absent file, up
    // to this cap).
    private const int DecorSpriteCount = 3;

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    // The fixed A.2 legend order (# . + D C U N T M Q E X *) — the tile
    // short names for the facing overlay (the minimap/renderer own their
    // palettes in DiveChart / RaycastView).
    private static readonly (char Glyph, string Name)[] LegendOrder =
    [
        ('#', Loc.Get("Dive_TileWall")),
        ('.', Loc.Get("Dive_TileFloor")),
        ('+', Loc.Get("Dive_TileDoor")),
        ('D', Loc.Get("Dive_TileLocked")),
        ('C', Loc.Get("Dive_TileChest")),
        ('U', Loc.Get("Dive_TileUp")),
        ('N', Loc.Get("Dive_TileDown")),
        ('T', Loc.Get("Dive_TileTeleport")),
        ('M', Loc.Get("Dive_TileMonster")),
        ('Q', Loc.Get("Dive_TileQuest")),
        ('P', Loc.Get("Dive_TilePoi")),
        ('E', Loc.Get("Dive_TileEntrance")),
        ('X', Loc.Get("Dive_TileExit")),
        ('*', Loc.Get("Dive_TileDecor")),
        ('~', Loc.Get("Dive_TileWater")),
        ('%', Loc.Get("Dive_TileSewage")),
        ('^', Loc.Get("Dive_TilePit")),
        ('=', Loc.Get("Dive_TileLava")),
        (':', Loc.Get("Dive_TileMire")),
        ('_', Loc.Get("Dive_TileVoid")),
    ];

    // Derived from LegendOrder (single source of truth): the tile name
    // lookup for the facing overlay.
    private static readonly Dictionary<char, string> TileNameByGlyph =
        LegendOrder.ToDictionary(entry => entry.Glyph, entry => entry.Name);

    // M13 — the smooth raycast view + the Labyrinth Chart / compass overlay.
    private readonly RaycastView _raycast = new();
    private readonly DiveChart _chart = new();

    // (M14 note: X pushes EquipScene and keyboard Y pushes StatusScene —
    // the DiveScene entry points below; gamepad Y stays the map toggle.)

    // M13 — the expanded 512×512 cartography overlay (M / gamepad Y
    // toggles; Esc / Back closes it before the dive-exit Esc path runs).
    private bool _mapExpanded;

    // M12 — the entrance prompt's arm state (D-M12-1): FALSE on a fresh
    // entry (the party spawns on floor 0's entrance cell — the born-mid-
    // flow gate: no prompt on spawn/first frame); it ARMS when the party
    // steps OFF the entrance cell (re-arm on re-entry — the owner's
    // "walked back over" scenario) or when a RESUMED entry stands on the
    // entrance (the ctor — the D3 fresh/resumed discriminator). The prompt
    // shows while armed AND the party stands on the entrance cell
    // (IsOnEntranceCell — a pure runner read; scene-derived, no Core
    // change, R12.4).
    private bool _entrancePromptArmed;

    // Chest loot popup state (owner feedback 2026-12-26): GrantChestLoot
    // arms the notice after a successful grant — the item's display name
    // (null while hidden) + the equippable flag driving the "X: equip"
    // hint. While it shows, Update swallows every input and ANY keyboard
    // key / gamepad button press dismisses it (a notice, not a choice);
    // Draw paints it topmost (after the expanded map — the two are
    // mutually exclusive in practice, topmost-last is the safe order).
    private string? _chestLootItem;
    private bool _chestLootEquippable;

    // Battle victory follow-up popup state: active members who leveled up in
    // the battle just resolved. Non-empty → modal notice shown after the
    // VICTORY banner (swallows input until any key/button dismisses it).
    private readonly List<CharacterLevelUp> _levelUps = [];

    private readonly TownGame _host;

    // The loaded campaign id + seed + the title-loaded arc (guarded in the
    // ctor; the seed feeds RollEncounters and T4.2's D5 BattleSeed recipe,
    // the arc feeds the D12 merge's EvaluateQuests refresh).
    private readonly string _campaignId;
    private readonly long _campaignSeed;
    private readonly StoryArcFile _arc;

    // The runner loaded in the ctor (map + runtime state; non-null past it).
    private readonly DungeonRunner _runner;

    // The blocked-move flash (scene state — FlashIfBlocked sets it; a newer
    // block overwrites).
    private string _blockedFlash = "";
    private long _blockedUntilMs;

    // Left-thumbstick re-arm flag (hysteresis).
    private bool _stickArmed = true;

    // Edge detection for the keyboard / gamepad (a held key fires once).
    private KeyboardState _previousKeyboard = new();
    private GamePadState _previousGamePad;

    // The resume resync (the TownScene/LabyrinthScene _resumeResync
    // precedent; T4.2 raises this when it pushes BattleScene): the pop
    // frame's held key would otherwise read as a fresh edge against the
    // frozen bookkeeping, and the in-memory TownState is stale after the
    // repo writes — the resume frame resyncs both before any edge detection.
    private bool _resumeResync;

    // The single 1×1 white texture every view/minimap quad is tinted from
    // (created in LoadContent — no per-frame creation).
    private Texture2D _whiteTexture = null!;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    // Bottom Guild Party hero cards (same card system as the town hub and
    // combat): per-active-member portraits loaded once in LoadContent (the
    // static per-path cache makes repeat dives free).
    private static readonly Dictionary<string, Texture2D?> _characterArtCache = [];
    private readonly Dictionary<string, Texture2D?> _partyArt = [];

    // M7 T4.2 — the current dive's theme art (loaded in LoadContent through
    // the host's ONE AssetLoader — the T4.1 contract; null/empty entries =
    // the tinted-quad placeholder path stays green, rule 9). The STATIC
    // cache keys on the theme id: themes are process-lifetime constants
    // (≤ 3 in v1), so the cache is bounded and every DiveScene instance (one
    // per dive) shares it — no per-dive GPU-texture leak, no host seam
    // beyond the loader. A cache hit skips the load (and its Missing
    // records — the first dive of a theme logs them, later dives are
    // silent). All access is render-thread (LoadContent) — no lock.
    private static readonly Dictionary<string, ThemeArt> _themeArtCache = [];

    private ThemeArt _themeArt = null!; // set in LoadContent from the cache

    /// <summary>
    /// One theme's loaded art (T4.2 + M13): each tileset's individual surface
    /// textures (empty when absent), the decor sprites (the contiguous decor_01.. prefix — the
    /// manifest ships decor_01..03; empty when absent), and the theme's
    /// monster art keyed by MonsterArtMap art key (M13 billboards — entry
    /// absent when the PNG is missing, rule 9).
    /// </summary>
    private sealed record ThemeArt(
        TilesetTextureSet[] Tilesets, Texture2D[] Decor, Dictionary<string, Texture2D> Monsters, Texture2D? PoiMarker);

    // M7 T4.3 (D3) — the theme audio: the ambience + music loops. The
    // SoundEffects load in LoadContent (file IO — the threading contract);
    // their LOOPING instances start on the FIRST Update (the audio device is
    // ready in the game loop — Play from LoadContent risks a not-yet-created
    // device). The manifest ships WAV loops, and DesktopGL's Song/MediaPlayer
    // pipeline is OGG-only (T4.1 empirical), so a WAV loop plays through
    // SoundEffect.CreateInstance + SoundEffectInstance.IsLooped (the D3
    // fallback — the verdict T4.3 records). ABSENT files → null effects +
    // Missing records → silence (rule 9). StopThemeLoops runs on the exit
    // (ExitDive) + defeat (TPK) seams — the ONLY paths that pop this scene
    // (the epilogue can never fire mid-dive: a story quest reaches
    // "completed" only via the town TurnInQuest, never a dungeon event), so
    // the loops never leak. All access is render-thread — no lock.
    private SoundEffect? _ambienceEffect;
    private SoundEffect? _musicEffect;
    private SoundEffectInstance? _ambienceLoop;
    private SoundEffectInstance? _musicLoop;
    private bool _themeAudioPending; // start the loops on the first Update

    /// <summary>
    /// Always false — the scene NEVER exits the game (Esc pops the scene
    /// stack one level back to the Labyrinth Entrance list; the list's own
    /// Esc pops to town).
    /// </summary>
    public bool ExitRequested => false;

    /// <param name="host">
    /// The town host — the loaded <see cref="TownGame.TownState"/> (all five
    /// fields filled by the title's create/load), <see cref="TownGame.Repository"/>
    /// (the ctor's campaign loads + DungeonRunner.Load, the per-move state
    /// save/world merge, the exit autosave), <see cref="TownGame.Autosave"/>
    /// (the §5.2 "dungeon exit" trigger), <see cref="TownGame.PopScene"/>
    /// (Esc → back to the Labyrinth list) and the internal Batch/Font render
    /// accessors.
    /// </param>
    /// <param name="dungeonId">The travelable dungeon id the row selected (the map file's name stem).</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="dungeonId"/> is null or empty.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's TownState is not fully loaded (a null CampaignId/Arc or a
    /// null Meta/Party/Inventory/World — a host bug, not player input), or
    /// <paramref name="dungeonId"/> has no map file in the campaign (unknown
    /// dungeon id — the loud named throw).
    /// </exception>
    public DiveScene(TownGame host, string dungeonId)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrEmpty(dungeonId);

        _host = host;
        TownState state = host.TownState;

        // The loud named-field guards (TownScene/LabyrinthScene convention —
        // a null is a host bug, not player input).
        _campaignId = state.CampaignId
            ?? throw new InvalidOperationException(
                "TownState.CampaignId is null — the host must load a campaign before LabyrinthScene pushes DiveScene (a host bug, not player input).");
        _arc = state.Arc
            ?? throw new InvalidOperationException(
                "TownState.Arc is null — the host must load all five campaign files (T3.1's ReadArc fill) before LabyrinthScene pushes DiveScene (a host bug, not player input).");
        if (state.Meta is null || state.Party is null || state.Inventory is null || state.World is null)
        {
            throw new InvalidOperationException(
                "TownState is not fully loaded (Meta/Party/Inventory/World null) — the host must load a campaign before LabyrinthScene pushes DiveScene (a host bug, not player input).");
        }

        // TownState resync on entry (explicit Enter action — the threading
        // contract allows it here, before the first fed frame): canonical
        // campaign files from the repository, with M4 D11's load refresh.
        ResyncTownStateFromRepo();
        _campaignSeed = state.Meta!.Seed;

        // DungeonRunner.Load: the immutable map + the runtime state (missing
        // state file → Spawn inside Load). An unknown dungeon id fails the
        // map-file read — wrapped into a loud named throw (the M2 scene-card
        // ctor-validation precedent).
        try
        {
            _runner = DungeonRunner.Load(host.Repository, _campaignId, dungeonId);
        }
        catch (FileNotFoundException ex)
        {
            throw new InvalidOperationException(
                $"Unknown dungeon id \"{dungeonId}\" — no map file for campaign \"{_campaignId}\" (DungeonRunner.Load).",
                ex);
        }

        // D3: a fresh entry (un-armed state — Spawn leaves the interval 0)
        // rolls the §12.8 interval deterministically from the campaign seed;
        // a resumed state keeps its persisted interval + step counter (§12.5).
        // The interval > 0 check BEFORE the roll is also M12's fresh/resumed
        // discriminator (D-M12-1): a resumed entry standing on the entrance
        // cell arms the prompt immediately (the honest state readout on
        // re-entry); a fresh entry spawns on it UNARMED (the born-mid-flow
        // gate — no prompt on spawn/first frame).
        bool resumedEntry = _runner.State.EncounterInterval > 0;
        if (_runner.State.EncounterInterval <= 0)
        {
            _runner.RollEncounters(_campaignSeed);
        }

        _entrancePromptArmed = resumedEntry && IsOnEntranceCell();

        // M13 — the smooth camera starts snapped to the runner's logical
        // spawn/resume pose (no sweep across the map on entry).
        _raycast.SnapCamera(_runner);

        // M12 — the born-mid-flow gate (the StatusScene M4 precedent): the
        // Enter that pushed this scene from LabyrinthScene is still held on
        // the first fed frame (the default bookkeeping reads every key as a
        // fresh edge) — raising the resume flag makes frame 1 resync the
        // keyboard/gamepad bookkeeping + TownState BEFORE any edge
        // detection, so the carried-over key can never phantom-interact
        // (step/unlock) or phantom-leave through the entrance prompt. The
        // T4.2 battle-resume raise covers the same hole on the pop side.
        _resumeResync = true;
    }

    /// <summary>
    /// Creates the single 1×1 white texture every view/minimap quad is
    /// tinted from (the DungeonWalkScene/TitleScene pattern — no per-frame
    /// creation) + loads the dive theme's art through the host's AssetLoader
    /// (M7 T4.2 — the T4.1 LoadContent-only contract; the static per-theme
    /// cache makes repeat dives free). The host provides the shared
    /// SpriteBatch + Dialogue font.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        // M7 T4.2 — the theme art (the loader contract: LoadContent only,
        // via the host's ONE AssetLoader; a missing tileset/decor file is
        // null + a Missing record — the placeholder path stays green).
        string themeId = _runner.Dungeon.ThemeId;
        AssetLoader assets = _host.Assets;
        string cacheKey = $"{assets.Root}|{themeId}";
        if (!_themeArtCache.TryGetValue(cacheKey, out ThemeArt? art))
        {
            var tilesetPathSets = new List<TilesetTextures>();
            var hazardPaths = new List<(TileCode Tile, string Path)>();
            try
            {
                ThemeDef theme = ThemeCatalog.ById(themeId);
                int tilesetCount = DungeonTilesets.TilesetsOf(theme).Count;
                for (int i = 0; i < tilesetCount; i++)
                {
                    tilesetPathSets.Add(DungeonTilesets.TexturesOf(theme, i));
                }
                hazardPaths.AddRange(DungeonTilesets.HazardTexturesOf(theme));
            }
            catch (KeyNotFoundException)
            {
                tilesetPathSets.Add(DungeonTilesets.DefaultTextures(themeId));
            }

            Texture2D?[] LoadTextures(IReadOnlyList<string> paths)
            {
                var loaded = new Texture2D?[paths.Count];
                for (int i = 0; i < paths.Count; i++)
                {
                    loaded[i] = assets.LoadTexture(paths[i]);
                }
                return loaded;
            }

            // Theme-level impassable-floor textures (water/sewage/pit/lava/
            // mire/void); absent files stay null and the renderer falls back
            // to its procedural hazard palette (rule 9).
            var hazardTextures = new Dictionary<TileCode, Texture2D?>();
            foreach ((TileCode tile, string path) in hazardPaths)
            {
                hazardTextures[tile] = assets.LoadTexture(path);
            }

            TilesetTextureSet[] tilesets = tilesetPathSets
                .Select(set => new TilesetTextureSet(
                    LoadTextures(set.Walls),
                    LoadTextures(set.Floors),
                    LoadTextures(set.Ceilings),
                    LoadTextures(set.Doors),
                    hazardTextures))
                .ToArray();

            // The decor sprites load as a contiguous decor_01.. prefix (the
            // manifest ships decor_01..03 per theme — a gap stops the walk;
            // every absent file still records its Missing entry).
            List<Texture2D> decor = [];
            for (int i = 1; i <= DecorSpriteCount; i++)
            {
                Texture2D? sprite = assets.LoadTexture($"themes/{themeId}/decor_{i:00}.png");
                if (sprite is null)
                {
                    break;
                }

                decor.Add(sprite);
            }

            // M13 — the theme's monster billboard art (MonsterArtMap keys →
            // monsters/<key>.png; absent files stay missing → generated
            // fallback, rule 9). Unknown theme ids degrade to no monster art.
            Dictionary<string, Texture2D> monsters = new(StringComparer.Ordinal);
            try
            {
                foreach (string key in MonsterArtMap.ArtKeysForTheme(themeId))
                {
                    Texture2D? texture = assets.LoadTexture($"monsters/{key}.png");
                    if (texture is not null)
                    {
                        monsters[key] = texture;
                    }
                }
            }
            catch (KeyNotFoundException)
            {
                // Unknown theme id — no monster-art mapping; the generated
                // fallback billboard still renders.
            }

            Texture2D? poiMarker = assets.LoadTexture($"themes/{themeId}/poi_marker.png");
            art = new ThemeArt(tilesets, decor.ToArray(), monsters, poiMarker);
            _themeArtCache[cacheKey] = art;
        }

        _themeArt = art;

        // M13 — the raycast view + chart/compass overlay load their
        // generated textures and surface pixel extracts here (LoadContent-only
        // contract; no file IO in Update/Draw).
        _raycast.LoadContent(
            graphicsDevice,
            _whiteTexture,
            _themeArt.Tilesets,
            _themeArt.Decor,
            _themeArt.Monsters,
            themeId,
            _themeArt.PoiMarker);
        _cardArt = HeroCardArt.Load(_host.Assets);
        _chart.LoadContent(graphicsDevice, _whiteTexture, _cardArt);

        // Bottom party hero-card portraits (active roster; absent art stays
        // null → the tinted-initial placeholder, rule 9).
        PartyFile? party = _host.TownState.Party;
        if (party is not null)
        {
            foreach (Character member in party.Active)
            {
                string? path = ResolveCharacterPortraitPath(member);
                if (path is null)
                {
                    _partyArt[member.Id] = null;
                    continue;
                }

                string portraitCacheKey = $"{_host.Assets.Root}|{path}";
                if (!_characterArtCache.TryGetValue(portraitCacheKey, out Texture2D? portrait))
                {
                    portrait = _host.Assets.LoadTexture(path);
                    _characterArtCache[portraitCacheKey] = portrait;
                }

                _partyArt[member.Id] = portrait;
            }
        }

        // M7 T4.3 — the theme audio (the loader contract: LoadContent only,
        // via the host's ONE AssetLoader). Absent ambience/music files →
        // null effects + Missing records → silence (rule 9). A decode
        // failure degrades to silence (best-effort — never crashes the dive).
        try
        {
            _ambienceEffect = assets.LoadSfx($"themes/{themeId}/ambience.wav");
            _musicEffect = assets.LoadSfx($"themes/{themeId}/music.wav");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[dive] theme audio load failed ({themeId}): {ex.Message}");
            _ambienceEffect = null;
            _musicEffect = null;
        }

        _themeAudioPending = _ambienceEffect is not null || _musicEffect is not null;
    }

    /// <summary>
    /// M7 T4.3 — starts the theme ambience + music loops on the FIRST Update
    /// frame (the audio device is ready in the game loop; <see
    /// cref="SoundEffectInstance.IsLooped"/> is set BEFORE <c>Play</c> — the
    /// loop contract). Best-effort: a device/instance failure degrades to
    /// silence (rule 9) — it logs once and stops any half-started loop, never
    /// crashing the dive.
    /// </summary>
    private void StartThemeLoops()
    {
        try
        {
            if (_ambienceEffect is not null)
            {
                _ambienceLoop = _ambienceEffect.CreateInstance();
                _ambienceLoop.IsLooped = true;
                _ambienceLoop.Play();
            }

            if (_musicEffect is not null)
            {
                _musicLoop = _musicEffect.CreateInstance();
                _musicLoop.IsLooped = true;
                _musicLoop.Play();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[dive] theme audio playback failed: {ex.Message}");
            StopThemeLoops();
        }
    }

    /// <summary>
    /// M7 T4.3 — stops + disposes the looping theme instances (the exit +
    /// defeat seams — the only paths that pop this scene). Best-effort per
    /// instance (a never-played / already-stopped one does not throw); the
    /// fields null so a re-dive (a fresh DiveScene loads fresh effects) or a
    /// repeated stop stays clean — NO double-start (each dive starts its loops
    /// exactly once, on its first frame).
    /// </summary>
    private void StopThemeLoops()
    {
        StopAndDispose(_ambienceLoop);
        StopAndDispose(_musicLoop);
        _ambienceLoop = null;
        _musicLoop = null;
    }

    private static void StopAndDispose(SoundEffectInstance? instance)
    {
        if (instance is null)
        {
            return;
        }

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

    /// <summary>
    /// One frame of scene logic — no file IO except the explicit-action
    /// saves (per successful move, the interact door-unlock, the M12
    /// entrance-prompt leave — the exit flow —, the battle outcome callback,
    /// and the Esc exit flow) or a resume resync (including the M12
    /// born-mid-flow frame 1). Facing-relative walk/turn/back/strafe/
    /// interact input (keyboard + gamepad; each edge-detected — M12:
    /// interact on the armed entrance cell runs the exit flow instead of
    /// the unlock path), M toggles the expanded map (Esc closes it
    /// before escaping the dive), the chest loot popup (owner feedback
    /// 2026-12-26) swallows every input while it shows and dismisses on
    /// ANY key/button press, Esc → the exit flow (save + merge +
    /// AfterDungeonTrip + autosave → pop), the camera eases every frame, and
    /// the drained tile events feed the T4.2 battle triggers (an uncleared
    /// M/Q <see cref="TileEventKind.MonsterMarker"/>
    /// or a step-counted <see cref="TileEventKind.RandomEncounter"/> pushes
    /// <see cref="BattleScene"/>).
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (the host hands it to the top scene).</param>
    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            // The resume frame (T4.2's BattleScene pop; also the general
            // pop-frame pattern): resync the bookkeeping + TownState BEFORE
            // any edge detection so a held pop key neither phantom-exits
            // nor acts, and the in-memory state matches the repo.
            _resumeResync = false;
            _previousKeyboard = keyboard;
            _previousGamePad = GamePad.GetState(PlayerIndex.One);
            _stickArmed = true;
            ResyncTownStateFromRepo();
        }

        // M7 T4.3 — start the theme ambience + music loops on the FIRST frame
        // (the audio device is ready in the game loop). One-shot: the pending
        // flag clears here, so a later frame — or a battle resume — never
        // restarts them (no double-start; the loops run until the exit/defeat
        // seam stops them).
        if (_themeAudioPending)
        {
            _themeAudioPending = false;
            StartThemeLoops();
        }

        GamePadState gamePad = GamePad.GetState(PlayerIndex.One);
        GamePadState previousGamePad = _previousGamePad;

        // Esc / gamepad Back — edge-detected (a held key fires once).
        bool escapePressed = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape)
            || (gamePad.Buttons.Back == ButtonState.Pressed
                && previousGamePad.Buttons.Back == ButtonState.Released);

        // M13 — the expanded map toggle (M / gamepad Y), edge-detected.
        bool mapPressed = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.M)
            || (gamePad.Buttons.Y == ButtonState.Pressed
                && previousGamePad.Buttons.Y == ButtonState.Released);

        // M14 D14-7 — X (keyboard + gamepad X) opens the shared EquipScene
        // (the chest-loot fast path); keyboard Y opens the full StatusScene
        // (gamepad Y stays the map toggle).
        bool equipPressed = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.X)
            || (gamePad.Buttons.X == ButtonState.Pressed
                && previousGamePad.Buttons.X == ButtonState.Released);
        bool statusPressed = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Y);

        // Chest loot popup (owner feedback 2026-12-26) — the modal notice
        // branch (the _mapExpanded precedent below): while it shows, EVERY
        // input is swallowed (no walk/turn/interact, no dive-exit Esc, no
        // map/equip/status entries) and ANY keyboard key or gamepad button
        // press dismisses it (a notice, not a choice — no specific key).
        // Phantom-safe by construction: no scene push/pop happens, so
        // refreshing the previous-state snapshots on the dismiss frame is
        // enough — the dismissing press reads as held next frame (no fresh
        // edge; the _resumeResync / map-modal precedent). The camera keeps
        // easing behind the notice.
        if (_chestLootItem is not null)
        {
            if (AnyInputJustPressed(keyboard, _previousKeyboard, gamePad, previousGamePad))
            {
                _chestLootItem = null;
                _chestLootEquippable = false;
            }

            _raycast.UpdateCamera(_runner);
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            return;
        }

        // Battle victory level-up follow-up (owner feedback): follows the
        // VICTORY banner once the battle pops back here. Modal like the
        // chest-loot notice — swallows walk/exit input until any key/button
        // press dismisses it.
        if (_levelUps.Count > 0)
        {
            if (AnyInputJustPressed(keyboard, _previousKeyboard, gamePad, previousGamePad))
            {
                _levelUps.Clear();
            }

            _raycast.UpdateCamera(_runner);
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            return;
        }

        if (_mapExpanded)
        {
            // While the cartography overlay is open, Esc/M/Y/Back close it
            // and every walk input is swallowed (no movement underneath the
            // modal; Esc closes the map BEFORE the dive-exit path can run).
            if (escapePressed || mapPressed)
            {
                _mapExpanded = false;
            }

            _raycast.UpdateCamera(_runner);
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            return;
        }

        if (escapePressed)
        {
            ExitDive();
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            return;
        }

        if (mapPressed)
        {
            _mapExpanded = true;
            _raycast.UpdateCamera(_runner);
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            return;
        }

        // M14 D14-7/D14-8 — equip / status overlay entries (X / keyboard Y):
        // raise _resumeResync BEFORE the push (the pop-frame safety) so the
        // resumed dive frame resyncs its bookkeeping + live TownState before
        // any edge detection (the battle-push precedent).
        if (equipPressed || statusPressed)
        {
            _previousKeyboard = keyboard;
            _previousGamePad = gamePad;
            if (equipPressed)
            {
                _resumeResync = true;
                _host.PushScene(new EquipScene(_host));
            }
            else
            {
                _resumeResync = true;
                _host.PushScene(new StatusScene(_host));
            }

            return;
        }

        WalkAction? action = KeyboardAction(keyboard);
        if (action is null)
        {
            action = GamePadAction(gamePad, previousGamePad);
        }

        if (action is WalkAction move)
        {
            switch (move)
            {
                case WalkAction.TurnLeft:
                    // In-place rotation: no move, no tile events, no save.
                    _runner.TurnLeft();
                    break;

                case WalkAction.TurnRight:
                    _runner.TurnRight();
                    break;

                case WalkAction.Forward:
                    ExecuteStep(() => _runner.Move(_runner.Facing));
                    break;

                case WalkAction.Backward:
                    ExecuteStep(() => _runner.MoveBackward());
                    break;

                case WalkAction.StrafeLeft:
                    // M13 — facing-relative sideways step (Facing preserved).
                    ExecuteStep(() => _runner.StrafeLeft());
                    break;

                case WalkAction.StrafeRight:
                    ExecuteStep(() => _runner.StrafeRight());
                    break;

                case WalkAction.Interact:
                    // M13 — unlock the locked door ahead when there is one;
                    // the action key never doubles as a forward step.
                    ExecuteInteract();
                    break;
            }
        }

        // A pushed BattleScene owns the frame from now on; DiveScene pauses
        // underneath until the outcome callback completes (the T4.2 contract).
        // Updating the camera/bookkeeping here is shared with the no-battle
        // path (the resumed scene resets its own bookkeeping via _resumeResync).
        _raycast.UpdateCamera(_runner);
        _previousKeyboard = keyboard;
        _previousGamePad = gamePad;
    }

    /// <summary>
    /// One step action (forward / backward / strafe): mutates the runner via
    /// <paramref name="step"/>, drains the tile-event queue for the T4.2
    /// battle triggers, grants any chest loot (M14 D14-4), saves + merges on
    /// success, flashes + bumps on a block, and starts the T4.2 battle when
    /// a monster marker or random encounter fired.
    /// </summary>
    private void ExecuteStep(Func<StepResult> step)
    {
        StepResult result = step();

        // Drain after EVERY step (the runner's queue never grows): the
        // T4.2 battle triggers inspect the drained events.
        IReadOnlyList<TileEvent> drained = DrainTileEvents();

        // M14 D14-4 — the chest loot grant runs BEFORE the battle push: a
        // chest step can also trip the §12.8 encounter counter (the drain
        // can carry ChestOpened + RandomEncounter), and the inventory write
        // + autosave must not wait on the battle scene.
        GrantChestLoot(drained);

        if (result == StepResult.Moved)
        {
            // D9: save the dungeon state + merge fired flags on every
            // successful move (explicit action, never per frame).
            _raycast.OnStep();
            PersistDungeonState();

            // M12 — the entrance prompt re-arm (D-M12-1): stepping OFF the
            // entrance cell arms it, so re-entering the cell (walking back
            // over it — the owner's scenario — or a Teleport leftover warp
            // to 'E') shows the prompt again. The check runs after EVERY
            // successful move (the stairs/teleport transitions inside the
            // step move the position too).
            if (!IsOnEntranceCell())
            {
                _entrancePromptArmed = true;
            }

            // Point of interest: show its scripted dialogue first; the
            // close callback resolves the flag or starts the encounter.
            if (TryOpenPointOfInterest(drained))
            {
                return;
            }

            // T4.2: an uncleared M/Q MonsterMarker or a step-counted
            // RandomEncounter pushes BattleScene (one battle per step — the
            // tile takes precedence when both fire).
            TryStartBattle(drained);
            return;
        }

        FlashIfBlocked(result);
        _raycast.OnBlocked();
    }

    /// <summary>
    /// M13 Interact (Space/Enter, gamepad A): M12 FIRST — while the party
    /// stands on the ARMED entrance cell (the entrance prompt showing),
    /// interact runs the EXACT Esc exit flow (<see cref="ExitDive"/>: save
    /// + merge + trip clock + autosave + pop — the clock advances exactly
    /// once, same as Esc; D-M12-1's leave option — the owner's ask: "a
    /// notification about being at the entrance with an option to leave").
    /// Otherwise M13's rule: first try the runner's simulated key hand-off
    /// on the locked door ahead (<see cref="DungeonRunner.TryUnlockDoor"/>)
    /// — on success the DoorUnlocked event drains and the dungeon state is
    /// persisted (the unlocked-door list changed; no step counted, no save
    /// otherwise). When there is no interaction ahead, interact is a no-op:
    /// the action key never moves the party forward (owner feedback —
    /// forward movement belongs to W/Up/Down/S and the strafe keys).
    /// </summary>
    private void ExecuteInteract()
    {
        // M12 — the entrance-tile leave: the prompt names Space/Enter, so
        // the check precedes the unlock path (while the prompt shows, Enter
        // leaves — the prompt is explicit; a locked door ahead is unlocked
        // by stepping off the entrance cell first).
        if (_entrancePromptArmed && IsOnEntranceCell())
        {
            ExitDive();
            return;
        }

        if (_runner.TryUnlockDoor(_runner.Facing))
        {
            DrainTileEvents();
            PersistDungeonState();
        }
    }

    /// <summary>
    /// One frame of scene rendering — the M13 layout treats the raycast
    /// navigation view as a FULL-WINDOW background, with floating translucent
    /// gothic UI panels over it: centered two-line top HUD bar, compass pill,
    /// Labyrinth Chart panel on the right, facing-label chip, blocked-move
    /// flash, the M12 entrance prompt panel (above the footer hint while
    /// standing on the armed entrance cell), footer hint text,
    /// and (when open) the expanded 512×512 map overlay; topmost-last,
    /// the chest loot popup (owner feedback 2026-12-26). ONE Begin/End per
    /// frame. The floor/ceiling texture is updated BEFORE Begin
    /// (PrepareFrame). A null host font degrades to a cleared screen (no
    /// text). No file IO.
    /// </summary>
    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(BackgroundColor);

        SpriteFont? font = _host.Font;
        if (font is null)
        {
            return; // font unavailable — cleared screen only
        }

        Viewport viewport = VirtualScreen.GetViewport();
        float lineHeight = font.LineSpacing + 2; // Game1's text line spacing

        // M13 floating-UI layout (1024×600): the 3D raycast covers the whole
        // window; every UI element floats over it. Compute the centered top
        // bar + right chart panel rectangles; the floor/ceiling texture is
        // uploaded before Begin.
        (Rectangle topBar, string title, string detail, float hudScale) = LayoutTopBar(font, viewport);
        Rectangle view = viewport.Bounds;
        const int sidebarWidth = DiveChart.MiniPanelWidth;
        int sidebarY = topBar.Bottom + 10;
        int sidebarHeight = DiveChart.MiniPanelHeight;
        Rectangle sidebar = new(viewport.Width - Margin - sidebarWidth, sidebarY, sidebarWidth, sidebarHeight);
        int lowerUiBottom = PartyCardPainter.HeroCardsY + CardsDrop - 16;
        int flashY = lowerUiBottom - (int)lineHeight - 4;

        // M12 — the entrance prompt geometry (D-M12-1): a floating one-line
        // gothic panel centred above the footer hint while the party stands
        // on the armed entrance cell (hidden while the expanded map modal
        // owns the screen); when it shows, the blocked flash stacks above
        // it (no overlap). The text shrinks to fit as a font-metric guard
        // (the 67-char copy fits 1024×600 at full scale).
        Rectangle entrancePrompt = Rectangle.Empty;
        if (!_mapExpanded && _entrancePromptArmed && IsOnEntranceCell())
        {
            float promptTextWidth = font.MeasureString(EntrancePromptText).X;
            float promptScale = Math.Min(
                1f, (viewport.Width - 2 * Margin - 24f) / Math.Max(1f, promptTextWidth));
            int promptHeight = (int)MathF.Ceiling(font.LineSpacing * promptScale) + 10;
            int promptWidth = (int)MathF.Ceiling(promptTextWidth * promptScale) + 24;
            entrancePrompt = new Rectangle(
                (viewport.Width - promptWidth) / 2,
                lowerUiBottom - promptHeight,
                promptWidth,
                promptHeight);
            flashY = entrancePrompt.Y - (int)lineHeight - 4;
        }

        // Chest loot popup geometry (owner feedback 2026-12-26): a short
        // centered panel in the vertical gap between the top HUD bar's
        // bottom edge and the party cards (PartyCardPainter.HeroCardsY —
        // 406 of 600), centred IN that gap so it clears both; width = the
        // widest line (title / "Found …" / hint) + 24 px padding, height =
        // the line count × the scaled line + 16 px padding. The shrink
        // guard mirrors the entrance prompt's (no line overruns; in
        // practice the 968 px budget at 1024×600 keeps the scale at 1).
        Rectangle chestLootPopup = Rectangle.Empty;
        if (_chestLootItem is not null)
        {
            int popupLines = _chestLootEquippable ? 3 : 2;
            float popupTextWidth = Math.Max(
                font.MeasureString(ChestLootTitleText).X,
                font.MeasureString(Loc.Format("Dive_ChestLootFound", _chestLootItem)).X);
            if (_chestLootEquippable)
            {
                popupTextWidth = Math.Max(
                    popupTextWidth, font.MeasureString(ChestLootEquipHintText).X);
            }

            float popupScale = Math.Min(
                1f, (viewport.Width - 2 * Margin - 24f) / Math.Max(1f, popupTextWidth));
            int popupHeight = (int)MathF.Ceiling(font.LineSpacing * popupScale * popupLines) + 16;
            int popupWidth = (int)MathF.Ceiling(popupTextWidth * popupScale) + 24;
            chestLootPopup = new Rectangle(
                (viewport.Width - popupWidth) / 2,
                (topBar.Bottom + PartyCardPainter.HeroCardsY - popupHeight) / 2,
                popupWidth,
                popupHeight);
        }

        // Battle victory level-up follow-up geometry: same centered panel
        // rhythm as the chest loot notice, one title line + one line per
        // leveled member.
        Rectangle levelUpPopup = Rectangle.Empty;
        if (_levelUps.Count > 0)
        {
            int popupLines = 1 + _levelUps.Count;
            float popupTextWidth = font.MeasureString(LevelUpTitleText).X;
            foreach (CharacterLevelUp levelUp in _levelUps)
            {
                popupTextWidth = Math.Max(
                    popupTextWidth, font.MeasureString(FormatLevelUpLine(levelUp)).X);
            }

            float popupScale = Math.Min(
                1f, (viewport.Width - 2 * Margin - 24f) / Math.Max(1f, popupTextWidth));
            int popupHeight = (int)MathF.Ceiling(font.LineSpacing * popupScale * popupLines) + 16;
            int popupWidth = (int)MathF.Ceiling(popupTextWidth * popupScale) + 24;
            levelUpPopup = new Rectangle(
                (viewport.Width - popupWidth) / 2,
                (topBar.Bottom + PartyCardPainter.HeroCardsY - popupHeight) / 2,
                popupWidth,
                popupHeight);
        }

        _raycast.PrepareFrame(_runner, view);

        SpriteBatch batch = _host.Batch;
        VirtualScreen.Begin(batch, graphicsDevice);
        DrawWalkMode(
            batch, font, viewport, lineHeight, topBar, title, detail, hudScale,
            view, sidebar, flashY, entrancePrompt);
        if (_mapExpanded)
        {
            _chart.DrawExpandedMap(
                batch, font, _runner, viewport.Bounds, lineHeight, _raycast.CameraAngle);
        }

        // The chest loot popup draws topmost-last (owner feedback
        // 2026-12-26): popup + map are mutually exclusive in practice (the
        // Update modal branches swallow input) but topmost-last is the safe
        // order.
        if (chestLootPopup.Width > 0)
        {
            DrawChestLootPopup(batch, font, chestLootPopup);
        }

        if (levelUpPopup.Width > 0)
        {
            DrawLevelUpPopup(batch, font, levelUpPopup);
        }

        batch.End();
    }

    /// <summary>
    /// Computes the floating top HUD bar: a centered two-line gothic panel
    /// (dungeon name/theme/floor title + the compact position/facing/steps/
    /// encounter/flags/chests detail line) scaled to stay within 820 px so it
    /// floats over the full-window raycast rather than spanning as a top
    /// block. All M7 HUD fields remain present; the shrink replaces the old
    /// progressive-drop line so nothing is clipped mid-word.
    /// </summary>
    private (Rectangle Rect, string Title, string Detail, float Scale) LayoutTopBar(
        SpriteFont font, Viewport viewport)
    {
        DungeonRunner runner = _runner;
        string title = Loc.Format("Dive_TopBarTitle", runner.Dungeon.Name, runner.FloorIndex + 1);
        float titleWidth = font.MeasureString(title).X;
        float maxTextWidth = Math.Min(820f, viewport.Width - 2 * Margin - 32f);
        float scale = Math.Min(0.86f, maxTextWidth / Math.Max(1f, titleWidth));
        int width = Math.Min(
            viewport.Width - 2 * Margin,
            (int)MathF.Ceiling(titleWidth * scale) + 28);
        float step = font.LineSpacing * scale + 1f;
        int height = (int)MathF.Ceiling(step) + 12;
        Rectangle rect = new((viewport.Width - width) / 2, 8, width, height);
        return (rect, title, string.Empty, scale);
    }

    // ---- Persistence / clock (D8/D9/D12) ----

    /// <summary>
    /// Resyncs <see cref="TownGame.TownState"/> from the repository (meta /
    /// party / inventory / world) — called on entry (the ctor, before the
    /// first fed frame), on resume (the T3.1 seam: a BattleScene push raises
    /// <see cref="_resumeResync"/>), and by the T4.2 battle outcome callback
    /// after EVERY outcome (the repo writes leave the in-memory state
    /// stale). The world read runs M4 D11's pure
    /// <see cref="QuestOps.EvaluateQuests"/> load refresh (mirroring
    /// TitleScene.TryLoadCampaign): a quest whose declared flags all fired
    /// promotes to <c>ready_to_turn_in</c> in memory. Arc is title/dialog
    /// state (never written by Autosave) and stays as loaded.
    /// </summary>
    private void ResyncTownStateFromRepo()
    {
        SaveRepository repo = _host.Repository;
        TownState state = _host.TownState;
        state.Meta = repo.ReadCampaignMeta(_campaignId);
        state.Party = repo.ReadParty(_campaignId);
        state.Inventory = repo.ReadInventory(_campaignId);
        state.World = repo.ReadWorld(_campaignId);
    }

    /// <summary>
    /// Persists the dungeon walk state AND union-merges the fired flags into
    /// <c>world.json</c> (D9/D12 — the WalkCommand / DungeonWalkScene.
    /// SaveDungeonState idiom): existing world flags keep their order, new
    /// flags append in <see cref="DungeonState.Flags"/> order (ordinal) —
    /// idempotent. The merged record also runs M4 D11's pure
    /// <see cref="QuestOps.EvaluateQuests"/> refresh before the write, so a
    /// quest whose declared flags fired promotes in the persisted world
    /// (the §11.3 return loop works without a reload); TownState.World is
    /// resynced to the written record. Explicit action only (never per frame).
    /// </summary>
    private void PersistDungeonState()
    {
        SaveRepository repo = _host.Repository;
        _runner.Save(repo, _campaignId); // the state file ONLY — the merge below is D12's job.

        WorldState world = repo.ReadWorld(_campaignId);
        var mergedFlags = new List<string>(world.Flags);
        foreach (string flag in _runner.State.Flags)
        {
            if (!mergedFlags.Contains(flag, StringComparer.Ordinal))
            {
                mergedFlags.Add(flag);
            }
        }

        WorldState merged = world with { Flags = mergedFlags };
        InventoryFile inv = repo.ReadInventory(_campaignId);
        CampaignScript? script = _host.TownState.Script;
        if (script is not null)
        {
            ScriptOutcome outcome = ScriptOps.Advance(script, _arc, merged, inv);
            merged = outcome.World;
            inv = outcome.Inventory;
            repo.WriteInventory(_campaignId, inv);
            _host.TownState.Inventory = inv;
        }

        repo.WriteWorld(_campaignId, merged);
        _host.TownState.World = merged;
    }

    private bool TryOpenPointOfInterest(IReadOnlyList<TileEvent> drained)
    {
        foreach (TileEvent tileEvent in drained)
        {
            if (tileEvent.Kind != TileEventKind.PointOfInterest)
            {
                continue;
            }

            string flag = tileEvent.Detail;
            CampaignScript? script = _host.TownState.Script;
            PoiDef? poi = script is null ? null : ScriptOps.PoiByFlag(script, flag);
            if (poi is null)
            {
                _runner.SimulateVictory();
                _runner.DrainEvents();
                PersistDungeonState();
                return false;
            }

            _resumeResync = true;
            _host.PushScene(new DialogScene(
                _host, poi.Title, poi.Paragraphs, () => OnPoiDialogueClosed(poi), events: poi.Events));
            return true;
        }

        return false;
    }

    private void OnPoiDialogueClosed(PoiDef poi)
    {
        if (!string.IsNullOrEmpty(poi.Encounter))
        {
            long battleSeed = DungeonEncounters.BattleSeed(
                _campaignSeed, _runner.Dungeon, _runner.State.StepsTaken);
            DungeonBattlePlan plan = DungeonBattleFlow.PrepareTileBattle(
                _host.Repository, _campaignId, _runner, battleSeed, applyAffixes: true);
            PushBattle(plan);
            return;
        }

        _runner.SimulateVictory();
        _runner.DrainEvents();
        PersistDungeonState();
        ResyncTownStateFromRepo();
        _resumeResync = true;
    }

    /// <summary>
    /// The exit flow (D8/D9 — Esc anywhere, AND the M12 entrance prompt's
    /// Space/Enter leave option on the armed entrance cell; D-M12-1): save
    /// the runner + merge fired flags, apply <see cref="TownTime.AfterDungeonTrip"/>
    /// to <see cref="TownState.Meta"/> (one phase forward; Night wraps to
    /// next morning — the trip clock advances exactly once per leave, both
    /// keys), fire <see cref="TownGame.Autosave"/> (§5.2 "dungeon exit"
    /// trigger), then pop one level (back to the Labyrinth Entrance list).
    /// No exit-confirmation dialog (the M2 scenes pop directly; the
    /// entrance prompt is the M12 leave option, not a confirmation gate). A
    /// corrupt campaign time degrades: the advance is skipped + logged (no
    /// invented clock value) — the save, autosave and pop still happen.
    /// </summary>
    private void ExitDive()
    {
        PersistDungeonState();
        AdvanceDungeonTripClock(); // D8 — exit counts as a trip.

        _host.Autosave(); // §5.2 "dungeon exit" trigger (D9) — writes the four autosave files.
        StopThemeLoops(); // M7 T4.3 — the ambience/music loops stop as the dive ends (the exit seam).
        _host.PopScene(); // one level: back to the Labyrinth Entrance list.
    }

    /// <summary>
    /// Applies <see cref="TownTime.AfterDungeonTrip"/> to
    /// <see cref="TownState.Meta"/> (one phase forward; Night wraps to the
    /// next morning, D8) — shared by the Esc exit flow and the T4.2 TPK flow
    /// (a TPK counts as a dungeon trip). A corrupt campaign time degrades:
    /// the advance is skipped + logged (no invented clock value) — the
    /// caller's save/autosave/pop still happen.
    /// </summary>
    private void AdvanceDungeonTripClock()
    {
        TownState state = _host.TownState;
        if (state.Meta is { } meta)
        {
            try
            {
                TimeOfDay current = TownTime.FromJson(meta.Time);
                (int day, TimeOfDay time) = TownTime.AfterDungeonTrip(meta.Day, current);
                state.Meta = meta with { Day = day, Time = TownTime.ToJson(time) };
            }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine(
                    $"[dive] unreadable campaign time \"{meta.Time}\" — clock not advanced: {ex.Message}");
            }
        }
    }

    // ---- Battle triggers + outcome handling (T4.2) ----

    /// <summary>
    /// Inspects the events drained from the step just taken and pushes a
    /// <see cref="BattleScene"/> when a battle triggered: a
    /// <see cref="TileEventKind.MonsterMarker"/> while the current cell is an
    /// UNCLEARED M/Q tile (<see cref="IsCurrentCellUnclearedMonsterTile"/>)
    /// composes a tile battle via
    /// <see cref="DungeonBattleFlow.PrepareTileBattle"/>; otherwise a
    /// <see cref="TileEventKind.RandomEncounter"/> composes a random battle
    /// via <see cref="DungeonBattleFlow.PrepareRandomBattle"/>. Both use the
    /// D5 battle-seed recipe
    /// <see cref="DungeonEncounters.BattleSeed"/>(<c>campaignSeed</c>,
    /// dungeon, <see cref="DungeonState.StepsTaken"/>) — the same value
    /// seeds the random draw stream and the plan's battle seed. One battle
    /// per step: the tile takes precedence when both events fired on the
    /// same step (the runner emits the tile event first; the random
    /// counter has already reset and that encounter is superseded).
    /// </summary>
    /// <param name="drained">The events drained from this step.</param>
    /// <returns>True when a battle scene was pushed (the caller stops processing this frame).</returns>
    private bool TryStartBattle(IReadOnlyList<TileEvent> drained)
    {
        bool hasMonsterMarker = false;
        bool hasRandomEncounter = false;
        foreach (TileEvent tileEvent in drained)
        {
            if (tileEvent.Kind == TileEventKind.MonsterMarker)
            {
                hasMonsterMarker = true;
            }
            else if (tileEvent.Kind == TileEventKind.RandomEncounter)
            {
                hasRandomEncounter = true;
            }
        }

        if (hasMonsterMarker && IsCurrentCellUnclearedMonsterTile())
        {
            long battleSeed = DungeonEncounters.BattleSeed(
                _campaignSeed, _runner.Dungeon, _runner.State.StepsTaken);
            DungeonBattlePlan plan = DungeonBattleFlow.PrepareTileBattle(
                _host.Repository, _campaignId, _runner, battleSeed, applyAffixes: true);
            PushBattle(plan);
            return true;
        }

        if (hasRandomEncounter)
        {
            long drawSeed = DungeonEncounters.BattleSeed(
                _campaignSeed, _runner.Dungeon, _runner.State.StepsTaken);
            DungeonBattlePlan plan = DungeonBattleFlow.PrepareRandomBattle(
                _host.Repository, _campaignId, _runner, drawSeed, applyAffixes: true);
            PushBattle(plan);
            return true;
        }

        return false;
    }

    /// <summary>
    /// True when the runner's current cell is an 'M'/'Q' tile
    /// (MonsterSpawn/QuestTrigger) whose key is not in
    /// <see cref="DungeonState.ClearedCells"/> — the tile-battle trigger
    /// guard (defense in depth on top of the runner's own cleared-cell
    /// MonsterMarker suppression: a cleared tile never re-enters battle).
    /// </summary>
    private bool IsCurrentCellUnclearedMonsterTile()
    {
        (int X, int Y) position = _runner.Position;
        Grid grid = _runner.CurrentGrid;
        if (!grid.InBounds(position.X, position.Y))
        {
            return false;
        }

        TileCode tile = grid.Get(position.X, position.Y);
        if (tile is not (TileCode.MonsterSpawn or TileCode.QuestTrigger))
        {
            return false;
        }

        string key = DungeonCells.CellKey(_runner.FloorIndex, position.X, position.Y);
        return !_runner.State.ClearedCells.Contains(key);
    }

    /// <summary>
    /// True when the party stands on floor 0's entrance cell ('E' — the
    /// generator places exactly one, on floor 0 only; the Spawn /
    /// teleport-leftover convention) — the M12 entrance prompt's position
    /// check (D-M12-1 / R12.4: scene-derived, a pure runner read — no Core
    /// change, no state mutation, no RNG). The InBounds guard mirrors
    /// <see cref="IsCurrentCellUnclearedMonsterTile"/> (defense in depth —
    /// the runner's position is always in bounds).
    /// </summary>
    private bool IsOnEntranceCell()
    {
        if (_runner.FloorIndex != 0)
        {
            return false;
        }

        (int X, int Y) position = _runner.Position;
        Grid grid = _runner.CurrentGrid;
        return grid.InBounds(position.X, position.Y)
            && grid.Get(position.X, position.Y) == TileCode.Entrance;
    }

    /// <summary>
    /// Pushes <see cref="BattleScene"/> over this DiveScene with the outcome
    /// callback bound to <paramref name="plan"/> and raises
    /// <see cref="_resumeResync"/> BEFORE the push (the T3.1 seam: the
    /// resume frame resyncs the keyboard/gamepad bookkeeping + TownState
    /// before walk input resumes; BattleScene pops itself first at
    /// completion, so DiveScene is the top scene when the callback runs).
    /// M10 T10.2: reads the persisted inventory and hands its item stacks
    /// to BattleScene (the live consumable stock for the Item action;
    /// consumption persists through BattleResult.ConsumedItems →
    /// CombatFlow.ResolveOutcome). Owner feedback (combat backdrop): the
    /// push also hands this scene's raycast navigation view + runner —
    /// the battle renders that view full-bleed as its backdrop, so the
    /// fight stands in the dungeon corridor the encounter triggered in
    /// (combat never happens "outside" the dungeon). The shared instance
    /// stays paused beneath the stack top while the battle owns the frame;
    /// its camera pose + loaded theme art are already current.
    /// </summary>
    private void PushBattle(DungeonBattlePlan plan)
    {
        InventoryFile inventory = _host.Repository.ReadInventory(_campaignId);
        _resumeResync = true;
        _host.PushScene(new BattleScene(
            _host,
            plan,
            _runner.Dungeon.ThemeId, // M7 T4.4 — scopes the monster-art resolution
            _raycast,                // owner feedback — the combat backdrop IS
            _runner,                 // this scene's dungeon raycast view
            (outcome, result) => OnBattleComplete(plan, outcome, result),
            inventory.Items)); // M10 T10.2 — consumable stock
    }

    /// <summary>
    /// The <see cref="BattleScene"/> completion callback (T4.2): BattleScene
    /// has already popped itself, so DiveScene is the top scene. Resolves
    /// the outcome FIRST through <see cref="CombatFlow.ResolveOutcome"/>
    /// (victory rewards / defeat 10% gold penalty + dead Hp 0 / fled pool
    /// persistence, plus the atomic party.json + inventory.json writes),
    /// then:
    /// Victory → record any <see cref="CombatFlowResult.LevelUps"/> to show
    /// the level-up follow-up popup after the victory banner, tile battles
    /// run <see cref="DungeonRunner.SimulateVictory"/>
    /// (clear cell + fire the monster flag + emit FlagSet/SimulatedVictory)
    /// and drain those events to keep the queue clean; BOTH tile and random
    /// victories persist the dungeon state + merge flags (D12) and resume
    /// the walk. Fled → resync + resume the walk (no tile mutation; the
    /// per-move dungeon save already happened before the battle). Defeat →
    /// the D7 TPK flow (below). TownState is resynced from the repository
    /// after EVERY outcome (the repo writes leave the in-memory state
    /// stale).
    /// </summary>
    private void OnBattleComplete(DungeonBattlePlan plan, BattleOutcome outcome, BattleResult result)
    {
        DungeonFile dungeon = _runner.Dungeon;
        CombatFlowResult resolution = CombatFlow.ResolveOutcome(
            _host.Repository,
            _campaignId,
            dungeon.ThemeId,
            dungeon.Level,
            result,
            plan.BattleSeed);

        _levelUps.Clear();
        if (outcome == BattleOutcome.Victory)
        {
            // Follow the victory banner with the characters who leveled up.
            _levelUps.AddRange(resolution.LevelUps);

            if (plan.SourceTileKey is not null)
            {
                // Tile victory: clear the cell + fire the monster flag
                // (SimulateVictory emits FlagSet then SimulatedVictory);
                // drain those events to keep the runner's queue clean.
                _runner.SimulateVictory();
                _runner.DrainEvents();
            }

            // Pinned order: resolve → tile mechanics → merge → save. A
            // random victory mutates no tile; PersistDungeonState is
            // idempotent there (its merge/save complete the pinned order).
            PersistDungeonState();
            FinishBattleAndResumeWalk();
            return;
        }

        if (outcome == BattleOutcome.Fled)
        {
            FinishBattleAndResumeWalk();
            return;
        }

        // Defeat — the D7 TPK flow: state persists (NO dungeon reset), the
        // §12.8 fresh roll resets the encounter counter before save/merge,
        // the trip clock advances, the defeat autosave fires, then DiveScene
        // is popped and the Cathedral wake pushed (fallen stay Hp 0; revive
        // is M2's paid service, the free inn rest is the fallback).
        _runner.RollEncounters(_campaignSeed); // §12.8 fresh roll on TPK re-entry (D3 re-derives the interval; counter reset).
        PersistDungeonState();                 // runner.Save + D12 flag union-merge (idempotent) + EvaluateQuests.
        ResyncTownStateFromRepo();             // dead party Hp 0 + gold penalty from the repo; the Cathedral ctor reads this state.
        AdvanceDungeonTripClock();             // D8 — a TPK counts as a dungeon trip.
        _host.Autosave();                      // §5.2 "dungeon defeat" trigger (D9) — writes the four autosave files.
        StopThemeLoops();                      // M7 T4.3 — the loops stop as the dive ends (the defeat/TPK seam).
        _host.PopScene();                      // pops this DiveScene (BattleScene already popped itself).
        _host.PushScene(new CathedralScene(_host)); // the D7 wake at the Holy Cathedral.
    }

    /// <summary>
    /// The Victory/Fled resume: resyncs <see cref="TownGame.TownState"/>
    /// from the repository (the outcome's party/inventory/world writes) and
    /// raises <see cref="_resumeResync"/> so the next DiveScene frame primes
    /// the keyboard/gamepad bookkeeping (holding the battle's confirm key
    /// cannot phantom-walk or phantom-exit) before the walk resumes.
    /// </summary>
    private void FinishBattleAndResumeWalk()
    {
        ResyncTownStateFromRepo();
        _resumeResync = true;
    }

    // ---- Walk-mode input ----

    /// <summary>
    /// The walk-mode control action an input maps to: the POC-2 phase-3
    /// facing-relative set (forward/backward steps + in-place turns) plus
    /// M13's Q/E strafes and Space/Enter interact.
    /// </summary>
    private enum WalkAction
    {
        Forward,
        Backward,
        TurnLeft,
        TurnRight,
        StrafeLeft,
        StrafeRight,
        Interact,
    }

    /// <summary>
    /// The keyboard control action (facing-relative): Up/W = step FORWARD
    /// along the facing, Down/S = step BACKWARD (facing preserved), Left/A =
    /// turn LEFT in place, Right/D = turn RIGHT in place, Q/E = strafe
    /// left/right (facing preserved — M13), Space/Enter = interact (unlock a
    /// locked door ahead; never a movement key). Each key is edge-detected
    /// (a held key fires once per press); the first match wins and the
    /// gamepad is only consulted when the keyboard is idle. M (map toggle)
    /// is handled in <see cref="Update"/> before movement.
    /// </summary>
    private WalkAction? KeyboardAction(KeyboardState keyboard)
    {
        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Q))
        {
            return WalkAction.StrafeLeft;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.E))
        {
            return WalkAction.StrafeRight;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Space)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Enter))
        {
            return WalkAction.Interact;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Up)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.W))
        {
            return WalkAction.Forward;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Down)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.S))
        {
            return WalkAction.Backward;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.A))
        {
            return WalkAction.TurnLeft;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.D))
        {
            return WalkAction.TurnRight;
        }

        return null;
    }

    /// <summary>
    /// The gamepad control action (POC-2 parity + M13 extensions): the D-pad
    /// (edge-detected), left/right bumpers (strafe left/right), A (interact),
    /// and the left thumbstick (dominant axis, hysteresis — fires at
    /// <see cref="StickFireThreshold"/>, re-arms below
    /// <see cref="StickRearmThreshold"/>). Y (map toggle) and Back (close
    /// map / leave dive) are handled in <see cref="Update"/>.
    /// </summary>
    private WalkAction? GamePadAction(GamePadState gamePad, GamePadState previous)
    {
        if (gamePad.Buttons.LeftShoulder == ButtonState.Pressed
            && previous.Buttons.LeftShoulder == ButtonState.Released)
        {
            return WalkAction.StrafeLeft;
        }

        if (gamePad.Buttons.RightShoulder == ButtonState.Pressed
            && previous.Buttons.RightShoulder == ButtonState.Released)
        {
            return WalkAction.StrafeRight;
        }

        if (gamePad.Buttons.A == ButtonState.Pressed
            && previous.Buttons.A == ButtonState.Released)
        {
            return WalkAction.Interact;
        }

        if (gamePad.DPad.Up == ButtonState.Pressed && previous.DPad.Up == ButtonState.Released)
        {
            return WalkAction.Forward;
        }

        if (gamePad.DPad.Down == ButtonState.Pressed && previous.DPad.Down == ButtonState.Released)
        {
            return WalkAction.Backward;
        }

        if (gamePad.DPad.Left == ButtonState.Pressed && previous.DPad.Left == ButtonState.Released)
        {
            return WalkAction.TurnLeft;
        }

        if (gamePad.DPad.Right == ButtonState.Pressed && previous.DPad.Right == ButtonState.Released)
        {
            return WalkAction.TurnRight;
        }

        float stickX = gamePad.ThumbSticks.Left.X;
        float stickY = gamePad.ThumbSticks.Left.Y;
        float dominant = Math.Max(Math.Abs(stickX), Math.Abs(stickY));

        if (!_stickArmed)
        {
            if (dominant < StickRearmThreshold)
            {
                _stickArmed = true; // back to neutral — re-arm
            }

            return null;
        }

        if (dominant >= StickFireThreshold)
        {
            _stickArmed = false;
            return Math.Abs(stickX) >= Math.Abs(stickY)
                ? (stickX > 0 ? WalkAction.TurnRight : WalkAction.TurnLeft)
                : (stickY > 0 ? WalkAction.Forward : WalkAction.Backward);
        }

        return null;
    }

    // The chest-loot popup's dismiss-scan enums (cached — Enum.GetValues
    // would allocate per frame otherwise; the scan runs per frame only
    // while the popup shows).
    private static readonly Keys[] AllKeys = [.. Enum.GetValues<Keys>()];
    private static readonly Buttons[] AllButtons = [.. Enum.GetValues<Buttons>()];

    /// <summary>
    /// The chest-loot popup's dismiss trigger (owner feedback 2026-12-26):
    /// ANY keyboard key or gamepad button edge (the UiKit.JustPressed rule
    /// per key/button — down NOW, up in the previous frame; the D-pad
    /// counts through its <see cref="Buttons"/> values). The notice is not
    /// a choice, so no specific key is privileged; a held input from an
    /// earlier frame never dismisses (edge-only).
    /// </summary>
    private static bool AnyInputJustPressed(
        KeyboardState keyboard,
        KeyboardState previousKeyboard,
        GamePadState gamePad,
        GamePadState previousGamePad)
    {
        foreach (Keys key in AllKeys)
        {
            if (keyboard.IsKeyDown(key) && previousKeyboard.IsKeyUp(key))
            {
                return true;
            }
        }

        foreach (Buttons button in AllButtons)
        {
            if (ButtonStateOf(gamePad, button) == ButtonState.Pressed
                && ButtonStateOf(previousGamePad, button) == ButtonState.Released)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// One gamepad button's current state by its <see cref="Buttons"/>
    /// value (the D-pad directions live on <see cref="GamePadState.DPad"/>,
    /// the rest on <see cref="GamePadState.Buttons"/> — GamePadButtons has
    /// no indexer, so the mapping is explicit).
    /// </summary>
    private static ButtonState ButtonStateOf(GamePadState gamePad, Buttons button) => button switch
    {
        Buttons.A => gamePad.Buttons.A,
        Buttons.B => gamePad.Buttons.B,
        Buttons.Back => gamePad.Buttons.Back,
        Buttons.BigButton => gamePad.Buttons.BigButton,
        Buttons.Start => gamePad.Buttons.Start,
        Buttons.X => gamePad.Buttons.X,
        Buttons.Y => gamePad.Buttons.Y,
        Buttons.LeftShoulder => gamePad.Buttons.LeftShoulder,
        Buttons.RightShoulder => gamePad.Buttons.RightShoulder,
        Buttons.LeftStick => gamePad.Buttons.LeftStick,
        Buttons.RightStick => gamePad.Buttons.RightStick,
        Buttons.DPadUp => gamePad.DPad.Up,
        Buttons.DPadDown => gamePad.DPad.Down,
        Buttons.DPadLeft => gamePad.DPad.Left,
        Buttons.DPadRight => gamePad.DPad.Right,
        _ => ButtonState.Released,
    };

    /// <summary>
    /// Flashes the status line when a step was blocked (~500 ms; a newer
    /// block overwrites). Turns never reach here.
    /// </summary>
    private void FlashIfBlocked(StepResult result)
    {
        if (result == StepResult.BlockedWall)
        {
            _blockedFlash = Loc.Get("Dive_BlockedWall");
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
        else if (result == StepResult.BlockedLockedDoor)
        {
            _blockedFlash = Loc.Get("Dive_BlockedLockedDoor");
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
        else if (result == StepResult.BlockedImpassable)
        {
            _blockedFlash = Loc.Get("Dive_BlockedImpassableFloor");
            _blockedUntilMs = Environment.TickCount64 + BlockedFlashMs;
        }
    }

    /// <summary>
    /// Drains the runner's tile-event queue for the T4.2 battle-trigger
    /// inspection (<see cref="TryStartBattle"/> inspects the returned
    /// events — a <see cref="TileEventKind.RandomEncounter"/> and a
    /// <see cref="TileEventKind.MonsterMarker"/> alike). The runner's queue
    /// never grows; there is no display queue (owner feedback 2026-12-26
    /// removed the tile-event overlay).
    /// </summary>
    /// <returns>The events drained since the last drain, in emission order.</returns>
    private IReadOnlyList<TileEvent> DrainTileEvents()
    {
        return _runner.DrainEvents();
    }

    /// <summary>
    /// M14 D14-4 — the chest loot grant (SCENE-DERIVED, the M12
    /// R12.4 precedent — NO TileEvent shape change): when a drained step
    /// carried a <see cref="TileEventKind.ChestOpened"/>, the chest's
    /// feature item joins the town inventory (qty 1,
    /// <see cref="InventoryOps.AddItems"/>) and the host autosaves — an
    /// explicit player action, recorded as an ADDITIVE §5.2 trigger next
    /// to the shop/guild ones. The feature's ItemId resolves at the
    /// runner's POST-MOVE position (the step that fired the event landed
    /// on the chest cell — pure reads: <see cref="DungeonRunner.FloorIndex"/>
    /// / <see cref="DungeonRunner.Position"/> /
    /// <see cref="DungeonRunner.Dungeon"/> features). A corrupt/hand-written
    /// map id (the catalog's <see cref="KeyNotFoundException"/>) skips the
    /// grant (never throw from the scene — the Core event keeps its
    /// name-only Detail). The once-only rule is the runner's (an already-
    /// opened chest stays silent — no re-grant). A successful grant arms
    /// the chest loot popup — a bordered MODAL notice (owner feedback
    /// 2026-12-26, superseding the M12 "persistent notification, not a
    /// modal" lesson for chest loot) — but still NO auto-open of the equip
    /// scene (one keypress away is "immediately" in-dungeon).
    /// </summary>
    private void GrantChestLoot(IReadOnlyList<TileEvent> drained)
    {
        bool chestOpened = false;
        foreach (TileEvent tileEvent in drained)
        {
            if (tileEvent.Kind == TileEventKind.ChestOpened)
            {
                chestOpened = true;
                break;
            }
        }

        if (!chestOpened)
        {
            return;
        }

        // The chest feature at the post-move position (the runner's
        // position IS the chest cell — the step that fired the event).
        (int x, int y) = _runner.Position;
        FeatureEntry? entry = null;
        foreach (FeatureEntry feature in _runner.Dungeon.Floors[_runner.FloorIndex].Features)
        {
            if (feature.Kind == "chest" && feature.X == x && feature.Y == y)
            {
                entry = feature;
                break;
            }
        }

        if (entry?.ItemId is not string itemId)
        {
            return; // no chest entry / null ItemId — nothing to grant
        }

        ItemDef item;
        try
        {
            item = ItemCatalog.ById(itemId);
        }
        catch (KeyNotFoundException)
        {
            return; // corrupt/hand-written id — the grant is skipped (D14-4)
        }

        TownState state = _host.TownState;
        if (state.Inventory is not { } inventory)
        {
            return; // defensive — a loaded campaign always fills it
        }

        state.Inventory = InventoryOps.AddItems(inventory, [new InventoryItem(itemId, 1)]);
        _host.Autosave(); // D14-4 — the chest open is an explicit action (§5.2 ADDITIVE)

        // Owner feedback 2026-12-26 — arm the loot popup AFTER the grant
        // lands (every skip guard above keeps its paths silent — no entry /
        // null ItemId / corrupt id / null inventory show nothing). One step
        // opens at most one chest, so one popup per drain; the equippable
        // check echoes the old D14-6 hint (X opens the EquipScene).
        _chestLootItem = item.Name;
        _chestLootEquippable = EquipOps.Slots.Contains(item.Type, StringComparer.Ordinal);
    }

    // ---- Rendering ----

    /// <summary>
    /// The M13 walk frame: the raycast 3D view fills the WHOLE window as a
    /// background; every UI element floats over it — centered two-line gothic
    /// HUD bar, compass pill, facing-label chip (top-left), Labyrinth Chart
    /// panel (right), blocked-move flash (above the footer), the M12
    /// entrance prompt panel (<paramref name="entrancePrompt" /> — above the
    /// footer hint while standing on the armed entrance cell, topmost; the
    /// flash stack above it while it shows), and the footer hint text
    /// (bottom-center, shadowed over the scene). One Begin/End per frame
    /// (the caller); the expanded map overlay draws after this in
    /// <see cref="Draw"/>.
    /// </summary>
    private void DrawWalkMode(
        SpriteBatch batch,
        SpriteFont font,
        Viewport viewport,
        float lineHeight,
        Rectangle topBar,
        string hudTitle,
        string hudDetail,
        float hudScale,
        Rectangle view,
        Rectangle sidebar,
        int flashY,
        Rectangle entrancePrompt)
    {
        // 1 — full-window raycast background.
        _raycast.DrawView(batch, _runner, view);

        // 2 — floating top HUD bar: gothic chrome + the dungeon/floor title.
        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, topBar, 14);
        float hudX = topBar.X + 14;
        float hudTitleY = topBar.Y + ((topBar.Height - (font.LineSpacing * hudScale)) / 2f);
        batch.DrawString(
            font, hudTitle, new Vector2(hudX, hudTitleY),
            new Color(236, 210, 154), 0f, Vector2.Zero, hudScale, SpriteEffects.None, 0f);
        if (!string.IsNullOrEmpty(hudDetail))
        {
            float hudStep = font.LineSpacing * hudScale + 1f;
            batch.DrawString(
                font, hudDetail, new Vector2(hudX, hudTitleY + hudStep),
                Color.GhostWhite, 0f, Vector2.Zero, hudScale, SpriteEffects.None, 0f);
        }

        // 4 — floating compass overlay (centred directly under the minimap).
        _chart.DrawCompass(
            batch, font, _runner, sidebar, sidebar.Bottom + 8, _raycast.CameraAngle, lineHeight);

        // 5 — floating Labyrinth Chart panel on the right.
        _chart.DrawChartPanel(batch, font, _runner, sidebar, lineHeight, _raycast.CameraAngle);

        // 5b — bottom Guild Party hero cards (shared card system).
        DrawPartyCards(batch, font);

        // 7 — floating blocked-move flash (centered above the footer).
        if (Environment.TickCount64 < _blockedUntilMs)
        {
            float flashWidth = font.MeasureString(_blockedFlash).X;
            Vector2 flashPos = new((viewport.Width - flashWidth) / 2f, flashY);
            batch.DrawString(font, _blockedFlash, flashPos + new Vector2(1f, 1f), Color.Black * 0.85f);
            batch.DrawString(font, _blockedFlash, flashPos, Color.OrangeRed);
        }

        // 9 — M12 — the entrance prompt (topmost: the persistent
        // notification over the transient flash; the caller passes
        // Rectangle.Empty while hidden — the expanded map modal owns the
        // screen then, and the party standing on an UNARMED entrance —
        // fresh spawn — shows nothing either).
        if (entrancePrompt.Width > 0)
        {
            DrawEntrancePrompt(batch, font, entrancePrompt);
        }
    }

    /// <summary>
    /// The bottom Guild Party hero cards (same shared card layout/art as the
    /// town hub and combat): portraits, name/class, HP/TP meters for the live
    /// active party, with the shared sliced card border.
    /// </summary>
    private void DrawPartyCards(SpriteBatch batch, SpriteFont font)
    {
        IReadOnlyList<Character>? active = _host.TownState.Party?.Active;
        if (active is null || active.Count == 0)
        {
            return;
        }

        List<PartyCardPainter.CardData> cards = new(active.Count);
        for (int i = 0; i < active.Count; i++)
        {
            Character member = active[i];
            (int maxHp, int maxTp) = TryDerivePools(member);
            cards.Add(new PartyCardPainter.CardData(
                Name: member.Name,
                ClassName: ResolveClassName(member.ClassId),
                ClassId: member.ClassId,
                Hp: member.Hp,
                MaxHp: maxHp,
                Tp: member.Tp,
                MaxTp: maxTp,
                Art: _partyArt.GetValueOrDefault(member.Id),
                PlaceholderColor: PartyCardPainter.PlaceholderPalette[i % PartyCardPainter.PlaceholderPalette.Length],
                TrailRatio: -1f,
                Alive: member.Hp > 0,
                ActiveTurn: false,
                Targeted: false,
                Hit: false));
        }

        PartyCardPainter.DrawRow(batch, font, _whiteTexture, cards, _cardArt, yOffset: CardsDrop);
    }

    private static (int MaxHp, int MaxTp) TryDerivePools(Character member)
    {
        try
        {
            DerivedStats derived = Progression.Derive(member);
            return (derived.MaxHp, derived.MaxTp);
        }
        catch (KeyNotFoundException)
        {
            return (0, 0);
        }
    }

    private static string ResolveClassName(string classId)
    {
        try
        {
            return ClassTree.ById(classId).Name;
        }
        catch (KeyNotFoundException)
        {
            return classId;
        }
    }

    private static string? ResolveCharacterPortraitPath(Character member)
    {
        try
        {
            return PortraitCatalog.CharacterPortraitKey(member);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// M12 — the entrance prompt panel (D-M12-1): the gothic floating
    /// chrome (<see cref="DiveChart.DrawPanelChrome"/> — the M13 shared
    /// primitive: drop shadow, translucent dark fill, bronze/gold double
    /// border, corner ticks) + the one-line notification centred inside —
    /// gold on the dark fill with a drop-shadowed text pass for legibility
    /// over the 3D scene. The text shrinks to fit the panel as a
    /// font-metric guard (the 67-char copy fits 1024×600 at full scale).
    /// No file IO, no per-frame texture creation (the shared white pixel
    /// tints).
    /// </summary>
    private void DrawEntrancePrompt(SpriteBatch batch, SpriteFont font, Rectangle panel)
    {
        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, panel, 14);

        float textWidth = font.MeasureString(EntrancePromptText).X;
        float scale = Math.Min(1f, (panel.Width - 24f) / Math.Max(1f, textWidth));
        float textHeight = font.LineSpacing * scale;
        Vector2 pos = new(
            panel.X + (panel.Width - textWidth * scale) / 2f,
            panel.Y + (panel.Height - textHeight) / 2f);
        batch.DrawString(
            font, EntrancePromptText, pos + new Vector2(1.2f, 1.2f), Color.Black * 0.85f,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        batch.DrawString(
            font, EntrancePromptText, pos, EntrancePromptColor,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    /// <summary>
    /// The chest loot popup (owner feedback 2026-12-26): the bordered
    /// gothic MODAL notice over the 3D scene — <see
    /// cref="GothicUi.DrawCardPanelChrome"/>'s card chrome (the same border
    /// system as the entrance prompt / HUD bar) + the shadowed centred
    /// lines: the title, "Found {item}", and — when the item is equipment —
    /// the "X: equip" hint (the old D14-6 fast-path echo). Each line keeps
    /// its own shrink guard (the caller's geometry sized the panel from the
    /// widest line + padding). No file IO, no per-frame texture creation
    /// (the shared white pixel tints).
    /// </summary>
    private void DrawChestLootPopup(SpriteBatch batch, SpriteFont font, Rectangle panel)
    {
        if (_chestLootItem is not string itemName)
        {
            return; // defensive — the caller only passes a live panel
        }

        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, panel, 14);

        // The lines sit in even slots inside the panel's 8 px top/bottom
        // padding (the geometry's height budget).
        int lineCount = _chestLootEquippable ? 3 : 2;
        float lineStep = (panel.Height - 16f) / lineCount;
        float top = panel.Y + 8f;
        float centerX = panel.X + panel.Width / 2f;
        float maxWidth = panel.Width - 24f;

        DrawPopupLine(
            batch, font, ChestLootTitleText, ChestLootTitleColor, centerX, top, maxWidth);
        DrawPopupLine(
            batch, font, Loc.Format("Dive_ChestLootFound", itemName), Color.GhostWhite,
            centerX, top + lineStep, maxWidth);
        if (_chestLootEquippable)
        {
            DrawPopupLine(
                batch, font, ChestLootEquipHintText, ChestLootHintColor,
                centerX, top + 2 * lineStep, maxWidth);
        }
    }

    /// <summary>
    /// The battle victory level-up follow-up popup: the same gothic modal
    /// chrome/text treatment as the chest loot notice, with one "Name — Lv
    /// X to Lv Y" line per active member who leveled up.
    /// </summary>
    private void DrawLevelUpPopup(SpriteBatch batch, SpriteFont font, Rectangle panel)
    {
        if (_levelUps.Count == 0)
        {
            return; // defensive — the caller only passes a live panel
        }

        GothicUi.DrawCardPanelChrome(batch, _whiteTexture, _cardArt, panel, 14);

        int lineCount = 1 + _levelUps.Count;
        float lineStep = (panel.Height - 16f) / lineCount;
        float top = panel.Y + 8f;
        float centerX = panel.X + panel.Width / 2f;
        float maxWidth = panel.Width - 24f;

        DrawPopupLine(
            batch, font, LevelUpTitleText, LevelUpTitleColor, centerX, top, maxWidth);
        for (int i = 0; i < _levelUps.Count; i++)
        {
            DrawPopupLine(
                batch, font, FormatLevelUpLine(_levelUps[i]), LevelUpLineColor,
                centerX, top + ((i + 1) * lineStep), maxWidth);
        }
    }

    private static string FormatLevelUpLine(CharacterLevelUp levelUp) =>
        Loc.Format("Dive_LevelUpLine", levelUp.Name, levelUp.PreviousLevel, levelUp.NewLevel);

    /// <summary>
    /// One shadowed centred popup line (the DrawEntrancePrompt text
    /// treatment: a black drop-shadow pass offset (1.2, 1.2) under the
    /// coloured pass, shrunk to fit <paramref name="maxWidth"/> as a
    /// font-metric guard).
    /// </summary>
    private static void DrawPopupLine(
        SpriteBatch batch,
        SpriteFont font,
        string text,
        Color color,
        float centerX,
        float top,
        float maxWidth)
    {
        float textWidth = font.MeasureString(text).X;
        float scale = Math.Min(1f, maxWidth / Math.Max(1f, textWidth));
        Vector2 pos = new(centerX - textWidth * scale / 2f, top);
        batch.DrawString(
            font, text, pos + new Vector2(1.2f, 1.2f), Color.Black * 0.85f,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        batch.DrawString(
            font, text, pos, color,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    // ---- View/chart helper metadata ----

    /// <summary>
    /// The tile in front of the runner on the current floor, state-aware
    /// (unlocked door → door, cleared M/Q → floor; opened chest keeps
    /// "chest") — drives the facing overlay.
    /// </summary>
    private string FrontTileName()
    {
        (int dx, int dy) = DungeonRunner.Delta(_runner.Facing);
        int x = _runner.Position.X + dx;
        int y = _runner.Position.Y + dy;
        Grid grid = _runner.CurrentGrid;
        if (!grid.InBounds(x, y))
        {
            return Loc.Get("Dive_TileWall");
        }

        string key = DungeonCells.CellKey(_runner.FloorIndex, x, y);
        return TileName(grid.Get(x, y), key, _runner.State);
    }

    /// <summary>
    /// The tile a cell RENDERS AS under the runtime-state overrides: an
    /// unlocked LockedDoor renders as the open Door, a cleared
    /// MonsterSpawn/QuestTrigger cell as Floor. An opened chest keeps its
    /// Chest identity (its dimmed color is the opened signal).
    /// </summary>
    private static TileCode RenderedTile(TileCode tile, string cellKey, DungeonState state) => tile switch
    {
        TileCode.LockedDoor when state.UnlockedDoors.Contains(cellKey) => TileCode.Door,
        TileCode.MonsterSpawn or TileCode.QuestTrigger or TileCode.PointOfInterest
            when state.ClearedCells.Contains(cellKey) => TileCode.Floor,
        _ => tile,
    };

    /// <summary>
    /// The tile's LegendOrder name for the facing overlay — the same
    /// state-aware remapping as the renderer/chart applies.
    /// </summary>
    private static string TileName(TileCode tile, string cellKey, DungeonState state)
    {
        tile = RenderedTile(tile, cellKey, state);
        return TileNameByGlyph[tile.ToChar()];
    }

    /// <summary>The D2 facing letter (N/E/S/W) — HUD line + view overlay.</summary>
    private static string FacingLetter(Direction facing) => facing switch
    {
        Direction.North => Loc.Get("Dive_FacingNorth"),
        Direction.East => Loc.Get("Dive_FacingEast"),
        Direction.South => Loc.Get("Dive_FacingSouth"),
        Direction.West => Loc.Get("Dive_FacingWest"),
        _ => Loc.Get("Dive_FacingUnknown"),
    };
}
