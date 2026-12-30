using LlmRpg.Inference;

namespace LlmRpg.Game;

/// <summary>
/// Resolves dialogue-runtime paths and modes from environment variables,
/// falling back to this machine's dev locations (the session-1 spike's stable
/// data dir: <c>$XDG_DATA_HOME/llm-rpg/</c> — see README "Dev machine setup").
/// M3 (D9): env-var configuration is the knob; a settings UI is deferred to
/// M7.
/// </summary>
/// <remarks>
/// <list type="table">
/// <listheader><term>Variable</term><description>Meaning</description></listheader>
/// <item><term>LLMRPG_MODEL</term><description>Raon-1 nano GGUF path.</description></item>
/// <item><term>LLMRPG_NATIVE</term><description>Fork libllama path (in-process backend).</description></item>
/// <item><term>LLMRPG_SERVER</term><description>Sidecar llama-server path.</description></item>
/// <item><term>LLMRPG_BACKEND</term><description>auto | inprocess | sidecar | canned (default auto).</description></item>
/// <item><term>LLMRPG_ARC</term><description>auto | chronicler | stub (default auto) — the D3 campaign-generation path: auto uses chronicler behind the loading screen unless the backend is canned (then the synchronous stub fast path), chronicler/stub force their path.</description></item>
/// <item><term>LLMRPG_GPU</term><description>GPU layer count: 0 = CPU, 99 = all (default 99 — Vulkan offload).</description></item>
/// <item><term>LLMRPG_THREADS</term><description>CPU thread count for the engine (default 8).</description></item>
/// <item><term>LLMRPG_VULKAN_DEVICE</term><description>Vulkan device name to pin (e.g. Vulkan1).</description></item>
/// <item><term>LLMRPG_CONTEXT</term><description>Context window in tokens for both backends (default 32768 — at least 32k for the story/dialogue context + rolling history).</description></item>
/// </list>
/// </remarks>
/// <summary>
/// D3 — the campaign-generation path chosen at the chronicle beat's Enter
/// (<see cref="RaonRuntimeConfig.ResolveArcMode"/> reads
/// <c>LLMRPG_ARC</c>): <see cref="Auto"/> runs the Chronicler behind the
/// loading screen unless the backend is canned (then the synchronous stub
/// fast path); <see cref="Chronicler"/> and <see cref="Stub"/> force their
/// path.
/// </summary>
internal enum ArcMode
{
    /// <summary>Stub fast path when <c>LLMRPG_BACKEND=canned</c>, else chronicler.</summary>
    Auto,

    /// <summary>Force the Chronicler path behind the loading screen.</summary>
    Chronicler,

    /// <summary>Force the synchronous M2 stub-arc fast path.</summary>
    Stub,
}

internal static class RaonRuntimeConfig
{
    // ==================================================================
    // Tunables — ONE constants block (D12/§13.1 sampling baseline).
    // ==================================================================

    /// <summary>
    /// The game path's sampling temperature (M8 story/dialogue depth: owner
    /// tuning — 0.2 was too low and collapsed different topics into the same
    /// wording; tried 0.4, now set to 0.6 for more varied, personality-rich
    /// conversations while the grammar keeps the action protocol coherent).
    /// <see cref="RaonOptions.Temperature"/>'s 0.1 default stays for the spike
    /// harness (the golden harness + POC build their OWN
    /// <see cref="RaonOptions"/> — they never call <see cref="Build"/>).
    /// </summary>
    private const float GameTemperature = 0.6f;

    /// <summary>
    /// The default context window for the game path (M8 story/dialogue
    /// depth: owner directive — at least 32k so the sidecar has room for the
    /// system prompt, the richer story/dialogue context, quest descriptions
    /// and the rolling history; 4k was not enough). 32768 matches the
    /// <see cref="RaonOptions.ContextSize"/> default; <c>LLMRPG_CONTEXT</c>
    /// overrides it if ever needed.
    /// </summary>
    private const int GameContextSize = 32768;

