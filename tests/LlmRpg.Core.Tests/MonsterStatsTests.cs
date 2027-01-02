using LlmRpg.Core.Combat;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

/// <summary>
/// T3.1 suite — combatants and monster stats (spec §9 / §12.3 / Appendix
/// A.7): <see cref="Combatant.FromCharacter"/>'s projection of a persisted
/// Character (derived stats, pools clamped to the maxes, determinism),
/// <see cref="MonsterStats.ForParty"/> over every v1 party (size
/// respected, Hp/Atk/Def grow with the dungeon level while the flat
/// fields stay put, hook-mapped resistances, unique ids, band0 → band2
/// archetypes), and <see cref="MonsterStats.ForBoss"/> (single elite,
/// named from the BossDef, ≥ a same-level band-0 member's stats), plus
/// the throw cases for unknown theme/party/boss ids. Per D7 the
/// assertions are invariants, bounds and determinism — never formula
/// outputs.
/// </summary>
public static class MonsterStatsTests
{
    public static void Run()
    {
        FromCharacterProjectsTheDerivedStats();
        FromCharacterClampsPoolsToMax();
        FromCharacterIsDeterministic();
        ForPartyRespectsTheRequestedSize();
        ForPartyStatsGrowWithDungeonLevel();
        ForPartyResistancesFollowTheElementalHook();
        ForPartyIdsAreUniqueAndShaped();
        BandArchetypesScaleWeakToStrong();
        ForBossIsASingleEliteNamedFromTheDef();
        BossStatsOutclassABand0Member();
        UnknownIdsThrowNamingThem();
        InvalidSizeThrows();
        BandOrderingHoldsAtRetunedLevels();
        AllThemesPartiesAndBossesResolve();
        ForRosterBuildsFromMembersInSlotOrder();
        ForRosterSpeciesCyclingMatchesForParty();
        ForRosterBossDelegatesToForBoss();
        ForRosterBossWithMinionsUsesBand2WithoutBonus();
        ForRosterValidationThrows();
    }

    private static void FromCharacterProjectsTheDerivedStats()
    {
        // Fixture: an elf mage at level 11 with catalog equipment — a
        // mid-level, attribute-rich character (ProgressionTests' fixture
        // idiom; the equipment ids are real ItemCatalog entries because
        // Progression resolves them).
        Character c = MakeCharacter(
            race: "elf",
            classId: "mage",
            level: 11,
            hp: 12,
            tp: 8,
            equipment: new CharacterEquipment("training_sword", null, "leather_cap", null, "copper_ring"));

        Combatant m = Combatant.FromCharacter(c);
        CharacterAttributes attrs = Progression.Attributes(c);
        DerivedStats derived = Progression.Derive(c);

        Checks.Equal(c.Id, m.Id, "Id comes from the character");
        Checks.Equal(c.Name, m.Name, "Name comes from the character");
        Checks.True(m.IsPlayer, "IsPlayer is true for a character projection");
        Checks.True(!m.IsBoss, "IsBoss is false for a character projection");
        Checks.Equal(attrs.Agi, m.Agi, "Agi comes from Progression.Attributes");
        Checks.Equal(derived.Atk, m.Atk, "Atk comes from Progression.Derive");
        Checks.Equal(derived.Def, m.Def, "Def comes from Progression.Derive");
        Checks.Equal(derived.MDef, m.MDef, "MDef comes from Progression.Derive");
        Checks.Equal(derived.Hit, m.Hit, "Hit comes from Progression.Derive");
        Checks.Equal(derived.Eva, m.Eva, "Eva comes from Progression.Derive");
        Checks.Equal(derived.Crt, m.Crt, "Crt comes from Progression.Derive");
        Checks.Equal(derived.MaxHp, m.MaxHp, "MaxHp comes from Progression.Derive");
        Checks.Equal(derived.MaxTp, m.MaxTp, "MaxTp comes from Progression.Derive");
        Checks.True(m.MaxHp > 0, "MaxHp > 0");
        Checks.True(m.MaxTp > 0, "MaxTp > 0");
        Checks.Equal(c.Resistances, m.Resistances, "Resistances carry over from the character");
        Checks.Equal(c.Hp, m.Hp, "a current Hp within the pool carries over");
        Checks.Equal(c.Tp, m.Tp, "a current Tp within the pool carries over");
    }

