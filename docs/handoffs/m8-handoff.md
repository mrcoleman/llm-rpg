# M8 handoff — Real-model dialogue on the default backend (done 2026-12-25)

**Date:** 2026-12-25 · **Handed off after:** M8 (R8.1–R8.4 / T8.1–T8.4) · **Feat commit:** `ecd6d8d` (`feat(m8): ...`; parent `3bb3813` — the M13 handoff) · **Plan:** `docs/plans/playtest-fixes.md` §3 (checklist ticked in the feat commit). This doc commits on its own right (plan rule 4).

## Roles & delegation

> M8 ran inline under the owner take-over directive (`docs/plans/playtest-fixes.md` §2: "Inline under the owner's take-over directive — no subagents"): all research, source edits, goldens, harness runs, Xvfb game drivers, analysis, docs and commits were performed inline in this session. The owner's feedback (the T6.2 playtest finding) is the acceptance channel: a real dialog turn must return model text on the default backend.

## State at handoff

- **Date:** 2026-12-25. **HEAD:** `ecd6d8d` (feat); chain `ecd6d8d` → `3bb3813` (m13 handoff) → `05a3411` (m13 feat) → `6325572` → `3da5070` → `e18235e` → `2b3a63d` (M7 ship candidate) → … . This handoff commits separately as `docs(handoff): m8 handoff`.
- **Working tree:** only the pre-existing untracked painted `assets/` dirs (`bosses/`, `castles/`, `monsters/`, `portraits/`, `themes/`, `town/`) — no repo sources/tests/docs modified outside the M8 commits; no generated images added; no audio files changed.
- **Build:** `dotnet build llm-rpg.slnx -c Release` → `0 Warning(s) 0 Error(s)`.
- **Suites:** `dotnet run --project tests/LlmRpg.Core.Tests -c Release` → `[runner] 62 suite(s), 0 failure(s). OK` (baseline 62 held — M8 is Inference-only; no Core change).
- **Harness:** `--mode canned` → `[harness] OK` (canned unchanged); `--actions` → `[action-goldens] 8 section(s), 0 failure(s). OK` (offline; the live-model section stays model-gated per R1).

## Root cause (R8.1 / R8.2)

Owner finding (T6.2 playtest): "When asking the ruler in the castle anything, all I got was 'Audience granted - state your business, traveler.'" — `castle_ruler.canned_lines[0]`.

- **Chain shape (R8.2):** default `auto` → **in-process CPU** (`LLMRPG_GPU=0`). `RaonRuntimeConfig.SidecarReasoningBudget = 64` is **sidecar-only**; `InProcessRaonBackend` ignores `RaonOptions.ReasoningBudget` (the stale "deferred follow-up" comment). `Auto` degrades in-process → sidecar → canned **at startup only** — a per-turn failure never re-selects a backend, and `_backend is null` is unreachable outside canned/chain-exhausted. The canned line came from the **empty-reply** branch (`RaonActionEngine` L189–204), not from backend selection.
- **Mechanism:** thinking is always on (§13.1). Uncapped, the model burns the ENTIRE per-turn output cap (256 dialog / 512 quest-heavy) on degenerate reasoning loops; `</think` never closes → `ThinkStripper`'s first-occurrence split emits nothing → empty reply → per-turn canned fallback. The turn never reaches the action schema.
- **Repro matrix (R8.1, pre-fix, §20 gate <5%):**

| Run | Backend | Result |
|---|---|---|
| A | in-process CPU, ruler, 5 topics | 5/5 `INVALID-AFTER-REPAIR` (parse 0%), **100%**, 22.5–45.3 s/turn |
| B | in-process Vulkan, ruler | 5/5 invalid, **100%**, 3.5–12.0 s/turn |
| C1 | sidecar Vulkan, no budget flag | 5/5 invalid, **100%** |
| C2 | sidecar Vulkan + `--reasoning-budget 64` | 5/5 ok, **0%** — the server flag works, but sidecar-only (not the default path) |

