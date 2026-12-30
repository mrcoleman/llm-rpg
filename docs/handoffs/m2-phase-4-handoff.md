# M2 handoff — Phase 4 complete (town hub + status screen + labyrinth entrance)

**Date:** 2026-12-22 · **Handed off after:** Phase 4 (T4.1–T4.3) · **Commit:** `c2092b4`
**Plan:** `docs/plans/m2.md` (§2 delegation rules, §4 decisions D1–D13, §5 API sketch, §6 task cards, §7 deferred scope, Appendix A). **Decisions D1–D13 owner-confirmed 2026-12-21** before phase 1 dispatch.

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **35 suites, 0 failures** (suite count stays 35 through phase 5 by design; the 36th suite is T6.2).
- Commits (M2 chain so far): `11dd60e` → `5e75368` → `fd1b9d7` → `37e753a` → `5c0a3d9` (P1) → `69590b4` (P1 handoff) → `ce43349` (P2) → `9d2033b` (P2 handoff) → `36276f5` (P3) → `dee6ecb` (P3 handoff) → `8b3b47d` (P3 addendum — see Deviations #5) → `c2092b4` (phase 4). Working tree clean on `main` (this handoff doc committed on its own right after — rule 4).
- §2.4 tracking checklist: T4.1–T4.3 ticked `[x]` (rode in the phase commit).
- **The town loop is now navigable end-to-end**: title → create/load → town hub (header/party/8 entries) → status screen (tabs + 5 panels) → labyrinth entrance (travelable list + D9 placeholder) → Esc autosaves + exits. Phases 5–6 fill the location screens + wire the autosave trigger set + acceptance suite.

## What phase 4 shipped

- **T4.1 `Scenes/TownScene.cs`** — the town hub: `HeaderBar` (Day/time from `TownState.Meta`, gold/shards from the inventory) + `PartyBar` (active members' HP/TP) + the 8-entry §7-order menu (castle label = `CastleCatalog.ById(meta.CastleVariant).DisplayName`, GUARDED against a corrupt variant → raw-id fallback) + `HintStrip` + `ToastStack` band. THE ROUTING SEAM: `TownLocation` enum (order mirrors the rows 1:1) + `OnLocationActivated` switch — T4.1 ships arrival-milestone toasts (guild → T5.1, forge/apothecary → T5.2, inn/cathedral → T5.3, tavern/castle → T5.4, labyrinth → T4.3), T4.3 swapped case 6 for the real push, T5.x swap the rest. `PushTownScene(ITownScene)` helper pushes AND raises `_resumeResync`. Esc → `Autosave()` + exit (the T6.1 trigger call site lands here). Born-mid-flow activation gate (the title's push Enter may still be held). Replaces T3.1's `TownPlaceholderScene` (deleted from `TownGame.cs`; `TitleScene`'s push site now pushes `TownScene` — method renamed `PushTown`).
- **T4.2 `Scenes/StatusScene.cs`** — per-member tabs (ACTIVE party only — reserves are the guild roster, not party members; Left/Right wrap) + header (`{Name} — Lv {Level} {ClassName}`) + folded identity+XP row (`{RACE} · {DUTY} / {FAITH}` uppercased left; `XP {exp} / {next}` + 240×12 bar right — `XP MAX` + full bar at the level-100 cap, `Progression.ExpToNext(100) == 0`) + the five §8.3 panels with `Panel` boxes/titles: attributes (STR/VIT/INT/WIS/AGI/LUC final via `Progression.Attributes`, 3 cells × 2 rows), derived (ATK/DEF/M.DEF/HIT/EVA/CRT via `Progression.Derive`), equipment (5 slots, 1/line — ALL empty at campaign start, M2 has no equip op; name + non-zero bonus summary from `ItemCatalog` when filled), resistances (8 axes, 2/line), skills (`ClassTree.ById(classId).Skills` — name + Lv gate + TP cost, data-only D5/M1). Column split: stats LEFT (attributes/derived/resistances), gear/abilities RIGHT (equipment/skills). Guards: unknown class id → raw id + "—" stat cells + dim "(no skills — unknown class)"; unknown equipment id → raw id; level < 1 → XP MAX; empty Active list → member rendering skipped. Esc → `PopScene` (town); `ExitRequested` always false.
- **T4.3 `Scenes/LabyrinthScene.cs`** — the travelable list per the D8 rule mirrored character-exact from `DungeonWalkScene.BuildTravelableList` (status "accessible" AND no quest entry referencing the id with `!Visible` or "hidden"; FULL list in index order — vs `WalkCommand.SelectTravelableDungeon`'s first-only). Rows "{name or id} — {theme} · {floors} floors · Lv {level}" — the display name from the map file (`Repository.ReadDungeon` in the ctor, the card's scene-entry sanction; ANY per-file failure degrades to the raw id, ctor never throws). Enter → the D9 toast `Exploration arrives in M5 — meanwhile: --explore {Repository.Root}` (no navigation); empty list → the drawn line "No travelable dungeons yet". Born gate + Esc → `PopScene`.
- **`TownGame.cs` / `TitleScene.cs` edits** — placeholder class deleted; push site swapped; stale placeholder/status-toast prose corrected (orchestrator doc-fix pass).

