using LlmRpg.Core.Settings;
using LlmRpg.Inference;

namespace LlmRpg.Game;

/// <summary>
/// Resolves dialogue-runtime paths and modes from environment variables,
/// falling back to <c>$XDG_DATA_HOME/llm-rpg/</c> (see README "Dev machine setup").
/// </summary>
/// <remarks>
/// <list type="table">
/// <listheader><term>Variable</term><description>Meaning</description></listheader>
/// <item><term>LLMRPG_MODEL</term><description>Raon-1 nano GGUF path.</description></item>
/// <item><term>LLMRPG_NATIVE</term><description>Fork libllama path (in-process backend).</description></item>
/// <item><term>LLMRPG_SERVER</term><description>Sidecar llama-server path.</description></item>
/// <item><term>LLMRPG_BACKEND</term><description>auto | inprocess | sidecar | canned (default auto).</description></item>
/// <item><term>LLMRPG_ARC</term><description>auto | chronicler | stub (default auto): auto uses the chronicler behind the loading screen unless the backend is canned (then the synchronous stub fast path); chronicler/stub force their path.</description></item>
/// <item><term>LLMRPG_GPU</term><description>GPU layer count: 0 = CPU, 99 = all (default 99 — Vulkan offload). Overrides the persisted <c>gpu_layers</c> setting.</description></item>
/// <item><term>LLMRPG_THREADS</term><description>CPU thread count for the engine (default 8).</description></item>
/// <item><term>LLMRPG_VULKAN_DEVICE</term><description>Vulkan device name to pin (e.g. Vulkan1). Overrides the persisted <c>vulkan_device</c> setting.</description></item>
/// <item><term>LLMRPG_INFERENCE_TYPE</term><description>vulkan | cuda12 | cuda13 | cpu — native backend for the in-process load. Overrides the session override and the persisted <c>inference_type</c> setting; unknown values log a warning and fall back to the next source. Takes effect on the next engine start / process restart (native library is process-global).</description></item>
/// <item><term>LLMRPG_CONTEXT</term><description>Context window in tokens for both backends (default 32768 — at least 32k for the story/dialogue context + rolling history).</description></item>
/// </list>
/// </remarks>
/// <summary>LLMRPG_ARC path: Auto (chronicler unless canned), Chronicler, or Stub.</summary>
internal enum ArcMode
{
    /// <summary>Stub fast path when <c>LLMRPG_BACKEND=canned</c>, else chronicler.</summary>
    Auto,

    /// <summary>Force the Chronicler path behind the loading screen.</summary>
    Chronicler,

    /// <summary>Force the synchronous stub-arc fast path.</summary>
    Stub,
}

internal static class RaonRuntimeConfig
{
    // Tunables.

    /// <summary>
    /// Sampling temperature: 0.7 (0.2 collapsed topics into identical
    /// wording; the grammar keeps the action protocol coherent). The 0.1
    /// default stays for harnesses that build their own RaonOptions.
    /// </summary>
    private const float GameTemperature = 0.7f;

    /// <summary>
    /// Default context window: 32768 (at least 32k for the system prompt,
    /// story/dialogue context, quest descriptions and rolling history;
    /// <c>LLMRPG_CONTEXT</c> overrides it).
    /// </summary>
    private const int GameContextSize = 32768;

    /// <summary>
    /// Sidecar reasoning budget (tokens): 64. Thinking stays ON, so this
    /// caps the think block instead of disabling it — an unclosed
    /// <c>&lt;/think&gt;</c> otherwise yields an empty reply and the canned
    /// fallback. The grammar's think-budget chain is the active cap; this
    /// flag is the token-exact safety net.
    /// </summary>
    private const int SidecarReasoningBudget = 64;

