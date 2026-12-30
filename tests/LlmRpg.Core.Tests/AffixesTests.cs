using System.Text.RegularExpressions;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Tests;

/// <summary>
/// M7 T1.5 suite — the §15.9 affix engine (D6 reconciliation: M7 owns
/// the full system; T1.5 = the Core engine): the twelve-affix table is
/// pinned EXACTLY (ids/names/kinds/Visual-column descriptors — the
/// production contract, the T1.1 AllArtKeys precedent) with the effect
/// shapes and magnitude BOUNDS (D7 tunables — never magic outputs); the
/// seeded roll is deterministic (same campaign seed + spawn index →
/// same stack) with a distinct seed per index/campaign; the normal carry
/// rate stays ≈25% within tolerance over a large sample while the
/// elite/boss bias stays ≥ it; stacking is bounded at two DISTINCT
/// affixes (normal spawns never stack); the theme weighting favors
/// matching themes (Infernal on ember, Glacial on frost, Radiant/Umbral
/// on crypt — strict statistical bounds) and keeps every row reachable
/// (the Tempest generic-fallback choice); the stat/resistance transform
/// applies the declared deltas to the inputs' shape (percent bonuses
/// sum across the stack, resistances land on the affix's own axis, the
/// input is never mutated); the bonus-loot helper is deterministic and
/// monotonic in the affix count; and the presentation data carries the
/// name prefix, chip label and the §15.9 article handling ("An Infernal
/// Goblin emerges!" vs "A Vicious Goblin emerges!").
/// </summary>
public static class AffixesTests
{
    /// <summary>The manifest contract's snake_case stem rule (MonsterArtMapTests).</summary>
    private static readonly Regex SnakeStemPattern = new("^[a-z0-9]+(?:_[a-z0-9]+)*$");

    /// <summary>The fixed campaign seed of the statistical samples (reproducibility).</summary>
    private const long SampleCampaignSeed = 20261224L;

    /// <summary>The large-sample size of the rate/weighting assertions (the pin's ≥2000 floor).</summary>
    private const int SampleRolls = 4000;

    public static void Run()
    {
        TablePinsTheProductionContract();
        RollIsDeterministic();
        CarryRatesStayWithinBounds();
        EliteAndBossBiasAboveNormal();
        StackingStaysBoundedAndDistinct();
        ThemeWeightingFavorsMatchingThemes();
        TempestIsReachableOnEveryV1Theme();
        StatAndResistanceTransformsArePure();
        BonusLootIsDeterministicAndMonotonic();
        PresentationDataIsComplete();
        InvalidInputsThrowNamingThem();
    }

    /// <summary>
    /// (a) The §15.9 table is the production contract: exactly twelve
    /// rows, the pinned id/name/kind sequences in table order, the
    /// Visual-column descriptors VERBATIM, unique snake_case ids, the
    /// chip label = the affix name, and Find round-tripping every id.
    /// </summary>
    private static void TablePinsTheProductionContract()
    {
        Checks.Equal(12, Affixes.All.Count, "the §15.9 table carries exactly twelve rows");

        string[] expectedIds =
        [
            "infernal", "glacial", "tempest", "radiant", "umbral",
            "vicious", "armored", "brute", "swift",
            "enraged", "venomous", "cursed",
        ];
        string[] expectedNames =
        [
            "Infernal", "Glacial", "Tempest", "Radiant", "Umbral",
            "Vicious", "Armored", "Brute", "Swift",
            "Enraged", "Venomous", "Cursed",
        ];
        AffixKind[] expectedKinds =
        [
            AffixKind.Elemental, AffixKind.Elemental, AffixKind.Elemental,
            AffixKind.Elemental, AffixKind.Elemental,
            AffixKind.Physical, AffixKind.Physical, AffixKind.Physical, AffixKind.Physical,
            AffixKind.Behavioral, AffixKind.Behavioral, AffixKind.Behavioral,
        ];
        string[] expectedDescriptors =
        [
            "Ember tint, flame particles",
            "Frost tint, snow particles",
            "Spark particles, crackle",
            "Glow, halo",
            "Shadow tint",
            "Red aura",
            "Metallic sheen",
            "Enlarged sprite",
            "Motion blur",
            "Pulsing red aura",
            "Green tint, drips",
            "Dark runes",
        ];

        for (int i = 0; i < expectedIds.Length; i++)
        {
            AffixDef affix = Affixes.All[i];
            Checks.Equal(expectedIds[i], affix.Id, $"row {i}: the id is pinned");
            Checks.Equal(expectedNames[i], affix.Name, $"row {i}: the display name is pinned");
            Checks.Equal(expectedKinds[i], affix.Kind, $"row {i}: the kind is pinned");
            Checks.Equal(expectedDescriptors[i], affix.Visual.Descriptor,
                $"row {i}: the §15.9 Visual-column descriptor is pinned verbatim");
            Checks.Equal(affix.Name, affix.Visual.StatusChipLabel,
                $"row {i}: the status chip label is the affix name (§15.9 status chip)");
            Checks.True(SnakeStemPattern.IsMatch(affix.Id), $"row {i}: '{affix.Id}' is snake_case");
            Checks.True(char.IsUpper(affix.Name[0]), $"row {i}: '{affix.Id}' has a capitalized display name");
        }

        Checks.Equal(12, Affixes.All.Select(a => a.Id).Distinct(StringComparer.Ordinal).Count(),
            "the twelve ids are unique");

        // Find round-trips every id; null/unknown ids return null (the
        // CombatAbilities.Find idiom).
        foreach (AffixDef affix in Affixes.All)
        {
            Checks.Equal(affix.Id, Affixes.Find(affix.Id)?.Id, $"Find('{affix.Id}') round-trips");
        }

        Checks.True(Affixes.Find(null) is null, "Find(null) returns null");
        Checks.True(Affixes.Find("no_such_affix") is null, "Find(unknown id) returns null");

        EffectShapesMatchTheTable();
        VisualPayloadsCarryCues();
    }

