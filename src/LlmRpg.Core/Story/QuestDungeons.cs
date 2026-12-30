using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Story;

// QuestDungeons (M4 T1.4, spec D6 / §13.2's create_dungeon + new_dungeon rows
// / §12.3 / §11.3 step 5; T2.3's standalone extension): the inline
// new_dungeon creation + the existing-dungeon bind entry — the two
// dungeon-resolution paths of add_quest (§13.2: the quest's dungeon is a
// known id, or "new" + a new_dungeon block; §11.3 step 5: side quests
// target "existing dungeons or inline-created ones") — PLUS the T2.3
// STANDALONE carve (<see cref="QuestDungeons.CreateStandalone"/>): §13.2's
// create_dungeon row (a dungeon with NO quest — m3.md D1 names it as
// arriving in M4): carve + index entry, NO flag bind. The carve rides ONE
// shared private path (Carve) across all three entry points.
//
// PURE (the M1 InventoryOps / QuestOps pattern): NO file IO (D10 —
// persistence is the application layer's job; the caller writes the returned
// file via SaveRepository.WriteDungeon and appends the index entry), inputs
// are never mutated, and determinism is structural (every draw derives from
// the documented Mix streams below) — asserted by QuestDungeonsTests, never
// assumed.
//
// ID SCHEME (D6): dg_{theme}_{NN} — NN is the 2-digit max existing NN for
// THIS theme across BOTH id sources (world.json's dungeon index +
// arc.json's quest dungeon ids), +1; a theme with no existing id starts at
// NN 01 (the stub's 1-based index precedent — StubArcGenerator:
// dg_{theme}_{k+1:00}). Collision-free by construction against the stub's
// index-based ids; NN past 99 grows the digit count ({NN:00} is a minimum-
// width format) — unreachable in practice (it would need 100+ dungeons of
// one theme: the stub arc holds ≤ 8 quests, the side-quest catalog 3 defs).
//
// THEME SOURCE (inline creation — interpretation recorded for the handoff):
// Quest carries NO ThemeId (CampaignFactory's theme contract — the theme
// lives in the dungeon-id prefix), and the §5 sketch pins the signature
// CreateForQuest(Quest, int, long, WorldState, StoryArcFile) with no theme
// parameter — so the theme reaches this file through quest.Dungeon: the
// CALLER passes the bare theme id (§13.2's new_dungeon.theme_id / the
// side-quest def's Inline(themeId, floors) — "crypt" / "ember" / "frost")
// as quest.Dungeon for the inline case. ThemeCatalog.ById validates it
// (unknown → KeyNotFoundException — the generator precedent) and the
// assigned id replaces it. Ordering contract (QuestOps.cs header): the
// caller sets quest.Dungeon = result.DungeonId BEFORE QuestOps.AddQuest —
// so a quest.Dungeon that is not a ThemeCatalog id (the "new" protocol
// sentinel, a full dg_… id, garbage) throws KeyNotFoundException, naming
// the offender.
//
// SEEDS (D6 — the stream discipline): dungeonCountBefore = the dungeon count
// BEFORE this creation. CreateForQuest derives it from world.Dungeons.Count
// (the index grows per inline creation — T2.2's seeding grows it per def);
// BindExisting takes the caller's existingDungeonCount. Streams:
//   - carve: SeededRng.Mix(campaignSeed, 3000 + n) — CarveStreamBase;
//   - bind:  SeededRng.Mix(campaignSeed, 4000 + n) — BindStreamBase.
// Both sit clear of every shipped stream: the arc's own quest indices
// (0..length-1, length ≤ 8 — StubArcGenerator), the stub's arc-level 999,
// the factory's per-quest carve 1000+k and bind 2000+k (k ≤ 7 —
// CampaignFactory).
//
// LEVEL (D6 / §6.3): the caller-passed dungeonLevel (the party average —
// side-quest levels attach to the current scale; at campaign creation the
// party is level 1 → side dungeons level 1) clamped to [1, 100]. The
// rounding is the caller's — the §6.3 curve stays documentation in M4 (D6/D7).
//
// FLOORS: quest.Floors (1–4, §13.2) — passed through to the generator,
// which validates the range (its ArgumentException propagates).
//
// BindExisting is a THIN wrapper over QuestBinder.BindQuest — the placement
// engine stays QuestBinder's (do not rebuild); this file adds only the D6
// bind seed. The carve path reuses DungeonGenerator.Generate with the
// factory's request shape (Name null → the seeded NameFragments pick;
// CreatedDay defaults to 1 — the D6 scheme carries no campaign-day input).

