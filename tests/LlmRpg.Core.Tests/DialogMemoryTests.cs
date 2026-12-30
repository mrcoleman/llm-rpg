using System.Text.Json;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for the §13.5 dialog memory (M3 T1.4) — DialogMemory.Append and
// the repository's dialog IO:
//
//   - BOTH stores trim OLDEST-OUT: the rolling record at maxRolling AND
//     the per-quest excerpts at maxPerQuest (§13.5's two stores; the
//     last-5 SELECTION for the context window is ContextBuilder's job,
//     T2.2 — never asserted here);
//   - an unscoped turn (QuestId null) touches the rolling record ONLY —
//     no excerpt is ever created for it;
//   - two quests' excerpts stay separate (each holds only its own
//     turns); the excerpt creation order is first-use order;
//   - purity + determinism: the input file and its nested lists survive
//     every call (JSON snapshots — the ActionExecutorTests precedent)
//     and the same input always produces the same output;
//   - the documented bounds: maxRolling/maxPerQuest ≤ 0 throws
//     ArgumentOutOfRangeException (throw, not clamp — the house
//     qty-guard precedent), null file/turn throws ArgumentNullException;
//   - the repository IO: the exact campaigns/<campaign_id>/dialog/
//     <npc_id>.json path (dialog/ created lazily, no .tmp anywhere —
//     the atomicity precedent), the JSON round-trip (element-wise per
//     the SaveRepositoryTests precedent — lists compare by reference,
//     so whole-record equality on the list-holding records is not
//     usable; DialogTurn is scalar-only and compares whole), the
//     missing-file → null (D11 — a fresh NPC), the corrupt-file throw
//     (JsonException — the caller degrades), the id guards (empty /
//     path separators → ArgumentException, before any IO) and the
//     overwrite semantics (the second write wins).
//
// M4 T4.2 seam verification (§13.5 under M4's quest actions) APPENDS two
// sections: the tag round-trips through the store under a quest-action
// turn (an add_quest reply executed through ActionExecutor with the quest
// context; the exchange tagged with the focused quest id, incl. a
// posted side quest that must not steal focus), and 6+ tagged exchanges
// keep their excerpt through the store while untagged exchanges stay
// rolling-record-only (the last-5 WINDOW selection is ContextBuilder's —
// verified in the inference harness's context-caps section).
//
// The repository sections run on a Guid-named temp root under
// Path.GetTempPath()/opencode (created/cleaned per section) — the real
// data dir is NEVER touched. The pure-op sections need no filesystem.

/// <summary>
/// Suite for the §13.5 dialog memory (T1.4) plus the M4 T4.2 seam
/// verification: Append trims both stores oldest-out, unscoped turns touch
/// Rolling only, two quests' excerpts stay separate, inputs survive
/// unchanged and the same input produces the same output; WriteDialog/
/// ReadDialog land the exact §5.2 dialog path atomically — null on a
/// missing file (D11), throw on corrupt, id guards before any IO; a
/// quest-action turn's tag round-trips through the store and 6+ tagged
/// exchanges keep their excerpt while untagged turns stay rolling-only.
/// </summary>
public static class DialogMemoryTests
{
    public static void Run()
    {
        AppendTrimsBothStoresOldestOut();
        UnscopedTurnsTouchRollingOnly();
        TwoQuestsExcerptsStaySeparate();
        InputsSurviveUnchangedAndResultsAreDeterministic();
        BoundsAndNullArgumentsThrow();
        DialogFileRoundTripsThroughTheRepository();
        ReadDialogOnMissingFileIsNull();
        IdGuardsAndCorruptFileThrow();
        QuestActionTurnTaggedExcerptRoundTripsThroughTheStore();
        SixTaggedExchangesKeepExcerptWhileUntaggedStayRollingOnly();
    }

    // ---- The pure append op (§13.5) ----