    /// <summary>
    /// (a, cont.) The per-row EFFECT SHAPES — the §15.9 Effect column as
    /// structure (which axis, which hook, which stat fields), with the
    /// numeric magnitudes asserted as BOUNDS only (D7 tunables — the
    /// house convention never pins magic outputs).
    /// </summary>
    private static void EffectShapesMatchTheTable()
    {
        // Elemental rows: the element axis, the resistance on the affix's
        // OWN axis, the on-hit hook (where the row carries one) and the
        // vs-undead bonus (Radiant only).
        CheckElementalRow("infernal", "fire", StatusEffectKind.Burn, undeadBonus: false);
        CheckElementalRow("glacial", "ice", StatusEffectKind.Freeze, undeadBonus: false);
        CheckElementalRow("tempest", "volt", StatusEffectKind.Stun, undeadBonus: false);
        CheckElementalRow("radiant", "holy", hook: null, undeadBonus: true);
        CheckElementalRow("umbral", "dark", hook: null, undeadBonus: false);

        // Physical rows: flat stat modifiers only — no element, no
        // resistance, no status hooks, no enrage.
        CheckNoElementalEffects(Row("vicious"), "the 'vicious' row");
        Checks.Between(Row("vicious").Stats.AtkPercent, 1, 100, "the 'vicious' row: +ATK percent");
        Checks.Between(Row("vicious").Stats.CrtPoints, 1, 50, "the 'vicious' row: +CRT points");
        Checks.Equal(0, Row("vicious").Stats.HpPercent, "the 'vicious' row: no Hp delta");
        Checks.Equal(0, Row("vicious").Stats.DefPercent, "the 'vicious' row: no Def delta");
        Checks.Equal(0, Row("vicious").Stats.EvaPoints, "the 'vicious' row: no Eva delta");
        Checks.Equal(0, Row("vicious").Stats.AgiPoints, "the 'vicious' row: no Agi delta");
        Checks.Equal(0, Row("vicious").StatusHooks.Count, "the 'vicious' row: no status hooks");
        Checks.True(Row("vicious").Enrage is null, "the 'vicious' row: no enrage hook");
        Checks.Equal(0, Row("vicious").DamageReductionPercent, "the 'vicious' row: no damage reduction");
        Checks.True(!Row("vicious").FirstStrike, "the 'vicious' row: no first strike");
        Checks.Equal(0, Row("vicious").UndeadBonusPercent, "the 'vicious' row: no vs-undead bonus");

        CheckNoElementalEffects(Row("armored"), "the 'armored' row");
        Checks.Between(Row("armored").Stats.DefPercent, 1, 100, "the 'armored' row: +DEF percent");
        Checks.Between(Row("armored").DamageReductionPercent, 1, 100, "the 'armored' row: damage reduction");
        Checks.Equal(0, Row("armored").Stats.AtkPercent, "the 'armored' row: no Atk delta");
        Checks.Equal(0, Row("armored").Stats.HpPercent, "the 'armored' row: no Hp delta");
        Checks.Equal(0, Row("armored").StatusHooks.Count, "the 'armored' row: no status hooks");
        Checks.True(!Row("armored").FirstStrike, "the 'armored' row: no first strike");

        CheckNoElementalEffects(Row("brute"), "the 'brute' row");
        Checks.Between(Row("brute").Stats.HpPercent, 1, 100, "the 'brute' row: +HP percent");
        Checks.Between(Row("brute").Stats.AtkPercent, 1, 100, "the 'brute' row: +melee damage percent");
        Checks.True(Row("brute").Visual.Enlarged, "the 'brute' row: the enlarged-sprite hint");
        Checks.Equal(0, Row("brute").Stats.DefPercent, "the 'brute' row: no Def delta");
        Checks.Equal(0, Row("brute").StatusHooks.Count, "the 'brute' row: no status hooks");
        Checks.True(!Row("brute").FirstStrike, "the 'brute' row: no first strike");

        CheckNoElementalEffects(Row("swift"), "the 'swift' row");
        Checks.Between(Row("swift").Stats.EvaPoints, 1, 50, "the 'swift' row: +EVA points");
        Checks.Between(Row("swift").Stats.AgiPoints, 1, 50, "the 'swift' row: +Agi points (earlier initiative)");
        Checks.True(Row("swift").FirstStrike, "the 'swift' row: first strike");
        Checks.Equal(0, Row("swift").Stats.HpPercent, "the 'swift' row: no Hp delta");
        Checks.Equal(0, Row("swift").StatusHooks.Count, "the 'swift' row: no status hooks");

        // Behavioral rows: battle-scoped hooks / the conditional Enraged
        // buff — NO unconditional stat deltas (the buffs are T2.4's job).
        CheckNoElementalEffects(Row("enraged"), "the 'enraged' row");
        Checks.Equal(new AffixStatBonus(0, 0, 0, 0, 0, 0), Row("enraged").Stats,
            "the 'enraged' row: no unconditional stat deltas");
        Checks.NotNull(Row("enraged").Enrage, "the 'enraged' row: the enrage hook");
        AffixEnrageHook enrage = Row("enraged").Enrage!;
        Checks.Between(enrage.HpThreshold, 0.01, 0.99, "the 'enraged' hook: the threshold is a fraction in (0, 1)");
        Checks.Between(enrage.AtkPercent, 1, 100, "the 'enraged' hook: the damage bonus");
        Checks.Between(enrage.AgiPoints, 1, 50, "the 'enraged' hook: the speed bonus");
        Checks.Equal(0, Row("enraged").StatusHooks.Count, "the 'enraged' row: no status hooks");
        Checks.Equal(0, Row("enraged").DamageReductionPercent, "the 'enraged' row: no damage reduction");
        Checks.True(!Row("enraged").FirstStrike, "the 'enraged' row: no first strike");

        CheckNoElementalEffects(Row("venomous"), "the 'venomous' row");
        Checks.Equal(new AffixStatBonus(0, 0, 0, 0, 0, 0), Row("venomous").Stats,
            "the 'venomous' row: no unconditional stat deltas");
        Checks.Equal(1, Row("venomous").StatusHooks.Count, "the 'venomous' row: one on-hit hook");
        Checks.Equal(StatusEffectKind.Poison, Row("venomous").StatusHooks[0].Status,
            "the 'venomous' hook: Poison (the battle-scoped vocabulary)");
        Checks.Between(Row("venomous").StatusHooks[0].BaseChance, 0.01, 1.0,
            "the 'venomous' hook: the chance lies in (0, 1]");
        Checks.True(Row("venomous").Enrage is null, "the 'venomous' row: no enrage hook");

        CheckNoElementalEffects(Row("cursed"), "the 'cursed' row");
        Checks.Equal(new AffixStatBonus(0, 0, 0, 0, 0, 0), Row("cursed").Stats,
            "the 'cursed' row: no unconditional stat deltas");
        Checks.Equal(1, Row("cursed").StatusHooks.Count, "the 'cursed' row: one on-hit hook");
        Checks.Equal(StatusEffectKind.Curse, Row("cursed").StatusHooks[0].Status,
            "the 'cursed' hook: Curse (battle-scoped — persistent curses stay deferred)");
        Checks.Between(Row("cursed").StatusHooks[0].BaseChance, 0.01, 1.0,
            "the 'cursed' hook: the chance lies in (0, 1]");
        Checks.True(Row("cursed").Enrage is null, "the 'cursed' row: no enrage hook");
    }

