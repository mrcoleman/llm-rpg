using LlmRpg.Core.Story;
using LlmRpg.Inference;

namespace LlmRpg.Game;

/// <summary>
/// <see cref="IArcCallClient"/> seam over the engine's raw chronicler/epilogue
/// branch: appends the shared action-schema block (plus the chronicler
/// schema override, after it) to the Core-built system prompt, fixes the
/// output cap and per-call seed, and returns the raw reply verbatim.
/// </summary>
/// <remarks>
/// <see cref="Request"/> blocks the calling thread for the full model turn;
/// callers must invoke it off the render/UI thread (e.g. <c>Task.Run</c>).
/// The adapter owns the engine passed to its constructor and disposes it.
/// The raw branch bypasses the NPC registry, so no pseudo-NPC is registered.
/// </remarks>
public sealed class ChroniclerCallAdapter : IArcCallClient, IDisposable
{
    // 512 tokens INCLUDING the think block.
    private const int ChroniclerMaxTokens = 512;

    private const uint SeedMask = 0x7FFF_FFFF;
    private const string ChroniclerMode = "chronicler";
    private const string EpilogueMode = "epilogue";

    // Thrown when no model is loaded; upstream falls back to the stub arc.
    private const string NoModelMessage = "no model";
    private const string EmptyReplyMessage = "empty chronicler reply";
    private const string SchemaSeparator = "\n\n";
    private const string SchemaTrailingNewline = "\n";

    private readonly RaonDialogueEngine _engine;
    private readonly Action<string>? _log;
    private bool _disposed;

    /// <summary>Wraps <paramref name="engine"/>; the adapter owns and disposes it.</summary>
    public ChroniclerCallAdapter(RaonDialogueEngine engine, Action<string>? log = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _log = log;
    }

    private void Log(string message) => _log?.Invoke($"[adapter] {message}");

    /// <summary>True only after <see cref="StartAsync"/> loaded a real model backend.</summary>
    public bool ModelAvailable => _engine.IsModelActive;

    /// <summary>Starts the engine's backend chain (in-process → sidecar → canned); idempotent.</summary>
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
    /// Warmup passthrough: called after <see cref="StartAsync"/> so the
    /// ~5.5 s first-request cost does not land on the first arc call.
    /// </summary>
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
    /// One synchronous, blocking chronicler/epilogue call: composes the system
    /// prompt (schema block, plus the chronicler override after it), maps the
    /// mode, and returns the engine's raw reply verbatim. Does not validate;
    /// exceptions propagate.
    /// </summary>
    /// <remarks>
    /// Blocks the calling thread for the full model turn — invoke off the
    /// render/UI thread (e.g. <c>Task.Run</c>).
    /// </remarks>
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
        // JSON-only campaign phases constrain the reply to one JSON object
        // per call; prose dialogue phases stay unconstrained. Pick the
        // think-aware vs no-think grammar variant from the model family.
        GrammarSpec? grammar = request.RequireJsonObject
            ? (ModelChatFamilies.UsesNoThinkProtocol(_engine.ChatFamily)
                ? ActionGrammar.JsonObjectNoThink
                : ActionGrammar.JsonObject)
            : null;
        var turn = new RaonTurnOptions(maxTokens, (uint)(request.Seed & SeedMask), grammar);
        Log($"raw request mode={request.Mode} engineMode={mode} seed={turn.Seed} maxTokens={turn.MaxTokens} jsonGrammar={request.RequireJsonObject} family={_engine.ChatFamily} systemChars={systemPrompt.Length} contextChars={request.Context.Length}");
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

    /// <summary>Disposes the adapter and the owned engine (idempotent).</summary>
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
