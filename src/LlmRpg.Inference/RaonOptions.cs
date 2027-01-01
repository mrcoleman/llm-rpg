using LlmRpg.Core.Settings;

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
/// Runtime configuration for the dialogue engine. Defaults are the
/// session-1 spike settings (temperature 0.1, presence penalty 1.5, seed
/// 1234, 160-token cap including the thinking block); the game path
/// (<c>RaonRuntimeConfig.Build</c>) overrides sampling, caps (512,
/// think-inclusive) and per-turn seeds.
/// </summary>
public sealed class RaonOptions
{
    /// <summary>Path to the model GGUF.</summary>
    public string ModelPath { get; init; } = "";

    /// <summary>
    /// Custom llama.cpp native library (<c>libllama.so</c>/<c>llama.dll</c>),
    /// e.g. the KRAFTON fork for the <c>raon1nano</c> arch; null uses the
    /// NuGet package's mainline natives. Its <c>DT_NEEDED</c> ggml libs must
    /// resolve (same directory + $ORIGIN rpath, or LD_LIBRARY_PATH).
    /// </summary>
    public string? NativeLibraryPath { get; init; }

    /// <summary>
    /// Context window for both backends. 32768 leaves room for the system
    /// prompt, story/dialogue context and rolling history (4k was not
    /// enough) while staying well inside the model's 262144 limit.
    /// </summary>
    public int ContextSize { get; init; } = 32768;

    /// <summary>CPU threads for the in-process backend (0 = LLamaSharp default).</summary>
    public int Threads { get; init; } = 8;

    /// <summary>Layers to offload to GPU: 0 = CPU only, 99 = all layers.</summary>
    public int GpuLayerCount { get; init; } = 0;

    /// <summary>
    /// Inference backend family for the in-process native load
    /// (<c>vulkan</c> default, <c>cuda12</c>, <c>cuda13</c> or
    /// <c>cpu</c>). Resolved by <c>RaonRuntimeConfig.Build</c> from
    /// <c>LLMRPG_INFERENCE_TYPE</c> &gt; session override &gt; persisted
    /// <c>GameSettings.InferenceType</c>; applied once per process in
    /// <c>InProcessRaonBackend.EnsureNativeLibraryConfigured</c>. Ignored
    /// for the sidecar/canned backends and when
    /// <see cref="NativeLibraryPath"/> is set.
    /// </summary>
    public InferenceType InferenceType { get; init; } = InferenceTypes.Default;

    /// <summary>
    /// Device name to pin (e.g. <c>"Vulkan1"</c> for Vulkan, <c>"CUDA0"</c>
    /// for CUDA); null = llama.cpp default. Historically named for the
    /// Vulkan pin (the only persisted pin); CUDA attempts are enumerated
    /// per device by <c>InProcessRaonBackend.BuildAttempts</c> instead.
    /// </summary>
    public string? VulkanDeviceName { get; init; }

    public float Temperature { get; init; } = 0.1f;
    public float PresencePenalty { get; init; } = 1.5f;
    public uint Seed { get; init; } = 1234;
    public float TopP { get; init; } = 0.95f;
    public float MinP { get; init; } = 0.05f;

    /// <summary>
    /// Derive a per-turn seed (campaign seed + turn index) for dialog turns
    /// instead of falling back to <see cref="Seed"/>. The game path sets
    /// this true; the default preserves the harness's null-seed contract.
    /// </summary>
    public bool DeriveTurnSeed { get; init; } = false;

    /// <summary>Output token cap per reply, including the thinking block.</summary>
    public int MaxTokens { get; init; } = 160;

    /// <summary>
    /// Optional GBNF grammar constraining every reply; null = unconstrained.
    /// In-process: the sampling pipeline's grammar handle; sidecar: the
    /// <c>--grammar</c> launch flag (the server is game-dedicated, so one
    /// global grammar is fine).
    /// </summary>
    public GrammarSpec? Grammar { get; init; }

    /// <summary>
    /// Reasoning budget in tokens, passed to the sidecar as
    /// <c>--reasoning-budget N</c>. Thinking stays on, so this caps the
    /// think block rather than disabling it; the per-request cap still
    /// includes reasoning + answer. Null = server default. Sidecar only,
    /// and not passed when <see cref="Grammar"/> is set — the server's
    /// forced end-of-thinking token conflicts with the grammar sampler,
    /// whose own think budget caps instead.
    /// </summary>
    public int? ReasoningBudget { get; init; }

    /// <summary>
    /// Max user/assistant pairs kept per NPC. The sidecar re-sends full
    /// history per request; the stateful in-process backend's effective
    /// window is the context size.
    /// </summary>
    public int MaxHistoryTurns { get; init; } = 8;

    public RaonBackendMode BackendMode { get; init; } = RaonBackendMode.Auto;

    /// <summary>Path to the sidecar <c>llama-server</c> binary. Required for SidecarOnly/Auto fallback.</summary>
    public string? SidecarServerPath { get; init; }

    /// <summary>Loopback port for the sidecar server.</summary>
    public int SidecarPort { get; init; } = 8123;

    /// <summary>
    /// Wait for the sidecar's /health to return 200. The HTTP port opens
    /// before the model finishes loading (requests during load get 503).
    /// </summary>
    public int SidecarReadyTimeoutSeconds { get; init; } = 180;

    /// <summary>Optional diagnostic log sink (engine init/fallback events).</summary>
    public Action<string>? Log { get; init; }

    /// <summary>Copy with a different GPU layer count (0 = CPU only), for CPU fallback on GPU failure.</summary>
    public RaonOptions WithGpuLayerCount(int gpuLayerCount) => Clone(gpuLayerCount, VulkanDeviceName);

    /// <summary>Copy pinned to a specific Vulkan device (or null for the default).</summary>
    public RaonOptions WithVulkanDevice(string? vulkanDeviceName) => Clone(GpuLayerCount, vulkanDeviceName);

    /// <summary>Copy pinned to a specific backend device (or null for the default).</summary>
    public RaonOptions WithDevice(string? deviceName) => Clone(GpuLayerCount, deviceName);

    private RaonOptions Clone(int gpuLayerCount, string? vulkanDeviceName) => new()
    {
        ModelPath = ModelPath,
        NativeLibraryPath = NativeLibraryPath,
        InferenceType = InferenceType,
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