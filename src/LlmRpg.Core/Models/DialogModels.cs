using System.Text.Json.Serialization;

namespace LlmRpg.Core.Models;

// Dialog-memory records + the pure append op for spec §13.5 (Appendix
// A.5): every NPC's dialog history lives in ONE file —
// campaigns/<campaign_id>/dialog/<npc_id>.json (§5.2 reserves the path) —
// holding §13.5's TWO stores: the ROLLING record (the last N exchanges,
// for relationship continuity) and the quest-scoped EXCERPTS (exchanges
// tagged with a quest id; the last-5 SELECTION for the context window is
// ContextBuilder's job — T2.2 — this file stores the trimmed store, not
// the window). JSON names are snake_case via [property:
// JsonPropertyName] attributes on the primary-constructor parameters (the
// CampaignModels.cs convention — a bare [JsonPropertyName] on a parameter
// does not compile, CS0592). Persistence rides SaveRepository's
// WriteDialog/ReadDialog (atomic tmp + rename; a missing file reads as
// null — D11's fresh NPC).

/// <summary>
/// One dialog turn — an entry of both §13.5 stores (the rolling record
/// and a quest excerpt). <see cref="Who"/> carries the speaker per
/// §13.4's consumer contract: "player" for the party's line or an npc_id
/// for an NPC's line (the <c>&lt;recent_dialog&gt;</c> shape renders
/// these as <c>&lt;turn who="player"&gt;…</c> /
/// <c>&lt;turn who="castle_ruler"&gt;…</c>). <see cref="QuestId"/> is
/// null for an unscoped turn (small talk — the rolling store only) or
/// the focused quest's id when the exchange is quest-scoped (§13.5's
/// second store).
/// </summary>
/// <param name="Who">The speaker — "player" or an npc_id (§13.4's convention).</param>
/// <param name="Text">The line's text.</param>
/// <param name="Day">The in-game day the exchange happened (campaign.json's day).</param>
/// <param name="QuestId">The focused quest's id, or null when unscoped.</param>
public sealed record DialogTurn(
    [property: JsonPropertyName("who")] string Who,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("day")] int Day,
    [property: JsonPropertyName("quest_id")] string? QuestId = null);

/// <summary>
/// One quest-scoped excerpt — an entry of <see cref="DialogFile.QuestExcerpts"/>
/// (§13.5's second store): every exchange tagged with <see cref="QuestId"/>,
/// trimmed oldest-out at the caller's per-quest cap. Creation order inside
/// the file is FIRST-USE order — the first <see cref="DialogMemory.Append"/>
/// that tags a quest creates its excerpt. The last-5 SELECTION for the
/// context window (§13.4) is ContextBuilder's job (T2.2) — this record
/// stores the trimmed store, never the window itself.
/// </summary>
/// <param name="QuestId">The quest the turns are tagged with.</param>
/// <param name="Turns">The tagged exchanges, oldest first (trimmed by <see cref="DialogMemory.Append"/>).</param>
public sealed record QuestExcerpt(
    [property: JsonPropertyName("quest_id")] string QuestId,
    [property: JsonPropertyName("turns")] IReadOnlyList<DialogTurn> Turns);

/// <summary>
/// One NPC's dialog memory — the root record of
/// <c>dialog/&lt;npc_id&gt;.json</c> (spec §5.2 reserves the path; §13.5's
/// two stores). <see cref="Version"/> is the save-version field for
/// migrations (A.5 — pinned at <see cref="CurrentVersion"/>; migration
/// logic is out of scope, the M4 plan says the same). <see cref="NpcId"/>
/// is the roster id (snake_case — assets/npcs.json pins them, a later
/// card; the repository's id guard enforces non-empty + no path
/// separators on write/read).
/// </summary>
/// <param name="Version">The save-format version — <see cref="CurrentVersion"/> for files this build writes.</param>
/// <param name="NpcId">The roster id of the NPC this file belongs to.</param>
/// <param name="Rolling">The rolling record (§13.5 store 1) — oldest first, trimmed by <see cref="DialogMemory.Append"/>.</param>
/// <param name="QuestExcerpts">The per-quest excerpts (§13.5 store 2), in first-use order.</param>
public sealed record DialogFile(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("npc_id")] string NpcId,
    [property: JsonPropertyName("rolling")] IReadOnlyList<DialogTurn> Rolling,
    [property: JsonPropertyName("quest_excerpts")] IReadOnlyList<QuestExcerpt> QuestExcerpts)
{
    /// <summary>
    /// The current save-format version (A.5 — pinned at 1; migration
    /// logic is out of scope until M4 — the field exists, no logic).
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// Creates the FRESH dialog file of an NPC nobody has talked to yet:
    /// <see cref="CurrentVersion"/>, the id, empty stores. D11's load
    /// path — the scene pre-reads via <c>SaveRepository.ReadDialog</c>
    /// (null = fresh; the file is not written until the engine's
    /// persistence hook fires after the first successful turn) and the
    /// engine seeds this record. The record ctor with
    /// <see cref="CurrentVersion"/> suffices; this factory is the
    /// convenience.
    /// </summary>
    /// <param name="npcId">
    /// The roster id (snake_case — the repository's id guard enforces
    /// non-empty + no path separators on write; the model stays dumb).
    /// </param>
    /// <returns>A fresh file: empty rolling record, empty excerpts.</returns>
    public static DialogFile Fresh(string npcId) =>
        new(CurrentVersion, npcId, [], []);
}

