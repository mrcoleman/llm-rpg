using LlmRpg.Core.Actions;

namespace LlmRpg.Inference;

// Action-protocol chain: build history (system prompt + rolling record +
// user context) → buffered backend reply → validate → one repair retry on
// errors (repair prompt appended, seed +1) → canned fallback if still
// invalid. One turn = one fresh session, disposed after the reply is
// buffered; the engine does not own the backend. Both backends receive the
// full history (the in-process one re-renders it fresh per turn). Run
// RequestAsync on a thread-pool task, never on the render thread.

/// <summary>Outcome of one <see cref="RaonActionEngine.RequestAsync"/> turn.</summary>
/// <param name="Actions">Sound subset to execute (empty on canned fallback / parse failure).</param>
/// <param name="Repaired">True iff a repair retry ran and its result was accepted.</param>
/// <param name="UsedCannedFallback">True iff the turn ended in canned fallback.</param>
/// <param name="FallbackText">Canned line served (first canned line), or null.</param>
/// <param name="RawText">Last raw model text received across attempts, or null.</param>
/// <param name="Errors">Final validation errors, or null when accepted / no validation ran.</param>
public sealed record RaonActionReply(
    IReadOnlyList<GameAction> Actions,
    bool Repaired,
    bool UsedCannedFallback,
    string? FallbackText,
    string? RawText,
    IReadOnlyList<ActionValidationError>? Errors);

/// <summary>Request → parse → validate → repair → fallback chain over a shared backend.</summary>
public sealed class RaonActionEngine
{
    private readonly IRaonBackend _backend;
    private readonly RaonOptions _options;

    /// <summary>Shares the backend + options; neither is owned or disposed here.</summary>
    public RaonActionEngine(IRaonBackend backend, RaonOptions options)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// Drives one turn: fresh session, buffered reply, parse+validate, one
    /// repair retry on errors (seed +1), then canned fallback. The caller's
    /// <paramref name="history"/> list is never mutated.
    /// </summary>
    /// <param name="npc">NPC the turn talks for; its canned lines serve the fallback.</param>
    /// <param name="systemPrompt">System prompt heading the request history.</param>
    /// <param name="userContext">Context XML with the player text.</param>
    /// <param name="history">NPC's rolling record, appended after the system turn.</param>
    /// <param name="validation">Live campaign state for semantic checks.</param>
    /// <param name="turn">Per-request overrides; repair preserves MaxTokens and bumps seed +1.</param>
    /// <param name="ct">Cancellation propagates; a cancelled turn never falls back.</param>
    public async Task<RaonActionReply> RequestAsync(
        NpcProfile npc,
        string systemPrompt,
        string userContext,
        IReadOnlyList<ChatTurn> history,
        ValidationContext validation,
        RaonTurnOptions turn,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(npc);
        ArgumentNullException.ThrowIfNull(systemPrompt);
        ArgumentNullException.ThrowIfNull(userContext);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(validation);
        ArgumentNullException.ThrowIfNull(turn);

        // System prompt heads the request; the caller's list is never mutated.
        var requestHistory = new List<ChatTurn>(history.Count + 1)
        {
            new(ChatRole.System, systemPrompt),
        };
        requestHistory.AddRange(history);

        IRaonSession? session = null;
        try
        {
            // One turn = one fresh session; reply buffered before disposal.
            session = await _backend.CreateSessionAsync(npc, ct);

            // Attempt 1.
            Attempt first = await BufferedReplyAsync(session, requestHistory, userContext, turn, ct);
            string? rawText = first.Raw;

            if (first.Failure is not null)
            {
                Log($"[actions] '{npc.Name}': reply failed ({first.Failure.GetType().Name}: {first.Failure.Message}) — canned fallback.");
                return Canned(npc, rawText, errors: null);
            }

            // Empty/unclosed reply: no repair retry — nothing to repair.
            string text = first.Text ?? string.Empty;
            if (text.Length == 0)
            {
                Log($"[actions] '{npc.Name}': empty reply — canned fallback.");
                return Canned(npc, rawText, errors: null);
            }

            ActionResult result = ActionValidator.Validate(text, validation);
            if (result.Accepted)
            {
                // Includes the empty array: deciding fallback is the caller's.
                return new RaonActionReply(result.Actions, Repaired: false, UsedCannedFallback: false,
                    FallbackText: null, RawText: rawText, Errors: null);
            }

            // One repair retry on the same session, repair prompt appended.
            // Seed +1 wraps at uint.MaxValue (unchecked; practically unreachable).
            uint baseSeed = turn.Seed ?? _options.Seed;
            uint bumpedSeed = baseSeed + 1;
            Log($"[actions] '{npc.Name}': first reply invalid ({result.Errors.Count} error(s): {result.Errors[0].Code} — {result.Errors[0].Message}) — repair retry (seed {baseSeed} → {bumpedSeed}).");

            var repairHistory = new List<ChatTurn>(requestHistory)
            {
                new(ChatRole.User, result.RepairPrompt),
            };
            var repairTurn = new RaonTurnOptions(turn.MaxTokens, bumpedSeed, turn.Grammar);

            Attempt second = await BufferedReplyAsync(session, repairHistory, userContext, repairTurn, ct);
            if (second.Raw is not null)
            {
                rawText = second.Raw; // track last raw text across attempts
            }

            if (second.Failure is not null)
            {
                Log($"[actions] '{npc.Name}': repair reply failed ({second.Failure.GetType().Name}: {second.Failure.Message}) — canned fallback.");
                return Canned(npc, rawText, errors: result.Errors);
            }

            if ((second.Text ?? string.Empty).Length == 0)
            {
                Log($"[actions] '{npc.Name}': repair reply empty — canned fallback.");
                return Canned(npc, rawText, errors: result.Errors);
            }

            ActionResult repaired = ActionValidator.Validate(second.Text!, validation);
            if (repaired.Accepted || repaired.Actions.Count > 0)
            {
                // Invalid actions dropped; the repair reply replaces the first.
                Log($"[actions] '{npc.Name}': repair accepted ({repaired.Actions.Count} sound action(s), {repaired.Errors.Count} dropped).");
                return new RaonActionReply(repaired.Actions, Repaired: true, UsedCannedFallback: false,
                    FallbackText: null, RawText: rawText, Errors: null);
            }

            // Still invalid (parse failure or zero sound actions): canned fallback.
            Log($"[actions] '{npc.Name}': repair still invalid ({repaired.Errors.Count} error(s)) — canned fallback.");
            return Canned(npc, rawText, errors: repaired.Errors);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Backend failure degrades to canned lines; cancellation propagates.
            Log($"[actions] '{npc.Name}': backend failure ({ex.GetType().Name}: {ex.Message}) — canned fallback.");
            return Canned(npc, rawText: null, errors: null);
        }
        finally
        {
            session?.Dispose();
        }
    }

