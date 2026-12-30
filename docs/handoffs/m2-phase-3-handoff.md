# M2 handoff — Phase 3 complete (presentation foundation: host, widgets, title)

**Date:** 2026-12-22 · **Handed off after:** Phase 3 (T3.1–T3.3) · **Commit:** `36276f5`
**Plan:** `docs/plans/m2.md` (§2 delegation rules, §4 decisions D1–D13, §5 API sketch, §6 task cards, §7 deferred scope, Appendix A). **Decisions D1–D13 owner-confirmed 2026-12-21** before phase 1 dispatch.

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **35 suites, 0 failures** (suite count unchanged through phases 3–5 by design; the 36th suite is T6.2).
- Commits (M2 chain so far): `11dd60e` (plan) → `5e75368` → `fd1b9d7` (plan fixes) → `37e753a` (chore: ignore `.pi/`) → `5c0a3d9` (phase 1) → `69590b4` (phase-1 handoff) → `ce43349` (phase 2) → `9d2033b` (phase-2 handoff) → `36276f5` (phase 3). Working tree clean on `main` (this handoff doc committed on its own right after — rule 4).
- §2.4 tracking checklist: T3.1–T3.3 ticked `[x]` (rode in the phase commit).
- **The presentation foundation is complete**: `TownGame` host (default `dotnet run` path), the shared widget library, and the full title flow (continue / load old / new campaign → placeholder). The game is now end-to-end clickable: create a campaign with real keystrokes → placeholder → Esc back to title with a live Continue row. Phases 4–6 replace the placeholder and wire the town loop.

## What phase 3 shipped

- **T3.1** — `src/LlmRpg.Game/TownGame.cs` (new) + `Program.cs` (edit). The host mirrors `DungeonWalkGame.cs`: ctor resolves the repository root BEFORE the window opens (resolution failures exit 1 without a window), `LoadContent` creates the shared `SpriteBatch` + Dialogue font with Game1's `'?'` fallback, Update hands the frame keyboard to the TOP scene only, polls `ExitRequested` before `base.Update`. `TownGameOptions(string? Root)` record; `TownState` (CampaignId + Meta/Party/Inventory/World — all null at the title); `Autosave()` writes the four files atomically via the repository (no-op unless all five state fields are non-null; **no triggers wired yet — T6.1**). Ships with the inline `TownPlaceholderScene` ("Town hub arrives in T4.1 — Esc returns to the title"; `ExitRequested` always false). `Program.cs`: no args → `TownGame` (XDG default); `--root <dir>` → that root; `--scaffold` → `Game1` (Maren, unchanged); `--grid`/`--explore` blocks byte-identical; missing/blank `--root` value or `--root` + `--scaffold` → stderr error + exit 1 WITHOUT a window.
- **T3.2** — `src/LlmRpg.Game/Ui/Widgets.cs` (new): `UiKit` (internal palette + `JustPressed` + `DrawBox` + constants: 80-char text cap, 10 default visible rows, 3 default toasts, 8px padding, 2px border), `UiRenderContext` (batch + font + 1×1 pixel), `MenuRow(Label, Detail?, Dim)` record, `MenuList` (Up/Down wrap, Enter → `Activated`, `SelectionChanged`, scroll viewport, `Select(int)`, dim rows still selectable — the scene decides), `Panel` (border + title line), `HeaderBar` (Day/time left · Gold/Shards right), `PartyBar` (per active member "name  HP x/y  TP x/y"), `TextInput` (printable + Backspace + Enter confirm + Esc cancel; unfocused instance keeps bookkeeping fresh; **first-fed-frame seed-skip — see deviations**), `ToastStack` (last N, no timers in M2), `HintStrip`. POC-2 color language (Gold selection, dark warm grays, GhostWhite text); explicit bounds + content, zero global state; scenes own ALL input edge-detection.
- **T3.3** — `src/LlmRpg.Game/Scenes/TitleScene.cs` (new): §5.1 row order — "Continue — {name} (Day {d})" (enabled only when the `current` pointer + campaign/party files ALL read; else dim "Continue — no campaign"), "Load old campaign…" (submenu rows `{name} — Day {d} · {status} · Lv ~{avg}` from `ListCampaigns`, Enter loads: `SetCurrentCampaign` + fill `TownState`), "New campaign…" (name `TextInput` non-blank — blank Enter re-prompts with the "the chronicle needs a name" toast — → optional premise → one-line "The chronicle is written… the castle takes shape" beat → `CampaignFactory.Create` + load), "Quit". Footer: resolved save root + campaign count (D10 stand-in). Mode-aware Esc (top level exits; submenu/inputs cancel one level). After create/load → pushes `TownPlaceholderScene` (TitleScene.cs line ~741 — **T4.1 replaces this push with `TownScene`**).

