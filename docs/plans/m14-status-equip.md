# M14 plan — status-screen button + equip gear (town + dungeon; combat excluded)

**Status:** done (2026-12-26) — T14.1–T14.6 complete; 65 suites green; build 0W/0E; canned smoke 18/18 green · **Date:** 2026-12-26
**Base:** `63315a9` (M11 gothic combat UI handoff) · 64 suites green · build 0W/0E · working tree: untracked painted `assets/` only.
**Source:** owner feature request, verbatim: "Let's work on adding a way for players to view character stats and equip gear. Look at
`prototype-stat-screen.jpeg`. We'll need to add a button to view the stats. We need to allow the player to quip gear to the characters."
followed by "This should also apply to in the dungeon. I want players to be able to find gear in a chest and immediately equip it.
The only place they shouldn't be able to equip gear is in combat."
**Prototype reference:** `prototype-stat-screen.jpeg` — per-character tabs, header (Lv/class/name + EXP bar), portrait, base attributes
with bonus bars, combat parameters, 5 equipment slots with bonuses, skills, resistances; bottom action bar `LB/RB change character ·
Y skill tree · X EQUIP · B back` (the EQUIP action is the card this plan implements).
**Owner answers (2026-12-26, this session):** status button = **button on the town screen** (outside the §7 menu); equip flow =
**slot-first picker**; scope = **active party, town only** — SUPERSEDED for the dungeon by the owner's follow-up message above
(equip must work in the dungeon; combat is the only exclusion).

## 1. What exists (do not rebuild)

| Piece | State |
|---|---|
| `StatusScene` (town) | read-only status screen: member tabs (Left/Right), header + portrait + XP bar, five panels (attributes / derived / equipment / resistances / skills). Opened by town's Y. Equipment panel renders `—` for empty slots; **no equip op exists** ("the gear pass is M5/M7" never landed). |
| `TownScene` | town hub: header band, party band, identity line, 8-row §7 menu (Y pushes StatusScene), hint strip, toasts. |
| `DiveScene` | full-window 3D dive: Q/E strafe, Space/Enter interact, WASD/arrows move, M map, Esc leave, gamepad parity (LB/RB strafe, A interact, D-pad move, Back leave, Y map; **X and B free**). `_resumeResync` mechanism for pop frames. |
| `BattleScene` | combat only — **excluded** from equip (owner rule); no entry point added. |
| `ItemCatalog` | 5 equipment types (`weapon`/`shield`/`head`/`armor`/`accessory`) with `ItemBonus` stat mods; T1 starter gear + T2/T3 crafted gear exist. |
| `Progression` | `Attributes`/`Derive` already fold equipment bonuses into stats + MaxHp/MaxTp (D6) — equipping updates every panel automatically. |
| `InventoryOps` / `PartyOps` | pure immutable ops + throw conventions; `ShopScene.Commit` / `GuildScene.Commit` = the op → replace TownState record → `Autosave()` → toast pattern. |
| `ClassChange.Change` | the HP/TP clamp precedent: `min(old, newMax)` — never heals, caps down. |
| Chests (`DungeonRunner.ResolveChest`) | marks the chest opened + fires `ChestOpened` with the feature item's **display name only** — **the item is never granted to the inventory**. Chest loot = `rng.Pick(theme.ItemPool)` at generation; theme pools hold treasure/consumable only (no gear). |
| `Ui` kit | `MenuList` (Up/Down wrap + Enter + dim rows + scroll + ellipsis), `Panel`, `ToastStack`, `HintStrip`, `UiKit` (M2 language); `GothicUi` is combat/dive-only (D-M11-1) — the town chip stays in M2 language. |

## 2. Decisions (D14-#)

- **D14-1 — Town status button.** A drawn button chip on the town screen (M2 language: FloorBand fill + BorderColor frame + gold
  label `Character Status [Y]`), right-aligned inside the party band, vertically centered (member rows are left-aligned and short —
  no collision; no layout shift: the §7 menu budget is untouched). Activation stays the existing Y key (town's hint already spells
  "Y: status"); the chip is the visible affordance the owner asked for. No mouse input anywhere in town scenes (the host hands the
  top scene the keyboard only) — the chip labels its key, like every town hint. Keyboard-only parity deferred with the rest of town.
