using System.Diagnostics;
using System.Text;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Inference;

namespace LlmRpg.Poc1.Chronicler;

// T6.3 — ChroniclerArcGenerator: the real IArcGenerator riding the
// RaonDialogueEngine (spec §6.2's iterative Chronicler protocol; D7 — the
// seam keeps the LLM path out of Core). POC 1 Phase 6.
//
// §6.2 PROTOCOL (orchestrator clarification 3):
// - call 1: castle pick + quest 1 — the reply's first action is the reserved
//   set_flag 'castle_variant' (the parser enforces first-position per reply),
//   then exactly one add_quest;
// - calls 2..N-1: follow-up messages IN THE SAME SESSION carrying the
//   prior-quest summaries (title + description), each authoring exactly one
//   quest;
// - the final call carries the boss_id requirement (the final theme's boss
//   pool — the parser checks a declared boss against the quest theme's pool).
//
// SESSION (POC simplification): ONE accumulating chronicler session per
// campaign — the engine's session mechanism rides it (in-process: the
// stateful ChatSession accumulates turns; sidecar: the engine's rolling
// record re-sends the history). No §13.5 memory curation.
//
// CASTLE FLAG REPEAT (documented deviation): T6.2's parser requires
// castle_variant as the FIRST action of EVERY reply (it cannot know the call
// position), so the follow-up instructions ask the model to repeat its
// call-1 pick; the generator takes the castle variant from call 1 ONLY and
// ignores the repeats. (A repeat at position != 1 within one reply is
// rejected by the parser itself.)
//
// VALIDATION + REPAIR: every reply → ChroniclerArcParser.Parse (T6.2 — never
// throws) + the session-semantics checks below; invalid → ONE repair retry
// per call (the validation message is sent back in the same session asking
// for a corrected JSON array); retry fails → ABORT the chronicler path
// ([poc1] notice including the message) and fall back to StubArcGenerator
// for the WHOLE arc — the campaign still gets created (exit 0). An
// unexpected engine/IO failure degrades the same way (Generate catches
// everything: the card's contract is "the campaign still gets created").
//
// JSON TAIL TOLERANCE (documented deviation): Raon-1 nano RELIABLY
// mis-closes the FINAL quest's action array on this machine — it closes the
// quest object and then the array WITHOUT the add_quest action object's
// closing '}' (observed tails: ..."}]] / ..."}]} / ..."}]; deterministic —
// the repair retry reproduces the same tail verbatim, so the model cannot
// self-correct). The strict T6.2 parse then fails on the bracket mismatch
// even though the CONTENT is complete and valid. So when the strict parse
// fails, the generator runs ONE deterministic, string-aware bracket-balance
// pass over the parser's extracted span (first '[' to last ']' — mirroring
// ChroniclerArcParser's defensive extraction): a ']' arriving while an
// object '{' is open gets the missing '}' inserted before it; anything
// after the array's TRUE close (depth 0) is dropped (the extra trailing
// character). The repaired span goes back through the SAME T6.2 parser —
// full validation (boss pool, flags, ...) still applies — and CONTENT is
// never touched (bracket structure only). No anomaly (balanced or
// truncated JSON) → no repair; the reply fails naturally → the normal
// repair-retry flow. This is an extra parse attempt beyond the card's
// "parse + validate + one repair retry" — reported per the card's
// definition-of-done; the fallback contract is unchanged.
//
// SESSION-SEMANTICS CHECKS (the parser knows the per-reply subset only —
// call position and campaign shape are THIS generator's job):
// - call 1 must carry the castle_variant flag (the parser enforces its
//   first-position per reply; the generator additionally fixes the castle
//   value from call 1 and ignores repeats on later calls);
// - exactly ONE add_quest per call — N calls × 1 quest = the arc length
//   (the assembled-count invariant rides this; a final defensive check
//   guards the assembly);
// - every quest's dungeon must be "new" — the campaign has no pre-existing
//   dungeons beyond those the arc itself creates, so an existing-id
//   reference is unresolvable (validation failure → repair retry), and
//   sharing an arc-created id would make the factory carve/overwrite the
//   same dungeon file twice (one dungeon per quest, CampaignFactory).
//
// create_dungeon actions: parser-validated, TOLERATED (they pass the
// per-reply contract), but IGNORED at assembly — StoryArcFile carries the
// castle variant + quests only, and the factory carves one dungeon per
// quest; one summary notice prints when any occurred.
//
// ARC LENGTH (documented choice): ArcLengthFor(seed) = 4 + ((seed % 5 + 5)
// % 5) → 4-8 quests — mirrors the stub's 4-8 range (§6.1), deterministic
// given the seed; the +5 guard keeps Environment.TickCount's negative wrap
// (CampaignFactory's seed fallback) inside the range.
//
// ID/CONTENT CONVENTIONS (mirror StubArcGenerator + the card):
// - quest id: q_<slug-from-title>_<n> (1-based; Slug is duplicated below —
//   it is private in Core's stub and Core stays untouched);
// - dungeon id: dg_<theme_id>_<NN:02> per quest index (NN = 2-digit quest
//   number — CampaignFactory's theme regex ^dg_(\w+)_\d{2}$ requires
//   exactly 2 digits);
// - giver "castle_ruler" (§6.1), kind "story", D10 status/visibility
//   (quest 1 active+visible; the rest hidden+invisible), floors from the
//   quest's new_dungeon block;
// - flags → FlagDecl(name, purpose, detail) — a missing detail passes
//   through as an EMPTY string (FlagDecl.Detail is non-null; the card adds
//   no detail rule, the parser passes it through nullable);
// - reward → QuestReward(gold, items → InventoryItem) as authored (a
//   missing item qty deserializes to 0 — no card rule on qty);
// - boss_id as authored (the final call's instruction carries the pool
//   requirement; presence on the final quest is NOT enforced — the
//   verification tolerates its absence, the parser checks pool membership
//   when one IS declared).
//
// BLOCKING (documented deviation): Create is synchronous on the
// IArcGenerator seam. StartAsync (the caller's) is a plain Task — blocked
// directly. The engine's AskAsync is an ASYNC ITERATOR that cannot be
// polled synchronously (empirically verified: MoveNextAsync().GetAwaiter()
// .GetResult() throws InvalidOperationException from the iterator's
// ValueTaskSource, and its DisposeAsync throws NotSupportedException —
// while the headless harness's `await foreach` consumption works), so each
// turn is consumed with `await foreach` inside Task.Run and the CLI thread
// blocks on the Task: CLI context, no SynchronizationContext to deadlock.
//
// ARC SOURCE (orchestrator clarification 3): LastArcSource reports which
// path produced the arc ("chronicler" | "stub"); CreateCommand prints
// "arc source: <value>" after creation (chronicler path only — without
// --chronicler the T5.2 output stays byte-identical).

