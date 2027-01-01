using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Combat;

// Monster stats come from band archetypes (no per-species table), scaled
// by dungeon level for HP/ATK/DEF only; other parameters are flat per band.
// Bosses are one elite band-2 combatant with a bonus. Resistances follow
// the theme's elemental hook.

/// <summary>Derives deterministic monster combatants from band archetypes scaled by dungeon level.</summary>
public static class MonsterStats
{
    // Band archetypes are the only stat source; Hp/Atk/Def are level-scaled, the rest flat.
    private sealed record BandArchetype(int Hp, int Atk, int Def, int MDef, int Hit, int Eva, int Crt, int Agi);

    // Band archetypes, weak to strong (0, 1, 2); every field increases with band.
    private static readonly BandArchetype Band0 =
        new(Hp: 22, Atk: 9, Def: 3, MDef: 2, Hit: 60, Eva: 5, Crt: 3, Agi: 5);
    private static readonly BandArchetype Band1 =
        new(Hp: 52, Atk: 19, Def: 8, MDef: 4, Hit: 65, Eva: 9, Crt: 5, Agi: 8);
    private static readonly BandArchetype Band2 =
        new(Hp: 92, Atk: 27, Def: 15, MDef: 6, Hit: 70, Eva: 12, Crt: 7, Agi: 10);

    // Boss: HP bonus 3.0 (multi-round pool) vs stat bonus 1.4, decoupling durability from lethality.
    private const double BossHpBonus = 3.0;
    private const double BossStatBonus = 1.4;

    // Resistance on the theme hook's axes only (10%: bounded caster tax, well below the 90% cap).
    private const int ElementalResistanceMagnitude = 10;

    // Monsters carry no TP: Tp = MaxTp = 0, spawn at full Hp.

    /// <summary>Party of size combatants using the band archetype, with Hp/Atk/Def level-scaled. Size is trusted as-is (must be >= 1); ids are {partyId}_{i}.</summary>
    public static IReadOnlyList<Combatant> ForParty(string themeId, string partyId, int dungeonLevel, int size)
    {
        ThemeDef theme = ThemeCatalog.ById(themeId);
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

    /// <summary>Single boss combatant: band-2 archetype, level-scaled, with the boss bonus. Returns a one-element list.</summary>
    public static IReadOnlyList<Combatant> ForBoss(string themeId, string bossId, int dungeonLevel)
    {
        ThemeDef theme = ThemeCatalog.ById(themeId);

        BossDef boss = BossCatalog.All.FirstOrDefault(b => b.Id == bossId)
            ?? throw new ArgumentException($"Unknown boss id '{bossId}'.", nameof(bossId));

        if (boss.ThemeId != theme.Id)
        {
            throw new ArgumentException(
                $"Boss '{bossId}' belongs to theme '{boss.ThemeId}', not '{theme.Id}'.", nameof(bossId));
        }

        BandArchetype archetype = Band2;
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

    /// <summary>Finds the party in the theme's bands, or throws naming the id.</summary>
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

    /// <summary>Archetype for band index 0..2.</summary>
    private static BandArchetype ArchetypeFor(int levelBandIndex) => levelBandIndex switch
    {
        0 => Band0,
        1 => Band1,
        2 => Band2,
        _ => throw new ArgumentException(
            $"Level band index must be 0..2 (spec §15.1), got {levelBandIndex}.", nameof(levelBandIndex)),
    };

    /// <summary>Resistances on the hook's axes only (holy_dark, fire, ice); unknown hooks throw.</summary>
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

    /// <summary>Level-scales a base stat, times an extra multiplier (boss bonus), rounded away from zero.</summary>
    private static int Scaled(int baseStat, int dungeonLevel, double extraMultiplier = 1.0) =>
        (int)Math.Round(LevelScaling.ScaleStat(baseStat, dungeonLevel) * extraMultiplier,
            MidpointRounding.AwayFromZero);
}