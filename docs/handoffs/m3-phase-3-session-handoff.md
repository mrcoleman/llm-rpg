# M3 phase 3 — SESSION handoff (mid-phase state carryover, 2026-12-23)

> **This is NOT a phase handoff.** Phase 3 is INCOMPLETE: T3.4 is verified but uncommitted
> (blocked on the owner's visual smoke verdict) and T3.5 has not been dispatched. The real
> `m3-phase-3-handoff.md` lands after the phase completes (plan rule 4). This doc carries
> state to the next session.

## State at handoff

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK, branch `main`.
- HEAD `691fb81` — `feat(m3): phase 3 checkpoint — T3.3 (DialogScene …)`. Chain (newest
  first): `691fb81` (T3.3) → `b2af669` (T3.2) → `a1ed225` (T3.1) → `9e6e6d3` → `7772d0a` →
  `9b4d57b` (T2.10 fork a1) → `782b079` (§20 sidecar gate CLOSED) → `d34f55c` → `ad8e5ee` →
  `d17feca` → `28e6753` → … (M2-era; `df55c22` = m2-phase-6 handoff per the m4–m7 plan
  baselines). **The next session's first commit on top will be THIS handoff doc** (docs-only,
  on top of `691fb81`) — verify with `git log --oneline -3` before anything else.
- Working tree: ` M src/LlmRpg.Game/Scenes/TavernScene.cs` + ` M src/LlmRpg.Game/Scenes/CastleScene.cs`
  — the T3.4 edits (+199/−148), VERIFIED, uncommitted by design (smoke verdict pending).
  UNKNOWN-WRITER expects EXACTLY these two files (plus nothing else) until the T3.4 commit.
- Gates green at HEAD + T3.4 (re-run independently by the orchestrator): build 0 warnings /
  0 errors; `[runner] 39 suite(s), 0 failure(s). OK`; canned `[harness] OK`; `--actions`
  `7 section(s), 0 failure(s). OK` + live-model SKIPPED; 5 headless exit paths exit 1.
- Suite count stays **39** through phase 3; T4.1 adds the 40th (`M3AcceptanceTests`).
- No game processes running at handoff. Xvfb `:9` still up (1280x800x24, PID 2820044).
  The `:1` owner instance exited **0** (clean).
- `agent.md` (gitignored — deliberately NOT committed) was refreshed this session: the full
  directory map corrected + a new **"Display & control tools (window protocol)"** section —
  the operational reference for every window run (topology, harness recipe, injection,
  capture, dead ends). Read it first.

## What this session shipped

- **T3.1 committed `a1ed225`** — scaffold retirement (`--scaffold` → exit 1 + retired
  message; `Game1.cs` deleted); five headless exit paths verified.
- **T3.2 committed `b2af669`** — TownGame engine ownership + `RaonRuntimeConfig.Build(bool
  rosterLoaded)` (Temperature 0.2 one constant; `Grammar = ActionGrammar.DialogArray` when
  the roster is loaded) + npcs.json copy-to-output + castle-hint injection (D6) via one-shot
  pristine rebuild (`with { ToneHint }`). Deviation: csproj path fixed to
  `..\..\assets\npcs.json`.
- **T3.3 committed `691fb81`** — DialogScene (1392 lines): portrait placeholder + mood→color
  tints, scene-owned typewriter, topic menu (7 TopicIds + free text), Esc → `PopScene`,
  whole-turn-on-worker + `!_busy` gate, engine-not-ready toast+defer, Autosave only for
  mutating actions. Verified on every channel incl. full diff review; §2.4 ticked.
- **T3.4 VERIFIED, uncommitted** — TavernScene + CastleScene talk rows (record below).
- **Wayland tooling research** — dispatched per the owner's request; findings + the M2-era
  tooling inventory folded into `agent.md`.
- **`agent.md` refresh** — stale entries corrected (Game1.cs gone, 39 suites, m3–m7 plans,
  handoff counts, scene/Ui tree, Core `Actions/`, Inference M3 files, headless harness
  description, docs line totals).

## T3.4 — verification record (rides the next checkpoint commit)

