# Green-arch / Exit issue — deferred record

**Status:** **DEFERRED — do not fix yet; revisit after the POI fix.** Recorded, not
scheduled. No code was changed to write this document.
**Date:** 2027-01-02
**Base:** verified against the working tree on 2027-01-02. `git status` showed
extensive unrelated uncommitted changes (combat, dungeon, `DiveScene`, tests,
`themes/gothic/generated-assets.json`, untracked `themes/gothic/assets/`); line
numbers below are against that working tree, not necessarily against `HEAD`.
Only this documentation file was added.
**Source:** owner clarification, as relayed by the orchestrator: *"Those are
supposed to be wall textures that we've generated."* I.e. the exit/arch
appearance is expected to use generated theme wall/door texture art, not a
procedural green portal placeholder. The earlier M12 triage that first noticed
the dead `ExitReached` event is in `docs/plans/playtest-fixes.md` §7
(R12.1/R12.2, "whether Exit ('X') tiles get a similar notice" was left open).

## 1. Symptom

In a dive, one bright-green arch/portal stands at the far end of each floor's
main path. It looks like a magic portal, not like dungeon architecture, and
stepping onto it does nothing visible: no prompt, no leave option, no state
change. The only ways out of a dive today are Esc (or gamepad Back) and the
entrance-tile prompt (Space/Enter on the `E` cell). The Labyrinth Chart also
marks the cell with a hard-coded lime-green dot.

## 2. What they actually are

The green arches are the floor's **exit tile**: `TileCode.Exit`, map character
`'X'`. Exactly one is painted per floor, at the end of the main path carved
from the entrance (beacon cell if walked, else a far-quadrant / farthest path
cell). It is a walkable floor-layer *entity* tile — not a wall, door, or
stairs — and the runner emits a marker event when stepped on, but nothing in
the main game consumes that event.

## 3. Root causes

### 3.1 Rendering: procedural green portal instead of generated theme art

`Exit` is classified as a floor-layer entity (`TileRules.IsWallLayer` excludes
it; `TileRules.IsEntity` includes it), so the raycaster's wall pass never
draws it. Instead `RaycastView.DrawBillboards` draws it as a billboard using
`_exitTexture`, which is unconditionally built by the hard-coded
`CreatePortalTexture` fallback — greens `(130, 200, 50)` / `(45, 80, 18)` /
`(240, 255, 180)`, with the top corners cut "for an arch silhouette". There is
no theme-pack lookup for Exit anywhere: `DiveScene.LoadContent` loads tileset
`Walls`/`Floors`/`Ceilings`/`Doors`, hazards, decor, monsters and a single
`poi_marker.png` — no exit texture is loaded, and `RaycastView.LoadContent`
takes no exit-texture parameter (unlike the generated `poiMarker`, which falls
back to a procedural marker only when the file is absent).

### 3.2 Behaviour: `ExitReached` has no consumer in the main game

`DungeonRunner` adds a `TileEventKind.ExitReached` event on stepping onto
`'X'` (no state change; re-stepping re-fires). `DiveScene.ExecuteStep` drains
the queue and only acts on chest loot, point-of-interest and battle events;
`DrainTileEvents`' own comment notes "there is no display queue". No
`ExitReached` branch exists in `DiveScene`, so the event is silently discarded.
Leaving is only via Esc / gamepad Back (`ExitDive`) or the armed entrance
prompt (`ExecuteInteract` → `ExitDive`).

## 4. Evidence (verified 2027-01-02)

