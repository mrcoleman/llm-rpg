# Session 1 — Runtime research & feasibility spike

**Date:** 2026-12-20
**Status:** Research complete. LiteRT-LM spike executed (CPU: coherent output, latencies measured; GPU: unusable — garbage output, see §4.4). llama.cpp fork spike executed (§10): **fork path wins on latency** (CPU ~2–3 s/reply, Vulkan ~0.5–0.8 s/reply vs LiteRT ~11 s). RTX re-test downgraded to confirmatory (§8.2). **Decisions confirmed 2026-12-20: name `llm-rpg`, desktop-only, engine MonoGame/C# (§8.1).**

## 1. Objective

Build a **new, separate** game — a simple RPG whose NPC dialogue is driven by an LLM — using KRAFTON's **Raon-1 nano** model, hosted locally (in-process native or local sidecar), GPU-agnostic, desktop-first.

Agreed constraints:

- New project in a sibling folder under `projects/games/`; the Godot `sentai-force` repo stays untouched.
- GPU-agnostic: no vendor-specific hardware requirement (NVIDIA / AMD / Intel / CPU).
- **Desktop only** (confirmed 2026-12-20 — no mobile planning; sidecar and in-process hosting both viable).
- De-risk the whole hosting path with a spike **before** any game code.

## 2. Model facts — KRAFTON Raon-1 nano

Researched 2026-12-20 (web + HF repos). Released Nov 11, 2026.

| Property | Value |
|---|---|
| Size | 3.1B total params; **1.5B "effective"** (per-layer embedding table ≈ 1.6B params) + 55M MTP (multi-token-prediction) module |
| Architecture | Hybrid: 18 linear-attention (RDA) layers + 6 gated MLA layers |
| KV cache | ~7 KiB/token (small — history is cheap memory-wise) |
| Native context | 262,144 tokens (the LiteRT bundle ships a 4,096-token variant — see §4.2) |
| Languages | Korean + English |
| License | **Apache 2.0** (attribution required — NOTICE/credits item, §8) |
| Recommended sampling (chat) | **temp 0.1, presence penalty 1.5** (agentic/code: temp 1.0, pp 0) |
| Thinking mode | ON by default; KRAFTON recommends keeping it on. ⚠️ The LiteRT bundle does **not** expose it (`SupportsThinking: False`, §4.2) — quality on that path is verified without it. Whether the llama.cpp fork exposes thinking is unverified. |

Weight distributions:

- `KRAFTON/Raon-1-nano-gguf` — GGUF: Q4_K_M 2.08 GB, Q6_K 2.65 GB, Q8_0 3.39 GB, F16 6.27 GB, plus `_MTP` speculative-decoding variants.
- `KRAFTON/Raon-1-nano` — safetensors.
- MLX build (Apple).
- `KRAFTON/Raon-1-nano-litert-lm` — LiteRT bundle: `model.litertlm` (2,040.3 MB) + `LICENSE`, `README.md`, `SHA256SUMS`, `.gitattributes`.

## 3. Runtime support matrix

| Runtime | Raon-1 nano support | Notes |
|---|---|---|
| Ollama / LM Studio / stock llama.cpp | ❌ | Arch `raon1nano` not supported yet. Upstream PR `ggml-org/llama.cpp#32200` still open (one approval; awaiting ggerganov). Prebuilt backends fail with `unknown model architecture`. |
| `github.com/krafton-ai/llama.cpp` @ branch `raon-1-nano` | ✅ | CUDA / Vulkan / Metal / CPU. `llama-server` = OpenAI-compatible HTTP. **Primary candidate for the desktop latency fix (§8.3).** |
| `github.com/krafton-ai/vllm` @ branch `raon` | ✅ | Server-oriented — overkill for a game. |
| `github.com/zhongkaifu/TensorSharp` | ✅ | BSD-3, **.NET 11**, first-class `raon1nano`, `ggml_cpu`/`ggml_cuda`/`ggml_vulkan`/`ggml_metal`, designed for embedding. Alternative C# path. |
| `github.com/OrihuelaConde/LiteRtLmSharp` | ✅ | Apache-2.0, 1.4.x, **.NET 10 only**, NuGet, P/Invoke over the LiteRT-LM C API. Per-RID runtime packages: `win-x64`, `linux-x64`, `linux-arm64`, `osx-arm64`, `android-arm64`, `ios-arm64`. KRAFTON ships an official `.litertlm` bundle. **Spiked this session (§4).** |
| LLamaSharp (stock prebuilt backends) | ⚠️/❌ | **No prebuilt backend carries Raon support on any platform.** Mobile: Android officially supported **CPU-only** (`LLamaSharp.Backend.Cpu.Android` 1.1.1, `arm64-v8a`, pins upstream llama.cpp commit `b8816`); **no official iOS package** (manual XCFramework via `build-xcframework.sh`). Usable only with a custom llama.cpp build + `NativeLibraryConfig.All.WithLibrary(...)` (ABI risk — §8.4). |

