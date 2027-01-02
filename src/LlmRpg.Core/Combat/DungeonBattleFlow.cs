using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Combat;

// Composes dive battles from DungeonRunner tile triggers or random
// encounters into a deterministic DungeonBattlePlan. Tile battles use the
// persisted PartyRoster at the cell when present (composition is then
// independent of battleSeed and StepsTaken); roster battles apply the
// affixes pre-rolled at creation time from each member's stored
// AffixIds (Phase 4 — no battle-time roll, no campaign seed). Legacy
// roster-less cells fall back to a template lookup with a size derived
// from the dungeon seed and the cell hash, and roll affixes
// deterministically keyed on dungeon.Seed + the cell hash (see
// ApplyLegacyAffixes). Random encounters consume no tile and consume
// the dungeon's persisted encounter pool (v2); legacy roster-less / v1
// dungeons fall back to DungeonEncounters.DrawParty (affixes keyed on
// dungeon.Seed + battleSeed).

/// <summary>One composed dive battle: active party, enemies (band party or single boss), battle seed, and triggering tile key (null for random encounters).</summary>
public sealed record DungeonBattlePlan(
    IReadOnlyList<Combatant> Party,
    IReadOnlyList<Combatant> Enemies,
    long BattleSeed,
    string? SourceTileKey);

/// <summary>Composes dive battles from tile triggers or random encounters and starts sessions over them. Deterministic; only IO is the party read.</summary>
public static class DungeonBattleFlow
{
    private const string BossPartyPrefix = "boss_";

    /// <summary>Tile battle for the runner's current cell: the persisted roster
    /// (<see cref="DungeonRunner.ResolvePartyRoster"/>) when present, else the
    /// legacy template lookup with a cell-hash-derived size. The battleSeed
    /// seeds only the resulting <see cref="BattleSession"/>, never
    /// composition. Roster battles apply the pre-rolled stored
    /// <see cref="RosterMember.AffixIds"/>; legacy roster-less battles
    /// roll affixes keyed on dungeon.Seed + the cell hash.</summary>
    public static DungeonBattlePlan PrepareTileBattle(SaveRepository repo, string campaignId,
        DungeonRunner runner, long battleSeed)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(runner);

        List<Combatant> party = LoadActiveParty(repo, campaignId);
        DungeonFile dungeon = runner.Dungeon;
        (int x, int y) = runner.Position;
        int floor = runner.FloorIndex;

        PartyRoster? roster = runner.ResolvePartyRoster(x, y);
        IReadOnlyList<Combatant> enemies = roster is not null
            ? ApplyStoredAffixes(MonsterStats.ForRoster(dungeon.ThemeId, roster, dungeon.Level), roster)
            : ApplyLegacyAffixes(
                LegacyEnemies(dungeon, runner.ResolveMonsterPartyId(x, y), floor, x, y),
                dungeon.ThemeId, dungeon.Seed, LegacyKey(floor, x, y));