## Deviations from the plan (record)

1. **T4.1 layout smoke fix (orchestrator):** the first TownScene render showed only 5 of 8 menu rows (the centered dressing lines ate the vertical budget) — orchestrator fix inside the phase commit: dressing lines CUT (M7's art pass brings the town identity back), menu band = 8 rows when the window allows (a large roster's taller party band shrinks the viewport; MenuList's selection-follow scroll carries the rest), toast band capped at 2 rows (`ToastRows`) so a full stack (M2 toasts never expire) cannot reach the menu or the hint.
2. **T4.2 fix round (subagent, after a FAILED first smoke):** defect 1 — `DrawPanels` never called `Panel.Draw` (boxes/titles absent); defect 2 — left column content (456px + gaps) exceeded the 376px available band (equipment rows clipped past y=600, HEAD over the hint). Fix: Panel.Draw calls before content; identity+XP fold (one band saved); attributes/derived repacked to 3 cells × 2 rows (the 41-char six-cell row measures 594.5px at the conservative 14.5px/char budget > the 544px left column); column split rebalanced to stats-left/gear-right (7|7 content rows); every column's slack verified positive (left 384/412, right 328/412).
3. **TownScene `_resumeResync` (orchestrator fix, T4.2 smoke evidence):** a scene pushed from town RESUMES town on the pop frame with the pop key (Esc) STILL HELD against town's stale `_previousKeyboard` → a phantom town Esc edge (autosave + exit instead of "Esc → town") — the T3.3 placeholder bug's shape on the town side. Fix: `_resumeResync` flag raised by every push (`PushTownScene`), resume frame resyncs the bookkeeping with the live state before edge detection. Same shape verified fixed for both the status pop and the labyrinth pop (smoke captures).
4. **Harness fix (not a game change):** `/tmp/opencode/xsend.py`'s keysym map had Left/Right wrong (0xFF53/0xFF55 instead of 0xFF51/0xFF53 — 0xFF55 is Page_Up) — a "tab switching bug" in the T4.2 smoke was the harness, not the game; map corrected, tab switching re-verified.
5. **UNKNOWN PARALLEL WRITER (flag for the owner):** during the T4.2 window, `TownScene.cs` received an unsolicited amendment — the `TownLocation` enum routing + explicit `InvalidOperationException` null guards + comment rewrites citing a "design note" ("a small per-entry enum + switch", "still guard nulls defensively") that exists in NO project document. Forensics from both the T4.1 and T4.2 sessions rule out the orchestrator and T4.2's own writes; the amendment entered mid-T4.2 from an unidentified actor (an external `find` over OpenCode session storage was observed in the environment). Additionally, commit `8b3b47d docs(handoff): phase-3 addendum — smoke harness findings` (author identity = the repo's git config) amended the phase-3 handoff with harness rules from the same unknown session. BOTH were reviewed and accepted (the enum/guards are coherent with the shipped layout; the addendum's rules are correct and are carried into Environment notes below) — but the writer is unidentified: re-check `git log` before EVERY phase commit, and investigate before M3 if the source matters.
6. **T4.3 judgment calls:** the card's `` `--explore {root}` `` backticks are markdown dressing — the toast carries the plain command (documented in the method doc); ctor guards `CampaignId`/`World` with loud named-field `InvalidOperationException` (TownScene's convention) instead of `!`-assumptions; empty-list line = `UiKit.DetailTextColor`; dressing title centered over the centered column. Toast width at the font's REAL metrics (≈10.8px/char) fits the 992px band even with an XDG-default root (≈889px) — the conservative 14.5px/char budget would overflow; the card-pinned string is kept verbatim and the smoke confirms it fits with a temp root.

## New API surface (reference for the next phase's prompts)