/// <summary>
/// The §13.5 dialog-memory operations — PURE (the InventoryOps /
/// ActionExecutor precedent): every op returns a NEW <see
/// cref="DialogFile"/>; the input file and its nested lists survive the
/// call unchanged. Deterministic: no RNG, no clock, no IO — the same
/// input always produces the same output.
/// </summary>
public static class DialogMemory
{
    /// <summary>
    /// Appends <paramref name="turn"/> to the file's TWO stores (§13.5):
    /// the ROLLING record — always, trimmed to the LAST
    /// <paramref name="maxRolling"/> turns (oldest out) — and, when
    /// <paramref name="turn"/> carries a non-null QuestId, the matching
    /// quest-scoped EXCERPT (find-or-create by QuestId; creation order =
    /// first-use order; trimmed to the LAST <paramref name="maxPerQuest"/>
    /// turns, oldest out). An unscoped turn (QuestId null) touches the
    /// rolling record ONLY — no excerpt is ever created for it. The
    /// output keeps the input's <see cref="DialogFile.Version"/> and
    /// <see cref="DialogFile.NpcId"/> (Append never re-stamps them — the
    /// fresh path is <see cref="DialogFile.Fresh"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// PURE: the input file and its nested lists survive the call
    /// unchanged (the inputs are never mutated — the outcome carries NEW
    /// list instances; unchanged excerpt records pass through by
    /// reference, safe because records are immutable and no list is ever
    /// mutated in place). Deterministic: no RNG, no clock, no IO.
    /// </para>
    /// <para>
    /// Bounds — the documented choice is THROW, not clamp: both caps are
    /// validated on EVERY call (scoped or not) and must be ≥ 1;
    /// maxRolling/maxPerQuest ≤ 0 throws <see
    /// cref="ArgumentOutOfRangeException"/> (the house qty-guard
    /// precedent — ActionExecutor / InventoryOps throw on ≤ 0
    /// quantities). A ≤ 0 cap would silently drop every turn — a
    /// data-loss bug the engine's callers must never hit: they pass
    /// tunable constants (the rolling cap is RaonOptions.MaxHistoryTurns·2,
    /// the per-quest cap a tunable — T2.7's persistence hook).
    /// </para>
    /// </remarks>
    /// <param name="file">The file to append to — never mutated.</param>
    /// <param name="turn">The turn to append (Who "player" or an npc_id — §13.4's convention).</param>
    /// <param name="maxRolling">The rolling record's cap — the LAST <paramref name="maxRolling"/> turns survive (≥ 1).</param>
    /// <param name="maxPerQuest">The per-quest excerpt's cap — the LAST <paramref name="maxPerQuest"/> turns survive (≥ 1).</param>
    /// <returns>The NEW file — both stores appended and trimmed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="file"/> or <paramref name="turn"/> is null — a programmer error, never model input.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxRolling"/> or <paramref name="maxPerQuest"/> is ≤ 0 (the documented throw-not-clamp bound).</exception>
    public static DialogFile Append(DialogFile file, DialogTurn turn, int maxRolling, int maxPerQuest)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(turn);
        if (maxRolling < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRolling), maxRolling,
                $"maxRolling must be at least 1, got {maxRolling}.");
        }

        if (maxPerQuest < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPerQuest), maxPerQuest,
                $"maxPerQuest must be at least 1, got {maxPerQuest}.");
        }

        // Store 1 — the rolling record (§13.5): append, then trim to the
        // LAST maxRolling turns (oldest out). The copy is always new —
        // GetRange allocates too, so the input list is never touched.
        List<DialogTurn> rolling = [.. file.Rolling, turn];
        if (rolling.Count > maxRolling)
        {
            rolling = rolling.GetRange(rolling.Count - maxRolling, maxRolling);
        }

        // Store 2 — the quest-scoped excerpts (§13.5): an unscoped turn
        // (QuestId null) touches the rolling record ONLY; a scoped turn
        // finds its excerpt by QuestId (creation order = first-use
        // order), appends the turn and trims to the LAST maxPerQuest
        // turns (oldest out). The excerpts list is always new; the
        // matched excerpt is REPLACED (a new record with a new turns
        // list) — the input's excerpt record survives untouched.
        List<QuestExcerpt> excerpts = [.. file.QuestExcerpts];
        if (turn.QuestId is not null)
        {
            int index = excerpts.FindIndex(excerpt => excerpt.QuestId == turn.QuestId);
            if (index < 0)
            {
                excerpts.Add(new QuestExcerpt(turn.QuestId, [turn]));
            }
            else
            {
                List<DialogTurn> questTurns = [.. excerpts[index].Turns, turn];
                if (questTurns.Count > maxPerQuest)
                {
                    questTurns = questTurns.GetRange(questTurns.Count - maxPerQuest, maxPerQuest);
                }

                excerpts[index] = new QuestExcerpt(turn.QuestId, questTurns);
            }
        }

        return new DialogFile(file.Version, file.NpcId, rolling, excerpts);
    }
}
