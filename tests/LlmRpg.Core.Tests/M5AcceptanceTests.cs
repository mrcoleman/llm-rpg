using System.Text;
using System.Text.Json;
using LlmRpg.Core;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Core.Town;

namespace LlmRpg.Core.Tests;

// Suite encoding the §20 M5 acceptance gate's HEADLESS half (T5.1 — the
// sign-off evidence for "Dungeon crawl: exploration scene, battles, random
// encounters (§12.8), scaling, persistence, travel list | Dive → fight →
// flag → return loop playable" + §18 Core testing: "seeded generator
// invariants ..., combat simulations, save round-trips, level scaling
// curves. No LLM, no display — runs in CI"). The suite adds the 50th
// suite to the Core harness (49 → 50; the plan's "40th" is the pre-rebase
// numbering). Reflection-discovered — Program.cs is not edited.
//
// ONE deterministic script over the CampaignFactory fixture at fixed seed
// 2633 (campaign_00000a49), no wall clock / System.Random / GUIDs in the
// game logic (Guid.NewGuid is used ONLY to name disposable temp roots under
// Path.GetTempPath()/opencode — the real data dir is NEVER touched; the temp
// roots are created by the fixture and removed in finally). Every check
// drives Core DIRECTLY — no CLI, no window, no model. The script runs twice
// over two temp roots: equal results and byte-identical campaign files
// across runs prove the determinism contract.
//
// FIXTURE RATIONALE (judgment call — fixed seeds, not the M2/M3/M4 12345):
// seed 2633 is the first scanned seed whose StubArcGenerator starter quest
// declares a SINGLE Monster-purpose flag and whose single-floor starter
// crypt's monster placement lies inside one encounter interval from the
// entrance (path 8 steps, rolled interval 10). That lets the gate's
// dive → fight → flag → return loop run entirely on the TRAVELABLE quest-1
// dungeon:
//   - starter quest q_the_forgotten_vault_1 / dg_crypt_01 (crypt, Lv 3,
//     1 floor, encounter rate 12) declares only opened_crypt_vault
//     (Monster), placed at 0:(7,19) for party crypt_band0_vermin;
//   - the final story quest q_the_hollow_lantern_8 / dg_goblin_warrens_08
//     (goblin_warrens, Lv 45, 4 floors, encounter rate 12) carries the boss
//     pitmaster_grok — QuestBinder's "boss_" + BossId placement
//     kindled_goblin_warrens_beacon at 2:(7,11) — supplying the high-level TPK leg
//     (the fresh low-level roster wipes to a level-45 random encounter)
//     and the ForBoss victory leg (a hand-built level-30 full-pool strong
//     roster wins the boss tile; the game roster loses to the Lv-45 boss
//     by design, so the victory path needs a strong fixture).
//
// SEED → OUTCOME CHAIN (the deterministic script's six card bullets):
//   1. Dive: DungeonRunner.Load spawns dg_crypt_01 at 0:(0,20) with 0
//      steps; RollEncounters arms the exact interval 10 (D3 recipe);
//      counter starts 0; interval 0 before arming (Spawn = un-rolled).
//   2. Fight: the hand-crafted tour (WalkTour.FindPath + the POC 2
//      Move/drain loop) reaches the Q tile 0:(7,19) in 8 steps — no random
//      encounter yet (8 < 10) — emitting MonsterMarker with detail
//      "party crypt_band0_vermin — combat TBD — simulate victory".
//      PrepareTileBattle composes the persisted active roster + 3
//      crypt_band0_vermin (ForParty at Lv 3, SourceTileKey "0:7,19").
//      The scripted all-Attack BattleSession wins (Victory); ResolveOutcome
//      pays xp/gold/loot and persists party.json + inventory.json;
//      SimulateVictory fires FlagSet(opened_crypt_vault) then
//      SimulatedVictory and clears 0:7,19; the D12 union merge lands
//      opened_crypt_vault in world.json; EvaluateQuests promotes quest 1 to
//      ready_to_turn_in (the §11.3 loop's flag half).
//   3. Random: step 9 (counter 9) is silent; step 10 fires
//      RandomEncounter "random encounter after 10 steps — from around the
//      corner" and resets the counter (interval holds — D4). The cleared Q
//      cell stays silent. PrepareRandomBattle draws crypt_band0_goblins ×2
//      (DrawParty honored, SourceTileKey null); the scripted all-Attack
//      session wins; ResolveOutcome applies + persists rewards and leaves
//      the consumed tile untouched.
//   4. Return: AfterDungeonTrip(1, Morning) → (1, Afternoon) written to
//      campaign.json; the state-file round-trip (step 11, counter 1,
//      interval 10, visited 9, cleared 0:7,19, flags opened_crypt_vault)
//      reloads identically via DungeonRunner.Load; no re-roll while the
//      persisted interval > 0; stepping back onto the cleared Q cell is
//      silent.
//   5. TPK: the Lv 45 final dungeon dg_goblin_warrens_08 rolls interval 12; the
//      back-and-forth walk fires RandomEncounter at exactly step 12; the
//      drawn goblin_warrens_band2_1 ×4 wipes the roster (Defeat); ResolveOutcome
//      spends gold / 10 (15 of 159), persists all active at Hp 0 (reserves
//      untouched); the TPK flow re-rolls encounters (interval re-derives
//      identically, counter 0), saves the state (no dungeon reset) and
//      advances the clock to Evening (TPK counts as a trip); re-entry
//      resumes at step 12 / visited 2 / counter 0 and walks again.
//   6. Boss: the final quest's monster placement carries boss_pitmaster_grok at
//      2:(7,11); PrepareTileBattle strips "boss_" → BossCatalog id →
//      MonsterStats.ForBoss (ONE IsBoss elite: Pitmaster Grok — the strong
//      fixture roster wins the all-Attack session; ResolveOutcome pays and
//      persists; SimulateVictory fires kindled_goblin_warrens_beacon + clears
//      2:7,11; the D12 merge lands the flag in world.json beside the
//      earlier opened_crypt_vault).
//
// Combat assertions follow the house tunable rule: exact outcomes and the
// pinned fixture values the script relies on (seed-derived interval, path
// length, step counts, coordinates, flag names) are asserted, while payout
// amounts are checked as invariants (gold delta = reward gold, equal xp
// split, loot landed, TPK penalty = CombatRewards.TpkPenaltyGold =
// gold / 10) rather than magic retuneable outputs.

/// <summary>
/// Suite encoding the §20 M5 acceptance gate's headless half (T5.1 — the
/// 50th Core suite): one deterministic CampaignFactory-fixture script
/// covering dive (load + encounter roll), tile fight (MonsterMarker →
/// PrepareTileBattle → BattleSession all-Attack → Victory → ResolveOutcome →
/// SimulateVictory → D12 flag merge), random encounter at the interval
/// (PrepareRandomBattle → session → outcome), return (AfterDungeonTrip +
/// state round-trip/re-entry), TPK (high-level Defeat → gold / 10 penalty →
/// state persists → retry-able) and the boss tile (ForBoss single elite →
/// victory path), plus cross-run determinism (equal transcript +
/// byte-identical campaign files across two temp roots).
/// </summary>
public static class M5AcceptanceTests
{
    // ═══ Fixture constants (the ONE block — the M2/M3/M4 acceptance suite idiom) ═══

    /// <summary>The fixture campaign name.</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>The fixture premise.</summary>
    private const string Premise = "The duke is dead; the roads are bandit-riddled.";

    /// <summary>The fixed campaign seed (see the fixture-rationale header comment).</summary>
    private const long FixtureSeed = 2633;

    /// <summary>The fixed fixture campaign id (<c>campaign_{2633:x8}</c>).</summary>
    private const string FixtureCampaignId = "campaign_00000a49";

    /// <summary>The starter quest's dungeon (travelable — quest 1 is active+visible).</summary>
    private const string StarterDungeonId = "dg_crypt_01";

    /// <summary>The final story quest's dungeon (boss tile + high-level TPK leg).</summary>
    private const string FinalDungeonId = "dg_goblin_warrens_08";

    /// <summary>The starter dungeon's rolled §12.8 interval (D3 recipe, pinned fixture value).</summary>
    private const int StarterInterval = 10;

    /// <summary>The final dungeon's rolled §12.8 interval (pinned fixture value).</summary>
    private const int FinalInterval = 12;

    /// <summary>The starter monster placement's floor.</summary>
    private const int StarterMonsterFloor = 0;

    /// <summary>The starter monster placement's x coordinate.</summary>
    private const int StarterMonsterX = 7;

    /// <summary>The starter monster placement's y coordinate.</summary>
    private const int StarterMonsterY = 19;

    /// <summary>The starter monster placement's party id (ForParty archetype).</summary>
    private const string StarterMonsterParty = "crypt_band0_vermin";

    /// <summary>The starter quest's monster-purpose flag (also the Q tile's flag).</summary>
    private const string StarterFlag = "opened_crypt_vault";

    /// <summary>The final quest's boss monster-purpose flag.</summary>
    private const string BossFlag = "kindled_goblin_warrens_beacon";

    /// <summary>The starter monster tile's cell key (<see cref="DungeonCells.CellKey"/>).</summary>
    private const string StarterMonsterCellKey = "0:7,19";

    /// <summary>The boss tile's cell key.</summary>
    private const string BossCellKey = "2:7,11";

    /// <summary>The hand-built strong roster's level (boss victory fixture — see header).</summary>
    private const int BossVictoryPartyLevel = 30;

    /// <summary>The hand-crafted tour's re-path budget (the M4 DiveTo cap idiom).</summary>
    private const int MaxDiveOps = 64;

    /// <summary>Defensive cap on scripted all-Attack submissions per battle.</summary>
    private const int MaxBattleActions = 1000;

    public static void Run()
    {
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        try
        {
            // The ONE deterministic script — run twice over two temp roots.
            string transcriptA = RunScript(rootA);
            string transcriptB = RunScript(rootB);

            Checks.True(transcriptA.Length > 0, "determinism: the script returns a transcript");
            Checks.Equal(transcriptA, transcriptB,
                "determinism: the same script yields equal results across two runs");
            CheckSameFiles(rootA, rootB);
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
        }
    }

