# LLamaSharp GPU backends — research for inference-type selection

Date: 2026-12-31. Phase 1 research only — no game/inference code was changed
for this document. Verified against official NuGet flat-container metadata,
the SciSharp/LLamaSharp GitHub repository (master sources and
`.github/workflows/compile.yml`), llama.cpp docs/discussions, NVIDIA docs,
and the current `llm-rpg` source. Where a claim could not be verified from
an official source it is marked **Unknown** / **Open question**.

## Scope correction (owner, 2026-12-31)

The candidate set was corrected during this research. ROCm and SYCL are
**ruled out** — there is no official `LLamaSharp.Backend.ROCm` /
`LLamaSharp.Backend.SYCL` package at 1.1.2 (NuGet flat-container returns
404 for both; see §2). They are not presented as options below. Rationale:
AMD and Intel GPUs use Vulkan; Mac users use CPU.

The final inference-type set is exactly:

1. **CPU**
2. **CUDA 12**
3. **CUDA 13**
4. **Vulkan** (current default)

## Verdict (short)

| Option | Package at 1.1.2 | Exists? | Selectable at runtime from one build? |
|---|---|---|---|
| CPU | `LLamaSharp.Backend.Cpu` | Yes | Yes — `WithCuda(false).WithVulkan(false)` (CPU/AVX fallback). |
| CUDA 12 | `LLamaSharp.Backend.Cuda12` | Yes | **Only indirectly.** No public API pins "12"; the loader picks the CUDA major detected from the installed CUDA toolkit. |
| CUDA 13 | `LLamaSharp.Backend.Cuda13` | Yes | **Only indirectly** — same detection mechanism. `SkipCheck(true)` tries 13, then 12, then 11. |
| Vulkan | `LLamaSharp.Backend.Vulkan` | Yes | Yes — current code: `WithCuda(false).WithVulkan(true)`. |

**Headline finding:** all four meta-packages can be referenced in one build
(they stage disjoint native folders and all depend on the same
`LLamaSharp.Backend.Cpu` 1.1.2), and the native library is chosen once,
before the first LLamaSharp native call. **But LLamaSharp 1.1.2 has no
public "use CUDA 12" vs "use CUDA 13" switch.** A user-facing CUDA 12 / 13
picker therefore needs either (a) acceptance that the pick is a preference
resolved by toolkit detection, or (b) a custom
`INativeLibrarySelectingPolicy` spike in Phase 3. This is the top Phase 2/3
decision — see §4 and §9.

---

## 1. Current code grounding

### 1.1 Package reference (only Vulkan today)

`src/LlmRpg.Inference/LlmRpg.Inference.csproj` (net10.0):

```xml
<PackageReference Include="LLamaSharp" Version="1.1.2" />
<PackageReference Include="LLamaSharp.Backend.Vulkan" Version="1.1.2" />
```

No `Backend.Cpu` / `Backend.Cuda*` reference. The Vulkan meta-package
pulls in `LLamaSharp.Backend.Vulkan.Windows` and
`LLamaSharp.Backend.Vulkan.Linux` (`>= 1.1.2`), which stage
`LLamaSharpRuntimes/<rid>/native/vulkan/{libllama,libggml,libggml-base,
libggml-vulkan,libmtmd}.so` (verified in the local NuGet cache) and
depend on `LLamaSharp.Backend.Cpu >= 1.1.2` — so CPU/AVX natives are
already shipped as a fallback even though the CPU package is not directly
referenced.

### 1.2 Native-library configuration (once, process-global)

`src/LlmRpg.Inference/InProcessRaonBackend.cs`,
`EnsureNativeLibraryConfigured` (lines 120–146):

- Guarded by a static `_nativeConfigured` flag under a lock; retries reuse
  the loaded library.
- If `RaonOptions.NativeLibraryPath` (`LLMRPG_NATIVE`) is set:
  `NativeLibraryConfig.All.WithLibrary(path, null)` — bypasses all
  backend selection.
- Otherwise: `NativeLibraryConfig.All.WithCuda(false).WithVulkan(true)`.

