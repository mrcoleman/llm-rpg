using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace LlmRpg.Inference;

/// <summary>
/// Sidecar backend: spawns the KRAFTON llama.cpp fork's <c>llama-server</c>
/// on a loopback port and talks OpenAI-compatible chat-completions over HTTP
/// (SSE streaming). Zero library patches — the server renders Raon's real
/// jinja template (<c>use_jinja</c> defaults to true) and already splits
/// <c>reasoning_content</c> (thinking) from <c>content</c>. Stateless: the
/// engine's rolling history is re-sent with every request.
/// </summary>
/// <remarks>
/// The HTTP port opens before the model finishes loading (requests during
/// load get 503), so <see cref="InitializeAsync"/> polls <c>/health</c> for
/// 200 (session1.md §10.5). Sampling is applied as server-wide launch flags
/// (the proven bench configuration); per-request bodies stay minimal.
/// </remarks>
public sealed class SidecarRaonBackend : IRaonBackend
{
    // ==================================================================
    // T2.9 tunables — ONE constants block (the §20 reasoning-budget
    // wiring + the sidecar transport-retry).
    // ==================================================================

    /// <summary>The built-in <c>--reasoning-budget-message</c> — injected
    /// before the end-of-thinking tag when the reasoning budget runs out,
    /// so the model cleanly closes think → emits the answer instead of
    /// stalling mid-reasoning (§20's no-text burns). ONE shared constant
    /// (M8 D-M8-1): the grammar's budget slot
    /// (<see cref="ActionGrammar.ThinkBudgetMessage"/>) carries the identical
    /// text on the in-process path. Deliberately NOT a harness CLI arg —
    /// the arg surface stays minimal.</summary>
    private const string ReasoningBudgetMessage = ActionGrammar.ThinkBudgetMessage;

    /// <summary>Transport-retry budget for a transient send-phase
    /// <see cref="HttpRequestException"/> (the sidecar's stale pooled
    /// connection — .NET does not auto-retry a non-idempotent POST). The
    /// failed request never reached the server (no task log), so a retry on
    /// a fresh connection is safe — no double-processing. 0 disables the
    /// retry (a single attempt).</summary>
    private const int MaxTransportRetries = 2;

    /// <summary>Delay between transport-retry attempts (ms) — a fresh
    /// connection usually succeeds immediately; the delay only avoids a
    /// tight retry loop if the server is briefly busy.</summary>
    private const int TransportRetryDelayMs = 100;

    private RaonOptions _options = new();
    private Process? _process;
    private HttpClient? _http;
    private readonly SemaphoreSlim _restartGate = new(1, 1);
    private bool _initialized;
    private bool _disposed;

    public string Name => "sidecar llama-server (HTTP)";