    // ═══ The script: dive → fight → random → return → TPK → boss ═══

    /// <summary>
    /// Runs the §20 M5 headless gate script over <paramref name="root"/>
    /// (every section asserts internally) and returns a deterministic
    /// transcript for the cross-run comparison.
    /// </summary>
    private static string RunScript(string root)
    {
        var transcript = new StringBuilder();
        SaveRepository repo = new(root);
        CampaignSummary created = new CampaignFactory().Create(
            new CampaignOptions(CampaignName, Premise, FixtureSeed, repo, null));
        string campaignId = created.Id;

        // ---- Fixture pins ----
        Checks.Equal(FixtureCampaignId, campaignId, "fixture: seed 2633 produces campaign_00000a49");
        StoryArcFile arc = repo.ReadArc(campaignId);
        WorldState world = repo.ReadWorld(campaignId);
        InventoryFile inventory = repo.ReadInventory(campaignId);
        PartyFile party = repo.ReadParty(campaignId);

        List<Quest> storyQuests = [.. arc.Quests.Where(q => q.Kind == "story")];
        List<Quest> sideQuests = [.. arc.Quests.Where(q => q.Kind == "side")];
        Checks.Equal(8, storyQuests.Count, "fixture: the stub arc carries 8 story quests (2..8 range)");
        Checks.Equal(3, sideQuests.Count, "fixture: the 3 D9 side quests seed into every campaign");
        Checks.Equal(arc.Quests.Count, world.Quests.Count, "fixture: every arc quest has a world echo (D5)");

        Quest starterQuest = storyQuests[0];
        Checks.Equal("q_the_forgotten_vault_1", starterQuest.Id, "fixture: the starter story quest id");
        Checks.Equal(StarterDungeonId, starterQuest.Dungeon, "fixture: the starter quest targets dg_crypt_01");
        Checks.Equal(1, starterQuest.Flags.Count, "fixture: the starter quest declares exactly one flag");
        Checks.Equal(StarterFlag, starterQuest.Flags[0].Name, "fixture: the starter flag is opened_crypt_vault");
        Checks.Equal(FlagPurpose.Monster, starterQuest.Flags[0].Purpose,
            "fixture: the starter flag is a Monster-purpose flag (fires on battle victory)");
        Checks.Equal("active", world.Quests.First(q => q.Id == starterQuest.Id).Status,
            "fixture: story quest 1 is born active (D1)");

        Quest finalQuest = storyQuests[^1];
        Checks.Equal("q_the_hollow_lantern_8", finalQuest.Id, "fixture: the final story quest id");
        Checks.Equal(FinalDungeonId, finalQuest.Dungeon, "fixture: the final quest targets dg_goblin_warrens_08");
        Checks.Equal("pitmaster_grok", finalQuest.BossId, "fixture: the final story quest names the pitmaster_grok boss");
        Checks.Equal(0, world.Flags.Count, "fixture: a fresh campaign starts with no fired flags");
        Checks.Equal(100, inventory.Gold, "fixture: a fresh campaign starts with 100 gold");
        Checks.Equal(6, party.Active.Count, "fixture: the starting roster has 6 active members");
        Checks.Equal(2, party.Reserves.Count, "fixture: the starting roster has 2 guild reserves");
        Checks.True(QuestOps.IsTravelable(world, StarterDungeonId),
            "fixture: the active quest-1 dungeon is travelable (D8)");
        Checks.True(!QuestOps.IsTravelable(world, FinalDungeonId),
            "fixture: the final story quest's dungeon is not travelable yet (D8 — hidden successor)");

        // ═══ 1 — Dive: Load + RollEncounters (pin interval + step count) ═══

        DungeonFile starterDungeon = repo.ReadDungeon(campaignId, StarterDungeonId);
        Checks.Equal("crypt", starterDungeon.ThemeId, "dive: the starter dungeon's theme");
        Checks.Equal(3, starterDungeon.Level, "dive: the starter dungeon's level (StoryLevel(0))");
        Checks.Equal(1, starterDungeon.Floors.Count, "dive: the fixture's starter dungeon is one floor");
        Checks.Equal(12, starterDungeon.EncounterRate, "dive: the map's encounter_rate is 12 (§12.8 default)");

        int starterInterval = DungeonEncounters.RollInterval(FixtureSeed, starterDungeon);
        Checks.Equal(StarterInterval, starterInterval,
            "dive: RollInterval pins the fixture's exact interval (10) for seed 2633 + dg_crypt_01");
        Checks.Equal(starterInterval, DungeonEncounters.RollInterval(FixtureSeed, starterDungeon),
            "dive: RollInterval is deterministic (D3 — same campaign + dungeon seeds)");
        Checks.Between(starterInterval, DungeonEncounters.IntervalMin, starterDungeon.EncounterRate,
            "dive: the interval lies in [IntervalMin, EncounterRate] (§12.8)");

        string starterStatePath = $"campaigns/{campaignId}/dungeons/{StarterDungeonId}.state.json";
        Checks.True(!RelativeFiles(root).Contains(starterStatePath),
            "dive: no state file exists before the first entry");

        DungeonRunner runner = DungeonRunner.Load(repo, campaignId, StarterDungeonId);
        Checks.Equal(0, runner.FloorIndex, "dive: first entry lands on floor 0");
        Checks.Equal((0, 20), runner.Position, "dive: the fixture spawns at 0:(0,20) (the entrance cell)");
        Checks.Equal(0, runner.State.StepsTaken, "dive: spawn starts with 0 steps");
        Checks.Equal(0, runner.State.EncounterInterval, "dive: spawn is un-rolled — interval 0 (POC 2 behavior)");
        Checks.Equal(0, runner.State.StepsSinceEncounter, "dive: spawn starts with a 0 step counter");
        Checks.Equal(0, runner.State.Flags.Count, "dive: spawn starts with no fired flags");
        Checks.Equal(0, runner.State.ClearedCells.Count, "dive: spawn starts with no cleared cells");

        runner.RollEncounters(FixtureSeed);
        Checks.Equal(StarterInterval, runner.State.EncounterInterval,
            "dive: RollEncounters arms the fixture's exact interval (10)");
        Checks.Equal(0, runner.State.StepsSinceEncounter, "dive: RollEncounters resets the step counter to 0");
        Checks.Equal(0, runner.State.StepsTaken, "dive: arming the encounter roll takes no step");
        runner.RollEncounters(FixtureSeed);
        Checks.Equal(StarterInterval, runner.State.EncounterInterval,
            "dive: a repeated RollEncounters re-derives the identical interval (D3)");
        Checks.Equal(0, runner.State.StepsSinceEncounter, "dive: the repeated roll keeps the counter at 0");

        FlagPlacement? monsterPlacement = runner.FindFlagPlacement(
            StarterMonsterFloor, StarterMonsterX, StarterMonsterY, "monster");
        Checks.NotNull(monsterPlacement, "dive: the monster-purpose placement sits at 0:(7,19)");
        Checks.Equal(StarterFlag, monsterPlacement!.Name,
            "dive: the monster placement is the starter quest's opened_crypt_vault flag");
        Checks.Equal(StarterMonsterParty, monsterPlacement.PartyId ?? string.Empty,
            "dive: the monster placement names the crypt_band0_vermin party");
        Checks.Equal(TileCode.QuestTrigger,
            runner.CurrentGrid.Get(StarterMonsterX, StarterMonsterY),
            "dive: the placement is a QuestTrigger ('Q') tile");
        Checks.Equal(StarterMonsterParty, runner.ResolveMonsterPartyId(StarterMonsterX, StarterMonsterY),
            "dive: ResolveMonsterPartyId resolves the placed party id");

        transcript.AppendLine(
            $"dive: interval={runner.State.EncounterInterval};spawn={runner.FloorIndex}:{runner.Position};steps={runner.State.StepsTaken};counter={runner.State.StepsSinceEncounter}");

        // ═══ 2 — Fight: walk to the monster tile → tile battle → flag → merge ═══

        List<TileEvent> walkEvents = WalkToCell(
            runner, (StarterMonsterFloor, StarterMonsterX, StarterMonsterY),
            "fight: walk to the starter monster tile");
        int arrivalStep = runner.State.StepsTaken;
        Checks.Equal(8, arrivalStep, "fight: the hand-crafted tour reaches the monster tile in 8 steps");
        Checks.Equal(StarterMonsterFloor, runner.FloorIndex, "fight: the party stands on floor 0");
        Checks.Equal((StarterMonsterX, StarterMonsterY), runner.Position,
            "fight: the party stands on the Q tile 0:(7,19)");
        Checks.Equal(8, runner.State.StepsSinceEncounter,
            "fight: after 8 steps the counter is 8 (below interval 10 — no random encounter yet)");
        Checks.True(!walkEvents.Any(e => e.Kind == TileEventKind.RandomEncounter),
            "fight: the 8-step walk fires no random encounter (8 < 10)");
        Checks.Equal(0, runner.State.Flags.Count,
            "fight: stepping onto the Q tile alone does not fire the flag (battle not won yet)");
        Checks.Equal(0, runner.State.ClearedCells.Count, "fight: the Q cell is not cleared before victory");
        List<TileEvent> markerEvents = [.. walkEvents.Where(e => e.Kind == TileEventKind.MonsterMarker)];
        Checks.Equal(1, markerEvents.Count, "fight: stepping onto the Q tile emits one MonsterMarker");
        Checks.Equal($"party {StarterMonsterParty} — combat TBD — simulate victory",
            markerEvents[0].Detail,
            "fight: MonsterMarker detail pins the resolved party id");

        long tileBattleSeed = DungeonEncounters.BattleSeed(FixtureSeed, starterDungeon, runner.State.StepsTaken);
        Checks.Equal(DungeonEncounters.BattleSeed(FixtureSeed, starterDungeon, 8), tileBattleSeed,
            "fight: the D5 battle seed derives from the trigger step (StepsTaken = 8)");
        Checks.True(tileBattleSeed != DungeonEncounters.BattleSeed(FixtureSeed, starterDungeon, 9),
            "fight: the D5 battle seed is distinct per trigger step");
        DungeonBattlePlan tilePlan = DungeonBattleFlow.PrepareTileBattle(
            repo, campaignId, runner, tileBattleSeed);
        Checks.Equal(StarterMonsterCellKey, tilePlan.SourceTileKey,
            "fight: the tile plan carries the current cell key (0:7,19)");
        Checks.Equal(tileBattleSeed, tilePlan.BattleSeed, "fight: the tile plan carries the D5 battle seed");
        PartyFile partyBeforeTile = repo.ReadParty(campaignId);
        List<Combatant> expectedTileParty = [.. partyBeforeTile.Active.Select(Combatant.FromCharacter)];
        Checks.True(tilePlan.Party.SequenceEqual(expectedTileParty),
            "fight: the battle party is the persisted active roster projected (reserves sit out)");
        Checks.Equal(6, tilePlan.Party.Count, "fight: all 6 active members enter the tile battle");
        Checks.True(tilePlan.Enemies.Count is >= 2 and <= 4,
            "fight: the rolled tile party size lies in [2,4] (§12.3)");
        IReadOnlyList<Combatant> expectedTileEnemies = MonsterStats.ForParty(
            starterDungeon.ThemeId, StarterMonsterParty, starterDungeon.Level, tilePlan.Enemies.Count);
        Checks.True(tilePlan.Enemies.SequenceEqual(expectedTileEnemies),
            "fight: tile enemies = MonsterStats.ForParty(crypt, crypt_band0_vermin, Lv 3, rolled size)");
        Checks.Equal($"{StarterMonsterParty}_0", tilePlan.Enemies[0].Id,
            "fight: enemy ids follow the {partyId}_{i} convention");
        Checks.True(tilePlan.Enemies.All(e => !e.IsPlayer && !e.IsBoss),
            "fight: the tile party is a band party, not a boss (D6)");

        BattleSession tileSession = DungeonBattleFlow.StartSession(tilePlan);
        Checks.True(tileSession.Outcome is null, "fight: the fresh tile session starts unfinished");
        List<BattleLogEntry> tileLog = PlayAllAttack(tileSession);
        BattleOutcome tileOutcome = RequireOutcome(tileSession, "fight: tile session finished");
        Checks.Equal(BattleOutcome.Victory, tileOutcome,
            "fight: the scripted all-Attack playthrough wins the tile battle");
        Checks.True(tileSession.Round > 0, "fight: the tile battle played at least one round");
        Checks.True(tileLog.Count > 0, "fight: the tile battle log is non-empty");
        Checks.True(tileSession.FinalState.Count == tilePlan.Party.Count + tilePlan.Enemies.Count,
            "fight: FinalState covers every combatant (party then enemies)");
        Checks.True(tileSession.FinalState.Take(tilePlan.Party.Count).Any(c => c.Hp > 0),
            "fight: at least one party member survives the tile battle");
        Checks.True(tileSession.FinalState.Skip(tilePlan.Party.Count).All(c => c.Hp <= 0),
            "fight: every tile enemy fell");

        BattleResult tileResult = new(tileOutcome, tileSession.Round, tileLog, tileSession.FinalState);
        int goldBeforeTile = repo.ReadInventory(campaignId).Gold;
        CombatFlowResult tileResolved = CombatFlow.ResolveOutcome(
            repo, campaignId, starterDungeon.ThemeId, starterDungeon.Level, tileResult, tileBattleSeed);
        Checks.Equal(tileOutcome, tileResolved.Outcome, "fight: ResolveOutcome echoes the victory outcome");
        Checks.NotNull(tileResolved.Rewards, "fight: victory carries a reward payout");
        BattleRewards tileRewards = tileResolved.Rewards!;
        Checks.True(tileRewards.Xp > 0, "fight: victory pays a positive xp pool");
        Checks.True(tileRewards.Gold > 0, "fight: victory pays positive gold");
        Checks.True(tileRewards.Items.Count is >= 0 and <= 2, "fight: loot count lies in [0,2] (theme pool)");
        Checks.Equal(goldBeforeTile + tileRewards.Gold, tileResolved.Inventory.Gold,
            "fight: the gold reward lands in the inventory");
        Checks.Equal(goldBeforeTile + tileRewards.Gold, repo.ReadInventory(campaignId).Gold,
            "fight: inventory.json persisted with the reward gold");
        int tileShare = tileRewards.Xp / tileResolved.Party.Active.Count;
        Checks.True(tileShare > 0, "fight: the xp pool splits into a positive per-member share");
        for (int i = 0; i < partyBeforeTile.Active.Count; i++)
        {
            Checks.Equal(partyBeforeTile.Active[i].Exp + tileShare, tileResolved.Party.Active[i].Exp,
                $"fight: active member #{i} received the equal xp split ({tileShare})");
            Checks.Equal(Math.Max(0, tileSession.FinalState[i].Hp), tileResolved.Party.Active[i].Hp,
                $"fight: active member #{i} Hp overlaid from FinalState (dead = 0)");
            Checks.Equal(tileSession.FinalState[i].Tp, tileResolved.Party.Active[i].Tp,
                $"fight: active member #{i} Tp overlaid from FinalState");
        }
        foreach (InventoryItem loot in tileRewards.Items)
        {
            Checks.True(HeldQty(repo.ReadInventory(campaignId), loot.ItemId) >= loot.Qty,
                $"fight: victory loot '{loot.ItemId}' landed in inventory.json");
        }
        Checks.True(tileResolved.Party.Reserves.SequenceEqual(partyBeforeTile.Reserves),
            "fight: reserves sit out the tile battle and stay untouched");
        CheckSameJson(tileResolved.Party, repo.ReadParty(campaignId),
            "fight: party.json round-trips equal to the resolved party");
        CheckSameJson(tileResolved.Inventory, repo.ReadInventory(campaignId),
            "fight: inventory.json round-trips equal to the resolved inventory");

        Checks.True(runner.SimulateVictory(),
            "fight: SimulateVictory on the uncleared Q cell returns true");
        List<TileEvent> victoryEvents = [.. runner.DrainEvents()];
        int flagIndex = IndexOfEvent(victoryEvents, TileEventKind.FlagSet, StarterFlag);
        int simulatedIndex = IndexOfEvent(victoryEvents, TileEventKind.SimulatedVictory, string.Empty);
        Checks.True(flagIndex >= 0,
            "fight: SimulateVictory fires FlagSet(opened_crypt_vault) — the fixture's quest-1 flag");
        Checks.True(simulatedIndex > flagIndex,
            "fight: FlagSet precedes SimulatedVictory (pinned order)");
        Checks.Equal($"simulated victory at {StarterMonsterCellKey}", victoryEvents[simulatedIndex].Detail,
            "fight: SimulatedVictory detail pins the cleared cell");
        Checks.True(runner.State.Flags.Contains(StarterFlag, StringComparer.Ordinal),
            "fight: the fired flag is recorded in the runner state");
        Checks.True(runner.State.ClearedCells.Contains(StarterMonsterCellKey),
            "fight: the Q cell is recorded as cleared");
        Checks.True(!runner.SimulateVictory(),
            "fight: re-simulating the cleared cell returns false (once-only)");

        // D12 flag union merge into world.json (QuestOps.SetFlag is the union pattern).
        WorldState mergedWorld = repo.ReadWorld(campaignId);
        foreach (string fired in runner.State.Flags)
        {
            mergedWorld = QuestOps.SetFlag(mergedWorld, fired);
        }
        repo.WriteWorld(campaignId, mergedWorld);
        WorldState reloadedWorld = repo.ReadWorld(campaignId);
        Checks.True(reloadedWorld.Flags.Contains(StarterFlag, StringComparer.Ordinal),
            "fight: the D12 merge lands opened_crypt_vault in world.json");
        Checks.Equal(1, reloadedWorld.Flags.Count(f => f == StarterFlag),
            "fight: the merge adds the flag exactly once");
        WorldState mergedAgain = reloadedWorld;
        foreach (string fired in runner.State.Flags)
        {
            mergedAgain = QuestOps.SetFlag(mergedAgain, fired);
        }
        Checks.Equal(reloadedWorld.Flags.Count, mergedAgain.Flags.Count,
            "fight: repeating the D12 union merge is idempotent (no duplicate)");
        WorldState evaluated = QuestOps.EvaluateQuests(arc, reloadedWorld);
        Checks.Equal("ready_to_turn_in", evaluated.Quests.First(q => q.Id == starterQuest.Id).Status,
            "fight: the fired flag promotes quest 1 to ready_to_turn_in (the §11.3 loop's flag half)");
        runner.Save(repo, campaignId);
        Checks.True(RelativeFiles(root).Contains(starterStatePath),
            "fight: runner.Save writes dungeons/dg_crypt_01.state.json");

        transcript.AppendLine(
            $"fight: walk={arrivalStep};tileOutcome={tileOutcome};tileRounds={tileSession.Round};" +
            $"tileHp={string.Join(",", tileSession.FinalState.Take(tilePlan.Party.Count).Select(c => c.Hp))};" +
            $"tileReward={tileResolved.Rewards!.Xp}/{tileResolved.Rewards.Gold}/{tileResolved.Rewards.Items.Count};" +
            $"gold={tileResolved.Inventory.Gold};flag={StarterFlag};cleared={StarterMonsterCellKey}");

        // ═══ 3 — Random: step to the interval → RandomEncounter → battle ═══

        // From the cleared Q tile 0:(7,19): West to (6,19) is step 9 (silent),
        // East back to (7,19) is step 10 — the interval fires and the cleared
        // Q cell stays silent (no MonsterMarker re-trigger).
        StepResult step9 = runner.Move(Direction.West);
        List<TileEvent> step9Events = [.. runner.DrainEvents()];
        Checks.Equal(StepResult.Moved, step9, "random: step 9 (West) moves");
        Checks.Equal((6, 19), runner.Position, "random: step 9 lands on (6,19)");
        Checks.Equal(9, runner.State.StepsTaken, "random: step 9 counts as the 9th step");
        Checks.Equal(9, runner.State.StepsSinceEncounter, "random: the counter is 9 after step 9");
        Checks.Equal(0, step9Events.Count, "random: step 9 (below interval 10) emits no event");

        StepResult step10 = runner.Move(Direction.East);
        List<TileEvent> step10Events = [.. runner.DrainEvents()];
        Checks.Equal(StepResult.Moved, step10, "random: step 10 (East) moves");
        Checks.Equal((StarterMonsterX, StarterMonsterY), runner.Position,
            "random: step 10 returns to the cleared Q tile (7,19)");
        Checks.Equal(10, runner.State.StepsTaken, "random: the encounter fires at exactly step 10");
        Checks.Equal(0, runner.State.StepsSinceEncounter,
            "random: the step counter resets to 0 after firing");
        Checks.Equal(StarterInterval, runner.State.EncounterInterval,
            "random: the interval holds for the visit (D4 — no re-roll)");
        Checks.Equal(1, step10Events.Count(e => e.Kind == TileEventKind.RandomEncounter),
            "random: exactly one RandomEncounter event fires on the interval step");
        Checks.True(!step10Events.Any(e => e.Kind == TileEventKind.MonsterMarker),
            "random: the cleared Q cell stays silent (no MonsterMarker re-trigger)");
        TileEvent randomEvent = step10Events.Single(e => e.Kind == TileEventKind.RandomEncounter);
        Checks.Equal("random encounter after 10 steps — from around the corner",
            randomEvent.Detail, "random: the RandomEncounter detail pins the interval");

        long randomBattleSeed = DungeonEncounters.BattleSeed(FixtureSeed, starterDungeon, runner.State.StepsTaken);
        Checks.Equal(DungeonEncounters.BattleSeed(FixtureSeed, starterDungeon, 10), randomBattleSeed,
            "random: the D5 seed derives from the trigger step (10)");
        DungeonBattlePlan randomPlan = DungeonBattleFlow.PrepareRandomBattle(
            repo, campaignId, runner, randomBattleSeed);
        Checks.True(randomPlan.SourceTileKey is null,
            "random: a random encounter consumes no tile (SourceTileKey null)");
        Checks.Equal(randomBattleSeed, randomPlan.BattleSeed,
            "random: plan.BattleSeed is the D5 draw seed");
        PartyFile partyBeforeRandom = repo.ReadParty(campaignId);
        Checks.True(randomPlan.Party.SequenceEqual(partyBeforeRandom.Active.Select(Combatant.FromCharacter)),
            "random: the battle party is the persisted active roster (post-tile state)");
        (string drawnPartyId, int drawnSize) = DungeonEncounters.DrawParty(
            new SeededRng(randomBattleSeed), starterDungeon);
        Checks.Equal(drawnSize, randomPlan.Enemies.Count,
            "random: the enemy count honors DungeonEncounters.DrawParty");
        Checks.True(randomPlan.Enemies.SequenceEqual(
                MonsterStats.ForParty(starterDungeon.ThemeId, drawnPartyId, starterDungeon.Level, drawnSize)),
            "random: enemies = MonsterStats.ForParty(drawn party, dungeon level, drawn size)");
        Checks.True(randomPlan.Enemies.All(e => e.Id.StartsWith(drawnPartyId + "_", StringComparison.Ordinal)),
            "random: enemy ids carry the drawn party id");

        BattleSession randomSession = DungeonBattleFlow.StartSession(randomPlan);
        List<BattleLogEntry> randomLog = PlayAllAttack(randomSession);
        BattleOutcome randomOutcome = RequireOutcome(randomSession, "random: session finished");
        Checks.Equal(BattleOutcome.Victory, randomOutcome,
            "random: the scripted all-Attack playthrough wins the random encounter");
        Checks.True(randomLog.Count > 0, "random: the random battle log is non-empty");
        Checks.True(randomSession.FinalState.Skip(randomPlan.Party.Count).All(c => c.Hp <= 0),
            "random: every random-encounter enemy fell");

        BattleResult randomResult = new(
            randomOutcome, randomSession.Round, randomLog, randomSession.FinalState);
        int goldBeforeRandom = repo.ReadInventory(campaignId).Gold;
        CombatFlowResult randomResolved = CombatFlow.ResolveOutcome(
            repo, campaignId, starterDungeon.ThemeId, starterDungeon.Level, randomResult, randomBattleSeed);
        Checks.Equal(BattleOutcome.Victory, randomResolved.Outcome,
            "random: ResolveOutcome echoes the victory outcome");
        Checks.NotNull(randomResolved.Rewards, "random: victory carries a reward payout");
        BattleRewards randomRewards = randomResolved.Rewards!;
        Checks.Equal(goldBeforeRandom + randomRewards.Gold, randomResolved.Inventory.Gold,
            "random: the gold reward lands in the inventory");
        Checks.Equal(goldBeforeRandom + randomRewards.Gold, repo.ReadInventory(campaignId).Gold,
            "random: inventory.json persisted with the reward gold");
        int randomShare = randomRewards.Xp / randomResolved.Party.Active.Count;
        for (int i = 0; i < partyBeforeRandom.Active.Count; i++)
        {
            Checks.Equal(partyBeforeRandom.Active[i].Exp + randomShare, randomResolved.Party.Active[i].Exp,
                $"random: active member #{i} received the equal xp split ({randomShare})");
            Checks.Equal(Math.Max(0, randomSession.FinalState[i].Hp), randomResolved.Party.Active[i].Hp,
                $"random: active member #{i} Hp overlaid from FinalState");
        }
        Checks.True(randomResolved.Party.Reserves.SequenceEqual(partyBeforeRandom.Reserves),
            "random: reserves stay untouched");
        CheckSameJson(randomResolved.Party, repo.ReadParty(campaignId),
            "random: party.json round-trips equal to the resolved party");
        CheckSameJson(randomResolved.Inventory, repo.ReadInventory(campaignId),
            "random: inventory.json round-trips equal to the resolved inventory");
        Checks.Equal(1, runner.State.ClearedCells.Count,
            "random: a random battle mutates no tile (only the earlier Q clear remains)");
        Checks.True(runner.State.ClearedCells.Contains(StarterMonsterCellKey),
            "random: the cleared Q cell stays cleared");

        // Random victory persistence (T4.2: PersistDungeonState — state save +
        // D12 flag union merge) then one more resumed step: step 11 leaves the
        // counter at 1 (next fire at step 20) for the return round-trip.
        runner.Save(repo, campaignId);
        WorldState postRandomWorld = repo.ReadWorld(campaignId);
        foreach (string fired in runner.State.Flags)
        {
            postRandomWorld = QuestOps.SetFlag(postRandomWorld, fired);
        }
        repo.WriteWorld(campaignId, postRandomWorld);
        Checks.Equal(1, repo.ReadWorld(campaignId).Flags.Count,
            "random: the D12 merge keeps world.json at one fired flag");
        StepResult step11 = runner.Move(Direction.West);
        List<TileEvent> step11Events = [.. runner.DrainEvents()];
        Checks.Equal(StepResult.Moved, step11, "random: the resumed walk's step 11 moves");
        Checks.Equal(11, runner.State.StepsTaken, "random: step 11 advances the total step count");
        Checks.Equal(1, runner.State.StepsSinceEncounter,
            "random: the post-encounter counter restarts at 1 (step 11)");
        Checks.Equal(0, step11Events.Count, "random: step 11 emits no event");

        transcript.AppendLine(
            $"random: step={runner.State.StepsTaken};fireStep=10;randomOutcome={randomOutcome};" +
            $"randomRounds={randomSession.Round};" +
            $"randomHp={string.Join(",", randomSession.FinalState.Take(randomPlan.Party.Count).Select(c => c.Hp))};" +
            $"randomReward={randomResolved.Rewards!.Xp}/{randomResolved.Rewards.Gold}/{randomResolved.Rewards.Items.Count};" +
            $"gold={randomResolved.Inventory.Gold}");

        // ═══ 4 — Return: AfterDungeonTrip + state-file round-trip ═══

        CampaignMeta metaBeforeExit = repo.ReadCampaignMeta(campaignId);
        Checks.Equal(1, metaBeforeExit.Day, "return: a fresh campaign starts on day 1");
        Checks.Equal("morning", metaBeforeExit.Time, "return: a fresh campaign starts in the morning");
        TimeOfDay morning = TownTime.FromJson(metaBeforeExit.Time);
        Checks.Equal(TimeOfDay.Morning, morning, "return: campaign.json time parses to Morning");
        (int exitDay, TimeOfDay exitTime) = TownTime.AfterDungeonTrip(metaBeforeExit.Day, morning);
        Checks.Equal(1, exitDay, "return: AfterDungeonTrip Morning→Afternoon keeps the day");
        Checks.Equal(TimeOfDay.Afternoon, exitTime,
            "return: AfterDungeonTrip advances one phase (D8 — one dive, one phase)");
        Checks.Equal((exitDay, exitTime), TownTime.AfterDungeonTrip(metaBeforeExit.Day, morning),
            "return: AfterDungeonTrip is pure/deterministic");
        repo.WriteCampaignMeta(campaignId,
            metaBeforeExit with { Day = exitDay, Time = TownTime.ToJson(exitTime) });
        CampaignMeta savedMeta = repo.ReadCampaignMeta(campaignId);
        Checks.Equal(1, savedMeta.Day, "return: the exit write keeps day 1");
        Checks.Equal("afternoon", savedMeta.Time, "return: campaign.json persists the afternoon phase");

        runner.Save(repo, campaignId);
        DungeonState writtenState = repo.ReadDungeonState(campaignId, StarterDungeonId);
        CheckSameJson(runner.State, writtenState,
            "return: the state file round-trips equal (position/visited/cleared/flags/counter)");
        DungeonRunner resumed = DungeonRunner.Load(repo, campaignId, StarterDungeonId);
        Checks.Equal(0, resumed.FloorIndex, "return: re-entry resumes floor 0");
        Checks.Equal((6, 19), resumed.Position, "return: re-entry resumes the position (6,19)");
        Checks.Equal(11, resumed.State.StepsTaken, "return: re-entry keeps the total step count (11)");
        Checks.Equal(1, resumed.State.StepsSinceEncounter,
            "return: re-entry keeps the persisted encounter counter (1)");
        Checks.Equal(StarterInterval, resumed.State.EncounterInterval,
            "return: re-entry keeps the rolled interval (10 — no re-roll while persisted > 0)");
        Checks.True(resumed.State.Visited.SequenceEqual(runner.State.Visited),
            "return: visited cells are intact across re-entry");
        Checks.True(resumed.State.ClearedCells.SequenceEqual(runner.State.ClearedCells),
            "return: cleared cells are intact across re-entry");
        Checks.True(resumed.State.ClearedCells.Contains(StarterMonsterCellKey),
            "return: the Q cell 0:7,19 stays cleared");
        Checks.True(resumed.State.Flags.SequenceEqual(runner.State.Flags),
            "return: fired flags are intact across re-entry");
        Checks.True(resumed.State.Flags.Contains(StarterFlag, StringComparer.Ordinal),
            "return: opened_crypt_vault stays fired");
        Checks.Equal(1, repo.ReadWorld(campaignId).Flags.Count(f => f == StarterFlag),
            "return: world.json still carries the fired flag after the exit write");
        WorldState exitWorld = repo.ReadWorld(campaignId);
        foreach (string fired in resumed.State.Flags)
        {
            exitWorld = QuestOps.SetFlag(exitWorld, fired);
        }
        repo.WriteWorld(campaignId, exitWorld);
        Checks.Equal(1, repo.ReadWorld(campaignId).Flags.Count(f => f == StarterFlag),
            "return: the exit D12 merge is idempotent");

        // Re-entered resume continues: stepping onto the cleared Q cell is
        // silent and the counter keeps counting toward the next interval.
        StepResult resumedStep = resumed.Move(Direction.East);
        List<TileEvent> resumedEvents = [.. resumed.DrainEvents()];
        Checks.Equal(StepResult.Moved, resumedStep, "return: the resumed runner moves again");
        Checks.Equal((StarterMonsterX, StarterMonsterY), resumed.Position,
            "return: the resumed step re-enters the cleared Q tile");
        Checks.Equal(12, resumed.State.StepsTaken, "return: the resumed step advances the step count");
        Checks.Equal(2, resumed.State.StepsSinceEncounter,
            "return: the persisted counter continues (1 → 2)");
        Checks.Equal(0, resumedEvents.Count,
            "return: stepping back onto the cleared Q cell is silent (cleared guard)");

        transcript.AppendLine(
            $"return: day={savedMeta.Day};time={savedMeta.Time};" +
            $"resumed={resumed.FloorIndex}:{resumed.Position};steps={resumed.State.StepsTaken};" +
            $"counter={resumed.State.StepsSinceEncounter};interval={resumed.State.EncounterInterval};" +
            $"visited={resumed.State.Visited.Count};cleared={string.Join(",", resumed.State.ClearedCells)}");

        // ═══ 5 — TPK: high-level random encounter wipes the low-level party ═══

        DungeonFile finalDungeon = repo.ReadDungeon(campaignId, FinalDungeonId);
        Checks.Equal("goblin_warrens", finalDungeon.ThemeId, "TPK: the final dungeon's theme is goblin_warrens");
        Checks.Equal(45, finalDungeon.Level, "TPK: the final dungeon's level is 45 (StoryLevel(7))");
        Checks.Equal(4, finalDungeon.Floors.Count, "TPK: the final dungeon has 4 floors");
        int finalInterval = DungeonEncounters.RollInterval(FixtureSeed, finalDungeon);
        Checks.Equal(FinalInterval, finalInterval,
            "TPK: RollInterval pins the final dungeon's exact interval (12)");

        DungeonRunner finalRunner = DungeonRunner.Load(repo, campaignId, FinalDungeonId);
        Checks.Equal(0, finalRunner.FloorIndex, "TPK: first entry to the final dungeon lands on floor 0");
        Checks.Equal((18, 0), finalRunner.Position, "TPK: the final dungeon spawns at 0:(18,0)");
        Checks.Equal(0, finalRunner.State.StepsTaken, "TPK: the final dungeon starts at 0 steps");
        finalRunner.RollEncounters(FixtureSeed);
        Checks.Equal(FinalInterval, finalRunner.State.EncounterInterval,
            "TPK: RollEncounters arms the final dungeon's interval (12)");
        Checks.Equal(0, finalRunner.State.StepsSinceEncounter, "TPK: the final-dungeon counter starts at 0");

        var finalEvents = new List<TileEvent>();
        int tpkFireStep = -1;
        for (int i = 0; i < FinalInterval; i++)
        {
            Direction dir = i % 2 == 0 ? Direction.West : Direction.East;
            StepResult finalStep = finalRunner.Move(dir);
            Checks.Equal(StepResult.Moved, finalStep, $"TPK: final-dungeon step {i + 1} moves");
            List<TileEvent> stepEvents = [.. finalRunner.DrainEvents()];
            finalEvents.AddRange(stepEvents);
            if (stepEvents.Any(e => e.Kind == TileEventKind.RandomEncounter))
            {
                Checks.Equal(-1, tpkFireStep, "TPK: the random encounter fires exactly once");
                tpkFireStep = finalRunner.State.StepsTaken;
                Checks.Equal(0, finalRunner.State.StepsSinceEncounter,
                    "TPK: the counter resets after the encounter fires");
            }
        }
        Checks.Equal(FinalInterval, tpkFireStep,
            "TPK: the high-level random encounter fires at exactly step 12");
        Checks.Equal(12, finalRunner.State.StepsTaken, "TPK: 12 steps were taken in the final dungeon");
        Checks.Equal(0, finalRunner.State.StepsSinceEncounter,
            "TPK: the counter ends at 0 after the step-12 fire");
        Checks.Equal(FinalInterval, finalRunner.State.EncounterInterval,
            "TPK: the interval holds (12)");
        Checks.Equal((18, 0), finalRunner.Position, "TPK: the back-and-forth walk ends at (18,0)");
        Checks.Equal(2, finalRunner.State.Visited.Count,
            "TPK: the back-and-forth walk visited 2 cells ((18,0) and (17,0))");
        Checks.True(!finalRunner.State.Flags.Any(), "TPK: walking the final dungeon fires no flag");
        Checks.Equal(0, finalRunner.State.ClearedCells.Count, "TPK: walking clears no tile");
        TileEvent tpkEvent = finalEvents.Single(e => e.Kind == TileEventKind.RandomEncounter);
        Checks.Equal("random encounter after 12 steps — from around the corner",
            tpkEvent.Detail, "TPK: the RandomEncounter detail pins the final interval");

        long tpkSeed = DungeonEncounters.BattleSeed(FixtureSeed, finalDungeon, finalRunner.State.StepsTaken);
        Checks.Equal(DungeonEncounters.BattleSeed(FixtureSeed, finalDungeon, 12), tpkSeed,
            "TPK: the D5 battle seed derives from the trigger step (12)");
        DungeonBattlePlan tpkPlan = DungeonBattleFlow.PrepareRandomBattle(
            repo, campaignId, finalRunner, tpkSeed);
        Checks.True(tpkPlan.SourceTileKey is null,
            "TPK: the high-level random encounter consumes no tile (SourceTileKey null)");
        (string tpkDrawParty, int tpkDrawSize) = DungeonEncounters.DrawParty(
            new SeededRng(tpkSeed), finalDungeon);
        Checks.Equal(tpkDrawSize, tpkPlan.Enemies.Count,
            "TPK: the enemy count honors DungeonEncounters.DrawParty");
        Checks.True(tpkPlan.Enemies.SequenceEqual(
                MonsterStats.ForParty(finalDungeon.ThemeId, tpkDrawParty, finalDungeon.Level, tpkDrawSize)),
            "TPK: enemies = MonsterStats.ForParty(drawn party, Lv 45, drawn size)");

        BattleSession tpkSession = DungeonBattleFlow.StartSession(tpkPlan);
        List<BattleLogEntry> tpkLog = PlayAllAttack(tpkSession);
        BattleOutcome tpkOutcome = RequireOutcome(tpkSession, "TPK: session finished");
        Checks.Equal(BattleOutcome.Defeat, tpkOutcome,
            "TPK: the Lv 45 encounter wipes the low-level roster (Defeat)");
        Checks.True(tpkLog.Count > 0, "TPK: the lost battle log is non-empty");
        Checks.True(tpkSession.FinalState.Take(tpkPlan.Party.Count).All(c => c.Hp <= 0),
            "TPK: every active member falls (Hp <= 0)");
        Checks.True(tpkSession.FinalState.Skip(tpkPlan.Party.Count).Any(c => c.Hp > 0),
            "TPK: at least one enemy survives the wipe");

        BattleResult tpkResult = new(tpkOutcome, tpkSession.Round, tpkLog, tpkSession.FinalState);
        InventoryFile inventoryBeforeTpk = repo.ReadInventory(campaignId);
        PartyFile partyBeforeTpk = repo.ReadParty(campaignId);
        CombatFlowResult tpkResolved = CombatFlow.ResolveOutcome(
            repo, campaignId, finalDungeon.ThemeId, finalDungeon.Level, tpkResult, tpkSeed);
        Checks.Equal(BattleOutcome.Defeat, tpkResolved.Outcome, "TPK: ResolveOutcome echoes the defeat");
        Checks.True(tpkResolved.Rewards is null, "TPK: a defeat pays no rewards");
        int expectedPenalty = CombatRewards.TpkPenaltyGold(inventoryBeforeTpk.Gold);
        Checks.Equal(expectedPenalty, tpkResolved.GoldPenalty,
            "TPK: the penalty is the 10% gold rule (CombatRewards.TpkPenaltyGold)");
        Checks.Equal(inventoryBeforeTpk.Gold / 10, tpkResolved.GoldPenalty,
            "TPK: the penalty is gold / 10 (integer division)");
        Checks.True(expectedPenalty > 0, "TPK: the low-level roster carried gold to penalize");
        Checks.Equal(inventoryBeforeTpk.Gold - expectedPenalty, tpkResolved.Inventory.Gold,
            "TPK: the penalty is spent from the inventory");
        Checks.Equal(inventoryBeforeTpk.Gold - expectedPenalty, repo.ReadInventory(campaignId).Gold,
            "TPK: inventory.json persisted with the penalty spent");
        Checks.Equal(tpkPlan.Party.Count, tpkResolved.Party.Active.Count,
            "TPK: the active roster count is unchanged");
        for (int i = 0; i < tpkPlan.Party.Count; i++)
        {
            Checks.Equal(0, tpkResolved.Party.Active[i].Hp,
                $"TPK: active member #{i} persists dead at Hp 0 (not the engine's overshoot)");
            Checks.Equal(tpkSession.FinalState[i].Tp, tpkResolved.Party.Active[i].Tp,
                $"TPK: active member #{i} Tp persists from FinalState");
        }
        Checks.True(tpkResolved.Party.Reserves.SequenceEqual(partyBeforeTpk.Reserves),
            "TPK: the guild reserves are untouched by the wipe");
        CheckSameJson(tpkResolved.Party, repo.ReadParty(campaignId),
            "TPK: party.json round-trips equal to the resolved party (dead = Hp 0)");
        CheckSameJson(tpkResolved.Inventory, repo.ReadInventory(campaignId),
            "TPK: inventory.json round-trips equal to the resolved inventory");

        // TPK wake domain half (D7/D8/D9): the dungeon state persists (no
        // reset), the encounter roll re-derives on re-entry (fresh counter),
        // the TPK counts as a trip (AfterDungeonTrip), and re-entry resumes.
        finalRunner.RollEncounters(FixtureSeed);
        Checks.Equal(FinalInterval, finalRunner.State.EncounterInterval,
            "TPK: the TPK re-entry roll re-derives the identical interval (12, D3)");
        Checks.Equal(0, finalRunner.State.StepsSinceEncounter,
            "TPK: the TPK re-entry roll resets the encounter counter to 0");
        finalRunner.Save(repo, campaignId);
        string finalStatePath = $"campaigns/{campaignId}/dungeons/{FinalDungeonId}.state.json";
        Checks.True(RelativeFiles(root).Contains(finalStatePath),
            "TPK: the final-dungeon state file persists");
        DungeonState tpkStateOnDisk = repo.ReadDungeonState(campaignId, FinalDungeonId);
        CheckSameJson(finalRunner.State, tpkStateOnDisk,
            "TPK: the persisted state carries the post-wipe state (no dungeon reset)");
        WorldState tpkWorld = repo.ReadWorld(campaignId);
        foreach (string fired in finalRunner.State.Flags)
        {
            tpkWorld = QuestOps.SetFlag(tpkWorld, fired);
        }
        repo.WriteWorld(campaignId, tpkWorld);
        Checks.Equal(1, repo.ReadWorld(campaignId).Flags.Count(f => f == StarterFlag),
            "TPK: the D12 merge is idempotent — world.json still carries only opened_crypt_vault");

        CampaignMeta metaBeforeTpkTrip = repo.ReadCampaignMeta(campaignId);
        TimeOfDay afternoon = TownTime.FromJson(metaBeforeTpkTrip.Time);
        (int tpkDay, TimeOfDay tpkTime) = TownTime.AfterDungeonTrip(metaBeforeTpkTrip.Day, afternoon);
        Checks.Equal(1, tpkDay, "TPK: AfterDungeonTrip Afternoon→Evening keeps the day");
        Checks.Equal(TimeOfDay.Evening, tpkTime,
            "TPK: the TPK counts as a trip — the clock advances to Evening (D7/D8)");
        repo.WriteCampaignMeta(campaignId,
            metaBeforeTpkTrip with { Day = tpkDay, Time = TownTime.ToJson(tpkTime) });
        Checks.Equal("evening", repo.ReadCampaignMeta(campaignId).Time,
            "TPK: campaign.json persists the Evening phase");

        DungeonRunner tpkResumed = DungeonRunner.Load(repo, campaignId, FinalDungeonId);
        Checks.Equal(0, tpkResumed.FloorIndex, "TPK: re-entry resumes floor 0");
        Checks.Equal((18, 0), tpkResumed.Position, "TPK: re-entry resumes the persisted position (18,0)");
        Checks.Equal(12, tpkResumed.State.StepsTaken,
            "TPK: re-entry resumes at step 12 (no reset — §9/§12.5)");
        Checks.Equal(2, tpkResumed.State.Visited.Count,
            "TPK: re-entry keeps the visited cells (2) — the dungeon is not reset");
        Checks.Equal(FinalInterval, tpkResumed.State.EncounterInterval,
            "TPK: re-entry keeps the interval (12)");
        Checks.Equal(0, tpkResumed.State.StepsSinceEncounter,
            "TPK: re-entry starts the counter at 0 (fresh roll)");
        Checks.Equal(0, tpkResumed.State.ClearedCells.Count, "TPK: no cell was cleared before the wipe");
        Checks.True(tpkResumed.State.Flags.Count == 0, "TPK: no flag was fired before the wipe");
        StepResult retryStep = tpkResumed.Move(Direction.West);
        List<TileEvent> retryEvents = [.. tpkResumed.DrainEvents()];
        Checks.Equal(StepResult.Moved, retryStep, "TPK: the resumed final dungeon is playable again (retry-able)");
        Checks.Equal(13, tpkResumed.State.StepsTaken, "TPK: the retry step advances the step count (13)");
        Checks.Equal(1, tpkResumed.State.StepsSinceEncounter,
            "TPK: the retry step restarts the counter (1)");
        Checks.Equal(0, retryEvents.Count, "TPK: the retry step emits no event");

        DungeonRunner starterAfterTpk = DungeonRunner.Load(repo, campaignId, StarterDungeonId);
        Checks.True(starterAfterTpk.State.ClearedCells.Contains(StarterMonsterCellKey),
            "TPK: the starter dungeon's cleared cell stays cleared (§9 — cleared tiles persist)");
        Checks.True(starterAfterTpk.State.Flags.Contains(StarterFlag, StringComparer.Ordinal),
            "TPK: the starter dungeon's fired flag stays fired");
        Checks.Equal(1, repo.ReadWorld(campaignId).Flags.Count(f => f == StarterFlag),
            "TPK: world.json keeps the starter flag across the wipe");

        transcript.AppendLine(
            $"tpk: fireStep={tpkFireStep};tpkOutcome={tpkOutcome};tpkRounds={tpkSession.Round};" +
            $"penalty={tpkResolved.GoldPenalty};gold={tpkResolved.Inventory.Gold};" +
            $"hp={string.Join(",", tpkResolved.Party.Active.Select(c => c.Hp))};" +
            $"resumedSteps={tpkResumed.State.StepsTaken};resumedVisited={tpkResumed.State.Visited.Count};" +
            $"time={repo.ReadCampaignMeta(campaignId).Time}");

        // ═══ 6 — Boss tile: ForBoss single elite + victory path ═══

        FlagPlacement bossPlacement = finalDungeon.Flags.Single(p => p.Purpose == "monster");
        Checks.Equal(BossFlag, bossPlacement.Name,
            "boss: the final quest's monster placement is kindled_goblin_warrens_beacon");
        Checks.Equal(2, bossPlacement.Floor, "boss: the boss placement sits on floor 2");
        Checks.Equal(7, bossPlacement.X, "boss: the boss placement's x coordinate");
        Checks.Equal(11, bossPlacement.Y, "boss: the boss placement's y coordinate");
        Checks.Equal("boss_" + finalQuest.BossId, bossPlacement.PartyId ?? string.Empty,
            "boss: the placement carries the QuestBinder boss_<bossId> party id (D6)");

        // Hand-built strong roster fixture (see header): level 30 at full
        // derived pools — the gate roster loses to the Lv 45 boss by design.
        PartyFile strongParty = StrongPartyFixture(repo.ReadParty(campaignId));
        repo.WriteParty(campaignId, strongParty);
        PartyFile persistedStrong = repo.ReadParty(campaignId);
        Checks.Equal(6, persistedStrong.Active.Count, "boss: the strong fixture roster keeps 6 active members");
        Checks.True(persistedStrong.Active.All(c => c.Level == BossVictoryPartyLevel),
            $"boss: the strong fixture roster is level {BossVictoryPartyLevel}");
        Checks.True(persistedStrong.Active.All(c =>
                c.Hp == Progression.Derive(c).MaxHp && c.Tp == Progression.Derive(c).MaxTp),
            "boss: the strong fixture roster enters at full derived Hp/Tp");

        DungeonState bossStart = DungeonState.Spawn(finalDungeon) with
        {
            FloorIndex = bossPlacement.Floor,
            X = bossPlacement.X,
            Y = bossPlacement.Y,
        };
        DungeonRunner bossRunner = new(finalDungeon, bossStart);
        bossRunner.RollEncounters(FixtureSeed);
        Checks.Equal(TileCode.QuestTrigger,
            bossRunner.CurrentGrid.Get(bossPlacement.X, bossPlacement.Y),
            "boss: the boss placement is a QuestTrigger ('Q') tile");
        Checks.Equal("boss_" + finalQuest.BossId,
            bossRunner.ResolveMonsterPartyId(bossPlacement.X, bossPlacement.Y),
            "boss: ResolveMonsterPartyId returns the boss_<bossId> party id");
        FlagPlacement? bossFound = bossRunner.FindFlagPlacement(
            bossPlacement.Floor, bossPlacement.X, bossPlacement.Y, "monster");
        Checks.NotNull(bossFound, "boss: FindFlagPlacement resolves the boss placement");
        Checks.Equal(BossFlag, bossFound!.Name, "boss: FindFlagPlacement names kindled_goblin_warrens_beacon");

        long bossBattleSeed = DungeonEncounters.BattleSeed(FixtureSeed, finalDungeon, bossRunner.State.StepsTaken);
        DungeonBattlePlan bossPlan = DungeonBattleFlow.PrepareTileBattle(
            repo, campaignId, bossRunner, bossBattleSeed);
        Checks.Equal(BossCellKey, bossPlan.SourceTileKey, "boss: the boss plan's SourceTileKey is 2:7,11");
        Checks.Equal(1, bossPlan.Enemies.Count, "boss: D6 ForBoss composition is ONE elite combatant");
        IReadOnlyList<Combatant> expectedBoss = MonsterStats.ForBoss(
            finalDungeon.ThemeId, finalQuest.BossId!, finalDungeon.Level);
        Checks.True(bossPlan.Enemies.SequenceEqual(expectedBoss),
            "boss: enemies = MonsterStats.ForBoss(goblin_warrens, pitmaster_grok, Lv 45)");
        Combatant boss = bossPlan.Enemies[0];
        Checks.True(boss.IsBoss, "boss: the single elite carries IsBoss");
        Checks.True(!boss.IsPlayer, "boss: the elite is an enemy combatant");
        Checks.Equal("pitmaster_grok", boss.Id, "boss: the combatant id is the BossCatalog id (prefix stripped)");
        Checks.Equal("Pitmaster Grok", boss.Name, "boss: the combatant name comes from BossCatalog");
        Checks.True(bossPlan.Party.SequenceEqual(persistedStrong.Active.Select(Combatant.FromCharacter)),
            "boss: the battle party is the persisted strong active roster");
        Checks.Equal(6, bossPlan.Party.Count, "boss: 6 active members face the single elite");

        BattleSession bossSession = DungeonBattleFlow.StartSession(bossPlan);
        Checks.True(bossSession.Outcome is null, "boss: the fresh boss session starts unfinished");
        List<BattleLogEntry> bossLog = PlayAllAttack(bossSession);
        BattleOutcome bossOutcome = RequireOutcome(bossSession, "boss: session finished");
        Checks.Equal(BattleOutcome.Victory, bossOutcome,
            "boss: the scripted all-Attack playthrough (strong roster) wins the boss battle");
        Checks.True(bossLog.Count > 0, "boss: the boss battle log is non-empty");
        Checks.True(bossSession.FinalState.Skip(bossPlan.Party.Count).All(c => c.Hp <= 0),
            "boss: the single elite boss falls");

        BattleResult bossResult = new(bossOutcome, bossSession.Round, bossLog, bossSession.FinalState);
        int goldBeforeBoss = repo.ReadInventory(campaignId).Gold;
        CombatFlowResult bossResolved = CombatFlow.ResolveOutcome(
            repo, campaignId, finalDungeon.ThemeId, finalDungeon.Level, bossResult, bossBattleSeed);
        Checks.Equal(BattleOutcome.Victory, bossResolved.Outcome,
            "boss: ResolveOutcome echoes the boss victory");
        Checks.NotNull(bossResolved.Rewards, "boss: the boss victory carries a reward payout");
        BattleRewards bossRewards = bossResolved.Rewards!;
        Checks.True(bossRewards.Xp > 0, "boss: the boss victory pays xp");
        Checks.True(bossRewards.Gold > 0, "boss: the boss victory pays gold");
        Checks.Equal(goldBeforeBoss + bossRewards.Gold, bossResolved.Inventory.Gold,
            "boss: the gold reward lands in the inventory");
        Checks.Equal(goldBeforeBoss + bossRewards.Gold, repo.ReadInventory(campaignId).Gold,
            "boss: inventory.json persisted with the boss reward gold");
        int bossShare = bossRewards.Xp / bossResolved.Party.Active.Count;
        Checks.True(bossShare > 0, "boss: the boss xp pool splits into a positive per-member share");
        for (int i = 0; i < persistedStrong.Active.Count; i++)
        {
            Checks.Equal(persistedStrong.Active[i].Exp + bossShare, bossResolved.Party.Active[i].Exp,
                $"boss: active member #{i} received the equal xp split ({bossShare})");
            Checks.Equal(Math.Max(0, bossSession.FinalState[i].Hp), bossResolved.Party.Active[i].Hp,
                $"boss: active member #{i} Hp overlaid from FinalState");
        }
        foreach (InventoryItem loot in bossRewards.Items)
        {
            Checks.True(HeldQty(repo.ReadInventory(campaignId), loot.ItemId) >= loot.Qty,
                $"boss: boss loot '{loot.ItemId}' landed in inventory.json");
        }
        CheckSameJson(bossResolved.Party, repo.ReadParty(campaignId),
            "boss: party.json round-trips equal to the resolved party");
        CheckSameJson(bossResolved.Inventory, repo.ReadInventory(campaignId),
            "boss: inventory.json round-trips equal to the resolved inventory");

        Checks.True(bossRunner.SimulateVictory(),
            "boss: SimulateVictory on the uncleared boss Q cell returns true");
        List<TileEvent> bossVictoryEvents = [.. bossRunner.DrainEvents()];
        int bossFlagIndex = IndexOfEvent(bossVictoryEvents, TileEventKind.FlagSet, BossFlag);
        int bossSimIndex = IndexOfEvent(bossVictoryEvents, TileEventKind.SimulatedVictory, string.Empty);
        Checks.True(bossFlagIndex >= 0,
            "boss: SimulateVictory fires FlagSet(kindled_goblin_warrens_beacon)");
        Checks.True(bossSimIndex > bossFlagIndex,
            "boss: FlagSet precedes SimulatedVictory on the boss tile");
        Checks.Equal($"simulated victory at {BossCellKey}", bossVictoryEvents[bossSimIndex].Detail,
            "boss: SimulatedVictory detail pins the cleared boss cell");
        Checks.True(bossRunner.State.Flags.Contains(BossFlag, StringComparer.Ordinal),
            "boss: the fired boss flag is recorded in the runner state");
        Checks.True(bossRunner.State.ClearedCells.Contains(BossCellKey),
            "boss: the boss Q cell 2:7,11 is recorded as cleared");
        Checks.True(!bossRunner.SimulateVictory(),
            "boss: re-simulating the cleared boss cell returns false (once-only)");

        WorldState bossWorld = repo.ReadWorld(campaignId);
        foreach (string fired in bossRunner.State.Flags)
        {
            bossWorld = QuestOps.SetFlag(bossWorld, fired);
        }
        repo.WriteWorld(campaignId, bossWorld);
        WorldState bossWorldReloaded = repo.ReadWorld(campaignId);
        Checks.True(bossWorldReloaded.Flags.Contains(BossFlag, StringComparer.Ordinal),
            "boss: the D12 merge lands kindled_goblin_warrens_beacon in world.json");
        Checks.True(bossWorldReloaded.Flags.Contains(StarterFlag, StringComparer.Ordinal),
            "boss: the earlier starter flag survives the second merge");
        Checks.Equal(2, bossWorldReloaded.Flags.Count,
            "boss: world.json carries both fired flags (union, no duplicates)");
        bossRunner.Save(repo, campaignId);
        CheckSameJson(bossRunner.State, repo.ReadDungeonState(campaignId, FinalDungeonId),
            "boss: the boss victory state persists (cleared boss cell + fired flag)");
        Checks.True(RelativeFiles(root).Contains(finalStatePath),
            "boss: the final dungeon state file carries the boss victory");

        transcript.AppendLine(
            $"boss: id={boss.Id};name={boss.Name};isBoss={boss.IsBoss};bossOutcome={bossOutcome};" +
            $"bossRounds={bossSession.Round};" +
            $"bossHp={string.Join(",", bossSession.FinalState.Take(bossPlan.Party.Count).Select(c => c.Hp))};" +
            $"bossReward={bossResolved.Rewards!.Xp}/{bossResolved.Rewards.Gold}/{bossResolved.Rewards.Items.Count};" +
            $"gold={bossResolved.Inventory.Gold};flag={BossFlag};cleared={BossCellKey};" +
            $"worldFlags={string.Join(",", bossWorldReloaded.Flags)}");

        return transcript.ToString();
    }