    /// <summary>
    /// Builds the game path's <see cref="RaonOptions"/> from the
    /// <c>LLMRPG_*</c> env vars, the sampling constant and the roster-gated
    /// action grammar.
    /// </summary>
    /// <param name="rosterLoaded">True when the NPC roster resolved; then replies are constrained with the think-aware <see cref="ActionGrammar.DialogArray"/> (unresolved → no grammar).</param>
    /// <param name="modelsDirectory">Optional <c>&lt;save-root&gt;/models</c> override; null falls back to the XDG data dir.</param>
    /// <param name="selectedModelFile">Persisted GGUF file name (<see cref="GameSettings.ModelFile"/>); ignored when <c>LLMRPG_MODEL</c> is set.</param>
    /// <param name="vulkanDeviceOverride">Session GPU pick (Settings → Save); wins over the persisted <c>vulkan_device</c> but not over <c>LLMRPG_VULKAN_DEVICE</c>.</param>
    /// <param name="selectedVulkanDevice">Persisted Vulkan device (<see cref="GameSettings.VulkanDevice"/>); ignored when <c>LLMRPG_VULKAN_DEVICE</c> is set.</param>
    /// <param name="selectedGpuLayers">Persisted layer count (<see cref="GameSettings.GpuLayers"/>); ignored when <c>LLMRPG_GPU</c> is set.</param>
    /// <param name="inferenceTypeOverride">Session inference-type pick (Settings → Save); wins over the persisted <c>inference_type</c> but not over <c>LLMRPG_INFERENCE_TYPE</c>.</param>
    /// <param name="selectedInferenceType">Persisted inference type (<see cref="GameSettings.InferenceType"/>); ignored when <c>LLMRPG_INFERENCE_TYPE</c> is set.</param>
    /// <returns>The options the host's engine is built with.</returns>
    /// <remarks>
    /// Precedence (highest first): <c>LLMRPG_BACKEND</c>/<c>LLMRPG_NATIVE</c>
    /// pick the transport/custom library and bypass native selection
    /// entirely (canned/sidecar never load LLamaSharp natives);
    /// <c>LLMRPG_INFERENCE_TYPE</c> &gt; session override &gt; persisted
    /// <c>inference_type</c> picks the in-process native family;
    /// <c>LLMRPG_GPU</c> &gt; session override &gt; persisted
    /// <c>gpu_layers</c> picks layers, except that a CPU inference type
    /// forces 0 layers; <c>LLMRPG_VULKAN_DEVICE</c> &gt; session override
    /// &gt; persisted <c>vulkan_device</c> pins a Vulkan device, and only
    /// for Vulkan with layers &gt; 0. The native candidate order (forced
    /// CUDA major → detected major → CPU/AVX) is resolved later, in
    /// <c>InProcessRaonBackend</c>, where the real toolkit/Vulkan
    /// detection is available.
    /// </remarks>
    public static RaonOptions Build(
        bool rosterLoaded,
        bool jsonGrammar = false,
        RaonBackendMode? backendOverride = null,
        int? gpuOverride = null,
        Action<string>? log = null,
        string? modelsDirectory = null,
        string? selectedModelFile = null,
        string? vulkanDeviceOverride = null,
        string? selectedVulkanDevice = null,
        int? selectedGpuLayers = null,
        InferenceType? inferenceTypeOverride = null,
        InferenceType? selectedInferenceType = null)
    {
        Action<string> effectiveLog = log ?? (msg => Console.WriteLine(msg));
        InferenceType inferenceType = ResolveInferenceType(inferenceTypeOverride, selectedInferenceType, effectiveLog);
        int gpu = gpuOverride ?? EnvInt("LLMRPG_GPU") ?? selectedGpuLayers ?? GameSettings.DefaultGpuLayers;
        // CPU inference has no GPU offload, whatever the layer sources say.
        if (inferenceType == InferenceType.Cpu)
        {
            gpu = GameSettings.GpuCpuOnly;
        }

        // The Vulkan device pin only applies to Vulkan with layers; CUDA
        // devices are enumerated by the backend, CPU has no device.
        string? device = inferenceType != InferenceType.Vulkan || gpu <= 0
            ? null
            : GameSettings.NormalizeVulkanDevice(
                Env("LLMRPG_VULKAN_DEVICE") ?? vulkanDeviceOverride ?? selectedVulkanDevice);
        string modelPath = ResolveModelPath(modelsDirectory, selectedModelFile);
        ModelChatFamily family = ModelChatFamilies.DetectFromPath(modelPath);
        bool noThink = ModelChatFamilies.UsesNoThinkProtocol(family);
        return new RaonOptions
        {
            ModelPath = modelPath,
            NativeLibraryPath = ResolveNativeLibraryPath(),
            SidecarServerPath = ResolveSidecarPath(),
            BackendMode = backendOverride ?? ResolveBackendMode(),
            InferenceType = inferenceType,
            GpuLayerCount = gpu,
            VulkanDeviceName = device,
            Threads = EnvInt("LLMRPG_THREADS") ?? 8,
            ContextSize = EnvInt("LLMRPG_CONTEXT") ?? GameContextSize,
            Temperature = GameTemperature,
            DeriveTurnSeed = true, // per-turn seed = campaign seed + turn index
            ReasoningBudget = SidecarReasoningBudget,
            Grammar = jsonGrammar
                ? (noThink ? ActionGrammar.JsonObjectNoThink : ActionGrammar.JsonObject)
                : rosterLoaded
                    ? (noThink ? ActionGrammar.DialogArrayNoThink : ActionGrammar.DialogArray)
                    : null,
            Log = effectiveLog,
        };
    }

