using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Combat;

// Monster stat derivation (T3.1; design decisions D1/D3/D7): the monster
// half of the combatant layer under the M1 combat skeleton. Monsters have
// NO per-species stat table in M1 (D3 — §15.8 species ids stay flavor):
// every member's stats come from the band archetype vector of the theme
// band containing its party (three tunable vectors, band0 weak → band2
// strong) times the §12.3 dungeon-level stat multiplier
// (LevelScaling.StatMultiplier), which applies to HP/ATK/DEF only; the
// remaining combat parameters are flat per-band constants. Bosses are ONE
// elite combatant (D3): the band-2 archetype times the level multiplier
// times the placeholder boss bonus — minions/composition are deferred to
// the combat design pass. Elemental resistances follow the theme's
// ElementalHook (Appendix A.7: crypt "holy_dark" → Holy/Dark, ember
// "fire" → Fire, frost "ice" → Ice) at ElementalResistanceMagnitude (T2.2
// retuned 2 → 10 per docs/design/combat.md §7). Every number in the
// constants block below is a tunable (D7) — the combat design pass retuned
// the bands, the boss bonuses and the resistance magnitude.

/// <summary>
/// Derives monster combatants from the static catalogs (T3.1; spec §12.3 /
/// Appendix A.7, design decisions D1/D3/D7): <see cref="ForParty"/> builds
/// a party's members from the band archetype vector scaled by the dungeon
/// level multiplier, <see cref="ForBoss"/> builds the single elite boss
/// combatant. Both are deterministic — the same inputs yield equal
/// combatants — and both throw naming the offending id on an unknown
/// theme/party/boss (the PartyOps/StartingRoster idiom).
/// </summary>
public static class MonsterStats
{
    /// <summary>
    /// One theme band's base stat vector (internal; D3 — the three band
    /// archetypes are the ONLY stat source for monsters in M1, no
    /// per-species table). Hp/Atk/Def are BASE values the dungeon level
    /// multiplier scales (§12.3); MDef/Hit/Eva/Crt/Agi are flat per-band
    /// constants (the multiplier scales HP/ATK/DEF only).
    /// </summary>
    private sealed record BandArchetype(int Hp, int Atk, int Def, int MDef, int Hit, int Eva, int Crt, int Agi);

    // ═══ Tunable placeholder constants (D7) ═══════════════════════════════
    // ONE block for the combat design pass (docs/design/combat.md, before
    // M5) to retune: the three band archetype vectors below are the ONLY
    // stat source for monsters (D3), plus the boss bonus and the elemental
    // resistance magnitude. No magic number appears anywhere else in the
    // file.

    // Band archetype vectors — one per theme band index (0 = weak → 2 =
    // strong; §12.3 / §15.1). Hp/Atk/Def are base values the dungeon level
    // multiplier applies to; the remaining fields are flat. Every field
    // grows band0 < band1 < band2 — MonsterStatsTests pins the ordering
    // (weak → strong) and the boss ≥ band-0-member invariant.
    // M5 retune (docs/design/combat.md §7): band0 22/9/3 → band1 46/16/7 →
    // band2 78/23/12 — Lv-3 vermin take 2 hits from a Lv-1 fighter (Atk 17)
    // and deal 2–5 damage instead of the 1-damage floor.
    // M7 T2.1 retune (balance pass against the linear Progression player
    // curve; §15.8 early bands favor weak tropes, late bands favor elites):
    // band0 is KEPT at 22/9/3/2/60/5/3/5 — the Lv 1–9 (×1.0) entry band
    // already matches the Lv-1–3 party (fighter Atk 17–31, Def 7–12) and
    // anchors the pinned early-band scenarios. Band1 is lifted 46/16/7 →
    // 52/19/8 with Eva 8 → 9 and Agi 7 → 8 so the Lv 10–19 (×1.6) band
    // keeps threatening the Lv-10–15 party (Atk ~30 vs Lv-10 Def 21; the
    // M5 band fell to the 1-damage floor by Lv 15). Band2 is lifted
    // 78/23/12 → 92/27/15 with Eva 11 → 12 and Agi 9 → 10 so the Lv 20+
    // band stays multi-round and its ×2.4/×3.4/×4.2/×5.0 scaling tracks
    // the late player curve (Lv 50 party Def ~91: Atk 92×4.2 ≈ 113 still
    // lands; Lv 100: Hp 460/Atk 135/Def 75 vs a Lv 100 party Atk ~357) —
    // the pinned LevelScaling multipliers cap the multiplicative span, so
    // the elite band-2 archetype carries the late-game load. All eight
    // fields stay strictly ordered band0 < band1 < band2.
    private static readonly BandArchetype Band0 =
        new(Hp: 22, Atk: 9, Def: 3, MDef: 2, Hit: 60, Eva: 5, Crt: 3, Agi: 5);
    private static readonly BandArchetype Band1 =
        new(Hp: 52, Atk: 19, Def: 8, MDef: 4, Hit: 65, Eva: 9, Crt: 5, Agi: 8);
    private static readonly BandArchetype Band2 =
        new(Hp: 92, Atk: 27, Def: 15, MDef: 6, Hit: 70, Eva: 12, Crt: 7, Agi: 10);