/// <summary>
/// The outcome of <see cref="QuestDungeons.CreateForQuest"/> AND
/// <see cref="QuestDungeons.CreateStandalone"/>: the dungeon file (the
/// caller persists it via <c>SaveRepository.WriteDungeon</c>), the dungeon
/// index entry to append (id/theme/floors/level/"accessible") and the
/// assigned dungeon id. PURE — nothing is appended or written anywhere; the
/// caller applies the pieces (file write + index append + — the inline path
/// only — <c>quest.Dungeon = DungeonId</c> before
/// <see cref="QuestOps.AddQuest"/>).
/// </summary>
/// <param name="Bound">
/// The dungeon file — quest-bound on <see
/// cref="QuestDungeons.CreateForQuest"/>; the CARVED (unbound) file on
/// <see cref="QuestDungeons.CreateStandalone"/> (no flag bind — §13.2's
/// create_dungeon row; the field name is the §5 sketch's record shape).
/// </param>
/// <param name="NewIndexEntry">
/// The index entry for <c>world.json</c>'s dungeon index. Declared nullable
/// in the §5 sketch; <see cref="QuestDungeons.CreateForQuest"/> AND
/// <see cref="QuestDungeons.CreateStandalone"/> (the T2.3 standalone carve)
/// both return it non-null.
/// </param>
/// <param name="DungeonId">The assigned dungeon id (<c>dg_{theme}_{NN}</c>).</param>
public record QuestDungeonResult(DungeonFile Bound, DungeonIndexEntry? NewIndexEntry, string DungeonId);

/// <summary>
/// The inline <c>new_dungeon</c> creation + the existing-bind entry (M4
/// T1.4, D6): <see cref="CreateForQuest"/> carves a fresh dungeon for a
/// quest (id scheme + D6 seed streams + clamped level + <c>quest.Floors</c>)
/// and binds its flags via <see cref="QuestBinder"/>;
/// <see cref="BindExisting"/> binds a quest's flags onto an already-carved
/// dungeon file; <see cref="CreateStandalone"/> (M4 T2.3) carves a
/// questless dungeon (§13.2's create_dungeon row — the same id scheme +
/// streams + clamp, NO flag bind). PURE: no file IO (D10 — the application
/// layer persists), inputs never mutated, deterministic given the inputs
/// (same seed → identical file bytes).
/// </summary>
/// <remarks>
/// <para>
/// The theme source for inline creation is documented in the file header:
/// the caller passes the bare <see cref="ThemeCatalog"/> theme id as
/// <c>quest.Dungeon</c>; the assigned id replaces it before
/// <see cref="QuestOps.AddQuest"/>.
/// </para>
/// </remarks>
public static class QuestDungeons
{
    /// <summary>
    /// The D6 carve-stream base index: the generation seed is
    /// <c>SeededRng.Mix(campaignSeed, 3000 + dungeonCountBefore)</c> — clear
    /// of the shipped streams (0..length-1, 999, 1000+k, 2000+k).
    /// </summary>
    private const long CarveStreamBase = 3000;

    /// <summary>
    /// The D6 bind-stream base index: the placement seed is
    /// <c>SeededRng.Mix(campaignSeed, 4000 + dungeonCountBefore)</c> — clear
    /// of the shipped streams (0..length-1, 999, 1000+k, 2000+k) and of the
    /// carve stream above.
    /// </summary>
    private const long BindStreamBase = 4000;