    private static void FromCharacterClampsPoolsToMax()
    {
        Character c = MakeCharacter(classId: "fighter", level: 5);
        DerivedStats derived = Progression.Derive(c);

        // Pools above the derived maxes clamp down to them.
        Character over = c with { Hp = derived.MaxHp + 50, Tp = derived.MaxTp + 50 };
        Combatant clamped = Combatant.FromCharacter(over);
        Checks.Equal(derived.MaxHp, clamped.Hp, "an Hp above the max clamps to MaxHp");
        Checks.Equal(derived.MaxTp, clamped.Tp, "a Tp above the max clamps to MaxTp");

        // Pools within the maxes carry over untouched.
        Character hurt = c with { Hp = derived.MaxHp - 3, Tp = derived.MaxTp - 2 };
        Combatant kept = Combatant.FromCharacter(hurt);
        Checks.Equal(derived.MaxHp - 3, kept.Hp, "an Hp within the pool is kept");
        Checks.Equal(derived.MaxTp - 2, kept.Tp, "a Tp within the pool is kept");
    }

    private static void FromCharacterIsDeterministic()
    {
        Character c = MakeCharacter(
            race: "halfling",
            classId: "thief",
            level: 12,
            exp: 300,
            equipment: new CharacterEquipment(null, null, "leather_cap", "leather_armor", "copper_ring"));

        // Same character → equal combatant (records compare by value).
        Checks.Equal(Combatant.FromCharacter(c), Combatant.FromCharacter(c),
            "FromCharacter is deterministic");

        // Identically constructed characters → equal combatants.
        Character twin = MakeCharacter(
            race: "halfling",
            classId: "thief",
            level: 12,
            exp: 300,
            equipment: new CharacterEquipment(null, null, "leather_cap", "leather_armor", "copper_ring"));
        Checks.Equal(Combatant.FromCharacter(c), Combatant.FromCharacter(twin),
            "equal characters give equal combatants");

        // The T1.5 roll path projects cleanly too: a rolled level-1
        // character becomes a player combatant with positive pools.
        Character rolled = CharacterRoll.Roll(new SeededRng(20261221), "char_roll", "Rolled");
        Combatant rm = Combatant.FromCharacter(rolled);
        Checks.True(rm.IsPlayer, "a rolled character projects as a player combatant");
        Checks.True(!rm.IsBoss, "a rolled character is not a boss");
        Checks.True(rm.MaxHp > 0, "a rolled character has MaxHp > 0");
        Checks.True(rm.MaxTp > 0, "a rolled character has MaxTp > 0");
        Checks.Equal(rolled.Hp, rm.Hp, "a rolled character's Hp carries over (within the pool)");
    }

    private static void ForPartyRespectsTheRequestedSize()
    {
        // Every v1 party (3 themes × 3 bands × 3 parties), at the §12.3
        // party size bounds 2 and 4 plus a middle 3: the returned list
        // count equals the requested size, and every member is a
        // non-player, non-boss combatant with positive stats and a full
        // pool. NOTE the caller's size is trusted as-is (no MinSize/
        // MaxSize clamping) — size 4 on a MaxSize-2 party still returns 4.
        ForEachParty((theme, _, party) =>
        {
            foreach (int size in new[] { 2, 3, 4 })
            {
                IReadOnlyList<Combatant> monsters =
                    MonsterStats.ForParty(theme.Id, party.Id, 10, size);
                string where = $"{theme.Id}/{party.Id}@size{size}";

                Checks.Equal(size, monsters.Count, $"{where}: size respected");
                foreach (Combatant m in monsters)
                {
                    Checks.True(!m.IsPlayer, $"{where}: monster is not a player");
                    Checks.True(!m.IsBoss, $"{where}: monster is not a boss");
                    Checks.True(m.MaxHp > 0, $"{where}: MaxHp > 0");
                    Checks.Equal(m.MaxHp, m.Hp, $"{where}: monster spawns at full Hp");
                    Checks.Equal(0, m.Tp, $"{where}: monster carries no Tp (deferred economy)");
                    Checks.Equal(0, m.MaxTp, $"{where}: monster has no Tp pool (deferred economy)");
                    Checks.True(m.Atk > 0, $"{where}: Atk > 0");
                    Checks.True(m.Def >= 0, $"{where}: Def >= 0");
                    Checks.True(m.MDef >= 0, $"{where}: MDef >= 0");
                    Checks.True(m.Hit > 0, $"{where}: Hit > 0");
                    Checks.True(m.Eva >= 0, $"{where}: Eva >= 0");
                    Checks.True(m.Crt >= 0, $"{where}: Crt >= 0");
                    Checks.True(m.Agi > 0, $"{where}: Agi > 0");
                    Checks.NotNull(m.Resistances, $"{where}: resistances present");
                    Checks.True(m.Name.Length > 0, $"{where}: monster has a name");
                }
            }
        });
    }

