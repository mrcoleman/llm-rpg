using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Combat;

// Affix/modifier engine (M7 T1.5; spec §15.9, plan §4 decision D6 — the
// phase-0 handoff reconciliation): the §15.9 twelve-affix table, the
// seeded roll (campaign seed + spawn index), theme weighting, stacking
// rules, the pure stat/resistance transform and the bonus-loot roll
// helper, with the §15.9 Visual-column presentation data. Affixes are the
// engine's job, not the LLM's (§2, pillar 3): rolled by seeded RNG
// (campaign seed + spawn index), so they are deterministic, save-friendly
// and replayable; the LLM never picks affixes.
//
// D6 RECONCILIATION (owner-confirmed at kickoff): affix activation was
// DEFERRED at the M5 combat pass (docs/design/combat.md §8 / D10), so M7
// takes the FULL system. The orchestrator splits it across three cards:
// T1.5 (THIS FILE) = the Core engine — table, seeded roll, weighting,
// stacking, pure transforms, bonus-loot helper, presentation data; T2.4
// (phase 2) = combat wiring — the battle-prep roll in DungeonBattleFlow,
// stat/resistance application, the CombatEngine on-hit status hooks
// reusing M5's StatusEffects vocabulary (Infernal/Glacial/Tempest/
// Venomous/Cursed) + Enraged + the bonus-loot payout; T4.4 (phase 4) =
// presentation only — name prefix, tint/particle/aura overlay,
// battle-log line, target-strip/boss-banner status chip. This file is a
// PURE Core library: no MonoGame types (presentation data = strings/
// enums; T4.4 maps them Game-side), no wiring into CombatEngine/
// CombatFlow/DungeonBattleFlow, no edits to StatusEffects (read-only
// vocabulary alignment).
//
// BATTLE-SCOPED CURSES (deferral): the Cursed affix's curse is
// BATTLE-SCOPED ONLY — it rides the M5 battle-scoped status vocabulary
// (docs/design/combat.md §3/§8: Stun/Freeze/Burn/Poison/Curse,
// engine-internal, never persisted, cleared at battle end). Persistent
// curses + Cathedral enablement stay DEFERRED (a save-schema change, not
// in the §20 M7 row).
//
// INFERNAL INTERPRETATION (spec-artifact note): the §15.9 table's
// Infernal row "+volt→fire dmg" reads as a spec typo — Infernal is the
// FIRE affix (+fire dmg, fire resist, burns on hit); Tempest owns the
// volt axis (+volt dmg, volt resist, chance to stun). The table ships
// Infernal on the fire axis.
//
// TEMPEST V1 CHOICE (documented judgment call): Tempest's volt axis has
// no v1 theme hook (storm is not a v1 theme), so Tempest ships at the
// OFF-THEME elemental weight on every v1 theme — generic-fallback
// availability, NOT zero weight: dead content would contradict §15.9's
// variety goal, and the theme→affix mapping derives from ThemeCatalog's
// elemental hooks at roll time, so a future storm-themed hook would
// boost Tempest automatically.
//
// DETERMINISM CONTRACT (no wall clock, no System.Random, no GUIDs, no
// IO):
// - RollSeed = SeededRng.Mix(campaignSeed, spawnIndex) — the
//   DungeonEncounters.BattleSeed Mix idiom, standalone (no dungeon
//   input); distinct per spawn index for a fixed campaign seed (the
//   SplitMix64 finalizer is a bijection) and vice versa.
// - Roll's FIXED draw order on its derived stream: carry roll
//   rng.Chance(carryChance) → first weighted pick (one NextDouble over
//   the theme-weighted cumulative table, already-picked ids excluded) →
//   stack roll rng.Chance(StackProbability), ELITE/BOSS ONLY (normal
//   spawns never stack) → second weighted pick. A normal spawn consumes
//   exactly one draw when uncarried and two when carried; an elite/boss
//   consumes one more (the stack roll) and one more when it stacks.
// - RollBonusLoot consumes the CALLER's stream in a fixed order:
//   extra-item count rng.NextInt(0, base + affixCount × per-affix) →
//   shard gate rng.Chance(min(1, affixCount × per-affix)); affixCount
//   ≤ 0 draws nothing (§15.9 gates bonus loot on carrying an affix).
// - Apply is a pure transform: the input combatant is never mutated
//   (records are immutable — a new instance is returned); percent
//   bonuses SUM across the stack before application (order-independent),
//   point bonuses and resistance deltas add; resistances land raw on
//   the affix's own axis (the damage pipeline clamps — combat.md §2).
//
// The §15.9 table is a PRODUCTION CONTRACT (the T1.1 AllArtKeys
// precedent): AffixesTests pins the twelve ids/names/kinds, the effect
// shapes and the Visual-column descriptors exactly; the numeric
// magnitudes are D7 tunables in the ONE block below (the suite asserts
// invariants/bounds, never magic outputs).