    /// <summary>
    /// The dungeon-id shape with the NN capture — the CampaignFactory
    /// contract (<c>^dg_(\w+)_\d{2}$</c>) plus the 2-digit NN group the D6
    /// id scan parses (<c>dg_crypt_07</c> → theme "crypt", NN 7).
    /// </summary>
    private static readonly Regex DungeonIdPattern =
        new(@"^dg_(\w+)_(\d{2})$", RegexOptions.Compiled);

    /// <summary>
    /// Creates the inline dungeon for <paramref name="quest"/> (D6): assigns
    /// <c>dg_{theme}_{NN}</c> (NN = the 2-digit max existing NN for the
    /// theme across <c>world.Dungeons</c> ids + <c>arc</c> quest dungeon ids,
    /// +1), carves it via <see cref="DungeonGenerator.Generate"/> with the
    /// D6 carve seed, binds the quest's flags via
    /// <see cref="QuestBinder.BindQuest"/> with the D6 bind seed, and returns
    /// the bound file + the index entry + the assigned id. PURE: the inputs
    /// (<c>quest</c>, <c>world</c>, <c>arc</c>) are never mutated — the
    /// caller persists the file, appends the index entry and sets
    /// <c>quest.Dungeon = DungeonId</c> before
    /// <see cref="QuestOps.AddQuest"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Theme source (file header — interpretation recorded): the caller
    /// passes the bare theme id as <c>quest.Dungeon</c> for the inline case;
    /// <see cref="ThemeCatalog.ById"/> validates it up front (no RNG draws
    /// precede the failure — the QuestBinder precedent), so an unknown theme
    /// throws <see cref="KeyNotFoundException"/> — the generator precedent.
    /// </para>
    /// <para>
    /// <c>dungeonCountBefore</c> (the D6 seed index) is
    /// <c>world.Dungeons.Count</c> — the index size before the append; it
    /// grows per inline creation (T2.2's per-def seeding grows it per def).
    /// The level is the caller-passed <paramref name="dungeonLevel"/> (the
    /// party average — §6.3) clamped to [1, 100]; the floors are
    /// <c>quest.Floors</c> (1–4 — the generator validates the range, its
    /// <see cref="ArgumentException"/> propagates).
    /// </para>
    /// </remarks>
    /// <param name="quest">
    /// The quest the dungeon is created for — its <c>Dungeon</c> field
    /// carries the bare theme id (the inline contract), its <c>Floors</c>
    /// the floor count (1–4), its <c>Flags</c> the declarations to bind.
    /// </param>
    /// <param name="dungeonLevel">
    /// The dungeon level the caller resolves from the party average (§6.3 —
    /// side-quest levels attach to the current scale); clamped to [1, 100].
    /// </param>
    /// <param name="campaignSeed">The campaign seed the D6 seed streams derive from.</param>
    /// <param name="world">The campaign world state (the dungeon index — the NN source + the seed-count derivation).</param>
    /// <param name="arc">The campaign story arc (the quest-dungeon-id NN source).</param>
    /// <returns>
    /// The <see cref="QuestDungeonResult"/>: the bound file, the index entry
    /// (id/theme/floors/level/"accessible") and the assigned id.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="quest"/>, <paramref name="world"/> or
    /// <paramref name="arc"/> is null.
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// <c>quest.Dungeon</c> is not a <see cref="ThemeCatalog"/> theme id
    /// (the generator precedent — the message names the offender).
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Propagated from <see cref="DungeonGenerator.Generate"/> — e.g.
    /// <c>quest.Floors</c> outside [1, 4] (§12.1).
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Propagated from <see cref="QuestBinder.BindQuest"/> (degenerate
    /// dungeons only — practically unreachable on generated floors).
    /// </exception>
    public static QuestDungeonResult CreateForQuest(Quest quest, int dungeonLevel, long campaignSeed,
        WorldState world, StoryArcFile arc)
    {
        ArgumentNullException.ThrowIfNull(quest);

        // Carve (the shared D6 path — the theme rides quest.Dungeon for the
        // inline case, the file header's theme-source contract).
        (string dungeonId, DungeonFile carved) = Carve(
            quest.Dungeon, quest.Floors, dungeonLevel, campaignSeed, world, arc, name: null);

        // Bind (the D6 bind seed — QuestBinder stays the placement engine).
        // dungeonCountBefore is unchanged by the pure carve (the index grows
        // only when the CALLER appends the entry).
        DungeonFile bound = QuestBinder.BindQuest(
            carved, quest, new SeededRng(SeededRng.Mix(campaignSeed, BindStreamBase + world.Dungeons.Count)));

        // The index entry mirrors the factory's shape (id/theme/floors/level/
        // status — bound.Floors.Count / bound.Level / bound.Status echo the
        // scheme; the generator's assembly sets "accessible").
        return new QuestDungeonResult(
            bound,
            new DungeonIndexEntry(bound.Id, bound.ThemeId, bound.Floors.Count, bound.Level, bound.Status),
            dungeonId);
    }

    /// <summary>
    /// Binds <paramref name="quest"/>'s flags onto an already-carved
    /// <paramref name="dungeon"/> (the existing-dungeon path of add_quest —
    /// §13.2's known-id case): a THIN wrapper over
    /// <see cref="QuestBinder.BindQuest"/> with the D6 bind seed — the
    /// placement engine stays QuestBinder's (do not rebuild). Returns a NEW
    /// <see cref="DungeonFile"/> (bound floors + the original flags followed
    /// by the new placements); the input file is never mutated (the
    /// QuestBinder contract).
    /// </summary>
    /// <remarks>
    /// <paramref name="existingDungeonCount"/> is the dungeon count BEFORE
    /// the bind — the D6 stream discipline keeps <c>4000 + n</c> clear of
    /// the carve stream (<c>3000 + n</c>) and every shipped stream; the
    /// caller passes <c>world.Dungeons.Count</c> (T2.2's per-def seeding
    /// grows it per def). The quest's <c>Dungeon</c> field is NOT matched
    /// against the dungeon's id here (the QuestBinder contract — the caller
    /// resolved the target dungeon first).
    /// </remarks>
    /// <param name="dungeon">The existing dungeon file to bind onto.</param>
    /// <param name="quest">The quest whose flags to bind (its <c>Flags</c> drive the placements).</param>
    /// <param name="campaignSeed">The campaign seed the D6 bind stream derives from.</param>
    /// <param name="existingDungeonCount">The dungeon count before the bind (the D6 seed index).</param>
    /// <returns>The NEW bound file (the input never mutated).</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="dungeon"/> or <paramref name="quest"/> is null.
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// Propagated from <see cref="QuestBinder.BindQuest"/> via
    /// <see cref="ThemeCatalog.ById"/> — the dungeon's theme is unknown.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Propagated from <see cref="QuestBinder.BindQuest"/> (degenerate
    /// dungeons / out-of-range flag purposes only).
    /// </exception>
    public static DungeonFile BindExisting(DungeonFile dungeon, Quest quest, long campaignSeed, int existingDungeonCount)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        ArgumentNullException.ThrowIfNull(quest);

        return QuestBinder.BindQuest(
            dungeon, quest, new SeededRng(SeededRng.Mix(campaignSeed, BindStreamBase + existingDungeonCount)));
    }