```csharp
// Scenes/TownScene.cs (T4.1 + T4.2/T4.3 seam edits)
public sealed class TownScene : ITownScene   // ctor(host): guards Meta/Party/Inventory loudly
{
    public bool ExitRequested { get; }       // true only after Esc → Autosave() (the exit)
    // THE ROUTING SEAM — OnLocationActivated(int) switch over TownLocation:
    //   0 GuildHall (T5.1) · 1 BlacksmithsForge (T5.2) · 2 ApothecaryShop (T5.2)
    //   3 SunlitInn (T5.3) · 4 HolyCathedral (T5.3) · 5 Castle (T5.4)
    //   6 LabyrinthEntrance (PUSHES LabyrinthScene — done) · 7 BarTavern (T5.4)
    // T5.x: swap a case's toast for PushTownScene(new XScene(_host)) — nothing else moves.
    private void PushTownScene(ITownScene scene);  // push + _resumeResync = true
}
// Strings: hint "Up/Down: select · Enter: enter · Y: status · Esc: quit";
// toasts "this location's services arrive in T5.x" (until swapped).

// Scenes/StatusScene.cs (T4.2)
public sealed class StatusScene : ITownScene  // ctor(host): Party.Active tabs; guards per file header
// Esc → host.PopScene(); ExitRequested => false always.

// Scenes/LabyrinthScene.cs (T4.3)
public sealed class LabyrinthScene : ITownScene // ctor(host): D8 list + map-file names (ctor IO sanctioned)
// Esc → host.PopScene(); ExitRequested => false always.
// Toast: "Exploration arrives in M5 — meanwhile: --explore {host.Repository.Root}"
// Empty list line: "No travelable dungeons yet" (DetailTextColor).
```

Scene conventions every phase-4 scene shares (the pattern phase 5 must follow): ONE `Begin/End` per frame; font-null early return; 1×1 white texture in `LoadContent`; `UiKit.JustPressed` edge bookkeeping (`_previousKeyboard`); born-mid-flow activation gate when the push key is a key the scene owns (Enter); `PushTownScene` for EVERY push from town (resume-resync); toast band budgeted (`ToastRows = 2`) so a full stack clears menu + hint; hint strip names keys by WORD.

## Planning notes for phase 5

- **Read §6 phase-5 cards verbatim** (T5.1 Guild → T5.2 Shop → T5.3 Inn+Cathedral → T5.4 Tavern+Castle; strictly sequential — host routing edits) + §2.2 preamble + Appendix A.5 (§10 economy) / A.7 (§8.1 roster, §8.2 thresholds) + D4/D5/D6/D7/D8/D12.
- **The seam is ready:** `OnLocationActivated` cases 0/1/2/3/4/5/7 currently add arrival-milestone toasts; each becomes `PushTownScene(new XScene(_host))`. The castle row's label already shows the variant display name (T5.4's flavor uses `CastleVariant.Tone` + the three role slots per §7).
- **Domain ops available (all verified):** `TownServices.Rest·Eat·Revive` (T5.3: rest = free full heal + Day+1 morning — D8; eat = 5 gold + 10% floor restore capped — D6; revive = 10 shards → ceil half MaxHp, ACTIVE+fallen only — D7); `ShopCatalog`/`ShopOps` (T5.2 apothecary: consumables/materials + rare stock Value ≥ 40 shard-priced — D4); `BlacksmithOps` (T5.2 forge: buy/sell/craft/upgrade — D5 ONE static recipe table); `PartyOps` (T5.1: recruit/swap/dismiss/hire ≤ 6 active); `ClassChange.Change` (T5.1: branch @10 / elite @20 via `ClassTree.CanChangeTo`); `CharacterRoll.Rename` (T5.1: every character renamable); hire determinism seed (D12): `SeededRng.Mix(campaignSeed, activeCount + reservesCount)`.
- **Guild screen note:** `ClassChange` targets = `ClassTree.BranchesOf`/`EliteOf` filtered by `CanChangeTo` at the character's level; empty → a dim "no eligible class" row.
- **D6 deferral:** eat/drink = small instant restore (capped); cathedral "remove curses"/"blessings" = DISABLED rows naming their arrival milestone (no buff model in M2).
- **NO equip op in M2** — town screens never touch `Character.Equipment` (the gear pass is M5/M7); the status screen's empty slots stay empty.
- **Clock (D13):** only rest advances the clock (Day+1 morning); `TownTime` is the sole advance rule — no other service touches time.
- **Save writes:** location ops mutate `TownState` (pure domain ops return new records — assign back); the autosave TRIGGER set is T6.1's card — phase 5 screens mutate state and let town's Esc autosave persist it (do NOT wire extra triggers early).
- Suite count stays **35** through phase 5.

## Fixture facts