| Claim | Evidence |
|---|---|
| `Exit` = `'X'` | `src/LlmRpg.Core/Dungeons/TileCode.cs:18,45` |
| One exit per floor, at the far end of the main path | `src/LlmRpg.Core/Dungeons/DungeonGenerator.cs:1526` (`CarveMainPathWithOrder`), `:1559` (single `grid.Set(exit.X, exit.Y, TileCode.Exit)` in `GenerateFloor`); selection in `SelectExit` `:413-453` (beacon → far quadrant → farthest). Contrast entrance: floor 0 only, `:1555-1558`. |
| Exit is a floor-layer entity, not wall geometry | `src/LlmRpg.Core/Dungeons/TileRules.cs:15-16` (`IsWallLayer`: Wall/Door/LockedDoor/Entrance only), `:30-34` (`IsEntity` includes `Exit`), `:37-41` (walkable — only Wall/impassable floors block). |
| Green procedural arch billboard | `src/LlmRpg.Game/Scenes/RaycastView.cs:808-811` (`TileCode.Exit` → `_exitTexture`, scale `0.68f`); `:1175` (`_exitTexture = CreatePortalTexture(...)` with the green palette); `:1241-1260` (`CreatePortalTexture`, arch-silhouette corner cut at `:1249-1257`); created unconditionally in `CreateBillboardFallbacks` `:1170-1180`. |
| Green minimap dot | `src/LlmRpg.Game/Scenes/DiveChart.cs:62` (`ExitDot = (163, 230, 53)`), `:427-432` (cell falls through to `FloorFill`), `:454` (`TileCode.Exit => ExitDot`). |
| `ExitReached` emitted, no state change, re-fires | `src/LlmRpg.Core/Dungeons/DungeonRunner.cs:362-365`; pinned by `tests/LlmRpg.Core.Tests/RunnerTests.cs:1986-2033` and `Poc2WalkTests.cs:440-441,675-690`. |
| Event discarded in the main game | `src/LlmRpg.Game/Scenes/DiveScene.cs:606-647` (`ExecuteStep` → `GrantChestLoot` / `TryOpenPointOfInterest` / `TryStartBattle` only); `:1350-1353` (`DrainTileEvents` — no display queue). `grep ExitReached` in `src/` finds no `DiveScene` consumer; the only other consumer is `src/LlmRpg.Game/Scenes/DungeonWalkScene.cs:771` (POC 2 reference host, a colour mapping). |
| Leaving is Esc / entrance prompt only | `src/LlmRpg.Game/Scenes/DiveScene.cs:515-521` (Esc → `ExitDive`), `:653-663` (entrance prompt → `ExitDive`), `:923-931` (`ExitDive`: persist, advance trip clock once, autosave, pop). |
| Prior triage left Exit open | `docs/plans/playtest-fixes.md:149` (M12 triage: `TileCode.Exit` → `ExitReached`; `DiveScene` shows only drained toasts), `:155` (R12.2: "whether Exit ('X') tiles get a similar notice"). |

## 5. What generated wall/door textures exist, and how they are used

Verified — this is the existing generated-art path Exit does not use:

- **Roles.** `DungeonTilesets.SurfaceRoles` is exactly `["wall", "floor",
  "ceiling", "door"]` (`src/LlmRpg.Core/Dungeons/DungeonTilesets.cs:26`), plus
  hazard surfaces (`:28-29`). `TilesetTextures` (`:8-12`) and
  `DungeonTilesets.TexturesOf` (`:81-93`) resolve one variant list per role;
  omitted roles default to `{role}_01.png` under
  `themes/{themeId}/` (single-tileset) or `themes/{themeId}/tilesets/{tilesetId}/`
  (multi-tileset) (`:70-78, 127-133`). `ThemeAssetPlanner` generates exactly
  those four roles (`AddRole("wall"/"floor"/"ceiling"/"door")`,
  `src/LlmRpg.Core/Themes/ThemeAssetPlanner.cs:168-171`; door prompt at
  `:157-159`). There is **no `exit` role** in any of these.
- **Manifests.** All three packs declare `wall_01.png` + `door_01.png` for
  every tileset: `themes/*/asset-manifest.json` (kinds are only
  `tileset`/`decor`/`poi_marker`/`ambience`/`music`) and
  `themes/*/asset-list.json` (`surface_role` counts: anime_jrpg 36 wall +
  36 door, gothic 36 + 36, high_fantasy 12 + 12; zero `exit`/`portal`
  entries in any pack). `manifest.json` carries per-tileset `surface_materials`
  prompts for wall/floor/ceiling/door only.
- **On disk** (working tree, 2027-01-02): tileset dirs with `wall_01.png` /
  `door_01.png` — anime_jrpg 18 / 17, gothic 28 / 27, high_fantasy 12 / 12.
  Two gaps vs. the manifests: `themes/anime_jrpg/assets/themes/sunken_shrine/tilesets/coral_cloister`
  (no `ceiling_01.png`/`door_01.png`) and
  `themes/gothic/assets/themes/forbidden_archive/tilesets/reading_hall`
  (no `floor_01.png`/`ceiling_01.png`/`door_01.png`). Treat these as
  "declared but not yet on disk" — `themes/gothic/assets/` is untracked
  in-progress work, and a missing file already degrades to a flat colour in
  the wall pass, so they are completeness questions, not this issue's root
  cause.
- **How the renderer uses them.** `DiveScene.LoadContent`
  (`src/LlmRpg.Game/Scenes/DiveScene.cs:233-274`) builds one
  `TilesetTextureSet` (Walls/Floors/Ceilings/Doors) per tileset via
  `DungeonTilesets.TexturesOf` (or `DefaultTextures` for unknown themes) and
  passes them to `RaycastView`. `RaycastView.DrawWalls`
  (`src/LlmRpg.Game/Scenes/RaycastView.cs:694-699`) treats
  `Door`/`LockedDoor`/`Entrance` as door columns and picks the per-cell
  tileset's `Doors` texture, everything else gets `Walls`; missing textures
  fall back to flat `WallFallbackColor`/`DoorFallbackColor` (`:732-742`).
  Per-cell tileset assignment is `DungeonTilesets.IndexAt` (`:698`).
