# M7 handoff — Phase 4 complete (art integration: loader/theme art/audio/battle art/town/portraits/castles + the Settings picker; 60 suites; phase 5 next)

**Date:** 2026-12-25 · **Handed off after:** Phase 4 (T4.1–T4.9) · **Commit:** `a7ff5ca` (full `a7ff5cac11f4583fdec787724de529c5390a02f9`, parent `eb58f74`) · **Plan:** `docs/plans/m7.md` (§2.4 T4.1–T4.9 ticks rode the phase commit per rule 5 — M7 house style). This doc commits on its own right (plan rule 4).

## Roles & delegation — phase 4 ran under the takeover continuation

> **Owner directive carried (2026-12-25):** the phase-3 takeover ("Take over" — the orchestrator works inline; do NOT dispatch subagents) continued into phase 4: every T4.x card was implemented, gated, and smoke-verified inline by the orchestrator session. The phase-3 doctrine exception's scope note ("phases 4+ resume the delegation model unless the owner directs otherwise") is superseded by the continuation directive: phase 4 ran fully inline.

**Phase 4 split:** T4.1–T4.4 + T4.9 landed earlier in the session (verified, uncommitted at handoff); T4.5–T4.8 landed in this session's continuation (smoke-verified per card below). All work inline; no subagent dispatches. Plan rule 4: this handoff commits on its own right.

## State at handoff

