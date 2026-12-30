namespace LlmRpg.Inference;

/// <summary>
/// Conversation role, backend-neutral (maps to LLamaSharp's <c>AuthorRole</c>
/// in the in-process backend; rendered as the ChatML role string in the
/// sidecar backend).
/// </summary>
public enum ChatRole
{
    System,
    User,
    Assistant,
}

/// <summary>One stored conversation turn (persona system messages live in the
/// <see cref="NpcProfile"/>, not in the rolling record).</summary>
public sealed record ChatTurn(ChatRole Role, string Content);

/// <summary>Per-request overrides for a single reply (the repair path bumps
/// the seed by +1 — spec §13.7; quest-heavy turns raise the output cap —
/// §13.1). Null fields fall back to the <see cref="RaonOptions"/> defaults.</summary>
/// <param name="MaxTokens">Output token cap for this reply — includes the
/// thinking block.</param>
/// <param name="Seed">Sampling seed override for this reply.</param>
public sealed record RaonTurnOptions(int? MaxTokens = null, uint? Seed = null);

/// <summary>
/// A live dialogue session for one NPC. Implementations hold backend-specific
/// state (in-process: a session-owned <c>LLamaContext</c> — the executor +
/// <c>ChatSession</c> are built per turn; sidecar: nothing — the server is
/// stateless and history is re-sent per request).
/// </summary>
public interface IRaonSession : IDisposable
{
    /// <summary>The NPC this session talks for (profile name).</summary>
    string NpcId { get; }
}

/// <summary>
/// A Raon-1 nano inference backend. Implementations:
/// <see cref="InProcessRaonBackend"/> (mainline LLamaSharp 1.1.2 + the NuGet
/// Vulkan backend's native libs) and <see cref="SidecarRaonBackend"/>
/// (fork's <c>llama-server</c> over loopback HTTP).
/// </summary>
/// <remarks>
/// Contract notes:
/// <list type="bullet">
/// <item><description><see cref="ReplyAsync"/>'s <c>history</c> is the full
/// message list to condition on (the §13.3 system prompt first, then the
/// NPC's rolling turns). BOTH backends honor it: the sidecar sends it
/// verbatim; the in-process backend re-renders it fresh per turn (T2.10 —
/// stateless-per-turn, sidecar parity; it no longer accumulates its own
/// history).</description></item>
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
    /// Initialize the backend (load model, start sidecar process). Throws on
    /// failure — the engine treats any exception as "backend unavailable" and
    /// falls back per <see cref="RaonBackendMode"/>.
    /// </summary>
    Task InitializeAsync(RaonOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// Create a dialogue session for an NPC. The in-process backend creates a
    /// fresh session-owned <c>LLamaContext</c> (clean KV + recurrent state —
    /// the executor/ChatSession are built per turn); the sidecar backend
    /// returns a lightweight marker session.
    /// </summary>
    Task<IRaonSession> CreateSessionAsync(NpcProfile npc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Generate the NPC's reply to <paramref name="playerText"/>.
    /// </summary>
    /// <param name="session">Session from <see cref="CreateSessionAsync"/>.</param>
    /// <param name="history">§13.3 system prompt + rolling NPC turns — used by
    /// BOTH backends (the sidecar sends it verbatim; the in-process backend
    /// re-renders it fresh per turn, T2.10).</param>
    /// <param name="playerText">The player's new message.</param>
    /// <param name="turn">Per-request overrides (output cap, seed) for this
    /// reply; null applies the <see cref="RaonOptions"/> defaults. The repair
    /// path (spec §13.7) bumps the seed by +1 on retry.</param>
    IAsyncEnumerable<string> ReplyAsync(
        IRaonSession session,
        IReadOnlyList<ChatTurn> history,
        string playerText,
        RaonTurnOptions? turn = null,
        CancellationToken cancellationToken = default);
}