Card: TavernScene + CastleScene talk rows (paired — M2 T5.4 precedent). Files: the two
scenes only (+199/−148). Subagent report: all seven pinned decisions DD-T34-1…7 followed;
six npcId→row mappings verified against `assets/npcs.json` (Tavern: `barkeep` /
`drunkard` / `veteran_patron`; Castle: `castle_ruler` / `castle_warden` / `castle_sage`).

Orchestrator verification (all independent):

- Diff review PASS — surgical (row sets, handler `switch`, constants, doc/copy refresh);
  no scope creep; house voice intact; no TODO/FIXME.
- Tavern order pinned: `[Drink(0), Barkeep(1), Drunkard(2), Veteran patron(3), Request
  board(4, dim)]`; flavor `"The barkeep nods."` (stale "(Conversation arrives in M3.)"
  dropped). Castle: `Dim: true` removed from all three role rows; labels "Ruler — gives the
  story quests" / "Warden — dungeon hints" / "Sage — lore" (stale "(M3)" markers dropped);
  born-gates kept and now meaningful; Esc untouched.
- Gates re-run: BUILD / TESTS (39) / CANNED / ACTIONS all exit 0.
- UNKNOWN-WRITER clean (exactly the two scene files).
- `:9` boot sanity: engine up canned, window present, zero log errors.

**PENDING: the owner's visual verdict** (the `:1` smoke). The game was launched for the
owner (root `/tmp/opencode/m3-t34`, canned, log `/tmp/opencode/t34-game1.log`) and exited
**cleanly (exit 0)** with a log showing only the two boot lines and zero errors — but the
owner ended the session before reporting pass/fail. Relaunch on `:1` if they want to re-run
(`agent.md` → Display & control tools).

Smoke checklist (for the verdict):

1. Town hub renders → Bar & Tavern.
2. Tavern menu: Drink, three ENABLED talk rows (Barkeep / Drunkard / Veteran patron), dim
   Request board (M4); flavor "The barkeep nods.".
3. Barkeep (Enter) → DialogScene pushes: portrait placeholder + topic menu (Greet / … /
   Say something…); status line `engine: canned lines`.
4. Greet → thinking beat → canned line types out (typewriter); mood-tinted portrait border;
   Enter dismisses back to the topic menu.
5. Esc chains: dialog → tavern → town, clean.
6. Castle → three enabled role rows → Warden talk row → canned turn → Esc clean.
7. No phantom activation — the Enter that entered a location must not auto-select a row
   (born-gate holds).

## Next session — ordered moves

1. **Get the T3.4 verdict.** PASS → tick §2.4 T3.4 (`docs/plans/m3.md` L124), UNKNOWN-WRITER
   re-check, commit `feat(m3): phase 3 checkpoint — T3.4 (TavernScene + CastleScene talk
   rows)` with the two scene files + m3.md. FAIL → inspect `/tmp/opencode/t34-game1.log`,
   fix-forward, re-verify, commit.
