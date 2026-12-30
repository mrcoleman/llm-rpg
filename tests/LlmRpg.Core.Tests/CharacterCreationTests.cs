using System.Text.Json;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Tests for the guild's guided character creation model: CharacterRoll.Create,
/// the persisted stat allocation, portrait option/fallback resolution, and
/// PartyOps.AddCharacter placement rules.
/// </summary>
public static class CharacterCreationTests
{
    public static void Run()
    {
        CreateProducesRequestedCharacter();
        CreateRejectsInvalidInputs();
        StatBonusFeedsAttributeDerivation();
        PortraitResolutionUsesStoredPathWithFallback();
        PortraitOptionsForThemeRaceGenderClass();
        AddCharacterPrefersOpenActiveSlotThenReserves();
        LegacyCharacterJsonGetsSafeDefaults();
    }

    private static CharacterStatBonus ValidBonus() =>
        new(Str: 5, Vit: 5, Int: 0, Wis: 0, Agi: 0, Luc: 0);

    private static void CreateProducesRequestedCharacter()
    {
        Character c = CharacterRoll.Create(
            "char_99", "  Aria Vale  ", "elf", "mage", "female", ValidBonus(),
            "portraits/characters/elf_mage.png");

        Checks.Equal("char_99", c.Id, "id");
        Checks.Equal("Aria Vale", c.Name, "name is trimmed");
        Checks.Equal("elf", c.Race, "race");
        Checks.Equal("mage", c.ClassId, "class");
        Checks.Equal("female", c.Gender, "gender");
        Checks.Equal("portraits/characters/elf_mage.png", c.Portrait, "portrait");
        Checks.Equal(1, c.Level, "level 1");
        Checks.Equal(0L, c.Exp, "exp 0");
        Checks.Equal(ValidBonus(), c.StatBonus, "stat bonus persisted");
        Checks.Equal(ClassTree.ById("mage").BaseHp, c.Hp, "class base HP");
        Checks.Equal(ClassTree.ById("mage").BaseTp, c.Tp, "class base TP");
        Checks.Equal(CharacterResistances.None, c.Resistances, "no resistances");
        Checks.Equal(new CharacterEquipment(null, null, null, null, null), c.Equipment, "empty equipment");
    }

    private static void CreateRejectsInvalidInputs()
    {
        Checks.True(ThrowsArgumentException(() => CharacterRoll.Create(
            "char_99", "   ", "human", "fighter", "male", ValidBonus())),
            "blank name rejected");

        Checks.True(ThrowsArgumentException(() => CharacterRoll.Create(
            "char_99", "A", "orc", "fighter", "male", ValidBonus())),
            "unknown race rejected");

        Checks.True(ThrowsArgumentException(() => CharacterRoll.Create(
            "char_99", "A", "human", "paladin", "male", ValidBonus())),
            "non-base/unknown class rejected");

        Checks.True(ThrowsArgumentException(() => CharacterRoll.Create(
            "char_99", "A", "human", "fighter", "other", ValidBonus())),
            "unknown gender rejected");

        Checks.True(ThrowsArgumentException(() => CharacterRoll.Create(
            "char_99", "A", "human", "fighter", "male", new CharacterStatBonus(6, 4, 0, 0, 0, 0))),
            "over 5 in a stat rejected");

        Checks.True(ThrowsArgumentException(() => CharacterRoll.Create(
            "char_99", "A", "human", "fighter", "male", new CharacterStatBonus(5, 4, 0, 0, 0, 0))),
            "unspent budget rejected");

        Checks.True(ThrowsArgumentException(() => CharacterRoll.Create(
            "char_99", "A", "human", "fighter", "male", new CharacterStatBonus(5, 5, 1, 0, 0, 0))),
            "overspent budget rejected");
    }

    private static void StatBonusFeedsAttributeDerivation()
    {
        Character baseline = CharacterRoll.Create(
            "char_99", "Aria", "human", "fighter", "female",
            new CharacterStatBonus(0, 0, 0, 0, 5, 5));
        Character boosted = CharacterRoll.Create(
            "char_100", "Aria", "human", "fighter", "female",
            new CharacterStatBonus(5, 5, 0, 0, 0, 0));

        CharacterAttributes before = Progression.Attributes(baseline);
        CharacterAttributes after = Progression.Attributes(boosted);
        Checks.Equal(before.Str + 5, after.Str, "allocated STR adds to attributes");
        Checks.Equal(before.Vit + 5, after.Vit, "allocated VIT adds to attributes");
        Checks.Equal(before.Int, after.Int, "unallocated INT unchanged");
        Checks.Equal(before.Agi - 5, after.Agi, "baseline AGI allocation difference");
        Checks.True(Progression.Derive(boosted).MaxHp > Progression.Derive(baseline).MaxHp,
            "allocated VIT raises derived MaxHp");
    }

