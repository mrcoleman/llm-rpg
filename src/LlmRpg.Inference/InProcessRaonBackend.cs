using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LLama;
using LLama.Abstractions;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;

namespace LlmRpg.Inference;

/// <summary>
/// In-process backend: mainline LLamaSharp 1.1.2 (NuGet) running the
/// mainline llama.cpp natives shipped by the <c>LLamaSharp.Backend.Vulkan</c>
/// package (an explicit <c>LLMRPG_NATIVE</c> custom library still loads a
/// legacy build, e.g. the KRAFTON fork). Default model: Gemma 4 E2B
/// (<c>Gemma4ChatTransform</c>); Raon-1 nano remains supported as the legacy
/// path (<c>RaonChatTransform</c>). The weights load
/// once; each session owns a FRESH <c>LLamaContext</c> (T2.10 fork a1 — clean
/// KV + clean recurrent state per session, so sessions never collide on a
/// shared context). Replies honor the request <c>history</c> per turn
/// (stateless-per-turn, sidecar parity): history[0] (the §13.3 system prompt)
/// + the rolling record + the player text are re-rendered fresh on every call,
/// and the session's context is reset first so the §13.7 repair retry
/// re-renders from history with no accumulation. Proven in the session-1
/// spike at 348–395 ms/turn on Vulkan (docs/research/session1.md §11).
/// </summary>
public sealed class InProcessRaonBackend : IRaonBackend
{
    private static readonly object NativeConfigLock = new();
    private static bool _nativeConfigured;

    private RaonOptions _options = new();
    private LLamaWeights? _weights;
    private ModelParams? _modelParams;
    private bool _disposed;

    public string Name => "in-process LLamaSharp (Vulkan)";

    public Task InitializeAsync(RaonOptions options, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        options = options ?? throw new ArgumentNullException(nameof(options));

        if (string.IsNullOrWhiteSpace(options.ModelPath))
        {
            throw new ArgumentException("ModelPath is required for the in-process backend.", nameof(options));
        }
        if (!File.Exists(options.ModelPath))
        {
            throw new FileNotFoundException("GGUF model not found.", options.ModelPath);
        }

        EnsureNativeLibraryConfigured(options);

        Exception? lastError = null;
        foreach (RaonOptions attempt in BuildAttempts(options))
        {
            try
            {
                LoadModel(attempt);
                _options = attempt;
                options.Log?.Invoke(
                    $"[in-process] model loaded; context creation validated (ctx={attempt.ContextSize}, " +
                    $"ngl={attempt.GpuLayerCount}{(string.IsNullOrWhiteSpace(attempt.VulkanDeviceName) ? "" : $", device={attempt.VulkanDeviceName}")}).");
                return Task.CompletedTask;
            }
            catch (Exception ex)
            {
                lastError = ex;
                options.Log?.Invoke(
                    $"[in-process] init attempt failed (device={attempt.VulkanDeviceName ?? "auto"}, " +
                    $"gpuLayers={attempt.GpuLayerCount}): {ex.GetType().Name}: {ex.Message}");
                CleanupWeights();
            }
        }

        throw lastError ?? new InvalidOperationException("In-process backend initialization failed.");
    }

    private void LoadModel(RaonOptions options)
    {
        var parameters = new ModelParams(options.ModelPath)
        {
            ContextSize = (uint)options.ContextSize,
            GpuLayerCount = options.GpuLayerCount,
        };
        if (options.Threads > 0)
        {
            parameters.Threads = options.Threads;
        }
        if (!string.IsNullOrWhiteSpace(options.VulkanDeviceName))
        {
            parameters.Devices.Add(options.VulkanDeviceName!);
        }

        // T2.10 fork a1: the params are REUSED for every session's context
        // (LLamaContext's construction is a pure conversion of the params —
        // verified against LLamaSharp's IContextParamsExtensions). Store them
        // for CreateSessionAsync once the probe context succeeds.
        LLamaWeights weights = LLamaWeights.LoadFromFile(parameters);
        try
        {
            // Load probe: sessions own their contexts (fork a1), so validate at
            // init that a context can be created against the loaded weights —
            // context-size/device errors surface HERE (the Auto fallback
            // chain's fail-fast), not per session. The probe is transient:
            // disposed immediately, no context is retained.
            using var probe = weights.CreateContext(parameters);
        }
        catch
        {
            weights.Dispose();
            throw;
        }

        _weights = weights;
        _modelParams = parameters;
    }