    // Boss bonus (M5 retune, docs/design/combat.md §7; D6 single elite): the
    // boss is ONE band-2-archetype combatant scaled by the dungeon level
    // multiplier; its Hp uses BossHpBonus (3.0 — a real multi-round pool)
    // while Atk/Def use BossStatBonus (1.4 — decouples boss durability from
    // lethality; the split keeps the boss ≥ a same-level band-0 member's
    // stats at every level — MonsterStatsTests asserts levels 5/15/30/60,
    // BalanceTests pins all levels 1–100). M7 T2.1 re-verified the split
    // against the retuned band2 archetype: the boss stays the strongest
    // single combatant on Hp while its ×1.4 Atk/Def stays party-survivable
    // (Lv-45 boss Atk ~129 vs a Lv-30 strong party) — values unchanged.
    private const double BossHpBonus = 3.0;
    private const double BossStatBonus = 1.4;

    // Resistance magnitude (M5 retune: 2 → 10, docs/design/combat.md §7)
    // on the theme's elemental hook axes (Appendix A.7: crypt "holy_dark" →
    // Holy+Dark, ember "fire" → Fire, frost "ice" → Ice); every other axis
    // stays 0. M7 T2.1 sanity check against the §8.3 eight-axis
    // CharacterResistances vocabulary and the §2 magic mitigation
    // (ElementalResistanceCapPercent 90): 10% on the hook's axes is a
    // noticeable but bounded caster tax — well below the 50% half-damage
    // point and far below the 90% cap — so the M5 value is kept unchanged.
    private const int ElementalResistanceMagnitude = 10;

    // Monsters carry no TP in the M1 skeleton — the TP economy is deferred
    // to the combat design pass (§9 note) — so every monster/boss
    // combatant has Tp = MaxTp = 0 and spawns at full Hp.

