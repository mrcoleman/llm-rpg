# themes/ — data-driven theme packs

Each directory under `themes/` is a self-contained theme pack: a manifest,
its asset lists, its generated-art ledger and its `assets/` tree. The game
discovers built-in packs here and user-installed packs under
`<save-root>/themes/` (override with `LLMRPG_THEMES_DIR`), and lets the player
pick a pack by its manifest display `name` when creating a campaign.

## Built-in packs

| Pack id | UI name (manifest `name`) | Notes |
|---|---|---|
| `high_fantasy` | High Fantasy | Original Valoria content (`crypt` / `ember` / `frost`) plus nine expanded themes (sunken keep, verdant ruins, storm spire, goblin warrens, spider hollow, barrow deeps, dragonspire lair, tidebound grotto, gilded sanctum); backwards-compatible default |
| `anime_jrpg` | Anime Dungeon Crawl | Starfall academy realm; twelve themes across crystal vale, sky ruins, clockwork keep, void rift, academy vaults, sunken/ember/glacier shrines, sakura hollow, mirror labyrinth, astral library and masquerade carnival |
| `gothic` | Gothic | Duskhollow and its crypt variations; twelve themes across forgotten/drowned crypts, ashen cathedral, blood mire, plague ward, ossuary abbey, hollow manor, iron vaults, gallows hill, forbidden archive, rotwood chapel and frozen reliquary |

## Pack layout

```
themes/<pack_id>/
  manifest.json          # the pack manifest (required; legacy theme.json accepted)
  asset-list.json        # generated: every required asset slot + generation prompt
  asset-manifest.json    # generated: manifest-covered subset (the 14-kind asset contract)
  generated-assets.json  # generated-art ledger (path, model, prompt, size, mode, timing)
  assets/
    ui/                  # card border, border pieces, class backdrops
    themes/<theme_id>/   # single-tileset path: wall_01.png, floor_01.png,
                         #   ceiling_01.png, door_01.png, decor_01..03.png,
                         #   ambience.wav, music.wav
                         # multi-tileset path: tilesets/<tileset_id>/{wall,floor,
                         #   ceiling,door}_01.png, decor_*, audio
                         # optional variants: <role>_02.png, <role>_03.png, ...
    monsters/<art_key>.png
    bosses/<boss_art_key>.png
    portraits/npc/<npc_id>.png
    portraits/characters/<race>_<base_class>.png
    castles/<castle_id>/...png|wav
    town/town_backdrop.png
    town/locations/*.png
```

## manifest.json

Top-level fields (snake_case JSON):

- `schema_version`: 1
- `id`: snake_case pack id (directory name)
- `name`: **UI display name** shown in the New Campaign picker (e.g. `Anime Dungeon Crawl`)
- `description`: theme summary shown in listings/show
- `version`, `author`
- `art_style`: `{ "description": "...", "prefix": "...", "negative": "...",
  "surface_style": "..." }` — human art-style description plus the prompt
  prefix/negative for scene/illustration assets; `description` is embedded in
  each illustration prompt as the `Art style:` clause (no reference images are
  used). Optional `surface_style` is the neutral material-only style sentence
  for wall/floor/ceiling/door/hazard surface textures; surface prompts use
  natural-language `Subject:` / `Style:` framing and omit scene/lighting
  scenery wording. Optional `tileset_prefix` remains accepted for legacy
  packs.
- `town`: `{ name, tagline, locations[8] }` where each location has stable
  `role` (`guild`, `blacksmith`, `apothecary`, `inn`, `cathedral`, `castle`,
  `labyrinth`, `tavern`), `label`, `flavor`, `art`
- `races`: `[{ id, name, modifiers{str,vit,int,wis,agi,luc} }]`
- `classes`: full class tree (base/branch/elite, skill refs, base HP/TP)
- `abilities`: full combat ability table referenced by class skills
- `items`: item catalog; `consumable_effects`; `blacksmith_recipes`. Each
  equipment item (`weapon`/`shield`/`head`/`armor`/`accessory`) declares a
  non-empty `classes` list of valid class ids from that pack's class tree
  (multiple classes allowed — e.g. a staff for mages and priests, shared
  generic gear usable by all classes, and single-class signature gear);
  gear spans tiers `T1`–`T5` and tier prices follow the exponential curve
  `value(T) = round(value(T1) × e^(k·(T−1)))` with `e^k = 1.7`
  (≈ +70% per tier, within the 60%–120% band) per slot.