- **R8.4 residual (think capped, item ids open):** Run D (in-process CPU, ruler): parse 100%, validate 80%, **20%** invalid-after-repair — the `unknown item` class (the §13.4 dialog context carries NO item list, so the model copies the schema's `"..."` placeholder verbatim) plus the `new_dungeon` IFF quirk (the model copies `new_dungeon` onto a KNOWN dungeon id — recoverable by the repair retry).
- **Second class (surfaced by game pass 3, post-fix):** cap pressure — a full quest array (`add_quest` with flags + rewards) emitted on a cap-256 topic truncates mid-JSON at the output ceiling; the repair reply truncates at the SAME cap → "repair still invalid" → canned. Distinct from the think burn (the think budget bounded it correctly); closed by the unified cap (T8.1, deviation 6).

## The fix (T8.1) — D-M8-1 pinned: grammar-enforced think budget

**Decision:** bound thinking **in the GBNF grammar**, on both backends, with no native hook. Rejected alternatives: P/Invoke of the fork's C++ reasoning-budget symbols (fragile across the vendored LLamaSharp boundary); per-turn auto-fallback to the sidecar (hides the failure, doubles latency); the server flag alone (Run C2 proves it works sidecar-side but is not the default path — Run F proves the grammar budget alone suffices on the sidecar too).

- **Think-budget slot chain** (`ActionGrammar.DialogArray`): the think body is a right-linear chain `tc0..tc254 ::= (not-lt tc{k+1})?` — every slot optionally consumes ONE `not-lt` char and continues — and the final slot `tc255 ::= think-budget-message` is MANDATORY, then `</think>`, then the action array. `ThinkBudgetChars = 255` (≈ the proven sidecar 64-token budget at the observed ~4.3 chars/token). Consequences: an EARLY close (≤254 chars) needs no message (the model's trained path — tiny-reasoning turns stay clean); a think body that RUNS THE BUDGET is forced at the boundary — every continuation is masked, so the model must emit the transition message, then `</think>`, then the answer. The answer always gets cap headroom.
- **`not-lt` char class** = positive ranges around 0x3C (GBNF has no negated classes): `[\u0000-\u003b]|[\u003d-\uffff]`. The think body can never contain `<`, so a premature `</think>` is impossible and `ThinkStripper`'s first-occurrence split stays exact. This REPLACED the old 8-state KMP DFA (`tb0..tb7`, "any text except an early `</think>`") — recorded deviation 1 (evidence: 0 `<` occurrences in ~7.7K chars of captured reasoning, M8 R8.1 probe).
- **One shared transition constant:** `ActionGrammar.ThinkBudgetMessage` = "Reasoning budget reached — stop thinking and write the answer now." — the identical text `SidecarRaonBackend` injects via `--reasoning-budget-message` (the sidecar const now references the grammar's).
- **Item-id enum (closes the R8.4 `unknown item` class):** `item-id ::= <29 catalog ids>` reflected from `ItemCatalog.All` at grammar build (the golden pins the rule against the same reflection — a catalog change fails the grammar-structure section); `transfer-item-id ::= item-id | "gold" | "shards"` for give/take_item (the validator's transfer pseudo-ids, exact `ActionValidator` parity); quest reward items ride `item-id` ONLY (the validator rejects gold/shards in rewards). Themes/quests/dungeons/bosses stay semantic — their valid sets are campaign state, not a closed catalog.
- **Prompt (`PromptTemplates.ActionSchemaBlock`):** one added Rules sentence — "A quest's new_dungeon block is required ONLY when its dungeon is \"new\" — a known dungeon id carries no new_dungeon." (the §13.2 wire schema defines the IFF rule; the §13.3 skeleton never states it). The schema lines themselves stay verbatim §13.3 — recorded deviation 2. The Chronicler is unaffected: its override appends AFTER the shared block (the last word) and its parser ignores `new_dungeon` per D15.
- **Unified output cap (closes the pass-3 truncation class):** `RaonDialogueEngine.DialogMaxTokens` 256 → **512 for EVERY topic** (D12's quest-heavy bump is subsumed; `QuestHeavyMaxTokens` + the topic ternary removed). The cap is a CEILING — a normal turn stops at EOS (the grammar closes the array), so typical latency is unchanged (H1 7.1–12.3 s/turn matches the pre-change D2 range); 512 leaves a full quest array (~340 tokens measured at the truncation point + the think budget's ~70) room to finish. Recorded deviation 6 (D12's 256-dialog ceiling superseded — owner acceptance supersedes the plan). The goldens' cap pins + the live section's cap expectation / char bound follow (`expectedCap = 512`, single `LiveReplyCharBound = 3200`).
- **Stale comments updated:** `RaonOptions.ReasoningBudget` (the flag stays the sidecar's token-exact safety net; the grammar closes the in-process gap), `RaonRuntimeConfig.SidecarReasoningBudget`, `SidecarRaonBackend.ReasoningBudgetMessage`, `RaonOptions` header (the cap line).

## Deterministic tests (T8.2)

- **grammar-structure section** (offline, no model): check (7) pins the think chain — slot count `ThinkBudgetChars + 1`, the mandatory message slot, the `not-lt` class, and that the message carries no `<`; check (8) pins the item enums — `item-id` alternatives == the `ItemCatalog.All` reflection (values AND order), `transfer-item-id` == item-id + gold/shards, and the three `item_id` fields wire to the right rules.
- **prompt-render section:** the new_dungeon IFF sentence renders in the full `DialogSystemPrompt` and in `ActionSchemaBlock`.
- **Offline `--actions`:** 8 sections, 0 failures; the live-model section SKIPS without explicit model args (R1 opt-in intact).

## Verification (T8.3) — harness matrix (all live runs; §20 gate <5%)

| Run | Shape | Turns | parse | validate | repairs | INVALID-AFTER-REPAIR | Latency |
|---|---|---|---|---|---|---|---|
| D2 | in-process CPU, ruler | 5/5 | 100% | 100% | 0 | **0.0%** | 7.1–12.9 s/turn, ctx 311–435 tok (~600 budget) |
| G | in-process CPU, ruler+warden+sage+guildmaster | 20/20 | 100% | 100% | 1 (5.0%) | **0.0%** | — |
| E | in-process Vulkan, ruler | 5/5 | 100% | 100% | 0 | **0.0%** | 0.7–2.4 s/turn |
| F | sidecar Vulkan, ruler, **grammar-only** (no `--reasoning-budget` flag) | 5/5 | 100% | 100% | 0 | **0.0%** | ~0.7–2.5 s/turn (~77 tok/s eval) |
| H1 | in-process CPU, ruler — unified-cap re-verify | 5/5 | 100% | 100% | 0 | **0.0%** | 7.1–12.3 s/turn |
| H2 | in-process CPU, ruler+warden+sage+guildmaster — unified cap | 20/20 | 100% | 100% | 1 (5.0%) | **0.0%** | — |

- Run G's single repair: `castle_sage/greet` first reply invalid (`schema — new_dungeon must be absent when dungeon is not 'new'`) → **repair accepted (1 sound action)** — the IFF quirk recovered in-game by the §13.7 repair prompt, no Core change.
- Run F confirms D-M8-1's core claim: the grammar's budget slot alone caps thinking on the sidecar (the server flag stays an optional safety net).
- **Canned unchanged:** `--mode canned` → `[harness] OK`.

### Real-game turns (Xvfb `:9`, fresh roots, default backend shape + `LLMRPG_ARC=stub` — recorded deviation 4)

- **Pass 1 (`drive.py`)** — title → new campaign (`rulerR`) → castle → Talk to the Ruler → **Greet**: model reply ("The Hollow Ward awaits. Gather your resolve." — NOT `canned_lines[0]`), status line `engine: in-process LLamaSharp (KRAFTON llama.cpp fork)`, dialog memory persisted (rolling history in `dialog/castle_ruler.json`: player "Hello." + the model line), campaign saved (`campaign.json` name `rulerR`). Evidence: `caps/10-dialog-thinking.png` (Thinking…), `caps/11-dialog-reply.png`, `game.log` `[engine]` lines.
- **Pass 2 (`drive2.py`)** — ruler **Greet** again, this time with an in-game **repair accepted** (first reply parse-truncated at `$[1].quest.flags[3]`, byte 564 — the 256-cap cut the array mid-stream — repair retry seed +1 accepted, 5 sound actions, 0 dropped) and **castle_warden Greet** persisted (`[engine] 'castle_warden': … dialog persisted`).
- **Pass 3 (`drive3.py`)** — clean single-root run (explicit reply-dismiss Enter per turn — the driver lesson above): **castle_warden Greet persisted** (`[engine] 'castle_warden': … dialog persisted`) and **ruler ask_quest persisted** (quest `q_chalice_of_the_forgotten_crypts_1` created, cap-512 topic). The two cap-256 topics (ruler **greet** + **free-text** "who are you") ended in the **canned fallback via a SECOND failure class the pass surfaced**: the model emitted a full quest array (`add_quest` with flags + rewards) on a cap-256 topic; the stream truncated mid-JSON (`$[1].quest.reward.items[0]`, byte 630 / 659 — think budget + answer together exceeded the 256-token ceiling), the repair reply truncated at the SAME cap → "repair still invalid" → canned. That class is fixed by the **unified output cap** (deviation 6) and re-verified by Runs H1/H2 below; passes 1–2's greet turns had returned model text on the same code (trajectory variance), which is why the harness corpus (D2/G) never hit it.
- **Pass 4 (`drive3.py` pointed at fresh roots, the unified-cap binary)** — the pass-3 flow re-run end to end: **ALL FOUR turns `dialog persisted`** — ruler **greet** (first reply carried the `new_dungeon` IFF quirk; **repair accepted**, seed +1 → model line), ruler **free-text** "who are you" (same quirk; repair accepted), ruler **ask_quest** (quest `q_the_sunken_beacon_1` created, unified cap), castle_warden **greet**. The pass-3 truncation class is gone on the shipped binary; clean exit (−15 = the driver's SIGTERM). Evidence: `/tmp/opencode/m8-repro/game4.log` + `caps4/` captures.

### Observations (recorded, not M8 paths)

1. **Pass 1's game process SIGSEGVed (exit −11) while IDLE in FreeText mode**, ~40–90 s after the last input, no turn in flight, under CPU contention (concurrent suite/build runs; 23/30 GB RAM in use — the owner's `basalt --serve` holds 13.5 GB); no log trace; all pass-1 evidence was captured before the crash. Cause not identified (environmental vs latent); passes 2–3 exited cleanly (−15 = the driver's SIGTERM). Flagged for the owner re-gate; NOT reproduced on demand.
2. **Driver lessons (for future launch pre-checks):** (a) the title's focus-settle must send NO key — `FirstSelectable` lands on row 1 (Load old…) and a settling Return pushes the empty load-old submenu, swallowing every later keystroke; (b) after a turn completes the scene sits in REPLY mode and the FIRST Enter is consumed as the reply dismiss (DD-2) — every turn must end with an explicit dismiss Enter before navigating; (c) clean-slate window guard before launch (M7 lesson b).

## Deviations (recorded)

1. **Think-body char class narrowed to `not-lt`** (no `<` at all), replacing the old 8-state KMP DFA ("any text except an early `</think>`"): the R8.1 probe saw 0 `<` in ~7.7K chars of captured reasoning, and the narrowed class is strictly safer for `ThinkStripper`'s split. Grammar-only; the validator/strip path is unchanged.
2. **`ActionSchemaBlock` carries one added Rules sentence** (the new_dungeon IFF rule) — the §13.3 skeleton's line structure and schema lines stay verbatim; the addition is documented at the const. Chronicler/epilogue unaffected (override appends after the shared block; D15 ignores `new_dungeon`).
3. **Grammar scope change:** the item catalog is now ENUMERATED in the grammar (closed static set, §13.6 "enums where practical" extended to items); themes/quests/dungeons/bosses stay semantic. The scope remark in `ActionGrammar` records the validator parity (reward items: catalog only; give/take: + gold/shards).
4. **Game drivers use `LLMRPG_ARC=stub`** (instant campaign) — the dialog backend shape is identical to the owner's default launch; recorded because the chronicler path would add minutes of arc authoring before the dialog.
5. **Pre-check gap (T8.4):** the T6.2 launch pre-check exercised warmup only (a dummy generation without the action grammar, no real turn). M8's verification now includes a real dialog turn (the `drive*.py` drivers); the re-gate pre-check (plan §2 rule 9) includes it from M8 on.
6. **Output cap unified 256 → 512 for every dialog topic** (D12's 256-dialog ceiling superseded): game pass 3 showed a full quest array on a cap-256 topic truncating mid-JSON (first reply AND repair) → canned fallback — the owner's complaint class on a different mechanism. The cap is a ceiling (normal turns stop at EOS; typical latency unchanged — H1/D2 ranges match); the owner's acceptance ("default launch returns model text") supersedes the plan's cap pin. Goldens' cap pins + the live section's expectation/bounds updated with the change.

## Gates

- Build `0 Warning(s) 0 Error(s)`; Core suite **62 green**; harness `--mode canned` OK; `--actions` **8 sections, 0 failures**.
- §20 live gate: **INVALID-AFTER-REPAIR 0.0%** on every post-fix run (D2/E/F/G + the unified-cap re-verify H1/H2) — gate <5%; the pre-fix matrix (A/B/C1 = 100%, C2 = 0% sidecar-flag-only, D = 20% residual) is the R8.1/R8.4 record.
- Acceptance (§3): default launch returns model text for the ruler (not the canned line) — proven in-game (passes 1–4; **pass 4 = the shipped unified-cap binary, 4/4 turns persisted**); same across the castle trio + guildmaster — proven by Run G + H2 (20/20 each); status line shows the active backend — captured; in-process Vulkan + sidecar return model replies — Runs E/F; canned mode still canned — harness OK; suites green — 62.