    /// <summary>
    /// Carves a STANDALONE dungeon — NO quest (§13.2's create_dungeon row;
    /// M4 T2.3): the same D6 id scheme + carve stream + level clamp as
    /// <see cref="CreateForQuest"/>, with NO flag bind (m3.md D1 names
    /// create_dungeon as arriving in M4; the §20 gate does not depend on
    /// it). The engine assigns the id + level (§13.2 — the level is the
    /// caller-passed party average clamped to [1, 100]);
    /// <paramref name="name"/> is the optional display name (null → the
    /// generator's seeded NameFragments pick).
    /// </summary>
    /// <remarks>
    /// The D6 carve seed is <c>SeededRng.Mix(campaignSeed, 3000 + n)</c>
    /// with <c>n = world.Dungeons.Count</c> (the index size BEFORE the
    /// append) — the same stream as <see cref="CreateForQuest"/>'s carve;
    /// the bind stream (4000 + n) is UNUSED on this path (no bind). The
    /// returned <see cref="QuestDungeonResult.NewIndexEntry"/> is NON-NULL:
    /// the caller appends it + persists <see cref="QuestDungeonResult.Bound"/>
    /// via <c>SaveRepository.WriteDungeon</c> (D10 — the application layer).
    /// </remarks>
    /// <param name="themeId">
    /// The bare <see cref="ThemeCatalog"/> theme id — validated up front
    /// (no RNG draws precede the failure); unknown →
    /// <see cref="KeyNotFoundException"/> (the generator precedent).
    /// </param>
    /// <param name="floors">The floor count (1–4 — the generator validates the range, its <see cref="ArgumentException"/> propagates).</param>
    /// <param name="name">The optional display name — null → the generator's seeded NameFragments pick.</param>
    /// <param name="dungeonLevel">
    /// The dungeon level the caller resolves from the party average (§6.3 —
    /// the caller's rounding); clamped to [1, 100].
    /// </param>
    /// <param name="campaignSeed">The campaign seed the D6 seed streams derive from.</param>
    /// <param name="world">The campaign world state (the dungeon index — the NN source + the seed-count derivation).</param>
    /// <param name="arc">The campaign story arc (the quest-dungeon-id NN source).</param>
    /// <returns>
    /// The <see cref="QuestDungeonResult"/>: the carved (UNBOUND) file, the
    /// index entry (id/theme/floors/level/"accessible" — non-null) and the
    /// assigned id.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="world"/> or <paramref name="arc"/> is null.
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// <paramref name="themeId"/> is not a <see cref="ThemeCatalog"/> theme
    /// id (the generator precedent — the message names the offender).
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Propagated from <see cref="DungeonGenerator.Generate"/> — e.g.
    /// <paramref name="floors"/> outside [1, 4] (§12.1).
    /// </exception>
    public static QuestDungeonResult CreateStandalone(
        string themeId, int floors, string? name, int dungeonLevel, long campaignSeed,
        WorldState world, StoryArcFile arc)
    {
        (string dungeonId, DungeonFile carved) = Carve(
            themeId, floors, dungeonLevel, campaignSeed, world, arc, name);

        // The index entry mirrors CreateForQuest's (id/theme/floors/level/
        // status — the generator's assembly sets "accessible"); NON-NULL on
        // both carve entry points (the record's nullability is the §5
        // sketch's, carried for this T2.3 reuse).
        return new QuestDungeonResult(
            carved,
            new DungeonIndexEntry(carved.Id, carved.ThemeId, carved.Floors.Count, carved.Level, carved.Status),
            dungeonId);
    }