- Starter inventory = 100 gold / 0 amber shards / no items; roster = 8 recruits `char_01`..`char_08` (4 ACTIVE, all level 1, Exp 0, equipment null, resistances all zero); `CampaignFactory` + `StubArcGenerator` per seed.
- Stub arc: 5 dungeon index entries ALL "accessible", but quests 2–5 are hidden/invisible and reference `dg_crypt_02`/`dg_frost_03`/`dg_crypt_04`/`dg_frost_05` → the D8 list is EXACTLY ONE row (quest 1's dungeon). Row examples from smoke: "the Under-Reliquary — crypt · 3 floors · Lv 3", "The Forgotten Crypts — crypt · 1 floors · Lv 3" (seed-dependent — never pin the name/floors).
- Castle variants observed across phase-4 smokes (seed-dependent): royal → "Royal Castle", sunken_palace → "Sunken Palace", elfwood → "Elfwood Court", witch → "Witch's Hut".
- Class/skill spot-checks: Mage → "Arcane Bolt — Lv 1 · TP 4"; Acolyte → "Mend — Lv 1 · TP 3"; Rogue → "Cheap Shot — Lv 1 · TP 2" (ClassTree's base-class skills).
- Smoke roots used (all temp, never the real XDG dir): `m2-t41`, `m2-t41b`, `m2-t42b`, `m2-t42c`, `m2-t43`.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. Build/test commands as in §State.
- **Deterministic screen harness (Xvfb `:9`, 1280x800x24):** fresh run dir per launch (`rm -rf /tmp/opencode/m2-xvfb-run && cp -r src/LlmRpg.Game/bin/Release/net10.0 /tmp/opencode/m2-xvfb-run` — NEVER rm a running game's run dir); `cd /tmp/opencode/m2-xvfb-run && DISPLAY=:9 ./LlmRpg.Game --root /tmp/opencode/m2-<fresh>` in the background; **settle ~8s before the first key** (keys sent before the window is ready are dropped — a dropped Esc lands on TopMenu = clean exit 0, which reads as "the game died mysteriously"); gate liveness on CPU ticks (`awk '{print $14+$15}' /proc/<pid>/stat` rising over ~3s = rendering); re-resolve the window id per launch (`DISPLAY=:9 xwininfo -root -children | grep LlmRpg.Game`; a stale id yields BadDrawable); `xcap.py` writes PPM — convert with the miniforge PIL before reading.
- **Input:** `/tmp/opencode/xtest-venv/bin/python /tmp/opencode/xsend.py :9 <winid> focus keys…` — keysym map CORRECTED this phase (Left 0xFF51, Up 0xFF52, Right 0xFF53, Down 0xFF54). Title's initial selection SKIPS the dim "Continue — no campaign" row (starts on row 1 when dimmed) — plan key sequences accordingly ("Down Down Enter" from the dimmed state lands on Quit).
- **Kills:** `pkill -x LlmRpg.Game` — `pkill -f "<cmdline>"` kills the invoking shell too (its own command line contains the pattern).
- The `8b3b47d` addendum's other findings stand: `:1` (owner's session) goes DORMANT while the owner is away and SDL ignores XTEST there — Xvfb `:9` is the only deterministic display.
- **UNKNOWN-WRITER CAUTION:** an unidentified parallel agent amended `TownScene.cs` mid-phase and committed `8b3b47d` (see Deviations #5). Before EVERY phase commit: `git log --oneline -3` + `git status --porcelain` against the expected chain; investigate any unexpected commit/amendment immediately.
- **Playtest save roots:** every `TownGame` run uses `--root /tmp/opencode/m2-<card>` — NEVER the real XDG dir. POC-2 fixture dirs stay untouched.
- `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone.
- Working tree must stay clean between phases; all phase-4 changes are committed (`c2092b4` + this handoff).

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -12` (expect this handoff commit → `c2092b4` → `8b3b47d` → `dee6ecb` → `36276f5` → `9d2033b` → …), `git status --porcelain` (clean), build green, **35 suites green**.
2. Read this doc + `docs/plans/m2.md` §6 phase-5 cards (T5.1–T5.4) + §2.2 preamble + Appendix A.5/A.7 + D4/D5/D6/D7/D8/D12. READ `Scenes/TownScene.cs` (the seam) + `Ui/Widgets.cs` + the phase-4 scenes (the conventions) + `Town/ShopCatalog.cs`/`Town/ShopOps.cs`/`Town/BlacksmithOps.cs`/`Town/TownServices.cs`/`Models/PartyOps.cs`/`Classes/ClassChange.cs` before dispatching T5.1.
3. Dispatch phase 5: T5.1 → T5.2 → T5.3 → T5.4 (strictly sequential — host routing edits). Each card verified by build + FULL suite + Xvfb smoke per Environment notes (`--root /tmp/opencode/m2-<card>`, fresh run dir, capture-and-look evidence; 8s settle; CPU-tick liveness). Then the phase commit `feat(m2): phase 5 — location screens` + `docs/handoffs/m2-phase-5-handoff.md` as its own commit (rule 4).
4. Then phase 6: T6.1 (autosave trigger wiring) → T6.2 (acceptance suite = 36th suite) → T6.3 (playtest + README + `feat(m2): town hub — M2 complete`).