    /// <summary>
    /// Both stores trim OLDEST-OUT: the rolling record keeps exactly the
    /// last maxRolling turns of (existing + appended) — the two
    /// pre-existing turns fall off the front as later turns push them
    /// out; the q_duke excerpt keeps exactly the last maxPerQuest tagged
    /// turns. The caps bind per store (the small rolling cap does not
    /// shrink the excerpts and vice versa — here the excerpt cap 2
    /// trims the excerpt while the rolling cap 3 trims the rolling).
    /// The input file survives untouched; the outcome carries NEW
    /// instances and NEW lists.
    /// </summary>
    private static void AppendTrimsBothStoresOldestOut()
    {
        DialogFile file = new(
            DialogFile.CurrentVersion, "npc_ruler",
            [Turn("player", "Greetings.", 1), Turn("npc_ruler", "Welcome, traveler.", 1)],
            []);

        DialogFile after = DialogMemory.Append(file, Turn("player", "The duke is dead.", 2), 3, 2);
        after = DialogMemory.Append(after, Turn("npc_ruler", "A tragedy indeed.", 2, "q_duke"), 3, 2);
        after = DialogMemory.Append(after, Turn("player", "Who did it?", 2, "q_duke"), 3, 2);
        after = DialogMemory.Append(after, Turn("npc_ruler", "The crypts stir at night.", 3, "q_duke"), 3, 2);

        // The rolling record: the last 3 of the 6 turns — "Greetings."
        // and "Welcome, traveler." fell off the front.
        Checks.Equal(3, after.Rolling.Count, "rolling trimmed to maxRolling");
        Checks.Equal(new DialogTurn("npc_ruler", "A tragedy indeed.", 2, "q_duke"),
            after.Rolling[0], "rolling[0] is the oldest SURVIVING turn");
        Checks.Equal(new DialogTurn("player", "Who did it?", 2, "q_duke"),
            after.Rolling[1], "rolling[1]");
        Checks.Equal(new DialogTurn("npc_ruler", "The crypts stir at night.", 3, "q_duke"),
            after.Rolling[2], "rolling[2] is the newest turn");

        // The q_duke excerpt: the last 2 tagged turns — the first
        // ("A tragedy indeed.") fell off.
        Checks.Equal(1, after.QuestExcerpts.Count, "one excerpt (q_duke only)");
        Checks.Equal("q_duke", after.QuestExcerpts[0].QuestId, "the excerpt's quest id");
        Checks.Equal(2, after.QuestExcerpts[0].Turns.Count, "excerpt trimmed to maxPerQuest");
        Checks.Equal(new DialogTurn("player", "Who did it?", 2, "q_duke"),
            after.QuestExcerpts[0].Turns[0], "excerpt turn[0] is the oldest SURVIVING turn");
        Checks.Equal(new DialogTurn("npc_ruler", "The crypts stir at night.", 3, "q_duke"),
            after.QuestExcerpts[0].Turns[1], "excerpt turn[1] is the newest tagged turn");

        // The input file survived — lists and all (purity).
        Checks.Equal(2, file.Rolling.Count, "the input rolling count survives");
        Checks.Equal("Greetings.", file.Rolling[0].Text, "the input rolling[0] survives");
        Checks.Equal("Welcome, traveler.", file.Rolling[1].Text, "the input rolling[1] survives");
        Checks.Equal(0, file.QuestExcerpts.Count, "the input created no excerpt");
        Checks.True(!ReferenceEquals(after, file), "the outcome is a NEW file");
        Checks.True(!ReferenceEquals(after.Rolling, file.Rolling), "the outcome Rolling is a NEW list");
        Checks.True(!ReferenceEquals(after.QuestExcerpts, file.QuestExcerpts),
            "the outcome excerpts is a NEW list");
    }

    /// <summary>
    /// An unscoped turn (QuestId null) touches the rolling record ONLY:
    /// on a fresh NPC it creates NO excerpt (§13.5 — the excerpts exist
    /// only for tagged turns); on a file WITH an excerpt the excerpt
    /// (its id, its turns, their order) is untouched while the turn
    /// lands in Rolling. Both inputs survive.
    /// </summary>
    private static void UnscopedTurnsTouchRollingOnly()
    {
        // A fresh NPC: the unscoped turn lands in Rolling, no excerpt.
        DialogFile fresh = DialogFile.Fresh("npc_syl");
        DialogFile after = DialogMemory.Append(fresh, Turn("player", "Any news from the roads?", 1), 10, 10);
        Checks.Equal(1, after.Rolling.Count, "the unscoped turn landed in Rolling");
        Checks.Equal("Any news from the roads?", after.Rolling[0].Text, "the unscoped turn's text");
        Checks.Equal(0, after.QuestExcerpts.Count, "an unscoped turn creates no excerpt");

        // A file WITH an excerpt: Rolling grows, the excerpt is untouched.
        DialogTurn scoped = Turn("npc_mira", "The forge is cold tonight.", 2, "q_forge");
        DialogFile withExcerpt = new(
            DialogFile.CurrentVersion, "npc_mira", [scoped],
            [new QuestExcerpt("q_forge", [scoped])]);
        DialogFile afterScoped = DialogMemory.Append(withExcerpt, Turn("player", "May I warm myself?", 3), 10, 10);
        Checks.Equal(2, afterScoped.Rolling.Count, "the unscoped turn appended to Rolling");
        Checks.Equal("May I warm myself?", afterScoped.Rolling[1].Text,
            "the unscoped turn is LAST in Rolling");
        Checks.Equal(1, afterScoped.QuestExcerpts.Count, "no excerpt was created");
        Checks.Equal("q_forge", afterScoped.QuestExcerpts[0].QuestId, "the existing excerpt is untouched");
        Checks.Equal(1, afterScoped.QuestExcerpts[0].Turns.Count, "the excerpt's turns are untouched");
        Checks.Equal(scoped, afterScoped.QuestExcerpts[0].Turns[0], "the excerpt's turn record survives");

        // Both inputs survive.
        Checks.Equal(0, fresh.Rolling.Count, "the fresh input survives");
        Checks.Equal(1, withExcerpt.Rolling.Count, "the excerpted input's rolling survives");
        Checks.Equal(1, withExcerpt.QuestExcerpts[0].Turns.Count, "the excerpted input's turns survive");
    }

