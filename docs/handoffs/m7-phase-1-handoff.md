# M7 handoff — Phase 1 complete (content data: art map, boss extension, portrait keys, manifest skeleton, affix engine; 59 suites; phase 2 next)

**Date:** 2026-12-24 · **Handed off after:** Phase 1 (T1.1–T1.5) · **Commit:** `1e840fa` (full `1e840faafe955271560809c9b98351316f1bedde`, parent `f68f139`) · **Plan:** `docs/plans/m7.md` (§2.4 T1.1–T1.4 ticks rode the phase commit per rule 5 — M7 house style; the T1.5 checklist line was APPENDED at the commit, exact text: ``- [x] T1.5 — Affix engine: §15.9 table + seeded roll + theme weighting + stacking + pure transforms (+ `AffixesTests`, suite 59 — reconciliation-added card)`` — the D10 append precedent; T1.5 had no original §2.4 line because it was reconciliation-added). This doc commits on its own right (plan rule 4).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performed NO actions itself — every action (baseline verification run, the T0.1 card, the T0.2 card + its citation fix, gate runs, the plan ticks, both commits, this doc) was delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating deviations, and composing the next delegation. **Carried into every future phase/milestone handoff.**

**Phase 1 ran FULLY DELEGATED** — the baseline checks, the T1.1–T1.5 card dispatches, every gate run, the phase-1 commit (with its hardened pre-flight), and this doc — all delegated to subagents; the orchestrator's own work was reviewing reports, adjudicating deviations, and composing dispatches. Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-24. **HEAD:** `1e840fa` (`feat(m7): phase 1 — content data (art map, boss extension, portrait keys, manifest, affix engine; 59 suites)`); chain `1e840fa` → `f68f139` → `0103dd7` → `8932364`. Working tree CLEAN at `1e840fa` before this doc (this doc commits separately as `docs(handoff)` per rule 4).
- **Suite progression:** 56 (M6 sign-off) → 57 (T0.1 `AssetManifestTests`) → 58 (T1.1 `MonsterArtMapTests`) → **59** (T1.5 `AffixesTests`); phase-2 target 60 (T2.1 `BalanceTests`; T2.2/T2.3/T2.4 append — no new suites); phase-6 target 61 (T6.1 `M7AcceptanceTests`).
- **Phase-1 end state:** HEAD `1e840fa`; build `Build succeeded. 0 Warning(s) 0 Error(s)`; `[runner] 59 suite(s), 0 failure(s). OK`; tree clean; no game processes; port 1234 (the owner's llama-swap proxy — pre-existing, ~15h uptime at commit time) / real XDG dir / POC fixture dirs untouched.
- **Phase-1 commit numstat:** 11 files, +4077/−26 — `assets/README.md` +152; `assets/asset-manifest.json` +168; `docs/plans/m7.md` +5/−4; `PortraitCatalog.cs` +251; `Affixes.cs` +990; `BossCatalog.cs` +103/−11; `MonsterArtMap.cs` +296; `AffixesTests.cs` +862; `AssetManifestTests.cs` +624/−11 (T1.3 +260, T1.4 append ~+350, Pin 8 comment cleanup); `BossCastleTests.cs` +208; `MonsterArtMapTests.cs` +418.

## Gate evidence

(Delegated runs at the commit pre-flight, working tree at `1e840fa`'s parent)

- Build → `Build succeeded. 0 Warning(s) 0 Error(s)`; suite run → exit 0, `[suite] AffixesTests … ok`, tail `[runner] 59 suite(s), 0 failure(s). OK`.
- Content checks (the concurrent-writer safeguard): manifest = **116** `"path"` entries; `decor_0` count = **9** (decor_01..03 × 3 themes — no decor_04); castle backdrops = `castles/{royal,fairy,witch,obsidian}/town_backdrop.png` ×4 (zero `castles/*/backdrop.png`); `.wav` = **10**, `.mp3` = **0**; all 12 affix ids present in `Affixes.cs`; `git diff docs/plans/m7.md` = the 4 checkbox flips only (line text byte-identical); no binaries anywhere (`assets/` = npcs.json + the two new text files); nothing staged pre-flight.
- Commit pre-flight (UNKNOWN-WRITER): HEAD + branch + exact 11-entry status + empty staged diff — all exact; status byte-identical across FOUR sampling points (pre-flight, post-gates, pre-stage re-check, post-commit) — no writer interference; post-commit status EMPTY.

## What phase 1 shipped

### T1.1 `MonsterArtMap` (suite 57 → 58)

**Files:** `src/LlmRpg.Core/Dungeons/MonsterArtMap.cs` (new) + `tests/LlmRpg.Core.Tests/MonsterArtMapTests.cs` (new). Species→art-key map over ThemeCatalog's 32 distinct v1 species → **22 keys** (the §15.8 shared-family saving, R5's production-load point).

**Public surface (exact signatures, from the code):**

```csharp
// src/LlmRpg.Core/Dungeons/MonsterArtMap.cs — namespace LlmRpg.Core.Dungeons (T1.1)
public static string ArtKeyForSpecies(string themeId, string speciesId)
public static IReadOnlyList<string> ArtKeysForTheme(string themeId)
public static IReadOnlyList<string> AllArtKeys { get; }
public static IReadOnlyList<string> ThemesOf(string artKey)
```

**`AllArtKeys` — the exact 22-key sequence** (pinned by `MonsterArtMapTests`; the manifest `monsters` section ships in this order):

`rat, bat, undead_skeleton, goblin, spider, zombie, ooze, ghoul, wraith, ghost, mummy, fire_imp, lava_crab, salamander, magma_worm, elemental, low_demon, phoenix, wolf, frost_troll, yeti, frost_giant_kin`

**Per-theme key counts:** crypt 11 / ember 10 / frost 10.

**Species→key mapping table (the §15.8 overlap contract — 32 distinct species → 22 keys):**

- **crypt (12 species → 11 keys):** giant_rat→rat; cave_bat→bat; skeleton_warrior→undead_skeleton; skeleton_archer→undead_skeleton; crypt_goblin→goblin; cave_spider→spider; zombie→zombie; crypt_ooze→ooze; ghoul→ghoul; wraith→wraith; ghost→ghost; mummy→mummy.
- **ember (10 species → 10 keys):** fire_imp→fire_imp; fire_bat→bat; lava_crab→lava_crab; salamander→salamander; magma_ooze→ooze; magma_worm→magma_worm; ash_zombie→zombie; fire_elemental→elemental; low_demon→low_demon; phoenix→phoenix.
- **frost (10 species → 10 keys):** winter_wolf→wolf; snow_bat→bat; ice_spider→spider; ice_skeleton→undead_skeleton; frozen_ooze→ooze; frost_troll→frost_troll; ice_wraith→wraith; ice_elemental→elemental; yeti→yeti; frost_giant_kin→frost_giant_kin.

Shared keys (7): bat, undead_skeleton, spider, ooze, elemental, zombie, wraith; every other species keeps its own key (15 own keys). The §15.8 overlap-table rows are authoritative; zombie (crypt zombie + ember ash_zombie) and wraith (crypt wraith + frost ice_wraith) are documented same-creature extensions per the §15.8 intro principle; the golem/harpy rows have no v1 species.

### T1.2 `BossDef` extension + 9-boss fill

**Files:** `src/LlmRpg.Core/Dungeons/BossCatalog.cs` (+103/−11) + `tests/LlmRpg.Core.Tests/BossCastleTests.cs` (+208/−0 append-only).

**Extended `BossDef` record signature (trailing optional params — D5 source-compatible; the three original parameters stay positional):**

```csharp
// src/LlmRpg.Core/Dungeons/BossCatalog.cs — T1.2 extension
public record BossDef(
    string Id,
    string Name,
    string ThemeId,
    IReadOnlyList<string>? MinionSpecies = null,
    int MinionCountMin = 0,
    int MinionCountMax = 0,
    CharacterResistances? Resistances = null,
    IReadOnlyList<string>? LootItemIds = null,
    int LootShards = 0,
    string? ArtKey = null);
```

**The 9-boss filled data (from `BossCatalog.All`, catalog order):**

| Boss | Theme | MinionSpecies | Band | Resistances | LootItemIds | LootShards | ArtKey |
|---|---|---|---|---|---|---|---|
| skeleton_warlord (Skeleton Warlord) | crypt | skeleton_warrior, skeleton_archer | 1–2 | null | bone_dust, crypt_coin_pouch | 2 | skeleton_warlord |
| bone_sovereign (Bone Sovereign) | crypt | skeleton_warrior, skeleton_archer, ghoul | 2–3 | null | crypt_coin_pouch, tomb_relic | 2 | bone_sovereign |
| plague_king (Plague King) | crypt | zombie, ghoul, crypt_ooze | 2–3 | null | tomb_relic, chalk_of_warding | 3 | plague_king |
| ember_titan (Ember Titan) | ember | fire_elemental, lava_crab, fire_imp | 2–4 | null | cinder_gem, fire_remedy, magma_pearl | 3 | ember_titan |
| magma_lord (Magma Lord) | ember | magma_ooze, magma_worm, fire_elemental | 2–3 | null | cinder_gem, magma_pearl | 3 | magma_lord |
| cinder_matron (Cinder Matron) | ember | fire_imp, salamander, ash_zombie | 1–3 | null | cinder_gem, fire_remedy | 2 | cinder_matron |
| frost_mother (Frost Mother) | frost | ice_wraith, snow_bat, frost_troll | 2–3 | null | glacier_gem, rime_pearl | 3 | frost_mother |
| glacier_monarch (Glacier Monarch) | frost | ice_skeleton, ice_elemental, yeti | 2–4 | null | glacier_gem, rime_pearl, warming_salve | 4 | glacier_monarch |
| hoar_wraith (Hoar Wraith) | frost | ice_wraith, snow_bat, ice_spider | 1–2 | null | glacier_gem, warming_salve | 2 | hoar_wraith |

**Key facts:** `Resistances = null` for all 9 (inherit the theme hook); `ArtKey = id` for all 9; loot picks all from the boss's OWN ThemeCatalog item pool within tier bands (crypt T1–T2, ember/frost T2–T3); `MonsterStats.ForBoss` proven byte-identical (data-only guard asserted for 9 bosses × levels 5/15/30 — single elite, no minion combatants); **composition stays CATALOG-ONLY for v1** (see Corrections below).

### T1.3 `PortraitCatalog`

**Files:** `src/LlmRpg.Core/Assets/PortraitCatalog.cs` (new, 251 lines) + `AssetManifestTests.cs` append (+260/−0).

**Public API (exact, from the code):**

```csharp
// src/LlmRpg.Core/Assets/PortraitCatalog.cs — namespace LlmRpg.Core.Assets (T1.3)
public static IReadOnlyList<string> CharacterPortraitKeys { get; }  // the 16 stems, production order
public static IReadOnlyList<string> V1CastleVariants { get; }       // ["royal", "fairy", "witch", "obsidian"]
public static IReadOnlyList<string> OccupantRoles { get; }          // ["ruler", "warden", "sage"]
public static string CharacterPortraitKey(string race, string classId)  // portraits/characters/{race}_{basePath}.png
public static string NpcPortraitKey(string npcId)                        // portraits/npc/{npcId}.png
public static string? CastleOccupantKey(string variantId, string role)   // castles/{variant}/occupants/{role}.png; null for a non-v1 variant
```

**The 16 character stems (shipped order — race order human/elf/dwarf/halfling × base-path order fighter/mage/acolyte/rogue):** human_fighter, human_mage, human_acolyte, human_rogue, elf_fighter, elf_mage, elf_acolyte, elf_rogue, dwarf_fighter, dwarf_mage, dwarf_acolyte, dwarf_rogue, halfling_fighter, halfling_mage, halfling_acolyte, halfling_rogue.

**The 12 occupant paths:** castles/royal/occupants/ruler.png, castles/royal/occupants/warden.png, castles/royal/occupants/sage.png, castles/fairy/occupants/ruler.png, castles/fairy/occupants/warden.png, castles/fairy/occupants/sage.png, castles/witch/occupants/ruler.png, castles/witch/occupants/warden.png, castles/witch/occupants/sage.png, castles/obsidian/occupants/ruler.png, castles/obsidian/occupants/warden.png, castles/obsidian/occupants/sage.png.

**The 10 roster ids:** guildmaster, innkeeper, inn_patron, barkeep, drunkard, veteran_patron, priest, castle_ruler, castle_warden, castle_sage.

**Key facts:** all three methods return FULL repo-relative `.png` paths (the orchestrator's shape pin — the §5 sketch's comments were inconsistent); non-v1 variant → null (D8 placeholder); race vocabulary human/elf/dwarf/halfling; base paths fighter/mage/acolyte/rogue; branch/elite walk to their base path via ClassDef.ParentId.

### T1.4 Manifest skeleton + owner README

**Files:** `assets/asset-manifest.json` (new, 168 lines) + `assets/README.md` (new, 152 lines) + `AssetManifestTests.cs` append (~+350, six `CheckRealManifest*` sections) + the Pin 8 comment cleanup (3 stale "until T1.3" refs → past tense).

**Structure: 116 entries = 106 PNG + 10 WAV** — themes 3×6 (tileset + decor_01..03 + ambience.wav + music.wav) = 18; monsters 22 (AllArtKeys order); bosses 9 (BossCatalog.All order); npc_portraits 10 (roster order); character_portraits 16 (CharacterPortraitKeys order); castles 4×8 (town_backdrop + exterior + interior + 3 occupants + ambient.wav + sigil) = 32; town 9 (backdrop + 8 location arts, §7 order). Audio `.wav` throughout (MP3 accepted per D3 pending T4.3's empirical verdict).

**Key facts:** `Missing` assertion PRESENCE-CONDITIONAL (computed from the filesystem at test time — the phase-0 pin, verbatim: "absent → listed, present → not listed, so the placeholder contract stays pinned while generated binaries land later without breaking the suite"); README = the owner drop-in checklist (per-kind formats/dimensions — krea2 baseline 512×512, backdrops 1024×600 — drop-in procedure with the honest T4.1 staging note, krea2 provenance attestation feeding NOTICE, placeholder behavior incl. the portrait initials chain, D8 non-v1 scope, rule-9 reminder).

### T1.5 Affix engine (suite 58 → 59)

**Files:** `src/LlmRpg.Core/Combat/Affixes.cs` (new, 990 lines) + `tests/LlmRpg.Core.Tests/AffixesTests.cs` (new, 862 lines).

**Full public API surface (exact, from the code):**

```csharp
// src/LlmRpg.Core/Combat/Affixes.cs — namespace LlmRpg.Core.Combat (T1.5)
public enum AffixKind { Elemental, Physical, Behavioral }
public enum AffixSpawnClass { Normal, Elite, Boss }

public record AffixStatBonus(int HpPercent, int AtkPercent, int DefPercent, int CrtPoints, int EvaPoints, int AgiPoints);
public record AffixStatusHook(StatusEffectKind Status, double BaseChance);
public record AffixEnrageHook(double HpThreshold, int AtkPercent, int AgiPoints);
public record AffixVisualData(string Descriptor, string Tint, string Particle, string Aura, string StatusChipLabel, bool Enlarged);
public record AffixDef(
    string Id,
    string Name,
    AffixKind Kind,
    AffixStatBonus Stats,
    string? BonusDamageElement,
    int BonusDamagePercent,
    string? ResistanceAxis,
    int ResistanceMagnitude,
    IReadOnlyList<AffixStatusHook> StatusHooks,
    AffixEnrageHook? Enrage,
    int DamageReductionPercent,
    bool FirstStrike,
    int UndeadBonusPercent,
    AffixVisualData Visual);
public record BonusLootRoll(int ExtraItemCount, int BonusShards);

public static class Affixes
{
    public static IReadOnlyList<AffixDef> All { get; }
    public static AffixDef? Find(string? id)
    public static long RollSeed(long campaignSeed, int spawnIndex)
    public static IReadOnlyList<AffixDef> Roll(
        string themeId, long campaignSeed, int spawnIndex, AffixSpawnClass spawnClass)
    public static Combatant Apply(Combatant enemy, IReadOnlyList<AffixDef> affixes)
    public static BonusLootRoll RollBonusLoot(SeededRng rng, int affixCount)
    public static string BattleLogLine(AffixDef affix, string monsterName)
    public static string ArticleFor(string affixName)
}
```

**The ONE tunable block (values as shipped):**

| Constants | Values as shipped |
|---|---|
| Carry chances | `NormalCarryChance = 0.25`; `EliteCarryChance = 0.50`; `BossCarryChance = 0.75` |
| Stacking | `StackProbability = 0.25`; `MaxStackCount = 2` |
| Theme weights | `GenericWeight = 1.0`; `MatchingThemeWeight = 4.0`; `OffThemeElementalWeight = 0.25` |
| Elemental magnitudes | `ElementalBonusDamagePercent = 15`; `ElementalResistanceMagnitude = 10`; `UndeadBonusPercent = 25` |
| Hook chances | `InfernalBurnChance = 1.0`; `GlacialFreezeChance = 0.25`; `TempestStunChance = 0.25`; `VenomousPoisonChance = 1.0`; `CursedCurseChance = 1.0` |
| Physical magnitudes | `ViciousAtkPercent = 20`; `ViciousCrtPoints = 10`; `ArmoredDefPercent = 25`; `ArmoredDamageReductionPercent = 15`; `BruteHpPercent = 40`; `BruteAtkPercent = 15`; `SwiftEvaPoints = 8`; `SwiftAgiPoints = 3` |
| Enraged | `EnrageHpThreshold = 0.5`; `EnrageAtkPercent = 25`; `EnrageAgiPoints = 3` |
| Bonus loot | `BonusExtraItemBaseMaxExclusive = 3`; `BonusExtraItemsPerAffix = 1`; `BonusShardChancePerAffix = 0.5`; `BonusShardAmount = 5` |

**The 12-affix table (as shipped — `Affixes.All` order; the §15.9 production contract):**

| # | id | Name | Kind | Effects | Visuals (Descriptor / Tint / Particle / Aura / chip / Enlarged) |
|---|---|---|---|---|---|
| 1 | infernal | Infernal | Elemental | +15% fire dmg; fire resist +10; Burn hook @ 1.0 | "Ember tint, flame particles" / ember / flame / — / Infernal / no |
| 2 | glacial | Glacial | Elemental | +15% ice dmg; ice resist +10; Freeze hook @ 0.25 | "Frost tint, snow particles" / frost / snow / — / Glacial / no |
| 3 | tempest | Tempest | Elemental | +15% volt dmg; volt resist +10; Stun hook @ 0.25 | "Spark particles, crackle" / — / spark / crackle / Tempest / no |
| 4 | radiant | Radiant | Elemental | +15% holy dmg; holy resist +10; +25% dmg vs undead | "Glow, halo" / — / — / "glow, halo" / Radiant / no |
| 5 | umbral | Umbral | Elemental | +15% dark dmg; dark resist +10 | "Shadow tint" / shadow / — / — / Umbral / no |
| 6 | vicious | Vicious | Physical | Atk +20%; Crt +10 | "Red aura" / — / — / "red aura" / Vicious / no |
| 7 | armored | Armored | Physical | Def +25%; incoming damage −15% | "Metallic sheen" / — / — / "metallic sheen" / Armored / no |
| 8 | brute | Brute | Physical | Hp +40%; Atk +15% | "Enlarged sprite" / — / — / — / Brute / **YES** |
| 9 | swift | Swift | Physical | Eva +8; Agi +3; FirstStrike | "Motion blur" / — / — / "motion blur" / Swift / no |
| 10 | enraged | Enraged | Behavioral | Enrage hook (Hp < 0.5·MaxHp → Atk +25%, Agi +3) | "Pulsing red aura" / — / — / "pulsing red aura" / Enraged / no |
| 11 | venomous | Venomous | Behavioral | Poison hook @ 1.0 | "Green tint, drips" / green / — / drips / Venomous / no |
| 12 | cursed | Cursed | Behavioral | Curse hook @ 1.0 | "Dark runes" / — / — / "dark runes" / Cursed / no |

(`StatusChipLabel` = the affix's `Name` on every row; the Descriptor is the §15.9 Visual-column text verbatim.)

**Key facts:** roll seed = `SeededRng.Mix(campaignSeed, spawnIndex)` (theme affects WEIGHTS, not the stream); carry chances Normal 0.25 / Elite 0.50 / Boss 0.75; stack probability 0.25, max stack 2, distinct within a stack; weights Generic 1.0 / MatchingTheme 4.0 / OffThemeElemental 0.25; Tempest rides the off-theme weight on all v1 themes (no v1 hook carries volt — generic-fallback choice, suite pins reachability on all 3 themes over 4000 rolls); Infernal on the FIRE axis (the §15.9 table's "+volt→fire dmg" read as a spec typo — Tempest owns volt; recorded in the file header); `Apply` is pure (input unmutated, percent bonuses sum order-independently, AwayFromZero rounding, stats clamped ≥ 0, resistances raw on the own axis); `RollBonusLoot` consumes the CALLER's stream (CombatRewards.ForVictory idiom; affixCount 0 → no draws); battle-log article rule = first-letter vowel (vowel-initial set {infernal, armored, umbral, enraged} → "An"); presentation data = strings/flags only (NO MonoGame in Core).

## Deviations from the plan (record) — all accepted by the orchestrator

**T1.1 (6):**

1. Theme-scoped species validation — cross-theme pair throws ArgumentException naming both.
2. Exception types — unknown theme KeyNotFoundException (ThemeCatalog.ById idiom), unknown species ArgumentException naming both, unknown key (ThemesOf) ArgumentException.
3. Determinism via static precomputed lists (value-equal + reference-stable).
4. Suite pins the exact 22-key AllArtKeys sequence + per-theme counts + ThemesOf for all 22 keys — the §15.8 production contract.
5. "32 species" = 32 DISTINCT ids (64 total party mentions) — header documents "32 distinct → 22 keys".
6. Catalog ids matched the card's 32-species list verbatim; §15.8 golem/harpy rows have no v1 species; goblin/rat/wolf single-theme in v1.

**T1.2 (5):**

1. Loot ids picked per the preference rule (own-theme pool, tier bands); plague_king 2 ids not 3 (dilution rationale commented).
2. Test integration = 2 private check methods + 1 call line + using (208/−0, existing checks verbatim).
3. Resistances check = null passes (all 9), non-null must sit on hook axes.
4. Immutability = record value semantics (`with` → new instance; no defensive copies — matches existing BossDef style).
5. Zero explicit `new BossDef(` outside BossCatalog.cs; appended test pins the 3-param form still compiles with trailing defaults.

**T1.3 (8):**

1. "≥12 at ship" superseded — roster = 10 confirmed ids (kickoff D7 amendment); total coverage 38.
2. Exception mapping — race/variant/role/npcId ArgumentException naming the value; classId KeyNotFoundException (ClassTree.ById idiom).
3. Run() integration = 4 call lines + 2 usings + 3 mirror fields (RosterNpcIds/OccupantRoleIds/SnakeStemPattern; 260/−0).
4. Stale comments left untouched (append-only) → routed to T1.4 Pin 8, DONE there.
5. Empty npcId test Throws<ArgumentException> (nothing to name), non-empty invalid forms ThrowsNaming.
6. V1CastleVariants hardcoded per D8 (mirrors AssetManifestLoader's V1CastleIds precedent; pinned against mirror AND live catalog).
7. CastleOccupantKey validation order variant → role → v1 membership (null reserved for valid roles on non-v1).
8. BasePathId drift guard — missing parent → InvalidOperationException (structural-bug idiom).

**T1.4 (7):**

1. CONCURRENT WRITER (see the incidents section) — the T1.4 test sections were authored by an unidentified second writer; kept (complete, green against the restored manifest, covers the Verify clause) rather than appending a duplicate set that would collide on method names; the pin-compliant manifest + README were restored by the T1.4 agent and BYTE-VERIFIED by the orchestrator.
2. FindRepoRoot walk-up marker = `assets/npcs.json` (pin said `asset-manifest.json`) — functionally equivalent, better missing-manifest error clarity.
3. Id-set checks use sorted-join SET equality (not exact order); npc slot order + occupant role order pinned; monster/character/castle/town order not asserted (the shipped manifest is in exact catalog order anyway); the town 8-ids/§7-order pin is ROUTED TO T6.1's dispatch facts.
4. The all-audio-`.wav` pin is not test-asserted (the loader whitelist allows both) — the orchestrator verified the shipped manifest directly (10 WAV, 0 MP3).
5. Pin 8 comment cleanup executed by the T1.4 agent (3 stale refs → past tense + a header accuracy qualifier: T1.4 reads the REAL manifest read-only).
6. README merged — Pin-9-complete version + the writer's per-kind table (decor=3/theme, backdrops 1024×600).
7. Castle backdrop path = the pin's `town_backdrop.png` (T0.1's loader EXAMPLE uses `backdrop.png`; both validate; the pin wins because T4.8 expects `castles/<id>/town_backdrop.png` — a T4.8 prompt must use the SHIPPED path).

**T1.5 (11):**

1. Tempest = generic-fallback availability in v1 (off-theme weight 0.25 on all v1 themes; dead content would contradict §15.9's variety goal; a future storm hook boosts it automatically via the ThemeCatalog-derived mapping; suite pins reachability).
2. Infernal on the fire axis per the spec-artifact note.
3. Stat-mechanism split — percent bonuses for level-scaled stats (Hp/Atk/Def — the MonsterStats boss-bonus idiom), flat points for flat per-band stats (Crt/Eva/Agi — the band-constant idiom).
4. Hook chances — Infernal/Venomous/Cursed 1.0 (table wording carries no "chance"), Glacial/Tempest 0.25 ("chance to freeze/stun"); all tunable.
5. RollBonusLoot consumes the caller's stream (not self-seeded); affixCount 0 → no draws; per-draw monotone in affix count.
6. Apply semantics — percent bonuses sum before application (order-independent), AwayFromZero rounding, resistances raw on the own axis (the damage pipeline clamps — combat.md §2), stats clamped ≥ 0, Hp bonus raises both pools clamped to new MaxHp.
7. AffixSpawnClass {Normal, Elite, Boss} with strictly increasing carry (0.25/0.50/0.75) — §15.9 groups elites+boss, separate constants for tunability; suite pins observed bias ≥ normal.
8. Article rule = first-letter vowel, case-insensitive; pinned across the whole table.
9. Visual data — Descriptor = the §15.9 Visual column VERBATIM (production contract, pinned exactly) + structured Tint/Particle/Aura cues + Enlarged flag + StatusChipLabel (= Name; Name doubles as prefix and chip).
10. EnrageHpThreshold 0.5 is spec-pinned TEXT but shipped as a tunable — suite pins bounds (0,1), never the exact value.
11. Concurrent-writer drift (the m7.md flips — see the incidents section).

**T1.5 "surprising" (record):** the agent's own test initially omitted `armored` from the vowel-initial set — the ENGINE's letter rule was correct; the test was fixed and re-ran green (honest self-correction, no product defect).

## Concurrent-writer incidents

- **Event 1 (22:35:15–22:37:14, during T1.4):** an unidentified writer added a complete 6-section T1.4 append to `AssetManifestTests.cs`, then OVERWROTE `assets/asset-manifest.json` (22:36:28) + `assets/README.md` (22:37:14) with deviating versions (4 decor/theme → 7 entries/pack → 119 total; `castles/<v>/backdrop.png`; README missing Pin-9 elements). The T1.4 agent's own edit attempts failed harmlessly against the shifting file (no corruption). The agent waited for the writer to go quiet (>3 min, no active builds), RESTORED the pin-compliant manifest + README, KEPT the writer's test sections, and applied Pin 8. The orchestrator then byte-verified the final state (manifest 116 entries exact against the pins; README Pin-9-complete; tree stable 9+ min; no writer process — only idle MSBuild nodes).
- **Event 2 (23:12:27, during T1.5):** ` M docs/plans/m7.md` appeared — the 4 §2.4 checkbox flips (T1.1–T1.4), line text byte-identical: benign rule-5 bookkeeping, but NOT the orchestrator's (the orchestrator performed zero edits — verified). The T1.5 agent left it untouched; the flips rode the phase-1 commit alongside the appended T1.5 line.
- **Origin unidentified:** the orchestrator dispatched each card exactly ONCE; all five spawned subagents reported completion; no other dispatches were pending; no second background-result ever arrived. The pattern (T1.4-flavored content + checklist bookkeeping) suggests another agent working M7 phase 1. The owner was notified (twice, 2026-12-24); no response at record time.
- **Safeguards adopted (standing practice from here on):** (a) session-start baseline `git status --porcelain` check in every card dispatch (T1.5 honored it — exactly 8 files); (b) content-level checks in the commit pre-flight (manifest entry counts, decor variants, backdrop paths, WAV/MP3 counts, affix ids, flips-only diff audit); (c) an immediate status re-check before staging; (d) the UNKNOWN-WRITER pre-flight (exact HEAD + exact status + nothing staged). The phase-1 commit observed NO re-appearance (status byte-identical across four sampling points).

## Corrections / owner-addition items (record)

- **Boss minion composition stays CATALOG-ONLY for v1:** `MonsterStats.ForBoss` is NOT wired in any M7 card (D5 wiring guard + the M5 combat pass's "single elite boss stands" — `docs/design/combat.md` §1 row D6). Activating composition is an OWNER-ADDITION item (like the gear model) — flagged here, not papered over. `ForBoss` proven byte-identical (the data-only guard: 9 bosses × levels 5/15/30, single elite, no minion combatants).
- **Persistent curses + Cathedral enablement stay DEFERRED** (save-schema change; not in the §20 M7 row). The Cursed affix's curse is BATTLE-SCOPED only (combat.md §8).
- **TP economy:** `docs/design/combat.md` §5 DEFINED it (Guard-only in-battle gain +2 capped, no passive regen, monsters Tp = MaxTp = 0, Inn rest refills) → T2.3's TP leg = VERIFY + RECORD ONLY, no code.

## New API surface / carried contracts (M7 phase 1)

**Quote verbatim into phase-2/4 subagent prompts; do NOT re-derive or edit:**

**1. T1.1 MonsterArtMap** — the four public signatures + the exact AllArtKeys list + per-theme counts:

```csharp
// src/LlmRpg.Core/Dungeons/MonsterArtMap.cs — namespace LlmRpg.Core.Dungeons
public static string ArtKeyForSpecies(string themeId, string speciesId)
public static IReadOnlyList<string> ArtKeysForTheme(string themeId)
public static IReadOnlyList<string> AllArtKeys { get; }
public static IReadOnlyList<string> ThemesOf(string artKey)
```

AllArtKeys (22 keys, production order — crypt first-occurrence, then ember, then frost):

`rat, bat, undead_skeleton, goblin, spider, zombie, ooze, ghoul, wraith, ghost, mummy, fire_imp, lava_crab, salamander, magma_worm, elemental, low_demon, phoenix, wolf, frost_troll, yeti, frost_giant_kin`

Per-theme counts: crypt 11 / ember 10 / frost 10. Shared keys: bat, undead_skeleton, spider, ooze, elemental, zombie, wraith.

**2. T1.2 BossDef** — the extended record signature + the 9-boss data table:

```csharp
// src/LlmRpg.Core/Dungeons/BossCatalog.cs
public record BossDef(
    string Id,
    string Name,
    string ThemeId,
    IReadOnlyList<string>? MinionSpecies = null,
    int MinionCountMin = 0,
    int MinionCountMax = 0,
    CharacterResistances? Resistances = null,
    IReadOnlyList<string>? LootItemIds = null,
    int LootShards = 0,
    string? ArtKey = null);
```

| Boss (theme) | MinionSpecies | Band | Resistances | LootItemIds | LootShards | ArtKey |
|---|---|---|---|---|---|---|
| skeleton_warlord (crypt) | skeleton_warrior, skeleton_archer | 1–2 | null | bone_dust, crypt_coin_pouch | 2 | skeleton_warlord |
| bone_sovereign (crypt) | skeleton_warrior, skeleton_archer, ghoul | 2–3 | null | crypt_coin_pouch, tomb_relic | 2 | bone_sovereign |
| plague_king (crypt) | zombie, ghoul, crypt_ooze | 2–3 | null | tomb_relic, chalk_of_warding | 3 | plague_king |
| ember_titan (ember) | fire_elemental, lava_crab, fire_imp | 2–4 | null | cinder_gem, fire_remedy, magma_pearl | 3 | ember_titan |
| magma_lord (ember) | magma_ooze, magma_worm, fire_elemental | 2–3 | null | cinder_gem, magma_pearl | 3 | magma_lord |
| cinder_matron (ember) | fire_imp, salamander, ash_zombie | 1–3 | null | cinder_gem, fire_remedy | 2 | cinder_matron |
| frost_mother (frost) | ice_wraith, snow_bat, frost_troll | 2–3 | null | glacier_gem, rime_pearl | 3 | frost_mother |
| glacier_monarch (frost) | ice_skeleton, ice_elemental, yeti | 2–4 | null | glacier_gem, rime_pearl, warming_salve | 4 | glacier_monarch |
| hoar_wraith (frost) | ice_wraith, snow_bat, ice_spider | 1–2 | null | glacier_gem, warming_salve | 2 | hoar_wraith |

Resistances = null for all 9 (inherit the theme hook); ArtKey = id for all 9; composition is CATALOG-ONLY for v1 (D5 wiring guard).

**3. T1.3 PortraitCatalog** — the exact public API + the 16 stems + the 12 occupant paths + the 10 roster ids:

```csharp
// src/LlmRpg.Core/Assets/PortraitCatalog.cs — namespace LlmRpg.Core.Assets
public static IReadOnlyList<string> CharacterPortraitKeys { get; }  // the 16 stems, production order
public static IReadOnlyList<string> V1CastleVariants { get; }       // ["royal", "fairy", "witch", "obsidian"]
public static IReadOnlyList<string> OccupantRoles { get; }          // ["ruler", "warden", "sage"]
public static string CharacterPortraitKey(string race, string classId)  // portraits/characters/{race}_{basePath}.png
public static string NpcPortraitKey(string npcId)                        // portraits/npc/{npcId}.png
public static string? CastleOccupantKey(string variantId, string role)   // castles/{variant}/occupants/{role}.png; null for a non-v1 variant (D8)
```

The 16 stems (shipped order): human_fighter, human_mage, human_acolyte, human_rogue, elf_fighter, elf_mage, elf_acolyte, elf_rogue, dwarf_fighter, dwarf_mage, dwarf_acolyte, dwarf_rogue, halfling_fighter, halfling_mage, halfling_acolyte, halfling_rogue.

The 12 occupant paths: `castles/{royal,fairy,witch,obsidian}/occupants/{ruler,warden,sage}.png` (4 variants × 3 roles).

The 10 roster ids: guildmaster, innkeeper, inn_patron, barkeep, drunkard, veteran_patron, priest, castle_ruler, castle_warden, castle_sage.

All outputs are FULL repo-relative `.png` paths (forward slashes, snake_case segments); the file STEM is the manifest key.

**4. T1.4 manifest** — the section/count structure + the loader usage + the shipped-path notes:

Structure: **116 entries = 106 PNG + 10 WAV** — 116 = themes 18 (3×6) + monsters 22 + bosses 9 + npc_portraits 10 + character_portraits 16 + castles 32 (4×8) + town 9. Audio `.wav` throughout (MP3 accepted per D3 pending T4.3's empirical verdict).

Loader usage (the T0.1 API, carried from phase 0 — read-only, no Write/Save):

```csharp
// src/LlmRpg.Core/Assets/AssetManifest.cs — T0.1 loader (unchanged by phase 1)
public static AssetManifest Load(
    string path,
    IReadOnlyCollection<string>? validMonsterArtKeys = null,
    IReadOnlyCollection<string>? validCharacterKeys = null);
public static IReadOnlyList<string> Missing(string assetsRoot, AssetManifest manifest);
```

T1.4's real-manifest checks inject the LIVE key sets: `Load` with `validMonsterArtKeys: MonsterArtMap.AllArtKeys`, `validCharacterKeys: PortraitCatalog.CharacterPortraitKeys`; `Missing(assetsRoot, manifest)` is PRESENCE-CONDITIONAL (absent → listed, present → not listed — computed from the filesystem at test time).

Shipped-path note: castle pack backdrops are `castles/<v>/town_backdrop.png` — NOT the T0.1 loader EXAMPLE's `castles/<v>/backdrop.png` (the example uses `backdrop.png`; both validate; the SHIPPED path wins because T4.8 expects `castles/<id>/town_backdrop.png`).

**5. T1.5 Affixes** — the FULL public surface + the ONE tunable block as shipped + the consumption notes:

```csharp
// src/LlmRpg.Core/Combat/Affixes.cs — namespace LlmRpg.Core.Combat
public enum AffixKind { Elemental, Physical, Behavioral }
public enum AffixSpawnClass { Normal, Elite, Boss }

public record AffixStatBonus(int HpPercent, int AtkPercent, int DefPercent, int CrtPoints, int EvaPoints, int AgiPoints);
public record AffixStatusHook(StatusEffectKind Status, double BaseChance);
public record AffixEnrageHook(double HpThreshold, int AtkPercent, int AgiPoints);
public record AffixVisualData(string Descriptor, string Tint, string Particle, string Aura, string StatusChipLabel, bool Enlarged);
public record AffixDef(
    string Id,
    string Name,
    AffixKind Kind,
    AffixStatBonus Stats,
    string? BonusDamageElement,
    int BonusDamagePercent,
    string? ResistanceAxis,
    int ResistanceMagnitude,
    IReadOnlyList<AffixStatusHook> StatusHooks,
    AffixEnrageHook? Enrage,
    int DamageReductionPercent,
    bool FirstStrike,
    int UndeadBonusPercent,
    AffixVisualData Visual);
public record BonusLootRoll(int ExtraItemCount, int BonusShards);

public static class Affixes
{
    public static IReadOnlyList<AffixDef> All { get; }
    public static AffixDef? Find(string? id)
    public static long RollSeed(long campaignSeed, int spawnIndex)
    public static IReadOnlyList<AffixDef> Roll(
        string themeId, long campaignSeed, int spawnIndex, AffixSpawnClass spawnClass)
    public static Combatant Apply(Combatant enemy, IReadOnlyList<AffixDef> affixes)
    public static BonusLootRoll RollBonusLoot(SeededRng rng, int affixCount)
    public static string BattleLogLine(AffixDef affix, string monsterName)
    public static string ArticleFor(string affixName)
}
```

The ONE tunable block as shipped: carry 0.25 / 0.50 / 0.75 (Normal/Elite/Boss); stack probability 0.25, max stack 2; weights Generic 1.0 / MatchingTheme 4.0 / OffThemeElemental 0.25; elemental dmg +15%, own-axis resist +10, undead bonus +25%; hook chances 1.0 / 0.25 / 0.25 / 1.0 / 1.0 (Infernal/Glacial/Tempest/Venomous/Cursed); Vicious Atk +20% Crt +10; Armored Def +25% dmg-reduction 15%; Brute Hp +40% Atk +15%; Swift Eva +8 Agi +3; Enrage threshold 0.5, Atk +25%, Agi +3; bonus loot base max-exclusive 3, per-affix +1, shard chance 0.5/affix, shard amount 5.

Consumption notes (T2.4 / T4.4): `Roll` is standalone (pass campaignSeed + a stable unique-per-spawn index at battle prep); `Apply` covers UNCONDITIONAL stats/resistances ONLY — StatusHooks/Enrage/FirstStrike/DamageReductionPercent/UndeadBonusPercent/BonusDamagePercent are descriptors for engine wiring; hook chances feed `StatusEffects.ApplicationChance` at wiring (battle-scoped vocabulary); T4.4: prefix = `AffixDef.Name`, chip = `Visual.StatusChipLabel`, cues = `Visual.Tint/Particle/Aura/Enlarged` (strings/flags — map to Colors/particles Game-side), log via `BattleLogLine`.

## Fixture facts

- Commit message file `/tmp/opencode/m7-phase1-commit-msg.txt`.
- T0.1/T1.3/T1.4 test temp roots under `Path.GetTempPath()/opencode/` (created+deleted per section; 0 leftovers); the T1.4 sections read the REAL manifest READ-ONLY (the header qualifier records it).
- No POC fixture dirs touched; real XDG dir untouched; port 1234 untouched (the owner's llama-swap proxy — never kill/disrupt/restart).

## Environment notes (carried from phase 0 + M7 phase-1 updates)

- **Repo:** `.NET 10 SDK`; suite count **59**. HEAD chain: `1e840fa` → `f68f139` → `0103dd7` → `8932364`.
- **Gates:** `dotnet build llm-rpg.slnx -c Release` 0W/0E + `dotnet run --project tests/LlmRpg.Core.Tests -c Release` exit 0 + tail; inference harness `--mode canned` → `[harness] OK`, `--actions` → 7 sections OK (live SKIPPED without model).
- **Commit practice:** subagents NEVER commit; every commit delegated with UNKNOWN-WRITER pre-flight (exact expected HEAD + exact `git status --porcelain` + nothing staged; `git log --oneline -3` re-checked; STOP on drift) — PLUS the standing phase-1 safeguards from the concurrent-writer incidents: content-level pre-flight checks (manifest entry counts, decor variants, backdrop paths, WAV/MP3 counts, affix ids, flips-only diff audit) and a session-start baseline `git status --porcelain` check in every card dispatch.
- **Sequential card dispatch** (rule 2 — `∥` never means auto-parallel).
- **Window/smoke protocol:** Xvfb `:9` ONLY (never `:1`; `xhold.py` is the input helper — `xsend.py` absent; `xcap.py` captures; every X tool grep-verified `:9`); fresh roots `--root /tmp/opencode/m7-<card>`; never `~/.local/share/llm-rpg`; `pkill -x LlmRpg.Game` never `-f`; resolve the game window BY NAME (`xwininfo -root -tree | grep -i llm | head -1`); `set -o pipefail`; never `--noBuild`; settle 8–12 s; card authors never open windows; window runs delegated to action subagents.
- **Ports:** port 8123 = game sidecar; port **1234 off-limits** as a game/smoke target (owner's llama-swap service; krea2 image-generation calls to it are owner-directed — never kill/disrupt/restart the listener).
- **Model:** IS present on this machine (M6 playtest evidence: in-process → sidecar 8123 fallback observed; Vulkan1 device works; `LLMRPG_GPU=99 LLMRPG_VULKAN_DEVICE=Vulkan1` dev pairing; CPU path `LLMRPG_GPU=0` default).
- **Harness artifacts:** `.pi/` + `agent.md` gitignored — never commit.
- **POC:** POC1/POC2 reference-only — never update.

## Checklist status / next step

- `docs/plans/m7.md` §2.4: T0.1/T0.2 + T1.1/T1.2/T1.3/T1.4 + the appended T1.5 line all `[x]` (at `1e840fa`); all other items `[ ]`. (House convention: the plan's stale 36-based suite numbers in the T0.1/T1.1 lines — "suite 37"/"suite 38" — were never edited; the rebased progression is in State at handoff.)
- **Next: krea2 generation launch, then phase 2.**
  1. **krea2 generation launch** — the committed manifest is the authoritative file list: **106 images** (themes 12, monsters 22, bosses 9, npc portraits 10, character portraits 16, castle packs 28, town 9) ≈ 35–40 s each; krea2 is IMAGE-ONLY — audio (10 WAV) stays owner drop-in / placeholder-silent; binaries land in `assets/` before phase 4's visual cards (T4.2+); generation runs in background during phases 2–3 (headless); the port-1234 listener is the owner's service — never kill/disrupt/restart it.
  2. **Phase 2 — balance pass**, dispatch order (strictly sequential): T2.1 (LevelScaling + MonsterStats retune; new `BalanceTests` = suite 60) → T2.2 (shop/service pricing + CombatRewards bands; append) → T2.3 (boss loot payout — wire the T1.2 LootItemIds/LootShards into the victory path — + encounter rates via M5's `DungeonEncounters.cs` constants; TP leg = verify + record only) → **T2.4** (reconciliation-added combat wiring — append its §2.4 line at the phase-2 commit, D10 precedent: battle-prep affix roll via `Affixes.Roll` + `Affixes.Apply` + CombatEngine on-hit status hooks reusing M5's `StatusEffects` vocabulary + bonus-loot payout via `Affixes.RollBonusLoot`; appends BalanceTests, no new suite).
  3. **Carry the role fact + all conventions above into every next handoff.**