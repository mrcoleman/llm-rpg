using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Models;

namespace LlmRpg.Inference;

/// <summary>
/// Request mode. Dialog is served by RequestAsync; Chronicler and Epilogue
/// by RequestRawAsync (RequestAsync rejects the latter two).
/// </summary>
public enum RaonMode
{
    Dialog,
    Chronicler,
    Epilogue,
}

/// <summary>
/// Dialogue engine: NPC registration, backend fallback (in-process →
/// sidecar → canned lines), per-NPC conversation records, persisted dialog
/// files, and session lifecycle. Only successful turns are persisted.
/// </summary>
/// <remarks>
/// One active NPC session at a time (the in-process executor pins
/// <c>LLamaSeqId.Zero</c>); switching NPC disposes and recreates it.
/// RequestAsync (action-protocol turns, via a lazily-constructed
/// RaonActionEngine over the shared backend) and RequestRawAsync
/// (Chronicler/Epilogue, caller-composed prompts, no validation or
/// persistence) use separate stores: AskAsync keeps its own in-memory
/// record. The registry keys on <c>Id ?? Name</c>.
/// </remarks>
public sealed class RaonDialogueEngine : IDisposable
{
    /// <summary>
    /// Output cap for every dialog turn, including the think block. Unified
    /// at 512 (quest-heavy arrays need the room); a ceiling only — normal
    /// turns stop at EOS, so latency is unchanged.
    /// </summary>
    private const int DialogMaxTokens = 512;

    private const int MaxPerQuestExcerpts = 20;
    private const int DefaultDialogDay = 1;
    private const int ContextTokenBudget = 600;

    // Warmup dummy-generation tunables.
    private const string WarmupProfileName = "warmup";
    private const string WarmupProfilePersona = "Pipeline warmup probe — dummy generation only.";
    private const string WarmupSystemText = "You are a pipeline warmup probe.";
    private const string WarmupPromptText = "OK";

    /// <summary>
    /// Tiny warmup cap: the goal is pipeline warmup (~5.5 s first-request
    /// cost), not content. It includes the think block, so zero chunks
    /// is fine.
    /// </summary>
    private const int WarmupMaxTokens = 64;

    private const uint WarmupSeed = 0;

    /// <summary>Topics that pass <c>&lt;quest_focus&gt;</c> (mirrors ContextBuilder).</summary>
    private static readonly string[] QuestFocusTopics = ["ask_quest", "request_work"];

    /// <summary>
    /// Per-turn seed mask: <c>seed = (campaign seed + turn index) &amp; SeedMask</c>,
    /// where turn index is the persisted rolling turn count (0 on the first
    /// exchange, +2 per exchange). Deterministic from the save, so a reload
    /// replays the same seeds.
    /// </summary>
    private const long SeedMask = 0x7FFF_FFFF;

    private const string ChroniclerProfileName = "chronicler";
    private const string ChroniclerProfilePersona = "Chronicler — arc author and epilogue voice.";

