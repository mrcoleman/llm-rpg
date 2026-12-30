using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Models;

namespace LlmRpg.Inference;

/// <summary>
/// The request mode (§13.8): which prompt/protocol the engine serves.
/// <see cref="Dialog"/> is served by
/// <see cref="RaonDialogueEngine.RequestAsync"/>; <see cref="Chronicler"/>
/// and <see cref="Epilogue"/> are served by
/// <see cref="RaonDialogueEngine.RequestRawAsync"/> (M6 T2.1).
/// <see cref="RaonDialogueEngine.RequestAsync"/> still rejects both with
/// <see cref="NotSupportedException"/> naming M6 (the D8 behavior the golden
/// harness pins).
/// </summary>
public enum RaonMode
{
    /// <summary>The town dialog mode (§13.3 system prompt + §13.4 context + the action protocol) — served by <see cref="RaonDialogueEngine.RequestAsync"/>.</summary>
    Dialog,

    /// <summary>The chronicler mode (§6.2) — served by <see cref="RaonDialogueEngine.RequestRawAsync"/> (M6).</summary>
    Chronicler,

    /// <summary>The epilogue mode — served by <see cref="RaonDialogueEngine.RequestRawAsync"/> (M6).</summary>
    Epilogue,
}

/// <summary>
/// The dialogue engine: owns NPC registration, backend selection with the
/// fallback chain (in-process → sidecar → canned lines), per-NPC rolling
/// conversation records, the persisted dialog files (§13.5), and session
/// lifecycle.
/// </summary>
/// <remarks>
/// <para>
/// <b>Fallback chain</b> (<see cref="RaonBackendMode.Auto"/>, the default):
/// try the in-process LLamaSharp backend; if initialization throws, spawn the
/// sidecar <c>llama-server</c>; if that also fails, serve canned lines.
/// <see cref="RaonDialogueEngine.AskAsync"/> additionally falls back to
/// canned lines on any per-turn runtime failure (the turn is then not
/// persisted).
/// </para>
/// <para>
/// <b>Scaffold v0 scope</b>: one active NPC session at a time — switching NPC
/// disposes the current session and creates a fresh one (the in-process
/// executor pins <c>LLamaSeqId.Zero</c>; multi-NPC concurrency needs
/// per-NPC contexts or an executor patch — follow-up). Failed turns are not
/// persisted; the in-process session's own history may retain a cleaned
/// partial answer from a failed turn (harmless: the engine record, not the
/// session, feeds the sidecar path).
/// </para>
/// <para>
/// <b>T2.7 growth (M3 §17)</b>: <see cref="RequestAsync"/> serves the
/// action-protocol dialog turns — the §13.3 system prompt + the §13.4
/// context (ContextBuilder) + the NPC's persisted dialog record (§13.5),
/// delegated to a lazily-constructed <see cref="RaonActionEngine"/> over the
/// shared backend (D4: a fresh session per turn; the reply passes through
/// as-is). The persistence hook (D11) appends the successful turn pair and
/// invokes the scene's save closure; failed/canned turns persist nothing
/// (the existing rule). The registry keys on <c>Id ?? Name</c> (D5);
/// <see cref="AskAsync"/> (the scaffold path) keeps its stateful behavior
/// and its OWN in-memory record store — the two stores coexist through M3
/// (AskAsync never reads the dialog store and vice versa).
/// </para>
/// <para>
/// <b>T2.1 growth (M6 §6.2/§13.8)</b>:
/// <see cref="RequestRawAsync"/> serves the Chronicler and Epilogue modes —
/// a caller-composed raw system prompt + rendered context over the SAME
/// shared backend (one fresh session per call, buffered, disposed in
/// <c>finally</c>), with NO registry lookup, NO validator/repair and NO
/// persistence: Core's generator / epilogue writer own parsing, validation
/// and retries (D6/D9). Its pseudo profile (<c>"chronicler"</c>) is private
/// and never registered. The dialog path
/// (<see cref="RequestAsync"/>) is unchanged and keeps throwing for
/// non-Dialog modes (ActionGoldens asserts it).
/// </para>
/// </remarks>
public sealed class RaonDialogueEngine : IDisposable
{
    // ==================================================================
    // T2.7 tunables — ONE constants block (D12's output caps, the §13.5
    // persistence caps + the documented defaults).
    // ==================================================================

    /// <summary>
    /// The output cap for EVERY dialog turn (the cap INCLUDES the think
    /// block). M8 (recorded deviation from D12's 256-dialog ceiling):
    /// UNIFIED at 512 across all topics — the R8.4 / pass-3 corpus showed
    /// the model emitting a full quest array (<c>add_quest</c> with flags +
    /// rewards) on a cap-256 topic: the stream truncated mid-JSON (parse
    /// failure), the repair reply truncated at the SAME cap, and the turn
    /// fell back to canned — the owner's complaint class. The cap is a
    /// CEILING: a normal turn stops at EOS (the grammar closes the array),
    /// so typical latency is unchanged; 512 leaves a full quest array
    /// (~340 tokens measured at the truncation point + the think budget's
    /// ~70) room to finish. D12's quest-heavy bump (ask_quest/request_work
    /// at 512) is subsumed — every topic now carries the roomier ceiling.
    /// </summary>
    private const int DialogMaxTokens = 512;

