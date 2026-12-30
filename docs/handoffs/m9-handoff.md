# M9 handoff — Dungeon unlock progression (done 2026-12-25)

**Date:** 2026-12-25 · **Handed off after:** M9 (R9.1–R9.4 / T9.1–T9.3) · **Feat commit:** `b913428` (`feat(m9): dungeon unlock progression — posted side dungeons lock until accepted (Rule-A escape), story gate unchanged`; parent `cd10032` — the M8 story/dialogue depth handoff) · **Plan:** `docs/plans/playtest-fixes.md` §4 (checklist ticked in the feat commit). This doc commits on its own right (plan rule 4).

## Roles & delegation

> M9 ran inline under the owner take-over directive (`docs/plans/playtest-fixes.md` §2: "Inline under the owner's take-over directive — no subagents"): all research, source edits, tests, POC 2 / Xvfb smoke drivers, analysis, docs and commits were performed inline in this session.

## State at handoff

- **Date:** 2026-12-25. **HEAD:** `b913428` (feat); chain `b913428` → `cd10032` (m8 story/dialogue depth handoff) → `4eff632` (m8 story/dialogue depth) → `f036b31` (m8 handoff) → `ecd6d8d` (M8 feat) → `3bb3813` (M13 handoff) → … .
- **Working tree:** only the pre-existing untracked painted `assets/` dirs (`bosses/`, `castles/`, `monsters/`, `portraits/`, `themes/`, `town/`). No modified tracked sources/tests/docs outside the M9 commit.
- **Kickoff note:** the uncommitted M8 story/dialogue depth stream (campaign book, state-colored dialogue, 32k context — owner-directed follow-up outside the M8 plan card) was committed first as `4eff632` + `cd10032` because its `Poc2WalkTests.cs` diff touched the same travelable-pin lines M9 was about to edit. M8 proper had already finished at `f036b31`.
- **Build:** `dotnet build llm-rpg.slnx -c Release` → `0 Warning(s) 0 Error(s)`.
- **Suites:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → `[runner] 63 suite(s), 0 failure(s). OK` (62 → 63: new `DungeonUnlockTests` suite).
- **Harness:** `--mode canned` → `[harness] OK`; `--actions` → `[action-goldens] 8 section(s), 0 failure(s). OK`.

## Research findings (R9.1–R9.4)