    private void CleanupWeights()
    {
        _weights?.Dispose();
        _weights = null;
        _modelParams = null;
    }

    private static void EnsureNativeLibraryConfigured(RaonOptions options)
    {
        lock (NativeConfigLock)
        {
            if (_nativeConfigured)
            {
                return;
            }

            // Must happen before ANY other LLamaSharp native call (NativeLibraryConfig
            // docs). Default: the NuGet LLamaSharp.Backend.Vulkan package (mainline
            // llama.cpp). An explicit NativeLibraryPath still loads a custom library
            // (text-only, mtmdPath null). Configuration can only be applied once per
            // process — CPU retries reuse the already-loaded native library.
            if (!string.IsNullOrWhiteSpace(options.NativeLibraryPath))
            {
                if (!File.Exists(options.NativeLibraryPath))
                {
                    throw new FileNotFoundException("Native llama library not found.", options.NativeLibraryPath);
                }
                NativeLibraryConfig.All.WithLibrary(options.NativeLibraryPath, null);
            }
            else
            {
                NativeLibraryConfig.All.WithCuda(false).WithVulkan(true);
            }

            _nativeConfigured = true;
        }
    }

    private static List<RaonOptions> BuildAttempts(RaonOptions options)
    {
        var attempts = new List<RaonOptions>();
        if (options.GpuLayerCount <= 0)
        {
            attempts.Add(options);
            return attempts;
        }

        if (!string.IsNullOrWhiteSpace(options.VulkanDeviceName))
        {
            attempts.Add(options);
        }
        else
        {
            // Multi-GPU machines (e.g. an integrated GPU + a discrete GPU that
            // is already full) can OOM when llama.cpp splits one model across
            // all devices. Try each Vulkan device individually first.
            List<string> devices = EnumerateVulkanDevices();
            if (devices.Count == 0)
            {
                attempts.Add(options);
            }
            else
            {
                foreach (string device in devices)
                {
                    attempts.Add(options.WithVulkanDevice(device));
                }
            }
        }

        // CPU fallback when every GPU attempt fails (VRAM pressure or no
        // usable GPU backend).
        attempts.Add(options.WithGpuLayerCount(0).WithVulkanDevice(null));
        return attempts;
    }

