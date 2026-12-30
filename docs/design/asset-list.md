> **Update (theme packs):** assets now live per pack under
> `themes/<pack_id>/assets/`; the authoritative required-asset list for each
> pack is its generated `asset-list.json` + `manifest.json`, produced and
> consumed by the CLI (`src/LlmRpg.ThemeCli`, docs in `themes/README.md`).
> Paths below that start with `themes/`, `ui/`, `portraits/`, `town/`, etc.
> are pack-relative under `assets/`.

# Asset list — theme packs + layered portrait cards

**Status:** living checklist (started 2026-12-26) · **Model:** owner-hosted
qwen-image 2.1, model id `qwen-image` (`POST /v1/images/generations`, serial
one-in-flight) · **Ledger:** every generated file is tracked in
[`../../assets/generated-assets.json`](../../assets/generated-assets.json)
(path, kind, model, prompt, size, mode/alpha, transparent fraction, time).

The existing committed asset inventory stays pinned by
[`../../assets/asset-manifest.json`](../../assets/asset-manifest.json) (116
entries: 106 PNG + 10 WAV). This document is the working list for **new**
generation: the layered hero-card art and the per-theme pack checklist.

---

## 1. Layered hero-card system (town hub + combat)

Hero cards composite three layers, bottom → top:

| Layer | Asset | Path | Count | Format |
|---|---|---|---|---|
| 1 (bottom) | Class backdrop | `ui/class_backdrops/{fighter,mage,acolyte,rogue}.png` | 4 | PNG (RGB/RGBA), 512×512 |
| 2 (middle) | Styled card border source | `ui/card_border.png` | 1 | PNG RGBA full frame (source for the reusable pieces below) |
| 2a (middle) | Reusable border pieces | `ui/card_border/{top_left,top_right,bottom_left,bottom_right}.png` (corners), `{edge_top,edge_bottom,edge_left,edge_right}.png` (stretchable edge tiles), `top_flourish.png` (top-center ornament) | 9 | PNG RGBA crops of `ui/card_border.png`; corners stay square, edges stretch any distance |
| 3 (top) | Character portrait bust (larger than the background box, overlaps top/side border) | `portraits/characters/{race}_{base_path}.png` | 16 | PNG RGBA, transparent background, 512×512 |

Supporting portrait art (same RGBA transparent requirement):

| Kind | Path pattern | Count | Status |
|---|---|---|---|
| NPC portrait | `portraits/npc/{npc_id}.png` | 10 | qwen-image RGBA regeneration tracked in ledger |
| Character portrait | `portraits/characters/{race}_{base_path}.png` | 16 | qwen-image RGBA regeneration tracked in ledger |
| Castle occupant portrait | `castles/{variant}/occupants/{role}.png` | 12 | qwen-image RGBA regeneration tracked in ledger |
| Class backdrop | `ui/class_backdrops/{base_class}.png` | 4 | qwen-image (this pass) |
| Card border | `ui/card_border.png` | 1 | qwen-image RGBA (this pass) |

Notes:
- Class backdrops/portraits resolve by **base class path** — branch/elite
  classes reuse their base path (`fighter`, `mage`, `acolyte`, `rogue`).
- Missing art never breaks a screen: the painter falls back to a class-tinted
  gradient + procedural gothic border + initials placeholder (rule 9).
- Every portrait PNG must be color type 6 (RGBA); the Core test
  `AssetManifestTests.CheckRealPortraitAlphaChannels` pins this when present.

---

## 2. Per-theme asset list

A dungeon theme is self-contained in `ThemeCatalog` + `MonsterArtMap` +
`BossCatalog` and ships this exact set in the manifest:

### Theme pack files