    /// <summary>
    /// One Elemental row: the element axis, the resistance on the affix's
    /// OWN axis (the CharacterResistances vocabulary), the positive
    /// bounds on the magnitudes, the optional on-hit hook (the
    /// battle-scoped StatusEffectKind + a chance in (0, 1]) and the
    /// optional vs-undead bonus (Radiant only).
    /// </summary>
    private static void CheckElementalRow(string id, string element, StatusEffectKind? hook, bool undeadBonus)
    {
        AffixDef affix = Row(id);
        string at = $"the '{id}' row";

        Checks.Equal(element, affix.BonusDamageElement, $"{at}: the damage bonus axis is '{element}'");
        Checks.Equal(element, affix.ResistanceAxis, $"{at}: the resistance lands on the affix's OWN axis");
        Checks.Between(affix.BonusDamagePercent, 1, 100, $"{at}: the elemental damage bonus is a positive percent");
        Checks.Between(affix.ResistanceMagnitude, 1, 100, $"{at}: the resistance magnitude is positive");
        Checks.Equal(new AffixStatBonus(0, 0, 0, 0, 0, 0), affix.Stats, $"{at}: no unconditional stat deltas");
        Checks.True(affix.Enrage is null, $"{at}: no enrage hook");
        Checks.Equal(0, affix.DamageReductionPercent, $"{at}: no damage reduction");
        Checks.True(!affix.FirstStrike, $"{at}: no first strike");

        if (undeadBonus)
        {
            Checks.Between(affix.UndeadBonusPercent, 1, 100, $"{at}: the vs-undead bonus is positive");
        }
        else
        {
            Checks.Equal(0, affix.UndeadBonusPercent, $"{at}: no vs-undead bonus");
        }

        Checks.Equal(hook is null ? 0 : 1, affix.StatusHooks.Count, $"{at}: the on-hit hook count");
        if (hook is not null)
        {
            AffixStatusHook statusHook = affix.StatusHooks[0];
            Checks.Equal(hook, statusHook.Status, $"{at}: the on-hit hook carries {hook}");
            Checks.Between(statusHook.BaseChance, 0.01, 1.0, $"{at}: the hook chance lies in (0, 1]");
        }
    }

    /// <summary>The physical/behavioral rows carry no elemental effects at all.</summary>
    private static void CheckNoElementalEffects(AffixDef affix, string at)
    {
        Checks.True(affix.BonusDamageElement is null, $"{at}: no elemental damage bonus");
        Checks.Equal(0, affix.BonusDamagePercent, $"{at}: no elemental damage percent");
        Checks.True(affix.ResistanceAxis is null, $"{at}: no resistance axis");
        Checks.Equal(0, affix.ResistanceMagnitude, $"{at}: no resistance magnitude");
    }

    /// <summary>
    /// (a, cont.) Every row's Visual payload carries at least one cue
    /// (tint/particle/aura/enlarged — the §15.9 Visual column is never
    /// empty) and the enlarged hint is brute-only.
    /// </summary>
    private static void VisualPayloadsCarryCues()
    {
        foreach (AffixDef affix in Affixes.All)
        {
            bool hasCue = affix.Visual.Tint.Length > 0
                || affix.Visual.Particle.Length > 0
                || affix.Visual.Aura.Length > 0
                || affix.Visual.Enlarged;
            Checks.True(hasCue, $"the '{affix.Id}' row: the Visual column carries at least one cue");
            Checks.Equal(affix.Id == "brute", affix.Visual.Enlarged,
                $"the '{affix.Id}' row: the enlarged hint is brute-only");
        }
    }

    /// <summary>The table row with the id, or a loud failure (the map must cover the contract).</summary>
    private static AffixDef Row(string id) =>
        Affixes.Find(id) ?? throw new InvalidOperationException($"The '{id}' row is missing from Affixes.All.");