- `dungeon_themes`: **ordered list** (any count, >3 supported). A theme has a
  `family` (grouping variations such as multiple crypt themes), `tilesets`
  (one or more ordered tileset sections; each may carry
  `surface_materials: { wall, floor, ceiling }` material-only texture
  descriptions), `item_pool`, `gear_pools`, bands ×
  parties × species, `story_role`, `description`, `elemental_hook` and an
  optional `impassable_floors` list (`"water"`, `"sewage"`, `"pit"`,
  `"lava"`, `"mire"`, `"void"` — the theme-appropriate blocking floor hazards
  the generator may place in room pockets; omitted keeps legacy floors
  hazard-free). Each declared hazard gets a theme-level seamless floor
  texture slot at `themes/{theme}/{hazard}_01.png` (for example
  `themes/drowned_crypt/water_01.png`, `themes/ashen_cathedral/lava_01.png`),
  emitted by the asset planner into `asset-list.json` /
  `asset-manifest.json` for the theme CLI's `generate` command. Absent
  textures fall back to the renderer's procedural hazard floor palette. Each
  tileset has `id`, `name`, `description`, `weight` (≥1) and optional
  individual texture declarations `walls`, `floors`, `ceilings`, `doors`:
  each accepts an explicit path array (e.g.
  `["themes/crypt/wall_01.png", "themes/crypt/wall_02.png"]`), a count
  integer (generates default `_01.._NN` paths), a single path string, or may
  be omitted for the default `_01.png` variant. Default convention is
  `themes/{theme}/{role}_01.png` for a single-tileset theme and
  `themes/{theme}/tilesets/{tileset_id}/{role}_01.png` for a multi-tileset
  theme (`role` = `wall`, `floor`, `ceiling`, `door`). Example tileset with
  two wall variants, two floor variants, one ceiling and one door:

  ```json
  {
    "id": "crypt_hall",
    "name": "Crypt Halls",
    "description": "Wet stone crypt corridors.",
    "weight": 2,
    "walls": [
      "themes/forgotten_crypt/tilesets/crypt_hall/wall_01.png",
      "themes/forgotten_crypt/tilesets/crypt_hall/wall_02.png"
    ],
    "floors": 2,
    "ceilings": 1,
    "doors": 1
  }
  ```
- `bestiary`: species id → `art_key`
- `bosses`: boss entries per theme (minions, loot, shards, art key)
- `npcs`: canonical roster ids (`guildmaster`, `innkeeper`, `inn_patron`,
  `barkeep`, `drunkard`, `veteran_patron`, `priest`, `castle_ruler`,
  `castle_warden`, `castle_sage`) with themed names/roles/personas
- `castles`: castle variants (`has_art` marks manifest-shippable packs)
- `side_quests`: 1–4 flag side quests seeded into new campaigns
- `story`: campaign theme, chapter guidance, name/title/flag word pools,
  stub-arc sentence templates, epilogue fallback

## Multi-tileset dungeon themes

A theme's `tilesets` is an ordered list; each entry has `id`, `name`,
`description`, `weight` (≥ 1) and individual surface textures (`walls`,
`floors`, `ceilings`, `doors`; see above). The generator partitions
walkable cells deterministically into weighted nearest-seed regions using a
derived RNG stream (existing carving output is untouched) and stores the
per-cell assignment as `tileset_cells` on the floor JSON (base36 rows;
omitted for single-tileset themes so legacy maps stay byte-identical). The
renderer selects the tileset's wall/floor/ceiling/door textures per cell and
picks a deterministic texture variant per world cell when a role has more
than one. Example (`gothic` → `drowned_crypt`) mixes `flooded_tombs`,
`sewer_channels`, and the mixed `sewer_crypt` section where sewer channels
run through crypt stone.

Namespace the sections cleanly: the old 2×2 `tileset.png` atlases and the
`art` field are retired; list individual textures through `walls` /
`floors` / `ceilings` / `doors` instead (a non-null legacy `art` is rejected
by validation).

## CLI (`src/LlmRpg.ThemeCli`)