/// <summary>
/// The kind of an affix (spec §15.9 table): <see cref="Elemental"/> rows
/// favor their matching dungeon theme (the ThemeCatalog elemental-hook
/// mapping), <see cref="Physical"/> rows are flat stat modifiers and
/// <see cref="Behavioral"/> rows carry on-hit status hooks / the
/// conditional Enraged buff — the generic kinds §15.9 keeps "always
/// available" on every theme.
/// </summary>
public enum AffixKind
{
    /// <summary>Elemental damage bonus + own-axis resistance + an on-hit status hook or conditional bonus.</summary>
    Elemental,

    /// <summary>Physical stat modifiers (no element, no resistances).</summary>
    Physical,

    /// <summary>Behavioral hooks (battle-scoped statuses / the Enraged buff).</summary>
    Behavioral,
}

/// <summary>
/// The spawn class of an affix roll (spec §15.9 "Most base spawns are
/// unmodified; ~25% (tunable) carry one affix. Elites and the final boss
/// are more likely"): <see cref="Affixes.Roll"/> carries
/// <see cref="Normal"/> spawns at the base rate (never stacking), and
/// <see cref="Elite"/>/<see cref="Boss"/> spawns at the higher bias with
/// the stack chance (two DISTINCT affixes at most).
/// </summary>
public enum AffixSpawnClass
{
    /// <summary>A base spawn — the ~25% base carry rate, at most ONE affix.</summary>
    Normal,

    /// <summary>An elite spawn — the higher carry bias, may stack two.</summary>
    Elite,

    /// <summary>The final boss — the carry bias, may stack two (engine-rolled per §15.9).</summary>
    Boss,
}

/// <summary>
/// The UNCONDITIONAL stat effects of an affix (applied by
/// <see cref="Affixes.Apply"/> at battle prep; every field 0 = no
/// effect). Hp/Atk/Def are PERCENT bonuses of the base stat (the
/// level-scaled stats — the MonsterStats boss-bonus idiom, rounded away
/// from zero); Crt/Eva/Agi are FLAT points (the flat per-band stats —
/// the band-constant idiom). Percent bonuses sum across a stack before
/// application, so the result is order-independent.
/// </summary>
/// <param name="HpPercent">MaxHp/Hp bonus as a percent of the base MaxHp (Brute).</param>
/// <param name="AtkPercent">Atk bonus as a percent of the base Atk (Vicious; Brute's melee damage).</param>
/// <param name="DefPercent">Def bonus as a percent of the base Def (Armored).</param>
/// <param name="CrtPoints">Flat Crt points added (Vicious).</param>
/// <param name="EvaPoints">Flat Eva points added (Swift).</param>
/// <param name="AgiPoints">Flat Agi points added — the initiative nudge (Swift).</param>
public record AffixStatBonus(int HpPercent, int AtkPercent, int DefPercent, int CrtPoints, int EvaPoints, int AgiPoints);

/// <summary>
/// One on-hit status hook of an affix (docs/design/combat.md §3/§8
/// battle-scoped vocabulary — the hook is a DESCRIPTOR: <see
/// cref="Affixes.Apply"/> does not apply statuses; the T2.4 CombatEngine
/// wiring consumes it): when the affixed combatant lands a hit, the
/// target takes <see cref="Status"/> at <see cref="BaseChance"/> (the
/// chance BEFORE the target's axis resistance — the
/// <see cref="StatusEffects.ApplicationChance"/> mitigation applies at
/// wiring time, per the §3 application rule).
/// </summary>
/// <param name="Status">The battle-scoped status kind (Burn/Freeze/Stun/Poison/Curse).</param>
/// <param name="BaseChance">The base application chance (0..1) before resist mitigation.</param>
public record AffixStatusHook(StatusEffectKind Status, double BaseChance);