    /// <summary>
    /// The sidecar reasoning budget in tokens: 64 — the §20 gate-CLOSED value
    /// (T2.9; the golden harness's <c>--reasoning-budget 64</c> flag). §13.1
    /// keeps thinking ON, so this CAPS the think block — it never disables it.
    /// Without it the model sometimes leaves <c>&lt;/think&gt;</c> unclosed and
    /// the stripper emits nothing → an EMPTY reply → the per-turn canned
    /// fallback (observed in-game at the T4.2 playtest:
    /// <c>[actions] '…': empty reply — canned fallback.</c>). M8 (D-M8-1):
    /// the in-process think-cap gap this flag could not cover is now closed
    /// in the GRAMMAR (<see cref="ActionGrammar.ThinkBudgetChars"/>'s bounded
    /// think-body chain — both backends, no native hook); this sidecar flag
    /// remains the token-exact safety net (the grammar's char budget usually
    /// binds first; the identical
    /// <see cref="ActionGrammar.ThinkBudgetMessage"/> rides both paths).
    /// SidecarRaonBackend skips this launch flag whenever a grammar is set
    /// (the forced special end-of-thinking token conflicts with the grammar
    /// sampler), so the grammar's think-budget chain is the active cap.
    /// </summary>
    private const int SidecarReasoningBudget = 64;

    /// <summary>
    /// Builds the game path's <see cref="RaonOptions"/>: the <c>LLMRPG_*</c>
    /// env resolution (the table above — untouched) plus D12's sampling
    /// constant and the roster-gated action grammar. The golden harness +
    /// spike build their OWN options and keep prose — they never call this.
    /// </summary>
    /// <param name="rosterLoaded">
    /// True when the NPC roster resolved (TownGame passes
    /// <c>roster is not null</c>): the game path then constrains replies
    /// with <see cref="ActionGrammar.DialogArray"/> (§13.6 — the think-aware
    /// action array). The grammar is GAME-PATH-ONLY; an unresolved roster →
    /// null is harmless (dialog cannot run without registered profiles
    /// anyway — graceful degradation).
    /// </param>
    /// <returns>The options the host's engine is built with.</returns>
    public static RaonOptions Build(
        bool rosterLoaded,
        bool jsonGrammar = false,
        RaonBackendMode? backendOverride = null,
        int? gpuOverride = null,
        Action<string>? log = null)
    {
        var gpu = gpuOverride ?? EnvInt("LLMRPG_GPU") ?? 99;
        string modelPath = ResolveModelPath();
        bool isGemma = Path.GetFileName(modelPath)
            .Contains("gemma", StringComparison.OrdinalIgnoreCase);
        return new RaonOptions
        {
            ModelPath = modelPath,
            NativeLibraryPath = ResolveNativeLibraryPath(),
            SidecarServerPath = ResolveSidecarPath(),
            BackendMode = backendOverride ?? ResolveBackendMode(),
            GpuLayerCount = gpu,
            VulkanDeviceName = Env("LLMRPG_VULKAN_DEVICE"),
            Threads = EnvInt("LLMRPG_THREADS") ?? 8,
            ContextSize = EnvInt("LLMRPG_CONTEXT") ?? GameContextSize,
            Temperature = GameTemperature,
            DeriveTurnSeed = true, // §13.1: per-turn seed = campaign seed + turn index
            ReasoningBudget = SidecarReasoningBudget, // the gate-closed cap (the field doc)
            Grammar = jsonGrammar
                ? (isGemma ? ActionGrammar.JsonObjectNoThink : ActionGrammar.JsonObject)
                : rosterLoaded
                    ? (isGemma ? ActionGrammar.DialogArrayNoThink : ActionGrammar.DialogArray)
                    : null,
            Log = log ?? (msg => Console.WriteLine(msg)),
        };
    }

    /// <summary>
    /// D3 — resolves <c>LLMRPG_ARC</c>: null/empty or <c>auto</c> →
    /// <see cref="ArcMode.Auto"/>; <c>chronicler</c> → <see cref="ArcMode.Chronicler"/>;
    /// <c>stub</c> → <see cref="ArcMode.Stub"/> (case-insensitive); any other
    /// value logs and falls back to <see cref="ArcMode.Auto"/>.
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
    /// True when <c>LLMRPG_BACKEND=canned</c> — D3's <c>auto</c> rule picks
    /// the synchronous stub fast path then (no model can ever load).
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

    private static string ResolveModelPath()
    {
        if (Env("LLMRPG_MODEL") is { } explicitModel)
        {
            return explicitModel;
        }

        string modelsDir = Path.Combine(GameDataDir, "models");
        string gemma = Path.Combine(modelsDir, "gemma-4-E2B_q4_0-it.gguf");
        if (File.Exists(gemma))
        {
            return gemma;
        }

        return Path.Combine(modelsDir, "raon-1-nano-Q4_K_M.gguf");
    }

    private static string? ResolveNativeLibraryPath()
    {
        // The NuGet LLamaSharp.Backend.Vulkan package supplies mainline
        // llama.cpp natives automatically. Only an explicit LLMRPG_NATIVE
        // override loads a custom library (legacy fork path).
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
