using LlmRpg.Core.Actions;

namespace LlmRpg.Inference;

// RaonActionEngine (M3 T2.6, spec §13.7 / §13.2 / §13.1 — the action-protocol
// chain, D1/D3/D4): one request = history build (§13.3 system prompt + the
// NPC's rolling record + the §13.4 user context — D4's stateless shape) →
// IRaonBackend.ReplyAsync (buffered; caps/seed via turn) → parse the array
// AFTER </think> (the backend already stripped the reasoning — ThinkStripper,
// §13.1; an empty/unclosed result is a failure) → ActionValidator.Validate
// (§13.7 steps 1–3) → on errors: ONE repair retry (§13.7 step 4 / D3 — the
// RepairPrompt appended to the history + the seed bumped +1) → still invalid:
// the D1 interpretation (a parse failure or ZERO sound actions → canned
// fallback for that NPC; a MIXED array drops the invalid actions and the
// sound rest executes via the caller) + the §18 event log via
// RaonOptions.Log.
//
// Session shape (D4): one RequestAsync = one turn = one FRESH session
// (CreateSessionAsync per call, disposed in finally — the reply is fully
// buffered before disposal). The engine is NOT disposable: the backend's
// lifecycle belongs to its owner (the T2.7/T3.2 wiring).
//
// HISTORY CONDITIONING (T2.10 — the former in-process "known limitation" is
// FIXED): the §13.3 system prompt + the rolling record + the §13.4 context +
// the §13.7 repair prompt now reach BOTH backends. The SIDECAR sends history
// verbatim; the IN-PROCESS backend re-renders history fresh per turn
// (stateless-per-turn, sidecar parity — T2.10 fork a1: a session-owned
// context, reset per turn via MemoryClear, so the repair retry re-renders
// from history with no accumulation on top of the first reply). The
// in-process path is no longer limited to persona + context XML: the §13.3
// prompt (history[0]) and the repair prompt (an appended history turn)
// condition the model.
//
// Threading: RequestAsync is caller-driven engine work — run it on a
// thread-pool task and consume the completed RaonActionReply via buffered
// state (Game1's _sync pattern); never on the render thread (§13.7's
// render-thread contract).

/// <summary>
/// The outcome of one <see cref="RaonActionEngine.RequestAsync"/> turn
/// (§13.7's chain). Field semantics (pinned — the golden harness asserts
/// them):
/// </summary>
/// <param name="Actions">
/// The SOUND subset to execute — the executor executes exactly this list
/// (it never re-validates). EMPTY when the turn fell back to canned or the
/// reply failed to parse (D1).
/// </param>
/// <param name="Repaired">
/// True iff a repair retry ran AND its result was accepted (the repaired
/// reply validated clean, or its sound subset was non-empty per D1's
/// mixed-array rule). False when no repair ran or the repair result was
/// not accepted.
/// </param>
/// <param name="UsedCannedFallback">
/// True iff the turn ended in canned (a parse failure, a backend failure,
/// an empty reply, or still-invalid with zero sound actions after the one
/// repair retry).
/// </param>
/// <param name="FallbackText">
/// The canned line served — the profile's FIRST <see
/// cref="NpcProfile.CannedLines"/> entry (the pinned deterministic
/// selection: stateless, D4's per-turn shape; the roster guarantees ≥2
/// lines, and an empty profile degrades to the generic line — the
/// <see cref="RaonDialogueEngine"/>'s canned-mode precedent). Null when no
/// fallback ran.
/// </param>
/// <param name="RawText">
/// The LAST raw model text received across attempts — the untrimmed chunk
/// concatenation (partial text survives a mid-stream backend failure; an
/// attempt that received no chunks does not clear an earlier attempt's
/// text). Null when no attempt received any chunks. The §18
/// corpus/debug artifact.
/// </param>
/// <param name="Errors">
/// Null when the final outcome was accepted (or no validation ran at all —
/// backend failure / empty reply); otherwise the errors of the final
/// validation attempt (post-repair when the repair reply validated; when
/// the repair attempt failed without validating, the FIRST attempt's errors
/// carry over — the last known diagnostics).
/// </param>
public sealed record RaonActionReply(
    IReadOnlyList<GameAction> Actions,
    bool Repaired,
    bool UsedCannedFallback,
    string? FallbackText,
    string? RawText,
    IReadOnlyList<ActionValidationError>? Errors);

