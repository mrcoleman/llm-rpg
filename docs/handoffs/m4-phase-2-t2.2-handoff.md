# M4 handoff — Phase 2 MID-PHASE PAUSE (T2.1 committed; T2.2 implemented but UNCOMMITTED; full gate RED pending the test-drift fix — fix session cancelled, next session completes/redoes it)

**Date:** 2026-12-24 · **Handed off at:** mid-phase-2 pause — **NOT** the phase-2 handoff (`m4-phase-2-handoff.md` is written at phase-2 completion per plan rule 4; this doc carries the T2.2 checkpoint state so the next session resumes cleanly) · **HEAD:** `3e46cbd` (T2.1), working tree DIRTY with T2.2's uncommitted work
**Plan:** `docs/plans/m4.md` (§2 delegation rules, §2.3 progression — REBASED, see below, §2.4 tracking checklist, §4 decisions D1–D12, §6 task cards — T2.1 at ~L347–356, T2.2 at ~L358–366, T2.3 at ~L368–376). **This is a mid-phase pause handoff — phase 2 is NOT complete.**
**Sources:** `docs/handoffs/m4-phase-1-handoff.md` (phase-1 authority); the cancelled fix session's handoff (`/home/markc/.local/share/opencode/handoffs/ses_d58d41006ffe0AP45fMys7s0ga-2026-12-24T08-37-52-309Z.md` — probe facts + fix plan carried forward below, read-only); the working tree (all file:line citations below VERIFIED against it at write time, 2026-12-24).

## Roles & delegation — the orchestrator performed NO actions itself

> **Owner directive (2026-12-24; codified in `agent.md` "Operating rules" — gitignored, deliberately not committed):** the orchestrator session performs NO actions itself — every action (builds, test/gate runs, game launches, key injection, captures, process kills, file edits, commits, doc writes) is delegated to a subagent with exact instructions; the orchestrator's own work is reviewing reports, adjudicating, and composing the next delegation. **THIS DOC WAS WRITTEN BY A DELEGATED SUBAGENT per that rule.** This covers everything in this handoff window: the T2.1 card + its commit (`3e46cbd`), the T2.2 card's implementation (uncommitted — 5 working-tree entries), every gate run reported below, the cancelled fix session's dispatch, and every doc write. Phase 2 so far is fully headless (no game launches, no windows, no injection, no captures — §2.5: phases 1–2 use no DISPLAY/model/GPU; the single CLI smoke ran on an isolated temp root). **The rule fact itself must be CARRIED INTO EVERY PHASE/MILESTONE HANDOFF.**

## State at handoff

