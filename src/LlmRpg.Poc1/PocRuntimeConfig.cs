using LlmRpg.Inference;

namespace LlmRpg.Poc1;

// T6.3 — PocRuntimeConfig: the Poc1 harness's 1:1 mirror of
// src/LlmRpg.Game/RaonRuntimeConfig.cs (the LLMRPG_* env contract — reuse
// map §4). Same env names, same XDG data-dir resolution, same native-lib
// resolution order (beside-binary → dev data dir), same defaults — with TWO
// intentional deviations, both Chronicler-specific (documented below;
// orchestrator clarification 2's "no behavioral divergence" holds for
// everything else).
//
// Why a mirror instead of a reference: Poc1 references only LlmRpg.Core +
// LlmRpg.Inference (LlmRpg.Game is a MonoGame app project); the Game-side
// file stays the contract's source of truth. One Poc1-specific note: the
// Game build's CopyRaonNative target copies libllama.so beside the GAME
// binary only, so Poc1's beside-binary probe never hits and resolution
// falls through to the dev data dir — the probe itself is mirrored
// unchanged (1:1).
//
// Env contract (RaonRuntimeConfig's doc table, verbatim):
//   LLMRPG_MODEL           Raon-1 nano GGUF path.
//   LLMRPG_NATIVE          Fork libllama path (in-process backend).
//   LLMRPG_SERVER          Sidecar llama-server path.
//   LLMRPG_BACKEND         auto | inprocess | sidecar | canned (default auto).
//   LLMRPG_GPU             GPU layer count: 0 = CPU, 99 = all (default 0).
//   LLMRPG_VULKAN_DEVICE   Vulkan device name to pin (e.g. Vulkan1).
//   LLMRPG_THREADS         CPU thread count (default 8; 0 = LLamaSharp default).
internal static class PocRuntimeConfig
{
    /// <summary>
    /// The Chronicler's output token cap — ONE intentional deviation from
    /// the 1:1 mirror (reported per the card's definition-of-done). The
    /// Game path leaves <see cref="RaonOptions.MaxTokens"/> at its 160
    /// default (session-1-tuned for SHORT NPC dialogue replies), but that
    /// cap INCLUDES the thinking block (RaonOptions doc), and the Chronicler
    /// must emit a full JSON action array after its thinking: at 160 the
    /// reply truncates to nothing (empirically on this machine: "[engine]
    /// empty reply from 'chronicler' — canned lines", ~15 s of decoding
    /// wasted); at 1024 the model emits a valid JSON action array (verified,
    /// ~55 s per call on CPU). The cap is per-reply and only the chronicler
    /// path reads it — the Game/dialogue path keeps the 160 default.
    /// </summary>
    private const int ChroniclerOutputTokenCap = 1024;

    /// <summary>
    /// The Chronicler session's context window — the SECOND intentional
    /// deviation (reported per the card's definition-of-done). The Game
    /// path's 4096 default (RaonOptions.ContextSize, session-1-tuned for
    /// short NPC dialogue) is too small for the chronicler's ONE
    /// accumulating session per campaign (T6.3): the persona prompt
    /// (~1.3K tokens) plus up to arcLength thinking-heavy JSON replies
    /// (each up to the 1024 cap) plus repair turns overflows it —
    /// empirically on this machine, a seed-1 5-quest run hit
    /// ContextOverflowException on the final call at 4096 (the engine then
    /// degraded to canned lines → stub fallback). The GGUF trains
    /// raon1nano.context_length = 262144, so 16384 stays far inside the
    /// trained range (no RoPE extrapolation, no quality loss) and covers
    /// the worst case — an 8-quest arc plus one repair turn (~10-11K
    /// tokens) — with ~1.6× headroom. KV-cache cost ≈ 52 KB/token ×
    /// 16384 ≈ 0.9 GB (the model is 24 blocks with slim GQA KV heads) —
    /// acceptable for the POC harness on CPU.
    /// </summary>
    private const int ChroniclerContextSize = 16384;

    public static RaonOptions Build()
    {
        var gpu = EnvInt("LLMRPG_GPU") ?? 0;
        return new RaonOptions
        {
            ModelPath = ResolveModelPath(),
            NativeLibraryPath = ResolveNativeLibraryPath(),
            SidecarServerPath = ResolveSidecarPath(),
            BackendMode = ResolveBackendMode(),
            GpuLayerCount = gpu,
            VulkanDeviceName = Env("LLMRPG_VULKAN_DEVICE"),
            Threads = EnvInt("LLMRPG_THREADS") ?? 8,
            MaxTokens = ChroniclerOutputTokenCap, // documented deviation (see above)
            ContextSize = ChroniclerContextSize,   // documented deviation (see above)
            Log = msg => Console.WriteLine(msg),
        };
    }

    private static RaonBackendMode ResolveBackendMode() => Env("LLMRPG_BACKEND")?.ToLowerInvariant() switch
    {
        "inprocess" => RaonBackendMode.InProcessOnly,
        "sidecar" => RaonBackendMode.SidecarOnly,
        "canned" => RaonBackendMode.CannedOnly,
        _ => RaonBackendMode.Auto,
    };

    private static string ResolveModelPath() =>
        Env("LLMRPG_MODEL")
        ?? Path.Combine(GameDataDir, "models", "raon-1-nano-Q4_K_M.gguf");

    private static string? ResolveNativeLibraryPath()
    {
        // Prefer the copy next to the binary; fall back to the dev data dir.
        // (Poc1 ships no native copy beside its binary — the Game build's
        // CopyRaonNative target is game-only — so the dev dir is the usual hit.)
        var beside = Path.Combine(AppContext.BaseDirectory, "libllama.so");
        if (File.Exists(beside))
        {
            return beside;
        }
        var dev = Path.Combine(NativeDir, "libllama.so");
        return File.Exists(dev) ? dev : null;
    }

    private static string? ResolveSidecarPath()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "llama-server");
        if (File.Exists(beside))
        {
            return beside;
        }
        var dev = Path.Combine(NativeDir, "llama-server");
        return File.Exists(dev) ? dev : null;
    }

    private static string DataDir =>
        Environment.GetEnvironmentVariable("XDG_DATA_HOME")
        is { Length: > 0 } xdg
            ? xdg
            : Path.Combine(
                Environment.GetEnvironmentVariable("HOME") ?? "/root",
                ".local", "share");

    /// <summary>This game's stable data root: <c>$XDG_DATA_HOME/llm-rpg</c>
    /// (README "Dev machine setup" — holds <c>models/</c> and
    /// <c>raon-native/</c>).</summary>
    private static string GameDataDir => Path.Combine(DataDir, "llm-rpg");

    private static string NativeDir => Path.Combine(GameDataDir, "raon-native", "linux-x64");

    private static string? Env(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static int? EnvInt(string name) =>
        int.TryParse(Env(name), out var value) ? value : null;
}
