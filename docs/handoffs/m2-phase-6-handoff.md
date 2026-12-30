# M2 handoff — Phase 6 complete (M2 DONE — town hub shipped; M3 next)

**Date:** 2026-12-22 · **Handed off after:** Phase 6 (T6.1–T6.3) · **Commit:** `4e4919b`
**Plan:** `docs/plans/m2.md` (§2 delegation rules, §4 decisions D1–D13, §5 API sketch, §6 task cards, §7 deferred scope, Appendix A). **Decisions D1–D13 owner-confirmed 2026-12-21** before phase 1 dispatch.

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **36 suites, 0 failures** (suite progression 30 → 36 across M2; `M2AcceptanceTests` is the 36th and the §20 headless sign-off evidence).
- Commits (M2 chain, complete): `11dd60e` → `5e75368` → `fd1b9d7` → `37e753a` → `5c0a3d9` (P1) → `69590b4` (P1 handoff) → `ce43349` (P2) → `9d2033b` (P2 handoff) → `36276f5` (P3) → `dee6ecb` (P3 handoff) → `8b3b47d` (P3 addendum — see phase-4 handoff Deviations #5) → `c2092b4` (P4) → `0baedbb` (P4 handoff) → `0de00bc` (P5) → `f2ca867` (P5 handoff) → `4e4919b` (phase 6 — `feat(m2): town hub — M2 complete`; the T6.2 suite tail is recorded in that commit message body per the T6.2 verify clause). Working tree clean on `main` (this handoff doc committed on its own right after — rule 4).
- §2.4 tracking checklist: **ALL rows ticked `[x]`** (T1.1–T6.3 rode in the phase commits).
- **M2 IS COMPLETE — the §20 gate is met on both halves:** the headless half by `M2AcceptanceTests` (36-suite green run) and the playable half by the manual town-loop playtest (checklist below). The town loop is fully navigable with no LLM anywhere (D1).

## What phase 6 shipped

- **T6.1 autosave trigger audit (`TownGame.cs` + four scene comment fixes):**
  - NEW campaign-exit guard: BOTH `TownGame.Update` exit paths (`ExitRequested` branch + the defensive empty-stack branch) call `Autosave()` BEFORE `Exit()` (§5.2's "campaign-exit" trigger; a host-level safety net for ANY scene signaling exit).
  - `TownGame.Autosave` doc now carries the FULL wired-trigger-set audit: §5.2-LISTED = shop transaction (`ShopScene.Commit`), inn rest (`InnScene.Commit`), campaign-exit (town Esc call site + the two host guards); ADDITIVE beyond §5.2's literal list = inn eat, tavern drink, cathedral revive, guild ops (party.json); DEFERRED to M4/M5 = §5.2's "dungeon exit/defeat" + "quest state change" (unwired — M2 has neither dungeons nor quests); pure navigation (title ↔ town, location push/pop, castle/status/labyrinth read-only screens) fires NO autosave.
  - Comment-accuracy fixes: `InnScene` (rest listed / eat additive) and `CathedralScene` (revive additive) stopped claiming §5.2-listed status for additive triggers; `TavernScene` drink classified additive explicitly; `TownScene` Esc call site documented as STAYING (idempotent double-save with the host guard); `GuildScene`/`ShopScene`/`TitleScene` verified already accurate and untouched.
  - Atomicity verdict: all four repository writers are tmp+rename atomic (`WriteJson` → `WriteAtomically`; a successful write leaves no `.tmp`; failure deletes the tmp best-effort) — spec "Atomic write (tmp + rename)" confirmed, no Core fix needed.
  - Judgment calls: KEEP-BOTH on town Esc (T4.1-sanctioned call site stays; the host guard is the safety net — the double save is idempotent); the empty-stack branch GETS the guard defensively (no M2 path pops town to empty; `Autosave` no-ops without a loaded campaign, so a title-only exit writes nothing).
- **T6.2 M2 acceptance suite (`tests/LlmRpg.Core.Tests/M2AcceptanceTests.cs`, new, 1200 lines, 134 checks, 8 sections):** campaign lifecycle (create → pointer → `ListCampaigns` → `SetCurrentCampaign` switch → re-read); shop loop (both shops, cross-shop sell, D4 bounds, rare shard pricing, six guard throws); blacksmith loop (craft → upgrade chain DERIVED from the one recipe table); inn/cathedral loop (rest Day+1+morning+full heal; revive at the exactly-enough shard boundary); guild loop (recruit/dismiss/hire/rename + `ClassChange` after `GrantExp(Σ ExpToNext(1..9))`; the ≤6-active cap enforced end-to-end — the 7th recruit throws); clock (round-trips + `AfterRest` + factory `time: "morning"` + meta edit round-trip); save round-trip (the FULL town-loop sequence → every file re-reads equal; no `.tmp`); determinism (same seed → byte-identical campaign files; all 13 town ops pure — inputs survive). Temp roots Guid-named under `GetTempPath()/opencode`, cleaned per section.
- **T6.3 README + regressions + playtest:** README Layout rows updated (Game row: TownGame host + scene family; Core row: M2 town domain; tests row: 36 suites + `M2AcceptanceTests`), both "(30 suites…)" mentions → 36, new "### M2 — town hub (done 2026-12-22)" subsection under Build & run (run commands incl. `--root` warning + `--scaffold` retired-at-M3 note; M2 status line). Regressions all green: `poc1 create` / `poc1 show` / `poc2 walk --create --seed 4242` exit 0; `--grid` / `--explore` / `--scaffold` open windows under the Xvfb protocol; the three headless exit-1 paths (`--grid` no value, `--root` no value, `--root --scaffold`) exit 1.

## Manual town-loop playtest results (the §20 gate's other half — recorded checklist)

Root `/tmp/opencode/m2-playtest`, Xvfb `:9` harness, captures in `/tmp/opencode/shots/t63-*`:

1. Title → new campaign (name "Playtest" + premise "amber rubies plague") — **OK** (space keys type cleanly; seed-flaky create not hit).
2. Town hub — header Day 1 morning / Gold 100, party bar (4 actives), 8 entries, castle label variant — **OK**.
3. Guild — recruit (Enter on a reserve row recruits directly: "…joined the active party", active 4→5); hire ("Hired …", reserves grow); rename (actions panel → Rename: **works**, but the field PRE-FILLS the current name — edit-in-place UX; a harness that types without clearing concatenates — observed "Renamed to Pip EmberlynPip the Bright"; a stray Enter confirms the pre-filled name → an identity rename "Renamed to Tamsin Thistlewood", no corruption; blank is rejected); class change (actions panel → "Class change…" → at Lv 1 the dim **"no eligible class"** fallback — correct per §8.2's Lv-10 branch gate) — **OK, with the pre-fill observation**.
4. Apothecary buy — Iron Ingot ×2 (gold 100→76, `inventory.json` on disk) — **OK**.
5. Blacksmith craft — Craft tab row 0 "Forge a Steel Sword — Iron Ingot ×2 => Steel Sword (60 gold)" (materials bought at the apothecary first): gold 76→16, ingots consumed, `steel_sword ×1` on disk — **OK** (`=>` glyph clean; the long recipe rows CLIP at the right edge — recorded cosmetic observation, M7).
6. Inn rest — Day 1→2, morning, full heal (cathedral status band proves it) — **OK**.
7. Cathedral fallen state — no fallen members (M2 has no combat): dim "no fallen members" + the two disabled milestone rows — **OK**.
8. Tavern drink (gold 16→11, "You take a drink.") + castle flavor ("Castle — Sky Citadel" + the variant's Tone line, inert all-dim menu) — **OK**.
9. Labyrinth — travelable list = exactly ONE row (D8), Enter → the D9 placeholder toast — **OK**; **observation:** with a long `--root` path the toast string clips at the window's right edge (cosmetic; toast-wrap/polish candidate for M7 — the full command lives in the string).
10. Status screen — per-member tabs (wrap across 5 actives), identity + XP bar, all five §8.3 panels, equipment slots empty (no equip op in M2), Rogue base skill row — **OK**.
11. Esc autosave → quit — exit 0; four files canonical (Day 2 morning, name+premise, gold 11, steel_sword, 5 active / 4 reserves); ZERO `.tmp` under the root — **OK**.
12. Restart → Continue resumes — town at Day 2 morning, Gold 11, the 5-member party intact — **OK**.

Guild Esc-chain note (navigation observation, not a defect): the guild's Esc hierarchy is panel/mode → actions → list → town (up to four Escs from the class-change panel); the playtest's early mis-counts landed harmless stray ops (verified party.json untouched each time) before the chain was mapped.

## Deviations / observations from the plan (record)

1. **Phase 6 is ONE phase** per the §2 table (T6.1 → T6.2 → T6.3, one commit `4e4919b` + one handoff) — T6.1's audit changes rode the phase-end commit rather than a per-card commit (the phase-5 precedent).
2. **T6.1 keep-both + empty-stack guard** (judgment calls, documented in `TownGame`/`TownScene` comments): town's Esc autosave STAYS (T4.1-sanctioned call site) beside the new host guard (idempotent double-save); the empty-stack exit branch gets the guard defensively.
3. **Comment-classification fixes are in-scope edits** the card implied ("scene edits where a call site is missing" + "document the addition"): no op trigger was added or removed — every site existed from phase 5; T6.1 corrected the §5.2-listed vs additive claims (inn eat, cathedral revive) and documented the guild additive clause (already present).
4. **T6.2 fixture grant:** the M2 starter economy (100 gold / 0 shards) cannot self-fund the section-7 sequence under any retune, so the suite tops up with a documented grant (`Section7GoldGrant = 300` + exactly `ReviveShardCost` shards — the BlacksmithTests precedent); the sequence proves the FILE round-trip, not economy solvency. Recipe/item ids are DERIVED from the live tables (never pinned); the craft→upgrade chain dependency is table-shape (an M7 retune that breaks it fails the suite with a named check — legitimate).
5. **T6.3 README suite-mention placement:** the card's Core-row parenthetical mentioned "the M2 acceptance suite", but the suite lives in `tests/LlmRpg.Core.Tests/` — the mention landed on the tests row (accuracy over literalism); the Core row lists domain types only.
6. **Handoff authorship:** card item 5 names the phase-6 handoff in T6.3's Do list, but the milestone convention (rule 4 + phases 1–5) is orchestrator-written after the phase commit — kept the convention.
7. **Cosmetic observations recorded, NOT fixed (scaffold-grade; M7 art/polish pass):** both-lists-highlight in the guild (two `MenuList`s each own a `SelectedIndex`, so both columns can show a selection band — re-confirmed in this playtest); long blacksmith recipe rows + the 84-char blacksmith hint clip; the D9 toast clips with a long `--root`; the rename field pre-fills (edit-in-place) without a clear-all gesture beyond Backspace.

## New API surface (reference for M3's prompts)

```csharp
// TownGame.cs (T6.1) — the campaign-exit guard
protected override void Update(GameTime gameTime)
{
    if (_scenes.Count == 0) { Autosave(); Exit(); return; }          // defensive
    …
    if (scene.ExitRequested) { Autosave(); Exit(); return; }          // §5.2 campaign-exit
}
// Autosave(): four files via the repo's atomic writers; no-op without a loaded campaign;
// its doc carries the wired-trigger-set audit (listed / additive / deferred M4-M5).
// The per-op trigger sites (unchanged from phase 5): ShopScene.Commit, InnScene.Commit,
// CathedralScene.Commit, TavernScene.Commit, GuildScene.Commit — each names its §5.2
// classification in its doc comment.
```

## Fixture facts

- Playtest campaign: seed-flaky create not hit; variant **sky** → "Castle — Sky Citadel" (town label + castle title/tone); starter roster 4 active + 4 reserves at Lv 1; playtest economy path: 100 → 76 (2 ingots) → 16 (craft) → 11 (drink).
- Smoke/regression roots (all temp, never the real XDG dir): `m2-t61a` (title-exit: no `campaigns/` tree, exit 0), `m2-t61b` (buy/rest/guild/quit/resume), `m2-t63-poc1`, `m2-t63-poc2` (regressions), `m2-playtest` (the checklist above).
- Harnesses outside the repo: `/tmp/opencode/m2-t61-harness` (18/18: no-campaign no-op, four canonical files, zero `.tmp` after double-save, exit-guard source checks); `/tmp/opencode/m2-t63-*` logs for the launch paths.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. Build/test commands as in §State; suite count now **36**.
- **Deterministic screen harness (Xvfb `:9`)** unchanged from the phase-4/5 notes: fresh run dir per launch; settle 8–12s; CPU-tick liveness; re-resolve window id per launch; `xsend.py` keysym map (Left 0xFF51, Up 0xFF52, Right 0xFF53, Down 0xFF54, `space` = 0x20); `pkill -x LlmRpg.Game` never `-f`; `:1` dormant/ignores XTEST.
- **UNKNOWN-WRITER CAUTION (carried):** the phase-4 unidentified writer (`8b3b47d`) has NOT reappeared during phases 5–6 (git chain verified at every card + every commit) — but re-check `git log --oneline -3` + `git status --porcelain` against the expected chain before EVERY future commit.
- **Playtest save roots:** every `TownGame` run uses `--root /tmp/opencode/m2-<card>` — NEVER the real XDG dir. POC-2 fixture dirs untouched.
- `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone.

## Next steps for the next session (M3 preview — §13 / §20)

1. Re-verify baseline: `git log --oneline -16` (expect this handoff → `4e4919b` → `f2ca867` → `0de00bc` → …), `git status --porcelain` (clean), build green, **36 suites green**.
2. **M3 = LLM dialog** (spec §13 / §20 row): the action engine (grammar, context builder, validator, repair loop), the dialog scene (portrait + typewriter), tavern/inn/castle NPCs with world context; gate = conversations in character, hints reference real dungeon state, <5% invalid after repair. Read `docs/plans/m2.md` §7 (deferred scope — the M3 boundary), the §13 excerpts if a plan is drafted, and `src/LlmRpg.Inference/` (the patched-LLamaSharp + sidecar + canned-lines stack already in place) before planning.
3. M2 leftovers deliberately NOT built (M7+): art/theme packs, castle variant portraits, toast wrap, the rename clear-all gesture, economy balancing, the gear-instance/enchantment model.
4. Hand M2 back to the owner for review/sign-off (this doc is the record); M3 starts from a fresh plan document.