# M2 handoff — Phase 2 complete (town domain II: services + lifecycle)

**Date:** 2026-12-21 · **Handed off after:** Phase 2 (T2.1–T2.3) · **Commit:** `ce43349`
**Plan:** `docs/plans/m2.md` (§2 delegation rules, §4 decisions D1–D13, §5 API sketch, §6 task cards, §7 deferred scope, Appendix A). **Decisions D1–D13 owner-confirmed 2026-12-21** before phase 1 dispatch.

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **35 suites, 0 failures**.
- Suite progression: 33 → 34 (T2.1 `TownServicesTests`) → 35 (T2.2 `ClassChangeTests`) → **35 (T2.3 append)** — exactly as planned (§2.3).
- Commits (M2 chain so far): `11dd60e` (plan) → `5e75368` (plan fix: rare stock) → `fd1b9d7` (plan fix: shop order) → `37e753a` (chore: ignore `.pi/`) → `5c0a3d9` (phase 1) → `69590b4` (phase-1 handoff + `agent.md` ignore) → `ce43349` (phase 2). Working tree clean on `main` (this handoff doc committed on its own right after — rule 4).
- §2.4 tracking checklist: T2.1–T2.3 ticked `[x]` (rode in the phase commit).
- **The M2 domain is now COMPLETE** — every deterministic op the town loop needs has shipped (clock, shops, blacksmith, services, class change, campaign list). Phases 3–6 are presentation + wiring + acceptance; no further Core domain work is planned (§5 file map).

## What phase 2 shipped

- **T2.1** — `Town/TownServices.cs`: pure `Rest`/`Eat`/`Revive` per the API sketch. `Rest` heals the WHOLE roster (active AND reserves) to their `Progression.Derive` MaxHp/MaxTp and advances the clock via `TownTime.AfterRest` (Day+1, morning — D13's ONE advance rule; free, D8, writes NO files — the "autosave" half is T6.1 wiring). `Eat` charges `EatGoldCost` (5) and gives every ACTIVE member +10% (floor) of MaxHp/MaxTp capped at the maxima — reserves untouched. `Revive` (D7) requires an ACTIVE, FALLEN (Hp ≤ 0) member, charges `ReviveShardCost` (10) and heals to ceil(MaxHp/2); Tp untouched. ONE public constants block; composes `InventoryOps.SpendGold·SpendShards` throw conventions (never re-implemented).
- **T2.2** — `Classes/ClassChange.cs`: `Change(c, targetClassId)` → NEW `Character`. Validates via `ClassTree.CanChangeTo` at the character's current level (unknown id — current OR target — propagates `ClassTree.ById`'s `KeyNotFoundException`; rejected transition → `InvalidOperationException` naming both ids + the level). Level/Exp/Equipment/Resistances/Duty/Faith/Name/Id/Race preserved; Hp/Tp clamped to the NEW class's derived pools via `Progression.Derive` — `min(old, newMax)`: a class change NEVER heals, a lower new max caps down (D11).
- **T2.3** — `Save/SaveRepository.cs`: `CampaignInfo(Id, Name, Day, Status, CastleVariant, PartyAvgLevel)` record (top-level, CampaignModels.cs style) + `ListCampaigns()` — enumerates `<root>/campaigns/campaign_*` DIRECTORIES (the `current` pointer file never matches), ordinal id order; a missing/corrupt `campaign.json` skips the directory SILENTLY (the list NEVER throws); a missing `campaigns/` directory lists empty. `PartyAvgLevel` via `ReadParty` — the floored average of the ACTIVE members only; missing/corrupt `party.json` degrades to 0. Loading an old campaign = the existing `SetCurrentCampaign` (no new code — documented); the read-only archive rule is M6.

## Deviations from the plan (record)