    /// <summary>
    /// (b) Roll determinism: the same seed inputs (campaign seed + spawn
    /// index + theme + spawn class) yield the same stack across repeated
    /// calls — for every spawn class and over a large index sample; and
    /// RollSeed is deterministic, distinct per spawn index (fixed
    /// campaign seed) and distinct per campaign seed (fixed index).
    /// </summary>
    private static void RollIsDeterministic()
    {
        foreach (AffixSpawnClass spawnClass in Enum.GetValues<AffixSpawnClass>())
        {
            IReadOnlyList<AffixDef> first = Affixes.Roll("ember", SampleCampaignSeed, 7, spawnClass);
            for (int repeat = 0; repeat < 3; repeat++)
            {
                CheckSameStack(first, Affixes.Roll("ember", SampleCampaignSeed, 7, spawnClass),
                    $"Roll is deterministic for {spawnClass} (same seed inputs → same stack)");
            }
        }

        CheckSameStack(
            Affixes.Roll("crypt", SampleCampaignSeed, 7, AffixSpawnClass.Normal),
            Affixes.Roll("crypt", SampleCampaignSeed, 7, AffixSpawnClass.Normal),
            "Roll is deterministic on crypt");

        // A large index sample: every elite roll repeats identically.
        for (int i = 0; i < 300; i++)
        {
            CheckSameStack(
                Affixes.Roll("frost", SampleCampaignSeed, i, AffixSpawnClass.Elite),
                Affixes.Roll("frost", SampleCampaignSeed, i, AffixSpawnClass.Elite),
                $"elite roll {i} is deterministic");
        }

        // RollSeed: deterministic + the bijection distinctness.
        long seed = Affixes.RollSeed(SampleCampaignSeed, 3);
        Checks.Equal(seed, Affixes.RollSeed(SampleCampaignSeed, 3), "RollSeed is deterministic");

        var indexSeeds = new HashSet<long>();
        for (int i = 0; i < 200; i++)
        {
            indexSeeds.Add(Affixes.RollSeed(SampleCampaignSeed, i));
        }

        Checks.Equal(200, indexSeeds.Count, "RollSeed is distinct per spawn index (fixed campaign seed)");

        var campaignSeeds = new HashSet<long>();
        for (int i = 0; i < 200; i++)
        {
            campaignSeeds.Add(Affixes.RollSeed(SampleCampaignSeed + i, 5));
        }

        Checks.Equal(200, campaignSeeds.Count, "RollSeed is distinct per campaign seed (fixed spawn index)");
    }

    /// <summary>
    /// (c) Rate bounds: the normal carry rate stays ≈25% within a
    /// tolerance over the large sample (bounds, never exact counts —
    /// the D7 convention) and every carried roll carries table affixes.
    /// </summary>
    private static void CarryRatesStayWithinBounds()
    {
        var rolls = RollMany("crypt", AffixSpawnClass.Normal, SampleRolls);
        int carried = rolls.Count(r => r.Count > 0);
        double rate = (double)carried / SampleRolls;

        Checks.Between(rate, 0.15, 0.35,
            $"the normal carry rate stays ≈25% (got {rate:F3} over {SampleRolls} rolls)");

        foreach (IReadOnlyList<AffixDef> roll in rolls)
        {
            Checks.True(roll.Count <= 1, "a normal spawn carries at most ONE affix");
            foreach (AffixDef affix in roll)
            {
                Checks.NotNull(Affixes.Find(affix.Id), $"the carried '{affix.Id}' is a table affix");
            }
        }
    }

    /// <summary>
    /// (c, cont.) The elite/boss bias: both carry rates stay ≥ the normal
    /// rate over the sample (the §15.9 "Elites and the final boss are
    /// more likely to carry one" invariant).
    /// </summary>
    private static void EliteAndBossBiasAboveNormal()
    {
        double normalRate = CarryRate("crypt", AffixSpawnClass.Normal, SampleRolls);
        double eliteRate = CarryRate("crypt", AffixSpawnClass.Elite, SampleRolls);
        double bossRate = CarryRate("crypt", AffixSpawnClass.Boss, SampleRolls);

        Checks.True(eliteRate >= normalRate,
            $"the elite carry bias ≥ the normal rate (elite {eliteRate:F3} vs normal {normalRate:F3})");
        Checks.True(bossRate >= normalRate,
            $"the boss carry bias ≥ the normal rate (boss {bossRate:F3} vs normal {normalRate:F3})");
        Checks.Between(eliteRate, 0.35, 0.65, $"the elite carry rate stays ≈50% (got {eliteRate:F3})");
        Checks.Between(bossRate, 0.60, 0.90, $"the boss carry rate stays ≈75% (got {bossRate:F3})");
    }

    /// <summary>
    /// (d) Stacking: normal spawns NEVER stack (≤ 1); elite/boss spawns
    /// stack at most TWO DISTINCT affixes and stacking actually occurs
    /// over the sample (the "rare elite/boss spawns may stack two"
    /// behavior).
    /// </summary>
    private static void StackingStaysBoundedAndDistinct()
    {
        var normal = RollMany("ember", AffixSpawnClass.Normal, 2000);
        Checks.True(normal.All(r => r.Count <= 1), "normal spawns carry at most ONE affix (never stack)");

        foreach (AffixSpawnClass spawnClass in new[] { AffixSpawnClass.Elite, AffixSpawnClass.Boss })
        {
            var rolls = RollMany("frost", spawnClass, 2000);
            Checks.True(rolls.All(r => r.Count <= 2), $"{spawnClass} spawns stack at most TWO affixes");

            int stacked = 0;
            foreach (IReadOnlyList<AffixDef> roll in rolls)
            {
                if (roll.Count == 2)
                {
                    stacked++;
                    Checks.True(roll[0].Id != roll[1].Id,
                        $"{spawnClass} stack: the two affixes are distinct within the stack");
                }
            }

            Checks.True(stacked > 0, $"{spawnClass} spawns stack two affixes sometimes over the sample");
        }
    }

    /// <summary>Rolls <paramref name="rolls"/> spawns at consecutive indices of the fixed campaign seed.</summary>
    private static List<IReadOnlyList<AffixDef>> RollMany(string themeId, AffixSpawnClass spawnClass, int rolls)
    {
        var results = new List<IReadOnlyList<AffixDef>>(rolls);
        for (int i = 0; i < rolls; i++)
        {
            results.Add(Affixes.Roll(themeId, SampleCampaignSeed, i, spawnClass));
        }

        return results;
    }