    /// <summary>
    /// Pseudo profile for the raw path (never registered). Its Persona is
    /// unused: the raw path passes <c>history = [System(systemPrompt)]</c>.
    /// </summary>
    private static readonly NpcProfile ChroniclerProfile =
        new(ChroniclerProfileName, ChroniclerProfilePersona);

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
        ChatFamily = ModelChatFamilies.DetectFromPath(options.ModelPath);
    }

    /// <summary>
    /// Chat-protocol family from the model filename (the chronicler adapter
    /// picks the think-aware vs no-think grammar variant). The in-process
    /// backend refines this from GGUF metadata after load.
    /// </summary>
    public ModelChatFamily ChatFamily { get; private set; }

    /// <summary>
    /// Constructs over an externally-owned backend: StartAsync neither
    /// creates nor replaces it, and Dispose leaves it untouched. The
    /// production constructor owns its backend.
    /// </summary>
    public RaonDialogueEngine(RaonOptions options, IRaonBackend backend)
        : this(options)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _ownsBackend = false;
    }

    public string? ActiveBackendName => _backend?.Name;

    public bool IsModelActive => _backend is not null;

    /// <summary>
    /// Register an NPC (required before AskAsync/RequestAsync for it). The
    /// registry key is the profile's Id when present, else its Name.
    /// </summary>
    public void RegisterNpc(NpcProfile npc)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(npc);
        _npcs[RegistryKey(npc)] = npc;
    }

    /// <summary>Replaces the registered NPC roster (e.g. on campaign load).</summary>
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
    /// Initialize the backend per <see cref="RaonOptions.BackendMode"/>.
    /// Never throws for backend failures — degrades to canned lines.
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
            // Injected backend is already active; nothing to create.
            ChatFamily = _backend.ActiveChatFamily ?? ChatFamily;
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
    /// One dummy generation through the active backend so the ~5.5 s
    /// first-request (pipeline/shader warmup) cost never lands on a
    /// gameplay path. Canned mode is a no-op. Best-effort at call sites:
    /// a warmup failure must not fail campaign creation or town entry.
    /// </summary>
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
    /// Stream the NPC's reply (answer text only, thinking stripped). On
    /// failure, canned lines are yielded and the turn is not persisted.
    /// </summary>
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

        // One active session at a time.
        if (_activeSession is null || _activeSessionNpcId != npcId)
        {
            _activeSession?.Dispose();
            _activeSession = await _backend.CreateSessionAsync(npc, cancellationToken);
            _activeSessionNpcId = npcId;
            Log($"[engine] dialogue session for '{npcId}' via {_backend.Name}.");
        }

        var record = GetRecord(npcId);
        var requestHistory = BuildRequestHistory(npc, record);

        // Buffer the reply: C# forbids yield inside try/catch, and a reply
        // is ~1 KB so buffering is cheap (generation latency dominates).
        // True incremental streaming is a follow-up.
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
            // Keep the session: recreating it would wipe accumulated context.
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
    /// Sets the day stamped on appended turns and the save closure invoked
    /// after every successful RequestAsync turn. Later calls replace both;
    /// turns appended before any call use <see cref="DefaultDialogDay"/>.
    /// A null save disables the write (in-memory state still updates).
    /// </summary>
    public void SetDialogContext(int day, Action<DialogFile>? save)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfLessThan(day, 1);
        _dialogDay = day;
        _dialogSave = save;
    }

    /// <summary>
    /// Seeds the NPC's dialog file (null = fresh; nothing is written until
    /// the first successful turn). Any key is accepted — registration is
    /// not required. Later calls replace the entry.
    /// </summary>
    public void LoadDialog(string npcId, DialogFile? file)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(npcId);
        _dialogs[npcId] = file ?? DialogFile.Fresh(npcId);
    }

    /// <summary>
    /// One action-protocol dialog turn: renders the system prompt and
    /// ContextBuilder context, applies the unified DialogMaxTokens cap
    /// (think-inclusive), derives a per-turn seed when configured, and
    /// delegates to RaonActionEngine (fresh session per turn). Successful
    /// turns are persisted with quest tagging on quest-heavy topics;
    /// failed/canned turns persist nothing.
    /// </summary>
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
            // Canned mode: serve a canned line; persist nothing.
            string line = NextCannedReply(npcId, npc).First();
            return new RaonActionReply([], Repaired: false, UsedCannedFallback: true,
                FallbackText: line, RawText: null, Errors: null);
        }

        // The system prompt carries the live story stage so the NPC's
        // stance matches the <story> block in the context.
        CampaignStage stage = ContextBuilder.ResolveStage(context);
        string systemPrompt = PromptTemplates.DialogSystemPrompt(npc, stage);
        string userContext = ContextBuilder.Build(context);

        int estimate = ContextBuilder.EstimateTokens(userContext);
        if (estimate > ContextTokenBudget)
        {
            Log($"[engine] context for '{npcId}' ≈{estimate} tokens — over the ~{ContextTokenBudget}-token dialog budget (§18).");
        }

        DialogFile dialog = GetDialog(npcId); // persisted store, separate from AskAsync's
        IReadOnlyList<ChatTurn> history = ToRequestHistory(dialog, npcId);

        // Quest focus gates the <quest_focus> context; the per-turn seed
        // (when DeriveTurnSeed is on) uses the SeedMask formula. Otherwise
        // null → options.Seed.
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

        // Quest tagging on quest topics only (first visible active quest).
        string? questId = questTopic ? FocusedQuestId(context.World) : null;

        _actionEngine ??= new RaonActionEngine(_backend, _options);
        RaonActionReply reply = await _actionEngine.RequestAsync(
            npc, systemPrompt, userContext, history, validation, turn, ct);

        if (!reply.UsedCannedFallback) // fallback turns persist nothing
        {
            PersistSuccessfulTurn(npcId, playerText, reply, questId);
        }

        return reply;
    }

    /// <summary>
    /// Raw Chronicler/Epilogue call: sends the caller's system prompt and
    /// context straight to the shared backend (one fresh session, buffered).
    /// Unlike RequestAsync: no registry lookup, validation/repair, or
    /// persistence — the Core generator/epilogue writer own parse/validate.
    /// Never serves canned prose.
    /// </summary>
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
        if (_ownsBackend) // injected backends survive: lifecycle belongs to the injector
        {
            _backend?.Dispose();
        }
        _backend = null;
    }

    private async Task<bool> TryStartInProcessAsync(CancellationToken cancellationToken)
    {
        // The backend retries GPU init per backend device (Vulkan/CUDA),
        // then falls back to CPU layers.
        var backend = new InProcessRaonBackend();
        try
        {
            await backend.InitializeAsync(_options, cancellationToken);
            _backend = backend;
            ChatFamily = _backend.ActiveChatFamily ?? ChatFamily;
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
            ChatFamily = _backend.ActiveChatFamily ?? ChatFamily;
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

    /// <summary>Persisted dialog file, created fresh on first touch.</summary>
    private DialogFile GetDialog(string npcKey)
    {
        if (!_dialogs.TryGetValue(npcKey, out var file))
        {
            file = DialogFile.Fresh(npcKey);
            _dialogs[npcKey] = file;
        }
        return file;
    }

    /// <summary>Persona system message + rolling turns (sidecar sends verbatim; in-process ignores it).</summary>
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

    /// <summary>Next canned reply for an NPC, cycled by registry key.</summary>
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

    /// <summary>Registry key: Id when present, else Name.</summary>
    private static string RegistryKey(NpcProfile npc) =>
        string.IsNullOrWhiteSpace(npc.Id) ? npc.Name : npc.Id;

    /// <summary>
    /// Converts the persisted rolling record to request turns: "player" →
    /// User, npcKey → Assistant; Day/QuestId are persistence metadata and
    /// drop. Foreign who values are skipped.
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
    /// First visible quest with status <c>active</c> or
    /// <c>ready_to_turn_in</c> — mirrors ContextBuilder so the tag and the
    /// <c>&lt;quest_focus&gt;</c> block agree; null when none.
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
    /// Appends the player + npc pair to the dialog file and invokes the
    /// save closure. Spoken text is the first DisplayDialogAction text; a
    /// reply without one persists nothing (the pair stays atomic).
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