2. **Dispatch T3.5** (Inn + Guild + Cathedral talk rows — "rule-pinned in this card" per
   plan §2.1 rule 8's multi-file exception; note the rule's wording says "T3.3/T3.5" while
   the multi-file talk-row cards are T3.4/T3.5 — recorded oddity). Same preamble + pinned-DD
   pattern as T3.4. Files: `Scenes/InnScene.cs`, `GuildScene.cs`, `CathedralScene.cs`;
   roster ids `innkeeper`, `inn_patron`, `guildmaster`, `priest` (verify the exact row→id
   mapping against `assets/npcs.json` + the scenes' current rows when composing the card).
3. T3.5 verify + visual smoke (same protocol) → checkpoint commit + §2.4 tick.
4. **Phase-3 handoff** `docs/handoffs/m3-phase-3-handoff.md`, committed separately (rule 4).
   Record: the rule-8 wording oddity, the T3.2 csproj deviation, the XWayland-injection
   finding + Wayland tools outcome (now documented in agent.md), TownGame's bare-"T3.3"
   ambiguity, the resume-resync/Drink-staleness follow-up (below).
5. **Phase 4**: T4.1 (40th suite `M3AcceptanceTests` — the green run IS the headless
   sign-off evidence), T4.2 (playtest + live golden run/sign-off — the §20 number gets
   recorded at sign-off; README edit).
6. Then **M4** per `docs/plans/m4.md` (quests & flags). Note: M3's `add_quest` /
   `create_dungeon` / `complete_quest` pass validation but are REJECTED at execution with an
   M4-milestone reason (D1) — that's the seam M4 lands on.

## Follow-ups routed (not fixed here)

- **Resume-resync / Drink staleness (DD-T34-6)** — `TownGame.PopScene` has no resync hook.
  TavernScene's cached `_inventory` is ALSO the Drink op's input: after a LIVE-model dialog
  turn that mutates Inventory (give_item/take_item), a subsequent Drink would charge/restore
  from the stale cache and write it back over TownState — silently losing the turn's
  gold/item change. CastleScene's cached header is cosmetic-only (no ops there). Canned mode
  never hits it. Fix candidates: cache-refresh on resume, or read TownState live. → M4, or a
  small phase-3 addendum if the owner wants it before T3.5 ships.
- Phase-2 carryovers: stale `RaonDialogueEngine.cs` comments (L272–274, L572–574);
  `AskAsync` turn-2 staleness unconfirmed; payload `seed` server-honoring unconfirmed.
- In-process think-cap DEFERRED (owner, `9e6e6d3`): residual 30% = 14 reasoning burns
  (unclosed `</think>` → ThinkStripper emits nothing); sidecar is production-proven (0.0%
  invalid-after-repair; gate CLOSED `782b079`). Grammar-enforcement probe DEFERRED. Owner
  green-lit `ContextSize` up to 32k as a headroom/overflow lever ONLY (does not fix
  reasoning burns).
- `TownGame.cs` bare "T3.3" refs (L86/L131/L273/L294/L353/L396) mean M2's T3.3 (title
  screen) — ambiguous under M3 numbering; cosmetic handoff candidate.
- Known model quirk: `new_dungeon must be absent when dungeon is not 'new'` schema error
  (repaired; 16% sidecar repair rate at 0% invalid).

## Environment quick-reference

Operational detail lives in `agent.md` → "Display & control tools (window protocol)" —
summary here:

- Game binary: `src/LlmRpg.Game/bin/Release/net10.0/LlmRpg.Game` (npcs.json copied next to
  it by the csproj — required at runtime). Playtest roots: `/tmp/opencode/m3-<card>` —
  NEVER the real XDG dir (`~/.local/share/llm-rpg/`).
- Fresh-root title→town flow: **4 Enters** (`Down Return` — FirstSelectable skips the dim
  Continue → type name `Return` → `Return` (premise skip → Beat) → `Return` (Beat →
  WriteChronicle → town)). The Beat step is easy to miss.
- Xvfb `:9` harness: `xsend.py` via `/usr/bin/python3.12` (keysym injection; XTest WORKS
  there); `xcap.py` capture (writes PPM — miniforge PIL converts); settle ~8 s; CPU-tick
  liveness; re-resolve the window id per launch; `pkill -x LlmRpg.Game` never `-f`.
- `:1` (owner's XWayland under cosmic-comp): XTEST does NOT reach clients (SDL XI2) — the
  owner's real keyboard is the input channel; kernel-level `uinput-ctl.py` reaches it but
  lands on the focused surface (coordinate with the owner); GL windows can't be captured
  with X11 tools; cosmic-comp lacks `zwlr_screencopy_v1` (grim ecosystem dead end);
  portal capture prompts the owner; no passwordless sudo.
- Live-model runs (owner/orchestrator channel only): `dotnet run --project
  tests/LlmRpg.Inference.Headless -c Release -- --actions --mode sidecar --server
  ~/.local/share/llm-rpg/raon-native/linux-x64/llama-server --gpu --device Vulkan1
  [--npcs a,b]`. Card authors never run live turns.
- Port 8123 is the game's; the unrelated Qwen3.5-9B `llama-server` on port 1234 — never
  kill it. Server exit 137 at Dispose-kill is expected.
- Gates: never pass `--noBuild`; `$?` after a pipe captures `tail`'s code; subagents never
  commit, never open a window; strictly sequential card dispatch.