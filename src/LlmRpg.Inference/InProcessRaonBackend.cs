using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LLama;
using LLama.Abstractions;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;
using LlmRpg.Core.Settings;

namespace LlmRpg.Inference;

/// <summary>
/// In-process backend on mainline LLamaSharp. Model-family dispatch selects
/// the chat protocol; each <c>ReplyAsync</c> re-renders the full history
/// through a fresh <c>LLamaContext</c> (clean KV/recurrent state per call).
/// </summary>
public sealed class InProcessRaonBackend : IRaonBackend
{
    private static readonly object NativeConfigLock = new();
    private static bool _nativeConfigured;
    private static InferenceType _configuredInferenceType = InferenceTypes.Default;

    private RaonOptions _options = new();
    private LLamaWeights? _weights;
    private ModelParams? _modelParams;
    private StatelessExecutor? _executor;
    private ModelChatFamily _family = ModelChatFamily.Raon;
    private readonly SemaphoreSlim _generationGate = new(1, 1);
    private bool _disposed;

    public string Name => $"in-process LLamaSharp ({InferenceTypes.DisplayName(InferenceTypes.Normalize(_options.InferenceType))})";

    public ModelChatFamily? ActiveChatFamily => _family;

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
                _family = ModelChatFamilies.Detect(attempt.ModelPath, _weights?.Metadata);
                _executor = new StatelessExecutor(_weights!, _modelParams!);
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

        // Params are reused for every context: LLamaContext construction is
        // a pure conversion of them. Store for CreateSessionAsync.
        LLamaWeights weights = LLamaWeights.LoadFromFile(parameters);
        try
        {
            // Probe: validate a context can be created now so size/device
            // errors surface at init, not per session. Probe is transient.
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
        _executor = null;
        _family = ModelChatFamily.Raon;
        _weights?.Dispose();
        _weights = null;
        _modelParams = null;
    }