/// <summary>
/// The §13.7 action-request engine (M3 T2.6): drives the
/// request → parse → validate → repair → fallback chain over a shared
/// <see cref="IRaonBackend"/> + <see cref="RaonOptions"/> (constructed by
/// the <see cref="RaonDialogueEngine"/> wiring, T2.7). See the file comment
/// for the chain, the D4 session shape and the history conditioning
/// (T2.10 — both backends now honor the request history).
/// </summary>
public sealed class RaonActionEngine
{
    private readonly IRaonBackend _backend;
    private readonly RaonOptions _options;

    /// <summary>
    /// Shares the backend + options with the dialogue engine (neither is
    /// owned nor disposed here — the backend's lifecycle belongs to the
    /// engine's owner).
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="backend"/> or <paramref name="options"/> is null.
    /// </exception>
    public RaonActionEngine(IRaonBackend backend, RaonOptions options)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// Drives ONE action-request turn (§13.7's chain): a fresh session (D4),
    /// the buffered backend reply, parse+validate, ONE repair retry on
    /// errors (the §13.7 RepairPrompt appended to the history + the seed
    /// bumped +1, D3), and the D1 fallback when the turn still ends
    /// invalid. The caller's <paramref name="history"/> list is never
    /// mutated.
    /// </summary>
    /// <param name="npc">
    /// The NPC the turn talks for — its canned lines serve the fallback.
    /// </param>
    /// <param name="systemPrompt">
    /// The §13.3 system prompt — heads the request history as the System
    /// turn (BOTH backends receive it: the sidecar sends it verbatim; the
    /// in-process backend re-renders history per turn — T2.10).
    /// </param>
    /// <param name="userContext">
    /// The §13.4 context XML — the reply request's player text.
    /// </param>
    /// <param name="history">
    /// The NPC's rolling record (§13.5) — appended after the system turn.
    /// </param>
    /// <param name="validation">
    /// The live campaign state the semantic checks validate against (D13).
    /// </param>
    /// <param name="turn">
    /// Per-request overrides (D3) — passed through verbatim on the first
    /// attempt; the repair retry preserves <c>MaxTokens</c> and bumps the
    /// seed +1 (<c>null</c> fields resolve to the <see cref="RaonOptions"/>
    /// defaults inside the backend).
    /// </param>
    /// <param name="ct">Cancellation — propagates (a cancelled turn never falls back).</param>
    /// <returns>The turn's outcome — see <see cref="RaonActionReply"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Any reference argument is null — a programmer error.
    /// </exception>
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

        // History build (D4's stateless shape): the §13.3 system prompt
        // heads the request, the rolling record (§13.5) follows. The
        // caller's list is never mutated.
        var requestHistory = new List<ChatTurn>(history.Count + 1)
        {
            new(ChatRole.System, systemPrompt),
        };
        requestHistory.AddRange(history);