    /// <summary>
    /// Resolves the inference type: <c>LLMRPG_INFERENCE_TYPE</c> (strict —
    /// an unknown value logs a warning and falls through, it must not
    /// silently become Vulkan), then the session override, then the
    /// persisted value, then the Vulkan default. Undefined enum values
    /// from callers normalize to Vulkan.
    /// </summary>
    private static InferenceType ResolveInferenceType(
        InferenceType? sessionOverride, InferenceType? persisted, Action<string> log)
    {
        if (Env("LLMRPG_INFERENCE_TYPE") is { } raw)
        {
            string normalized = raw.Trim().ToLowerInvariant()
                .Replace("-", string.Empty).Replace("_", string.Empty).Replace(" ", string.Empty);
            if (normalized is "vulkan" or "cuda12" or "cuda13" or "cpu")
            {
                return InferenceTypes.Parse(raw);
            }

            log($"[config] unknown LLMRPG_INFERENCE_TYPE '{raw}' — falling back to the session/persisted inference type.");
        }

        if (sessionOverride is { } session)
        {
            return InferenceTypes.Normalize(session);
        }

        if (persisted is { } stored)
        {
            return InferenceTypes.Normalize(stored);
        }

        return InferenceTypes.Default;
    }

    /// <summary>
    /// Resolves <c>LLMRPG_ARC</c> (case-insensitive): null/empty or
    /// <c>auto</c> → Auto; <c>chronicler</c> → Chronicler; <c>stub</c> → Stub;
    /// anything else logs and falls back to Auto.
    /// </summary>
    public static ArcMode ResolveArcMode()
    {
        string? raw = Env("LLMRPG_ARC");
        if (raw is null)
        {
            return ArcMode.Auto;
        }

        return raw.ToLowerInvariant() switch
        {
            "auto" => ArcMode.Auto,
            "chronicler" => ArcMode.Chronicler,
            "stub" => ArcMode.Stub,
            _ => UnknownArcMode(raw),
        };
    }

    /// <summary>
    /// True when <c>LLMRPG_BACKEND=canned</c> — the Auto rule then picks the
    /// synchronous stub fast path (no model can load).
    /// </summary>
    public static bool IsCannedBackend => ResolveBackendMode() == RaonBackendMode.CannedOnly;

    private static ArcMode UnknownArcMode(string raw)
    {
        Console.WriteLine($"[arc] unknown LLMRPG_ARC '{raw}' — using auto");
        return ArcMode.Auto;
    }

    private static RaonBackendMode ResolveBackendMode() => Env("LLMRPG_BACKEND")?.ToLowerInvariant() switch
    {
        "inprocess" => RaonBackendMode.InProcessOnly,
        "sidecar" => RaonBackendMode.SidecarOnly,
        "canned" => RaonBackendMode.CannedOnly,
        _ => RaonBackendMode.Auto,
    };

    /// <summary>
    /// Resolves the campaign-generation model path: the explicit
    /// <c>LLMRPG_MODEL</c> env override, otherwise the selected file in
    /// <paramref name="modelsDirectory"/> (default
    /// <c>$XDG_DATA_HOME/llm-rpg/models</c>), otherwise the default Gemma
    /// path (falling back to Raon when Gemma is absent).
    /// </summary>
    internal static string ResolveModelPath(string? modelsDirectory = null, string? selectedModelFile = null)
    {
        if (Env("LLMRPG_MODEL") is { } explicitModel)
        {
            return explicitModel;
        }

        string modelsDir = modelsDirectory ?? Path.Combine(GameDataDir, ModelCatalog.ModelsDirectoryName);
        return ModelCatalog.ResolvePath(modelsDir, selectedModelFile);
    }

    private static string? ResolveNativeLibraryPath()
    {
        // The NuGet LLamaSharp.Backend.Vulkan package supplies mainline
        // natives automatically; only an explicit LLMRPG_NATIVE override
        // loads a custom library.
        return Env("LLMRPG_NATIVE") is { } explicitNative && File.Exists(explicitNative)
            ? explicitNative
            : null;
    }

    private static string? ResolveSidecarPath()
    {
        if (Env("LLMRPG_SERVER") is { } explicitServer)
        {
            return File.Exists(explicitServer) ? explicitServer : null;
        }

        string fileName = OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server";
        string? beside = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(beside))
        {
            return beside;
        }

        string? dev = Path.Combine(NativeDir, fileName);
        return File.Exists(dev) ? dev : null;
    }

    private static string DataDir
    {
        get
        {
            if (Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg)
            {
                return xdg;
            }

            string? home = Environment.GetEnvironmentVariable("HOME");
            if (!string.IsNullOrEmpty(home))
            {
                return Path.Combine(home, ".local", "share");
            }

            if (OperatingSystem.IsWindows())
            {
                string localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA")
                    ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localAppData))
                {
                    return localAppData;
                }
            }

            return Path.Combine("/root", ".local", "share");
        }
    }

    /// <summary>This game's stable data root: <c>$XDG_DATA_HOME/llm-rpg</c>
    /// (README "Dev machine setup" — holds <c>models/</c> and
    /// <c>raon-native/</c>).</summary>
    private static string GameDataDir => Path.Combine(DataDir, "llm-rpg");

    private static string NativeDir => Path.Combine(
        GameDataDir,
        "raon-native",
        OperatingSystem.IsWindows() ? "win-x64" : "linux-x64");

    private static string? Env(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static int? EnvInt(string name) =>
        int.TryParse(Env(name), out var value) ? value : null;
}
