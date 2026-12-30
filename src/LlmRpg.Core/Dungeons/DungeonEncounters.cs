using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Dungeons;

// Random-encounter recipes (spec §12.8; plan §5 sketch; plan decisions
// D3/D5). Pure, deterministic helpers over the immutable DungeonFile — no
// state, no IO, no wall clock / System.Random / GUIDs:
//
// - RollInterval (§12.8 "interval = randInt(4, encounter_rate)", D3): one
//   fresh SeededRng stream derived as
//   Mix(campaignSeed, Mix(dungeon.Seed, 41)); the interval is re-derived
//   identically on every entry (same campaign + dungeon seeds → same
//   interval, including TPK re-entry per §12.8's "fresh roll" — §12.2
//   rule 6 replayability).
// - DrawParty (§12.8 "a monster party is drawn at random from the dungeon
//   theme's party pool", §12.3): the caller supplies the stream; fixed
//   draw order — band party pick, then party-size roll in
//   [MinSize, MaxSize].
// - BattleSeed (D5): Mix(dungeon.Seed, Mix(campaignSeed, triggerStep)) —
//   deterministic, distinct per trigger step; feeds the battle engine's
//   single SeededRng stream.
//
// The band mapping (Math.Clamp(dungeonLevel / 10, 0, 2)) copies
// DungeonGenerator.PlaceDeadEndFeatures (DungeonGenerator.cs:1094) — the
// generator's POC-simple mapping; retune both sites together.
//
// M7 T2.3 ENCOUNTER-RATE RECONCILIATION (band kept: [4, 12]): the §12.1
// default map is 24×24 with 1–4 floors and 10–16-step room intervals, so a
// floor's entrance→stairs trek runs roughly 30–60 successful moves. The
// band's mean interval is 8 steps (inclusive 4–12), i.e. ~4–7 random
// encounters per floor — dense enough that exploration has real attrition
// (and the dive HUD counter matters) while short enough that a floor is
// still clearable before a TPK. Both endpoints are pinned by existing
// contracts (rule 10): the 4 floor is §12.8's literal randInt(4, rate)
// lower bound (DungeonEncounterTests) and the 12 ceiling is the §12.1
// persisted default encounter_rate (DungeonRequest/M5AcceptanceTests/Io).
// No constant changes; the band is documented here and pinned by
// BalanceTests' encounter-interval invariant.

/// <summary>
/// Deterministic random-encounter recipes for §12.8: the per-entry step
/// interval roll, the theme party draw, and the battle-seed derivation
/// (plan decisions D3/D5). Pure over the immutable <see cref="DungeonFile"/>.
/// </summary>
public static class DungeonEncounters
{
    /// <summary>
    /// Lower bound of the §12.8 encounter interval (the <c>randInt(4, rate)</c>
    /// lower bound) — the ONE tunable in this file. M7 T2.3 reconciled the
    /// band [<see cref="IntervalMin"/>, default encounter_rate 12] against
    /// the 24×24 / 1–4-floor dive loop (mean 8 steps → ~4–7 encounters per
    /// floor; see the file header) and KEPT 4: the lower bound is the
    /// §12.8 literal and is pinned by the existing encounter tests.
    /// </summary>
    public const int IntervalMin = 4;

    /// <summary>
    /// Rolls the step interval for a dungeon visit: an inclusive value in
    /// [<see cref="IntervalMin"/>, <see cref="DungeonFile.EncounterRate"/>]
    /// (spec §12.8 <c>interval = randInt(4, encounter_rate)</c>), or the
    /// constant <see cref="IntervalMin"/> when the rate is ≤ 4. The range is
    /// read inclusively via <c>NextInt(min, max + 1)</c> — the
    /// <see cref="LevelScaling.RollPartySize"/> idiom.
    /// </summary>
    /// <remarks>
    /// D3: one fresh <see cref="SeededRng"/> derived as
    /// <c>Mix(campaignSeed, Mix(dungeon.Seed, 41))</c>. Spec §12.2 rule 6 —
    /// deterministic and replayable: the same campaign seed + dungeon always
    /// yield the same interval, and a TPK re-entry (§12.8 "fresh roll")
    /// re-derives the identical interval (the free-roll variance is the
    /// plan's flagged alternative, not implemented).
    /// </remarks>
    public static int RollInterval(long campaignSeed, DungeonFile dungeon)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        var rng = new SeededRng(SeededRng.Mix(campaignSeed, SeededRng.Mix(dungeon.Seed, 41)));
        // Inclusive [IntervalMin, EncounterRate]; max(IntervalMin + 1, …)
        // keeps the range non-empty (rate ≤ 4 → constant IntervalMin).
        return rng.NextInt(IntervalMin, Math.Max(IntervalMin + 1, dungeon.EncounterRate + 1));
    }

    /// <summary>
    /// Draws a random-encounter party for <paramref name="dungeon"/>'s theme
    /// and level band: the party id and a size in [MinSize, MaxSize]
    /// (spec §12.8 / §12.3). Band selection is
    /// <c>Math.Clamp(dungeon.Level / 10, 0, 2)</c> — the same POC-simple
    /// mapping as <see cref="DungeonGenerator.PlaceDeadEndFeatures"/>
    /// (DungeonGenerator.cs:1094); retune both sites together.
    /// </summary>
    /// <remarks>
    /// Draw order on the supplied <paramref name="rng"/> stream (callers pass
    /// a fresh <see cref="SeededRng"/> per draw): one <c>Pick</c> over the
    /// band's parties, then one <c>NextInt(MinSize, MaxSize + 1)</c> for the
    /// size. Deterministic per stream — same seed, same draw; the supplied
    /// stream is the ONLY stream this call touches.
    /// </remarks>
    /// <exception cref="KeyNotFoundException">
    /// Thrown when <see cref="DungeonFile.ThemeId"/> is not a v1 theme id
    /// (<see cref="ThemeCatalog.ById"/>).
    /// </exception>
    public static (string PartyId, int Size) DrawParty(SeededRng rng, DungeonFile dungeon)
    {
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(dungeon);
        int bandIndex = Math.Clamp(dungeon.Level / 10, 0, 2);
        ThemeDef theme = ThemeCatalog.ById(dungeon.ThemeId);
        ThemeBand band = DungeonGenerator.ResolveBand(theme, bandIndex);
        PartyDef party = rng.Pick(band.Parties);
        int size = rng.NextInt(party.MinSize, party.MaxSize + 1);
        return (party.Id, size);
    }

    /// <summary>
    /// Derives the battle seed for a trigger at
    /// <paramref name="triggerStep"/>:
    /// <c>Mix(dungeon.Seed, Mix(campaignSeed, triggerStep))</c> (plan
    /// decision D5). Deterministic per (campaign, dungeon, step) and distinct
    /// across trigger steps, so each encounter runs the engine's single
    /// <see cref="SeededRng"/> stream deterministically and is replayable
    /// (§12.2 rule 6).
    /// </summary>
    public static long BattleSeed(long campaignSeed, DungeonFile dungeon, int triggerStep)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        return SeededRng.Mix(dungeon.Seed, SeededRng.Mix(campaignSeed, triggerStep));
    }
}