This is the single plug-in point for a backend choice. Upstream,
`NativeApi`'s static constructor sets `LibraryHasLoaded = true` and makes
the first native call, so **any `NativeLibraryConfig` change after that
throws** (`ThrowIfLoaded`). The only `NativeApi` uses in the game are
inside `InProcessRaonBackend` (device enumeration, after config), and
`VulkanDeviceDiscovery` (`src/LlmRpg.Core/Settings/VulkanDeviceDiscovery.cs`)
uses the raw Vulkan loader (`libvulkan.so.1` / `vulkan-1.dll`) precisely so
the settings screen can enumerate devices without loading llama natives.
`RaonDialogueEngine` → `TryStartInProcessAsync` → `InitializeAsync` is the
first engine-construction path that touches LLamaSharp natives.

### 1.3 GPU layers / device pinning flow

- `RaonOptions` (`src/LlmRpg.Inference/RaonOptions.cs`): `GpuLayerCount`
  (0 = CPU, 99 = all), `VulkanDeviceName` (e.g. `"Vulkan1"`), plus
  `WithGpuLayerCount` / `WithVulkanDevice` clone helpers. `GpuLayerCount`
  maps to `ModelParams.GpuLayerCount`; the device name maps to
  `ModelParams.Devices.Add(...)` in `LoadModel`.
- `InProcessRaonBackend.BuildAttempts`: when `GpuLayerCount > 0` and no
  device is pinned, it enumerates devices via
  `NativeApi.ggml_backend_dev_*`, keeps only names starting with
  `"Vulkan"`, sorts by free VRAM, tries each individually, then falls
  back to `GpuLayerCount = 0`.
- `RaonRuntimeConfig.Build` (`src/LlmRpg.Game/RaonRuntimeConfig.cs`):
  precedence `LLMRPG_GPU` > session override > persisted
  `GameSettings.GpuLayers`; device precedence `LLMRPG_VULKAN_DEVICE` >
  session override > persisted `GameSettings.VulkanDevice`, normalized
  by `GameSettings.NormalizeVulkanDevice` (`"Vulkan<n>"` only).
- `GameSettings` (`src/LlmRpg.Core/Settings/GameSettings.cs`):
  persisted `gpu_layers` (0 or 99, else normalized to 99) and
  `vulkan_device`; `Normalize()` clears the pin on CPU-only.
- `SettingsScene` (`src/LlmRpg.Game/Scenes/SettingsScene.cs`): single
  panel, Display + Inference sections; GPU picker is CPU-only / Auto /
  one row per `VulkanDeviceDiscovery.Enumerate()` device. Save goes
  through `TownGame.TrySaveSettings`, which persists and stores session
  overrides (`BackendOverride`, `GpuOverride`, `VulkanDeviceOverride`)
  re-applied at the next `RaonRuntimeConfig.Build` (e.g.
  `CampaignLoadingScene`). There is no tab structure and no
  inference-type field today.
- Sidecar fallback (`SidecarRaonBackend`) passes `--ngl <GpuLayerCount>`
  and `--device <VulkanDeviceName>` to `llama-server`; a backend choice
  must decide whether the sidecar path is in scope for Phase 3 (it is a
  separate `llama-server` binary, not an LLamaSharp package).

---

## 2. Verified package inventory (NuGet, 2026-12-31)

Checked via `https://api.nuget.org/v3-flatcontainer/<id>/index.json`
and `.nuspec` documents. All four meta-packages exist at **1.1.2**,
matching the current `LLamaSharp 1.1.2` pin (published 2026-12-19).
"Latest" is therefore 1.1.2 for all four — no version skew to resolve.

| Inference type | Meta-package | RID sub-packages (each `>= 1.1.2`) | Depends on |
|---|---|---|---|
| CPU | `LLamaSharp.Backend.Cpu` | — (single package, all RIDs incl. `osx-arm64`/`osx-x64`, `linux-x64`, `win-x64`, musl) | — |
| CUDA 12 | `LLamaSharp.Backend.Cuda12` | `.Linux`, `.Windows` | `.Linux`/`.Windows` → `LLamaSharp.Backend.Cpu >= 1.1.2` |
| CUDA 13 | `LLamaSharp.Backend.Cuda13` | `.Linux`, `.Windows` | `.Linux`/`.Windows` → `LLamaSharp.Backend.Cpu >= 1.1.2` |
| Vulkan | `LLamaSharp.Backend.Vulkan` | `.Linux`, `.Windows` | `.Linux`/`.Windows` → `LLamaSharp.Backend.Cpu >= 1.1.2` |

