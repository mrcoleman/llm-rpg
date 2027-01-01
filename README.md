# llm-rpg

A desktop RPG whose campaign state machines, NPC dialogue, side quests and
epilogue are pre-generated when a new campaign is created by a local LLM —
Gemma 4 E2B on mainline llama.cpp (via LLamaSharp). GPU-agnostic
(CPU or Vulkan). The model is loaded only during campaign creation; gameplay
runs from the generated script (`story/script.json`) with no runtime inference.
Built with MonoGame / C#.

Research record, benchmarks, and integration decisions:
[`docs/research/session1.md`](docs/research/session1.md).


## Theme packs (data-driven content + assets)

Campaigns select an installed theme pack (the New Campaign flow lists packs by
their manifest display name). A pack owns races/classes/abilities, items,
consumables, blacksmith recipes, ordered dungeon themes (arbitrary count,
multiple variations per family, each with one or more tilesets mixed by the
generator), bestiary, bosses, NPC roster, castles, town labels/art, side
quests, story copy and all art/audio. Static catalog facades delegate to the
active pack (`ThemePackRegistry`), preserving `high_fantasy` as the default.

```bash
# Theme pack CLI (list / show / validate / assets / reindex / generate / install / scaffold)
dotnet run --project src/LlmRpg.ThemeCli -c Release -- list
dotnet run --project src/LlmRpg.ThemeCli -c Release -- validate gothic --strict
dotnet run --project src/LlmRpg.ThemeCli -c Release -- generate gothic   # resume-safe: skips existing files

# Play with a pack: create a new campaign and pick the pack in the title flow
dotnet run --project src/LlmRpg.Game -c Release
```

Docs: [`themes/README.md`](themes/README.md) (manifest schema, asset layout,
multi-tileset rules, CLI details, art-style prompts).

## Inference architecture

- **In-process mainline LLamaSharp** (primary): NuGet LLamaSharp 1.1.2 with
  the `LLamaSharp.Backend.Vulkan` package's prebuilt mainline llama.cpp
  natives (an explicit `LLMRPG_NATIVE` can still load a custom/legacy lib);
  per-turn `ChatSession` with a custom history transform —
  `Gemma4ChatTransform` for Gemma 4; thought-channel and control-token text
  stripped from stream and history.
- **Sidecar `llama-server`** (automatic runtime fallback): loopback HTTP
  server (binary from `LLMRPG_SERVER`, beside the app, or the dev machine's
  `raon-native/` dir); rolling history re-sent per request.
- **Canned lines** (last resort): per-NPC fallback lines when no model is
  available; also served on per-turn runtime failures.

Thinking is always on (§13.1) and bounded in the GRAMMAR (M8 D-M8-1): the
action grammar's think-budget slot chain caps the think body at 255 chars
and forces a transition message + `</think>` at the boundary, so the answer
always gets output-cap headroom on BOTH backends without a native hook
(the sidecar's `--reasoning-budget` flag stays as the token-exact safety
net). The item catalog is enumerated in the grammar too (closed static
set), so `item_id`s cannot leave the catalog.

Inference never runs on the render/update thread (game scene dispatches every
turn to the thread pool).


## Models and campaign model selection

Campaign generation loads a local GGUF model from the `models` folder directly
under the save root. Put model files (`.gguf`) directly in that folder; files
in subdirectories are not discovered.

The Settings screen (title → Settings) has a **Campaign model** row under
Inference that cycles through the `.gguf` files found in `<save-root>/models`
and shows the resolved model path in the read-only configuration box. The
selection is persisted to `<save-root>/settings.json` as
`"model_file": "<filename>.gguf"` (bare file name only; path separators and
non-`.gguf` values are normalized away). Campaign creation uses that selected
file; if it is missing, resolution falls back to
`gemma-4-E2B_q4_0-it.gguf` when present, then `raon-1-nano-Q4_K_M.gguf`. An
explicit `LLMRPG_MODEL` environment variable still overrides the saved
setting.

Default save root and models folder:

- **Linux:** `$XDG_DATA_HOME/llm-rpg` if set, otherwise
  `~/.local/share/llm-rpg` — models in
  `~/.local/share/llm-rpg/models` (or `$XDG_DATA_HOME/llm-rpg/models`).
- **macOS:** the code uses the same XDG-style default —
  `~/.local/share/llm-rpg/models` (or `$XDG_DATA_HOME/llm-rpg/models` when
  `XDG_DATA_HOME` is set); there is no native
  `~/Library/Application Support` special case.
- **Windows:** `%LOCALAPPDATA%\llm-rpg\models` (used when `HOME` and
  `XDG_DATA_HOME` are not set, e.g. launched from Explorer).

The `--root <dir>` CLI flag overrides the save root, in which case models are
read from `<dir>/models` and settings from `<dir>/settings.json`.

On the build host the stable data dir is `~/.local/share/llm-rpg/`, with
`models/gemma-4-E2B_q4_0-it.gguf` as the default Gemma 4 E2B model.

## Build & run

```bash
dotnet build llm-rpg.slnx -c Release

# Headless smoke test (3-turn Maren test; assertions on caps/EOS/leaks)
dotnet run --project tests/LlmRpg.Inference.Headless -c Release            # CPU
dotnet run --project tests/LlmRpg.Inference.Headless -c Release -- --gpu   # Vulkan (all layers)

# Game (needs a display)
dotnet run --project src/LlmRpg.Game -c Release
```

## Licensing notes

- Model bundling is decided at ship-candidate — the root `NOTICE` is the
  canonical bundling attribution file (covers the model, the llama.cpp
  fork, LLamaSharp, and the font).
- LLamaSharp: MIT (SciSharp STACK) — consumed as NuGet packages 1.1.2
  (`LLamaSharp` + `LLamaSharp.Backend.Vulkan`; the latter ships prebuilt
  mainline llama.cpp natives, MIT). Upstream:
  https://github.com/SciSharp/LLamaSharp
- llama.cpp fork: MIT (KRAFTON) — bundled native libs
  require attribution when shipped.
- `DejaVuSansMono.ttf` (scaffold test-scene font): DejaVu license
  (Bitstream Vera-derived, freely redistributable).
- `LlmRpgCJKJP.otf` / `LlmRpgCJKSC.otf` (subset fonts for Japanese and
  Simplified Chinese generated campaigns; built from Noto Sans Mono CJK):
  SIL Open Font License 1.1 — see `NOTICE` item 5.


