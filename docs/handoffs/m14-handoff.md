# M14 handoff — status button + equip gear (done 2026-12-26)

**Date:** 2026-12-26 · **Handed off after:** M14 (T14.1–T14.6) · **Feat commit:** `74c826e` (`feat(m14): status button + equip gear (town/dungeon, combat excluded)`; parent `63315a9` — the M11 handoff). **Plan:** `docs/plans/m14-status-equip.md` (status marked done in the feat commit). This doc commits on its own right.

## Roles & delegation

> M14 ran inline under the owner's take-over directive (plan header: inline, no subagents): all research, source edits, builds, Core/harness gates, the Xvfb `:9` smoke, captures, docs and commits were performed inline in this session. No subagents were launched; no image generation or art assets were needed or used.

## Research / plan decisions (D14-1..D14-8)

- **D14-1 — Town status button.** A drawn M2-language chip `Character Status [Y]` sits right-aligned inside the town party band, vertically centered (FloorBand fill + BorderColor frame + gold label). Activation stays the existing Y key; no layout shift to the §7 menu.
- **D14-2 — One shared `EquipScene`.** Member tabs (Left/Right wrap, active party only) + header, step-A slot list (5 rows), step-B compatible owned stacks + `Unequip {name}` first when the slot is occupied (dim `(no items — none compatible)` when empty). Enter confirms; Esc walks step B → step A → pop. Entry points: `StatusScene` X, `DiveScene` X keyboard + gamepad X; `DiveScene` keyboard Y pushes `StatusScene`. `BattleScene` gets NO entry (owner rule: combat is the only exclusion).
- **D14-3 — Pure `EquipOps`.** `Equip(party, inventory, memberId, itemId)` / `Unequip(party, inventory, memberId, slot)` return new immutable `(PartyFile, InventoryFile)` pairs; slots are the item catalog Type names; previous item returns to inventory; Hp/Tp clamp to post-equip derived pools (`min(old, newMax)` — never heals); active-party-only lookup; all-or-nothing throw conventions.
- **D14-4 — Chest loot granted (scene-derived).** `DiveScene.GrantChestLoot` resolves the chest feature's `ItemId` at the runner's post-move position on `ChestOpened`, adds qty 1 via `InventoryOps.AddItems`, and calls `TownGame.Autosave()` before any battle push; corrupt ids keep the runner's name-only toast and never throw. Existing once-only runner check prevents re-grants.
- **D14-5 — Gear in chests via `ThemeDef.GearPools`.** Three band lists (1–3 equipment ids each) identical across the three v1 themes (generic catalog ladder: band 0 `wooden_shield`/`leather_cap`; band 1 `steel_sword`/`ironwood_shield`; band 2 `runed_steel_blade`/`studded_leather_armor`). The generator merges `ItemPool ++ GearPools[band]` and still performs ONE `rng.Pick` per chest — draw order/determinism preserved.
- **D14-6 — Gear chest affordance.** Equip is one keypress away: the gear chest toast reads `Found {name} — X: equip` (no modal auto-open; the M12 persistent-notification lesson).
- **D14-7 — Keys.** X = equip in `StatusScene` and `DiveScene` (keyboard + gamepad X in the dive); `DiveScene` keyboard Y = status (gamepad Y stays map); hints updated (`X: equip` in status; `X: equip · Y: status` in dive).
- **D14-8 — Pop-frame safety.** `StatusScene` and `DiveScene` raise `_resumeResync` before pushing `EquipScene`/`StatusScene`; `EquipScene` raises its own birth resync.

## What shipped