| Slot | Path pattern | Count per theme | Format | Size guidance |
|---|---|---|---|---|
| Tileset wall | `themes/{theme}/wall_01.png` | 1+ | PNG | 512×512 seamless tileable wall texture (variants `wall_02.png`, …) |
| Tileset floor | `themes/{theme}/floor_01.png` | 1+ | PNG | 512×512 seamless tileable floor texture (variants `floor_02.png`, …) |
| Tileset ceiling | `themes/{theme}/ceiling_01.png` | 1+ | PNG | 512×512 seamless tileable ceiling texture (variants `ceiling_02.png`, …) |
| Tileset door | `themes/{theme}/door_01.png` | 1+ | PNG | 512×512 door texture (variants `door_02.png`, …) |
| Multi-tileset textures | `themes/{theme}/tilesets/{tileset_id}/{wall,floor,ceiling,door}_01.png` | 1+ per role | PNG | 512×512 individual textures per tileset section |
| Decor 1 | `themes/{theme}/decor_01.png` | 1 | PNG | 512×512 |
| Decor 2 | `themes/{theme}/decor_02.png` | 1 | PNG | 512×512 |
| Decor 3 | `themes/{theme}/decor_03.png` | 1 | PNG | 512×512 |
| Ambience loop | `themes/{theme}/ambience.wav` | 1 | WAV | 44.1 kHz 16-bit; placeholder-silent until supplied |
| Music loop | `themes/{theme}/music.wav` | 1 | WAV | 44.1 kHz 16-bit; placeholder-silent until supplied |

### Theme monsters (`monsters/<key>.png`, 512×512 PNG)

| Theme | Monster art keys (from `MonsterArtMap.ArtKeysForTheme`) | Count |
|---|---|---|
| `crypt` | `rat`, `bat`, `undead_skeleton`, `goblin`, `spider`, `zombie`, `ooze`, `ghoul`, `wraith`, `ghost`, `mummy` | 11 |
| `ember` | `fire_imp`, `bat`, `lava_crab`, `salamander`, `ooze`, `magma_worm`, `zombie`, `elemental`, `low_demon`, `phoenix` | 10 |
| `frost` | `wolf`, `bat`, `spider`, `undead_skeleton`, `ooze`, `frost_troll`, `wraith`, `elemental`, `yeti`, `frost_giant_kin` | 10 |

Shared species reuse one art file across themes (`bat`, `undead_skeleton`,
`spider`, `ooze`, `elemental`, `zombie`, `wraith`); the v1 production list is
22 unique monster keys.

### Theme bosses (`bosses/<id>.png`, 512×512 PNG)

| Theme | Bosses (`BossCatalog.ForTheme`) | Count |
|---|---|---|
| `crypt` | `skeleton_warlord`, `bone_sovereign`, `plague_king` | 3 |
| `ember` | `ember_titan`, `magma_lord`, `cinder_matron` | 3 |
| `frost` | `frost_mother`, `glacier_monarch`, `hoar_wraith` | 3 |

### Existing v1 theme summary

| Theme | Pack files | Monsters | Bosses | Total files |
|---|---|---|---|---|
| `crypt` | 9 (4 texture + 3 decor + 2 audio) | 11 | 3 | 23 |
| `ember` | 9 (4 texture + 3 decor + 2 audio) | 10 | 3 | 22 |
| `frost` | 9 (4 texture + 3 decor + 2 audio) | 10 | 3 | 22 |

(Monster/boss art is shared in the manifest where keys overlap; the global
manifest total is 3×9 theme files + 22 monsters + 9 bosses + 10 NPC portraits
+ 16 character portraits + 32 castle files + 9 town files = 125 entries;
adding the 3 extra per-theme monster entries = 128 entries.)

---

## 3. New-theme starter list (template)

Copy this table when scoping the next theme (e.g. a new `{theme_id}` with
display name, elemental hook, name fragments, item pool, gear pools, and 3
bands × 3 parties):