GPU-agnosticism caveat: older NVIDIA (1080 Ti class) + the MLA layers → flash attention crashes; use `-fa off` on `expected GQA ratio multiple of 8`.

## 4. Spike — LiteRT-LM path (`litert-lm` CLI + LiteRtLmSharp)

Chosen first because: zero C++ compilation, turnkey NuGet/RID distribution, official KRAFTON bundle.

### 4.1 Setup

- Python CLI: venv at `/tmp/opencode/raon-spike/venv`, `litert-lm` 0.21.0.
- Model bundle: `~/.litert-lm/cache/huggingface/KRAFTON/Raon-1-nano-litert-lm/model.litertlm` (2,040,339,136 bytes) — CLI caches under `~/.litert-lm` (`litert_lm_cli/config.py: get_cli_base_dir`). Re-download if missing: `litert-lm run --from-huggingface-repo=KRAFTON/Raon-1-nano-litert-lm ...`.
- C# spike: `/tmp/opencode/raon-spike/dotnet/RaonSpike` — `net10.0` console app, `LiteRtLmSharp` 1.4.0 + `LiteRtLmSharp.runtime.linux-x64` 1.4.0. Modes: `<model.litertlm> [cpu|gpu]` and `<model.litertlm> info`. Uses `LiteRtEngine.Load`, `LiteRtBackend`, `CreateConversation`, `SendStreamingAsync`, `LiteRtSendOptions { MaxOutputTokens = 160 }`, `LiteRtModelInfo.Read`; prints TTFT / total / decode / char count per turn.
- Test workload: 3-turn NPC conversation — persona greeting ("Maren, weathered blacksmith") → continuity question → a hard constraint ("keep it under 30 words").

### 4.2 Bundle capability probe (`LiteRtModelInfo.Read` — no engine load, no inference; re-verified 2026-12-20)

```
ModelType:            LanguageModel
SupportsThinking:     False
SupportsFuncCalling:  False
SupportsSpecDecode:   False
MaxContextTokens:     4096
IsDynamicContext:     True
```

Implications:

- **Thinking mode is ruled out on the LiteRT path.** LiteRtLmSharp's `EnableThinking` / `LiteRtConversationOptions.EnableThinking` docs are written around **Gemma 4**'s chat template, so they cannot add reasoning for Raon. CPU output quality without thinking is good (§4.3), so this is survivable.
- Context is **4,096 tokens** in the bundle (vs the model's 262,144 native) → rolling last-N-exchanges history is mandatory (§7).
- No function calling / spec decode in the bundle.

### 4.3 CPU run — ✅ correct, coherent output

CLI CPU run produced in-character output: *"Welcome, traveler! Your hammer rests here, ready for any task — tell me what you'd like to shape today."* (log had ~804 `ynnpack` noise lines — harmless YNNPACK-fallback stderr, §9).

C# spike, 3-turn test (re-run 2026-12-20; matches the original run within ±10%):

| Turn | TTFT | Total | Decode | Chars | Output quality |
|---|---|---|---|---|---|
| T1 persona greeting | 11,166 ms | 16,947 ms | 5,781 ms | 114 | In character |
| T2 continuity ("what is your name…") | 5,760 ms | 11,830 ms | 6,070 ms | 117 | Remembered name + forge purpose |
| T3 constraint ("under 30 words") | 6,985 ms | 10,431 ms | 3,446 ms | 67 | obeyed (15 words) |

**Latency verdict: TTFT-dominated (~6–11 s before the first token), growing with history.** ~11 s per NPC reply is likely unacceptable for a game loop even though quality is good. This is the main reason to evaluate the llama.cpp fork path (§8.3).

### 4.4 GPU run — ❌ unusable (token soup + abort)

Run with `LiteRtBackend.Gpu` while the RTX 5060 Ti was busy (99% util, ~15.2/16.3 GB in use):

- Engine silently selected the **Intel Arc B580**, not the RTX: `Selected adapter: Intel(R) Arc(tm) B580 Graphics (BMG G21), arch=xe-2hpg, vendor=intel, backend=Vulkan`. (LiteRT GPU on Linux **is** Vulkan via dawn/WebGPU. CLI config exposes `preferred_device_substr` for adapter selection.)
- Warnings: `maxDynamicUniformBuffersPerPipelineLayout artificially reduced from 500000 to 16` (and the storage-buffer equivalent); `tf_lite_vision_encoder not found for backend constraints` (loader, harmless); one `Deserialization failed: DATA_LOSS` on the ml_drift program cache (retried OK).
- **Turn 1 emitted 4,044 chunks of token soup over 127,751 ms**, filling the 4,096-token window. Turn 2 then threw `LiteRtContextOverflowException` (KV cache 4,080/4,096) unhandled → process abort (exit 134 / SIGABRT).
- GPU results cannot be used as a quality baseline until retested on the RTX.

**Hypothesis for the garbage:** known WebGPU bug class — LiteRT-LM issue **#553**: silently generates garbage when a weight buffer exceeds the WebGPU binding limit. Raon's ~1.6B-param embedding table is the prime suspect (consistent with the `maxDynamicUniformBuffers... reduced` warnings). Competing explanation: Intel-Arc-specific Vulkan driver issue.

**Update (2026-12-20, §10):** the same Intel Arc B580 produced perfectly coherent Raon output via the **llama.cpp Vulkan backend** — the garbage is therefore LiteRT-WebGPU-specific (or at least not a model/Vulkan/driver issue), supporting the #553 hypothesis. The RTX re-test is downgraded from decisive to confirmatory.

Note: the runaway also suggests the per-send `MaxOutputTokens` cap must be re-verified on the GPU path once a coherent GPU run exists (the harness version used for the GPU run predates the current instrumentation; whether the cap was in effect is unconfirmed).

### 4.5 CPU stderr noise (harmless, filter it)

- `IsTensorSupported(output) was not true`, `allow_blockwise was not true` (YNNPACK fallback; ~804 lines on the CLI run).
- `TFLite model type: tf_lite_vision_encoder not found for backend constraints. Skipping.` + audio-encoder equivalent (loader; the bundle is text-only).
- `Section not found: SP_Tokenizer` / `HF_Tokenizer_Zlib` (loader).
- Filter with `dotnet run ... 2>/dev/null` for clean dialog output.

## 5. Alternative C# paths (if LiteRT CPU latency is the blocker)

- **LLamaSharp + custom KRAFTON llama.cpp fork build**: build the fork as a shared lib, then `NativeLibraryConfig.All.WithLibrary("<path>/libllama.so")` **before any other LLamaSharp call** (ordering matters — the config must be set before first native load). ABI mismatch risk → fallback is the same fork build behind `llama-server` over HTTP. Stock LLamaSharp backends do **not** support Raon on any platform (§3).
- **TensorSharp** (.NET 11, BSD-3): first-class `raon1nano`, CPU/CUDA/Vulkan/Metal backends. Worth a look if net10-only constraints of LiteRtLmSharp 1.4.x become a problem.

## 6. Engine & hosting trade-offs

Engine options — **chosen 2026-12-20: MonoGame / C#**:

| Option | Pros | Cons |
|---|---|---|
| **MonoGame (C#)** | All .NET model bindings in play (LiteRtLmSharp, LLamaSharp, TensorSharp); one language for game + inference plumbing; fastest to a desktop game | Mobile story thinner than raylib/Godot; net10 pin if LiteRtLmSharp 1.4.x retained |
| **raylib + C + linked llama.cpp** | Max control over the native link; raylib is truly cross-platform incl. mobile | Everything hand-written in C; two-language build chain |
| **SDL + C** | Same as raylib, lower-level | More boilerplate than raylib |
| **Stay in Godot** | Reuses `sentai-force` experience | Ruled out by user decision (new separate game); GDExtension + llama.cpp is the only viable route and adds friction |

Hosting options:

| Option | Notes |
|---|---|
| **A) In-process native** | Works everywhere **including iOS** (no child processes allowed there); latency control; requires threading discipline (§7) |
| **B) Sidecar `llama-server`** | Easy (OpenAI-compatible HTTP), isolates crashes; **breaks on iOS** (no child processes); extra process management; fine while desktop-only |
| **C) Hosted API** | Offline impossible, cost/privacy — against the "hosted in-process, GPU-agnostic" goal |