/// <summary>
/// The Enraged conditional self-buff (spec §15.9 "Enrages below 50% HP
/// (+dmg/speed)") — a DESCRIPTOR only: while the bearer's Hp is below
/// <see cref="HpThreshold"/> of its MaxHp, the T2.4 CombatEngine wiring
/// adds <see cref="AtkPercent"/> percent to its Atk and
/// <see cref="AgiPoints"/> flat Agi points (the threshold is the
/// spec-pinned half-HP mark, tunable in the constants block).
/// </summary>
/// <param name="HpThreshold">The Hp fraction (0..1) below which the buff engages (0.5 = "below 50% HP").</param>
/// <param name="AtkPercent">The Atk bonus as a percent of the base Atk while enraged.</param>
/// <param name="AgiPoints">The flat Agi points added while enraged (the speed half).</param>
public record AffixEnrageHook(double HpThreshold, int AtkPercent, int AgiPoints);

/// <summary>
/// The presentation data of one affix (spec §15.9 Visual column + the
/// presentation rules; T4.4 consumes — Core ships strings/flags only, no
/// MonoGame types, per the T1.5/T4.4 split). <see cref="Descriptor"/> is
/// the §15.9 Visual-column text VERBATIM (the production contract); the
/// tint/particle/aura cues are the structured breakdown T4.4 maps to
/// Colors/particles/auries Game-side ("" = the row carries no cue on that
/// channel); <see cref="StatusChipLabel"/> is the target-strip/boss-banner
/// chip text (§15.9 "the affix shows on the target strip / boss banner as
/// a status chip" — the affix's name); <see cref="Enlarged"/> is the
/// sprite-scale hint (Brute's "Enlarged sprite"). The name PREFIX is
/// <see cref="AffixDef.Name"/> (§15.9 "Affix (prefix)" — the display name
/// IS the prefix) and the battle-log line is built by
/// <see cref="Affixes.BattleLogLine"/> with its article handling.
/// </summary>
/// <param name="Descriptor">The §15.9 Visual-column text verbatim (e.g. "Ember tint, flame particles").</param>
/// <param name="Tint">The sprite tint cue (e.g. "ember"); "" = no tint.</param>
/// <param name="Particle">The particle cue (e.g. "flame"); "" = no particles.</param>
/// <param name="Aura">The aura/overlay cue (e.g. "red aura"); "" = no aura.</param>
/// <param name="StatusChipLabel">The target-strip/boss-banner status-chip text (§15.9 — the affix's name).</param>
/// <param name="Enlarged">True when the affix enlarges the base sprite (Brute).</param>
public record AffixVisualData(
    string Descriptor,
    string Tint,
    string Particle,
    string Aura,
    string StatusChipLabel,
    bool Enlarged);

