# M7 T6.2 — owner playtest feedback (ship candidate, 2026-12-25)

**Status:** recorded — the ship-candidate playtest returned six findings; **M7 closed by owner directive (2026-12-25)** with T6.2 signed off, and the findings are tracked forward as milestones **M8–M13** (`docs/plans/playtest-fixes.md`).
**Base:** `60b47ea` (phase-6 handoff) / `2b3a63d` (feat(m7): content & polish — ship candidate); 61 suites green.
**Playtest:** M7 ship candidate, owner's display; exact env not recorded (default launch = no `LLMRPG_*` → auto backend → in-process CPU; R8.1 re-runs both default + explicit backends).
**Prototype attached by the owner:** `Crypts of Valoria — Gothic Labyrinth RPG.html` (copied to `docs/reference/crypts-of-valoria-prototype.html`; original upload `/tmp/opencode/uploads/msg_2af9bd6b8001iaF5vCXE2fQQsj/`).

## Feedback (verbatim)

> When asking the ruler in the castle anything, all I got was "Audience granted - state your business, traveler."
>
> When I go to the labyrinth entrance, it gives me a choice of 3 dungeons. The initial states of all but one dungeon should be hidden. They should unlock as the game progresses.
>
> In combat, it says that item use is not available in M5. We're in M7. What's up with that?
>
> Combat played fine. None of the ui was even close to the prototype.
>
> When I walled back over the entrance tile nothing happened. There was no notification about being at the entrance with an option to leave.
>
> The navigation was crude at best. It was not a 3d dungeon crawler. It was the same as the crude poc2 we did. It did not match the prototype. Attached is an example of how I was expecting the mini map and navigation to work.
> Attached file: `/tmp/opencode/uploads/msg_2af9bd6b8001iaF5vCXE2fQQsj/Crypts of Valoria — Gothic Labyrinth RPG.html`

## Triage at record time (code-level observations — root causes to be confirmed by the research cards)

1. **Castle ruler always canned.** The observed string is `castle_ruler.canned_lines[0]` in `assets/npcs.json` (L101), emitted by `RaonActionEngine.Canned` (`CannedLines[0]`, L331–335). Canned fallback fires on backend failure, empty reply (`ThinkStripper` emitted nothing — `</think` never closed), invalid after repair, or `_backend is null` (canned mode / chain exhausted). Strongest lead: `RaonRuntimeConfig.SidecarReasoningBudget = 64` (L71) is **sidecar-only** — the in-process backend ignores `ReasoningBudget` (file comment: "its think-cap is a deferred follow-up") and the default `auto` backend is **in-process CPU** (`LLMRPG_GPU=0`). The same comment records that un-capped thinking leaves `</think` unclosed → empty reply → per-turn canned fallback. The T6.2 launch pre-check exercised warmup only (a dummy generation without the action grammar), not a real dialog turn. Also to check: invalid-after-repair, backend chain selection (`auto`), model-unavailable path, sidecar vs in-process.
   - `RaonActionEngine.cs` L189–204 (failure/empty → `Canned`), L267–271 (repair invalid → `Canned`); `ThinkStripper.cs` L45–54 (`</think` never closed → nothing emitted), `Flush` L77–87; `RaonDialogueEngine.cs` L559–567 (`_backend is null` → canned).
2. **Labyrinth shows 3 dungeons.** `QuestOps.IsTravelable` (`QuestOps.cs` ~L524) = `Status == "accessible"` AND no quest referencing the dungeon with `!Visible`. `CampaignFactory` seeds story quest 1 (visible + active) + the 3 posted side quests (`Visible: true, Status: "hidden"`), two of which create inline side-quest dungeons that are `accessible` → travelable at start. Expected rows: story quest 1's dungeon + 2 inline side-quest dungeons (the third side quest binds onto quest 1's dungeon — no new entry). Side-quest seeding: `CampaignFactory.cs` ~L280–380; `LabyrinthScene.BuildTravelableList` L380–394. Stub arc: story quest 1 `Status: "active", Visible: true`; later story quests `hidden` / not visible (`StubArcGenerator.cs` L124–125).
3. **M5 item hint.** `BattleScene.ItemDisabledHint = "Item use is not available in M5"` (L159); the Item row is permanently disabled (`MenuChoice.Item`, L220–243). `docs/design/combat.md` §9 D14 deferred item use ("consumables have no effect schema in ItemCatalog; deferred to a later milestone"); M7 did not land it. `ItemCatalog` has `Type == "consumable"` entries (e.g. `minor_healing_herb`, `chalk_of_warding`) with `Bonus == null` — no effect schema exists. `BattleActionKind` has no `Item` member (combat.md §5).
4. **Combat UI vs prototype.** Current BattleScene (M5 layout: party panel, enemy panel, log panel, action panel, pickers, turn-order dots, damage floaters) is plain rectangles/text; the prototype's combat presentation (gothic panel chrome, hero cards with portrait frame + HP/TP meter tracks with trail + status badges, encounter bar with enemy HP track, 2×2 command grid with colour-coded buttons + turn badge, chronicle log with coloured lines) is not matched.
5. **Entrance tile does nothing.** `DungeonRunner` emits `ExitReached` for `TileCode.Exit` ('X') only (L534–540); `TileCode.Entrance` ('E') has no event and `DiveScene` has no prompt for standing on it. Leaving today is Esc-only (`DiveScene.ExitDive`, L757–765: save + flag merge + `AfterDungeonTrip` + `Autosave` + pop). No exit-confirmation UX.
6. **Navigation crude.** `DiveScene.DrawFirstPersonView` (L1334–1372) draws 3 flat quads (left/front/right) + ceiling/floor bands; `DrawMinimapPanel` (L1383–1441) is a visited-cell grid with a white square marker and "visited only" legend. No compass, no expanded map, no smooth camera, no raycast/textures/fog/billboards. The prototype is a smooth DDA raycast 3D crawler (`renderFrame`, prototype L1870–2025: textured wall columns, fog, z-buffered billboard sprites, dust motes/particles, camera interpolation + head-bob) with a "Labyrinth Chart" minimap (`drawMapTo`, L1556–1626: explored cells, tile styling, entity dots, player directional arrow; `Expand (M)` 512×512 modal) and rotating compass overlay. Theme art: `assets/themes/<id>/tileset.png` 512×512 2×2 atlas (wall/floor/ceiling/door), `decor_01..03.png`; monster/boss art in `assets/`.

## Consequences

- M7 is closed (owner directive 2026-12-25): `docs/plans/m7.md` §2.4 T6.2 is ticked — the playtest produced tracked findings rather than a blocker to M7 closeout.
- M7's milestone asset commit (the untracked painted `assets/` tree) stays gated pending the owner's keyfail/WAV call.
- Six fix milestones (M8–M13), one per feedback item, are planned in `docs/plans/playtest-fixes.md` — research card(s) then fix card(s) per milestone.

## Cross-links

- Plan: `docs/plans/playtest-fixes.md`
- Phase-6 handoff: `docs/handoffs/m7-phase-6-handoff.md`
- Prototype copy: `docs/reference/crypts-of-valoria-prototype.html`
- Combat design: `docs/design/combat.md` §9 D14
- Game spec: `docs/design/game-spec.md` §12.5 (travel list), §12.7 (tile codes), §15.2 (items)
