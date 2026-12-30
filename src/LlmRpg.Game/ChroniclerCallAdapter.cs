using LlmRpg.Core.Story;
using LlmRpg.Inference;

namespace LlmRpg.Game;

/// <summary>
/// Core's <see cref="IArcCallClient"/> seam (M6 T2.1) over the inference
/// engine's raw chronicler/epilogue branch
/// (<see cref="RaonDialogueEngine.RequestRawAsync"/>): composes the shared
/// <see cref="PromptTemplates.ActionSchemaBlock"/> onto the Core-built system
/// prompt (plus <see cref="ChroniclerPrompts.ChroniclerSchemaOverride"/> AFTER
/// the shared block in chronicler mode to correct the schema example's
/// boolean <c>set_flag</c> value for call 1), fixes the chronicler output cap
/// (512 tokens INCLUDING the think block, §13.1) and the per-call sampling
/// seed, and returns the raw model text verbatim for Core's generator (T1.2)
/// / epilogue writer (T1.3) to parse, validate and retry (D6/D9).
/// </summary>
/// <remarks>
/// <para>
/// <b>D2 threading contract:</b> <see cref="Request"/> is synchronous and
/// blocks the calling thread for the full model turn. Callers MUST invoke it
/// off the render/UI thread (wrap it in <c>Task.Run</c> or other thread-pool
/// work — T2.3/T2.6).
/// </para>
/// <para>
/// <b>Ownership:</b> the adapter takes ownership of the
/// <see cref="RaonDialogueEngine"/> passed to its constructor —
/// <see cref="Dispose"/> disposes it. Do not share the engine with any other
/// consumer (the dialog path) while the adapter owns it.
/// </para>
/// <para>
/// <b>No pseudo-NPC registration:</b> the raw engine branch bypasses the NPC
/// registry (it uses a private pseudo profile internally), so the adapter
/// registers no <c>"chronicler"</c> profile.
/// </para>
/// </remarks>
public sealed class ChroniclerCallAdapter : IArcCallClient, IDisposable
{
    // ==================================================================
    // Tunables — ONE constants block (output cap, seed mask, mode names +
    // copy strings).
    // ==================================================================

    /// <summary>The chronicler/epilogue per-call output cap (§13.1 — 512 tokens INCLUDING the think block).</summary>
    private const int ChroniclerMaxTokens = 512;

    /// <summary>The seed mask: <c>request.Seed &amp; 0x7FFF_FFFF</c> → a non-negative uint sampling seed (D6).</summary>
    private const uint SeedMask = 0x7FFF_FFFF;

    /// <summary>The <see cref="ArcCallRequest.Mode"/> value for chronicler calls (§6.2).</summary>
    private const string ChroniclerMode = "chronicler";

    /// <summary>The <see cref="ArcCallRequest.Mode"/> value for the epilogue call (§6.4).</summary>
    private const string EpilogueMode = "epilogue";

    /// <summary>The no-model guard message (D4 — upstream triggers the stub fallback instead of a parse failure cascade).</summary>
    private const string NoModelMessage = "no model";

    /// <summary>The empty-reply guard message (the Core generator retries on any thrown failure, D6).</summary>
    private const string EmptyReplyMessage = "empty chronicler reply";

    /// <summary>Separator between the Core system prompt and the shared action-schema block.</summary>
    private const string SchemaSeparator = "\n\n";

    /// <summary>Trailing newline after the shared schema block (the PromptTemplates convention).</summary>
    private const string SchemaTrailingNewline = "\n";

    private readonly RaonDialogueEngine _engine;
    private readonly Action<string>? _log;
    private bool _disposed;

    /// <summary>
    /// Wraps <paramref name="engine"/> as the Core transport seam. The adapter
    /// takes ownership of the engine: <see cref="Dispose"/> disposes it — do
    /// not share the engine with another consumer.
    /// </summary>
    /// <param name="engine">The dialogue engine whose raw chronicler/epilogue branch serves the calls.</param>
    /// <exception cref="ArgumentNullException"><paramref name="engine"/> is null.</exception>
    public ChroniclerCallAdapter(RaonDialogueEngine engine, Action<string>? log = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _log = log;
    }

    private void Log(string message) => _log?.Invoke($"[adapter] {message}");

    /// <summary>
    /// True when the engine has an active real model backend (D3/D4) — true
    /// only after <see cref="StartAsync"/> loaded a backend; false in
    /// canned-lines mode or before start. The loading task checks this BEFORE
    /// committing to the chronicler path (D4 falls back to the stub arc).
    /// </summary>
    public bool ModelAvailable => _engine.IsModelActive;