    /// <summary>
    /// Two quests' excerpts stay SEPARATE: each excerpt holds only its
    /// own tagged turns (no cross-contamination — asserted per turn),
    /// the creation order is FIRST-USE order (q_amber tagged first,
    /// q_crypt second), and an unscoped turn in between lands in Rolling
    /// only — in neither excerpt.
    /// </summary>
    private static void TwoQuestsExcerptsStaySeparate()
    {
        DialogFile file = DialogFile.Fresh("npc_ruler");
        file = DialogMemory.Append(file, Turn("player", "About the amber rubies...", 2, "q_amber"), 10, 3);
        file = DialogMemory.Append(file, Turn("npc_ruler", "They feed the war effort.", 2, "q_amber"), 10, 3);
        file = DialogMemory.Append(file, Turn("player", "About the crypts...", 2, "q_crypt"), 10, 3);
        file = DialogMemory.Append(file, Turn("npc_ruler", "The dead do not rest there.", 3, "q_crypt"), 10, 3);
        file = DialogMemory.Append(file, Turn("player", "Plain small talk.", 3), 10, 3);

        // Creation order = first-use order.
        Checks.Equal(2, file.QuestExcerpts.Count, "two excerpts exist");
        Checks.Equal("q_amber", file.QuestExcerpts[0].QuestId, "excerpts[0] is the first-used quest");
        Checks.Equal("q_crypt", file.QuestExcerpts[1].QuestId, "excerpts[1] is the second-used quest");

        // Each excerpt holds ONLY its own turns.
        Checks.Equal(2, file.QuestExcerpts[0].Turns.Count, "q_amber keeps its own 2 turns");
        Checks.Equal("About the amber rubies...", file.QuestExcerpts[0].Turns[0].Text, "q_amber turn 0");
        Checks.Equal("They feed the war effort.", file.QuestExcerpts[0].Turns[1].Text, "q_amber turn 1");
        Checks.Equal(2, file.QuestExcerpts[1].Turns.Count, "q_crypt keeps its own 2 turns");
        Checks.Equal("About the crypts...", file.QuestExcerpts[1].Turns[0].Text, "q_crypt turn 0");
        Checks.Equal("The dead do not rest there.", file.QuestExcerpts[1].Turns[1].Text, "q_crypt turn 1");

        // The unscoped turn landed in Rolling only — in neither excerpt.
        Checks.Equal(5, file.Rolling.Count, "all 5 turns (scoped + unscoped) landed in Rolling");
        Checks.Equal("Plain small talk.", file.Rolling[4].Text,
            "the unscoped turn is LAST in Rolling, in no excerpt");
    }

    /// <summary>
    /// The card's purity + determinism checks: a mixed sequence (scoped
    /// + unscoped turns, both stores active) runs twice against the SAME
    /// input file; the two outcomes serialize identically (the
    /// JSON-compare precedent of ActionValidatorTests /
    /// ActionExecutorTests) and the input survives both runs
    /// byte-identical (JSON snapshot). The outcomes are NEW instances
    /// (the lists included).
    /// </summary>
    private static void InputsSurviveUnchangedAndResultsAreDeterministic()
    {
        DialogTurn scoped = Turn("npc_ruler", "Welcome, traveler.", 1, "q_duke");
        DialogFile file = new(
            DialogFile.CurrentVersion, "npc_ruler", [Turn("player", "Greetings.", 1)],
            [new QuestExcerpt("q_duke", [scoped])]);
        string before = JsonSerializer.Serialize(file);

        DialogTurn[] turns =
        [
            Turn("player", "The duke is dead.", 2, "q_duke"),
            Turn("player", "Who did it?", 2),
            Turn("npc_ruler", "The crypts stir at night.", 3, "q_duke"),
        ];

        DialogFile first = file;
        foreach (DialogTurn turn in turns)
        {
            first = DialogMemory.Append(first, turn, 3, 2);
        }

        DialogFile second = file;
        foreach (DialogTurn turn in turns)
        {
            second = DialogMemory.Append(second, turn, 3, 2);
        }

        // Determinism — the same input produces an identical outcome.
        Checks.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(second),
            "the same input produces an identical outcome (JSON)");

        // Purity — the input file survived both runs byte-identical.
        Checks.Equal(before, JsonSerializer.Serialize(file), "Append never mutates the input file");
        Checks.Equal(1, file.Rolling.Count, "the input rolling count survives");
        Checks.Equal(1, file.QuestExcerpts.Count, "the input excerpt count survives");
        Checks.Equal(1, file.QuestExcerpts[0].Turns.Count, "the input excerpt turns survive");