Non-existent (404 on flat container, do not use): `LLamaSharp.Backend.Sycl`,
`LLamaSharp.Backend.ROCm`, `LLamaSharp.Backend.Hip`, `LLamaSharp.Backend.Cuda`
(no version suffix), `LLamaSharp.Backend.Metal`. The legacy
`LLamaSharp.Backend.OpenCL` exists only up to 0.13.0 (2024) and is not
compatible with 1.1.2.

Upstream README lists exactly these four backend packages (CPU, Cuda12,
Cuda13, Vulkan) for Windows/Linux/Mac. Sources:

- https://www.nuget.org/packages/LLamaSharp/1.1.2
- https://api.nuget.org/v3-flatcontainer/llamasharp.backend.cpu/index.json
- https://api.nuget.org/v3-flatcontainer/llamasharp.backend.cuda12/index.json
- https://api.nuget.org/v3-flatcontainer/llamasharp.backend.cuda13/index.json
- https://api.nuget.org/v3-flatcontainer/llamasharp.backend.vulkan/index.json
- https://github.com/SciSharp/LLamaSharp (README, "Get started")

---

## 3. CUDA 12 vs CUDA 13 — the distinction, verified

### 3.1 Separate packages, separate native libraries

Yes — fully separate. `Cuda12` and `Cuda13` are distinct meta-packages,
each with its own `.Linux`/`.Windows` RID packages, staging natives under
distinct folders:

- `runtimes/<os>/native/cuda12/` (e.g. `libllama.so`, `libggml-cuda.so`)
- `runtimes/<os>/native/cuda13/`

(`NativeLibraryWithCuda.GetCudaPath` builds exactly
`runtimes/{os}/native/cuda{cudaVersion}/{libPrefix}{name}{ext}`.)

### 3.2 Separate builds

`.github/workflows/compile.yml` (`compile-cublas` job) builds two matrix
entries against llama.cpp (`-DGGML_CUDA=ON`):

| | CUDA 12 build | CUDA 13 build |
|---|---|---|
| Toolkit used to build | **12.9.2** | **13.0.0** |
| `CMAKE_CUDA_ARCHITECTURES` | Explicit: `50-virtual;61-virtual;70-virtual;75-virtual;80-virtual;86-real;89-virtual` (comment: "trimmed arch set … 103/121a are covered by the CUDA 13 build") | None — llama.cpp defaults |
| Windows sub-packages | `nvcc, cudart, cublas, cublas_dev, nvml_dev, thrust, visual_studio_integration` | `nvcc, crt, nvvm, cudart, cublas, cublas_dev, nvml_dev, thrust, visual_studio_integration` |

So the CUDA 12 binary is a 12.9.2-compiled library with a trimmed
architecture set (incl. Pascal sm_50/sm_61, Volta, Turing, Ampere, Ada);
the CUDA 13 binary is a 13.0.0-compiled library using llama.cpp's default
architecture set. The exact compute-capability list for the CUDA 13 build
is **not stated in compile.yml** (it relies on llama.cpp defaults) —
**Unknown** from official sources consulted; do not assert one in UI copy
without a Phase 3 spike.

### 3.3 Runtime prerequisites

The CUDA packages do **not** ship the CUDA runtime. The maintainer
confirmed (discussion #1075): *"the dependency is cudart (the CUDA
runtime). We don't ship that as part of the CUDA nuget packages, so you
need to supply it yourself. The easiest way … is usually to install the
CUDA toolkit."*

- **CUDA 12 build:** CUDA 12.x toolkit (the build used 12.9.2). NVIDIA
  driver `>= 525` for CUDA 12.x in general; CUDA 12.9 specifically
  requires driver `>= 575.51.03` (Linux) / `>= 576.02` (Windows) per
  NVIDIA release notes. NVIDIA GPU required (CUDA is NVIDIA-only).
- **CUDA 13 build:** CUDA 13.x toolkit (build used 13.0.0). Driver
  `>= 580` (13.0.0: `>= 580.65.06` Linux). NVIDIA GPU required.

Sources:

