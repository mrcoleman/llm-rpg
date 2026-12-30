namespace LlmRpg.Inference;

/// <summary>
/// Which inference backend <see cref="RaonDialogueEngine"/> should use.
/// </summary>
public enum RaonBackendMode
{
    /// <summary>In-process LLamaSharp first; on init failure fall back to the
    /// sidecar <c>llama-server</c>; if that also fails, serve canned lines.</summary>
    Auto = 0,

    /// <summary>In-process only — fail (canned lines) if it cannot initialize.</summary>
    InProcessOnly = 1,

    /// <summary>Sidecar <c>llama-server</c> only.</summary>
    SidecarOnly = 2,

    /// <summary>No model at all — canned lines only (offline/dev mode).</summary>
    CannedOnly = 3,
}

/// <summary>
/// Runtime configuration for the Raon-1 nano dialogue engine.
/// Defaults are the settings proven in the session-1 spikes
/// (docs/research/session1.md §10.4, §11): KRAFTON-recommended general-chat
/// sampling (temperature 0.1, presence penalty 1.5), seed 1234, server-default
/// top-p/min-p, 160-token output cap (cap includes the thinking block).
/// The GAME path (<c>RaonRuntimeConfig.Build</c>) applies §13.1's baseline on
/// top: temperature 0.2, per-mode caps through <see cref="RaonTurnOptions"/>
/// (M8: 512 dialog UNIFIED across topics — the D12 256-dialog ceiling is
/// superseded — / 512 chronicler, all think-inclusive) and
/// per-turn seeds (<see cref="DeriveTurnSeed"/>); the direct-option harness
/// and spike keep the defaults below (D12).
/// </summary>
public sealed class RaonOptions
{
    // ---- Model & native libraries (in-process) ----

    /// <summary>Path to the Raon-1 nano GGUF (e.g. raon-1-nano-Q4_K_M.gguf).</summary>
    public string ModelPath { get; init; } = "";

    /// <summary>
    /// Path to the KRAFTON llama.cpp fork's <c>libllama.so</c> (Linux) /
    /// <c>llama.dll</c> (Windows). Required for the in-process backend — the
    /// stock LLamaSharp binaries do not support the <c>raon1nano</c> arch.
    /// Its <c>DT_NEEDED</c> ggml libs must resolve (same directory + $ORIGIN
    /// rpath, or LD_LIBRARY_PATH on Linux).
    /// </summary>
    public string? NativeLibraryPath { get; init; }

    /// <summary>
    /// Context window for both backends (owner directive: at least 32k so
    /// the sidecar has room for the system prompt, the richer story/dialogue
    /// context and the rolling history; 4k was not enough). The model's
    /// published context length is 262144, so 32768 stays well inside it.
    /// </summary>
    public int ContextSize { get; init; } = 32768;

    /// <summary>CPU threads for the in-process backend (0 = LLamaSharp default).</summary>
    public int Threads { get; init; } = 8;

    /// <summary>Layers to offload to GPU: 0 = CPU only, 99 = all layers.</summary>
    public int GpuLayerCount { get; init; } = 0;

    /// <summary>
    /// Vulkan device name to pin (e.g. <c>"Vulkan1"</c>). Null = llama.cpp's
    /// default device choice. Enumerate with the fork's tools or
    /// <c>ModelParams.Devices</c> resolution logs.
    /// </summary>
    public string? VulkanDeviceName { get; init; }

    // ---- Sampling (KRAFTON recommended general-chat settings) ----

    public float Temperature { get; init; } = 0.1f;
    public float PresencePenalty { get; init; } = 1.5f;
    public uint Seed { get; init; } = 1234;
    public float TopP { get; init; } = 0.95f;
    public float MinP { get; init; } = 0.05f;

    /// <summary>
    /// §13.1's per-turn seed derivation for the action-protocol dialog path:
    /// when true, <see cref="RaonDialogueEngine.RequestAsync"/> passes a seed
    /// derived from the campaign seed + turn index on every turn (the repair
    /// retry still bumps it +1 inside <see cref="RaonActionEngine"/>), instead
    /// of leaving <see cref="RaonTurnOptions.Seed"/> null to fall back to
    /// <see cref="Seed"/>. The GAME path
    /// (<c>RaonRuntimeConfig.Build</c>) sets this true; the default stays
    /// false so the direct-option harness/spike keep the D12 null-seed
    /// contract (their goldens pin it — <see cref="Temperature"/>'s 0.1
    /// default split is the same pattern).
    /// </summary>
    public bool DeriveTurnSeed { get; init; } = false;

    /// <summary>Output token cap per reply — includes the thinking block
    /// (model card: max_new_tokens covers thinking + answer).</summary>
    public int MaxTokens { get; init; } = 160;

