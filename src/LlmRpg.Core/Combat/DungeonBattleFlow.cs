using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Combat;

// Dive-battle composition (M5 T1.5; spec §9 / §11.2 / §12.3 / §12.8; plan
// decisions D5/D6). The bridge between the DungeonRunner exploration runtime
// and the interactive BattleSession: turns a tile trigger (a monster marker
// or a quest trigger — QuestBinder's "boss_" + BossId convention for the
// boss variant) or a §12.8 random encounter into one deterministic
// DungeonBattlePlan and then starts the session over it. Pure composition —
// no wall clock, no System.Random, no GUIDs, no battle mutation and no file
// writes (the only IO is the repository's party read; outcome persistence is
// CombatFlow.ResolveOutcome's job after the session finishes).
//
// - PARTY: the persisted ACTIVE roster projected through
//   Combatant.FromCharacter (the guild reserves sit out — the CombatFlow
//   idiom); the projection is recomputed from party.json on every compose.
// - TILE BATTLE (§11.2): the tile party id comes from
//   DungeonRunner.ResolveMonsterPartyId on the CURRENT cell (the
//   monster_party feature first, then the monster-purpose flag-placement
//   fallback, else "unknown"). A "boss_" prefix is stripped → the BossCatalog
//   id → MonsterStats.ForBoss (ONE elite IsBoss combatant — D6, confirmed by
//   the combat design pass's single-elite boss shape); any other id is a
//   band party via MonsterStats.ForParty with its size rolled by
//   LevelScaling.RollPartySize over a FRESH SeededRng(battleSeed) stream
//   (D6: floor features carry no size). SourceTileKey is the current cell
//   key ("{floor}:{x},{y}" — DungeonCells.CellKey). The §11.2 "Battle won"
//   flag flip is NOT part of composition: the scene wiring calls
//   DungeonRunner.SimulateVictory after a victory (T4.2), which clears the
//   cell and fires the monster flag.
// - RANDOM BATTLE (§12.8): DungeonEncounters.DrawParty over a FRESH
//   SeededRng(drawSeed) stream yields the band party id + size, then
//   MonsterStats.ForParty builds the enemies; SourceTileKey is null (no tile
//   consumed — the party comes "from around the corner"). The caller's D5
//   battle-seed recipe value serves as BOTH the draw-stream seed and the
//   plan's BattleSeed (see PrepareRandomBattle's remarks).
// - THEME / LEVEL: runner.Dungeon.ThemeId / runner.Dungeon.Level — §12.3
//   scaling flows through MonsterStats; no new scaling code lives here.
// - DETERMINISM (the M1 contract, D5): every RNG consumer gets its own
//   FRESH SeededRng(seed) instance — the tile size roll / DrawParty never
//   share a stream with the BattleSession that runs off plan.BattleSeed — so
//   the same seed yields an equal plan and equal scripted session play.
//   StartSession composes BattleRequest(plan.BattleSeed, plan.Party,
//   plan.Enemies) with the default MaxRounds; an empty active party
//   propagates the engine's degenerate Defeat rule (0 rounds).
//
// - AFFIX BATTLE PREP (M7 T2.4; spec §15.9, D6): affixes are ROLLED at
//   battle prep, only when the caller opts in with applyAffixes: true
//   (the real game path DiveScene passes true; the default keeps the raw
//   ForParty/ForBoss enemies, so the M5 composition contract and its
//   pinned tests stay untouched). Opt-in path: read the campaign seed
//   once via repo.ReadCampaignMeta(campaignId).Seed, derive each enemy's
//   stable spawn index = StepsTaken × SpawnIndexStride + enemy ordinal
//   (the D5 trigger step + combatant ordinal — deterministic, stable for
//   the same dungeon + campaign + trigger, unique per combatant within a
//   battle), roll Affixes.Roll(theme, campaignSeed, spawnIndex, spawnClass)
//   with spawnClass Normal for a band-party monster and Boss for the
//   single elite boss (Elite is unused in v1 — no elite spawn exists),
//   then Affixes.Apply(enemy, affixes) and store the rolled ids in the
//   Combatant AffixId1/AffixId2 carrier (value-comparable strings, max
//   stack 2). The affix roll draws off its OWN derived stream
//   (SeededRng(Affixes.RollSeed(campaignSeed, spawnIndex))) and never
//   touches the battle or reward streams. The plan carries the affixed
//   enemies; StartSession still wires plan.Enemies verbatim.