- https://github.com/SciSharp/LLamaSharp/discussions/1075
- https://docs.nvidia.com/cuda/archive/13.0.0/cuda-toolkit-release-notes
- https://docs.nvidia.com/cuda/pdf/CUDA_Toolkit_Release_Notes.pdf
- https://raw.githubusercontent.com/SciSharp/LLamaSharp/master/.github/workflows/compile.yml

### 3.4 How LLamaSharp picks 12 vs 13 (detection, not a setting)

`SystemInfo.GetCudaMajorVersion()` (master source) reads the *installed
toolkit's* version, not the GPU/driver:

- Windows: `CUDA_PATH` → `<CUDA_PATH>/version.json`, `libcublas.version`.
- Linux: `CUDA_VERSION` env, else `/usr/local/cuda` (or
  `/usr/local/bin/cuda`) `version.json`, else `LD_LIBRARY_PATH` probing.

`NativeLibraryWithCuda.Prepare` then yields exactly one candidate:

- Detected major `12` → only `cuda12/`; detected `13` → only `cuda13/`.
- Detected major `-1` (no toolkit found) and `SkipCheck(false)` (the
  default) → **no CUDA candidate at all**; loading falls through to the
  AVX/CPU candidates.
- Detected `-1` and `SkipCheck(true)` → tries `cuda13/`, then `cuda12/`,
  then `cuda11/` in that order (unit tests:
  `NativeLibraryWithCudaTests` — "SkipCheckUnknownMajor…YieldsCuda13Then12Then11").

There is **no `WithCudaVersion` / `WithCuda12` / `WithCuda13` API** in
`NativeLibraryConfig` (only `WithCuda(bool)`, `WithVulkan(bool)`,
`WithLibrary`, `WithAvx`, `WithAutoFallback`, `SkipCheck`,
`WithSearchDirectory`, `WithSelectingPolicy`, `WithLogCallback`).
Sources:

- https://raw.githubusercontent.com/SciSharp/LLamaSharp/master/LLama/Native/Load/SystemInfo.cs
- https://raw.githubusercontent.com/SciSharp/LLamaSharp/master/LLama/Native/Load/NativeLibraryWithCuda.cs
- https://raw.githubusercontent.com/SciSharp/LLamaSharp/master/LLama/Native/Load/NativeLibraryConfig.cs

---

## 4. Runtime selection from a single build — feasibility

### 4.1 All four packages can coexist in one build

Yes, at the packaging level. The four meta-packages stage disjoint
`runtimes/<rid>/native/` subfolders (`avx*`, `cuda12`, `cuda13`,
`vulkan`, plus `osx-*`/`win-arm64`/`linux-arm64` CPU variants) and share
the single `LLamaSharp.Backend.Cpu 1.1.2` dependency. Nothing in the
nuspecs conflicts. **Unknown:** total published size / staging cost of
referencing all four (not measured in Phase 1; check in Phase 3).

### 4.2 One choice per process, before first native call

`DefaultNativeLibrarySelectingPolicy` yields candidates in priority
order: CUDA (if `WithCuda`), then Vulkan (if `WithVulkan`), then AVX/CPU
fallbacks (if `AllowFallback`, default true), then Mac/fallback. The
first candidate whose dependencies load wins. `TryLoadLibrary` sets
`LibraryHasLoaded = true` before trying candidates, and every
`NativeLibraryConfig` setter throws once loaded. Therefore:

- The inference type must be resolved **before** `InProcessRaonBackend`
  is constructed/started — i.e. at campaign creation / engine start,
  which is exactly where `CampaignLoadingScene` already builds options.
- Changing the type in Settings **cannot hot-swap** a running engine;
  it can only take effect on the next engine construction *in a fresh
  process* (or, at best, if no native call has happened yet in that
  process). Phase 2 UI must say so (restart / next campaign). This
  matches the existing session-override model in `TownGame`.

### 4.3 Mapping the four options onto the current API

| Pick | `NativeLibraryConfig.All` call | Result |
|---|---|---|
| CPU | `.WithCuda(false).WithVulkan(false)` | AVX/CPU candidates only (Mac fallback on macOS). `GpuLayerCount` should be 0. |
| Vulkan | `.WithCuda(false).WithVulkan(true)` | Current behavior. Requires a Vulkan loader + driver. |
| CUDA 12 | `.WithCuda(true).WithVulkan(false)` | Loads `cuda12/` **only if** the installed toolkit reports major 12; otherwise falls back to CPU (or, with `SkipCheck(true)`, prefers 13). |
| CUDA 13 | `.WithCuda(true).WithVulkan(false)` | Loads `cuda13/` **only if** the installed toolkit reports major 13; same caveat. |

