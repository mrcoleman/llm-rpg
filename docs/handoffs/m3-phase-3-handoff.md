# M3 handoff — Phase 3 complete (presentation: scaffold retired, engine ownership, DialogScene, talk rows; phase 4 next)

**Date:** 2026-12-24 · **Handed off after:** Phase 3 (T3.1–T3.5) · **Commit:** `0e36f62`
**Plan:** `docs/plans/m3.md` (§2 delegation rules, §4 decisions D1–D17, §2.4 tracking checklist, §6 task cards). Phase 3 ran in order T3.1 → T3.2 → T3.3 → T3.4 → T3.5 per the §2 phase table; the phase-3 SESSION handoff (`m3-phase-3-session-handoff.md`, `43c20cc`) carried mid-phase state between sessions and is superseded by this doc.

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **39 suites, 0 failures** (suite progression 36 → 39 across M3 phases 1–2; phase 3 adds NO Core suite — the harness sections are not Core suites; **T4.1 adds the 40th**, `M3AcceptanceTests`).
- Headless gates green at HEAD: `tests/LlmRpg.Inference.Headless --mode canned` → `[harness] OK`; `--actions` → `[action-goldens] 7 section(s), 0 failure(s). OK` + live-model section SKIPPED (no model in the gate run — the live measurement is T4.2's owner channel).
- Commits (M3 phase-3 chain, newest first): `0e36f62` (T3.5 checkpoint) → `6201907` (T3.4 checkpoint) → `43c20cc` (phase-3 SESSION handoff doc) → `691fb81` (T3.3) → `b2af669` (T3.2) → `a1ed225` (T3.1) → `9e6e6d3` → `7772d0a` → `9b4d57b` → `782b079` → … (M2-era; `df55c22` = m2-phase-6 handoff). Working tree clean on `main` (this handoff doc committed on its own right after — plan rule 4).
- §2.4 tracking checklist: T3.1–T3.5 ticked `[x]`; T4.1 / T4.2 unticked (phase 4).
- **Phase 3 IS COMPLETE** on its own terms: the presentation half of M3 shipped (scaffold retired, engine ownership in `TownGame`, `DialogScene`, talk rows in all five location scenes). The M3 gate closes in phase 4 (T4.1 headless acceptance + T4.2 playtest / live golden run / sign-off).
- No game processes running at handoff. Xvfb `:9` still up (1280x800x24, PID 2820044). The `:1` owner instance is idle/dormant when the owner is away (KVM switch) — captures there look stale but are not.
- `agent.md` (gitignored — deliberately NOT committed) is the operational reference; its **"Display & control tools (window protocol)"** section is authoritative for every window run. Read it first.

## What phase 3 shipped

- **T3.1 `a1ed225` — scaffold retirement:** `--scaffold` removed (exit 1 + the retired message, §17), `Game1.cs` deleted; five headless exit paths re-verified (exit 1, no window).
- **T3.2 `b2af669` — TownGame engine ownership + runtime config:** `RaonRuntimeConfig.Build(bool rosterLoaded)` (Temperature 0.2 as one constant; `Grammar = ActionGrammar.DialogArray` when the roster is loaded); npcs.json copied to output by the csproj; castle-hint injection (D6) via one-shot pristine rebuild (`with { ToneHint }`). **Deviation:** the csproj content path was fixed to `..\..\assets\npcs.json` (the card's path did not resolve from the project dir) — recorded, no behavior change.
- **T3.3 `691fb81` — DialogScene (1392 lines):** portrait placeholder + mood→color tints, scene-owned typewriter, topic menu (7 TopicIds + free text), Esc → `PopScene`, whole-turn-on-worker + `!_busy` gate, engine-not-ready toast+defer, Autosave only for mutating actions. Verified on every channel incl. full diff review.
- **T3.4 `6201907` — TavernScene + CastleScene talk rows (paired):** Tavern `[Drink(0), Barkeep(1), Drunkard(2), Veteran patron(3), Request board(4, dim)]`; Castle three enabled role rows (Ruler / Warden / Sage). Flavor lines dropped the stale "(Conversation arrives in M3.)" parentheticals. The T3.4 smoke caught and fixed the **phantom double-pop** (below).
- **T3.5 `0e36f62` — InnScene + GuildScene + CathedralScene talk rows (paired trio, rule-pinned):** Inn `[Rest, Eat, Innkeeper, Inn patron, Leave-last]`; Guild Guildmaster row as the reserves column's LAST row after hire (`_talkRowIndex`, set on every `RebuildLists`); Cathedral `[revive/no-fallen, Priest, curses-dim, blessings-dim]` with the selection landing on the enabled Priest row via FirstSelectable when nobody is fallen. Roster ids verified against `assets/npcs.json`: `innkeeper` / `inn_patron` / `guildmaster` / `priest` (plus T3.4's `barkeep` / `drunkard` / `veteran_patron` / `castle_ruler` / `castle_warden` / `castle_sage`). Every talk-row push funnels through a per-scene `PushTalk(npcId)` that raises `_resumeResync` — the same fix-forward pattern as T3.4, carried into all three scenes (DD-T35-5).

## The T3.4 phantom double-pop bug + the `_resumeResync` fix-forward (shipped in T3.4/T3.5)

- **Symptom:** ONE Esc from an open `DialogScene` walked dialog → location → town in a single press, and the player's NEXT Esc hit town's autosave+exit — a phantom double-pop.
- **Root cause:** the location scene popped back to kept a frozen `_previousKeyboard` while `DialogScene` was on top, so the still-held dialog pop-Esc read as a fresh Esc edge against the frozen bookkeeping.
- **Fix (location-scene side only):** a `_resumeResync` field raised by a new `PushTalk(npcId)` funnel (the single entry point for every `DialogScene` push) and consumed at the TOP of `Update` (resync `_previousKeyboard = keyboard` before edge detection) — mirrors the existing `TownScene._resumeResync` precedent; `TownGame` pop semantics and `DialogScene` untouched (UNKNOWN-WRITER scope intact).
- **Verdict:** re-smoked on a fresh root — items 1–7 all PASS; zero log errors; game alive at the end. The pattern then shipped with T3.5 in all three scenes.

## T3.4 + T3.5 visual verdicts — orchestrator-run on Xvfb `:9`

The owner ended the prior session without reporting the `:1` verdict; the orchestrator ran the full smoke on the deterministic `:9` harness (XTest injection + `xcap.py` captures) instead of waiting — an equivalent pixel channel that produced the phantom-double-pop bug report above.

**T3.4 (`/tmp/opencode/m3-t34c`, captures `t34b-*` / `t34c-*`):** tavern rows + enabled talk rows + dim Request board; DialogScene push + canned turn + typewriter mid-reveal; Esc chains dialog→tavern→town clean; castle Warden turn; no phantom activation; game ALIVE at the end; zero log errors.

**T3.5 (`/tmp/opencode/m3-t35`, captures `t35-01`…`t35-25`, log `t35-game.log`):**

1. Inn — rows `[Rest, Eat, Innkeeper, Inn patron, Leave]` with BOTH talk rows enabled and Leave last; flavor "The innkeeper nods." (no parenthetical) — **OK**.
2. Innkeeper talk row → DialogScene (Marla) + topic menu + `engine: canned lines`; Greet turn types out — **OK**.
3. Esc chain: dialog → inn (selection preserved on the Innkeeper row) → town (selection preserved on the Sunlit Inn row); the NEXT Esc does NOT exit town — **OK, no phantom double-pop**.
4. Guild — reserves column = 4 member rows + hire row + **Guildmaster last**; talk row pushes DialogScene (Bran); hire-row regression OK ("Hired Lyra Deepvale" toast — row index 4 still the hire row); active column + Left/Right panel switch + Down-within-active regression OK; `_talkRowIndex` re-set after the post-hire rebuild (Guildmaster still last with 5 reserves; `party.json` on disk confirms 5 reserves / 4 active) — **OK**.
5. Cathedral — `[no-fallen (dim), Priest (enabled, selected via FirstSelectable), curses (dim), blessings (dim)]`; Priest row pushes DialogScene (Emory) + canned turn; Esc chain clean; revive/curses/blessings rows untouched — **OK**.
6. Zero log errors (two boot lines only); CPU-tick liveness rising; game killed cleanly (`pkill -x LlmRpg.Game`, no residue).

**Smoke observation (not a defect):** one T3.5 capture (`t35-13`) caught a MID-REBUILD frame (the hire toast drawn, the reserves list not yet repainted — a member row momentarily missing); the fresh re-capture (`t35-13b`) and `party.json` are both correct. A single `xcap.py` grab can land between the op commit and the next rendered frame — re-capture before declaring a row-count bug.

## Deviations / observations from the plan (record)

1. **Rule-8 wording oddity:** plan §2.1 rule 8's multi-file exception names "**T3.3/T3.5**", but the paired talk-row cards are **T3.4/T3.5** (T3.3 is the single-file DialogScene card). The T3.4/T3.5 pairing was applied under the rule's intent; recorded as an oddity, no plan edit.
2. **T3.2 csproj path deviation:** the npcs.json content include was fixed to `..\..\assets\npcs.json` (the card's path did not resolve from `src/LlmRpg.Game/`); the file lands at the output ROOT as `npcs.json` (the `Link` flattens it) — runtime requires it next to the binary.
3. **`TownGame.cs` bare-"T3.3" ambiguity:** L86/L131/L273/L294/L353/L396 cite "T3.3" meaning **M2's T3.3 (the title screen)** — ambiguous under M3 numbering (M3's T3.3 is DialogScene). Cosmetic; a comment pass is a handoff candidate, no behavior change.
4. **XWayland injection finding + Wayland tools outcome:** `:1` (cosmic-comp / XWayland) ignores XTEST/XSendEvent synthetic keys (SDL's XI2 path) — the owner's real keyboard is the input channel there; kernel-level `uinput-ctl.py` reaches ANY client but lands on the focused surface (coordinate with the owner); cosmic-comp lacks `zwlr_screencopy_v1` (grim/swaymsg ecosystem dead end); portal capture prompts the owner; GL windows cannot be captured with X11 tools. All folded into `agent.md` → Display & control tools. `:9` Xvfb + XTest remains the deterministic agent channel.
5. **D5/D6 citation resolution:** the shipped T3.4 code cites "D5's Id ?? Name" (registry keying) while the roster ids are D6's — resolved as **D6** (npcs.json roster) / **D7** (rumors as a dialog topic) / **D15** (portrait placeholder); the T3.5 comments cite D6/D7/D15 consistently.
6. **T3.5 Guild placement:** the Guildmaster row sits as the reserves column's LAST row AFTER hire (the hire-row precedent for a top-level row outside member rows) — a judgment call inside the card's latitude; the active column and every sub-mode (Actions / Rename / ClassChange) are untouched.
7. **MenuList wraps on Down** (last row → first) — a smoke-navigation artifact, not a game bug; navigation scripts must count from the captured frame, never assume clamping.
8. **Town selection is PRESERVED on the popped-to row** — re-navigation counts must be computed from the captured frame.

## Follow-ups routed (not fixed here)

- **Drink-staleness (DD-T34-6) — STILL OPEN (the cache half).** `TavernScene`'s cached `_inventory` is also the Drink op's input: after a LIVE-model dialog turn mutating Inventory (give_item/take_item), a later Drink writes the stale cache back over `TownState`, silently losing the turn's gold/item change. Canned mode never hits it. The Esc/resync half of the same note is FIXED (`_resumeResync`); the cache half is not. Fix candidates: cache-refresh on resume, or read `TownState` live. → M4, or a small phase-3/4 addendum if the owner wants it before T4.2 signs off.
- Phase-2 carryovers still unconfirmed: stale `RaonDialogueEngine.cs` comments (L272–274, L572–574); `AskAsync` turn-2 staleness; sidecar payload `seed` honoring.
- In-process think-cap DEFERRED (`9e6e6d3`): residual 30% = 14 reasoning burns (unclosed `</think>` → ThinkStripper emits nothing); sidecar is production-proven (0.0% invalid-after-repair; gate CLOSED `782b079`). Grammar-enforcement probe DEFERRED. Owner green-lit `ContextSize` up to 32k as a headroom/overflow lever ONLY (does not fix reasoning burns).
- Known model quirk: `new_dungeon must be absent when dungeon is not 'new'` schema error (repaired; 16% sidecar repair rate at 0% invalid).

## New API surface (reference for phase 4 / M4 prompts)

```csharp
// Location-scene talk-row pattern (T3.4/T3.5) — replicate for any new scene that pushes DialogScene:
private bool _resumeResync;                                  // raised by PushTalk; consumed at Update's TOP

private void PushTalk(string npcId)
{
    _host.PushScene(new DialogScene(_host, npcId));          // npcId = npcs.json roster id (D6)
    _resumeResync = true;                                    // the pop frame resyncs (field doc)
}

public void Update(KeyboardState keyboard)
{
    if (_resumeResync) { _resumeResync = false; _previousKeyboard = keyboard; }  // resync BEFORE edge detection
    …
}
// Guild's reserves column carries TWO top-level non-member rows: _hireRowIndex then _talkRowIndex,
// both set on every RebuildLists; check _talkRowIndex BEFORE the member-row logic in the handler.
```

## Fixture facts

- Playtest roots (all temp, never the real XDG dir): `m3-t34` / `m3-t34b` / `m3-t34c` (T3.4), `m3-t35` (T3.5). The T3.5 root ended with 4 active / 5 reserves (one hire) and Day 1 morning, Gold 100.
- Captures: `/tmp/opencode/t34b-*`, `/tmp/opencode/t34c-*`, `/tmp/opencode/t35-01`…`t35-25` (PPM + converted PNG); game logs `t34c-game*.log`, `t35-game.log` (two boot lines, zero errors).
- Window id at launch is NOT stable — re-resolve per launch (`DISPLAY=:9 xwininfo -root -tree | grep -i llm`); it was `0x200009` at 1024×600+128+100 for both T3.4 and T3.5 runs.
- Fresh-root title→town flow is **4 Enters**: `Down Return` (New campaign — FirstSelectable skips the dim rows) → type name `Return` → `Return` (premise skip → Beat) → `Return` (Beat → WriteChronicle → town). The Beat step is easy to miss.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. Suite count **39** through phase 3.
- **UNKNOWN-WRITER CAUTION (carried):** the phase-4-era unidentified writer has NOT reappeared during M3 (git chain verified at every card + every commit) — but re-check `git log --oneline -3` + `git status --porcelain` against the expected chain before EVERY future commit.
- Gates: never pass `--noBuild`; `$?` after a pipe captures `tail`'s code (use `set -o pipefail`); subagents never commit, never open a window; cards dispatched strictly sequentially (shared `TownGame.cs` / scene routing).
- Port 8123 is the game's; the unrelated Qwen3.5-9B `llama-server` on port 1234 — never kill it. Server exit 137 at Dispose-kill is expected.
- `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone.

## Next steps for the next session (phase 4 → M4)

1. Re-verify baseline: `git log --oneline -3` (expect this handoff → `0e36f62` → `6201907`), `git status --porcelain` clean, build green, **39 suites green**, `[harness] OK`, `[action-goldens] 7 section(s) OK` + live SKIPPED.
2. **T4.1** — dispatch `tests/LlmRpg.Core.Tests/M3AcceptanceTests.cs` (the 40th suite; four sections: action-protocol loop, real-state semantics, dialog-memory loop, determinism+purity; `CampaignFactory` fixture). The green run IS the M3 headless sign-off evidence — record the output tail in the phase-4 commit. Suite count 39 → 40.
3. **T4.2** — manual playtest + live golden run (OWNER channel: `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --actions --mode sidecar --server ~/.local/share/llm-rpg/raon-native/linux-x64/llama-server --gpu --device Vulkan1`; record the <5% invalid-after-repair number). Model paths resolve on this machine (`~/.local/share/llm-rpg/models/raon-1-nano-Q4_K_M.gguf` + `~/.local/share/llm-rpg/raon-native/linux-x64/`). `README.md` edits (M3 subsection under Build & run, `LLMRPG_*` env vars, golden-harness commands, Layout rows, `--scaffold` retired note, M3 status line); `docs/handoffs/m3-phase-4-handoff.md`; final commit `feat(m3): LLM dialog — M3 complete`.
4. Then **M4** per `docs/plans/m4.md` (quests & flags) — the seam is `ActionExecutor`'s `add_quest` / `create_dungeon` / `complete_quest` rejection reason ("… arrives in M4", D1).