    private static void CheckSameJson<T>(T expected, T actual, string what) =>
        Checks.Equal(Json(expected), Json(actual), what);

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    private static void CheckSameFiles(string rootA, string rootB)
    {
        string[] filesA = RelativeFiles(rootA);
        string[] filesB = RelativeFiles(rootB);
        Checks.True(filesA.SequenceEqual(filesB),
            "determinism: both runs write the same file set");
        foreach (string relative in filesA)
        {
            string textA = File.ReadAllText(Path.Combine(rootA, relative));
            string textB = File.ReadAllText(Path.Combine(rootB, relative));
            Checks.True(textA == textB,
                $"determinism: '{relative}' is byte-identical across runs");
        }
        Checks.True(filesA.Any(f => f.EndsWith("/dungeons/dg_crypt_01.state.json", StringComparison.Ordinal)),
            "determinism: the run persisted the starter dungeon state");
        Checks.True(filesA.Any(f => f.EndsWith("/dungeons/dg_goblin_warrens_08.state.json", StringComparison.Ordinal)),
            "determinism: the run persisted the final dungeon state");
        Checks.True(filesA.Any(f => f.EndsWith("/world.json", StringComparison.Ordinal)),
            "determinism: the run persisted world.json");
        Checks.True(!filesA.Any(f => f.EndsWith(".tmp", StringComparison.Ordinal)),
            "determinism: no .tmp file lingers under the root (atomic writes)");
    }