**Consequence:** CUDA 12 and CUDA 13 are *not* distinguishable user
choices through the stock API. Two Phase 3 routes, both needing a spike:

1. **Detection-driven (simple, honest):** reference both packages, offer
   a single "CUDA" preference, and display the *detected* toolkit major
   (or "CUDA — toolkit not found, CPU fallback"). The owner's four
   options collapse to three effective ones; CUDA 12/13 in the UI would
   be aspirational labels, not guarantees. **Not recommended** if the
   owner wants a real 12-vs-13 choice.
2. **Custom selecting policy (real choice):** implement
   `INativeLibrarySelectingPolicy` (public, via
   `WithSelectingPolicy`) that yields only `cuda12/` or only `cuda13/`
   per the persisted setting, with `WithAutoFallback(false)`-style
   strictness or a controlled fallback. Risks: (a) forcing `cuda13/`
   on a machine with only CUDA 12 cudart (or vice versa) fails to load —
   the policy must then fall back gracefully (CPU/Vulkan) and log why;
   (b) this bypasses the toolkit detection that exists precisely to
   avoid mismatches; (c) untested upstream. **This is the recommended
   Phase 3 spike** if the four-option UI is a hard requirement.
   Do not ship it without a headless test on a CUDA machine.

`WithLibrary` (`LLMRPG_NATIVE`) remains an escape hatch and bypasses all
of the above.

### 4.4 Device pinning beyond Vulkan

`ModelParams.Devices` takes ggml backend device names. The current code
hard-codes the `"Vulkan"` prefix filter and `"Vulkan<n>"` normalization.
For CUDA, ggml names devices `CUDA<n>` (corroborated by llama.cpp
discussion data; **verify in the Phase 3 spike** — `NativeApi.
ggml_backend_dev_name` after a CUDA load). Phase 3 needs:

- A generalized `InferenceDeviceName` / `NormalizeDevice` (prefix per
  backend: `Vulkan`, `CUDA`, none for CPU) replacing
  `VulkanDeviceName`/`NormalizeVulkanDevice`/`VulkanDeviceDiscovery`.
- CUDA device enumeration without loading llama natives first (e.g.
  parse `nvidia-smi`, or probe the CUDA runtime) — **Unknown** best
  approach; the current `EnumerateVulkanDevices` runs *after* config
  and is Vulkan-specific.
- `GpuLayerCount` is backend-agnostic and already correct for all four.

---

## 5. Prerequisites summary

| | CPU | CUDA 12 | CUDA 13 | Vulkan |
|---|---|---|---|---|
| GPU vendor | Any / none | NVIDIA only | NVIDIA only | Any vendor with a Vulkan driver (NVIDIA, AMD, Intel) |
| OS | Windows, Linux, macOS | Windows, Linux (x64) | Windows, Linux (x64) | Windows, Linux (x64) |
| Runtime needed | None | CUDA 12.x toolkit (cudart/cublas) + driver `>= 575` (12.9) | CUDA 13.x toolkit + driver `>= 580` | Vulkan loader + vendor driver |
| LLamaSharp package | `Backend.Cpu` | `Backend.Cuda12` | `Backend.Cuda13` | `Backend.Vulkan` |
| `GpuLayerCount` | 0 | >0 (99 default) | >0 (99 default) | >0 (99 default) |

---

## 6. Mac

Per owner scope: Mac users use **CPU** — no Metal inference type in the
four options. Verified facts:

- `LLamaSharp.Backend.Cpu` is the only backend package covering macOS;
  `Backend.Cuda*` and `Backend.Vulkan` are Windows/Linux only
  (`.Windows`/`.Linux` sub-packages; no `.MacOS` variants).