    /// <summary>The per-quest excerpt cap (§13.5's store 2 — the turns STORED per quest; the last-5 WINDOW is ContextBuilder's job, not this store's).</summary>
    private const int MaxPerQuestExcerpts = 20;

    /// <summary>The day stamped on appended turns when <see cref="SetDialogContext"/> was never called (the documented default — the scene always calls it when the conversation opens).</summary>
    private const int DefaultDialogDay = 1;

    /// <summary>The §18 context-budget alert: the ~600-token dialog budget (ContextBuilder.EstimateTokens' heuristic vs this — the caller-side warning ContextBuilder's remarks assign to T2.7).</summary>
    private const int ContextTokenBudget = 600;

    // ---- M7 T3.3 (§13.1 warmup) — the dummy-generation tunables ----

    /// <summary>The synthetic warmup profile's name — never registered (the warmup path bypasses the registry, the ChroniclerProfile precedent).</summary>
    private const string WarmupProfileName = "warmup";

    /// <summary>The warmup profile's one-line persona (unused — the dummy passes its own system turn).</summary>
    private const string WarmupProfilePersona = "Pipeline warmup probe — dummy generation only.";

    /// <summary>The dummy's system turn — a minimal head System message (both backends honor it, the chronicler raw path's shape).</summary>
    private const string WarmupSystemText = "You are a pipeline warmup probe.";

    /// <summary>The dummy's user message — the shortest prompt that still exercises prefill + decode + the grammar path.</summary>
    private const string WarmupPromptText = "OK";

    /// <summary>The dummy's output cap — tiny on purpose: the goal is the PIPELINE warmup (the ~5.5 s first-request cost, session1 §10.5), not content. The cap INCLUDES the think block, so the dummy may yield zero chunks — fine (the pipeline ran).</summary>
    private const int WarmupMaxTokens = 64;

    /// <summary>The dummy's fixed sampling seed (warmup content is irrelevant; a fixed seed keeps the dummy deterministic — the per-turn §13.1 derivation never touches it).</summary>
    private const uint WarmupSeed = 0;

    /// <summary>The D12 quest-heavy topic set — mirrors ContextBuilder's private QuestFocusTopics (the topics that pass <c>&lt;quest_focus&gt;</c>).</summary>
    private static readonly string[] QuestFocusTopics = ["ask_quest", "request_work"];

    /// <summary>
    /// §13.1's per-turn seed mask (the ChroniclerCallAdapter SeedMask
    /// precedent): keeps the derived seed a non-negative uint. Formula (when
    /// <see cref="RaonOptions.DeriveTurnSeed"/> is on, the game path):
    /// <c>seed = (campaign seed + turn index) &amp; SeedMask</c>, where the
    /// turn index is the persisted turn count in this NPC's rolling dialog
    /// record before the request (<see cref="DialogFile.Rolling"/><c>.Count</c>:
    /// 0 on the first exchange, +2 per persisted exchange, saturating with
    /// the rolling window) — deterministic from the save, so a reload replays
    /// the same seeds. The repair retry bumps this seed +1 (D3,
    /// <see cref="RaonActionEngine"/>).
    /// </summary>
    private const long SeedMask = 0x7FFF_FFFF;

    /// <summary>The synthetic pseudo-NPC name for the raw chronicler/epilogue path (never registered — the raw path bypasses the registry).</summary>
    private const string ChroniclerProfileName = "chronicler";

    /// <summary>The one-line arc-author identity for the raw branch's pseudo profile (its Persona is unused: the raw path supplies the system prompt as history[0]).</summary>
    private const string ChroniclerProfilePersona = "Chronicler — arc author and epilogue voice.";

    /// <summary>
    /// The pseudo profile backing the raw chronicler/epilogue branch: one
    /// fresh session per call is created with it, but its Persona is not
    /// rendered — the raw path passes <c>history = [System(systemPrompt)]</c>
    /// (both backends honor the head System turn). Never registered in the
    /// NPC registry (the raw path performs no lookup).
    /// </summary>
    private static readonly NpcProfile ChroniclerProfile =
        new(ChroniclerProfileName, ChroniclerProfilePersona);

    /// <summary>The pseudo profile backing <see cref="WarmupAsync"/>'s dummy generation (the ChroniclerProfile precedent — never registered; its Persona is unused).</summary>
    private static readonly NpcProfile WarmupProfile =
        new(WarmupProfileName, WarmupProfilePersona);

    private readonly RaonOptions _options;
    private readonly Dictionary<string, NpcProfile> _npcs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ChatTurn>> _records = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _cannedCursors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DialogFile> _dialogs = new(StringComparer.Ordinal);

    private IRaonBackend? _backend;
    private bool _ownsBackend = true;
    private IRaonSession? _activeSession;
    private string? _activeSessionNpcId;
    private RaonActionEngine? _actionEngine;
    private int _dialogDay = DefaultDialogDay;
    private Action<DialogFile>? _dialogSave;
    private bool _started;
    private bool _disposed;