    [DllImport("ggml-base", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ggml_backend_dev_memory(IntPtr device, out nuint free, out nuint total);

    private static List<string> EnumerateVulkanDevices()
    {
        var devices = new List<(string Name, nuint Free)>();
        try
        {
            nuint count = NativeApi.ggml_backend_dev_count();
            for (nuint i = 0; i < count; i++)
            {
                IntPtr device = NativeApi.ggml_backend_dev_get(i);
                if (device == IntPtr.Zero)
                {
                    continue;
                }

                string? name = Marshal.PtrToStringUTF8(NativeApi.ggml_backend_dev_name(device));
                if (string.IsNullOrWhiteSpace(name)
                    || !name.StartsWith("Vulkan", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                nuint free = 0;
                try
                {
                    ggml_backend_dev_memory(device, out free, out _);
                }
                catch
                {
                    // Older/missing symbol: keep the device with an unknown
                    // free-memory score so it still participates.
                }

                devices.Add((name, free));
            }
        }
        catch
        {
            devices.Clear();
        }

        // Prefer the GPU with the most free VRAM — on multi-GPU systems this
        // avoids picking a device that is already nearly full.
        devices.Sort((a, b) => b.Free.CompareTo(a.Free));
        var result = new List<string>(devices.Count);
        foreach ((string name, _) in devices)
        {
            result.Add(name);
        }

        return result;
    }

    public Task<IRaonSession> CreateSessionAsync(NpcProfile npc, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(npc);
        if (_weights is null || _modelParams is null)
        {
            throw new InvalidOperationException("In-process backend is not initialized.");
        }

        // T2.10 fork a1: a FRESH context per session, on the shared weights.
        // A fresh context gives clean KV + clean recurrent state (Raon-1 nano
        // uses hybrid memory), so sessions never collide on a shared context
        // (the InvalidInputBatch bug — turns 2–50). The session OWNS the
        // context and disposes it (no native-handle leak across the many
        // fresh sessions per run).
        LLamaContext context = _weights.CreateContext(_modelParams);

        // The executor/ChatSession are created per ReplyAsync turn (the history
        // is honored per turn — stateless-per-turn, sidecar parity). The
        // session holds the context + the profile (the persona fallback for
        // history seeding).
        return Task.FromResult<IRaonSession>(new InProcessSession(npc.Name, context, npc));
    }

    public async IAsyncEnumerable<string> ReplyAsync(
        IRaonSession session,
        IReadOnlyList<ChatTurn> history,
        string playerText,
        RaonTurnOptions? turn = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (session is not InProcessSession holder)
        {
            throw new ArgumentException("Session was not created by this backend.", nameof(session));
        }
        ArgumentNullException.ThrowIfNull(history);
        cancellationToken.ThrowIfCancellationRequested();

        // Honor the request history (T2.10 — the §13.3 system prompt, the
        // rolling record and the §13.4 context now reach the in-process model,
        // matching the sidecar, which sends history verbatim). Reset the
        // session's context so THIS turn renders the FULL history fresh:
        // stateless-per-turn, no accumulation on top of a previous reply (the
        // §13.7 repair retry re-renders from history). MemoryClear resets BOTH
        // the attention KV and the recurrent state — Raon-1 nano uses hybrid
        // memory and the fork's llama_memory_hybrid::clear clears mem_attn +
        // mem_recr (verified against the fork), so the reset is complete.
        holder.Context.NativeHandle.MemoryClear();

        // Fresh executor + ChatSession per turn over the session-owned
        // context. A fresh InteractiveExecutor starts with IsPromptRun=true,
        // so the first ChatAsync renders the FULL history (RaonChatTransform →
        // ChatML + the <think>\n generation tail).
        bool isGemma = Path.GetFileName(_options.ModelPath)
            .Contains("gemma", StringComparison.OrdinalIgnoreCase);
        var executor = new InteractiveExecutor(holder.Context);
        var chat = new ChatSession(executor)
        {
            // LLamaSharp does not run the GGUF's jinja chat template; render
            // the model's protocol directly (Gemma 4 for the mainline path,
            // Raon ChatML as the legacy fallback).
            HistoryTransform = isGemma ? new Gemma4ChatTransform() : new RaonChatTransform(),
        };

        // Seed the rolling history: history[0] (the §13.3 System prompt) is
        // the session system message — it REPLACES npc.Persona (the pre-T2.10
        // behavior); history[1..] is the NPC's rolling record. playerText
        // (§13.4 context) is appended by ChatAsync as the final user turn.
        SeedHistory(chat, history, holder.Npc);

        if (isGemma)
        {
            // Gemma 4's answer is a JSON action array (or plain text); buffer
            // and strip turn/control tokens + any thought channel.
            var raw = new System.Text.StringBuilder();
            await foreach (var chunk in chat.ChatAsync(
                               new ChatHistory.Message(AuthorRole.User, playerText),
                               BuildInferenceParams(turn),
                               cancellationToken))
            {
                raw.Append(chunk);
            }
            string cleaned = Gemma4Output.Clean(raw.ToString());
            if (cleaned.Length > 0)
            {
                yield return cleaned;
            }
            yield break;
        }

        // DecodeSpecialTokens=true makes control tokens visible as text so the
        // stripper can split the thinking block; the stripper removes all
        // control-token text (including the EOS token's <|im_end|>). §13.1
        // keeps thinking ON with backend-side stripping.
        var stripper = new ThinkStripper();
        await foreach (var chunk in chat.ChatAsync(
                           new ChatHistory.Message(AuthorRole.User, playerText),
                           BuildInferenceParams(turn),
                           cancellationToken))
        {
            foreach (var emit in stripper.Feed(chunk))
            {
                yield return emit;
            }
        }
        foreach (var emit in stripper.Flush())
        {
            yield return emit;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        // No shared context to dispose (fork a1): each session owns and
        // disposes its own context. Only the weights are backend-owned.
        _weights?.Dispose();
        _weights = null;
        _modelParams = null;
    }

    /// <summary>
    /// Seeds a session's history from the request: history[0] (the §13.3
    /// System prompt) is the system message — it replaces npc.Persona;
    /// history[1..] is the rolling record. Falls back to npc.Persona when
    /// history carries no system turn (defensive — the action engine and
    /// AskAsync always head with a System turn). A stray system turn beyond
    /// the head is skipped (ChatSession rejects a system message after
    /// another message; the rolling record is user/assistant pairs, so this
    /// never fires in practice).
    /// </summary>
    private static void SeedHistory(ChatSession chat, IReadOnlyList<ChatTurn> history, NpcProfile npc)
    {
        int start = 0;
        if (history.Count > 0 && history[0].Role == ChatRole.System)
        {
            chat.AddSystemMessage(history[0].Content);
            start = 1;
        }
        else
        {
            chat.AddSystemMessage(npc.Persona);
        }

        for (int i = start; i < history.Count; i++)
        {
            switch (history[i].Role)
            {
                case ChatRole.User:
                    chat.AddUserMessage(history[i].Content);
                    break;
                case ChatRole.Assistant:
                    chat.AddAssistantMessage(history[i].Content);
                    break;
            }
        }
    }

    private InferenceParams BuildInferenceParams(RaonTurnOptions? turn) => new()
    {
        // Per-request cap override (D3); the cap includes the think block.
        MaxTokens = turn?.MaxTokens ?? _options.MaxTokens,
        DecodeSpecialTokens = true,
        // KRAFTON-recommended general-chat sampling (session1.md §10.4/§11.5):
        // without the presence penalty the model loops instead of emitting EOS.
        SamplingPipeline = new DefaultSamplingPipeline
        {
            Temperature = _options.Temperature,
            PresencePenalty = _options.PresencePenalty,
            // Per-request seed override (D3): the pipeline is rebuilt per
            // request, so the repair path's seed bump works unconditionally.
            Seed = turn?.Seed ?? _options.Seed,
            TopP = _options.TopP,
            MinP = _options.MinP,
            // Constrained decoding (D2): the LLamaSharp sampler already
            // supports grammars; null keeps the unconstrained prose behavior.
            Grammar = _options.Grammar is { } grammar
                ? new LLama.Sampling.Grammar(grammar.Gbnf, grammar.Root)
                : null,
        },
    };

    /// <summary>
    /// Wraps a session-owned <c>LLamaContext</c> (T2.10 fork a1). The backend
    /// owns the loaded weights; the session owns its context (a FRESH context
    /// per session — clean KV + recurrent state, no shared-context collision)
    /// and disposes it. The executor/ChatSession are created per ReplyAsync
    /// turn, so the session holds the context + the profile (the persona
    /// fallback for history seeding).
    /// </summary>
    private sealed class InProcessSession : IRaonSession
    {
        public InProcessSession(string npcId, LLamaContext context, NpcProfile npc)
        {
            NpcId = npcId;
            Context = context;
            Npc = npc;
        }

        public string NpcId { get; }
        public LLamaContext Context { get; }
        public NpcProfile Npc { get; }

        public void Dispose()
        {
            // T2.10 fork a1: the session owns its context — dispose it so the
            // native handle does not leak across the many fresh sessions per
            // run (the weights outlive the session; the backend disposes them).
            Context.Dispose();
        }
    }
}
