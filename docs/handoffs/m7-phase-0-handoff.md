# M7 handoff — Phase 0 complete (foundations: AssetManifest loader/validator + NOTICE licensing audit; 57 suites; phase 1 next)

**Date:** 2026-12-24 · **Handed off after:** Phase 0 (T0.1 + T0.2) · **Commit:** `0103dd7` (full `0103dd7f9e2abfff88f2aaa800d0d7cc3ce3dca6`, parent `8932364`) · **Plan:** `docs/plans/m7.md` (§2.4 T0.1/T0.2 ticked `[x]` — ticks rode the phase commit, M7 house style per rule 5, differs from M4/M5 per-card ticks). This doc commits on its own right (plan rule 4).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performed NO actions itself — every action (baseline verification run, the T0.1 card, the T0.2 card + its citation fix, gate runs, the plan ticks, both commits, this doc) was delegated to subagents with exact instructions; the orchestrator's own work is reviewing reports, adjudicating deviations, and composing the next delegation. **Carried into every future phase/milestone handoff.**

**Phase 0 ran FULLY DELEGATED** — no inline orchestrator action at any point. Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-24. **HEAD:** `0103dd7` (`feat(m7): phase 0 — foundations (manifest loader/validator + NOTICE audit; 57 suites)`). Working tree CLEAN at `0103dd7` before this handoff doc (this doc commits separately after as `docs(handoff)` per plan rule 4).
- **M3–M6 all COMPLETE:** M3 (40 suites; content `c214c35`, handoff doc `9768aec`), M4 (46; `b5b8dac`, handoff `db9d8d6`), M5 (50; `ccd790f`, handoff `51f0581`), M6 (56; content `c059dc0`, POC-revert `073dd0b`, handoff `8932364`).
- **Suite progression REBASED at kickoff** (the plan's stale 36-based numbers were NOT edited): 56 (M6 sign-off) → **57** (T0.1 `AssetManifestTests`) → planned 58 (T1.1 `MonsterArtMapTests`) → 59 (T1.5 `AffixesTests` — reconciliation-added card) → 60 (T2.1 `BalanceTests`) → 61 (T6.1 `M7AcceptanceTests`).
- **Phase-0 end state:** HEAD `0103dd7`; build `Build succeeded. 0 Warning(s) 0 Error(s)`; `[suite] AssetManifestTests … ok` / `[runner] 57 suite(s), 0 failure(s). OK`; tree clean; no game processes; port 1234 / real XDG / POC fixture dirs untouched.

## Gate evidence

### (a) Baseline re-verified at M7 kickoff (delegated run at `8932364`)

Tree clean, `main`, no game process. Build → 0 Warning / 0 Error; `[runner] 56 suite(s), 0 failure(s). OK`; inference harness `--mode canned` → `[harness] OK`; `--actions` → `[action-goldens] 7 section(s), 0 failure(s). OK` (live-model section SKIPPED).

### (b) Phase-0 gates (at `0103dd7`)

Build → `Build succeeded. 0 Warning(s) 0 Error(s)`; suite run → `[suite] AssetManifestTests … ok` / `[runner] 57 suite(s), 0 failure(s). OK` (suite chain 56 → **57** at T0.1; holds 57). Tree clean; no game processes; port 1234 / real XDG / POC fixture dirs untouched.

## Rule-0 reconciliation record (kickoff — required by plan rule 0)

### (a) Real shipped file names substituted for the plan's provisional references

- Exploration scene = `src/LlmRpg.Game/Scenes/DiveScene.cs` (M5 T3.1; NOT DungeonWalkScene — the POC2 interim path).
- Battle scene = `src/LlmRpg.Game/Scenes/BattleScene.cs` (M5 T4.1).
- `DialogScene` = `src/LlmRpg.Game/Scenes/DialogScene.cs` (M3; portrait slot exists).
- `ContextBuilder` = `src/LlmRpg.Inference/ContextBuilder.cs` (M3).
- Encounter constants = `src/LlmRpg.Core/Dungeons/DungeonEncounters.cs` (M5 T1.1 — `IntervalMin = 4`, `RollInterval(campaignSeed, dungeon)`, `DrawParty`, `BattleSeed(campaignSeed, dungeon, triggerStep)`).
- Loading-screen hook = `src/LlmRpg.Game/Scenes/CampaignLoadingScene.cs` (M6 T2.3) + TownGame epilogue/loading orchestration (M6 T2.6).
- `RaonRuntimeConfig` is GAME-side (`src/LlmRpg.Game/RaonRuntimeConfig.cs`; M6 T2.4 added `LLMRPG_ARC`/ArcMode; `SidecarReasoningBudget = 64` from M3 `a48c3da`).

### (b) D6 vs `docs/plans/m5.md` D10 — split pinned and COMPATIBLE; activation DEFERRED

Split pinned and COMPATIBLE; activation DEFERRED (owner-confirmed in the M5 combat pass; `docs/design/combat.md` §8; M5 T2.3 skipped at `c2f2d95`). Per D6's fallback, **M7 takes the FULL §15.9 affix system**. Orchestrator card split (owner-confirmed at kickoff):

- **T1.5** (reconciliation-added card, phase 1 — Core engine): `src/LlmRpg.Core/Combat/Affixes.cs` + new `AffixesTests` suite: 12-affix table, seeded roll = campaign seed + spawn index, theme weighting, stacking rules, pure stat/resistance/behavior effect transforms, bonus-loot roll helper, presentation data per §15.9 Visual column.
- **T2.4** (reconciliation-added card, phase 2 — combat wiring): battle-prep affix roll in `DungeonBattleFlow` + stat/resistance application + CombatEngine on-hit status hooks reusing M5's `StatusEffects` vocabulary (Infernal/Glacial/Tempest/Venomous/Cursed behavioral affixes) + Enraged + bonus-loot payout; tests appended.
- **T4.4** shrinks to presentation only: name prefix, tint/particle/aura overlay, battle-log line, status chip.

Battle-scoped statuses per combat.md §8; persistent curses + Cathedral enablement stay DEFERRED (save-schema change; not in the §20 M7 row). M5 ships no `Affixes.cs` and no affix hooks — M7 owns all of it.

### (c) D7 roster confirmed

`assets/npcs.json` = **10** ids (guildmaster, innkeeper, inn_patron, barkeep, drunkard, veteran_patron, priest, castle_ruler, castle_warden, castle_sage). The spec's "12+ town NPCs" was a draft count. Portrait slots: 10 npc keys (`portraits/npc/<npcId>.png`) + 12 castle-occupant keys (4 v1 variants × ruler/warden/sage, inside variant packs per §15.6) + 16 race×path character keys = **38** portrait files. DialogScene castle-speaker fallback chain (T4.6): occupant key (variant pack) → roster npc key → initials block.

### (d) TP economy (T2.3 conditional)

`docs/design/combat.md` §5 DEFINED it — Guard is the only in-battle TP gain (+2, capped), no passive regen, monsters `Tp = MaxTp = 0`, Inn rest refills. There are no monster/boss TP constants to retune → **T2.3's TP leg = verify + record only, no code**.

### (e) D10 polish queue — COLLECTED from all handoffs

Dispatch as T5.x cards at phase 5, same rules; ticks land with phase 5's commit:

- **M2 phase 6** (the plan's 4 seeds): guild double-highlight (T5.1); blacksmith recipe-row + 84-char hint clipping + D9 toast clipping with long `--root` (T5.2); rename pre-fill without clear-all (T5.3). TownScene identity line rides T4.5.
- **M3:** quest-motif bleed (every NPC repeats quest phrasing; farewell repeated the quest pitch — prompt-tuning candidate); stale `RaonDialogueEngine.cs` comments (L272–274, L572–574); `AskAsync` turn-2 staleness; sidecar payload `seed` honoring; optional model-backed dialog quest-action observation never run (not a gate dependency).
- **M4:** raw giver `npc_id` rendering in journal kind detail + tavern board row detail; `MenuList` width-budget / journal 2-line overlap (confirmed cosmetic — fold into T5.2's row-ellipsis work); copy-fix strings (no-travelable failure message); per-NPC giver for dialog `add_quest`.
- **M5 (8 cosmetic):** chests HUD segment never visible at 1024×600 (drop order); stale "MonsterMarker — … combat TBD — simulate victory" toast copy; journal 2-line overlap (re-confirmed); duplicate identical `RandomEncounter` toasts stacking to the 3-toast cap; saturated exit-tile placeholder color (solid lime); same-step event collisions (stacked toasts — works, no action); natural TPK from accumulated flee-failure damage at interval 4 (tuning look — T2.3 encounter-rate leg); locked door `D` not unlockable from DiveScene UI (expected design — no action).
- **M6:** chronicler prompt wording — formulaic ordinal titles/descriptions with raw dungeon ids (owner accepted for M6; M7 prompt-polish candidate — a T5.x prompt card, no suite impact: M6 suites use scripted fake clients); second-engine in-process double-load → sidecar 8123 fallback limitation (a machine without the sidecar binary degrades chronicler to stub even with a model — M7/inference follow-up for the T3.x cards); Ruler turn-in pre-fired-flag UX (fixture note, no product defect); POC1 reference-only per owner directive (NOT M7 work).
- **T0.2 flag:** README's stale "(scaffold test-scene font)" parenthetical → routed to T6.2's README pass.

### (f) Owner decisions recorded at kickoff (2026-12-24, via orchestrator question)

**D1 = krea2 generate + commit** — v1 image art GENERATED via the owner-hosted krea2 service (`ai-server/krea2-sycl`; raw endpoint `http://localhost:1234/v1` verified working) under owner instruction, landed in `assets/` per the manifest contract, committed with the milestone; rule 9's "owner-supplied binaries" assumption is owner-overridden for IMAGES (audio — ambience/music/SFX — stays placeholder-silent/owner drop-in; krea2 is image-only). **D2–D11 confirmed as written**, plus reconciliation items (a)–(f). Plan status line "ready to delegate once the owner confirms §4 decisions D1–D11" → CONFIRMED; M7 execution started 2026-12-24.

### krea2 generation plan

Launch after T1.4 lands (its manifest = the authoritative file list); generate in background during phases 2–3 (headless); binaries must be in `assets/` before phase 4's visual cards (T4.2+); ~105 images ≈ 35–40 s each; the port-1234 listener is the owner's service — never kill/disrupt/restart it; artifacts default to `/tmp/opencode`, landing in the repo is owner-decided (decided: YES, commit).

### T1.4 pin (orchestrator, recorded now for the dispatch)

The manifest test's `Missing` assertion must be PRESENCE-CONDITIONAL (per entry: absent → listed, present → not listed), so the placeholder contract stays pinned while generated binaries land later without breaking the suite.

## What phase 0 shipped

### T0.1 `0103dd7` — Core AssetManifest loader + validator — suite 56 → **57**

- **Files (2 + plan tick):** `src/LlmRpg.Core/Assets/AssetManifest.cs` (new, 486 lines) + `tests/LlmRpg.Core.Tests/AssetManifestTests.cs` (new, 803 lines — the **57th** suite; 13 check sections; Guid temp roots `Path.GetTempPath()/opencode/llm-rpg-assetmanifest-*`, created+deleted per section, 0 leftovers); `docs/plans/m7.md` T0.1 tick rode the phase commit.
- **Gates:** build 0 Warning / 0 Error; `[suite] AssetManifestTests … ok` / `[runner] 57 suite(s), 0 failure(s). OK`.

### T0.2 `0103dd7` — NOTICE + licensing audit (R8) — suite HOLDS **57**

- **`NOTICE` (new, repo root):** 46 lines added per numstat — 45 `wc -l` lines, no trailing newline. Covers the four attribution families:
  1. Raon-1 nano — Apache-2.0 KRAFTON + HF model URL.
  2. KRAFTON raon-1-nano llama.cpp fork — MIT + native-lib list mirroring README.
  3. Vendored LLamaSharp — MIT patched, upstream commit `c3eeebfeeb9dae4cbc52a17107cd751e6eccec2a`, pointer to third_party README/LICENSE.
  4. DejaVuSansMono font — DejaVu license Bitstream Vera-derived, README-stated, no separate in-repo license file.

  Plus the M7 asset-provenance paragraph (krea2-generated under owner instruction; attestation contract forward-refs `assets/README.md`, T1.4; audio placeholder).
- **`README.md` +4/−2 — Licensing notes only:** all entries kept; root NOTICE = canonical bundling attribution; bundling "decided at ship-candidate (this milestone, M7)".
- **Post-report citation fix:** NOTICE header cites game-spec §19.1 R8 (L1015), not the plan's appendix label (grep-verified: spec L1002 `## 19. Risks & open questions` → L1004 `### 19.1 Risks` → L1015 R8 row).

### Phase commit numstat (`0103dd7`)

- `NOTICE` +46/−0; `README.md` +4/−2; `docs/plans/m7.md` +2/−2 (ticks); `AssetManifest.cs` +486/−0; `AssetManifestTests.cs` +803/−0. Total 5 files, +1341/−4.

## Deviations from the plan (record) — all accepted by the orchestrator

**T0.1 (7):**

1. JSON naming follows the pinned EXAMPLE (snake spelling for multi-word: `npc_portraits`, `character_portraits`) over the prose "camelCase" — explicit `[property: JsonPropertyName]` attributes, documented in the header.
2. Determinism asserted structurally (flattened section/kind/path sequence equality) — record equality compares lists by reference.
3. Boss id interpreted as the entry's FILE STEM (`bosses/skeleton_warlord.png` → `skeleton_warlord` ⊆ BossCatalog.All; `fire_titan` rejected by name).
4. The 16-combo rule enforces the ⊆ half (exact-set composition is the caller's — inject the full 16-key set).
5. Section/kind consistency NOT enforced (kind validated against the global vocabulary regardless of list; section name is an error-message label) — T6.1 pins full consistency.
6. Extension matching case-sensitive lowercase.
7. JsonException wrap loses the inner exception (file path + parser detail ride in the message; code-commented).

**T0.2 (6):**

1. Fork URL `github.com/krafton-ai/llama.cpp` @ `raon-1-nano` carried from `docs/research/session1.md` L44 (repo doc; MIT claim traces to README L413).
2. Font license README-only — repo-wide find found no font license file; NOTICE says so explicitly.
3. README's stale "(scaffold test-scene font)" parenthetical left as-is (out of card scope) → routed to T6.2.
4. R8 header citation added to NOTICE (factual; corrected post-report per above).
5. Provenance paragraph shaped per the owner's kickoff update — no invented license terms.
6. Native-lib list mirrors README L47–49 verbatim.

**Commit subagent observations (2, cosmetic):** the phase-commit prompt quoted T0.1's checklist line as "(…)" while the file reads "(+ `AssetManifestTests`, suite 37)" — only the checkbox was flipped, file text byte-identical; NOTICE "45 lines" (body) vs numstat +46 (no trailing newline).

**House conventions recorded:** M7 ticks ride the PHASE commit (rule 5; differs from M4/M5 per-card ticks); stale plan numbers (36-based suite progressions) are never edited — rebased facts recorded here and in dispatch prompts.

## New API surface / carried contracts (M7 phase 0)

**Quote verbatim into T1.3/T1.4/T4.x prompts; do NOT re-derive or edit:**

```csharp
// src/LlmRpg.Core/Assets/AssetManifest.cs — namespace LlmRpg.Core.Assets (T0.1, shipped at 0103dd7)
public record AssetEntry(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("path")] string Path);

public record AssetPack(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("entries")] IReadOnlyList<AssetEntry> Entries);

public record AssetManifest(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("themes")] IReadOnlyList<AssetPack> Themes,
    [property: JsonPropertyName("monsters")] IReadOnlyList<AssetEntry> Monsters,
    [property: JsonPropertyName("bosses")] IReadOnlyList<AssetEntry> Bosses,
    [property: JsonPropertyName("npc_portraits")] IReadOnlyList<AssetEntry> NpcPortraits,
    [property: JsonPropertyName("character_portraits")] IReadOnlyList<AssetEntry> CharacterPortraits,
    [property: JsonPropertyName("castles")] IReadOnlyList<AssetPack> Castles,
    [property: JsonPropertyName("town")] IReadOnlyList<AssetEntry> Town);

public static class AssetManifestLoader
{
    public static AssetManifest Load(string path,
        IReadOnlyCollection<string>? validMonsterArtKeys = null,
        IReadOnlyCollection<string>? validCharacterKeys = null);
    public static IReadOnlyList<string> Missing(string assetsRoot, AssetManifest manifest);
}
```

**Validator behavior (shipped):** version == 1; theme ids ⊆ ThemeCatalog v1 (LIVE check); castle pack ids ⊆ hardcoded `{royal, fairy, witch, obsidian}` (D8 constant block — sky/dragon/sunken_palace/elfwood rejected); boss entry id = file stem ⊆ BossCatalog.All (live, all nine accepted); 14-kind vocabulary (`tileset|decor|ambience|music|monster_art|boss_art|portrait_npc|portrait_character|portrait_occupant|town_backdrop|town_location|castle_entry|castle_ambient|castle_sigil`) with per-kind extension whitelist (`.png` for the 11 image kinds; `.wav`/`.mp3` for ambience/music/castle_ambient per D3); paths repo-relative, forward slashes, snake_case segments `^[a-z0-9]+(?:_[a-z0-9]+)*$`, exactly one dot, globally unique; injected non-null key sets enforce stem ⊆ (null = shape-only). Errors: `ArgumentException` naming the offending value (PartyOps idiom); malformed JSON → `JsonException` carrying file path + parser detail; nonexistent file → `FileNotFoundException` naming the path. `Missing` walks Themes→Monsters→Bosses→NpcPortraits→CharacterPortraits→Castles→Town (manifest order), returns absent repo-relative paths, empty when all present. Read-only loader — no Write/Save API.

**JSON shape (pinned; T1.4 authors the real manifest against it — full example lives in AssetManifest.cs's header comment):** top-level `version`, `themes[]`, `monsters[]`, `bosses[]`, `npc_portraits[]`, `character_portraits[]`, `castles[]`, `town[]`; packs are `{ "id", "entries": [ { "kind", "path" } ] }`; flat lists are `[{ "kind", "path" }]`. Castle-pack entries reuse `town_backdrop` for the pack backdrop and `castle_entry` for exterior/interior; `portrait_occupant` for occupants; `castle_ambient`/`castle_sigil` per pack.

## Fixture facts

- T0.1 test roots `Path.GetTempPath()/opencode/llm-rpg-assetmanifest-*` (created+deleted per section via finally-blocks; 0 leftovers verified; the "asset files" for Missing checks were empty placeholder files in the temp root only).
- Commit message file `/tmp/opencode/m7-phase0-commit-msg.txt`.
- No POC fixture dirs touched; real XDG dir untouched; port 1234 untouched.

## Environment notes (carried from M6 + M7 updates)

- **Repo:** `.NET 10 SDK`; suite count **57**.
- **Gates:** `dotnet build llm-rpg.slnx -c Release` 0W/0E + `dotnet run --project tests/LlmRpg.Core.Tests -c Release` exit 0 + tail; inference harness `--mode canned` → `[harness] OK`, `--actions` → 7 sections OK (live SKIPPED without model).
- **Commit practice:** subagents NEVER commit; every commit delegated with UNKNOWN-WRITER pre-flight (exact expected HEAD + exact `git status --porcelain` + nothing staged; `git log --oneline -3` re-checked; STOP on drift).
- **Sequential card dispatch** (rule 2 — `∥` never means auto-parallel).
- **Window/smoke protocol:** Xvfb `:9` ONLY (never `:1`; `xhold.py` is the input helper — `xsend.py` absent; `xcap.py` captures; every X tool grep-verified `:9`); fresh roots `--root /tmp/opencode/m7-<card>`; never `~/.local/share/llm-rpg`; `pkill -x LlmRpg.Game` never `-f`; resolve the game window BY NAME (`xwininfo -root -tree | grep -i llm | head -1`); `set -o pipefail`; never `--noBuild`; settle 8–12 s; card authors never open windows; window runs delegated to action subagents.
- **Ports:** port 8123 = game sidecar; port **1234 off-limits** as a game/smoke target (owner's llama-swap service; krea2 image-generation calls to it are owner-directed — never kill/disrupt/restart the listener).
- **Model:** IS present on this machine (M6 playtest evidence: in-process → sidecar 8123 fallback observed; Vulkan1 device works; `LLMRPG_GPU=99 LLMRPG_VULKAN_DEVICE=Vulkan1` dev pairing; CPU path `LLMRPG_GPU=0` default).
- **Harness artifacts:** `.pi/` + `agent.md` gitignored — never commit.
- **POC:** POC1/POC2 reference-only — never update.

## Checklist status / next step

- `docs/plans/m7.md` §2.4: **T0.1 `[x]`, T0.2 `[x]`** (at `0103dd7`); all other items `[ ]`.
- **Next: phase 1 — content data**, dispatch order (strictly sequential):
  1. **T1.1** MonsterArtMap — species→art-key + §15.8 overlap; new `src/LlmRpg.Core/Dungeons/MonsterArtMap.cs` + `MonsterArtMapTests` = suite 58.
  2. **T1.2** BossDef trailing-optional extension + 9-boss data fill (`BossCatalog.cs` edit; `BossCastleTests` append; D5 wiring guard — minion STAT wiring stays catalog-only unless M7's own composition activates, which T2.4 does).
  3. **T1.3** PortraitCatalog — `src/LlmRpg.Core/Assets/PortraitCatalog.cs` new; `AssetManifestTests` append; roster = the 10 confirmed ids; 16 race×path; occupant roles ruler/warden/sage × v1 4.
  4. **T1.4** manifest skeleton + `assets/README.md` — `assets/asset-manifest.json` new + README new; `AssetManifestTests` append; injects the real key sets; presence-conditional Missing assertion per the pin above; NO binaries.
  5. **T1.5** affix engine (reconciliation-added: `src/LlmRpg.Core/Combat/Affixes.cs` + `AffixesTests` = suite 59; §15.9 table/roll/weighting/stacking/effects/bonus-loot helper/presentation data).

  Then krea2 generation launches (manifest = file list) while phase 2 (T2.1 → T2.2 → T2.3 → T2.4) runs headless. **Carry the role fact + all conventions above into every next handoff.**