    // ---- Constrained decoding ----

    /// <summary>
    /// Optional GBNF grammar constraining every reply (e.g.
    /// <see cref="ActionGrammar"/> for the action protocol). Null =
    /// unconstrained — the spike harness keeps its prose behavior.
    /// In-process: the sampling pipeline's grammar handle; sidecar: the
    /// <c>--grammar</c> launch flag (the server is game-dedicated, so one
    /// global grammar is fine).
    /// </summary>
    public GrammarSpec? Grammar { get; init; }

    /// <summary>
    /// Reasoning budget in tokens — maps to the fork server's
    /// <c>--reasoning-budget N</c> (caps the think block per generation).
    /// §13.1 pins thinking ON (a required feature of Raon-1 nano — no mode
    /// disables it), so this is a BUDGET, not a disable; the per-request
    /// output cap (M8: the unified 512 dialog cap — D12) still includes
    /// reasoning + answer. Null = the server default (unrestricted) =
    /// byte-identical behavior without the knob. The FLAG is SIDECAR-ONLY
    /// (the in-process backend has no server to pass it to) — but M8
    /// (D-M8-1) closed the in-process think-cap gap in the GRAMMAR:
    /// <see cref="ActionGrammar.ThinkBudgetChars"/>'s bounded think-body
    /// chain caps + force-closes thinking on BOTH backends, so this token
    /// budget remains the sidecar's token-exact safety net (the grammar's
    /// char budget usually binds first — the identical
    /// <see cref="ActionGrammar.ThinkBudgetMessage"/> rides both paths).
    /// When <see cref="Grammar"/> is set, the sidecar backend does NOT pass
    /// this flag: its forced special end-of-thinking token conflicts with
    /// the grammar sampler; the grammar's own think budget handles the cap.
    /// </summary>
    public int? ReasoningBudget { get; init; }

    // ---- Conversation shaping ----

    /// <summary>
    /// Rolling context window: max user/assistant pairs kept per NPC for the
    /// sidecar backend (which re-sends full history per request). The
    /// in-process backend is stateful (KV/recurrent state accumulates); its
    /// effective window is the context size, with LLamaSharp's overflow
    /// handling as the backstop.
    /// </summary>
    public int MaxHistoryTurns { get; init; } = 8;

    // ---- Backend selection & sidecar ----

    public RaonBackendMode BackendMode { get; init; } = RaonBackendMode.Auto;

    /// <summary>Path to the sidecar <c>llama-server</c> binary (KRAFTON fork
    /// build). Required for SidecarOnly/Auto fallback.</summary>
    public string? SidecarServerPath { get; init; }

    /// <summary>Loopback port for the sidecar server.</summary>
    public int SidecarPort { get; init; } = 8123;

    /// <summary>How long to wait for the sidecar's /health to return 200
    /// (the HTTP port opens before the model finishes loading; requests during
    /// load get 503 — session1.md §10.5).</summary>
    public int SidecarReadyTimeoutSeconds { get; init; } = 180;

    /// <summary>Optional diagnostic log sink (engine init/fallback events).</summary>
    public Action<string>? Log { get; init; }

    /// <summary>
    /// Returns a copy of these options with a different GPU layer count
    /// (0 = CPU only) — used for automatic CPU fallback when GPU context
    /// creation fails or the sidecar crashes under VRAM pressure.
    /// </summary>
    public RaonOptions WithGpuLayerCount(int gpuLayerCount) => Clone(gpuLayerCount, VulkanDeviceName);

    /// <summary>Returns a copy of these options pinned to a specific Vulkan device (or null for the default).</summary>
    public RaonOptions WithVulkanDevice(string? vulkanDeviceName) => Clone(GpuLayerCount, vulkanDeviceName);

    private RaonOptions Clone(int gpuLayerCount, string? vulkanDeviceName) => new()
    {
        ModelPath = ModelPath,
        NativeLibraryPath = NativeLibraryPath,
        ContextSize = ContextSize,
        Threads = Threads,
        GpuLayerCount = gpuLayerCount,
        VulkanDeviceName = vulkanDeviceName,
        Temperature = Temperature,
        PresencePenalty = PresencePenalty,
        Seed = Seed,
        TopP = TopP,
        MinP = MinP,
        DeriveTurnSeed = DeriveTurnSeed,
        MaxTokens = MaxTokens,
        Grammar = Grammar,
        ReasoningBudget = ReasoningBudget,
        MaxHistoryTurns = MaxHistoryTurns,
        BackendMode = BackendMode,
        SidecarServerPath = SidecarServerPath,
        SidecarPort = SidecarPort,
        SidecarReadyTimeoutSeconds = SidecarReadyTimeoutSeconds,
        Log = Log,
    };
}