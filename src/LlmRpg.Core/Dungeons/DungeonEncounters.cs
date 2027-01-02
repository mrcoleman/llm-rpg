using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Dungeons;

/// <summary>
/// Deterministic random-encounter recipes (§12.8): the per-entry step interval
/// roll, the theme party draw, and the battle-seed derivation. Pure over the
/// immutable <see cref="DungeonFile"/>; the band mapping
/// <c>Math.Clamp(level / 10, 0, 2)</c> is shared with
/// <see cref="DungeonGenerator.PlaceDeadEndFeatures"/> — retune both together.
/// </summary>
public static class DungeonEncounters
{
    /// <summary>Lower bound of the §12.8 encounter interval (<c>randInt(4, rate)</c>).</summary>
    public const int IntervalMin = 4;

    /// <summary>
    /// Inclusive step interval in [<see cref="IntervalMin"/>,
    /// <see cref="DungeonFile.EncounterRate"/>] (or <see cref="IntervalMin"/>
    /// when the rate is ≤ 4), from a fresh stream derived as
    /// <c>Mix(campaignSeed, Mix(dungeon.Seed, 41))</c> — re-derived
    /// identically on every entry, including TPK re-entry.
    /// </summary>
    public static int RollInterval(long campaignSeed, DungeonFile dungeon)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        var rng = new SeededRng(SeededRng.Mix(campaignSeed, SeededRng.Mix(dungeon.Seed, 41)));
        return rng.NextInt(IntervalMin, Math.Max(IntervalMin + 1, dungeon.EncounterRate + 1));
    }

    /// <summary>
    /// Draws a party id and size in [MinSize, MaxSize] for the dungeon's
    /// theme/level band (§12.8 / §12.3): one <c>Pick</c> over the band's
    /// parties, then one size roll — draw order is part of the contract.
    /// </summary>
    /// <remarks>
    /// Deprecated: legacy fallback only, for dungeons with no encounter
    /// pool or FormatVersion &lt; 2. v2 dungeons consume the persisted
    /// encounter pool via <see cref="DungeonRunner.NextEncounterRoster"/>.
    /// </remarks>
    /// <exception cref="KeyNotFoundException">Unknown <see cref="DungeonFile.ThemeId"/>.</exception>
    [Obsolete("Legacy fallback only: v2 dungeons consume the persisted encounter pool via DungeonRunner.NextEncounterRoster.")]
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
    /// Battle seed for a trigger at <paramref name="triggerStep"/>:
    /// <c>Mix(dungeon.Seed, Mix(campaignSeed, triggerStep))</c> — distinct
    /// per trigger step and replayable.
    /// </summary>
    public static long BattleSeed(long campaignSeed, DungeonFile dungeon, int triggerStep)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        return SeededRng.Mix(dungeon.Seed, SeededRng.Mix(campaignSeed, triggerStep));
    }
}