    // ---- Scripted battle helper ----

    /// <summary>
    /// Plays <paramref name="session"/> to completion with the deterministic
    /// all-Attack script: every paused player actor attacks the first living
    /// enemy (the M1 placeholder-policy target idiom) and the full log is
    /// drained in execution order. Returns the complete battle log.
    /// </summary>
    private static List<BattleLogEntry> PlayAllAttack(BattleSession session)
    {
        var log = new List<BattleLogEntry>();
        log.AddRange(session.DrainNewEntries());
        int actions = 0;
        while (session.AwaitingPlayerInput)
        {
            actions++;
            if (actions > MaxBattleActions)
            {
                throw new InvalidOperationException(
                    "The all-Attack script exceeded MaxBattleActions — the battle did not finish.");
            }
            Combatant? target = session.FinalState.FirstOrDefault(c => !c.IsPlayer && c.Hp > 0);
            if (target is null)
            {
                throw new InvalidOperationException(
                    "The all-Attack script found no living enemy while the session awaits input.");
            }
            session.Submit(new BattleAction(BattleActionKind.Attack, target.Id));
            log.AddRange(session.DrainNewEntries());
        }
        log.AddRange(session.DrainNewEntries());
        return log;
    }

    /// <summary>Returns the finished session's outcome (fails loudly if unfinished).</summary>
    private static BattleOutcome RequireOutcome(BattleSession session, string what)
    {
        if (session.Outcome is BattleOutcome outcome)
        {
            return outcome;
        }
        throw new InvalidOperationException($"{what}: the session has no outcome yet.");
    }