1. **No card deviations** — all three cards implemented the §5 API sketches verbatim; no plan amendments were needed in phase 2 (unlike phase 1's two pre/post-dispatch fixes).
2. **T2.1 judgment calls:** eat-restore rounding = FLOOR (the card pins round-up ONLY for the revive half-MaxHp heal — documented on the constant + asserted by the exact-formula test); a reserve id passed to `Revive` is reported as unknown (`KeyNotFoundException` — "must exist in the active list"); `Eat` on an empty active list still pays the gold ("the meal is bought" — documented); `Eat` computes the restore BEFORE the spend (a corrupt roster throws before any gold is charged — the T1.3 validation-before-mutation order); constants are `public const` so the suite reads live values instead of pinning magic outputs (the ShopCatalog-prices precedent). Observation: with the current `Progression` formulas MaxHp = 10 + Vit·4 + Level·2 is always even, so the revive round-up never actually rounds today — implemented + tested anyway per the card's pin (honest against a retune).
3. **T2.2 judgment calls:** the throw type for `CanChangeTo == false` is `InvalidOperationException` (the codebase's state-violation type — T1.4/T2.1 precedent), message `Cannot change class '<from>' -> '<target>' at level <level>.`; the clamp direction is `min(old, newMax)` (never heals — asserted both ways + a whole-tree sweep: every base→branch@10 and branch→elite@20 under low and high pool profiles); a same-class change throws (CanChangeTo rejects self-to-self); the message uses ASCII `->` for console safety (comments keep the house `→`).
4. **T2.3 judgment calls:** `PartyAvgLevel` = ACTIVE-only floored average (reserves are the guild roster, §8.1 — excluded; a custom-roster test pins the scope + rounding: active 4/5 → 4, reserves 10/10 would drag the combined average to 7); the silent skip catches `FileNotFoundException` + `JsonException` for `campaign.json` (skip the directory) and the same two types on the `ReadParty` path (degrade the average to 0 — the "list NEVER throws" pin), plus a defensive guard for a hand-written `"active": null` list (System.Text.Json doesn't enforce the non-nullable annotation); enumeration edge cases tested (non-matching directory `other/`, a FILE named `campaign_x`, and the `current` pointer all excluded); the two-campaign test creates in the REVERSE of ordinal order (seed 2 first, then 1) so an enumeration-order leak fails.

## New API surface (reference for the next phase's prompts)

```csharp
// Town/TownServices.cs (T2.1) — pure; inputs never mutated (throwing paths included)
public static class TownServices
{
    public const int EatGoldCost = 5;          // D6/D8 placeholder
    public const int EatRestorePercent = 10;   // floor rounding, capped at max
    public const int ReviveShardCost = 10;     // D7 placeholder
    public const int ReviveHealDivisor = 2;    // Hp := ceil(MaxHp / divisor)
    public static (CampaignMeta Meta, PartyFile Party) Rest(CampaignMeta meta, PartyFile party);
    public static (PartyFile Party, InventoryFile Inv) Eat(PartyFile party, InventoryFile inv);
    public static (PartyFile Party, InventoryFile Inv) Revive(PartyFile party, InventoryFile inv, string characterId);
}
// Throws: ArgumentNullException (null args) · KeyNotFoundException (Revive: id not an ACTIVE
// member; Derive catalog exceptions propagate) · InvalidOperationException (Revive: not fallen —
// names id + state; Eat: insufficient gold / Revive: insufficient shards — via SpendGold/SpendShards)

// Classes/ClassChange.cs (T2.2) — pure; NEW Character
public static class ClassChange
{
    public static Character Change(Character c, string targetClassId);   // D11
}
// Throws: ArgumentNullException (null args) · KeyNotFoundException (unknown class id — current OR
// target, via ClassTree.ById; unknown equipment id via Progression.Derive) ·
// InvalidOperationException (rejected transition — names both ids + the level; same-class included)

// Save/SaveRepository.cs (T2.3) — CampaignInfo record (top-level, namespace LlmRpg.Core.Save)
public record CampaignInfo(string Id, string Name, int Day, string Status,
    string CastleVariant, int PartyAvgLevel);   // avg = ACTIVE-only, floored; 0 on missing/corrupt party.json
// inside SaveRepository:
public IReadOnlyList<CampaignInfo> ListCampaigns();   // NEVER throws; ordinal id order;
// campaigns/ missing → empty; campaign_* dirs only; corrupt campaign.json → silent skip
```

The phase-1 surface is unchanged (see `docs/handoffs/m2-phase-1-handoff.md`): `TownTime`, `ShopCatalog`/`ShopOps`, `BlacksmithOps`, `CampaignMeta.Time`.

## Planning notes for phase 3

- **Phase 3 is the first presentation phase** — `src/LlmRpg.Game` has NO automated tests; verification = build + full Core suite + headless exit paths, with visual acceptance by the orchestrator/owner under the §2.5 window protocol (Xwayland `:1`, `DISPLAY=:1` required, key injection, owner's eyes; `--root /tmp/opencode/m2-<card>` — NEVER the real XDG dir).
- **T3.1 `TownGame` host** — mirror `DungeonWalkGame.cs` (ctor loads before the window opens; mode-aware Esc via `ExitRequested`; no locks in Update/Draw; 1024×600; Dialogue font + '?' fallback — `Game1.cs` pattern). `TownGameOptions(string? Root)`; `TownState` (campaign id + `CampaignMeta`/`PartyFile`/`InventoryFile`/`WorldState`, all null at the title — card's choice: nested record or small class); the host exposes the repo + `PushScene`/`PopScene` + `Autosave()` (writes campaign/party/inventory/world atomically; no-op while no campaign is loaded; triggers wired in T6.1). Ships with a minimal inline placeholder scene ("title arrives in T3.3; Esc exits").
- **T3.1 `Program.cs`** — no args → `TownGame` (default); `--root <dir>` → `TownGame(root)`; `--scaffold` → `Game1` (Maren, unchanged); `--grid`/`--explore` blocks byte-identical. Missing/blank `--root` value → `[root] …` on stderr + exit 1 WITHOUT a window; `--root` + `--scaffold` together → error + exit 1.
- **T3.2 `Ui/Widgets.cs`** — `MenuList` (rows with label + optional dim detail, Up/Down wrap, Enter selection, scroll viewport, selection highlight, selected index + raise-selection event), `Panel` (border + title line), `HeaderBar` ("Day {d} – {time}" left / "Gold {g} · Amber Shards {s}" right), `PartyBar` (per active member "name  HP x/y  TP x/y"), `TextInput` (printable + Backspace + Enter confirm + Esc cancel, 80-char cap), `Toast` stack (last N, no timers in M2), `HintStrip` (controller hints). POC-2 color language (Gold selection highlight, dark warm grays, GhostWhite text); explicit bounds + content, no implicit global state; scenes own input edge-detection. Report the widget API surface for the scene cards' prompts.
- **T3.3 `TitleScene`** — §5.1 row order: "Continue — {name} (Day {d})" (enabled only when the pointer resolves to a readable campaign; else dim "Continue — no campaign"), "Load old campaign…" (submenu from `ListCampaigns` — rows "{name} — Day {d} · {status} · Lv ~{avg}"; Enter loads: `SetCurrentCampaign` + load the `TownState`), "New campaign…" (name `TextInput` non-blank → premise `TextInput` optional → one-line "The chronicle is written… the castle takes shape" beat → `CampaignFactory.Create` with the stub generator + the host's repo → load the `TownState`), "Quit". Footer: resolved save root + campaign count (D10's dev-friendly stand-in). Mode-aware Esc (top level exits; submenu/input cancels one level). After create/load → the town placeholder ("Town hub arrives in T4.1 — Esc returns to the title").
- **Domain ops available to the scene cards (all verified):** `TownTime`, `ShopCatalog`/`ShopOps`, `BlacksmithOps`, `TownServices.Rest·Eat·Revive`, `ClassChange.Change`, `PartyOps` (M1 recruit/swap/dismiss/hire), `InventoryOps` (M1), `CharacterRoll.Rename`, `CampaignFactory.Create`, `SaveRepository` (+ `ListCampaigns`). Hire determinism seed (D12): `SeededRng.Mix(campaignSeed, activeCount + reservesCount)`.
- **Observation carried from phase 1:** there is NO equip op in M2 — town ops never touch `Character.Equipment` slots (the status screen shows empty slots at start). Equipping belongs to the M5/M7 gear pass; do not add it in phases 3–6.
- **Guild screen note (T5.1, later):** `ClassChange` targets come from `ClassTree.BranchesOf`/`EliteOf` filtered by `CanChangeTo` at the character's level; empty → a dim "no eligible class" row.

## Fixture facts

- Starter inventory = 100 gold / 0 amber shards / no items (`CampaignFactory`); roster = 8 recruits `char_01`..`char_08` (`char_01`..`char_04` active, `char_05`..`char_08` reserves), ALL level 1 (`StartingRoster.Generate(seed)` — deterministic per seed); the stub arc's castle variant flows into `campaign.json` + `story/arc.json`.
- Campaign id shape `campaign_<seed:x8>` (hex, lowercase); `SetCurrentCampaign` points at the LAST create; explicit non-negative seeds in tests (never the `TickCount` fallback; negative → `ArgumentOutOfRangeException`).
- `TownServices` constants: eat 5 gold / +10% floor restore / revive 10 shards / ceil half-MaxHp. `ListCampaigns`: ACTIVE-only floored average; missing/corrupt `party.json` → 0.
- Test-harness temp roots: Guid-named under `Path.GetTempPath()/opencode` (`SaveRepositoryTests.NewTempRoot` convention) — the real data dir (`~/.local/share/llm-rpg`) is NEVER touched.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. Phases 1–2 are fully headless and DONE — no DISPLAY/X11, no model/GPU (M2 has NO inference path at all, D1).
- **Window protocol (phases 3–6):** Xwayland `:1` (under cosmic-comp); `DISPLAY=:1` required for every window run — a VALID window run without it hangs indefinitely (SDL blocks at window init; `timeout 30` + exit 124 = hung). Deterministic exit-1 paths (bad args, ctor validation failures) work headless and are the scene cards' headless evidence.
- **Key injection:** `/tmp/opencode/xtest-venv/bin/python /tmp/opencode/xclick-send.py :1 --pid <gamePid> <key>` (click-to-focus + XTest; always target by `_NET_WM_PID`). Helper listing: `/tmp/opencode/xkey.py`.
- **Visual verification:** GL windows can't be screenshotted — the owner's eyes are the pixel channel; the orchestrator injects keys, the owner reports.
- **Playtest save roots:** every `TownGame` run uses `--root /tmp/opencode/m2-<card>` — NEVER the real XDG dir. POC-2 fixture dirs stay untouched.
- `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone (do not commit, do not delete).
- Working tree must stay clean between phases; all phase-2 changes are committed (`ce43349` + this handoff).

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -8` (expect this handoff commit → `ce43349` → `69590b4` → `5c0a3d9` → `37e753a` → `fd1b9d7` → `5e75368` → `11dd60e`), `git status --porcelain` (clean), build green, **35 suites green**.
2. Read this doc + `docs/plans/m2.md` §6 phase-3 cards (T3.1–T3.3) + §2.5 window protocol + D2/D10 + the §5 `TownGame`/`Program.cs` sketch; READ `DungeonWalkGame.cs` + `Game1.cs` + `Scenes/DungeonWalkScene.cs` before dispatching T3.1.
3. Dispatch phase 3: T3.1 → T3.2 → T3.3 (strictly sequential — shared `TownGame.cs`/`Program.cs`; T3.2's files are disjoint but the phase order is sequential by default). Each card verified by build + FULL suite + headless exit paths; visual smoke under the window protocol with the owner (DISPLAY=:1, `--root /tmp/opencode/m2-<card>`). Then the phase commit `feat(m2): phase 3 — presentation foundation` + `docs/handoffs/m2-phase-3-handoff.md` as its own commit (rule 4).