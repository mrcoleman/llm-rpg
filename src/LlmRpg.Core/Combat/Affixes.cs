using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Combat;

// Deterministic, seeded rolls (campaign seed + spawn index). Percent bonuses sum before application; Apply never mutates its input. Tempest uses the off-theme elemental weight (no v1 storm hook); Infernal is on the fire axis.

/// <summary>The kind of an affix (spec §15.9 table): Elemental rows favor their matching dungeon theme (the ThemeCatalog elemental-hook mapping), Physical rows are flat stat modifiers and Behavioral rows carry on-hit status hooks / the conditional Enraged buff — the generic kinds §15.9 keeps "always available" on every theme.</summary>
public enum AffixKind
{
    /// <summary>Elemental damage bonus + own-axis resistance + an on-hit status hook or conditional bonus.</summary>
    Elemental,

    /// <summary>Physical stat modifiers (no element, no resistances).</summary>
    Physical,

    /// <summary>Behavioral hooks (battle-scoped statuses / the Enraged buff).</summary>
    Behavioral,
}

/// <summary>The spawn class of an affix roll (spec §15.9 "Most base spawns are unmodified; ~25% (tunable) carry one affix. Elites and the final boss are more likely"): Affixes.Roll carries Normal spawns at the base rate (never stacking), and Elite/Boss spawns at the higher bias with the stack chance (two DISTINCT affixes at most).</summary>
public enum AffixSpawnClass
{
    /// <summary>A base spawn — the ~25% base carry rate, at most ONE affix.</summary>
    Normal,

    /// <summary>An elite spawn — the higher carry bias, may stack two.</summary>
    Elite,

    /// <summary>The final boss — the carry bias, may stack two (engine-rolled per §15.9).</summary>
    Boss,
}

/// <summary>The UNCONDITIONAL stat effects of an affix (applied by Affixes.Apply at battle prep; every field 0 = no effect). Hp/Atk/Def are PERCENT bonuses of the base stat (the level-scaled stats — the MonsterStats boss-bonus idiom, rounded away from zero); Crt/Eva/Agi are FLAT points (the flat per-band stats — the band-constant idiom).</summary>
public record AffixStatBonus(int HpPercent, int AtkPercent, int DefPercent, int CrtPoints, int EvaPoints, int AgiPoints);

/// <summary>One on-hit status hook of an affix (docs/design/combat.md §3/§8 battle-scoped vocabulary — the hook is a DESCRIPTOR: Affixes.Apply does not apply statuses; the CombatEngine wiring consumes it): when the affixed combatant lands a hit, the target takes Status at BaseChance (the chance BEFORE the target's axis resistance — the StatusEffects.ApplicationChance mitigation applies at wiring time, per the §3 application rule).</summary>
public record AffixStatusHook(StatusEffectKind Status, double BaseChance);

/// <summary>The Enraged conditional self-buff (spec §15.9 "Enrages below 50% HP (+dmg/speed)") — a DESCRIPTOR only: while the bearer's Hp is below HpThreshold of its MaxHp, the CombatEngine wiring adds AtkPercent percent to its Atk and AgiPoints flat Agi points (the threshold is the spec-pinned half-HP mark, tunable in the constants block).</summary>
public record AffixEnrageHook(double HpThreshold, int AtkPercent, int AgiPoints);

/// <summary>The presentation data of one affix (spec §15.9 Visual column + the presentation rules; Core ships strings/flags only, no MonoGame types — the Game side maps them to Colors/particles/auries). Descriptor is the §15.9 Visual-column text VERBATIM (the production contract); the tint/particle/aura cues are the structured breakdown ("" = the row carries no cue on that channel); StatusChipLabel is the target-strip/boss-banner chip text (§15.9 — the affix's name); Enlarged is the sprite-scale hint (Brute's "Enlarged sprite").</summary>
public record AffixVisualData(
    string Descriptor,
    string Tint,
    string Particle,
    string Aura,
    string StatusChipLabel,
    bool Enlarged);

