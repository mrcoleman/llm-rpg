namespace LlmRpg.Inference;

/// <summary>Conversation role, backend-neutral (maps to LLamaSharp's
/// <c>AuthorRole</c> in-process; ChatML role string in the sidecar).</summary>
public enum ChatRole
{
    System,
    User,
    Assistant,
}

/// <summary>One stored conversation turn.</summary>
public sealed record ChatTurn(ChatRole Role, string Content);

/// <summary>Per-request overrides; null fields fall back to
/// <see cref="RaonOptions"/> defaults.</summary>
/// <param name="MaxTokens">Output token cap for this reply, including the
/// thinking block.</param>
/// <param name="Seed">Sampling seed override for this reply.</param>
/// <param name="Grammar">Optional per-call GBNF constraint. Used by
/// campaign-script JSON phases while the global grammar stays off; null
/// falls back to <see cref="RaonOptions.Grammar"/>.</param>
public sealed record RaonTurnOptions(
    int? MaxTokens = null,
    uint? Seed = null,
    GrammarSpec? Grammar = null);

/// <summary>A live dialogue session for one NPC.</summary>
public interface IRaonSession : IDisposable
{
    /// <summary>The NPC this session talks for (profile name).</summary>
    string NpcId { get; }
}

/// <summary>
/// Inference backend. Implementations: <see cref="InProcessRaonBackend"/>
/// (mainline LLamaSharp + Vulkan) and <see cref="SidecarRaonBackend"/>
/// (llama-server over loopback HTTP).
/// </summary>
/// <remarks>
/// Contract notes:
/// <list type="bullet">
/// <item><description><see cref="ReplyAsync"/>'s <c>history</c> is the full
/// message list to condition on, system prompt first. Both backends honor it:
/// the sidecar sends it verbatim; the in-process backend re-renders it fresh
/// per turn.</description></item>
/// <item><description>Streams yield answer text only — thinking blocks and
/// control tokens must never appear in chunks or stored history.</description></item>
/// <item><description>Exceptions propagate to <see cref="RaonDialogueEngine"/>,
/// which falls back to canned lines. Failed turns are not persisted.</description></item>
/// </list>
/// </remarks>
public interface IRaonBackend : IDisposable
{
    /// <summary>Human-readable backend name (logs/diagnostics).</summary>
    string Name { get; }

    /// <summary>
    /// Chat-protocol family actually being served (resolved from metadata
    /// after model load), or null when the backend has no family knowledge.
    /// The engine consults this after StartAsync so grammar selection
    /// follows the loaded model.
    /// </summary>
    ModelChatFamily? ActiveChatFamily => null;

    /// <summary>
    /// Initialize (load model, start sidecar). Throws on failure — the
    /// engine treats any exception as "backend unavailable" and falls back.
    /// </summary>
    Task InitializeAsync(RaonOptions options, CancellationToken cancellationToken = default);

    /// <summary>Create a dialogue session for an NPC.</summary>
    Task<IRaonSession> CreateSessionAsync(NpcProfile npc, CancellationToken cancellationToken = default);

    /// <summary>Generate the NPC's reply to <paramref name="playerText"/>.</summary>
    /// <param name="session">Session from <see cref="CreateSessionAsync"/>.</param>
    /// <param name="history">System prompt + rolling NPC turns — used by
    /// both backends (sidecar verbatim; in-process re-renders fresh).</param>
    /// <param name="playerText">The player's new message.</param>
    /// <param name="turn">Per-request overrides; null applies the
    /// <see cref="RaonOptions"/> defaults. The repair path bumps the seed
    /// by +1 on retry.</param>
    IAsyncEnumerable<string> ReplyAsync(
        IRaonSession session,
        IReadOnlyList<ChatTurn> history,
        string playerText,
        RaonTurnOptions? turn = null,
        CancellationToken cancellationToken = default);
}