    /// <summary>
    /// Re-seats the active roster as a hand-built strong fixture: level
    /// <see cref="BossVictoryPartyLevel"/>, zeroed exp and full derived
    /// Hp/Tp pools (the boss-victory fixture — see the file header).
    /// </summary>
    private static PartyFile StrongPartyFixture(PartyFile party)
    {
        var boosted = new List<Character>(party.Active.Count);
        foreach (Character member in party.Active)
        {
            Character leveled = member with { Level = BossVictoryPartyLevel, Exp = 0 };
            DerivedStats stats = Progression.Derive(leveled);
            boosted.Add(leveled with { Hp = stats.MaxHp, Tp = stats.MaxTp });
        }
        return party with { Active = boosted };
    }

    // ---- Dive helpers (the WalkTour / POC 2 tour pattern) ----

    /// <summary>
    /// Walks <paramref name="runner"/> to <paramref name="target"/>: aligns
    /// floors via the stairs cells (<see cref="TileCode.StairsDown"/> /
    /// <see cref="TileCode.StairsUp"/>, with leave-and-reenter when standing
    /// on the only stairs cell), paths per floor with
    /// <see cref="WalkTour.FindPath"/> (strict BFS first, locked-allow
    /// second), handles a blocked locked door with
    /// <see cref="DungeonRunner.TryUnlockDoor"/> + a re-issued move, and
    /// re-paths after any stairs/teleport warp. Returns the drained tile
    /// events encountered along the way.
    /// </summary>
    private static List<TileEvent> WalkToCell(
        DungeonRunner runner, (int Floor, int X, int Y) target, string what)
    {
        var collected = new List<TileEvent>();
        int budget = MaxDiveOps;
        while (budget-- > 0)
        {
            if (runner.FloorIndex == target.Floor && runner.Position == (target.X, target.Y))
            {
                return collected;
            }
            if (runner.FloorIndex != target.Floor)
            {
                AlignOneFloor(runner, target.Floor, collected, what);
                continue;
            }

            IReadOnlyList<Direction>? path =
                WalkTour.FindPath(runner.CurrentGrid, runner.Position, (target.X, target.Y), allowLocked: false)
                ?? WalkTour.FindPath(runner.CurrentGrid, runner.Position, (target.X, target.Y), allowLocked: true);
            Checks.NotNull(path, $"{what}: WalkTour.FindPath reaches the target on floor {target.Floor}");
            if (path is null)
            {
                return collected;
            }

            bool warped = WalkDirections(runner, path, collected, what);
            if (!warped)
            {
                Checks.Equal((target.X, target.Y), runner.Position, $"{what}: the target cell is reached");
                Checks.Equal(target.Floor, runner.FloorIndex, $"{what}: the target floor is reached");
                return collected;
            }
        }

        Checks.True(false, $"{what}: the dive reaches the target within the re-path budget");
        return collected;
    }