    /// <summary>
    /// Derives a monster party of <paramref name="size"/> combatants for
    /// <paramref name="partyId"/> in <paramref name="themeId"/> (spec
    /// §12.3 / §15.1, D3): every member gets the archetype vector of the
    /// band containing the party (band0 weak → band2 strong), with
    /// Hp/Atk/Def scaled by <see cref="LevelScaling.StatMultiplier"/>(dungeonLevel)
    /// (rounded half away from zero); the remaining combat parameters are
    /// the band's flat constants. Resistances follow the theme's
    /// <see cref="ThemeDef.ElementalHook"/> (Appendix A.7). Ids are
    /// <c>{partyId}_{i}</c> for i = 0..size−1 (unique within the call);
    /// names cycle the party's §15.8 species ids (flavor); monsters spawn
    /// at full Hp and carry no TP (§9 — the TP economy is deferred).
    /// Deterministic: the same inputs yield equal combatants.
    /// </summary>
    /// <remarks>
    /// The caller's <paramref name="size"/> is trusted as-is — the §12.3
    /// 2–4 party size range is the generator's roll concern
    /// (<see cref="LevelScaling.RollPartySize"/>), not this lookup's; it
    /// must be ≥ 1. <see cref="PartyDef.MinSize"/>/<see cref="PartyDef.MaxSize"/>
    /// are NOT enforced here. Levels ≤ 0 clamp to the base band and levels
    /// &gt; 100 to the top band (<see cref="LevelScaling.StatMultiplier"/>'s
    /// clamps).
    /// </remarks>
    /// <param name="themeId">The dungeon theme id (crypt / ember / frost).</param>
    /// <param name="partyId">The monster party id — must belong to <paramref name="themeId"/>.</param>
    /// <param name="dungeonLevel">The dungeon level the §12.3 stat multiplier scales HP/ATK/DEF with.</param>
    /// <param name="size">The party size — the returned list holds exactly this many combatants (≥ 1).</param>
    /// <returns>The party's combatants, in id order <c>{partyId}_0</c> .. <c>{partyId}_{size−1}</c>.</returns>
    /// <exception cref="KeyNotFoundException">
    /// Unknown <paramref name="themeId"/> — <see cref="ThemeCatalog.ById"/>'s
    /// exception propagates.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="partyId"/> does not belong to the theme, or
    /// <paramref name="size"/> &lt; 1 — the message names the id / value
    /// (the PartyOps/StartingRoster idiom).
    /// </exception>
    public static IReadOnlyList<Combatant> ForParty(string themeId, string partyId, int dungeonLevel, int size)
    {
        ThemeDef theme = ThemeCatalog.ById(themeId); // unknown theme ids throw KeyNotFoundException
        (ThemeBand band, PartyDef party) = ResolveParty(theme, partyId);

        if (size < 1)
        {
            throw new ArgumentException($"Party size must be ≥ 1, got {size}.", nameof(size));
        }

        BandArchetype archetype = ArchetypeFor(band.LevelBandIndex);
        CharacterResistances resistances = HookResistances(theme.ElementalHook);
        int hp = Scaled(archetype.Hp, dungeonLevel);
        int atk = Scaled(archetype.Atk, dungeonLevel);
        int def = Scaled(archetype.Def, dungeonLevel);

        List<Combatant> monsters = new(size);
        for (int i = 0; i < size; i++)
        {
            monsters.Add(new Combatant(
                Id: $"{party.Id}_{i}",
                Name: party.Species[i % party.Species.Count],
                IsPlayer: false,
                IsBoss: false,
                Hp: hp,
                Tp: 0,
                MaxHp: hp,
                MaxTp: 0,
                Agi: archetype.Agi,
                Atk: atk,
                Def: def,
                MDef: archetype.MDef,
                Hit: archetype.Hit,
                Eva: archetype.Eva,
                Crt: archetype.Crt,
                Resistances: resistances));
        }

        return monsters;
    }

    /// <summary>
    /// Derives the ONE boss combatant of <paramref name="bossId"/> in
    /// <paramref name="themeId"/> (spec §12.3 "party size 2–4 (+boss)",
    /// D3): the band-2 archetype times <see cref="LevelScaling.StatMultiplier"/>(dungeonLevel)
    /// times the tunable boss bonus (rounded half away from zero), so its
    /// Hp/Atk/Def are always ≥ a same-level band-0 party member's —
    /// <see cref="IsBoss"/> is true, the name comes from the
    /// <see cref="BossDef"/> and the id IS the boss id (unique within
    /// <see cref="BossCatalog.All"/>). Resistances follow the theme's
    /// <see cref="ThemeDef.ElementalHook"/> (Appendix A.7); the boss
    /// spawns at full Hp and carries no TP (§9 — the TP economy is
    /// deferred). Minions/composition are deferred to the combat design
    /// pass (D3). Deterministic: the same inputs yield an equal combatant.
    /// </summary>
    /// <remarks>
    /// Levels ≤ 0 clamp to the base band and levels &gt; 100 to the top
    /// band (<see cref="LevelScaling.StatMultiplier"/>'s clamps).
    /// </remarks>
    /// <param name="themeId">The dungeon theme id (crypt / ember / frost).</param>
    /// <param name="bossId">The boss id — must belong to <paramref name="themeId"/>.</param>
    /// <param name="dungeonLevel">The dungeon level the §12.3 stat multiplier scales HP/ATK/DEF with.</param>
    /// <returns>A single-element list holding the boss combatant.</returns>
    /// <exception cref="KeyNotFoundException">
    /// Unknown <paramref name="themeId"/> — <see cref="ThemeCatalog.ById"/>'s
    /// exception propagates.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="bossId"/> is unknown, or the boss belongs to
    /// another theme — the message names the id (the PartyOps/StartingRoster
    /// idiom).
    /// </exception>
    public static IReadOnlyList<Combatant> ForBoss(string themeId, string bossId, int dungeonLevel)
    {
        ThemeDef theme = ThemeCatalog.ById(themeId); // unknown theme ids throw KeyNotFoundException

        BossDef boss = BossCatalog.All.FirstOrDefault(b => b.Id == bossId)
            ?? throw new ArgumentException($"Unknown boss id '{bossId}'.", nameof(bossId));

        if (boss.ThemeId != theme.Id)
        {
            throw new ArgumentException(
                $"Boss '{bossId}' belongs to theme '{boss.ThemeId}', not '{theme.Id}'.", nameof(bossId));
        }

        BandArchetype archetype = Band2; // D3: bosses are band-2 archetypes
        CharacterResistances resistances = HookResistances(theme.ElementalHook);
        int hp = Scaled(archetype.Hp, dungeonLevel, BossHpBonus);
        int atk = Scaled(archetype.Atk, dungeonLevel, BossStatBonus);
        int def = Scaled(archetype.Def, dungeonLevel, BossStatBonus);

        return
        [
            new Combatant(
                Id: boss.Id,
                Name: boss.Name,
                IsPlayer: false,
                IsBoss: true,
                Hp: hp,
                Tp: 0,
                MaxHp: hp,
                MaxTp: 0,
                Agi: archetype.Agi,
                Atk: atk,
                Def: def,
                MDef: archetype.MDef,
                Hit: archetype.Hit,
                Eva: archetype.Eva,
                Crt: archetype.Crt,
                Resistances: resistances),
        ];
    }