/// <summary>
/// The real <see cref="IArcGenerator"/>: drives the Raon Chronicler through
/// <see cref="RaonDialogueEngine"/> per §6.2 (iterative calls in one
/// accumulating session), parses each reply with <see
/// cref="ChroniclerArcParser"/> (T6.2), enforces the session-semantics
/// checks above, retries once per invalid call, and falls back to <see
/// cref="StubArcGenerator"/> for the whole arc when the chronicler path
/// aborts.
/// </summary>
internal sealed class ChroniclerArcGenerator : IArcGenerator
{
    private readonly RaonDialogueEngine _engine;
    private readonly string _npcId;

    internal ChroniclerArcGenerator(RaonDialogueEngine engine, NpcProfile profile)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        ArgumentNullException.ThrowIfNull(profile);
        _npcId = profile.Name;
    }

    /// <summary>
    /// Which path produced the last generated arc: "chronicler" (the model
    /// authored it) or "stub" (the chronicler path aborted or was never
    /// taken — <see cref="StubArcGenerator"/> produced it). CreateCommand
    /// prints this as "arc source: &lt;value&gt;" after creation.
    /// </summary>
    internal string LastArcSource { get; private set; } = "stub";

    /// <summary>
    /// The requested arc length, derived deterministically from the campaign
    /// seed: 4 + ((seed % 5 + 5) % 5) → 4-8 quests (mirrors the stub's 4-8
    /// range, §6.1; the guard keeps a negative seed — TickCount's wrap —
    /// inside the range).
    /// </summary>
    internal static int ArcLengthFor(long seed) => 4 + (int)(((seed % 5) + 5) % 5);

    /// <inheritdoc/>
    public StoryArcFile Generate(ArcRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        int arcLength = ArcLengthFor(request.Seed);
        LastArcSource = "stub"; // default until the chronicler path succeeds

        try
        {
            StoryArcFile? arc = TryGenerateChronicler(arcLength);
            if (arc is null)
            {
                // The chronicler path aborted — the notice (including the
                // validation message) is printed by TryGenerateChronicler;
                // the WHOLE arc falls back to the stub (exit 0).
                return new StubArcGenerator().Generate(request);
            }

            LastArcSource = "chronicler";
            return arc;
        }
        catch (Exception ex)
        {
            // Unexpected engine/IO failure: same contract as the validation
            // abort — the campaign still gets created from the stub arc.
            Console.WriteLine(
                $"[poc1] chronicler: unexpected failure ({ex.GetType().Name}: {ex.Message}) "
                + "— falling back to the stub arc.");
            return new StubArcGenerator().Generate(request);
        }
    }

    /// <summary>
    /// The §6.2 iterative loop: <paramref name="arcLength"/> calls in one
    /// accumulating session (call 1 = castle pick + quest 1; the middle
    /// calls carry the prior-quest summaries; the final call carries the
    /// boss_id requirement). Returns the assembled arc, or null when the
    /// chronicler path aborts (the abort notice is printed here).
    /// </summary>
    private StoryArcFile? TryGenerateChronicler(int arcLength)
    {
        var quests = new List<ChroniclerQuest>(arcLength);
        string? castleVariant = null;
        int ignoredDungeonActions = 0;

        for (int call = 1; call <= arcLength; call++)
        {
            Stopwatch sw = Stopwatch.StartNew();
            Console.WriteLine(
                $"[poc1] chronicler: call {call}/{arcLength} ({DescribeCall(call, arcLength)}) — asking…");

            string reply = Ask(BuildCallInstruction(castleVariant, call, arcLength, quests));
            ChroniclerParseResult result = ValidateReplyWithTolerance(reply, call, arcLength);

            if (!result.IsSuccess)
            {
                Console.WriteLine(
                    $"[poc1] chronicler: call {call}/{arcLength} — validation failed: {result.ValidationMessage}");
                Console.WriteLine(
                    $"[poc1] chronicler: call {call}/{arcLength} — one repair retry requested…");

                string retryReply = Ask(BuildRepairInstruction(call, arcLength, result.ValidationMessage!));
                ChroniclerParseResult retry = ValidateReplyWithTolerance(retryReply, call, arcLength);
                if (!retry.IsSuccess)
                {
                    Console.WriteLine(
                        $"[poc1] chronicler: call {call}/{arcLength} — repair failed: {retry.ValidationMessage}");
                    Console.WriteLine(
                        "[poc1] chronicler: aborting the chronicler path "
                        + "— falling back to StubArcGenerator for the whole arc.");
                    return null;
                }

                result = retry;
            }

            // ---- The accepted reply: extract the session outcome. ----
            ChroniclerSetFlagAction? castle = result.Actions
                .OfType<ChroniclerSetFlagAction>()
                .FirstOrDefault(a => a.Flag == ChroniclerArcParser.CastleVariantFlag);
            ChroniclerAddQuestAction questAction = (ChroniclerAddQuestAction)result.Actions
                .Single(a => a is ChroniclerAddQuestAction);
            ignoredDungeonActions += result.Actions
                .OfType<ChroniclerCreateDungeonAction>().Count();

            if (call == 1)
            {
                // The castle variant is fixed by call 1 (the parser
                // guaranteed the flag's first position + a catalog id).
                castleVariant = castle?.Value.GetString();
                Console.WriteLine(
                    $"[poc1] chronicler: call {call}/{arcLength} — accepted in "
                    + $"{sw.Elapsed.TotalSeconds:F1} s (castle_variant={castleVariant})");
            }
            else
            {
                Console.WriteLine(
                    $"[poc1] chronicler: call {call}/{arcLength} — accepted in "
                    + $"{sw.Elapsed.TotalSeconds:F1} s (quest {call}: \"{questAction.Quest.Title}\")");
            }

            quests.Add(questAction.Quest);
        }

        // Generator-level invariant: assembled quest count == requested arc
        // length (unreachable while the per-call "exactly one add_quest"
        // check holds — N calls × 1 quest = arcLength; the guard stays as a
        // safety net, same abort contract).
        if (quests.Count != arcLength || castleVariant is null)
        {
            Console.WriteLine(
                $"[poc1] chronicler: arc assembly failed — {quests.Count} quest(s) for a "
                + $"requested arc length of {arcLength} "
                + $"(castle_variant={(castleVariant ?? "(unset)")}).");
            return null;
        }

        if (ignoredDungeonActions > 0)
        {
            Console.WriteLine(
                $"[poc1] chronicler: note — {ignoredDungeonActions} standalone create_dungeon "
                + "action(s) accepted but ignored (the POC campaign model carries only the "
                + "castle variant and the quests).");
        }

        StoryArcFile arc = Assemble(castleVariant, quests);
        Console.WriteLine(
            $"[poc1] chronicler: arc assembled — {quests.Count} quests, castle_variant={castleVariant}.");
        return arc;
    }

    /// <summary>
    /// Parses one reply and layers the session-semantics checks on top (the
    /// parser knows the per-reply subset only): the castle flag belongs to
    /// call 1 (repeats on later calls are tolerated — the instructions ask
    /// for them because the parser requires first-position per reply — but
    /// ignored by the generator); exactly one add_quest per call; every
    /// quest's dungeon must be "new" (the campaign has no pre-existing
    /// dungeons beyond those the arc itself creates). Returns the parser's
    /// result unchanged on success, or an invalid result carrying the first
    /// session violation (the one repair retry gets one clear error).
    /// </summary>
    private static ChroniclerParseResult ValidateReply(string reply, int call, int arcLength)
    {
        ChroniclerParseResult parsed = ChroniclerArcParser.Parse(reply);
        if (!parsed.IsSuccess)
        {
            return parsed;
        }

        bool castleSeen = parsed.Actions.Any(
            a => a is ChroniclerSetFlagAction { Flag: ChroniclerArcParser.CastleVariantFlag });

        if (call == 1 && !castleSeen)
        {
            // The parser already enforced castle_variant as action 1 of the
            // reply — this guard is belt-and-braces for the session
            // semantics (call 1 picks the castle).
            return ChroniclerParseResult.Invalid(
                $"call 1 must set the reserved '{ChroniclerArcParser.CastleVariantFlag}' flag.");
        }

        var questActions = parsed.Actions.OfType<ChroniclerAddQuestAction>().ToList();
        if (questActions.Count != 1)
        {
            return ChroniclerParseResult.Invalid(
                $"call {call}/{arcLength} must author exactly one quest (add_quest) — got "
                + $"{questActions.Count}. Each reply carries exactly one quest; the arc is "
                + "assembled across the calls.");
        }

        foreach (ChroniclerAddQuestAction questAction in questActions)
        {
            if (questAction.Quest.Dungeon != "new")
            {
                return ChroniclerParseResult.Invalid(
                    $"quest \"{questAction.Quest.Title}\" references dungeon "
                    + $"'{questAction.Quest.Dungeon}' — the POC campaign has no pre-existing "
                    + "dungeons beyond those the arc itself creates: every quest must set "
                    + "\"dungeon\": \"new\" with its own new_dungeon block.");
            }
        }

        return ChroniclerParseResult.Ok(parsed.Actions);
    }

    /// <summary>
    /// <see cref="ValidateReply"/> + the documented JSON tail tolerance (the
    /// file header): on a strict-parse failure, ONE deterministic
    /// bracket-balance pass over the reply's array span; the repaired span
    /// is re-parsed with the SAME T6.2 parser (full validation applies). On
    /// a failed re-parse the ORIGINAL result is kept (its message describes
    /// the model's own output for the repair retry). No bracket anomaly →
    /// the original result unchanged.
    /// </summary>
    private ChroniclerParseResult ValidateReplyWithTolerance(string reply, int call, int arcLength)
    {
        ChroniclerParseResult result = ValidateReply(reply, call, arcLength);
        if (result.IsSuccess)
        {
            return result;
        }

        string? repaired = RepairActionArrayTail(reply);
        if (repaired is null)
        {
            return result;
        }

        ChroniclerParseResult reparsed = ValidateReply(repaired, call, arcLength);
        if (!reparsed.IsSuccess)
        {
            // The repaired text still fails (a content/semantic issue under
            // it) — keep the ORIGINAL result: its message describes the
            // model's own output and goes to the repair retry.
            return result;
        }

        Console.WriteLine(
            $"[poc1] chronicler: call {call}/{arcLength} — tolerating the model's JSON "
            + "tail quirk (harness-side bracket fix; content unchanged).");
        return reparsed;
    }

    /// <summary>
    /// The documented JSON tail tolerance (the file header): a
    /// deterministic, string-aware bracket-balance pass over the parser's
    /// extracted span (first '[' to last ']'). A ']' arriving while an
    /// object '{' is open gets the missing '}' inserted before it; once the
    /// array truly closes (depth 0), everything after it is dropped (the
    /// quirk's extra trailing character). Returns null when there is no
    /// anomaly — valid/balanced JSON, truncated JSON (never fabricate
    /// structure) or a mismatch the pass cannot safely fix (e.g. '}'
    /// against an open '[') — all of those are left to the parser. CONTENT
    /// is never touched: bracket structure only.
    /// </summary>
    private static string? RepairActionArrayTail(string replyText)
    {
        int open = replyText.IndexOf('[');
        int close = replyText.LastIndexOf(']');
        if (open < 0 || close <= open)
        {
            return null;
        }

        string span = replyText[open..(close + 1)];
        var repaired = new StringBuilder(span.Length + 4);
        var openers = new Stack<char>();
        bool inString = false;
        bool escaped = false;
        bool anomaly = false;

        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];

            if (inString)
            {
                // Inside a JSON string: brackets here are content, not
                // structure — pass everything through (escape-aware).
                repaired.Append(c);
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (c == '"')
            {
                inString = true;
                repaired.Append(c);
            }
            else if (c == '{' || c == '[')
            {
                openers.Push(c);
                repaired.Append(c);
            }
            else if (c == '}' || c == ']')
            {
                if (c == ']' && openers.Count > 0 && openers.Peek() == '{')
                {
                    // The quirk: the array tries to close while the
                    // add_quest action object is still open — insert the
                    // missing '}'(s) before the ']'.
                    anomaly = true;
                    while (openers.Count > 0 && openers.Peek() == '{')
                    {
                        openers.Pop();
                        repaired.Append('}');
                    }
                }

                bool matches = openers.Count > 0
                    && (c == '}' ? openers.Peek() == '{' : openers.Peek() == '[');
                if (!matches)
                {
                    // A mismatched/extra closer the pass cannot safely fix
                    // — leave it to the parser (the reply fails naturally).
                    return null;
                }

                openers.Pop();
                repaired.Append(c);

                if (openers.Count == 0)
                {
                    // The array truly closed — everything after it is the
                    // quirk's extra trailing character: drop it. No
                    // anomaly found → nothing to repair (valid JSON).
                    return anomaly ? repaired.ToString() : null;
                }
            }
            else
            {
                repaired.Append(c);
            }
        }

        // End of span with openers remaining: truncated JSON — no repair
        // (the reply fails naturally; the repair never fabricates structure).
        return null;
    }

    /// <summary>
    /// One chronicler turn in the accumulating session: the engine's
    /// <see cref="RaonDialogueEngine.AskAsync"/> is an ASYNC ITERATOR that
    /// cannot be polled synchronously (documented deviation above), so the
    /// reply is consumed with <c>await foreach</c> inside a <see
    /// cref="Task.Run(System.Func{Task})"/> and the CLI thread blocks on the
    /// Task's result. The engine persists a turn only when the enumerable
    /// completes, so the loop runs to its end. Returns the concatenated,
    /// trimmed reply text.
    /// </summary>
    private string Ask(string playerText)
    {
        // Task.Run isolates the async-iterator consumption on the thread pool
        // (the CLI's blocking .GetAwaiter().GetResult() below then waits on a
        // plain Task — safe; no sync context to deadlock). The enumerator is
        // driven to completion inside the async lambda, so the engine's
        // per-turn persistence fires exactly as it does for the headless
        // harness's `await foreach`.
        return Task.Run(async () =>
        {
            var chunks = new List<string>();
            await foreach (string chunk in _engine.AskAsync(_npcId, playerText))
            {
                chunks.Add(chunk);
            }

            return string.Concat(chunks).Trim();
        }).GetAwaiter().GetResult();
    }

    /// <summary>The §6.2 call instructions: call 1 = castle pick + quest 1;
    /// the middle calls carry the prior-quest summaries; the final call adds
    /// the boss_id requirement. Every instruction pins the reply shape the
    /// parser enforces (castle_variant first, then exactly one add_quest —
    /// the follow-ups ask for the call-1 castle repeat; see the header).</summary>
    private static string BuildCallInstruction(
        string? castleVariant, int call, int arcLength, IReadOnlyList<ChroniclerQuest> quests)
    {
        var sb = new StringBuilder();

        if (call == 1)
        {
            sb.AppendLine(
                $"Author quest 1 of {arcLength}. Reply ONLY as the JSON action array: first "
                + "the reserved set_flag 'castle_variant' (value = your castle variant pick), "
                + "then exactly one add_quest for quest 1 (the starter theme, fitting the "
                + "premise and the chosen castle's tone).");
            return sb.ToString();
        }

        // §6.2: prior-quest summaries as the follow-up context.
        sb.AppendLine($"Quests so far ({quests.Count} of {arcLength}):");
        for (int i = 0; i < quests.Count; i++)
        {
            sb.AppendLine($"{i + 1}. \"{quests[i].Title}\" — {quests[i].Description}");
        }

        sb.AppendLine(call == arcLength
            ? $"Now author the FINAL quest {arcLength} of {arcLength}: exactly one add_quest — "
                + "its boss_id must come from the FINAL quest's theme's boss pool (pick the "
                + "theme first, then the boss from its pool; every earlier quest carries "
                + "boss_id null)."
            : $"Now author quest {call} of {arcLength}: exactly one add_quest, continuing the "
                + "tale by narrative consequence.");

        sb.AppendLine(
            "Reply ONLY as the JSON action array: first the reserved set_flag 'castle_variant' "
            + $"(repeat your call-1 pick — the value must be \"{castleVariant}\"), then "
            + "exactly one add_quest.");
        return sb.ToString();
    }

    /// <summary>The repair-retry instruction: the validation error back in
    /// the same session, asking for a corrected JSON array (same request).</summary>
    private static string BuildRepairInstruction(int call, int arcLength, string validationMessage) =>
        "Your previous reply failed validation:\n"
        + validationMessage + "\n"
        + $"Reply again with ONLY the corrected JSON action array for quest {call} of "
        + $"{arcLength} (same request as before).";

    private static string DescribeCall(int call, int arcLength) =>
        call == 1
            ? "castle pick + quest 1"
            : call == arcLength
                ? "final quest (boss_id requirement)"
                : "quest continuation";

    /// <summary>
    /// Composes the <see cref="StoryArcFile"/>: the castle variant from the
    /// parsed call-1 flag value; one <see cref="Quest"/> per chronicler
    /// quest with the stub-mirrored conventions (see the file header): id
    /// q_&lt;slug&gt;_&lt;n&gt; (1-based), dungeon id dg_&lt;theme&gt;_&lt;NN:02&gt;
    /// (CampaignFactory's theme regex), giver/kind/D10 status-visibility,
    /// flags/reward/boss_id as authored.
    /// </summary>
    private static StoryArcFile Assemble(string castleVariant, IReadOnlyList<ChroniclerQuest> quests)
    {
        var composed = new List<Quest>(quests.Count);
        for (int k = 0; k < quests.Count; k++)
        {
            ChroniclerQuest q = quests[k];

            // The per-call check guarantees dungeon == "new"; the parser
            // guarantees the new_dungeon block is then present.
            ChroniclerNewDungeon newDungeon = q.NewDungeon!;

            composed.Add(new Quest(
                Id: $"q_{Slug(q.Title)}_{k + 1}",
                Title: q.Title,
                Description: q.Description,
                Kind: "story",
                Giver: "castle_ruler", // §6.1: story quests are given by the castle Ruler
                Dungeon: $"dg_{newDungeon.ThemeId}_{k + 1:00}", // NN = 2-digit quest number
                Flags: [.. q.Flags.Select(f => new FlagDecl(f.Name, f.Purpose, f.Detail ?? ""))],
                Reward: new QuestReward(
                    q.Reward.Gold,
                    [.. q.Reward.Items.Select(i => new InventoryItem(i.ItemId, i.Qty))]),
                BossId: q.BossId, // as authored
                Status: k == 0 ? "active" : "hidden", // D10
                Visible: k == 0, // D10: only quest 1 is visible until its predecessor completes
                Floors: newDungeon.Floors));
        }

        return new StoryArcFile(castleVariant, composed);
    }

    /// <summary>
    /// Title → slug — mirrors StubArcGenerator's private Slug (duplicated
    /// here because Core stays untouched): lowercase, every non-alphanumeric
    /// character becomes '_', runs of '_' collapse to one, trailing '_' are
    /// trimmed ("Winter's Maw" → "winter_s_maw").
    /// </summary>
    private static string Slug(string title)
    {
        var slug = new StringBuilder(title.Length + 4);
        foreach (char c in title.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                slug.Append(c);
            }
            else if (slug.Length > 0 && slug[^1] != '_')
            {
                slug.Append('_');
            }
        }

        while (slug.Length > 0 && slug[^1] == '_')
        {
            slug.Length--;
        }

        return slug.ToString();
    }
}