    /// <summary>
    /// The shared D6 carve path (T2.3 — ONE path across the carve entry
    /// points): theme validation (no RNG draws precede the failure — the
    /// QuestBinder precedent), the D6 id assignment, the level clamp and the
    /// generator request in the factory's shape (the D6 scheme carries no
    /// campaign-day input — CreatedDay defaults to 1). The D6 carve seed is
    /// <c>SeededRng.Mix(campaignSeed, CarveStreamBase + world.Dungeons.Count)</c>
    /// — dungeonCountBefore is the index size BEFORE the append (the pure
    /// carve never grows it; the CALLER appends the index entry).
    /// </summary>
    /// <param name="themeId">The bare theme id (validated via <see cref="ThemeCatalog.ById"/>).</param>
    /// <param name="floors">The floor count (the generator validates the range).</param>
    /// <param name="dungeonLevel">The caller-passed party average — clamped to [1, 100].</param>
    /// <param name="campaignSeed">The campaign seed the D6 carve stream derives from.</param>
    /// <param name="world">The campaign world state (the NN source + the seed-count derivation).</param>
    /// <param name="arc">The campaign story arc (the quest-dungeon-id NN source).</param>
    /// <param name="name">The optional display name — null → the seeded NameFragments pick.</param>
    /// <returns>The assigned id + the carved file (the caller binds/persists).</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="world"/> or <paramref name="arc"/> is null.
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// <paramref name="themeId"/> is not a <see cref="ThemeCatalog"/> theme id.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Propagated from <see cref="DungeonGenerator.Generate"/> — e.g.
    /// <paramref name="floors"/> outside [1, 4] (§12.1).
    /// </exception>
    private static (string DungeonId, DungeonFile Carved) Carve(
        string themeId, int floors, int dungeonLevel, long campaignSeed,
        WorldState world, StoryArcFile arc, string? name)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(arc);

