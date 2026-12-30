# M1 handoff — M1 complete (next: M2 town hub)

**Date:** 2026-12-21 · **Handed off after:** Phase 4 (T4.1–T4.2, acceptance + sign-off) · **Commit:** `af3f751`
**Plan:** `docs/plans/m1.md` (M1 — now COMPLETE; §2 delegation rules, §4 decisions D1–D10, §5 API sketch, §6 task cards T1.1–T4.2, §7 deferred scope, Appendix A). **M2 has no plan yet** — the next session writes `docs/plans/m2.md` (see "Next steps").

## State at handoff — M1 COMPLETE

- **M1 is complete and signed off.** Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **30 suites, 0 failures**.
- **Sign-off evidence (§20 gate):** the full-suite green run IS the M1 headless sign-off — `[runner] 30 suite(s), 0 failure(s). OK` — recorded in the phase-4 commit body (`af3f751`). `M1AcceptanceTests` (the 30th suite) encodes the gate: map regression, character determinism, class-tree + progression invariants, combat determinism + N=20 sims, save round-trip, party ≤6 active.
- Commits (M1 chain): `177ed2d` (plan) → `f3c5615` (P1) → `2abb8e5` (P1 handoff) → `da0c831` (P2) → `7a08551` (P2 handoff) → `ee709e1` (P3) → `1ba3876` (P3 handoff) → `af3f751` (P4 / M1 complete: 3 files, +857/−5). Working tree clean on `main` (this handoff doc committed on its own right after — rule 4).
- Suite progression: 21 → 24 (P1) → 26 (P2) → 29 (P3) → **30 (P4)** — exactly as planned (§2.3).
- §2.4 tracking checklist: all 13 cards (T1.1–T4.2) ticked `[x]`.
- **CLI regression (T4.2):** `poc1 create` + `poc1 show` (seed 777) + `poc2 walk --create --seed 4242` all exit 0 (validation=pass, state written); `poc1 batch --count 50` exits 0 (BATCH PASS). `poc1 batch --count 10` exits 1 — **pre-existing, not an M1 regression** (see Deviations #1).

## Deviations from the plan (record)

1. **T4.2 — `poc1 batch --count 10` exits 1 (pre-existing §12.2 sampling noise; NOT an M1 regression).** The card's Verify said "all exit 0", but `batch --count 10` fails the §12.2 feature-monster-density gate (52.2% vs target 40%, delta +12.2pp > ±8pp). Independently verified as pre-existing and unrelated to M1:
   - The batch is **fully deterministic** — fixed seed base `BatchSeedBase = 0xB16C0DE`, `seed_i = Mix(base, i)` (`BatchCommand.cs`); `--count 10` produces identical stats every run (only the wall-clock timing line varies).
   - **M1 touched no generator/batch code:** `git diff 0ed0de3..HEAD -- src/` shows M1 changed `Dungeons/ItemCatalog.cs` (T1.1's §15.2 catalog) and `Poc1/Commands/ShowCommand.cs` (T2.1) — but NOT `DungeonGenerator.cs`, `BatchCommand.cs`, `LevelScaling.cs`, or `ThemeCatalog.cs`. `BatchCommand` references **zero** M1-touched domain deps (no `ItemCatalog`/`StartingRoster`/`PartyOps`/`InventoryOps`/`Progression`/`ClassTree`).
   - **The generator is healthy:** `batch --count 50` PASSES at HEAD (monster 42.5%, delta +2.5pp, BATCH PASS, exit 0). The ±8pp gate is simply exceeded by sampling noise at n=10 with this deterministic seed base. The card's "all exit 0" expectation does not hold at count=10.
   - **Disposition:** recorded, not papered over (no code changes were in scope). The regression's intent ("nothing in Core broke") is satisfied — create/show/walk exit 0 and the generator passes at n=50. A future session may bump the regression count to 50 (or pick a count where the deterministic seed base clears the gate); the M1 plan text was left unchanged.
2. **Phases 1–3 judgment calls** are recorded in their own handoffs and are unchanged here: phase 1 (item-catalog reshapes, `StartingRoster.BaseStats` internal), phase 2 (the `:02`→`:00` id-format bug fix, `CharacterRecord` removal, `create --name`, `/tmp/opencode` temp roots, the InventoryOps throw convention), phase 3 (T3.1's 27-party scan, T3.2's `DamageModel`+`Probe`, T3.3's literal gold formula + `dungeonLevel≥1` guard, T3.4's reward-rng/xp-remainder/Hp-clamp/mapping). See `docs/handoffs/m1-phase-1-handoff.md`, `m1-phase-2-handoff.md`, `m1-phase-3-handoff.md`.

## What M1 shipped (the foundation M2 builds on)

**Phase 1 — character foundations (T1.1–T1.5):** item catalog reshaped to §15.2 (`ItemDef(Id, Name, Tier T1–T5, Type, ItemBonus?, Value)` + starter gear) · 20-class tree (4 base → 8 branches at Lv 10 → 8 elites at Lv 20; data-only skills; class-change rules) · `Character` record (raw state only, D6) · progression (race modifiers, attributes, derived combat stats, XP curve `round(40·level^2.2)`, cap 100, multi-level `GrantExp`) · seeded `CharacterRoll.Roll` + `Rename`.

**Phase 2 — party & save (T2.1–T2.3):** `party.json` upgraded to full characters (`CharacterRecord` retired) · `PartyOps` (recruit/swap/dismiss/hire; ≤6 active) · `InventoryOps` (gold/shards/items; `ApplyRewards`).

**Phase 3 — combat engine skeleton (T3.1–T3.4):** `Combatant` + `MonsterStats` (archetype derivation) · deterministic `CombatEngine` (initiative, attack/guard/flee, log, FinalState) · `CombatRewards` (victory xp/gold/loot + TPK penalty) · `CombatFlow` (headless campaign-integrated battle: load → engine → §9 resolution → atomic write). Detailed combat mechanics are DEFERRED to a dedicated design pass before M5 (§9's own note; plan §7).

**Phase 4 — acceptance + sign-off (T4.1–T4.2):** `M1AcceptanceTests` (the §20 gate — the 30th suite) · README + CLI regression.

**Full API surface per phase:** `docs/handoffs/m1-phase-1-handoff.md`, `m1-phase-2-handoff.md`, `m1-phase-3-handoff.md` (each records its phase's shipped types/ops + throw conventions + deviations). Source lives in `src/LlmRpg.Core/` (`Classes/`, `Models/`, `Combat/`, `Story/`, `Save/`, `Dungeons/`).

**What M2 (town hub) will reuse:** `Character`/`ClassTree`/`Progression` (status screen), `PartyOps` + `PartyFile` (guild recruit/party), `InventoryOps` + `InventoryFile` (shops), `CampaignFactory` + `SaveRepository` + `CampaignMeta`/`WorldState` (campaign lifecycle), `ItemCatalog` (deterministic shops). Character **rename/hire already exist as domain ops** (T1.5/T2.2) — M2 supplies the UI (§7).

## M2 scope preview (plan §7 / spec §20 — M2 has NO plan yet)

**§20 M2 row (spec):** "Town hub: 8 locations, deterministic shops, guild recruit/party, status screen, title + campaign lifecycle (placeholder arc), saves — **Playable town loop with no LLM**."

**§7 deferrals landing in M2:** town hub (8 locations, shops, guild UI, Cathedral, inn). Character rename/hire EXIST as domain ops — the UI is M2.

**Still deferred beyond M2 (do not build):** combat detail → dedicated design pass before M5 (status effects, skill/spell/item effects, TP economy, enemy AI, per-species stats, boss minions, affixes, difficulty tuning, participation-based XP); LLM dialog + action protocol (M3); quest loop / journal / FlagRegistry (M4); dungeon-crawl integration (tile-triggered battles, random encounters, battle screen UI — M5); real Chronicler arc quality + epilogue (M6); content/art packs (M7); save-version migrations (the `Version` field exists, no logic).

**M2 planning note for the next session:** M2 is a NEW milestone — write `docs/plans/m2.md` first (mirroring `m1.md`'s structure: §2 delegation rules, §4 design decisions, §5 API sketch, §6 task cards, Appendix A spec excerpts). The town hub is UI-heavy (8 locations, status screen, guild) but the §20 gate is "playable town loop with NO LLM" — so M2 is deterministic domain + presentation, no inference. Reuse the M1 domain ops above; the save layout (§5.2) already supports campaign lifecycle.

## Orchestration conventions (carry forward)

1. One task card = one fresh subagent (`general`). Prompt = plan §2.2 common preamble + the card verbatim + referenced Appendix A excerpts + relevant D# decisions + the verified API notes from the latest handoff.
2. Dispatch strictly sequentially (`∥` means disjoint files, NOT auto-parallel). Subagents never commit; the orchestrator verifies each card (build + FULL suite + card commands), commits per phase: `feat(m1): phase N — <theme>` (M2: `feat(m2): phase N — <theme>`).
3. After each phase commit: write `docs/handoffs/<milestone>-phase-N-handoff.md` and commit it immediately as its own `docs(handoff): …` commit (rule 4).
4. Tick the plan's §2.4 tracking checklist in the phase commit.
5. Session pickup: read the latest handoff + the plan; re-verify the baseline (`git log --oneline -5`, `git status --porcelain`, build, suite count).

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. M1 is fully headless — no DISPLAY/X11, no model/GPU. (M2's town hub may add a display-dependent scene — POC 2's window protocol applies then: Xwayland `:1`, `DISPLAY=:1` for every window run.)
- CLI-regression temp roots under `/tmp/opencode` (never the real XDG save dir `~/.local/share/llm-rpg`).
- POC 2's exploration fixture (`/tmp/opencode/poc2-explore/campaigns/campaign_00001092`) still exists but is NOT an M1/M2 dependency; POC-2 map files must never be mutated.
- Working tree must stay clean between phases; all M1 changes are committed (`af3f751` + this handoff).

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -5` (expect this handoff commit → `af3f751` → `1ba3876` → `ee709e1` → `7a08551`), `git status --porcelain` (clean), build green, **30 suites green**.
2. Read this doc + `docs/plans/m1.md` (§7 deferred scope, §20 M2 row) — M1 is complete; there is no M2 plan yet.
3. **Plan M2:** write `docs/plans/m2.md` (town hub — 8 locations, deterministic shops, guild recruit/party, status screen, title + campaign lifecycle, saves; "playable town loop with no LLM"). Mirror `m1.md`'s structure; gather spec excerpts (§20 M2 row + the town/hub sections) into an Appendix A; get owner confirmation of the design decisions before delegating.
4. Then dispatch M2 phase by phase per the established conventions (one card = one fresh subagent; orchestrator verifies + commits per phase; handoff after each phase commit).