        // The outcomes are NEW instances (the lists included).
        Checks.True(!ReferenceEquals(first, file), "the outcome is a NEW file");
        Checks.True(!ReferenceEquals(first.Rolling, file.Rolling), "the outcome Rolling is a NEW list");
        Checks.True(!ReferenceEquals(first.QuestExcerpts, file.QuestExcerpts),
            "the outcome excerpts is a NEW list");
    }

    /// <summary>
    /// The documented bounds + null guards: maxRolling/maxPerQuest ≤ 0
    /// throws ArgumentOutOfRangeException on EVERY call (scoped or not —
    /// the throw-not-clamp choice; a ≤ 0 cap would silently drop every
    /// turn), null file/turn throws ArgumentNullException (the
    /// programmer-error channel). A cap of exactly 1 is the valid
    /// boundary — it keeps the newest turn only.
    /// </summary>
    private static void BoundsAndNullArgumentsThrow()
    {
        DialogFile file = DialogFile.Fresh("npc_ruler");
        DialogTurn turn = Turn("player", "Hello.", 1);

        Throws<ArgumentOutOfRangeException>(
            () => DialogMemory.Append(file, turn, 0, 5), "maxRolling 0");
        Throws<ArgumentOutOfRangeException>(
            () => DialogMemory.Append(file, turn, -1, 5), "maxRolling negative");
        Throws<ArgumentOutOfRangeException>(
            () => DialogMemory.Append(file, turn, 5, 0), "maxPerQuest 0");
        Throws<ArgumentOutOfRangeException>(
            () => DialogMemory.Append(file, turn, 5, -1), "maxPerQuest negative");
        Throws<ArgumentOutOfRangeException>(
            () => DialogMemory.Append(file, Turn("player", "Scoped.", 1, "q_duke"), 0, 0),
            "both caps ≤ 0 (a scoped turn)");

        Throws<ArgumentNullException>(
            () => DialogMemory.Append(null!, turn, 5, 5), "a null file");
        Throws<ArgumentNullException>(
            () => DialogMemory.Append(file, null!, 5, 5), "a null turn");

        // The valid boundary — a cap of exactly 1 keeps the newest turn.
        DialogFile capped = DialogMemory.Append(file, turn, 1, 1);
        Checks.Equal(1, capped.Rolling.Count, "maxRolling 1 keeps the newest turn");
        Checks.Equal("Hello.", capped.Rolling[0].Text, "the kept turn is the appended one");
    }

    // ---- The repository IO (§5.2's dialog/<npc_id>.json) ----

    /// <summary>
    /// The round-trip through SaveRepository on a temp root: the exact
    /// campaigns/&lt;campaign_id&gt;/dialog/&lt;npc_id&gt;.json path and
    /// nothing else (dialog/ created lazily by the writer, no .tmp
    /// anywhere — the atomicity precedent), the read-back equals the
    /// written file element-wise (version/npc_id scalars, Rolling and
    /// the excerpts' turns element-wise — DialogTurn is scalar-only so
    /// its records compare whole), the pinned fresh-file version
    /// convention, and the overwrite semantics (the second write wins,
    /// in place — still exactly one dialog file).
    /// </summary>
    private static void DialogFileRoundTripsThroughTheRepository()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            const string campaignId = "campaign_dialog";
            const string npcId = "npc_ruler";

            // Lazy creation — nothing exists before the first write.
            Checks.True(!Directory.Exists(root), "no root before the first write");

            // A realistic flow: fresh file → four Append turns (scoped +
            // unscoped, both stores active) → write.
            DialogFile written = DialogFile.Fresh(npcId);
            written = DialogMemory.Append(written, Turn("player", "Greetings.", 1), 5, 2);
            written = DialogMemory.Append(written, Turn("npc_ruler", "Welcome, traveler.", 1, "q_duke"), 5, 2);
            written = DialogMemory.Append(written, Turn("player", "The duke is dead.", 2, "q_duke"), 5, 2);
            written = DialogMemory.Append(written, Turn("npc_ruler", "The crypts stir at night.", 3, "q_duke"), 5, 2);

            repo.WriteDialog(campaignId, written);

            // The EXACT §5.2 dialog path — and nothing else; the
            // dialog/ dir was created lazily by the writer; no .tmp
            // lingers anywhere (the atomic tmp + rename precedent).
            string[] files = RelativeFiles(root);
            Checks.True(files.SequenceEqual([$"campaigns/{campaignId}/dialog/{npcId}.json"]),
                $"exact dialog path — got: {string.Join(", ", files)}");
            Checks.True(!files.Any(f => f.EndsWith(".tmp", StringComparison.Ordinal)),
                "no .tmp files linger after the dialog write");
            Checks.True(Directory.Exists(Path.Combine(root, "campaigns", campaignId, "dialog")),
                "the dialog/ subdir was created lazily");

            // The round-trip — element-wise (the SaveRepositoryTests
            // precedent: lists compare by reference, so whole-record
            // equality on the list-holding records is not usable).
            DialogFile? read = repo.ReadDialog(campaignId, npcId);
            Checks.NotNull(read, "ReadDialog returned the written file");
            Checks.Equal(DialogFile.CurrentVersion, read!.Version, "the version survives");
            Checks.Equal(1, DialogFile.CurrentVersion, "the pinned save version (Version=1)");
            Checks.Equal(written.NpcId, read.NpcId, "npc_id");
            Checks.Equal(written.Rolling.Count, read.Rolling.Count, "rolling count");
            for (int i = 0; i < written.Rolling.Count; i++)
            {
                Checks.Equal(written.Rolling[i], read.Rolling[i], $"rolling[{i}]");
            }

            Checks.Equal(written.QuestExcerpts.Count, read.QuestExcerpts.Count, "excerpt count");
            for (int i = 0; i < written.QuestExcerpts.Count; i++)
            {
                QuestExcerpt excerptBefore = written.QuestExcerpts[i];
                QuestExcerpt excerptAfter = read.QuestExcerpts[i];
                string ctx = $"excerpt {i}";
                Checks.Equal(excerptBefore.QuestId, excerptAfter.QuestId, $"{ctx}: quest_id");
                Checks.Equal(excerptBefore.Turns.Count, excerptAfter.Turns.Count, $"{ctx}: turns count");
                for (int t = 0; t < excerptBefore.Turns.Count; t++)
                {
                    Checks.Equal(excerptBefore.Turns[t], excerptAfter.Turns[t], $"{ctx}: turns[{t}]");
                }
            }

            // Overwrite — the second write wins (the atomic move's
            // overwrite), in place (still exactly one dialog file).
            DialogFile second = DialogMemory.Append(written, Turn("player", "Who did it?", 4), 5, 2);
            repo.WriteDialog(campaignId, second);
            DialogFile? readSecond = repo.ReadDialog(campaignId, npcId);
            Checks.NotNull(readSecond, "ReadDialog after the overwrite");
            Checks.Equal(5, readSecond!.Rolling.Count, "the second write wins: rolling count");
            Checks.Equal("Who did it?", readSecond.Rolling[4].Text,
                "the second write wins: the newest turn");
            Checks.True(files.SequenceEqual(RelativeFiles(root)),
                "the overwrite replaced the file in place (still exactly one dialog file)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The D11 fresh-NPC contract: ReadDialog returns null — NOT
    /// FileNotFoundException (the one reader that deviates) — when the
    /// campaign does not exist, when the campaign has no dialog/ dir,
    /// and for a sibling NPC without a file; the null reads create
    /// nothing (no files appear).
    /// </summary>
    private static void ReadDialogOnMissingFileIsNull()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);

            // No campaign at all → null.
            Checks.True(repo.ReadDialog("campaign_nope", "npc_ruler") is null,
                "missing campaign: ReadDialog is null");

            // A campaign without a dialog/ dir → null; the null reads
            // created nothing.
            repo.EnsureCampaignDir("campaign_partial");
            Checks.True(repo.ReadDialog("campaign_partial", "npc_ruler") is null,
                "campaign without dialog/: ReadDialog is null");
            Checks.Equal(0, RelativeFiles(root).Length, "the null reads created no files");

            // One NPC written, a sibling read → null (per-NPC files).
            repo.WriteDialog("campaign_partial", DialogFile.Fresh("npc_mira"));
            Checks.NotNull(repo.ReadDialog("campaign_partial", "npc_mira"),
                "the written NPC reads back non-null");
            Checks.True(repo.ReadDialog("campaign_partial", "npc_ruler") is null,
                "a sibling NPC without a file: ReadDialog is null");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The guards + the corrupt-file contract: empty ids and path
    /// separators throw ArgumentException on BOTH methods before any IO
    /// (the rejected operations leave no files behind), a null file
    /// throws ArgumentNullException, and a CORRUPT dialog file throws
    /// JsonException (the documented degrade contract — the repo throws,
    /// the CALLER degrades; a "null" JSON document throws too, the
    /// ReadJson convention).
    /// </summary>
    private static void IdGuardsAndCorruptFileThrow()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            DialogFile file = DialogFile.Fresh("npc_ruler");

            // Empty ids and path separators → ArgumentException on BOTH
            // methods (the repo's guard precedent — before any IO).
            Throws<ArgumentException>(() => repo.WriteDialog("", file),
                "empty campaignId: WriteDialog throws ArgumentException");
            Throws<ArgumentException>(() => repo.WriteDialog("bad/id", file),
                "campaignId with '/': WriteDialog throws ArgumentException");
            Throws<ArgumentException>(() => repo.WriteDialog("bad\\id", file),
                "campaignId with '\\': WriteDialog throws ArgumentException");
            Throws<ArgumentException>(() => repo.WriteDialog("campaign_a", DialogFile.Fresh("")),
                "empty NpcId: WriteDialog throws ArgumentException");
            Throws<ArgumentException>(() => repo.WriteDialog("campaign_a", DialogFile.Fresh("npc\\evil")),
                "NpcId with '\\': WriteDialog throws ArgumentException");
            Throws<ArgumentNullException>(() => repo.WriteDialog("campaign_a", null!),
                "null file: WriteDialog throws ArgumentNullException");
            Throws<ArgumentException>(() => repo.ReadDialog("", "npc_ruler"),
                "empty campaignId: ReadDialog throws ArgumentException");
            Throws<ArgumentException>(() => repo.ReadDialog("campaign_a", "npc/evil"),
                "npcId with '/': ReadDialog throws ArgumentException");
            Throws<ArgumentException>(() => repo.ReadDialog("campaign_a", "npc\\evil"),
                "npcId with '\\': ReadDialog throws ArgumentException");
            Checks.Equal(0, RelativeFiles(root).Length, "the rejected operations created nothing");

            // Corrupt file → JsonException (the documented degrade
            // contract: the repo throws, the caller degrades).
            string campaignId = "campaign_corrupt";
            Directory.CreateDirectory(Path.Combine(root, "campaigns", campaignId, "dialog"));
            File.WriteAllText(
                Path.Combine(root, "campaigns", campaignId, "dialog", "npc_bad.json"),
                "{ not json at all");
            Throws<JsonException>(() => repo.ReadDialog(campaignId, "npc_bad"),
                "corrupt dialog file: ReadDialog throws JsonException");

            // A "null" document → JsonException too (the ReadJson
            // convention — System.Text.Json does not enforce the
            // non-nullable annotations).
            File.WriteAllText(
                Path.Combine(root, "campaigns", campaignId, "dialog", "npc_null.json"),
                "null");
            Throws<JsonException>(() => repo.ReadDialog(campaignId, "npc_null"),
                "null JSON document: ReadDialog throws JsonException");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- M4 T4.2 seam verification (§13.5 under M4's quest actions) ----

    /// <summary>
    /// Seam (a)+(b)+(c): a quest-topic turn that emits <c>add_quest</c>
    /// tags its exchange with the focused quest id and that tag round-trips
    /// through the store (WriteDialog → ReadDialog).
    /// <para>
    /// The fixture is M4's catalog shape (D1/D9): story quest 1 visible+active
    /// (the focused quest), story quest 2 hidden+invisible, two posted side
    /// quests visible+hidden appended after the story loop (the
    /// CampaignFactory order). The reply executes through
    /// <see cref="ActionExecutor"/> with a <see cref="QuestActionContext"/>
    /// (the T4.1 seam) — <c>display_dialog</c> + <c>add_quest</c> (inline
    /// crypt carve). The quest action applies (the posted side quest is
    /// appended, visible+hidden) and does NOT disturb the tagging path: the
    /// focused quest is still quest 1 (the posted quest does not steal focus
    /// — the D7 rule accepts only active/ready_to_turn_in), the player + npc
    /// turns carry that tag, and the read-back excerpt is the next turn's
    /// feed (a reload continuation appends onto it). Inputs survive (purity).
    /// </summary>
    private static void QuestActionTurnTaggedExcerptRoundTripsThroughTheStore()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            const string campaignId = "campaign_t42";
            const string npcId = "castle_ruler";

            // The M4 catalog-shaped fixture (the ordering mirrors the
            // CampaignFactory: story chain first, posted side quests after).
            StoryArcFile arc = new("ramparts",
            [
                new Quest(
                    Id: "q_story_one",
                    Title: "The First Ward",
                    Description: "Kindle the ward's beacon and return to the Ruler.",
                    Kind: "story",
                    Giver: "castle_ruler",
                    Dungeon: "dg_crypt_01",
                    Flags: [new FlagDecl("first_ward_beacon", FlagPurpose.Teleport, "the beacon")],
                    Reward: new QuestReward(50, []),
                    BossId: null,
                    Status: "active",
                    Visible: true,
                    Floors: 2),
                new Quest(
                    Id: "q_story_two",
                    Title: "The Second Ward",
                    Description: "The next ward waits beyond the crypt.",
                    Kind: "story",
                    Giver: "castle_ruler",
                    Dungeon: "dg_crypt_02",
                    Flags: [new FlagDecl("second_ward_seal", FlagPurpose.Door, "the seal")],
                    Reward: new QuestReward(80, []),
                    BossId: null,
                    Status: "hidden",
                    Visible: false,
                    Floors: 2),
                new Quest(
                    Id: "q_side_posted",
                    Title: "The Posted Locket",
                    Description: "A barkeep's locket went missing in the crypt.",
                    Kind: "side",
                    Giver: "barkeep",
                    Dungeon: "dg_crypt_01",
                    Flags: [new FlagDecl("posted_locket_found", FlagPurpose.Chest, "the locket chest")],
                    Reward: new QuestReward(40, []),
                    BossId: null,
                    Status: "hidden",
                    Visible: true,
                    Floors: 2),
            ]);
            WorldState world = new(
                [],
                [
                    new QuestEntry("q_story_one", "active", true, "dg_crypt_01"),
                    new QuestEntry("q_story_two", "hidden", false, "dg_crypt_02"),
                    new QuestEntry("q_side_posted", "hidden", true, "dg_crypt_01"),
                ],
                [
                    new DungeonIndexEntry("dg_crypt_01", "crypt", 2, 3, "accessible"),
                    new DungeonIndexEntry("dg_crypt_02", "crypt", 2, 3, "accessible"),
                ]);
            InventoryFile inventory = new(100, 0, []);
            QuestActionContext ctx = new(4242, 3, arc, world, inventory);
            string arcBefore = JsonSerializer.Serialize(arc);
            string worldBefore = JsonSerializer.Serialize(world);
            string inventoryBefore = JsonSerializer.Serialize(inventory);

            // The D7 focus rule (extended): the FIRST visible active (or
            // ready_to_turn_in) quest — quest 1; the posted side quest
            // (visible+hidden) never qualifies.
            string focusId = FocusedQuestId(world) ?? throw new InvalidOperationException("fixture: no focused quest");
            Checks.Equal("q_story_one", focusId, "the D7 focus rule picks quest 1 at creation (posted quests excluded)");

            // The quest-topic turn: display_dialog + add_quest (inline crypt carve).
            const string dialogText = "Bring back the locket and I will see it done.";
            DisplayDialogAction line = new(dialogText, ActionMood.Warm);
            AddQuestAction addQuest = new(new QuestSpec(
                "The Locket Probe",
                "Recover the locket from the freshly carved crypt wing.",
                "new",
                new NewDungeonSpec("crypt", 2),
                [new QuestFlagSpec("t42_probe_chest", FlagPurpose.Chest, "the probe chest")],
                new QuestReward(40, []),
                null));
            GameAction[] reply = [line, addQuest];
            ExecutionOutcome outcome = ActionExecutor.Execute(
                reply, world, inventory, onDisplayDialog: null, questContext: ctx);

            Checks.Equal(2, outcome.Applied.Count, "the quest-action reply applies (display_dialog + add_quest)");
            Checks.Equal(0, outcome.Rejected.Count, "no quest action is rejected (the quest context rides the call)");
            Checks.NotNull(outcome.Arc, "add_quest evolves the arc");
            Checks.Equal(arc.Quests.Count + 1, outcome.Arc!.Quests.Count, "the new side quest appends to the arc");
            Checks.Equal("t42_probe_chest", outcome.Arc!.Quests[^1].Flags[0].Name, "the new quest carries its flag");
            QuestEntry addedEcho = outcome.World.Quests[^1];
            Checks.Equal("hidden", addedEcho.Status, "D1 birth state: the add_quest side quest is posted (hidden)");
            Checks.True(addedEcho.Visible, "D1 birth state: the posted side quest is visible on the board");
            Checks.Equal(focusId, FocusedQuestId(outcome.World), "the quest action does not disturb the focus — the posted quest never steals it");

            // The tagged exchange the turn persists (D11/T2.7): the player
            // message + the display_dialog line, both tagged with the turn's
            // focused quest id.
            DialogFile file = DialogFile.Fresh(npcId);
            file = DialogMemory.Append(file, Turn("player", "Any work for me?", 5, focusId), 10, 20);
            file = DialogMemory.Append(file, Turn(npcId, dialogText, 5, focusId), 10, 20);

            // Store round-trip: WriteDialog → ReadDialog.
            repo.WriteDialog(campaignId, file);
            DialogFile? read = repo.ReadDialog(campaignId, npcId);
            Checks.NotNull(read, "the tagged dialog file reads back");
            Checks.Equal(1, read!.QuestExcerpts.Count, "ONE quest-scoped excerpt after the round-trip");
            QuestExcerpt excerpt = read.QuestExcerpts[0];
            Checks.Equal(focusId, excerpt.QuestId, "the excerpt is keyed by the turn's focused quest tag");
            Checks.Equal(2, excerpt.Turns.Count, "the player + npc pair lands in the excerpt");
            Checks.Equal("player", excerpt.Turns[0].Who, "excerpt turn 0 is the player line");
            Checks.Equal("Any work for me?", excerpt.Turns[0].Text, "excerpt turn 0 text survives the round-trip");
            Checks.Equal(focusId, excerpt.Turns[0].QuestId, "excerpt turn 0 carries the tag");
            Checks.Equal(npcId, excerpt.Turns[1].Who, "excerpt turn 1 is the npc line");
            Checks.Equal(dialogText, excerpt.Turns[1].Text, "excerpt turn 1 text survives the round-trip");
            Checks.Equal(focusId, excerpt.Turns[1].QuestId, "excerpt turn 1 carries the tag");
            Checks.Equal(2, read.Rolling.Count, "the rolling record carries the pair too");
            Checks.Equal(JsonSerializer.Serialize(file), JsonSerializer.Serialize(read),
                "the tagged file round-trips byte-identical (JSON)");
            string[] files = RelativeFiles(root);
            Checks.True(files.SequenceEqual([$"campaigns/{campaignId}/dialog/{npcId}.json"]),
                $"exact dialog path — got: {string.Join(", ", files)}");

            // Reload → continuation: the next turn's Append on the READ-BACK
            // file extends the same excerpt (the feed a next turn passes).
            DialogFile next = DialogMemory.Append(
                read, Turn("player", "Tell me about the locket.", 5, focusId), 10, 20);
            Checks.Equal(1, next.QuestExcerpts.Count, "the read-back file keeps one excerpt");
            Checks.Equal(3, next.QuestExcerpts[0].Turns.Count, "the next turn appends onto the read-back excerpt");

            // Purity — the executor inputs survive byte-identical.
            Checks.Equal(arcBefore, JsonSerializer.Serialize(arc), "the input arc survives");
            Checks.Equal(worldBefore, JsonSerializer.Serialize(world), "the input world survives");
            Checks.Equal(inventoryBefore, JsonSerializer.Serialize(inventory), "the input inventory survives");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The §13.5 excerpt store under 6+ tagged exchanges with untagged
    /// exchanges interleaved: ONE excerpt keyed by the tagged quest holds
    /// every tagged turn (6 exchanges = 12 turns; the store's per-quest cap
    /// is 20 — the last-5 WINDOW selection is ContextBuilder's job, pinned
    /// in the inference harness's context-caps section); untagged exchanges
    /// land in the rolling record ONLY — never in any excerpt. The rolling
    /// record trims oldest-out at its cap independently of the excerpt (all
    /// 12 tagged turns survive the excerpt while older turns roll off
    /// Rolling), and the file round-trips through WriteDialog/ReadDialog
    /// with the tags intact.
    /// </summary>
    private static void SixTaggedExchangesKeepExcerptWhileUntaggedStayRollingOnly()
    {
        const int maxRolling = 8;
        const int maxPerQuest = 20;
        const string questId = "q_the_locket";
        const string npcId = "barkeep";

        DialogFile file = DialogFile.Fresh(npcId);
        var tagged = new List<DialogTurn>();
        var untagged = new List<DialogTurn>();
        for (int i = 0; i < 6; i++)
        {
            DialogTurn player = Turn("player", $"tagged_question_{i:00}", 5, questId);
            DialogTurn npc = Turn(npcId, $"tagged_answer_{i:00}", 5, questId);
            tagged.Add(player);
            tagged.Add(npc);
            file = DialogMemory.Append(file, player, maxRolling, maxPerQuest);
            file = DialogMemory.Append(file, npc, maxRolling, maxPerQuest);

            if (i % 3 == 0)
            {
                // Interleaved small talk — unscoped (QuestId null).
                DialogTurn greetPlayer = Turn("player", $"small_talk_player_{i:00}", 5);
                DialogTurn greetNpc = Turn(npcId, $"small_talk_npc_{i:00}", 5);
                untagged.Add(greetPlayer);
                untagged.Add(greetNpc);
                file = DialogMemory.Append(file, greetPlayer, maxRolling, maxPerQuest);
                file = DialogMemory.Append(file, greetNpc, maxRolling, maxPerQuest);
            }
        }

        // Store 2 — one excerpt, all 12 tagged turns, tagged turns only.
        Checks.Equal(1, file.QuestExcerpts.Count, "one quest-scoped excerpt (tagged exchanges only)");
        QuestExcerpt excerpt = file.QuestExcerpts[0];
        Checks.Equal(questId, excerpt.QuestId, "the excerpt is keyed by the tagged quest id");
        Checks.Equal(tagged.Count, excerpt.Turns.Count,
            "all 6 tagged exchanges (12 turns) survive the store (the last-5 window is ContextBuilder's)");
        for (int i = 0; i < tagged.Count; i++)
        {
            Checks.Equal(tagged[i], excerpt.Turns[i], $"excerpt turns[{i}] is the tagged turn in order");
        }

        Checks.True(excerpt.Turns.All(t => t.QuestId == questId), "every excerpt turn carries the tag");
        Checks.True(excerpt.Turns.All(t => !t.Text.StartsWith("small_talk_", StringComparison.Ordinal)),
            "untagged exchanges NEVER enter an excerpt (rolling-record-only)");

        // Store 1 — rolling trimmed to the last maxRolling turns; the untagged
        // turns stayed in the rolling record (the newest one survives there).
        Checks.Equal(maxRolling, file.Rolling.Count, "the rolling record trimmed to maxRolling");
        Checks.Equal(16, tagged.Count + untagged.Count,
            "sanity: 6 tagged exchanges + 2 untagged exchanges = 16 turns");
        Checks.True(file.Rolling.Any(t => t.Text == "small_talk_player_03"),
            "an untagged turn stays in the rolling record (rolling-record-only)");
        Checks.True(file.Rolling.Any(t => t.QuestId is null),
            "the rolling record is mixed (tagged + untagged)");
        Checks.True(!file.Rolling.Any(t => t.Text == "tagged_question_00"),
            "the oldest tagged turns rolled off Rolling while the excerpt kept them");

        // Round-trip through the repository — tags + untagged-only split survive.
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            const string campaignId = "campaign_t42_six";
            repo.WriteDialog(campaignId, file);
            DialogFile? read = repo.ReadDialog(campaignId, npcId);
            Checks.NotNull(read, "the multi-exchange dialog file reads back");
            Checks.Equal(JsonSerializer.Serialize(file), JsonSerializer.Serialize(read),
                "the excerpt + rolling payloads round-trip byte-identical (JSON)");
            Checks.Equal(1, read!.QuestExcerpts.Count, "one excerpt after the round-trip");
            Checks.Equal(tagged.Count, read.QuestExcerpts[0].Turns.Count, "all 12 tagged turns survive the round-trip");
            Checks.True(read.QuestExcerpts[0].Turns.All(t => t.QuestId == questId), "the tags survive JSON");
            Checks.True(read.Rolling.Any(t => t.QuestId is null), "the untagged rolling turns survive JSON");
            Checks.True(read.QuestExcerpts[0].Turns.All(t => t.QuestId is not null),
                "the read-back excerpt still holds tagged turns only");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Fixture helpers ----

    /// <summary>
    /// The D7 focus rule with its M4 T4.2 extension, mirrored for the seam
    /// test: the FIRST visible quest in world order whose status is
    /// <c>active</c> or <c>ready_to_turn_in</c> — the identical predicate
    /// ContextBuilder.AppendQuestFocus / RaonDialogueEngine.FocusedQuestId /
    /// DialogScene.FindFocusQuest carry.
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

    /// <summary>A turn — the fixture's who/text/day/quest_id carrier (QuestId defaults to null — unscoped).</summary>
    private static DialogTurn Turn(string who, string text, int day, string? questId = null) =>
        new(who, text, day, questId);

    // ---- Temp-root / guard helpers (the SaveRepositoryTests pattern) ----

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-dialogmem-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Removes the temp root if it exists — the guard sections reject
    /// every operation BEFORE any IO, so their root may never be created
    /// (a bare Directory.Delete would throw DirectoryNotFoundException
    /// there).
    /// </summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Every file under <paramref name="root"/> recursively, as sorted
    /// ordinal '/'-separated relative paths (empty when the root does not
    /// exist — the guard sections rely on that).
    /// </summary>
    private static string[] RelativeFiles(string root)
    {
        var files = new List<string>();
        if (Directory.Exists(root))
        {
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                files.Add(Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'));
            }
        }

        files.Sort(StringComparer.Ordinal);
        return [.. files];
    }

    /// <summary>
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// (the ActionExecutorTests pattern — a missing throw or a different type
    /// is recorded as a failure, never crashes the suite run).
    /// </summary>
    private static void Throws<TException>(Action action, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
        }
        catch (TException)
        {
            // Expected — nothing to assert.
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }
}