/// <summary>
/// One composed dive battle (M5 T1.5; spec §9, D5/D6): the persisted active
/// party projected to combatants, the composed enemies (one
/// <see cref="MonsterStats.ForParty"/> band party, or the single elite
/// <see cref="MonsterStats.ForBoss"/> boss), the battle seed driving <see
/// cref="DungeonBattleFlow.StartSession"/> and the victory payout stream, and
/// the triggering tile's key. <see cref="SourceTileKey"/> is the cell key
/// ("floor:x,y" — <see cref="DungeonCells.CellKey"/>) of the monster marker /
/// quest trigger, or null for a random encounter (no tile consumed — §12.8).
/// </summary>
/// <param name="Party">The active party combatants in roster order (projected via <see cref="Combatant.FromCharacter"/>; reserves sit out).</param>
/// <param name="Enemies">The enemy combatants — a band party (<see cref="MonsterStats.ForParty"/>) or a single elite boss (<see cref="MonsterStats.ForBoss"/>, D6).</param>
/// <param name="BattleSeed">The battle seed — the single <see cref="SeededRng"/> stream of <see cref="DungeonBattleFlow.StartSession"/> and the reward stream of <see cref="CombatFlow.ResolveOutcome"/> (D5).</param>
/// <param name="SourceTileKey">The triggering tile's cell key (<see cref="DungeonCells.CellKey"/>), or null for a random encounter.</param>
public sealed record DungeonBattlePlan(
    IReadOnlyList<Combatant> Party,
    IReadOnlyList<Combatant> Enemies,
    long BattleSeed,
    string? SourceTileKey);

/// <summary>
/// Composes dive battles from the exploration runtime (M5 T1.5; spec §9 /
/// §11.2 / §12.3 / §12.8, D5/D6): <see cref="PrepareTileBattle"/> for a
/// trigger on the runner's current cell (band party or the single elite boss
/// when the tile party id carries the <c>boss_</c> prefix),
/// <see cref="PrepareRandomBattle"/> for a §12.8 random encounter
/// (<see cref="DungeonEncounters.DrawParty"/>), and <see
/// cref="StartSession"/> to drive the composed plan interactively.
/// Deterministic and side-effect free: the same inputs yield an equal plan
/// and equal scripted session play; the only IO is the repository's party
/// read.
/// </summary>
public static class DungeonBattleFlow
{
    /// <summary>
    /// The QuestBinder boss-party prefix (QuestBinder.cs "boss_" + BossId) —
    /// a tile party id carrying it denotes a <see cref="BossDef"/> id after
    /// the prefix (D6).
    /// </summary>
    private const string BossPartyPrefix = "boss_";

    /// <summary>
    /// The spawn-index stride between consecutive trigger steps (M7 T2.4):
    /// spawnIndex = StepsTaken × SpawnIndexStride + enemy ordinal. Bounded
    /// party sizes (&lt; stride) therefore map every (trigger step, ordinal)
    /// pair to a distinct spawn index; the value is deterministic and stable
    /// for the same dungeon + campaign + trigger.
    /// </summary>
    private const int SpawnIndexStride = 1024;