- **R9.1 (probe:** `/tmp/opencode/m9-probe/M9Probe.csproj` + `Program.cs`, output `/tmp/opencode/m9-probe/probe-full.txt`; 5 dispatch seeds incl. 4242 / 2633 / 0**)** — baseline pre-fix shape:
  - Fresh campaign: story quest 1 `visible + active` (`dg_crypt_01`); story quests 2..N `visible=false + "hidden"` (one dungeon each, index `accessible`); 3 posted side quests `visible=true + "hidden"` — the barkeep def binds onto quest 1's shared `dg_crypt_01`, the veteran/inn defs inline-create ember/frost dungeons at level 1.
  - Every dungeon index entry is `accessible`; baseline `IsTravelable` (index accessible + no `!Visible` reference) admitted **3 travelable rows** at start (quest 1's + the 2 inline side dungeons) — the owner's observation confirmed. Dungeon ids shift with the D6 index growth per seed (chronicler/stub arc lengths).
- **R9.2 (D-M9-1, owner-confirmed = Rule A; no hint row):**
  - `QuestOps.IsTravelable(world, dungeonId)` = index entry `Status == "accessible"` **AND** no quest entry referencing the dungeon is `!Visible` (the story gate — unchanged, §12.5) **AND** no POSTED (`visible + "hidden"`) quest references it **UNLESS** some other quest referencing it is already unlocked (`visible + status != "hidden"` — per the D1 invariant a story quest or an accepted side quest). The escape keeps quest 1's shared barkeep-bound dungeon travelable.
  - Locked dungeons are simply **omitted** from the Labyrinth list (no `???` rows, no count hint row). The owner declined the optional hint row.
- **R9.3 (dependency audit):** 3 consumers share `QuestOps.IsTravelable`: `LabyrinthScene.BuildTravelableList` (full list), `DungeonWalkScene` (`BuildTravelableList`-equivalent, optional scene), `WalkCommand.SelectTravelableDungeon` (POC 2 first pick; unchanged first pick = `dg_crypt_01` on fresh roots). Pins that flipped and were updated as recorded owner-approved deviations: `QuestOpsTests` (`IsTravelableAppliesTheM9UnlockRule` + Frost = posted-target fixture docs), `CampaignFactoryTests` (T2.2 seeding docs + fresh-campaign travelable pin), `ArcLifecycleTests` (`M9TravelableConsistency`), `M6AcceptanceTests` (chronicler fixture travelable set = quest 1's dungeon only), `Poc2WalkTests` (scenario 6 travelable pins `[dg_crypt_01]` on both seeds; scenario 9(a) escape re-framed, 9(d) side lock + accept-unlock beat; legacy two-field rule still picks NONE — recorded divergence kept), `M4AcceptanceTests` (accept beat now also asserts locked-while-posted → unlocked-on-accept). Survivors unchanged: M4/M5 story-gating pins, 9(a)/(b)/(c), fixture first picks. `QuestJournalScene` / tavern request board remain quest-level (posted quests stay listed — that is the accept path); `DialogScene` bind-read is visibility-agnostic.
- **R9.4 (chronicler parity):** `ChroniclerArcGenerator` emits the identical initial shape (quest 1 `active`, later story quests `hidden` + `!Visible`; `StoryQuestKind` = `story` only); side-quest seeding is generator-agnostic, so the same Rule A applies unchanged.

## The fix (T9.1 / T9.2)

- **`src/LlmRpg.Core/Story/QuestOps.cs`** — `IsTravelable` re-implemented to the Rule A scan (index accessible; any `!Visible` reference locks; posted references lock only when no unlocked reference exists). File header, class doc and method doc rewritten from the refined D8/D2 wording to the M9 rule (D-M9-1). No public API signature change; no new record types.
- **New suite `tests/LlmRpg.Core.Tests/DungeonUnlockTests.cs`** (suite 63; auto-registered by reflection): sections — fresh campaign shows exactly 1 travelable over two seeds; posted side quest locks inline dungeon until accepted + barkeep escape; story turn-in unlocks next story dungeon (quest 1 completed stays re-enterable, quest 3 stays locked); side progression keeps its dungeon re-enterable (active → ready_to_turn_in → completed); hand-built edge cases (standalone dungeon, posted + accepted same dungeon escape, accepted side on hidden story dungeon stays locked, `!Visible` + non-hidden anomaly locked, non-accessible / unknown false); determinism + purity/idempotence.
- **Consumer comments (T9.2, comment-only behavior):** `LabyrinthScene.cs`, `DungeonWalkScene.cs`, `WalkCommand.cs` headers/docs now state the M9 rule (stale D8/D2 descriptions removed). No UI functional change needed: `LabyrinthScene` already filters by `QuestOps.IsTravelable`, and the owner declined the hint row. Empty-list line and placeholder/with-binaries rendering path untouched (rule is data-only — text list on the cleared background).

## Verification (T9.3)

- **Offline gates (post-commit):** build 0W/0E; `[runner] 63 suite(s), 0 failure(s). OK`; `[harness] OK`; `[action-goldens] 8 section(s), 0 failure(s). OK`.
- **POC 2 walk regression** (fresh root `/tmp/opencode/m9-poc2`): `campaign_00001092`, picks `dg_crypt_01` (the only fresh travelable), completes the tour (`cleared: 3`, flags `slain_crypt_warden, barkeeps_lost_locket, opened_crypt_vault`, `skips: 0`, `dungeons/dg_crypt_01.state.json` written). The `barkeeps_lost_locket` flag on quest 1's shared file exercises the Rule-A escape live.
- **In-game canned smoke** (`/tmp/opencode/m9-smoke.py`; Xvfb `:9` 1280×800×24, 1024×600 window, `LLMRPG_BACKEND=canned`, `LLMRPG_ARC=stub`; fresh root `/tmp/opencode/m9-smoke/root`, campaign `campaign_089ba3f5`; captures `/tmp/opencode/m9-smoke/caps/`; logs `/tmp/opencode/m9-smoke/p1.log` / `p2.log`):
  - **Phase 1 (fresh):** town → Labyrinth Entrance = **1 row** — `Hollow Bones — crypt · 2 floors · Lv 3` (quest 1's dungeon; pixel probe: one menu band `58–87`). Back → Bar & Tavern → Request board = **3 posted** rows (`The Barkeep's Lost Locket` / `The Ember Road Courier` / `Whispers at the Sunlit Inn`); accepted row 1 (`The Ember Road Courier`, `veteran_patron`): toast `Quest accepted — check your journal`, world entry `q_the_ember_road_courier` `hidden → active` (dungeon `dg_ember_03`), board drops to **2** rows; back → Labyrinth Entrance = **2 rows** — `Hollow Bones — crypt · 2 floors · Lv 3`, `the Molten Vaults — ember · 2 floors · Lv 1` (pixel probe: `58–87`, `93–110`). The 2 remaining posted/locked dungeons and all hidden story dungeons stay omitted. (`dg_ember_02` is still hidden — story quest 2 not yet unlocked.)
  - **Phase 2 (same root, accelerated):** story quest 1's world entry set to `ready_to_turn_in` (no dive replay — accepted house acceleration); title `Continue` → town → Castle → Ruler → StoryQuests (`q_the_ashen_sigil_1` row shows `Turn in quest`) → Enter: quest 1 `completed` (stays visible), successor `q_vault_of_the_ember_depths_2` flips `visible + active` (dungeon `dg_ember_02`), toasts render; back → Labyrinth Entrance = **3 rows** — `Hollow Bones — crypt · 2 floors · Lv 3`, `the Ashen Maw — ember · 4 floors · Lv 9`, `the Molten Vaults — ember · 2 floors · Lv 1` (pixel probe: `58–87`, `93–110`, `123–140`). The 6 still-locked entries (`dg_frost_03`, `dg_crypt_04`, `dg_frost_05`, `dg_crypt_06`, `dg_crypt_07`, `dg_frost_06`) do not appear in any Labyrinth capture or log; the completed quest 1 dungeon and the accepted side dungeon remain re-enterable per §12.5. Town-Esc exited cleanly (code 0).
- **Visual tier:** placeholder tier (canned backend, text-only Labyrinth list on the scene's dark clear — no tileset/art dependency; data-only rule, so with-binaries renders the same rows). The painted `assets/` PNGs stayed untracked throughout; no new art touched.

## Deviations recorded

- **D2 superseded (owner-approved, D-M9-1 = Rule A):** "a posted side quest never locks its dungeon" no longer holds for inline side dungeons — a posted side quest locks its dungeon until accepted, with the story-gate escape when another referencing quest is already unlocked (barkeep def on quest 1's shared dungeon stays travelable). Plan rule 4 / m7 rule 10 applied: the affected test pins were updated and recorded above.
- **No hint row / no `???` rows** — owner directive: locked dungeons are omitted; `T9.2` therefore comment-only.
- **POC 2 first pick unchanged** — `SelectTravelableDungeon` still takes the first index-order travelable entry; on fresh roots it is already `dg_crypt_01`, and `--dungeon <id>` override semantics are unchanged.
- **Story gate unchanged** — a `!Visible` quest still locks its dungeon; story 2..N unlock via the predecessor's `TurnIn` (M4 D1 auto-offer), so no new Core state was needed.

## New API surface / fixture facts

- No new public types or method signatures; `QuestOps.IsTravelable(WorldState, string)` keeps its signature with the M9 semantics (Rule A). Existing calls in `LabyrinthScene`, `DungeonWalkScene` and `WalkCommand` resolve to the new behavior with no call-site edits beyond docs.
- Fixture facts: fresh stub/chronicler campaign exposes exactly one travelable dungeon (quest 1's); posted side quests are ordered barkeep → veteran/ember → inn/frost (board order = world order; row 1 accepts the ember inline dungeon); accepting a posted side quest moves it off the board and unlocks its dungeon; story turn-in flips the next story quest `visible + active` and unlocks its dungeon; completed/ready/accepted quests keep their dungeons travelable.
- Test suites: 63 (`DungeonUnlockTests` new; all other pins updated in place).

## Next steps

- **M10 — Combat item use** is next in the plan order (M13 → M8 → M9 → **M10** → M12 → M11); `docs/plans/playtest-fixes.md` §5 holds its R10/T10 cards (pin D-M10-1 at research).
- After M8–M13: owner re-playtest + launch pre-check (including a real dialog turn) → owner sign-off → milestone asset commit (painted `assets/` tree + keyfail/WAV call).
