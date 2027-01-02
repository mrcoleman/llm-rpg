using System.Reflection;
using System.Text.Json;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for M10 T10.1 — battle consumable item use (D-M10-1): the
// ConsumableEffects effect-table contract (every catalog consumable has one
// deterministic row, no non-consumable does), the appended BattleActionKind
// item member + BattleAction.ItemId compatibility, each effect row (flat /
// percent heal + MaxHp cap, TP restore + MaxTp cap, selective status cures,
// guard grant halving incoming damage), ally targeting (explicit / null self
// / dead / enemy / unknown), no-stock and non-consumable rejections that
// leave the paused turn intact, the last-item empty transition, the zero-RNG
// guarantee, Simulate ↔ BattleSession parity + determinism, and the
// CombatFlow.ResolveOutcome consumed-items persistence delta on victory,
// fled and defeat. Fixtures are hand-built Combatant records; effects are
// asserted against the effect-table arithmetic (never magic outputs) and
// probe seeds only where an enemy hit roll is required (the T3.2 Probe
// idiom). All temp roots are disposable /tmp/opencode paths — the real data
// dir is never touched.

/// <summary>
/// Suite for M10 combat item use: the deterministic consumable effect table
/// (<see cref="ConsumableEffects"/>), item resolution in
/// <see cref="CombatEngine"/>/<see cref="BattleSession"/>, the inventory
/// consumption delta and its persistence via
/// <see cref="CombatFlow.ResolveOutcome"/>.
/// </summary>
public static class ConsumableItemTests
{
    private const string CampaignName = "Item Campaign";
    private const string Premise = "The duke is dead; the roads are bandit-riddled.";
    private const long FixtureSeed = 12345;
    private const string ThemeId = "crypt";

    public static void Run()
    {
        EffectTableCoversEveryCatalogConsumable();
        ActionVocabularyAppendsItemAndKeepsLegacyValues();
        FlatHealAndTurnConsumption();
        PercentHealAndMaxHpCap();
        TpRestoreAndMaxTpCap();
        CappedRestoresLogActualDeltas();
        StatusCuresAreSelective();
        GuardFromItemHalvesIncomingDamage();
        AllyTargetingAndSelfFallback();
        InvalidTargetsAndItemsLeaveTheTurnIntact();
        LastItemThenEmptyStock();
        ItemUseDrawsNoRng();
        SimulateAndSessionParityWithItems();
        ResolveOutcomeSubtractsConsumedItemsOnEveryOutcome();
    }

    /// <summary>
    /// D-M10-1: one effect row per ItemCatalog "consumable" id, no rows for
    /// anything else, every row actually does something, and magnitudes are
    /// valid (non-negative flat/percent/TP within bounds).
    /// </summary>
    private static void EffectTableCoversEveryCatalogConsumable()
    {
        string[] catalogConsumables = [.. ItemCatalog.All
            .Where(item => item.Type == "consumable")
            .Select(item => item.Id)];

        Checks.True(catalogConsumables.Length >= 5, "the catalog exposes the five consumables");
        Checks.Equal(catalogConsumables.Length, ConsumableEffects.All.Count,
            "the effect table has exactly one row per catalog consumable");

        foreach (string id in catalogConsumables)
        {
            ConsumableEffect? effect = ConsumableEffects.Find(id);
            Checks.NotNull(effect, $"consumable '{id}' has an effect row");
            if (effect is null)
            {
                continue;
            }

            Checks.Equal(id, effect.ItemId, $"effect row '{id}' keys on its item id");
            Checks.True(ConsumableEffects.IsBattleConsumable(id), $"'{id}' is a battle consumable");
            Checks.True(effect.HealsHp || effect.RestoreTp > 0
                    || effect.CureStatuses is { Count: > 0 } || effect.GrantsGuard,
                $"'{id}' carries at least one effect");
            Checks.True(effect.HealFlat >= 0, $"'{id}' HealFlat is non-negative");
            Checks.Between(effect.HealPercent, 0, 100, $"'{id}' HealPercent lies in [0, 100]");
            Checks.True(effect.RestoreTp >= 0, $"'{id}' RestoreTp is non-negative");
            Checks.Equal("consumable", ItemCatalog.ById(id).Type, $"'{id}' is a catalog consumable");
        }

        string[] nonConsumables = ["training_sword", "iron_ingot", "bone_dust", "amber_ruby", "wooden_shield"];
        foreach (string id in nonConsumables)
        {
            Checks.True(ConsumableEffects.Find(id) is null, $"non-consumable '{id}' has no effect row");
            Checks.True(!ConsumableEffects.IsBattleConsumable(id), $"'{id}' is not a battle consumable");
        }

        Checks.True(ConsumableEffects.Find(null) is null, "null item id resolves to no effect");
        Checks.True(ConsumableEffects.Find("no_such_item") is null, "unknown item id resolves to no effect");
        Checks.True(!ConsumableEffects.IsBattleConsumable(null), "null is not a battle consumable");
        Checks.True(!ConsumableEffects.IsBattleConsumable("no_such_item"), "unknown id is not a battle consumable");
    }