- Upstream README describes the CPU package as "Pure CPU for Windows,
  Linux & Mac. Metal (GPU) support for Mac", and the package does ship
  `ggml-metal` natives for `osx-arm64` (seen in the local 1.1.2 cache);
  `NativeLibraryWithMacOrFallback` loads `ggml-metal` on `osx-arm64`.
  **Nuance for Phase 3:** picking "CPU" on macOS may still exercise
  Metal via the package's own fallback unless `GpuLayerCount = 0` and/or
  a custom policy forces CPU-only. The owner asked for CPU for Mac;
  whether that means "CPU package, Metal allowed by the package" or
  "strictly CPU-only" is an **open question** — do not silently assume.
- The game itself is MonoGame DesktopGL; nothing in this research
  assessed macOS build/run support for the game. **Unknown / out of
  scope.**

Sources: https://github.com/SciSharp/LLamaSharp (README),
https://raw.githubusercontent.com/SciSharp/LLamaSharp/master/LLama/Native/Load/NativeLibraryWithMacOrFallback.cs

---

## 7. Performance expectations (secondary sources, caveated)

No authoritative, reproducible CUDA-vs-Vulkan benchmark for the default
model (Gemma 4 E2B, Q4_0) at LLamaSharp 1.1.2 / llama.cpp `1579b025`
was found. Treat the following as directional only:

- **CUDA on NVIDIA** is generally the fastest path, especially prompt
  processing (prefill); token generation is often close to Vulkan.
  NVIDIA's forum comparison reports similar `tg` but lower `pp` for
  Vulkan; a secondary RTX comparison reports CUDA 11–56% faster prompt
  reads, with generation close. A llama.cpp issue reports a 0.8B model
  at ~293 tok/s CUDA vs ~30 tok/s Vulkan on an RTX 5060 (anomaly-prone,
  single report).
- **Vulkan** is the vendor-agnostic fallback and is competitive on
  decode on several cards, but prefill is usually weaker than CUDA.
- **CPU** is the slowest by a large margin but always works.

For this game (E2B-class, ~512-token replies, context 32768), prefill
of a long system/context prompt dominates perceived latency on the
chronicler path; decode dominates dialog turns. A Phase 3 benchmark on
the owner's hardware (llama-bench / headless harness, pp512 + tg128,
CUDA 12 vs CUDA 13 vs Vulkan vs CPU) is **required** before claiming a
speed win — Phase 1 did not run any benchmark.

Sources: https://forums.developer.nvidia.com/t/vulkan-as-alternative-backend-for-llama-cpp/363516,
https://hearthscale.com/blog/local-ai-nvidia-gpu,
https://github.com/ggml-org/llama.cpp/issues/21984,
https://github.com/ggml-org/llama.cpp/discussions/23109

---

## 8. Ruled out (brief, per owner correction)

- **ROCm (AMD):** llama.cpp has a HIP/ROCm backend (`-DGGML_HIP=ON`,
  per-`gfx*` targets, ROCm/HIP stack required), but there is **no**
  `LLamaSharp.Backend.ROCm` NuGet package — AMD users use Vulkan.