## Deviations from the plan (record)

1. **No card deviations** — T3.1–T3.3 implemented the §5 sketches verbatim; no plan amendments needed.
2. **Two real bugs found during the T3.3 smoke and fixed inside the phase-3 commit** (both are edge-detection-across-scene-lifecycle issues; both fixed at the widget/host layer, not papered over in the scene):
   - **Placeholder Esc exited the game instantly.** The placeholder pops on its Esc edge; the host resumes `TitleScene` the next frame with the key possibly still held, against the title's STALE `_previousKeyboard` → reads as a fresh TopMenu Esc press → exit. Fix: `TitleScene.Rebuild()` ends with `_previousKeyboard = Keyboard.GetState();` (swallow the edge that triggered the rebuild). The contract "Esc returns to the title, never exits" now holds.
   - **Spurious "the chronicle needs a name" toast on entering the name step.** The fresh `TextInput` born mid-flow starts with empty edge bookkeeping; the activating Enter still held reads as a confirm edge on the blank name. Fix: `TextInput.Update` seed-skips its FIRST fed frame (`_seeded` flag — seed bookkeeping with the live state, return). Two intermediate fixes (a frame-mode gate in TitleScene.Update, a born-flag field skip) were tried and REMOVED as redundant/misleading once the widget-side seed landed — the widget fix is the single source of truth.
3. **Environment deviation (§2.5 window protocol superseded in practice):** cosmic-comp Xwayland `:1` proved unreliable for agent-side verification (black presentation until Alt+Tab + ~3s settle, focus reversion, random clean exit-0 deaths; portal screenshots fail; `xwd` BadMatch on GL windows). `/dev/uinput` IS ACL-writable by the user (kernel-level input injection works without sudo), but the deterministic harness is now **Xvfb `:9` + XTest + python-xlib capture** — see Environment notes. Owner directive "you need to be able to view and click on these things yourself" is satisfied via this path. Plan §2.5 may be amended at T6.3 sign-off if the owner agrees.

## New API surface (reference for the next phase's prompts)

```csharp
// TownGame.cs (T3.1) — host + state + scene contract
public record TownGameOptions(string? Root);   // null → XDG default (§5.2)

public interface ITownScene                    // PLAIN classes, not Game-derived
{
    void LoadContent(ContentManager content, GraphicsDevice graphicsDevice);
    void Update(KeyboardState keyboard);       // no file IO (threading contract)
    void Draw(GraphicsDevice graphicsDevice);
    bool ExitRequested { get; }                // host polls TOP scene → Exit
}

public sealed class TownState                  // all null at the title
{
    public string? CampaignId { get; set; }    // campaigns/* dir name
    public CampaignMeta? Meta { get; set; }    // campaign.json
    public PartyFile? Party { get; set; }      // party.json
    public InventoryFile? Inventory { get; set; } // inventory.json
    public WorldState? World { get; set; }     // world.json
}

public sealed class TownGame : GameBase
{
    public TownGame(TownGameOptions opts);     // ctor resolves root; fails → exit 1, no window
    public SaveRepository Repository { get; }
    public TownState TownState { get; }
    public void PushScene(ITownScene scene);   // loads immediately if LoadContent ran
    public void PopScene();
    public void Autosave();                    // writes 4 files atomically; no-op w/o full state
    // internal: Batch/Font accessors for scenes; font fallback '?' like Game1
}

// Ui/Widgets.cs (T3.2) — public scene-facing surface (UiKit is internal)
public sealed class UiRenderContext(SpriteBatch batch, SpriteFont font, Texture2D pixel)
public sealed record MenuRow(string Label, string? Detail = null, bool Dim = false)
public sealed class MenuList(Rectangle bounds, IReadOnlyList<MenuRow> rows)
    // Bounds/Rows/VisibleRows settable; SelectedIndex/SelectedRow; events SelectionChanged,
    // Activated; Update(KeyboardState); Select(int); Draw(UiRenderContext)
public sealed class Panel(Rectangle bounds, string title)          // Bounds/Title; Draw
public sealed class HeaderBar(Rectangle bounds, int day = 1, string time = "morning",
    int gold = 0, int amberShards = 0)                              // settable props; Draw
public sealed class PartyBar(Rectangle bounds, IReadOnlyList<Character> active) // pure draw
public sealed class TextInput(Rectangle bounds, string initial = "")
    // Focused (default true); Text; ConfirmedValue; events Confirmed(string), Cancelled;
    // Update(KeyboardState) — FIRST fed frame seeds + skips (no phantom edge); Draw
public sealed class ToastStack(Rectangle bounds, int maxMessages = 3)
    // Add(string) — stacks upward from bottom edge, capped; Clear(); Draw
public sealed class HintStrip(Rectangle bounds, string text)       // settable; Draw

// Colors (internal UiKit): Primary=GhostWhite, Row=LightGray, Detail=Gray,
// Dim=SlateGray, Selection=Gold; panel Border=(92,76,64), DimBorder=(64,52,42)
```