        // Theme validation up front (no RNG draws precede the failure — the
        // QuestBinder precedent); an unknown id propagates its
        // KeyNotFoundException (the generator precedent).
        ThemeCatalog.ById(themeId);

        // NN (D6): the 2-digit max+1 for THIS theme across both id sources.
        string dungeonId = AssignDungeonId(themeId, world, arc);

        // dungeonCountBefore (D6): the index size before the append — the
        // seed-count derivation documented in the file header.
        int dungeonCountBefore = world.Dungeons.Count;

        // Level (D6 / §6.3): the caller-passed party average, clamped.
        int level = Math.Clamp(dungeonLevel, 1, 100);

        // The factory's request shape (name null → the seeded NameFragments
        // pick). The D6 carve seed.
        DungeonFile carved = DungeonGenerator.Generate(new DungeonRequest(
            Id: dungeonId,
            ThemeId: themeId,
            Floors: floors,
            Level: level,
            Seed: SeededRng.Mix(campaignSeed, CarveStreamBase + dungeonCountBefore),
            Name: name));

        return (dungeonId, carved);
    }

    /// <summary>
    /// The D6 id assignment: <c>dg_{theme}_{NN}</c> where NN is the 2-digit
    /// max existing NN for <paramref name="themeId"/> across BOTH sources —
    /// <c>world.Dungeons</c> ids + <c>arc</c> quest dungeon ids — +1. A
    /// theme with no existing id starts at NN 01 (the stub's 1-based index
    /// precedent). Ids that do not match the shape (or name another theme)
    /// are skipped — the scan only counts well-formed ids of the target
    /// theme.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="world"/> or <paramref name="arc"/> is null.
    /// </exception>
    private static string AssignDungeonId(string themeId, WorldState world, StoryArcFile arc)
    {
        // 0 = "no existing NN for this theme" → NN starts at 01.
        int max = 0;
        foreach (DungeonIndexEntry entry in world.Dungeons)
        {
            max = TrackMaxNN(entry.Id, themeId, max);
        }

        foreach (Quest quest in arc.Quests)
        {
            max = TrackMaxNN(quest.Dungeon, themeId, max);
        }

        return $"dg_{themeId}_{max + 1:00}";
    }

    /// <summary>
    /// Tracks the max NN when <paramref name="id"/> is a well-formed id of
    /// <paramref name="themeId"/> (the shape regex + an ordinal theme-group
    /// comparison); otherwise returns <paramref name="max"/> unchanged.
    /// </summary>
    private static int TrackMaxNN(string id, string themeId, int max)
    {
        Match match = DungeonIdPattern.Match(id);
        if (!match.Success || !string.Equals(match.Groups[1].Value, themeId, StringComparison.Ordinal))
        {
            return max;
        }

        return Math.Max(max, int.Parse(match.Groups[2].Value));
    }
}