    public async Task InitializeAsync(RaonOptions options, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _options = options ?? throw new ArgumentNullException(nameof(options));

        if (string.IsNullOrWhiteSpace(options.SidecarServerPath))
        {
            throw new ArgumentException("SidecarServerPath is required for the sidecar backend.", nameof(options));
        }
        if (string.IsNullOrWhiteSpace(options.ModelPath))
        {
            throw new ArgumentException("ModelPath is required for the sidecar backend.", nameof(options));
        }
        if (!File.Exists(options.SidecarServerPath))
        {
            throw new FileNotFoundException("Sidecar llama-server binary not found.", options.SidecarServerPath);
        }
        if (!File.Exists(options.ModelPath))
        {
            throw new FileNotFoundException("Raon GGUF not found.", options.ModelPath);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = options.SidecarServerPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-m");
        startInfo.ArgumentList.Add(options.ModelPath);
        startInfo.ArgumentList.Add("--host");
        startInfo.ArgumentList.Add("127.0.0.1");
        startInfo.ArgumentList.Add("--port");
        startInfo.ArgumentList.Add(options.SidecarPort.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(options.ContextSize.ToString(CultureInfo.InvariantCulture));
        if (options.Threads > 0)
        {
            startInfo.ArgumentList.Add("-t");
            startInfo.ArgumentList.Add(options.Threads.ToString(CultureInfo.InvariantCulture));
        }

        // The game issues one generation request at a time; one server slot
        // avoids multi-slot KV/state overhead and hybrid-model slot bugs.
        startInfo.ArgumentList.Add("-np");
        startInfo.ArgumentList.Add("1");
        startInfo.ArgumentList.Add("-ngl");
        startInfo.ArgumentList.Add(options.GpuLayerCount.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(options.VulkanDeviceName))
        {
            startInfo.ArgumentList.Add("--device");
            startInfo.ArgumentList.Add(options.VulkanDeviceName!);
        }
        // Proven sampling config (session1.md §10.4): server-wide defaults so
        // every request gets them without per-request overrides.
        startInfo.ArgumentList.Add("--temp");
        startInfo.ArgumentList.Add(options.Temperature.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("--presence-penalty");
        startInfo.ArgumentList.Add(options.PresencePenalty.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("--seed");
        startInfo.ArgumentList.Add(options.Seed.ToString(CultureInfo.InvariantCulture));
        // Constrained decoding (D2): the fork's llama-server accepts --grammar
        // (verified via --help); the server is game-dedicated, so one global
        // grammar is fine. Null = unconstrained (spike prose behavior).
        if (options.Grammar is { } grammar)
        {
            startInfo.ArgumentList.Add("--grammar");
            startInfo.ArgumentList.Add(grammar.Gbnf);
        }
        // Reasoning budget (T2.9/§20): §13.1 pins thinking ON, so this
        // caps the think block (a budget, NOT a disable) — the per-request
        // cap (D12) still includes reasoning + answer. Null = server
        // default (unrestricted) → byte-identical launch args.
        //
        // Only when NO grammar is configured: the server's budget forcing
        // injects the special </think> token, which the grammar sampler
        // rejects (special tokens have an empty piece and are not EOG) —
        // every logit goes -inf, an arbitrary token is sampled and the
        // grammar stack collapses. With a grammar set, the grammar's own
        // think-budget chain (ActionGrammar.ThinkBudgetChars) is the cap
        // and closes thinking with normal text tokens instead.
        if (options.Grammar is null
            && options.ReasoningBudget is int reasoningBudget && reasoningBudget >= 0)
        {
            startInfo.ArgumentList.Add("--reasoning-budget");
            startInfo.ArgumentList.Add(reasoningBudget.ToString(CultureInfo.InvariantCulture));
            // Built-in transition message: when the budget runs out the
            // server injects it before the end-of-thinking tag so the
            // model cleanly closes think → emits the answer.
            startInfo.ArgumentList.Add("--reasoning-budget-message");
            startInfo.ArgumentList.Add(ReasoningBudgetMessage);
        }

        try
        {
            _process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Process.Start returned null for the sidecar server.");
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException($"Failed to start sidecar llama-server: {ex.Message}", ex);
        }

        _process.EnableRaisingEvents = true;
        _process.OutputDataReceived += (_, e) => LogServerLine(e.Data);
        _process.ErrorDataReceived += (_, e) => LogServerLine(e.Data);
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        _process.Exited += (_, _) => _options.Log?.Invoke(
            $"[sidecar] llama-server exited with code {_process?.ExitCode}.");

        // No request timeout: SSE replies stream for seconds.
        _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        try
        {
            await WaitForHealthyAsync(cancellationToken);
            _initialized = true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public async Task<IRaonSession> CreateSessionAsync(NpcProfile npc, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(npc);
        if (!_initialized)
        {
            throw new InvalidOperationException("Sidecar backend is not initialized.");
        }
        if (_process is null || _process.HasExited)
        {
            await RestartServerAsync(cancellationToken);
        }
        if (_process is null || _http is null)
        {
            throw new InvalidOperationException("Sidecar backend is not initialized.");
        }
        // The server is stateless — the session only identifies the NPC.
        return new SidecarSession(npc.Name);
    }

    public async IAsyncEnumerable<string> ReplyAsync(
        IRaonSession session,
        IReadOnlyList<ChatTurn> history,
        string playerText,
        RaonTurnOptions? turn = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (_http is null || _process is null)
        {
            throw new InvalidOperationException("Sidecar backend is not initialized.");
        }
        if (session is not SidecarSession)
        {
            throw new ArgumentException("Session was not created by this backend.", nameof(session));
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (_process.HasExited)
        {
            await RestartServerAsync(cancellationToken);
        }
        if (_process is null || _http is null || _process.HasExited)
        {
            throw new InvalidOperationException("Sidecar llama-server is not running after restart.");
        }

        var messages = history
            .Select(m => new WireMessage(RoleString(m.Role), m.Content))
            .Append(new WireMessage("user", playerText))
            .ToList();
        var payload = new Dictionary<string, object>
        {
            ["messages"] = messages,
            ["stream"] = true,
            // Per-request cap override (D3); the cap includes the think block.
            ["max_tokens"] = turn?.MaxTokens ?? _options.MaxTokens,
        };
        if (turn?.Seed is { } seed)
        {
            // Per-request seed override (D3 — the repair path bumps it +1).
            // Shipped regardless of whether the fork's server honors it;
            // the repair prompt reshapes the generation either way.
            payload["seed"] = seed;
        }

        string json = JsonSerializer.Serialize(payload);
        List<string> deltas;
        try
        {
            deltas = await ReadCompletionAsync(json, cancellationToken);
        }
        catch (Exception ex) when (IsTransportFailure(ex) && !cancellationToken.IsCancellationRequested)
        {
            // A GPU-OOM sidecar segfault (exit 139) surfaces as a premature
            // response end / connection refusal. Restart on CPU and retry the
            // same request once so the caller does not lose the generation.
            _options.Log?.Invoke(
                $"[sidecar] request failed ({ex.GetType().Name}: {ex.Message}) — restarting server and retrying.");
            StopServer();
            await RestartServerAsync(cancellationToken);
            try
            {
                deltas = await ReadCompletionAsync(json, cancellationToken);
            }
            catch
            {
                StopServer();
                throw;
            }
        }

        foreach (string delta in deltas)
        {
            yield return delta;
        }
    }

    private async Task<List<string>> ReadCompletionAsync(string json, CancellationToken cancellationToken)
    {
        if (_http is null)
        {
            throw new InvalidOperationException("Sidecar backend is not initialized.");
        }

        // Transport-retry (T2.9 follow-up): a transient send-phase
        // HttpRequestException (the sidecar's stale pooled connection —
        // .NET does not auto-retry a non-idempotent POST) is retried on a
        // fresh connection inside the helper; an HTTP error status is NOT
        // retried here.
        using var response = await SendWithTransportRetryAsync(json, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException(
                $"Sidecar returned {(int)response.StatusCode} {response.ReasonPhrase}: {Truncate(body, 300)}",
                null,
                response.StatusCode);
        }

        var deltas = new List<string>();
        await foreach (var delta in ReadSseDeltasAsync(response, cancellationToken))
        {
            deltas.Add(delta);
        }

        return deltas;
    }

    private static bool IsTransportFailure(Exception ex) =>
        ex is IOException || ex is HttpRequestException { StatusCode: null };

    /// <summary>
    /// Sends the chat-completions request, retrying a TRANSIENT send-phase
    /// <see cref="HttpRequestException"/> on a fresh pooled connection. The
    /// sidecar's stale-connection reuse (.NET does not auto-retry a
    /// non-idempotent POST) surfaces as this exception BEFORE any response —
    /// the failed request never reached the server (no task log), so the
    /// retry is safe (no double-processing). An HTTP error STATUS is not
    /// retried here (the caller handles it); only the send itself is. A fresh
    /// <see cref="HttpRequestMessage"/> is built per attempt (one cannot be
    /// re-sent after <c>SendAsync</c> consumed it).
    /// </summary>
    private async Task<HttpResponseMessage> SendWithTransportRetryAsync(
        string json, CancellationToken cancellationToken)
    {
        HttpClient http = _http
            ?? throw new InvalidOperationException("Sidecar backend is not initialized.");
        string url = $"http://127.0.0.1:{_options.SidecarPort}/v1/chat/completions";
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            try
            {
                return await http.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            }
            catch (HttpRequestException) when (
                attempt < MaxTransportRetries && !cancellationToken.IsCancellationRequested)
            {
                _options.Log?.Invoke(
                    $"[sidecar] transient send failure (attempt {attempt + 1}/{MaxTransportRetries + 1}) — retrying on a fresh connection.");
                await Task.Delay(TransportRetryDelayMs, cancellationToken);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _initialized = false;
        StopServer();
    }

    /// <summary>
    /// Restarts a crashed/exited sidecar process, dropping to CPU (gpuLayers=0)
    /// when the previous launch had GPU layers enabled. A server with
    /// high GPU offload on a VRAM-starved machine can segfault during prompt
    /// processing; restarting on CPU lets the request (or generator retry)
    /// recover.
    /// </summary>
    private async Task RestartServerAsync(CancellationToken cancellationToken)
    {
        await _restartGate.WaitAsync(cancellationToken);
        try
        {
            if (!_initialized)
            {
                throw new InvalidOperationException("Sidecar backend is not initialized.");
            }
            if (_process is not null && !_process.HasExited)
            {
                return;
            }

            bool cpuFallback = _options.GpuLayerCount > 0;
            RaonOptions next = cpuFallback ? _options.WithGpuLayerCount(0) : _options;
            _options.Log?.Invoke(cpuFallback
                ? "[sidecar] llama-server exited/crashed — restarting on CPU (gpuLayers=0)."
                : "[sidecar] llama-server exited/crashed — restarting.");
            StopServer();
            await InitializeAsync(next, cancellationToken);
        }
        finally
        {
            _restartGate.Release();
        }
    }

    private void StopServer()
    {
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(5000);
            }
        }
        catch (Exception ex)
        {
            _options.Log?.Invoke($"[sidecar] shutdown error: {ex.Message}");
        }
        finally
        {
            _process?.Dispose();
            _process = null;
            _http?.Dispose();
            _http = null;
        }
    }

    private async Task WaitForHealthyAsync(CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(5, _options.SidecarReadyTimeoutSeconds));
        var url = $"http://127.0.0.1:{_options.SidecarPort}/health";

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_process is { HasExited: true })
            {
                throw new InvalidOperationException(
                    $"Sidecar llama-server exited during startup (code {_process.ExitCode}).");
            }

            try
            {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attempt.CancelAfter(TimeSpan.FromSeconds(2));
                using var response = await _http!.GetAsync(url, attempt.Token);
                if (response.IsSuccessStatusCode)
                {
                    _options.Log?.Invoke($"[sidecar] llama-server healthy on port {_options.SidecarPort}.");
                    return;
                }
                // 503 while the model loads — keep polling (session1.md §10.5).
            }
            catch (HttpRequestException)
            {
                // Port not open yet (server still starting) — keep polling.
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Per-attempt timeout: slow to answer — retry.
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException(
                    $"Sidecar llama-server did not become healthy within {_options.SidecarReadyTimeoutSeconds}s " +
                    $"(port {_options.SidecarPort}).");
            }
            await Task.Delay(500, cancellationToken);
        }
    }

    private static async IAsyncEnumerable<string> ReadSseDeltasAsync(
        HttpResponseMessage response,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);

        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            if (!line.StartsWith("data: ", StringComparison.Ordinal))
            {
                continue;
            }
            var payload = line["data: ".Length..].Trim();
            if (payload == "[DONE]")
            {
                yield break;
            }

            string? delta;
            try
            {
                delta = ExtractContentDelta(payload);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"Malformed SSE chunk: {ex.Message}", ex);
            }
            if (!string.IsNullOrEmpty(delta))
            {
                yield return delta!;
            }
        }
    }

