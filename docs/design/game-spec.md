# llm-rpg — Game Design & Technical Specification

**Version:** 0.10 (draft for review)
**Date:** 2026-12-20
**0.10 change:** §19.2 open questions signed off and folded into the body — first-person
grid view confirmed; **random encounters on** (step-counted intervals, §12.8); story arc
**4–8 quests, each covering one dungeon** (the progression mechanism, §6.1, §6.3); hard
level cap **100** with ~4–8 level gains per dungeon (§6.3, §8.2, §12.3); guild hires new
level-1 characters, all characters renameable (§8.1); TPK penalty, topic-menu + free-text
dialog, English v1, deterministic blacksmith recipes confirmed.
**0.9 change:** per-theme monster species pools with an overlap map (§15.8) + an
affix/modifier system that varies both monsters and bosses (§15.9).
**0.8 change:** per-theme boss pools (§15.3) — 2–3 bosses per dungeon theme so repeated
campaigns don't repeat the final fight; the Chronicler draws the final `boss_id` from
the final dungeon theme's pool (§6.2).
**0.7 change:** master theme inventory added (§15.7) — every dungeon theme, castle
variant, and fixed theme to produce, with purpose + v1 priority.
**0.6 change:** Proofs of Concept added (§21) — POC 1 campaign generator + grid-map
validator, POC 2 dungeon walkthrough without combat; combat mechanics flagged for a
dedicated design pass (§9).
**0.5 change:** the LLM picks the castle variant — Chronicler call 1 selects from the
catalog via the reserved `castle_variant` flag (§5.1, §6.2, §7.1); open question #10
resolved.
**0.4 change:** story quests now come from the castle — the castle **Ruler** (§7.1)
gives the whole story arc instead of an inn NPC (§6.1, §6.2, §6.4, §11).
**0.3 change:** castle becomes a themed per-campaign location — variant catalog with
pre-generated asset packs, chosen at campaign creation, saved to the campaign (§7.1,
§15.6).
**0.2 change:** thinking mode locked **ON** for all LLM modes (required Raon feature);
grammar made think-aware (§13.1, §13.6).
**Status:** Draft — §19.2 open questions signed off (v0.10); ready to start M1 / POC 1.
**Companion docs:** [`docs/research/session1.md`](../research/session1.md) (runtime research),
prototype screens: `prototype-town.jpeg`, `prototype-stat-screen.jpeg`, `prototype-dungeon-crawl.jpeg` (repo root).

---

## 1. Vision