    /// <summary>The observed carry rate (fraction of rolls carrying ≥ 1 affix) over the sample.</summary>
    private static double CarryRate(string themeId, AffixSpawnClass spawnClass, int rolls)
    {
        var many = RollMany(themeId, spawnClass, rolls);
        return (double)many.Count(r => r.Count > 0) / rolls;
    }

    /// <summary>
    /// Compares two stacks by id at every position (the roll contract is
    /// WHICH affixes in WHICH order — record equality on the rows would
    /// compare the hook lists by reference).
    /// </summary>
    private static void CheckSameStack(IReadOnlyList<AffixDef> expected, IReadOnlyList<AffixDef> actual, string what)
    {
        Checks.Equal(expected.Count, actual.Count, $"{what} — stack size");
        for (int i = 0; i < expected.Count && i < actual.Count; i++)
        {
            Checks.Equal(expected[i].Id, actual[i].Id, $"{what} — position {i}");
        }
    }

    /// <summary>
    /// (e) The theme-favoring invariant (statistical bounds over the
    /// large sample): Infernal is strictly more frequent on ember than
    /// on crypt, Glacial on frost than on crypt, Radiant/Umbral on crypt
    /// than off-theme — and the weighting is a GRADIENT, not a gate:
    /// elemental affixes stay reachable off-theme (the non-zero
    /// off-theme weight).
    /// </summary>
    private static void ThemeWeightingFavorsMatchingThemes()
    {
        var crypt = CarriedOn("crypt", SampleRolls);
        var ember = CarriedOn("ember", SampleRolls);
        var frost = CarriedOn("frost", SampleRolls);

        int infernalEmber = CountOf(ember, "infernal");
        int infernalCrypt = CountOf(crypt, "infernal");
        int infernalFrost = CountOf(frost, "infernal");
        Checks.True(infernalEmber > infernalCrypt,
            $"Infernal is strictly more frequent on ember than on crypt ({infernalEmber} vs {infernalCrypt})");
        Checks.True(infernalEmber > 0, "Infernal occurs on its matching theme (ember)");

        int glacialFrost = CountOf(frost, "glacial");
        int glacialCrypt = CountOf(crypt, "glacial");
        Checks.True(glacialFrost > glacialCrypt,
            $"Glacial is strictly more frequent on frost than on crypt ({glacialFrost} vs {glacialCrypt})");
        Checks.True(glacialFrost > 0, "Glacial occurs on its matching theme (frost)");

        int radiantCrypt = CountOf(crypt, "radiant");
        int radiantEmber = CountOf(ember, "radiant");
        Checks.True(radiantCrypt > radiantEmber,
            $"Radiant favors crypt — the holy_dark hook ({radiantCrypt} vs {radiantEmber})");

        int umbralCrypt = CountOf(crypt, "umbral");
        int umbralFrost = CountOf(frost, "umbral");
        Checks.True(umbralCrypt > umbralFrost,
            $"Umbral favors crypt — the holy_dark hook ({umbralCrypt} vs {umbralFrost})");

        // The gradient, not a gate: off-theme elemental affixes stay reachable.
        Checks.True(infernalCrypt > 0, "Infernal stays reachable off-theme (crypt) — weighting is a gradient, not a gate");
        Checks.True(infernalFrost > 0, "Infernal stays reachable off-theme (frost)");
        Checks.True(glacialCrypt > 0, "Glacial stays reachable off-theme (crypt)");
    }