    /// <summary>
    /// One floor-alignment hop: walks to a stairs cell leading toward
    /// <paramref name="targetFloor"/>, or leaves-and-reenters when the runner
    /// stands on the only stairs cell (the M4 DiveTo / WalkCommand pin-5h
    /// pattern).
    /// </summary>
    private static void AlignOneFloor(
        DungeonRunner runner, int targetFloor, List<TileEvent> collected, string what)
    {
        TileCode stairsTile = targetFloor > runner.FloorIndex ? TileCode.StairsDown : TileCode.StairsUp;
        List<(int X, int Y)> stairsCells = FindTileCells(runner.CurrentGrid, stairsTile);
        Checks.True(stairsCells.Count > 0, $"{what}: the current floor carries a {stairsTile} stairs tile");
        if (stairsCells.Count == 0)
        {
            return;
        }

        (int X, int Y)? stairsCell = null;
        foreach ((int X, int Y) cell in stairsCells)
        {
            if (cell != runner.Position)
            {
                stairsCell = cell;
                break;
            }
        }

        if (stairsCell is (int sx, int sy))
        {
            IReadOnlyList<Direction>? path =
                WalkTour.FindPath(runner.CurrentGrid, runner.Position, (sx, sy), allowLocked: false)
                ?? WalkTour.FindPath(runner.CurrentGrid, runner.Position, (sx, sy), allowLocked: true);
            Checks.NotNull(path, $"{what}: WalkTour.FindPath reaches the stairs cell");
            if (path is not null)
            {
                WalkDirections(runner, path, collected, what);
            }
            return;
        }

        // Standing on the ONLY stairs cell: step off in N/E/S/W order, then
        // step back ONTO the cell so the stairs warp fires.
        bool crossed = false;
        foreach (Direction dir in new[] { Direction.North, Direction.East, Direction.South, Direction.West })
        {
            int floorBefore = runner.FloorIndex;
            StepResult result = runner.Move(dir);
            collected.AddRange(runner.DrainEvents());
            if (result != StepResult.Moved)
            {
                continue;
            }
            if (runner.FloorIndex != floorBefore)
            {
                crossed = true;
                break;
            }

            Direction back = DungeonRunner.Opposite(dir);
            StepResult backResult = runner.Move(back);
            if (backResult == StepResult.BlockedLockedDoor)
            {
                Checks.True(runner.TryUnlockDoor(back), $"{what}: the locked door unlocks via TryUnlockDoor");
                backResult = runner.Move(back);
            }
            collected.AddRange(runner.DrainEvents());
            Checks.Equal(StepResult.Moved, backResult,
                $"{what}: the leave-and-reenter step back onto the stairs moves");
            crossed = true;
            break;
        }

        Checks.True(crossed, $"{what}: the runner can leave the stairs cell and re-enter it");
    }