    private static void ForPartyStatsGrowWithDungeonLevel()
    {
        // §12.3: the dungeon level stat multiplier applies to HP/ATK/DEF —
        // at Lv 15 (×1.6) vs Lv 25 (×2.4) every member's Hp/Atk/Def must
        // be strictly higher at 25, while the flat per-band fields
        // (Agi/MDef/Hit/Eva/Crt) stay equal (the multiplier scales only
        // HP/ATK/DEF).
        ForEachParty((theme, _, party) =>
        {
            IReadOnlyList<Combatant> low = MonsterStats.ForParty(theme.Id, party.Id, 15, 2);
            IReadOnlyList<Combatant> high = MonsterStats.ForParty(theme.Id, party.Id, 25, 2);
            string where = $"{theme.Id}/{party.Id}";

            for (int i = 0; i < low.Count; i++)
            {
                Checks.True(high[i].Hp > low[i].Hp, $"{where} member {i}: Hp grows 15 → 25");
                Checks.True(high[i].Atk > low[i].Atk, $"{where} member {i}: Atk grows 15 → 25");
                Checks.True(high[i].Def > low[i].Def, $"{where} member {i}: Def grows 15 → 25");
                Checks.Equal(low[i].Agi, high[i].Agi, $"{where} member {i}: Agi is flat across levels");
                Checks.Equal(low[i].MDef, high[i].MDef, $"{where} member {i}: MDef is flat across levels");
                Checks.Equal(low[i].Hit, high[i].Hit, $"{where} member {i}: Hit is flat across levels");
                Checks.Equal(low[i].Eva, high[i].Eva, $"{where} member {i}: Eva is flat across levels");
                Checks.Equal(low[i].Crt, high[i].Crt, $"{where} member {i}: Crt is flat across levels");
            }
        });
    }