    private static void PortraitResolutionUsesStoredPathWithFallback()
    {
        Character created = CharacterRoll.Create(
            "char_99", "Aria", "human", "fighter", "female", ValidBonus(),
            "portraits/characters/human_fighter.png");
        Checks.Equal(
            "portraits/characters/human_fighter.png",
            PortraitCatalog.CharacterPortraitKey(created),
            "stored portrait path is used");

        Character fallback = CharacterRoll.Create(
            "char_99", "Aria", "human", "fighter", "female", ValidBonus(), null);
        Checks.Equal(
            PortraitCatalog.CharacterPortraitKey("human", "fighter"),
            PortraitCatalog.CharacterPortraitKey(fallback),
            "null portrait falls back to race × class");

        Character unsafePath = fallback with { Portrait = "../../etc/passwd" };
        Checks.Equal(
            PortraitCatalog.CharacterPortraitKey("human", "fighter"),
            PortraitCatalog.CharacterPortraitKey(unsafePath),
            "unsafe portrait path falls back to race × class");
    }

    private static void PortraitOptionsForThemeRaceGenderClass()
    {
        foreach (string gender in CharacterRoll.Genders)
        {
            IReadOnlyList<string> options =
                PortraitCatalog.CharacterPortraitOptions("human", gender, "fighter");
            Checks.True(options.Count >= 1, $"human/{gender}/fighter has at least one portrait option");
            Checks.True(options.Contains("portraits/characters/human_fighter.png"),
                $"human/{gender}/fighter options include the race × class portrait");
        }

        Checks.True(ThrowsArgumentException(
            () => PortraitCatalog.CharacterPortraitOptions("orc", "male", "fighter")),
            "unknown race rejected in portrait options");
    }

    private static void AddCharacterPrefersOpenActiveSlotThenReserves()
    {
        PartyFile party = StartingRoster.Generate(42);
        // Generated roster is 6 active + 2 reserves, so a created character
        // lands in the reserves.
        Character extra = CharacterRoll.Create(
            PartyOps.NextFreeId(party), "New Hero", "human", "fighter", "male", ValidBonus());
        PartyFile full = PartyOps.AddCharacter(party, extra);
        Checks.Equal(6, full.Active.Count, "full active party stays 6");
        Checks.Equal(3, full.Reserves.Count, "new character appended to reserves when active is full");
        Checks.Equal("New Hero", full.Reserves[^1].Name, "appended reserve is the new character");
        Checks.Equal(2, party.Reserves.Count, "input party not mutated");

        // With an open active slot it joins the active party.
        PartyFile open = new(party.Active.Take(4).ToList(), party.Reserves);
        Character extra2 = CharacterRoll.Create(
            PartyOps.NextFreeId(open), "New Hero", "human", "fighter", "male", ValidBonus());
        PartyFile withActive = PartyOps.AddCharacter(open, extra2);
        Checks.Equal(5, withActive.Active.Count, "open active slot filled");
        Checks.Equal("New Hero", withActive.Active[^1].Name, "new character joins active party");
        Checks.Equal(2, withActive.Reserves.Count, "reserves untouched");

        Checks.True(ThrowsArgumentException(
            () => PartyOps.AddCharacter(open, open.Active[0])),
            "duplicate character id rejected");
    }

    private static void LegacyCharacterJsonGetsSafeDefaults()
    {
        const string legacyJson = """
        {
          "id": "char_01", "name": "Old", "race": "human", "class_id": "fighter",
          "level": 1, "exp": 0, "hp": 24, "tp": 6,
          "equipment": { "weapon": null, "shield": null, "head": null, "armor": null, "accessory": null },
          "resistances": { "slash": 0, "blunt": 0, "pierce": 0, "fire": 0, "ice": 0, "volt": 0, "holy": 0, "dark": 0 },
          "duty": "neutral", "faith": "neutral"
        }
        """;
        Character? c = JsonSerializer.Deserialize<Character>(legacyJson);
        Checks.NotNull(c, "legacy party JSON still deserializes");
        Checks.Equal("unspecified", c!.Gender, "legacy gender default");
        Checks.Equal(null, c.Portrait, "legacy portrait default");
        Checks.Equal(null, c.StatBonus, "legacy stat bonus default");
        Checks.Equal(Progression.Attributes(c with { StatBonus = null }), Progression.Attributes(c),
            "null stat bonus behaves as all-zero");
    }

    private static bool ThrowsArgumentException(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }
}
