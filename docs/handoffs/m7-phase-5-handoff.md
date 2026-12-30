# M7 handoff — Phase 5 complete (polish: guild double-highlight focus model + row/toast clipping + TextInput rename clear-all gesture; 60 suites; phase 6 next)

**Date:** 2026-12-25 · **Handed off after:** Phase 5 (T5.1–T5.3) · **Commit:** `a379b76` (full `a379b768b5048cf4a0b45d7ae3f48c6a7d0d8a02`, parent `8c9a87a`) · **Plan:** `docs/plans/m7.md` (§2.4 T5.1–T5.3 ticks rode the phase commit per rule 5 — M7 house style). This doc commits on its own right (plan rule 4).

## Roles & delegation — phase 5 ran under the takeover continuation

> **Owner directive carried (2026-12-25):** the takeover ("Take over" — the orchestrator works inline; do NOT dispatch subagents) continued into phase 5: every T5.x card was implemented, gated, and smoke-verified inline by the orchestrator session. No subagent dispatches. Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-25. **HEAD:** `a379b76` (`feat(m7): phase 5 — polish (T5.1–T5.3: guild double-highlight MenuList focus model + row/toast clipping ellipsis/wrap/truncate + TextInput rename clear-all selection; 60 suites)`); chain `a379b76` → `8c9a87a` (phase-4 addendum) → `58a9199` (phase-4 handoff) → `a7ff5ca` (phase 4) → …. Working tree at handoff: the untracked `assets/` PNG dirs (106/106 painted — still untracked, must NOT be staged until the milestone asset commit) + this handoff doc (commits separately as `docs(handoff)` per rule 4).
- **Suite progression:** 60 (unchanged — phase 5 adds NO Core suites; the polish queue is harness/visual only per the plan's progression line "P3–P5: harness/visual only"). The harness stays 8 sections. Phase 6 target stays 61 (T6.1 `M7AcceptanceTests`).
- **Phase-5 end state:** build `Build succeeded. 0 Warning(s) 0 Error(s)`; `[runner] 60 suite(s), 0 failure(s). OK`; harness `--mode canned` → `[harness] OK`; `--actions` → `8 section(s), 0 failure(s). OK` (live-model SKIPPED without explicit model args — R1 opt-in intact). Port 1234 untouched; no krea2 activity during phase 5 (no image requests).
- **Phase-5 commit numstat (verified via `git show --numstat a379b76`; 3 files, +356/−28):**
  - `docs/plans/m7.md` +3/−3 (the T5.1–T5.3 checkbox flips)
  - `src/LlmRpg.Game/Scenes/GuildScene.cs` +22/−0 (T5.1 — the per-frame focus plumbing + the header note)
  - `src/LlmRpg.Game/Ui/Widgets.cs` +331/−25 (T5.1 `MenuList.Focused` + T5.2 clipping + T5.3 selection — the shared widget file carries all three cards)

## Gate evidence

- **Build:** `dotnet build llm-rpg.slnx -c Release` → `0 Warning(s) 0 Error(s)` (run after every edit batch; final run clean — one interim `CS0121` on `Math.Ceiling(LineSpacing)` fixed same-batch; see Deviations 4).
- **Core suites:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → `[runner] 60 suite(s), 0 failure(s). OK` (run after every card batch).
- **Harness canned:** `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --mode canned` → `[harness] OK`.
- **Harness synthetic:** `... -- --actions` → `[action-goldens] 8 section(s), 0 failure(s). OK`.
- **Per-card visual smokes (Xvfb `:9`, 1280×800×24; `LLMRPG_BACKEND=canned --root <temp>`; xhold/xcap toolkit; bin assets = the STAGED COPY; no rebuild between runs):**
  - **Verification tier (all three cards): WITH-BINARIES.** Every phase-5 smoke ran the real binary with the staged art tree in `bin/Release/net10.0/assets` (the painted tier). The cards are pure UI geometry/color probes (widget bands, text extents, toast lines) — art-independent by construction, but the runs exercised the full painted-asset rendering path underneath (no placeholder-tier fallbacks engaged).
  - T5.1 (`m7-t51-smoke.py`): **18/18** — the guild double-highlight fix: the selection band moves EXCLUSIVELY between the reserves and active panels (G0–G4: band on the driven panel only, zero samples on the idle panel), the selection index is PRESERVED across the panel switch (row 2 stays selected — the recruit/dismiss targets unchanged, the band returns on refocus), + the Shop companion band probe (7070 samples — the single-list screens unaffected: `Focused` defaults true).
  - T5.2 (`m7-t52-smoke.py`): **23/23** — the m2 clipping cases: blacksmith Craft tab right-margin overflow 0 samples (x[1010,1024) — the 76/88-char recipe rows ellipsize with text ending x=989, inside the ~1000 budget; row 0's 1007 = its selection-band edge, text fits), the 84-char hint present truncated (1246 samples), recipe rows present (9869), Buy tab short rows no-regression (8356 — fitting rows render byte-identical), the guild rename toast WRAPPED to exactly 2 lines as predicted (upper line 176 / lower 818 GhostWhite samples — "Renamed to Hob" / "Mirefoldaaa…a", the 77-char trigger = pre-fill + 55 typed 'a's), status no-regression (101513 samples).
  - T5.3 (`m7-t53-smoke.py`): **36/36** — the rename clear-all gesture: the pre-fill opens SELECTED (201 gold samples + FloorBand highlight, wide gold extent ~154px = the whole 11-char "Hob Mirefold"); typing 'x' REPLACES (gold 0, band 0, "x_" caret 18 samples — no concatenation); the "Renamed to x" toast (144); **the decisive no-concatenation proof:** re-entering rename pre-fills the 1-char new name — gold extent 11px x[282,292] (the m2 bug's "Hob Mirefoldx" would measure ~168px); the identity rename (Enter without typing → "Renamed to Hob Mirefold" toast 279 — existing semantics kept); Ctrl+Backspace BLANKS the buffer (gold 0, band 0, "_" caret 7) → Enter → the guild blank guard rejects ("the name must not be blank" toast 253) AND the field stays drawn (stay in the rename sub-mode — caret persists); the TitleScene regression (empty pre-fill NEVER selects — gold 0 in the name field, "abc_" renders 35 — the M2 behavior unchanged).

## What phase 5 shipped

### T5.1 — Guild double-highlight fix (MenuList focus model)

`MenuList.Focused` (new property, default TRUE — every single-list screen is unaffected): the selection band + Gold text are a FOCUSED-list render (`selected = Focused && i == _selectedIndex` in Draw). GuildScene assigns `_reserves.Focused`/`_active.Focused` every frame after the Update mode switch (the same-frame panel switch takes effect); `SelectedIndex` is preserved across the switch (the recruit/dismiss targets unchanged — the band returns on refocus). The guild header note gains the paragraph after the "...cannot drift a list the player is not driving." note. Verified 18/18.

### T5.2 — Row/toast clipping (ellipsis + wrap + truncate)

Three widget fixes in `Widgets.cs`, all sharing one rule — content that cannot fit is reshaped to fit, never clipped at the window edge:
- **`UiKit.Ellipsize(font, text, maxWidth)`** (new): binary search over `MeasureString` for the longest prefix + "…" (U+2026 — covered by the Dialogue spritefont region 8230). MenuList rows ellipsize the label into the width the right-aligned detail leaves (`UiKit.LabelDetailGap = 12` — the label reserves the detail width + gap, the detail is guarded too); fitting rows return byte-identical (no regressions).
- **ToastStack wraps**: greedy word-wrap (`WrapText`) + `HardBreakToken` char-split for spaceless tokens wider than the band (paths etc.); the flattened lines stack UPWARD from `Bounds.Bottom` (the band's top edge stays decorative — overflow acceptable, readability priority). Short toasts render byte-identical.
- **HintStrip truncates** to `Bounds.Width` (the 84-char blacksmith hint ≈ 1176px pre-fix → clipped at the window edge; now ellipsized inside the bounds).
Verified 23/23 (see Gate evidence — the D9 toast pivot recorded in Deviations 1).

### T5.3 — Rename clear-all gesture (TextInput selection)

`TextInput` gains the `_allSelected` state: a NON-EMPTY pre-fill (the guild rename's current name) opens with ALL its text selected; an EMPTY pre-fill (the TitleScene name/premise fields) selects nothing — the M2 behavior is unchanged. Semantics: the first printable char REPLACES the selection (replace-by-default — the m2 "Renamed to Pip EmberlynPip the Bright" concatenation fix; the selection clears BEFORE the cap-checked append, so an at-cap pre-fill still replaces); Backspace on the selection deletes the whole buffer (the editor convention); **Ctrl+Backspace** (the card's first suggestion — pinned) clears all regardless of selection (the explicit blanking gesture); Enter on the selection confirms the pre-fill as-is (the identity-rename semantics — the guild blank guard still rejects an emptied buffer); Esc-cancel unchanged. Visual: while selected, the buffer renders in the MenuList selection language — a FloorBand highlight hugging the text + Gold (`SelectionTextColor`) text, no caret; the "_" caret returns once editing starts. Verified 36/36.

## Deviations from the plan (record) — all accepted

1. **T5.2 toast-verification pivot (the D9 retirement):** the card's example long toast ("Exploration arrives in M5 — meanwhile: --explore {root}") was RETIRED in M5 T3.1 — LabyrinthScene draws no toasts anymore, and DiveScene's tile-event toasts already wrap via their OWN `WrapLine` (the QuestJournal/Dialog pattern), not ToastStack — no double-wrap. The guild rename flow ("Renamed to {name}") is the ONLY reachable long ToastStack toast in the shipped game → used as the smoke trigger (pre-fill "Hob Mirefold" + 55 typed 'a's = 77 chars → the predicted 2-line wrap, verified: upper 176 / lower 818 samples).
2. **T5.3 gesture + visual pins:** Ctrl+Backspace (the card's first suggestion) = the clear-all gesture; the selection visual = the FloorBand highlight + Gold text (the MenuList selection language — one visual vocabulary for "selected" across the UI); Backspace-on-selection deletes the whole buffer (editor convention); the replace clears BEFORE the cap check (an 80-char pre-fill still replaces — the old check would drop the char and keep the pre-fill).
3. **T5.3 smoke navigation lesson (recorded for future smokes):** after a rename confirm, the Actions menu's selection is PRESERVED at row 1 (Rename — `EnterActions` Select(0) + the one Down + the confirm's `SetMode(Actions)` keep it; the toast capture proves the gold band at row 1's y[156,186)). Re-entering rename is a DIRECT Enter — a Down overshoots into Class change, whose dim "no eligible class" empty state renders NO band/gold (the first smoke run's one failure: the re-entry probe found 0 gold on the class-change screen, not on a rename field — the code was correct; the navigation was wrong).
4. **`SpriteFont.LineSpacing` is `Int32` in MonoGame.Framework.DesktopGL 3.8.6.1** (reflection-probed): `Math.Ceiling(int)` is AMBIGUOUS between `Ceiling(decimal)` and `Ceiling(double)` (CS0121 — both implicit, neither exact). The T5.3 band height uses the raw int (`ctx.Font.LineSpacing + 4`); existing `float`-typed locals (`font.LineSpacing + 2` → `float lineHeight`) resolve to `Ceiling(double)` fine. Worth remembering for any future font-metric math.
5. **The T5.1 header note placement:** the new paragraph rides after the existing "...cannot drift a list the player is not driving." paragraph (the guild file-header input contract) — the card's "document the focus model" ask, in the house comment style.

## Concurrent-writer / operational incidents

- None — phase 5 ran with no krea2/llama-swap activity (no image requests; port 1234 untouched). All smokes ran the canned backend (the GPU free). Fixture contamination guard as always: every smoke run copies the fixture root fresh (the town Esc → autosave writes into the root).

## Corrections / owner-addition items (record) — carried from phase 4, unchanged

- **10 WAV loops never queued:** the manifest's ambience/music/ambient loops (10 entries) need owner supply (or a queued generation pass) — until then every audio path is the silence tier (rule 9 green). Owner-channel item.
- **Monster/boss/frost-decor keyfail:** items 13–43 (monsters/bosses) + 9–12 (frost decor) are RGB painted (dark-mist backgrounds, no alpha cutout) — the chroma-key pipeline did not produce the owner-approved RGBA cutouts; crypt/ember decor (2–8) keyed correctly. Regenerate with working keying or accept the painted backgrounds (the renderer draws them as-is). Owner-channel item.
- **The 25-blank portrait regeneration:** DONE in phase 4 (25/25 drawn, 03:46; the full art tree 106/106 painted). No phase-5 action needed.

## New API surface / carried contracts (M7 phase 5)

- **`MenuList.Focused`** (new `bool` property, default true): the selection band + Gold text render ONLY on the focused list; the scene drives it per frame in multi-list screens (the GuildScene precedent). `SelectedIndex` survives focus changes (the restore-on-refocus contract).
- **`UiKit.Ellipsize(SpriteFont, string, float maxWidth)`** (new): the longest fitting prefix + "…" (U+2026); fitting text returns unchanged. **`UiKit.LabelDetailGap = 12`**: the label/detail minimum gap in MenuList rows.
- **ToastStack wrap contract:** greedy word-wrap + hard char-split for spaceless over-width tokens; lines stack upward from `Bounds.Bottom`. **HintStrip**: truncates to `Bounds.Width`.
- **TextInput selection contract:** `_allSelected` (private) — non-empty pre-fill opens selected; printable-replace / Backspace-delete-whole / Ctrl+Backspace-clear-all; the selection visual = FloorBand + Gold; Enter confirms the selection as-is. The 80-char cap + the born-seed + the fixed-end caret contracts unchanged.
- **Smoke toolkit addition:** `/tmp/opencode/xctrlbs.py` — the Ctrl+BackSpace gesture injector (xhold sends keys sequentially with no modifier-hold support; xctrlbs holds `Control_L` ACROSS the BackSpace tap — KeyPress(ctrl) → sleep → KeyPress(BackSpace) → release both → release ctrl).

## Fixture facts

- **The fixture root (unchanged):** `/tmp/opencode/m7-t44-fixture-root` — campaign `campaign_00007432`, first reserve **"Hob Mirefold"** (11 chars — the T5.2/T5.3 rename pre-fill + the toast-length trigger), 4 active + 4 reserves, inventory gold 100 / 0 shards / no items (the craft-error path).
- **Guild rename nav (proven, phase 5):** town row 0 → guild (reserves driven, row 0 = Hob Mirefold) → Enter → actions [Recruit(0), Rename(1), Class change(2)] → Down → Enter → field (pre-fill selected; the activating Enter swallowed by the born-seed) → type → Enter → "Renamed to {name}" toast → Actions mode (selection PRESERVED at row 1). After the toast, re-entry = direct Enter (Deviations 3).
- **Geometry (carried):** Guild listY=126, columns (16,126,490,352)/(518,126,490,352), rename field (272,126,480,36), toast band (16,486,992,60) Bottom=546 (2-line wrap: line0 y[486,514] + line1 y[516,544]; 1 line → y[516,544]); Shop listY=132, list (16,132,992,346) Right=1008, hint y=556; Title name/premise field (16,144,480,36), LabelY=112.
- **Font metrics (measured, carried):** DejaVu Sans Mono 18px, ~14px/char advance, LineSpacing 28 (Int32 — Deviations 4) → band 30; the wrap threshold ≈ 69 chars at the 976px inner width; the 84-char hint ≈ 1176px pre-fix.
- **Smoke thresholds (phase-5 records):** T5.2 — OVERFLOW_MAX=30 (x[1010,1024)), PRESENCE_MIN=50, TOAST_WRAP_MIN=30. T5.3 — GOLD_MIN_PREFILL=20, GOLD_WIDTH_MIN=100 (~154px for 11 chars), GOLD_WIDTH_MAX=60 (the 1-char re-entry ~14px vs the bug's ~168px), BAND_MIN=40/BAND_MAX=20, BRIGHT_MIN=3, TOAST_MIN=30, TYPE_BRIGHT_MIN=8. Gold probe: r>180 & 140<g<240 & b<90; FloorBand probe: r[44,60] g[34,50] b[28,44]; bright probe: r,g,b>200.

## Environment notes (carried from phase 3/4)

- **krea2 service:** llama-swap on :1234 + `sd-server` — NEVER killed/disrupted/restarted; image requests strictly SERIAL (none during phase 5). Tooling: `/tmp/opencode/m7-krea2-gen/`.
- **Xvfb:** `:9` (1280×800×24) — the smoke display; never `:1`, never env DISPLAY.
- **Model/native:** unchanged from phase 3 (the 2 GB GGUF + the linux-x64 native libs; in-process CPU startup ~7 s + warmup). Phase 5 ran `LLMRPG_BACKEND=canned` for every smoke (no model load).
- **Env vars:** unchanged (`LLMRPG_BACKEND` auto|inprocess|sidecar|canned; sidecar port 8123; port 1234 OFF-LIMITS).

## Checklist status / next step

- **§2.4 status:** T0.1–T3.3 + T4.1–T4.9 + **T5.1–T5.3** ticked (the T5.x flips rode the phase commit). Remaining: **T6.1–T6.2** (phase 6).
- **Next: phase 6 — acceptance + ship-candidate:** T6.1 — the M7 acceptance suite (`M7AcceptanceTests` → **61 suites**, the headless half of the gate); T6.2 — the ship-candidate playtest + README ship notes + sign-off. Read `docs/plans/m7.md` §2.4 for the card shapes.
- **Art follow-ups (owner channel, unchanged from phase 4):** the 10-WAV supply gap + the monster/boss/frost-decor keyfail regeneration. The painted tree (106/106) stays untracked until the milestone asset commit.
- **Pickup protocol (plan §2.2 rule 6):** read this handoff + `docs/plans/m7.md`; re-verify the baseline (`git log --oneline -5` → expect THIS handoff doc's commit at HEAD with the phase-5 feat `a379b76` directly below; `git status --porcelain` → only the untracked `assets/` dirs; build 0W/0E; `[runner] 60 suite(s)`; harness 8 sections).