    /// <summary>
    /// (e, cont.) The documented Tempest choice: generic-fallback
    /// availability — the volt affix stays reachable on EVERY v1 theme
    /// (no v1 theme carries the volt hook; storm is not a v1 theme), so
    /// no table row is dead content in v1.
    /// </summary>
    private static void TempestIsReachableOnEveryV1Theme()
    {
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            var carried = CarriedOn(theme.Id, SampleRolls);
            int tempest = CountOf(carried, "tempest");
            Checks.True(tempest > 0,
                $"Tempest stays reachable on '{theme.Id}' (the generic-fallback choice — {tempest} picks)");
        }
    }

    /// <summary>The carried rolls (≥ 1 affix) of one theme over the sample.</summary>
    private static List<IReadOnlyList<AffixDef>> CarriedOn(string themeId, int rolls) =>
        RollMany(themeId, AffixSpawnClass.Normal, rolls).Where(r => r.Count > 0).ToList();

    /// <summary>The number of picks of one affix id across the carried rolls.</summary>
    private static int CountOf(IEnumerable<IReadOnlyList<AffixDef>> rolls, string affixId) =>
        rolls.Sum(r => r.Count(a => a.Id == affixId));

    /// <summary>
    /// (f) The pure stat/resistance transform: the declared deltas apply
    /// to the inputs' shape (expectations computed from the PUBLIC
    /// declared data — never magic outputs), resistances land on the
    /// affix's OWN axis raw, percent bonuses sum across the stack
    /// (order-independent), the Hp bonus raises both pools, the behavior/
    /// passive descriptors apply NOTHING unconditionally, a NEW instance
    /// is returned and the INPUT is never mutated (value-compare
    /// before/after).
    /// </summary>
    private static void StatAndResistanceTransformsArePure()
    {
        // Fixture: a real band-0 crypt combatant (the MonsterStatsTests
        // fixture idiom — spawns full) + a direct combatant with
        // non-zero resistances (the axis-addition fixture).
        IReadOnlyList<Combatant> party = MonsterStats.ForParty("crypt", "crypt_band0_vermin", 3, 2);
        Combatant baseCombatant = party[0];
        Checks.Equal(baseCombatant.MaxHp, baseCombatant.Hp, "the fixture spawns full (Hp == MaxHp)");

        Combatant fixture = new(
            Id: "fixture",
            Name: "Fixture",
            IsPlayer: false,
            IsBoss: false,
            Hp: 50,
            Tp: 0,
            MaxHp: 50,
            MaxTp: 0,
            Agi: 7,
            Atk: 20,
            Def: 10,
            MDef: 4,
            Hit: 65,
            Eva: 8,
            Crt: 5,
            Resistances: new CharacterResistances(3, 1, 2, 7, 4, 5, 6, 8));

        // Empty stack: the combatant is unchanged (equal value).
        Checks.Equal(baseCombatant, Affixes.Apply(baseCombatant, []),
            "an empty stack leaves the combatant unchanged");

        // Brute: the HP percent raises BOTH pools (spawns full → fully
        // realized) and the melee percent raises Atk — expectations from
        // the declared data, rounded away from zero (the house idiom).
        AffixDef brute = Row("brute");
        Combatant bruted = Affixes.Apply(baseCombatant, [brute]);
        int expectedHpBonus = (int)Math.Round(
            baseCombatant.MaxHp * (double)brute.Stats.HpPercent / 100.0, MidpointRounding.AwayFromZero);
        int expectedAtkBonus = (int)Math.Round(
            baseCombatant.Atk * (double)brute.Stats.AtkPercent / 100.0, MidpointRounding.AwayFromZero);
        Checks.Equal(baseCombatant.MaxHp + expectedHpBonus, bruted.MaxHp, "the brute Hp percent applies (away from zero)");
        Checks.Equal(baseCombatant.Hp + expectedHpBonus, bruted.Hp, "the brute Hp bonus raises the current Hp");
        Checks.Equal(baseCombatant.Atk + expectedAtkBonus, bruted.Atk, "the brute melee percent applies");
        Checks.Equal(baseCombatant.Def, bruted.Def, "the brute leaves Def untouched");
        Checks.Equal(baseCombatant.Crt, bruted.Crt, "the brute leaves Crt untouched");
        Checks.Equal(baseCombatant.Resistances, bruted.Resistances, "the brute leaves resistances untouched");
        Checks.True(!ReferenceEquals(baseCombatant, bruted), "Apply returns a NEW instance (pure transform)");

        // Vicious: the Atk percent + the flat Crt points; the rest untouched.
        AffixDef vicious = Row("vicious");
        Combatant vicioused = Affixes.Apply(baseCombatant, [vicious]);
        Checks.Equal(baseCombatant.Atk + (int)Math.Round(
            baseCombatant.Atk * (double)vicious.Stats.AtkPercent / 100.0, MidpointRounding.AwayFromZero),
            vicioused.Atk, "the vicious Atk percent applies");
        Checks.Equal(baseCombatant.Crt + vicious.Stats.CrtPoints, vicioused.Crt, "the vicious flat Crt points apply");
        Checks.Equal(baseCombatant.MaxHp, vicioused.MaxHp, "the vicious leaves MaxHp untouched");
        Checks.Equal(baseCombatant.Eva, vicioused.Eva, "the vicious leaves Eva untouched");

        // Swift: the flat Eva/Agi points; the first-strike descriptor
        // ships unapplied (T2.4 consumes it).
        AffixDef swift = Row("swift");
        Combatant swifted = Affixes.Apply(baseCombatant, [swift]);
        Checks.Equal(baseCombatant.Eva + swift.Stats.EvaPoints, swifted.Eva, "the swift Eva points apply");
        Checks.Equal(baseCombatant.Agi + swift.Stats.AgiPoints, swifted.Agi, "the swift Agi points apply (initiative nudge)");
        Checks.True(swift.FirstStrike, "the swift first-strike descriptor ships (T2.4 consumes it)");

        // Armored: the Def percent; the reduction descriptor ships unapplied.
        AffixDef armored = Row("armored");
        Combatant armoredd = Affixes.Apply(baseCombatant, [armored]);
        Checks.Equal(baseCombatant.Def + (int)Math.Round(
            baseCombatant.Def * (double)armored.Stats.DefPercent / 100.0, MidpointRounding.AwayFromZero),
            armoredd.Def, "the armored Def percent applies");
        Checks.Between(armored.DamageReductionPercent, 1, 100,
            "the armored reduction descriptor ships (T2.4 consumes it)");

        // Infernal: the resistance lands RAW on the OWN axis; the stats
        // untouched (the +fire dmg descriptor is T2.4's); the fire-axis
        // interpretation is pinned (the spec-artifact note).
        AffixDef infernal = Row("infernal");
        Combatant infernaled = Affixes.Apply(fixture, [infernal]);
        Checks.Equal(fixture.Resistances.Fire + infernal.ResistanceMagnitude, infernaled.Resistances.Fire,
            "the infernal fire resistance adds on the fire axis");
        Checks.Equal(fixture.Resistances.Ice, infernaled.Resistances.Ice, "the infernal leaves Ice untouched");
        Checks.Equal(fixture.Resistances.Volt, infernaled.Resistances.Volt, "the infernal leaves Volt untouched");
        Checks.Equal(fixture.Atk, infernaled.Atk, "the infernal leaves Atk untouched (the +fire dmg descriptor is T2.4)");
        Checks.Equal("fire", infernal.BonusDamageElement,
            "the infernal damage bonus axis is fire (the §15.9 spec-artifact interpretation)");

        // Stacking: percent bonuses SUM across the stack before
        // application — order-independent.
        Combatant stacked = Affixes.Apply(baseCombatant, [vicious, brute]);
        int combinedAtkPercent = vicious.Stats.AtkPercent + brute.Stats.AtkPercent;
        Checks.Equal(baseCombatant.Atk + (int)Math.Round(
            baseCombatant.Atk * (double)combinedAtkPercent / 100.0, MidpointRounding.AwayFromZero),
            stacked.Atk, "the stack's Atk percents sum before application");
        Checks.Equal(baseCombatant.MaxHp + expectedHpBonus, stacked.MaxHp,
            "the stack's Hp bonus is the brute's alone (vicious carries no Hp delta)");

        Combatant reversed = Affixes.Apply(baseCombatant, [brute, vicious]);
        Checks.Equal(stacked.Atk, reversed.Atk, "the stack application is order-independent (Atk)");
        Checks.Equal(stacked.MaxHp, reversed.MaxHp, "the stack application is order-independent (MaxHp)");

        // Resistance stacking: infernal + umbral land on their own axes.
        AffixDef umbral = Row("umbral");
        Combatant dualRes = Affixes.Apply(fixture, [infernal, umbral]);
        Checks.Equal(fixture.Resistances.Fire + infernal.ResistanceMagnitude, dualRes.Resistances.Fire,
            "the dual stack adds infernal on fire");
        Checks.Equal(fixture.Resistances.Dark + umbral.ResistanceMagnitude, dualRes.Resistances.Dark,
            "the dual stack adds umbral on dark");
        Checks.Equal(fixture.Resistances.Holy, dualRes.Resistances.Holy, "the dual stack leaves Holy untouched");

        // The INPUT is never mutated (value-compare before/after — the
        // records are immutable, the pin demands the compare).
        Combatant fixtureSnapshot = fixture;
        CharacterResistances resistancesBefore = fixture.Resistances;
        _ = Affixes.Apply(fixture, [brute, infernal, vicious]);
        Checks.Equal(fixtureSnapshot, fixture, "the input combatant is never mutated");
        Checks.Equal(resistancesBefore, fixture.Resistances, "the input resistances are never mutated");

        // The behavioral rows apply NOTHING unconditionally (the hooks
        // and the Enraged buff are T2.4 descriptors).
        Checks.Equal(baseCombatant, Affixes.Apply(baseCombatant, [Row("enraged")]),
            "the enraged row applies no unconditional stats (the conditional buff is a descriptor)");
        Checks.Equal(baseCombatant, Affixes.Apply(baseCombatant, [Row("venomous")]),
            "the venomous row applies no unconditional stats");
        Checks.Equal(baseCombatant, Affixes.Apply(baseCombatant, [Row("cursed")]),
            "the cursed row applies no unconditional stats");
    }

    /// <summary>
    /// (g) The bonus-loot helper: deterministic (same stream state +
    /// affix count → equal roll), monotonic in the affix count
    /// (component-wise, per seed — more affixes → bonus loot ≥), zero
    /// affixes roll nothing AND draw no RNG, both channels fire over the
    /// sample, and the fields stay non-negative.
    /// </summary>
    private static void BonusLootIsDeterministicAndMonotonic()
    {
        BonusLootRoll first = Affixes.RollBonusLoot(new SeededRng(4242), 2);
        for (int repeat = 0; repeat < 3; repeat++)
        {
            Checks.Equal(first, Affixes.RollBonusLoot(new SeededRng(4242), 2),
                "RollBonusLoot is deterministic (same seed + same affix count)");
        }

        bool anyItems = false;
        bool anyShards = false;
        for (int seed = 0; seed < 200; seed++)
        {
            BonusLootRoll one = Affixes.RollBonusLoot(new SeededRng(seed), 1);
            BonusLootRoll two = Affixes.RollBonusLoot(new SeededRng(seed), 2);
            BonusLootRoll three = Affixes.RollBonusLoot(new SeededRng(seed), 3);

            Checks.True(one.ExtraItemCount >= 0 && two.ExtraItemCount >= 0 && three.ExtraItemCount >= 0,
                $"the extra-item count is non-negative (seed {seed})");
            Checks.True(one.BonusShards >= 0 && two.BonusShards >= 0 && three.BonusShards >= 0,
                $"the shard bonus is non-negative (seed {seed})");
            Checks.True(one.ExtraItemCount <= two.ExtraItemCount && two.ExtraItemCount <= three.ExtraItemCount,
                $"the extra-item count is monotonic in the affix count (seed {seed})");
            Checks.True(one.BonusShards <= two.BonusShards && two.BonusShards <= three.BonusShards,
                $"the shard bonus is monotonic in the affix count (seed {seed})");

            anyItems |= two.ExtraItemCount > 0;
            anyShards |= two.BonusShards > 0;
        }

        Checks.True(anyItems, "the extra-item channel fires over the sample");
        Checks.True(anyShards, "the shard channel fires over the sample");

        // Zero affixes: no bonus loot (§15.9 gates it on carrying an
        // affix) AND no RNG draws — the stream stays untouched.
        SeededRng untouched = new(SampleCampaignSeed);
        BonusLootRoll zero = Affixes.RollBonusLoot(untouched, 0);
        Checks.Equal(0, zero.ExtraItemCount, "zero affixes roll no extra items");
        Checks.Equal(0, zero.BonusShards, "zero affixes roll no shards");
        SeededRng fresh = new(SampleCampaignSeed);
        Checks.Equal(fresh.NextDouble(), untouched.NextDouble(),
            "the zero-affix roll draws no RNG (the stream is untouched)");
    }

    /// <summary>
    /// (h) The presentation data: the name prefix is non-empty for all
    /// twelve (§15.9 "Affix (prefix)"), the status-chip label is the
    /// affix name, the battle-log line carries the §15.9 example shape
    /// with the article handling ("An Infernal Goblin emerges!" —
    /// vowel-initial; "A Vicious Goblin emerges!" — consonant-initial;
    /// "An Armored …" stays grammatical), and ArticleFor agrees across
    /// the whole table.
    /// </summary>
    private static void PresentationDataIsComplete()
    {
        foreach (AffixDef affix in Affixes.All)
        {
            Checks.True(affix.Name.Length > 0, $"the '{affix.Id}' name prefix is non-empty");
            Checks.True(affix.Visual.StatusChipLabel.Length > 0, $"the '{affix.Id}' chip label is non-empty");
            Checks.Equal(affix.Name, affix.Visual.StatusChipLabel,
                $"the '{affix.Id}' chip label is the affix name (§15.9 status chip)");
        }

        Checks.Equal("An Infernal Goblin emerges!", Affixes.BattleLogLine(Row("infernal"), "Goblin"),
            "the §15.9 example line (vowel-initial affix takes 'An')");
        Checks.Equal("A Vicious Goblin emerges!", Affixes.BattleLogLine(Row("vicious"), "Goblin"),
            "the consonant-initial line takes 'A'");
        Checks.Equal("An Armored Goblin emerges!", Affixes.BattleLogLine(Row("armored"), "Goblin"),
            "'An' before a vowel-LETTER-initial name stays grammatical");
        Checks.Equal("An Enraged Skeleton emerges!", Affixes.BattleLogLine(Row("enraged"), "Skeleton"),
            "the vowel-initial Enraged line");
        Checks.Equal("An Umbral Wraith emerges!", Affixes.BattleLogLine(Row("umbral"), "Wraith"),
            "the vowel-initial Umbral line");
        Checks.Equal("A Brute Orc emerges!", Affixes.BattleLogLine(Row("brute"), "Orc"),
            "the consonant-initial Brute line");

        // The vowel-initial set of the table is pinned (the article rule
        // is the letter rule — a/e/i/o/u, case-insensitive; "An Armored
        // …" stays grammatical, as the BattleLogLine check above pins).
        string[] vowelInitial = ["infernal", "armored", "umbral", "enraged"];
        foreach (AffixDef affix in Affixes.All)
        {
            string expected = vowelInitial.Contains(affix.Id) ? "An" : "A";
            Checks.Equal(expected, Affixes.ArticleFor(affix.Name), $"ArticleFor('{affix.Name}')");
        }
    }

    /// <summary>
    /// The error cases: unknown theme / negative spawn index / unknown
    /// spawn class on Roll; null combatant / null stack / null element /
    /// unknown resistance axis on Apply; null stream / negative count on
    /// RollBonusLoot; null affix / empty monster name on BattleLogLine;
    /// empty name on ArticleFor — each naming the offending value (the
    /// house guard idiom).
    /// </summary>
    private static void InvalidInputsThrowNamingThem()
    {
        Checks.True(ThrowsNaming<KeyNotFoundException>(
            () => Affixes.Roll("no_such_theme", SampleCampaignSeed, 0, AffixSpawnClass.Normal), "no_such_theme"),
            "Roll: unknown theme id throws KeyNotFoundException naming it");
        Checks.True(ThrowsNaming<ArgumentOutOfRangeException>(
            () => Affixes.Roll("crypt", SampleCampaignSeed, -1, AffixSpawnClass.Normal), "spawnIndex"),
            "Roll: negative spawn index throws naming it");
        Checks.True(ThrowsNaming<ArgumentOutOfRangeException>(
            () => Affixes.Roll("crypt", SampleCampaignSeed, 0, (AffixSpawnClass)99), "spawnClass"),
            "Roll: unknown spawn class throws naming it");

        Combatant fixture = new(
            Id: "fixture", Name: "Fixture", IsPlayer: false, IsBoss: false,
            Hp: 50, Tp: 0, MaxHp: 50, MaxTp: 0,
            Agi: 7, Atk: 20, Def: 10, MDef: 4, Hit: 65, Eva: 8, Crt: 5,
            Resistances: CharacterResistances.None);

        Checks.True(Throws<ArgumentNullException>(
            () => Affixes.Apply(null!, [])),
            "Apply: null combatant throws ArgumentNullException");
        Checks.True(Throws<ArgumentNullException>(
            () => Affixes.Apply(fixture, null!)),
            "Apply: null stack throws ArgumentNullException");
        Checks.True(Throws<ArgumentNullException>(
            () => Affixes.Apply(fixture, [null!])),
            "Apply: null stack element throws ArgumentNullException");

        // An unknown resistance axis throws naming it (the eight §8.3
        // axes are the vocabulary — the MonsterStats.HookResistances idiom).
        AffixDef synthetic = new(
            Id: "synthetic",
            Name: "Synthetic",
            Kind: AffixKind.Elemental,
            Stats: new AffixStatBonus(0, 0, 0, 0, 0, 0),
            BonusDamageElement: "lightning",
            BonusDamagePercent: 10,
            ResistanceAxis: "lightning",
            ResistanceMagnitude: 5,
            StatusHooks: [],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData("test descriptor", "", "", "", "Synthetic", false));
        Checks.True(ThrowsNaming<ArgumentException>(
            () => Affixes.Apply(fixture, [synthetic]), "lightning"),
            "Apply: unknown resistance axis throws ArgumentException naming it");

        Checks.True(ThrowsNaming<ArgumentNullException>(
            () => Affixes.RollBonusLoot(null!, 1), "rng"),
            "RollBonusLoot: null stream throws ArgumentNullException");
        Checks.True(ThrowsNaming<ArgumentOutOfRangeException>(
            () => Affixes.RollBonusLoot(new SeededRng(1), -1), "affixCount"),
            "RollBonusLoot: negative affix count throws naming it");

        Checks.True(Throws<ArgumentNullException>(
            () => Affixes.BattleLogLine(null!, "Goblin")),
            "BattleLogLine: null affix throws ArgumentNullException");
        Checks.True(ThrowsNaming<ArgumentException>(
            () => Affixes.BattleLogLine(Row("infernal"), ""), "monsterName"),
            "BattleLogLine: empty monster name throws naming it");
        Checks.True(ThrowsNaming<ArgumentException>(
            () => Affixes.ArticleFor(""), "affixName"),
            "ArticleFor: empty name throws naming it");
    }

    /// <summary>True when <paramref name="action"/> throws <typeparamref name="TException"/> (the CatalogTests pattern).</summary>
    private static bool Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }

    /// <summary>
    /// True when <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message carries <paramref name="fragment"/> (the
    /// BattleSessionTests pattern — the errors must name the offending
    /// value).
    /// </summary>
    private static bool ThrowsNaming<TException>(Action action, string fragment) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException ex)
        {
            return ex.Message.Contains(fragment, StringComparison.Ordinal);
        }
    }
}