    /// <summary>
    /// Composes a tile-triggered battle for the runner's CURRENT cell
    /// (M5 T1.5; spec §11.2, D6): the party is the persisted ACTIVE roster
    /// projected through <see cref="Combatant.FromCharacter"/> (reserves sit
    /// out); the tile party id comes from <see
    /// cref="DungeonRunner.ResolveMonsterPartyId"/> at the current position.
    /// A <c>boss_</c> prefix is stripped → <see cref="BossCatalog"/> id →
    /// <see cref="MonsterStats.ForBoss"/> (ONE elite <see
    /// cref="Combatant.IsBoss"/> combatant — D6); any other id resolves
    /// through <see cref="MonsterStats.ForParty"/> with the size rolled from
    /// a fresh <see cref="SeededRng"/>(<paramref name="battleSeed"/>) stream
    /// via <see cref="LevelScaling.RollPartySize"/> (D6: floor features carry
    /// no size). Theme and level come from <see
    /// cref="DungeonRunner.Dungeon"/> (<see cref="DungeonFile.ThemeId"/> /
    /// <see cref="DungeonFile.Level"/> — §12.3 scaling flows through
    /// <see cref="MonsterStats"/>). <see
    /// cref="DungeonBattlePlan.SourceTileKey"/> is the current cell key
    /// ("floor:x,y" — <see cref="DungeonCells.CellKey"/>). The §11.2 "Battle
    /// won" flag flip rides <see cref="DungeonRunner.SimulateVictory"/> in the
    /// scene wiring (T4.2), not this composition.
    /// </summary>
    /// <param name="repo">The save repository holding the campaign (null → <see cref="ArgumentNullException"/>).</param>
    /// <param name="campaignId">The campaign to read the party from — the repository's id guard applies.</param>
    /// <param name="runner">The exploration runner whose current cell and dungeon drive the composition (null → <see cref="ArgumentNullException"/>).</param>
    /// <param name="battleSeed">The battle seed (D5) — seeds the plan's <see cref="DungeonBattlePlan.BattleSeed"/> and a fresh stream for the tile party-size roll (non-boss tiles only).</param>
    /// <param name="applyAffixes">
    /// M7 T2.4 opt-in: true rolls each enemy's §15.9 affix stack (campaign
    /// seed + stable spawn index) and applies the unconditional stat/
    /// resistance transform via <see cref="Affixes.Roll"/> /
    /// <see cref="Affixes.Apply"/>, storing the carried affix ids on the
    /// combatant; false (the default — the M5 raw composition) returns the
    /// untouched <see cref="MonsterStats"/> enemies. The real game path
    /// (<see cref="LlmRpg.Core.Dungeons.DungeonRunner"/>-driven DiveScene)
    /// passes true.
    /// </param>
    /// <returns>The deterministic battle plan; party = the persisted active roster, enemies = the boss or the rolled band party, key = the current cell key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="repo"/> or <paramref name="runner"/> is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="campaignId"/> is bad (the repository guard), or the
    /// resolved tile party id is unknown (no feature/placement →
    /// "unknown") or a <c>boss_</c> id names an unknown / wrong-theme boss
    /// — the <see cref="MonsterStats"/> guard names the offending id.
    /// </exception>
    /// <exception cref="KeyNotFoundException">The dungeon's theme id is unknown — <see cref="ThemeCatalog.ById"/>'s exception propagates.</exception>
    /// <exception cref="FileNotFoundException">The campaign's party.json (or campaign.json on the affix path) is missing (the repository reader's documented behavior).</exception>
    public static DungeonBattlePlan PrepareTileBattle(SaveRepository repo, string campaignId,
        DungeonRunner runner, long battleSeed, bool applyAffixes = false)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(runner);

        List<Combatant> party = LoadActiveParty(repo, campaignId);

        DungeonFile dungeon = runner.Dungeon;
        int floor = runner.FloorIndex;
        (int x, int y) = runner.Position;
        string partyId = runner.ResolveMonsterPartyId(x, y);

        IReadOnlyList<Combatant> enemies;
        if (partyId.StartsWith(BossPartyPrefix, StringComparison.Ordinal))
        {
            // D6: the placement's "boss_" + BossId party — ONE elite boss
            // combatant (the combat design pass confirmed the single-elite
            // shape; minions are M7's concern).
            string bossId = partyId[BossPartyPrefix.Length..];
            enemies = MonsterStats.ForBoss(dungeon.ThemeId, bossId, dungeon.Level);
        }
        else
        {
            // D6: floor features carry no size → roll 2–4 from a fresh
            // battle-seed stream (the session later uses its OWN fresh
            // SeededRng(plan.BattleSeed), so the streams never interfere).
            int size = LevelScaling.RollPartySize(new SeededRng(battleSeed));
            enemies = MonsterStats.ForParty(dungeon.ThemeId, partyId, dungeon.Level, size);
        }

        if (applyAffixes)
        {
            long campaignSeed = repo.ReadCampaignMeta(campaignId).Seed;
            enemies = RollAndApplyAffixes(enemies, dungeon.ThemeId, campaignSeed, runner.State.StepsTaken);
        }