    /// <summary>
    /// Extracts <c>choices[0].delta.content</c> from an SSE chunk. The
    /// server-side thinking stream (<c>delta.reasoning_content</c>) is
    /// intentionally ignored — only the spoken answer is emitted.
    /// </summary>
    private static string? ExtractContentDelta(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;

        if (root.TryGetProperty("error", out var error))
        {
            throw new InvalidOperationException($"Sidecar error: {Truncate(error.GetRawText(), 300)}");
        }
        if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            return null;
        }
        if (!choices[0].TryGetProperty("delta", out var delta))
        {
            return null;
        }
        if (delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
        {
            return content.GetString();
        }
        return null;
    }

    private void LogServerLine(string? line)
    {
        if (!string.IsNullOrWhiteSpace(line))
        {
            _options.Log?.Invoke($"[sidecar] {line}");
        }
    }

    private static string RoleString(ChatRole role) => role switch
    {
        ChatRole.System => "system",
        ChatRole.User => "user",
        ChatRole.Assistant => "assistant",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";

    /// <summary>OpenAI chat message wire format — property names must be
    /// lowercase (the server rejects PascalCase: "All non-assistant messages
    /// must contain 'content'").</summary>
    private sealed record WireMessage(
        [property: System.Text.Json.Serialization.JsonPropertyName("role")] string Role,
        [property: System.Text.Json.Serialization.JsonPropertyName("content")] string Content);

    private sealed class SidecarSession : IRaonSession
    {
        public SidecarSession(string npcId) => NpcId = npcId;

        public string NpcId { get; }

        public void Dispose()
        {
            // Stateless backend — nothing to free.
        }
    }
}