A classic grid dungeon-crawl RPG in the spirit of **Wizardry** and **Might & Magic** —
hub town, party of up to six, turn-based battles, floors of themed dungeons — where the
**NPC dialogue, quest flow, hint-giving, and campaign story are generated live by a local
LLM** ([KRAFTON Raon-1 nano](https://huggingface.co/KRAFTON/raon-1-nano-Q4_K_M-GGUF),
3.1B params, Apache-2.0), running fully offline on the player's machine via the existing
`LlmRpg.Inference` stack (in-process patched LLamaSharp → sidecar `llama-server` → canned
fallback; see session1.md §10–§11).

The LLM is the **game master's voice**, never the rules engine:

- **Deterministic C# owns the numbers**: stats, combat, dungeon geometry, inventory, saves.
- **The LLM owns the words and the narrative switches**: in-character dialogue, quest
  authoring, flag semantics, dungeon theme/floor selection, boss selection, story arcs.
- **Every LLM reply is a JSON array of game actions** (§13.2). The game executes them in
  order. There is no free-form prose channel — even small talk arrives as a
  `display_dialog` action.

## 2. Design pillars

1. **Hub-first structure.** Town is the safe center; dungeons are the play space; the
   guild holds the cast; the castle is the story engine.
2. **Enumerated content, LLM selection.** The model only ever *chooses* from pre-generated
   catalogs (themes, items, monster parties, bosses, castle variants, NPC roster). A
   1.5B-effective model cannot be trusted to invent content; it can reliably pick IDs
   and write short text.
3. **Deterministic, seedable, replayable.** Dungeon carving, combat, and story-arc
   generation are seeded per campaign; maps are saved as files and never regenerated.
4. **Degrade gracefully.** Grammar-constrained JSON → schema validation → one repair
   retry → canned fallback (the engine's existing chain). The game must remain playable
   with no model at all (canned-lines mode).
5. **Desktop only, controller-friendly** (prototype screens show gamepad hints: LB/RB,
   A, Y, B). No mobile, no multiplayer, no voice — non-goals for v1 (§19.3).

## 3. Prototype references

| Screen | File | What the spec takes from it |
|---|---|---|
| Town hub | `prototype-town.jpeg` | 7-entry location menu (Guild Hall, Blacksmith's Forge, Apothecary & Shop, Sunlit Inn, Holy Cathedral, Labyrinth Entrance, Bar/Tavern), town backdrop art, day/time header ("Day 14 – Evening"), dual currency bar (Gold + Amber Shards), party bar with HP/TP per member, controller hint strip. |
| Character status | `prototype-stat-screen.jpeg` | Per-character tabs; header (level/class/name, race, alignment); portrait; EXP bar; base attributes STR/VIT/INT/WIS/AGI/LUC with bonus bars; combat parameters ATK/DEF/M.DEF/HIT/EVA/CRT; 5 equipment slots with bonuses; leveled active/passive skills; elemental resistances (slash/blunt/pierce, fire/ice/volt, holy/dark); status effects. |
| Battle | `prototype-dungeon-crawl.jpeg` | Enemy party with boss banner ("Skeleton Warlord [Boss]") + HP bar + status/resistance chips; action menu Attack/Skill/Spell/Guard/Item/Flee with submenu; floating damage + "CRITICAL!"; colored battle log; party bar with status icons; minimap; turn-order tracker (bottom-right dots); enemy target strip. |

## 4. Core loop

```
Title screen ──► Campaign (continue current / load old / NEW)
                  │
                  ▼
        ┌─────────────── TOWN (hub) ───────────────┐
        │ Guild: recruit/manage party, class change │
        │ Shops: buy/sell/craft/upgrade             │
        │ Inn/Tavern/Castle/Church: TALK to NPCs    │◄── LLM: hints, quests, rumors
        │ Labyrinth Entrance: pick a dungeon        │    (JSON action arrays, §13)
        └──────────────────┬────────────────────────┘
                           ▼
                 DUNGEON CRAWL (grid, themed floors)
                 tiles: monsters, chests, locked doors,
                 teleports, quest triggers (flags), stairs
                 + random encounters by step count (§12.8)
                           │
                           ▼
                 TURN-BASED BATTLE → loot/XP/flags
                           │
                           ▼
                 return to town ──► repeat, quests chain,
                 dungeon levels scale with progress ──►
                 FINAL QUEST → boss confrontation → epilogue
```

A "run" is a **campaign** (§5). Side quests and hints keep the town loop fed between
dungeon dives; the hidden story arc drives toward the final boss.

## 5. Campaigns & save system

### 5.1 Campaign lifecycle

- **Title screen** offers: **Continue current campaign**, **Load old campaign** (list of
  archived/completed runs with day/level/progress), **New campaign**, and Settings
  (inference backend, GPU device, campaign model — existing `RaonRuntimeConfig` env vars
  surface here too). The **Campaign model** row cycles through `.gguf` files directly in
  `<save-root>/models` and persists the bare file name as `"model_file"` in
  `<save-root>/settings.json`; campaign creation uses the selected file, falling back to
  `gemma-4-E2B_q4_0-it.gguf` then `raon-1-nano-Q4_K_M.gguf` when missing. An explicit
  `LLMRPG_MODEL` env var overrides the saved choice.
- **New campaign** flow:
  1. Player names the campaign, confirms the random seed, picks the theme pack and picks
     the generation language (English, Japanese, Chinese Simplified, Spanish, French or
     German; English default).
  2. **Chronicler generation** (§6) runs behind a loading screen ("The chronicle is
     written… the castle takes shape"): the LLM **picks the castle variant** (§7.1) and
     produces the story-arc quest chain + first dungeon. On CPU this can take minutes —
     it is a one-time cost, never on the gameplay path. The chosen castle is revealed
     when generation finishes. Generated prose, titles, dialogue and the epilogue use
     the selected language while JSON keys and ids remain English.
  3. Campaign starts in town, Day 1, morning; quest 1 visible (the castle Ruler offers
     it); party = starting roster.
- **Final boss defeated** → epilogue (§6.4) → campaign marked `completed` → archived;
  player may start a new one immediately.
- Multiple campaigns coexist; "current campaign" is a pointer in the save root. Old
  campaigns are loadable read-write until completed, then read-only archive.

### 5.2 Save layout

Data dir: `~/.local/share/llm-rpg/` (override `XDG_DATA_HOME`, per README; Windows uses
`%LOCALAPPDATA%\llm-rpg` when `HOME`/`XDG_DATA_HOME` are unset, and `--root <dir>`
overrides the root).

```
settings.json                 # global settings (UI, language, inference overrides, model_file)
campaigns/
  current                     # text file: active campaign id
  <campaign_id>/
    campaign.json             # meta: name, premise, castle_variant, day, phase, story_step, status, seed, theme_pack, language
    party.json                # characters (active + guild reserves)
    inventory.json            # items, gold, amber shards
    world.json                # flags, quests (all, with visibility), dungeon index
    story/arc.json            # full generated arc (quests 2..N hidden until unlocked)
    dialog/<npc_id>.json      # rolling NPC history + per-(npc,quest) excerpts (§13.5)
    dungeons/<dungeon_id>.json # carved map files (§12.4) — unique per campaign
models/                       # campaign-generation .gguf files (direct children only)
```

Autosave on: inn rest, dungeon exit/defeat, quest state change, shop transaction,
campaign-exit. Atomic write (tmp + rename). Save version field for migrations.

## 6. Story arc (LLM-generated campaign story)

### 6.1 Shape

- A campaign story is a chain of **4–8 quests** (sign-off §19.2 #4), **each quest
  covering one dungeon** — the dungeon chain *is* the progression mechanism — ending in
  a **final confrontation**.
- **All story quests are given by one specific NPC in the castle** — the castle's
  **Ruler** (§7.1). The Ruler's identity *is* the campaign's castle variant (the Royal
  Castle's lord, the Fairy Queen, the Witch of the hut, …): pre-generated per variant
  pack (§15.6), and the Chronicler writes the arc to fit the Ruler's setting (§6.2).
- **Only quest 1 and its dungeon are visible.** Quests 2..N exist in `story/arc.json`
  but are hidden from journal/travel until their predecessor completes; on completion the
  next quest becomes visible and the Ruler offers it (same dialog path as side quests).
- Quests chain by narrative consequence: the LLM is told the prior quests when writing
  the next one (§6.2), so the arc reads as one story.
- **Campaign frame (M8 story/dialogue depth):** each campaign is one book — a company of
  heroes from the adventurers' guild answers the Ruler's call to adventure, and each story
  quest is one chapter whose action is played out in its dungeon. Descriptions and dungeon
  themes are written from the chapter's place in the progression (opening = the unknown
  company learns what has just happened; middle = the trail deepens and the company earns
  renown; final = proven heroes resolve the final conflict).

### 6.2 Generation — "Chronicler mode"

Iterative, one LLM call per quest (a small model degrades on long single-shot outputs;
chained calls keep each bounded):

1. Call 1: premise + **castle variant catalog** (§7.1) + arc length → the LLM **picks
   the castle variant** (first action: reserved `set_flag`, below) and writes quest 1
   (title, description, dungeon theme/floors, flags, reward) + `create_dungeon`/inline
   `new_dungeon` for its dungeon — fitting the chosen Ruler's setting.
2. Calls 2..N-1: prior quest summaries + the chosen castle variant as context → next
   quest.
3. Final call: the quest must carry `boss_id` — chosen **from the final dungeon theme's
   boss pool** (§15.3), never invented; the final dungeon's theme is aligned to the
   chosen boss's theme so the confrontation matches its lair.
4. All story dungeons are carved immediately at campaign creation (seeded, §12) and saved
   to the campaign; visibility gating hides them from travel until their quest unlocks.

Each call uses the **same action-array protocol** as dialog mode (§13.2) — Chronicler mode
is just a system prompt (Chronicler persona + castle variant + boss catalogs) + context
template that expects `add_quest` (and one `create_dungeon`) actions. The arc is written
for the castle Ruler to give (§6.1). Call 1 opens with the reserved castle pick —
`set_flag`'s string value exists only for this:

```jsonc
[
  { "type": "set_flag", "flag": "castle_variant", "value": "fairy_castle" },  // ∈ catalog (§7.1)
  { "type": "add_quest", "quest": { /* quest 1, fitting the Fairy Queen's setting */ } }
]
```

The variant is locked once call 1 succeeds and written to `campaign.json`; a retry
before that point re-picks freely. Seed = campaign seed + quest index (reproducible
retries).

### 6.3 Level scaling across the arc

- **Progression mechanism (sign-off §19.2 #4–5):** every story quest covers one
  dungeon, and the campaign is paced so each dungeon takes roughly **4–8 level gains**
  to beat — the party grinds side/expedition content between story dives. Story dungeon
  *k* (0-based) targets level `clamp(3 + 6·k, 3, 100)` (§12.3); 6 is the midpoint of
  the 4–8 window (tunable). Hard character cap: **level 100**.
- Rewards, monster parties, and side-quest levels attach to the **current level scale**
  (party average + quest index), so the arc escalates with party power.

### 6.4 Ending

Final boss tile defeated → **Epilogue mode**: one Chronicler call producing a single
`display_dialog` (narration rendered in a chronicle overlay, the Ruler's portrait —
closing the story in character) referencing party names and day count. Campaign →
`completed`.

## 7. Town hub

Town: **Valoria — The Fortress Sanctuary** (name from prototype; tunable). Day counter +
time-of-day (morning / afternoon / evening / night); time advances on dungeon trips,
long rests, and some services. Some NPCs/rumors are phase-gated (the tavern drunk only
at night) — flavor, not hard locks.

| Location | Deterministic services | LLM NPCs |
|---|---|---|
| **Guild Hall** | Recruit from roster / hire new level-1 characters, party management (≤6 active; rest stay in guild), class change at branch levels (§8.2), quest journal | Guildmaster (flavor, party welcome) |
| **Blacksmith's Forge** | Buy/sell weapons & armor, craft from materials, upgrade gear (+tiers; gold + shards + materials) | — (v1: deterministic menus; banter is a later option) |
| **Apothecary & Shop** | Potions, consumables, materials, rare stock (shards) | — |
| **Sunlit Inn** | Rest (full HP/TP heal, advance to next morning, save), eat (small buff) | Innkeeper, patrons, rumor-givers (side quests, rumors) |
| **Holy Cathedral** | Revive fallen members, remove curses, blessings (temporary buffs, shard cost) | Priest (hints, blessings lore) |
| **Castle** (themed variant — §7.1) | Audience hall (quest board flavor) | Three role-slot NPCs per variant: Ruler (**all story quests** + rumors), Warden (dungeon hints), Sage (lore) |
| **Labyrinth Entrance** | Pick from the list of travelable dungeons (§12.5) → descend | — |
| **Bar / Tavern** | Drink (small buff + rumor), request board | Barkeep, drunkard, veteran patron (side quests, rumors) |

The Castle is added beyond the prototype's 7-entry menu per the design ask ("talk to
people in the inn **or castle**"); its menu label shows the variant name ("Fairy
Castle", "Witch's Hut"…); the menu scrolls (LB/RB per prototype hints).

### 7.1 Castle variants (themed per-campaign location)

- The castle is a **themed location of the campaign**: every run has exactly one
  variant from a pre-generated catalog (§15.6) — starting set: **Royal Castle, Fairy
  Castle, Witch's Hut, Sky Citadel, Dragon Roost, Sunken Palace, Obsidian Tower,
  Elfwood Court** (names tunable; "some other fantasy trope" = a new asset pack +
  persona set, zero mechanical change).
- **Chosen by the LLM** (§6.2): Chronicler call 1 picks a variant from the catalog to
  fit the premise (reserved `castle_variant` flag); the choice is revealed to the player
  when generation finishes. Locked for the campaign's lifetime and stored in
  `campaign.json` (`castle_variant`); the asset pack itself ships with the game — the
  campaign saves the *choice*, not regenerated assets.
- **Role slots are stable across variants** so quest/hint mechanics never change:
  **Ruler** (gives **all story quests** — §6.1 — plus rumors), **Warden** (dungeon
  hints), **Sage** (lore). Each variant supplies the three occupants' identity,
  portrait, and persona flavor (name, tone, setting); NPC ids stay
  `castle_ruler` / `castle_warden` / `castle_sage`, so dialog history and saves are
  variant-independent. The variant therefore changes *who tells the story* (the lord
  vs. the Fairy Queen vs. the Witch) without changing quest mechanics.
- The variant drives flavor only: town-screen backdrop + location art, occupant
  portraits, ambient SFX, and the persona hints passed to the LLM for castle
  conversations. It also enters the Chronicler's context (§6.2) so the story arc can
  reference it ("the Fairy Queen owes you a favor…").

**NPC conversation model** (§13): every conversation-capable NPC has a `NpcProfile`
(persona, tone, portrait, canned fallback lines). The player picks a **topic** from a
menu — *greet / ask about the current dungeon / ask about a quest / request work /
rumors / farewell* — plus an optional free-text mode. The topic becomes the player's
message to the LLM. The LLM replies with an action array; typically one `display_dialog`,
occasionally plus `set_flag` / `give_item` / `take_item` / `add_quest` / `complete_quest`.

**Hint flow:** "ask about the current dungeon" passes the active dungeon (theme, floors,
level), its quests, and pending flags in context (§13.4); the NPC gives an in-character
hint (e.g., "the warden fears cold iron — bring the frost salve from my shelf").

## 8. Characters, classes & progression

### 8.1 Roster & party

- **Recruits**: at campaign start, a seeded roster of 8 recruits (name, race, base class,
  rolled stats) is offered at the Guild Hall. The player recruits them into the guild
  (all of them stay there) and assigns **up to 6 to the active party**; reserves can be
  swapped any time at the Hall. **New level-1 characters can be hired at the Hall at any
  time** (rolled like the starting roster, sign-off §19.2 #7); **every player character —
  seed or hire — can be renamed**; dismissal returns them to the roster pool. (A full
  stat-point creator is a post-v1 option — §19.)
- **Race** (stat modifiers): Human (balanced), Elf (INT/AGI), Dwarf (VIT), Halfling
  (AGI/LUC). **Alignment**: two light axes — Duty (Lawful/Neutral/Chaotic) and Faith
  (Holy/Neutral/Dark) — shown on the status screen (prototype: "HUMAN, LAWFUL / HOLY");
  they gate a few Cathedral services and NPC reactions, nothing mechanical hard.

### 8.2 Class tree (standard tropes, branching)

Base class at creation; branch at **level 10**; elite at **level 20**; hard cap
**level 100** (sign-off §19.2 #5). All thresholds tunable. Names from the prototype
appear in the tree.

| Base (Lv 1) | Branch (Lv 10) | Elite (Lv 20) |
|---|---|---|
| Fighter | **Fencer** (AGI, crits, dual wield) / Knight (VIT, shields, taunt) | Duelist Sovereign (from Fencer) / **Paladin** (from Knight; holy tank) |
| Mage | **Runemaster** (INT burst, seals) / Warlock (damage-over-time, curses) | Archmage / Grand Warlock |
| Acolyte | **Cleric** (healer, support) / Inquisitor (holy DPS, undead hunter) | Bishop / Templar |
| Rogue | **Marksman** (ranged, crit) / Thief (traps, utility, loot) | Sharpshooter / Shadowmaster |

### 8.3 Stats & derived values (prototype-faithful)

- **Base attributes**: STR, VIT, INT, WIS, AGI, LUC (class growth + race + equipment
  bonuses, shown as "+12" style on the status screen).
- **Pools**: HP, **TP** — TP is the single resource for skills *and* spells (prototype
  shows no MP bar; Runemaster "Casting" spends TP). TP regen: slow in dungeons, full on
  rest.
- **Combat parameters** (derived): ATK, DEF, M.DEF, HIT, EVA, CRT.
- **Resistances**: physical (slash/blunt/pierce), elemental (fire/ice/volt), sacred
  (holy/dark). Monsters have them too (prototype boss: "Stun, Freeze resist").
- **Equipment slots** (prototype): weapon, shield, head, armor, accessory.
- **Skills**: level-gated per class (prototype: "Holy Aegis Lv.5 - Max", "Cover Lv.4");
  skill level rises with use; actives cost TP.
- **XP**: per character; `exp_to_next(level) ≈ round(40 · level^2.2)` (fits prototype's
  Lv 24 → 44,000); shared from battles, distributed by participation.

## 9. Combat

> **Note (v0.6): combat design is to be fleshed out.** This section fixes the
> prototype-faithful presentation (menus, turn order, feedback) and the hook points
> into the rest of the game (tile-triggered encounters, flags on victory, TPK rule),
> but the detailed mechanics — damage formulas, status-effect resolution, enemy AI,
> skill/spell effect tables, TP economy, difficulty tuning — are deferred to a
> dedicated combat design pass before M5 implementation. Numbers in §8.3 are
> placeholders until then.

Turn-based, prototype-faithful (`prototype-dungeon-crawl.jpeg`):

- **Initiative**: turn-order tracker (bottom-right dots) interleaves party and enemy
  actions; AGI nudges order.
- **Actions**: Attack / Skill (submenu) / Spell (submenu) / Guard (damage reduction, TP
  regen) / Item / Flee (AGI-based chance; failure = lose turn).
- **Targets**: enemy strip (bottom-right icons) for single-target picks; most skills/
  spells hit patterns (prototype: Holy Smite on a marked enemy).
- **Feedback**: floating damage numbers with "CRITICAL!", colored battle log per actor,
  status-effect chips (stun, freeze resist, buffs), boss banner with HP bar.
- **Encounters** — two sources, one battle flow: **tile-triggered** parties (monster
  tiles placed by the generator, §12) and **random encounters** on step-counted
  intervals (§12.8 — interval rolled on dungeon entry, fires every N steps).
- **Resolution**: victory → XP, gold, loot from the theme's item pool; quest-trigger
  tiles set their flag on victory (§11.3). **Total party wipe** → wake at the Cathedral,
  lose 10% gold, dungeon state persists (cleared tiles stay cleared) — retry-able, no
  campaign death. Penalty confirmed at sign-off (§19.2 #3); still tunable.

## 10. Economy & shops

- **Two currencies** (prototype header): **Gold** (everyday economy) and **Amber
  Shards** (rare; from boss drops, quest rewards, rare chests). Shard sinks: blacksmith
  high-tier upgrades, Cathedral blessings/revives, Apothecary rare stock.
- **Shops are deterministic UI** (buy/sell/craft/upgrade menus) — the LLM does not run
  commerce. Blacksmith crafting = recipe table (materials + gold → gear); upgrades =
  +tiers with rising cost (gold, then shards).
- Item catalog (§15.2) is tiered (T1–T5) by level band; prices and dungeon gold drops
  scale with the level curve. Balancing pass at M7.

## 11. Quests & flags

### 11.1 Quest model

```
Quest {
  id, title, description        // description REQUIRED, 1–2 sentences (LLM-written)
  kind: story | side
  giver: npc_id                 // story quests: always the castle Ruler (§7.1)
  dungeon: dungeon_id           // associated dungeon (existing id, or created inline)
  flags: [ Flag ]               // 1–4, each with a purpose (§11.2)
  reward { gold, items[] }      // scaled to level band
  boss_id?                      // final-quest marker; from boss catalog (§15.3)
  status: hidden | active | ready_to_turn_in | completed
  visibility: only quest 1 of the arc is visible until its predecessor completes (§6.1)
}
```

### 11.2 Flag purposes (what the LLM declares, what the engine places)

The LLM's `add_quest` action lists flags **and what each is for**. The engine then
alters the associated dungeon to place the event that triggers the flag (§12.6,
`QuestBinder`):

| Purpose | Engine placement | Flag set when |
|---|---|---|
| `chest` | Chest tile on a dead end, holding a theme-pool item | Player opens it |
| `door` | Locked door tile; unlocked by an NPC (inn people hand over a key via `give_item`, or set the flag in dialog) | Player crosses the unlocked door |
| `teleport` | Teleport tile (floor-to-floor shortcut) | Player uses it |
| `monster` | Special trigger tile hosting a themed monster party scaled to dungeon level (or the quest's `boss_id` party) | Battle won |

Free-form `set_flag` (any `snake_case` id) also exists for narrative/lore flags ("heard
the crypt rumor") — these feed dialog context only, never geometry.

### 11.3 Completion & reward loop (the user's worked example)

1. The castle Ruler offers quest *"The Amber Rubies"*: description + dungeon
   `dg_crypt_01` + flags `rubies_recovered` (chest), `slain_crypt_warden` (monster).
2. QuestBinder places a chest on a dead end and a warden trigger tile in `dg_crypt_01`.
3. Player dives, wins the warden battle → `slain_crypt_warden` set; opens the chest →
   `rubies_recovered` set. Quest status → `ready_to_turn_in`.
4. Player returns to the castle, talks to the Ruler. Context shows both flags set; the
   LLM emits `[complete_quest, give_item (reward), add_quest (next story quest)]` —
   reward granted, next quest offered, journal updated, next dungeon unlocked.
5. Story arc continues; side quests from any town NPC follow the same shape against
   existing dungeons or inline-created ones.

## 12. Dungeon generation

### 12.1 Inputs & catalogs

The LLM selects **theme** and **floor count** (1–4) via `create_dungeon` / inline
`new_dungeon`; the engine computes the **level** from the scaling curve (§12.3) unless a
quest pins it. Themes are a predefined catalog (§15.1) — each bundles wall/floor/ceiling/
door textures, ambience, a theme-appropriate item pool, and theme-appropriate monster
parties. The LLM never invents themes or monsters; it picks IDs. Each dungeon also
carries an engine-side **encounter rate** (default 12, tunable per theme/difficulty —
never LLM-chosen) that drives the random-encounter roll (§12.8).

### 12.2 Path-crawling carve algorithm

Per floor (grid, default 24×24, tunable):

1. **Main path**: random walk from the entrance cell toward an exit region. Direction
   persists (~70%) with 90° turns otherwise → corridor-like, never revisiting cells.
2. **Branches**: every 4–8 steps, with probability *p*, spawn a branch walk from the
   current cell; branches terminate in **dead ends** (multiple per floor — the ask).
3. **Dead-end features** (weighted table): monster spawn 40% · chest 25% · locked door
   15% · teleport 10% · decor/loot 10%. Quest-bound features are placed later by
   `QuestBinder` (§12.6), overriding or adding to these.
4. **Rooms**: at intervals the walk clears a 3×3 room (set-piece battles, boss arenas).
5. **Stairs**: down-stairs on floors < N, up-stairs on floors > 1, entrance on floor 1.
6. **Validation**: BFS from entrance must reach exit + every dead end; retry (≤3) on
   failure. All RNG from the campaign-scoped seed → deterministic, replayable maps.

### 12.3 Level scaling

- Story dungeon *k*: `level = clamp(3 + 6·k, 3, 100)` — consecutive story dungeons sit
  ~6 levels apart (inside the signed-off 4–8 window, §6.3), so each dungeon is a
  progression gate; side/expedition dungeons: party average + 1.
- **Monster parties scale to the dungeon level**: theme party pool filtered by level
  band; stat multiplier bands (tunable placeholders): Lv 1–9 ×1.0, 10–19 ×1.6, 20–29
  ×2.4, 30–49 ×3.4, 50–74 ×4.2, 75–100 ×5.0 applied to HP/ATK/DEF; party size 2–4
  (+boss). Individual spawns may additionally carry an affix (§15.9) for variety.
- New quests attach to the **current level scale** — reward gold/items scale the same way.

### 12.4 Map files (per campaign)

Each dungeon is **unique to its campaign** and saved as a file (§5.2):

```jsonc
// dungeons/dg_crypt_01.json
{
  "id": "dg_crypt_01", "name": "The Forgotten Crypts", "theme": "crypt",
  "level": 12, "seed": 918273, "encounter_rate": 12, "created_day": 1, "status": "accessible",
  "floors": [
    { "index": 0, "width": 24, "height": 24,
      "tiles": "########################\n#E....#........#\n...",   // row strings, §12.7 codes
      "features": [
        { "kind": "monster_party", "x": 5, "y": 9, "party_id": "crypt_skeletons", "level": 12 },
        { "kind": "chest", "x": 19, "y": 3, "item_id": "amber_ruby" }
      ] }
  ],
  "flags": [
    { "name": "slain_crypt_warden", "purpose": "monster", "floor": 1, "x": 12, "y": 14,
      "party_id": "crypt_warden_special" }
  ]
}
```

### 12.5 Travel list & persistence semantics

- When **all floors** of a dungeon are generated, it is added to the **dungeons a player
  can travel to** (Labyrinth Entrance list; story dungeons appear only when their quest
  is visible).
- State persists per campaign: visited tiles, cleared monster tiles, opened chests,
  unlocked doors, flag states, random-encounter step counter (§12.8). Re-entering a
  dungeon resumes its map file.
- Defeat (TPK) does not reset the dungeon (§9).

### 12.6 QuestBinder

On `add_quest` execution: resolve/create the dungeon → place each declared flag's event
tile per §11.2 → write placements into the map file's `flags` array → bind runtime
triggers (tile step/open/victory → `set_flag`). Quest-gated locked doors stay locked
until the binding flag is set by an NPC (key item or dialog).

### 12.7 Tile codes (map files)

`#` wall · `.` floor · `+` door · `D` locked door · `C` chest · `U`/`N` stairs up/down ·
`T` teleport · `M` monster spawn · `Q` quest trigger · `P` point of interest · `E`
entrance · `X` exit · `*` decor · `~` water · `%` sewage · `^` pit · `=` lava ·
`:` mire · `_` void. Runtime state (visited/cleared/flag-set) is stored alongside, not
in the grid.

Tile semantics: door, locked-door and entrance tiles are **wall geometry** (doors and
the entrance stay passable; a locked door needs its key), stairs are **floors**, and
chests, monsters/bosses, quest triggers, points of interest, teleports, exits and decor
are **entities** standing on a room's floor cell. Water, sewage, pits, lava, mire and
void are **impassable floors**: they are floor surfaces (and render as floors, never
walls) but block the player's movement. A theme declares the hazards that fit its
fiction with the optional `impassable_floors` manifest list; the generator places them
in room pockets off the main path without breaking connectivity, and each declared
hazard gets a theme-level floor texture (`themes/{theme}/{hazard}_01.png`) in the
theme pack's asset-generation list and manifest.

### 12.8 Random encounters (step-counted)

Random encounters are **on** (sign-off §19.2 #2), alongside tile-triggered parties —
both feed the same battle flow (§9):

- Each dungeon carries an **encounter rate** (engine-side parameter, default 12,
  tunable per theme/difficulty; stored in the map file, §12.4 — never LLM-chosen).
- **On dungeon entry**, roll the step interval from campaign-seeded RNG (§12.2 rule 6 —
  deterministic, replayable): `interval = randInt(4, encounter_rate)`.
- Every `interval` **steps taken** (cells moved; the counter accumulates across floors
  and persists with dungeon state, §12.5), a **random encounter** fires: a monster party
  is drawn at random from the dungeon theme's party pool (§15.1/§15.8), scaled to the
  dungeon level (§12.3), and battle starts immediately — no tile consumed; the party
  comes "from around the corner".
- The interval holds for the visit; re-rolling it after each encounter (so gaps vary
  within the window) is a tunable option. Re-entry after a TPK (§9) counts as a new
  entry: fresh roll.

## 13. LLM integration

### 13.1 Runtime (inherited from session1.md — no new spikes)

- Model: Raon-1 nano Q4_K_M GGUF; backends: **in-process patched LLamaSharp** (primary,
  348–395 ms/turn on Vulkan Arc B580) → **sidecar `llama-server`** (automatic fallback) →
  **canned lines** (last resort + per-turn failure fallback). Threading contract: never
  on the render thread (scaffold `Game1.cs` pattern).
- Sampling baseline (M8 story/dialogue depth: game path temperature raised 0.2 → 0.4 →
  0.6 → **0.7**, owner-tuned for varied, topic-specific dialogue; the old 0.2 collapsed
  different topic questions into near-identical answers): presence penalty 1.5, top-p 0.95,
  min-p 0.05; seed derived per turn from campaign seed + turn index (reproducible story
  arcs use campaign seed + quest index).
- **Thinking: ON always — a required feature of Raon-1 nano** (model card; KRAFTON
  recommendation, session1.md §2). No mode disables it; the template's `enable_thinking`
  kwarg (session1.md §10.3) stays at its default (on), and the in-process
  `RaonChatTransform` already renders the think generation tail
  (`<|im_start|>assistant\n<think>\n`, session1.md §11.3) — no scaffold change needed.
  Reasoning is generated first, then `</think>`, then the JSON answer. Handling: the
  existing `ThinkStripper` keeps reasoning out of streamed text and stored history; the
  sidecar streams reasoning as separate deltas (session1.md §10.4), which the UI may
  surface as the "Thinking…" indicator; the grammar accommodates the think preamble
  (§13.6).
- Output caps: dialog mode **256 tokens**; quest-heavy turns **512**; chronicler per-quest
  call **512** — caps **include the think block** (existing `RaonOptions.MaxTokens`
  contract). Observed reasoning on dialog tasks is tiny (9–17 chars, session1.md §10.4);
  quest authoring may reason more — decode cost is bounded by the caps (CPU ~25 tok/s,
  Vulkan ~90–107 tok/s). Caps also bound runaways (session1.md §4.4).
- Warmup: dummy generation during the loading screen (Vulkan first-request ~5.5 s, §10.5).
- Latency budget: Vulkan steady-state ~0.4–0.8 s/turn short, ~1–2 s for JSON action mode
  (longer outputs); CPU-only ~2–4 s short — **keep dialog-mode context ≤ ~600 tokens**
  (CPU prefill is ~77–81 tok/s, §10.5). Chronicler/story generation tolerates minutes
  (one-time, behind a loading screen).

### 13.2 Action protocol — the JSON array

**Every** LLM reply is a single JSON array of actions, executed **in order** by the
`ActionExecutor` (worker thread; never render thread). Because thinking is always on
(§13.1), the raw generation is a `<think>` reasoning block **followed by** the array:
`ThinkStripper` removes the reasoning from stream/history, and the protocol layer parses
the array after the think block closes. Dialog text streams into the typewriter only
after the array parses (buffered like the existing engine's reply path).

```jsonc
[
  { "type": "display_dialog",
    "text": "Aye, the crypts stir at night — the warden fears cold iron. Take this salve.",
    "mood": "grim" },                          // neutral|warm|grim|urgent|amused|fearful
  { "type": "set_flag", "flag": "bran_gave_frost_salve", "value": true },
  { "type": "give_item", "item_id": "potion_minor_heal", "qty": 2 },   // "gold"/"shards" also valid
  { "type": "take_item", "item_id": "sealed_letter", "qty": 1 },       // from party inventory
  { "type": "create_dungeon", "theme_id": "crypt", "floors": 2, "name": "The Sunken Catacombs" },
  { "type": "add_quest", "quest": {
      "title": "The Amber Rubies",
      "description": "Recover three amber rubies from the chest in the Forgotten Crypts.",
      "dungeon": "dg_crypt_01",                 // existing id, or "new" + new_dungeon block
      "new_dungeon": { "theme_id": "crypt", "floors": 2 },   // only when dungeon == "new"
      "flags": [
        { "name": "rubies_recovered", "purpose": "chest", "detail": "dead-end chest, floor 2" },
        { "name": "slain_crypt_warden", "purpose": "monster", "detail": "special warden, floor 1" }
      ],
      "reward": { "gold": 800, "items": [ { "item_id": "ring_of_vigor", "qty": 1 } ] },
      "boss_id": null                           // final-quest marker, from boss catalog
  } },
  { "type": "complete_quest", "quest_id": "q_amber_rubies" }
]
```

Field rules (enforced by the validator, §13.7):

| Action | Required | Constraints |
|---|---|---|
| `display_dialog` | `text` | 4–6 full sentences, 55–110 words preferred (validator ceiling 160 words), personality + point of view, no markdown; `mood` optional enum |
| `set_flag` | `flag` | `snake_case`; quest-bound flags must be declared flags; free flags become lore flags. Reserved `castle_variant` (Chronicler mode only, §6.2): `value` = catalog variant id (string) |
| `add_quest` | `quest{title, description, dungeon, flags[], reward}` | description non-empty ≤2 sentences; dungeon = known id or `"new"`+`new_dungeon{theme_id ∈ catalog, floors 1–4}`; 1–4 flags, `purpose ∈ {chest, door, teleport, monster}`; reward gold/items from catalog, scaled to level band |
| `give_item` / `take_item` | `item_id`, `qty ≥ 1` | catalog id (or `gold`/`shards`); `take_item` validated against inventory |
| `create_dungeon` | `theme_id`, `floors` | theme ∈ catalog; floors 1–4; engine assigns id + level (§12.3) |
| `complete_quest` | `quest_id` | quest must be `active` with all flags set — else rejected (dialog kept) |

### 13.3 System prompt (dialog mode, skeleton)

```
You are {npc.name}, {npc.role} in {town.name}. {npc.persona}
Speak in your voice: {npc.tone_hint}. Answer in character at length: write 4 to 6 full sentences (55 to 110 words), giving your own opinion, feelings, and point of view on the topic — never answer with a single line or only a word or two.
Campaign stage — {opening|early|late|final|complete}: {stage-specific stance toward the party}

You reply ONLY as a JSON array of actions — no prose, no markdown, no code fences.
Schema (one line per type):
  display_dialog: {"type":"display_dialog","text":"...","mood":"neutral|warm|grim|urgent|amused|fearful"}
  set_flag: {"type":"set_flag","flag":"snake_case","value":true}
  add_quest: {"type":"add_quest","quest":{"title":"...","description":"...","dungeon":"<id|new>",
             "new_dungeon":{"theme_id":"...","floors":1},"flags":[{"name":"...","purpose":"chest|door|teleport|monster","detail":"..."}],
             "reward":{"gold":N,"items":[{"item_id":"...","qty":N}]},"boss_id":"<id|null>"}}
  give_item / take_item: {"type":"give_item","item_id":"...","qty":N}
  create_dungeon: {"type":"create_dungeon","theme_id":"...","floors":1,"name":"..."}
  complete_quest: {"type":"complete_quest","quest_id":"..."}
Rules: use ONLY ids from the lists below; quests need a description, a dungeon, and 1–4 flags;
never invent themes, items, or bosses; reward gold is 0–2000 scaled to the level shown.

Reply rule: display_dialog text MUST be 4 to 6 full sentences (55 to 110 words) in your character's own voice, stating your opinion and point of view on the topic — do not give a one-line reply.
Question rule: the <player topic="..."> element in the context is the player's ACTUAL question — you MUST answer that exact question directly and specifically from your character's point of view. Do NOT repeat, reuse, or continue your previous answer: each turn is a fresh answer to the new question. A different topic asks a different question (greet / ask_dungeon_hint / ask_quest / request_work / rumors / farewell / free).
```

Persona/tone come from each NPC's `NpcProfile` (existing type) — this is what makes
dialog "in the tone of voice of the person the player has selected to talk to".

### 13.4 Context block (user message) — what gets passed

Per the design ask, every conversation turn passes: **triggered flags, active quests,
the dungeon list + selectable themes, the focused quest's description, and the last 5
dialogs between this person and the player about that quest.**

```xml
<world day="14" time="evening" gold="24850" shards="320" party_avg_level="24"/>
<story chapter="4" chapters="6" completed="3" stage="late">   <!-- M8 story/dialogue depth: book progress + dialogue stage -->
  <done n="1" title="..."/>                           <!-- completed chapters, arc order -->
  <current n="4" title="..."/>                        <!-- the chapter in play -->
</story>
<flags>                                  <!-- triggered flags, capped at 40, newest first -->
  <f name="bran_gave_frost_salve" day="12"/>
  <f name="rubies_recovered" quest="q_amber_rubies" day="13"/>
</flags>
<quests>                                 <!-- active + ready, capped at 8 -->
  <q id="q_amber_rubies" title="The Amber Rubies" status="active"
     dungeon="dg_crypt_01" pending_flags="rubies_recovered,slain_crypt_warden">
    Recover three amber rubies from the chest in the Forgotten Crypts.
  </q>
</quests>
<dungeons>                               <!-- campaign dungeon list, capped at 12 -->
  <d id="dg_crypt_01" name="The Forgotten Crypts" theme="crypt" floors="2" level="12" status="accessible"/>
</dungeons>
<themes>                                 <!-- full selectable theme catalog -->
  <t id="crypt" name="Forgotten Crypts" blurb="bone corridors, undead, cold"/>
  <t id="ember" name="Ember Depths" blurb="lava veins, fire spirits"/>
  <!-- ... all catalog themes ... -->
</themes>
<quest_focus>                            <!-- ONLY when the player topic targets a quest -->
  <quest id="q_amber_rubies">Recover three amber rubies…</quest>
  <recent_dialog>                        <!-- last 5 exchanges for THIS npc about THIS quest -->
    <turn who="player">The Ruler mentioned rubies. What do you know?</turn>
    <turn who="castle_ruler">Three rubies sleep in the crypt's cold dark…</turn>
  </recent_dialog>
</quest_focus>
<player topic="ask_dungeon_hint">What can you tell me about the dungeon I'm headed into?</player>
Answer the <player> question above in character, in fresh wording, directly addressing that question and topic; do not repeat your previous reply.
```

Budget: dialog-mode context ≤ ~600 tokens (caps above are the lever); chronicler mode
swaps `<flags>/<quests>` for prior quest summaries + boss catalog (§6.2). The trailing
plain-language reminder (M8 story/dialogue depth) sits after the XML so the small model
answers the actual `<player>` question rather than echoing its previous reply.

### 13.5 Dialog memory

Two stores per NPC (in `dialog/<npc_id>.json`):

1. **Rolling record** — last N exchanges (existing `RaonOptions.MaxHistoryTurns`), for
   continuity of the relationship.
2. **Quest-scoped excerpts** — exchanges tagged with a quest id; the **last 5** about the
   focused quest are what §13.4 passes. This keeps quest conversations coherent without
   bloating the window.

### 13.6 Grammar-constrained decoding

Output is constrained to the action schema with a **GBNF grammar** (mirrored from §13.2,
canonical copy in `LlmRpg.Inference/ActionGrammar.cs`):

- In-process: LLamaSharp grammar sampler (`llama_grammar` via the patched fork).
- Sidecar: `llama-server --grammar` (the server is game-dedicated, so one global grammar
  is fine — every mode emits the same action array).

**Think-aware root.** Thinking is always on (§13.1), so generation starts *inside* the
think block (the generation tail ends with `<think>\n`): reasoning tokens, then
`</think>`, then the JSON array. GBNF has **no negative lookahead**, so the reasoning
rule is a small substring-free DFA — "any characters up to, but not including,
`</think>`" — and the grammar engages on the array after it:

```gbnf
root         ::= ws think? ws action-array ws
think        ::= think-body "</think>" ws
# think-body: any characters up to (not including) "</think>" — substring-free DFA,
#             no lookahead needed; exact rule lives in ActionGrammar.cs
action-array ::= "[" ws (action ("," ws action)*)? ws "]"   # §13.2 schema, verbatim
```

The optional `think?` keeps the grammar deadlock-free if a backend ever suppresses the
block. Reasoning content is unconstrained by design — the grammar only engages on the
JSON. Exact DFA rules and tokenizer edge cases are validated in the golden harness
(§18); if the DFA proves fragile against the fork's grammar parser, llama.cpp's
lazy-grammar trigger mode (grammar engages after a trigger token) is the fallback.

Grammar guarantees *syntactic* validity; enums (themes, moods, purposes) are enumerated
in the grammar where practical; ids are validated semantically (§13.7) since the grammar
can't know campaign state. The `set_flag` value rule accepts `true | false | "…"` — the
string form exists only for Chronicler call 1's reserved `castle_variant` pick (§6.2).

### 13.7 Validation, repair, fallback (ActionValidator → ActionExecutor)

1. Parse JSON (grammar ⇒ syntax valid).
2. **Schema validate**: required fields, enums, `snake_case` flags, floors 1–4, qty ≥ 1,
   description length, reward caps.
3. **Semantic validate**: ids exist (theme/item/dungeon/quest/npc/boss); `complete_quest`
   preconditions; `take_item` inventory check; quest flags unique; story-quest `boss_id`
   ∈ catalog on final quest; reserved `castle_variant` value ∈ castle catalog
   (Chronicler mode only — rejected in dialog mode).
4. **Repair**: on failure, ONE retry appending the error ("Your last reply was invalid:
   unknown theme 'dungeon'. Reply with the JSON array only."). Seed bumped +1.
5. **Fallback**: still invalid → engine's canned-lines path for that NPC (existing
   behavior); state actions skipped; event logged for the golden-test harness (§18).

Rejected individual actions are dropped (not the whole array) when the rest is sound —
e.g., a bad `take_item` doesn't cancel the `display_dialog` beside it.

### 13.8 Modes

| Mode | System prompt | Expects | Trigger |
|---|---|---|---|
| **Dialog** (§13.3–13.4) | NPC persona | mostly `display_dialog`, sometimes state actions | every NPC conversation turn |
| **Chronicler** (§6.2) | arc author + castle variant + boss catalogs | `add_quest` (+ `create_dungeon`/inline; call 1 opens with the reserved `castle_variant` pick) | campaign creation, per-quest call |
| **Epilogue** (§6.4) | chronicler, campaign summary | single `display_dialog` | final boss defeated |

## 14. Data models (Core, deterministic)

`Campaign` · `Character` (race, class path, stats, skills, equipment, XP) · `Party`
(≤6 active) · `Quest` (§11.1) · `FlagRegistry` (declared + lore flags) · `DungeonFile`
(§12.4) · `ThemeDef` (catalog id, asset paths, item pool, party pool) · `MonsterParty`
(pool id, level band, scaled stats) · `BossDef` (catalog) · `ItemDef` (catalog, tier) ·
`Inventory` · `ActionModel` (the §13.2 schema as C# records — shared by Inference and
Game). All types live in `LlmRpg.Core` with zero external deps (§17).

## 15. Asset pipeline (pre-generated; LLM selects, never generates art)

### 15.1 Theme packs (§15 catalog, v1 ships 3: crypt / ember / frost)

Each `assets/themes/<id>/`: wall/floor/ceiling/door tilesets, ambience SFX + music loop,
decor sprites, **item pool** (theme-appropriate consumables/treasures), **monster party
pool** (3 level bands × 3–4 parties of 2–4 monsters, assembled from the theme's species
pool — §15.8), dungeon name fragments. Planned catalog (8 themes — purpose, elemental
hook, bosses, v1 priority): **§15.7**.

### 15.2 Item catalog

`assets/items.json`: id, name, tier (T1–T5 by level band), type (weapon/shield/head/
armor/accessory/consumable/material/treasure), stat mods, resistances, value, theme tags.
Shops, quest rewards, and dungeon chests all reference catalog ids.

### 15.3 Boss catalog (per-theme pools)

`assets/bosses.json`: pre-generated bosses grouped into **per-theme pools** — each
dungeon theme has **2–3 named bosses** (art, party composition + minions, resistances,
loot, name). Pooling by theme is what keeps repeated campaigns fresh: the final boss is
drawn from the final dungeon's theme pool (§6.2), so two campaigns that both use, say,
`crypt` can still end against different bosses. Names below are drafts (tunable).

| Theme | Boss pool (2–3 each) |
|---|---|
| `crypt` | Skeleton Warlord (prototype), Bone Sovereign, Plague King |
| `ember` | Ember Titan, Magma Lord, Cinder Matron |
| `frost` | Frost Mother, Glacier Monarch, Hoar Wraith |
| `gloomwood` | Gloomheart, Bramble Alpha, Spore Colossus |
| `sunken` | The Pale King, Drowned Marquis, Tidecaller |
| `arcane` | Vault Sentinel, Runebound Colossus, Mana Reaver |
| `iron` | Iron Golem King, Slag Behemoth, Rustlord |
| `storm` | Storm Herald, Thunder Monarch, Skyfall Revenant |

Selection: Chronicler mode may only pick `boss_id` from the **final dungeon theme's**
pool, and aligns the final dungeon's theme to the chosen boss (§6.2). Beyond the final
confrontation, any quest's `boss_id` (§11.2) may reference a boss from its dungeon
theme's pool — the Chronicler can seed a theme-pool boss as a mid-arc "champion"
(a scaled-down special encounter) for extra variety within a single run. Bosses may
additionally spawn with an affix (§15.9) — engine-rolled, so two campaigns sharing a
theme *and* boss still fight a different variant.

**v1 scope:** ship the 3 v1 themes' pools (crypt / ember / frost = 9 bosses); remaining
themes and their pools post-v1.

### 15.4 Portraits & character art

NPC portraits (12+ town NPCs; castle occupant portraits ship inside the variant packs,
§15.6) and character portraits keyed by race × class path (prototype anime-style art).
Generated once, mapped at runtime — `display_dialog` renders the speaker's portrait
beside the text box.

### 15.5 Monster battle art

Per theme party: battle sprite/portrait set (prototype: goblins + boss skeleton).
Generated once per theme pack; shared species (§15.8) reuse one art set across themes.
Affix variants (§15.9) need **no unique art** — they render as tint/particle/aura
overlays on the base sprite plus a name prefix.

### 15.6 Castle variant packs

Each castle variant (§7.1) is a pre-generated asset pack: town backdrop + location art
(exterior/interior), three occupant portraits (Ruler/Warden/Sage), ambient SFX, sigil/
banner UI art. Packs ship with the game; the campaign stores only the chosen variant id
(`campaign.json`) — assets are never generated at runtime.

### 15.7 Theme inventory (master production list)

Every pre-generated theme pack the game needs, grouped by **type**, with what each is
for. Selection: dungeon themes are chosen by the LLM per dungeon (§12); castle variants
by the LLM per campaign (§7.1); town + UI are fixed. This is the art-production
checklist — `v1` marks what ships first (dungeon v1 per §15.1/M7; castle v1 set is a
suggestion, tunable).

#### A. Dungeon theme packs (LLM-selected per dungeon — §12, §15.1)

Each pack: wall/floor/ceiling/door tilesets, ambience SFX + music, decor sprites, item
pool, monster party pool (3 level bands × 3–4 parties), monster battle art (§15.5),
dungeon name fragments. **Purpose** = visual identity + elemental-resistance gameplay
(§8.3) + themed item/monster pools + progression flavor. The early→late ordering also
guides the Chronicler when it picks story-quest themes (§6.2). Each theme carries a
2–3 boss pool (§15.3): the Chronicler draws the final `boss_id` from the final dungeon
theme's pool and aligns the theme to it (§6.2), so two campaigns sharing a theme still
end against different bosses.

| Theme | id | Purpose | Elemental hook | Bosses (§15.3) | v1 |
|---|---|---|---|---|---|
| Forgotten Crypts | `crypt` | Starter/early undead dungeons; baseline aesthetic (prototype's "Forgotten Crypts") | Holy / Dark | Skeleton Warlord +2 | ✓ |
| Ember Depths | `ember` | Mid-game volcanic depths | Fire | Ember Titan +2 | ✓ |
| Frost Hollows | `frost` | Mid-game frozen caverns | Ice | Frost Mother +2 | ✓ |
| Gloomwood Warrens | `gloomwood` | Beast/fungal warrens | Physical (slash/pierce) | Gloomheart +2 | — |
| Sunken Catacombs | `sunken` | Drowned royal halls | Physical (blunt) | The Pale King +2 | — |
| Arcane Vault | `arcane` | Magical construct vaults | Dark / Volt | Vault Sentinel +2 | — |
| Iron Bastion | `iron` | Dwarven ruin / golem foundry | Physical (blunt/pierce) | Iron Golem King +2 | — |
| Storm Spire | `storm` | Late-game lightning spire | Volt | Storm Herald +2 | — |

Elemental coverage across the catalog: fire, ice, volt, holy, dark, and physical are all
represented, so resistance-building (§8.3) has a counter-play target in every theme.

#### B. Castle variant packs (LLM-selected per campaign — §7.1, §15.6)

Each pack: town backdrop + location art (exterior/interior), three occupant portraits
(Ruler/Warden/Sage), ambient SFX, sigil/banner UI art. **Purpose** = the campaign's
narrative tone + *who tells the story* — the Ruler gives all story quests (§6.1), so the
variant decides the campaign's narrator; the LLM picks it to fit the premise (§6.2).
Occupant identities below are suggested archetypes (tunable).

| Variant | id | Purpose (tone / who rules) | v1 (suggested) |
|---|---|---|---|
| Royal Castle | `royal` | Classic medieval keep; noble lord, guard captain, court scholar — baseline tone | ✓ |
| Fairy Castle | `fairy` | Fairy-tale whimsy; fairy queen, moonlit warden, court sage | ✓ |
| Witch's Hut | `witch` | Dark fairy tale; witch, apprentice, bound spirit | ✓ |
| Obsidian Tower | `obsidian` | Villainous dark spire; lich lord, shadow warden, forbidden-text sage | ✓ |
| Sky Citadel | `sky` | Cloud fortress; sky lord, wind warden, storm scholar | — |
| Dragon Roost | `dragon` | Ashen peak roost; dragon lord, scaled warden, scale-scholar | — |
| Sunken Palace | `sunken_palace` | Drowned royal hall; flooded steward, tide warden, coral sage | — |
| Elfwood Court | `elfwood` | Living-tree hall; tree-father, thorn warden, dream sage | — |

#### C. Fixed themes (single, not chosen)

| Theme | Purpose | v1 |
|---|---|---|
| Town of Valoria | Hub backdrop + the 8 location arts (`prototype-town.jpeg`); one fixed town, always present | ✓ |
| UI theme | Ornate fantasy presentation across all screens — gold trim, parchment panels, dark-navy headers (all three prototypes); one fixed theme | ✓ |

### 15.8 Monster pools (per theme)

Each dungeon theme carries a **species pool**; monster parties (§15.1: 3 level bands ×
3–4 parties of 2–4 monsters) are assembled from the theme's species, weighted by level
band (early bands favor weak tropes, late bands favor elites). Species are common
fantasy tropes with deliberate **overlap** — the same creature lives in more than one
theme (goblins raid the forest *and* the crypt), so shared species reuse one battle-art
set (§15.5) and keep the production load down. Any spawn may additionally carry an
affix (§15.9). Names are drafts (tunable).

| Theme | Species pool |
|---|---|
| `crypt` | skeleton warriors/archers, zombies, ghouls, ghosts & wraiths, mummies, giant rats, cave bats, cave spiders, crypt goblins, crypt oozes |
| `ember` | fire imps, salamanders, magma worms, fire elementals, low demons, lava crabs, fire bats, ash zombies, magma oozes, phoenix (rare elite) |
| `frost` | ice skeletons, frost trolls, ice wraiths, winter wolves, ice elementals, yetis, ice spiders, frost giant-kin, snow bats, frozen oozes |
| `gloomwood` | forest goblins, wolves, giant spiders, bandits, myconids, shambling mounds, wild boars, harpies, werewolves, cave bats |
| `sunken` | drowned, murlocs, giant crabs, drowned sharks, sirens, eels, drowned knights, jellyfish, giant leeches, sunken oozes |
| `arcane` | arcane constructs, floating eyes, wisps, mimics, rune golems, clay golems, shield guardians, corrupted familiars, arcane oozes |
| `iron` | iron golems, stone golems, fallen dwarves, rust monsters, fire elementals, mine goblins, buried skeletons, steam spirits, sewer rats, orcish raiders |
| `storm` | lightning elementals, wind elementals, thunderbirds, storm harpies, storm giants, cloud serpents, gale spirits, wind drakes |

**Shared species (overlap map — one art set, §15.5):**

| Species | Themes |
|---|---|
| Goblins | crypt, gloomwood, iron |
| Skeletons / undead | crypt, frost, iron, sunken (drowned knights) |
| Giant rats | crypt, iron |
| Bats | crypt, gloomwood, ember (fire), frost (snow) |
| Spiders | crypt (cave), gloomwood (giant), frost (ice) |
| Wolves | gloomwood, frost (winter) |
| Elementals | ember (fire), frost (ice), storm (lightning/wind), iron (fire) |
| Golems | arcane, iron |
| Harpies | gloomwood, storm |
| Oozes / slimes | crypt, ember, frost, sunken, arcane (theme variants) |

### 15.9 Affix/modifier system (monsters + bosses)

Affixes multiply variety cheaply so repeated themes and bosses don't feel identical: a
**base** species (monster §15.8 or boss §15.3) can spawn with an **affix** — a modifier
that changes its stats, resistances, behavior, visuals, and loot. This is the engine's
job, not the LLM's (§2, pillar 3): affixes are rolled by **seeded RNG** (campaign seed +
spawn index), so they're deterministic, save-friendly, and replayable. The LLM never
picks affixes.

**Rules:**

- Most base spawns are unmodified; ~25% (tunable) carry one affix. Elites and the final
  boss are more likely to carry one (bosses: engine-rolled, so two campaigns sharing a
  theme *and* boss still fight a different variant).
- Affix choice is weighted by theme (elemental affixes favor matching themes — Infernal
  on `ember`, Glacial on `frost` — while generic affixes are always available). One
  affix per spawn by default; rare elite/boss spawns may stack two (tunable).
- Affixed spawns roll **bonus loot** (risk/reward).
- Presentation: name prefix + tint/particle/aura overlay on the base sprite (no unique
  art, §15.5) + a battle-log line ("An Infernal Goblin emerges!"); the affix shows on
  the target strip / boss banner as a status chip (prototype-faithful, §9).

**Affix table (12; extensible — e.g. Regenerating, Shielded, Splitting are easy adds):**

| Affix (prefix) | Kind | Effect | Visual |
|---|---|---|---|
| Infernal | Elemental | +volt→fire dmg, fire resist; burns on hit | Ember tint, flame particles |
| Glacial | Elemental | +ice dmg, ice resist; chance to freeze | Frost tint, snow particles |
| Tempest | Elemental | +volt dmg, volt resist; chance to stun | Spark particles, crackle |
| Radiant | Elemental | +holy dmg, holy resist; +dmg vs undead | Glow, halo |
| Umbral | Elemental | +dark dmg, dark resist; dims light | Shadow tint |
| Vicious | Physical | +ATK, +CRT | Red aura |
| Armored | Physical | +DEF, damage reduction | Metallic sheen |
| Brute | Physical | +HP, larger, +melee dmg | Enlarged sprite |
| Swift | Physical | +EVA, first strike, earlier initiative | Motion blur |
| Enraged | Behavioral | Enrages below 50% HP (+dmg/speed) | Pulsing red aura |
| Venomous | Behavioral | Poison DoT on hit | Green tint, drips |
| Cursed | Behavioral | Inflicts curse on hit (Cathedral removes, §7) | Dark runes |

## 16. UI (prototype-faithful)

- **Title/Campaign screen**: continue current / load old / new campaign (name, premise —
  the Chronicler picks the castle variant, revealed after generation, §7.1) + settings.
- **Town** (`prototype-town.jpeg`): location menu (LB/RB sections), backdrop art, day/
  time + currency header, party bar (HP/TP), controller hints.
- **Dialog**: large NPC portrait + text box + typewriter effect (scaffold v0 already
  streams/typewrites); mood tint; topic menu; free-text toggle. "Thinking…" indicator;
  >3 s shows NPC flavor ("Bran squints at the map…").
- **Status** (`prototype-stat-screen.jpeg`): tabs per member, all panels per §8.3.
- **Dungeon crawl**: first-person grid view (confirmed, sign-off §19.2 #1) textured by
  theme tilesets + minimap; move cell-by-cell; tile events (chest/door/teleport/trigger/
  stairs); random-encounter cut-in (§12.8).
- **Battle** (`prototype-dungeon-crawl.jpeg`): full layout per §9.
- **Quest journal** (Y on town/status): visible quests only; story quests appear as they
  unlock; pending-flag checklist per quest.
- **Shops/Guild/Cathedral**: deterministic menus (§7, §10).

## 17. Code architecture (maps onto the existing repo)

Dependency direction: `Game → Inference → Core`; Core has no dependencies.

```
src/LlmRpg.Core/           NEW — pure domain, net10.0, zero deps (headless-testable)
  Models/        Campaign, Character, Party, Quest, FlagRegistry, ItemDef, Inventory…
  Classes/       ClassTree, progression, stat derivation
  Dungeons/      DungeonGenerator (path crawl §12.2), ThemeCatalog, QuestBinder (§12.6),
                 DungeonFile IO (§12.4), tile codes (§12.7)
  Combat/        CombatEngine (deterministic, seeded), damage model, initiative
  Actions/       GameAction records (§13.2 schema), ActionValidator, ActionExecutor
  Save/          SaveRepository (campaign dirs §5.2), atomic writes
src/LlmRpg.Inference/      EXTEND — existing backends/session/engine unchanged in spirit
  RaonActionEngine.cs      action-mode requests (mode + context in, raw JSON array out);
                           reuses IRaonBackend streaming + buffering + fallback chain
  ContextBuilder.cs        world state → §13.4 XML context blocks (+ token caps)
  ActionGrammar.cs         GBNF grammar (§13.6)
  PromptTemplates.cs       dialog / chronicler / epilogue system prompts (§13.3, §6.2)
  RaonDialogueEngine.cs    grows RequestAsync(mode, npc, context, playerText); AskAsync kept
src/LlmRpg.Game/           EXTEND — MonoGame presentation
  Scenes/        Title, Town, Dialog, Dungeon, Battle, Status, Shop, Guild, Cathedral,
                 LabyrinthEntrance, Chronicle (epilogue overlay)
  Ui/            PortraitPanel, TextBox (typewriter), PartyBar, Minimap, ActionMenu,
                 QuestJournal, CurrencyHeader
  (Game1.cs Maren scaffold scene is replaced by the Town/Dialog scenes; its threading
   contract — engine work on Task.Run, render thread only reads buffered state — carries)
assets/                    themes/ portraits/ monsters/ bosses/ items.json npcs.json classes.json
tests/
  LlmRpg.Core.Tests        NEW — generator determinism, QuestBinder, combat sims, save round-trip
  LlmRpg.Inference.Headless EXTEND — action-mode golden tests (§18)
```

Threading: `ActionExecutor` and all inference run on thread-pool tasks; UI consumes
completed actions via buffered events (scaffold pattern). Dungeon carving is fast
(<100 ms) but still runs off the render thread.

## 18. Testing strategy

- **Core (deterministic)**: seeded generator invariants (connectivity, dead-end counts,
  reachability), QuestBinder placements, combat simulations, save round-trips, level
  scaling curves. No LLM, no display — runs in CI.
- **Action golden harness** (headless, existing harness extended): recorded Raon outputs
  + synthetic edge cases → validator pass/fail rates; grammar-validity fuzz (malformed
  JSON, unknown ids, oversized rewards). Target: **<5% of turns invalid after one repair**;
  failure corpus feeds prompt/grammar tweaks.
- **Thinking-on validation** (§13.1): golden harness confirms grammar validity with the
  think preamble (reasoning DFA + JSON) on dialog and chronicler modes; reasoning length
  stays within the output caps; `ThinkStripper` leaks no reasoning into stored history.
- **Latency budget checks**: context-size vs prefill-time table on CPU and Vulkan
  (session1.md §10.5 numbers as baseline); alert when dialog-mode context exceeds cap.
- **Playtest gates**: M3 (conversation coherence), M6 (arc coherence across the 4–8
  quest arc).

## 19. Risks & open questions

### 19.1 Risks

| # | Risk | Mitigation |
|---|---|---|
| R1 | Small model (1.5B effective) produces invalid/malformed action JSON | Think-aware grammar-constrained decoding (§13.6) + validator + 1 repair + canned fallback (§13.7); golden harness tracks failure rate |
| R2 | Story arc incoherence across quests | Iterative chained generation with prior-quest context (§6.2); bounded descriptions; M6 playtest gate |
| R3 | CPU-only machines: ~12 s per 1,000-token prompt (§10.5) | Dialog context ≤600 tokens; chronicler one-time behind loading screen; GPU recommended in settings |
| R4 | Context growth (flags/quests/dungeons) | Hard caps (§13.4); quest-scoped last-5 excerpts (§13.5) |
| R5 | Theme-pack art is the biggest content lift | 3 themes at M7; all assets pre-generated; LLM only selects ids |
| R6 | LLM hallucinates ids (themes/items/dungeons) | Ids only ever come from passed lists; validator rejects unknown ids → repair |
| R7 | Player frustration (TPK, dead ends, quest stuck) | Cathedral revive + gold penalty; quest journal checklist; hints from town NPCs |
| R8 | Licensing | Apache-2.0 model + fork attribution (NOTICE) when bundling — carried from README |

### 19.2 Open questions — resolved (sign-off, v0.10)

All nine questions from the v0.9 draft are settled; decisions are folded into the body
sections cited:

1. **Dungeon view** → **first-person grid view** + minimap (§16).
2. **Random encounters** → **on**: step-counted intervals rolled on dungeon entry; every
   N steps a random theme-pool party attacks (§12.8, §9).
3. **TPK penalty** → Cathedral revive + 10% gold loss; dungeon state persists (§9).
4. **Story arc length** → **4–8 quests**; each quest covers one dungeon — the dungeon
   chain is the progression mechanism (§6.1, §6.3).
5. **Level cap** → hard cap **100** per character; the campaign is paced so each dungeon
   takes ~4–8 level gains to beat (§6.3, §8.2, §12.3).
6. **Dialog input** → topic menu + optional free text — shipped as a test; may change
   post-v1 (§7).
7. **Character creation** → seeded roster + rename; new level-1 characters hireable at
   the Guild Hall; every player character renameable (§8.1).
8. **Language** → English default; generated campaign content selectable between
   English, Japanese, Chinese Simplified, Spanish, French and German at campaign
   creation (§5.1).
9. **Blacksmith** → deterministic recipes (§10).

### 19.3 Non-goals (v1)

Mobile, multiplayer, voice/TTS, modding, localization of UI/static catalogs beyond
generated campaign content, runtime art/music generation, cloud features.

## 20. Milestones

| Milestone | Scope | Acceptance |
|---|---|---|
| **M0** (done) | Inference spikes + scaffold v0 (session1.md) | Headless 3-turn test green on CPU + Vulkan |
| **M1** | `LlmRpg.Core`: class tree, characters, dungeon generator + QuestBinder, combat, saves | Headless tests green; seeded maps deterministic & connected |
| **M2** | Town hub: 8 locations, deterministic shops, guild recruit/party, status screen, title + campaign lifecycle (placeholder arc), saves | Playable town loop with no LLM |
| **M3** | LLM dialog: action engine (grammar, context builder, validator, repair), dialog scene (portrait + typewriter), tavern/inn/castle NPCs with world context | Conversations in character; hints reference real dungeon state; <5% invalid after repair |
| **M4** | Quests & flags: add_quest + inline dungeon creation, flag binding, give/take/complete, reward + next-quest loop, journal visibility | Worked example (§11.3) playable end-to-end |
| **M5** | Dungeon crawl: exploration scene, battles, random encounters (§12.8), scaling, persistence, travel list | Dive → fight → flag → return loop playable |
| **M6** | Story arc: chronicler generation, boss selection, final confrontation, epilogue; campaign continue/old/new | Full campaign playable start → epilogue |
| **M7** | Content & polish: 3 theme packs, portrait set, balance pass, latency tuning, CPU fallback path | Ship-candidate playtest |

Early de-risking POCs (§21): **POC 1** (campaign generator + grid-map validator) runs
against M1's generator; **POC 2** (dungeon walkthrough, no combat) precedes M5's
exploration half.

## 21. Proofs of Concept (POCs)

Early de-risking artifacts — small, throwaway-able builds that validate the two
hardest-to-reverse systems before full implementation: the random level generator
(§12) and the exploration scene (§16). Both build on `LlmRpg.Core` code (no logic
duplicated), so what gets validated is the real implementation, and both have a
headless-first run path.

### 21.1 POC 1 — Campaign generator + grid-map validator

**Goal:** create a new campaign end-to-end and inspect its dungeons as grid maps,
validating the random level generator (§12.2) before combat/town/exploration exist.

**Scope:**

- Campaign-creation path: campaign saves (`campaign.json`, party, inventory — §5.2),
  the seeded story arc (real Raon Chronicler when a model is available; a deterministic
  stub arc otherwise — this POC's point is the generator, not LLM quality), story
  dungeon carving (§12.2–12.4), and QuestBinder placements (§12.6).
- Grid-map viewer: render each floor as a grid — ASCII console output for headless
  runs, plus an optional simple MonoGame window (tile glyphs per §12.7 codes, legend,
  coordinates, per-floor paging).
- Batch mode: generate N campaigns × seeds × themes × floor counts × levels for
  comparison, dumping statistics.

**Acceptance (what it validates):**

- Connectivity: BFS from the entrance reaches the exit, every dead end, and every
  quest trigger (the §12.2 step-6 invariant).
- Dead-end distribution: ≥3 dead ends per floor (target); features follow the §12.2
  weight table (monster/chest/door/teleport/decor).
- Stairs & entrance: down-stairs on floors < N, up-stairs on floors > 1, entrance on
  floor 1.
- QuestBinder: flag placements land on valid tiles (chest on a dead end, etc.) and map
  files round-trip (§12.4).
- Determinism & variety: same seed → identical map; different seeds → no duplicate
  maps across the batch.
- Scaling: monster party stats follow the level bands (§12.3).

**Out of scope:** LLM quality (stub arc fine), render fidelity, combat, town.

### 21.2 POC 2 — Dungeon walkthrough (no combat)

**Goal:** pick a dungeon from a campaign and walk it floor-to-floor, validating
exploration before combat exists.

**Scope:**

- Dungeon selection from the campaign's travelable list (§12.5) — minimal list UI
  (front-runs the M2 Labyrinth Entrance entry).
- Grid navigation: cell-by-cell movement (keyboard + gamepad), wall/door collision,
  first-person view with theme tilesets (placeholder colors if theme packs aren't
  ready), minimap (§16).
- Tile interactions, non-lethal: chests open (item toast), locked doors show
  locked/unlocked state (flag-driven, §11.2), teleport tiles warp, stairs change
  floors. Quest trigger tiles show a "monster here — combat TBD" marker instead of
  starting a battle; a "simulate victory" button fires the flag so the flag flow is
  validated without combat.
- Persistence: visited tiles / opened chests / unlocked doors / flag state saved per
  dungeon (§12.5); re-entry resumes.

**Acceptance (what it validates):** movement/collision feel, view + minimap
readability, floor transitions, tile-event wiring (QuestBinder ↔ flags ↔ saves),
theme-texture legibility, frame rate on target hardware.

**Out of scope:** combat, battle screen, loot tables beyond chest items, NPC dialog.

---

*Spec owner: markc. Reviewers: sign off §19.2 questions, then M1 starts.*