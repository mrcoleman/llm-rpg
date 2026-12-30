# Tunneler-style dungeon generation — research report

**Date:** 2026-12-21
**Status:** Research complete. **Recommendation: keep the repo's connected-by-construction guided-spine walker (it *is* a tunneler-family algorithm) and upgrade it with three literature-backed additions — a capped loop/join pass, a coverage floor in validation, and (post-v1) parameter-evolving branch tunnelers.** Full parameter table for 24×24 in §4; recommended design + pseudocode + requirement-by-requirement satisfaction in §7. No code was modified for this report.

## 1. Executive summary

The question was whether a **tunneler-style** algorithm (agents that dig corridors and rooms out of solid rock) fits the §12.2 floor requirements — winding-hallway corridors on a 24×24 grid, ≥3 dead ends, 3×3 rooms, coverage, connectivity, determinism, entrance on a border, exit in the far quadrant — and which variant to recommend.

Findings:

1. **The current generator is already a tunneler algorithm.** `DungeonGenerator.CarveMainPathWithOrder` is a *guided main tunneler* (beacon-directed self-avoiding walk from a border entrance), `CarveBranches` spawns *branch tunnelers* on a 4–8-step cadence, and `CarveRooms` places 3×3 room blocks. This maps onto the DungeonMaker → Cogmind lineage (§2), the family Ge chose for Cogmind's 100×100–200×200 maps precisely because "with the right parameters they can create fairly realistic environment[s]" ([Ge 2014](https://www.gridsagegames.com/blog/2014/06/mapgen-tunneling-algorithm/)).
2. **The tunneler literature's two hardest-won lessons are already half-implemented here**: connectivity by construction (Tyrant's "every space must be reachable" goal, [Anderson](https://www.roguebasin.com/index.php/Dungeon-Building_Algorithm); rule `WALK-2` in [depuschm's agents guide](https://raw.githubusercontent.com/depuschm/procedural-generation-guidelines/main/general/agents.md)) and bounded retries (`DUNG-12`). What is missing versus the shipped-game references is (a) **loops** — Ge: "A map with few or no loops in its layout will require lots of backtracking, and backtracking is not fun!" ([Ge 2014 pt 1](https://www.gridsagegames.com/blog/2014/06/procedural-map-generation/)) — and (b) a **coverage test** — Cogmind explicitly measures map "openness" and throws layouts out ([Ge 2019](https://www.gridsagegames.com/blog/2019/03/roguelike-level-design-addendum-procedural-layouts/)).
3. **The naive variants are disqualified by the requirements.** The PCG book's blind digger produces overlapping rooms and dead-end corridors "from this very short run" and gives "no guarantee" against corner clustering ([Shaker et al. 2016, ch. 3](https://www.pcgbook.com/chapter03.pdf)); the look-ahead digger halts early "despite a large part of the dungeon area being empty"; DLA gives connected caves but "no well-defined rooms" and wastes the perimeter ([RogueBasin DLA](https://www.roguebasin.com/index.php/Diffusion-limited_aggregation)). The accretion digger (Tyrant/rot.js) is the credible fallback — connected by construction, rooms never overlap — but it is rejection-heavy (~40 of ~300 attempts survive, [Anderson](https://www.roguebasin.com/index.php/Dungeon-Building_Algorithm)) and has no winding-hall mechanism.

**Recommended algorithm (one paragraph).** A guided-spine tunneler: one beacon-guided self-avoiding walk carves the main hallway from a border entrance toward the far quadrant (direction persistence ~70%, anti-trap filter, whole-attempt retries until a minimum path length); cadence branch tunnelers (spawn probability ~0.5 every 4–8 spine steps, length 3–10) terminate in dead ends that carry the §12.2 feature table; 3×3 room blocks carve every 10–16 spine steps; a new capped **join pass** opens 1–3 extra links between branch tips/rooms and the spine with a tunable probability and a short look-ahead (Ge's loop-insertion recipe, [comment thread](https://www.gridsagegames.com/blog/2014/06/mapgen-tunneling-algorithm/#comment-834)); validation adds a **coverage floor** (~20% of the 576 cells, tunable 0.15–0.30) to the existing BFS reachability check, regenerating with derived sub-seeds up to 3 times. All RNG stays on the existing `SeededRng` SplitMix64 stream contract with step caps (never time limits), so maps remain deterministic and replayable. Fallbacks if the spine approach is ever replaced: the Tyrant/rot.js accretion digger (§3.3) or Nystrom's rooms-and-mazes with a preserved dead-end budget (§3.7) — both detailed in §7.3.

Key starting values (full table in §4): persistence 0.7 · beacon-turn bias 0.8 · carve attempts 8 · branch cadence 4–8 steps · branch chance 0.5 · branch length 3–10 · `MinDeadEnds` 3 · force-spawn cap 20 · room interval 10–16 · rooms 3×3 · features 40/25/15/10/10 · validate retries ≤3 · coverage floor 0.20 (proposed) · join chance ~0.15 with look-ahead 3–4 cells (proposed).

## 2. Terminology & lineage

**Tunneler / digger agent** — an agent that moves through solid rock turning cells into floor, optionally placing rooms, until a stop condition fires. Ge's naming: tunnelers "dig corridors and rooms out of solid rock, much like a real dungeon architect"; an empty map "is seeded by one or more tunnelers, and they travel around that map opening up all the areas that will become occupiable space" ([Ge 2014](https://www.gridsagegames.com/blog/2014/06/mapgen-tunneling-algorithm/)). The PCG textbook calls the same thing a *digger agent* and frames it as the micro/organic counterpart to space partitioning ([Shaker et al. 2016, §3.3](https://www.pcgbook.com/chapter03.pdf)).

Lineage relevant to this project (each hop source-linked in §8):

```
Rogue (1980, 3×3 cell grid + corridors)          ← ancestor of room-grid + corridor families
  └─ Tyrant's Dungeon-Building Algorithm (Anderson)   accretion digger: build only onto
       │                                              the existing dungeon; ~40/300 survive
       ├─ rot.js Digger ( Ondras, JS)                 direct port of Tyrant's ideas
       └─ DungeonMaker 2.0 (Henningsen, 2002)         tunnelers + offspring that change
            │                                         their own tunnelWidth as they move
            └─ Cogmind (Ge, 2014→)                    parameter-evolving tunnelers seeded
                                                      from planned entrance/exit positions,
                                                      digging "until they meet"
Cousins (not ancestors): drunkard's walk & DLA (caves), Nystrom rooms-and-mazes (maze family),
Pullen/Buck maze algorithms (texture reference), Isaac/Unexplored room-grid generators.
```

- **Rogue** divided the 80×24 screen into nine 26×8 cells, marked 0–3 cells "gone" (`left_out = rnd(4)`), placed one room per remaining cell (4×4 up to cell-size−1, guaranteed gutters), and linked cells with a random spanning tree plus `random(0, 5)` extra links; every corridor has at most two bends and doors mark every corridor/room meeting point ([Schuller's source dive](https://howtomakeanrpg.com/r/a/rogue-dungeon-generation.html)).
- **Tyrant** (Anderson) set the accretion-digger template: "Every space must be reachable" is an explicit goal; features are added only through walls of the already-built dungeon, and "*most* new features will be rejected … Tyrant tries to add 300 or so features to each dungeon, but usually only 40 or so make it past this stage" ([RogueBasin](https://www.roguebasin.com/index.php/Dungeon-Building_Algorithm)).
- **rot.js `Digger`** is "heavily based on Mike Anderson's ideas from the 'Tyrant' algo" (file header) — the reference implementation of the wall-list digger (§3.3).
- **DungeonMaker 2.0** (Henningsen, 2002) introduced the parameter-evolution idea Ge credits: tunnelers "can *change* their own parameters as they move"; baby tunnelers "can have smaller or larger tunnelWidths than their parents", rooms and anterooms are built along tunnels, and "the standard" tunnel is 3 squares wide ([manual, Tunneler demos](https://dungeonmaker.sourceforge.net/DM2_Manual/manual3.html)).
- **Cogmind** (Ge) is the shipped-game apex of the family: tunnelers are seeded from hand-planned entrance/exit positions and dig "backwards … until they all collide", producing "circuitous routes"; maps run 100×100 up to 200×200 ([Ge 2014](https://www.gridsagegames.com/blog/2014/06/mapgen-tunneling-algorithm/), [Ge 2019](https://www.gridsagegames.com/blog/2019/03/roguelike-level-design-addendum-procedural-layouts/)).
- The repo's own vocabulary: spec §12.2 calls it the "path-crawling carve algorithm"; the implementation comments call the main walk a "beacon-guided self-avoiding walk" (`DungeonGenerator.cs` header, T2.1–T2.7).

**Survey context:** the academic landscape is catalogued in Viana & dos Santos, *Procedural Dungeon Generation: A Survey* (Journal on Interactive Systems 12(1), 2021, pp. 83–101, [DOI 10.5753/jis.2021.999](https://journals-sol.sbc.org.br/index.php/jis/article/view/999)); their headline findings — 3D PDG little explored, few works support barrier mechanics, mixed-initiative tools rare — confirm that 2D tile-level constructive generation (our case) is the best-documented corner of the field. Note: the earlier handoff misattributed this survey to "Viana & Chaimowicz"; the actual authors are Breno M. F. Viana and Selan R. dos Santos.

## 3. The variant landscape

Pros/cons per variant, with the numbers the sources actually give. "Fit" columns refer to the §12.2 requirements.

### 3.1 Blind (stochastic) digger — PCG book

Pseudocode verbatim from [Shaker et al. 2016, ch. 3](https://www.pcgbook.com/chapter03.pdf):

```
1: initialize chance of changing direction Pc=5
2: initialize chance of adding room Pr=5
3: place the digger at a dungeon tile and randomize its direction
4: dig along that direction
5: roll a random number Nc between 0 and 100
6: if Nc below Pc: 7: randomize the agent's direction   8: set Pc=0
9: else:           10: set Pc=Pc+5
11: roll a random number Nr between 0 and 100
12: if Nr below Pr: 13: randomize room width and room length between 3 and 7
                    14: place room around current agent position
                    14: set Pr=0
15: else:           16: set Pr=Pr+5
17: if the dungeon is not large enough: 18: go to step 4
```

- **Pros:** trivially simple; organic "human miners tunneling towards a gold vein" look; the +5%/step ramp with reset-on-event gives varied run lengths without an explicit run-length distribution. Green et al. reused exactly this rule for their Minidungeons 2 agent creator (turn chance "+5% each step that it does not [change]", stop at a seeded floor target of 75–95 tiles on the 8×18 grid, [Green 2019](https://antoniosliapis.com/papers/two_step_constructive_approaches_for_dungeon_generation.pdf)).
- **Cons:** Fig. 3.6's short run "has created a dead-end corridor and two overlapping rooms"; the book states outright "there is no guarantee that an agent-based approach will not create a dungeon with rooms overlapping each other, or a dungeon which spans only a corner of the dungeon area rather than its entirety", and "the digger agent's parameters can have a very strong impact on the playability … tweaking such parameters to best effect is not a straightforward or easy task."
- **Fit:** poor as-is (overlaps violate the 3×3-room requirement's spacing sanity; corner clustering violates coverage). Useful only as a parameter-ramp idea for branch tunnelers (§7.2, add 3).

### 3.2 Look-ahead digger — PCG book

Same chapter: the agent checks whether a room (any size 3–7) or corridor (any direction, length 3–7) intersects existing space; it places the first non-intersecting feature and loops; "the algorithm stops if the agent stops at a location where no room and no corridor can be added without causing intersections."

- **Pros:** rooms never overlap; deterministic stop condition; connected by construction (every feature attaches to existing floor).
- **Cons:** premature termination — Fig. 3.7: "generation is halted despite a large part of the dungeon area being empty." Coverage is unguaranteed; you must add more diggers or restarts within a limit (`WALK-4`, [depuschm](https://raw.githubusercontent.com/depuschm/procedural-generation-guidelines/main/general/agents.md)).
- **Fit:** medium. Solves overlap, not coverage or winding halls. Superseded by the accretion digger (§3.3), which is the same idea with a wall-list driver.

### 3.3 Accretion digger — Tyrant / rot.js

Anderson's loop ([RogueBasin](https://www.roguebasin.com/index.php/Dungeon-Building_Algorithm)): fill map with solid earth → dig one central room → pick a wall ("pick random squares on the map until it finds a wall square adjacent … to a clear square") → decide a feature by weighted switch ("You can change the whole look of the map by weighting the probabilities of different features") → check the feature rectangle *plus a square on each side for walls* is all solid earth → add → repeat. Stairs at random empty points last.

rot.js `Digger` defaults (source: [`src/map/digger.ts`](https://raw.githubusercontent.com/ondras/rot.js/master/src/map/digger.ts)):

| Setting | Default | Note |
|---|---|---|
| `roomWidth` / `roomHeight` | [3, 9] / [3, 5] | room size ranges |
| `corridorLength` | [3, 10] | matches this repo's `MinBranchSteps`/`MaxBranchSteps` |
| `dugPercentage` | 0.2 | "we stop after this percentage of level area has been dug out" |
| `timeLimit` | 1000 ms | **determinism hazard** — a wall-clock stop; prefer step caps (`WALK-1`) |
| feature weights | room 4 : corridor 4 | 50/50 weighted pick |
| `_featureAttempts` | 20 | tries per wall before giving up on it |
| first room | center cell | `Room.createRandomCenter(floor(w/2), floor(h/2))` |
| wall picking | `RNG.getItem(arr.sort())` | "sort to make the order deterministic" — container-order discipline |

Corridors mark their ends as *priority walls* (prio 2), so digging preferentially extends corridor tips; doors are added to rooms after digging; a wall is "suitable" only if the dig direction is unambiguous (exactly one empty neighbor).

- **Pros:** connected by construction (builds only onto existing dungeon — Tyrant's reachability goal); rooms never overlap; feature weighting is a one-knob style control ("Well-ordered dungeons will have lots of regular rooms and long straight corridors. Cave complexes will tend to have jagged caverns"); rejection is cheap ("the processing time is negligible").
- **Cons:** ~87% of attempts rejected (~260 of 300, per `WALK-4`) → needs a generous attempt budget and a stall check; no winding-hall mechanism (corridors are straight 3–10 runs); stop conditions are area-share/time-based, so coverage tuning is the main knob.
- **Fit:** good fallback (§7.3, fallback A). Its `dugPercentage` 0.2 is the source for the coverage floor in §4.

### 3.4 Guided / seeded tunnelers — DungeonMaker → Cogmind

The family this repo's design belongs to. Cogmind's parameter list ([Ge 2014](https://www.gridsagegames.com/blog/2014/06/mapgen-tunneling-algorithm/)): "Width, direction, speed, chance to turn, chance to create rooms, size and shape of rooms to create, how much space to leave between self and other dungeon objects, when to quit…" — and the key idea borrowed from DungeonMaker: tunnelers **evolve their own settings as they move**, "to mix things up."

Concrete numbers and rules from the sources:

- **Widths.** DungeonMaker's standard tunnel is 3 squares wide; baby tunnelers get smaller or larger `tunnelWidth` than their parents. Demo 1: wide-first then ever-narrower. Demo 2: "first become very narrow, then wide, then narrow again. Since we can ensure that large rooms are only built adjacent to wide corridors, such a design can ensure that the largest rooms with the biggest treasure are far from the dungeon entrance." Ge on even widths: a single even-width tunneler "eventually creates more odd-width corridors … after shrinking to 1-cell wide then growing again"; he likes 2-width for maneuvering and 3-width as a standard for ranged combat.
- **Rooms/junctions/halls.** Tunnelers "dig out rooms along their edges" (hideouts, loot); junctions appear when turning or changing width; tunnelers "spill into and contribute to larger areas called 'halls'." Room placement is guarded by a padding parameter ("Increased padding … might be desirable if you don't want it to be too easy for the player to blow their way into another room"; Ge keeps padding low because terrain is destructible).
- **Seeding from exits.** The 2019 addendum: exit placement "is the absolute most important factor for balance"; exits are planned by hand (REXPaint mockups), placed far apart, and tunnelers start from them, working "backwards … until they all collide at various other points … producing circuitous routes." Optional thick-line **barriers** block tunnelers/rooms in chosen regions "increasing the circuitous nature of the local area."
- **Loops via joining.** From the comment thread: "the trick is essentially allowing tunnelers to join existing tunnelers (or even other rooms) already excavated by other tunnelers. Now you don't want it to let it get completely out of hand and become nothing but a web of connections, so you'll generally want an **adjustable chance** of whether or not a tunneler will connect (rather than stop outright, or turn in a different direction). This implies your tunnelers are going to need to **look out X cells ahead** of their current position." Room excavators are "more or less the same thing as a miner, only it digs a room instead of a tunnel" and can idle until space appears.
- **Validation.** Cogmind tests the bare layout *before* content: openness (share of occupiable cells), room-size consistency, open-area dimensions and count, hidden-corridor prevalence, entrance/exit reachability — "the map is thrown out if it doesn't fit"; "some Cogmind maps might fail dozens of times", cheaply because checks run early. Tuning happens in a separate layout program, watching ~30 minutes of previews across many maps, with visualizers for routes, room seclusion, open areas and hidden doors.
- **DungeonMaker's own caveat:** "There is a large variability in outcomes, and while in most cases the map is almost filled, sometimes the Tunnelers die out after filling only a small part of the available space. Such dungeons should usually be rejected by a playability test" — count changed squares, reject low activity, optionally wind down construction at a target size.
- **Ge's critique of plain DungeonMaker output:** "what's with all the useless and redundant corridors?" — unguided multi-tunneler maps accumulate redundant pathways; the guided seeding + join-chance discipline is what keeps them meaningful.

- **Fit:** best fit for the §12.2 requirements (winding halls between a border entrance and a far exit are exactly what seeded tunnelers are for), at the cost of more parameters to tune. On a 24×24 floor the right scale is **one spine tunneler + branch tunnelers** (not dozens), which is what the repo already runs.

### 3.5 Drunkard's walk (random-walk caves)

RogueBasin pseudocode ([page](https://www.roguebasin.com/index.php?title=Random_Walk_Cave_Generation)): all walls → pick a start cell → turn it to floor → "while insufficient cells have been turned into floor, take one step in a random direction; if the new map cell is wall, turn it into floor and increment the count."

- **Pros:** "guaranteed to produce a fully connected level, with a highly variable mix of narrow paths and open spaces"; a few lines of code.
- **Cons:** "requires that the map be dynamically resized; without such measures, levels generated in this way can run into the edges with aesthetically unsatisfactory results" (`WALK-5`). No rooms, no halls, no dead-end control. Wolverson's multi-walker variant (lifetimes, random start points) forms separate areas that must be found and removed — connectivity is no longer by construction ([depuschm summary](https://raw.githubusercontent.com/depuschm/procedural-generation-guidelines/main/general/agents.md); the primary chapter timed out when fetched). Delver's cave rooms use a walk of twice the room's tile count that "never steps the same way twice in a row" — a run-length discipline worth noting.
- **Fit:** poor for corridor floors; the repo's main walk is a *directed* cousin of this (persistence + beacon bias instead of uniform randomness), which is precisely what fixes the edge-running and roomlessness problems.

### 3.6 Diffusion-limited aggregation (DLA)

RogueBasin ([page](https://www.roguebasin.com/index.php/Diffusion-limited_aggregation)): wall grid → carve a seed cluster near center → spawn a random walker → "move the walker around until it collides with a floor tile; then carve out another floor tile where that walker was" → repeat.

- **Numbers from the page's own 24×24 JavaScript example** (same size as our floors): stop when `allocatedBlocks >= size*size/8` (12.5% of the map), per-walker corridor length cap `stepped <= 5`, eight movement directions, freeze-on-adjacency (eager freezing).
- **Pros:** "guaranteed to produce a connected map"; orthogonal-only walkers give "much 'neater' maps, and wider tunnels"; block particles (rectangles, arcs, room outlines) turn it into a rooms-and-corridors generator; speed-ups listed: eager freezing, larger seed, center-drift weighting, block particles.
- **Cons:** "Loops are quite infrequent, large loops are generally not present, and dead ends are common. There are no well-defined rooms, but a vague impression of corridors." Perimeter space is wasted unless particle count is tailored or edge checks run. Single-tile walkers are slow early ("a particle won't stop until it hits the precise spot in the centre").
- **Fit:** poor as a primary (no rooms/halls; loop-poor), but its stop conditions (share-of-map target, corridor length cap) are directly reusable — the 1/8 target and length-5 cap informed §4's coverage/branch-length reasoning.

### 3.7 Rooms-and-mazes — Nystrom

[Nystrom 2014](https://journal.stuffwithstuff.com/2014/12/21/rooms-and-mazes/) (Buck/Karcero order inverted): place random non-overlapping rooms (fixed attempt count, demo slider: 20 attempts) → fill every solid region between rooms with a maze run as a "randomized flood fill" → find **connectors** (solid tiles adjacent to two different regions) → connect regions with a **spanning tree** (pick random room as main region, open a random connector, unify, cull now-redundant connectors) → give culled connectors "a slight chance of being opened up" for **loops** (tunable) → **uncarve**: fill dead ends ("a tile that has walls on three sides") back in until none remain, chained. Buck's original order (maze first, then remove *some* dead ends — demo slider 1000 — then rank room positions by proximity to passages) is the alternative.

- **Pros:** "Every corridor is guaranteed to go somewhere interesting"; winding passages are the default; loop count is one knob; open rooms + narrow corridors both present; fully connected by construction (spanning tree). Giant demo settings: 1000 rooms, max room size 10, wiggle 50, speed 10.
- **Cons:** "It tends to produce annoyingly windy passages between rooms. You can tune that by tweaking your maze generation algorithm, but making the passageways less windy tends to make them wander to the edge of the dungeon"; odd-boundary alignment gives "an artificially aligned look"; and the final dead-end removal **conflicts with the ≥3-dead-ends requirement** unless you keep a budget (`DUNG-8` offers the alternative: "Remove dead ends, **or give them a purpose**" — our feature table is the purpose route).
- **Fit:** the strongest competitor (§6), but it inverts the repo's pipeline (rooms first, corridors derived) and would need re-tuning around dead ends. Kept as fallback B (§7.3).

### 3.8 Maze texture reference (Pullen/Buck, via depuschm)

Dead-end share of cells for perfect mazes on orthogonal grids ([Pullen, Think Labyrinth](https://www.astrolog.org/labyrnth/algrithm.htm), summarized in [depuschm](https://raw.githubusercontent.com/depuschm/procedural-generation-guidelines/main/general/agents.md)): recursive backtracker **~10%**, Wilson's/Aldous-Broder **~29%**, Kruskal **30%**, simplified Prim **32%**; binary tree and sidewinder are corner/edge-biased; Aldous-Broder ≈10× slower than the backtracker (timings: Wilson ≈48 units, Aldous-Broder ≈279, backtracker ≈27). Useful as a sanity ruler: a floor that is *mostly* dead ends is a Prim/Kruskal texture; our spine+branch design should land between the backtracker's windiness and a cul-de-sac farm.

### 3.9 Directional cave generator (RogueBasin)

[Basic directional dungeon generation](https://www.roguebasin.com/index.php/Basic_directional_dungeon_generation): knobs `length` (fixed or open-ended), `roughness` 1–100 (per row, roll ±2 excluding 0 into width, clamp ≥3), `windyness` 1–100 (roll ±2 excluding 0 into x); a `complexity` number runs the walk 1..n times so paths intersect; used by Avendesora.

- **Fit:** poor as a primary (directional cave, not rooms+corridors), but the roughness/windyness naming is a clean two-knob vocabulary for tuning hallway texture — adopted in §4's tuning notes.

### 3.10 Weighted-A* corridor digging (gamedev.SE)

The top-voted non-link answer on [gamedev.SE #2663](https://gamedev.stackexchange.com/questions/2663/what-are-some-ideal-algorithms-for-rogue-like-2d-dungeon-generation) (small_duck, score 23, CC BY-SA 3.0): place rooms, then "run a pathfinder to dig corridors (let's say, A*) in between each pair of rooms, giving a random chosen weight to existing spaces (rooms or other corridors) compared to space not yet carved (the walls). If the difference in weight is small … the algorithm will make many corridors … with many possibilities to go from a place to another. If the difference in weight is high … it will prefer going through existing rooms and corridors, making the paths more tortuous, and with fewer choices."

- **Note:** the answer gives **no concrete weight values** — anything numeric here would be ours, not the source's. §4 therefore lists the tortuousness knob as "tune by measurement" with a suggested starting ratio flagged as unsourced.
- **Fit:** medium; a good *post-spine* refinement (re-route corridors through weighted A* over the carved graph) but it replaces the walk rather than augmenting it, and 24×24 is small enough that the simple walk suffices.

## 4. Parameters for a 24×24 floor

576 cells total. "Current" = the value in `DungeonGenerator.cs` as of commit `10e081d` (POC 1 complete; the file grew 1314 → 1791 lines since the research handoff snapshot because T2.2–T2.7 landed — **constants unchanged**). "Source" gives where the number comes from; **proposed** = our derivation, to be confirmed by the batch harness.

| Parameter | Current (symbol) | Recommended start | Range to tune | Source / rationale |
|---|---|---|---|---|
| Grid | 24×24 (`DefaultWidth/Height`) | keep | spec says tunable | [game-spec §12.1–12.2](../design/game-spec.md) |
| Min main-path length | 60 cells (`MinPathCells`) | keep | 48–96 | repo plan ([poc1.md](../plans/poc1.md) T2.1: "visited count ≥ 60"); ≈10% of 576 |
| Direction persistence | 0.7 (`DirectionPersistChance`) | keep | 0.6–0.85 | spec §12.2 step 1 "~70%"; PCG blind digger's +5%/step ramp is the alternative texture (§3.1) |
| Beacon-turn bias | 0.8 (`DistanceReducingTurnChance`) | keep | 0.5–1.0 | repo v2 semantics (`PickTurn`) |
| Whole-carve attempts | 8 (`MaxCarveAttempts`) | keep | 4–12 | `DUNG-12` bounded retries; Cogmind "fail dozens of times" is the extreme end |
| Branch cadence | every 4–8 steps (`rng.NextInt(4, 9)`) | keep | 4–8 | spec §12.2 step 2 |
| Branch spawn chance | 0.5 (`BranchChance`) | keep | 0.3–0.7 | spec "*p*"; repo default |
| Branch length | 3–10 steps (`MinBranchSteps`/`MaxBranchSteps`) | keep | 3–10 | matches rot.js `corridorLength: [3, 10]`; PCG look-ahead corridors 3–7; DLA example caps runs at 5 |
| Min dead ends | 3 (`MinDeadEnds`) | keep | 3–6 | spec "multiple per floor — the ask"; `DUNG-8`/`DUNG-13` |
| Force-spawn cap | 20 counted attempts (`MaxForceSpawns`) | keep | 10–30 | repo T2.2 guard; churn protection keeps roots valid |
| Room interval | every 10–16 steps (`RoomIntervalMinSteps/MaxSteps`) | keep | 8–20 | spec §12.2 step 4; repo T2.4 |
| Room size | 3×3 (`CarveRoomBlock`) | keep 3×3; optional 5×5 far from entrance | 3×3–5×5 | spec; rot.js rooms [3,9]×[3,5]; PCG rooms 3–7; DungeonMaker demo 2 puts largest rooms far from entrance via width evolution |
| Dead-end features | 40/25/15/10/10 (`FeatureRollMax` 100; bounds 40/65/80/90) | keep | — | spec §12.2 step 3; `DUNG-8` "give dead ends a purpose" |
| **Coverage floor** | — (absent) | **0.20 of 576 ≈ 115 floor cells** | 0.15–0.30 | **proposed**: rot.js `dugPercentage` 0.2; DLA example 1/8 = 0.125 (too low for corridor floors); Green 2019's 75–95/144 ≈ 0.52–0.66 is cave-dense, wrong regime; Cogmind tests "openness" explicitly. Current pipeline estimate: spine ≥60 + ~5 branches × ~6.5 + ~4–6 rooms ≈ 120–150 cells ≈ 21–26% — consistent with 0.20 as a *floor*, not a target |
| **Join/loop chance** | — (absent) | **~0.15 per eligible tip, ≤3 loops/floor** | 0.05–0.3 | **proposed**: Ge comment 834 (adjustable join chance + X-cell look-ahead); `DUNG-7` (spanning tree + "a small, tunable share" of extras); Unexplored's average floor holds "only a couple of embedded cycles" (`DUNG-20`) |
| **Join look-ahead** | — (absent) | **3–4 cells (Chebyshev)** | 2–6 | **proposed**: Ge's "look out X cells ahead"; only connect when the straight-ish link rectangle is all wall (Tyrant's solid-earth check) |
| Validate retries | ≤3 (`MaxValidateRetries`) | keep | ≤3 | spec §12.2 step 6; comparisons: Gungeon backtracks ≤3, ToME allows 50 A*-test tries ([depuschm dungeons](https://raw.githubusercontent.com/depuschm/procedural-generation-guidelines/main/specific/dungeons/README.md)) |
| Corridor width | 1 | keep 1 for v1 | 1–2 | spec "corridor-like"; Ge: 2-width "narrow yet still leave enough room to maneuver", 3-width standard for ranged combat — Cogmind's regime, not ours |
| Tortuousness (weighted-A* knob) | — | defer | — | §3.10 gives no numbers; if ever added, tune by batch measurement (`WALK-3`) |

**Tuning loop already exists:** `src/LlmRpg.Poc1/Commands/BatchCommand.cs` (`--batch --count N`) reports dead-end min/mean/max, feature distribution vs targets within ±8 pp, SHA-256 duplicate-floor detection, validation failures and mean generation ms ([poc1.md](../plans/poc1.md) T5.3). That is exactly the "measure many maps, not a few" discipline of `WALK-3` ([depuschm](https://raw.githubusercontent.com/depuschm/procedural-generation-guidelines/main/general/agents.md)) and Ge's separate-layout-program practice — use it to confirm the two proposed values before shipping them.

**Directional texture knobs (if wanted later):** RogueBasin's `roughness`/`windyness` 1–100 vocabulary (§3.9) maps onto our persistence (0.7) and beacon-bias (0.8) pair; no new code needed to reason in those terms.

## 5. Guarantees & pitfalls

**What the recommended design guarantees, and why:**

| Guarantee | Mechanism | Source anchor |
|---|---|---|
| Entrance → exit + every dead end reachable | Spine is one self-avoiding walk; every branch root is a spine cell; rooms only widen floor; BFS `ValidateFloor` as safety net (D11: everything but `Wall` walkable) | Tyrant's "Every space must be reachable" goal; `DUNG-1` "prefer … a single random walk"; `WALK-2` |
| No cell visited twice / no self-intersection | Shared `visited` set during carve; walkability read from the visited set, never tiles | repo v2 semantics (`WalkMainPath` remarks) |
| ≥3 dead ends | Natural branches + `EnsureMinimumDeadEnds` top-up (protected Wall-only branch walks, root filter, counted attempts) after rooms churn them | spec; repo T2.2/T2.4; `DUNG-13` "validate design constraints as well as connectivity" |
| Determinism, replayability | One `SeededRng(floorSeed)` SplitMix64 stream through carve → branches → rooms → top-up in fixed phase order; `featureRng` separate; stairs drawn after all carving (U then N, draw-then-remove); per-floor seed `Mix(seed, i+1)`; step caps everywhere, no wall clock | repo determinism contract (`GenerateFloor` remarks); `WALK-1`; Cogmind's seed-divergence post-mortem below |
| Coverage | Proposed floor-share check in validation (§4) | Cogmind openness test; rot.js `dugPercentage`; `DUNG-13` |
| Loops (proposed) | Capped join pass, ≤3 per floor | Ge comment 834; `DUNG-7`; Ge pt 1 "backtracking is not fun" |

**Pitfalls, each with its source and the repo's current stance:**

1. **Time-based stops break determinism.** rot.js ships `timeLimit: 1000` ms; `WALK-1` notes "a cap in steps, unlike the time limit that rot.js's Digger also offers, gives the same map on every machine." The repo uses step caps only (`maxSteps = Width*Height`, counted force-spawns, attempt counts) — keep it that way; never add `DateTime`-based limits.
2. **Container iteration order leaks into the RNG stream.** rot.js sorts wall keys "to make the order deterministic" before picking; the repo enumerates `AllDirs` N/E/S/W and scans row-major, and documents draw order per phase. Any new pass (join, coverage) must enumerate candidates in a fixed order and document its draws — the existing contract comments (`DungeonGenerator.cs` lines ~748, ~798, ~982, ~1095, ~1325) are the template.
3. **Player-dependent re-rolls shift every later draw.** Cogmind shipped a seed-divergence bug for ~2 years: a terminal re-roll for schematics the player already owned "used up an extra random number and changed everything after it"; the fix moved all player-dependent changes into a last phase ([Ge 2018](https://www.gridsagegames.com/blog/2018/11/debugging-mapgen-seed-divergence/), summarized in [depuschm cogmind](https://raw.githubusercontent.com/depuschm/procedural-generation-guidelines/main/examples/cogmind/README.md)). **Relevance here:** `QuestBinder` (T3.3) mutates maps after generation — quest-bound placements must consume their own derived stream (or run strictly after all generation draws), exactly as `featureRng` already does.
4. **Unjoined tunnelers can miss each other.** Cogmind's multi-tunneler maps "still need a test that they met" (reachability check) — our spine design avoids the issue (branches attach to the spine by construction), but the join pass must not *break* it: a join only opens an all-wall rectangle between two already-reachable regions, so reachability is preserved.
5. **Loops can sprawl.** Ge: without an adjustable join chance you get "nothing but a web of connections"; Unexplored keeps "only a couple of embedded cycles" per floor on average. Hence the ≤3 cap and 0.15 chance in §4.
6. **Dead ends are a feature budget, not a bug — but rooms eat them.** `CarveRooms` churns dead ends by design (repo T2.4 comment), which is why `EnsureMinimumDeadEnds` runs after rooms. Nystrom's opposite choice (uncarve all dead ends) would violate §12.2; `DUNG-8`'s "give them a purpose" is the spec's own answer (40/25/15/10/10 table; Isaac puts its boss in the last dead end, which outward growth makes the farthest from start — [Boris 2020](https://www.boristhebrave.com/2020/09/12/dungeon-generation-in-binding-of-isaac/)).
7. **Edge-running.** A plain walk "can run into the edges with aesthetically unsatisfactory results" (RogueBasin random-walk page). The repo handles this with border-inward `InitialDirection`, the anti-trap filter (`HasEscape`: a candidate is dropped if its target has no unvisited neighbor besides the current cell) and the far-quadrant beacon — keep all three.
8. **"Looks good from above" is a trap.** Ge: an overview "can be misleading and is rarely something that players notice once inside"; tune via the batch harness and many-seed measurement (`WALK-3`), not screenshots.
9. **Redundant corridors.** Unguided tunneler maps accumulate "useless and redundant pathways" (Ge's DungeonMaker critique). The spine + cadence discipline plus the join cap is the mitigation; the coverage floor catches the opposite failure (DungeonMaker's "Tunnelers die out after filling only a small part").
10. **Retry exhaustion must fail loudly.** `MapGenerationException` after `MaxValidateRetries` is the `DUNG-12` pattern: bounded attempts + a defined failure, never an unbounded loop. Cogmind's "dozens of failures" is fine for a desktop load screen; the repo's 3-retry budget plus the by-construction guarantees makes exhaustion structurally unlikely (class remark, `DungeonGenerator.cs`).

## 6. Fit assessment vs. the alternatives

How the tunneler family (as recommended) compares against the other families surveyed, against the §12.2 requirements:

| Family | Representative numbers | Winding halls | ≥3 dead ends | 3×3 rooms | Coverage | Connectivity | Determinism | Verdict for 24×24 |
|---|---|---|---|---|---|---|---|---|
| **Guided spine + branches (recommended)** | persistence 0.7; cadence 4–8; length 3–10; retries 8/20/3 | ✅ by design (persistence + beacon bias) | ✅ natural + top-up | ✅ interval 10–16 | ⚠️ needs proposed floor check | ✅ by construction + BFS net | ✅ step-capped SplitMix64 | **Best fit** — the repo's design, upgraded per §7 |
| Accretion digger (Tyrant/rot.js) | ~40/300 survive; rooms [3,9]×[3,5]; corridors [3,10]; dug 0.2 | ❌ straight runs only | ⚠️ incidental | ✅ with validity checks | ⚠️ area-share stop | ✅ by construction | ⚠️ timeLimit hazard; wall-sort discipline needed | Good fallback A; more rejection tuning |
| Rooms-and-mazes (Nystrom) | 20 room attempts; spanning tree + loop chance; uncarve all | ✅ "annoyingly windy" (tunable via maze algo) | ❌ uncarving removes them (keep a budget instead) | ✅ room-first | ✅ fills all interstitial space | ✅ spanning tree | ✅ (maze algo choice affects texture) | Fallback B; conflicts with dead-end ask unless modified |
| Blind digger (PCG) | +5%/step ramps; rooms 3–7 | ✅ chaotic | ✅ but uncontrolled | ❌ overlaps allowed | ❌ corner clustering possible | ⚠️ single agent connected; multi-agent not | ✅ | Disqualified as primary; ramp idea reused for branches |
| Drunkard's walk / DLA | DLA example: 24×24, 1/8 fill, run cap 5 | ✅ cave-like | ✅ DLA "dead ends are common" | ❌ "no well-defined rooms" | ⚠️ perimeter waste | ✅ single walk / DLA connected | ✅ | Wrong content type (caves, not hallway floors) |
| BSP / Rogue-style room grid | Rogue: 9 cells, 0–3 gone, rooms 4×4..25×7, ≤2 bends, 0–4 extra links | ❌ straight corridors, "nine-ish boxes" | ⚠️ only via empty-cell junctions | ✅ rooms are the content | ✅ | ✅ spanning tree | ✅ | Wrong granularity: produces rooms, not winding halls; Rogue itself was outgrown within one generation ([Wichman 2002 quote](https://howtomakeanrpg.com/r/a/rogue-dungeon-generation.html)) |
| Room-grid growth (Isaac) | 9×8 cells; rooms `random(2)+5+level*2.6`; 50% coin; ≤1 filled neighbor rule (no loops); whole-floor retry | ❌ room-adjacent, no corridors | ✅ dead ends → special rooms | n/a (rooms are cells) | ✅ budget-driven | ✅ retry until consistent | ✅ | Wrong granularity for 24×24 (≈8×8 room cells); patterns still borrowable (`DUNG-5`: goal at farthest dead end) |
| Cyclic graph (Unexplored) | 5×5 node grid → ×2 → ×5 tiles; 24 cycle types; ~5000 rules | ✅ | ✅ explicit "add some dead ends" | ✅ room nodes | ✅ | ✅ by graph construction | ✅ | Overkill: hand-authored rule mass doesn't fit a 4-task milestone; "more interesting to generate small levels than large ones" (Dormans) |
| Cellular automata | Green 2019 CAC: 45% wall init, majority rule, >75% floor re-run, largest island kept | ✅ organic | ❌ uncontrolled | ❌ none | ⚠️ island filling | ❌ not guaranteed — needs join/fill pass | ✅ | Wrong fit: cave texture, connectivity debt; Cogmind reserves CA for cave branches only |

Bottom line: no alternative beats the guided-spine tunneler on the *combination* of requirements; the nearest competitors each fail one hard requirement (rooms-and-mazes on dead ends, Isaac on corridor texture, CA on connectivity, blind digger on overlaps/coverage). The tunneler family's real cost is parameter surface — mitigated here by the batch harness and by keeping the spec's numbers as defaults.

## 7. Recommended design

### 7.1 The algorithm (pseudocode)

Primary recommendation — "guided spine tunneler + cadence branches + capped join + coverage validation". New parts are marked **[NEW]**; everything else exists in `DungeonGenerator.cs` and stays as-is.

```
GenerateFloor(floorIndex, floorCount, w=24, h=24, floorSeed, theme, level, featureRng):
    mainRng  = SeededRng(floorSeed)                    # ONE continued stream, phase order fixed
    grid     = Grid(w, h)  (all Wall)

    # --- phase 1: spine tunneler (existing: CarveMainPathWithOrder) ---
    entrance = seeded border cell (top row, bottom row, then side columns — fixed scan order)
    beacon   = seeded cell in the quadrant farthest from entrance
    bestPath = null
    for attempt in 0..MaxCarveAttempts(8):
        path = WalkMainPath(entrance, beacon, rngFor(attempt))
            # per step: candidates = in-bounds unvisited neighbors, N/E/S/W order
            #           anti-trap filter (target must keep an unvisited escape)
            #           persist current dir with prob 0.7; else turn:
            #             prob 0.8 → distance-reducing-toward-beacon pick, else uniform
            #           stop when fully stuck; hard cap w*h steps
        if len(path) >= MinPathCells(60): bestPath = path; break
        else remember longest (ties → lowest attempt index)
    paint bestPath as Floor; exit = beacon-if-visited, else seeded far-quadrant path cell,
                                     else farthest path cell        # SelectExit fallbacks

    # --- phase 2: branch tunnelers (existing: CarveBranches) ---
    visited = set(bestPath)
    threshold = rng.NextInt(4, 9)                       # cadence 4–8 steps
    for each path cell after the entrance:
        stepsSinceBranch++
        on cadence hit: redraw threshold first, then roll Chance(BranchChance=0.5)   # draw order!
            root = current cell (churn protection: never adjacent to an existing dead end)
            dir  = seeded, not the reverse of entry
            walk rng.NextInt(3, 11) steps, no revisits, paint Floor
    deadEnds = degree-1 walkable cells (excl. entrance/exit)
    while len(deadEnds) < MinDeadEnds(3) and countedForceSpawns < 20:
        root = rng.Pick(valid floor roots); walk 3–10 steps; recount   # one draw per attempt

    # --- phase 3: dead-end features (existing: PlaceDeadEndFeatures; featureRng ONLY) ---
    per dead end: roll = featureRng.NextInt(0, 100)
        [0,40) monster · [40,65) chest · [65,80) locked door · [80,90) teleport · [90,100) decor
        + category-specific draw(s) in documented order

    # --- phase 4: rooms (existing: CarveRooms) ---
    every rng.NextInt(10, 17) path steps: carve 3×3 block centered on the path cell
        (Wall → Floor only; feature tiles and visited set untouched)
    EnsureMinimumDeadEnds(...)                          # post-room top-up, protected walks

    # --- phase 5: [NEW] capped join pass (loops) ---
    tips  = branch-end cells + room-edge cells, in fixed enumeration order
    spine = bestPath cells
    loopsAdded = 0
    for tip in tips:
        if loopsAdded >= 3: break
        if not rng.Chance(JoinChance=0.15): continue
        target = nearest spine/branch cell within Chebyshev look-ahead 3..4 that is
                 NOT adjacent to tip already
        linkRect = all cells between tip and target (Manhattan L-path, fixed order)
        if every cell of linkRect is Wall:
            paint linkRect Floor; loopsAdded++
        # else: skip — no retry, no re-roll (keeps the draw sequence stable)

    # --- phase 6: special tiles (existing) ---
    paint E at entrance, X at exit; stairs U (floorIndex>0) then N (floorIndex<floorCount-1)
        each = ONE NextInt index draw over candidate path cells, draw-then-remove

    return FloorFile(...)

GenerateFloorWithRetry: on ValidateFloor failure → regenerate with Mix-derived sub-seed,
    up to MaxValidateRetries(3), else throw MapGenerationException.

ValidateFloor(floor, root):                            # [UPDATED] existing BFS + [NEW] coverage
    BFS walkable cells (D11: everything but Wall) from root (E-rule cell)
    assert: exit reached; every dead end reached; every feature tile reached   # existing
    [NEW] floorCount = count of non-Wall cells
    [NEW] if floorCount < CoverageFloor * w * h  (0.20 * 576 ≈ 115): return false
```

Determinism notes for the new pass: enumerate `tips` in a fixed order (branch ends in spawn order, then room centers in carve order); the join roll happens **once per tip** (a skipped join still consumes exactly one `Chance` draw — document it in the contract comment, matching the existing "no rng draws" / "one draw per attempt" annotations); the link rectangle is scanned in a fixed N/E/S/W-ordered L-path; no retries inside the pass.

### 7.2 What each addition buys, per source

1. **Join pass (loops).** Ge pt 1: loops mean "more than one path forward"; forced backtracking "is not fun". Ge comment 834 gives the exact recipe (adjustable join chance + look-ahead X cells, don't let it become "a web of connections"). `DUNG-7`: spanning tree + "a small, tunable share of the remaining connections". Unexplored keeps the count low ("a couple of embedded cycles" per floor average, `DUNG-20`). The ≤3 cap on 576 cells keeps the floor a near-tree with a few shortcuts — matching Cogmind's philosophy that hidden corridors are the *only* direct room-to-room links, i.e. loops should be rare and meaningful.
2. **Coverage floor.** Cogmind tests openness on every layout and throws out failures (dozens are cheap because tests run before content). DungeonMaker warns tunnelers can "die out after filling only a small part" and says to reject by activity count. rot.js's `dugPercentage: 0.2` is the closest shipped number to our regime; DLA's 1/8 is cave-regime. The current pipeline's expected ~21–26% occupancy (§4 arithmetic) makes 0.20 a *floor that the happy path already clears*, so it only fires on degenerate seeds — which is exactly when you want the derived-seed retry.
3. **Parameter-evolving branch tunnelers (post-v1, optional).** DungeonMaker demo 2 (narrow → wide → narrow; large rooms only beside wide corridors, keeping them far from the entrance) and Cogmind's "tunnelers … evolve over time to 'mix things up'" justify letting a branch's parameters drift with its step count — e.g. branch length 3–10 already varies run lengths; a later knob could widen corridors to 2 cells in the far quadrant or allow a 5×5 room block there. Deliberately **not** in v1: it adds width-handling code (Ge's even/odd-width wrangling) for cosmetic gain on a 24×24 floor.

### 7.3 Fallbacks (if the spine approach is ever replaced)

**Fallback A — accretion digger (Tyrant/rot.js), step-capped.** Keep the wall-list discipline, drop the time limit:

```
fill grid with Wall; dig one 3×3 room at center (first room, rot.js _firstRoom)
walls = {}                       # fixed-order container (sorted keys or scan order)
for step in 0..StepCap(≈600):    # step cap, NOT timeLimit — determinism (WALK-1)
    wall = pick from walls (priority-2 corridor-end walls first; fixed-order pick)
    dir  = unique dig direction (exactly one empty neighbor, else skip wall)
    for attempt in 0..20:        # rot.js _featureAttempts
        feature = weighted pick room(4)/corridor(4)
        if isValid(feature at wall+dir):   # feature rect + 1-cell margin all Wall,
            dig it; corridors mark priority walls; break    # 1-cell border stays Wall
    if dug/area >= 0.20 and no priority walls: break       # rot.js dugPercentage stop
add doors to rooms (rooms surrounded by wall get exactly one door per open side)
```

Pros: connected by construction, zero room overlap, one weight knob for style. Cons: ~87% rejection means the step cap must be generous; winding halls need the corridor-length distribution widened (e.g. [3,10] → occasional 12–15) or a post-pass; dead ends are incidental — run the `MinDeadEnds` top-up as in phase 2. Coverage stop at 0.20 mirrors rot.js.

**Fallback B — rooms-and-mazes with a dead-end budget (Nystrom).** Place ~6–10 non-overlapping odd-sized rooms (fixed attempt count, e.g. 20 per room, Angband-style discard); flood-fill mazes into every solid region between them (recursive-backtracker maze — ~10% dead-end texture per §3.8); connect regions by spanning tree over connector tiles, then open a tunable share (≈10–20%) of culled connectors as loops; **instead of uncarving all dead ends, uncarve down to a budget**: keep `MinDeadEnds`=3 tips (the ones nearest room edges make the best feature spots — `DUNG-8` purpose rule), fill the rest. Cons: more moving parts (regions, connectors, maze algorithm choice), the "annoyingly windy" default needs the maze-algorithm knob, and odd-alignment look. Only worth it if the spine floors ever feel too corridor-only.

### 7.4 Requirement-by-requirement satisfaction

| §12.2 requirement | How the recommended design satisfies it | Source |
|---|---|---|
| 1. Main path: random walk from entrance toward exit region, direction persists ~70%, 90° turns, corridor-like, never revisits | `WalkMainPath`: `DirectionPersistChance` 0.7; turn bias 0.8 toward far-quadrant beacon; anti-trap filter; visited-set self-avoidance; `MinPathCells` 60 with 8 attempts | spec §12.2 step 1; repo T2.1 |
| 2. Branches every 4–8 steps with probability *p*, terminating in dead ends (multiple per floor) | `CarveBranches`: cadence `NextInt(4,9)`, `BranchChance` 0.5, length 3–10, churn protection, force-spawn top-up to `MinDeadEnds` 3 (cap 20) | spec §12.2 step 2; rot.js corridor [3,10] |
| 3. Dead-end features: monster 40% · chest 25% · locked door 15% · teleport 10% · decor 10% | `PlaceDeadEndFeatures` roll bounds 40/65/80/90 over `NextInt(0,100)`, `featureRng`-only stream; batch harness verifies ±8 pp | spec §12.2 step 3; `DUNG-8` |
| 4. Rooms: walk clears a 3×3 room at intervals | `CarveRooms` every `NextInt(10,17)` steps, `CarveRoomBlock` Wall→Floor 3×3; post-room `EnsureMinimumDeadEnds` repairs churn | spec §12.2 step 4; DungeonMaker room-along-tunnels |
| 5. Stairs: down on floors <N, up on floors >1, entrance on floor 1 | `GenerateFloor` phase 6: E fixed; U/N per floor-index rules; seeded-random path cells, U drawn before N, draw-then-remove distinctness | spec §12.2 step 5; repo T2.5 |
| 6. Validation: BFS from entrance reaches exit + every dead end; retry ≤3 | `ValidateFloor` (D11 walkability) + `GenerateFloorWithRetry` (`MaxValidateRetries` 3, then `MapGenerationException`); **proposed addition:** coverage floor check in the same pass | spec §12.2 step 6; `DUNG-12`/`DUNG-13`; Cogmind openness test |
| Winding-hallway character | Persistence 0.7 + beacon bias + branch cadence; join pass adds shortcuts without deleting windiness; tune roughness/windyness-style via batch harness | §3.4, §3.9; Ge pt 1 |
| Coverage / "not too sparse" | Proposed `CoverageFloor` 0.20 (≈115 of 576 cells) checked in validation; current pipeline expected ~21–26% | §4; rot.js 0.2; DLA 1/8 |
| Connectivity preferred by construction | Spine + attached branches = connected by construction; BFS retained as safety net, not as the primary mechanism | `DUNG-1`; `WALK-2`; Tyrant goal |
| Determinism / replayability | SplitMix64 `SeededRng`; `Mix(seed, i+1)` floor seeds; `featureRng = Mix(floorSeed, 7777)`; documented draw order per phase; step caps only; maps saved as files, never regenerated | repo contract; `WALK-1`; Cogmind seed-divergence lesson (§5.3) |
| Entrance on border / exit in far quadrant | `PickEntrance` border scan (top row, bottom row, then sides, fixed order); `FarthestQuadrant` + `SelectExit` fallback chain (beacon → far-quadrant path cell → farthest path cell) | repo T2.1; Ge 2019 "exits intentionally placed far away"; `DUNG-5` |

### 7.5 Mapping to the current code (what changes, what doesn't)

State note: `DungeonGenerator.cs` is 1791 lines at commit `10e081d` (the research handoff recorded 1314 — POC 1's T2.2–T2.7 landed in between); every constant cited above was re-verified against the current file. **This report modifies no code** — the table is the implementation brief for whoever picks this up:

| Recommendation | Existing symbol(s) | Change |
|---|---|---|
| Spine walk, branches, rooms, features, stairs, retries | `CarveMainPathWithOrder`, `WalkMainPath`, `PickTurn`, `SelectExit`, `CarveBranches`, `CarveRooms`, `CarveRoomBlock`, `EnsureMinimumDeadEnds`, `PlaceDeadEndFeatures`, `PaintRandomStair`, `GenerateFloorWithRetry`, `Generate` | **none** — keep as-is |
| Join pass (§7.1 phase 5) | new method, called between `EnsureMinimumDeadEnds` and E/X painting in `GenerateFloor`; uses `Grid.Set`, `Grid.Neighbors4`, existing `Point`/`Dir` helpers; consumes `mainRng` (documented draw order appended to the determinism contract at `GenerateFloor` remarks) | **new** (~40 lines + contract comment) |
| Coverage floor | `ValidateFloor` (add floor-count check); new `internal const double CoverageFloor = 0.20` beside the other tunables | **small edit** |
| `MinDeadEnds`/feature constants | unchanged | none |
| QuestBinder isolation | `QuestBinder` (T3.3) must keep using its own derived stream / run after generation draws | watch-item (§5.3) |
| Tuning | `BatchCommand` stats already cover dead ends, feature %, duplicates, failures; add coverage + loop-count columns when the join pass lands | harness extension |

## 8. Sources

All fetched/re-verified 2026-12-20/21 for this report; PDFs extracted to `/tmp/opencode/tunneler-research/` (`pcg-ch3.txt`, `green2019.txt`, `se2663_answers.json`).

1. Ge (Kyzrati), **Mapgen: Tunneling Algorithm**, Grid Sage Games blog, 2014-06-20 — tunneler parameter list, width/junction/hall behavior, DungeonMaker credit, join-chance + look-ahead recipe (comments 206/834). <https://www.gridsagegames.com/blog/2014/06/mapgen-tunneling-algorithm/>
2. Ge, **Procedural Map Generation** (series pt 1), 2014-06-13 — loops vs backtracking, dead ends need treasure, post-generation connectivity testing. <https://www.gridsagegames.com/blog/2014/06/procedural-map-generation/>
3. Ge, **Roguelike Level Design Addendum: Procedural Layouts**, 2019-03-06 — exit placement first, seeded tunnelers digging "until they meet", barriers, openness/reachability tests, throw-out-and-retry practice, layout visualizers. <https://www.gridsagegames.com/blog/2019/03/roguelike-level-design-addendum-procedural-layouts/>
4. Ge, **Debugging Mapgen Seed Divergence**, 2018-11 — player-dependent re-rolls shifting the RNG stream; three-phase generation. <https://www.gridsagegames.com/blog/2018/11/debugging-mapgen-seed-divergence/> (summarized via [13])
5. Henningsen, **DungeonMaker 2.0 manual — Tunneler demos**, 2002 — `tunnelWidth` parent/child semantics, 3-wide standard, rooms/anterooms, treasure-in-largest-room rule, narrow→wide→narrow demo, low-activity rejection advice. <https://dungeonmaker.sourceforge.net/DM2_Manual/manual3.html> (index: <https://dungeonmaker.sourceforge.net/DM2_Manual/index.html>)
6. Shaker, Liapis, Togelius, Lopes, Bidarra, **Procedural Content Generation in Games**, ch. 3 "Constructive generation methods for dungeons and levels", 2016 — blind + look-ahead digger pseudocode verbatim, 5% ramps, rooms 3–7, no-guarantee and parameter-sensitivity warnings. <https://www.pcgbook.com/chapter03.pdf> (local extract: `pcg-ch3.txt`, lines 330–459)
7. Anderson, **Dungeon-Building Algorithm** (Tyrant), RogueBasin — accretion digger loop, "every space must be reachable", ~40/300 acceptance, wall-margin solid-earth check, feature weighting. <https://www.roguebasin.com/index.php/Dungeon-Building_Algorithm>
8. Ondras et al., **rot.js `Digger` source** — defaults (room [3,9]×[3,5], corridor [3,10], dugPercentage 0.2, timeLimit 1000 ms, featureAttempts 20, weights 4:4), priority walls, sorted-wall determinism comment, Tyrant attribution. <https://raw.githubusercontent.com/ondras/rot.js/master/src/map/digger.ts>
9. RogueBasin, **Random Walk Cave Generation** — pseudocode, single-walk connectivity guarantee, edge-running caveat. <https://www.roguebasin.com/index.php?title=Random_Walk_Cave_Generation>
10. RogueBasin, **Diffusion-limited aggregation** — DLA loop, 24×24 JS example (1/8 fill stop, `stepped<=5`, 8 dirs), orthogonal-vs-diagonal texture, loop/dead-end/roomlessness properties, speed-ups, block aggregation. <https://www.roguebasin.com/index.php/Diffusion-limited_aggregation>
11. RogueBasin, **Basic directional dungeon generation** — length/roughness/windyness knobs (1–100, ±2 jitter excluding 0), complexity runs, Avendesora usage. <https://www.roguebasin.com/index.php/Basic_directional_dungeon_generation>
12. Nystrom, **Rooms and Mazes: A Procedural Dungeon Generator**, 2014-12-21 — rooms→mazes→connectors→spanning tree→loop chance→uncarve pipeline, 20-attempt room placement, windy-passage caveat, giant-demo settings. <https://journal.stuffwithstuff.com/2014/12/21/rooms-and-mazes/>
13. depuschm, **procedural-generation-guidelines** — `general/agents.md` (maze dead-end percentages via Pullen, Tyrant 40/300, `WALK-1`..`WALK-10` rules incl. step-caps-vs-time-limit and per-agent streams), `specific/dungeons/README.md` (`DUNG-1`..`DUNG-25`, BoI/Rogue/Brogue/Delver/ToME/Gungeon numbers), `examples/cogmind/README.md` (full Cogmind pipeline, seed-divergence lesson, tuning practice). <https://raw.githubusercontent.com/depuschm/procedural-generation-guidelines/main/general/agents.md> · <https://raw.githubusercontent.com/depuschm/procedural-generation-guidelines/main/specific/dungeons/README.md> · <https://raw.githubusercontent.com/depuschm/procedural-generation-guidelines/main/examples/cogmind/README.md>
14. Pullen, **Think Labyrinth: Maze Algorithms** — dead-end shares (backtracker ~10%, Wilson/Aldous-Broder ~29%, Kruskal 30%, Prim 32%), bias and timing notes. <https://www.astrolog.org/labyrnth/algrithm.htm> (via [13]; primary not re-fetched this session)
15. Schuller, **How did Rogue generate its random dungeons?**, howtomakeanrpg.com — 3×3 cell grid, `rnd(4)` gone-cells, room sizes 4×4..cell−1, gutters, spanning tree + `random(0,5)` extra links, ≤2 bends, door rule, property list, Wichman 2002 quote. <https://howtomakeanrpg.com/r/a/rogue-dungeon-generation.html>
16. small_duck, answer to **gamedev.SE #2663** (score 23, CC BY-SA 3.0) — weighted-A* corridor digging; existing-space vs rock weight difference as the tortuousness knob (no numeric values given). <https://gamedev.stackexchange.com/questions/2663/what-are-some-ideal-algorithms-for-rogue-like-2d-dungeon-generation> (API dump: `se2663_answers.json`)
17. Green, Khalifa, Alsoughayer, **Two-step Constructive Approaches for Dungeon Generation** (FDG 2019) — MD2 10×20 grid; agent creator (+5%/step ramp, 75–95 tile floor target); CA creator (45% wall init, majority rule, 75% re-run, largest-island rule); constraint creator (8–16 rooms, 4–6×4–8, ≤100 separation iterations); furnisher constraint tables (entrance ≤8 tiles from path end, exit ≤5 from opposite end, treasure ≥2-wall surround preferring 3, chests ≥3 wall neighbors, traps on shortest path). <https://antoniosliapis.com/papers/two_step_constructive_approaches_for_dungeon_generation.pdf> (local extract: `green2019.txt`)
18. Boris the Brave, **Dungeon Generation in Binding of Isaac**, 2020-09-12 — 9×8 grid, room count `random(2)+5+level*2.6`, 50% coin, ≤1-filled-neighbor rule, dead ends → end rooms, boss = last (farthest) dead end, consistency retry, secret-room 300/600 attempt loosening, Rebirth large rooms (11 shapes, 95% pool removal). <https://www.boristhebrave.com/2020/09/12/dungeon-generation-in-binding-of-isaac/>
19. Boris the Brave, **Dungeon Generation in Unexplored**, 2021-04-10 — 5×5 node grid, cyclic generation (24 cycle types), ×2/×5 grid expansion, ~5000 rules, Dormans "small levels" quote. <https://www.boristhebrave.com/2021/04/10/dungeon-generation-in-unexplored/>
20. Viana & dos Santos, **Procedural Dungeon Generation: A Survey**, J. on Interactive Systems 12(1) 2021, 83–101, DOI 10.5753/jis.2021.999 — field landscape; 3D/barrier/mixed-initiative gaps. <https://journals-sol.sbc.org.br/index.php/jis/article/view/999> (PDF link on the landing page returned HTML when fetched; cite the landing page)
21. Kazemi, **Spelunky Generator Lessons** — 4×4 room grid solution path (roll 1–5 left/right/down; edge drop 1-in-3), via [13]. <https://tinysubversions.com/spelunkyGen/>
22. Repo (read-only, for symbol/parameter accuracy): `docs/design/game-spec.md` §12.1–12.8 (requirements), `docs/plans/poc1.md` (T2.1–T2.7, T5.3 batch harness, tunables list), `src/LlmRpg.Core/Dungeons/DungeonGenerator.cs` (1791 lines @ `10e081d`), `src/LlmRpg.Core/Dungeons/Grid.cs`, `src/LlmRpg.Core/Dungeons/TileCode.cs`, `src/LlmRpg.Core/Rng/SeededRng.cs`, `src/LlmRpg.Poc1/Commands/BatchCommand.cs`.

**Not captured (blocked at fetch time):** Wolverson's *Drunkard's Walk Maps* chapter (`bfnightly.bracketproductions.com/chapter_28.html` — timed out; cited via [13]'s summary), the Viana survey PDF body (landing page cited instead), and the ACM hybrid-roguelike paper `10.1145/3402942.3402945` (search-snippet only; not load-bearing for any claim above).