    /// <summary>
    /// Starts the underlying engine's backend selection/loading chain
    /// (in-process → sidecar → canned) — idempotent
    /// (<see cref="RaonDialogueEngine.StartAsync"/> returns immediately when
    /// already started). No pseudo-NPC registration is performed (the raw
    /// branch bypasses the registry).
    /// </summary>
    /// <param name="ct">Cancellation — propagates to backend initialization.</param>
    /// <exception cref="ObjectDisposedException">The adapter is disposed.</exception>
    public async Task StartAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Log("engine StartAsync begin");
        try
        {
            await _engine.StartAsync(ct);
            Log($"engine StartAsync end: modelAvailable={_engine.IsModelActive}, backend={_engine.ActiveBackendName ?? "(none)"}");
        }
        catch (Exception ex)
        {
            Log($"engine StartAsync threw {ex.GetType().Name}: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// M7 T3.3 — §13.1's pipeline warmup passthrough (the engine's
    /// <see cref="RaonDialogueEngine.WarmupAsync"/>): the campaign loading
    /// screen calls this right after <see cref="StartAsync"/> so the ~5.5 s
    /// Vulkan first-request cost never lands on the chronicler's first arc
    /// call. Best-effort at the call site — a warmup failure must never
    /// stub the campaign (the generator's own retry/catch owns the real
    /// path). No-op when the engine degraded to canned lines.
    /// </summary>
    /// <param name="ct">Cancellation — propagates to the dummy generation.</param>
    /// <exception cref="ObjectDisposedException">The adapter is disposed.</exception>
    public async Task WarmupAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Log("warmup begin");
        try
        {
            await _engine.WarmupAsync(ct);
            Log("warmup end");
        }
        catch (Exception ex)
        {
            Log($"warmup threw {ex.GetType().Name}: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// Performs one synchronous, BLOCKING chronicler/epilogue generation call
    /// (D2): composes the raw system prompt (<c>request.SystemPrompt</c> + the
    /// shared <see cref="PromptTemplates.ActionSchemaBlock"/>; in chronicler
    /// mode it also appends <see cref="ChroniclerPrompts.ChroniclerSchemaOverride"/>
    /// AFTER the shared block so the call-1 string-value correction has the
    /// last word), maps <see cref="ArcCallRequest.Mode"/> to
    /// <see cref="RaonMode"/>, passes the per-call seed through
    /// <see cref="RaonTurnOptions"/> (cap 512 tokens including the think
    /// block, §13.1) and returns the engine's raw reply text verbatim
    /// (untrimmed, §13.2 JSON action-array text).
    /// </summary>
    /// <remarks>
    /// <b>D2 threading contract:</b> this method blocks the calling thread for
    /// the full model turn (seconds to minutes on CPU, §13.1). Callers MUST
    /// invoke it off the render/UI thread — wrap it in <c>Task.Run</c> or
    /// other thread-pool work (T2.3/T2.6). The Core generator/epilogue writer
    /// do their own parse/validate/retry (D6/D9); this adapter does NOT
    /// validate. Transport/backend exceptions propagate (the generator
    /// retries within its attempt cap, D6; the epilogue writer catches, D9).
    /// </remarks>
    /// <param name="request">The mode, system prompt, rendered context and per-call sampling seed.</param>
    /// <returns>The raw reply text, verbatim (untrimmed).</returns>
    /// <exception cref="ObjectDisposedException">The adapter is disposed.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <exception cref="ArgumentException"><see cref="ArcCallRequest.Mode"/> is not <c>"chronicler"</c> or <c>"epilogue"</c> (ordinal).</exception>
    /// <exception cref="InvalidOperationException">No model is available (<see cref="ModelAvailable"/> is false — message <c>"no model"</c>), or the model returned an empty/whitespace reply.</exception>
    public string Request(ArcCallRequest request)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        RaonMode mode = MapMode(request.Mode);
        if (!ModelAvailable)
        {
            throw new InvalidOperationException(NoModelMessage);
        }

        // The shared block stays the single schema source; in chronicler mode
        // the mode-specific override follows it (diagnosed defect: the shared
        // set_flag example's boolean value biased the model on call 1).
        string systemPrompt;
        if (!request.AppendActionSchema)
        {
            systemPrompt = request.SystemPrompt;
        }
        else if (request.Mode == ChroniclerMode)
        {
            systemPrompt = request.SystemPrompt + SchemaSeparator
                + PromptTemplates.ActionSchemaBlock + SchemaSeparator
                + ChroniclerPrompts.ChroniclerSchemaOverride + SchemaTrailingNewline;
        }
        else
        {
            systemPrompt = request.SystemPrompt + SchemaSeparator
                + PromptTemplates.ActionSchemaBlock + SchemaTrailingNewline;
        }
        int maxTokens = request.MaxTokens > 0 ? request.MaxTokens : ChroniclerMaxTokens;
        var turn = new RaonTurnOptions(maxTokens, (uint)(request.Seed & SeedMask));
        Log($"raw request mode={request.Mode} engineMode={mode} seed={turn.Seed} maxTokens={turn.MaxTokens} systemChars={systemPrompt.Length} contextChars={request.Context.Length}");
        try
        {
            RaonActionReply reply = _engine
                .RequestRawAsync(mode, systemPrompt, request.Context, turn)
                .GetAwaiter().GetResult();
            int replyChars = reply.RawText?.Length ?? 0;
            Log($"raw reply received: chars={replyChars} (empty={string.IsNullOrWhiteSpace(reply.RawText)})");

            if (string.IsNullOrWhiteSpace(reply.RawText))
            {
                throw new InvalidOperationException(EmptyReplyMessage);
            }
            return reply.RawText;
        }
        catch (Exception ex)
        {
            Log($"raw request failed ({ex.GetType().Name}: {ex.Message})");
            throw;
        }
    }

    /// <summary>
    /// Disposes the adapter and the owned engine (idempotent). Do not share
    /// the engine with other consumers.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _engine.Dispose();
    }

    /// <summary>Maps the seam's mode string to <see cref="RaonMode"/> (ordinal — only <c>"chronicler"</c>/<c>"epilogue"</c>).</summary>
    private static RaonMode MapMode(string mode) => mode switch
    {
        ChroniclerMode => RaonMode.Chronicler,
        EpilogueMode => RaonMode.Epilogue,
        "script" => RaonMode.Chronicler,
        _ => throw new ArgumentException(
            $"Unknown arc call mode '{mode}' — expected '{ChroniclerMode}', '{EpilogueMode}' or 'script'.",
            nameof(mode)),
    };
}