| Asset | Path | Needed | Status |
|---|---|---|---|
| Tileset wall/floor/ceiling/door | `themes/{theme_id}/{wall,floor,ceiling,door}_01.png` | 4 (512×512 each; add `_02.png` etc. for more variants) | ☐ |
| Decor 1–3 | `themes/{theme_id}/decor_0{1..3}.png` | 3 (512×512) | ☐ |
| Ambience loop | `themes/{theme_id}/ambience.wav` | 1 | ☐ (placeholder-silent ok) |
| Music loop | `themes/{theme_id}/music.wav` | 1 | ☐ (placeholder-silent ok) |
| Monster art | `monsters/{art_key}.png` for each new key in `ThemeCatalog` + `MonsterArtMap` | N (new keys only) | ☐ |
| Boss art | `bosses/{boss_id}.png` for 3 new `BossCatalog` entries | 3 | ☐ |

Code touch points for a new theme: `ThemeCatalog`, `MonsterArtMap`,
`BossCatalog`, `assets/asset-manifest.json`, `AssetManifestTests` /
`M7AcceptanceTests` pinned counts, and this checklist. Any generated image
must be appended to `assets/generated-assets.json` (model `qwen-image`, prompt,
size, RGBA/transparency validation).

---

## 4. Town location backgrounds (regenerated 2026-12-26)

Each of the eight town destinations has its own full-screen location
background (`town/locations/{location}.png`, 640×352 PNG, qwen-image 2.1
`qwen-image`, ledger-tracked in `assets/generated-assets.json`), tinted with
the shared gothic theme overlay and framed by the card-border chrome:

| Location screen | Backdrop path | Conversation / use |
|---|---|---|
| Guild Hall | `town/locations/guild_hall.png` | GuildScene menues + Guildmaster dialog |
| Blacksmith's Forge | `town/locations/blacksmiths_forge.png` | ShopScene (blacksmith) |
| Apothecary & Shop | `town/locations/apothecary_shop.png` | ShopScene (apothecary) |
| Sunlit Inn | `town/locations/sunlit_inn.png` | InnScene + Innkeeper / Inn patron dialog |
| Holy Cathedral | `town/locations/holy_cathedral.png` | CathedralScene + Priest dialog |
| Castle | `castles/{variant}/interior.png` (fallback `town/locations/castle.png`) | CastleScene + Warden / Sage / Ruler dialog |
| Labyrinth Entrance | `town/locations/labyrinth_entrance.png` | LabyrinthScene travel list |
| Bar & Tavern | `town/locations/bar_tavern.png` | TavernScene + Barkeep / Drunkard / Veteran dialog |

All town menus/shop/conversation panels use the shared character-card border
image (`ui/card_border.png`) and the outer frame via
`Ui/TownChrome.cs`; the town hub location menu uses the same card frame.

Border slicing (2026-12-26): `ui/card_border.png` is cut into 4 corner tiles (128×128), 4 clean edge tiles (`edge_top`/`edge_bottom` 80×128, `edge_left`/`edge_right` 128×80) and `top_flourish.png` (160×96). `GothicUi.DrawCardBorder` composes any region from these pieces (corners square, edges stretched to the region, flourish centered on the top edge); the full border image remains as fallback.

---

## 5. Title-screen backdrop (per pack)

Each theme pack carries one full-window title backdrop — the planner slot
`ui_title_backdrop` (`ui/title_backdrop.png`, 1024×576 PNG,
`requires_alpha: false` — the generator still emits RGBA, the loader tints it
opaque), enumerated after the class-backdrop loop in
`ThemeAssetPlanner.Enumerate`. `TitleScene` and `CampaignLoadingScene` load it
through the host's `AssetLoader` (`TownChrome.TitleBackdropPath`, the
LoadContent-only contract); a pack without the file degrades to the gradient
placeholder (rule 9). Generate per pack with the CLI (tracked in the pack's
`generated-assets.json` ledger):

    dotnet run --project src/LlmRpg.ThemeCli -- generate <pack_id> --kind ui_title_backdrop

| Pack | Status |
|---|---|
| `high_fantasy` | generated 2026-12-26 (1024×576 RGBA) |
| `gothic` | generated 2026-12-26 (1024×576 RGBA) |
| `anime_jrpg` | generated 2026-12-26 (1024×576 RGBA) |