        IRaonSession? session = null;
        try
        {
            // D4: one turn = one FRESH session; the reply is fully buffered
            // before disposal (finally).
            session = await _backend.CreateSessionAsync(npc, ct);

            // ---- Attempt 1 (§13.7 steps 1–3) ----
            Attempt first = await BufferedReplyAsync(session, requestHistory, userContext, turn, ct);
            string? rawText = first.Raw;

            if (first.Failure is not null)
            {
                Log($"[actions] '{npc.Name}': reply failed ({first.Failure.GetType().Name}: {first.Failure.Message}) — canned fallback.");
                return Canned(npc, rawText, errors: null);
            }

            // Empty/unclosed reply (ThinkStripper emitted nothing — e.g. the
            // thinking block never closed, §13.1): a failure with NO repair
            // retry (there is nothing to repair; RaonDialogueEngine's
            // empty-reply precedent).
            string text = first.Text ?? string.Empty;
            if (text.Length == 0)
            {
                Log($"[actions] '{npc.Name}': empty reply — canned fallback.");
                return Canned(npc, rawText, errors: null);
            }

            ActionResult result = ActionValidator.Validate(text, validation);
            if (result.Accepted)
            {
                // Includes the empty action array ([]): Accepted with zero
                // actions — the executor's D1 fallback decision is the
                // CALLER's (ActionValidator's pinned reading), not the
                // engine's.
                return new RaonActionReply(result.Actions, Repaired: false, UsedCannedFallback: false,
                    FallbackText: null, RawText: rawText, Errors: null);
            }

            // ---- ONE repair retry (§13.7 step 4 / D3) ----
            // ANY first-reply error — including a mixed array's — triggers
            // the single retry; the retry is a SECOND ReplyAsync on the SAME
            // session (D4) with the RepairPrompt appended to the history and
            // the SAME player text. Seed bump: (turn.Seed ?? options.Seed)
            // + 1 — uint arithmetic WRAPS at uint.MaxValue (unchecked); the
            // overflow edge is practically unreachable (the base seed would
            // have to be 4,294,967,295) and the repair prompt reshapes the
            // generation regardless (D3's sidecar note).
            uint baseSeed = turn.Seed ?? _options.Seed;
            uint bumpedSeed = baseSeed + 1;
            Log($"[actions] '{npc.Name}': first reply invalid ({result.Errors.Count} error(s): {result.Errors[0].Code} — {result.Errors[0].Message}) — repair retry (seed {baseSeed} → {bumpedSeed}).");

            var repairHistory = new List<ChatTurn>(requestHistory)
            {
                new(ChatRole.User, result.RepairPrompt),
            };
            var repairTurn = new RaonTurnOptions(turn.MaxTokens, bumpedSeed);

            Attempt second = await BufferedReplyAsync(session, repairHistory, userContext, repairTurn, ct);
            if (second.Raw is not null)
            {
                // RawText tracks the LAST raw text received across attempts.
                rawText = second.Raw;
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
                // Sound subset non-empty (or the empty array — Accepted):
                // accepted with Repaired == true; the invalid actions are
                // dropped (D1's per-action rule) and the FIRST reply is
                // discarded whole (the repair reply replaces it).
                Log($"[actions] '{npc.Name}': repair accepted ({repaired.Actions.Count} sound action(s), {repaired.Errors.Count} dropped).");
                return new RaonActionReply(repaired.Actions, Repaired: true, UsedCannedFallback: false,
                    FallbackText: null, RawText: rawText, Errors: null);
            }

            // Still invalid — a parse failure or ZERO sound actions → the D1
            // canned fallback for the whole turn (§13.7 step 5 + the §18
            // event log above).
            Log($"[actions] '{npc.Name}': repair still invalid ({repaired.Errors.Count} error(s)) — canned fallback.");
            return Canned(npc, rawText, errors: repaired.Errors);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Session creation (or an unexpected failure) — a backend
            // failure degrades to canned lines (the IRaonBackend contract);
            // cancellation propagates untouched.
            Log($"[actions] '{npc.Name}': backend failure ({ex.GetType().Name}: {ex.Message}) — canned fallback.");
            return Canned(npc, rawText: null, errors: null);
        }
        finally
        {
            session?.Dispose();
        }
    }

    /// <summary>
    /// One buffered backend attempt (§13.2: the protocol parses the ARRAY,
    /// not a stream — RaonDialogueEngine's buffering precedent; a reply is
    /// ~1 KB, generation latency dominates). Chunks are answer text only
    /// (reasoning stripped upstream, §13.1). Cancellation propagates; any
    /// other backend failure is captured (partial chunks received before a
    /// mid-stream failure survive in <see cref="Attempt.Raw"/>).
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

    /// <summary>
    /// The D1 canned fallback reply: the profile's FIRST canned line (the
    /// pinned deterministic selection — stateless, D4's per-turn shape); an
    /// empty profile degrades to the generic line (the
    /// <see cref="RaonDialogueEngine"/>'s canned-mode precedent).
    /// </summary>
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

    /// <summary>
    /// One buffered backend attempt's outcome: <see cref="Failure"/> the
    /// (non-cancellation) backend exception, null when the stream completed;
    /// <see cref="Raw"/> the raw text as received — the untrimmed chunk
    /// concatenation, null when no chunks arrived (a mid-stream failure
    /// keeps the partial text); <see cref="Text"/> the trimmed raw text
    /// (null when no chunks arrived).
    /// </summary>
    private sealed record Attempt(Exception? Failure, string? Raw, string? Text);
}
