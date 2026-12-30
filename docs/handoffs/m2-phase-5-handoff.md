# M2 handoff — Phase 5 complete (location screens — the town hub is fully navigable)

**Date:** 2026-12-22 · **Handed off after:** Phase 5 (T5.1–T5.4) · **Commit:** `0de00bc`
**Plan:** `docs/plans/m2.md` (§2 delegation rules, §4 decisions D1–D13, §5 API sketch, §6 task cards, §7 deferred scope, Appendix A). **Decisions D1–D13 owner-confirmed 2026-12-21** before phase 1 dispatch.

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **35 suites, 0 failures** (suite count stays 35 through phase 5 by design; the 36th suite is T6.2's `M2AcceptanceTests`).
- Commits (M2 chain so far): `11dd60e` → `5e75368` → `fd1b9d7` → `37e753a` → `5c0a3d9` (P1) → `69590b4` (P1 handoff) → `ce43349` (P2) → `9d2033b` (P2 handoff) → `36276f5` (P3) → `dee6ecb` (P3 handoff) → `8b3b47d` (P3 addendum — see phase-4 handoff Deviations #5) → `c2092b4` (P4) → `0baedbb` (P4 handoff) → `0de00bc` (phase 5). Working tree clean on `main` (this handoff doc committed on its own right after — rule 4).
- §2.4 tracking checklist: T5.1–T5.4 ticked `[x]` (rode in the phase commit).
- **ALL EIGHT town locations now push a real scene** — the routing seam's last arrival-milestone toasts are gone; the town toast band stays but town never adds a message. The town loop is fully navigable end-to-end: title → create/load → town hub (header/party/8 entries) → any location screen (services or placeholder rows) → Esc → town → status / labyrinth / Esc-autosave-exit. Phase 6 wires the autosave trigger audit + acceptance suite + playtest + sign-off.

## What phase 5 shipped

- **T5.1 `Scenes/GuildScene.cs`** (1149 lines) — roster management over two side-by-side `MenuList`s (reserves LEFT, active RIGHT) + an actions panel + a rename text mode + a class-change panel; ops: recruit-to-active / swap / dismiss-to-reserves / hire (`SeededRng.Mix` determinism, D12) / rename (`CharacterRoll.Rename`, blank rejected) / class change (`ClassChange.Change`, dim "no eligible class" fallback). Panel-mode hints (`Left/Right: panel`), per-op `Autosave()`. **TownScene intervention (sanctioned mid-card):** `RefreshTownState()` — town's header + party bar re-read `TownState` on resume so guild roster ops (and later location ops) never leave town's bars stale.
- **T5.2 `Scenes/ShopScene.cs`** (922 lines) — apothecary + blacksmith behind one `ShopScene(host, shopId)`; Left/Right tab switching; apothecary buy/sell (consumables/materials + rare stock, D4) + blacksmith sell/craft/upgrade (D5 ONE static recipe table); per-op `Autosave()`; unaffordable ops toast the domain message with state untouched.
- **T5.3 `Scenes/InnScene.cs`** (550) + **`Scenes/CathedralScene.cs`** (667) — inn: Rest (free, Day+1 morning, D8/D13) / Eat (`TownServices.Eat`, 5 gold) / Leave; cathedral: drawn active-party status band (`{name} HP x/y TP x/y`, guarded `Progression.Derive`, `" — FALLEN"` suffix) + revive row (10 shards → ceil half MaxHp, FIRST fallen member, one press per member) + the two D6 disabled rows ("Remove curses — arrives with the status-effect system" / "Blessings — arrives with the buff system"); dim "no fallen members" fallback; HeaderBar on both; per-op `Autosave()`; cathedral has NO Leave row (Esc is its exit), inn has both Leave + Esc.
- **T5.4 `Scenes/TavernScene.cs`** (534) + **`Scenes/CastleScene.cs`** (520) — tavern: Drink REUSES `TownServices.Eat` (D6 identical mechanics, flavor-differing; toast "You take a drink.") + disabled "Request board — side quests arrive in M4" + disabled "Rumors — arrive with LLM dialog (M3)"; castle: flavor screen — variant `DisplayName` + `Tone` (§7.1 "the variant drives flavor only"; GUARDED `CastleCatalog.ById` on `ArgumentException` → raw id + generic tone "plain stone and patient halls"), three ALL-disabled role rows (Ruler/Warden/Sage, each naming M3), NO services (no op, no autosave), Esc the only exit. HeaderBar on both (judgment calls).
- **`Scenes/TownScene.cs` edits** (528 lines) — cases 0/1/2/3/4/5/7 swapped from arrival-milestone toasts to real pushes (`GuildScene`, `ShopScene("blacksmith")`, `ShopScene("apothecary")`, `InnScene`, `CathedralScene`, `CastleScene`, `TavernScene`; case 6 already pushed `LabyrinthScene` in T4.3); `RefreshTownState()`; routing-seam prose made truthful in THREE passages (file header, class XML doc, `OnLocationActivated` doc — see Deviations #4). `TownGame.cs` NOT touched by any phase-5 card.

## Deviations from the plan (record)

1. **Routing-file correction (binding on all four cards):** the cards list the routing edit under `TownGame.cs`, but T4.1 moved the seam into `TownScene.OnLocationActivated`. Sanctioned edit per dispatch: `TownScene.cs` only; `TownGame.cs` untouched.
2. **Per-op `Autosave()` wired despite phase-4's "do NOT wire extra triggers early" guidance:** the phase-5 cards' Do-lists REQUIRE per-op autosave (T5.1–T5.4); the Do-lists are binding, so each op's `Commit` helper calls `host.Autosave()` and its doc names the §5.2 trigger ("guild roster op", "shop buy/sell/craft/upgrade", "inn rest/eat", "cathedral revive", "tavern drink"). The castle fires NONE (no services). T6.1 audits the full trigger set against §5.2.
3. **T5.1 `RefreshTownState()` intervention (sanctioned mid-card, re-verified):** town's header/party bar went stale after a guild roster op changed the party (town drew cached records). Fix: town re-reads `TownState` on resume (the pop frame) and refreshes header + party bar. Verified by Xvfb smoke (party bar shows post-op roster on every pop since).
4. **T5.4 comment-scope extension (judgment call #11, ACCEPTED):** the sanctioned "seam header comment" update was extended by the subagent to TWO sibling passages (the class XML doc + `OnLocationActivated`'s XML doc) because they carried the same stale "remaining locations keep T4.1's arrival-milestone toasts" statement. Edits verified minimal (sentence-level, in the diff) and accepted — a comment that contradicts the code is a hazard. All three passages now say ALL EIGHT cases push a real scene.
5. **Glyph substitution (binding, T5.2–T5.4):** the Dialogue font's CharacterRegions contain NO arrows — `"→"` renders as `?`. Scenes use ASCII `"=>"` wherever an arrow is needed (inn rest row "(Day 1 => 2)"); `"—"`, `"·"`, `"×"` are in the regions and render verbatim. Smokes confirmed no `?` anywhere, including the apostrophes in "Witch's Hut" / "Blacksmith's Forge" / "Apothecary & Shop".
6. **Cosmetic clips recorded, NOT fixed (scaffold-grade; M7 art pass):** the blacksmith hint (84 chars, over the ~70-char cap) and the Upgrade tab's long recipe rows clip/densify at the scaffold font metrics; GuildScene's two side-by-side lists each own a `SelectedIndex`, so both columns can show a selection highlight band simultaneously (input is driven per panel-mode via `Feed(list, driven, …)`) — observed in T5.1 smoke, recorded as an observation. Esc-as-universal-exit is the convention carrying these.
7. **Clock D13 + D6 disabled rows:** only `TownServices.Rest` advances the clock (Day+1 morning; `TownTime` the sole advance rule); cathedral curses/blessings + tavern request-board/rumors are DISABLED rows naming their arrival milestone (exact strings above) — no buff/quest/rumor model in M2.
8. **Castle flavor = variant DisplayName + Tone; no NPC placeholder invented (D1 no-inference):** §7.1 names no castle NPC; the Tone line IS the flavor beat. Tavern Drink reuses `TownServices.Eat` (D6: eat/drink identical mechanics, flavor-differing toasts).
9. **Campaign create is SEED-FLAKY (observation, not a change):** `Seed: null` falls back to `Environment.TickCount`; some seeds throw a QuestBinder flag error at create ("create failed: Flag 'ope…"). Smokes retry with a fresh seed. Not fixed in M2 (out of scope); owner may want deterministic create + a seeded-retry path in M3+.

## New API surface (reference for the next phase's prompts)

```csharp
// Scenes/TownScene.cs (T4.1 seam, COMPLETE as of T5.4)
public sealed class TownScene : ITownScene
{
    // OnLocationActivated(int): ALL 8 cases push a real scene —
    //   0 GuildScene · 1 ShopScene("blacksmith") · 2 ShopScene("apothecary") · 3 InnScene
    //   4 CathedralScene · 5 CastleScene · 6 LabyrinthScene · 7 TavernScene
    // ToastStack band stays but town NEVER adds a message (no toast cases remain).
    private void RefreshTownState();  // re-read TownState on resume: header + party bar
    private void PushTownScene(ITownScene scene);  // push + _resumeResync = true
}

// The six phase-5 scenes — one shared shape (ctor(host) guards the records it reads with
// named-field InvalidOperationException; Esc -> host.PopScene(); ExitRequested always false;
// born-mid-flow activation gate; ToastRows = 2; Margin = 16; 1024x600; one Begin/End per Draw;
// font-null cleared-screen early return; NO file IO in Update/Draw except host.Autosave()).
public sealed class GuildScene : ITownScene      // two lists + actions + rename + class-change modes
public sealed class ShopScene : ITownScene       // ctor(host, shopId); Left/Right tabs
public sealed class InnScene : ITownScene        // Rest / Eat / Leave
public sealed class CathedralScene : ITownScene  // status band + revive + 2 disabled rows
public sealed class TavernScene : ITownScene     // Drink (reuses TownServices.Eat) + 2 disabled rows
public sealed class CastleScene : ITownScene     // flavor screen; inert menu; NO ops/autosave
```

Op-toast strings (verb-first convention; domain throws toast their own message with state untouched): guild `"Renamed to {newName}"`, `"{name} joined the active party"`, `"{name} returned to the reserves"`, `"Hired {hiree.Name}"`, `"{member.Name} is now {targetName}"`, `"the name must not be blank"`; shop `"Bought {item.Name}"`, `"Sold {name}"`, `"Crafted {output}"`, `"Upgraded to {output}"`; inn `"You rest until morning."`, `"A warm meal."`; cathedral `"Revived {name}."`; tavern `"You take a drink."`. Hints name keys by WORD: shared `"Up/Down: select · Enter: choose · Esc: back"`; guild adds `Left/Right: panel` + rename/class-change variants; shop adds `Left/Right: switch tab`.

## Planning notes for phase 6

- **Read §6 phase-6 cards verbatim** (T6.1 autosave trigger audit → T6.2 acceptance suite = the 36th suite, `tests/LlmRpg.Core.Tests/M2AcceptanceTests.cs` → T6.3 playtest + README + `feat(m2): town hub — M2 complete` + phase-6 handoff) + §2.2 preamble + §5.2 (the trigger table T6.1 audits against).
- **T6.1 audit surface:** per-op `Autosave()` call sites already exist in all five op-carrying scenes (see Deviations #2) + town's Esc autosave (T4.1) + title create/load; the castle intentionally fires none. T6.1 verifies the set matches §5.2 with no missing/duplicate triggers — audit, not new wiring, unless the audit finds a gap.
- **T6.2 suite conventions:** console harness (no xunit) — one public static class with `Run()` in its OWN file under `tests/LlmRpg.Core.Tests`; helpers `Checks.Equal/True/Between/NotNull`; assert invariants and bounds, never magic outputs; the runner auto-discovers by reflection. Cover the M2 loop at domain level (create → town ops → services → save round-trips) per the card.
- **T6.3:** playtest under the Xvfb harness (fresh `--root`), README edit target, final milestone commit + phase-6 handoff (rule 4).
- **D-decisions still binding for phase 6:** D13 (only Rest advances time), D6 (disabled rows name milestones), D1 (placeholder flavor, no invented NPCs), D12 (hire determinism seed), D4/D5 (shop rarity + one recipe table), D7/D8 (revive cost; rest free).
- **NO equip op in M2** — town screens never touch `Character.Equipment` (gear pass M5/M7); the status screen's empty slots stay empty.
- Suite count goes **35 → 36** at T6.2; expect the runner tail `[runner] 36 suite(s), 0 failure(s). OK`.

## Fixture facts

- Starter inventory = 100 gold / 0 amber shards / no items; roster = 8 recruits `char_01`..`char_08` (4 ACTIVE + 4 reserves, all level 1). Party bar on town after a tavern/t53 drink shows the restored actives (e.g. t54 smoke: HP 23/36, 24/40, 20/28, 28/40 — drink = +10% floor of derived maxima, capped).
- Town menu rows in enum order: 0 Guild Hall, 1 Blacksmith's Forge, 2 Apothecary & Shop, 3 Sunlit Inn, 4 Holy Cathedral, 5 Castle, 6 Labyrinth Entrance, 7 Bar & Tavern; town selection PERSISTS across push/pop. Castle row label = `"Castle — {DisplayName}"` (guarded variant label).
- Castle variants observed across smokes (seed-dependent): witch → "Witch's Hut" / tone "a humble home heavy with quiet magic" (t54), obsidian → "Obsidian Tower" (t53), royal/sunken_palace/elfwood (earlier phases). Never pin a variant in a test — the seed decides.
- Title → town key sequence: focus; Down+Return (New campaign — initial selection is row 0 = New campaign when Continue is dim-skipped); type name; Return; Return (premise skip); Return (Beat → WriteChronicle). Campaign create is seed-flaky (Deviations #9) — retry on "create failed".
- Smoke roots used (all temp, never the real XDG dir): `m2-t51`, `m2-t51b`, `m2-t52`, `m2-t53`, `m2-t54`; captures in `/tmp/opencode/shots/`.
- Headless harnesses (outside the repo, Core-only, no window): `/tmp/opencode/guildsmoke` (T5.1, 55 checks), `/tmp/opencode/shopsmoke` (T5.2, 66 checks), `/tmp/opencode/t53smoke` (T5.3, 9 sections incl. revive happy path), `/tmp/opencode/m2-t54-harness` (T5.4, 24 checks) — ALL PASS.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. Build/test commands as in §State.
- **Deterministic screen harness (Xvfb `:9`, 1280x800x24):** fresh run dir per launch (`rm -rf /tmp/opencode/m2-xvfb-run && cp -r src/LlmRpg.Game/bin/Release/net10.0 /tmp/opencode/m2-xvfb-run` — NEVER rm a running game's run dir); `cd /tmp/opencode/m2-xvfb-run && DISPLAY=:9 ./LlmRpg.Game --root /tmp/opencode/m2-<fresh>` in the background; **settle ~8–12s before the first key**; gate liveness on CPU ticks (`awk '{print $14+$15}' /proc/<pid>/stat` rising over ~2–3s); re-resolve the window id per launch (`DISPLAY=:9 xwininfo -root -children | grep LlmRpg.Game`); `xcap.py` writes PPM — convert with PIL before reading.
- **Input:** `/tmp/opencode/xtest-venv/bin/python /tmp/opencode/xsend.py :9 <winid> focus keys…` — keysym map: Left 0xFF51, Up 0xFF52, Right 0xFF53, Down 0xFF54.
- **Kills:** `pkill -x LlmRpg.Game` — never `pkill -f` (kills the invoking shell too).
- **UNKNOWN-WRITER CAUTION (carried from phase 4):** an unidentified parallel agent amended `TownScene.cs` mid-phase-4 and committed `8b3b47d`. No parallel-writer activity was observed during phase 5 (git chain verified at every card + before the phase commit) — but re-check `git log --oneline -3` + `git status --porcelain` against the expected chain before EVERY future commit.
- **Playtest save roots:** every `TownGame` run uses `--root /tmp/opencode/m2-<card>` — NEVER the real XDG dir (`~/.local/share/llm-rpg`). POC-2 fixture dirs stay untouched.
- `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone.
- Working tree must stay clean between phases; all phase-5 changes are committed (`0de00bc` + this handoff).

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -14` (expect this handoff commit → `0de00bc` → `0baedbb` → `c2092b4` → `8b3b47d` → `dee6ecb` → …), `git status --porcelain` (clean), build green, **35 suites green**.
2. Read this doc + `docs/plans/m2.md` §6 phase-6 cards (T6.1–T6.3) + §2.2 preamble + §5.2 trigger table + D1/D4/D5/D6/D7/D8/D12/D13. READ `TownGame.cs` (`Autosave` + the trigger sites) + the five op-carrying scenes' `Commit` helpers (the trigger call sites T6.1 audits) before dispatching T6.1.
3. Dispatch phase 6: T6.1 (trigger audit) → T6.2 (acceptance suite = 36th suite) → T6.3 (playtest + README + `feat(m2): town hub — M2 complete`). Each card verified by build + FULL suite + Xvfb smoke per Environment notes; phase commit + `docs/handoffs/m2-phase-6-handoff.md` as its own commit (rule 4).
4. After T6.3: M2 is complete — hand the milestone back to the owner for review/sign-off; M3 scope (LLM dialog, story quests, status effects, buffs) starts from a fresh plan.