/// <summary>
/// One row of the §15.9 affix table — the production contract (pinned
/// exactly by AffixesTests, the T1.1 AllArtKeys precedent). The numeric
/// magnitudes are D7 tunables from the ONE constants block in
/// <see cref="Affixes"/> (the suite asserts bounds, never magic
/// outputs); the id/name/kind/effect-shape/visual data ARE the contract.
/// Effect fields: <see cref="Stats"/> the unconditional stat deltas;
/// <see cref="BonusDamageElement"/>/<see cref="BonusDamagePercent"/> the
/// elemental damage bonus axis + percent (the five Elemental rows);
/// <see cref="ResistanceAxis"/>/<see cref="ResistanceMagnitude"/> the
/// additive resistance on the affix's OWN elemental axis (the
/// CharacterResistances vocabulary — the damage pipeline clamps at
/// consumption); <see cref="StatusHooks"/> the on-hit status descriptors
/// (battle-scoped vocabulary — application is T2.4); <see cref="Enrage"/>
/// the conditional Enraged buff; <see cref="DamageReductionPercent"/>,
/// <see cref="FirstStrike"/> and <see cref="UndeadBonusPercent"/> the
/// passive/conditional descriptors (Armored's mitigation, Swift's first
/// strike, Radiant's bonus vs undead) — all consumed by T2.4, never by
/// <see cref="Affixes.Apply"/>.
/// </summary>
/// <param name="Id">The stable snake_case lowercase id (the table key — unique).</param>
/// <param name="Name">The display name — doubles as the §15.9 name prefix and the status-chip label.</param>
/// <param name="Kind">The affix kind (Elemental / Physical / Behavioral).</param>
/// <param name="Stats">The unconditional stat deltas (all zero when the row carries none).</param>
/// <param name="BonusDamageElement">The elemental damage bonus axis ("fire"/"ice"/"volt"/"holy"/"dark"); null = none.</param>
/// <param name="BonusDamagePercent">The elemental damage bonus percent (0 without <see cref="BonusDamageElement"/>).</param>
/// <param name="ResistanceAxis">The affix's OWN resistance axis; null = no resistance effect.</param>
/// <param name="ResistanceMagnitude">The additive resistance on <see cref="ResistanceAxis"/> (0 without an axis).</param>
/// <param name="StatusHooks">The on-hit status hooks, in list order (empty = none).</param>
/// <param name="Enrage">The conditional Enraged buff; null = none.</param>
/// <param name="DamageReductionPercent">The passive incoming-damage reduction percent (Armored; 0 = none).</param>
/// <param name="FirstStrike">True when the affix strikes first / nudges initiative (Swift).</param>
/// <param name="UndeadBonusPercent">The bonus damage percent vs undead targets (Radiant; 0 = none).</param>
/// <param name="Visual">The §15.9 Visual-column presentation data.</param>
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

/// <summary>
/// The bonus-loot roll of one affixed spawn (spec §15.9 "Affixed spawns
/// roll bonus loot (risk/reward)") — the payout descriptor <see
/// cref="Affixes.RollBonusLoot"/> computes from the caller's stream; the
/// actual payout wiring (theme-pool item picks, AmberShards via
/// InventoryOps) is T2.4. Both fields are ≥ 0 and monotonic in the
/// affix count (more affixes → bonus loot ≥).
/// </summary>
/// <param name="ExtraItemCount">The extra loot items beyond the base payout (the T2.4 wiring picks them from the theme pool).</param>
/// <param name="BonusShards">The bonus AmberShards (0 when the shard gate did not trigger; else the fixed amount).</param>
public record BonusLootRoll(int ExtraItemCount, int BonusShards);

/// <summary>
/// The §15.9 affix engine (M7 T1.5; spec §15.9, D6 reconciliation — see
/// the file header): the twelve-affix production table (<see
/// cref="All"/>), the seeded roll (<see cref="RollSeed"/> +
/// <see cref="Roll"/> — campaign seed + spawn index, theme weighting,
/// elite/boss bias, stacking), the pure stat/resistance transform
/// (<see cref="Apply"/>), the bonus-loot roll helper (<see
/// cref="RollBonusLoot"/>) and the battle-log presentation helper
/// (<see cref="BattleLogLine"/>/<see cref="ArticleFor"/>). Everything is
/// deterministic — no wall clock, no System.Random, no GUIDs, no IO —
/// and every number lives in the ONE tunable constants block below (D7;
/// the M7 balance pass retunes them; the tests pin invariants and bounds,
/// never magic outputs).
/// </summary>
public static class Affixes
{
    // ═══ Tunable placeholder constants (D7) ═══════════════════════════════
    // ONE block for the M7 balance pass to retune: the carry rates, the
    // stacking probability, the theme weights, every effect magnitude and
    // the bonus-loot bands. No magic number appears anywhere else in the
    // file (the MonsterStats/CombatRewards idiom).

    // Carry chances (§15.9 "Most base spawns are unmodified; ~25%
    // (tunable) carry one affix. Elites and the final boss are more
    // likely"): the normal base rate and the elite/boss bias — the bias
    // stays ≥ the base rate (the tests pin the ordering and the observed
    // rates, never the exact outputs).
    private const double NormalCarryChance = 0.25;
    private const double EliteCarryChance = 0.50;
    private const double BossCarryChance = 0.75;

    // Stacking (§15.9 "One affix per spawn by default; rare elite/boss
    // spawns may stack two (tunable)"): the elite/boss stack probability
    // and the max stack size — normal spawns NEVER stack (the roll
    // enforces ≤ 1 for them) and the affixes within one stack are
    // distinct (the weighted pick excludes already-picked ids).
    private const double StackProbability = 0.25;
    private const int MaxStackCount = 2;