- **`src/LlmRpg.Core/Models/EquipOps.cs`** (new): `Slots` (weapon, shield, head, armor, accessory), `Equip`, `Unequip` — pure immutable ops, active-party-only member lookup, post-swap Hp/Tp clamp, documented throw conventions.
- **`src/LlmRpg.Core/Dungeons/ThemeCatalog.cs`**: `ThemeDef` gains `GearPools`; the three v1 themes carry the 3-band generic gear ladders.
- **`src/LlmRpg.Core/Dungeons/DungeonGenerator.cs`**: `PlaceDeadEndFeatures` chest pick uses merged `ItemPool ++ ResolveGearPool(theme, bandIndex)` with one draw; `ResolveGearPool` helper (internal).
- **`src/LlmRpg.Game/Scenes/EquipScene.cs`** (new): the shared equip flow — tabs + header (name/level/class + derived HP/TP), step A slot rows (`{SLOT} — {item} {bonus}` / `(empty)`), step B stack rows (`{name} ({tier}) — {bonus} ×{qty}`) + `Unequip {name}` first, commit through `EquipOps` updating `TownState.Party` + `TownState.Inventory` + `Autosave` + toast + item-id selection restore, guarded corrupt-id fallbacks, born-mid-flow activation gate, birth resync.
- **`src/LlmRpg.Game/Scenes/StatusScene.cs`**: X pushes `EquipScene` (with `_resumeResync`); hint becomes `Left/Right: member · X: equip · Y: journal · Esc: back`; file-header M14 note.
- **`src/LlmRpg.Game/Scenes/TownScene.cs`**: drawn `Character Status [Y]` chip right-aligned/vertically centered in the party band (`DrawStatusButton`), no layout change.
- **`src/LlmRpg.Game/Scenes/DiveScene.cs`**: chest loot grant (`GrantChestLoot`, pre-battle, inventory + autosave + gear toast hint); X (keyboard + gamepad X) → `EquipScene`; keyboard Y → `StatusScene`; `_resumeResync` before both pushes; footer hint gains `X: equip · Y: status`; M14 header notes.
- **`src/LlmRpg.Game/TownGame.cs`**: Autosave trigger doc records chest loot as an explicit ADDITIVE trigger (M14 D14-4).
- **Tests:** `tests/LlmRpg.Core.Tests/EquipOpsTests.cs` (new suite #65 — happy paths, stat reflection, clamp/never-heal, active-only scope, every rejection, immutability on success and rejection); `CatalogTests` gear-pool shape checks; `GeneratorTests` merged chest pool + observed gear chest; `Poc2WalkTests` floor-1 chest pin widened to `Wooden Shield` (the merged-pool draw).
- **Docs:** `README.md` (layout scene list + M14 surface/status description, suite count 65); `docs/plans/m14-status-equip.md` status done; this handoff. `agent.md` src listing updated locally only (never committed).

## Verification

- **Build:** `dotnet build llm-rpg.slnx -c Release` → `Build succeeded. 0 Warning(s) 0 Error(s)`.
- **Core tests:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → `[runner] 65 suite(s), 0 failure(s). OK`.
- **Harness gates:** `--mode canned` → `[harness] OK`; `--actions` → `[action-goldens] 8 section(s), 0 failure(s). OK` (live-model SKIPPED, no model).
- **In-game canned smoke (`/tmp/opencode/m14-smoke.py`; Xvfb `:9` 1024×600, `LLMRPG_BACKEND=canned`, fresh copy `/tmp/opencode/m14-smoke/root` of `/tmp/opencode/m7-t42-fixture-root`; captures `/tmp/opencode/m14-smoke/caps/*.png`; **18/18 assertions passed**):**
  - **Town/status/equip:** capture confirms the `Character Status [Y]` chip renders in the party band; Y opens `StatusScene`; X opens `EquipScene` step A; Enter on WEAPON opens step B (Training Sword ×1 / Steel Sword ×2); equipping Training Sword writes `party.json` weapon and decrements inventory; swapping to Steel Sword returns Training Sword and decrements Steel; Esc returns to step A; Enter/Enter unequips Steel Sword (slot null, inventory restored); Right switches member tab and resets to step A; re-equip Steel; Esc chain returns to town alive.
  - **Dive loot + entries:** hand-placed fixture `dg_crypt_01` state at `(10,6)` facing West with chest `(9,6)` feature item `wooden_shield`; one W step lands on the chest, persists inventory `wooden_shield` 1→2, updates the toast frame (`ChestOpened — Found Wooden Shield — X: equip`), and advances state `(9,6) steps 1`; X opens `EquipScene` from the dive; selecting SHIELD and equipping Wooden Shield writes `party.json` shield and decrements stack 2→1; Esc chain returns to the dive alive; keyboard Y opens `StatusScene` from the dive (equipment panel reflects the gear); Esc pops back to the dive with no phantom exit; final saved state intact after resync.
  - **Visual confirmation:** captured step-A/step-B/after-equip/after-swap/after-unequip/member-tab, town chip, dive-at-chest, dive chest-looted toast, dive equipment flow, and dive status screen.
  - **Combat exclusion:** no code path added to `BattleScene` (not reachable while a battle owns the scene).
- **Reference harnesses untouched:** `src/LlmRpg.Poc1/` and `src/LlmRpg.Poc2/` still compile as-is and are not modified.

## Deviations recorded

- **Gear chest pin widened (owner-requested feature):** `GeneratorTests`' "chest item id from the theme pool" assertion now checks the MERGED set `ItemPool ++ GearPools[band]` and additionally requires at least one gear chest observed; `Poc2WalkTests`' floor-1 chest display name changed from `Chalk of Warding` to `Wooden Shield` because the single chest draw now picks from the merged pool. Generator draw ORDER and all other determinism pins are unchanged.
- **Chest loot is scene-derived, not a new Core `TileEvent`:** follows the M12 R12.4 precedent — no `TileEvent` shape change; `DiveScene` resolves the feature at the post-move position.
- **No auto-open of `EquipScene` on gear chests:** the toast hint (`— X: equip`) is the affordance; auto-open was deferred as an owner option (D14-6).
- **Unequip row + selection restore detail:** step B lists `Unequip {name}` first when the slot is occupied; restore-by-item-id selects the first matching choice (so after equipping an item into an occupied slot the selection may land on its `Unequip` row), and falls back to row 0 when the consumed stack is gone.
- **Theme gear ladders are generic (identical across the three v1 themes):** themed gear ids are deferred to the M7-style balance pass as planned.
- **Out of scope (unchanged):** reserve-member equip (active party only); gamepad parity inside `StatusScene`/`EquipScene` (dive X only); mouse input; skill-tree screen.
- **`agent.md` local note:** only the local agent map was updated; per repo rules it is not committed, so the post-handoff working tree still shows that pre-existing local modification.

## New API surface / fixture facts

- **Core:** `public static class EquipOps` — `IReadOnlyList<string> Slots`; `(PartyFile Party, InventoryFile Inventory) Equip(PartyFile, InventoryFile, string memberId, string itemId)`; `(PartyFile Party, InventoryFile Inventory) Unequip(PartyFile, InventoryFile, string memberId, string slot)`. `ThemeDef` positional parameter addition: `IReadOnlyList<IReadOnlyList<string>> GearPools` between `ItemPool` and `Bands`; `DungeonGenerator.ResolveGearPool(ThemeDef, int)` internal.
- **Game:** `public sealed class EquipScene : ITownScene` with `EquipScene(TownGame host)`; new scene registered by direct construction (no host enum). `TownScene.DrawStatusButton` private; `StatusScene.PushEquip` private; `DiveScene.GrantChestLoot` private; `DiveScene` Update now reads keyboard X/Y and gamepad X.
- **Tests:** suite `EquipOpsTests` (#65).
- **Smoke fixture facts:** m7-t42 root copy `campaign_00007432`; inventory injected `training_sword ×1`, `steel_sword ×2`, `wooden_shield ×1`, `leather_cap ×1`, `potion_minor_heal ×1`; `dg_crypt_01` chest feature at `(9,6)` patched to `wooden_shield`; state placed floor 0 `(10,6)` facing West (`facing=3`), `steps_taken=0`, `encounter_interval=12`; one W step reaches chest `(9,6)`.
- **Key captures:** `/tmp/opencode/m14-smoke/caps/01-town.png` (button chip), `02-status.png`, `03-equip-stepA.png`, `04-equip-stepB-weapon.png`, `08-after-unequip.png`, `09-member2-stepA.png`, `12-dive-chest-looted.png` (loot toast), `14-dive-equip-shield-list.png`, `15-dive-after-equip-shield.png`, `17-dive-status.png`.

## Next steps

- Owner playtest of the M14 flow (town button chip → status → X equip; dungeon gear chest → X equip; Y status in dive) and sign-off.
- Deferred owner options: auto-open `EquipScene` on gear chests; reserve-member equip; gamepad parity inside equip/status; themed per-theme gear ladders.