    /// <summary>
    /// Finds the <see cref="PartyDef"/> with <c>Id == partyId</c> among
    /// <paramref name="theme"/>'s bands and returns it together with its
    /// band. Throws <see cref="ArgumentException"/> naming the id when the
    /// party does not belong to the theme (the PartyOps/StartingRoster
    /// idiom).
    /// </summary>
    private static (ThemeBand Band, PartyDef Party) ResolveParty(ThemeDef theme, string partyId)
    {
        foreach (ThemeBand band in theme.Bands)
        {
            foreach (PartyDef party in band.Parties)
            {
                if (party.Id == partyId)
                {
                    return (band, party);
                }
            }
        }

        throw new ArgumentException(
            $"Unknown party id '{partyId}' for theme '{theme.Id}'.", nameof(partyId));
    }

    /// <summary>
    /// The archetype vector of theme band <paramref name="levelBandIndex"/>
    /// (0..2 — §15.1: every v1 theme has exactly 3 bands).
    /// </summary>
    private static BandArchetype ArchetypeFor(int levelBandIndex) => levelBandIndex switch
    {
        0 => Band0,
        1 => Band1,
        2 => Band2,
        _ => throw new ArgumentException(
            $"Level band index must be 0..2 (spec §15.1), got {levelBandIndex}.", nameof(levelBandIndex)),
    };

    /// <summary>
    /// The placeholder resistances of a theme's elemental hook (Appendix
    /// A.7): crypt "holy_dark" → Holy+Dark, ember "fire" → Fire, frost
    /// "ice" → Ice, at <see cref="ElementalResistanceMagnitude"/>; every
    /// other axis stays 0. Unknown hooks throw ArgumentException (the
    /// vocabulary is the three v1 hooks — the RaceModifiers-style
    /// validation idiom).
    /// </summary>
    private static CharacterResistances HookResistances(string elementalHook) => elementalHook switch
    {
        "holy_dark" => new CharacterResistances(
            0, 0, 0, 0, 0, 0, ElementalResistanceMagnitude, ElementalResistanceMagnitude),
        "fire" => new CharacterResistances(
            0, 0, 0, ElementalResistanceMagnitude, 0, 0, 0, 0),
        "ice" => new CharacterResistances(
            0, 0, 0, 0, ElementalResistanceMagnitude, 0, 0, 0),
        _ => throw new ArgumentException(
            $"Unknown elemental hook '{elementalHook}' (spec Appendix A.7).", nameof(elementalHook)),
    };

    /// <summary>
    /// Scales a base stat (Hp/Atk/Def) by the dungeon level multiplier
    /// (§12.3 — <see cref="LevelScaling.StatMultiplier"/>) times an extra
    /// multiplier (the boss bonus; 1.0 for party members), rounded half
    /// away from zero to the nearest int.
    /// </summary>
    private static int Scaled(int baseStat, int dungeonLevel, double extraMultiplier = 1.0) =>
        (int)Math.Round(LevelScaling.ScaleStat(baseStat, dungeonLevel) * extraMultiplier,
            MidpointRounding.AwayFromZero);
}