    /// <summary>
    /// Walks the direction sequence through <see cref="DungeonRunner.Move"/>:
    /// a blocked locked door triggers the D5 simulated key hand-off
    /// (<see cref="DungeonRunner.TryUnlockDoor"/> + re-issued move); events
    /// are drained after every step; returns true when a step warped
    /// (stairs / teleport — position/floor differs from the expected step)
    /// so the caller re-paths.
    /// </summary>
    private static bool WalkDirections(
        DungeonRunner runner, IReadOnlyList<Direction> path, List<TileEvent> collected, string what)
    {
        foreach (Direction dir in path)
        {
            int floorBefore = runner.FloorIndex;
            (int X, int Y) posBefore = runner.Position;
            StepResult result = runner.Move(dir);
            if (result == StepResult.BlockedLockedDoor)
            {
                Checks.True(runner.TryUnlockDoor(dir),
                    $"{what}: TryUnlockDoor unlocks a locked door on the path (D5)");
                result = runner.Move(dir);
            }
            Checks.Equal(StepResult.Moved, result,
                $"{what}: every WalkTour path step moves (path cells are walkable)");
            collected.AddRange(runner.DrainEvents());

            (int dx, int dy) = DungeonRunner.Delta(dir);
            (int X, int Y) expected = (posBefore.X + dx, posBefore.Y + dy);
            if (runner.FloorIndex != floorBefore || runner.Position != expected)
            {
                return true; // a stairs or teleport warp moved the party off the path
            }
        }

        return false;
    }