```bash
# list installed packs (UI name from manifest)
dotnet run --project src/LlmRpg.ThemeCli -c Release -- list
dotnet run --project src/LlmRpg.ThemeCli -c Release -- show gothic
dotnet run --project src/LlmRpg.ThemeCli -c Release -- validate gothic --strict
dotnet run --project src/LlmRpg.ThemeCli -c Release -- assets gothic --missing

# write asset-list.json + asset-manifest.json from the pack data
dotnet run --project src/LlmRpg.ThemeCli -c Release -- reindex gothic

# generate missing art (restart-safe: existing files are skipped; continue on errors)
dotnet run --project src/LlmRpg.ThemeCli -c Release -- generate gothic
dotnet run --project src/LlmRpg.ThemeCli -c Release -- generate gothic --category ui --only ui/card_border --force
dotnet run --project src/LlmRpg.ThemeCli -c Release -- generate gothic --kind tileset --limit 1
dotnet run --project src/LlmRpg.ThemeCli -c Release -- generate gothic --with-audio
dotnet run --project src/LlmRpg.ThemeCli -c Release -- generate gothic --force --only sewer_crypt

# new pack scaffold / install / uninstall
dotnet run --project src/LlmRpg.ThemeCli -c Release -- scaffold my_pack --name "My Pack" --from high_fantasy
dotnet run --project src/LlmRpg.ThemeCli -c Release -- install ./my_pack
dotnet run --project src/LlmRpg.ThemeCli -c Release -- uninstall my_pack
```

`generate` skips any target file that already exists by default and continues
to the next item (`--force` overwrites). Failed requests are reported and do
not stop the run; rerun the same command to resume. Image generation calls an
OpenAI-compatible `/images/generations` endpoint (default env
`LLMRPG_IMAGE_ENDPOINT`). Model routing is split by alpha requirement: assets
with `requires_alpha: true` (portraits, monsters, bosses, decor, POI markers,
borders) use `qwen-image` via `--alpha-model` / `LLMRPG_ALPHA_IMAGE_MODEL`;
opaque surfaces and scenery (tilesets, hazard floors, backdrops, doors, town
art) use `moss-sycl` via `--model` / `LLMRPG_IMAGE_MODEL`. `--with-audio`
writes valid silent WAV placeholders for missing audio slots; generated
assets are tracked in `generated-assets.json` with the model actually used.

Install location: `<save-root>/themes/<pack_id>/` (default
`~/.local/share/llm-rpg/themes/`, override with `--data-root <dir>` or
`LLMRPG_THEMES_DIR`). Installing a `.zip` or directory validates the manifest
before copying.

## Asset generation prompts

Illustration slots are generated from `asset-list.json` / the planner prompt:
`<art_style.prefix> <subject>. Art style: <art_style.description> <negative>`.
Tileset surface slots (`kind: tileset`, `surface_role`: wall/floor/ceiling/
door/hazard) instead use compact material-only `Subject:` / `Style:` prompts
built from `<art_style.surface_style>` plus the tileset's `surface_materials`
for the requested role. No reference images are attached; generation posts
text prompts to `/images/generations`. Alpha-required slots (borders, decor,
monsters, bosses, portraits) use Qwen-Image-2.1 RGBA prompts and the CLI
validates the transparent alpha output (retrying on opaque results) and saves
RGBA PNGs; opaque slots route to `moss-sycl` (verified 2026-12-30: returns RGB
PNGs, ~133 s per 512×512; a transparent-background prompt still returned RGB
with no alpha channel, so alpha slots stay on `qwen-image`).

Surface textures are generated as individual 1024×1024 requests and
box-downsampled to 512×512 — one PNG per `<role>_NN.png` path, no atlas
composition. The CLI applies no edge correction; seamlessness is left to the
`moss-sycl` generation itself. Multiple
variants per role are additional paths in the tileset manifest (or a count),
and the renderer selects a deterministic variant per world cell. Each
generated entry is recorded in `generated-assets.json` with its
`surface_role`.

The card-border pieces under `ui/card_border/` are not generated by separate
image calls: `generate` slices them deterministically from the generated
`ui/card_border.png` (`top_left`, `top_right`, `bottom_left`, `bottom_right`,
`edge_top`, `edge_bottom`, `edge_left`, `edge_right`, `top_flourish`). The
border prompt instructs that the straight non-corner edge sections be
uniform, repeating strips that tile seamlessly along each side without visible
seams, with unique flourishes reserved for the corners and top-center.