        return new DungeonBattlePlan(party, enemies, battleSeed, DungeonCells.CellKey(floor, x, y));
    }

    /// <summary>
    /// POI battle for the runner's current cell, using the POI's own
    /// <paramref name="partyId"/> (from <c>poi.Encounter</c>) instead of the
    /// cell's feature/placement lookup. When the cell carries a persisted
    /// roster whose TemplateId matches <paramref name="partyId"/>, that
    /// roster composes the battle (the encounter is authoritative — a
    /// roster for a different template is ignored); otherwise the legacy
    /// template lookup with a cell-hash-derived size applies. Callers must
    /// validate the id first via <see cref="ResolvePoiPartyId"/> — this
    /// method still propagates <see cref="MonsterStats"/>'s guard for an
    /// invalid id, like <see cref="PrepareTileBattle"/>.
    /// </summary>
    public static DungeonBattlePlan PreparePoiBattle(SaveRepository repo, string campaignId,
        DungeonRunner runner, long battleSeed, string partyId)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentException.ThrowIfNullOrEmpty(partyId);

        List<Combatant> party = LoadActiveParty(repo, campaignId);
        DungeonFile dungeon = runner.Dungeon;
        (int x, int y) = runner.Position;
        int floor = runner.FloorIndex;

        PartyRoster? roster = runner.ResolvePartyRoster(x, y);
        bool useRoster = roster is not null
            && string.Equals(roster.TemplateId, partyId, StringComparison.Ordinal);
        IReadOnlyList<Combatant> enemies = useRoster
            ? ApplyStoredAffixes(MonsterStats.ForRoster(dungeon.ThemeId, roster!, dungeon.Level), roster!)
            : ApplyLegacyAffixes(
                LegacyEnemies(dungeon, partyId, floor, x, y),
                dungeon.ThemeId, dungeon.Seed, LegacyKey(floor, x, y));

        return new DungeonBattlePlan(party, enemies, battleSeed, DungeonCells.CellKey(floor, x, y));
    }

    /// <summary>
    /// Resolves the usable party id for a POI encounter at the runner's
    /// current cell, or null when no battle should be pushed. A non-empty
    /// <paramref name="poiEncounter"/> is authoritative and is used as-is
    /// (no placement fallback — a broken encounter must not silently fight
    /// a different party); a null/empty encounter falls back to
    /// <see cref="DungeonRunner.ResolveMonsterPartyId"/> on the current
    /// cell. Either candidate is validated against the dungeon's theme
    /// (band parties, or a <c>boss_</c> id naming a boss of that theme):
    /// an <c>"unknown"</c>, empty, unknown-theme, wrong-theme or otherwise
    /// unresolvable candidate yields null, so callers can resolve the POI
    /// without a battle instead of pushing a plan that would throw in
    /// <see cref="MonsterStats"/>.
    /// </summary>
    public static string? ResolvePoiPartyId(DungeonRunner runner, string? poiEncounter)
    {
        ArgumentNullException.ThrowIfNull(runner);

        string? candidate = !string.IsNullOrWhiteSpace(poiEncounter)
            ? poiEncounter.Trim()
            : runner.ResolveMonsterPartyId(runner.Position.X, runner.Position.Y);
        if (string.IsNullOrEmpty(candidate)
            || string.Equals(candidate, "unknown", StringComparison.Ordinal))
        {
            return null;
        }

        ThemeDef theme;
        try
        {
            theme = ThemeCatalog.ById(runner.Dungeon.ThemeId);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }

        if (candidate.StartsWith(BossPartyPrefix, StringComparison.Ordinal))
        {
            string bossId = candidate[BossPartyPrefix.Length..];
            BossDef? boss = BossCatalog.All.FirstOrDefault(b => b.Id == bossId);
            return boss is not null && boss.ThemeId == theme.Id ? candidate : null;
        }

        foreach (ThemeBand band in theme.Bands)
        {
            foreach (PartyDef party in band.Parties)
            {
                if (party.Id == candidate)
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>Legacy (roster-less) composition for a tile/POI template id:
    /// a <c>boss_</c> id → <see cref="MonsterStats.ForBoss"/>; otherwise a
    /// band party whose size is derived deterministically from
    /// <c>Mix(dungeon.Seed, hash(floor, x, y))</c> within the template's
    /// [MinSize, MaxSize] bounds — never from battleSeed or StepsTaken.</summary>
    private static IReadOnlyList<Combatant> LegacyEnemies(
        DungeonFile dungeon, string partyId, int floor, int x, int y)
    {
        if (partyId.StartsWith(BossPartyPrefix, StringComparison.Ordinal))
        {
            return MonsterStats.ForBoss(dungeon.ThemeId, partyId[BossPartyPrefix.Length..], dungeon.Level);
        }

        ThemeDef theme = ThemeCatalog.ById(dungeon.ThemeId);
        PartyDef? party = null;
        foreach (ThemeBand band in theme.Bands)
        {
            party = band.Parties.FirstOrDefault(p => p.Id == partyId);
            if (party is not null)
            {
                break;
            }
        }
        if (party is null)
        {
            // Preserve ForParty's guard (naming the id) for unknown ids.
            return MonsterStats.ForParty(dungeon.ThemeId, partyId, dungeon.Level, 1);
        }

        long cellSeed = SeededRng.Mix(dungeon.Seed,
            SeededRng.Mix(floor, SeededRng.Mix(x, y)));
        int size = new SeededRng(cellSeed).NextInt(party.MinSize, party.MaxSize + 1);
        return MonsterStats.ForParty(dungeon.ThemeId, partyId, dungeon.Level, size);
    }

    /// <summary>Random-encounter battle: for v2 dungeons with an encounter
    /// pool, composes <see cref="MonsterStats.ForRoster"/> from the roster
    /// at <see cref="DungeonRunner.NextEncounterRoster"/> (composition is
    /// then independent of battleSeed); the battleSeed seeds only the
    /// resulting <see cref="BattleSession"/>. Pool battles apply the
    /// pre-rolled stored <see cref="RosterMember.AffixIds"/>. Legacy
    /// fallback (pool empty/null or FormatVersion &lt; 2) draws a band
    /// party via <see cref="DungeonEncounters.DrawParty"/> on a fresh
    /// stream seeded by battleSeed and rolls affixes keyed on
    /// dungeon.Seed + battleSeed (there is no cell for a random
    /// encounter). Consumes no tile; the caller advances the pool
    /// after a successful plan.</summary>
    public static DungeonBattlePlan PrepareRandomBattle(SaveRepository repo, string campaignId,
        DungeonRunner runner, long battleSeed)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(runner);

        List<Combatant> party = LoadActiveParty(repo, campaignId);

        DungeonFile dungeon = runner.Dungeon;
        PartyRoster? roster = dungeon.FormatVersion >= 2 ? runner.NextEncounterRoster() : null;
        IReadOnlyList<Combatant> enemies;
        if (roster is not null)
        {
            enemies = ApplyStoredAffixes(
                MonsterStats.ForRoster(dungeon.ThemeId, roster, dungeon.Level), roster);
        }
        else
        {
#pragma warning disable CS0618 // legacy fallback only
            (string partyId, int size) = DungeonEncounters.DrawParty(new SeededRng(battleSeed), dungeon);
#pragma warning restore CS0618
            enemies = ApplyLegacyAffixes(
                MonsterStats.ForParty(dungeon.ThemeId, partyId, dungeon.Level, size),
                dungeon.ThemeId, dungeon.Seed, battleSeed);
        }

        return new DungeonBattlePlan(
            Party: party,
            Enemies: enemies,
            BattleSeed: battleSeed,
            SourceTileKey: null);
    }

    /// <summary>Starts a BattleSession over the plan (seed, party, enemies, optional item stock).</summary>
    public static BattleSession StartSession(DungeonBattlePlan plan, IReadOnlyList<InventoryItem>? items = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new BattleSession(new BattleRequest(plan.BattleSeed, plan.Party, plan.Enemies, Items: items));
    }

    /// <summary>Applies the affixes pre-rolled at creation time, in
    /// roster order: enemy <c>i</c> takes the stored
    /// <see cref="RosterMember.AffixIds"/> of member <c>i</c> via
    /// <see cref="Affixes.ApplyByIds"/>. A null <c>AffixIds</c> (a
    /// pre-Phase-4 roster or a hand-built fixture) resolves as empty —
    /// unmodified; a stored empty list is likewise unmodified. No roll
    /// happens here: the same roster always yields the same affixed
    /// enemies, independent of battleSeed and StepsTaken.</summary>
    private static IReadOnlyList<Combatant> ApplyStoredAffixes(
        IReadOnlyList<Combatant> enemies, PartyRoster roster)
    {
        var affixed = new List<Combatant>(enemies.Count);
        for (int i = 0; i < enemies.Count; i++)
        {
            IReadOnlyList<string>? affixIds = i < roster.Members.Count
                ? roster.Members[i].AffixIds
                : null;
            affixed.Add(Affixes.ApplyByIds(enemies[i], affixIds));
        }
        return affixed;
    }

    /// <summary>Legacy-only affix roll for roster-less composition
    /// (FormatVersion &lt; 2, roster null, or an empty pool): each
    /// enemy rolls via <see cref="Affixes.Roll"/> keyed on
    /// <paramref name="dungeonSeed"/> + <paramref name="key"/> (the
    /// cell hash for tile/POI battles, the battleSeed for random
    /// draws) + the enemy ordinal — deterministic for a fixed
    /// dungeon/seed, never campaignSeed (creation-time pre-roll
    /// superseded it) and never StepsTaken. Boss class only for
    /// bosses. <see cref="Affixes.Apply"/> sets the AffixId1/AffixId2
    /// carriers itself (up to two, in roll order).</summary>
    private static IReadOnlyList<Combatant> ApplyLegacyAffixes(
        IReadOnlyList<Combatant> enemies, string themeId, long dungeonSeed, long key)
    {
        var affixed = new List<Combatant>(enemies.Count);
        for (int i = 0; i < enemies.Count; i++)
        {
            Combatant enemy = enemies[i];
            int spawnIndex = unchecked((int)(
                SeededRng.Mix(SeededRng.Mix(dungeonSeed, key), i) & 0x7FFFFFFFL));
            AffixSpawnClass spawnClass = enemy.IsBoss ? AffixSpawnClass.Boss : AffixSpawnClass.Normal;
            affixed.Add(Affixes.Apply(enemy,
                Affixes.Roll(themeId, dungeonSeed, spawnIndex, spawnClass)));
        }
        return affixed;
    }

    /// <summary>The legacy affix key for a tile/POI cell: the same
    /// Mix-chained cell hash <see cref="LegacyEnemies"/> uses for its
    /// size roll (floor, x, y).</summary>
    private static long LegacyKey(int floor, int x, int y) =>
        SeededRng.Mix(floor, SeededRng.Mix(x, y));

    /// <summary>Projects the persisted active party (reserves sit out) into combatants, in roster order.</summary>
    private static List<Combatant> LoadActiveParty(SaveRepository repo, string campaignId)
    {
        PartyFile party = repo.ReadParty(campaignId);
        return [.. party.Active.Select(Combatant.FromCharacter)];
    }
}