    /// <summary>Every cell on <paramref name="grid"/> holding <paramref name="tile"/>, row-major (y outer, x inner).</summary>
    private static List<(int X, int Y)> FindTileCells(Grid grid, TileCode tile)
    {
        var cells = new List<(int X, int Y)>();
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == tile)
                {
                    cells.Add((x, y));
                }
            }
        }
        return cells;
    }

    /// <summary>Index of the first event of <paramref name="kind"/> (optionally matching a FlagSet <paramref name="flagName"/>; empty matches any) — -1 when absent.</summary>
    private static int IndexOfEvent(List<TileEvent> events, TileEventKind kind, string flagName)
    {
        for (int i = 0; i < events.Count; i++)
        {
            if (events[i].Kind != kind)
            {
                continue;
            }
            if (flagName.Length == 0 || events[i].Detail == flagName)
            {
                return i;
            }
        }
        return -1;
    }

    // ---- IO / assertion helpers ----

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the fixture creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-m5acceptance-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Every file under <paramref name="root"/> as a sorted forward-slash relative path.</summary>
    private static string[] RelativeFiles(string root)
    {
        if (!Directory.Exists(root))
        {
            return [];
        }

        return
        [
            .. Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                .OrderBy(f => f, StringComparer.Ordinal),
        ];
    }

    /// <summary>The summed stack quantity the inventory holds of <paramref name="itemId"/>.</summary>
    private static int HeldQty(InventoryFile inventory, string itemId) =>
        inventory.Items.Where(item => item.ItemId == itemId).Sum(item => item.Qty);
}