The Core domain surface is unchanged (see `docs/handoffs/m2-phase-1-handoff.md` + `m2-phase-2-handoff.md`).

## Planning notes for phase 4

- **T4.1 `TownScene`** — REPLACES `TownPlaceholderScene`: edit `TitleScene.cs`'s push site (`_host.PushScene(new TownPlaceholderScene(_host, this))` → push `TownScene`) and delete the placeholder class from `TownGame.cs`. Note: with the placeholder gone, `TitleScene.Rebuild()`'s caller disappears (its edge-resync line stays harmless — the title's internal input-step Esc cancels don't rebuild). `HeaderBar` (Day/time from `TownState.Meta`, gold/shards from `Inventory`) + `PartyBar` (active members) + the 8-entry menu in §7 order (Guild Hall / Blacksmith's Forge / Apothecary & Shop / Sunlit Inn / Holy Cathedral / Castle — {variant} / Labyrinth Entrance / Bar & Tavern); the castle label = `CastleCatalog.ById(meta.CastleVariant).DisplayName` (record `CastleVariant(Id, DisplayName, Tone)` — starter campaigns are "royal"). `HintStrip` footer; `Y` → status placeholder until T4.2; Enter on unbuilt location → "this location's services arrive in T5.x" placeholder; Labyrinth → T4.3's scene when it exists. **Esc → `Autosave()` + exit** (the T6.1 trigger call-site lands here). 8 entries fit `MenuList.VisibleRows` (default 10) — no scroll needed.
- **T4.2 `StatusScene`** — Left/Right member tabs (ACTIVE party only — reserves aren't party members; document). Header: name, Level, class name (`ClassTree.ById`), race, DUTY/FAITH line (prototype "HUMAN, LAWFUL / HOLY" style); XP bar Exp/ExpToNext (level 100 → "MAX"; `Progression.ExpToNext(100) == 0`). Panels: attributes (STR/VIT/INT/WIS/AGI/LUC final), derived (ATK/DEF/M.DEF/HIT/EVA/CRT), equipment (5 slots — item name from `ItemCatalog` + bonus summary; empty → "—"; **equipment slots are EMPTY at M2 start — there is NO equip op in M2, do not add one**; the gear pass is M5/M7), resistances (8 axes), skills (`ClassTree.ById(classId).Skills` — name + Lv gate + TP cost, data-only per D5/M1). Esc → town.
- **T4.3 `LabyrinthScene`** — travelable list per the D8 rule: index entries with status "accessible" AND no quest entry referencing them that is `!Visible` or "hidden"; the scene keeps **ALL** travelables (not just the first — `WalkCommand.SelectTravelableDungeon` at Poc2 `Commands/WalkCommand.cs:376` picks one; the scene lists every). Rows "{name or id} — {theme} · {floors} floors · Lv {level}"; names from map files ONLY if cheaply available (reading every dungeon file at scene entry is fine — small files, before the window or on list build; otherwise the id). Enter → toast "Exploration arrives in M5 — meanwhile: `--explore {root}`" (D9 placeholder — no navigation); empty list → "No travelable dungeons yet" line. Esc → town. Mirror `Scenes/DungeonWalkScene.cs`'s list construction.
- **Domain ops available to the scene cards (all verified):** `TownTime`, `ShopCatalog`/`ShopOps`, `BlacksmithOps`, `TownServices.Rest·Eat·Revive`, `ClassChange.Change`, `PartyOps` (recruit/swap/dismiss/hire), `InventoryOps`, `CharacterRoll.Rename`, `CampaignFactory.Create`, `SaveRepository` (+ `ListCampaigns`). Hire determinism seed (D12): `SeededRng.Mix(campaignSeed, activeCount + reservesCount)`.
- **Clock (D13):** time stays "morning" throughout M2; rest → Day+1 morning (T2.1 `TownServices.Rest` already implements it — T5.3 wires the screen).
- Suite count stays **35** through phases 4–5 (presentation has no Core tests); T6.2 adds the 36th.

## Fixture facts

- Starter inventory = 100 gold / 0 amber shards / no items; roster = 8 recruits `char_01`..`char_08` (`char_01`..`char_04` active, `char_05`..`char_08` reserves), ALL level 1; stub arc castle variant flows into `campaign.json` + `story/arc.json`.
- Smoke-verified disk state after a fresh "Re" campaign: `campaign.json` = `{name: "Re", premise: null, castle_variant: "royal", day: 1, phase: "town", story_step: 0, status: "active", seed: <int>, time: "morning"}`; `campaigns/current` points at `campaign_<seed:x8>` (hex, lowercase).
- Title load-old row format pinned by smoke: `Re — Day 1 · active · Lv ~1` (floored ACTIVE-only average via `CampaignInfo.PartyAvgLevel`).
- Test-harness temp roots: Guid-named under `Path.GetTempPath()/opencode` — the real data dir (`~/.local/share/llm-rpg`) is NEVER touched.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. Build/test: `dotnet build llm-rpg.slnx -c Release`, `dotnet run --project tests/LlmRpg.Core.Tests -c Release`.
- **Deterministic screen harness (Xvfb, replaces §2.5's Xwayland protocol for agent-side verification):** Xvfb `:9` at 1280x800x24 (restart if dead). Launch recipe: copy the build output to a FRESH run dir per launch (`rm -rf /tmp/opencode/m2-xvfb-run && cp -r src/LlmRpg.Game/bin/Release/net10.0 /tmp/opencode/m2-xvfb-run` — **NEVER rm -rf a running game's run dir**, that SIGTERM-killed a live instance once), then `cd /tmp/opencode/m2-xvfb-run && DISPLAY=:9 ./LlmRpg.Game --root /tmp/opencode/m2-<fresh>` in the background; sleep ~4s before first capture.
- **Input:** `/tmp/opencode/xtest-venv/bin/python /tmp/opencode/xsend.py :9 <winid> focus key1 key2 …` (XTest; `focus` sets input focus explicitly — no compositor focus logic to fight; Shift is auto-held for uppercase keysyms). Keys: `Escape Return Down Up Left Right Tab space a b c …`.
- **Capture:** `/tmp/opencode/xtest-venv/bin/python /tmp/opencode/xcap.py :9 <winid> out.ppm` (python-xlib get_image → PPM; no PIL in that venv — convert with the miniforge python: `python3 -c "from PIL import Image; Image.open('x.ppm').save('x.png')"`, then read the PNG to actually see the screen).
- **Window id:** re-resolve per launch — `DISPLAY=:9 xwininfo -root -children | grep -o '0x[0-9a-f]* "LlmRpg.Game"'`; last known value in `/tmp/opencode/xvfb-win.txt` (STALE after relaunch — a killed/rebuilt window yields BadDrawable on capture).
- **cosmic-comp recap (if ever revisited):** `:1` XWayland unstable (black until Alt+Tab + ~3s settle; focus reversion; random exit-0 deaths). `/dev/uinput` is ACL-writable (`user:markc:rw-`) → kernel input injection works without sudo; tooling at `/tmp/opencode/uinput-ctl.py` + `/tmp/opencode/wscreencap/wlcap` (toplevel capture via `ext_foreign_toplevel_list_v1` + `ext_image_copy_capture_manager_v1` works; `zcosmic_workspace_image_capture_source_manager_v1` session dies immediately; portal screenshots fail; `xwd` BadMatch on GL windows). uinput virt device struct must be 1116 bytes.
- **Playtest save roots:** every `TownGame` run uses `--root /tmp/opencode/m2-<card>` — NEVER the real XDG dir. POC-2 fixture dirs stay untouched.
- `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone (do not commit, do not delete).
- Working tree must stay clean between phases; all phase-3 changes are committed (`36276f5` + this handoff).

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -10` (expect this handoff commit → `36276f5` → `9d2033b` → `ce43349` → `69590b4` → `5c0a3d9` → `37e753a` → `fd1b9d7` → `5e75368` → `11dd60e`), `git status --porcelain` (clean), build green, **35 suites green**.
2. Read this doc + `docs/plans/m2.md` §6 phase-4 cards (T4.1–T4.3) + §2.2 preamble + Appendix A.4/A.6/A.8 + D1/D8/D9/D13. READ `TownGame.cs` + `Scenes/TitleScene.cs` + `Ui/Widgets.cs` (the phase-3 surface) and `Scenes/DungeonWalkScene.cs` + `LlmRpg.Poc2/Commands/WalkCommand.cs` (the D8 list rule) before dispatching T4.1.
3. Dispatch phase 4: T4.1 → T4.2 → T4.3 (strictly sequential — shared `TownGame.cs` routing + scene-stack edits). Each card verified by build + FULL suite + Xvfb smoke per the Environment notes (`--root /tmp/opencode/m2-<card>`, fresh run dir, capture-and-look evidence). Then the phase commit `feat(m2): phase 4 — town + status + labyrinth` + `docs/handoffs/m2-phase-4-handoff.md` as its own commit (rule 4).
4. Then phase 5 (T5.1 → T5.4) and phase 6 (T6.1 autosave triggers → T6.2 acceptance suite = 36th suite → T6.3 playtest + README + `feat(m2): town hub — M2 complete`).

## Addendum (2026-12-22, post-handoff smoke findings)

- **T3.3's last visual gap is closed**: the load-old submenu row was verified agent-side on Xvfb `:9` — row `Smoke — Day 1 · active · Lv ~1` with selection band + "Up/Down: select · Enter: load · Esc: back" hint strip (root pre-seeded by copying `m2-t33-re/campaigns`), then Esc Esc → **exit 0**. Every T3.3 visual element now has capture evidence.
- **Harness rules (hard-won — read before any window smoke):**
  1. A spawned game process needs an EXPLICIT `DISPLAY` in its env — the agent shell is headless and inherits no display. The owner's session display is `:1` (`:0` is the login prompt); Xvfb `:9` is the deterministic harness.
  2. `:1` goes DORMANT while the owner is away (KVM switch): the game process stays alive but burns ZERO cpu and never redraws — captures look stale but are not. On `:1`, SDL also ignores XTEST and XSendEvent synthetic keys (its XI2 path); only real hardware or libei (waytool, needs an owner consent click) reach the game there. On Xvfb `:9`, XTEST (`xsend.py`) works.
  3. Xvfb smoke recipe: settle ~8s after launch BEFORE sending keys (keys sent before the window is ready are dropped — a dropped Esc lands on TopMenu = clean exit 0 with an empty root, which reads as "the game died mysteriously"); gate on a CPU-tick liveness check (utime+stime rising over ~3s = rendering); re-resolve the window id per launch (a stale id yields BadDrawable on capture); `xcap.py` writes PPM — convert with PIL before reading.
  4. The title's initial selection follows the navigation rule: it SKIPS the dim "Continue — no campaign" row (selection starts on row 1 when dimmed, row 0 when a campaign is live). Key plans must account for this — "Down Down Enter" from the dimmed state lands on **Quit**, not on New campaign.
  5. `pkill -f "<game cmdline>"` kills the invoking shell too (its own command line contains the pattern) — use `pkill -x LlmRpg.Game`.