    /// <summary>
    /// M10 appended Item to BattleActionKind without renumbering the earlier
    /// members; BattleAction's trailing ItemId keeps 2-/3-arg constructions
    /// intact and equals the explicit-null form.
    /// </summary>
    private static void ActionVocabularyAppendsItemAndKeepsLegacyValues()
    {
        Checks.Equal(0, (int)BattleActionKind.Attack, "Attack stays enum value 0");
        Checks.Equal(1, (int)BattleActionKind.Guard, "Guard stays enum value 1");
        Checks.Equal(2, (int)BattleActionKind.Flee, "Flee stays enum value 2");
        Checks.Equal(3, (int)BattleActionKind.Skill, "Skill stays enum value 3");
        Checks.Equal(4, (int)BattleActionKind.Spell, "Spell stays enum value 4");
        Checks.Equal(5, (int)BattleActionKind.Item, "Item is appended at enum value 5");
        Checks.Equal("Attack,Guard,Flee,Skill,Spell,Item",
            string.Join(",", Enum.GetValues<BattleActionKind>().Select(v => v.ToString())),
            "BattleActionKind is exactly {Attack, Guard, Flee, Skill, Spell, Item}");

        BattleAction legacy = new(BattleActionKind.Attack, "e1");
        BattleAction explicitNull = new(BattleActionKind.Attack, "e1", null, null);
        Checks.Equal(legacy, explicitNull, "2-arg BattleAction equals the explicit-null 4-arg form");
        Checks.True(legacy.ItemId is null, "legacy actions carry no ItemId");
        BattleAction item = new(BattleActionKind.Item, "p1", ItemId: "minor_healing_herb");
        Checks.Equal("minor_healing_herb", item.ItemId, "Item action carries its ItemId");
        Checks.True(item.AbilityId is null, "Item action leaves AbilityId null");
    }

    /// <summary>
    /// Flat heal (minor_healing_herb) restores the effect-table amount,
    /// consumes one unit, logs the documented "<actor> uses <item> on
    /// <target>: +n HP" line, and spends the turn (the enemy acts after the
    /// item; the next player turn opens round 2).
    /// </summary>
    private static void FlatHealAndTurnConsumption()
    {
        ConsumableEffect effect = ConsumableEffects.Find("minor_healing_herb")!;
        Combatant wounded = MakeCombatant("p1", "Hero", true, agi: 20, hp: 50, maxHp: 100);
        Combatant ally = MakeCombatant("p2", "Ally", true, agi: 12, hp: 100, maxHp: 100);
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 1, hit: 0);

        BattleSession session = new(new BattleRequest(
            17, [wounded, ally], [enemy], Items: [new InventoryItem("minor_healing_herb", 1)]));
        Checks.True(session.AwaitingPlayerInput, "the fast hero is prompted first");
        Checks.Equal(1, session.RemainingItems.Count, "the stock exposes the herb");
        Checks.Equal(0, session.ConsumedItems.Count, "nothing is consumed before use");