- **M4 phase 2 IN PROGRESS.** T2.1 COMMITTED (`3e46cbd` — D8 travelable refinement, suite HOLDS 43). T2.2 IMPLEMENTED but **UNCOMMITTED** (5 entries in `git status --porcelain` — see below). The full test gate is **RED** (`[runner] 44 suite(s), 97 failure(s)` — last reported; do NOT re-run before reading the gate section) because T2.2's card-mandated seeding changed campaign shape and two OUT-OF-SCOPE test suites pin the old shape.
- **The test-drift fix session (`ses_d58ccebc9ffemBVlzeuySbyQdn`, "autohandoff-21: Fix T2.2 test drift") was CANCELLED mid-work with NO report — the fix is INCOMPLETE.** The tree is now STABLE (no active editing session). What landed: ONLY the `tests/LlmRpg.Core.Tests/AcceptanceTests.cs` header doc-comment item-5 reword (verified at `:37–45` — it now names the shared-file reality: "a dungeon file can carry MULTIPLE quests' placements; the barkeep side def binds onto quest 1's file"). What did NOT land: the `CheckBoundPlacements` body rework (still the OLD per-quest version at `:324–362` — the killer pin is `:326–327`, `Checks.Equal(quest.Flags.Count, dungeon.Flags.Count)`), ALL `Poc2WalkTests.cs` changes (PRISTINE — verified: the local two-field mirror at `:1747–1771` and the `CreateFixture` throw at `:1455–1475` are untouched), and the green gate. **The next session must COMPLETE or REDO the fix from the recorded fix plan + probe facts below (resume-path step 1).**
- Commits (M4 chain, newest first): `3e46cbd` (`feat(m4): phase 2 checkpoint — T2.1` — 4 files: `docs/plans/m4.md` tick, `LabyrinthScene.cs`, `WalkCommand.cs`, `Poc2WalkTests.cs` +102 — verified via `git show --stat`) ← `c1b7dd6` (`docs(m4): phase-1 handoff`) ← `c0f348b` (T1.4) ← `52ed466` (T1.3) ← `c41d565` (T1.2) ← `e694be1` (T1.1) ← `9768aec` (`docs(m3): phase-4 handoff`) ← `c214c35` (M3 complete).
- §2.4 tracking checklist (`m4.md:122–137`): **T1.1–T1.4 + T2.1 ticked `[x]`** (each tick rode its card's checkpoint commit — the per-card M4 choice, phase-1 handoff decision 2); T2.2–T5.1 unticked. **T2.2's tick is PENDING** — it rides the T2.2 commit (resume-path step 3).
- No game processes running at handoff (none were started). `agent.md` (gitignored) is the operational reference — including the orchestrator-delegation rule above.

## Milestone progress

- **Phase 0 — prerequisite gate:** COMPLETE. M3 complete; the plan-level reconciliation against `docs/plans/m3.md` (executor seam, `GameAction` record names, dialog-memory tagging, NPC-roster ids) landed 2026-12-22; D1–D12 owner-confirmed. Phase-1 handoff deviation 1 carries the ONE drift found (the `M3AcceptanceTests.cs` pinned reject strings — routed into T2.3's dispatch, see below).
- **Phase 1 — COMPLETE** (quest domain I; ended **43 suites green**): T1.1 FlagRegistry `e694be1` (41st suite) → T1.2 QuestOps I `c41d565` (42nd) → T1.3 QuestOps II `52ed466` (append, holds 42) → T1.4 QuestDungeons `c0f348b` (43rd) → handoff `c1b7dd6`. Full detail + all recorded deviations in `docs/handoffs/m4-phase-1-handoff.md`.
- **Phase 2 — IN PROGRESS:**
  - **T2.1 COMMITTED (`3e46cbd`)** — D8 travelable refinement: the shipped two-field check (`!Visible || status=="hidden"`) swapped for the shared `QuestOps.IsTravelable` (`src/LlmRpg.Core/Story/QuestOps.cs:524` — refined rule at `:529–543`: index `status == "accessible"` AND no referencing quest `!Visible`; the `status == "hidden"` conjunct DROPPED per D2) in BOTH consumers — `WalkCommand.SelectTravelableDungeon` (`src/LlmRpg.Poc2/Commands/WalkCommand.cs:384` → `IsTravelable` at `:388`) + `LabyrinthScene.BuildTravelableList` (`src/LlmRpg.Game/Scenes/LabyrinthScene.cs:345` → `:350`) — rule-swap-only (row building byte-identical) + `Poc2WalkTests` append (+102; scenario 9 at `:1309–1407`). Suite HOLDS 43.
  - **T2.2 UNCOMMITTED** (4 files + the 1 landed doc-comment edit — see tree state + implementation summary below).
  - **Test-drift fix — CANCELLED mid-work** (incomplete; plan + facts recorded below).

## Suite rebase — §2.3's progression on the ACTUAL baseline

The plan's §2.3 progression (`m4.md:109`) assumes a **36-suite baseline** (written 2026-12-22, before M3 finished); **the ACTUAL baseline was 40** (M3 shipped 40 — `m3-phase-4-handoff.md`; the phase-1 handoff's rebase section is the authority). The **+4 rebase**, confirmed by each gate tail:

**40 (baseline) → 41 (T1.1) → 42 (T1.2) → 42 (T1.3 append holds) → 43 (T1.4 — phase-1 end) → 43 (T2.1 append holds — where T2.1 landed) → 44 (T2.2 — `SideQuestCatalogTests` is the 44th suite) → 45 (T2.3) → 45 (P3–P4.1) → 45 (T4.2 append) → 46 (T4.3) → 46 (P5). M4 ENDS AT 46 SUITES.** Every card dispatch must quote the REBASED numbers, not §2.3's.

## Current uncommitted tree state (STABLE — verified at write time)

The continuation session was CANCELLED; no session is editing the tree. Verbatim `git status --porcelain` as observed:

```text
 M src/LlmRpg.Core/CampaignFactory.cs
 M tests/LlmRpg.Core.Tests/AcceptanceTests.cs
 M tests/LlmRpg.Core.Tests/CampaignFactoryTests.cs
?? src/LlmRpg.Core/Story/SideQuestCatalog.cs
?? tests/LlmRpg.Core.Tests/SideQuestCatalogTests.cs
```

Exactly the expected 5 entries: T2.2's 4 (`??` `SideQuestCatalog.cs` — 182 lines; `??` `SideQuestCatalogTests.cs` — 296 lines; ` M` `CampaignFactory.cs` — +137; ` M` `CampaignFactoryTests.cs` — ~500 changed) PLUS the PARTIAL test-drift fix (` M` `tests/LlmRpg.Core.Tests/AcceptanceTests.cs` — 9 lines changed, **header doc-comment item-5 reword ONLY**, `:37–45`; the `CheckBoundPlacements` body at `:324–362` is still the OLD per-quest version). `tests/LlmRpg.Core.Tests/Poc2WalkTests.cs` is **PRISTINE** (absent from status — verified: local mirror `:1747–1771` + `CreateFixture` `:1455–1475` untouched). Nothing staged; HEAD `3e46cbd`. **The tree may still move if a new fix session starts — re-check status + log before every commit (UNKNOWN-WRITER caution, §2.5).**

## What T2.2 implemented (uncommitted — the 4 card files)

- **`src/LlmRpg.Core/Story/SideQuestCatalog.cs` (new, 182 lines)** — the 3 static defs, ONE constants block (`:121–126`; D9), `SideQuestDungeonTarget` = `ExistingQuest1 | InlineDungeon(themeId, floors)` (`:55–78`), `SideQuestDef` record (`:102–109`), `All` in seeding order (`:181`):
  - (a) **barkeep** — `q_the_barkeep_s_lost_locket` / "The Barkeep's Lost Locket" / `ExistingQuest1` (binds quest 1's dungeon `dg_crypt_01` via `QuestDungeons.BindExisting`) / chest flag `barkeeps_lost_locket` / gold 60 (`:135–142`).
  - (b) **veteran_patron** — `q_the_ember_road_courier` / "The Ember Road Courier" / INLINE `ember` floors 2 → `dg_ember_05` / monster flag `embers_ash_courier` / gold 80 (`:150–157`).
  - (c) **inn_patron** — `q_whispers_at_the_sunlit_inn` / "Whispers at the Sunlit Inn" / INLINE `frost` floors 1 → `dg_frost_04` / teleport flag `inn_whisper_lead` / gold 45 (`:165–172`).
  - Flag names chosen OUTSIDE the stub's pattern pool (header `:22–31` — can never collide campaign-wide, D4); giver ids pinned by M3's roster (`assets/npcs.json`, m3.md D6 — header `:15–20`); rewards D7 — fixed tunable gold only (level-1 band), no items, non-negative (header `:42–45`).
  - **Barkeep pinned id — the slug bug found + fixed DURING T2.2:** `QuestOps.Slug` (`QuestOps.cs:704`, mirror doc `:697–703`) folds the apostrophe to `_s_` ("Winter's Maw" → `winter_s_maw`), so "The Barkeep's Lost Locket" pins **`q_the_barkeep_s_lost_locket`** (header `:38–40`) — the pinned id was corrected to the engine's actual `AssignQuestId` output (`QuestOps.cs:116`) before the card closed; the commit body must record the fix.
- **`src/LlmRpg.Core/CampaignFactory.cs` (edit, +137)** — side-quest seeding AFTER the story loop, BEFORE `WriteWorld` (header `:65`, `:132`; loop `:288–373`): per def `AssignQuestId` (`:290`) → resolve the dungeon FIRST (the AddQuest ordering contract) → inline: `QuestDungeons.CreateForQuest(probe, 1, seed, world, arc)` at level 1 = creation-time party average (`:317–318`) + `WriteDungeon` (`:319`) + index append (`:326–329` — `dungeonCountBefore` grows per def, D6 seeds stay distinct); existing: `QuestDungeons.BindExisting(boundFirst, probe, seed, world.Dungeons.Count)` (`:362–363`) + rewrite quest 1's file (`:364` — original placements preserved, QuestBinder appends) + an empty-arc guard (`:337–344`) → `QuestOps.AddQuest` (`:371–372`). Birth state per D1: visible+hidden ("posted") — the probe carries `Status: "hidden", Visible: true` (`:313–314`, `:358–359`) and AddQuest owns the birth state. Write order unchanged: world (`:375`) → arc (`:379`) → pointer LAST.
- **`tests/LlmRpg.Core.Tests/SideQuestCatalogTests.cs` (new, 296 lines)** — the 44th suite: defs resolve (themes/items/givers), names snake_case + non-reserved + non-colliding vs the stub patterns, rewards valid.
- **`tests/LlmRpg.Core.Tests/CampaignFactoryTests.cs` (edit, ~500 changed)** — story-scoped invariants become `Kind == "story"`-filtered (`:130`, `:454`, `:505`, `:581`, `:618`, `:976`); side-quest assertions added (3 posted visible+hidden; existing-target bound onto quest 1's file; inline dungeons carved+bound+indexed; world echoes); `AssertBoundPlacements` REWORKED to group by dungeon file — it now takes `IReadOnlyList<Quest> quests` and concatenates their declared flags (`:900–934`; the grouping model the `AcceptanceTests` fix must copy, call sites `:185`, `:472`, `:631`).

## Gate status — LAST REPORTED (do NOT re-run before reading this)

- Build `dotnet build llm-rpg.slnx -c Release`: green — **0 Warning / 0 Error**, exit 0.
- In-scope suites green: `CampaignFactoryTests` + `SideQuestCatalogTests` (the T2.2 card's own gates).
- CLI smoke green: `poc2 walk --create --seed 4242` exit 0 on an ISOLATED `/tmp/opencode` root — travelable `dg_crypt_01` found; the real XDG dir untouched.
- **FULL runner RED: `[runner] 44 suite(s), 97 failure(s)`** — **96 failures in `AcceptanceTests`**: `CheckBoundPlacements` (`:324–362`) pins PER-QUEST placement counts + set equality; the barkeep `BindExisting` adds a 5th placement onto quest 1's SHARED `dg_crypt_01` file, so quest 1's and barkeep's pins both break on every campaign read (`:121–131` loops ALL arc quests — side included). **`Poc2WalkTests` THROWS "no travelable dungeon"** at `CreateFixture(4242)` (`:1464–1467`): its local two-field mirror (`:1747–1771`, conjunct at `:1759–1760`) still checks `status=="hidden"`, and every posted side quest (visible+hidden) locks the dungeon it targets — all 3 side dungeons locked, fixture resolves nothing. **The SHIPPED consumer (`WalkCommand.SelectTravelableDungeon` → `QuestOps.IsTravelable`, `WalkCommand.cs:384–388`) is CORRECT** — the drift is in the two STALE OUT-OF-SCOPE test suites, not the product code.

## Orchestrator adjudications recorded (the boss's calls — carry forward)

1. **T2.2 SCOPE EXTENSION — fix the two stale out-of-scope test suites (`AcceptanceTests` + `Poc2WalkTests`) NOW rather than defer.** Rationale: gate discipline forbids committing red, and the T2.2 card's Do #3 sanctions pinned-shape edits with a recorded deviation — quoted VERBATIM (`m4.md:365`):

   > 3. `CampaignFactoryTests` update: story-scoped invariants (the `Arc.Quests.Count == dungeonFileCount == DungeonIds.Count` checks become Kind=="story"-filtered); add side-quest assertions (3 posted quests visible+hidden; existing-target bound onto quest 1's dungeon; inline dungeons carved+bound+indexed; world echoes). Run the FULL suite; update any other pinned-shape assertion that breaks (e.g. M2AcceptanceTests' campaign-lifecycle section) — record every edit as a deviation.

   The owner was flagged and CAN redirect to defer instead (record the redirection as a deviation if exercised). The fix edits ONLY the two test files — no product-code change.
2. **T2.1 DEFERRED FOLLOW-UPS (routed, not fixed):**
   - `src/LlmRpg.Game/Scenes/DungeonWalkScene.cs` carries a THIRD copy of the old two-field rule (`BuildTravelableList` `:762–797`, the stale conjunct at `:784` — `!quest.Visible || status=="hidden"`; header `:14`): DEFERRED — it is the `--explore` interim path (M2 D9), the old rule errs restrictive/safe, and it doesn't touch M4's gates. A later card may swap it onto `QuestOps.IsTravelable`.
   - `WalkCommand`'s no-travelable failure message left BYTE-IDENTICAL (`WalkCommand.cs:321–322` — "no travelable dungeon — every accessible dungeon index entry is referenced by a hidden or invisible quest; pass --dungeon <id> to override."; `DungeonWalkScene.cs:261–262` carries the same string): the text describes the OLD rule — a copy-fix candidate (byte-identical was deliberate: row/message stability per the T2.1 card's "rule swap only").
3. **Barkeep slug bug fix — within T2.2 scope** (the pinned id corrected to `q_the_barkeep_s_lost_locket` per `QuestOps.Slug`'s apostrophe rule — the commit body records it).

## Probe facts (carry forward — from the cancelled session's handoff; exact pinned tour totals so the next session need not re-probe)

Out-of-repo probe `/tmp/opencode/t22-probe` (greedy-walk driver replicating the suite's; `/tmp` may have been wiped — these numbers are the authority):

- **Seed 4242** (`campaign_00001092`, 4 story quests): barkeep chest at floor 1 **(11,0)** — plain-floor dead end, preferred path, no override, item **"Tomb Relic"**. Targets 14→**15**; steps 315→**357**; chests 2→**3**; FlagSet 2→**3**; fired flags **`[slain_crypt_warden, barkeeps_lost_locket, opened_crypt_vault]`**; end floor 1 **(6,17)** unchanged. Refined first pick = **`dg_crypt_01`**; travelable set = **`[dg_crypt_01, dg_ember_05, dg_frost_04]`**; **LEGACY first pick = none**.
- **Seed 5153** (`campaign_00001421`, 7 story quests): barkeep chest at floor 1 **(9,0)**, item **"Crypt Coin Pouch"**. Targets 10→**11**; chests 1→**2**; FlagSet 1→**2**; flags **`[recovered_chalice, barkeeps_lost_locket]`**; end floor 1 **(23,16)** unchanged. Legacy first pick = none.
- **Neither barkeep cell touches a pinned coordinate** (teleport pad, `(13,9)`/`(22,6)` chests intact).

## Test-drift fix plan (the cancelled session's — the next session COMPLETES or REDOES it)

Scope: edit ONLY `tests/LlmRpg.Core.Tests/AcceptanceTests.cs` + `tests/LlmRpg.Core.Tests/Poc2WalkTests.cs`. Do NOT delete/stub tests into trivial passes — PRESERVE every check's intent. Target: `[runner] 44 suite(s), 0 failure(s). OK`.

1. **`AcceptanceTests.CheckBoundPlacements` body rework** (the ONLY landed edit so far is the header doc comment — the body is still OLD): GROUP placements by dungeon file, mirroring T2.2's reworked `CampaignFactoryTests.AssertBoundPlacements` (`:900–934` — expected declarations = the quests' flags concatenated in quest order; count, set equality, purpose echo, floor range, tile match). Preserve intent: every flag has a walkable placement; chest→'C', door→'D' (`LockedDoor`), teleport→'T', monster→'Q' purpose rules; flag-name set equality; byte-identical dungeon round-trip (`CheckDungeonRoundTrip` `:369–378` — unaffected). The call site (`:121–131`) reads per quest — restructure so each dungeon FILE is checked once with the quests pointing at it (quest 1 + barkeep share `dg_crypt_01`).
2. **`Poc2WalkTests`: replace the local two-field mirror + `CreateFixture` resolution with the shipped `QuestOps.IsTravelable`** so the fixture resolves `dg_crypt_01` again: the mirror `SelectTravelableDungeon` (`:1747–1771`) becomes a first-index-order walk over `QuestOps.IsTravelable` (or its callers swap directly); `CreateFixture` (`:1455–1475`) then finds `dg_crypt_01` (refined first pick, probe fact).
3. **Scenario 6** (`TravelableRuleExcludesHiddenQuestDungeons`, ~`:959–1041`): update to the REFINED travelable set **`[dg_crypt_01, dg_ember_05, dg_frost_04]`** (posted side quests no longer lock their dungeons — D2).
4. **Scenario 9** (`RefinedTravelableRulePostedSideQuestStaysTravelable`, `:1309–1407`): the "refined first pick EQUALS the fixture's two-field pick" agreement (`:1361–1362`) is now FALSE — probe: **legacy first pick = none** for both seeds once side quests exist. Update to assert the REFINED rule's actual behavior (legacy = none; refined = `dg_crypt_01` first) and RECORD THE DEVIATION (Do #3 sanctions pinned-shape edits). The (a)/(b)/(c) hand-built-variant checks stay valid.
5. **Update pinned walk-scenario totals to the probe facts** (4242: targets 15, steps 357, chests 3, FlagSet 3, flags `[slain_crypt_warden, barkeeps_lost_locket, opened_crypt_vault]`; 5153: targets 11, chests 2, FlagSet 2, flags `[recovered_chalice, barkeeps_lost_locket]`) — confirm the exact constants in-file before editing.
6. Report: exact edits per file + why; gate exit codes + runner tail; `git status --porcelain` verbatim (expect 6 entries: T2.2's 4 + ` M` AcceptanceTests.cs + ` M` Poc2WalkTests.cs); list deviations. **NO commit / `git add`** — the orchestrator handles the commit delegation.

## Exact resume path for the next session

1. **Check the tree state** (`git status --porcelain` + `git log --oneline -3` — expect HEAD `3e46cbd` + the 5 entries above; UNKNOWN-WRITER caution). The fix session was CANCELLED with no report — if the fix is incomplete (it is, as of this doc), **COMPLETE OR REDO it** per the fix plan above (ONLY the 2 test files; no weakening; the landed header-comment edit may stay or be superseded).
2. **Gate green:** `dotnet build llm-rpg.slnx -c Release` → 0W/0E exit 0; `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → `[runner] 44 suite(s), 0 failure(s). OK`; CLI smoke exit 0 on an isolated temp root (`poc2 walk --create --seed 4242 --out <isolated>` — travelable `dg_crypt_01` found; NEVER the real XDG dir). `set -o pipefail` always.
3. **Delegate the T2.2 commit — 6 files** (`SideQuestCatalog.cs`, `CampaignFactory.cs`, `SideQuestCatalogTests.cs`, `CampaignFactoryTests.cs`, `AcceptanceTests.cs`, `Poc2WalkTests.cs`) **+ the §2.4 T2.2 tick in `m4.md`** (per-card tick rides the card commit — the M4 choice, phase-1 handoff decision 2). Subject: `feat(m4): phase 2 checkpoint — T2.2`. Body records: the SCOPE EXTENSION per Do #3 (the two out-of-scope test suites + the recorded deviation), the barkeep slug fix, and the gate numbers (build 0W/0E; `[runner] 44 suite(s), 0 failure(s). OK`; CLI smoke exit 0).
4. **T2.3 — quest handlers swap into M3's executor seam:** pure `QuestActionHandler` (NO file IO — D10) onto the `ActionExecutor` seam (`src/LlmRpg.Core/Actions/ActionExecutor.cs:244–255` — the `AddQuestAction`/`CreateDungeonAction`/`CompleteQuestAction` rejection branch; `DeferredType` `:378–382`). **RULE 9 — read `docs/plans/m3.md` + the M3 final handoffs FIRST** (the shipped surface is the authority). **MUST also update the pinned reject strings in `tests/LlmRpg.Core.Tests/M3AcceptanceTests.cs:248/250/252` + `tests/LlmRpg.Core.Tests/ActionExecutorTests.cs:308–310`** ("{type} arrives in M4" ×3 — the seam swap removes them; `m4.md:370`'s T2.3 file map OMITS `M3AcceptanceTests.cs` — phase-1 handoff deviation 1 — record the scope extension in the dispatch prompt + handoff). Suite 44 → **45**.
5. **Then:** phase-2 handoff (`m4-phase-2-handoff.md` after the T2.3 commit — plan rule 4), phase 3 (presentation T3.1–T3.5 — window protocol; the drink-staleness cache half rides here), phase 4 (integration/acceptance T4.1–T4.3 incl. the in-game model-ON playtest; suite → **46**), phase 5 (sign-off T5.1: README + `m4-phase-5-handoff.md` + final `feat(m4)` commit — M4 done, M5 next).

## Safety rails (carry verbatim)

- Fresh `/tmp/opencode` roots only; Xvfb `:9` harness only; resolve the game window id ONLY via `xwininfo -root -tree | grep -i llm`; NEVER touch `:1`, port 1234 (owner's llama-swap service, process name `llama-swap-*`), or the real `~/.local/share/llm-rpg` XDG dir; CLI smokes use an isolated temp `--out` root; capture real exit codes via `set -o pipefail` (never trust a piped tail's `$?`).
- Subagents never commit, never open a window; cards dispatched strictly sequentially; never pass `--noBuild`; port 8123 is the game's; server exit 137 at Dispose-kill is expected; `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone (§2.5 + phase-1 handoff environment notes).

## In-game launch (for the Phase-4 playtest)

`LLMRPG_BACKEND=sidecar LLMRPG_SERVER=$HOME/.local/share/llm-rpg/raon-native/linux-x64/llama-server LLMRPG_GPU=99 LLMRPG_VULKAN_DEVICE=Vulkan1` — the game sidecar reasoning budget is WIRED (`SidecarReasoningBudget = 64` — `src/LlmRpg.Game/RaonRuntimeConfig.cs:49`, applied at `:79`). Window protocol per §2.5: Xvfb `:9` deterministic harness (fresh run dir per launch; settle 8–12 s; `pkill -x LlmRpg.Game`, never `-f`); `DISPLAY=:1` is the owner-eyes path; `--root /tmp/opencode/m4-<card>`.

## M3 carry-ins routed to M4 (from the phase-1 handoff — still open)

- **Drink-staleness cache half (DD-T34-6):** `TavernScene`'s cached `_inventory` is the Drink op's input; after a LIVE-model dialog turn mutating inventory, a later Drink writes the stale cache back over `TownState`. The Esc/resync half is fixed; the cache half rides a phase-3 window (T3.x).
- **Quest-motif bleed (M3 phase-4 observation):** once a quest is active, every NPC repeats the quest phrasing even on Greet/Farewell — prompt-tuning candidate; T4.2's seam verification is the natural checkpoint.
- **Phase-2 carryovers (M3):** stale `RaonDialogueEngine.cs` comments (L272–274, L572–574); `AskAsync` turn-2 staleness; sidecar payload `seed` honoring.
- **`ActionValidator` private-constant reconciliation:** dedup `ReservedCastleVariantFlag` (`src/LlmRpg.Core/Actions/ActionValidator.cs:142`, used `:332`) onto `FlagRegistry.ReservedCastleVariant` (`FlagRegistry.cs:65` — `FlagRegistry` is now the authoritative rule source); keep the looser WIRE-shape regex (`:139` — it validates protocol input, not the domain rule). T2.3's seam card is the natural host.

## Next-session role-fact reminder

**The orchestrator performs NO actions — delegate everything** (owner directive 2026-12-24; codified in `agent.md` "Operating rules"). This includes every build, gate run, launch, edit, commit, and doc write; the orchestrator reviews reports, adjudicates, and composes delegations only. Carry this fact into every future phase/milestone handoff.