- **D14-2 — Equip flow = one shared `EquipScene`.** A new scene (not an inline mode inside `StatusScene`) so town and the dungeon
  share ONE flow: member tabs (Left/Right wrap, active party only — reserves are the guild roster, the StatusScene precedent) +
  step A slot list (5 rows: `{SLOT} — {item} {bonus}` / `{SLOT} — (empty)`) + step B item list (compatible owned stacks
  `{name} ({tier}) — {bonus} ×{qty}`, plus an `Unequip {name}` row first when the slot is occupied; dim
  "(no items — none compatible)" when empty). Enter confirms; Esc walks step B → step A → pop. Entry points: `StatusScene` X
  (the prototype's "X EQUIP" letter), `DiveScene` X keyboard + gamepad X button (chest-loot fast path), `DiveScene` Y pushes the
  full `StatusScene` (stats view in the dungeon; its X enters equip from there). `BattleScene` gets NO entry (owner: combat is
  the only exclusion).
- **D14-3 — Core `EquipOps` (pure, immutable, all-or-nothing).** `Equip(party, inventory, memberId, itemId)` and
  `Unequip(party, inventory, memberId, slot)` return `(PartyFile, InventoryFile)`: the slot comes from the item's catalog `Type`
  (the five type names ARE the slot names); the item leaves the inventory by 1 (`InventoryOps.RemoveItem`); the previously
  equipped item returns to the inventory (`AddItems`); Hp/Tp clamp to the new derived pools (`min(old, newMax)` — the
  `ClassChange` precedent: equipping never heals). Member lookup is **active-party only** (owner scope). Throw conventions follow
  `PartyOps`/`InventoryOps`: `ArgumentNullException` (null), `ArgumentException` (unknown member id / unknown slot name),
  `KeyNotFoundException` (unknown item id — the catalog's own), `InvalidOperationException` (non-equipment item type, item not
  held, slot already empty). Validation runs before any list is built. No RNG.
- **D14-4 — Chest loot is granted.** Opening a chest adds the feature's `ItemId` (qty 1) to `TownState.Inventory` via
  `InventoryOps.AddItems` and fires `Autosave()` (an explicit player action — the POC-2 synchronous-save precedent; recorded as an
  ADDITIVE §5.2 trigger next to the shop/guild ones). Scene-derived (M12 R12.4 precedent — no `TileEvent` shape change): the
  runner fires `ChestOpened` on the step onto the chest cell, so `DiveScene` resolves the feature's `ItemId` at its post-move
  position through `_runner.Dungeon.Floors[floor].Features`. A corrupt/hand-written map id (catalog `KeyNotFoundException`) skips
  the grant and keeps the name-only toast (never throw from the scene). Already-opened chests stay silent (no re-grant —
  `ResolveChest`'s existing once-only rule).
- **D14-5 — Gear in chests: per-theme band-aware `GearPools`.** `ThemeDef` gains `GearPools` (exactly 3 band lists, 1–3 ids
  each): the generator's chest draw picks from `ItemPool ++ GearPools[bandIndex]` — STILL ONE `rng.Pick` per chest, so the
  generator's draw ORDER is unchanged (the determinism contract holds; weights/positions pins untouched). v1 ladders are the
  generic catalog gear, identical across themes (tunable placeholders — M7's balance pass owns themed gear): band 0
  `wooden_shield`/`leather_cap`, band 1 `steel_sword`/`ironwood_shield`, band 2 `runed_steel_blade`/`studded_leather_armor`.
  `ItemPool` stays 5 ids (the `CatalogTests` 4–6 pin passes untouched); `CatalogTests` gains a gear-pool check;
  `GeneratorTests`' "chest item id from the theme pool" assertion widens to the merged set (owner-approved deviation — the owner
  asked for gear in chests; house rule 4).
- **D14-6 — Chest equip affordance.** The chest-loot toast carries the key hint (`Found {name} — X: equip` when the item is
  equipment); NO auto-open of `EquipScene` (a modal over the 3D view on every gear chest interrupts the crawl — the M12
  "persistent notification, not a modal" lesson; one keypress away is "immediately" in-dungeon). Auto-open deferred as an owner
  option.
- **D14-7 — Keys.** X = equip everywhere (the prototype's bottom bar letter; free in StatusScene/DiveScene/TownScene). Dive
  gamepad parity: Buttons.X (free today). StatusScene's hint gains "X: equip"; DiveScene's hint gains "X: equip · Y: status".
- **D14-8 — Pop-frame safety.** Every push of `EquipScene`/`StatusScene` from a scene that edge-detects raises that scene's
  `_resumeResync` before the push (the StatusScene journal-push / DiveScene battle-push precedent): the held pop-frame Esc can
  never phantom a second pop. `EquipScene` raises its own `_resumeResync` at birth (the pushing X is not one of its keys, but
  the birth resync is the uniform scene convention).

## 3. Task cards

- **T14.1 — Core `EquipOps` + tests.** New `src/LlmRpg.Core/Models/EquipOps.cs` (D14-3) + new `tests/LlmRpg.Core.Tests/EquipOpsTests.cs`
  (suite #65): equip happy path (slot set, inventory −1, old item back, `Progression.Attributes`/`Derive` reflect the gear,
  Hp/Tp clamp down on a max-lowering swap, never heal), unequip happy path, rejections (unknown member, non-equipment type,
  item not held, empty slot, unknown slot name), purity (inputs untouched on success AND rejection). Verify: build 0W/0E; suite green.
- **T14.2 — Gear pools + chest draw.** `ThemeCatalog`: `GearPools` field + 3×3 band ladders (D14-5); `DungeonGenerator`: merged
  chest pool per band (one draw); `CatalogTests` gear-pool checks + `GeneratorTests` merged-set chest assertion (deviation
  recorded). Verify: build; full suite green (65 suites); determinism pins unchanged.
- **T14.3 — `EquipScene`.** New `src/LlmRpg.Game/Scenes/EquipScene.cs` (D14-2): tabs + header, step A/B MenuList, commit =
  `EquipOps` → replace `TownState.Party` + `Inventory` → `Autosave()` → toast; selection restore by item id after a commit
  (the ShopScene lesson); born-mid-flow + resume-resync gates. Verify: build; Xvfb canned smoke (town → status → X → equip →
  esc chain; equip a bought item; unequip).
- **T14.4 — Town button + status X.** `TownScene`: the D14-1 chip (draw only; Y routing untouched). `StatusScene`: X →
  `EquipScene` push with `_resumeResync`; hint gains "X: equip"; file-header note. Verify: build; smoke (chip visible; Y opens
  status; X opens equip).
- **T14.5 — Dive loot + dive entries.** `DiveScene`: chest grant + toast hint (D14-4/D14-6, guarded), X + gamepad X →
  `EquipScene`, Y → `StatusScene`, hints updated, `_resumeResync` before each push. Verify: build; Core walk probe replay (chest
  grant once, re-step silent); Xvfb canned smoke (walk to a fixture chest → loot toast + `inventory.json` stack after autosave;
  X opens equip from the dive; Y opens status).
- **T14.6 — Docs + commits.** README status line + surface description; `docs/handoffs/m14-handoff.md` (state, decisions,
  deviations, evidence, new API surface, fixture facts); `agent.md` src listing (gitignored — never committed). Commits:
  `feat(m14): ...` + `docs(handoff): m14 handoff`.

## 4. Out of scope (deferred, recorded)

- Reserve-member equip (owner: active party only); combat equip (owner exclusion); auto-open equip on gear chests (D14-6);
  mouse input anywhere; gamepad parity for town/status; themed gear ids per theme (generic ladder v1 — M7 balance pass);
  skill-tree screen (the prototype's Y) — no skill leveling exists yet.