/// <summary>One row of the §15.9 affix table — the production contract (pinned exactly by AffixesTests). The numeric magnitudes are D7 tunables from the ONE constants block in Affixes (the suite asserts bounds, never magic outputs); the id/name/kind/effect-shape/visual data ARE the contract.</summary>
public record AffixDef(
    string Id,
    string Name,
    AffixKind Kind,
    AffixStatBonus Stats,
    string? BonusDamageElement,
    int BonusDamagePercent,
    string? ResistanceAxis,
    int ResistanceMagnitude,
    IReadOnlyList<AffixStatusHook> StatusHooks,
    AffixEnrageHook? Enrage,
    int DamageReductionPercent,
    bool FirstStrike,
    int UndeadBonusPercent,
    AffixVisualData Visual);

/// <summary>The bonus-loot roll of one affixed spawn (spec §15.9 "Affixed spawns roll bonus loot (risk/reward)") — the payout descriptor Affixes.RollBonusLoot computes from the caller's stream; the actual payout wiring (theme-pool item picks, AmberShards via InventoryOps) lives on the caller side. Both fields are ≥ 0 and monotonic in the affix count (more affixes → bonus loot ≥).</summary>
public record BonusLootRoll(int ExtraItemCount, int BonusShards);

/// <summary>The §15.9 affix engine (spec §15.9, D6 — see the file header): the twelve-affix production table (All), the seeded roll (RollSeed + Roll — campaign seed + spawn index, theme weighting, elite/boss bias, stacking), the pure stat/ resistance transform (Apply), the bonus-loot roll helper (RollBonusLoot) and the battle-log presentation helper (BattleLogLine/ArticleFor).</summary>
public static class Affixes
{

    private const double NormalCarryChance = 0.25;
    private const double EliteCarryChance = 0.50;
    private const double BossCarryChance = 0.75;

    private const double StackProbability = 0.25;
    private const int MaxStackCount = 2;

    private const double GenericWeight = 1.0;
    private const double MatchingThemeWeight = 4.0;
    private const double OffThemeElementalWeight = 0.25;

    // Elemental effect magnitudes: the +element damage bonus percent
    private const int ElementalBonusDamagePercent = 15;
    private const int ElementalResistanceMagnitude = 10;
    private const int UndeadBonusPercent = 25;

    private const double InfernalBurnChance = 1.0;
    private const double GlacialFreezeChance = 0.25;
    private const double TempestStunChance = 0.25;
    private const double VenomousPoisonChance = 1.0;
    private const double CursedCurseChance = 1.0;

    private const int ViciousAtkPercent = 20;
    private const int ViciousCrtPoints = 10;
    private const int ArmoredDefPercent = 25;
    private const int ArmoredDamageReductionPercent = 15;
    private const int BruteHpPercent = 40;
    private const int BruteAtkPercent = 15;
    private const int SwiftEvaPoints = 8;
    private const int SwiftAgiPoints = 3;

    private const double EnrageHpThreshold = 0.5;
    private const int EnrageAtkPercent = 25;
    private const int EnrageAgiPoints = 3;

    private const int BonusExtraItemBaseMaxExclusive = 3;
    private const int BonusExtraItemsPerAffix = 1;
    private const double BonusShardChancePerAffix = 0.5;
    private const int BonusShardAmount = 5;