        return new DungeonBattlePlan(
            Party: party,
            Enemies: enemies,
            BattleSeed: battleSeed,
            SourceTileKey: DungeonCells.CellKey(floor, x, y));
    }

    /// <summary>
    /// Composes a §12.8 random-encounter battle for <paramref name="runner"/>'s
    /// dungeon (M5 T1.5): the party is the persisted ACTIVE roster projected
    /// through <see cref="Combatant.FromCharacter"/> (reserves sit out); the
    /// enemy party comes from <see cref="DungeonEncounters.DrawParty"/> over
    /// a fresh <see cref="SeededRng"/>(<paramref name="drawSeed"/>) stream
    /// (band party id + size in the party's range), built with <see
    /// cref="MonsterStats.ForParty"/> at the dungeon's theme and level.
    /// <see cref="DungeonBattlePlan.SourceTileKey"/> is null — a random
    /// encounter consumes no tile (§12.8 "from around the corner").
    /// </summary>
    /// <remarks>
    /// The caller passes the D5 battle-seed recipe value
    /// (<see cref="DungeonEncounters.BattleSeed"/>) as
    /// <paramref name="drawSeed"/>: it seeds the party draw AND becomes the
    /// plan's <see cref="DungeonBattlePlan.BattleSeed"/> (the draw uses its
    /// own fresh <see cref="SeededRng"/> instance, so the session stream is
    /// untouched — the same seed yields an equal plan and equal scripted
    /// session play).
    /// </remarks>
    /// <param name="repo">The save repository holding the campaign (null → <see cref="ArgumentNullException"/>).</param>
    /// <param name="campaignId">The campaign to read the party from — the repository's id guard applies.</param>
    /// <param name="runner">The exploration runner whose dungeon drives the draw and the enemy stats (null → <see cref="ArgumentNullException"/>).</param>
    /// <param name="drawSeed">The D5 battle-seed value — seeds the fresh <see cref="SeededRng"/> stream of <see cref="DungeonEncounters.DrawParty"/> and the plan's <see cref="DungeonBattlePlan.BattleSeed"/>.</param>
    /// <param name="applyAffixes">
    /// M7 T2.4 opt-in: true rolls each drawn band-party monster's §15.9
    /// affix stack (campaign seed + stable spawn index = StepsTaken ×
    /// SpawnIndexStride + ordinal, spawn class Normal) and applies it via
    /// <see cref="Affixes.Roll"/> / <see cref="Affixes.Apply"/>; false (the
    /// default — the M5 raw composition) leaves the enemies untouched.
    /// </param>
    /// <returns>The deterministic battle plan; party = the persisted active roster, enemies = the drawn band party, key = null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="repo"/> or <paramref name="runner"/> is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentException"><paramref name="campaignId"/> is bad (the repository guard).</exception>
    /// <exception cref="KeyNotFoundException">The dungeon's theme id is unknown — <see cref="ThemeCatalog.ById"/>'s exception propagates.</exception>
    /// <exception cref="FileNotFoundException">The campaign's party.json (or campaign.json on the affix path) is missing (the repository reader's documented behavior).</exception>
    public static DungeonBattlePlan PrepareRandomBattle(SaveRepository repo, string campaignId,
        DungeonRunner runner, long drawSeed, bool applyAffixes = false)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(runner);

        List<Combatant> party = LoadActiveParty(repo, campaignId);

        DungeonFile dungeon = runner.Dungeon;
        (string partyId, int size) = DungeonEncounters.DrawParty(new SeededRng(drawSeed), dungeon);
        IReadOnlyList<Combatant> enemies =
            MonsterStats.ForParty(dungeon.ThemeId, partyId, dungeon.Level, size);

        if (applyAffixes)
        {
            long campaignSeed = repo.ReadCampaignMeta(campaignId).Seed;
            enemies = RollAndApplyAffixes(enemies, dungeon.ThemeId, campaignSeed, runner.State.StepsTaken);
        }

        return new DungeonBattlePlan(
            Party: party,
            Enemies: enemies,
            BattleSeed: drawSeed,
            SourceTileKey: null);
    }

    /// <summary>
    /// Starts the interactive session for a composed plan (M5 T1.5): one
    /// <see cref="BattleSession"/> over <see cref="BattleRequest"/> carrying
    /// <see cref="DungeonBattlePlan.BattleSeed"/>,
    /// <see cref="DungeonBattlePlan.Party"/> and
    /// <see cref="DungeonBattlePlan.Enemies"/> (default round cap). The
    /// session's single <see cref="SeededRng"/> stream runs off the battle
    /// seed, so the same plan yields the same scripted play; an empty active
    /// party propagates the engine's degenerate Defeat rule. After the
    /// session finishes, the caller resolves the outcome with <see
    /// cref="CombatFlow.ResolveOutcome"/> (using the dungeon's theme/level and
    /// the plan's battle seed — not a dependency of this file) and, on a
    /// tile-battle victory, runs <see cref="DungeonRunner.SimulateVictory"/>
    /// for the §11.2 flag flip (T4.2).
    /// </summary>
    /// <param name="plan">The composed battle plan (null → <see cref="ArgumentNullException"/>).</param>
    /// <param name="items">
    /// M10 T10.1: the battle-scoped item stock (the persisted inventory's
    /// stacks; null = no consumables carried — the persisted
    /// <see cref="LlmRpg.Core.Models.InventoryFile.Items"/> snapshot
    /// DiveScene passes). Copied into the request; the input is never
    /// mutated.
    /// </param>
    /// <returns>A fresh interactive session over the plan.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plan"/> is null (or the plan's combatant lists are null — <see cref="BattleSession"/>'s guard).</exception>
    public static BattleSession StartSession(DungeonBattlePlan plan, IReadOnlyList<InventoryItem>? items = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new BattleSession(new BattleRequest(plan.BattleSeed, plan.Party, plan.Enemies, Items: items));
    }

    /// <summary>
    /// Rolls and applies the §15.9 affix stack of every enemy combatant at
    /// battle prep (M7 T2.4): spawnIndex = triggerStep × SpawnIndexStride +
    /// ordinal (stable, unique per combatant within a battle); spawnClass =
    /// <see cref="AffixSpawnClass.Boss"/> for the single elite boss
    /// (<see cref="Combatant.IsBoss"/>), otherwise
    /// <see cref="AffixSpawnClass.Normal"/> (no elite spawn exists in v1 —
    /// Elite stays unused). The pure <see cref="Affixes.Apply"/> transform
    /// returns the new combatant; the rolled ids are stored in the
    /// value-comparable <see cref="Combatant.AffixId1"/> /
    /// <see cref="Combatant.AffixId2"/> carrier in stack order (null when
    /// the spawn carries no affix).
    /// </summary>
    private static IReadOnlyList<Combatant> RollAndApplyAffixes(
        IReadOnlyList<Combatant> enemies, string themeId, long campaignSeed, int triggerStep)
    {
        var affixed = new List<Combatant>(enemies.Count);
        for (int i = 0; i < enemies.Count; i++)
        {
            Combatant enemy = enemies[i];
            int spawnIndex = unchecked(triggerStep * SpawnIndexStride + i);
            AffixSpawnClass spawnClass = enemy.IsBoss ? AffixSpawnClass.Boss : AffixSpawnClass.Normal;
            IReadOnlyList<AffixDef> rolled = Affixes.Roll(themeId, campaignSeed, spawnIndex, spawnClass);
            Combatant applied = Affixes.Apply(enemy, rolled);
            affixed.Add(applied with
            {
                AffixId1 = rolled.Count > 0 ? rolled[0].Id : null,
                AffixId2 = rolled.Count > 1 ? rolled[1].Id : null,
            });
        }

        return affixed;
    }

    /// <summary>
    /// Reads the persisted party and projects its ACTIVE members into
    /// combatants (the guild reserves sit out — the <see cref="CombatFlow"/>
    /// idiom), in roster order.
    /// </summary>
    private static List<Combatant> LoadActiveParty(SaveRepository repo, string campaignId)
    {
        PartyFile party = repo.ReadParty(campaignId);
        return [.. party.Active.Select(Combatant.FromCharacter)];
    }
}