- **SYCL (Intel):** llama.cpp has a SYCL backend (Intel oneAPI
  DPC++/oneMKL/Level Zero required; Intel GPUs). LLamaSharp master
  gained only a `compile-sycl` CI job producing a `deps/sycl` folder
  (PR #1472, merged 2026-10-30); there is no `WithSycl` API, no
  selecting-policy entry, and no NuGet package at 1.1.2. Intel users
  use Vulkan. (SYCL upstream benchmarks were not re-evaluated for the
  four-option set.)

---

## 9. Recommendation for Phases 2 and 3

### Phase 2 (Settings tabs Video / Inference + persisted "inference type")

Feasible as a pure persistence/UI change:

1. Add an `inference_type` enum/string to `GameSettings` with values
   `cpu | cuda12 | cuda13 | vulkan` (default `vulkan`), normalized like
   `Language`/`GpuLayers`, persisted in `settings.json`.
2. Split `SettingsScene` into Video and Inference tabs (resolution +
   language vs backend/model/inference-type/GPU device), keeping the
   draft/Save/Cancel model and `TownGame.TrySaveSettings` session
   overrides. Carry a session `InferenceTypeOverride` alongside the
   existing backend/GPU overrides.
3. UI copy must state the take-effect rule: **applies on next engine
   start / process restart** (native library is process-global, §4.2).
   If CUDA is selected, show detected CUDA toolkit major when
   knowable, and warn when no CUDA toolkit is detected.
4. Generalize the GPU-device picker only as far as Phase 3 needs:
   CPU → no device; Vulkan → existing `VulkanDeviceDiscovery`; CUDA →
   device list from the Phase 3 spike (§4.4).

### Phase 3 (load via the selected backend at campaign creation)

1. Reference all four meta-packages (CPU, Cuda12, Cuda13, Vulkan) at
   1.1.2 in `LlmRpg.Inference.csproj`; measure publish size.
2. Thread the persisted inference type through
   `RaonRuntimeConfig.Build` → `RaonOptions` (replace/extend
   `VulkanDeviceName` with a backend-agnostic device field).
3. In `InProcessRaonBackend.EnsureNativeLibraryConfigured`, map the
   type to `NativeLibraryConfig.All` flags — **spike first** whether a
   custom `INativeLibrarySelectingPolicy` can force `cuda12/` vs
   `cuda13/` safely, with a tested fallback (CPU or Vulkan) and clear
   logging when the requested CUDA major's cudart is absent.
   Without the custom policy, CUDA 12/13 cannot be honored as distinct
   choices (§3.4) — escalate to the owner before building the picker
   around a guarantee the loader cannot make.
4. Generalize device enumeration/pinning (CUDA vs Vulkan prefixes,
   `ggml_backend_dev_name` verification).
5. Decide the sidecar scope: `llama-server` `--device` is
   backend-specific to the server binary; either leave sidecar on its
   current Vulkan-only path, or make it follow the inference type.
6. Headless tests: `SettingsTests`-style round-trip for the new field;
   a native-load spike on CUDA 12 and CUDA 13 machines (detection,
   forced policy, missing-cudart fallback); `llama-bench`-style
   pp/tg comparison for the default model before/after.

### Top risks / unknowns

1. **CUDA 12 vs 13 is detection-driven, not a public switch** — the
   single biggest Phase 3 risk; needs the custom-policy spike.
2. **One native load per process** — Settings changes cannot hot-swap;
   any design implying instant switching is wrong.
3. **CUDA requires the toolkit (cudart/cublas), not just a driver** —
   many NVIDIA users have a driver but no toolkit; those users will
   silently fall back to CPU unless the UI detects and reports it.
4. **CUDA 13 compute-capability coverage** is unstated in compile.yml
   (llama.cpp defaults) — verify before promising Pascal/Volta support
   on CUDA 13 (CUDA 12 build explicitly covers sm_50–sm_89).
5. **Mac "CPU" may still load Metal** via the CPU package's
   `osx-arm64` fallback — decide strictness explicitly.
6. **Publish size** of four backend packages is unmeasured.
7. **No E2B-specific CUDA/Vulkan benchmark** exists in this research;
   the performance motivation is plausible but unproven for this model.

## Sources

Official (preferred):

- NuGet flat container / nuspecs: `llamasharp.backend.{cpu,cuda12,cuda13,vulkan}[.linux|.windows]` at 1.1.2 (URLs in §2).
- https://github.com/SciSharp/LLamaSharp — README (backend list, llama.cpp commit `1579b025` for 1.1.2), `LLama/Native/Load/{NativeLibraryConfig,NativeLibraryWithCuda,NativeLibraryWithVulkan,NativeLibraryWithMacOrFallback,SystemInfo,DefaultNativeLibrarySelectingPolicy}.cs`, `.github/workflows/compile.yml`, `LLama.Unittest/NativeLibraryWithCudaTests.cs`, discussion #1075 (cudart prerequisite), issue #264 (runtime backend switching history).
- https://docs.nvidia.com/cuda/archive/13.0.0/cuda-toolkit-release-notes and CUDA compatibility notes (driver `>= 525` / `>= 580`).

Secondary / performance only:

- https://forums.developer.nvidia.com/t/vulkan-as-alternative-backend-for-llama-cpp/363516
- https://hearthscale.com/blog/local-ai-nvidia-gpu
- https://github.com/ggml-org/llama.cpp/issues/21984
- https://github.com/ggml-org/llama.cpp/discussions/23109
- https://github.com/ggml-org/llama.cpp/blob/master/docs/backend/SYCL.md (ruled-out SYCL context only)