    /// <summary>The §15.9 affix table — EXACTLY the twelve rows, in the table order (Infernal, Glacial, Tempest, Radiant, Umbral — Elemental; Vicious, Armored, Brute, Swift — Physical; Enraged, Venomous, Cursed — Behavioral). This IS the production contract (pinned exactly by AffixesTests); the numeric magnitudes come from the tunables block above (D7 — bounds, never magic outputs).</summary>
    public static IReadOnlyList<AffixDef> All { get; } =
    [
        new(
            Id: "infernal",
            Name: "Infernal",
            Kind: AffixKind.Elemental,
            Stats: new AffixStatBonus(0, 0, 0, 0, 0, 0),
            BonusDamageElement: "fire",
            BonusDamagePercent: ElementalBonusDamagePercent,
            ResistanceAxis: "fire",
            ResistanceMagnitude: ElementalResistanceMagnitude,
            StatusHooks: [new AffixStatusHook(StatusEffectKind.Burn, InfernalBurnChance)],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Ember tint, flame particles",
                Tint: "ember",
                Particle: "flame",
                Aura: "",
                StatusChipLabel: "Infernal",
                Enlarged: false)),
        new(
            Id: "glacial",
            Name: "Glacial",
            Kind: AffixKind.Elemental,
            Stats: new AffixStatBonus(0, 0, 0, 0, 0, 0),
            BonusDamageElement: "ice",
            BonusDamagePercent: ElementalBonusDamagePercent,
            ResistanceAxis: "ice",
            ResistanceMagnitude: ElementalResistanceMagnitude,
            StatusHooks: [new AffixStatusHook(StatusEffectKind.Freeze, GlacialFreezeChance)],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Frost tint, snow particles",
                Tint: "frost",
                Particle: "snow",
                Aura: "",
                StatusChipLabel: "Glacial",
                Enlarged: false)),
        new(
            Id: "tempest",
            Name: "Tempest",
            Kind: AffixKind.Elemental,
            Stats: new AffixStatBonus(0, 0, 0, 0, 0, 0),
            BonusDamageElement: "volt",
            BonusDamagePercent: ElementalBonusDamagePercent,
            ResistanceAxis: "volt",
            ResistanceMagnitude: ElementalResistanceMagnitude,
            StatusHooks: [new AffixStatusHook(StatusEffectKind.Stun, TempestStunChance)],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Spark particles, crackle",
                Tint: "",
                Particle: "spark",
                Aura: "crackle",
                StatusChipLabel: "Tempest",
                Enlarged: false)),
        new(
            Id: "radiant",
            Name: "Radiant",
            Kind: AffixKind.Elemental,
            Stats: new AffixStatBonus(0, 0, 0, 0, 0, 0),
            BonusDamageElement: "holy",
            BonusDamagePercent: ElementalBonusDamagePercent,
            ResistanceAxis: "holy",
            ResistanceMagnitude: ElementalResistanceMagnitude,
            StatusHooks: [],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: UndeadBonusPercent,
            Visual: new AffixVisualData(
                Descriptor: "Glow, halo",
                Tint: "",
                Particle: "",
                Aura: "glow, halo",
                StatusChipLabel: "Radiant",
                Enlarged: false)),
        new(
            Id: "umbral",
            Name: "Umbral",
            Kind: AffixKind.Elemental,
            Stats: new AffixStatBonus(0, 0, 0, 0, 0, 0),
            BonusDamageElement: "dark",
            BonusDamagePercent: ElementalBonusDamagePercent,
            ResistanceAxis: "dark",
            ResistanceMagnitude: ElementalResistanceMagnitude,
            StatusHooks: [],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Shadow tint",
                Tint: "shadow",
                Particle: "",
                Aura: "",
                StatusChipLabel: "Umbral",
                Enlarged: false)),
        new(
            Id: "vicious",
            Name: "Vicious",
            Kind: AffixKind.Physical,
            Stats: new AffixStatBonus(0, ViciousAtkPercent, 0, ViciousCrtPoints, 0, 0),
            BonusDamageElement: null,
            BonusDamagePercent: 0,
            ResistanceAxis: null,
            ResistanceMagnitude: 0,
            StatusHooks: [],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Red aura",
                Tint: "",
                Particle: "",
                Aura: "red aura",
                StatusChipLabel: "Vicious",
                Enlarged: false)),
        new(
            Id: "armored",
            Name: "Armored",
            Kind: AffixKind.Physical,
            Stats: new AffixStatBonus(0, 0, ArmoredDefPercent, 0, 0, 0),
            BonusDamageElement: null,
            BonusDamagePercent: 0,
            ResistanceAxis: null,
            ResistanceMagnitude: 0,
            StatusHooks: [],
            Enrage: null,
            DamageReductionPercent: ArmoredDamageReductionPercent,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Metallic sheen",
                Tint: "",
                Particle: "",
                Aura: "metallic sheen",
                StatusChipLabel: "Armored",
                Enlarged: false)),
        new(
            Id: "brute",
            Name: "Brute",
            Kind: AffixKind.Physical,
            Stats: new AffixStatBonus(BruteHpPercent, BruteAtkPercent, 0, 0, 0, 0),
            BonusDamageElement: null,
            BonusDamagePercent: 0,
            ResistanceAxis: null,
            ResistanceMagnitude: 0,
            StatusHooks: [],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Enlarged sprite",
                Tint: "",
                Particle: "",
                Aura: "",
                StatusChipLabel: "Brute",
                Enlarged: true)),
        new(
            Id: "swift",
            Name: "Swift",
            Kind: AffixKind.Physical,
            Stats: new AffixStatBonus(0, 0, 0, 0, SwiftEvaPoints, SwiftAgiPoints),
            BonusDamageElement: null,
            BonusDamagePercent: 0,
            ResistanceAxis: null,
            ResistanceMagnitude: 0,
            StatusHooks: [],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: true,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Motion blur",
                Tint: "",
                Particle: "",
                Aura: "motion blur",
                StatusChipLabel: "Swift",
                Enlarged: false)),
        new(
            Id: "enraged",
            Name: "Enraged",
            Kind: AffixKind.Behavioral,
            Stats: new AffixStatBonus(0, 0, 0, 0, 0, 0),
            BonusDamageElement: null,
            BonusDamagePercent: 0,
            ResistanceAxis: null,
            ResistanceMagnitude: 0,
            StatusHooks: [],
            Enrage: new AffixEnrageHook(EnrageHpThreshold, EnrageAtkPercent, EnrageAgiPoints),
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Pulsing red aura",
                Tint: "",
                Particle: "",
                Aura: "pulsing red aura",
                StatusChipLabel: "Enraged",
                Enlarged: false)),
        new(
            Id: "venomous",
            Name: "Venomous",
            Kind: AffixKind.Behavioral,
            Stats: new AffixStatBonus(0, 0, 0, 0, 0, 0),
            BonusDamageElement: null,
            BonusDamagePercent: 0,
            ResistanceAxis: null,
            ResistanceMagnitude: 0,
            StatusHooks: [new AffixStatusHook(StatusEffectKind.Poison, VenomousPoisonChance)],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Green tint, drips",
                Tint: "green",
                Particle: "",
                Aura: "drips",
                StatusChipLabel: "Venomous",
                Enlarged: false)),
        new(
            Id: "cursed",
            Name: "Cursed",
            Kind: AffixKind.Behavioral,
            Stats: new AffixStatBonus(0, 0, 0, 0, 0, 0),
            BonusDamageElement: null,
            BonusDamagePercent: 0,
            ResistanceAxis: null,
            ResistanceMagnitude: 0,
            StatusHooks: [new AffixStatusHook(StatusEffectKind.Curse, CursedCurseChance)],
            Enrage: null,
            DamageReductionPercent: 0,
            FirstStrike: false,
            UndeadBonusPercent: 0,
            Visual: new AffixVisualData(
                Descriptor: "Dark runes",
                Tint: "",
                Particle: "",
                Aura: "dark runes",
                StatusChipLabel: "Cursed",
                Enlarged: false)),
    ];

    /// <summary>Looks up an affix by its snake_case id (null / unknown ids return null — the CombatAbilities.Find idiom; the callers map them to their documented failures).</summary>
    public static AffixDef? Find(string? id) =>
        id is not null ? All.FirstOrDefault(affix => affix.Id == id) : null;

    /// <summary>Derives the affix roll seed for one spawn: SeededRng.Mix(campaignSeed, spawnIndex) — the DungeonEncounters.BattleSeed Mix idiom (campaign-scoped mix), standalone per §15.9 "seeded RNG (campaign seed + spawn index)". Deterministic and distinct per spawn index for a fixed campaign seed (the SplitMix64 finalizer is a bijection) and distinct per campaign seed for a fixed index — two campaigns sharing a theme and boss still fight a different variant (§15.9).</summary>
    public static long RollSeed(long campaignSeed, int spawnIndex) =>
        SeededRng.Mix(campaignSeed, spawnIndex);

    /// <summary>Rolls the affix stack of one spawn (spec §15.9): the spawn carries an affix with the spawnClass carry chance (normal ~25%, elite/boss biased higher — the tunables block) and, when carried, takes ONE affix weighted by the theme (elemental affixes favor their matching ThemeCatalog elemental hook; generic affixes are always available), plus — elite/boss spawns only, at the stack probability — a SECOND DISTINCT affix (max two; normal spawns never stack). Returns an EMPTY list for unmodified spawns.</summary>
    /// <exception cref="ArgumentOutOfRangeException">spawnIndex &lt; 0, or spawnClass is not one of the three vocabulary members — the message names the value (the house guard idiom).</exception>
    /// <exception cref="KeyNotFoundException">Unknown themeId — ThemeCatalog.ById's exception propagates, naming the theme id.</exception>
    /// <exception cref="ArgumentException">The theme's elemental hook is not one of the three v1 hooks — the message names the hook (the MonsterStats.HookResistances idiom).</exception>
    public static IReadOnlyList<AffixDef> Roll(
        string themeId, long campaignSeed, int spawnIndex, AffixSpawnClass spawnClass)
    {
        if (spawnIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(spawnIndex), spawnIndex,
                $"Spawn index must be ≥ 0, got {spawnIndex}.");
        }

        double carryChance = spawnClass switch
        {
            AffixSpawnClass.Normal => NormalCarryChance,
            AffixSpawnClass.Elite => EliteCarryChance,
            AffixSpawnClass.Boss => BossCarryChance,
            _ => throw new ArgumentOutOfRangeException(nameof(spawnClass),
                $"Unknown affix spawn class '{spawnClass}'."),
        };

        ThemeDef theme = ThemeCatalog.ById(themeId);
        string[] hookAxes = HookAxes(theme.ElementalHook);

        var rng = new SeededRng(RollSeed(campaignSeed, spawnIndex));

        // FIXED draw order (file header): carry roll → first weighted
        if (!rng.Chance(carryChance))
        {
            return [];
        }

        var picked = new List<AffixDef>(MaxStackCount)
        {
            WeightedPick(rng, hookAxes, []),
        };

        while (picked.Count < MaxStackCount
               && spawnClass != AffixSpawnClass.Normal
               && rng.Chance(StackProbability))
        {
            picked.Add(WeightedPick(rng, hookAxes, picked.Select(a => a.Id).ToArray()));
        }

        return picked;
    }

    /// <summary>Rolls the affix stack of one spawn and returns only the affix
    /// ids (in roll order) — the creation-time pre-roll form of
    /// <see cref="Roll"/>: the caller persists these ids on the
    /// <c>RosterMember</c> and battle prep resolves them with
    /// <see cref="ResolveIds"/> / <see cref="ApplyByIds"/>. Unmodified
    /// spawns yield an EMPTY list (never null), preserving the
    /// unmodified-vs-unknown distinction: a null <c>AffixIds</c> on a
    /// persisted member means a pre-Phase-4 roster, an empty list means a
    /// pre-rolled unmodified spawn. The <paramref name="seedBase"/> is
    /// whatever seed the caller has at creation time — Phase 4 passes
    /// <c>dungeon.Seed</c> only (the campaign seed is not available when
    /// the dungeon is built); it is forwarded as <see cref="Roll"/>'s
    /// seed argument verbatim.</summary>
    public static IReadOnlyList<string> RollIds(
        string themeId, long seedBase, int spawnIndex, AffixSpawnClass spawnClass) =>
        Roll(themeId, seedBase, spawnIndex, spawnClass).Select(affix => affix.Id).ToArray();

    /// <summary>Resolves stored affix ids to <see cref="AffixDef"/>s, in
    /// stored order (the battle-prep inverse of <see cref="RollIds"/>).
    /// A null or empty id list resolves to an EMPTY list (unmodified /
    /// pre-Phase-4 members). Unknown ids are SKIPPED — the
    /// <see cref="Find"/> idiom (CombatEngine's affix lookup skips
    /// unresolvable carriers the same way) — so a stale id in a persisted
    /// roster degrades to a smaller stack instead of throwing at battle
    /// prep.</summary>
    public static IReadOnlyList<AffixDef> ResolveIds(IReadOnlyList<string>? affixIds)
    {
        if (affixIds is null || affixIds.Count == 0)
        {
            return [];
        }

        var resolved = new List<AffixDef>(affixIds.Count);
        foreach (string id in affixIds)
        {
            AffixDef? def = Find(id);
            if (def is not null)
            {
                resolved.Add(def);
            }
        }
        return resolved;
    }

    /// <summary>Applies the stored affix ids of one roster member to a
    /// combatant: <see cref="ResolveIds"/> then <see cref="Apply"/>. A
    /// null/empty id list leaves the combatant's stats untouched and
    /// clears the AffixId1/AffixId2 carriers (Apply's empty-input rule),
    /// so roster battles always derive their carriers solely from the
    /// persisted roster.</summary>
    public static Combatant ApplyByIds(Combatant enemy, IReadOnlyList<string>? affixIds) =>
        Apply(enemy, ResolveIds(affixIds));

    /// <summary>Applies the UNCONDITIONAL stat + resistance effects of an affix stack to a combatant (spec §15.9 effects; the battle-prep wiring consumes this): pure and deterministic — the input is never mutated (records are immutable; a NEW instance is returned) and the same inputs yield an equal combatant. Also sets the engine-readable id carriers from the input in order — affixes[0] → AffixId1, affixes[1] → AffixId2 — capped at the two carriers (extra affixes still fold their stats/resistances but have no carrier, matching the two-slot Combatant model); an empty or single-affix input clears the other carrier, so the carriers always derive solely from the input list.</summary>
    /// <exception cref="ArgumentNullException">enemy or affixes (or a list element) is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentException">An affix carries a AffixDef.ResistanceAxis outside the eight-axis vocabulary — the message names the axis.</exception>
    public static Combatant Apply(Combatant enemy, IReadOnlyList<AffixDef> affixes)
    {
        ArgumentNullException.ThrowIfNull(enemy);
        ArgumentNullException.ThrowIfNull(affixes);

        int hpPercent = 0, atkPercent = 0, defPercent = 0;
        int crtPoints = 0, evaPoints = 0, agiPoints = 0;
        int fire = 0, ice = 0, volt = 0, holy = 0, dark = 0;

        foreach (AffixDef affix in affixes)
        {
            ArgumentNullException.ThrowIfNull(affix);

            hpPercent += affix.Stats.HpPercent;
            atkPercent += affix.Stats.AtkPercent;
            defPercent += affix.Stats.DefPercent;
            crtPoints += affix.Stats.CrtPoints;
            evaPoints += affix.Stats.EvaPoints;
            agiPoints += affix.Stats.AgiPoints;

            switch (affix.ResistanceAxis)
            {
                case null:
                    break;
                case "fire":
                    fire += affix.ResistanceMagnitude;
                    break;
                case "ice":
                    ice += affix.ResistanceMagnitude;
                    break;
                case "volt":
                    volt += affix.ResistanceMagnitude;
                    break;
                case "holy":
                    holy += affix.ResistanceMagnitude;
                    break;
                case "dark":
                    dark += affix.ResistanceMagnitude;
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown resistance axis '{affix.ResistanceAxis}' on affix '{affix.Id}' — "
                        + $"axes are the eight §8.3 vocabulary members.", nameof(affixes));
            }
        }

        int hpBonus = (int)Math.Round(enemy.MaxHp * (double)hpPercent / 100.0, MidpointRounding.AwayFromZero);
        int atkBonus = (int)Math.Round(enemy.Atk * (double)atkPercent / 100.0, MidpointRounding.AwayFromZero);
        int defBonus = (int)Math.Round(enemy.Def * (double)defPercent / 100.0, MidpointRounding.AwayFromZero);
        int maxHp = Math.Max(0, enemy.MaxHp + hpBonus);

        return enemy with
        {
            MaxHp = maxHp,
            Hp = Math.Min(enemy.Hp + hpBonus, maxHp),
            Atk = Math.Max(0, enemy.Atk + atkBonus),
            Def = Math.Max(0, enemy.Def + defBonus),
            Crt = Math.Max(0, enemy.Crt + crtPoints),
            Eva = Math.Max(0, enemy.Eva + evaPoints),
            Agi = Math.Max(0, enemy.Agi + agiPoints),
            Resistances = enemy.Resistances with
            {
                Fire = enemy.Resistances.Fire + fire,
                Ice = enemy.Resistances.Ice + ice,
                Volt = enemy.Resistances.Volt + volt,
                Holy = enemy.Resistances.Holy + holy,
                Dark = enemy.Resistances.Dark + dark,
            },
            AffixId1 = affixes.Count > 0 ? affixes[0].Id : null,
            AffixId2 = affixes.Count > 1 ? affixes[1].Id : null,
        };
    }

    /// <summary>Rolls the bonus loot of one affixed spawn (spec §15.9 "Affixed spawns roll bonus loot (risk/reward)"): the extra-item count band [0, base + affixCount × per-affix) and the shard gate min(1, affixCount × per-affix chance) (fixed amount when it triggers) — both scale with the affix count and are per-draw monotonic in it (more affixes → bonus loot ≥, the suite's invariant).</summary>
    /// <exception cref="ArgumentNullException">rng is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentOutOfRangeException">affixCount is negative (the house negative-amount idiom).</exception>
    public static BonusLootRoll RollBonusLoot(SeededRng rng, int affixCount)
    {
        ArgumentNullException.ThrowIfNull(rng);
        if (affixCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(affixCount), affixCount,
                $"Affix count must be ≥ 0, got {affixCount}.");
        }

        if (affixCount == 0)
        {
            return new BonusLootRoll(0, 0);
        }

        // FIXED draw order (file header): extra-item count → shard gate.
        int maxExclusive = BonusExtraItemBaseMaxExclusive + affixCount * BonusExtraItemsPerAffix;
        int extraItems = rng.NextInt(0, maxExclusive);
        double shardChance = Math.Min(1.0, affixCount * BonusShardChancePerAffix);
        int shards = rng.Chance(shardChance) ? BonusShardAmount : 0;

        return new BonusLootRoll(extraItems, shards);
    }

    /// <summary>Builds the §15.9 battle-log emergence line for an affixed spawn: "{article} {affix} {monster} emerges!" with the article handling of ArticleFor — the §15.9 example is vowel-initial ("An Infernal Goblin emerges!"); consonant-initial names take "A" ("A Vicious Goblin emerges!").</summary>
    /// <exception cref="ArgumentNullException">affix is null.</exception>
    /// <exception cref="ArgumentException">monsterName is null or empty (the ThrowIfNullOrEmpty idiom).</exception>
    public static string BattleLogLine(AffixDef affix, string monsterName)
    {
        ArgumentNullException.ThrowIfNull(affix);
        ArgumentException.ThrowIfNullOrEmpty(monsterName);

        return $"{ArticleFor(affix.Name)} {affix.Name} {monsterName} emerges!";
    }

    /// <summary>The English article for an affix name (the §15.9 battle-log article handling): "An" before a VOWEL-initial name (a/e/i/o/u, case-insensitive — the letter rule; "An Infernal Goblin emerges!" is the §15.9 example, and "An Armored …" stays grammatical), "A" otherwise.</summary>
    /// <exception cref="ArgumentException">affixName is null or empty (the ThrowIfNullOrEmpty idiom).</exception>
    public static string ArticleFor(string affixName)
    {
        ArgumentException.ThrowIfNullOrEmpty(affixName);

        return "aeiouAEIOU".Contains(affixName[0]) ? "An" : "A";
    }

    /// <summary>The theme-weighted pick (ONE SeededRng.NextDouble draw — the fixed draw order, file header): the cumulative weights over All minus excludedIds (the distinctness rule — the affixes within one stack are distinct), walked with roll = NextDouble × total. GenericWeight &gt; 0 keeps the total positive (seven generic rows are always eligible while at least one id remains unpicked).</summary>
    private static AffixDef WeightedPick(SeededRng rng, string[] hookAxes, IReadOnlyList<string> excludedIds)
    {
        double total = 0.0;
        foreach (AffixDef candidate in All)
        {
            if (!excludedIds.Contains(candidate.Id))
            {
                total += WeightOf(candidate, hookAxes);
            }
        }

        if (total <= 0.0)
        {
            throw new InvalidOperationException(
                "No affix candidates with positive weight remain — the tunable weights must keep GenericWeight > 0.");
        }

        double roll = rng.NextDouble() * total;
        double cumulative = 0.0;
        foreach (AffixDef candidate in All)
        {
            if (excludedIds.Contains(candidate.Id))
            {
                continue;
            }

            cumulative += WeightOf(candidate, hookAxes);
            if (roll < cumulative)
            {
                return candidate;
            }
        }

        // Floating-point safety net: the last eligible row (cumulative
        return All.Last(candidate => !excludedIds.Contains(candidate.Id));
    }

    /// <summary>The pick weight of one affix on one theme's hook axes (§15.9 "Affix choice is weighted by theme"): generic (Physical + Behavioral) affixes are always available at GenericWeight; elemental affixes favor the matching theme (the affix's element among the theme's hook axes → MatchingThemeWeight) and stay available off-theme at OffThemeElementalWeight (> 0 — the gradient; Tempest's volt axis has no v1 hook, so it rides the off-theme weight everywhere — the file-header choice).</summary>
    private static double WeightOf(AffixDef affix, string[] hookAxes) =>
        affix.Kind != AffixKind.Elemental
            ? GenericWeight
            : hookAxes.Contains(affix.BonusDamageElement)
                ? MatchingThemeWeight
                : OffThemeElementalWeight;

    /// <summary>The elemental axes of a theme hook (spec Appendix A.7 — the MonsterStats.HookResistances vocabulary): "fire" → fire, "ice" → ice, "holy_dark" → holy + dark. Unknown hooks throw ArgumentException naming the hook (the HookResistances idiom).</summary>
    private static string[] HookAxes(string elementalHook) => elementalHook switch
    {
        "fire" => ["fire"],
        "ice" => ["ice"],
        "holy_dark" => ["holy", "dark"],
        _ => throw new ArgumentException(
            $"Unknown elemental hook '{elementalHook}' (spec Appendix A.7).", nameof(elementalHook)),
    };
}