        session.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "minor_healing_herb"));

        int expected = Math.Min(100, 50 + effect.HealAmount(100));
        Checks.Equal(expected, session.FinalState[0].Hp, "the herb restores its flat heal amount");
        Checks.Equal(100, session.FinalState[1].Hp, "the untargeted ally is untouched");
        Checks.Equal(0, session.RemainingItems.Count, "the herb stack is consumed");
        Checks.Equal("minor_healing_herb:1", FormatItems(session.ConsumedItems), "consumed delta records the herb");

        IReadOnlyList<BattleLogEntry> log = session.DrainNewEntries();
        Checks.Equal(1, log.Count, "only the hero's item action logged before the ally's turn");
        Checks.Equal("Item", log[0].Action, "the log action is Item");
        Checks.Equal("Hero", log[0].ActorName, "the log actor is the item user");
        Checks.Equal($"Hero uses Minor Healing Herb on Hero: +{effect.HealAmount(100)} HP",
            log[0].Detail, "the log uses the item detail format");
        Checks.Equal("p2", session.CurrentActor?.Id, "the turn passed to the next party actor (turn consumed)");
        Checks.Equal(1, session.Round, "still round 1 before the slower enemy acts");

        // Cap (issue #6): a full-HP target never exceeds MaxHp and the log
        // reports the ACTUAL capped delta (+0 HP), not the effect-table
        // heal amount; the item is still consumed.
        Combatant full = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100);
        BattleSession capped = new(new BattleRequest(
            17, [full, ally], [enemy], Items: [new InventoryItem("minor_healing_herb", 1)]));
        capped.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "minor_healing_herb"));
        Checks.Equal(100, capped.FinalState[0].Hp, "healing caps at MaxHp");
        Checks.True(capped.DrainNewEntries()[0].Detail.EndsWith("+0 HP", StringComparison.Ordinal),
            "a full-HP heal logs the zero-delta token (+0 HP), not the uncapped amount");
        Checks.Equal(0, capped.RemainingItems.Count, "a full-HP heal still consumes the herb");
    }

    /// <summary>
    /// Percent + flat heal (potion_minor_heal): amount = HealFlat + round(MaxHp
    /// × HealPercent / 100, AwayFromZero), capped at MaxHp.
    /// </summary>
    private static void PercentHealAndMaxHpCap()
    {
        ConsumableEffect effect = ConsumableEffects.Find("potion_minor_heal")!;
        Checks.True(effect.HealsHp && effect.HealPercent > 0, "the potion uses the percent heal path");
        int amount = effect.HealAmount(100);
        Checks.Equal(effect.HealFlat + effect.HealPercent, amount,
            "potion heal at MaxHp 100 = flat + percent points");

        Combatant wounded = MakeCombatant("p1", "Hero", true, agi: 20, hp: 30, maxHp: 100);
        Combatant ally = MakeCombatant("p2", "Ally", true, agi: 12, hp: 100, maxHp: 100);
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 1, hit: 0);

        BattleSession session = new(new BattleRequest(
            21, [wounded, ally], [enemy], Items: [new InventoryItem("potion_minor_heal", 1)]));
        session.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "potion_minor_heal"));
        Checks.Equal(30 + amount, session.FinalState[0].Hp, "the potion restores flat + percent HP");
        Checks.True(session.DrainNewEntries()[0].Detail.EndsWith($"+{amount} HP", StringComparison.Ordinal),
            "the log reports the percent-heal amount");

        Combatant nearlyFull = MakeCombatant("p1", "Hero", true, agi: 20, hp: 90, maxHp: 100);
        BattleSession capped = new(new BattleRequest(
            21, [nearlyFull, ally], [enemy], Items: [new InventoryItem("potion_minor_heal", 1)]));
        capped.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "potion_minor_heal"));
        Checks.Equal(100, capped.FinalState[0].Hp, "the potion heal caps at MaxHp");
        int cappedDelta = Math.Min(100, 90 + amount) - 90;
        Checks.True(capped.DrainNewEntries()[0].Detail.EndsWith($"+{cappedDelta} HP", StringComparison.Ordinal),
            "the capped potion heal logs the actual delta, not the uncapped amount");
    }

    /// <summary>
    /// TP restore (warming_salve) adds RestoreTp capped at MaxTp and logs
    /// "+n TP".
    /// </summary>
    private static void TpRestoreAndMaxTpCap()
    {
        ConsumableEffect effect = ConsumableEffects.Find("warming_salve")!;
        Checks.True(effect.RestoreTp > 0, "the warming salve restores TP");

        Combatant lowTp = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100, tp: 2, maxTp: 20);
        Combatant ally = MakeCombatant("p2", "Ally", true, agi: 12, hp: 100, maxHp: 100);
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 1, hit: 0);

        BattleSession session = new(new BattleRequest(
            33, [lowTp, ally], [enemy], Items: [new InventoryItem("warming_salve", 1)]));
        session.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "warming_salve"));
        Checks.Equal(2 + effect.RestoreTp, session.FinalState[0].Tp, "the salve restores TP");
        Checks.Equal(100, session.FinalState[0].Hp, "the TP item leaves HP untouched");
        Checks.True(session.DrainNewEntries()[0].Detail.EndsWith($"+{effect.RestoreTp} TP", StringComparison.Ordinal),
            "the log reports +n TP");

        Combatant nearlyFullTp = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100, tp: 19, maxTp: 20);
        BattleSession capped = new(new BattleRequest(
            33, [nearlyFullTp, ally], [enemy], Items: [new InventoryItem("warming_salve", 1)]));
        capped.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "warming_salve"));
        Checks.Equal(20, capped.FinalState[0].Tp, "TP restore caps at MaxTp");
        int tpDelta = Math.Min(20, 19 + effect.RestoreTp) - 19;
        Checks.True(capped.DrainNewEntries()[0].Detail.EndsWith($"+{tpDelta} TP", StringComparison.Ordinal),
            "the capped TP restore logs the actual delta, not the uncapped RestoreTp");
    }

    /// <summary>
    /// Issue #6 — item restores log the ACTUAL capped delta: HP at
    /// MaxHp−1 logs "+1 HP" (not the uncapped heal amount) and ends at
    /// MaxHp; TP at MaxTp−1 logs "+1 TP" (not RestoreTp) and ends at
    /// MaxTp; full-HP / full-TP uses still log the zero-delta tokens
    /// ("+0 HP" / "+0 TP") and still consume the item.
    /// </summary>
    private static void CappedRestoresLogActualDeltas()
    {
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 1, hit: 0);
        Combatant ally = MakeCombatant("p2", "Ally", true, agi: 12, hp: 100, maxHp: 100);

        ConsumableEffect herb = ConsumableEffects.Find("minor_healing_herb")!;
        Combatant nearlyFullHp = MakeCombatant("p1", "Hero", true, agi: 20, hp: 99, maxHp: 100);
        BattleSession hpSession = new(new BattleRequest(
            35, [nearlyFullHp, ally], [enemy], Items: [new InventoryItem("minor_healing_herb", 1)]));
        hpSession.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "minor_healing_herb"));
        Checks.Equal(100, hpSession.FinalState[0].Hp, "item HP at MaxHp-1 ends at MaxHp");
        int hpDelta = Math.Min(100, 99 + herb.HealAmount(100)) - 99;
        Checks.True(hpSession.DrainNewEntries()[0].Detail.EndsWith($"+{hpDelta} HP", StringComparison.Ordinal),
            "item HP at MaxHp-1 logs the actual delta, not the uncapped heal amount");
        Checks.Equal(0, hpSession.RemainingItems.Count, "the near-cap HP heal still consumes the herb");

        ConsumableEffect salve = ConsumableEffects.Find("warming_salve")!;
        Combatant nearlyFullTp = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100, tp: 19, maxTp: 20);
        BattleSession tpSession = new(new BattleRequest(
            37, [nearlyFullTp, ally], [enemy], Items: [new InventoryItem("warming_salve", 1)]));
        tpSession.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "warming_salve"));
        Checks.Equal(20, tpSession.FinalState[0].Tp, "item TP at MaxTp-1 ends at MaxTp");
        int tpDelta = Math.Min(20, 19 + salve.RestoreTp) - 19;
        Checks.True(tpSession.DrainNewEntries()[0].Detail.EndsWith($"+{tpDelta} TP", StringComparison.Ordinal),
            "item TP at MaxTp-1 logs the actual delta, not the uncapped RestoreTp");
        Checks.Equal(0, tpSession.RemainingItems.Count, "the near-cap TP restore still consumes the salve");

        Combatant fullHp = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100);
        BattleSession fullHpSession = new(new BattleRequest(
            39, [fullHp, ally], [enemy], Items: [new InventoryItem("minor_healing_herb", 1)]));
        fullHpSession.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "minor_healing_herb"));
        Checks.Equal(100, fullHpSession.FinalState[0].Hp, "full-HP item heal leaves HP at MaxHp");
        Checks.True(fullHpSession.DrainNewEntries()[0].Detail.EndsWith("+0 HP", StringComparison.Ordinal),
            "full-HP item heal logs the zero-delta token (+0 HP)");
        Checks.Equal(0, fullHpSession.RemainingItems.Count, "full-HP item heal still consumes the herb");

        Combatant fullTp = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100, tp: 20, maxTp: 20);
        BattleSession fullTpSession = new(new BattleRequest(
            41, [fullTp, ally], [enemy], Items: [new InventoryItem("warming_salve", 1)]));
        fullTpSession.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "warming_salve"));
        Checks.Equal(20, fullTpSession.FinalState[0].Tp, "full-TP item restore leaves TP at MaxTp");
        Checks.True(fullTpSession.DrainNewEntries()[0].Detail.EndsWith("+0 TP", StringComparison.Ordinal),
            "full-TP item restore logs the zero-delta token (+0 TP)");
        Checks.Equal(0, fullTpSession.RemainingItems.Count, "full-TP item restore still consumes the salve");
    }

    /// <summary>
    /// Selective cures: fire_remedy removes Burn only (leaving Curse
    /// intact), warming_salve removes Freeze only (leaving Curse intact);
    /// each reports "cured {Status}" and still applies its other effect.
    /// </summary>
    private static void StatusCuresAreSelective()
    {
        Combatant hero = MakeCombatant("p1", "Hero", true, agi: 20, hp: 50, maxHp: 100, tp: 5, maxTp: 20);
        Combatant ally = MakeCombatant("p2", "Ally", true, agi: 12, hp: 100, maxHp: 100);
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 1, hit: 0);

        BattleSession burnSession = new(new BattleRequest(
            41, [hero, ally], [enemy], Items: [new InventoryItem("fire_remedy", 1)]));
        InjectStatus(burnSession, 0, StatusEffectKind.Burn, 3);
        InjectStatus(burnSession, 0, StatusEffectKind.Curse, 3);
        Checks.Equal(2, burnSession.StatusesOf("p1").Count, "burn + curse are active before the remedy");

        burnSession.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "fire_remedy"));

        IReadOnlyList<ActiveStatus> afterBurn = burnSession.StatusesOf("p1");
        Checks.True(!afterBurn.Any(s => s.Kind == StatusEffectKind.Burn), "fire_remedy cures Burn");
        Checks.True(afterBurn.Any(s => s.Kind == StatusEffectKind.Curse), "fire_remedy leaves Curse intact");
        ConsumableEffect fireEffect = ConsumableEffects.Find("fire_remedy")!;
        Checks.Equal(Math.Min(100, 50 + fireEffect.HealAmount(100)), burnSession.FinalState[0].Hp,
            "fire_remedy also applies its heal");
        string burnDetail = burnSession.DrainNewEntries()[0].Detail;
        Checks.True(burnDetail.Contains("cured Burn", StringComparison.Ordinal),
            "the log names the cured status");
        Checks.True(burnDetail.Contains($"+{fireEffect.HealAmount(100)} HP", StringComparison.Ordinal),
            "the log keeps the heal token");

        Combatant frozen = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100, tp: 2, maxTp: 20);
        Combatant ally2 = MakeCombatant("p2", "Ally", true, agi: 12, hp: 100, maxHp: 100);
        BattleSession freezeSession = new(new BattleRequest(
            43, [frozen, ally2], [enemy], Items: [new InventoryItem("warming_salve", 1)]));
        InjectStatus(freezeSession, 0, StatusEffectKind.Freeze, 1);
        InjectStatus(freezeSession, 0, StatusEffectKind.Curse, 3);
        freezeSession.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "warming_salve"));
        IReadOnlyList<ActiveStatus> afterFreeze = freezeSession.StatusesOf("p1");
        Checks.True(!afterFreeze.Any(s => s.Kind == StatusEffectKind.Freeze), "warming_salve cures Freeze");
        Checks.True(afterFreeze.Any(s => s.Kind == StatusEffectKind.Curse), "warming_salve leaves Curse intact");
        Checks.Equal(2 + ConsumableEffects.Find("warming_salve")!.RestoreTp, freezeSession.FinalState[0].Tp,
            "warming_salve still restores TP");
        string freezeDetail = freezeSession.DrainNewEntries()[0].Detail;
        Checks.True(freezeDetail.Contains("cured Freeze", StringComparison.Ordinal),
            "the log names the cured Freeze");
    }

    /// <summary>
    /// Chalk of Warding grants guard state: the target takes ×0.5 incoming
    /// damage until its next turn start. Compares two identical battles
    /// (same seed; the other item is a full-HP fire_remedy that draws no
    /// RNG and changes nothing) so the enemy's attack roll is identical.
    /// </summary>
    private static void GuardFromItemHalvesIncomingDamage()
    {
        Combatant hero = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100, atk: 10, def: 4);
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 20, hit: 100);

        (int guardedLoss, int plainLoss, bool guardLogged) = Probe(seed =>
        {
            BattleSession ward = new(new BattleRequest(
                seed, [hero], [enemy], Items: [new InventoryItem("chalk_of_warding", 1)]));
            ward.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "chalk_of_warding"));

            BattleSession plain = new(new BattleRequest(
                seed, [hero], [enemy], Items: [new InventoryItem("fire_remedy", 1)]));
            plain.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "fire_remedy"));

            int wardHp = ward.FinalState[0].Hp;
            int plainHp = plain.FinalState[0].Hp;
            bool logged = ward.DrainNewEntries().Any(e => e.Detail.Contains("guarded", StringComparison.Ordinal));
            return (guardedLoss: 100 - wardHp, plainLoss: 100 - plainHp, guardedLogged: logged);
        }, r => r.plainLoss > 0, "an enemy hit to compare guarded vs unguarded damage");

        Checks.True(guardLogged, "chalk_of_warding logs 'guarded'");
        Checks.Equal(plainLoss, 2 * guardedLoss,
            "guarded incoming damage is exactly half the unguarded damage (even raw hit)");
    }

    /// <summary>
    /// Ally targeting: an explicit living ally TargetId heals that ally (not
    /// the actor); a null TargetId targets the acting actor itself.
    /// </summary>
    private static void AllyTargetingAndSelfFallback()
    {
        Combatant actor = MakeCombatant("p1", "Hero", true, agi: 20, hp: 50, maxHp: 100);
        Combatant woundedAlly = MakeCombatant("p2", "Ally", true, agi: 12, hp: 20, maxHp: 100);
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 1, hit: 0);
        ConsumableEffect herb = ConsumableEffects.Find("minor_healing_herb")!;
        int heal = herb.HealAmount(100);

        BattleSession ally = new(new BattleRequest(
            51, [actor, woundedAlly], [enemy], Items: [new InventoryItem("minor_healing_herb", 1)]));
        ally.Submit(new BattleAction(BattleActionKind.Item, "p2", ItemId: "minor_healing_herb"));
        Checks.Equal(50, ally.FinalState[0].Hp, "the item user is untouched when another ally is targeted");
        Checks.Equal(20 + heal, ally.FinalState[1].Hp, "the named ally receives the heal");
        Checks.True(ally.DrainNewEntries()[0].Detail.Contains("on Ally:", StringComparison.Ordinal),
            "the log names the ally target");
        Checks.Equal("p2", ally.CurrentActor?.Id, "the next party actor is prompted");

        Combatant selfUser = MakeCombatant("p1", "Hero", true, agi: 20, hp: 50, maxHp: 100);
        BattleSession self = new(new BattleRequest(
            51, [selfUser, woundedAlly], [enemy], Items: [new InventoryItem("minor_healing_herb", 1)]));
        self.Submit(new BattleAction(BattleActionKind.Item, null, ItemId: "minor_healing_herb"));
        Checks.Equal(50 + heal, self.FinalState[0].Hp, "a null TargetId targets the actor itself");
        Checks.Equal(20, self.FinalState[1].Hp, "the other ally is untouched");
        Checks.True(self.DrainNewEntries()[0].Detail.Contains("on Hero:", StringComparison.Ordinal),
            "the log names the item user as the target");
    }

    /// <summary>
    /// Validation guardrails: null / unknown / non-consumable item ids throw
    /// ArgumentException naming the id; zero stock throws
    /// InvalidOperationException; dead, enemy and unknown target ids throw
    /// ArgumentException; every rejected submission leaves the paused turn,
    /// the stock and the log untouched.
    /// </summary>
    private static void InvalidTargetsAndItemsLeaveTheTurnIntact()
    {
        Combatant hero = MakeCombatant("p1", "Hero", true, agi: 20, hp: 50, maxHp: 100);
        Combatant fallen = MakeCombatant("p2", "Fallen", true, agi: 12, hp: 0, maxHp: 100);
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 1, hit: 0);

        BattleSession session = new(new BattleRequest(
            61, [hero, fallen], [enemy],
            Items:
            [
                new InventoryItem("minor_healing_herb", 1),
                new InventoryItem("training_sword", 1),
                new InventoryItem("bone_dust", 1),
            ]));

        void Rejected<TException>(BattleAction action, string expectedFragment, string what)
            where TException : Exception
        {
            Exception? caught = CatchExact<TException>(
                () => session.Submit(action));
            Checks.NotNull(caught, $"{what}: throws {typeof(TException).Name}");
            if (caught is not null)
            {
                Checks.True(caught.Message.Contains(expectedFragment, StringComparison.Ordinal),
                    $"{what}: message names '{expectedFragment}' (got: {caught.Message})");
            }

            Checks.True(session.AwaitingPlayerInput, $"{what}: the paused turn stays intact");
            Checks.Equal("p1", session.CurrentActor?.Id, $"{what}: the same actor is still prompted");
            Checks.Equal("minor_healing_herb:1,training_sword:1,bone_dust:1",
                FormatItems(session.RemainingItems), $"{what}: the stock is untouched");
            Checks.Equal(0, session.ConsumedItems.Count, $"{what}: nothing is consumed");
            Checks.Equal(0, session.DrainNewEntries().Count, $"{what}: no log entry is emitted");
        }

        Rejected<ArgumentException>(
            new BattleAction(BattleActionKind.Item, "p1", ItemId: null), "<null>",
            "null ItemId");
        Rejected<ArgumentException>(
            new BattleAction(BattleActionKind.Item, "p1", ItemId: "no_such_item"), "no_such_item",
            "unknown ItemId");
        Rejected<ArgumentException>(
            new BattleAction(BattleActionKind.Item, "p1", ItemId: "training_sword"), "training_sword",
            "non-consumable equipment");
        Rejected<ArgumentException>(
            new BattleAction(BattleActionKind.Item, "p1", ItemId: "bone_dust"), "bone_dust",
            "non-consumable treasure");
        Rejected<InvalidOperationException>(
            new BattleAction(BattleActionKind.Item, "p1", ItemId: "potion_minor_heal"), "potion_minor_heal",
            "valid consumable with zero stock");
        Rejected<ArgumentException>(
            new BattleAction(BattleActionKind.Item, "p2", ItemId: "minor_healing_herb"), "p2",
            "fallen ally target");
        Rejected<ArgumentException>(
            new BattleAction(BattleActionKind.Item, "e1", ItemId: "minor_healing_herb"), "e1",
            "enemy target");
        Rejected<ArgumentException>(
            new BattleAction(BattleActionKind.Item, "ghost", ItemId: "minor_healing_herb"), "ghost",
            "unknown target id");

        // No Items at all (null request stock) behaves like zero stock.
        BattleSession empty = new(new BattleRequest(61, [hero], [enemy]));
        Exception? noneCaught = CatchExact<InvalidOperationException>(
            () => empty.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "minor_healing_herb")));
        Checks.NotNull(noneCaught, "null stock rejects an item use");
        Checks.True(empty.AwaitingPlayerInput, "null stock leaves the turn intact");
        Checks.Equal(0, empty.RemainingItems.Count, "null stock exposes no items");
    }

    /// <summary>
    /// The last unit consumes cleanly, then the same session's next item use
    /// for that id throws InvalidOperationException (stock is now zero)
    /// without consuming the new turn.
    /// </summary>
    private static void LastItemThenEmptyStock()
    {
        Combatant first = MakeCombatant("p1", "Hero", true, agi: 20, hp: 50, maxHp: 100);
        Combatant second = MakeCombatant("p2", "Ally", true, agi: 12, hp: 50, maxHp: 100);
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 1, hit: 0);

        BattleSession session = new(new BattleRequest(
            71, [first, second], [enemy], Items: [new InventoryItem("minor_healing_herb", 1)]));
        session.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "minor_healing_herb"));

        Checks.Equal(0, session.RemainingItems.Count, "the last unit is consumed");
        Checks.Equal("minor_healing_herb:1", FormatItems(session.ConsumedItems), "the consumed delta records one unit");
        Checks.Equal("p2", session.CurrentActor?.Id, "the second actor is prompted");

        Exception? caught = CatchExact<InvalidOperationException>(
            () => session.Submit(new BattleAction(BattleActionKind.Item, "p2", ItemId: "minor_healing_herb")));
        Checks.NotNull(caught, "using the item again after the last unit throws");
        Checks.Equal("p2", session.CurrentActor?.Id, "the rejected use leaves the second actor awaiting input");
        Checks.Equal(50, session.FinalState[1].Hp, "the rejected use changes no HP");
        Checks.Equal("minor_healing_herb:1", FormatItems(session.ConsumedItems), "the consumed delta is unchanged");
    }

    /// <summary>
    /// Item resolution draws no RNG: with the same seed, two battles whose
    /// first player action uses different zero-RNG items (full-HP herb vs
    /// full-HP fire_remedy, both capped) produce byte-identical enemy attack
    /// log entries (same hit/crit/damage rolls).
    /// </summary>
    private static void ItemUseDrawsNoRng()
    {
        Combatant hero = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100, atk: 10, def: 2);
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 20, hit: 70);

        BattleSession herb = new(new BattleRequest(
            81, [hero], [enemy], Items: [new InventoryItem("minor_healing_herb", 1)]));
        herb.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "minor_healing_herb"));
        IReadOnlyList<BattleLogEntry> herbLog = herb.DrainNewEntries();

        BattleSession remedy = new(new BattleRequest(
            81, [hero], [enemy], Items: [new InventoryItem("fire_remedy", 1)]));
        remedy.Submit(new BattleAction(BattleActionKind.Item, "p1", ItemId: "fire_remedy"));
        IReadOnlyList<BattleLogEntry> remedyLog = remedy.DrainNewEntries();

        Checks.Equal(2, herbLog.Count, "herb battle: item line + enemy attack line");
        Checks.Equal(2, remedyLog.Count, "remedy battle: item line + enemy attack line");
        Checks.Equal("Item", herbLog[0].Action, "first line is the item use");
        Checks.Equal(herbLog[1], remedyLog[1],
            "the enemy attack line is identical — item use drew no RNG from the shared stream");
    }

    /// <summary>
    /// Simulate ↔ BattleSession parity with a scripted mixed Item/Attack
    /// sequence, determinism across repeated runs, the aggregated consumed
    /// delta order (first-use order), and the remaining-stock snapshot.
    /// </summary>
    private static void SimulateAndSessionParityWithItems()
    {
        Combatant hero = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100, atk: 20, def: 5, hit: 100);
        Combatant enemy = MakeCombatant("e1", "Foe", false, agi: 5, hp: 60, atk: 5, hit: 60);
        InventoryItem[] items =
        [
            new("potion_minor_heal", 2),
            new("minor_healing_herb", 1),
            new("chalk_of_warding", 1),
        ];

        BattleAction[] script =
        [
            new(BattleActionKind.Item, "p1", ItemId: "potion_minor_heal"),
            new(BattleActionKind.Item, "p1", ItemId: "minor_healing_herb"),
            new(BattleActionKind.Item, "p1", ItemId: "chalk_of_warding"),
        ];

        static BattleAction Next(BattleContext context, BattleAction[] script, ref int index)
        {
            if (index < script.Length)
            {
                return script[index++];
            }

            return new BattleAction(BattleActionKind.Attack, context.LivingEnemies[0].Id);
        }

        BattleResult Expected(long seed)
        {
            int index = 0;
            return CombatEngine.Simulate(
                new BattleRequest(seed, [hero], [enemy], MaxRounds: 20, Items: items),
                context => Next(context, script, ref index));
        }

        BattleResult simulated = Expected(91);
        BattleResult simulatedAgain = Expected(91);
        Checks.Equal(JsonSerializer.Serialize(simulated), JsonSerializer.Serialize(simulatedAgain),
            "Simulate with items is deterministic (byte-identical result)");
        Checks.Equal(BattleOutcome.Victory, simulated.Outcome, "the scripted hero wins");
        Checks.Equal("potion_minor_heal:1,minor_healing_herb:1,chalk_of_warding:1",
            FormatItems(simulated.ConsumedItems!), "consumed delta aggregates first-use order");

        BattleSession session = new(new BattleRequest(91, [hero], [enemy], MaxRounds: 20, Items: items));
        int scriptIndex = 0;
        while (session.Outcome is null)
        {
            Checks.True(session.AwaitingPlayerInput, "the session always awaits a player actor while running");
            BattleAction next = scriptIndex < script.Length
                ? script[scriptIndex++]
                : new BattleAction(BattleActionKind.Attack, enemy.Id);
            session.Submit(next);
            session.DrainNewEntries();
        }

        BattleResult fromSession = new(
            session.Outcome!.Value, session.Round, [], session.FinalState, session.ConsumedItems);
        // Log drained incrementally above; compare the fields that matter for
        // parity (final state and consumed delta) plus outcome/rounds.
        Checks.Equal(simulated.Outcome, fromSession.Outcome, "session outcome matches Simulate");
        Checks.Equal(simulated.Rounds, fromSession.Rounds, "session rounds match Simulate");
        Checks.Equal(JsonSerializer.Serialize(simulated.FinalState), JsonSerializer.Serialize(fromSession.FinalState),
            "session FinalState matches Simulate");
        Checks.Equal(FormatItems(simulated.ConsumedItems!), FormatItems(fromSession.ConsumedItems!),
            "session consumed delta matches Simulate");
        Checks.Equal("potion_minor_heal:1", FormatItems(session.RemainingItems),
            "the one unused potion remains in the session stock");

        // An all-Attack battle with no item stock keeps the legacy null delta.
        BattleResult plain = CombatEngine.Simulate(
            new BattleRequest(91, [hero], [enemy], MaxRounds: 20),
            _ => new BattleAction(BattleActionKind.Attack, "e1"));
        Checks.True(plain.ConsumedItems is null, "a battle without item use reports a null consumed delta");
    }

    /// <summary>
    /// <see cref="CombatFlow.ResolveOutcome"/> applies the consumed-item
    /// delta on every outcome before rewards/penalty: victory subtracts
    /// consumed then adds rewards, fled subtracts consumed with no other
    /// inventory change, defeat subtracts consumed then spends the 10% TPK
    /// gold penalty. The input stock is never mutated.
    /// </summary>
    private static void ResolveOutcomeSubtractsConsumedItemsOnEveryOutcome()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));
            PartyFile party = repo.ReadParty(summary.Id);

            InventoryFile custom = new(100, 0,
            [
                new InventoryItem("potion_minor_heal", 2),
                new InventoryItem("minor_healing_herb", 1),
                new InventoryItem("training_sword", 1),
            ]);

            // ---- Victory: consume potion + herb, then rewards apply ----
            repo.WriteInventory(summary.Id, custom);
            BattleResult victory = HandBuiltResult(
                BattleOutcome.Victory, party, hp: 5, tp: 2,
                [new InventoryItem("potion_minor_heal", 1), new InventoryItem("minor_healing_herb", 1)]);
            const long rewardSeed = 777;
            CombatFlowResult resolvedVictory = CombatFlow.ResolveOutcome(
                repo, summary.Id, ThemeId, 3, victory, rewardSeed);
            BattleRewards rewards = CombatRewards.ForVictory(ThemeId, 3, new SeededRng(rewardSeed));
            InventoryFile expectedVictory = InventoryOps.RemoveItem(custom, "potion_minor_heal", 1);
            expectedVictory = InventoryOps.RemoveItem(expectedVictory, "minor_healing_herb", 1);
            expectedVictory = InventoryOps.ApplyRewards(expectedVictory, rewards.Gold, rewards.Shards, rewards.Items);
            CheckSameInventory(expectedVictory, resolvedVictory.Inventory,
                "victory: consumed items removed before rewards are applied");
            CheckSameInventory(expectedVictory, repo.ReadInventory(summary.Id),
                "victory: persisted inventory matches the resolved inventory");

            // ---- Fled: consume potion only, gold and shards untouched ----
            repo.WriteInventory(summary.Id, custom);
            BattleResult fled = HandBuiltResult(
                BattleOutcome.Fled, party, hp: 7, tp: 3,
                [new InventoryItem("potion_minor_heal", 1)]);
            CombatFlowResult resolvedFled = CombatFlow.ResolveOutcome(
                repo, summary.Id, ThemeId, 3, fled, rewardSeed);
            InventoryFile expectedFled = InventoryOps.RemoveItem(custom, "potion_minor_heal", 1);
            CheckSameInventory(expectedFled, resolvedFled.Inventory,
                "fled: consumed item removed, no rewards or penalty");
            Checks.Equal(0, resolvedFled.GoldPenalty, "fled: no penalty");
            Checks.True(resolvedFled.Rewards is null, "fled: no rewards");
            Checks.Equal(100, resolvedFled.Inventory.Gold, "fled: gold unchanged");
            Checks.Equal(7, resolvedFled.Party.Active[0].Hp, "fled: pools overlaid from FinalState");

            // ---- Defeat: consume herb, then spend the 10% TPK penalty ----
            repo.WriteInventory(summary.Id, custom);
            BattleResult defeat = HandBuiltResult(
                BattleOutcome.Defeat, party, hp: 0, tp: 0,
                [new InventoryItem("minor_healing_herb", 1)]);
            CombatFlowResult resolvedDefeat = CombatFlow.ResolveOutcome(
                repo, summary.Id, ThemeId, 3, defeat, rewardSeed);
            InventoryFile expectedDefeat = InventoryOps.RemoveItem(custom, "minor_healing_herb", 1);
            int penalty = CombatRewards.TpkPenaltyGold(custom.Gold);
            expectedDefeat = InventoryOps.SpendGold(expectedDefeat, penalty);
            Checks.Equal(penalty, resolvedDefeat.GoldPenalty, "defeat: TPK penalty is the 10% rule");
            CheckSameInventory(expectedDefeat, resolvedDefeat.Inventory,
                "defeat: consumed item removed before the gold penalty");
            CheckSameInventory(expectedDefeat, repo.ReadInventory(summary.Id),
                "defeat: persisted inventory matches the resolved inventory");
            Checks.Equal(0, resolvedDefeat.Party.Active[0].Hp, "defeat: fallen member persists Hp 0");

            // The caller's custom inventory record and its list were never mutated.
            Checks.Equal(2, custom.Items.First(i => i.ItemId == "potion_minor_heal").Qty,
                "the caller's inventory record is untouched");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Helpers ----

    /// <summary>Builds a hand-built combatant fixture with independent current/max pools.</summary>
    private static Combatant MakeCombatant(
        string id,
        string name,
        bool isPlayer,
        int agi = 10,
        int hp = 100,
        int maxHp = 100,
        int tp = 0,
        int maxTp = 10,
        int atk = 10,
        int def = 0,
        int hit = 50,
        int eva = 0,
        int crt = 0) => new(
        Id: id,
        Name: name,
        IsPlayer: isPlayer,
        IsBoss: false,
        Hp: hp,
        Tp: tp,
        MaxHp: maxHp,
        MaxTp: maxTp,
        Agi: agi,
        Atk: atk,
        Def: def,
        MDef: 0,
        Hit: hit,
        Eva: eva,
        Crt: crt,
        Resistances: CharacterResistances.None);

    /// <summary>Formats item stacks as "id:qty,id:qty" for compact assertions.</summary>
    private static string FormatItems(IReadOnlyList<InventoryItem> items) =>
        string.Join(",", items.Select(i => $"{i.ItemId}:{i.Qty}"));

    /// <summary>Directly seeds a battle status into a session's engine-internal status list (reflection).</summary>
    private static void InjectStatus(BattleSession session, int slot, StatusEffectKind kind, int turns)
    {
        FieldInfo field = typeof(BattleSession).GetField(
            "_statuses", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("BattleSession._statuses field not found.");
        var statuses = (List<ActiveStatus>[])field.GetValue(session)!;
        statuses[slot].Add(new ActiveStatus(kind, turns));
    }

    /// <summary>Scans seeds 1..50 for the first qualifying probe result (the T3.2 Probe idiom).</summary>
    private static T Probe<T>(Func<long, T> probe, Func<T, bool> qualifies, string what)
    {
        for (long seed = 1; seed <= 50; seed++)
        {
            T result = probe(seed);
            if (qualifies(result))
            {
                return result;
            }
        }

        throw new InvalidOperationException($"No seed within 1..50 qualified: {what}");
    }

    /// <summary>Runs an action, returning the thrown exception when it matches exactly, else null.</summary>
    private static Exception? CatchExact<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return null;
        }
        catch (Exception ex) when (ex.GetType() == typeof(TException))
        {
            return ex;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Hand-builds a BattleResult for a direct ResolveOutcome call.</summary>
    private static BattleResult HandBuiltResult(
        BattleOutcome outcome, PartyFile party, int hp, int tp, IReadOnlyList<InventoryItem>? consumed)
    {
        var finalState = new List<Combatant>(party.Active.Count);
        foreach (Character member in party.Active)
        {
            finalState.Add(Combatant.FromCharacter(member) with { Hp = hp, Tp = tp });
        }

        return new BattleResult(outcome, 1, [], finalState, consumed);
    }

    /// <summary>Asserts two inventories are equal (gold, shards, stack order + quantities).</summary>
    private static void CheckSameInventory(InventoryFile expected, InventoryFile actual, string what)
    {
        Checks.Equal(expected.Gold, actual.Gold, $"{what}: gold");
        Checks.Equal(expected.AmberShards, actual.AmberShards, $"{what}: amber shards");
        Checks.Equal(FormatItems(expected.Items), FormatItems(actual.Items), $"{what}: items");
    }

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-items-" + Guid.NewGuid().ToString("N"));

    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