- **Closest precedent for a non-wall generated sprite:** POI. `DiveScene`
  loads `themes/{themeId}/poi_marker.png` (`:307`), passes it as
  `RaycastView.LoadContent`'s `poiMarker` parameter (`:168, :172`), and the
  billboard uses `_poiMarkerTexture ?? _poiFallbackTexture`
  (`RaycastView.cs:802-805`). Exit has no equivalent load/parameter/fallback
  chain — only the unconditional procedural texture.

## 6. Does Exit currently have ANY theme-asset lookup path?

**No.** Verified by reading the load path end to end: no `exit` role in
`DungeonTilesets`/`ThemeAssetPlanner`, no exit entry in any
`manifest.json`/`asset-manifest.json`/`asset-list.json`, no exit PNG under
`themes/*/assets/`, no exit-texture parameter or load in
`DiveScene`/`RaycastView`, and `TileCode.Exit` is excluded from the wall-layer
pass that consumes wall/door textures. The only Exit-specific rendering is
the procedural `CreatePortalTexture` and the hard-coded minimap `ExitDot`.

## 7. Owner requirement — verified vs. inferred

- **Verified (owner remark, relayed):** the arches "are supposed to be wall
  textures that we've generated" — i.e. generated theme art, not the
  procedural green portal placeholder.
- **Inferred, not verified:** which generated asset(s) that means. The most
  plausible candidates, in order of existing precedent:
  1. the per-tileset **`door_01.png`** — the `Entrance` cell already renders
     through the door role as a wall-layer column, and an exit is
     doorway-like; but using it as a wall column would change Exit's
     classification (currently a walkable floor-layer entity), which is a
     design decision, not a fact;
  2. the per-tileset **`wall_01.png`** as a wall-layer column for the Exit
     cell — literal "wall textures", same classification question;
  3. a **new dedicated generated exit/arch asset** (e.g. an `exit` role or a
     per-theme `exit_marker`-style PNG like `poi_marker.png`) used as a
     billboard on the existing floor cell — no such asset or role exists
     today, so this would be new generation + manifest/planner work.
  
  This document does not pick one. The future fix must first pin the mapping
  (see §9 open questions); the only requirement pinned now is "generated
  theme art, no procedural green portal".

## 8. Acceptance criteria for a future fix

No fix design is specified here. A future fix is acceptable only if all of
the following hold:

1. **No green portal placeholder.** With generated theme art present, the
   Exit cell renders from the pinned generated asset (whatever mapping §7
   settles on) — for the active theme and, where applicable, the cell's
   tileset assignment. The hard-coded green `CreatePortalTexture` is no
   longer the visible Exit appearance in the with-art tier.
2. **Placeholder tier stays green.** With no/missing asset files, the dive
   still renders (flat colour or a deliberately chosen fallback), no
   exception, no file IO on the render/update thread.
3. **Stepping on `X` is no longer silently discarded.** `ExitReached` (or
   an equivalent scene-derived check) has a consumer in `DiveScene` that
   produces a defined, player-visible response; re-stepping behaviour is
   defined (re-fire vs. once-only) and matches the pinned UX. If the
   response leaves the dive, it reuses the existing `ExitDive` flow exactly
   once (persist + trip clock once + autosave + pop).
4. **Minimap consistency.** The `Exit` chart representation is either kept
   deliberately as a marker or changed in step with the new appearance; it
   is not left as an accidental green dot by default.
5. **No regressions.** Entrance prompt, Esc/Back exit, stairs/teleport,
   chest/POI/battle triggers and determinism are unchanged; Core suites
   stay green (`RunnerTests` Exit emission pins included, updated only if
   the pinned behaviour changes them); visual smoke passes at both tiers
   (with-art and placeholder), per the repo's usual gates.

## 9. Open questions (pin before any fix)

1. Which mapping does "wall textures we've generated" mean — existing
   `door_01.png` / `wall_01.png` as a wall-layer column, an existing texture
   reused as a billboard, or a new dedicated exit/arch asset role to
   generate? Does Exit become wall-layer (door-like) geometry, or stay a
   walkable floor-layer entity?
2. What should stepping on `X` do — leave the dive, show a leave prompt like
   the entrance, or only mark/announce the exit? (M12 R12.2 left this open.)
3. Which tileset governs the Exit rendering (`IndexAt` at the cell, like
   walls), and what happens on floors/themes where the chosen `door_01` /
   `wall_01` file is missing (see the two on-disk gaps in §5)?
4. Is the lime-green minimap dot intentional, or should the chart marker
   follow the new appearance?

## 10. Deferred / sequencing

**Deferred — do not fix yet; revisit after the POI fix.** This is a record
only: no code, tests, manifests, or art were changed. When the POI work
lands, re-verify §4 against the then-current tree (line numbers above are
working-tree-relative, 2027-01-02), pin §9, then card the fix. Until then,
the green procedural arches and the discarded `ExitReached` event are known,
accepted-as-recorded behaviour.