    /// <summary>
    /// One buffered attempt (the protocol parses the array, not a stream).
    /// Cancellation propagates; other failures are captured, keeping partial
    /// chunks in <see cref="Attempt.Raw"/>.
    /// </summary>
    private async Task<Attempt> BufferedReplyAsync(
        IRaonSession session,
        IReadOnlyList<ChatTurn> history,
        string playerText,
        RaonTurnOptions turn,
        CancellationToken ct)
    {
        var chunks = new List<string>();
        try
        {
            await foreach (string chunk in _backend.ReplyAsync(session, history, playerText, turn, ct))
            {
                chunks.Add(chunk);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            string? partial = chunks.Count > 0 ? string.Concat(chunks) : null;
            return new Attempt(ex, partial, null);
        }

        string? raw = chunks.Count > 0 ? string.Concat(chunks) : null;
        return new Attempt(null, raw, raw?.Trim());
    }

    /// <summary>Canned fallback: the profile's first canned line, or a generic line.</summary>
    private static RaonActionReply Canned(
        NpcProfile npc,
        string? rawText,
        IReadOnlyList<ActionValidationError>? errors)
    {
        string line = npc.CannedLines.Count > 0
            ? npc.CannedLines[0]
            : $"{npc.Name} seems lost in thought and says nothing.";
        return new RaonActionReply([], Repaired: false, UsedCannedFallback: true,
            FallbackText: line, RawText: rawText, Errors: errors);
    }

    private void Log(string message) => _options.Log?.Invoke(message);

    /// <summary>One attempt's outcome: failure, untrimmed raw text, trimmed text (nulls when absent).</summary>
    private sealed record Attempt(Exception? Failure, string? Raw, string? Text);
}