    private static void ForPartyResistancesFollowTheElementalHook()
    {
        // Appendix A.7: the theme's ElementalHook names its elemental
        // resistance axes — crypt "holy_dark" → Holy+Dark, ember "fire" →
        // Fire, frost "ice" → Ice — at placeholder magnitudes; every
        // other axis stays 0.
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            PartyDef party = theme.Bands[0].Parties[0];
            Combatant m = MonsterStats.ForParty(theme.Id, party.Id, 10, 1)[0];
            CheckHookResistances(m.Resistances, theme.ElementalHook, $"{theme.Id} ({theme.ElementalHook})");
        }
    }

    private static void ForPartyIdsAreUniqueAndShaped()
    {
        // Ids are {partyId}_{i} for i = 0..size−1 — unique within the
        // call and shaped per the card's contract.
        ForEachParty((theme, _, party) =>
        {
            IReadOnlyList<Combatant> monsters = MonsterStats.ForParty(theme.Id, party.Id, 10, 4);
            HashSet<string> ids = new(StringComparer.Ordinal);

            for (int i = 0; i < monsters.Count; i++)
            {
                ids.Add(monsters[i].Id);
                Checks.Equal($"{party.Id}_{i}", monsters[i].Id,
                    $"{party.Id}: id {i} carries the <partyId>_{i} shape");
            }

            Checks.Equal(4, ids.Count, $"{party.Id}: the {monsters.Count} ids are unique");
        });
    }

    private static void BandArchetypesScaleWeakToStrong()
    {
        // D3: the three band archetype vectors go weak → strong. At one
        // level, a band-1 party's member outclasses a band-0 one and a
        // band-2 party's member outclasses a band-1 one on the scaled
        // stats (Hp/Atk/Def).
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            PartyDef weak = theme.Bands[0].Parties[0];
            PartyDef mid = theme.Bands[1].Parties[0];
            PartyDef strong = theme.Bands[2].Parties[0];

            Combatant a = MonsterStats.ForParty(theme.Id, weak.Id, 10, 1)[0];
            Combatant b = MonsterStats.ForParty(theme.Id, mid.Id, 10, 1)[0];
            Combatant c = MonsterStats.ForParty(theme.Id, strong.Id, 10, 1)[0];
            string where = theme.Id;

            Checks.True(b.Hp > a.Hp && c.Hp > b.Hp, $"{where}: Hp band0 < band1 < band2");
            Checks.True(b.Atk > a.Atk && c.Atk > b.Atk, $"{where}: Atk band0 < band1 < band2");
            Checks.True(b.Def > a.Def && c.Def > b.Def, $"{where}: Def band0 < band1 < band2");
        }
    }

    private static void ForBossIsASingleEliteNamedFromTheDef()
    {
        foreach (BossDef boss in BossCatalog.All)
        {
            IReadOnlyList<Combatant> combatants = MonsterStats.ForBoss(boss.ThemeId, boss.Id, 12);
            string where = boss.Id;

            Checks.Equal(1, combatants.Count, $"{where}: one combatant");
            Combatant b = combatants[0];
            Checks.True(b.IsBoss, $"{where}: IsBoss");
            Checks.True(!b.IsPlayer, $"{where}: not a player");
            Checks.Equal(boss.Name, b.Name, $"{where}: name from the BossDef");
            Checks.Equal(boss.Id, b.Id, $"{where}: id is the boss id");
            Checks.True(b.MaxHp > 0, $"{where}: MaxHp > 0");
            Checks.True(b.Atk > 0, $"{where}: Atk > 0");
            Checks.True(b.Def >= 0, $"{where}: Def >= 0");
            Checks.Equal(b.MaxHp, b.Hp, $"{where}: boss spawns at full Hp");

            // Deterministic: the same call yields an equal record.
            Checks.Equal(b, MonsterStats.ForBoss(boss.ThemeId, boss.Id, 12)[0],
                $"{where}: ForBoss is deterministic");

            // Resistances follow the theme's hook (same mapping as parties).
            ThemeDef theme = ThemeCatalog.ById(boss.ThemeId);
            CheckHookResistances(b.Resistances, theme.ElementalHook, $"{where} ({theme.ElementalHook})");
        }
    }

    private static void BossStatsOutclassABand0Member()
    {
        // §12.3 "party size 2–4 (+boss)": the boss must outclass a
        // same-level band-0 party member on the scaled stats (Hp/Atk/Def)
        // — the band-2 archetype plus the boss bonus guarantees it at
        // every level band (×1.0 / ×1.6 / ×3.4 / ×4.2).
        foreach (BossDef boss in BossCatalog.All)
        {
            ThemeDef theme = ThemeCatalog.ById(boss.ThemeId);
            PartyDef band0 = theme.Bands[0].Parties[0];

            foreach (int level in new[] { 5, 15, 30, 60 })
            {
                Combatant member = MonsterStats.ForParty(theme.Id, band0.Id, level, 1)[0];
                Combatant b = MonsterStats.ForBoss(boss.ThemeId, boss.Id, level)[0];
                string where = $"{boss.Id}@{level} vs {band0.Id}@{level}";

                Checks.True(b.Hp >= member.Hp, $"{where}: boss Hp ≥ band-0 member");
                Checks.True(b.Atk >= member.Atk, $"{where}: boss Atk ≥ band-0 member");
                Checks.True(b.Def >= member.Def, $"{where}: boss Def ≥ band-0 member");
            }
        }
    }

    private static void UnknownIdsThrowNamingThem()
    {
        // Unknown theme → ThemeCatalog.ById's KeyNotFoundException (both
        // lookups resolve the theme first).
        Checks.True(Throws<KeyNotFoundException>(
            () => MonsterStats.ForParty("no_such_theme", "crypt_band0_vermin", 10, 2)),
            "ForParty: unknown theme id throws KeyNotFoundException");
        Checks.True(Throws<KeyNotFoundException>(
            () => MonsterStats.ForBoss("no_such_theme", "skeleton_warlord", 10)),
            "ForBoss: unknown theme id throws KeyNotFoundException");

        // Unknown party id → ArgumentException naming it (the PartyOps/
        // StartingRoster idiom).
        ThrowsNaming<ArgumentException>(
            () => MonsterStats.ForParty("crypt", "no_such_party", 10, 2),
            "no_such_party", "ForParty: unknown party id");

        // A party that exists but belongs to ANOTHER theme → same idiom.
        ThrowsNaming<ArgumentException>(
            () => MonsterStats.ForParty("crypt", "ember_band0_imps", 10, 2),
            "ember_band0_imps", "ForParty: another theme's party id");

        // Unknown boss id / a boss of another theme.
        ThrowsNaming<ArgumentException>(
            () => MonsterStats.ForBoss("crypt", "no_such_boss", 10),
            "no_such_boss", "ForBoss: unknown boss id");
        ThrowsNaming<ArgumentException>(
            () => MonsterStats.ForBoss("ember", "skeleton_warlord", 10),
            "skeleton_warlord", "ForBoss: boss of another theme");
    }

    private static void InvalidSizeThrows()
    {
        // The size must be ≥ 1 — a 0 or negative party size throws
        // ArgumentException (the generator rolls 2–4 via
        // LevelScaling.RollPartySize; this lookup trusts the caller's
        // size but validates it).
        Checks.True(Throws<ArgumentException>(
            () => MonsterStats.ForParty("crypt", "crypt_band0_vermin", 10, 0)),
            "ForParty: size 0 throws ArgumentException");
        Checks.True(Throws<ArgumentException>(
            () => MonsterStats.ForParty("crypt", "crypt_band0_vermin", 10, -1)),
            "ForParty: negative size throws ArgumentException");
    }

    /// <summary>
    /// Runs <paramref name="body"/> over every v1 party (3 themes × 3
    /// bands × 3 parties — <see cref="ThemeCatalog.V1"/>), passing the
    /// theme, the band containing the party and the party itself.
    /// </summary>
    private static void ForEachParty(Action<ThemeDef, ThemeBand, PartyDef> body)
    {
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef party in band.Parties)
                {
                    body(theme, band, party);
                }
            }
        }
    }

    /// <summary>
    /// Asserts the hook-mapped resistances of <paramref name="r"/> against
    /// <paramref name="hook"/> (Appendix A.7): the hook's axes are
    /// positive, every other axis (physical AND off-hook elemental) is 0.
    /// </summary>
    private static void CheckHookResistances(CharacterResistances r, string hook, string where)
    {
        Checks.True(hook is "holy_dark" or "fire" or "ice",
            $"{where}: the v1 hook vocabulary");

        // The physical axes stay 0 on every theme — only the hook axes move.
        Checks.Equal(0, r.Slash, $"{where}: Slash off-hook");
        Checks.Equal(0, r.Blunt, $"{where}: Blunt off-hook");
        Checks.Equal(0, r.Pierce, $"{where}: Pierce off-hook");

        switch (hook)
        {
            case "holy_dark":
                Checks.True(r.Holy > 0, $"{where}: Holy on-hook");
                Checks.True(r.Dark > 0, $"{where}: Dark on-hook");
                Checks.Equal(0, r.Fire, $"{where}: Fire off-hook");
                Checks.Equal(0, r.Ice, $"{where}: Ice off-hook");
                Checks.Equal(0, r.Volt, $"{where}: Volt off-hook");
                break;
            case "fire":
                Checks.True(r.Fire > 0, $"{where}: Fire on-hook");
                Checks.Equal(0, r.Ice, $"{where}: Ice off-hook");
                Checks.Equal(0, r.Volt, $"{where}: Volt off-hook");
                Checks.Equal(0, r.Holy, $"{where}: Holy off-hook");
                Checks.Equal(0, r.Dark, $"{where}: Dark off-hook");
                break;
            case "ice":
                Checks.True(r.Ice > 0, $"{where}: Ice on-hook");
                Checks.Equal(0, r.Fire, $"{where}: Fire off-hook");
                Checks.Equal(0, r.Volt, $"{where}: Volt off-hook");
                Checks.Equal(0, r.Holy, $"{where}: Holy off-hook");
                Checks.Equal(0, r.Dark, $"{where}: Dark off-hook");
                break;
        }
    }

    /// <summary>True when <paramref name="action"/> throws <typeparamref name="TException"/>.</summary>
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
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message contains <paramref name="id"/>; a missing throw or a
    /// different exception type is recorded as a failure (never crashes the
    /// suite run — the PartyTests idiom).
    /// </summary>
    private static void ThrowsNaming<TException>(Action action, string id, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
        }
        catch (TException ex)
        {
            Checks.True(ex.Message.Contains(id, StringComparison.Ordinal),
                $"{what}: the message names \"{id}\" (got: {ex.Message})");
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// T2.2 criterion 3 — at the retuned bands the weak → strong ordering
    /// stays strict (band0 &lt; band1 &lt; band2 on Hp/Atk/Def) at equal
    /// level across levels {3, 15, 30}. (The Lv 15 → 25 strict growth,
    /// hook-resistance and boss ≥ band-0 assertions live in the existing
    /// tests above and stay green unchanged.)
    /// </summary>
    private static void BandOrderingHoldsAtRetunedLevels()
    {
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            PartyDef weak = theme.Bands[0].Parties[0];
            PartyDef mid = theme.Bands[1].Parties[0];
            PartyDef strong = theme.Bands[2].Parties[0];

            foreach (int level in new[] { 3, 15, 30 })
            {
                Combatant a = MonsterStats.ForParty(theme.Id, weak.Id, level, 1)[0];
                Combatant b = MonsterStats.ForParty(theme.Id, mid.Id, level, 1)[0];
                Combatant c = MonsterStats.ForParty(theme.Id, strong.Id, level, 1)[0];
                string where = $"{theme.Id}@{level}";

                Checks.True(b.Hp > a.Hp && c.Hp > b.Hp, $"{where}: Hp band0 < band1 < band2");
                Checks.True(b.Atk > a.Atk && c.Atk > b.Atk, $"{where}: Atk band0 < band1 < band2");
                Checks.True(b.Def > a.Def && c.Def > b.Def, $"{where}: Def band0 < band1 < band2");
            }
        }
    }

    /// <summary>
    /// T2.2 criterion 3 — all 3 themes × 9 parties and all 9 bosses resolve
    /// at the retuned bands; ForParty/ForBoss stay deterministic (equal
    /// inputs yield equal combatants).
    /// </summary>
    private static void AllThemesPartiesAndBossesResolve()
    {
        int themes = 0;
        int parties = 0;
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            themes++;
            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef party in band.Parties)
                {
                    parties++;
                    IReadOnlyList<Combatant> member = MonsterStats.ForParty(theme.Id, party.Id, 10, 2);
                    Checks.Equal(2, member.Count,
                        $"{theme.Id}/{party.Id}: party resolves with the requested size");
                    Checks.Equal(member[0], MonsterStats.ForParty(theme.Id, party.Id, 10, 2)[0],
                        $"{theme.Id}/{party.Id}: ForParty is deterministic");
                }
            }
        }

        Checks.Equal(12, themes, "all 12 themes resolve");
        Checks.Equal(111, parties, "all 12 themes parties resolve");

        int bosses = 0;
        foreach (BossDef boss in BossCatalog.All)
        {
            bosses++;
            IReadOnlyList<Combatant> elite = MonsterStats.ForBoss(boss.ThemeId, boss.Id, 10);
            Checks.Equal(1, elite.Count, $"{boss.Id}: single elite resolves");
            Checks.Equal(elite[0], MonsterStats.ForBoss(boss.ThemeId, boss.Id, 10)[0],
                $"{boss.Id}: ForBoss is deterministic");
        }

        Checks.Equal(36, bosses, "all 36 bosses resolve");
    }

    /// <summary>ForRoster uses each member's stored name in slot order and
    /// <c>{templateId}_{i}</c> ids, with the template's band stats.</summary>
    private static void ForRosterBuildsFromMembersInSlotOrder()
    {
        PartyRoster roster = new("f0_2_1", "crypt_band0_vermin", 10,
            [new RosterMember("Ratling", false), new RosterMember("Cave Bat", false)]);
        IReadOnlyList<Combatant> monsters = MonsterStats.ForRoster("crypt", roster, 10);
        Checks.Equal(2, monsters.Count, "ForRoster: one combatant per member");
        Checks.Equal("Ratling", monsters[0].Name, "ForRoster: slot 0 name from the member");
        Checks.Equal("Cave Bat", monsters[1].Name, "ForRoster: slot 1 name from the member");
        Checks.Equal("crypt_band0_vermin_0", monsters[0].Id, "ForRoster: slot 0 id");
        Checks.Equal("crypt_band0_vermin_1", monsters[1].Id, "ForRoster: slot 1 id");
        Checks.True(monsters.All(m => !m.IsBoss && !m.IsPlayer), "ForRoster: members are non-boss enemies");
        // Band stats match the equivalent ForParty member.
        Combatant reference = MonsterStats.ForParty("crypt", "crypt_band0_vermin", 10, 1)[0];
        Checks.Equal(reference.Hp, monsters[0].Hp, "ForRoster: Hp matches the band archetype");
        Checks.Equal(reference.Atk, monsters[0].Atk, "ForRoster: Atk matches the band archetype");
        Checks.Equal(reference.Def, monsters[0].Def, "ForRoster: Def matches the band archetype");
    }

    /// <summary>A species-cycled roster (the generator's construction)
    /// composes exactly like ForParty at the same size, for every party.</summary>
    private static void ForRosterSpeciesCyclingMatchesForParty()
    {
        ForEachParty((theme, _, party) =>
        {
            foreach (int size in new[] { party.MinSize, party.MaxSize })
            {
                PartyRoster roster = new($"f0_1_1", party.Id, 10,
                    Enumerable.Range(0, size).Select(i =>
                        new RosterMember(party.Species[i % party.Species.Count], IsBoss: false)).ToArray());
                IReadOnlyList<Combatant> fromRoster = MonsterStats.ForRoster(theme.Id, roster, 10);
                IReadOnlyList<Combatant> fromParty = MonsterStats.ForParty(theme.Id, party.Id, 10, size);
                string where = $"{theme.Id}/{party.Id}@size{size}";
                Checks.Equal(fromParty.Count, fromRoster.Count, $"{where}: counts match");
                for (int i = 0; i < fromParty.Count; i++)
                {
                    Checks.Equal(fromParty[i], fromRoster[i], $"{where}: combatant {i} matches ForParty");
                }
            }
        });
    }

    /// <summary>A boss-only roster delegates to ForBoss (band-2 + bonus),
    /// whether TemplateId carries the boss_ prefix or not.</summary>
    private static void ForRosterBossDelegatesToForBoss()
    {
        foreach (BossDef boss in BossCatalog.All)
        {
            PartyRoster prefixed = new("f0_3_1", "boss_" + boss.Id, 12,
                [new RosterMember(boss.Name, IsBoss: true)]);
            Checks.Equal(MonsterStats.ForBoss(boss.ThemeId, boss.Id, 12)[0],
                MonsterStats.ForRoster(boss.ThemeId, prefixed, 12)[0],
                $"{boss.Id}: prefixed boss roster equals ForBoss");
            PartyRoster bare = prefixed with { TemplateId = boss.Id };
            Checks.Equal(MonsterStats.ForBoss(boss.ThemeId, boss.Id, 12)[0],
                MonsterStats.ForRoster(boss.ThemeId, bare, 12)[0],
                $"{boss.Id}: bare-id boss roster equals ForBoss");
        }
    }

    /// <summary>ForRoster boss + minions: slot 0 is the ForBoss elite
    /// (band-2 + boss bonus); minions are band-2 WITHOUT the bonus,
    /// IsBoss=false, named per roster member (species cycling), with ids
    /// <c>{templateId}_{i}</c>. Boss-only rosters still delegate to
    /// ForBoss (see ForRosterBossDelegatesToForBoss).</summary>
    private static void ForRosterBossWithMinionsUsesBand2WithoutBonus()
    {
        foreach (BossDef boss in BossCatalog.All.Where(b => b.MinionSpecies is { Count: > 0 } && b.MinionCountMax > 0))
        {
            // Max minions, species-cycled from slot 1.
            IReadOnlyList<string> species = boss.MinionSpecies!;
            var members = new List<RosterMember> { new(boss.Name, IsBoss: true) };
            for (int i = 0; i < boss.MinionCountMax; i++)
            {
                members.Add(new RosterMember(species[i % species.Count], IsBoss: false));
            }
            PartyRoster roster = new("f0_3_1", "boss_" + boss.Id, 12, members);
            IReadOnlyList<Combatant> monsters = MonsterStats.ForRoster(boss.ThemeId, roster, 12);
            string where = $"{boss.Id} boss+minions";
            Checks.Equal(members.Count, monsters.Count, $"{where}: one combatant per member");
            Checks.Equal(MonsterStats.ForBoss(boss.ThemeId, boss.Id, 12)[0], monsters[0],
                $"{where}: slot 0 equals ForBoss (band-2 + bonus)");
            Checks.True(monsters[0].IsBoss, $"{where}: slot 0 is the boss");

            // Reference band-2 stats without bonus: a band-2 party member.
            PartyDef band2Party = ThemeCatalog.ById(boss.ThemeId).Bands
                .First(b => b.LevelBandIndex == 2).Parties[0];
            Combatant band2Ref = MonsterStats.ForParty(boss.ThemeId, band2Party.Id, 12, 1)[0];
            for (int i = 1; i < monsters.Count; i++)
            {
                Checks.True(!monsters[i].IsBoss && !monsters[i].IsPlayer, $"{where}: minion {i} is a non-boss enemy");
                Checks.Equal(members[i].Name, monsters[i].Name, $"{where}: minion {i} name from the roster member");
                Checks.Equal($"boss_{boss.Id}_{i}", monsters[i].Id, $"{where}: minion {i} id");
                Checks.Equal(band2Ref.Hp, monsters[i].Hp, $"{where}: minion {i} Hp is band-2 without bonus");
                Checks.Equal(band2Ref.Atk, monsters[i].Atk, $"{where}: minion {i} Atk is band-2 without bonus");
                Checks.Equal(band2Ref.Def, monsters[i].Def, $"{where}: minion {i} Def is band-2 without bonus");
                Checks.True(monsters[i].Hp < monsters[0].Hp && monsters[i].Atk < monsters[0].Atk
                    && monsters[i].Def < monsters[0].Def,
                    $"{where}: minion {i} is weaker than the bonus-carrying boss");
            }
        }
    }

    /// <summary>ForRoster validation is validate-and-throw: empty members,
    /// out-of-bounds sizes, a boss flag outside slot 0 / duplicated, and
    /// unknown templates / themes. A boss roster WITH minions is valid
    /// (Phase 2) and is covered by
    /// ForRosterBossWithMinionsUsesBand2WithoutBonus.</summary>
    private static void ForRosterValidationThrows()
    {
        PartyDef template = ThemeCatalog.ById("crypt").Bands
            .SelectMany(b => b.Parties).First(p => p.Id == "crypt_band0_vermin");
        RosterMember Member(string name = "Ratling", bool boss = false) => new(name, boss);

        Checks.True(Throws<ArgumentException>(() => MonsterStats.ForRoster("crypt",
            new PartyRoster("f0_0_0", template.Id, 10, []), 10)), "ForRoster: empty roster throws");
        Checks.True(Throws<ArgumentException>(() => MonsterStats.ForRoster("crypt",
            new PartyRoster("f0_0_0", template.Id, 10,
                Enumerable.Range(0, template.MinSize - 1).Select(_ => Member()).ToArray()), 10)),
            "ForRoster: below MinSize throws");
        Checks.True(Throws<ArgumentException>(() => MonsterStats.ForRoster("crypt",
            new PartyRoster("f0_0_0", template.Id, 10,
                Enumerable.Range(0, template.MaxSize + 1).Select(_ => Member()).ToArray()), 10)),
            "ForRoster: above MaxSize throws");
        Checks.True(Throws<ArgumentException>(() => MonsterStats.ForRoster("crypt",
            new PartyRoster("f0_0_0", template.Id, 10, [Member(), Member(boss: true)]), 10)),
            "ForRoster: IsBoss outside slot 0 throws");
        Checks.True(Throws<ArgumentException>(() => MonsterStats.ForRoster("crypt",
            new PartyRoster("f0_0_0", template.Id, 10, [Member(boss: true), Member(boss: true)]), 10)),
            "ForRoster: two boss members throws");
        // A boss roster with a minion is valid in Phase 2 (no throw).
        IReadOnlyList<Combatant> withMinion = MonsterStats.ForRoster("crypt",
            new PartyRoster("f0_0_0", "boss_skeleton_warlord", 10,
                [new RosterMember("Skeleton Warlord", IsBoss: true), Member("skeleton_warrior")]), 10);
        Checks.Equal(2, withMinion.Count, "ForRoster: boss roster with a minion composes both");
        Checks.True(withMinion[0].IsBoss && !withMinion[1].IsBoss,
            "ForRoster: boss roster with a minion keeps exactly one boss at slot 0");
        Checks.True(Throws<ArgumentException>(() => MonsterStats.ForRoster("crypt",
            new PartyRoster("f0_0_0", "no_such_party", 10, [Member(), Member()]), 10)),
            "ForRoster: unknown template throws");
        Checks.True(Throws<KeyNotFoundException>(() => MonsterStats.ForRoster("no_such_theme",
            new PartyRoster("f0_0_0", template.Id, 10, [Member(), Member()]), 10)),
            "ForRoster: unknown theme throws KeyNotFoundException");
    }

    /// <summary>
    /// A character with sane defaults for the projection tests (empty
    /// equipment unless given) — ProgressionTests' fixture idiom.
    /// </summary>
    private static Character MakeCharacter(
        string race = "human",
        string classId = "fighter",
        int level = 1,
        long exp = 0,
        int hp = 20,
        int tp = 5,
        CharacterEquipment? equipment = null) => new(
        Id: "char_test",
        Name: "Tester",
        Race: race,
        ClassId: classId,
        Level: level,
        Exp: exp,
        Hp: hp,
        Tp: tp,
        Equipment: equipment ?? new CharacterEquipment(null, null, null, null, null),
        Resistances: CharacterResistances.None,
        Duty: "neutral",
        Faith: "neutral");
}