- **Date:** 2026-12-25. **HEAD:** `a7ff5ca` (`feat(m7): phase 4 — art integration (T4.1–T4.9: loader/theme art/audio/battle art/town/portraits/castles + Settings picker; 60 suites)`); chain `a7ff5ca` → `eb58f74` (phase-3 handoff) → `c775bd7` (phase 3) → …. Working tree at handoff: the untracked `assets/` PNG dirs — the krea2 art run COMPLETE (106/106 painted; the 25-blank regeneration finished 03:46 and wrote painted portraits into `assets/portraits/` — all still untracked, must NOT be staged until the milestone asset commit) + this handoff doc (commits separately as `docs(handoff)` per rule 4; the regeneration + painted-tier re-verification addendum rides a follow-up `docs(handoff)` commit).
- **Suite progression:** 60 (unchanged — phase 4 adds NO Core suites, per the plan's progression line "P3–P5: harness/visual only"). The harness stays 8 sections. Phase 6 target stays 61 (T6.1 `M7AcceptanceTests`).
- **Phase-4 end state:** build `Build succeeded. 0 Warning(s) 0 Error(s)`; `[runner] 60 suite(s), 0 failure(s). OK`; harness `--mode canned` → `[harness] OK`; `--actions` → `8 section(s), 0 failure(s). OK`; port 1234 (owner's llama-swap/krea2 service) untouched — image requests stayed strictly SERIAL with the bulk run; the krea2 endpoint/service was never killed/disrupted/restarted.
- **Phase-4 commit numstat (verified via `git show --numstat a7ff5ca`; 13 files, +2520/−143):**
  - `assets/README.md` +20/−6 (the T4.3 audio verdict + the per-kind format notes)
  - `docs/plans/m7.md` +9/−9 (the T4.1–T4.9 checkbox flips)
  - `src/LlmRpg.Game/Assets/AssetLoader.cs` +221/−0 (new — the T4.1 loader)
  - `src/LlmRpg.Game/LlmRpg.Game.csproj` +13/−0 (the `GameAssets` copy — PreserveNewest)
  - `src/LlmRpg.Game/Scenes/BattleScene.cs` +343/−12 (T4.4 — the theme seam + battle art + affix presentation)
  - `src/LlmRpg.Game/Scenes/CastleScene.cs` +312/−12 (T4.8 — the pack art + ambient + the per-mode bounds)
  - `src/LlmRpg.Game/Scenes/DialogScene.cs` +246/−32 (T4.6 — the portrait panel + nameplate + the resolution chain)
  - `src/LlmRpg.Game/Scenes/DiveScene.cs` +340/−21 (T4.2 theme art + T4.3 audio lifecycle)
  - `src/LlmRpg.Game/Scenes/SettingsScene.cs` +436/−0 (new — T4.9)
  - `src/LlmRpg.Game/Scenes/StatusScene.cs` +175/−15 (T4.7 — the header portrait square)
  - `src/LlmRpg.Game/Scenes/TitleScene.cs` +53/−14 (T4.9 — the Settings entry + resume-resync)
  - `src/LlmRpg.Game/Scenes/TownScene.cs` +137/−14 (T4.5 backdrop + identity line; T4.8 the D8 swap chain)
  - `src/LlmRpg.Game/TownGame.cs` +215/−8 (the AssetLoader wiring + routing + the T4.9 `TryApplySettings` rebuild seam)

## Gate evidence

- **Build:** `dotnet build llm-rpg.slnx -c Release` → `0 Warning(s) 0 Error(s)` (run after every edit batch; final run clean).
- **Core suites:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → `[runner] 60 suite(s), 0 failure(s). OK` (run after every card batch).
- **Harness canned:** `dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --mode canned` → `[harness] OK`.
- **Harness synthetic:** `... -- --actions` → `[action-goldens] 8 section(s), 0 failure(s). OK` — live-model SKIPPED without explicit model args (R1 opt-in intact).
- **Per-card visual smokes (Xvfb `:9`, 1280×800×24; `LLMRPG_BACKEND=canned --root <temp>`; xhold/xcap toolkit; bin assets = the STAGED COPY `bin/Release/net10.0/assets`):**
  - T4.2 (`m7-t42-smoke.py`): ART tier — the 3 themes' tileset/decor wiring (first-person view textured, bands textured, per-theme walk cross-checks) + the placeholder tier.
  - T4.3 (`m7-t43-smoke.py`): placeholder silence (real bin ships NO audio → null effects + Missing records, no Play attempt, no crash) + with-files lifecycle (ffmpeg test loops staged into bin; start/stop seams).
  - T4.4 (`m7-t44-smoke.py`): monster/boss battle art + the §15.9 affix presentation (deterministic tile battle; affix on both the art and placeholder paths).
  - T4.5 (`m7-t45-smoke.py`): 7/7 — identity line 431 bright px, row-7 visible 113 px (8-row fit intact), margin strip 100% background (placeholder tier — the town art had NOT landed at verification time), Esc→exit 0. **Backdrop-tier re-verification:** the town backdrop (item 98) landed painted 1024×600 AFTER the phase-4 smoke — the fixed-backdrop tier is verified by `m7-t48b-smoke.py` (all four non-v1 town runs: 630 distinct colors, identity line + row-7 fit over the art).
  - T4.6 (`m7-t46-smoke.py`): 9/9 — painted-portrait route via the guildmaster (item 44, painted: 4090 distinct colors / dominant 3.1%), placeholder route 91.9% FloorBand-fill dominant, cross-run diff 99.88%. RE-VERIFIED post-regeneration (03:48): 9/9 — the mechanism is regen-independent (guildmaster painted then and now; the placeholder route moves the bin dir aside).
  - T4.7 (`m7-t47-smoke.py`): 12/12 — cover-fill executed (96.7% white = the BLANK tier of the character portraits), tab switch 590 px, FloorBand placeholder 86.5%, XP-bar 0 px diff across runs (untouched). RE-VERIFIED post-regeneration (03:48): 12/12 — the art run inverted to the PAINTED tier (square white share 17.9% vs 96.7% blank; `WHITE_PAINTED_MAX = 0.50`), placeholder/tab/XP assertions unchanged.
  - T4.8 (`m7-t48-smoke.py`): 40/40 — dragon (non-v1 fallback: cleared interior, generic gold-diamond sigil 78 gold px, FloorBand R/W/S placeholders 79–81%, StoryQuests bounds-swap round-trip, exit chain) + royal (WITH-ART: town backdrop swap 707 distinct colors, interior 685, painted sigil 233, painted occupants FloorBand 0.0%, identity/row-7 regression) + sky (second fallback, same signature). Companion `m7-t48b-smoke.py`: **92/92** — fairy/witch/obsidian pack tiers (town swap 1010/729/690 colors, interior 1050/457/728, sigil 229/223/313, occupants FloorBand 0.0–0.1%) + dragon/sky/sunken_palace/elfwood fixed-town-backdrop tiers (630 colors, identity line 431 bright px over art, row-7 113 px, castle placeholder kept: cleared interior + gold diamond + FloorBand squares) + the exit chains — the card's "placeholder green for all 8 variants" complete (4 art paths + 4 fallbacks).
  - T4.9 (`m7-t49-smoke.py`): 34/34 — the Settings scene (no assets; scene-level edges, title resume-resync, the TownGame rebuild seam).

## What phase 4 shipped

### T4.1 — AssetLoader + the csproj assets copy

`src/LlmRpg.Game/Assets/AssetLoader.cs` (new): the repo-relative loader over `DefaultRoot = BaseDirectory/assets` — `LoadTexture` (absent → null + a `Missing` record; NO cache — callers own caching), `LoadSfx` (the `.wav`/`.mp3` whitelist — WAV-only decoder on DesktopGL, the MP3 entry inert), `LoadMusicLoop` (OGG-only — the NVorbis `Song` pipeline; the caller owns the `Song` lifecycle). The csproj grows the `GameAssets` copy (PreserveNewest) so `bin/.../assets` stages the repo tree at build. Rule 9: every loader path degrades to null + a record — no binary is required to build or run.

### T4.2 — Theme art (tilesets + decor)

DiveScene's first-person view + bands consume `themes/<id>/{tileset,decor_01..03}.png` (the 512×512 2×2 atlas: TL wall / TR floor / BL ceiling / BR door, 256×256 cells — owner-approved); the placeholder path (absent art → the cleared/painted bands as today) stays green. Verified at BOTH tiers (ART: the 3 themes textured; placeholder: green).

### T4.3 — Theme audio (the D3 verdict)

Scene-owned loops (DiveScene): `LoadSfx` → `SoundEffect` + `SoundEffectInstance.IsLooped` (the WAV common denominator — no conversion); OGG → `LoadMusicLoop` → `Song`/`MediaPlayer` (the streaming alternative); MP3 inert on DesktopGL through EITHER path. Enter/exit + defeat (TPK) seams start/stop the loops exactly once (the `_themeAudioPending` first-frame pattern). The verdict + the constraints are recorded in `assets/README.md` (the Audio section). Verified at both tiers (silence + with-files lifecycle).

### T4.4 — Battle art + the affix presentation

`BattleScene(host, plan, themeId, onComplete)` — the theme seam; monster/boss sprites (`MonsterArtMap.AllArtKeys` / `BossCatalog.All`) + decor art render on the battle view when present; the §15.9 affix presentation rides BOTH the art and the placeholder paths. Verified with the landed painted sprites (items 13–43).

### T4.5 — Town fixed theme (backdrop + identity line + location-arts judgment)

TownScene: the town backdrop (`town/town_backdrop.png`, production contract exactly 1024×600) stretched full-window in Draw (absent → the cleared background); the RESTORED M2 identity line — ONE centered row `{campaign} — Valoria — The Fortress Sanctuary` (§7's flavor) between the party band and the menu, the semi-transparent strip under it (the DialogScene nameplate convention); the menu shifted down one band — at the shipped font's metrics (band 30) the starter roster keeps all eight rows EXACTLY (budget 240 = 8×30). The 8 location arts (`town/locations/*.png`) are manifest-covered + loader-servable but NOT drawn in v1 (the per-location scenes have no art seam; the card's sanctioned escape — documented in the file header). Verified: placeholder tier 7/7 at the card's smoke; the fixed-backdrop tier by the T4.8 companion (the art landed mid-phase).

### T4.6 — NPC portraits → DialogScene speaker portrait

DialogScene: the portrait art panel (200×~166) — cover-fill (`DrawCovered`: uniform scale, centered source-rect crop) + the semi-transparent nameplate strip (name/role/mood, `NameplatePadding=6`, `NameplateAlpha=168`) + the mood accent border drawn LAST; the fallback = the initials stack unchanged. Resolution chain: `CastleOccupantKey` (guarded — `castle_{role}` id shape; null for non-v1) → `NpcPortraitKey` (guarded) → null. Static per-path cache `_portraitArtCache`. Verified: 9/9 (painted guildmaster route + placeholder route + cross-run stability).

### T4.7 — Character portraits (race×path) → StatusScene header

StatusScene: the header portrait square — 56 px wide × (2 bands + HeaderGap) at the left margin spanning both header rows; the header text shifted right by `PortraitWidth + PortraitTextGap = 64`; the XP bar/panels/tabs untouched. Absent art → the initials/tinted placeholder (FloorBand fill + Border + centered initial @1.5×); guards: ArgumentException (race) / KeyNotFoundException (class id) → null. Own static cache `_characterArtCache`. Interpretation recorded: "tab headers" = the SELECTED member's header block (the tab row can't fit visible portraits — 4 tabs × names ≈ 960 px; the card's budget escape supports this). Verified: 12/12 (cover-fill executed on the BLANK-tier character art + placeholder route + XP-bar untouched).

### T4.8 — Castle variant packs ×4 + non-v1 fallback

CastleScene: the interior backdrop (`castles/<id>/interior.png` — stretched full-window; the audience hall), the sigil beside the centered title (the variant's painted sigil, or the generic gold-diamond placeholder for non-v1/absent — a 16×16 mask built in LoadContent), the court triptych (the 3 occupant portraits — `CastleOccupantKey`, painted squares with the Border frame or the FloorBand/initial placeholder; RoleList-mode only — the triptych sits between the flavor line and the menu, and `SetMode` swaps the list bounds so StoryQuests keeps the FULL budget), and the ambient loop (`castles/<id>/ambient.wav` via LoadSfx — first-frame start, Esc→town stop; the DiveScene T4.3 precedent). TownScene's second edit: the D8 backdrop swap chain — the v1 variant's pack backdrop → the fixed town backdrop → the cleared background (the v1-four guard skips the pack probe for non-v1/corrupt ids — no guaranteed-miss records). The EXTERIOR art has NO scene slot in v1 (the castle scene IS the interior — the single-view escape, the T4.5 pattern: manifest-covered + loader-servable, undrawn; documented in the file header). The variant id stays the ONLY campaign state (§15.6 — no new campaign field). Verified: 40/40 (dragon fallback + royal WITH-ART + sky fallback) + the companion 92/92 (fairy/witch/obsidian pack tiers + all four non-v1 fixed-town-backdrop tiers) — every one of the 8 variants verified at its tier.

### T4.9 — Settings screen (backend/GPU picker) + title entry

SettingsScene (new) — the backend/GPU picker with scene-level edges; the TitleScene `_resumeResync`; the TownGame `TryApplySettings` rebuild seam; D11 pinned (in-session holder, env persistent, NO file). Verified: 34/34 (no assets involved).

## Deviations from the plan (record) — all accepted

1. **T4.5 location arts not drawn in v1:** the card keeps itself small ("location scenes only if a per-location art seam is needed — otherwise manifest + loader coverage is enough for v1; document"); the per-location scenes have no art seam → the 8 location arts stay manifest-covered + loader-servable, undrawn (the file header documents the post-v1 enhancement path).
2. **T4.7 "tab headers" interpretation:** the selected member's header block carries the portrait square (the tab row cannot fit visible portraits — 4 tabs × names ≈ 960 px against a 1024 px window; the card's budget escape supports the reading). Recorded in the card's verify notes.
3. **T4.8 exterior art undrawn:** single-view scene (the castle scene IS the interior audience hall) — the same escape pattern as deviation 1.
4. **T4.8 per-mode menu bounds:** the triptych is a RoleList-only beat; `SetMode` swaps the list bounds so the StoryQuests subview keeps its full row budget (the fixture's 8 story quests + the Talk row fit with margin either way — recorded for future layouts).
5. **T4.8 generic sigil = the gold diamond:** the D8 "generic sigil" placeholder is a 16×16 diamond mask (built in LoadContent, tinted `UiKit.SelectionTextColor`) — a heraldic stand-in with no font-glyph dependency (the arrow-glyph lesson: only proven glyphs render).
6. **The ambient WAV supply gap:** the generator's queue (106 entries) is ALL PNG — the manifest's 10 WAV loops (3 themes × ambience+music + 4 castle ambients) were NEVER queued (image API only). Silence (rule 9) is the only verifiable tier; the owner-supply gap is flagged below.
7. **The 25 blank portraits:** items 45–69 (all NPC + character portraits) landed single-color frames in the endpoint's blank window (02:47–03:03). Regeneration plan recorded below; the painted-tier re-verification waits for it.

## Concurrent-writer / operational incidents

- **The krea2 bulk art run** (`/tmp/opencode/m7-krea2-gen/`: chroma tileset/decor/sprite pipelines + `runner.py 45 106`, pid 798148/951621) ran DURING phase 4 — image requests strictly SERIAL; the endpoint/service (port 1234 llama-swap + sd-server) was never killed/disrupted/restarted. State at handoff: **COMPLETE** (exit 0, 03:31 MST) — 106/106 landed, 0 missing, no size-contract deviations (backdrops exactly 1024×600; the rest 512×512); 25 single-color blanks (items 45–69); all 4 castle packs + the town art painted (the validation pass: `/tmp/opencode/m7-art-validate.py` → `m7-art-validation.json`).
- **The blank window (02:47–03:03):** items 45–69 (25 portraits) came back single-color; items 1–44 + 70–106 painted (the guildmaster item 44 at 00:49 predates the window). The rendering code was proven correct via the s5 pixel analysis (the T4.6/T4.7 smokes' blank-tier results).
- **The chroma keyfail:** monsters/bosses (items 13–43) + frost decor (9–12) came out RGB with painted (dark-mist) backgrounds — the sprite/decor keying pipeline did NOT produce RGBA cutouts; crypt/ember decor (2–8) keyed correctly (59–78% transparent pixels). The renderer draws what it is given (the battle view shows the mist rectangle) — a production-quality gap, flagged below.
- **Fixture contamination guard:** every smoke run copies the fixture root (the town Esc → autosave exit writes into the root).

## Corrections / owner-addition items (record)

- **25 blank portraits (items 45–69):** regeneration plan — DELETE the 25 blank files (the runner's `existing_ok` skips valid PNGs), then re-run `runner.py 45 69` AFTER the bulk run completes (the serial constraint). **EXECUTED + COMPLETE:** the bulk run finished (03:31), all 25 files verified single-color (distinct=1) and deleted (`m7-regen-launch.py` — 0 painted files touched; guildmaster item 44 kept), the regeneration runner ran 03:32–03:46 (`runner.py 45 69` — ok=25 failed=0 skipped=0) and the validation pass confirms **25/25 drawn** (5109–12318 distinct colors, dominant 0.1–37.6%; 0 blanks). The full art tree is now 106/106 painted.
- **10 WAV loops never queued:** the manifest's ambience/music/ambient loops need owner supply (or a queued generation pass) — until then every audio path is the silence tier (rule 9 green).
- **Monster/boss/frost-decor keyfail:** regenerate with working keying (RGBA cutouts per the owner-approved contract), or accept the painted-background sprites (the renderer draws them as-is; the affix presentation + placeholder paths are unaffected).
- **Tier re-verification queue:** T4.5 fixed-backdrop tier — **DONE** (the companion: all four non-v1 town runs over the painted fixed backdrop). Fairy/witch/obsidian pack tiers — **DONE** (the companion). T4.6/T4.7 painted-portrait tiers — **DONE** (the regeneration landed 03:46 → rebuild staged the fresh portraits into bin → re-runs: T4.6 9/9 mechanism-unchanged (guildmaster painted route + move-aside placeholder 91.9%); T4.7 12/12 with the art run inverted to the PAINTED tier — the square's white share 17.9% vs the blank tier's 96.7% (`WHITE_PAINTED_MAX = 0.50`), placeholder 86.5% FloorBand, tab switch 590 px, XP-bar 0 px diff). The smoke docstrings + thresholds carry the updated tier records.

## New API surface / carried contracts (M7 phase 4)

- **`AssetLoader`** (`src/LlmRpg.Game/Assets/`, new): `LoadTexture(repoRelativePath)` (absent → null + Missing), `LoadSfx` (`.wav`/`.mp3` — WAV-only decoder; MP3 inert), `LoadMusicLoop` (OGG-only `Song`; caller owns the lifecycle), `Missing` records, `DefaultRoot = BaseDirectory/assets`. No cache — callers own it (the scene-level static caches: `_portraitArtCache`, `_characterArtCache`).
- **`BattleScene(host, plan, themeId, onComplete)`** — the theme seam (T4.4).
- **Scene art seams:** TownScene `_townBackdrop` (the D8 chain) + the identity line; CastleScene `_castleInterior`/`_castleSigil`/`_genericSigil`/`_occupantArt`/`_ambientEffect` + `ResolvePackVariantId` (the v1-four guard idiom, shared shape with TownScene's copy); DialogScene `DrawCovered` + the resolution chain; StatusScene `DrawMemberPortrait` (the square + placeholder idiom the CastleScene triptych mirrors).
- **`SettingsScene`** (new) + the TownGame `TryApplySettings` rebuild seam + the TitleScene `_resumeResync` (T4.9; D11 pinned — in-session holder, env persistent, no file).
- **`PortraitCatalog.CastleOccupantKey(variantId, role)`** — the occupant-key contract (null for non-v1; throws on unknown variant — the callers guard with the `ResolvePackVariantId`/try-catch idiom).
- **Carried constants:** band 30 (LineSpacing 28 + 2); MenuList `lineHeight = LineSpacing+2`, `VisibleRows = 10`, clips at `Bounds.Height/bandHeight`; TownScene budget 240 = 8 rows (band 30); CastleScene `SigilSize 28` / `PortraitSize 64` / `PortraitGap 12` / `PortraitBandGap 8`.

## Fixture facts

- **The T4.x fixture root:** `/tmp/opencode/m7-t44-fixture-root` — campaign `campaign_00007432`, name T42ArtProbe, `castle_variant: dragon` (non-v1 — the fallback path); party 4 active + 4 reserves; the arc carries 8 story quests + 3 side (the StoryQuests bounds-swap test).
- **Variant fixtures:** the T4.8 smokes copy the fixture + rewrite `castle_variant` in campaign.json AND arc.json (both carry the field) — royal (WITH-ART), fairy/witch/obsidian (pack tiers), sky (second fallback).
- **Smoke toolkit:** `/tmp/opencode/xhold.py` (KEY:ms press-hold-release; hardcoded `:9`), `/tmp/opencode/xcap.py` (window capture → PPM); bin assets = the STAGED COPY (move-aside placeholder runs target the bin copy); no rebuild between runs (direct binary launch).

## Environment notes (carried from phase 3 + phase-4 updates)

- **krea2 service:** llama-swap on :1234 + `sd-server` — NEVER killed/disrupted/restarted; image requests strictly SERIAL. Tooling: `/tmp/opencode/m7-krea2-gen/` (`chroma.py`, `entries.py` — 106 PNG entries, `BACKDROP_IDX={70,77,84,91,98}`, probe honored, `runner.py` — skips existing valid PNGs).
- **Xvfb:** `:9` (1280×800×24) — the smoke display; never `:1`, never env DISPLAY.
- **Model/native:** unchanged from phase 3 (the 2 GB GGUF + the linux-x64 native libs; in-process CPU startup ~7 s + warmup). Phase 4 ran `LLMRPG_BACKEND=canned` for every smoke (no model load; the GPU stayed free for the art run).
- **Env vars:** unchanged (`LLMRPG_BACKEND` auto|inprocess|sidecar|canned; sidecar port 8123; port 1234 OFF-LIMITS).

## Checklist status / next step

- **§2.4 status:** T0.1–T3.3 + **T4.1–T4.9** ticked (the T4.x flips rode the phase commit). Remaining: T5.1–T5.3, T6.1–T6.2.
- **Next: phase 5 — polish (T5.1–T5.3):** the plan's polish queue (read `docs/plans/m7.md` §2.4 for the card shapes). Suite target stays 60 through phase 5; 61 at phase 6.
- **Art follow-ups (owner channel):** the 25-blank regeneration is **DONE** (03:46 — 25/25 drawn; the T4.6/T4.7 painted tiers re-verified, see Corrections); the WAV supply + the keyfail regeneration (monsters/bosses/frost decor stay RGB painted until re-keyed) remain owner-channel items.
- **Pickup protocol (plan §2.2 rule 6):** read this handoff + `docs/plans/m7.md`; re-verify the baseline (`git log --oneline -5` → expect THIS handoff doc's commit at HEAD with the phase-4 feat `a7ff5ca` directly below; `git status --porcelain` → only the untracked `assets/` dirs; build 0W/0E; `[runner] 60 suite(s)`; harness 8 sections).