**Desktop-only (confirmed 2026-12-20) keeps the sidecar `llama-server` option fully viable** — the iOS child-process constraint no longer applies; in-process remains the default for single-binary offline distribution.

## 7. Game-design implications (carried into scaffolding)

- **Inference must never run on the render/update thread.** Sidecar = async HTTP; in-process = `Task.Run` generation + a token queue drained in `Update()` for the typewriter effect.
- **Fallback canned dialogue lines are required** — for model-load failure and for the CPU latency problem (~11 s/reply, TTFT-dominated, growing with history).
- Per-NPC **persona system prompts** with a hard length cap; model obeys constraints on CPU (§4.3 T3).
- **Rolling last-N-exchanges context window** — the LiteRT bundle is capped at 4,096 tokens (§4.2); the llama.cpp path can raise `--ctx-size` (e.g. 8192).
- Cap output tokens per send (≈160) so a runaway can't consume the window (§4.4).
- Sampling: temp 0.1 / presence penalty 1.5 (KRAFTON's chat recommendation) where the runtime exposes them.
- **Thinking control** (llama.cpp server): default ON via template (cheap on dialog tasks — 9–17 reasoning chars, §10.4); per-request off via `chat_template_kwargs: {"enable_thinking": false}` or OAI `reasoning_effort: "none"` (§10.3) — decide per NPC/scene.
- **Warm up the model at load**: first Vulkan request pays ~5.5 s pipeline/shader warmup (§10.4) — fire a dummy generation during the loading screen.
- **Readiness probe**: llama-server opens its HTTP port before the model is loaded (chat requests during load → 503); poll `/health` for 200 (§10.6).

## 8. Open questions & next steps

1. ~~**Confirm with user**~~ — **Resolved 2026-12-20**: name stays **`llm-rpg`**; **desktop only** (no mobile constraint); engine = **MonoGame / C#**. Runtime choice also resolved: **llama.cpp fork wins on latency** (§10.5); integration route (in-process LLamaSharp/TensorSharp vs sidecar `llama-server`) decided by the ABI spike in item 4.
2. ~~**GPU re-test on the RTX 5060 Ti**~~ — **Downgraded to confirmatory 2026-12-20**: RTX still busy (98% util, 15.1 GB held by PID 941475); meanwhile the Arc B580 produced coherent output via llama.cpp Vulkan (§10), supporting the LiteRT-specific garbage hypothesis (§4.4 update). Optional: re-run the LiteRT spike on the RTX with `preferred_device_substr` pinning, and benchmark llama.cpp on the RTX, when free.
3. ~~**Desktop runtime decision on latency grounds**~~ — **Done 2026-12-20 (§10)**: fork built with `GGML_VULKAN`, benchmarked with `--ctx-size 8192 --temp 0.1 --presence-penalty 1.5`. CPU ~2–3 s/reply, Vulkan ~0.5–0.8 s/reply steady-state vs LiteRT ~11 s → **llama.cpp fork is the desktop runtime**.
4. ~~**LLamaSharp ABI spike**~~ — **Done 2026-12-20 (§11)**: in-process LLamaSharp 1.1.2 + patched struct ABI works end-to-end on CPU **and** Vulkan (Arc B580, 348–395 ms/turn). Three divergences found & fixed: `llama_context_params` layout, missing-jinja template fallback, InteractiveExecutor EOS-replacement bug. Sidecar `llama-server` remains the proven no-patch fallback; **decision 2026-12-20: in-process primary + sidecar as automatic runtime fallback (§11.7)**.
5. **Then scaffold the game** (`dotnet new mgdesktopgl` or equivalent per engine decision; target `net10.0` if LiteRtLmSharp 1.4.x is retained), with dialog UI + typewriter effect, persona prompts, rolling window, token caps, canned-line fallback (§7).
6. **Apache-2.0 attribution**: NOTICE / credits entry for KRAFTON Raon-1 nano once bundling is decided.

## 9. Environment snapshot & repro

- dotnet SDKs: `8.0.134`, `10.0.116` (LiteRtLmSharp 1.4.x needs **net10.0**).
- Python `3.13.12`, pip `26.1.2` (miniforge).
- GPUs: NVIDIA GeForce RTX 5060 Ti (16,311 MiB, driver 595.104.02) — busy during the spike; Intel Arc B580 present (was the adapter LiteRT selected).
- Spike artifacts (in `/tmp`, may be cleaned — treat as throwaway): `/tmp/opencode/raon-spike/venv/`, `/tmp/opencode/raon-spike/dotnet/RaonSpike/`, `/tmp/opencode/raon-spike/csharp-gpu.log`, `/tmp/opencode/raon-spike/cpu-stderr.log`.
- NuGet cache: `~/.nuget/packages/litertlmsharp/1.4.0/`, `~/.nuget/packages/litertlmsharp.runtime.linux-x64/1.4.0/`.
- Repro: `cd /tmp/opencode/raon-spike/dotnet/RaonSpike && dotnet run -- <model.litertlm> [cpu|gpu|info] 2>/dev/null`.

### API gotchas (LiteRtLmSharp 1.4.0)

- The member is `LiteRtSendOptions.MaxOutputTokens` — **not** `MaxNewTokens` (`error CS0117`).
- Top-level statements need an explicit `return 0;` at the end (`error CS0161`).
- `LiteRtContextOverflowException` is thrown by the conversation guard when KV cache is full (last 128 tokens treated as unusable); dispose the conversation and start fresh with trimmed `LiteRtConversationOptions.History`, or reload the engine with a larger `MaxNumTokens`.

## 10. llama.cpp fork spike — build & benchmark (2026-12-20, same-day continuation)

### 10.1 Build

- Cloned `github.com/krafton-ai/llama.cpp` @ branch `raon-1-nano` (shallow; HEAD `b662635`) → `/tmp/opencode/raon-spike/llama.cpp`.
- `cmake -B build -G Ninja -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=ON -DGGML_VULKAN=ON` → build OK.
- **Gotcha — broken prebuilt Web UI**: the default `LLAMA_USE_PREBUILT_UI=ON` downloads `dist.tar.gz` from HF bucket `ggml-org/llama-ui`; the `latest` assets (build `b13559`, old SvelteKit `_app/immutable` layout) fail the fork's new validator (`ui_validate_assets` requires `bundle[hash].js` / `bundle[hash].css` / `workbox[hash].js`) → `FATAL_ERROR`. **Fix**: configure with `-DLLAMA_USE_PREBUILT_UI=OFF` and delete stale `build/tools/ui/{dist,dist.tar.gz,dist.tar.gz.sha256,.ui-stamp}` → an empty UI is embedded (fine for headless use).
- Outputs in `build/bin/`: `llama-server` (+ shared `libllama.so`, `libggml.so`, `libggml-base.so`, `libggml-cpu.so`, `libggml-vulkan.so`, …).
- Vulkan device enumeration (`llama-server --list-devices`): `Vulkan0` Intel ARL integrated, `Vulkan1` Arc B580 (10.9 GiB free), `Vulkan2` RTX 5060 Ti (0.6 GiB free — busy).

### 10.2 Model file & GGUF format quirk

- `KRAFTON/Raon-1-nano-gguf` Q4_K_M via `hf download` → 2,082,677,632 bytes (exact repo-size match) + `LICENSE`.
- Metadata (custom parser matching the fork's reader): arch `raon1nano`, **`context_length` 262,144** (native — vs the LiteRT bundle's 4,096), 24 blocks, embedding 1536, FFN 6144, vocab 259,840, MLA params (q/kv_lora_rank 512, key_length_mla 192, value_length_mla 128), hyper-connections (count 4), SSM conv_kernel 4 / time_step_rank 128, `file_type` 15 (Q4_K_M), license `apache-2.0`.
- **Format quirk**: the fork's GGUF reader (`ggml/src/gguf.cpp`) uses **fixed `uint64` string lengths, not uleb128**; arrays are `[u32 elem type][u64 count][elements]`. Stock/upstream GGUF parsers (uleb128) will misparse these files. (Parser kept at `/tmp/opencode/raon-spike/gguf_meta.py`.)
- Chat template: `tokenizer.chat_template`, jinja, 6,735 chars — ChatML-style `<|im_start|>` with `<think>` blocks; reads `enable_thinking` (false → empty `<think></think>` suppresses reasoning), per-message `reasoning_content`, `truncate_history_thinking`; includes a tool-call format section.

### 10.3 Thinking control (llama-server)

- Default: template-driven → **thinking ON** (KRAFTON's recommendation); observed reasoning is tiny on dialog tasks (9–17 chars).
- Server flag: `-rea/--reasoning on|off|auto`.
- **Per-request**: `chat_template_kwargs: {"enable_thinking": false}` (boolean) or standard OAI `reasoning_effort: "none"` — both parsed by the server (`server-common.cpp`). The game can toggle thinking per NPC/scene.

### 10.4 Benchmark — 3-turn NPC test (same turns as §4.3)

Server flags: `--ctx-size 8192 --temp 0.1 --presence-penalty 1.5 --seed 1234`; client: streaming SSE `/v1/chat/completions`, `max_tokens=160`.

**CPU (`-ngl 0`, 20 threads):**

| Turn | Prompt/completion tok | TTFT (first delta) | TTFT (content) | Total | Decode |
|---|---|---|---|---|---|
| T1 | 35 / 24 | 838 ms | 1,152 ms | 2,119 ms | 24.8 tok/s |
| T2 | 73 / 16 | 874 ms | 1,089 ms | 1,690 ms | 26.6 tok/s |
| T3 | 108 / 25 | 1,331 ms | 1,677 ms | 2,972 ms | 19.3 tok/s |

**Vulkan on Intel Arc B580 (`--device Vulkan1 -ngl 99`):**

| Turn | Prompt/completion tok | TTFT (first delta) | TTFT (content) | Total | Decode |
|---|---|---|---|---|---|
| T1 | 35 / 24 | 5,523 ms | 6,632 ms | 6,857 ms | 107.0 tok/s | ← first-request warmup (pipeline/shader creation) |
| T2 | 73 / 17 | 195 ms | 251 ms | 442 ms | 89.4 tok/s |
| T3 | 108 / 27 | 386 ms | 462 ms | 749 ms | 94.0 tok/s |

**RTX 5060 Ti: untested** — busy all session (98% util, 15.1 GB held by PID 941475).

Output quality: coherent and in-character on both backends; T3 word cap obeyed (16 and 21 words); T1 replies identical across backends (same seed); T3 wording differs slightly (cross-backend float nondeterminism) — both acceptable. Reasoning streams as separate deltas.

### 10.5 Comparison & verdict

- vs LiteRT CPU (§4.3): **5–8× faster per reply on CPU alone** (2–3 s vs 10–17 s); **Vulkan steady-state ~15–25× faster** (0.44–0.75 s vs 10–17 s).
- **Verdict: the llama.cpp fork is the desktop runtime** (§8.3 closed).
- CPU is a viable fallback for GPU-less machines **with a short rolling history**: prefill ~77–81 tok/s → a 1,000-token prompt costs ~12 s on CPU; keep the CPU-window small or prefer GPU.
- Vulkan T1 warmup (~5.5 s extra TTFT on the first request) → warm up with a dummy generation during the loading screen (§7).
- **No garbage on Vulkan** → the LiteRT WebGPU garbage is backend-specific (§4.4 update); the #553 hypothesis stands.
- Server ops: HTTP port opens **before** model load completes → chat requests during load get **503**; poll `/health` until 200 (ready in ~6 s for the 2 GB model from warm cache). The `common_fit_params … n_gpu_layers already set … abort` warning is benign.

### 10.6 Artifacts (in `/tmp`, throwaway)

- Fork + build: `/tmp/opencode/raon-spike/llama.cpp/` (+ `build/bin/`)
- Model: `/tmp/opencode/raon-spike/models/raon-1-nano-Q4_K_M.gguf` (+ `LICENSE`)
- Harness: `/tmp/opencode/raon-spike/bench-driver.sh`, `bench.py`, `gguf_meta.py`, `raon-chat-template.jinja`
- Logs: `/tmp/opencode/raon-spike/bench/{server,bench}-*.log|txt`, `/tmp/opencode/raon-spike/llama-build.log`

## 11. LLamaSharp in-process spike — ABI, template & stop-behaviour debugging (2026-12-20)

Goal: run Raon-1 nano **in-process** via LLamaSharp 1.1.2 against the KRAFTON fork's
shared libs (`build/bin/libllama.so` + `libggml*.so`), no sidecar. CPU-first to prove
the C-API ABI, then a Vulkan smoke test.

### 11.1 Setup

- `NativeLibraryConfig.All.WithLibrary(libPath, null)` **before any other LLamaSharp
  call** (mtmdPath arg is required by the 1.x API); `LLamaWeights.LoadFromFile` →
  `CreateContext` → `InteractiveExecutor` → `ChatSession`.
- LLamaSharp 1.1.2 pairs with upstream llama.cpp `1579b025`; the fork is **not** that
  commit. `llama_model_params` and `llama_sampler_chain_params` are byte-identical
  fork↔upstream; `llama_context_params` is not (§11.2).

### 11.2 Divergence #1 — `llama_context_params` layout (fixed)

First run died with `llama_init_from_model: failed to initialize the context:
Unsupported ctx type` (fork only accepts ctx_type 0/1). Root cause: the fork's struct
differs from upstream in **3 places**, shifting every following field:

| Fork change | Position |
|---|---|
| **adds** `uint32 n_ubatch_auto_mib` | after `n_ubatch` (GPU auto-ubatch path; only read when > 0) |
| **adds** `float defrag_thold` | after `yarn_orig_ctx` (dead field — fork initialises it, never reads it) |
| **removes** `float moe_cache_cpu_share` | (absent from fork entirely) |

The shifted layout made the fork read `ctx_type` from the offset where LLamaSharp wrote
`rope_scaling_type = -1` → garbage → "Unsupported ctx type". Fix: patched LLamaSharp
source (`LLama/Native/LLamaContextParams.cs`, `LLama/Extensions/IContextParamsExtensions.cs`)
to marshal the fork layout byte-for-byte; `LLamaContextParams.Default()` P/Invokes the
fork's `llama_context_default_params()`, so defaults come from the fork correctly.
Rebuilt from source: `-p:SkipDownloadReleaseBinaries=true -p:GeneratePackageOnBuild=false`
(`LLama/bin/Release/net10.0/LLamaSharp.dll`).

### 11.3 Divergence #2 — no jinja in `llama_chat_apply_template` (worked around)

After the ABI fix the model generated, but **rambled past its answer into fabricated
dialogue** ("User: … Assistant: …", 500–680 chars/turn vs ~100 on the server). Two
independent causes (§11.4 is the primary one); this section covers the template one:

- The fork's `llama_chat_apply_template` (src/llama.cpp) has **no jinja parser** — it
  runs `llm_chat_detect_template` substring matching. Raon's GGUF jinja template
  contains `<|im_start|>` → detected as built-in **ChatML** → rendered **without** the
  `<think>\n` generation-prompt suffix the real template adds.
- Proof: turn-1 prompt = **33 tokens** (built-in ChatML) vs **35 tokens** (server bench
  `prompt_tokens`); a Python jinja2 render of the extracted template is **byte-identical**
  (231 chars) and tokenizes to exactly **35**. The fork's server defaults to
  `use_jinja = true` (common.h) and renders via its vendored `common/jinja/` engine —
  but that engine has **no C API** (C++ `common_chat_templates_*` symbols only, in
  `libllama-common.so`; P/Invoke would mean reproducing libstdc++ struct layouts — rejected).
- Spike fix: custom `IHistoryTransform` (`RaonChatTransform`) rendering Raon's
  **text-only** protocol directly: `<|im_start|>{role}\n{content}<|im_end|>\n` per
  message + `<|im_start|>assistant\n<think>\n` generation tail. Verified byte-identical
  to the jinja reference. **Never** use LLamaSharp's `DefaultHistoryTransform` (plain
  "User:/Assistant:" text) with a GGUF-template model — it degenerates into fabricated
  dialogue even before the EOS bug.
- Game-facing caveat: `ChatSession` stores assistant history as raw streamed text
  (think content included, markers stripped by the decoder unless
  `DecodeSpecialTokens`); llama-server instead re-renders history reasoning-aware
  (`preserve_reasoning`, enabled by default for this template). Decide think handling
  for the game's rolling window during scaffolding (strip vs faithful re-render).

### 11.4 Divergence #3 — InteractiveExecutor never stops on EOS (patched)

Token-level instrumentation (temporary logging in `LLamaInteractExecutor.InferInternal`)
showed the model **does** sample EOS (259202) promptly — at sampled positions 29/24/37
for turns 1/2/3, matching the server's 24/16/25 completions — but LLamaSharp's
InteractiveExecutor then **replaces EOS with a newline token and keeps generating**
(39 replacement events across 3 turns), which defeats `PostProcess`'s
`IsEndOfGeneration` stop check (the last embed is now a newline). Generation runs to
`MaxTokens`, fabricating both sides of the conversation. This is an upstream
LLamaSharp behaviour, not fork-specific.

Spike patch: keep the EOS token in `_embeds` so `PostProcess` stops at end-of-turn,
like llama-server. (Upstream's block also queues antiprompts on EOS; unused here.)

### 11.5 Sampling alignment

`DefaultSamplingPipeline` defaults differ from the server bench in ways that matter:
`PresencePenalty 0` (server: **1.5** — KRAFTON's recommended general-chat setting),
`TopP 0.9` (server default 0.95), `MinP 0.1` (server default 0.05), random seed
(bench: 1234). Aligned the spike to `Temperature 0.1, PresencePenalty 1.5, Seed 1234,
TopP 0.95, MinP 0.05` (+ pipeline defaults TopK 40 / Repeat 1.0 / Freq 0.0 /
PenaltyCount 64 match the server). Chain order matches llama.cpp
(penalties → top-k → typical → top-p → min-p → temp → seeded dist).

### 11.6 Results — ✅ in-process works, CPU and Vulkan

Same 3 turns as §4.3/§10.4, thinking enabled (model card: "designed for thinking
mode; disabling it is not recommended"):

| Run | Turn latency | Output |
|---|---|---|
| CPU (8 threads) | 1.3–1.8 s/turn | coherent, in-character, ≤2 sentences / <30 words, stops at EOS |
| Vulkan1 Arc B580 (`Devices = ["Vulkan1"]`, `-ngl 99`) | **348–395 ms/turn** | same quality; **faster than the server bench** (440–750 ms — no HTTP overhead) |

Vulkan in-process: model buffer 1118 MiB on GPU, KV 27 MiB, recurrent state
(`llama_memory_recurrent`) 19.27 MiB on GPU; device picked by name via
`ModelParams.Devices` (LLamaSharp resolves through `ggml_backend_dev_*`).
Template: 35-token turn-1 prompt, byte-identical to the jinja reference on both runs.

### 11.7 Verdict & decision

**Decision (user, 2026-12-20): in-process patched LLamaSharp primary, sidecar
`llama-server` as automatic runtime fallback** (if in-process init fails on a user
machine, the game spawns the sidecar and switches to the HTTP path). In-process is
viable with a patched LLamaSharp build carrying exactly three changes: (1)
`llama_context_params` fork layout, (2) EOS stop behaviour, (3) custom Raon history
transform (game code, not a library patch). Maintenance cost: we ship a privately
built/vendored `LLamaSharp` and must re-apply patches on every upgrade — the three
edits are documented in §11.2–§11.4 and must live in-repo with a rebuild note.

### 11.8 Caveats carried into scaffolding

- **1080 Ti-class GPUs**: MLA layers need flash-attention off (`-fa off` on the server;
  in-process equivalent = the fork's `flash_attn_type` context param — wire it through
  patched `IContextParams` if/when that hardware matters).
- **Warmup**: first Vulkan request pays ~5.5 s JIT/compile (§10.5) → dummy generation
  during the loading screen.
- **Think handling in history**: decide strip-vs-preserve for the rolling window (§11.3).
- **Never run inference on the render/update thread** (§7); `ChatAsync` streaming maps
  cleanly onto a background task + channel.

### 11.9 Artifacts (in `/tmp`, throwaway)

- Patched LLamaSharp source: `/tmp/opencode/raon-spike/llamasharp-src/` (edits in
  `LLama/Native/LLamaContextParams.cs`, `LLama/Extensions/IContextParamsExtensions.cs`,
  `LLama/LLamaInteractExecutor.cs`); built DLL: `LLama/bin/Release/net10.0/LLamaSharp.dll`
- Spike app: `/tmp/opencode/raon-spike/dotnet/LLamaSharpSpike/` (`dotnet run -- gpu`
  for the Vulkan run; needs `LD_LIBRARY_PATH=<fork build>/bin`)
- Logs: `/tmp/opencode/raon-spike/llamasharp-spike{,2..5,gpu}.log`,
  `jinja-prompt.txt` (Python jinja2 reference render), `spike-prompt.txt`