    // Theme weights (§15.9 "Affix choice is weighted by theme"): generic
    // (Physical + Behavioral) affixes are ALWAYS available at
    // GenericWeight; elemental affixes favor their matching theme
    // (MatchingThemeWeight) and stay available off-theme at
    // OffThemeElementalWeight (> 0 — the gradient, not a hard gate).
    // The Tempest choice: its volt axis has no v1 theme hook (storm is
    // not a v1 theme), so it rides at OffThemeElementalWeight on every
    // v1 theme — generic-fallback availability, not zero weight (the
    // file header documents the rationale). The theme→affix mapping
    // derives from ThemeCatalog's elemental hooks at roll time.
    private const double GenericWeight = 1.0;
    private const double MatchingThemeWeight = 4.0;
    private const double OffThemeElementalWeight = 0.25;

    // Elemental effect magnitudes: the +element damage bonus percent
    // shared by the five Elemental rows and the additive resistance
    // magnitude on the affix's OWN axis (the MonsterStats
    // ElementalResistanceMagnitude idiom — the damage pipeline clamps at
    // consumption, combat.md §2). Radiant's "+dmg vs undead" bonus.
    private const int ElementalBonusDamagePercent = 15;
    private const int ElementalResistanceMagnitude = 10;
    private const int UndeadBonusPercent = 25;

    // On-hit status hook base chances (§15.9 wording: Infernal "burns on
    // hit", Venomous "Poison DoT on hit" and Cursed "Inflicts curse on
    // hit" are unconditional (1.0); Glacial "chance to freeze" and
    // Tempest "chance to stun" are chance-gated). The chances feed
    // StatusEffects.ApplicationChance at T2.4 wiring (the battle-scoped
    // vocabulary; the resist mitigation applies there, not here).
    private const double InfernalBurnChance = 1.0;
    private const double GlacialFreezeChance = 0.25;
    private const double TempestStunChance = 0.25;
    private const double VenomousPoisonChance = 1.0;
    private const double CursedCurseChance = 1.0;

    // Physical stat magnitudes — percents on the level-scaled stats
    // (Hp/Atk/Def), flat points on the flat per-band stats (Crt/Eva/Agi):
    // the two idiom halves of AffixStatBonus.
    private const int ViciousAtkPercent = 20;
    private const int ViciousCrtPoints = 10;
    private const int ArmoredDefPercent = 25;
    private const int ArmoredDamageReductionPercent = 15;
    private const int BruteHpPercent = 40;
    private const int BruteAtkPercent = 15;
    private const int SwiftEvaPoints = 8;
    private const int SwiftAgiPoints = 3;

    // Enraged (§15.9 "Enrages below 50% HP (+dmg/speed)"): the
    // spec-pinned half-HP threshold and the buff magnitudes.
    private const double EnrageHpThreshold = 0.5;
    private const int EnrageAtkPercent = 25;
    private const int EnrageAgiPoints = 3;

    // Bonus loot (§15.9 "Affixed spawns roll bonus loot (risk/reward)"):
    // the extra-item count band widens with the affix count and the
    // shard gate probability scales with it (both per-draw monotonic in
    // the affix count — floor(u·m) in m, Chance(p) in p); the shard
    // amount is fixed when the gate triggers.
    private const int BonusExtraItemBaseMaxExclusive = 3;
    private const int BonusExtraItemsPerAffix = 1;
    private const double BonusShardChancePerAffix = 0.5;
    private const int BonusShardAmount = 5;

    /// <summary>
    /// The §15.9 affix table — EXACTLY the twelve rows, in the table
    /// order (Infernal, Glacial, Tempest, Radiant, Umbral — Elemental;
    /// Vicious, Armored, Brute, Swift — Physical; Enraged, Venomous,
    /// Cursed — Behavioral). This IS the production contract (pinned
    /// exactly by AffixesTests, the T1.1 AllArtKeys precedent); the
    /// numeric magnitudes come from the tunables block above (D7 —
    /// bounds, never magic outputs). Extensible per §15.9 (e.g.
    /// Regenerating, Shielded, Splitting are easy adds).
    /// </summary>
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