    public RaonDialogueEngine(RaonOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// The backend-injection seam (T2.7's golden harness): constructs the
    /// engine over an EXTERNALLY-OWNED backend — <see cref="StartAsync"/>
    /// neither creates nor replaces it, and <see cref="Dispose"/> leaves it
    /// untouched (the injected backend's lifecycle belongs to its owner —
    /// the harness's SyntheticBackend pattern). The production path uses
    /// the <see cref="RaonDialogueEngine(RaonOptions)"/> constructor (the
    /// engine owns its backend per <see cref="RaonOptions.BackendMode"/>).
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="options"/> or <paramref name="backend"/> is null — a
    /// programmer error.
    /// </exception>
    public RaonDialogueEngine(RaonOptions options, IRaonBackend backend)
        : this(options)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _ownsBackend = false;
    }

    /// <summary>Name of the backend currently serving replies, or null in
    /// canned-lines mode (logs/diagnostics).</summary>
    public string? ActiveBackendName => _backend?.Name;

    /// <summary>True when a real model backend is active.</summary>
    public bool IsModelActive => _backend is not null;

    /// <summary>
    /// Register an NPC. Must be called before <see cref="AskAsync"/> /
    /// <see cref="RequestAsync"/> for that NPC; safe to call any time before
    /// use. The registry key is the profile's <see cref="NpcProfile.Id"/>
    /// when present, else its <see cref="NpcProfile.Name"/> (D5 — the
    /// roster's snake_case ids; the 3-arg scaffold profiles keep keying on
    /// Name, so the canned smoke stays untouched).
    /// </summary>
    public void RegisterNpc(NpcProfile npc)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(npc);
        _npcs[RegistryKey(npc)] = npc;
    }

    /// <summary>
    /// Replaces the registered NPC roster (used when a campaign loads a
    /// theme pack with different NPC identities). Called at title-level
    /// before dialog turns begin.
    /// </summary>
    public void ReplaceNpcs(IEnumerable<NpcProfile> npcs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(npcs);
        _npcs.Clear();
        foreach (NpcProfile npc in npcs)
        {
            ArgumentNullException.ThrowIfNull(npc);
            _npcs[RegistryKey(npc)] = npc;
        }
    }

    /// <summary>
    /// Initialize the inference backend per <see cref="RaonOptions.BackendMode"/>.
    /// Never throws for backend failures — a failed backend degrades to
    /// canned-lines mode (logged via <see cref="RaonOptions.Log"/>).
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            return;
        }
        _started = true;

        if (_backend is not null)
        {
            // The backend-injection seam (the test-only constructor): the
            // backend is already active — StartAsync has nothing to create
            // (the injected backend's lifecycle belongs to its owner).
            Log($"[engine] using {_backend.Name} (injected).");
            return;
        }

        switch (_options.BackendMode)
        {
            case RaonBackendMode.CannedOnly:
                Log("[engine] canned-lines mode (no model).");
                return;

            case RaonBackendMode.InProcessOnly:
                if (!await TryStartInProcessAsync(cancellationToken))
                {
                    Log("[engine] in-process backend unavailable — canned-lines mode.");
                }
                return;

            case RaonBackendMode.SidecarOnly:
                if (!await TryStartSidecarAsync(cancellationToken))
                {
                    Log("[engine] sidecar backend unavailable — canned-lines mode.");
                }
                return;

            case RaonBackendMode.Auto:
            default:
                if (await TryStartInProcessAsync(cancellationToken))
                {
                    return;
                }
                if (await TryStartSidecarAsync(cancellationToken))
                {
                    return;
                }
                Log("[engine] all backends unavailable — canned-lines mode.");
                return;
        }
    }

    /// <summary>
    /// M7 T3.3 — §13.1's pipeline warmup: ONE dummy generation through the
    /// active backend (the synthetic <see cref="WarmupProfile"/>, a minimal
    /// system+user prompt, the tiny <see cref="WarmupMaxTokens"/> cap) so
    /// the ~5.5 s first-request cost (the Vulkan pipeline/shader warmup,
    /// session1 §10.5) never lands on a gameplay path. The GAME loading
    /// screens call this right after <see cref="StartAsync"/>: the town
    /// host runs it on its startup worker BEFORE flipping the EngineReady
    /// flag (DialogScene's gate keeps the first real turn off the dummy
    /// generation); the chronicler adapter runs it behind the campaign
    /// loading screen so the first arc call never pays it. A canned
    /// backend has no pipeline to warm (no-op, logged). Best-effort at the
    /// call sites: a warmup failure must never fail campaign creation or
    /// town entry (the chain's terminal state stays available).
    /// </summary>
    /// <exception cref="InvalidOperationException">The engine was never started — call <see cref="StartAsync"/> first (the RequestAsync precedent).</exception>
    public async Task WarmupAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_started)
        {
            throw new InvalidOperationException("Engine not started — call StartAsync first.");
        }

        if (_backend is null)
        {
            Log("[engine] warmup skipped (canned lines — no pipeline to warm).");
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        using IRaonSession session = await _backend.CreateSessionAsync(WarmupProfile, cancellationToken);
        int chunks = 0;
        await foreach (string chunk in _backend.ReplyAsync(
            session,
            [new ChatTurn(ChatRole.System, WarmupSystemText)],
            WarmupPromptText,
            new RaonTurnOptions(WarmupMaxTokens, WarmupSeed),
            cancellationToken))
        {
            chunks++;
        }

        stopwatch.Stop();
        Log($"[engine] warmup complete ({stopwatch.ElapsedMilliseconds} ms, {chunks} chunk(s)) via {_backend.Name}.");
    }

    /// <summary>
    /// Stream the NPC's reply to the player's message. Chunks are answer text
    /// only (thinking stripped). On backend/runtime failure, canned lines are
    /// yielded instead and the turn is not persisted.
    /// </summary>
    /// <exception cref="KeyNotFoundException">NPC not registered.</exception>
    public async IAsyncEnumerable<string> AskAsync(
        string npcId,
        string playerText,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_npcs.TryGetValue(npcId, out var npc))
        {
            throw new KeyNotFoundException($"NPC '{npcId}' is not registered.");
        }
        if (string.IsNullOrWhiteSpace(playerText))
        {
            throw new ArgumentException("Player text must not be empty.", nameof(playerText));
        }
        if (!_started)
        {
            throw new InvalidOperationException("Engine not started — call StartAsync first.");
        }

        if (_backend is null)
        {
            foreach (var line in NextCannedReply(npcId, npc))
            {
                yield return line;
            }
            yield break;
        }

        // Scaffold v0: one active session at a time (see class remarks).
        if (_activeSession is null || _activeSessionNpcId != npcId)
        {
            _activeSession?.Dispose();
            _activeSession = await _backend.CreateSessionAsync(npc, cancellationToken);
            _activeSessionNpcId = npcId;
            Log($"[engine] dialogue session for '{npcId}' via {_backend.Name}.");
        }

        var record = GetRecord(npcId);
        var requestHistory = BuildRequestHistory(npc, record);

        // Buffer the reply: C# forbids yield inside try/catch, and the 160-token
        // output cap makes buffering cheap (a reply is ~1 KB; generation latency
        // dominates). True incremental streaming is a follow-up.
        var chunks = new List<string>();
        var failed = false;
        try
        {
            await foreach (var chunk in _backend.ReplyAsync(_activeSession, requestHistory, playerText, turn: null, cancellationToken))
            {
                chunks.Add(chunk);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Cancellation propagates; runtime failures degrade to canned lines.
            // The session is kept: the in-process session's history stays
            // self-consistent (ChatSession stores turns even on failure), and
            // recreating it would wipe the NPC's accumulated context.
            failed = true;
            Log($"[engine] reply failed ({ex.GetType().Name}: {ex.Message}) — canned lines.");
        }

        var text = string.Concat(chunks).Trim();
        if (failed)
        {
            foreach (var line in NextCannedReply(npcId, npc))
            {
                yield return line;
            }
            yield break;
        }
        if (text.Length == 0)
        {
            // Model produced no answer (e.g. thinking block never closed).
            Log($"[engine] empty reply from '{npcId}' — canned lines.");
            foreach (var line in NextCannedReply(npcId, npc))
            {
                yield return line;
            }
            yield break;
        }

        foreach (var chunk in chunks)
        {
            yield return chunk;
        }

        // Persist the successful turn (failed turns are not persisted).
        record.Add(new ChatTurn(ChatRole.User, playerText));
        record.Add(new ChatTurn(ChatRole.Assistant, text));
        TrimRecord(record);
    }

    /// <summary>
    /// Sets the dialog-persistence context (D11): the in-game day stamped
    /// on appended turns + the save closure the engine invokes after every
    /// successful <see cref="RequestAsync"/> turn. The scene calls this when
    /// the conversation opens — day from <c>TownState.Meta.Day</c>, save =
    /// <c>file =&gt; host.Repository.WriteDialog(campaignId, file)</c>. A
    /// later call replaces both (last call wins). Turns appended BEFORE this
    /// was ever called carry <see cref="DefaultDialogDay"/> (1).
    /// </summary>
    /// <param name="day">
    /// The in-game day to stamp on appended turns (≥ 1 — a day &lt; 1 would
    /// corrupt the file's turns; the documented bound, the DialogMemory
    /// precedent).
    /// </param>
    /// <param name="save">
    /// The save closure — invoked once per successful turn with the appended
    /// file; null disables the write (the in-memory dialog state updates
    /// regardless).
    /// </param>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="day"/> is &lt; 1.</exception>
    public void SetDialogContext(int day, Action<DialogFile>? save)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfLessThan(day, 1);
        _dialogDay = day;
        _dialogSave = save;
    }

    /// <summary>
    /// Seeds the NPC's dialog file (§13.5 / D11): the scene pre-reads via
    /// <c>SaveRepository.ReadDialog</c> (null = fresh — the file is not
    /// written until the first successful turn's persistence hook fires) and
    /// hands the result here. <paramref name="npcId"/> is the registry key
    /// (<c>Id ?? Name</c>); ANY key is accepted lazily — registration is NOT
    /// required (documented). A later call replaces the entry.
    /// </summary>
    /// <param name="npcId">The registry key of the NPC whose file is seeded.</param>
    /// <param name="file">The pre-read file, or null for a fresh one (<see cref="DialogFile.Fresh"/>).</param>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="npcId"/> is null — a programmer error.</exception>
    public void LoadDialog(string npcId, DialogFile? file)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(npcId);
        _dialogs[npcId] = file ?? DialogFile.Fresh(npcId);
    }

    /// <summary>
    /// One action-protocol dialog turn (§13.3/§13.4/§13.7 — T2.7): renders
    /// the §13.3 system prompt + the §13.4 context (<see cref="ContextBuilder"/>),
    /// picks the unified D12 output cap (M8: <see cref="DialogMaxTokens"/> =
    /// 512 for EVERY topic — the cap INCLUDES the think block), derives the §13.1 per-turn seed when
    /// <see cref="RaonOptions.DeriveTurnSeed"/> is on (campaign seed +
    /// persisted rolling turn count), and delegates to the engine's lazily-constructed
    /// <see cref="RaonActionEngine"/> over the shared backend (D4: a fresh
    /// session per turn; the reply passes through as-is). After a SUCCESSFUL
    /// turn (<c>!UsedCannedFallback</c>) the engine appends the player + npc
    /// pair to the NPC's dialog file (§13.5 — rolling cap =
    /// <see cref="RaonOptions.MaxHistoryTurns"/>·2, the TrimRecord precedent;
    /// per-quest cap = the tunable constant) and invokes the
    /// <see cref="SetDialogContext"/> save closure; failed/canned turns
    /// persist nothing (the existing rule).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Guard set</b> (mirrors <see cref="AskAsync"/>): disposed →
    /// <see cref="ObjectDisposedException"/>; unregistered npcId →
    /// <see cref="KeyNotFoundException"/>; empty playerText →
    /// <see cref="ArgumentException"/>; not started →
    /// <see cref="InvalidOperationException"/>; then mode ≠ Dialog →
    /// <see cref="NotSupportedException"/> naming M6 (D8); then a null
    /// context/validation → <see cref="ArgumentNullException"/> (a programmer
    /// error — the RaonActionEngine precedent).
    /// </para>
    /// <para>
    /// <b>Canned mode</b> (no backend): serves the profile's canned line via
    /// the registry-keyed cursor (the <see cref="AskAsync"/> precedent) as a
    /// fallback reply — no persistence, no save invocation.
    /// </para>
    /// <para>
    /// <b>Quest tagging</b> (§13.5): the appended turns carry the focused
    /// quest's id when the topic is quest-heavy AND a focusable quest exists
    /// (the FIRST visible <c>active</c> or <c>ready_to_turn_in</c> quest —
    /// <see cref="ContextBuilder"/>'s D7 rule + its M4 T4.2 extension);
    /// otherwise the turns are unscoped (the registry's "ship empty" floor).
    /// </para>
    /// </remarks>
    /// <param name="mode">The request mode (§13.8) — Dialog only; Chronicler/Epilogue use <see cref="RequestRawAsync"/>.</param>
    /// <param name="npcId">The registry key (<c>Id ?? Name</c>).</param>
    /// <param name="context">The §13.4 context input — the scene assembles it from the live records (D13).</param>
    /// <param name="playerText">The player's message — persisted verbatim on a successful turn.</param>
    /// <param name="validation">The live campaign state the semantic checks validate against (D13) — passed through untouched.</param>
    /// <param name="ct">Cancellation — propagates (a cancelled turn never persists).</param>
    /// <returns>The turn's outcome — see <see cref="RaonActionReply"/>.</returns>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <exception cref="KeyNotFoundException">The NPC is not registered under <paramref name="npcId"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="playerText"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">The engine is not started — call <see cref="StartAsync"/> first.</exception>
    /// <exception cref="NotSupportedException">The mode is not Dialog — kept for compatibility (Chronicler/Epilogue use <see cref="RequestRawAsync"/>).</exception>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="validation"/> is null.</exception>
    public async Task<RaonActionReply> RequestAsync(
        RaonMode mode,
        string npcId,
        DialogContextInput context,
        string playerText,
        ValidationContext validation,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_npcs.TryGetValue(npcId, out var npc))
        {
            throw new KeyNotFoundException($"NPC '{npcId}' is not registered.");
        }
        if (string.IsNullOrWhiteSpace(playerText))
        {
            throw new ArgumentException("Player text must not be empty.", nameof(playerText));
        }
        if (!_started)
        {
            throw new InvalidOperationException("Engine not started — call StartAsync first.");
        }
        if (mode != RaonMode.Dialog)
        {
            throw new NotSupportedException(
                $"RaonMode.{mode} arrives in M6 — M3 ships the Dialog mode only (D8).");
        }
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(validation);

        if (_backend is null)
        {
            // Canned mode (the AskAsync precedent): the registry-keyed
            // cursor serves the profile's canned line; the turn persists
            // NOTHING (the failed/canned-turn rule).
            string line = NextCannedReply(npcId, npc).First();
            return new RaonActionReply([], Repaired: false, UsedCannedFallback: true,
                FallbackText: line, RawText: null, Errors: null);
        }

        // ---- The model path (D4's stateless shape) ----
        // M8 story/dialogue depth: the system prompt carries the campaign's
        // live story stage (opening/early/late/final/complete) so the NPC's
        // stance toward the party matches the <story> block in the context.
        CampaignStage stage = ContextBuilder.ResolveStage(context);
        string systemPrompt = PromptTemplates.DialogSystemPrompt(npc, stage);
        string userContext = ContextBuilder.Build(context);

        // §18's context-budget alert (ContextBuilder's remarks assign the
        // caller-side warning to T2.7): the ~600-token dialog budget.
        int estimate = ContextBuilder.EstimateTokens(userContext);
        if (estimate > ContextTokenBudget)
        {
            Log($"[engine] context for '{npcId}' ≈{estimate} tokens — over the ~{ContextTokenBudget}-token dialog budget (§18).");
        }

        // The §13.5 rolling record feeds the request (the dialog store —
        // AskAsync's in-memory record is a SEPARATE store, P5).
        DialogFile dialog = GetDialog(npcId);
        IReadOnlyList<ChatTurn> history = ToRequestHistory(dialog, npcId);

        // M8: the output cap is UNIFIED across topics (DialogMaxTokens — the
        // constants block; D12's quest-heavy bump is subsumed). The quest
        // focus still gates the §13.4 <quest_focus> context (ContextBuilder's
        // topic set). §13.1's per-turn seed when DeriveTurnSeed is on (the
        // game path): campaign seed + the persisted rolling turn count (the
        // SeedMask constants block formula); otherwise null → options.Seed.
        // The repair path bumps the seed +1 inside RaonActionEngine (D3).
        bool questTopic = QuestFocusTopics.Contains(context.TopicId, StringComparer.Ordinal);
        int maxTokens = DialogMaxTokens;
        uint? seed = _options.DeriveTurnSeed
            ? (uint)((context.Meta.Seed + dialog.Rolling.Count) & SeedMask)
            : null;
        string seedText = seed is { } derivedSeed
            ? derivedSeed.ToString(CultureInfo.InvariantCulture)
            : $"{_options.Seed.ToString(CultureInfo.InvariantCulture)} (default)";
        Log($"[engine] '{npcId}': cap {maxTokens}, seed {seedText}, topic '{context.TopicId}'.");
        var turn = new RaonTurnOptions(maxTokens, seed);

        // §13.5's quest tagging: the focused quest's id (the FIRST visible
        // active quest — ContextBuilder's D7 rule) on quest topics only.
        string? questId = questTopic ? FocusedQuestId(context.World) : null;

        // The lazily-constructed action engine over the shared backend +
        // options (never disposed by the engine — it is not disposable).
        _actionEngine ??= new RaonActionEngine(_backend, _options);
        RaonActionReply reply = await _actionEngine.RequestAsync(
            npc, systemPrompt, userContext, history, validation, turn, ct);

        // The persistence hook (D11): a successful turn appends the pair +
        // invokes the save; a fallback turn persists NOTHING (the failed-turn rule).
        if (!reply.UsedCannedFallback)
        {
            PersistSuccessfulTurn(npcId, playerText, reply, questId);
        }

        return reply;
    }

    /// <summary>
    /// One raw chronicler/epilogue generation call (M6 T2.1): sends the
    /// caller's complete system prompt + rendered context straight to the
    /// shared backend and returns the raw reply text. Unlike
    /// <see cref="RequestAsync"/> this path does NO registry lookup, NO
    /// player-text guard, NO <see cref="ActionValidator"/> validation/repair
    /// retry, NO persistence and NO <see cref="SetDialogContext"/> save
    /// invocations — the Core generator (T1.2) and epilogue writer (T1.3)
    /// own parse/validate/retry (D6/D9). One call = one fresh session (D4's
    /// stateless shape), buffered and disposed in <c>finally</c>.
    /// </summary>
    /// <remarks>
    /// <b>Guard order:</b> disposed → <see cref="ObjectDisposedException"/>;
    /// mode not <see cref="RaonMode.Chronicler"/>/<see cref="RaonMode.Epilogue"/>
    /// → <see cref="ArgumentOutOfRangeException"/> (Dialog is not served on
    /// the raw path — use <see cref="RequestAsync"/>); not started →
    /// <see cref="InvalidOperationException"/>; null
    /// prompt/context/turn → <see cref="ArgumentNullException"/>; no active
    /// backend → <see cref="InvalidOperationException"/> ("no model" — never
    /// canned prose on the raw path). Non-cancellation backend exceptions
    /// propagate (the generator retries, D6); cancellation propagates.
    /// </remarks>
    /// <param name="mode">Chronicler or Epilogue — the raw path's two modes.</param>
    /// <param name="systemPrompt">The complete system prompt (the Core prompt + the shared schema block, composed by the caller).</param>
    /// <param name="userContext">The rendered per-call context, passed as the reply's player text.</param>
    /// <param name="turn">Per-request overrides (cap + seed, D3) — passed through verbatim.</param>
    /// <param name="ct">Cancellation — propagates.</param>
    /// <returns>
    /// A <see cref="RaonActionReply"/> with no actions and
    /// <see cref="RaonActionReply.RawText"/> carrying the untrimmed chunk
    /// concatenation (null when the backend emitted no chunks).
    /// </returns>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> is neither Chronicler nor Epilogue.</exception>
    /// <exception cref="InvalidOperationException">The engine is not started, or no model backend is active.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="systemPrompt"/>, <paramref name="userContext"/> or <paramref name="turn"/> is null.</exception>
    public async Task<RaonActionReply> RequestRawAsync(
        RaonMode mode,
        string systemPrompt,
        string userContext,
        RaonTurnOptions turn,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (mode is not (RaonMode.Chronicler or RaonMode.Epilogue))
        {
            throw new ArgumentOutOfRangeException(
                nameof(mode), mode,
                $"RaonMode.{mode} is not served on the raw chronicler/epilogue path — use RequestAsync for Dialog.");
        }
        if (!_started)
        {
            throw new InvalidOperationException("Engine not started — call StartAsync first.");
        }
        ArgumentNullException.ThrowIfNull(systemPrompt);
        ArgumentNullException.ThrowIfNull(userContext);
        ArgumentNullException.ThrowIfNull(turn);
        if (_backend is null)
        {
            throw new InvalidOperationException("no model");
        }

        IRaonBackend backend = _backend;
        var history = new List<ChatTurn> { new(ChatRole.System, systemPrompt) };
        var chunks = new List<string>();
        IRaonSession? session = null;
        try
        {
            Log($"[engine] raw {mode} call via {backend.Name}.");
            session = await backend.CreateSessionAsync(ChroniclerProfile, ct);
            await foreach (string chunk in backend.ReplyAsync(session, history, userContext, turn, ct))
            {
                chunks.Add(chunk);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log($"[engine] raw {mode} call failed ({ex.GetType().Name}: {ex.Message}).");
            throw;
        }
        finally
        {
            session?.Dispose();
        }

        string? raw = chunks.Count > 0 ? string.Concat(chunks) : null;
        if (raw is null)
        {
            Log($"[engine] raw {mode} call returned no text.");
        }
        return new RaonActionReply([], Repaired: false, UsedCannedFallback: false,
            FallbackText: null, RawText: raw, Errors: null);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _activeSession?.Dispose();
        _activeSession = null;
        if (_ownsBackend)
        {
            // The engine owns its backend (the normal path) — dispose it.
            // An INJECTED backend survives (the seam's ownership contract:
            // its lifecycle belongs to the injector).
            _backend?.Dispose();
        }
        _backend = null;
    }

    private async Task<bool> TryStartInProcessAsync(CancellationToken cancellationToken)
    {
        // InProcessRaonBackend itself retries GPU init per Vulkan device and
        // falls back to CPU when GPU context creation fails.
        var backend = new InProcessRaonBackend();
        try
        {
            await backend.InitializeAsync(_options, cancellationToken);
            _backend = backend;
            Log($"[engine] using {_backend.Name}.");
            return true;
        }
        catch (Exception ex)
        {
            Log($"[engine] in-process backend failed to initialize ({ex.GetType().Name}: {ex.Message}).");
            backend.Dispose();
            return false;
        }
    }

    private async Task<bool> TryStartSidecarAsync(CancellationToken cancellationToken)
    {
        if (await TryStartSidecarWithOptionsAsync(_options, cancellationToken))
        {
            return true;
        }

        if (_options.GpuLayerCount > 0)
        {
            Log($"[engine] sidecar GPU init failed — retrying sidecar on CPU (gpuLayers=0).");
            if (await TryStartSidecarWithOptionsAsync(_options.WithGpuLayerCount(0), cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<bool> TryStartSidecarWithOptionsAsync(RaonOptions options, CancellationToken cancellationToken)
    {
        var backend = new SidecarRaonBackend();
        try
        {
            await backend.InitializeAsync(options, cancellationToken);
            _backend = backend;
            Log($"[engine] using {_backend.Name}.");
            return true;
        }
        catch (Exception ex)
        {
            Log($"[engine] sidecar backend failed to initialize ({ex.GetType().Name}: {ex.Message}).");
            backend.Dispose();
            return false;
        }
    }

    private List<ChatTurn> GetRecord(string npcId)
    {
        if (!_records.TryGetValue(npcId, out var record))
        {
            record = [];
            _records[npcId] = record;
        }
        return record;
    }

    /// <summary>
    /// The NPC's persisted dialog file (§13.5) — created fresh on first
    /// touch (the GetRecord precedent): a missing entry means the NPC has no
    /// persisted conversation yet (empty stores). Keyed by the registry key
    /// (<c>Id ?? Name</c>).
    /// </summary>
    private DialogFile GetDialog(string npcKey)
    {
        if (!_dialogs.TryGetValue(npcKey, out var file))
        {
            file = DialogFile.Fresh(npcKey);
            _dialogs[npcKey] = file;
        }
        return file;
    }

    /// <summary>Persona system message + the NPC's rolling turns (the record
    /// is already trimmed; the sidecar backend sends this verbatim, the
    /// in-process backend ignores it).</summary>
    private IReadOnlyList<ChatTurn> BuildRequestHistory(NpcProfile npc, List<ChatTurn> record)
    {
        var history = new List<ChatTurn>(record.Count + 1) { new(ChatRole.System, npc.Persona) };
        history.AddRange(record);
        return history;
    }

    /// <summary>Keep at most <see cref="RaonOptions.MaxHistoryTurns"/>
    /// user/assistant pairs in the rolling record.</summary>
    private void TrimRecord(List<ChatTurn> record)
    {
        var max = Math.Max(1, _options.MaxHistoryTurns) * 2;
        if (record.Count > max)
        {
            record.RemoveRange(0, record.Count - max);
        }
    }

    /// <summary>
    /// Next canned fallback reply for an NPC (cycled in order, keyed by the
    /// registry key — <c>Id ?? Name</c>, D5; a generic line when the profile
    /// defines none).
    /// </summary>
    private IEnumerable<string> NextCannedReply(string npcKey, NpcProfile npc)
    {
        if (npc.CannedLines.Count == 0)
        {
            yield return $"{npc.Name} seems lost in thought and says nothing.";
            yield break;
        }
        var index = _cannedCursors.TryGetValue(npcKey, out var i) ? i : 0;
        _cannedCursors[npcKey] = (index + 1) % npc.CannedLines.Count;
        yield return npc.CannedLines[index];
    }

    /// <summary>
    /// The registry key (D5): the profile's <see cref="NpcProfile.Id"/> when
    /// present, else its <see cref="NpcProfile.Name"/> (NpcProfile's
    /// documented degradation — the 3-arg scaffold profiles keep keying on
    /// Name, so the canned smoke stays untouched).
    /// </summary>
    private static string RegistryKey(NpcProfile npc) =>
        string.IsNullOrWhiteSpace(npc.Id) ? npc.Name : npc.Id;

    /// <summary>
    /// Converts the NPC's persisted rolling record (§13.5 store 1) into
    /// request turns: <c>Who == "player"</c> → User, <c>Who == npcKey</c> →
    /// Assistant (§13.4's who contract); Day/QuestId drop for the request
    /// (they are persistence metadata, not model context). A turn with ANY
    /// OTHER who (a foreign line in a seeded file) is skipped — it never
    /// conditions this NPC's reply (documented).
    /// </summary>
    private static IReadOnlyList<ChatTurn> ToRequestHistory(DialogFile file, string npcKey)
    {
        var turns = new List<ChatTurn>(file.Rolling.Count);
        foreach (DialogTurn turn in file.Rolling)
        {
            if (turn.Who == "player")
            {
                turns.Add(new ChatTurn(ChatRole.User, turn.Text));
            }
            else if (turn.Who == npcKey)
            {
                turns.Add(new ChatTurn(ChatRole.Assistant, turn.Text));
            }
        }
        return turns;
    }

    /// <summary>
    /// The focused quest's id — the FIRST VISIBLE quest in world order
    /// whose status is <c>active</c> or <c>ready_to_turn_in</c>
    /// (<see cref="ContextBuilder"/>'s D7 rule including its M4 T4.2
    /// extension, mirrored exactly so the tag and the
    /// <c>&lt;quest_focus&gt;</c> block agree — the §11.3 step 4 turn runs
    /// with the story quest <c>ready_to_turn_in</c>); null when no focusable
    /// quest exists (the documented degradation — nothing to tag). The
    /// caller filters on the quest topics (D12's quest-heavy set).
    /// </summary>
    private static string? FocusedQuestId(WorldState world)
    {
        foreach (QuestEntry entry in world.Quests)
        {
            if (entry.Visible && (entry.Status == "active" || entry.Status == "ready_to_turn_in"))
            {
                return entry.Id;
            }
        }
        return null;
    }

    /// <summary>
    /// The persistence hook (D11): appends the player + npc turn pair to the
    /// NPC's dialog file (§13.5 — rolling cap =
    /// <see cref="RaonOptions.MaxHistoryTurns"/>·2, the TrimRecord precedent;
    /// per-quest cap = <see cref="MaxPerQuestExcerpts"/>) and invokes the
    /// save closure when set (the in-memory state updates regardless).
    /// JUDGMENT CALL (documented): the spoken text = the FIRST
    /// <see cref="DisplayDialogAction"/> text in the reply; a successful
    /// reply WITHOUT one (e.g. <c>[]</c> or state-actions-only) persists
    /// NOTHING — the player/npc pair stays atomic.
    /// </summary>
    private void PersistSuccessfulTurn(string npcKey, string playerText, RaonActionReply reply, string? questId)
    {
        string? spoken = null;
        foreach (GameAction action in reply.Actions)
        {
            if (action is DisplayDialogAction dialog && !string.IsNullOrWhiteSpace(dialog.Text))
            {
                spoken = dialog.Text;
                break;
            }
        }

        if (spoken is null)
        {
            Log($"[engine] '{npcKey}': successful turn without display_dialog text — nothing persisted.");
            return;
        }

        int maxRolling = Math.Max(1, _options.MaxHistoryTurns) * 2;
        DialogFile file = GetDialog(npcKey);
        file = DialogMemory.Append(file, new DialogTurn("player", playerText, _dialogDay, questId),
            maxRolling, MaxPerQuestExcerpts);
        file = DialogMemory.Append(file, new DialogTurn(npcKey, spoken, _dialogDay, questId),
            maxRolling, MaxPerQuestExcerpts);
        _dialogs[npcKey] = file;

        if (_dialogSave is not null)
        {
            _dialogSave.Invoke(file);
        }

        Log($"[engine] '{npcKey}': dialog persisted (day {_dialogDay}, quest '{questId ?? "(unscoped)"}').");
    }

    private void Log(string message) => _options.Log?.Invoke(message);
}