    /// <summary>
    /// The single choke point for native backend selection. Runs before
    /// any other LLamaSharp native call and only once per process (the
    /// native library is process-global); retries and later campaigns in
    /// the same process reuse the first choice — a different
    /// <see cref="RaonOptions.InferenceType"/> is logged and ignored
    /// until restart. A custom <see cref="RaonOptions.NativeLibraryPath"/>
    /// (<c>LLMRPG_NATIVE</c>) bypasses selection entirely; otherwise the
    /// plan from <see cref="InferenceBackendSelection"/> (driven by the
    /// resolved <see cref="RaonOptions.InferenceType"/>, with real
    /// toolkit/Vulkan detection via <see cref="SystemInfo.Get"/>) is
    /// applied through <see cref="InferenceBackendSelectingPolicy"/>, so
    /// CUDA 12 and CUDA 13 load their own <c>cuda&lt;major&gt;/</c>
    /// natives. Candidate fall-through (selected → detected → CPU/AVX)
    /// happens inside LLamaSharp's loader, and
    /// <see cref="BuildAttempts"/> retries model load with GPU layers
    /// dropped to 0, so a missing/mismatched GPU backend degrades to
    /// CPU with a logged warning instead of failing initialization.
    /// </summary>
    private static void EnsureNativeLibraryConfigured(RaonOptions options)
    {
        lock (NativeConfigLock)
        {
            if (_nativeConfigured)
            {
                if (InferenceTypes.Normalize(options.InferenceType) != _configuredInferenceType)
                {
                    options.Log?.Invoke(
                        $"[in-process] native library already loaded for {InferenceTypes.DisplayName(_configuredInferenceType)}; " +
                        $"inference type {InferenceTypes.DisplayName(InferenceTypes.Normalize(options.InferenceType))} " +
                        "takes effect on the next process restart.");
                }

                return;
            }

            if (!string.IsNullOrWhiteSpace(options.NativeLibraryPath))
            {
                if (!File.Exists(options.NativeLibraryPath))
                {
                    throw new FileNotFoundException("Native llama library not found.", options.NativeLibraryPath);
                }

                NativeLibraryConfig.All.WithLibrary(options.NativeLibraryPath, null);
                _configuredInferenceType = InferenceTypes.Normalize(options.InferenceType);
                _nativeConfigured = true;
                return;
            }

            // Detection only reads version.json / the Vulkan loader; it
            // makes no llama native call, so it is safe here. Probe
            // failure degrades to "unknown" facts, not a crash.
            int detectedCudaMajor = InferenceBackendSelection.UnknownCudaMajor;
            bool vulkanLoaderAvailable = true;
            try
            {
                SystemInfo info = SystemInfo.Get();
                detectedCudaMajor = info.CudaMajorVersion;
                vulkanLoaderAvailable = info.VulkanVersion is not null;
            }
            catch (Exception ex)
            {
                options.Log?.Invoke(
                    $"[in-process] backend detection failed ({ex.GetType().Name}: {ex.Message}) — assuming no CUDA toolkit; " +
                    "the selected backend's candidates will still be tried in order.");
            }

            InferenceBackendPlan plan = InferenceBackendSelection.Resolve(
                options.InferenceType,
                options.GpuLayerCount,
                detectedCudaMajor,
                vulkanLoaderAvailable);
            options.Log?.Invoke(
                $"[in-process] inference type {InferenceTypes.DisplayName(plan.Requested)} " +
                $"(detected CUDA major: {(detectedCudaMajor == InferenceBackendSelection.UnknownCudaMajor ? "none" : detectedCudaMajor.ToString())}, " +
                $"Vulkan loader: {(vulkanLoaderAvailable ? "present" : "absent")})" +
                (plan.ForcedCudaMajor is int forced
                    ? $"; trying cuda{forced}/ first{(plan.FallbackCudaMajor is int fallback ? $", then cuda{fallback}/" : "")}, then CPU/AVX"
                    : plan.Kind == InferenceBackendKind.Vulkan
                        ? "; trying vulkan/, then CPU/AVX"
                        : "; CPU/AVX only") + ".");
            if (plan.Warning is not null)
            {
                options.Log?.Invoke($"[in-process] WARNING: {plan.Warning}");
            }

            try
            {
                NativeLibraryConfig.All
                    .WithCuda(plan.UseCuda)
                    .WithVulkan(plan.UseVulkan)
                    .WithAutoFallback(plan.AllowFallback)
                    .SkipCheck(plan.SkipCheck)
                    .WithSelectingPolicy(new InferenceBackendSelectingPolicy(plan));
            }
            catch (Exception ex)
            {
                // Config setters throw before any native load; retry
                // once with the plain CPU policy rather than failing
                // campaign creation over a selection bug.
                options.Log?.Invoke(
                    $"[in-process] backend selection failed ({ex.GetType().Name}: {ex.Message}) — " +
                    "falling back to CPU/AVX natives.");
                NativeLibraryConfig.All.WithCuda(false).WithVulkan(false).WithAutoFallback(true);
            }

            _configuredInferenceType = InferenceTypes.Normalize(options.InferenceType);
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
            // Try each backend device individually first: splitting
            // across all devices can OOM on multi-GPU machines. The
            // prefix is backend-specific ("Vulkan" / "CUDA"); CPU and
            // custom-library loads have no device to enumerate.
            string? prefix = InferenceBackendSelection.DevicePrefixFor(options.InferenceType);
            List<string> devices = prefix is null ? [] : EnumerateBackendDevices(prefix);
            if (devices.Count == 0)
            {
                attempts.Add(options);
            }
            else
            {
                foreach (string device in devices)
                {
                    attempts.Add(options.WithDevice(device));
                }
            }
        }

        attempts.Add(options.WithGpuLayerCount(0).WithDevice(null));
        return attempts;
    }