    /// <summary>
    /// Looks up an affix by its snake_case id (null / unknown ids return
    /// null — the CombatAbilities.Find idiom; the callers map them to
    /// their documented failures).
    /// </summary>
    /// <param name="id">The affix id (e.g. "infernal"); null yields null.</param>
    /// <returns>The matching <see cref="AffixDef"/>, or null when no row carries the id.</returns>
    public static AffixDef? Find(string? id) =>
        id is not null ? All.FirstOrDefault(affix => affix.Id == id) : null;

    /// <summary>
    /// Derives the affix roll seed for one spawn:
    /// <c>SeededRng.Mix(campaignSeed, spawnIndex)</c> — the
    /// DungeonEncounters.BattleSeed Mix idiom (campaign-scoped mix),
    /// standalone per §15.9 "seeded RNG (campaign seed + spawn index)".
    /// Deterministic and distinct per spawn index for a fixed campaign
    /// seed (the SplitMix64 finalizer is a bijection) and distinct per
    /// campaign seed for a fixed index — two campaigns sharing a theme
    /// and boss still fight a different variant (§15.9).
    /// </summary>
    /// <param name="campaignSeed">The campaign-scoped seed.</param>
    /// <param name="spawnIndex">The spawn's stable index within the campaign (the caller supplies it at battle prep — T2.4).</param>
    /// <returns>The roll seed for <see cref="Roll"/>.</returns>
    public static long RollSeed(long campaignSeed, int spawnIndex) =>
        SeededRng.Mix(campaignSeed, spawnIndex);

    /// <summary>
    /// Rolls the affix stack of one spawn (spec §15.9): the spawn carries
    /// an affix with the <paramref name="spawnClass"/> carry chance
    /// (normal ~25%, elite/boss biased higher — the tunables block) and,
    /// when carried, takes ONE affix weighted by the theme
    /// (elemental affixes favor their matching ThemeCatalog elemental
    /// hook; generic affixes are always available), plus — elite/boss
    /// spawns only, at the stack probability — a SECOND DISTINCT affix
    /// (max two; normal spawns never stack). Returns an EMPTY list for
    /// unmodified spawns. Pure and deterministic: the roll seed is
    /// <see cref="RollSeed"/>(campaignSeed, spawnIndex), the fixed draw
    /// order is documented in the file header, and the same inputs always
    /// yield an equal list (pick order = list order).
    /// </summary>
    /// <remarks>
    /// The caller supplies a stable, unique-per-spawn <paramref name="spawnIndex"/>
    /// at battle prep (T2.4 — e.g. the party-member index within the
    /// battle or the dungeon spawn ordinal); the engine does not manage
    /// spawn identities. The theme weighting derives from the theme's
    /// <see cref="ThemeDef.ElementalHook"/> at roll time (the
    /// MonsterStats.HookResistances idiom — an unknown hook throws).
    /// </remarks>
    /// <param name="themeId">The dungeon theme id (crypt / ember / frost).</param>
    /// <param name="campaignSeed">The campaign-scoped seed (with <paramref name="spawnIndex"/> the roll seed).</param>
    /// <param name="spawnIndex">The spawn's stable index — must be ≥ 0.</param>
    /// <param name="spawnClass">The carry-chance / stacking class of the spawn.</param>
    /// <returns>The affix stack — empty (unmodified), one affix, or two DISTINCT affixes (elite/boss).</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="spawnIndex"/> &lt; 0, or <paramref name="spawnClass"/> is not one of the three vocabulary members
    /// — the message names the value (the house guard idiom).
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// Unknown <paramref name="themeId"/> — <see cref="ThemeCatalog.ById"/>'s
    /// exception propagates, naming the theme id.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The theme's elemental hook is not one of the three v1 hooks —
    /// the message names the hook (the MonsterStats.HookResistances idiom).
    /// </exception>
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

        ThemeDef theme = ThemeCatalog.ById(themeId); // unknown theme ids throw KeyNotFoundException
        string[] hookAxes = HookAxes(theme.ElementalHook); // unknown hooks throw ArgumentException

        var rng = new SeededRng(RollSeed(campaignSeed, spawnIndex));

