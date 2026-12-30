# M4 handoff — Phase 2 complete (quest domain II: D8 travelable refinement + side-quest catalog seeding + M3 executor seam swap; 45 suites; phase 3 next)

**Date:** 2026-12-24 · **Handed off after:** Phase 2 (T2.1–T2.3) · **Commit:** `2ca21ce`
**Plan:** `docs/plans/m4.md` (§2.1 delegation rules, §2.3 progression — REBASED, see below, §2.4 tracking checklist, §4 decisions D1–D12, §6 task cards — T2.1–T2.3 at ~L347–376). Phase 2 ran in order T2.1 → T2.2 → T2.3 per the §2 phase table (strictly sequential — shared touch points). **PHASE 2 IS COMPLETE.** This doc closes the M4 phase-2 checkpoint chain; the commit is a separate delegation (plan rule 4).
**Sources:** `docs/handoffs/m4-phase-1-handoff.md` (phase-1 authority); `docs/handoffs/m4-phase-2-t2.2-handoff.md` (the mid-phase doc `523eb7a` — T2.1/T2.2 detail authority + probe facts + the Do #3 adjudication + safety rails); the commit bodies of `2ca21ce` + `2683a9f` (the verbatim deviation records — this doc summarizes, not duplicates); the shipped sources (all file:line citations below VERIFIED against the tree at `2ca21ce`, 2026-12-24).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed; section at `agent.md:444`, the delegation rule at `:456–465`, the carry-in requirement at `:463–465`):** the orchestrator session performed NO actions itself — every action (builds, test/gate runs, game launches, key injection, captures, process kills, file edits, commits, doc writes) was delegated to subagents with exact instructions; the orchestrator's own work was reviewing reports, adjudicating, and composing the next delegation. This covers ALL of phase 2: the T2.2 test-drift fix + its gates, every edit, every commit in the chain below (T2.1's `3e46cbd` predates this session window — landed by the previous session's delegations), the mid-phase handoff commit (`523eb7a`), and this doc write. Phase 2 is fully headless (no game launches, no windows, no injection, no captures; CLI smokes on isolated /tmp/opencode roots). The rule fact must be CARRIED INTO EVERY PHASE/MILESTONE HANDOFF.

**Harness event (recorded so the chain is auditable):** the T2.3 action subagent was auto-handed-off mid-work (QuestDungeons.cs mid-edit, uncompiled; 5 edits applied) to a continuation session, which completed the card via its own handoff doc — no tree impact beyond the card's own edits (deviation 5 below).

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (**0 Warning / 0 Error**); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **45 suites, 0 failures** (gate tail `[runner] 45 suite(s), 0 failure(s). OK` recorded in `2ca21ce`'s commit body).
- Commits (M4 phase-2 chain, newest first): `2ca21ce` (`feat(m4): phase 2 checkpoint — T2.3` — 8 files, +1631/−169: `QuestActionHandler.cs` new 402 lines, `ActionExecutor.cs` seam swap (286 changed), `QuestDungeons.cs` CreateStandalone, `ActionValidator.cs` dedup (20), `QuestActionHandlerTests.cs` new 624 lines = 45th suite, `ActionExecutorTests.cs` +227, `M3AcceptanceTests.cs` re-pin (26), `m4.md` tick) ← `523eb7a` (mid-phase handoff doc, 124 lines) ← `2683a9f` (`feat(m4): phase 2 checkpoint — T2.2` — 7 files, +1308/−237) ← `3e46cbd` (`feat(m4): phase 2 checkpoint — T2.1` — 4 files, +140/−57) ← `c1b7dd6` (`docs(m4): phase-1 handoff`). Working tree was CLEAN on `main` at `2ca21ce` before this handoff doc (plan rule 4: this doc commits on its own right after — a separate delegation).
- §2.4 tracking checklist (`m4.md:122–137`): **T1.1–T2.3 ticked `[x]`** (each tick rode its card's checkpoint commit — the M4 choice, phase-1 handoff decision 2; see deviation 4). T3.1–T5.1 unticked (phases 3–5).
- **Phases 1–2 are fully headless** (§2.5: no DISPLAY, no model/GPU — the quest gate runs on the stub arc + catalog, D9). Phase 3+ uses the window protocol.
- No game processes running at handoff (none were ever started this phase). `agent.md` (gitignored) is the operational reference — including the orchestrator-delegation rule above, which must be carried into every future phase/milestone handoff.

## Suite progression (rebased) — phase 2 on the ACTUAL baseline

The plan's §2.3 progression (`m4.md:109`) assumes a **36-suite baseline** (written 2026-12-22, before M3 finished); **the ACTUAL baseline is 40** (M3 shipped 40 — `m3-phase-4-handoff.md`; the phase-1 handoff's rebase section is the authority). Phase 2's progression, confirmed by each commit body's gate tail:

**40 (M3 baseline) → 41 (T1.1) → 42 (T1.2) → 42 (T1.3 append holds) → 43 (T1.4 — phase-1 end) → 43 (T2.1 append HOLDS — phase-2 start) → 44 (T2.2 — `SideQuestCatalogTests`) → 45 (T2.3 — `QuestActionHandlerTests`) → 45 (P3–P4.1) → 45 (T4.2 append) → 46 (T4.3) → 46 (P5). M4 ENDS AT 46 SUITES.** Every card dispatch must quote the REBASED numbers, not §2.3's.

## What phase 2 shipped (per card)

### T2.1 `3e46cbd` — D8 travelable refinement — suite HOLDS 43

Shipped `QuestOps.IsTravelable` (`src/LlmRpg.Core/Story/QuestOps.cs:524` — the refined D2/D8 rule) into BOTH consumers, rule-swap-only (row building byte-identical): `WalkCommand.SelectTravelableDungeon` (`src/LlmRpg.Poc2/Commands/WalkCommand.cs:384` → `IsTravelable` at `:388`) + `LabyrinthScene.BuildTravelableList` (`src/LlmRpg.Game/Scenes/LabyrinthScene.cs:345` → `:350`). `Poc2WalkTests` append (+102; scenario 9 `RefinedTravelableRulePostedSideQuestStaysTravelable` at `:1428`). The mid-phase doc's T2.1 summary + `3e46cbd`'s commit body are the detail authority.

### T2.2 `2683a9f` — SideQuestCatalog + factory seeding — the 44th suite

- **`src/LlmRpg.Core/Story/SideQuestCatalog.cs` (new, 182 lines)** — 3 static defs, ONE constants block (`:121–126`; D9 tunables = the gold amounts): (a) **barkeep** — `q_the_barkeep_s_lost_locket` / "The Barkeep's Lost Locket" / `ExistingQuest1` (binds quest 1's dungeon `dg_crypt_01` via `QuestDungeons.BindExisting`) / chest flag `barkeeps_lost_locket` / gold 60 (`:135–142`); (b) **veteran_patron** — `q_the_ember_road_courier` / inline `ember` floors 2 → `dg_ember_05` / monster flag `embers_ash_courier` / gold 80 (`:150–157`); (c) **inn_patron** — `q_whispers_at_the_sunlit_inn` / inline `frost` floors 1 → `dg_frost_04` / teleport flag `inn_whisper_lead` / gold 45 (`:165–172`). Flag names chosen OUTSIDE the stub's pattern pool (header `:22–31` — can never collide campaign-wide, D4); giver ids pinned by M3's roster (`assets/npcs.json`, m3.md D6 — header `:15–20`); rewards D7 — fixed tunable gold only (level-1 band, no items, non-negative — header `:42–45`). **The barkeep slug fix (within scope, orchestrator-adjudicated — mid-phase doc adjudication 3):** `QuestOps.Slug` (`QuestOps.cs:704`, mirror doc `:699`) folds the apostrophe to `_s_`, so "The Barkeep's Lost Locket" pins **`q_the_barkeep_s_lost_locket`** — the pinned id corrected to the engine's actual `AssignQuestId` output (`QuestOps.cs:116`) before the card closed.
- **`src/LlmRpg.Core/CampaignFactory.cs` (edit, +137)** — side-quest seeding AFTER the story loop, BEFORE `WriteWorld` (header `:65`, `:132`; loop `:288`–372): per def `AssignQuestId` (`:290`) → resolve the dungeon FIRST (the AddQuest ordering contract) → inline: `QuestDungeons.CreateForQuest` at level 1 = creation-time party average + `WriteDungeon` + index append (`dungeonCountBefore` grows per def — D6 seeds stay distinct); existing: `QuestDungeons.BindExisting` + rewrite quest 1's file (original placements preserved — QuestBinder appends) + an empty-arc guard (`:337–344`) → `QuestOps.AddQuest` (birth state per D1: visible+hidden "posted" — AddQuest owns the birth state). Write order unchanged: world (`:375`) → arc (`:379`) → pointer LAST (`:380`).
- **`tests/LlmRpg.Core.Tests/SideQuestCatalogTests.cs` (new, 296 lines)** — the 44th suite: defs resolve (themes/items/givers), names snake_case + non-reserved + non-colliding vs the stub patterns, rewards valid.
- **`tests/LlmRpg.Core.Tests/CampaignFactoryTests.cs` (edit, ~500 changed)** — story-scoped invariants become `Kind == "story"`-filtered; side-quest assertions added (3 posted visible+hidden; existing-target bound onto quest 1's file; inline dungeons carved+bound+indexed; world echoes); `AssertBoundPlacements` REWORKED to group placements by dungeon file (`:911` — signature `(DungeonFile, IReadOnlyList<Quest>, string)`; call sites `:185`, `:472`, `:631`) — the grouping model the AcceptanceTests fix mirrors.
- Gate (commit body): build 0W/0E; `[runner] 44 suite(s), 0 failure(s). OK`; CLI smoke `poc2 walk --create --seed 4242 --out <isolated /tmp/opencode root>` exit 0 — travelable `dg_crypt_01` found; real XDG dir untouched.

### The T2.2 test-drift fix — the Do #3 scope extension (completed this session; the mid-phase doc carries the plan + probe facts)

The gate was RED after T2.2's card-mandated seeding: `[runner] 44 suite(s), 97 failure(s)` — 96 `AcceptanceTests` failures (per-quest placement pins break on quest 1's SHARED `dg_crypt_01` file — the barkeep `BindExisting` adds a 5th placement) + a `Poc2WalkTests` fixture throw ("no travelable dungeon" — its local two-field mirror locked every posted side dungeon). The SHIPPED product code was correct; the drift was in the two STALE out-of-scope test suites. Fix scope: ONLY the two test files — no product code, no weakening (every check's intent preserved):

- **(a) `AcceptanceTests`** — call site restructured per DISTINCT dungeon file (`:135` — each file checked once with the quests pointing at it); `CheckBoundPlacements` reworked to GROUP placements by dungeon file (signature `(DungeonFile dungeon, IReadOnlyList<Quest> quests, Stats stats, string ctx)` at `:333`; expected declarations = the quests' flags concatenated in quest order; mirrors `CampaignFactoryTests.AssertBoundPlacements`) — walkable placement per flag, chest→'C'/door→'D'/teleport→'T'/monster→'Q' purpose rules, flag-name set equality, byte-identical dungeon round-trip all preserved.
- **(b) `Poc2WalkTests`** — the local two-field mirror replaced by a first-index-order walk over the shipped `QuestOps.IsTravelable` (exact port of `WalkCommand.SelectTravelableDungeon` — `:1870`); the OLD two-field walk preserved as a named helper `SelectTravelableDungeonLegacyTwoField` (`:1893`) ONLY to pin the refined-vs-legacy divergence (`:1480`, `:1499`). Scenario 6 (`TravelableRuleExcludesHiddenQuestDungeons` `:998`) → refined travelable sets (4242 `[dg_crypt_01, dg_ember_05, dg_frost_04]`; 5153 `[dg_crypt_01, dg_ember_08, dg_frost_05]` — its story quests consume `dg_ember_05`/`dg_frost_04`, so D6 index growth shifts the side ids). Scenario 9 updated with the deviation RECORDED IN-FILE — T2.1's refined==legacy agreement is FALSE post-T2.2 (legacy first pick = NONE; refined = `dg_crypt_01` first). Pinned walk totals → probe-verified facts (4242: targets 15, steps 357, chests 3, FlagSet 3, flags `[slain_crypt_warden, barkeeps_lost_locket, opened_crypt_vault]`; 5153: targets 11, chests 2, FlagSet 2, flags `[recovered_chalice, barkeeps_lost_locket]`; barkeep chest pins (11,0) "Tomb Relic" / (9,0) "Crypt Coin Pouch") — the probe re-run was byte-identical to the recorded facts (mid-phase doc §"Probe facts" is the authority).
- Gate after fix (rides `2683a9f`): build 0W/0E; `[runner] 44 suite(s), 0 failure(s). OK`; CLI smoke exit 0.

### T2.3 `2ca21ce` — the M3 executor seam swap — the 45th suite (first M3-integrating card; rule 9 reconciliation done)

- **`src/LlmRpg.Core/Actions/ActionExecutor.cs` (seam swap, 286 changed)** — `Execute` gains an OPTIONAL trailing `QuestActionContext?` param (`:224–227`); the three quest cases (`:311–370`) call the PURE `QuestActionHandler` with the working state threaded per action (evolved arc / flag-synced world / composed inventory — `:337–344`); context-less quest actions reject with a per-type named reason `"{type} requires quest context"` (`:324–329` — the DialogScene path until T4.1); `ExecutionOutcome` gains source-compatible trailing `Arc` (null = unchanged) + `DungeonWrites` (`:112–118`); `DeferredMilestone` removed, `DeferredType` → `WireTypeName` (`:500–506`); the header's pinned Detail/Reason tables re-pinned (`:43–69` — Detail = the handler's Results line carrying the engine-assigned ids; quest rows `:51–58`, context-less reason `:61–64`).
- **`src/LlmRpg.Core/Actions/QuestActionHandler.cs` (new, 402 lines)** — add_quest (engine id via `QuestOps.AssignQuestId` D3 `:226`; inline "new" → `QuestDungeons.CreateForQuest` carve+bind+index BEFORE `QuestOps.AddQuest` per the ordering contract `:240–282`; existing id → `BindExisting` + the bound file in `DungeonWrites` `:283–329`), create_dungeon standalone (`QuestDungeons.CreateStandalone` — carve + index, NO bind `:353–370`), complete_quest (`QuestOps.TurnIn` — T1.3's active+all-flags reading keeps validator+handler in step `:381–392`). NO file IO (D10). Tunables: Kind "side" (`:143`) / Giver "barkeep" (`:155`) / the "new" marker (`:163`); write paths `dungeons/<id>.json` (`:401`).
- **`src/LlmRpg.Core/Story/QuestDungeons.cs` (edit)** — `CreateStandalone` (`:326–341`) + shared private `Carve` (`:371–404`) — `CreateForQuest`/`BindExisting` behavior untouched (QuestDungeonsTests green unmodified).
- **`src/LlmRpg.Core/Actions/ActionValidator.cs` (dedup — the phase-1 follow-up routed here)** — private `ReservedCastleVariantFlag` → `FlagRegistry.ReservedCastleVariant` (`:334–336` — one rule source); the wire-shape regex KEPT (`SnakeCasePattern` `:140` — it validates protocol input, not the domain rule; now documented `:307–311`).
- **Tests:** `QuestActionHandlerTests.cs` (new, 624 lines — the 45th suite): inline/existing/standalone/turn-in happy + precondition throws + guards, purity via JSON snapshots, determinism. `ActionExecutorTests.cs` (+227): the milestone test rewritten as the context-less bound (`:335` ff.) + the appended seam test (8 actions apply `:421`; NN grows `dg_crypt_01`→`02`→`03` `:425–428`; writes = bound + unbound `:457–463`; gold 185 `:443` / bone 3 `:444`) + an isolation test. `M3AcceptanceTests.cs` (26 changed): the protocol-loop re-pin — the three pinned "{type} arrives in M4" strings at :248/:250/:252 → the context-less strings (now `:252–257`); counts 4/3 untouched; no other section touched.
- Gate (commit body): build 0W/0E; `[runner] 45 suite(s), 0 failure(s). OK`; no CLI smoke (no CLI change).

## Deviations / interpretations / plan-drift (record — carry forward)

1. **T2.2 scope extension (Do #3 sanction — boss-flagged, CAN redirect; `m4.md:365`):** the two out-of-scope test suites (`AcceptanceTests` + `Poc2WalkTests`) fixed NOW rather than deferred — gate discipline forbids committing red; the fix-session deviations (8) recorded: (a) the 7-entry end-state count clarification; (b) the legacy-rule helper preserved to pin the divergence (nothing weakened); (c) probe-verified checks added beyond the minimum (barkeep placement pins, refined travelable-set SequenceEqual for both seeds, the side-travelable loop, the refined-first-pick pin — all from the re-run probe, byte-identical to the recorded facts); (d) scenario 9's deviation recorded in-file; (e) wording-only fixes for now-false claims (scenario 3 messages, scenario 9 "shipped"→"legacy" ×3, the `CreateFixture` throw message); (f) `PrintEvidence` count quest→distinct-file (display-only); (g) in-file line drift verified before editing; (h) the probe dir left in place (outside the repo). The mid-phase doc carries the plan + the verbatim adjudication.
2. **T2.3 file-map extensions (both routed, both landed):** `M3AcceptanceTests.cs` joins (phase-1 deviation 1 — the plan's file map `m4.md:370` omits it; the seam removes the three pinned "{type} arrives in M4" strings at :248/:250/:252) + `ActionValidator.cs` joins (the phase-1 follow-up — "T2.3's seam card is the natural host"; the dedup landed, the wire regex kept).
3. **T2.3 wiring decisions + the 7 recorded deviations (all adjudicated accepted — `2ca21ce`'s body carries the verbatim detail):** (1) `QuestActionContext` has a 6th OPTIONAL trailing `DungeonFiles` param (the §5 sketch = 5 fields — the existing-bind path needs the target `DungeonFile` and the handler does no IO; the card sanctions adapting the param shape); (2) the context-less reason is PER-TYPE ("add_quest requires quest context") — keeps the 1:1 mapping of the three old pins alive; (3) quest `Detail` = the handler's single Results line (carries the engine-assigned ids; formats pinned verbatim in the executor header `:51–58`); (4) `ExecutionOutcome.Arc` null = unchanged; the executor always passes the accumulated `DungeonWrites` list (the record default null is source-compat only; both determinism self-comparisons verified safe); (5) add_quest pins Kind "side" / Giver "barkeep" as handler tunables (the wire `QuestSpec` carries neither — D5 default + §7 Tavern row; barkeep passes `QuestOps`' side-giver rule + the M3 roster) → ROUTED follow-up: a per-NPC giver from dialog context is a refinement candidate; (6) slugs keep articles — engine ids are `q_the_*` (the tests pin the real slugs); (7) the one remaining "arrives in M4" grep hit (`QuestActionHandler.cs:9`) is past-tense seam history — deliberate.
4. **Commit practice (house style, carried):** per-card checkpoint commits carry their §2.4 tick (the M4 choice — phase-1 handoff decision 2); handoff docs commit on their own right (this doc included — the M3 tracked-session-handoff precedent).
5. **Harness event:** the T2.3 action subagent auto-handed-off mid-work (QuestDungeons.cs mid-edit, uncompiled; 5 edits applied) to a continuation session that completed the card via its own handoff doc — recorded so the chain is auditable; no tree impact beyond the card's own edits.
6. **CLOSED carry-in:** the ActionValidator private-constant reconciliation (phase-1 deviation 2a / mid-phase carry-in) LANDED at T2.3 — removed from the open list (the wire regex is kept by design; deviation 3's host note above).

## New API surface (for the next phases' prompts — "do not re-derive or edit")

Exact signatures from the shipped files at `2ca21ce` (verified):

```csharp
// Actions/QuestActionHandler.cs — PURE, no file IO (D10)
public sealed record QuestActionContext(            // :94–100 — the §5 sketch's 5 fields + ONE optional trailing param (deviation 3.1)
    long CampaignSeed,
    int PartyAvgLevel,
    StoryArcFile Arc,
    WorldState World,
    InventoryFile Inv,
    IReadOnlyList<DungeonFile>? DungeonFiles = null);   // existing-bind targets keyed by DungeonFile.Id; null → the bind path throws its named reason

public record QuestActionResult(                    // :118–123 — null components pass the caller's input through unchanged
    StoryArcFile? Arc,
    WorldState? World,
    InventoryFile? Inv,
    IReadOnlyList<(string Path, DungeonFile File)> DungeonWrites,   // repo-relative "dungeons/<id>.json" (:401) + the file
    IReadOnlyList<string> Results);                 // one line per outcome — the Applied Detail

public static class QuestActionHandler              // :132
{
    public static QuestActionResult ExecuteQuestAction(QuestActionContext ctx, GameAction action);   // :191
    // private per-type: HandleAddQuest (:222) / HandleCreateDungeon (:353) / HandleCompleteQuest (:381)
    // tunables: SideQuestKind "side" (:143) / DefaultSideQuestGiver "barkeep" (:155) / NewDungeonMarker "new" (:163)
}
```

```csharp
// Actions/ActionExecutor.cs — the T2.3 seam
public static ExecutionOutcome Execute(IReadOnlyList<GameAction> actions,
    WorldState world, InventoryFile inventory,
    Action<DisplayDialogAction>? onDisplayDialog = null,
    QuestActionContext? questContext = null)        // :224–227 — the NEW signature (the trailing param is OPTIONAL — M3 callers unchanged)

public sealed record ExecutionOutcome(              // :112–118 — the trailing fields default so the M3 construct/compare shapes stay source-compatible
    WorldState World,
    InventoryFile Inventory,
    IReadOnlyList<AppliedAction> Applied,
    IReadOnlyList<RejectedAction> Rejected,
    StoryArcFile? Arc = null,                       // null = unchanged (the caller's input arc stands)
    IReadOnlyList<(string Path, DungeonFile File)>? DungeonWrites = null);
```

- **Context-less rejection wording:** `"{type} requires quest context"` (`ActionExecutor.cs:327`) — type = the §13.2 wire name via `WireTypeName` (`:500–506`): `add_quest` / `create_dungeon` / `complete_quest` (e.g. `"add_quest requires quest context"` — `M3AcceptanceTests.cs:252` pins it).
- **Re-pinned quest Detail rows** (the executor header table `:43–69`; Detail = the handler's Results line, passed through at `:369`): add_quest `Quest '{title}' added ({questId}) — dungeon '{dungeonId}' carved and bound.` | `... flags bound onto.`; create_dungeon `Dungeon '{dungeonId}' carved — {floors} floors at level {level}.`; complete_quest `Quest '{questId}' completed — reward granted.`
- **`QuestDungeons.CreateStandalone`** (`Story/QuestDungeons.cs:326–328`): `(string themeId, int floors, string? name, int dungeonLevel, long campaignSeed, WorldState world, StoryArcFile arc)` → `QuestDungeonResult` (`:98`) — the CARVED (UNBOUND) file + NON-NULL index entry + assigned id (`:326–341`); NO flag bind (the 4000+n bind stream UNUSED); the D6 carve stream `Mix(campaignSeed, 3000 + n)` rides the shared private `Carve` (`:371–404` — ONE path across `CreateForQuest` `:208` + `CreateStandalone`; `BindExisting` `:268` untouched). The caller appends the index entry + persists via `WriteDungeon` (D10).
- **`SideQuestCatalog`** (T2.2 — the mid-phase doc carries the detail): `SideQuestDungeonTarget` (`:55`) = `ExistingQuest1` (`:63`) | `InlineDungeon(string ThemeId, int Floors)` (`:77`); `SideQuestDef(Id, Title, Description, Giver, Dungeon, Flags, Reward)` (`:102–109`); `SideQuestCatalog.All` (`:181` — the 3 defs in seeding order).
- **`ActionValidator` (dedup landed):** the reserved check consumes `FlagRegistry.ReservedCastleVariant` (`:334–336`); the WIRE-shape regex `SnakeCasePattern = "^[a-z][a-z0-9_]*$"` KEPT (`:140` — protocol-input validation, looser than the domain rule by design; documented `:307–311`).
- **T4.1-critical fact:** `DialogScene.cs:907` still calls `ActionExecutor.Execute(...)` WITHOUT quest context (the call runs to `:915`; no `questContext` arg) → dialog-emitted quest actions are REJECTED (context-less) until T4.1 wires the context AND applies the outcome's `Arc`/`DungeonWrites` (repo writes + `Autosave`, D11). The seam is LIVE for direct/test callers now.
- **T3.x-critical facts:** `TownState` has NO `Arc` yet (T3.1 adds it — D12; the card at `m4.md:380–385`); the quest domain (`QuestOps` / `QuestDungeons` / `FlagRegistry` / `SideQuestCatalog`) is FINAL — phase 3 consumes it read-only + `TurnIn`/`AcceptQuest`.

## Follow-ups routed (not fixed here — the open list after phase 2)

- **Per-NPC giver for dialog add_quest** (T2.3 tunable: Kind "side" / Giver "barkeep" fixed — a refinement candidate when the dialog context knows the speaker; M4+ / M6).
- **`DungeonWalkScene.cs` third copy of the old two-field rule** (`BuildTravelableList` doc `:761–769` + method `:770`–797, the stale conjunct `:784` — `!quest.Visible || status=="hidden"`; the `--explore` interim path, M2 D9; deferred at T2.1 — a later card may swap it onto `QuestOps.IsTravelable`).
- **`WalkCommand` + `DungeonWalkScene` no-travelable failure message text** (`WalkCommand.cs:321–322`, `DungeonWalkScene.cs:261–262` — describes the OLD rule; copy-fix candidate; left byte-identical deliberately at T2.1).
- **Drink-staleness cache half (DD-T34-6)** — `TavernScene`'s cached `_inventory` vs post-dialog mutation; rides a phase-3 window (T3.x).
- **Quest-motif bleed** — prompt-tuning candidate; T4.2's seam verification is the natural checkpoint.
- **M3 phase-2 carryovers:** stale `RaonDialogueEngine.cs` comments (`src/LlmRpg.Inference/RaonDialogueEngine.cs` L272–274, L572–574 — comment blocks verified present at those lines; the staleness characterization is the M3 handoffs'); `AskAsync` turn-2 staleness; sidecar payload seed honoring.

## Fixture facts

- Phase 2 is PURE Core/headless — NO playtest roots, NO save dirs, NO windows, NO processes, NO captures this phase. CLI smokes used isolated /tmp/opencode roots (fresh per run; the real XDG dir never touched; POC fixture dirs untouched). Probe: /tmp/opencode/t22-probe (OUTSIDE the repo; the facts are recorded in the mid-phase doc + the re-run output was byte-identical).
- All test fixtures in-memory (hand-built records + StubArcGenerator/CampaignFactory/ThemeCatalog derives — never pin generated names; derive).

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. Suite count **45** (phase 2 complete; M4 ends at 46 — see the rebase section).
- Phases 1–2 fully headless; **phase 3 uses the window protocol**: Xvfb `:9` deterministic harness (fresh run dir per launch; settle 8–12 s; CPU-tick liveness; re-resolve the window id per launch — resolve BY NAME: `DISPLAY=:9 xwininfo -root -tree | grep -i llm | head -1 | grep -o '0x[0-9a-f]*' | head -1`; `pkill -x LlmRpg.Game`, never `-f`); `--root /tmp/opencode/m4-<card>` — NEVER the real XDG dir; DISPLAY `:1` is the owner-eyes path (XTest does NOT work there).
- **UNKNOWN-WRITER caution (carried):** re-check `git log --oneline -3` + `git status --porcelain` against the expected chain before EVERY commit (the M2 phase-4 precedent). The phase-2 chain was verified at every card.
- Gates: never pass `--noBuild`; `set -o pipefail` ($? after a pipe captures `tail`'s code); subagents never commit on the orchestrator's behalf beyond their delegation, never open a window (window runs are delegated to an action subagent on the orchestrator's instruction); cards dispatched strictly sequentially (phase 3 shared touch points: `TownGame.cs`, scene routing).
- Port 8123 is the game's; the owner's port-1234 llama-swap service — never kill it. Server exit 137 at Dispose-kill is expected. `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone.
- In-game launch (for the phase-4 playtest): `LLMRPG_BACKEND=sidecar LLMRPG_SERVER=$HOME/.local/share/llm-rpg/raon-native/linux-x64/llama-server LLMRPG_GPU=99 LLMRPG_VULKAN_DEVICE=Vulkan1` — the sidecar reasoning budget is wired (`SidecarReasoningBudget = 64` — `src/LlmRpg.Game/RaonRuntimeConfig.cs:49`, applied at `:79`).

## Next steps for the next session (phase 3 — presentation)

1. Re-verify baseline: `git log --oneline -5` (expect this handoff's commit → `2ca21ce` → `523eb7a` → `2683a9f` → `3e46cbd`), `git status --porcelain` clean, build green, **45 suites green**.
2. **T3.1** — host plumbing: `TownState.Arc` + TitleScene load fill + EvaluateQuests-on-load refresh (D11/D12; suite HOLDS 45; orchestrator smoke per the card's Verify — delegated window run under the §2.5 protocol). Then T3.2 (QuestJournalScene) → T3.3 (entry points) → T3.4 (CastleScene Ruler flow + the Autosave doc audit) → T3.5 (TavernScene request board) — strictly sequential; the drink-staleness cache half rides here.
3. Then phase 4 (T4.1 dialog quest-result application — the seam is now live: wire the quest context at DialogScene + apply Arc/DungeonWrites + Autosave; T4.2 tagging seam verification; T4.3 `M4AcceptanceTests` — suite → **46**, its green run IS the M4 headless sign-off evidence) and phase 5 (T5.1 manual §11.3 playtest + README + sign-off — final `feat(m4)` commit; M4 done → M5 next).
4. Carry the follow-ups above (the open list — routed, not fixed here).