    [DllImport("ggml-base", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ggml_backend_dev_memory(IntPtr device, out nuint free, out nuint total);

    private static List<string> EnumerateBackendDevices(string prefix)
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
                    || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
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
                    // Older/missing symbol: keep device with unknown score.
                }

                devices.Add((name, free));
            }
        }
        catch
        {
            devices.Clear();
        }

        // Prefer the GPU with the most free VRAM.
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
        if (_weights is null || _modelParams is null || _executor is null)
        {
            throw new InvalidOperationException("In-process backend is not initialized.");
        }

        // StatelessExecutor creates/disposes a fresh context per ReplyAsync,
        // so the session is only an NPC identity handle.
        return Task.FromResult<IRaonSession>(new InProcessSession(npc.Name, npc));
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
        if (_weights is null || _modelParams is null || _executor is null)
        {
            throw new InvalidOperationException("In-process backend is not initialized.");
        }

        // Re-render full history fresh each turn. StatelessExecutor stops
        // on EOG/EOS, unlike InteractiveExecutor/ChatSession, which rewrites
        // EOS to a newline and keeps generating.
        IHistoryTransform transform = _family switch
        {
            ModelChatFamily.Gemma4 => new Gemma4ChatTransform(),
            ModelChatFamily.Qwen => new QwenChatTransform(),
            _ => new RaonChatTransform(),
        };
        string prompt = BuildPrompt(transform, history, playerText, holder.Npc);

        await _generationGate.WaitAsync(cancellationToken);
        try
        {
            if (_family != ModelChatFamily.Raon)
            {
                // No-think families: prompt closes the think block, so
                // buffer the raw answer and strip stray control tokens.
                var raw = new System.Text.StringBuilder();
                await foreach (var chunk in _executor.InferAsync(
                                   prompt,
                                   BuildInferenceParams(turn),
                                   cancellationToken))
                {
                    raw.Append(chunk);
                }

                string cleaned = NoThinkOutput.Clean(raw.ToString());
                if (cleaned.Length > 0)
                {
                    yield return cleaned;
                }
                yield break;
            }

            // Raon starts inside the thinking block; DecodeSpecialTokens
            // makes control tokens visible so ThinkStripper can remove them.
            var stripper = new ThinkStripper();
            await foreach (var chunk in _executor.InferAsync(
                               prompt,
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
        finally
        {
            _generationGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        // No shared context: StatelessExecutor creates/disposes one per call.
        _executor = null;
        _weights?.Dispose();
        _weights = null;
        _modelParams = null;
    }

    /// <summary>Renders history through the family transform. History[0]
    /// (system) replaces the persona; a missing system turn falls back to
    /// the persona.</summary>
    private static string BuildPrompt(
        IHistoryTransform transform,
        IReadOnlyList<ChatTurn> history,
        string playerText,
        NpcProfile npc)
    {
        var chatHistory = new ChatHistory();
        int start = 0;
        if (history.Count > 0 && history[0].Role == ChatRole.System)
        {
            chatHistory.AddMessage(AuthorRole.System, history[0].Content);
            start = 1;
        }
        else
        {
            chatHistory.AddMessage(AuthorRole.System, npc.Persona);
        }

        for (int i = start; i < history.Count; i++)
        {
            switch (history[i].Role)
            {
                case ChatRole.User:
                    chatHistory.AddMessage(AuthorRole.User, history[i].Content);
                    break;
                case ChatRole.Assistant:
                    chatHistory.AddMessage(AuthorRole.Assistant, history[i].Content);
                    break;
            }
        }

        chatHistory.AddMessage(AuthorRole.User, playerText);
        return transform.HistoryToText(chatHistory);
    }

    private InferenceParams BuildInferenceParams(RaonTurnOptions? turn) => new()
    {
        // Per-request cap override; includes the think block.
        MaxTokens = turn?.MaxTokens ?? _options.MaxTokens,
        DecodeSpecialTokens = true,
        // Presence penalty stops the model looping instead of emitting EOS.
        SamplingPipeline = new DefaultSamplingPipeline
        {
            Temperature = _options.Temperature,
            PresencePenalty = _options.PresencePenalty,
            // Pipeline rebuilt per request, so seed override applies
            // unconditionally.
            Seed = turn?.Seed ?? _options.Seed,
            TopP = _options.TopP,
            MinP = _options.MinP,
            // Per-call grammar override wins over the global option; null
            // keeps unconstrained prose.
            Grammar = (turn?.Grammar ?? _options.Grammar) is { } grammar
                ? new LLama.Sampling.Grammar(grammar.Gbnf, grammar.Root)
                : null,
        },
    };

    /// <summary>Session identity only: ReplyAsync uses a fresh context per
    /// turn, so the session carries just the NPC profile (persona
    /// fallback).</summary>
    private sealed class InProcessSession : IRaonSession
    {
        public InProcessSession(string npcId, NpcProfile npc)
        {
            NpcId = npcId;
            Npc = npc;
        }

        public string NpcId { get; }
        public NpcProfile Npc { get; }

        public void Dispose()
        {
        }
    }
}