        // FIXED draw order (file header): carry roll → first weighted
        // pick → stack roll (elite/boss only) → second weighted pick.
        if (!rng.Chance(carryChance))
        {
            return []; // unmodified spawn (§15.9 "Most base spawns are unmodified")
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

    /// <summary>
    /// Applies the UNCONDITIONAL stat + resistance effects of an affix
    /// stack to a combatant (spec §15.9 effects; the T2.4 battle-prep
    /// wiring consumes this): pure and deterministic — the input is never
    /// mutated (records are immutable; a NEW instance is returned) and
    /// the same inputs yield an equal combatant. Percent bonuses (Hp/
    /// Atk/Def) SUM across the stack before application — order-
    /// independent — rounded away from zero (the MonsterStats.Scaled
    /// idiom) and clamped so no stat falls below 0; flat point bonuses
    /// (Crt/Eva/Agi) add directly; resistance deltas add RAW on the
    /// affix's own axis (the damage pipeline clamps at consumption —
    /// combat.md §2; negative axes stay legal). The Hp bonus raises BOTH
    /// MaxHp and the current Hp, clamped to the new MaxHp (battle-prep
    /// combatants spawn full, so the bonus is fully realized). The
    /// behavior/passive descriptors — <see cref="AffixDef.StatusHooks"/>,
    /// <see cref="AffixDef.Enrage"/>, <see cref="AffixDef.FirstStrike"/>,
    /// <see cref="AffixDef.DamageReductionPercent"/>,
    /// <see cref="AffixDef.UndeadBonusPercent"/> — are NOT applied here:
    /// they are descriptors for the T2.4 CombatEngine wiring.
    /// </summary>
    /// <param name="enemy">The affixed combatant (a monster/boss per §15.9) — never mutated.</param>
    /// <param name="affixes">The affix stack (empty = the combatant unchanged; the list order does not matter).</param>
    /// <returns>The transformed combatant — a new instance even for an empty stack's equal value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="enemy"/> or <paramref name="affixes"/> (or a list element) is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentException">An affix carries a <see cref="AffixDef.ResistanceAxis"/> outside the eight-axis vocabulary — the message names the axis.</exception>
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
                    break; // no resistance effect on this row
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
        };
    }

    /// <summary>
    /// Rolls the bonus loot of one affixed spawn (spec §15.9 "Affixed
    /// spawns roll bonus loot (risk/reward)"): the extra-item count band
    /// <c>[0, base + affixCount × per-affix)</c> and the shard gate
    /// <c>min(1, affixCount × per-affix chance)</c> (fixed amount when it
    /// triggers) — both scale with the affix count and are per-draw
    /// monotonic in it (more affixes → bonus loot ≥, the suite's
    /// invariant). Consumes the CALLER's <paramref name="rng"/> stream in
    /// the FIXED order documented in the file header (extra-item count →
    /// shard gate), so the same stream state + affix count always yields
    /// an equal <see cref="BonusLootRoll"/>. An <paramref name="affixCount"/>
    /// of 0 rolls NOTHING (unmodified spawns carry no bonus loot — §15.9
    /// gates it on carrying an affix) and draws no RNG. The actual
    /// payout wiring (theme-pool item picks, AmberShards via
    /// InventoryOps) is T2.4.
    /// </summary>
    /// <param name="rng">The caller's seeded stream (never null) — the CombatRewards.ForVictory idiom.</param>
    /// <param name="affixCount">The number of affixes the spawn carries (≥ 0; 0 = no bonus loot, no draws).</param>
    /// <returns>The bonus-loot descriptor — extra item count and bonus shards, both ≥ 0.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rng"/> is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="affixCount"/> is negative (the house negative-amount idiom).</exception>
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
            return new BonusLootRoll(0, 0); // §15.9 — no affix, no bonus loot, no draws
        }

        // FIXED draw order (file header): extra-item count → shard gate.
        int maxExclusive = BonusExtraItemBaseMaxExclusive + affixCount * BonusExtraItemsPerAffix;
        int extraItems = rng.NextInt(0, maxExclusive);
        double shardChance = Math.Min(1.0, affixCount * BonusShardChancePerAffix);
        int shards = rng.Chance(shardChance) ? BonusShardAmount : 0;

        return new BonusLootRoll(extraItems, shards);
    }

    /// <summary>
    /// Builds the §15.9 battle-log emergence line for an affixed spawn:
    /// "<c>{article} {affix} {monster} emerges!</c>" with the article
    /// handling of <see cref="ArticleFor"/> — the §15.9 example is
    /// vowel-initial ("An Infernal Goblin emerges!"); consonant-initial
    /// names take "A" ("A Vicious Goblin emerges!"). T4.4 consumes.
    /// </summary>
    /// <param name="affix">The affix whose <see cref="AffixDef.Name"/> prefixes the monster name.</param>
    /// <param name="monsterName">The base species/monster display name (e.g. "Goblin").</param>
    /// <returns>The battle-log line (e.g. "An Infernal Goblin emerges!").</returns>
    /// <exception cref="ArgumentNullException"><paramref name="affix"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="monsterName"/> is null or empty (the ThrowIfNullOrEmpty idiom).</exception>
    public static string BattleLogLine(AffixDef affix, string monsterName)
    {
        ArgumentNullException.ThrowIfNull(affix);
        ArgumentException.ThrowIfNullOrEmpty(monsterName);

        return $"{ArticleFor(affix.Name)} {affix.Name} {monsterName} emerges!";
    }

    /// <summary>
    /// The English article for an affix name (the §15.9 battle-log
    /// article handling): "An" before a VOWEL-initial name (a/e/i/o/u,
    /// case-insensitive — the letter rule; "An Infernal Goblin
    /// emerges!" is the §15.9 example, and "An Armored …" stays
    /// grammatical), "A" otherwise.
    /// </summary>
    /// <param name="affixName">The affix display name (never null/empty).</param>
    /// <returns>"An" or "A".</returns>
    /// <exception cref="ArgumentException"><paramref name="affixName"/> is null or empty (the ThrowIfNullOrEmpty idiom).</exception>
    public static string ArticleFor(string affixName)
    {
        ArgumentException.ThrowIfNullOrEmpty(affixName);

        return "aeiouAEIOU".Contains(affixName[0]) ? "An" : "A";
    }

    /// <summary>
    /// The theme-weighted pick (ONE <see cref="SeededRng.NextDouble"/>
    /// draw — the fixed draw order, file header): the cumulative weights
    /// over <see cref="All"/> minus <paramref name="excludedIds"/> (the
    /// distinctness rule — the affixes within one stack are distinct),
    /// walked with <c>roll = NextDouble × total</c>. GenericWeight &gt; 0
    /// keeps the total positive (seven generic rows are always eligible
    /// while at least one id remains unpicked).
    /// </summary>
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
        // rounding can leave roll at/above the final total).
        return All.Last(candidate => !excludedIds.Contains(candidate.Id));
    }

    /// <summary>
    /// The pick weight of one affix on one theme's hook axes (§15.9
    /// "Affix choice is weighted by theme"): generic (Physical +
    /// Behavioral) affixes are always available at GenericWeight;
    /// elemental affixes favor the matching theme (the affix's element
    /// among the theme's hook axes → MatchingThemeWeight) and stay
    /// available off-theme at OffThemeElementalWeight (> 0 — the
    /// gradient; Tempest's volt axis has no v1 hook, so it rides the
    /// off-theme weight everywhere — the file-header choice).
    /// </summary>
    private static double WeightOf(AffixDef affix, string[] hookAxes) =>
        affix.Kind != AffixKind.Elemental
            ? GenericWeight
            : hookAxes.Contains(affix.BonusDamageElement)
                ? MatchingThemeWeight
                : OffThemeElementalWeight;

    /// <summary>
    /// The elemental axes of a theme hook (spec Appendix A.7 — the
    /// MonsterStats.HookResistances vocabulary): "fire" → fire, "ice" →
    /// ice, "holy_dark" → holy + dark. Unknown hooks throw
    /// ArgumentException naming the hook (the HookResistances idiom).
    /// </summary>
    private static string[] HookAxes(string elementalHook) => elementalHook switch
    {
        "fire" => ["fire"],
        "ice" => ["ice"],
        "holy_dark" => ["holy", "dark"],
        _ => throw new ArgumentException(
            $"Unknown elemental hook '{elementalHook}' (spec Appendix A.7).", nameof(elementalHook)),
    };
}
